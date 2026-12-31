// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Mir;

// A5's input markers (SPEC 8.13.2 as the owner's O-894 (B), O-917 (A), O-926 (K) and O-932 (a) revise it, 15.6.4): a verified specialization's
// body gives a part of its result, or of storage it writes, only what its original's contract, its slots abstract, lets that part keep.
// - Responsibility: per body with a bound, the marked inputs (every input whose Type can carry a Loan), each with one marker, the per-local role
//   table's row Marker.Input. At the entry (Mark) it stands at each position of the input: in the slot of one that is not exclusive, and for the
//   exclusive ones in a slot of the input's own beside E, one of the storage that they lead to (OwnOf, in their lists: MirBorrows.Lists). So
//   whatever is read there has it, a value without a position has none, and a list with an input's own slot leads to that input's storage. Then
//   Loose, the element after the per-local markers: the value may be another than the one a marker names, as it was built, given by a call or
//   put beside another one (joins). A marker says which input a value may have something of, never which part: the value's Type picks the
//   parts (Fit).
// - Checks, in the replay, where the value is given: a store into a result holder (Giving) or into a marked input's storage (Given), an
//   aggregate part by part; what a call or a destruction leaves in one (Delivered). Each marked input's parts of the value's Type are asked of
//   the part that receives it, by the Types that the original states, both read in the view checked (StatedView; SPEC 8.15.2: an owned `s/T`
//   has no layer to store through; TyCtxt.Keeps, Binding's one answer for every key under which the specialization may run). The original's
//   record gives no leave; where it decides nothing, the limit.
// - Records: every part refused and the value certain, IncompatibleContractImplementation_Kd (Ownership.SpecializationBound) at the store or
//   call; some part refused, the located Unsupported_Kd there: the body may be right, and A5 cannot tell two arguments of one holder apart.
// - Invariants: a body without a bound has no marker, no slot for one and no Loose (carried 0): its run is the run without this rule. Nothing
//   enters an input's own slot and no marker enters E (Marking): what a body puts there is judged where it does, so a read there has what that
//   part is stated to hold, the input's own marker.
// - Prohibitions: no retention derived (Binding's), no syntax read, no Origin judged.
internal sealed partial class MirBorrows
{
    private const byte Refused = (byte)StatedFit.Refused; // Fit's answers, joined: some part may not go there.
    private const byte Permitted = (byte)StatedFit.Permitted; // Some part may.
    private const byte Undecided = (byte)StatedFit.Undecided;
    private const byte Violating = 4; // Judge's: a value certainly of one input, none of whose parts may.

    private readonly List<StatedPart> markedParts = []; // The marked inputs' parts as the body states them beside the original, k's from partStarts[k].
    private readonly List<(StatedPart Part, int Output)> receiving = []; // Given's and Delivered's parts that receive the value; reused, as below.
    private readonly List<(StatedPart Part, int Output)> receivingBuilt = []; // Given's per operand of an aggregate.
    private readonly List<(int From, int To)> givingMoves = []; // Giving's moves of a local whole into another.
    private int[] partStarts = []; // By index k: the first of its parts in markedParts; past the last k, their end.
    private int[] inputOf = []; // By local: its marked input's index k, else -1 (Marker.Input).
    private int[] markedLocals = []; // By index k: the marked input's local.
    private bool[] giving = []; // By local: whether what it is given is the result's (Giving).
    private bool[] lentLocals = []; // By local: whether an rvalue other than a use or an aggregate reads it (Giving).
    private SpecializationBound? bound; // The body's bound, null for a body with no marker.
    private int markers; // The set of every input's marker and Loose.
    private ulong written; // The marked inputs whose storage a write comes to (Reached).

    // The case in which the stated Types are read: the checked view's; none where one run checks every view (Run), so a layer of any case is one.
    private ReadOnlySpan<PairCase> StatedView => moves.ViewDependent ? cases.View : [];

    // The element of Loose, the first after the per-local markers; the first Loan's in a body without a marked input.
    private int Loose => Markers + this.body.Locals.Length;

    // The own slot of marked input k, and its spot: the first after E.
    private static int OwnOf(int k) => Escaped + 1 + k;

    // The marked inputs of the body (Run, before any element is made); more than 63 record their limit at the body and mark nothing.
    private void Inputs()
    {
        (this.carried, this.markers, this.bound) = (0, 0, this.body.Key.Kind == MirBodyKind.Fn ? types.SpecializationBound(this.body.Key.Decl) : null);
        if (this.bound is null)
        {
            return;
        }

        var locals = this.body.Locals.Length;
        MirDataflow.Grow(ref this.inputOf, locals);
        MirDataflow.Grow(ref this.markedLocals, locals + 1);
        MirDataflow.Grow(ref this.partStarts, locals + 1);
        Array.Fill(this.inputOf, -1, 0, locals);
        this.markedParts.Clear();
        for (var l = 1; l < locals && this.body.Locals[l].Kind == MirLocalKind.Arg; l++)
        {
            if (this.Stated(this.InputSlot(l)) is { } stated && !Binding.HoldsNoLoan(stated.Part))
            {
                if (this.carried == 63)
                {
                    (this.carried, this.markers) = (0, 0); // A located Unsupported_Kd past them.
                    this.Limit(this.body.Source, MirOutcome.Limit);
                    return;
                }

                (this.inputOf[l], this.partStarts[this.carried]) = (this.carried, this.markedParts.Count);
                this.markers = this.sets.Add(this.markers, Markers + l);
                this.markedParts.AddRange(this.Below(stated));
                if (stated.Other is null)
                {
                    this.markedParts.Add(stated);
                }

                this.markedLocals[this.carried++] = l;
            }
        }

        this.partStarts[this.carried] = this.markedParts.Count;
        this.markers = this.carried > 0 ? this.sets.Add(this.markers, this.Loose) : 0;
        this.Giving();
        if (this.GivesCallable())
        {
            this.Limit(this.body.Source, MirOutcome.Limit);
        }
    }

    // The result's holders: _0, the Result temps, and each temporary or immutable variable that goes whole into one and is never borrowed:
    // what its own stores give it is judged there as the result's (Given), and its move into the holder is not.
    private void Giving()
    {
        MirDataflow.Grow(ref this.giving, this.body.Locals.Length);
        MirDataflow.Grow(ref this.lentLocals, this.body.Locals.Length);
        for (var l = 0; l < this.body.Locals.Length; l++)
        {
            (this.giving[l], this.lentLocals[l]) = (l == 0 || this.body.Locals[l].Role == MirLocalRole.Result, false);
        }

        var moves = this.givingMoves;
        moves.Clear();
        foreach (ref readonly var statement in this.carried > 0 ? this.body.Statements : default)
        {
            if (statement.Kind == MirStatementKind.Assign && statement.Rvalue.Kind is not (MirRvalueKind.Use or MirRvalueKind.Aggregate) && statement.Rvalue.Place.Root >= 0)
            {
                this.lentLocals[statement.Rvalue.Place.Root] = true;
            }
            else if (statement is { Kind: MirStatementKind.Assign, Place: { Projection: 0, Root: >= 0 }, Rvalue.Kind: MirRvalueKind.Use }
                && this.body.Operands[statement.Rvalue.Start] is { Kind: not MirOperandKind.Const, Place: { Projection: 0, Root: > 0 and var from } }
                && this.body.Locals[from] is { Kind: MirLocalKind.Temp } or { Kind: MirLocalKind.Var, Mutable: false })
            {
                moves.Add((from, statement.Place.Root));
            }
        }

        for (var grew = true; grew;)
        {
            grew = false;

            // From the result back: a chain in statement order takes one round.
            for (var m = moves.Count - 1; m >= 0; m--)
            {
                if (this.giving[moves[m].To] && !this.giving[moves[m].From] && !this.lentLocals[moves[m].From])
                {
                    this.giving[moves[m].From] = grew = true;
                }
            }
        }
    }

    // An input's or the result's declared Type, as the body states it, read as the body's Places are (MirTypes.Premised), beside the original's, read
    // so by the original's own body (Binding.StatedSignature), each in the view checked.
    private StatedPart? Stated(int slot)
    {
        if (MirTypes.Premised(types, this.body, types.Signature(this.body.Key.Decl!, null, slot, out _)) is not { } type)
        {
            return null;
        }

        var other = types.StatedSignature(this.bound!.Original, slot);
        return new(types.CaseType(type, this.StatedView), 0, other is null ? null : types.CaseType(other, this.StatedView), StatedPlace.None, Lends: true);
    }

    // Whether an output states a callable that may give more than the original's statement of it lets (TyCtxt.Opens): the result, or a part of an
    // argument that the body may write through a borrow. The value's Type does not say which function it holds, so the whole specialization is
    // the located limit, wherever the value comes from.
    private bool GivesCallable()
    {
        for (var l = 0; l < this.body.Locals.Length && (l == 0 || this.body.Locals[l].Kind == MirLocalKind.Arg); l++)
        {
            if (this.Stated(l == 0 ? CallRetention.ResultOutput : this.InputSlot(l)) is not { } stated)
            {
                continue;
            }

            if (l == 0 ? this.MayOpen(stated) : types.LeavesCallable(stated, stated.Part))
            {
                return true;
            }

            foreach (var part in l == 0 ? [] : this.Below(stated))
            {
                if (types.LeavesCallable(part, stated.Part) || (part.Reads > 0 && (part.Place & StatedPlace.Writable) != 0 && this.MayOpen(part)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether a value that an output's part receives whole may bring such a callable, anywhere in it, also behind a shared layer.
    private bool MayOpen(StatedPart to)
    {
        var found = false;
        foreach (ref readonly var part in to.Other is null ? new ReadOnlySpan<StatedPart>(in to) : this.Below(to))
        {
            found |= types.LeavesCallable(part, to.Part)
                || (TyCtxt.StatesCallable(part.Part) && types.Opens(this.body.Key.Decl!, part.Part, this.bound!.Original, part.Other, []));
        }

        return found;
    }

    // The parts of a stated part's Type beside the original's statement of it (TyCtxt.StatedParts); none where the original states none.
    private StatedPart[] Below(StatedPart part) => part.Other is null ? [] : types.StatedParts(this.body.Key.Decl!, part.Part, this.bound!.Original, part.Other, this.StatedView);

    // Marked input k's parts.
    private ReadOnlySpan<StatedPart> PartsOf(int k) => CollectionsMarshal.AsSpan(this.markedParts)[this.partStarts[k]..this.partStarts[k + 1]];

    // The input slot of an Arg local, as the retention records number it.
    private int InputSlot(int local) => MirCallee.Slot(this.body.Key.Decl!, local - 1);

    // The marked inputs whose marker a set holds, a bit for each index k.
    private ulong InputMarks(int set)
    {
        var mask = 0UL;
        foreach (var element in this.carried == 0 ? default : this.sets.Elements(set))
        {
            if (element >= this.Loose)
            {
                break;
            }

            mask |= this.inputOf[element - Markers] is >= 0 and var k ? 1UL << k : 0;
        }

        return mask;
    }

    // The markers at the entry: each in its input's own slot and in those of its positions that are not exclusive.
    private void Mark(ulong[] state)
    {
        for (var k = 0; k < this.carried; k++)
        {
            var local = this.markedLocals[k];
            var marker = State(this.sets.Add(0, Markers + local), 0);
            state[OwnOf(k)] = marker;
            for (var spot = this.spotFirst[local]; spot < this.spotCount && this.spots[spot].Web == local; spot++)
            {
                if ((this.spots[spot].Kind & SpotKind.Slot) != 0)
                {
                    state[this.spots[spot].Slot] = marker;
                }
            }
        }
    }

    // What of a set enters a slot: no marker enters E, and Loose comes with one where the location joins values.
    private int Marking(int slot, int set)
    {
        if (this.carried > 0 && slot == Escaped)
        {
            return this.sets.Remove(set, this.markers);
        }

        return this.carried > 0 && this.joins && this.InputMarks(set) != 0 ? this.sets.Add(set, this.Loose) : set;
    }

    // What a call's callee gives an output, an input's storage or the result: nothing of a marked input that only those operands bring whose
    // parameters its contract, its slots abstract, does not keep there (SPEC 8.13.2); another implementation gives what the instance lets it.
    private int Handed(MirTerminator? call, in CallFlow flow, int output, int set)
    {
        var marks = this.InputMarks(set);
        if (marks == 0 || call is not { Callee: { Kind: MirCalleeKind.Fn, Symbol: { } callee } } by)
        {
            return set;
        }

        output = output < 0 ? CallRetention.ResultOutput : MirCallee.Slot(callee, output);
        for (var (operand, place) = (0, 0); operand < by.Count; operand++)
        {
            var kept = this.Kept(callee, MirCallee.Slot(callee, operand), output) != Refused;
            foreach (var node in flow.Nodes(operand))
            {
                marks &= kept && node >= 0 ? ~this.InputMarks(this.values[place]) : ulong.MaxValue;
                place++;
            }
        }

        var refused = 0;
        for (; marks != 0; marks &= marks - 1)
        {
            refused = this.sets.Add(refused, Markers + this.markedLocals[BitOperations.TrailingZeroCount(marks)]);
        }

        return this.sets.Remove(set, refused);
    }

    // The spots of a Place's positions, in `given`.
    private void SpotsOf(MirPlace place)
    {
        var map = this.Map(place);
        for (var p = types.Positions(cases.KnownTypeOf(place)).Length - 1; p >= 0; p--)
        {
            this.Give(place, map, p);
        }
    }

    // What stands at the spots in `given`, which are then none, in their webs.
    private int Brought(ulong[] state)
    {
        this.InWebs(CollectionsMarshal.AsSpan(this.given));
        var value = 0;
        foreach (var spot in this.given)
        {
            value = this.sets.Union(value, this.Held(state, spot));
        }

        this.given.Clear();
        return value;
    }

    // Adds the marked inputs whose storage a write at some spots comes to through a value: whose own slots the spots' lists have, or these lead to,
    // and whose marker the value has, for a list has what a pointer leads to at any point of its web.
    private void Reached(ulong[] state, ReadOnlySpan<int> spots, int through)
    {
        var owners = 0UL;
        var inputs = this.InputMarks(through);
        foreach (var slot in inputs != 0 ? this.sets.Elements(this.SlotSet(spots)) : default)
        {
            owners |= this.Owner(slot);
            foreach (var other in this.sets.Elements(Onward(this.Word(state, slot))))
            {
                owners |= this.Owner(other);
            }
        }

        this.written |= owners & inputs;
    }

    // The bit of the marked input whose own a slot is, else 0.
    private ulong Owner(int slot) => slot > Escaped && slot <= this.carried ? 1UL << (slot - OwnOf(0)) : 0;

    // The parts that receive what a store puts at a Place, in `receiving`: the result's, or those of the marked inputs whose storage it is. Whether
    // the value need not come there.
    private bool Receives(ulong[] state, MirPlace place)
    {
        var to = this.receiving;
        to.Clear();
        var last = this.LastDeref(this.placeSteps.Walk(place, reborrow: false, ref this.walk));
        if (last < 0)
        {
            if (this.giving[place.Root] && this.At(CallRetention.ResultOutput, place) is { } result)
            {
                to.Add((result, CallRetention.ResultOutput));
            }

            return false;
        }

        this.written = 0;
        this.Layers(place, reborrow: false);
        if (this.layers is [var layer, ..])
        {
            this.Give(layer, this.Map(layer), 0); // None of a raw one (SPEC 5).
        }

        var pointer = this.Brought(state);
        this.SpotsOf(place);
        this.InWebs(CollectionsMarshal.AsSpan(this.given));
        this.Reached(state, CollectionsMarshal.AsSpan(this.given), pointer);
        this.given.Clear();
        if (this.written != 0 && this.Named(place) is { } part)
        {
            to.Add((part, this.InputSlot(place.Root)));
            return false;
        }

        this.Reachable(this.written, cases.KnownTypeOf(place), to);
        return this.sets.Contains(pointer, this.Loose);
    }

    // Whether a Place is a whole local whose value is the result's (giving).
    private bool Gives(MirPlace place) => place is { Projection: 0, Root: >= 0 and var local } && this.giving[local];

    // In the replay, before the location changes a slot: what a statement gives the result or a marked input's storage, at the part its Place names;
    // an aggregate part by part. A move of a Result temp into _0 gives nothing new.
    private void Given(ulong[] state, MirPlace place, in MirRvalue rvalue)
    {
        if (!this.replaying || this.carried == 0 || place.IsStatic)
        {
            return;
        }

        var lent = rvalue.Kind == MirRvalueKind.Ref;
        var given = rvalue.Kind == MirRvalueKind.Use && this.body.Operands[rvalue.Start] is { Kind: not MirOperandKind.Const, Place: var moved } && this.Gives(moved);
        if ((given && this.Gives(place)) || (!lent && this.ValueOperands(rvalue) == 0))
        {
            return;
        }

        var loose = this.Receives(state, place);
        if (lent)
        {
            this.SpotsOf(rvalue.Place);
            this.Layers(rvalue.Place, reborrow: false);
            foreach (var layer in this.layers)
            {
                this.Give(layer, this.Map(layer), 0);
            }

            this.Record(this.Judge(this.Brought(state), this.receiving, loose, (this.Named(rvalue.Place), lent)));
            return;
        }

        var answer = (byte)0;
        for (var o = 0; o < this.ValueOperands(rvalue) && this.receiving.Count > 0; o++)
        {
            if (this.body.Operands[rvalue.Start + o] is not { Kind: not MirOperandKind.Const, Place: var source })
            {
                continue;
            }

            this.receivingBuilt.Clear();
            foreach (var (whole, output) in this.receiving)
            {
                this.receivingBuilt.Add((rvalue.Kind == MirRvalueKind.Aggregate ? this.BuiltPart(whole, rvalue, o) : whole, output));
            }

            this.SpotsOf(source);
            StatedPart? named = rvalue.Kind is MirRvalueKind.Use or MirRvalueKind.Aggregate ? this.Named(source) : null;
            answer |= this.Judge(this.Brought(state), this.receivingBuilt, loose, (named, lent));
        }

        this.Record(answer);
    }

    // The same of what a call gives, by position.
    private void Given(ulong[] state, MirPlace place, ReadOnlySpan<int> results)
    {
        var value = 0;
        foreach (var result in this.replaying && !place.IsStatic ? results : default)
        {
            value = this.sets.Union(value, result);
        }

        if (this.InputMarks(value) != 0)
        {
            this.Receives(state, place);
            this.Record(this.Judge(value, this.receiving, loose: true, default));
        }
    }

    // In the replay, what a call's callee or a `drop` leaves in the storage behind an input (Reached), a marked input's, an operand's or a local's
    // that leads there.
    private void Delivered(MirTerminator? call, int input, int value)
    {
        if (this.replaying && this.InputMarks(value) != 0)
        {
            BoundType? receiving = call is { } by && input < by.Count && cases.KnownTypeOf(this.body.Operands[by.Start + input]) is { Kind: BoundTypeKind.Semantics, Components: [var to, ..] } ? to : null;
            this.receiving.Clear();
            this.Reachable(this.written, receiving, this.receiving);
            this.Record(this.Judge(value, this.receiving, loose: true, default));
        }
    }

    // The part that a Place's steps name in a marked input's storage, or in what it refers to: of a parameter the body never assigns.
    private StatedPart? Named(MirPlace place)
        => place.Root >= 0 && this.inputOf[place.Root] >= 0 && !this.body.Locals[place.Root].Mutable ? this.At(this.InputSlot(place.Root), place) : null;

    // The part of an input's or the result's declared Type that a Place's steps name.
    private StatedPart? At(int slot, MirPlace place)
    {
        var part = this.Stated(slot);
        var count = this.placeSteps.Walk(place, reborrow: false, ref this.walk);
        for (var i = 0; i < count && part is { } above; i++)
        {
            part = this.Step(above, this.walk[i].Kind, this.walk[i].Arg);
        }

        return part;
    }

    // The parts of the marked inputs' storage that a write through a reference may reach: the writable ones of the Type written; any where the
    // stated parts list none (a part past Parts' bound).
    private void Reachable(ulong inputs, BoundType? type, List<(StatedPart Part, int Output)> to)
    {
        for (var mask = inputs; mask != 0; mask &= mask - 1)
        {
            var k = BitOperations.TrailingZeroCount(mask);
            foreach (var part in this.PartsOf(k))
            {
                if (part.Reads > 0 && (type is null || ((part.Place & StatedPlace.Writable) != 0 && ReferenceEquals(types.Erase(type), types.Erase(part.Part)))))
                {
                    to.Add((part, this.InputSlot(this.markedLocals[k])));
                }
            }
        }

        if (to.Count == 0 && type is not null)
        {
            this.Reachable(inputs, null, to);
        }
    }

    // A Place step below a part: of the instance, and of the original's statement as Binding publishes it (Stated, StatedParts: read with its
    // premises), projected; below a slot that no premise identifies, the slot itself (Inside).
    private StatedPart Step(StatedPart part, MirProjectionKind kind, int arg)
    {
        var below = kind is MirProjectionKind.Index ? Element(part.Part) : this.body.ProjectedType(types, part.Part, kind, arg) ?? Element(part.Part);
        if (below is null || part.Other is null)
        {
            return new(below ?? part.Part, 0, null, part.Place, part.Lends);
        }

        if (part.Other.IsAbstract || (part.Place & StatedPlace.Inside) != 0)
        {
            return new(below, 0, part.Other, part.Place | StatedPlace.Inside, part.Lends);
        }

        return new(below, 0, kind is MirProjectionKind.Index ? Element(part.Other) : this.body.ProjectedType(types, part.Other, kind, arg) ?? Element(part.Other), part.Place, part.Lends);

        static BoundType? Element(BoundType type) => type.Kind is BoundTypeKind.Array or BoundTypeKind.FixedArray or BoundTypeKind.Slice ? type.Components[0] : null;
    }

    // The part of a Tuple, a Closure, a fixed array or Array, an enum's Case or a struct that an aggregate's operand is.
    private StatedPart BuiltPart(StatedPart part, in MirRvalue rvalue, int operand) => (MirAggregateKind)rvalue.Op switch
    {
        MirAggregateKind.Tuple => this.Step(part, MirProjectionKind.Field, operand),
        MirAggregateKind.Adt when AdtDef.IsEnum(part.Part) => this.Step(this.Step(part, MirProjectionKind.Downcast, rvalue.Arg), MirProjectionKind.Field, operand),
        MirAggregateKind.Adt when AdtDef.Base(types, part.Part) is null => this.Step(part, MirProjectionKind.Field, operand),
        MirAggregateKind.FixedArray or MirAggregateKind.Array or MirAggregateKind.Fill => this.Step(part, MirProjectionKind.Index, 0),
        _ => part with { Other = null },
    };

    // What may go where, of every input a value's markers name: Permitted, Refused or both. `source`: the part, or the part a borrow is formed at
    // (`lent`), where the value's own Place names it.
    private byte Judge(int value, List<(StatedPart Part, int Output)> to, bool loose, (StatedPart? Part, bool Lent) source)
    {
        var answer = (byte)0;
        loose |= this.carried > 0 && this.sets.Contains(value, this.Loose);
        for (var mask = this.InputMarks(value); mask != 0; mask &= mask - 1)
        {
            var k = BitOperations.TrailingZeroCount(mask);
            var fit = (byte)0;
            foreach (var (part, output) in to)
            {
                fit |= this.Fit(k, part, output, loose, source);
            }

            answer |= fit == Refused && !loose ? Violating : fit;
        }

        return answer;
    }

    private void Record(byte answer)
    {
        var subject = this.body.Subject(this.Source(this.planLocation));
        if ((answer & Violating) != 0)
        {
            this.AddProblem(DiagnosticCode.IncompatibleContractImplementation_Kd, OwnershipRequirement.SpecializationBound, subject, default);
        }
        else if ((answer & Refused) != 0)
        {
            this.Limit(subject, this.BoundState == FlowState.Deep ? MirOutcome.Deep : MirOutcome.Limit); // The depth limit's own record (R7-M306).
        }
    }

    // Whether the part `to` may keep something of marked input k that has its Type: the value itself where it is certain, else whatever of k
    // may lie in a part of it.
    private byte Fit(int k, StatedPart to, int output, bool loose, (StatedPart? Part, bool Lent) source)
    {
        if (Binding.HoldsNoLoan(to.Part))
        {
            return Permitted; // SPEC 15.2.3.
        }

        var answer = !loose && source.Part is { } named ? (byte)types.Keeps(this.bound!, named, source.Lent, to) : (byte)0;
        answer = answer != 0 || (loose && to.Other is not null) ? answer : this.Asked(k, to);
        foreach (var leaf in answer != 0 ? [] : this.Below(to))
        {
            answer |= Binding.HoldsNoLoan(leaf.Part) ? (byte)0 : this.Asked(k, leaf with { Place = leaf.Place | (to.Place & StatedPlace.Inside) });
        }

        if ((answer & Permitted) != 0)
        {
            return answer;
        }

        // Where no part has the Type, the value is another input's, unless a part may convert to it.
        if (answer == 0 && loose && !this.Converts(k, to.Part))
        {
            return Permitted;
        }

        // A part of k converts, or none may go there. The record is no leave for it, even where it holds k there: by another part of the output, or
        // by a callable that the contract hands, whose result A5 cannot tell from k's own value in one holder. A record that decides nothing
        // (a limit, a pair, a read's content) leaves it open.
        var kept = this.Holding(k, output);
        return kept == Undecided || (answer == 0 && kept == Permitted) ? Undecided : Refused;
    }

    // Whether a part of marked input k, or a borrow formed through it, may become a value of a Type by any conversion: unless Binding refuses
    // it (Decided: past a limit, it may).
    private bool Converts(int k, BoundType to)
    {
        foreach (var part in this.PartsOf(k))
        {
            if (types.Converts(part.Part, lent: false, to, this.StatedView) != StatedFit.Refused || (part.Reads > 0 && types.Converts(part.Part, lent: true, to, this.StatedView) != StatedFit.Refused))
            {
                return true;
            }
        }

        return false;
    }

    private byte Holding(int k, int output) => this.Kept(this.bound!.Original, this.InputSlot(this.markedLocals[k]), output);

    // Every part of marked input k, and every borrow formed through it, of the part's instance Type.
    private byte Asked(int k, StatedPart to)
    {
        var answer = (byte)0;
        foreach (var part in this.PartsOf(k))
        {
            for (var lent = 0; lent < (part.Reads > 0 ? 2 : 1); lent++)
            {
                answer |= (byte)types.Keeps(this.bound!, part, lent == 1, to);
            }
        }

        return answer;
    }
}
