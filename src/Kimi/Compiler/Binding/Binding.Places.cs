// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Places (SPEC 4.3.1 Places, 10.5.1, 14.9.2 step 2, 10.8 Solving): the Type a whole's places form.
// - Responsibility: the one walk of a whole's places (its root; a Tuple component; an array's or fill's one element place; a
//   Dictionary's key and value places): the Type a root's places form part by part (FormPlaces: a join's root, a collecting literal's
//   root), a place's Type met with a Type standing above (PlaceType), two bindings of one place met without adaptation (SameBinding),
//   a hole's own Type in the late pass (PlaceOwnType) and the common Type of a position's typed parts (PositionType).
// - Inputs: a range of positionParts (a slot's wholes; a root's parts); `standing`, the Type a part or the slot's binding at a place
//   above stands at here, met without adaptation and never materialized (SPEC 4.3.1; no whole is recorded at a slot the expected
//   result filled, SlotSolution.Filled); and `late`, whether a literal-only place reads its parts' own Types.
// - Outputs: the formed Type (FormPlaces), or none with what prevents it (the comparisons' ComparisonFailureKind, PartsConflict). A
//   place's Type (PlaceType): its typed parts' common Type and, where no place below is a hole, the Type its literals form, in the
//   skeleton of the Type known there (SPEC 4.3.1), met as a slot's bindings are; the one of the two where only one stands;
//   else the standing Type; else, at a place with no aggregate part in the late pass, the common Type of its parts' own Types
//   (PlaceOwnType, SPEC 10.2.1); null for a hole; with its ComparisonFailureKind (Shape where its Types or skeletons disagree in
//   structure; Limit where they differ only in Origins at nobody's place, PlaceSite). A position's typed parts' common Type, literals
//   beside it included (PositionType).
// - Invariants: the typed parts and literals of a place meet as step 2 finds a common Type; a Type standing above agrees in structure
//   and Semantics, never adapted (SameBinding); a failed part leaves the place no evidence; the walk binds nothing and closes each child
//   place it opens.
// - Readers: JudgeOwn (FormPlaces: a join's root and its held joins) and FormRoot (FormPlaces: a collecting literal's root);
//   WholeEvidence (PlaceType: IsWholeEvidence, SlotSolution.BindWholes) and a join's typed place beside an aggregate (PlaceType:
//   FormPlaces, whose Standing its whole's root judges, or a decider where one judges the join's places: AtClassifiedPosition); a
//   position's kind (PositionKind) and FormPlaces (PositionType); the evidence walk's places at a call (AddPartsAt: Positions'
//   AddEvidencePlace; SPEC 10.5.1 ¶2, PLAN G1841).
// - Prohibitions: no materialization, relation, record or binding here, and no fit but the query that chooses among its sources' own
//   Types (OneSourceType).
public sealed partial class Binding
{
    // The paths of a root's places (ChildOf): the number of each (root, the number of the path above, the part), from 1 in each root, and each root's count of
    // them, with whether it has a region (PlaceRegion) and its end (EndPlace). Emptied with the regions' rows (ResetLocalRegions), so a number is a function
    // of the questions asked of that root in the pass alone.
    private readonly Dictionary<(SourceRef Root, int Above, int Part), int> placePaths = new();
    private readonly Dictionary<SourceRef, PlaceRoot> placeRoots = new();
    private readonly List<(Koto Root, BoundOrigin Region)> placeParts = new(); // The regions of a root's waited parts (PartRegion), until its end (EndPlace).
    private readonly Dictionary<(int Tuple, OriginVariance Polarity), BoundType> placeTypes = new(); // One walk's (PlaceCommonType).
    private int placeAsks; // PlaceEnd's answers so far, which PlaceWaited reads for its part.

    // What prevents a Type formed part by part, beside a conflict among typed parts or shapes (their ComparisonFailureKind): a conflict
    // among literal defaults; a standing Type's disagreement with a place below it (Standing: SPEC 4.3.1 Places, PlaceType's); or a failed
    // part (PartFailed), over which the formation still runs (SPEC 23.1.2: an independent conflict among the others is found). Defaults
    // and Standing are no conflict of the join's own parts: the parts an enclosing formation adds at the place may change them (14.9.2
    // step 3; 4.3.1 P3), so the whole's root judges them (JudgeOwn's `rooted`).
    [Flags]
    private enum PartsConflict : byte
    {
        None = 0,
        Defaults = 1,
        Failed = 2,
        Standing = 4,
    }

    // SPEC 14.9.2 step 2, 15.4.4: whether `origin` is a place's region that its end valued by one of its lower bounds. The region of the whole statement could
    // take one more, so where the value does not have a relation that asks one (AsksMore), the row keeps the region and the relation is not decided (A5's located limit).
    // Temporary: goes when a place's region takes the bounds of its whole statement (PLAN G3326).
    internal bool AsksPlace(BoundOrigin origin)
        => IsPlaceRegion(origin) && this.Region(origin) is { FixedBy: RegionFixing.Valued or RegionFixing.Call, Published: [{ Lower: true }, ..] };

    // SPEC 14.9.2 step 2, 4.3.1 Places: the place that `root`, a join or a literal, forms its Type at. A function's inferred result is a contract
    // (15.8.2), whose place nobody owns: `root` a function, or an expression whose value is its result.
    private static PlaceSite PlaceAt(Koto root)
    {
        var end = root;
        while (ResultTarget(end) is { } target)
        {
            end = target;
        }

        return end is FunctionKoto ? root : new PlaceSite(root, root, 0, null);
    }

    // The place of `part` in the place `site`: 0 its outer Origin, then PartsOf's one numbering, its Origin arguments and its components. Nobody's where
    // `site` is, and past MaxPartRegions paths of one root. Below 0, a Type by its Id, the next of a tuple (PlaceCommonType).
    private PlaceSite ChildOf(PlaceSite site, int part)
    {
        if (site.Root is not { } node)
        {
            return site;
        }

        var root = SourceRef.Of(node);
        if (!this.placePaths.TryGetValue((root, site.At, part), out var at))
        {
            ref var row = ref CollectionsMarshal.GetValueRefOrAddDefault(this.placeRoots, root, out _);
            if (row.Count == MaxPartRegions - 1)
            {
                return site.Site;
            }

            at = ++row.Count;
            this.placePaths.Add((root, site.At, part), at);
        }

        return site with { At = at };
    }

    // SPEC 14.9.2 step 2, 15.3.6: whether `relation` asks the place's region `region` (AsksPlace) more than its end gave it: its value is not proven to outlive `shorter`, or an
    // end that the body's relations lead to from that where it is a region without a value. Such a row keeps the region; any other reads its value, as a call's.
    private bool AsksMore(BoundOrigin region, BoundOrigin shorter, in BindingObligation relation)
    {
        var (body, cases, ends, start) = (this.RegionBody(region), new RegionCases(relation.Cases.Fixed), this.valueAtoms, this.valueAtoms.Count);
        var (value, read, more) = (this.ReadEnd(this.OriginAtUse(region, relation), region, body, cases.Fixed), this.OriginAtUse(shorter, relation), false);
        if (RegionIn(read, region.Body))
        {
            this.EndsIn(read, body, cases.Fixed, ends);
        }
        else
        {
            ends.Add(new(read));
        }

        for (var i = start; !more && i < ends.Count; i++)
        {
            more = !this.EndOutlives(value, this.ReadEnd(ends[i].Origin, region, body, cases.Fixed), region, cases);
        }

        ends.RemoveRange(start, ends.Count - start);
        return more;
    }

    // SPEC 15.3.6, 23.1.2: whether a part's fit, a row of its own, states that the place's region `longer` outlives an operand of the meet `shorter`, in every case: a relation of
    // the two, which a Type's clause asks again, states nothing more, and one missing relation would be reported at each.
    private bool StatedByParts(BoundOrigin longer, BoundOrigin shorter)
    {
        var place = shorter.Kind == OriginKind.Intersection && IsPlaceRegion(longer) ? this.Region(longer) : null;
        for (var i = 0; i < place?.BelowCount; i++)
        {
            if (place.Below(i) is { Cases.IsEvery: true } end && end.Origin.Kind != OriginKind.Intersection && HoldsOrigin(shorter, end.Origin))
            {
                return true;
            }
        }

        return false;
    }

    // The one end of a root's place, for the member that formed the Type `type` at PlaceAt(root), once each part is fitted to it: the place's regions
    // that it names are fixed as a call's are (FixCallRegions), and the relations it owes over them are stated at the root (FormInferredType). Then a waited part's
    // region without a value (placeParts) is read as the Origin that all parts gave the place, to which its fit alone relates it (15.3.6, "No candidate"; O-1175 (A)).
    // Where a waited part took the place's Origin before this end (PlaceRoot.Asked), a part whose own that Origin is not proven to outlive is the located limit.
    private BoundType? EndPlace(Koto root, BoundType? type)
    {
        if (type is null)
        {
            return type;
        }

        var row = this.placeRoots.GetValueOrDefault(SourceRef.Written(root));
        if (row.Minted)
        {
            this.placeRoots[SourceRef.Written(root)] = row with { Ended = true };
            this.FixCallRegions(root, type, null, [], []);
        }

        for (var i = this.placeParts.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(this.placeParts[i].Root, root))
            {
                var (region, part) = (this.placeParts[i].Region, this.WrittenRegion(this.placeParts[i].Region));
                this.placeParts.RemoveAt(i);
                if (part.FixedBy == RegionFixing.None && part.Parents.Count + part.BelowCount == 1)
                {
                    this.valueAtoms.Add((part.BelowCount == 0 ? part.Parents[0].Entry : part.Below(0)) with { Recorded = true });
                    this.PublishCallValue(region, this.valueAtoms, this.valueAtoms.Count - 1, false);
                    if (!part.Published.IsEmpty)
                    {
                        this.FixAtCall(region, part, RegionFixing.Call);
                    }
                }
            }
        }

        foreach (var node in row.Asked ? this.SummaryOf(type).Nodes : [])
        {
            var place = IsPlaceRegion(node) && ReferenceEquals(node.Binder, root) ? this.Region(node)! : null;
            var taken = !ReferenceEquals(place?.Place, node) ? place?.Place : this.StrongestEnd(node, this.BodyFunction(this.formingBody), default).End ?? node; // Its value may wait.
            for (var i = 0; row.Asked && i < place?.BelowCount; i++)
            {
                var end = this.RegionValueAtUse(place.Below(i).Origin, root, RegionCases.Every);
                if (!HasLocalRegion(end) && !this.ProvesOriginOutlives(taken!, end, root, this.formingBody, default))
                {
                    this.Record(root, BindingRequirement.Unsupported, []);
                    row.Asked = false;
                }
            }
        }

        return row.Minted ? this.FormInferredType(type, root, root) : type;
    }

    // The Type of the place [start, end) of a slot's wholes, or of a join's typed place beside an aggregate (FormPlaces, which
    // reads only `conflict`'s Shape) (the contract above); `standing` is the Type a part or the slot's binding at a place above stands
    // at here. It and the typed parts' common Type meet the place's Types without adaptation (SPEC 4.3.1, 10.8): no literal here is
    // materialized. Its Type is its typed parts' common Type and the Type its literals form in the skeleton of the Type known there, met;
    // where only one of the two stands, that one; else `standing`. Null for a hole. `conflict` joins (JoinFailure) what disagrees: Shape,
    // with null, when the place's Types or skeletons disagree in structure (an aggregate literal at a `ref/U` Type included); Limit,
    // with null, when its Types differ only in Origins and nobody owns the place (PlaceCandidate), which is no disagreement (SPEC 15.6.1).
    private BoundType? PlaceType(int start, int end, BoundType? standing, bool late, PlaceSite site, ref ComparisonFailureKind conflict)
    {
        if (start == end)
        {
            return standing; // A place with no part: unbound unless a Type above stands here (u4m, e1).
        }

        for (var i = start; i < end; i++)
        {
            if (this.PartFailed(this.positionParts[i]))
            {
                return standing; // SPEC 23.1.2: a failed part is no evidence (rule W); its siblings are checked at the selection.
            }
        }

        var scope = this.ConstraintScope(this.positionParts[start].Location);
        var common = this.PositionType(start, end, scope, site, out var typed, out var failure);
        if (!late && typed && this.TypedAlone(start, end))
        {
            (common, typed) = (null, false); // SPEC 10.5.1 bullet 2: own Types bind in their step, never before it.
        }

        if ((typed && common is null) || (common is not null && standing is not null && !this.SameBinding(common, standing, scope)))
        {
            // SPEC 10.8: two bindings of one place disagree in structure: refused.
            conflict = JoinFailure(conflict, failure == ComparisonFailureKind.Limit ? failure : ComparisonFailureKind.Shape);
            return null;
        }

        // The typed parts' Origins first: a slot's standing binding may be a lower bound (SPEC 10.8), which an empty place must not make an
        // upper one.
        var known = common ?? standing;
        if (this.PartsShape(start, end) is not { } shape)
        {
            // SPEC 4.3.1: a typed part's Type is the place's; the Types that literals complete stand after the expected result (SPEC 4.6.2 rule 2, 10.8).
            return common ?? standing ?? (late ? this.MixedRangesType(start, end, scope, site, ref conflict) ?? this.PlaceOwnType(start, end, site) : null);
        }

        if (!this.SkeletonsAgree(start, end, shape, known, out var fill))
        {
            conflict = ComparisonFailureKind.Shape;
            return null;
        }

        var count = ShapeChildren(shape);
        var children = this.RentTypes(count);
        try
        {
            var hole = false;
            for (var i = 0; i < count; i++)
            {
                var child = this.positionParts.Count;
                this.AddPartsAt(start, end, i);
                var type = this.PlaceType(child, this.positionParts.Count, known is null ? null : ExpectedChild(shape, i, known), late, this.ChildOf(site, i + 1), ref conflict);
                this.ClosePosition(child);
                if (conflict == ComparisonFailureKind.Shape)
                {
                    return null;
                }

                hole |= type is null;
                children[i] = type!;
            }

            if (hole)
            {
                // SPEC 23.1.2: a mixed range beside an aggregate with a hole gives the place its Type, which no aggregate fits: their record.
                return known ?? (late ? this.MixedRangesType(start, end, scope, site, ref conflict) : null);
            }

            // SPEC 4.3.1: a Type known here fixes the skeleton, a list literal's fixed-array kind included (R1).
            var parts = children.AsSpan(0, count);
            var formed = known is null ? this.ShapeType(fill ?? shape, parts) : this.types.Rebuild(known, parts, known.Origin, (BoundOrigin[])known.OriginArguments);
            if (common is null)
            {
                return formed;
            }

            // SPEC 4.3.1 Places, 10.8: the Type the literals form meets the typed parts' as two bindings of a slot do; each child place has
            // judged that they agree in structure.
            var types = this.partTypes;
            types.Clear();
            types.Add(common);
            types.Add(formed);
            common = this.SelectCommonType(types, scope, site, out failure);
            conflict = JoinFailure(conflict, failure);
            types.Clear();
            return common;
        }
        finally
        {
            this.typeScratch.Return(children, clearArray: true);
        }
    }

    // SPEC 10.8 Solving: two bindings of one place agree in structure and Semantics, without adaptation; Origins are judged after
    // selection (15.6.1), so they are aside here (SameStructuralPart both ways).
    private bool SameBinding(BoundType a, BoundType b, BindingScope scope) => ReferenceEquals(a, b) || (this.SameStructuralPart(a, b, scope) && this.SameStructuralPart(b, a, scope));

    // SPEC 10.2.1 (O-341 (a)): a hole's own Type in the late pass: the common Type of its parts' own Types (DefaultOf), none when a part
    // has none (an anonymous function, an empty literal's element) or they differ in structure (the place then unbound, as before). A
    // call that waits beside literals that gave the place's Type (DefaultParts) is checked at it.
    private BoundType? PlaceOwnType(int start, int end, PlaceSite site)
    {
        var types = this.partTypes;
        types.Clear();
        for (var i = start; i < end; i++)
        {
            if (this.DefaultOf(Core(this.positionParts[i])) is { } own)
            {
                types.Add(own);
            }
            else if (!this.IsCheckedCall(this.positionParts[i].Node!))
            {
                types.Clear();
                return null;
            }
        }

        var common = types.Count == 0 ? null : this.SelectCommonType(types, this.ConstraintScope(this.positionParts[start].Location), site, out _);
        types.Clear();
        return common;
    }

    // SPEC 14.9.2 step 2: the common Type of the typed parts of [start, end), literals of it (BesideLiterals) and safe reference layers
    // over it included; `typed` tells whether there is one; null when there is none or they conflict, `failure` then SelectCommonType's
    // (None otherwise).
    private BoundType? PositionType(int start, int end, BindingScope scope, PlaceSite site, out bool typed, out ComparisonFailureKind failure)
    {
        var types = this.partTypes;
        types.Clear();
        var literal = false;
        for (var i = start; i < end; i++)
        {
            var part = this.positionParts[i].Node!;
            literal |= IsUnfittedLiteral(part);
            if (this.TypedPositionPart(part) is { } type)
            {
                types.Add(type);
            }
        }

        typed = types.Count > 0;
        failure = ComparisonFailureKind.None;
        var common = typed ? this.SelectCommonType(types, scope, site, out failure) : null;
        types.Clear();
        return literal ? this.BesideLiterals(common, scope, site.Site) : common;
    }

    // SPEC 14.9.2 step 2, 4.3.1 Places: the Type a root's places form part by part (a join's root, JudgeOwn; a collecting literal's
    // root, FormRoot), the common Type at the position [start, end): its typed parts' (PositionType); without one, its aggregate parts'
    // formed by their child positions (Tuples by element, list literals by element as Array<T>, fills by element at their length,
    // Dictionaries by key and value; the place's first fill fixes its list literals to its length, SPEC 4.3.1 bullet 2) where one holds
    // a part (HoldsLiteralPart: an empty literal is no element evidence, but it is kind evidence, so the one skeleton rule judges it
    // first, SkeletonsAgree, as PlaceType does); without one, its literals' defaults' (SPEC 10.2); with no part, Never. A failed part
    // (PartFailed) is removed from the position, `cause` receiving what the first rests on (RestInput), and the formation runs over the
    // others, every position for its conflicts (SPEC 23.1.2), `failure` joining each typed conflict's kind and Shape for a shape that
    // differs (JoinFailure). Where an aggregate part stands beside the typed parts, PlaceType's standing check is reported in `conflict`
    // (Standing), not judged, and the typed Type is still returned. Null when a conflict or a failed part prevents it, or a part is still
    // unbound without waiting.
    private BoundType? FormPlaces(
        int start, int end, BindingScope scope, PlaceSite site, ref PartsConflict conflict, ref ComparisonFailureKind failure, ref Koto? cause)
    {
        var own = this.ownTypeParts.Count;
        for (var i = start; i < end;)
        {
            if (this.PartFailed(this.positionParts[i]))
            {
                conflict |= PartsConflict.Failed;
                cause ??= this.RestInput(this.positionParts[i].Node!);
                this.positionParts.RemoveAt(i);
                end--;
            }
            else
            {
                i++;
            }
        }

        var common = this.PositionType(start, end, scope, site, out var typed, out var kind);
        if (typed)
        {
            // SPEC 4.3.1 Places (P1): the typed parts' Type stands at the places of an aggregate part beside them, met there without
            // adaptation (PlaceType, the rule's one owner); a disagreement in structure or Semantics is reported (Standing), not judged.
            failure = JoinFailure(failure, kind);
            if (common is not null && this.PartsShape(start, end) is not null)
            {
                var places = ComparisonFailureKind.None;
                _ = this.PlaceType(start, end, common, late: false, site, ref places);
                conflict |= places == ComparisonFailureKind.Shape ? PartsConflict.Standing : PartsConflict.None;
            }

            return common;
        }

        if (this.PartsShape(start, end) is { } shape)
        {
            if (!this.SkeletonsAgree(start, end, shape, null, out var fill))
            {
                failure = JoinFailure(failure, ComparisonFailureKind.Shape);
                return null;
            }

            if (this.HoldsLiteralPart(start, end))
            {
                var count = ShapeChildren(shape);
                var children = this.RentTypes(count);
                try
                {
                    var formed = true;
                    for (var i = 0; i < count; i++)
                    {
                        var child = this.positionParts.Count;
                        this.AddPartsAt(start, end, i);
                        var part = this.FormPlaces(child, this.positionParts.Count, scope, this.ChildOf(site, i + 1), ref conflict, ref failure, ref cause);
                        this.ClosePosition(child);
                        formed &= part is not null;
                        children[i] = part!;
                    }

                    return this.OneSourceType(start, formed ? this.ShapeType(fill ?? shape, children.AsSpan(0, count)) : null, own, scope);
                }
                finally
                {
                    this.typeScratch.Return(children, clearArray: true);
                }
            }
        }

        common = this.DefaultsType(start, end, scope, site.Site, out var conflicts);
        conflict |= conflicts ? PartsConflict.Defaults : PartsConflict.None;
        return this.OneSourceType(start, common, own, scope);
    }

    // SPEC 14.9.2 step 3: the Type of a place without a typed part, and the parts that give it (ownTypeParts from `own` on): the one that
    // its literals or the places below give (`formed`), where every other part checks there; else the read Type in which reference layers over
    // it meet as in step 2 (LayeredType), which their calls give, each its own Type for step 2 to judge; else the one Type that a call there
    // has alone (KindRecord.Alone) and at which every other part checks, which the calls of that Type give. Null where two Types are such: the
    // calls of both give, each its own. A Type that names an Origin is returned as a structure, and the calls that have it give it with
    // whatever else does, since only their own binding gives the Origin; without one they would add nothing, so they are not gathered. Where
    // no such Type is, `formed` stands with its givers and the misfit is its part's record. No part is queried where the calls' own Types are
    // `formed`.
    private BoundType? OneSourceType(int start, BoundType? formed, int own, BindingScope scope)
    {
        var agree = formed is not null;
        for (var i = start; agree && i < this.positionParts.Count; i++)
        {
            var part = this.positionParts[i];
            agree = this.RecordedPart(part.Node!).Alone is { } alone ? this.SameStructuralPart(alone, formed!, scope) : !this.AwaitsCall(part);
        }

        if (agree || (formed is not null && this.ChecksAt(start, formed)))
        {
            for (var i = start; formed!.CarriesAnyOrigin && i < this.positionParts.Count; i++)
            {
                if (this.RecordedPart(this.positionParts[i].Node!).Alone is { } alone && this.SameAlone(alone, formed, scope))
                {
                    this.ownTypeParts.Add((this.positionParts[i].Node!, formed, start));
                }
            }

            return formed;
        }

        BoundType? one = null, other = null, tried = null;
        var read = this.LayeredType(start, scope);
        for (var i = start; read is null && other is null && i < this.positionParts.Count; i++)
        {
            if (this.RecordedPart(this.positionParts[i].Node!).Alone is { } alone && !this.SameAlone(alone, one, scope) && !this.SameAlone(alone, tried, scope))
            {
                var checks = this.ChecksAt(start, alone);
                (one, other, tried) = !checks ? (one, null, alone) : one is null ? (alone, null, tried) : (one, alone, tried);
            }
        }

        if ((one ?? read) is null)
        {
            return formed;
        }

        this.CloseOwnTypes(own);
        var known = other is null && one is { CarriesAnyOrigin: false } ? one : null;
        for (var i = start; i < this.positionParts.Count; i++)
        {
            var part = this.positionParts[i].Node!;
            if (this.RecordedPart(part).Alone is { } alone && (this.SameAlone(alone, one, scope) || this.SameAlone(alone, other, scope) ||
                (read is not null && this.SameAlone(this.ReadTypeReferent(alone, part) ?? alone, read, scope))))
            {
                this.ownTypeParts.Add((part, known, start));
            }
        }

        return other is null ? one ?? read : null;
    }

    // SPEC 14.9.2 step 3: the read Type in which the calls' own Types meet as in step 2, where they are safe reference layers over it beside
    // other layers, that Type itself or a literal, and every part of the place from `start` on checks there; null where none is. Layers over
    // two read Types have none: a call whose result is a reference takes nothing from an expected read Type (10.3), so it checks at its own
    // alone.
    private BoundType? LayeredType(int start, BindingScope scope)
    {
        BoundType? layered = null, read = null;
        for (var i = start; read is null && i < this.positionParts.Count; i++)
        {
            var part = this.positionParts[i].Node!;
            layered = this.RecordedPart(part).Alone;
            read = this.ReadTypeReferent(layered, part);
        }

        var differ = false;
        for (var i = start; read is not null && i < this.positionParts.Count; i++)
        {
            var part = this.positionParts[i].Node!;
            if (this.RecordedPart(part).Alone is { } alone && !this.SameAlone(alone, layered, scope))
            {
                var other = this.ReadTypeReferent(alone, part);
                if (other is not null && !this.SameAlone(other, read, scope))
                {
                    return null;
                }

                differ |= other is not null || this.SameAlone(alone, read, scope);
            }
            else
            {
                differ |= IsUnfittedLiteral(part);
            }
        }

        return differ && this.ChecksAt(start, read!) ? read : null;
    }

    private bool SameAlone(BoundType alone, BoundType? type, BindingScope scope) => type is not null && this.SameStructuralPart(alone, type, scope);

    // SPEC 14.9.2 step 3, 10.2.1: the Type the parts of the open place from `start` on take with no Type from outside it (FormPlaces); null
    // where they conflict, one failed or only binding them tells. Binds nothing.
    private BoundType? PlaceAlone(int start, BindingScope scope, QuerySite site)
    {
        var own = this.ownTypeParts.Count;
        var type = this.FormAlone(start, scope, site);
        this.CloseOwnTypes(own);
        return type;
    }

    // As PlaceAlone, the parts that give the Type left in ownTypeParts, for a reader that binds them (SlotSolution.DefaultParts).
    private BoundType? FormAlone(int start, BindingScope scope, QuerySite site)
    {
        var (conflict, failure) = (PartsConflict.None, ComparisonFailureKind.None);
        Koto? cause = null;
        var type = this.FormPlaces(start, this.positionParts.Count, scope, site, ref conflict, ref failure, ref cause);
        return conflict == PartsConflict.None && failure == ComparisonFailureKind.None ? type : null;
    }

    // SPEC 14.9.2 step 3, 4.3.1 Places, 10.2, 10.5.1 (R7-M221; the owner's O-408 (a); the owner's O-679 (B)): the common Type of the own
    // Types of [start, end): its literals' defaults (at every place, a whole's included, they apply first and reach a nested call
    // checkable against them: SPEC 4.3.1 bullet 3, 14.9.2 step 3); with none, those of its waiting parts of the first row of
    // JoinOwnTypeRows that holds one (its nested calls typed by their literals' defaults, else its nested calls, else its anonymous
    // functions), which only binding them alone gives, so the walk forms none now. It gathers the parts of either (ownTypeParts), a
    // literal with the default that the place takes, its first literal's. Never with no part; `conflicts` tells
    // whether the defaults conflict. A literal without a default (`null`), an empty literal, a waiting Case and a reference that needs S
    // have none: step 3 checks them.
    private BoundType? DefaultsType(int start, int end, BindingScope scope, QuerySite site, out bool conflicts)
    {
        conflicts = false;
        var types = this.partTypes;
        types.Clear();
        for (var i = start; i < end; i++)
        {
            if (IsUnfittedLiteral(this.positionParts[i].Node!) && this.LiteralDefault(this.positionParts[i].Node!) is { } literalDefault)
            {
                types.Add(literalDefault);
            }
        }

        if (types.Count == 0)
        {
            var gathered = this.ownTypeParts.Count;
            for (var row = 0; row < JoinOwnTypeRows.Length && this.ownTypeParts.Count == gathered; row++)
            {
                for (var i = start; i < end; i++)
                {
                    if (this.AwaitsCall(this.positionParts[i]) && this.TakesOwnType(this.positionParts[i].Node!, JoinOwnTypeRows[row]))
                    {
                        this.ownTypeParts.Add((this.positionParts[i].Node!, null, start));
                    }
                }
            }

            return end == start ? BoundType.Never : null;
        }

        for (var i = start; i < end; i++)
        {
            if (IsUnfittedLiteral(this.positionParts[i].Node!))
            {
                this.ownTypeParts.Add((this.positionParts[i].Node!, types[0], start));
            }
        }

        var common = this.SelectCommonType(types, scope, site, out _);
        types.Clear();
        conflicts = common is null;
        return common;
    }

    // SPEC 4.3.1 (PLAN G1123 (a), R7-M221): whether a part of [start, end) holds a part (LiteralPart), through which a part reaches the
    // position's child places. An empty literal holds none: it is no element evidence, and its element place takes its Type from its
    // siblings or, at step 3, from the position's Type. At the shape row every literal part is an aggregate part (a typed one made the
    // position typed; a failed one was removed).
    private bool HoldsLiteralPart(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (LiteralPartCount(this.positionParts[i].Node!) > 0)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 14.9.2 step 2, 12.4.1: appends the parts that child `index` of the aggregate parts in [start, end) forms its Type from: each
    // part's child there (AddIndexedChild), but every element of an array, which has one element Type (ShapeChildren).
    private void AddPartsAt(int start, int end, int index)
    {
        for (var i = start; i < end; i++)
        {
            var part = KotoHelper.UnwrapParentheses(this.positionParts[i].Node!);
            if (part is ArrayLiteralKoto array && this.IsAggregatePart(array))
            {
                foreach (var element in array.Elements)
                {
                    this.AddResultPart(element);
                }
            }
            else if (this.IsAggregatePart(part))
            {
                this.AddIndexedChild(part, index);
            }
        }
    }

    // The fixed array of a fill's length (SPEC 4.3.3).
    private BoundType FixedArrayType(BoundType element, BoundLength length)
    {
        var count = length.IsConstant ? length.Value : 0;
        return this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [element], count, lengthExpression: length.IsConstant ? null : length);
    }

    // The Type an aggregate shape forms from its child positions' Types: a Tuple, Array<T> for a list literal (SPEC 4.3.1), the fixed
    // array of a fill's length (4.3.3), a Dictionary.
    private BoundType ShapeType(Koto shape, ReadOnlySpan<BoundType> children) => shape switch
    {
        TupleLiteralKoto => this.types.Tuple(children),
        ArrayLiteralKoto fill when HirTables.FillCount(fill) is { } length => this.FixedArrayType(children[0], length),
        ArrayLiteralKoto => this.types.Intern(BoundTypeKind.Array, this.Library.DynamicArray, SemanticsKind.Owner, [children[0]]),
        _ => this.types.Intern(BoundTypeKind.Dictionary, this.Library.GetSymbol(KimiDeclarationId.Dictionary), SemanticsKind.Owner, [children[0], children[1]]),
    };

    /// <summary>A place whose parts' common Type is asked (SPEC 14.9.2 step 2, 4.3.1), at the site of the judgment that needs the answer: who owns the
    /// place's Origins, and which position of its Type is asked. A site or a node alone is a place that nobody owns.</summary>
    /// <param name="Site">The site of the judgment.</param>
    /// <param name="Root">The node that introduces the place, or null.</param>
    /// <param name="At">The position's number among the root's paths (ChildOf), 0 at the root itself.</param>
    /// <param name="Solve">The call's solve that takes the place's variables (PlaceEvidence); null for the root's own regions (PlaceRegion).</param>
    internal readonly record struct PlaceSite(QuerySite Site, Koto? Root, int At, OriginInference? Solve)
    {
        /// <summary>A place that nobody owns, at a judgment's site.</summary>
        /// <param name="site">The site.</param>
        public static implicit operator PlaceSite(QuerySite site) => new(site, null, 0, null);

        /// <summary>A place that nobody owns, at a judgment's node.</summary>
        /// <param name="node">The node.</param>
        public static implicit operator PlaceSite(Koto node) => new(node, null, 0, null);
    }

    /// <summary>A root's places in the pass (placeRoots).</summary>
    /// <param name="Count">The count of its paths (ChildOf).</param>
    /// <param name="Minted">Whether a position has a region (PlaceRegion).</param>
    /// <param name="Ended">Whether its end has fixed them (EndPlace).</param>
    /// <param name="Asked">Whether a waited part's candidate was formed with an Origin of the place before its end (PlaceEnd).</param>
    private record struct PlaceRoot(int Count, bool Minted, bool Ended, bool Asked);
}
