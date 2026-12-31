// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly InferredArrayLengthRows inferredArrayLengths;
    private readonly ArrayInferenceShapeRows arrayInferenceShapes;

    private enum ArrayInferenceProblem : byte
    {
        Element,
        Length,
        LengthConflict,
        FixedArrayRequired,
    }

    // A negative length exists only in an initializer expectation, never in a completed Type. There is no inference
    // variable or inverse length solver: literal counts and complete result Types supply each written length hole.
    private static bool HasArrayLengthHole(BoundType type)
        => type.Kind == BoundTypeKind.FixedArray && (type.Length < 0 || HasArrayLengthHole(type.Components[0]));

    private static bool IsArrayHole(Koto syntax) => syntax is TypeSemanticsKoto { Type: null, Identifier: "_" };

    private static Koto ArrayShapeSyntax(Koto syntax)
    {
        while (true)
        {
            if (syntax is ParenthesizedTypeKoto parentheses)
            {
                syntax = parentheses.Type;
            }
            else if (syntax is TypeSemanticsKoto { SemanticsKind: SemanticsKind.Owner, SemanticsParameter: null, Type: { } inner })
            {
                syntax = inner;
            }
            else
            {
                return syntax;
            }
        }
    }

    // SPEC 4.3.1, 10.2 (PLAN G1116, G1123 (a); R7-M221): whether a list literal without a fixed-array or Array expectation takes its own
    // Type by the place rule now (BindIndependentArrayLiteral), the position's fit judging that Type as it judges a fill's or a Dictionary
    // literal's; at a place decided later an empty one waits there, as one whose elements establish no Type does, and AwaitsFor publishes
    // its wait (PartsAwait). One place decides its Type where no implemented rule does, and keeps the located Unsupported_Kd (the owner's
    // O-449 (a)): an abstract expectation (BoundType.IsAbstract: a Type parameter, a projection or a pair term, a pair layer or a pair
    // target, still abstract after the scope's identity premises are substituted), which has no form for SPEC 4.3.1 to take the literal's
    // from (8.2.3: an abstract Type takes the form its binding, a completed projection or its admitted set fixes, which the fit does not
    // resolve). PLAN G1123 (b) removes it: with a pair target's identity premises substituted before this dispatch as a Type parameter's
    // are, only an expectation with no array form is left abstract, which the place rule and the fit then judge.
    private static bool TypedByPlaceRule(BoundType? expected) => expected?.IsAbstract != true;

    // SPEC 4.3.1: a hole or dimension the initializer leaves undetermined or contradicts, with its closed reason, the syntax that supplies or
    // requires the evidence (Related) and, for a conflict, the sides it compared: a dimension's two lengths, or the Type found where the
    // annotation requires a fixed array.
    private void RecordArrayInference(Koto node, ArrayInferenceProblem reason, Koto related, ReadOnlySpan<ProblemFact> sides)
    {
        Span<ProblemFact> facts = [new(ProblemFactKind.Reason, SourceRef.Of(node), (long)reason), new(ProblemFactKind.Related, this.FactSite(related), 0), default, default];
        sides.CopyTo(facts[2..]);
        this.Record(node, BindingRequirement.ArrayAnnotationInference, facts[..(2 + sides.Length)]);
    }

    private Koto? MissingArrayElementCause(ArrayLiteralKoto literal)
    {
        if (!this.arrayInferenceShapes.TryGetValue(literal, out var shape))
        {
            return null;
        }

        while (shape is FixedArrayTypeKoto array)
        {
            shape = ArrayShapeSyntax(array.ElementType);
        }

        return IsArrayHole(shape) && HirTables.State(shape) == BindingState.Invalid ? shape : null;
    }

    // SPEC 4.3.3: a fill is the array literal of one element at its written length: its value is typed as an element is, by the expected
    // element Type (BindContextualArrayLiteral), else by the place rule, at a classified position as a whole that waits
    // (BindIndependentArrayLiteral). Its value is bound also where its length fails (SPEC 23.1.2).
    private BoundType? BindArrayFill(ArrayLiteralKoto fill, BindingScope scope, BoundType? expected)
    {
        var length = this.BindLength(fill.FillLength!, scope);
        HirTables.WriteFillCount(fill, length);
        if (length is not null)
        {
            return expected?.Kind == BoundTypeKind.FixedArray ? this.BindContextualArrayLiteral(fill, scope, expected) : this.BindIndependentArrayLiteral(fill, scope);
        }

        // A failed length explains the fill, as a failed value does; a length syntax that binds but is no length keeps the formation failure.
        var value = this.BindNode(fill.Elements[0], scope, expected?.Kind == BoundTypeKind.FixedArray ? expected.Components[0] : null);
        var failed = value is null && HirTables.State(fill.Elements[0]) != BindingState.Resolved ? fill.Elements[0]
            : HirTables.State(fill.FillLength!) != BindingState.Resolved ? fill.FillLength : null;
        return failed is not null ? this.CompleteDependent(fill, failed) : this.Record(fill, BindingRequirement.InvalidTypeFormation, []);
    }

    // The end of an array literal at the Type its elements formed: SPEC 4.3.3: a fill's element Type must be Copy.
    private BoundType? CompleteArrayLiteral(ArrayLiteralKoto literal, BoundType type)
    {
        if (literal.FillLength is not null)
        {
            var element = type.Components[0];
            if (this.ProveCopy(element, this.ConstraintScope(literal), this.CopySite(literal, literal.Elements[0])) is not ConstraintProof.Proven and var copyProof)
            {
                if (!this.ProofRestsOnLimit(literal, copyProof))
                {
                    this.FailConstraint(literal, copyProof == ConstraintProof.Error ? this.TakeFailedCause().Use : null);
                }

                return null;
            }

            this.OweCopy(element, literal);
        }

        return Complete(literal, this.EndPlace(literal, type)!);
    }

    // SPEC 4.3.1, 12.3.1: the expected element Type is every element's expected Type, so each element is checked against it by the fit's
    // structural part on the Type its adaptation gave (BindNode; FitsStructuralPartAt) and a misfit is recorded at that element. The
    // place's Type is the fitting elements' common Type (PlaceCommonType) with the expected element Type's stated Origins (StatedPlaceType):
    // its omitted ones keep the elements' meet, the evidence InferLocalOrigins reads, which the expectation itself would erase. After the
    // whole meet, each fitting element's use-site fit to that Type forms its Origin rows (SPEC 15.3.6: a variable's bounds are checked
    // against its candidate), so they do not depend on source order (PLAN G1379), at every site, on the Type the element's adaptation gave.
    private BoundType? BindContextualArrayLiteral(ArrayLiteralKoto literal, BindingScope scope, BoundType expected)
    {
        BoundType? element = null;
        var complete = true;
        var adapted = this.RentTypes(literal.Elements.Count);
        BoundType place;
        try
        {
            for (var i = 0; i < literal.Elements.Count; i++)
            {
                this.PropagateBound(literal.Elements[i], expected.Components[0]);
                var actual = this.BindNode(literal.Elements[i], scope, expected.Components[0]);
                if (actual is null)
                {
                    complete = false;
                }
                else if (!this.FitsStructuralPartAt(actual, expected.Components[0], literal.Elements[i], scope, out var misfit))
                {
                    this.FailMismatch(literal.Elements[i], literal.Elements[i], actual, expected.Components[0], misfit);
                    complete = false;
                }
                else if (!ReferenceEquals(actual, BoundType.Never))
                {
                    var failure = default(ComparisonFailure);
                    var common = element is null ? actual : this.PlaceCommonType(element, actual, this.ChildOf(PlaceAt(literal), 1), out failure);
                    if (common is null)
                    {
                        this.FailMismatch(literal.Elements[i], literal.Elements[i], actual, element!, failure);
                        complete = false;
                    }
                    else
                    {
                        element = common;
                        adapted[i] = actual;
                    }
                }
            }

            place = element is null ? expected.Components[0] : this.StatedPlaceType(element, expected.Components[0]);
            var owned = element is not null;
            for (var i = 0; owned && i < literal.Elements.Count; i++)
            {
                var part = literal.Elements[i];
                if (adapted[i] is { } actual && !this.FitsValueAt(actual, place, part, out var failure))
                {
                    this.FailMismatch(part, part, actual, place, failure);
                    complete = false;
                }
            }
        }
        finally
        {
            this.typeScratch.Return(adapted, clearArray: true);
        }

        if (literal.FillLength is null && expected.Kind == BoundTypeKind.FixedArray && (expected.LengthExpression is not null || (expected.Length >= 0 && expected.Length != literal.Elements.Count)))
        {
            return this.Record(literal, BindingRequirement.TypeMismatch, GuessedPart(literal, expected.Length) is { } guess ? [this.Cause(guess)] : []);
        }

        if (!complete)
        {
            return this.CompleteUntyped(literal);
        }

        var count = expected.Kind == BoundTypeKind.FixedArray ? literal.Elements.Count : expected.Length;
        var type = HirTables.FillCount(literal) is { } length ? this.FixedArrayType(place, length) // A fill's own length, which its position's fit judges.
            : this.types.Intern(expected.Kind, expected.Symbol, expected.Semantics, [place], count);
        return this.CompleteArrayLiteral(literal, type);
    }

    private void InferArrayAnnotation(Koto syntax, Koto initializer, BindingScope scope)
    {
        var hole = ArrayShapeSyntax(syntax);
        if (hole is not FixedArrayTypeKoto)
        {
            return;
        }

        var lengthHole = false;
        while (hole is FixedArrayTypeKoto array)
        {
            lengthHole |= IsArrayHole(array.Length);
            hole = ArrayShapeSyntax(array.ElementType);
        }

        if (!lengthHole && !IsArrayHole(hole))
        {
            return;
        }

        BoundType? established = null;
        BoundType? literalDefault = null;
        var gathered = this.ArrayElementEvidence(syntax, initializer, scope, ref established, ref literalDefault, out var failed);
        if (IsArrayHole(hole))
        {
            if (gathered && (established ?? literalDefault) is { } element)
            {
                Complete(hole, element);
            }
            else
            {
                if (failed is not null)
                {
                    this.CompleteDependent(hole, failed);
                }
                else
                {
                    this.RecordArrayInference(hole, ArrayInferenceProblem.Element, initializer, []);
                }
            }
        }

        for (var shape = ArrayShapeSyntax(syntax); shape is FixedArrayTypeKoto array; shape = ArrayShapeSyntax(array.ElementType))
        {
            if (IsArrayHole(array.Length) && !this.inferredArrayLengths.ContainsKey(array.Length))
            {
                if (failed is not null)
                {
                    this.CompleteDependent(array.Length, failed);
                }
                else
                {
                    this.RecordArrayInference(array.Length, ArrayInferenceProblem.Length, initializer, []);
                }
            }
        }
    }

    // Only a known leaf supplies an expectation. `_` alone does not demand another fixed dimension or select an element
    // Type for an otherwise unconstrained generic call. Ordinary candidate inference receives the written structure.
    private BoundType? ArrayAnnotationExpectation(Koto shape, BindingScope scope, BoundType? inferredElement = null)
    {
        shape = ArrayShapeSyntax(shape);
        if (shape is not FixedArrayTypeKoto array)
        {
            return IsArrayHole(shape) ? inferredElement : this.BindType(shape, scope);
        }

        if (this.ArrayAnnotationExpectation(array.ElementType, scope, inferredElement) is not { } element)
        {
            return null;
        }

        var length = IsArrayHole(array.Length) ? this.inferredArrayLengths.GetValueOrDefault(array.Length) : this.BindLength(array.Length, scope);
        return this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [element], length is null ? -1 : length.IsConstant ? length.Value : 0, lengthExpression: length is { IsConstant: false } ? length : null);
    }

    private bool InferArrayLength(FixedArrayTypeKoto array, BoundLength length, Koto source)
    {
        if (!IsArrayHole(array.Length))
        {
            return true;
        }

        if (length.IsConstant && length.Value < 0)
        {
            return true; // An empty contextual literal with an unknown nested dimension supplies no length evidence.
        }

        if (this.inferredArrayLengths.TryGetValue(array.Length, out var previous) && !ReferenceEquals(previous, length))
        {
            var site = SourceRef.Of(source);
            this.RecordArrayInference(source, ArrayInferenceProblem.LengthConflict, array.Length, [new(ProblemFactKind.Actual, site, this.report.Keep(length)), new(ProblemFactKind.Expected, site, this.report.Keep(previous))]);
            return false;
        }

        this.inferredArrayLengths[array.Length] = length;
        Complete(array.Length, BoundType.ISize);
        return true;
    }

    private BoundType CompleteArrayExpectation(BoundType expected, BoundType actual)
    {
        if (!HasArrayLengthHole(expected) || actual.Kind != BoundTypeKind.FixedArray)
        {
            return expected;
        }

        var element = this.CompleteArrayExpectation(expected.Components[0], actual.Components[0]);
        return this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [element], expected.Length < 0 ? actual.Length : expected.Length, lengthExpression: expected.Length < 0 ? actual.LengthExpression : expected.LengthExpression);
    }

    // SPEC 4.3.1 Places: a literal no expected Type and no decider reaches (none, or a constructed Type no array literal has, whose fit
    // then fails at the position; TypedByPlaceRule) is a whole's root: its places form its Type (RootType, Places' FormPlaces), an
    // Array<T> or a fill's fixed array, at which each waiting part is bound (14.9.2 step 3). Call arguments keep candidate-local fitting
    // and never take it: at a classified position the literal waits whole (WaitsAsWhole). Every element is bound, also after a failed one
    // (SPEC 23.1.2), as a Dictionary literal's parts are (RootType).
    private BoundType? BindIndependentArrayLiteral(ArrayLiteralKoto literal, BindingScope scope)
    {
        // SPEC 10.5.1 ¶1-2, 14.9.2 step 3, 4.3.1 Places (PLAN G924 B2, G394/G443): at a classified position the literal waits whole
        // (WaitsAsWhole), its elements bound on their own: they meet at its decider's places (WholeEvidence, JudgeOwn, RootType), never
        // as an independent literal's elements.
        if (this.WaitsAsWhole(literal, scope))
        {
            return null;
        }

        if (this.RootType(literal, scope) is not { } type)
        {
            return null;
        }

        var complete = true;
        for (var i = 0; i < literal.Elements.Count; i++)
        {
            complete &= this.RequireAtPosition(literal.Elements[i], scope, type.Components[0]) is not null;
        }

        // SPEC 23.1.2: an element that fails at the formed Type leaves the literal no Type, as a Dictionary literal's part and a
        // contextual literal's element do (BindDictionaryLiteral, BindContextualArrayLiteral).
        return complete ? this.CompleteArrayLiteral(literal, type) : this.CompleteUntyped(literal);
    }

    // SPEC 4.3.1 Places, 14.9.2 steps 2-3, 23.1.2 (R7-I2 e1): a collecting literal's root, an array or Dictionary literal no expected Type
    // and no decider reaches. Its parts are reached with the literal as their decider (collectingElements: its whole literals, unfitted
    // literals, joins, nested calls, Cases, anonymous functions and references that need S wait for it, DecidedLater), then its places form
    // its Type (FormRoot), its waiting nested calls,
    // then its anonymous functions, taking their own Types where they form nothing (TakeOwnTypes), as at a join's root. Returns the
    // formed Type over the waiting parts too, each bound at its place as a join's waited source is (PlaceWaited), at which its caller fits
    // each part (RequireAtPosition). A conflict among its places' typed parts or shapes, among
    // their literal defaults or of a standing Type is the literal's own record (FailJoin), else a failed part is its cause
    // (CompleteDependent); either way its waiting parts are bound as a failed join's are (BindWithoutType), and null is
    // returned.
    private BoundType? RootType(Koto literal, BindingScope scope)
    {
        var collecting = this.collectingElements;
        this.collectingElements = literal;
        var count = LiteralPartCount(literal);
        for (var i = 0; i < count; i++)
        {
            _ = this.BindNode(LiteralPart(literal, i, out _), scope);
        }

        this.collectingElements = collecting;
        var own = this.ownTypeParts.Count;
        var kind = ComparisonFailureKind.None;
        Koto? cause = null;
        var type = this.FormRoot(PlaceAt(literal), literal, null, ref kind, ref cause);
        if (this.TakeOwnTypes(own, null))
        {
            type = this.FormRoot(PlaceAt(literal), literal, null, ref kind, ref cause);
        }

        this.CloseOwnTypes(own);

        // SPEC 14.9.2 step 4, 6.5.2, 10.5.3, 23.1.2: where nothing forms a Type, each part that awaits one by its kind and has none of its own (a
        // Case, a reference that needs S) is bound without, as at a join, for its own record, on which the places then rest.
        var untypable = false;
        for (var i = 0; i < count && type is null && kind == ComparisonFailureKind.None && cause is null; i++)
        {
            untypable |= LiteralPart(literal, i, out _) is var part && (this.AwaitsFor(part) & Awaiting.Call) != 0 && this.BindWithoutType(part, null, out _);
        }

        if (untypable)
        {
            type = this.FormRoot(PlaceAt(literal), literal, null, ref kind, ref cause);
        }

        if (kind == ComparisonFailureKind.None && cause is null)
        {
            // SPEC 4.3.1, 10.5.1, 23.1.2: a part with no own Type (an empty literal or `null`, `[([], 1)]`) may leave a place formed by
            // nothing: the miss names the first such part, and rests on the record that part gets.
            if (type is null)
            {
                Koto? untyped = null;
                for (var i = 0; i < count && untyped is null; i++)
                {
                    untyped = LiteralPart(literal, i, out _) is var part && HirTables.TypeOf(part) is null ? part : null;
                }

                return this.RecordPending(literal, BindingRequirement.MissingType, this.FailedInput(untyped) is { } input ? [input] : []);
            }

            Span<BoundType> places = [type.Components[0], type.Components[type.Components.Count - 1]]; // An Array's one place, a Dictionary's two.
            for (var i = 0; i < count; i++)
            {
                var part = LiteralPart(literal, i, out var place);
                places[place] = (this.WaitsUnbound(part, out _) ? this.PlaceWaited(part, type.Components[place * (type.Components.Count - 1)], places[place], this.ChildOf(PlaceAt(literal), place + 1), out _) : null) ?? places[place];
            }

            return this.types.Rebuild(type, places[..type.Components.Count], type.Origin, (BoundOrigin[])type.OriginArguments);
        }

        var failure = kind != ComparisonFailureKind.None ? literal : cause!;
        for (var i = 0; i < count; i++)
        {
            _ = this.BindWithoutType(LiteralPart(literal, i, out _), failure, out _);
        }

        return kind != ComparisonFailureKind.None ? this.FailJoin(literal, kind) : this.CompleteDependent(literal, cause!);
    }

    // SPEC 4.3.1 Places, 14.9.2 step 2, 13.4 (DECISIONS BU-43): the root formation of `site`: a collecting literal over itself (`first`), or
    // an operation over its two operands, as two sources of a selection: the joins they hold are judged first
    // (JudgeHeld, post-order, as a join's root's JudgeNested), then their places form the Type (FormPlaces).
    // `kind` is its own conflict's (its typed parts' or shapes', Shape for a conflict among literal defaults or of a standing Type,
    // which no outer constraint changes at a root), `cause` its first failed part; the Type is null with either.
    private BoundType? FormRoot(PlaceSite site, Koto first, Koto? second, ref ComparisonFailureKind kind, ref Koto? cause)
    {
        this.JudgeHeld(first);
        if (second is not null)
        {
            this.JudgeHeld(second);
        }

        var start = this.positionParts.Count;
        this.AddResultPart(first);
        if (second is not null)
        {
            this.AddResultPart(second);
        }

        var conflict = PartsConflict.None;
        kind = ComparisonFailureKind.None;
        cause = null;
        var type = this.FormPlaces(start, this.positionParts.Count, this.ConstraintScope(site.Site.Node!), site, ref conflict, ref kind, ref cause);
        this.ClosePosition(start);
        if ((conflict & (PartsConflict.Defaults | PartsConflict.Standing)) != 0)
        {
            kind = JoinFailure(kind, ComparisonFailureKind.Shape);
        }

        return kind == ComparisonFailureKind.None && cause is null ? type : null;
    }

    private bool ArrayElementEvidence(Koto shape, Koto source, BindingScope scope, ref BoundType? established, ref BoundType? literalDefault, out Koto? failed)
    {
        failed = null;
        shape = ArrayShapeSyntax(shape);
        source = KotoHelper.UnwrapParentheses(source);
        if (shape is FixedArrayTypeKoto array && source is ArrayLiteralKoto literal)
        {
            if (literal.Elements.Count == 0)
            {
                this.arrayInferenceShapes[literal] = shape;
            }

            var length = literal.FillLength is { } fill ? this.BindLength(fill, scope) : this.InternLength(LengthOperation.Constant, literal.Elements.Count);
            if (length is null || !this.InferArrayLength(array, length, source))
            {
                failed = length is null ? literal.FillLength : source;
                return false;
            }

            for (var i = 0; i < literal.Elements.Count; i++)
            {
                if (!this.ArrayElementEvidence(array.ElementType, literal.Elements[i], scope, ref established, ref literalDefault, out failed))
                {
                    return false;
                }
            }

            return true;
        }

        if (shape is not FixedArrayTypeKoto && !IsArrayHole(shape))
        {
            return true; // Ordinary contextual Binding will fit known leaves after all lengths are established.
        }

        if (IsArrayHole(shape) && IsUnfittedLiteral(source))
        {
            literalDefault ??= this.LiteralDefault(source);
            return true;
        }

        var expectation = this.ArrayAnnotationExpectation(shape, scope);
        var target = source is LabeledKoto label ? label.Target : source;
        if (expectation is null && shape is FixedArrayTypeKoto && target is IfKoto or MatchKoto or BlockExpressionKoto or LoopKoto)
        {
            // Preserve written dimensions through result-producing syntax even when its leaf Type is a hole. Result
            // inference gathers the same array evidence after Pattern bindings exist, then fits the ordinary bodies.
            this.arrayInferenceShapes[target] = shape;
        }

        var actual = this.BindNode(source, scope, expectation);
        if (actual is null)
        {
            failed = source;
            return false;
        }

        if (ReferenceEquals(actual, BoundType.Never))
        {
            return true;
        }

        // A typed initializer contributes its complete element Type. Dimensions
        // are checked by ordinary fitting after the annotation is complete.
        while (shape is FixedArrayTypeKoto nested)
        {
            if (actual.Kind != BoundTypeKind.FixedArray)
            {
                var site = SourceRef.Of(source);
                this.RecordArrayInference(source, ArrayInferenceProblem.FixedArrayRequired, nested, [new(ProblemFactKind.Actual, site, this.report.Keep(actual)), new(ProblemFactKind.ExpectedForm, site, (long)MismatchForm.FixedArray)]);
                failed = source;
                return false;
            }

            if (!this.InferArrayLength(nested, actual.LengthExpression ?? this.InternLength(LengthOperation.Constant, actual.Length), source))
            {
                failed = source;
                return false;
            }

            actual = actual.Components[0];
            shape = ArrayShapeSyntax(nested.ElementType);
        }

        if (!IsArrayHole(shape))
        {
            return true;
        }

        var failure = default(ComparisonFailure);
        var common = established is null ? actual : this.PlaceCommonType(established, actual, source, out failure);
        if (common is null)
        {
            this.FailMismatch(source, source, actual, established!, failure);
            failed = source;
            return false;
        }

        established = common;
        return true;
    }

    /// <summary>The `inferredArrayLengths` family's one accessor (DECISIONS BU-220): a pass family, the length an initializer supplied for
    /// a written length hole `_` (SPEC 4.3.1), kept in the hole's module's NodeColumns at its SyntaxId (null for none). Its members keep the
    /// names its readers use.</summary>
    private readonly struct InferredArrayLengthRows(Binding binding)
    {
        internal BoundLength this[Koto hole]
        {
            set => HirTables.Of(hole).Families.InferredArrayLengths.Ref(hole.SyntaxId, binding) = value;
        }

        internal bool ContainsKey(Koto hole) => this.GetValueOrDefault(hole) is not null;

        internal bool TryGetValue(Koto hole, [NotNullWhen(true)] out BoundLength? length) => (length = this.GetValueOrDefault(hole)) is not null;

        internal BoundLength? GetValueOrDefault(Koto hole)
            => hole.SyntaxOwner is { } table ? HirTables.In(table).Families.InferredArrayLengths.Get(hole.SyntaxId, binding) : null;
    }

    /// <summary>The `arrayInferenceShapes` family's one accessor (DECISIONS BU-220): a pass family, the written fixed-array shape an empty
    /// literal or a result-producing target takes its array evidence from (SPEC 4.3.1, 14.9.2), kept in the target's module's NodeColumns
    /// at its SyntaxId (null for none). Its members keep the names its readers use.</summary>
    private readonly struct ArrayInferenceShapeRows(Binding binding)
    {
        internal Koto this[Koto target]
        {
            set => HirTables.Of(target).Families.ArrayInferenceShapes.Ref(target.SyntaxId, binding) = value;
        }

        internal bool TryGetValue(Koto target, [NotNullWhen(true)] out Koto? shape)
            => (shape = target.SyntaxOwner is { } table ? HirTables.In(table).Families.ArrayInferenceShapes.Get(target.SyntaxId, binding) : null) is not null;
    }
}
