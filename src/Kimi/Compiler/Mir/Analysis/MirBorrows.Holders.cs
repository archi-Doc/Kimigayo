// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's holders of a view (SPEC 15.6 Holders; PLAN G3008): the locals whose liveness says which Loans a check meets, numbered apart from the slots
// in which the Loans stand: a holder has several slots, and a slot several holders.
// Input: which locals have a position where a Loan can stand (MirBorrows.Reaching), the Drops past the destruction walk's bound and those that
// observe parts of a local alone (Droppings).
// Output: by local its holder; E is holder 0; a local that such a Drop destroys has a drop holder too, right after its own (DECISIONS R4-M153;
// PLAN G4138: what A1 says of the parts, MirInit.Ask, says where the latter kind counts, MirBorrows.CheckSets),
// and one with an exclusive position that is no reference itself a part holder: live where a part is used later that is or may hold a
// reference that writes, for a read through another part of it asks that (SPEC 15.6.3; MirBorrows.Checks' Carrier).
// Those that a flow head reads come first: their liveness alone is stored at the heads.
// Must not: number a slot, or say what a Loan does.
internal sealed partial class MirBorrows
{
    private readonly List<(int Holder, int Local)> drops = []; // The view's drop holders of Drops past the bound, each with its local.
    private readonly List<(int Holder, int Local)> partDrops = []; // The drop holders of Drops that observe parts alone, each with its local.
    private int[] holders = []; // By local: its holder, -1 for none.
    private int[] holderLocals = []; // By holder: its local, a drop holder's too; -1 for E.
    private int[] dropHolders = []; // By local: its drop holder, -1 for none.
    private int[] partHolders = []; // By local: its part holder, -1 for none.
    private int holderCount; // E, the drop holders and the part holders among them.
    private int flowHolders; // The holders whose liveness a head stores.

    private void Holders()
    {
        var locals = this.body.Locals.Length;
        MirDataflow.Grow(ref this.holders, locals);
        MirDataflow.Grow(ref this.partHolders, locals);
        MirDataflow.Grow(ref this.holderLocals, (3 * locals) + 1);
        (this.holderCount, this.holderLocals[Escaped]) = (1, -1);
        Array.Fill(this.holders, -1, 0, locals);
        Array.Fill(this.partHolders, -1, 0, locals);
        this.MarkDropped();
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < locals; i++)
            {
                if (this.holding[i] && moves.Find(new(i), out _) < moves.FlowCount == (pass == 0))
                {
                    (this.holders[i], this.holderLocals[this.holderCount]) = (this.holderCount, i);
                    this.holderCount++;
                    if (this.dropHolders[i] is < -1 and var mark)
                    {
                        (this.dropHolders[i], this.holderLocals[this.holderCount]) = (this.holderCount, i);
                        (mark == -2 ? this.drops : this.partDrops).Add((this.holderCount++, i));
                    }

                    if (this.grouped[i] && !Binding.HasOwnPosition(cases.TypeOf(new MirPlace(i))))
                    {
                        (this.partHolders[i], this.holderLocals[this.holderCount]) = (this.holderCount, i);
                        this.holderCount++;
                    }
                }
            }

            this.flowHolders = pass == 0 ? this.holderCount : this.flowHolders;
        }

        if (this.partDrops.Count > 0)
        {
            init.Ask(this.body, this.view, this.program.Problems, this.dropParts);
        }

        this.Work += (2 * locals) + this.body.Blocks.Length;
    }

    // Marks the locals with a drop holder in dropHolders: -2 where a kept Drop past the destruction walk's bound drops the local (Dropping's
    // Unclassified, R4-M153), else -3 where one observes parts of it alone; beside the former, such a Drop uses the local's own holder.
    private void MarkDropped()
    {
        this.drops.Clear();
        this.partDrops.Clear();
        MirDataflow.Grow(ref this.dropHolders, this.body.Locals.Length);
        Array.Fill(this.dropHolders, -1, 0, this.body.Locals.Length);
        for (var pass = 0; pass < 2; pass++)
        {
            for (var b = 0; b < this.body.Blocks.Length; b++)
            {
                if (this.body.Blocks[b].Terminator is { Kind: MirTerminatorKind.Drop, Place.Root: >= 0 and var root } && this.holding[root])
                {
                    ref var dropping = ref this.droppings[b];
                    dropping.Parted &= this.dropHolders[root] != -2;
                    var mark = dropping.Parted ? -3 : this.dropHolders[root];
                    this.dropHolders[root] = dropping.Kind == AccessKind.Unclassified ? -2 : mark;
                }
            }
        }
    }
}
