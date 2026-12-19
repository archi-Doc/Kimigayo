// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Mir;

// A5's input markers (SPEC 8.13.2 as the owner's O-894 (B), O-917 (A), O-926 (K) and O-932 (a) revise it, 15.6.4): a verified specialization's
// body gives a part of its result, or of storage it writes, only what its original's contract, its slots abstract, lets that part keep.
// - Responsibility: per body with a bound, the marked inputs (every input whose Type can carry a Loan), each with ι, its own value's marker,
//   the per-local role table's row Marker.Input planted at the entry (Initial), and θ, what a read through it carries, an element of the θ
//   block after the per-local markers (MirBorrows.cs' carried; Through; MirBorrows.Reach's Content and Chain); and Loose, the block's last
//   element: the value may be another than the one a marker names, as it was read from a part of a local, built, or given by a call
//   (Loosened). A read of a Place whose case Type holds no Loan keeps no marker (Formed). A holder's markers say which arguments it may carry
//   something of, never which part: the value's Type picks the parts (Fit).
// - Checks, in the replay, where the value is given: a store into a result holder (Giving) or through a reference that a marked input's
//   marker names (Given), an aggregate part by part; a call's or destruction's delivery (Delivered), also into storage that a local's
//   references name. Each marked input's parts of the value's Type are asked of the part that receives it, by the Types that the original
//   states, both read in the view checked (StatedView; SPEC 8.15.2: an owned `s/T` has no layer to store through; TyCtxt.Keeps, Binding's one
//   answer for every key under which the specialization may run). The original's record gives no leave; where it decides nothing, the limit.
// - Records: every part refused and the value certain, IncompatibleContractImplementation_Kd (Ownership.SpecializationBound) at the store or
//   call; some part refused, the located Unsupported_Kd there: the body may be right, and A5 cannot tell two arguments of one holder apart.
// - Invariants: a body without a bound has no marker and no θ element (carried 0): its run is the run without this rule.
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
    private int[] inputOf = []; // By local: its marked input's index k in the θ block, else -1 (Marker.Input).
    private int[] markedLocals = []; // By index k: the marked input's local.
    private bool[] giving = []; // By local: whether what it is given is the result's (Giving).
    private bool[] lentLocals = []; // By local: whether an rvalue other than a use or an aggregate reads it (Giving).
    private SpecializationBound? bound; // The body's bound, null for a body with no marker.

    // The case in which the stated Types are read: the checked view's; none where one run checks every view (Run), so a layer of any case is one.
    private ReadOnlySpan<PairCase> StatedView => moves.ViewDependent ? cases.View : [];

    // The marked inputs of the body (Run, before any element is made); more than 63 record their limit at the body and mark nothing.
    private void Inputs()
    {
        (this.carried, this.bound) = (0, this.body.Key.Kind == MirBodyKind.Fn ? types.SpecializationBound(this.body.Key.Decl) : null);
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
                    this.carried = 0; // The masks hold 63 inputs and Loose: a located Unsupported_Kd past them.
                    this.Limit(this.body.Source, MirOutcome.Limit);
                    return;
                }

                (this.inputOf[l], this.partStarts[this.carried]) = (this.carried, this.markedParts.Count);
                this.markedParts.AddRange(this.Below(stated));
                if (stated.Other is null)
                {
                    this.markedParts.Add(stated);
                }

                this.markedLocals[this.carried++] = l;
            }
        }

        (this.markedLocals[this.carried], this.partStarts[this.carried]) = (0, this.markedParts.Count); // Loose, which marks no local.
        this.carried += this.carried > 0 ? 1 : 0;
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

    // An input's or the result's declared Type, as the body states it beside the original's, read with the original's premises (Binding), each in
    // the view checked.
    private StatedPart? Stated(int slot)
    {
        if (types.Signature(this.body.Key.Decl!, null, slot, out _) is not { } type)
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

    // θ_k's element; θ_carried's is the first past the block (MirBorrows.Causes' Endable).
    private int Theta(int k) => Markers + this.body.Locals.Length + k;

    // The marked inputs whose ι or θ a set holds, a bit per index k, Loose's the last; none without a θ block.
    private ulong InputMarks(int set)
    {
        var mask = 0UL;
        foreach (var element in this.carried == 0 ? default : this.sets.Elements(set))
        {
            if (element >= this.Theta(0))
            {
                if (element >= this.Endable)
                {
                    break;
                }

                mask |= 1UL << (element - this.Theta(0));
            }
            else if (element >= Markers && this.inputOf[element - Markers] is >= 0 and var k)
            {
                mask |= 1UL << k;
            }
        }

        return mask;
    }

    // θ of a set (SPEC 15.6.4's "what a read through the argument carries"): θ_k for each ι_k or θ_k it holds.
    private int Through(int set)
    {
        var through = 0;
        for (var mask = this.InputMarks(set); mask != 0; mask &= mask - 1)
        {
            through = this.sets.Add(through, this.Theta(BitOperations.TrailingZeroCount(mask)));
        }

        return through;
    }

    // A value that may be another than the one its markers name.
    private int Loosened(int value) => this.InputMarks(value) == 0 ? value : this.sets.Add(value, this.Theta(this.carried - 1));

    // What a store through a pointer leaves in a holder. In storage that a marked input reaches, a value's markers end: Given and Delivered
    // judge it against the part that receives it, so a read there carries what that part is stated to hold, the input's own θ.
    private int Landed(int target, int pointer, int value) => target == Escaped && this.InputMarks(pointer) != 0 ? this.Unmarked(value) : value;

    // What a call puts into an output of an argument's: nothing of a marked input where the contract of the function it names, its slots
    // abstract, keeps none of the argument there (SPEC 8.13.2); any other implementation gives what the instance lets it.
    private int Handed(in MirTerminator call, int position, int output, int value)
        => this.InputMarks(value) != 0 && call.Callee is { Kind: MirCalleeKind.Fn, Symbol: { } callee } && position < call.Count
            && this.Kept(types.OwnRetains(callee), callee, MirCallee.Slot(callee, position), output) == Refused ? this.Unmarked(value) : value;

    // How a declared contract's record keeps an input at an output: Permitted as a value, Refused nowhere; both where it depends on a pair or
    // a limit, or is what a read through the input carries, which the record does not tell from an Origin alone.
    private byte Kept(CallRetention record, BindingSymbol function, int input, int output)
    {
        var (kinds, paired) = record.IsLimit || record.IsDeep ? (RetentionKind.None, true) : record.At(input, output);
        var read = (kinds & RetentionKind.Content) != 0 && !(types.StatedSignature(function, input) is { Kind: BoundTypeKind.Semantics, Components: [var to, ..] } && Binding.HoldsNoLoan(to));
        if ((kinds & (RetentionKind.Value | RetentionKind.Chain)) != 0)
        {
            return Permitted;
        }

        return paired || read ? Undecided : Refused;
    }

    // Whether a Place is a part of a local's storage or of what the local refers to: not of a parameter the body never assigns, whose markers
    // name it alone (a store into what it refers to loosens E).
    private bool Parted(MirPlace place)
    {
        var parted = false;
        for (var at = place.Projection; at != 0; at = this.body.Projections[at].Prefix)
        {
            parted |= this.body.Projections[at].Kind is not (MirProjectionKind.Deref or MirProjectionKind.PairLayer);
        }

        return parted && !(place.Root >= 0 && this.body.Locals[place.Root] is { Kind: MirLocalKind.Arg, Mutable: false });
    }

    // A Place read's value (MirBorrows.Values' Read): one whose case Type holds no Loan (Holds, Deep counting) carries no input (SPEC
    // 15.2.3), so every marker it holds is removed, read from the value's own elements: a read costs the value, not the block.
    private int Formed(MirPlace place, int value)
    {
        if (this.carried == 0 || this.Holds(cases.TypeOf(place), out _))
        {
            return this.carried > 0 && this.Parted(place) ? this.Loosened(value) : value;
        }

        return this.Unmarked(value);
    }

    private int Unmarked(int value)
    {
        var markers = 0;
        for (var mask = this.InputMarks(value); mask != 0; mask &= mask - 1)
        {
            var k = BitOperations.TrailingZeroCount(mask);
            markers = this.sets.Add(this.sets.Add(markers, Markers + this.markedLocals[k]), this.Theta(k));
        }

        return this.sets.Remove(value, markers);
    }

    // In the replay, what a statement or a call's result gives the result or an argument's storage, at the part its Place names; an aggregate
    // part by part. A move of a Result temp into _0 gives nothing new.
    private void Given(ulong[] state, MirPlace place, int value, MirRvalue? from)
    {
        if (!this.replaying || this.carried == 0 || place.Root < 0)
        {
            return;
        }

        var giving = place.Projection == 0 && this.giving[place.Root];
        if (giving && from is { Kind: MirRvalueKind.Use, Start: var start } && this.body.Operands[start] is { Kind: not MirOperandKind.Const, Place: { Projection: 0, Root: >= 0 and var moved } } && this.giving[moved])
        {
            return;
        }

        var (_, last, pointer) = this.WriteTargets(state, place);
        var to = this.receiving;
        to.Clear();
        StatedPart? named = null;
        if (last < 0 && this.giving[place.Root])
        {
            named = this.At(CallRetention.ResultOutput, place);
        }
        else if (last >= 0 && pointer != 0)
        {
            named = this.Named(place);
        }

        if (named is { } part)
        {
            to.Add((part, last < 0 ? CallRetention.ResultOutput : this.InputSlot(place.Root)));
        }
        else if (last >= 0)
        {
            this.Reachable(pointer, cases.KnownTypeOf(place), to); // Nothing through a raw pointer (SPEC 5).
        }

        var loose = named is null && this.IsLoose(pointer);
        if (from is not { Kind: MirRvalueKind.Aggregate } built)
        {
            StatedPart? source = from switch
            {
                { Kind: MirRvalueKind.Ref } borrow => this.Named(borrow.Place),
                { Kind: MirRvalueKind.Use } use => this.Named(this.body.Operands[use.Start].Place),
                _ => null,
            };
            this.Record(this.Judge(value, to, loose, (source, from is { Kind: MirRvalueKind.Ref })));
            return;
        }

        var answer = (byte)0;
        for (var o = 0; o < built.Count; o++)
        {
            this.receivingBuilt.Clear();
            foreach (var (whole, output) in to)
            {
                this.receivingBuilt.Add((this.BuiltPart(whole, built, o), output));
            }

            answer |= this.Judge(this.Operand(state, built.Start + o), this.receivingBuilt, loose, (this.Named(this.body.Operands[built.Start + o].Place), false));
        }

        this.Record(answer);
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

    // In the replay, what a call or destruction puts into the storage that an argument names: an input's, or, where it names a local's alone,
    // that of every input the local's references carry (a Closure's captured output).
    private void Delivered(ulong[] state, int through, int value, BoundType? receiving, bool escaped)
    {
        if (!this.replaying || this.InputMarks(value) == 0)
        {
            return;
        }

        var to = this.receiving;
        to.Clear();
        this.Reachable(through, receiving, to);
        if (escaped && to.Count == 0)
        {
            this.Reachable(this.Chain(state, through), null, to);
        }

        this.Record(this.Judge(value, to, loose: true, default));
    }

    // The parts of the marked inputs' storage that a write through a reference may reach: the writable ones of the Type written; any where the
    // stated parts list none (a part past Parts' bound).
    private void Reachable(int pointer, BoundType? type, List<(StatedPart Part, int Output)> to)
    {
        for (var mask = this.InputMarks(pointer) & ~(1UL << (this.carried - 1)); mask != 0; mask &= mask - 1)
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
            this.Reachable(pointer, null, to);
        }
    }

    private bool IsLoose(int set) => this.sets.Contains(set, this.Theta(this.carried - 1));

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
        var mask = this.InputMarks(value);
        loose |= mask >> (this.carried - 1) != 0;
        for (mask &= ~(1UL << (this.carried - 1)); mask != 0; mask &= mask - 1)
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
            // The original's contract past the depth limit decides nothing here (DECISIONS R7-M306): that limit's own record.
            this.Limit(subject, this.bound!.Abstract is { IsUnsupported: false, IsLimit: true } or { IsDeep: true } ? MirOutcome.Deep : MirOutcome.Limit);
        }
    }

    // Whether the part `to` may keep something of marked input k that has its Type: the value itself where it is certain, else whatever of k
    // may lie in a part of it.
    private byte Fit(int k, StatedPart to, int output, bool loose, (StatedPart? Part, bool Lent) source)
    {
        if (Binding.HoldsNoLoan(to.Part))
        {
            return Permitted; // SPEC 15.2.3; a mark here is one that Formed's walk kept past its depth.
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

    private byte Holding(int k, int output) => this.Kept(this.bound!.Abstract, this.bound.Original, this.InputSlot(this.markedLocals[k]), output);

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
