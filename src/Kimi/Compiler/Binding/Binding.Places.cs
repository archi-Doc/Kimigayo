// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Places (SPEC 4.3.1 Places, 10.5.1, 14.9.2 step 2, 10.8 Solving): the Type a whole's places form.
// - Responsibility: the one walk of a whole's places (its root; a Tuple component; an array's or fill's one element place; a
//   Dictionary's key and value places): a place's Type (PlaceType), two bindings of one place met without adaptation (SameBinding),
//   a hole's own Type in the late pass (PlaceOwnType) and the common Type of a position's typed parts (PositionType).
// - Inputs: a range of positionParts (a slot's wholes; a position's parts); `exact`, the Type a part or the slot's binding at a place
//   above stands at here, which Materialization also reads; and `late`, whether a literal-only place reads its parts' own Types.
// - Outputs: a place's Type (PlaceType): its typed parts' common Type where one stands (a literal beside a typed part forms no binding
//   yet: PLAN G378); else, where no place below is a hole, the Type its literals form, in the skeleton of a Type standing there (SPEC
//   4.3.1) and under that Type's `ref` layer where they materialize (SPEC 10.2 row 2; PLAN G924 rule B); else the standing Type; else,
//   at a place with no aggregate part in the late pass, the common Type of its parts' own Types (PlaceOwnType, SPEC 10.2.1); null for
//   a hole; with its ComparisonFailureKind (Shape where its Types or skeletons disagree in structure; Position or Limit where they
//   differ only in Origins, R7-P7b-2 C1). A position's typed parts' common Type, literals beside it included (PositionType).
// - Invariants: the typed parts and literals of a place meet as step 2 finds a common Type; a Type standing above agrees in structure
//   and Semantics, never adapted (SameBinding); a failed part leaves the place no evidence; the walk closes each child place it opens.
// - Readers: WholeEvidence (PlaceType: IsWholeEvidence, SlotSolution.BindWholes) and a join's typed place beside an aggregate
//   (PlaceType: CommonTypeByParts, whose Standing its whole's root judges); a position's kind (PositionKind) and a join's formation
//   part by part (CommonTypeByParts) (PositionType).
// - Prohibitions: no fit, relation, record or binding here.
public sealed partial class Binding
{
    // The Type of the place [start, end) of a slot's wholes, or of a join's typed place beside an aggregate (CommonTypeByParts, which
    // reads only `conflict`'s Shape) (the contract above); `exact` is the Type a part or the slot's binding at a place above stands at
    // here. Its Type is its typed parts' common Type where one stands, else the Type its literals form in the
    // skeleton of `exact` (its `ref` layer over a materialized place), else `exact`. Null for a hole. `conflict` joins (JoinFailure) what disagrees: Shape, with null, when the place's
    // Types or skeletons disagree in structure; Position or Limit when its Types differ only in Origins (SPEC 15.6.1), the place then
    // taking its first source's structure (R7-P7b-2 C1), whose difference from `exact` still refuses.
    private BoundType? PlaceType(int start, int end, BoundType? exact, bool late, ref ComparisonFailureKind conflict)
    {
        if (start == end)
        {
            return exact; // A place with no part: unbound unless a Type above stands here (u4m, e1).
        }

        if (end - start == 1 && Core(this.positionParts[start]).Node! is RangeKoto range && IsMixedRange(range))
        {
            return exact ?? this.IndependentRangeType(range);
        }

        for (var i = start; i < end; i++)
        {
            if (this.PartFailed(this.positionParts[i]))
            {
                return exact; // SPEC 23.1.2: a failed part is no evidence (rule W); its siblings are checked at the selection.
            }
        }

        var scope = this.ConstraintScope(this.positionParts[start].Location);
        var common = this.PositionType(start, end, scope, this.positionParts[start].Location, out var typed, out var failure, out var structure);
        if (structure is not null)
        {
            common = structure; // SPEC 15.6.1 (P7-F14 2, C1): only the Origins are unknown; the structure stays evidence.
            conflict = JoinFailure(conflict, failure);
        }

        if ((typed && common is null) || (common is not null && exact is not null && !this.SameBinding(common, exact)))
        {
            conflict = ComparisonFailureKind.Shape; // SPEC 10.8: two bindings of one place disagree in structure: refused.
            return null;
        }

        var known = exact ?? common;
        if (this.PartsShape(start, end) is not { } shape)
        {
            return common ?? exact ?? (late ? this.PlaceOwnType(start, end, ref conflict) : null); // SPEC 4.3.1: a typed part's Type is the place's
        }

        // SPEC 10.2 row 2, 3.6 (PLAN G924 rule B): at a `ref/U` place the literals are owner temporaries of U (Materialization).
        var materialized = known is null ? null : this.Materialization(shape, known, scope);
        var formed = materialized ?? known;
        if (!this.SkeletonsAgree(start, end, shape, formed, out var fill))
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
                var type = this.PlaceType(child, this.positionParts.Count, formed is null ? null : ExpectedChild(shape, i, formed), late, ref conflict);
                this.ClosePosition(child);
                if (conflict == ComparisonFailureKind.Shape)
                {
                    return null;
                }

                hole |= type is null;
                children[i] = type!;
            }

            if (common is not null || hole)
            {
                return common ?? exact; // N4: a literal beside a typed part forms no binding yet (PLAN G378)
            }

            // SPEC 4.3.1 (a Type standing here fixes the skeleton, a list literal's fixed-array kind included: R1), 10.2 row 2 (rule B: a
            // materialized place keeps its `ref` layer: B1).
            var parts = children.AsSpan(0, count);
            var shaped = formed is null ? this.ShapeType(fill ?? shape, parts) : this.types.Rebuild(formed, parts, formed.Origin, (BoundOrigin[])formed.OriginArguments);
            return materialized is null ? shaped : this.types.Rebuild(known!, [shaped], known!.Origin, (BoundOrigin[])known.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(children, clearArray: true);
        }
    }

    // SPEC 10.8 Solving: two bindings of one place agree in structure and Semantics, without adaptation; Origins are judged after
    // selection (15.6.1), so they are aside here (SameStructuralPart both ways).
    private bool SameBinding(BoundType a, BoundType b) => ReferenceEquals(a, b) || (this.SameStructuralPart(a, b) && this.SameStructuralPart(b, a));

    // SPEC 10.2.1 (O-341 (a)): a hole's own Type in the late pass: the common Type of its parts' own Types (DefaultOf), none when a part
    // has none (an anonymous function, an empty literal's element) or they differ in structure (the place then unbound, as before);
    // where they differ only in Origins (Position or Limit), the first source's, `conflict` joining that kind (R7-P7b-2 C1).
    private BoundType? PlaceOwnType(int start, int end, ref ComparisonFailureKind conflict)
    {
        var types = this.partTypes;
        types.Clear();
        for (var i = start; i < end; i++)
        {
            if (this.DefaultOf(Core(this.positionParts[i])) is not { } own)
            {
                types.Clear();
                return null;
            }

            types.Add(own);
        }

        var common = this.SelectCommonType(types, this.ConstraintScope(this.positionParts[start].Location), this.positionParts[start].Location, out var failure);
        if (failure is ComparisonFailureKind.Position or ComparisonFailureKind.Limit)
        {
            common = FirstSource(types);
            conflict = JoinFailure(conflict, failure);
        }

        types.Clear();
        return common;
    }

    // SPEC 14.9.2 step 2: the common Type of the typed parts of [start, end), literals of it (BesideLiterals) and safe reference layers
    // over it included; `typed` tells whether there is one; null when there is none or they conflict, `failure` then SelectCommonType's
    // (None otherwise). `structure` is the position's Type by structure where only Origins differ (Position or Limit, SPEC 15.6.1): the
    // fold's first source (FirstSource), literals beside it as the common Type takes them; null otherwise (R7-P7b-2 C1).
    private BoundType? PositionType(
        int start, int end, BindingScope scope, QuerySite site, out bool typed, out ComparisonFailureKind failure, out BoundType? structure)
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
        structure = failure is ComparisonFailureKind.Position or ComparisonFailureKind.Limit ? FirstSource(types) : null;
        types.Clear();
        structure = structure is null || !literal ? structure : this.BesideLiterals(structure, scope, site);
        return literal ? this.BesideLiterals(common, scope, site) : common;
    }
}
