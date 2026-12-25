// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The Origin part of the Type relation (SPEC 8.1.2, 15.6.1): the common Type of a place's parts (PlaceCommonType, StatedPlaceType), the
// solution of a function reference's slots over their bindings and what its Constraints read (OwnPlaceType, ReferenceSlots), the common supertype of two Types that
// differ only in Origins (CommonOriginType) and the one decision on the outer Origins of a fit (FitOuterOrigins).
// Contract (PLAN G1379): the place's common Type is decided here once; its readers (the array, Dictionary and element hole places, a
// waiting part's default) record its failure at the part and fit each part to it, and none decides an Origin of it. Only Origins are
// met: no Core conversion or common base search is introduced, and the walk forms no relation and no record.
public sealed partial class Binding
{
    // SPEC 15.3.6: a column's order: equalities, upper bounds, lower bounds, and in each row CompareOrigins, so what is formed over it is a function of the set.
    private static readonly Comparison<(BoundOrigin Origin, OriginVariance At, bool Every)> ColumnOrder =
        static (a, b) => a.At == b.At ? CompareOrigins(a.Origin, b.Origin) : a.At == OriginVariance.Invariant ? -1 : b.At == OriginVariance.Invariant ? 1 : a.At.CompareTo(b.At);

    private readonly List<(BoundType Type, OriginVariance At)> columnTypes = new(); // OwnPlaceType's bindings of a part, a range per part.

    // OwnPlaceOrigin's and ReferenceSlots' entries, a range per question; `Every` false: an Origin of some Semantics cases alone (BoundValue).
    private readonly List<(BoundOrigin Origin, OriginVariance At, bool Every)> columnWork = new();

    private readonly List<BoundOrigin> columnNames = new(); // ReferenceSlots.Named's Origins, a range per candidate.

    // SPEC 4.3.1 Places, 14.9.2 step 2, 10.8, 15.3.6: the common Type of two parts whose structural parts agree. Its Origins are the place's
    // variables, each taking its candidate: the meet of the parts' Origins at a covariant position and at an invariant one (a bound a
    // part's fit gives is no proven equality, so the invariant variable takes the covariant candidate), where a part's own region is that
    // variable itself (PlaceCandidate); differing raw Origins stay unstated (5.7). The polarity is the canonical table's (ComposeVariance,
    // ComponentVariance, OriginArgumentVariance), entered covariant. It forms no relation: each part's use-site fit to the result does,
    // which its reader runs (FitsValueAt, RequireAtPosition).
    // A failure is the only record of a failed place: Shape for a structural difference (a presence difference FitOuterOrigins finds
    // included), Limit for a contravariant position whose Origins differ, whose candidate (a lower bound proven to outlive the others) this
    // search does not form: the located Unsupported_Kd until the place forms it (PLAN's contravariant-candidate row, from G1379).
    internal BoundType? PlaceCommonType(BoundType left, BoundType right, PlaceSite site, out ComparisonFailure failure)
        => this.PlaceCommonType([left, right], site, out failure);

    // SPEC 15.6.1: a common supertype of two Types that differ only in Origins, for a reader that needs one both fit (an equality's
    // operands): the place's common Type, which both must fit, judged once at its root, so an
    // invariant difference fails unless the premises prove its Origins equal.
    internal BoundType? CommonOriginType(BoundType left, BoundType right, QuerySite site, out ComparisonFailure failure)
    {
        var result = this.PlaceCommonType(left, right, site, out failure);
        if (result is null || (this.IsSubtype(left, result) && this.IsSubtype(right, result)))
        {
            return result;
        }

        failure = new(ComparisonFailureKind.Position, right.Origin, result.Origin, false, default);
        return null;
    }

    // How a fit treats the outer Origins of two Types of one shape (FitOuterOrigins).
    private enum OuterOriginFit : byte
    {
        // Nothing to relate: equal Origins, a slot that no admitted case stores, or an unformed pair layer.
        None,

        // `longer` outlives `shorter` in the pair slot's Semantics cases.
        Relation,

        // A difference in presence that no relation explains.
        Mismatch,
    }

    // SPEC 15.6.5: a pair layer's slot exists only in its binder's borrow cases, whose premises the relation may use; every caller
    // states the comparison the relation belongs to (PairSlotCondition), `default` outside any comparison. Null (SPEC 8.1.2, PLAN G2454):
    // no admitted case has the slot, so it gives no bound (PairSlotCondition's null, the one fact; None is every case).
    private static BorrowPattern? SlotCondition(BoundType actual, Binding? binding, Koto? use, in CallableInstance comparison)
    {
        if (binding is null || use is null || !actual.ContainsPairLayer)
        {
            return BorrowPattern.None;
        }

        var at = new UseScope(use);
        return binding.PairSlotCondition(actual, ref at, comparison) is { } condition ? RequiredCondition(condition) : null;
    }

    // The outer Origin that a Type states: a raw one of a pointer (SPEC 5.7).
    private static BoundOrigin? StatedOuter(BoundType type) => type.IsPointer ? type.RawOrigin : type.Origin;

    // SPEC 8.1.2: a pair's conditional outer Origin participates only in admitted borrow cases. Internal Origins remain checked.
    private bool InactiveOuterOrigin(BoundType type, Binding? binding, Koto? use, QuerySite site, in CallableInstance comparison)
    {
        if (!TryAdaptationSelector(type, out var whole) || type.Symbol is not { } selector)
        {
            return false;
        }

        binding ??= this;
        var scope = AdmittedScope(selector, binding.RelationScope(use, comparison));
        // An owner application preserves the target's borrow Origin, not the application's conditional slot.
        var semantics = type.Kind == BoundTypeKind.SemanticsAdaptation ? binding.ResultSemantics(type, scope, site)
            : binding.AdmittedSemantics(whole, scope);
        return (semantics & SemanticsMask.Borrow) == 0;
    }

    // SPEC 8.1.2, 15.6.1: the outer Origins of a fit's two Types of one shape, and the two ends of its relation (`longer` outlives
    // `shorter`; none unless Relation). Two written Origins relate. Two pair layers of one binder relate their slots, the implicit `o` of
    // an original `s/T` included, so the original `W` fits `s/T during a` when `o` outlives `a`. A pair layer that stores no slot although
    // a borrow case is admitted is unformed: its formation failure is recorded where it is declared, so the fit derives from that failure
    // instead of adding a mismatch. Any other difference in presence is structural. SPEC 5.7: a raw layer states no Origin and the owning
    // mark is its position's, so two raw layers relate none (their `Origin` is null).
    // It reads this Binding's premises, the binder's, whether or not the walk asking has a premises reader (PLAN G758).
    // RelationWalk (CheckTypeUse's, JudgeCallFit's) and a place (PlaceOuterOrigin) share this one decision; each states the comparison
    // its relation belongs to (InactiveOuterOrigin), `default` outside any comparison. It is pure.
    private (OuterOriginFit Fit, BoundOrigin Longer, BoundOrigin Shorter) FitOuterOrigins(
        BoundType actual, BoundType expected, Koto? use, QuerySite site, in CallableInstance comparison)
    {
        if (ReferenceEquals(actual.Origin, expected.Origin) || this.InactiveOuterOrigin(actual, this, use, site, comparison))
        {
            return (OuterOriginFit.None, null!, null!);
        }

        if (actual.Origin is { } a && expected.Origin is { } b)
        {
            return (OuterOriginFit.Relation, a, b);
        }

        if (!TryPairLayer(actual, out _, out _) || actual.Symbol is null)
        {
            return (OuterOriginFit.Mismatch, null!, null!);
        }

        // As InactiveOuterOrigin: `o` is the binder's (PairOuterOrigin), interned when its binder was bound, so a walk after publication
        // reads the atom and adds none.
        return this.OuterOrigin(actual) is { } slot && this.OuterOrigin(expected) is { } other ? (OuterOriginFit.Relation, slot, other) : (OuterOriginFit.None, null!, null!);
    }

    // SPEC 4.3.1, 15.3.6 (PLAN G1379, B's ruling 1): the place's Type at an expected element Type: the parts' common Type `common`, whose
    // Origin at each position `expected` states is that stated Origin, fixed (only a variable takes a candidate); an omitted one, a
    // variable, keeps the meet. A node `expected` does not share (another kind, arity or binder, as an adapted part's) states none.
    private BoundType StatedPlaceType(BoundType common, BoundType expected)
    {
        if (!expected.CarriesOrigin || common.Kind != expected.Kind || common.Symbol != expected.Symbol || !ReferenceEquals(common.Binder, expected.Binder) ||
            common.Components.Count != expected.Components.Count || common.OriginArguments.Count != expected.OriginArguments.Count)
        {
            return common;
        }

        var (commonParts, expectedParts) = (this.PartsOf(common), this.PartsOf(expected));
        var components = this.RentTypes(commonParts.Types.Count);
        var origins = this.originScratch.Rent(commonParts.Origins.Count);
        try
        {
            for (var i = 0; i < commonParts.Types.Count; i++)
            {
                components[i] = this.StatedPlaceType(commonParts.Types[i], expectedParts.Types[i]);
            }

            for (var i = 0; i < commonParts.Origins.Count; i++)
            {
                origins[i] = Stated(expectedParts.Origins[i]) ?? commonParts.Origins[i];
            }

            return this.RebuildParts(common, this.types.Rebuild(common, components.AsSpan(0, common.Components.Count), Stated(expected.Origin) ?? common.Origin, origins.AsSpan(0, common.OriginArguments.Count)), components.AsSpan(0, commonParts.Types.Count), origins.AsSpan(0, commonParts.Origins.Count));
        }
        finally
        {
            this.originScratch.Return(origins, clearArray: true);
            this.typeScratch.Return(components, clearArray: true);
        }

        static BoundOrigin? Stated(BoundOrigin? origin) => OmittedOrigin(origin) ? null : origin;
    }

    // SPEC 10.8, 15.3.6 (PLAN G379 (b)): the Type of a function reference's slot over its bindings, columnTypes from `start`, each at its polarity, as the
    // contract reads it (Place) and as the Constraints do (Read). They agree in structure with the first, and each Origin position takes the two over its column
    // (OwnPlaceOrigin). Function Types quantify the same inputs (SPEC 15.3.4), so each is read with the first one's. A raw layer is the one they all state
    // (SPEC 5.7, over the layer that states none: PairBinding). A part with an open slot in some binding is the first one's, and one that every binding
    // has is its own place, read once for each variance (ReferenceSlots.Part). The range leaves the list.
    private (BoundType Place, BoundType Read) OwnPlaceType(int start, Koto use, ref ReferenceSlots slots)
    {
        var (column, end) = (this.columnTypes, this.columnTypes.Count);
        var (own, at) = column[start];
        var (settled, open) = (true, own.ContainsOpenSlot);
        for (var i = start + 1; i < end; i++)
        {
            var (type, variance) = column[i];
            at = at == variance ? at : OriginVariance.Invariant;
            if (!ReferenceEquals(type, own))
            {
                type = own is { Kind: BoundTypeKind.Function, Binder: { } inputs } && type.Binder is not null ? this.RestatedSignature(type, inputs, 0) : type;
                (column[i], settled, open) = ((type, variance), false, open || type.ContainsOpenSlot);
            }
        }

        if (settled || open)
        {
            column.RemoveRange(start, end - start);
            return (own, slots.Part(own, at));
        }

        var from = this.columnWork.Count;
        var (outer, value) = (own.Origin, own.Origin);
        if (this.OuterOrigin(own) is { } slot)
        {
            for (var i = start; i < end; i++)
            {
                var (fit, _, other) = this.FitOuterOrigins(own, column[i].Type, null, use, default);
                if (fit == OuterOriginFit.Relation || ReferenceEquals(own.Origin, column[i].Type.Origin))
                {
                    this.columnWork.Add((fit == OuterOriginFit.Relation ? other : slot, column[i].At, true));
                }
            }

            (outer, value) = this.OwnPlaceOrigin(from, ref slots);
            (outer, value) = (ReferenceEquals(outer, slot) ? own.Origin : outer, ReferenceEquals(value, slot) ? own.Origin : value);
        }
        else if (own.IsPointer)
        {
            outer = StatedOuter(own);
            for (var i = start + 1; i < end; i++)
            {
                outer = ReferenceEquals(outer, StatedOuter(column[i].Type)) ? outer : null;
            }

            value = outer;
        }

        var parts = this.PartsOf(own);
        var (places, reads) = (this.RentTypes(parts.Types.Count), this.RentTypes(parts.Types.Count));
        var (origins, values) = (this.originScratch.Rent(parts.Origins.Count), this.originScratch.Rent(parts.Origins.Count));
        try
        {
            for (var i = 0; i < parts.Types.Count; i++)
            {
                var variance = this.PartVariance(own, i, this, null, default);
                for (var k = start; k < end; k++)
                {
                    column.Add((this.PartsOf(column[k].Type).Types[i], ComposeVariance(column[k].At, variance)));
                }

                (places[i], reads[i]) = this.OwnPlaceType(end, use, ref slots);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                var variance = this.OriginArgumentVariance(own, i);
                for (var k = start; k < end; k++)
                {
                    this.columnWork.Add((this.PartsOf(column[k].Type).Origins[i], ComposeVariance(column[k].At, variance), true));
                }

                (origins[i], values[i]) = this.OwnPlaceOrigin(from, ref slots);
            }

            return (Rebuilt(places, outer, origins), Rebuilt(reads, value, values));
        }
        finally
        {
            column.RemoveRange(start, end - start);
            this.originScratch.Return(values, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
            this.typeScratch.Return(reads, clearArray: true);
            this.typeScratch.Return(places, clearArray: true);
        }

        BoundType Rebuilt(BoundType[] types, BoundOrigin? origin, BoundOrigin[] arguments)
            => this.RebuildParts(own, this.types.Rebuild(this.types.PairBinding(own), types.AsSpan(0, own.Components.Count), origin, arguments.AsSpan(0, own.OriginArguments.Count)), types.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count));
    }

    // SPEC 15.3.6: OwnPlaceType's Origin at one position, over columnWork from `start`: what the bindings have there, each at its variance; a function of the set
    // (ColumnOrder). Place, for the contract, which asks every binding against it by S's own conditions too: a name of the first row that has one, no region of the
    // body where another name stands (PlaceVariable), the lower bounds' meet where none outlives every other. Read, for the Constraints, by the use's premises alone: ReferenceSlots.Read. `Differs`: the
    // strongest row, in OriginVariance's order, whose names the place leaves apart. The range leaves the list.
    private (BoundOrigin Place, BoundOrigin Read) OwnPlaceOrigin(int start, ref ReferenceSlots slots)
    {
        var (column, row, named) = (this.columnWork, start, false);
        CollectionsMarshal.AsSpan(column)[start..].Sort(ColumnOrder);
        for (var i = column.Count - 1; i > start; i--)
        {
            if (column[i] == column[i - 1])
            {
                column.RemoveAt(i);
            }
        }

        var (end, at) = (column.Count, column[start].At);
        for (; row < end && column[row].At == at; row++)
        {
            named |= at != OriginVariance.Covariant && !this.PlaceVariable(column[row].Origin, slots.Body);
        }

        for (var i = start; i < row; i++)
        {
            if (!named || !this.PlaceVariable(column[i].Origin, slots.Body))
            {
                column.Add(column[i]);
            }
        }

        var (place, one) = this.RowOrigin(end, at, ref slots, slots.Contract);
        place = at == OriginVariance.Contravariant && !one ? this.RowOrigin(end, OriginVariance.Covariant, ref slots, slots.Contract).Best : place;
        column.RemoveRange(end, column.Count - end);
        for (var i = start; at == OriginVariance.Invariant && row - start > 1 && slots.Supposes() && i < row; i++)
        {
            // Where S supposes what the use does not prove, the bindings may be apart at the use, and the place, over which the environment of the Item is judged (SPEC
            // 7.7.4) and an open candidate's Constraints are, is their meet: it is Owned only where each of them is, and one Origin with another only where each of them is.
            place = this.Meet(place!, column[i].Origin);
        }

        var apart = at == OriginVariance.Invariant ? named && !one : at == OriginVariance.Covariant && row - start > 1;
        for (var i = start; at == OriginVariance.Contravariant && !apart && i < row; i++)
        {
            apart = !slots.Outlives(place!, column[i].Origin, slots.Contract);
        }

        (slots.Equates, slots.Differs) = (slots.Equates || (at == OriginVariance.Invariant && end - start > 1), apart && at > slots.Differs ? at : slots.Differs);
        var read = slots.Read(start);
        column.RemoveRange(start, end - start);
        return (place!, read);
    }

    // SPEC 15.3.6: the one former of a row's Origin, over columnWork from `start`, a function of the set (ColumnOrder): upper bounds' meet, the lower bound proven
    // to outlive every other, an equality's least; none without an entry that stands in every case. `One`: every entry agrees with it. `supposed`: the comparison whose
    // conditions are premises too.
    private (BoundOrigin? Best, bool One) RowOrigin(int start, OriginVariance at, ref ReferenceSlots slots, in CallableInstance supposed = default)
    {
        var column = this.columnWork;
        BoundOrigin? best = null;
        CollectionsMarshal.AsSpan(column)[start..].Sort(ColumnOrder);
        for (var i = start; i < column.Count; i++)
        {
            var (next, _, every) = column[i];
            best = !every ? best : best is null ? next : at == OriginVariance.Covariant ? this.CandidateMeet(best, next)
                : at == OriginVariance.Contravariant && slots.Outlives(next, best, supposed) && !slots.Outlives(best, next, supposed) ? next : best;
        }

        var one = best is not null;
        for (var i = start; one && i < column.Count; i++)
        {
            var entry = column[i].Origin;
            one = (at == OriginVariance.Contravariant || slots.Outlives(entry, best!, supposed)) && (at == OriginVariance.Covariant || slots.Outlives(best!, entry, supposed));
        }

        return (best, one);
    }

    // SPEC 15.3.6 (PLAN G379 (b); the owner's O-1183 (B)): the solution of a function reference's slots over the parts of S (PlaceReferenceSlots), and the one
    // reading of every Type that a condition reads that asks a slot's value (Part). `Body`: whose regions are variables, the one bound or at
    // Final the use's. For the slot being read, `Differs`: its bindings are apart at such a place; `Equates`: an equality binds two Origins; `Open`: a region without
    // an answer yet was met, so nothing read for it is an answer. By slot, `Apart`: S binds it more than one Type; `Upper`: they are apart at a contravariant place;
    // `Valued`: apart, or its Type names a local region, so that its value is not its name; `Waiting`: it was Open, the container by the number after the function's
    // own slots (ValuedArgumentProof).
    private struct ReferenceSlots(Binding binding, Koto use, CallableInstance contract, int count) : IPartRewrite
    {
        internal readonly ExecutableBody Body = binding.formingBody.IsBody ? binding.formingBody : binding.JudgedBody(binding.ConstraintScope(use));
        internal readonly CallableInstance Contract = contract; // S's input conditions are premises of the comparison with S alone, and of no Constraint (SPEC 15.3.4, 15.6.1).
        internal OriginVariance Differs;
        internal bool Equates;
        internal bool Open;
        internal SlotSet Apart = NewSlotSet(count);
        internal SlotSet Upper = NewSlotSet(count);
        internal SlotSet Valued = NewSlotSet(count);
        internal SlotSet Waiting = NewSlotSet(count + 1);
        internal uint Query; // The live query of partForms that Part reads.
        private readonly int names = binding.columnNames.Count;
        private bool? supposes;
        private int nones;
        private int settled;

        // A Type as the Constraints read it at `variance`, each distinct part once for each variance: the outer Origin of a pair layer as OpenPart has it, and
        // every other part whole, a Function Type's and a projection's too.
        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default)
        {
            if (current.Kind == BoundTypeKind.Parameter && binding.OuterOrigin(current) is { } outer)
            {
                return this.Origin(outer, variance) is var read && ReferenceEquals(read, outer) ? current
                    : binding.types.Rebuild(current, (BoundType[])current.Components, read, (BoundOrigin[])current.OriginArguments);
            }

            if (!current.CarriesOrigin)
            {
                return current;
            }

            if (!binding.partForms.TryGet((current, variance), this.Query, out var form))
            {
                form = binding.RebuildEachPart(current, variance, ref this);
                binding.partForms.Set((current, variance), this.Query, form);
            }

            return form;
        }

        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            var start = binding.columnWork.Count;
            binding.columnWork.Add((origin, row, true));
            var read = this.Read(start);
            binding.columnWork.RemoveAt(start);
            return read;
        }

        // No candidate: a rigid Origin of the reference for the place alone (InputSlot), which no premise names, so a Constraint that needs its value is Unknown.
        internal BoundOrigin None() => binding.OriginAtom(use, OriginKind.Input, BoundOrigin.InputSlot(1, this.nones++));

        // Whether S's input conditions say more than the use proves (SPEC 15.3.4, 15.6.1). While a region of the body has no answer, any relation on it is more.
        internal bool Supposes() => this.supposes ??= binding.SupposesMore(use, this.Body, this.Contract);

        internal readonly bool Outlives(BoundOrigin longer, BoundOrigin shorter, in CallableInstance supposed = default)
            => ReferenceEquals(longer, shorter) || binding.ProvesOriginOutlives(longer, shorter, use, this.Body, supposed);

        // What the Constraints read at a position, whose column is columnWork from `start` in ColumnOrder: the Origin of the first row that gives something
        // (Give); where none does, the first row's as recorded (SPEC 15.3.6, "No candidate"), but lower bounds none. Of several equalities a `var` local's region
        // gives nothing (OnlyVarRegions): it is read, and waited for, where no other gives. A position with an entry that has no answer yet reads the first row's
        // names. None() where its entries do not agree.
        internal BoundOrigin Read(int start)
        {
            var (column, end, at, met) = (binding.columnWork, binding.columnWork.Count, binding.columnWork[start].At, this.Open);
            this.Open = false;
            for (var i = start; at == OriginVariance.Invariant && end - start > 1 && column[start + 1].At == at && i < end && column[i].At == at; i++)
            {
                if (!this.OnlyVarRegions(column[i].Origin))
                {
                    this.Give(column[i].Origin, at);
                }
            }

            for (var i = this.Open || column.Count > end ? end : start; i < end && (column.Count == end || column[i].At == at); i++)
            {
                at = column[i].At;
                this.Give(column[i].Origin, at);
            }

            var (best, one) = binding.RowOrigin(end, at, ref this);
            if (this.Open || (best is null && column[start].At != OriginVariance.Contravariant))
            {
                at = column[start].At;
                column.RemoveRange(end, column.Count - end);
                for (var i = start; i < end && column[i].At == at; i++)
                {
                    column.Add((this.Open ? column[i].Origin : binding.VariableName(column[i].Origin, this.Body), at, true));
                }

                (best, one) = binding.RowOrigin(end, at, ref this);
            }

            this.Open |= met;
            column.RemoveRange(end, column.Count - end);
            return one ? this.Named(best!) : this.None();
        }

        // Ends the reading of `slot`: whether it waits for a region's answer. No other slot takes its forms then, nor those that hold an Origin without a candidate,
        // which is this slot's variable alone.
        internal void Settle(int slot)
        {
            if (this.Open)
            {
                Debug.Assert(binding.formingBody.IsBody, "Every region has an answer once the bodies are bound, so what is owed is asked for good (InternalInvariant; JudgeRefutation).");
                this.Waiting.Add(slot);
            }

            if (this.Open || this.nones != this.settled)
            {
                binding.partForms.End(this.Query);
                (this.Open, this.settled, this.Query) = (false, this.nones, binding.partForms.Begin(binding.storageVersion));
            }
        }

        // Ends what Part and Named keep for the candidate.
        internal readonly void End()
        {
            binding.partForms.End(this.Query);
            binding.columnNames.RemoveRange(this.names, binding.columnNames.Count - this.names);
        }

        // SPEC 15.6.5, 8.2.3: Origins that the premises prove equal are one, so each is read in every slot by the first of them read, and two Types over them are one Type.
        private readonly BoundOrigin Named(BoundOrigin origin)
        {
            var names = binding.columnNames;
            for (var i = this.names; i < names.Count; i++)
            {
                if (this.Outlives(names[i], origin) && this.Outlives(origin, names[i]))
                {
                    return names[i];
                }
            }

            names.Add(origin);
            return origin;
        }

        // SPEC 15.3.6, 15.6.5: whether an Origin is a `var` local's region that its declaration does not fix (DeclaredEqual, which it is then read by), or a meet of such
        // regions alone, itself or as the value of a `let` local's or a call's.
        private readonly bool OnlyVarRegions(BoundOrigin origin)
        {
            origin = IsLocalRegion(origin) ? binding.ReadTarget(origin, binding.RegionBody(origin), BorrowPattern.None) : origin;
            var (operands, only) = (origin.Operands, true);
            for (var i = 0; only && i < operands.Count; i++)
            {
                only = this.OnlyVarRegions(operands[i]);
            }

            return binding.DeclaredEqual(origin) is { } declared ? this.OnlyVarRegions(declared)
                : only && (operands.Count != 0 || (IsLocalRegion(origin) && IsMutableDeclaration(origin.Binder)));
        }

        // SPEC 15.3.6: what one entry gives its row: its value (BoundValue), an upper bound's meet each operand's.
        private void Give(BoundOrigin origin, OriginVariance at)
        {
            if (at == OriginVariance.Contravariant && IsLocalRegion(origin) &&
                binding.ReadTarget(origin, binding.RegionBody(origin), BorrowPattern.None) is var node && IsLocalRegion(node) && !binding.FixedAtCall(node))
            {
                // "Lower bounds in an executable body": no bound. Where it leads on, its strongest end is one, or no value where it has none or a case
                // decides it; a later line may lead it on.
                this.Open |= binding.formingBody.IsBody;
                var body = binding.RegionBody(node);
                var chains = this.Open ? default : binding.ChainsOf(node, node, body, binding.PairMask(node));
                if (this.Open || chains is { Count: 0, Conditions.IsNone: true })
                {
                    return;
                }

                if (!chains.Conditions.IsNone || binding.StrongestEnd(node, body, BorrowPattern.None).End is not { } end)
                {
                    binding.columnWork.Add((this.None(), at, true));
                    return;
                }

                origin = end;
            }

            var operands = at == OriginVariance.Covariant ? origin.Operands.Count : 0;
            for (var i = 0; i == 0 || i < operands; i++)
            {
                var (value, every, open) = binding.BoundValue(operands == 0 ? origin : origin.Operands[i], this.Body);
                this.Open |= open;
                if (value is not null)
                {
                    binding.columnWork.Add((value, at, every));
                }
            }
        }
    }

    // PlaceCommonType over all the parts of a place at once.
    private BoundType? PlaceCommonType(Span<BoundType> parts, PlaceSite site, out ComparisonFailure failure)
    {
        try
        {
            return this.PlaceCommonType(parts, OriginVariance.Covariant, site, out failure);
        }
        finally
        {
            this.placeTypes.Clear();
        }
    }

    // The place's common Type at a position of variance `polarity` within the place's Type, `parts` the parts' own Types there. Equal tuples of
    // parts at one variance share one Type (placeTypes), so a DAG-shaped Type is walked once per distinct part. In a call's evidence a position is what its parts are,
    // as a slot's is (SkeletonOf): its number is the tuple's, whatever the path, so the bounds of its variables are a function of the number (PlaceEvidence). A root's
    // own keeps its path, the tuple's first one, as its later walks read the place's Type so far beside a waited part's (PlaceRegion).
    private BoundType? PlaceCommonType(Span<BoundType> parts, OriginVariance polarity, PlaceSite site, out ComparisonFailure failure)
    {
        failure = default;
        var left = parts[0];
        var differs = false;
        foreach (var right in parts[1..])
        {
            if (ReferenceEquals(left, right))
            {
                continue;
            }

            if (left.Kind == BoundTypeKind.Primitive || right.Kind == BoundTypeKind.Primitive || left.Kind != right.Kind || left.Symbol != right.Symbol || left.Semantics != right.Semantics || left.Length != right.Length ||
                !ReferenceEquals(left.LengthExpression, right.LengthExpression) || !this.types.SameContext(left, right) || !left.LengthArguments.AsSpan().SequenceEqual(right.LengthArguments) || left.Components.Count != right.Components.Count ||
                left.OriginArguments.Count != right.OriginArguments.Count)
            {
                failure = ComparisonFailure.Shape;
                return null;
            }

            differs = true;
        }

        if (!differs)
        {
            return left;
        }

        var (row, tuple) = (this.PartsOf(left), site with { At = 0 });
        var shares = site.Solve is not null || (site.Root is not null && row.Types.Count > 1);
        if (shares)
        {
            foreach (var part in parts)
            {
                tuple = this.ChildOf(tuple, -part.Id);
            }

            if (this.placeTypes.TryGetValue((tuple.At, polarity), out var known))
            {
                return known;
            }

            site = site.Solve is null ? site : tuple;
        }

        var origin = this.PlaceOuterOrigin(parts, polarity, ChildOf(0), ref failure);
        if (failure.Kind != ComparisonFailureKind.None)
        {
            return null;
        }

        var components = this.RentTypes(row.Types.Count);
        var origins = this.originScratch.Rent(row.Origins.Count);
        var below = this.RentTypes(parts.Length);
        try
        {
            for (var i = 0; i < row.Types.Count; i++)
            {
                for (var j = 0; j < parts.Length; j++)
                {
                    below[j] = this.PartsOf(parts[j]).Types[i];
                }

                if (this.PlaceCommonType(below.AsSpan(0, parts.Length), ComposeVariance(polarity, this.PartVariance(left, i, this, null, default)), ChildOf(1 + row.Origins.Count + i), out failure) is not { } part)
                {
                    return null;
                }

                components[i] = part;
            }

            for (var i = 0; i < row.Origins.Count; i++)
            {
                origins[i] = row.Origins[i];
                foreach (var right in parts[1..])
                {
                    if (this.PlaceCandidate(origins[i], this.PartsOf(right).Origins[i], ComposeVariance(polarity, this.OriginArgumentVariance(left, i)), ChildOf(1 + i), null, ref failure) is not { } met)
                    {
                        return null;
                    }

                    origins[i] = met;
                }
            }

            var common = this.RebuildParts(left, this.types.Intern(left.Kind, left.Symbol, left.Semantics, components.AsSpan(0, left.Components.Count), left.Length, origin, origins.AsSpan(0, left.OriginArguments.Count), left.LengthExpression, left.InstanceContext, left.LengthArguments, left.Binder), components.AsSpan(0, row.Types.Count), origins.AsSpan(0, row.Origins.Count));
            if (shares)
            {
                this.placeTypes[(tuple.At, polarity)] = common;
            }

            return common;
        }
        finally
        {
            this.typeScratch.Return(below, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
            this.typeScratch.Return(components, clearArray: true);
        }

        // The Origins of a callable's signature and of a projection are those of a contract (OpenPart), so no root owns a position below one; a call's
        // evidence has its variable there too, as a slot's bindings do (SlotSkeleton).
        PlaceSite ChildOf(int part)
            => site.Solve is null && left.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.AssociatedProjection ? site.Site : this.ChildOf(site, part);
    }

    // SPEC 8.1.2, 15.6.1: a place's outer Origin by the fit's one decision (FitOuterOrigins; a pair layer's slot, the original's implicit `o`
    // included, PLAN G758): two that relate take their candidate; nothing to relate (equal Origins, an inactive slot, or an unformed pair
    // layer, whose formation record explains it) keeps only an equal Origin; a difference in presence no relation explains is Shape. Differing raw
    // Origins have the unstated common Type, never a meet (SPEC 5.7, Q-O6).
    private BoundOrigin? PlaceOuterOrigin(ReadOnlySpan<BoundType> parts, OriginVariance polarity, PlaceSite site, ref ComparisonFailure failure)
    {
        var (left, equal, origin) = (parts[0], true, (BoundOrigin?)null);
        foreach (var right in parts[1..])
        {
            var (fit, longer, shorter) = this.FitOuterOrigins(left, right, null, site.Site, default);
            failure = fit == OuterOriginFit.Mismatch ? ComparisonFailure.Shape : failure;
            origin = fit == OuterOriginFit.Relation ? this.PlaceCandidate(origin ?? longer, shorter, polarity, site, left, ref failure) : origin;
            if (failure.Kind != ComparisonFailureKind.None)
            {
                return null;
            }

            equal &= ReferenceEquals(StatedOuter(left), StatedOuter(right));
        }

        return origin ?? (equal ? StatedOuter(left) : null);
    }

    // SPEC 15.3.6: a place variable's candidate from two parts' Origins: their meet at a covariant or invariant position, at a covariant one
    // without a part's that takes no part (CandidateMeet, the join's node its former), but for a variable at an invariant one; at a
    // contravariant one whose Origins differ, the place's own region (PlaceRegion), in a call's evidence its solve's variable (PlaceEvidence), and the
    // Limit (null) at nobody's place. `layer`: the Type whose outer Origin the position is; null for an Origin argument.
    private BoundOrigin? PlaceCandidate(BoundOrigin left, BoundOrigin right, OriginVariance polarity, PlaceSite site, BoundType? layer, ref ComparisonFailure failure)
    {
        if (!ReferenceEquals(left, right) && polarity == OriginVariance.Contravariant)
        {
            if (site.Root is not null)
            {
                return site.Solve is { } solve ? this.PlaceEvidence(site, solve, layer, left, right) : this.PlaceRegion(site, left, right);
            }

            failure = new(ComparisonFailureKind.Limit, left, right, false, default);
            return null;
        }

        // At an invariant position each part's fit states an equality with the place's variable (SPEC 14.9.2 step 2), so a part's own variable
        // is that one: the place takes the other part's Origin, never the meet, which is no variable.
        if (polarity == OriginVariance.Invariant && (this.PlaceVariable(left, this.formingBody) || this.PlaceVariable(right, this.formingBody)))
        {
            return this.PlaceVariable(right, this.formingBody) ? left : right;
        }

        return polarity == OriginVariance.Covariant && site.Site.Node is not null ? this.CandidateMeet(left, right) : this.Meet(left, right);
    }

    // SPEC 15.3.6, 15.4.4: whether a part's Origin is a variable of the joining body, `body`: a region of that body that no declaration gave
    // a value (a `let` region without a candidate too, as its uses bound it), or whose value is one. An enclosing body's is fixed here (15.6.5).
    private bool PlaceVariable(BoundOrigin origin, ExecutableBody body)
    {
        if (this.Region(origin) is { Published.IsEmpty: false } row)
        {
            foreach (var entry in row.Published)
            {
                if (RegionIn(entry.Origin, body))
                {
                    return true;
                }
            }

            return false;
        }

        return RegionIn(origin, body);
    }
}
