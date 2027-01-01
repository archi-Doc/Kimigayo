// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// What the bodies that run at a location are given (SPEC 15.6.4, 16.3, 4.9.6; PLAN G3008): the graph of each of them (MirBorrows.Contracts) with
// the spots of the Places that its inputs and its result stand for. A call runs its callee, a default copy its template, and then what a published
// operation destroys; a Drop each `drop` of the parts that it destroys.
// Input: the calls and Drops that the view reaches (Reaching's Pass), what A2's groups destroy (MirDropTable.Destroyed) and the published rows with
// A4's Type below a parameter (MirEffects.Below).
// Output: by location its Delivery; by place of a graph, one number for each position of its inputs and of its result, the spots there.
// Invariants: a destruction is walked over the NUMBERED Type of its Place, so the Type of a part says where in the Place it stands (FormFlow); once
// per numbered Type, definition and program version. A warm view allocates nothing.
// Must not: derive a contract, decide which part a Drop destroys, or read a Loan.
internal sealed partial class MirBorrows
{
    private readonly List<int> placeSpots = []; // By graph and place: the spots there; ~spot for the storage of the spot's group alone (Placed).
    private readonly List<int> placeEnds = []; // Where each place's spots end.
    private readonly List<(BindingSymbol? Drop, BoundType Part)> dropBodies = []; // The `drop` bodies of a destruction, null for an erased one.
    private readonly Dictionary<(BoundType Type, PairCase[] Cases), (SlotRun Run, bool Deep)> bodiesOf = []; // By numbered Type and the view's cases of what it reads.
    private Delivery[] deliveries = []; // By location.
    private bool deep; // Whether a graph of the location that is checked is undecided past a walk's bound (R4-M153), read and reset by Check.
    private bool limit; // Whether one is a form that is not classified (R4-M154), likewise.
    private (BindingSymbol? Definition, ulong Version) bodiesFor; // What dropBodies answers.

    // The graphs of a call: its callee's, then one for each `drop` of what a published operation destroys below a parameter (Below's layer) or at a
    // by-value one. A broken call has none.
    private void Called(in MirTerminator call, int location)
    {
        if (this.Broken(call))
        {
            return;
        }

        var site = this.body.Subject(call.Source);
        var graph = this.FormFlow(call, site);
        var flow = this.Flow(graph);
        var spots = this.placeSpots.Count;
        for (var i = 0; i < call.Count; i++)
        {
            this.Stand(flow, i, this.body.Operands[call.Start + i]);
        }

        if (call.Callee.Kind == MirCalleeKind.Value)
        {
            this.Stand(flow, call.Count, call.Operand);
        }

        var result = this.placeSpots.Count;
        var positions = call.Target >= 0 ? types.Positions(cases.KnownTypeOf(call.Place)) : default;
        for (var p = 0; call.Target >= 0 && p < flow.Nodes(ContractFlow.Result).Length; p++)
        {
            this.Stand(flow, ContractFlow.Result, p, call.Place, positions);
        }

        var end = this.placeSpots.Count;
        if (call.Callee is { Kind: MirCalleeKind.Fn, Arg: 0, Symbol: { } symbol } && types.Published(symbol) is { Destroys: var destroys and not 0 })
        {
            for (; destroys != 0; destroys &= destroys - 1)
            {
                var slot = BitOperations.TrailingZeroCount(destroys);
                var operand = this.body.Operands[call.Start + MirCallee.Position(symbol, slot)];
                if (operand.Kind != MirOperandKind.Const && effects.Below(symbol, call.Callee.Subst, slot, out var layer) is not null)
                {
                    var whole = types.Numbered(cases.TypeOf(operand.Place));
                    this.Destroys(layer == HirPlaceKind.Value ? whole : whole.Components[0], whole, operand.Place, site);
                }
            }
        }

        this.deliveries[location] = new(graph, this.graphEnds.Count - 1 - graph, spots, result, end, this.placeSpots.Count, Deep: false);
    }

    // G136 (R4-M148): whether a Value call's declared signature numbers inputs other than its operands, a broken contract.
    private bool Broken(in MirTerminator call)
        => call is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value } && this.body.Consts[call.Callee.Arg].Type.Components[0] is var inputs &&
            (ReferenceEquals(inputs, BoundType.Unit) ? 0 : inputs.Components.Count) != call.Count;

    // Whether what a Drop runs can use a Loan that its Place carries: a position of its `drop` bodies' values stands at one that the value carries. A
    // Function value's environment is Owned, so its part has none.
    private bool Observes(MirPlace place, int location)
    {
        var positions = types.Positions(cases.KnownTypeOf(place));
        ref readonly var delivery = ref this.deliveries[location];
        for (var graph = delivery.Graph; graph < delivery.Graph + delivery.Count; graph++)
        {
            var flow = this.Flow(graph);
            for (var p = 0; p < flow.Nodes(0).Length; p++)
            {
                foreach (var q in flow.Nodes(0)[p] >= 0 ? flow.Stands(0, p) : default)
                {
                    if (positions[q].Held)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // The graphs of a Drop: one for each `drop` of each part that its group destroys whole; without a group, of its whole Place.
    private void Dropped(MirPlace place, SourceRef site, int block, int location)
    {
        var graph = this.graphEnds.Count - 1;
        var spots = this.placeSpots.Count;
        var whole = types.Numbered(cases.TypeOf(place));
        var deep = false;
        var group = this.program.Drops.Group(this.body.Ordinal, block, this.view);
        if (group < 0)
        {
            deep = this.Destroys(whole, whole, place, site);
        }
        else
        {
            this.program.Drops.Destroyed(types, this.body.Ordinal, group, whole, cases.View, this.dropSteps);
            BoundType? last = null; // Numbered, two parts of one Type are two Types: a fixed array's elements alone have one.
            foreach (var step in this.dropSteps)
            {
                if (step.Kind is MirDropStepKind.Whole or MirDropStepKind.Run && !ReferenceEquals(step.Type, last))
                {
                    deep |= this.Destroys(last = step.Type, whole, place, site);
                }
            }

            this.dropSteps.Clear();
        }

        this.deliveries[location] = new(graph, this.graphEnds.Count - 1 - graph, spots, spots, spots, this.placeSpots.Count, deep);
    }

    // The graph of each `drop` that the destruction of a part of a Place runs, both Types numbered; whether a part lies past the walk's bound, so that
    // one of its own is not among them.
    private bool Destroys(BoundType part, BoundType whole, MirPlace place, SourceRef site)
    {
        var ((start, count), deep) = this.DropBodies(part);
        for (var i = start; i < start + count; i++)
        {
            var flow = this.Flow(this.FormFlow(this.dropBodies[i].Drop, this.dropBodies[i].Part, whole, cases.TypeOf(place), site));
            this.Stand(flow, 0, MirOperand.Copy(place));
        }

        return deep;
    }

    // An input's places: where the operand's Place has the positions that stand there; none of a constant's.
    private void Stand(in CallFlow flow, int input, in MirOperand operand)
    {
        for (var p = 0; p < flow.Nodes(input).Length; p++)
        {
            this.Stand(flow, input, p, operand.Kind == MirOperandKind.Const ? null : operand.Place, stored: default);
        }
    }

    // One place's spots; `stored`: the positions of the Place that takes a call's result. At an exclusive one it comes to the storage of the group
    // alone, not to what else its list has.
    private void Stand(in CallFlow flow, int input, int position, MirPlace? place, ReadOnlySpan<OriginPlace> stored)
    {
        if (place is { } at && flow.Nodes(input)[position] >= 0)
        {
            var map = this.Map(at);
            foreach (var p in flow.Stands(input, position))
            {
                this.Give(at, map, p);
                foreach (var spot in this.given)
                {
                    this.placeSpots.Add(!stored.IsEmpty && stored[p].Exclusive ? ~spot : spot);
                }

                this.given.Clear();
            }
        }

        this.placeEnds.Add(this.placeSpots.Count);
    }

    // The spots of one place of a graph by the place's number.
    private ReadOnlySpan<int> SpotsAt(int place)
    {
        var start = place == 0 ? 0 : this.placeEnds[place - 1];
        return CollectionsMarshal.AsSpan(this.placeSpots)[start..this.placeEnds[place]];
    }

    // The `drop` bodies that destroying a value of a numbered Type runs, in order; whether a part lies past the walk's bound.
    private (SlotRun Run, bool Deep) DropBodies(BoundType type)
    {
        if (this.bodiesFor != (this.body.Key.Decl, this.program.Version))
        {
            this.bodiesFor = (this.body.Key.Decl, this.program.Version);
            this.bodiesOf.Clear();
            this.dropBodies.Clear();
        }

        ref var run = ref CollectionsMarshal.GetValueRefOrAddDefault(this.bodiesOf, (type, types.CasesOf(type, cases.View)), out var known);
        if (!known)
        {
            var start = this.dropBodies.Count;
            this.entered.Clear();
            var bodies = new Bodies(this);
            MirTypes.Destruction(types, type, cases.View, ref bodies);
            run = (new(start, this.dropBodies.Count - start), MirDepths.StaysPast(this.entered));
        }

        return run;
    }

    // A part that the destruction walk reports (SPEC 16.3): a declared `drop`, then the struct's parts (16.3.2); a Sealed handle's payload walked on;
    // an erased destruction where the walk cannot see the `drop` (an abstract part not proven Copy, a Function value, a handle whose payload is not
    // proven Sealed, MirTypes.SealedPayload, and a part past the walk's bound below a library `drop`). A string's, a sequence's or a library `drop`'s
    // own release runs none (MirTypes.LibraryDrop); its elements are parts of their own.
    private bool Runs(ref Bodies bodies, BoundType type, int depth)
    {
        var definition = this.body.Key.Decl;
        this.Work++;
        if (type.IsAbstract || type.Kind == BoundTypeKind.Function)
        {
            if (type.Kind == BoundTypeKind.Function || !types.Copies(definition).Copy(type))
            {
                this.dropBodies.Add((null, type));
            }
        }
        else if (type.Kind == BoundTypeKind.Semantics)
        {
            if (MirTypes.SealedPayload(type, types, definition) is { } payload)
            {
                return MirTypes.Destruction(types, payload, cases.View, ref bodies, depth + 1);
            }

            this.dropBodies.Add((null, type.Components[0]));
        }
        else if (!MirTypes.LibraryDrop(type) && AdtDef.DestructorSymbol(type) is { } destructor)
        {
            this.dropBodies.Add((destructor, type));
            return MirTypes.Parts(types, type, cases.View, ref bodies, depth);
        }

        return false;
    }

    /// <summary>What runs at a location: its graphs, a call's own first, and its run in placeSpots, in which a call's result has the part from Result
    /// to ResultEnd; of a Drop, Deep: whether a `drop` past the walk's bound is not among its graphs.</summary>
    private readonly record struct Delivery(int Graph, int Count, int Spots, int Result, int ResultEnd, int End, bool Deep);

    // The destruction walk's visitor for the `drop` bodies it runs (Runs).
    private struct Bodies(MirBorrows owner) : IMirDestruction
    {
        private MirLibraryDepth library;

        public bool First(BoundType type, int depth)
        {
            this.library.Meet(type, depth);
            return MirDepths.Enter(owner.entered, type, depth);
        }

        public bool Visit(BoundType type, int depth) => owner.Runs(ref this, type, depth);

        public readonly bool Deep(BoundType type)
        {
            if (this.library.Below)
            {
                owner.dropBodies.Add((null, type));
            }
            else
            {
                MirDepths.Meet(owner.entered, type); // DropBodies reads it (StaysPast): without it a Loan that a `drop` past the bound is given is lost beside a decided part (PLAN G4355).
            }

            return false;
        }
    }
}
