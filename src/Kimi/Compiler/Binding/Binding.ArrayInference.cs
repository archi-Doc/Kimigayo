// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// ArrayInference (SPEC 4.3.1 Array literals and annotation holes, 4.3.3, 12.3.1): an array literal's and a fill's Type, and an
// initialized local's written holes.
// - Responsibility: a fill and a list literal at an expected Type (BindArrayFill, BindContextualArrayLiteral); a collecting literal's
//   root (BindIndependentArrayLiteral, RootType, FormRoot over Places' FormPlaces); an initialized local's annotation with holes
//   (ReadHoles): without an element hole an expectation for the initializer (ArrayAnnotationExpectation), with one the initializer
//   bound as its whole's root with the written skeleton standing at its places (`holes`, WrittenAt); each hole then reads its place in
//   the initializer's Type (ReadLevel), and each independent miss of the written skeleton is recorded once (RecordAgainst).
// - Inputs: the literal and its expected Type, or none; the declaration's annotation and initializer.
// - Outputs: the literal's Type, or none with its record or the input it rests on; each hole completed (ISize for a length, its place's
//   Type for an element), recorded (ArrayAnnotationInference_Kd: Element, Length, LengthConflict, FixedArrayRequired; a written length's
//   miss is 12.3.1's TypeMismatch_Kd) or resting on its cause; ReadHoles' fact that its binding of the initializer formed no Type, final
//   in the pass (SPEC 23.1.2: its one reader, BindVariable, binds the initializer no more).
// - Invariants: a hole takes its Type only from the initializer's Type; a negative length exists only in an expectation and in the Type
//   of an initializer that leaves that dimension without evidence (S5, removed by the expected-result row: DECISIONS R7-M<e2>);
//   `holes` is set only within ReadHoles, around its one BindNode and the holes' reading (ReadLevel).
// - Prohibitions: no state about a hole beside its own completion (no pass family or side table); no walk of the initializer beside its
//   binding; no callee signature read here (a written part reaches it as an expectation).
public sealed partial class Binding
{
    // SPEC 4.3.1, 12.3.1, 23.1.2 (R7-I2 e2): the misses of the written skeleton a root's formation finds (a part of no fixed-array kind or
    // of another length than its written level's, a place under it that forms nothing), appended by Places' level and element rows and
    // recorded by that root (RecordAgainst), which closes its range, as ownTypeParts are taken by their root.
    private readonly List<(Koto At, Koto Written, BoundLength? Length)> writtenMisses = new();

    // SPEC 4.3.1's hole paragraph: the initializer ReadHoles binds as its whole's root and the annotation whose written skeleton stands at
    // its places (WrittenAt); set around that one BindNode and the holes' reading, as collectingElements is around a collecting root's
    // parts.
    private (Koto Initializer, Koto Annotation)? holes;

    private enum ArrayInferenceProblem : byte
    {
        Element,
        Length,
        LengthConflict,
        FixedArrayRequired,
    }

    // SPEC 4.3.1 (S5, temporary): a written part of an annotation without an element hole is an expectation for the initializer, also
    // through a callee's signature (`let wide: [_ of i64] = zeros()`), so a length hole is a negative length in that expectation
    // (ArrayAnnotationExpectation) and, where no part reaches that dimension, in the initializer's Type, which the hole's Length record
    // explains (ReadLevel); no completed annotation holds one. There is no inference variable or inverse length solver. Removed, with
    // its readers, by the unit that gives a call's expected result as evidence per position of its result pattern (the solver's
    // expected-result row; DECISIONS R7-M<e2>).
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

    // The leaf of a written shape below its fixed levels, and whether a level's length at or below it is a hole (ReadHoles' entry;
    // ReadLevel's written Type).
    private static Koto SkeletonLeaf(Koto shape, out bool lengthHole)
    {
        lengthHole = false;
        for (shape = ArrayShapeSyntax(shape); shape is FixedArrayTypeKoto level; shape = ArrayShapeSyntax(level.ElementType))
        {
            lengthHole |= IsArrayHole(level.Length);
        }

        return shape;
    }

    // SPEC 4.3.1: a hole or dimension the initializer leaves undetermined or contradicts, with its closed reason, the syntax that supplies or
    // requires the evidence (Related) and, for a conflict, the sides it compared: a dimension's two lengths, or the Type found where the
    // annotation requires a fixed array.
    private void RecordArrayInference(Koto node, ArrayInferenceProblem reason, Koto related, ReadOnlySpan<ProblemFact> sides)
    {
        Span<ProblemFact> facts = [new(ProblemFactKind.Reason, SourceRef.Of(node), (long)reason), new(ProblemFactKind.Related, this.FactSite(related), 0), default, default];
        sides.CopyTo(facts[2..]);
        this.Record(node, BindingFailure.ArrayAnnotationInference, facts[..(2 + sides.Length)]);
    }

    private BoundType? BindArrayFill(ArrayLiteralKoto fill, BindingScope scope, BoundType? expected)
    {
        var length = this.BindLength(fill.FillLength!, scope);
        HirTables.WriteFillCount(fill, length);
        var element = this.BindNode(fill.Elements[0], scope, expected?.Kind == BoundTypeKind.FixedArray ? expected.Components[0] : null);
        if (length is not null && element is null && this.Deferred(fill.Elements[0]))
        {
            return Complete(fill, null); // SPEC 14.9.2 step 3 (DECISIONS BU-43): its element waits for its position's Type, and so does the fill.
        }

        if (length is null || element is null)
        {
            // A failed element or length explains the fill (SPEC 23.1.2); a length syntax that binds but is no length keeps
            // the formation failure.
            var failed = element is null && HirTables.State(fill.Elements[0]) != BindingState.Resolved ? fill.Elements[0]
                : length is null && HirTables.State(fill.FillLength!) != BindingState.Resolved ? fill.FillLength : null;
            return failed is not null ? this.CompleteDependent(fill, failed) : this.Fail(fill, BindingFailure.InvalidTypeFormation);
        }

        if (this.ProveCopy(element, fill) is not ConstraintProof.Proven and var copyProof)
        {
            if (!this.ProofRestsOnLimit(fill, copyProof))
            {
                this.FailConstraint(fill);
            }

            return null;
        }

        var type = this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [element], length.IsConstant ? length.Value : 0, lengthExpression: length.IsConstant ? null : length);
        return Complete(fill, type);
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
                else if (!this.FitsStructuralPartAt(actual, expected.Components[0], literal.Elements[i]))
                {
                    this.FailMismatch(literal.Elements[i], literal.Elements[i], actual, expected.Components[0], ComparisonFailure.Shape);
                    complete = false;
                }
                else if (!ReferenceEquals(actual, BoundType.Never))
                {
                    var failure = default(ComparisonFailure);
                    var common = element is null ? actual : this.PlaceCommonType(element, actual, literal, out failure);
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
                if (adapted[i] is { } actual && !this.FitsValueAt(actual, place, part, part, out var failure))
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

        if (expected.Kind == BoundTypeKind.FixedArray && (expected.LengthExpression is not null || (expected.Length >= 0 && expected.Length != literal.Elements.Count)))
        {
            return this.Fail(literal, BindingFailure.TypeMismatch);
        }

        return Complete(literal, complete ? this.types.Intern(expected.Kind, expected.Symbol, expected.Semantics, [place], expected.Kind == BoundTypeKind.FixedArray ? literal.Elements.Count : expected.Length) : null);
    }

    // SPEC 4.3.1's hole paragraph (R7-I2 e2): an initialized local's annotation with holes. Without an element hole it is an expectation
    // for the initializer (ArrayAnnotationExpectation, S5's form; a failed written part gives none, and the holes rest on it); with one the
    // initializer is bound as its whole's root with the written skeleton standing at its places (`holes`: WrittenAt). Each hole then
    // reads its place in the initializer's Type (ReadLevel). The one entry, before the declaration's Origins and BindType (Variables).
    private bool ReadHoles(Koto syntax, Koto initializer, BindingScope scope)
    {
        var hole = SkeletonLeaf(syntax, out var lengthHole);
        if (ArrayShapeSyntax(syntax) is not FixedArrayTypeKoto || (!lengthHole && !IsArrayHole(hole)))
        {
            return false;
        }

        var saved = this.holes;
        BoundType? type;
        var cause = initializer;
        if (IsArrayHole(hole))
        {
            this.holes = (initializer, syntax);
            type = this.BindNode(initializer, scope);
        }
        else
        {
            var expectation = this.ArrayAnnotationExpectation(syntax, scope);
            type = expectation is null ? null : this.BindNode(initializer, scope, expectation);
            cause = expectation is null ? hole : initializer;
            this.holes = (initializer, syntax);
        }

        _ = this.ReadLevel(syntax, type, initializer, cause, scope);
        this.holes = saved;
        return type is null && ReferenceEquals(cause, initializer); // Bound here and formed no Type: final (SPEC 4.3.1, 23.1.2).
    }

    // SPEC 4.3.1 (R7-I2 e2): each hole of the written skeleton `written` reads its place in the initializer's Type `type`, along the
    // annotation's own nodes (no walk of the initializer): a length hole its level's length, the element hole the leaf's Type. A level
    // holding a hole is completed at its written length or the formed one once its element reads (a level holding none is a written
    // Type, BindType's); where its element failed its length hole rests on that element. A negative length at a length hole (S5: no part
    // reached that dimension) or a Never Type at a level determines nothing (RecordMiss); a Type of no fixed array at a level is
    // FixedArrayRequired at the initializer, on which the level's holes rest; with no `type` each hole not already failed rests on `cause`.
    // Returns the level's Type, null where it failed or rests.
    private BoundType? ReadLevel(Koto written, BoundType? type, Koto initializer, Koto cause, BindingScope scope)
    {
        var shape = ArrayShapeSyntax(written);
        if (!IsArrayHole(SkeletonLeaf(shape, out var lengthHole)) && !lengthHole)
        {
            return this.BindType(shape, scope); // A shape holding no hole is a written Type (FormedTypeRows).
        }

        if (type is null)
        {
            this.RestHoles(shape, cause);
            return null;
        }

        if (shape is not FixedArrayTypeKoto level)
        {
            return Complete(shape, type); // The element hole: its place's Type, Never where only Never parts reach it (SPEC 4.3.1).
        }

        if (ReferenceEquals(type, BoundType.Never))
        {
            this.RecordMiss((shape, shape, null)); // A Never level determines neither its length nor its element.
            return null;
        }

        if (type.Kind != BoundTypeKind.FixedArray)
        {
            var site = SourceRef.Of(initializer);
            this.RecordArrayInference(initializer, ArrayInferenceProblem.FixedArrayRequired, level, [new(ProblemFactKind.Actual, site, this.report.Keep(type)), new(ProblemFactKind.ExpectedForm, site, (long)MismatchForm.FixedArray)]);
            this.RestHoles(level, initializer);
            return null;
        }

        if (IsArrayHole(level.Length) && type.Length < 0 && type.LengthExpression is null)
        {
            this.RecordMiss((level, level, null));
            return null;
        }

        var element = this.ReadLevel(level.ElementType, type.Components[0], initializer, cause, scope);
        if (element is null)
        {
            this.RestHoles(level, ArrayShapeSyntax(level.ElementType));
            return null;
        }

        var length = IsArrayHole(level.Length) ? type.LengthExpression ?? this.InternLength(LengthOperation.Constant, type.Length) : this.BindLength(level.Length, scope);
        if (length is null)
        {
            return null; // A written length that fails keeps its record; BindType rests the level on it.
        }

        if (IsArrayHole(level.Length))
        {
            Complete(level.Length, BoundType.ISize);
        }

        return Complete(level, this.FixedArrayType(element, length));
    }

    // Each hole at or below `shape` not yet read or failed rests on `cause` (SPEC 23.1.2).
    private void RestHoles(Koto shape, Koto cause)
    {
        for (shape = ArrayShapeSyntax(shape); shape is FixedArrayTypeKoto level; shape = ArrayShapeSyntax(level.ElementType))
        {
            if (IsArrayHole(level.Length) && HirTables.State(level.Length) == BindingState.Unvisited)
            {
                this.CompleteDependent(level.Length, cause);
            }
        }

        if (IsArrayHole(shape) && HirTables.State(shape) == BindingState.Unvisited)
        {
            this.CompleteDependent(shape, cause);
        }
    }

    // SPEC 4.3.1's hole paragraph, 4.3.3: the written skeleton standing at a root's places, only at the initializer ReadHoles binds (through
    // parentheses and a label) and, a fill typing its value on its own (BindArrayFill), at a fill's value with the written element, the
    // fill's one element place; a nested root or a nested declaration's reads none.
    private Koto? WrittenAt(Koto root)
    {
        if (this.holes is not { } h)
        {
            return null;
        }

        var written = ArrayShapeSyntax(h.Annotation);
        for (var at = h.Initializer; ;)
        {
            var node = ControlFlowExpression(at) ?? KotoHelper.UnwrapParentheses(at);
            if (ReferenceEquals(node, root))
            {
                return written;
            }

            if (node is not ArrayLiteralKoto { FillLength: not null } fill || written is not FixedArrayTypeKoto level)
            {
                return null;
            }

            at = fill.Elements[0];
            written = ArrayShapeSyntax(level.ElementType);
        }
    }

    // SPEC 4.3.1, 12.3.1, 23.1.2 (R7-I2 e2): a root's record of the misses its formation appended from `start` (writtenMisses), each an
    // independent failure recorded once (RecordMiss), closing that range. Returns the first miss's `At`, the root's cause, or null; the root
    // literal's own miss (its written root level's) is the first, since a level's misses precede those of the places below it.
    private Koto? RecordAgainst(int start)
    {
        Koto? first = null;
        for (var i = start; i < this.writtenMisses.Count; i++)
        {
            var at = this.RecordMiss(this.writtenMisses[i]);
            first ??= at;
        }

        this.writtenMisses.RemoveRange(start, this.writtenMisses.Count - start);
        return first;
    }

    // SPEC 4.3.1, 12.3.1 (R7-I2 e2): the one recorder of a part's miss against the written skeleton (RecordAgainst's, and ReadLevel's
    // where a level determines nothing), recorded once: FormRoot and JudgeOwn run again around TakeOwnTypes, so a hole or `At` already
    // failed is not recorded again. `At == Written`, a place under it that formed nothing: Element at the element hole and Length at each
    // length hole at or below `Written`, Related the initializer. Else `At` of no fixed-array Type or kind: FixedArrayRequired at `At`,
    // Related the level. Else `At`'s length disagrees with `Length`: at a length hole LengthConflict at `At` (Related the hole; Actual
    // `At`'s length, Expected `Length`); at a written length 12.3.1's record, TypeMismatch_Kd at `At`, the part checked against its written
    // part as BindContextualArrayLiteral checks a literal's count. ReadLevel records the initializer's own FixedArrayRequired at a level
    // (its Actual is the component it reads). Returns `At`.
    private Koto RecordMiss((Koto At, Koto Written, BoundLength? Length) miss)
    {
        var (at, written, length) = miss;
        if (ReferenceEquals(at, written))
        {
            var initializer = this.holes!.Value.Initializer;
            var shape = ArrayShapeSyntax(written);
            for (; shape is FixedArrayTypeKoto nested; shape = ArrayShapeSyntax(nested.ElementType))
            {
                if (IsArrayHole(nested.Length) && HirTables.State(nested.Length) == BindingState.Unvisited)
                {
                    this.RecordArrayInference(nested.Length, ArrayInferenceProblem.Length, initializer, []);
                }
            }

            if (IsArrayHole(shape) && HirTables.State(shape) == BindingState.Unvisited)
            {
                this.RecordArrayInference(shape, ArrayInferenceProblem.Element, initializer, []);
            }

            return at;
        }

        if (at.BindingFailure != BindingFailure.None)
        {
            return at;
        }

        var site = SourceRef.Of(at);
        var level = (FixedArrayTypeKoto)written;
        if (length is null)
        {
            var actual = HirTables.TypeOf(at) ?? (IsUnfittedLiteral(at) ? this.LiteralDefault(at) : null);
            ProblemFact expectedForm = new(ProblemFactKind.ExpectedForm, site, (long)MismatchForm.FixedArray);
            this.RecordArrayInference(at, ArrayInferenceProblem.FixedArrayRequired, level, actual is null ? [expectedForm] : [new(ProblemFactKind.Actual, site, this.report.Keep(actual)), expectedForm]);
        }
        else if (IsArrayHole(level.Length))
        {
            this.RecordArrayInference(at, ArrayInferenceProblem.LengthConflict, level.Length, [new(ProblemFactKind.Actual, site, this.report.Keep(this.PartLength(at)!)), new(ProblemFactKind.Expected, site, this.report.Keep(length))]);
        }
        else
        {
            this.Fail(at, BindingFailure.TypeMismatch);
        }

        return at;
    }

    // Only a known leaf supplies an expectation (ReadHoles' annotation without an element hole). A length hole does not demand another
    // fixed dimension: it is a negative length (S5). Ordinary candidate inference receives the written structure.
    private BoundType? ArrayAnnotationExpectation(Koto shape, BindingScope scope)
    {
        shape = ArrayShapeSyntax(shape);
        if (shape is not FixedArrayTypeKoto array)
        {
            return this.BindType(shape, scope);
        }

        if (this.ArrayAnnotationExpectation(array.ElementType, scope) is not { } element)
        {
            return null;
        }

        var length = IsArrayHole(array.Length) ? null : this.BindLength(array.Length, scope);
        return this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [element], length is null ? -1 : length.IsConstant ? length.Value : 0, lengthExpression: length is { IsConstant: false } ? length : null);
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
    // Array<T>, at which each waiting part is bound (14.9.2 step 3). Call arguments keep candidate-local fitting and never take it: at a
    // classified position the literal waits whole (WaitsAsWhole). Every element is bound, also after a failed one (SPEC 23.1.2), as a
    // Dictionary literal's parts are (RootType).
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
        return Complete(literal, complete ? type : null);
    }

    // SPEC 4.3.1 Places, 14.9.2 steps 2-3, 23.1.2 (R7-I2 e1): a collecting literal's root, an array or Dictionary literal no expected Type
    // and no decider reaches. Its parts are reached with the literal as their decider (collectingElements: its whole literals, unfitted
    // literals, joins and nested calls wait for it, DecidedLater), then its places form its Type (FormRoot), its waiting nested calls,
    // then its anonymous functions, taking their own Types where they form nothing (TakeOwnTypes), as at a join's root. Returns the
    // formed Type, at which its caller binds each part (RequireAtPosition). A conflict among its places' typed parts or shapes, among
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
        var type = this.FormRoot(literal, ref kind, ref cause);
        if (this.TakeOwnTypes(own))
        {
            type = this.FormRoot(literal, ref kind, ref cause);
        }

        this.CloseOwnTypes(own);
        if (kind == ComparisonFailureKind.None && cause is null)
        {
            // Transitional, R7-E5 (FailUnselected's reason): a part with no own Type (an empty literal or `null`, SPEC 4.3.1, 10.5.1:
            // `[([], 1)]`) may leave a place formed by nothing; the parts stay unbound and the miss keeps the slot's Fail, a Record would
            // publish a dependent miss beside it.
            return type ?? this.Fail(literal, BindingFailure.MissingType, true);
        }

        var failure = kind != ComparisonFailureKind.None ? literal : cause!;
        for (var i = 0; i < count; i++)
        {
            _ = this.BindWithoutType(LiteralPart(literal, i, out _), failure, out _);
        }

        return kind != ComparisonFailureKind.None ? this.FailJoin(literal, kind) : this.CompleteDependent(literal, cause!);
    }

    // SPEC 4.3.1 Places, 14.9.2 step 2 (DECISIONS BU-43): a collecting literal's root formation: the joins its parts hold are judged first
    // (JudgeHeld, post-order, as a join's root's JudgeNested), then the literal's places form its Type (FormPlaces over the literal).
    // `kind` is its own conflict's (its typed parts' or shapes', Shape for a conflict among literal defaults or of a standing Type,
    // which no outer constraint changes at a root), `cause` its first failed part; the Type is null with either.
    private BoundType? FormRoot(Koto literal, ref ComparisonFailureKind kind, ref Koto? cause)
    {
        for (int i = 0, count = LiteralPartCount(literal); i < count; i++)
        {
            this.JudgeHeld(LiteralPart(literal, i, out _));
        }

        var start = this.positionParts.Count;
        this.positionParts.Add(literal);
        var conflict = PartsConflict.None;
        kind = ComparisonFailureKind.None;
        cause = null;
        var misses = this.writtenMisses.Count;
        var type = this.FormPlaces(start, this.positionParts.Count, this.ConstraintScope(literal), literal, this.WrittenAt(literal), ref conflict, ref kind, ref cause);
        this.ClosePosition(start);
        if (this.RecordAgainst(misses) is { } at)
        {
            // The literal's own miss (its written root level's, 12.3.1), always the first, is its own record, as a conflict among its places
            // is (FailJoin); any other is its cause, on which RootType's failure path rests its waiting parts and the literal.
            if (ReferenceEquals(at, literal))
            {
                kind = JoinFailure(kind, ComparisonFailureKind.Shape);
            }
            else
            {
                cause ??= at;
            }
        }

        if ((conflict & (PartsConflict.Defaults | PartsConflict.Standing)) != 0)
        {
            kind = JoinFailure(kind, ComparisonFailureKind.Shape);
        }

        return kind == ComparisonFailureKind.None && cause is null ? type : null;
    }
}
