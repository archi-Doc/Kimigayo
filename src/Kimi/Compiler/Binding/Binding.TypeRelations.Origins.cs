// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The Origin part of the Type relation (SPEC 8.1.2, 15.6.1): the common Type of a place's parts (PlaceCommonType, StatedPlaceType), the
// solution of a function reference's slots over their bindings (OwnPlaceType, ReferenceSlots), the common supertype of two Types that
// differ only in Origins (CommonOriginType) and the one decision on the outer Origins of a fit (FitOuterOrigins).
// Contract (PLAN G1379): the place's common Type is decided here once; its readers (the array, Dictionary and element hole places, a
// waiting part's default) record its failure at the part and fit each part to it, and none decides an Origin of it. Only Origins are
// met: no Core conversion or common base search is introduced, and the walk forms no relation and no record.
public sealed partial class Binding
{
    // SPEC 15.3.6: a column's order: equalities, upper bounds, lower bounds, and in each row CompareOrigins, so what is formed over it is a function of the set.
    private static readonly Comparison<(BoundOrigin Origin, OriginVariance At)> ColumnOrder =
        static (a, b) => a.At == b.At ? CompareOrigins(a.Origin, b.Origin) : a.At == OriginVariance.Invariant ? -1 : b.At == OriginVariance.Invariant ? 1 : a.At.CompareTo(b.At);

    private readonly List<(BoundType Type, OriginVariance At)> columnTypes = new(); // OwnPlaceType's bindings of a part, a range per part.

    private readonly List<(BoundOrigin Origin, OriginVariance At)> columnWork = new(); // OwnPlaceOrigin's entries, a range per question.

    // SPEC 4.3.1 Places, 14.9.2 step 2, 10.8, 15.3.6: the common Type of two parts whose structural parts agree. Its Origins are the place's
    // variables, each taking its candidate: the meet of the parts' Origins at a covariant position and at an invariant one (a bound a
    // part's fit gives is no proven equality, so the invariant variable takes the covariant candidate), where a part's own region is that
    // variable itself (PlaceCandidate). The polarity is the canonical table's (ComposeVariance,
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
        var semantics = type.Kind == BoundTypeKind.SemanticsAdaptation ? CasesOf(binding.ResultSemantics(type, scope, site))
            : binding.BodyCases(whole, scope);
        return (semantics & SemanticsMask.Borrow) == 0;
    }

    // SPEC 8.1.2, 15.6.1: the outer Origins of a fit's two Types of one shape, and the two ends of its relation (`longer` outlives
    // `shorter`; none unless Relation). Two written Origins relate. Two pair layers of one binder relate their slots, the implicit `o` of
    // an original `s/T` included, so the original `W` fits `s{a}/T` when `o` outlives `a`. A pair layer that stores no slot although
    // a borrow case is admitted is unformed: its formation failure is recorded where it is declared, so the fit derives from that failure
    // instead of adding a mismatch. Any other difference in presence is structural, or unread in a contract comparison (UnreadLoan). Two raw layers relate none (SPEC 5.7:
    // a raw layer states no Origin).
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

        // SPEC 15.4.2, 15.4.4: an omitted Origin is an inference variable (a local region is a written one).
        static BoundOrigin? Stated(BoundOrigin? origin) => origin is { Kind: OriginKind.Inference } && !IsLocalRegion(origin) ? null : origin;
    }

    // SPEC 10.8, 15.3.6 (PLAN G379 (b)): the Type of a function reference's slot over its bindings, columnTypes from `start`, each at its polarity, as the
    // contract reads it. They agree in structure with the first, and each Origin position takes its own over its column (OwnPlaceOrigin). Function Types quantify the same inputs (SPEC 15.3.4), so each is read with the first one's. A raw layer is the one they all state
    // (SPEC 5.7, over the layer that states none: PairBinding). A part with an open slot in some binding is the first one's, and one that every binding
    // has is its own place. The range leaves the list.
    private BoundType OwnPlaceType(int start, Koto use, ref ReferenceSlots slots)
    {
        var (column, end) = (this.columnTypes, this.columnTypes.Count);
        var (own, at) = column[start];
        own = own is { Kind: BoundTypeKind.Function, Binder: { } first } ? this.RestatedSignature(own, first, 0) : own;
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
            return own;
        }

        var from = this.columnWork.Count;
        var outer = own.Origin;
        if (this.OuterOrigin(own) is { } slot)
        {
            for (var i = start; i < end; i++)
            {
                var (fit, _, other) = this.FitOuterOrigins(own, column[i].Type, null, use, default);
                if (fit == OuterOriginFit.Relation || ReferenceEquals(own.Origin, column[i].Type.Origin))
                {
                    this.columnWork.Add((fit == OuterOriginFit.Relation ? other : slot, column[i].At));
                }
            }

            outer = this.OwnPlaceOrigin(from, ref slots);
            outer = ReferenceEquals(outer, slot) ? own.Origin : outer;
        }

        var parts = this.PartsOf(own);
        var (places, origins) = (this.RentTypes(parts.Types.Count), this.originScratch.Rent(parts.Origins.Count));
        try
        {
            for (var i = 0; i < parts.Types.Count; i++)
            {
                var variance = this.PartVariance(own, i, this, null, default);
                for (var k = start; k < end; k++)
                {
                    column.Add((this.PartsOf(column[k].Type).Types[i], ComposeVariance(column[k].At, variance)));
                }

                places[i] = this.OwnPlaceType(end, use, ref slots);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                var variance = this.OriginArgumentVariance(own, i);
                for (var k = start; k < end; k++)
                {
                    this.columnWork.Add((this.PartsOf(column[k].Type).Origins[i], ComposeVariance(column[k].At, variance)));
                }

                origins[i] = this.OwnPlaceOrigin(from, ref slots);
            }

            return this.RebuildParts(own, this.types.Rebuild(own, places.AsSpan(0, own.Components.Count), outer, origins.AsSpan(0, own.OriginArguments.Count)), places.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count));
        }
        finally
        {
            column.RemoveRange(start, end - start);
            this.originScratch.Return(origins, clearArray: true);
            this.typeScratch.Return(places, clearArray: true);
        }
    }

    // SPEC 15.3.6: OwnPlaceType's Origin at one position, over columnWork from `start`: what the bindings have there, each at its variance; a function of the set
    // (ColumnOrder), for the contract, which asks every binding against it by S's own conditions too: a name of the first row that has one, no region of the
    // body where another name stands (PlaceVariable), the lower bounds' meet where none outlives every other. `Differs`: the
    // strongest row, in OriginVariance's order, whose names the place leaves apart. The range leaves the list.
    private BoundOrigin OwnPlaceOrigin(int start, ref ReferenceSlots slots)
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

        this.JoinOpened(start);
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

        var (place, one) = this.RowOrigin(end, at, slots);
        place = at == OriginVariance.Contravariant && !one ? this.RowOrigin(end, OriginVariance.Covariant, slots).Best : place;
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
            apart = !slots.Outlives(place!, column[i].Origin);
        }

        (slots.Equates, slots.Differs) = (slots.Equates || (at == OriginVariance.Invariant && end - start > 1), apart && at > slots.Differs ? at : slots.Differs);
        column.RemoveRange(start, end - start);
        return place!;
    }

    // SPEC 10.8, 15.3.6: the bindings of columnWork's first row from `start` on, where one evidence bound gave them all and the regions that opened their call's
    // slots alone set them apart (SkeletonOrigin), are one binding, as before the opening: their meet, of lower bounds the evidence bound, which outlives each.
    private void JoinOpened(int start)
    {
        var (column, joined, row) = (this.columnWork, this.columnWork[start].Origin, start + 1);
        var (evidence, at) = (this.EvidenceBound(joined), column[start].At);
        for (; row < column.Count && column[row].At == at; row++)
        {
            if (!ReferenceEquals(this.EvidenceBound(column[row].Origin), evidence))
            {
                return;
            }

            joined = this.Meet(joined, column[row].Origin);
        }

        if (row - start > 1)
        {
            column[start] = (at == OriginVariance.Contravariant ? evidence : joined, at);
            column.RemoveRange(start + 1, row - start - 1);
        }
    }

    // The evidence's bound E of an opened slot Origin `(E and region)` (SkeletonOrigin), any other Origin as it is.
    private BoundOrigin EvidenceBound(BoundOrigin origin)
    {
        var image = new EvidenceImage(this);
        return this.MeetImage(origin, ref image, out _);
    }

    // SPEC 15.3.6: the one former of a row's Origin, over columnWork from `start`, a function of the set (ColumnOrder): upper bounds' meet, the lower bound proven
    // to outlive every other, an equality's least. `One`: every entry agrees with it.
    private (BoundOrigin? Best, bool One) RowOrigin(int start, OriginVariance at, in ReferenceSlots slots)
    {
        var column = this.columnWork;
        BoundOrigin? best = null;
        CollectionsMarshal.AsSpan(column)[start..].Sort(ColumnOrder);
        for (var i = start; i < column.Count; i++)
        {
            var next = column[i].Origin;
            best = best is null ? next : at == OriginVariance.Covariant ? this.CandidateMeet(best, next)
                : at == OriginVariance.Contravariant && slots.Outlives(next, best) && !slots.Outlives(best, next) ? next : best;
        }

        var one = best is not null;
        for (var i = start; one && i < column.Count; i++)
        {
            var entry = column[i].Origin;
            one = (at == OriginVariance.Contravariant || slots.Outlives(entry, best!)) && (at == OriginVariance.Covariant || slots.Outlives(best!, entry));
        }

        return (best, one);
    }

    private readonly struct EvidenceImage(Binding binding) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.StandsFor(atom) is { Occurrence: null } ? BoundOrigin.Static : atom;
    }

    // SPEC 15.3.6 (PLAN G379 (b)): the solution of a function reference's slots over the parts of S (PlaceReferenceSlots). `Body`: whose regions are variables, the
    // one bound or at Final the use's. For the slot being placed, `Differs`: its bindings are apart at such a place; `Equates`: an equality binds two Origins.
    private struct ReferenceSlots(Binding binding, Koto use, CallableInstance contract)
    {
        internal readonly ExecutableBody Body = binding.formingBody.IsBody ? binding.formingBody : binding.ConstraintScope(use).Body;
        internal OriginVariance Differs;
        internal bool Equates;
        private bool? supposes;

        // Whether S's input conditions say more than the use proves (SPEC 15.3.4, 15.6.1). While a region of the body has no answer, any relation on it is more.
        internal bool Supposes() => this.supposes ??= binding.SupposesMore(use, this.Body, contract);

        // By the premises at the use and S's input conditions, which are premises of the comparison with S (SPEC 15.3.4, 15.6.1).
        internal readonly bool Outlives(BoundOrigin longer, BoundOrigin shorter)
            => ReferenceEquals(longer, shorter) || binding.ProvesOriginOutlives(longer, shorter, use, this.Body, contract);
    }

    // PlaceCommonType over all the parts of a place at once; the node of a place whose Type none of them has owes that Type's formation (EndPlace), also where nobody owns the place (PlaceAt).
    private BoundType? PlaceCommonType(Span<BoundType> parts, PlaceSite site, out ComparisonFailure failure)
    {
        try
        {
            var common = this.PlaceCommonType(parts, OriginVariance.Covariant, site, out failure);
            if (common is not null && site is { Site.Node: { } node, Solve: null } && !parts.Contains(common))
            {
                CollectionsMarshal.GetValueRefOrAddDefault(this.placeRoots, SourceRef.Of(node), out _).Formed = true;
            }

            return common;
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

            var common = Formed();
            while (this.GivesBesideNone(parts) && this.JoinOwnRelations(common, polarity, ref origin, origins.AsSpan(0, row.Origins.Count), site.Site.Node))
            {
                common = Formed();
            }

            if (shares)
            {
                this.placeTypes[(tuple.At, polarity)] = common;
            }

            return common;

            BoundType Formed() => this.RebuildParts(left, this.types.Intern(left.Kind, left.Symbol, left.Semantics, components.AsSpan(0, left.Components.Count), left.Length, origin, origins.AsSpan(0, left.OriginArguments.Count), left.LengthExpression, left.InstanceContext, left.LengthArguments, left.Binder), components.AsSpan(0, row.Types.Count), origins.AsSpan(0, row.Origins.Count));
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

    // SPEC 15.3.6 ("own relations are those of every Type that has inference variables of its own", 14.9.2): whether a layer or a published condition of `common`, a place's Type,
    // shortens an Origin at a covariant position of it, `origin` or one of `origins`, which the parts give: one longer end that is not proven to outlive it joins it (CandidateMeet).
    // The parts, each well formed, prove every one but where two of them give Origins beside a region that gives nothing (GivesBesideNone).
    private bool JoinOwnRelations(BoundType common, OriginVariance polarity, ref BoundOrigin? origin, Span<BoundOrigin> origins, Koto? use)
    {
        if (use is null || !common.FormsRelation)
        {
            return false;
        }

        var (outer, given, joins) = (origin, this.PartsOf(common).Origins, false);
        foreach (var premise in new WellFormedPremises(this, common, default, common, null, WellFormedSubject.Bounds, null, use, default))
        {
            for (var i = -1; !premise.Equality && premise.Rule != OriginPremiseRule.Evidence && i < origins.Length; i++)
            {
                if (ReferenceEquals(premise.Substituted, i < 0 ? outer : given[i]) && (i < 0 ? polarity : ComposeVariance(polarity, this.OriginArgumentVariance(common, i))) == OriginVariance.Covariant &&
                    !this.ProvesOriginOutlives(premise.Value, i < 0 ? origin! : origins[i], use, this.formingBody, premise.Cases))
                {
                    ref var joined = ref i < 0 ? ref origin! : ref origins[i];
                    var met = this.CandidateMeet(joined, premise.Value);
                    joins |= !ReferenceEquals(met, joined);
                    joined = met;
                }
            }
        }

        return joins;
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

            equal &= ReferenceEquals(left.Origin, right.Origin);
        }

        return origin ?? (equal ? left.Origin : null);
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
