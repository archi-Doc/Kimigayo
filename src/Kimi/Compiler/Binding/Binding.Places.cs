// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Places (SPEC 4.3.1 Places, 10.5.1, 14.9.2 step 2, 10.8 Solving): the Type a whole's places form.
// - Responsibility: the one walk of a whole's places (its root; a Tuple component; an array's or fill's one element place; a
//   Dictionary's key and value places): the Type a root's places form part by part (FormPlaces: a join's root, a collecting literal's
//   root; a declaration's initializer under a written skeleton, FormPlaces' `written`), a place's Type met with a Type standing above
//   (PlaceType), two bindings of one place met without adaptation (SameBinding), a hole's own Type in the late pass (PlaceOwnType) and
//   the common Type of a position's typed parts (PositionType).
// - Inputs: a range of positionParts (a slot's wholes; a root's parts); `standing`, the Type a part or the slot's binding at a place
//   above stands at here, met without adaptation and never materialized (SPEC 4.3.1; no whole is recorded at a slot the expected result
//   filled, SlotSolution.Filled); `late`, whether a literal-only place reads its parts' own Types; and `written`, the written skeleton
//   standing at a declaration's root's places (R7-I2 e2): a written fixed level fixes its place's kind and one length, as a fill does
//   (SkeletonsAgree's row); `_` gives nothing; a written leaf never reaches Places (ReadHoles binds it as an expectation).
// - Outputs: the formed Type (FormPlaces), or none with what prevents it (the comparisons' ComparisonFailureKind, PartsConflict, a failed
//   written length as `cause`), and each miss of `written` appended to writtenMisses (a part whose kind or length disagrees with its
//   written level, the first only at a length hole; the written node of a place under it that formed nothing). A place's Type
//   (PlaceType): its typed parts' common Type where one stands (a literal beside a typed part forms no binding yet: PLAN G378); else,
//   where no place below is a hole, the Type its literals form, in the skeleton of a Type standing there (SPEC 4.3.1); else the standing
//   Type; else, at a place with no aggregate part in the late pass, the common Type of its parts' own Types (PlaceOwnType, SPEC 10.2.1);
//   null for a hole; with its ComparisonFailureKind (Shape where its Types or skeletons disagree in structure; Position or Limit where
//   they differ only in Origins, R7-P7b-2 C1). A position's typed parts' common Type, literals beside it included (PositionType).
// - Invariants: the typed parts and literals of a place meet as step 2 finds a common Type; a Type standing above agrees in structure
//   and Semantics, never adapted (SameBinding); a failed part leaves the place no evidence; the walk binds nothing and closes each child
//   place it opens.
// - Readers: JudgeOwn (FormPlaces: a join's root and its held joins) and FormRoot (FormPlaces: a collecting literal's root);
//   WholeEvidence (PlaceType: IsWholeEvidence, SlotSolution.BindWholes) and a join's typed place beside an aggregate (PlaceType:
//   FormPlaces, whose Standing its whole's root judges, or a decider where one judges the join's places: JudgedByDecider); a position's
//   kind (PositionKind) and FormPlaces (PositionType); the evidence walk's places at a call (AddPartsAt: Positions' AddEvidencePlace;
//   SPEC 10.5.1 ¶2, PLAN G1841); a declaration's root under a written skeleton (FormRoot and JudgeOwn through WrittenAt, R7-I2 e2).
// - Prohibitions: no fit, materialization, relation or record here, and no binding but a written length's evaluation (LevelFits'
//   BindLength: the annotation's length has no Type to read before ReadLevel completes its level; its failure is recorded once).
public sealed partial class Binding
{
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

    // The Type of the place [start, end) of a slot's wholes, or of a join's typed place beside an aggregate (FormPlaces, which
    // reads only `conflict`'s Shape) (the contract above); `standing` is the Type a part or the slot's binding at a place above stands
    // at here. It and the typed parts' common Type meet the place's Types without adaptation (SPEC 4.3.1, 10.8): no literal here is
    // materialized. Its Type is its typed parts' common Type where one stands, else the Type its literals form in the skeleton of
    // `standing`, else `standing`. Null for a hole. `conflict` joins (JoinFailure) what disagrees: Shape, with null, when the place's
    // Types or skeletons disagree in structure (an aggregate literal at a `ref/U` Type included); Position or Limit when its Types differ
    // only in Origins (SPEC 15.6.1), the place then taking its first source's structure (R7-P7b-2 C1), whose difference from `standing`
    // still refuses.
    private BoundType? PlaceType(int start, int end, BoundType? standing, bool late, ref ComparisonFailureKind conflict)
    {
        if (start == end)
        {
            return standing; // A place with no part: unbound unless a Type above stands here (u4m, e1).
        }

        if (end - start == 1 && Core(this.positionParts[start]).Node! is RangeKoto range && IsMixedRange(range))
        {
            return standing ?? this.IndependentRangeType(range);
        }

        for (var i = start; i < end; i++)
        {
            if (this.PartFailed(this.positionParts[i]))
            {
                return standing; // SPEC 23.1.2: a failed part is no evidence (rule W); its siblings are checked at the selection.
            }
        }

        var scope = this.ConstraintScope(this.positionParts[start].Location);
        var common = this.PositionType(start, end, scope, this.positionParts[start].Location, out var typed, out var failure, out var structure);
        if (structure is not null)
        {
            common = structure; // SPEC 15.6.1 (P7-F14 2, C1): only the Origins are unknown; the structure stays evidence.
            conflict = JoinFailure(conflict, failure);
        }

        if ((typed && common is null) || (common is not null && standing is not null && !this.SameBinding(common, standing)))
        {
            conflict = ComparisonFailureKind.Shape; // SPEC 10.8: two bindings of one place disagree in structure: refused.
            return null;
        }

        var known = standing ?? common;
        if (this.PartsShape(start, end) is not { } shape)
        {
            return common ?? standing ?? (late ? this.PlaceOwnType(start, end, ref conflict) : null); // SPEC 4.3.1: a typed part's Type is the place's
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
                var type = this.PlaceType(child, this.positionParts.Count, known is null ? null : ExpectedChild(shape, i, known), late, ref conflict);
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
                return common ?? standing; // N4: a literal beside a typed part forms no binding yet (PLAN G378)
            }

            // SPEC 4.3.1: a Type standing here fixes the skeleton, a list literal's fixed-array kind included (R1).
            var parts = children.AsSpan(0, count);
            return standing is null ? this.ShapeType(fill ?? shape, parts) : this.types.Rebuild(standing, parts, standing.Origin, (BoundOrigin[])standing.OriginArguments);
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
    // unbound without waiting. Under a written skeleton (`written`, a declaration's root: ReadHoles through WrittenAt; R7-I2 e2) a
    // written fixed level first fixes the place's kind and one length, as a fill does (LevelFits), and each child place takes its
    // written element; a part that misses the level, a written length that fails, or a place under a written level or element hole that
    // forms nothing from its parts leaves the place nothing (each miss in writtenMisses, its root recording it, RecordAgainst), while its
    // child place is still formed, so each written level below is judged on its own (SPEC 23.1.2).
    private BoundType? FormPlaces(
        int start, int end, BindingScope scope, QuerySite site, Koto? written, ref PartsConflict conflict, ref ComparisonFailureKind failure, ref Koto? cause)
    {
        var failed = false;
        for (var i = start; i < end;)
        {
            if (this.PartFailed(this.positionParts[i]))
            {
                failed = true;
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

        var level = written as FixedArrayTypeKoto;
        BoundLength? length = null;
        if (level is not null && !this.LevelFits(start, ref end, level, scope, ref cause, out length))
        {
            var child = this.positionParts.Count;
            this.AddPartsAt(start, end, 0);
            _ = this.FormPlaces(child, this.positionParts.Count, scope, site, ArrayShapeSyntax(level.ElementType), ref conflict, ref failure, ref cause);
            this.ClosePosition(child);
            return null; // The level forms nothing; its child place is still formed (each written level below judged on its own).
        }

        var common = this.PositionType(start, end, scope, site, out var typed, out var kind, out _);
        if (typed)
        {
            // SPEC 4.3.1 Places (P1): the typed parts' Type stands at the places of an aggregate part beside them, met there without
            // adaptation (PlaceType, the rule's one owner); a disagreement in structure or Semantics is reported (Standing), not judged.
            failure = JoinFailure(failure, kind);
            if (common is not null && this.PartsShape(start, end) is not null)
            {
                var places = ComparisonFailureKind.None;
                _ = this.PlaceType(start, end, common, late: false, ref places);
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
                        var part = this.FormPlaces(
                            child, this.positionParts.Count, scope, site, level is null ? null : ArrayShapeSyntax(level.ElementType), ref conflict, ref failure, ref cause);
                        this.ClosePosition(child);
                        formed &= part is not null;
                        children[i] = part!;
                    }

                    // A written fixed level is its place's fixed kind, as a fill is (ShapeType).
                    return !formed ? null : length is { } fixedLength ? this.FixedArrayType(children[0], fixedLength) : this.ShapeType(fill ?? shape, children.AsSpan(0, count));
                }
                finally
                {
                    this.typeScratch.Return(children, clearArray: true);
                }
            }

            if (level is not null)
            {
                var element = ArrayShapeSyntax(level.ElementType);
                this.writtenMisses.Add((element, element, null)); // Empty literals only: no evidence for the written element.
                return null;
            }
        }

        var gathered = this.ownTypeParts.Count;
        common = this.DefaultsType(start, end, scope, site, out var conflicts);
        conflict |= conflicts ? PartsConflict.Defaults : PartsConflict.None;
        if (common is null && !conflicts && !failed && written is not null && IsArrayHole(written) && this.ownTypeParts.Count == gathered)
        {
            this.writtenMisses.Add((written, written, null)); // The written element hole's place forms nothing (SPEC 4.3.1: no element Type).
        }

        return common;
    }

    // SPEC 4.3.1 bullet 2, 12.3.1, 23.1.2 (R7-I2 e2): whether a written fixed level fits its place [start, end), the one decider of the
    // level's verdict (FormPlaces reads it). It fits with `length` its one length (the written one, or at a length hole or a failed written
    // length the first part's, PartLength), or with none at a length hole while no part has one (each waits: a nested call, a join or an
    // anonymous function is checked at the formed Type, and the hole reads the Type the place forms). It does not fit where a part misses
    // it: a part of no fixed-array Type or kind (a typed part, a Tuple, Dictionary or scalar literal) is the miss `(part, level, null)` and
    // no part here (removed, as a failed part is: it gives the child place nothing); a part of another length is the miss `(part, level,
    // the place's length)`, each at a written length (12.3.1 checks each part) and the first at a hole (the hole's one conflict); a written
    // length that fails (its own record) gives the place no length and no part's length is judged against it: the parts' one length forms
    // the place, and a disagreement, or no part with a length, rests it on that length (its `cause`; SPEC 4.3.1, rule W). Misses go to
    // writtenMisses. Lengths compare by reference, as SkeletonsAgree compares FillCount.
    private bool LevelFits(int start, ref int end, FixedArrayTypeKoto level, BindingScope scope, ref Koto? cause, out BoundLength? length)
    {
        var hole = IsArrayHole(level.Length);
        length = hole ? null : this.BindLength(level.Length, scope);
        var failed = !hole && length is null;
        var fits = true;
        var conflict = false;
        for (var i = start; i < end;)
        {
            var part = Core(this.positionParts[i]).Node!;
            var own = this.PartLength(part);
            if (own is null && (IsUnfittedLiteral(part) || LiteralPartCount(part) >= 0 || this.TypedPositionPart(part) is not null))
            {
                this.writtenMisses.Add((part, level, null));
                this.positionParts.RemoveAt(i);
                end--;
                fits = false;
                continue;
            }

            i++;
            if (own is null || conflict)
            {
                continue;
            }

            length ??= own;
            if (!ReferenceEquals(own, length))
            {
                conflict = hole || failed;
                fits = false;
                if (failed)
                {
                    cause ??= level.Length;
                    continue;
                }

                this.writtenMisses.Add((part, level, length));
            }
        }

        if (failed && fits && length is null)
        {
            cause ??= level.Length;
            fits = false;
        }

        return fits;
    }

    // A part's length at a written fixed level (LevelFits, RecordMiss): a typed part's fixed-array length, a list literal's count or
    // a fill's length; null for any other part.
    private BoundLength? PartLength(Koto part)
    {
        if (this.TypedPositionPart(part) is { } type)
        {
            return type.Kind == BoundTypeKind.FixedArray ? type.LengthExpression ?? this.InternLength(LengthOperation.Constant, type.Length) : null;
        }

        return part is not ArrayLiteralKoto literal || !this.IsAggregatePart(literal) ? null
            : literal.FillLength is null ? this.InternLength(LengthOperation.Constant, literal.Elements.Count) : HirTables.FillCount(literal);
    }

    // SPEC 14.9.2 step 3, 4.3.1 Places, 10.2, 10.5.1 (R7-M221; the owner's O-408 (a); the owner's O-679 (B)): the common Type of the own
    // Types of [start, end): its literals' defaults (at every place, a whole's included, they apply first and reach a nested call
    // checkable against them: SPEC 4.3.1 bullet 3, 14.9.2 step 3); with none, those of its waiting parts of the first row of
    // JoinOwnTypeRows that holds one (its nested calls, else its anonymous functions), which only binding them alone gives, so the walk
    // gathers them (ownTypeParts) and forms none now, their root taking them (TakeOwnTypes). Never with no part; `conflicts` tells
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
                    if (this.AwaitedKind(this.positionParts[i]) == JoinOwnTypeRows[row])
                    {
                        this.ownTypeParts.Add(this.positionParts[i].Node!);
                    }
                }
            }

            return end == start ? BoundType.Never : null;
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
}
