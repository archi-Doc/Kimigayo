// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's endings (E8, A3 4's destroying(site); R-a, SPEC 7.2.3, 15.6.7): the Loans each location's destructions in place end, those of a
// Move Path's subtree one run of ids, and the inspection Loans a call ends before its plan and checks: those of the pending slots it moves.
internal sealed partial class MirBorrows
{
    private int[] ended = []; // By location: the set of the Loans its destructions in place end (0: none).
    private int[] inspected = []; // By block: the set of the inspection Loans its Call ends before its plan and checks (R-a; 0: none).

    // The Loans each location's destructions in place end (E8): a whole write of a Move Path (an Assign's Place, a returning Call's
    // destination), StorageLive and StorageDead of a root.
    private void Endings()
    {
        var statements = this.body.Statements;
        MirDataflow.Grow(ref this.ended, statements.Length + this.body.Blocks.Length);
        MirDataflow.Grow(ref this.inspected, this.body.Blocks.Length);
        for (var block = 0; block < this.body.Blocks.Length; block++)
        {
            ref readonly var data = ref this.body.Blocks[block];
            for (var i = 0; i < data.Count; i++)
            {
                var statement = statements[data.Start + i];
                this.ended[data.Start + i] = statement.Kind is MirStatementKind.Assign or MirStatementKind.StorageLive or MirStatementKind.StorageDead
                    ? this.Ending(statement.Place) : 0;
            }

            var terminator = data.Terminator;
            this.ended[statements.Length + block] = terminator.Kind == MirTerminatorKind.Call && terminator.Target >= 0 ? this.Ending(terminator.Place) : 0;
            this.inspected[block] = this.Inspections(terminator);
        }

        this.Work += statements.Length + this.body.Blocks.Length;
    }

    // R-a (SPEC 7.2.3, 15.6.7; R4-M90 D10): a Call's inspection Loans, those of the Move Path subtrees of the pending slots it moves, each
    // one run. Every argument of an omitting call is its moved pending slot, which its defaults' prologue borrowed shared, so these end
    // before callee entry; a template call's inputs are prologue temps, whose Content rows still read the slots.
    private int Inspections(in MirTerminator call)
    {
        if (call.Kind != MirTerminatorKind.Call)
        {
            return 0;
        }

        var set = 0;
        for (var o = call.Start; o < call.Start + call.Count; o++)
        {
            if (this.body.Operands[o] is { Kind: MirOperandKind.Move, Place: { Projection: 0, Root: >= 0 } slot } &&
                this.body.Locals[slot.Root].Role == MirLocalRole.PendingSlot)
            {
                var (first, end) = this.Subtree(slot);
                set = this.sets.Union(set, this.sets.Range(this.loanBase + first, end - first));
            }
        }

        this.Work += call.Count;
        return set;
    }

    // The Loans destroying a Move Path in place ends (E8), those whose Places it exactly prefixes: the Loans whose groups lie in its
    // subtree. A Place through a Deref or an index under the view, or a part of a static, is no Move Path and ends none; a whole static,
    // no Move Path either (SPEC 15.1.5) but replaced in place, ends its group's Loans (OQ-F5-1 (a), R4-M92).
    private int Ending(MirPlace destroyed)
    {
        if (destroyed.IsStatic && destroyed.Projection > 0)
        {
            return 0;
        }

        var count = this.placeSteps.Walk(destroyed, reborrow: false, ref this.walk);
        for (var i = 0; i < count; i++)
        {
            if (this.walk[i].Class != MirStepClass.Inline)
            {
                return 0;
            }
        }

        var (first, end) = this.Subtree(destroyed);
        return this.sets.Range(this.loanBase + first, end - first);
    }

    // The Loans whose groups lie in a Place's: the subtree [K, End) of a local's Move Path K (MirMoveData's pre-order), whose Places K
    // exactly prefixes (E8), or a static's group.
    private (int First, int End) Subtree(MirPlace place)
    {
        if (place.IsStatic)
        {
            var group = moves.Paths.Length + ~this.body.FieldRoot(place.Root);
            return (this.loanStart[group], this.loanStart[group + 1]);
        }

        var path = moves.Find(place, out _);
        return (this.loanStart[path], this.loanStart[moves.Paths[path].End]);
    }
}
