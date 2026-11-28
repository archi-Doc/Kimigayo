// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's destructions (SPEC 15.6.4, 16.3.1–16.3.3, 16.4; DECISIONS BU-47, R4-M150): a Drop the view keeps retains as a call of each
// `drop` its destruction runs, whose `self` is a `uniq/Self` receiver referring to the destroyed part: the value a Reborrow of the
// destroyed Place carries, the drop's input written through, of which its store keeps only what reads through it carry (SPEC 15.6.4's
// rule A: never the own value of the input written through; BU-47: input 0 has no Value row). Where the Place lies in its root's storage
// (no borrow or raw Deref, Through), that value is the destroyed root's plain address (MirBorrows.Addresses), formed in the pre-pass for
// each Drop whose destruction may run a drop (Dropping: Observe), so every reader of a direct Loan reads it as a reference to that root;
// it is never a conflict candidate and cannot be stored. Past a Deref it is the Reborrow's parents (MirBorrows.Values' Issued: the Loans
// of the references dereferenced to reach the part), so a read through it reads the referent's holders, never the reference's own
// Loans, as the drop's call over that Reborrow (`r.flush()`) does (DECISIONS D-918's entry). The drops are the destruction walk's
// (MirTypes.Destruction): a struct's declared drop, then its parts (16.3.2, MirTypes.Parts); a Sealed handle's payload, walked on (an rc
// or arc release may be final; MirTypes.SealedPayload, A4's one test); an erased destruction where the walk cannot see the drop (an
// abstract part not proven Copy, a Function value, a handle whose payload is not proven Sealed, Copy or not;
// TyCtxt.RetainsErasedDestruction). Each drop's retention (TyCtxt.Retains over the drop and
// its declaring layer) stores through its output as a Call's does (MirBorrows.Calls' Keep, W from the receiver, so an abstract part's
// store reaches what R4-M170's reach rule lets it write, SPEC 15.6.4); a Limit retention, and a Deep one's part past the bound beside
// the rows it stores through, is the depth limit at the location (R4-M153).
// A published operation's cleanup is the destruction its row lists (SPEC 4.9.6; PublishedRow.Destroys, DECISIONS BU-70), composed at the
// call after its own rows over the destroying argument's value (Destroying), which replaces C3's referent guard (R4-M143).
// Input: the view's kept Drops, what A2's groups destroy (Droppings), Binding's drop retention, the published rows and A4's Type below
// a parameter (MirEffects.Below).
// Output: by block, the Drop's receiver entry (Reborrowed past a Deref, -1: none); at the Drop's or the Call's plan, the drops' stores.
// Invariants: the retentions of a case Type are walked once per definition and program version (the destructions memo's key).
// Must not derive retention (TyCtxt), compute W (MirBorrows.Reach) or record a problem (MirBorrows.Locations).
internal sealed partial class MirBorrows
{
    private const int Reborrowed = -2; // receivers: a Drop past a borrow or raw Deref, whose receiver is its Place's Reborrow (Destroyed).

    // By case Type and the view's cases of the binders it mentions (TyCtxt.CasesOf), both by reference.
    private readonly Dictionary<(BoundType Type, PairCase[] Cases), (int Start, int Count)> dropsOf = [];
    private readonly List<CallRetention> dropRows = []; // The composed retentions, dropsOf's ranges.
    private (BindingSymbol? Definition, ulong Version) dropsFor; // The definition and program version dropsOf answers.
    private int[] receivers = []; // By block: its Drop's receiver entry, Reborrowed past a Deref, -1 for none.

    // The receivers of the view's Drops (pre-pass, after the addresses and before the holders): a Drop of a local whose destruction may run
    // a drop (Dropping: Observe) gets its root's plain address where its Place lies in the root's storage, else Reborrowed (Through).
    private void Receivers()
    {
        MirDataflow.Grow(ref this.receivers, this.body.Blocks.Length);
        for (var block = 0; block < this.body.Blocks.Length; block++)
        {
            ref readonly var data = ref this.body.Blocks[block];
            this.receivers[block] = -1;
            var site = this.OpenAt(this.Location(block, data.Count));
            if (data.Terminator is { Kind: MirTerminatorKind.Drop, Place: { Root: >= 0 } place } && this.Dropping(block) == AccessKind.Observe)
            {
                this.receivers[block] = this.Through(place) ? Reborrowed : this.Address(new(place.Root), ~0, this.Location(block, data.Count));
            }

            types.CloseSite(site);
        }

        this.Work += this.body.Blocks.Length;
    }

    // A Drop's stores (SPEC 15.6.4, 16.3.1, 16.3.2): the destruction of each Type its group destroys whole (Droppings: the parts R5
    // destroys) composed over the receiver, the value a Reborrow of the destroyed Place carries: the destroyed root's address, or past a
    // Deref the Reborrow's parents.
    private void Destroyed(ulong[] state, in MirTerminator drop, int block)
    {
        var entry = this.receivers[block];
        if (entry != -1)
        {
            var call = drop with { Operand = MirOperand.Copy(drop.Place) };
            var receiver = entry == Reborrowed ? this.Issued(state, drop.Place, reborrow: false, -1).Value : this.sets.Add(0, this.loanBase + entry);
            var (_, start, count) = this.droppings[block];
            for (var i = start; i < start + count; i++)
            {
                this.Compose(state, call, receiver, this.droppedTypes[i]);
            }
        }
    }

    // A published operation's cleanup (SPEC 4.9.6, 15.6.4; DECISIONS BU-70): the destruction of the Type below each parameter slot its
    // row's Destroys names, composed at the call after its own rows over the argument's value as the receiver: the borrow of the destroyed
    // target (`clear`, `truncate`, `removeAll`, `replace`), or a by-value input's own value (`insertOrReplace`'s unused key, `removeAll`'s
    // `matching`, which the callee destroys after its last call, SPEC 16.3.3). The slots
    // compose in ascending order: Compose rewrites argValues[0], which the lowest slot, a receiver at position 0, reads first.
    private void Destroying(ulong[] state, in MirTerminator call)
    {
        if (call.Callee is not { Kind: MirCalleeKind.Fn, Arg: 0, Symbol: { } symbol } || types.Published(symbol) is not { Destroys: not 0 } row)
        {
            return;
        }

        for (var destroys = row.Destroys; destroys != 0; destroys &= destroys - 1)
        {
            var slot = BitOperations.TrailingZeroCount(destroys);
            if (effects.Below(symbol, call.Callee.Subst, slot) is { } type)
            {
                var position = MirCallee.Position(symbol, slot);
                var input = call with { Count = 0, Operand = this.body.Operands[call.Start + position] };
                this.Compose(state, input, this.argValues[position], type);
            }
        }
    }

    // A destruction of a case Type over a receiver value: each drop it runs, as a call whose input 0 is the receiver (the view's operand
    // `call.Operand`, position 0 = call.Count), through each output (Keep, with the drop row's retention as the plan: the drop composes
    // as its own call does, whatever call or terminator destroys the value); a Limit retention is the depth limit at the location.
    private void Compose(ulong[] state, in MirTerminator call, int receiver, BoundType type)
    {
        var (start, count) = this.DropRows(type);
        MirDataflow.Grow(ref this.argValues, 1);
        MirDataflow.Grow(ref this.argReferents, 1);
        MirDataflow.Grow(ref this.slotPositions, 1);
        (this.argValues[0], this.argReferents[0], this.slotPositions[0], this.referentCount) = (receiver, Unread, 0, 0);
        for (var i = start; i < start + count; i++)
        {
            var retention = this.dropRows[i];
            this.deep |= this.replaying && (retention.IsLimit || retention.IsDeep);
            if (this.writeCount > 0 && !retention.IsLimit && !retention.Writes.IsEmpty)
            {
                this.SourceSlots(call, retention.Result.Kinds.Length, 0); // Its receiver at position 0, for Keep's Sourcing.
            }

            foreach (var written in retention.IsLimit ? default : retention.Writes)
            {
                this.Keep(state, call, retention, written);
            }
        }
    }

    // The retentions of the drops destroying a value of a case Type runs, walked once per definition and program version.
    private (int Start, int Count) DropRows(BoundType type)
    {
        if (this.dropsFor != (this.body.Key.Decl, this.program.Version))
        {
            this.dropsFor = (this.body.Key.Decl, this.program.Version);
            this.dropsOf.Clear();
            this.dropRows.Clear();
        }

        ref var range = ref CollectionsMarshal.GetValueRefOrAddDefault(this.dropsOf, (type, types.CasesOf(type, cases.View)), out var known);
        if (!known)
        {
            var start = this.dropRows.Count;
            this.entered.Clear();
            var composer = new Composer(this);
            MirTypes.Destruction(types, type, cases.View, ref composer);
            range = (start, this.dropRows.Count - start);
        }

        return range;
    }

    // A part the destruction walk reports (SPEC 16.3): a declared drop over its layer, then the struct's parts (16.3.2); a Sealed handle's
    // payload walked on; an erased destruction where the walk cannot see the drop (an abstract part not proven Copy, a Function value, a
    // handle whose payload is not proven Sealed, MirTypes.SealedPayload). A string's or a sequence's own release runs none; its elements
    // are parts of their own.
    private bool Composing(ref Composer composer, BoundType type, int depth)
    {
        var definition = this.body.Key.Decl;
        BoundType? erased = null;
        if (type.IsAbstract || type.Kind == BoundTypeKind.Function)
        {
            erased = type.Kind == BoundTypeKind.Function || !types.Copies(definition).Copy(type) ? type : null;
        }
        else if (type.Kind == BoundTypeKind.Semantics)
        {
            if (MirTypes.SealedPayload(type, types, definition) is { } payload)
            {
                return MirTypes.Destruction(types, payload, cases.View, ref composer, depth + 1);
            }

            erased = type.Components[0];
        }
        else if (AdtDef.DestructorSymbol(type) is { } destructor)
        {
            this.Work++;
            this.dropRows.Add(types.Retains(destructor, types.Synthesized(destructor, type, [], []), definition, []));
            return MirTypes.Parts(types, type, cases.View, ref composer, depth);
        }

        if (erased is not null)
        {
            this.Work++;
            this.dropRows.Add(types.RetainsErasedDestruction(erased, definition, cases.View));
        }

        return false;
    }

    // The destruction walk's visitor for the drops it runs (Composing).
    private struct Composer(MirBorrows owner) : IMirDestruction
    {
        public readonly bool First(BoundType type, int depth) => MirDepths.Enter(owner.entered, type, depth);

        public bool Visit(BoundType type, int depth) => owner.Composing(ref this, type, depth);

        public readonly bool Deep(BoundType type)
        {
            MirDepths.Meet(owner.entered, type);
            return false;
        }
    }
}
