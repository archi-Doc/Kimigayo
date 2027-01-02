// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1202 // Parsing helpers are grouped by syntax.

// Constraint clauses (SPEC 8.2, Appendix F.6): `subject is requirement` in a `when` list, a function's Constraint prefix, on a Type slot of a
// header and in an associated Type's specification, with the lookahead that tells a Constraint from an expression statement (SPEC 7.5).
// Input: a reader at the subject, or at an item whose start the lookahead classifies. Output: an IsKoto; the lookahead consumes nothing.
// Invariants: a Constraint a part of which failed stays a recovery, so Binding judges none of its parts; a complete requirement
// that its production does not admit is the recovery alone, so Binding checks the subject and each operand (DIAGNOSTICS.md §4.3).
// Prohibitions: what a subject or a requirement means belongs to Binding; a requirement's Type parts to Parser.Types and Parser.Syntax.
public static partial class Parser
{
    /// <summary>
    /// Parses a type constraint in the form <c>subject is condition</c>.
    /// </summary>
    /// <remarks>
    /// Requirement operands are retained as <see cref="IdentifierNameKoto"/> and Type
    /// instances for later semantic analysis.
    /// </remarks>
    /// <param name="reader">The token reader positioned at the constraint subject.</param>
    /// <returns>The parsed constraint, retained as a recovery when any required part is invalid.</returns>
    public static IsKoto ParseTypeConstraint(ref TokenReader reader)
    {
        var lastError = reader.Diagnostic.LastError;
        var simple = HasSimpleConstraintSubject(ref reader);
        var subject = simple ? ParseConstraintSubject(ref reader) : ParseType(ref reader, TypeContext.Subject);
        if (!simple && !IsConstraintSubject(subject) && !ReportedSince(ref reader, lastError, out _) && subject.Expected(SyntaxForm.Constraint) is { } rejected)
        {
            // The owner's O-42 (a): a constructed Type is no subject. The Constraint rests on this Error, and its requirement stays
            // independent (BindConstraint); a failed Type has its own Error.
            reader.CodeContext.RecordRecovery(subject, rejected);
        }

        return FinishConstraint(ref reader, subject, lastError);
    }

    /// <summary>
    /// Parses a ConditionalConformance's conditions (SPEC F.6.2 <c>"Self" "is" ContractReference "when" ConformanceConditions</c>) at its
    /// <c>when</c>: the head was read as a ConstraintClause before it, since the <c>when</c> decides the production.
    /// </summary>
    /// <param name="reader">The token reader positioned at <c>when</c>.</param>
    /// <param name="head">The head read before <c>when</c>, judged here: its subject is <c>Self</c> and its requirement a ContractReference,
    /// each on its own input (SPEC 23.1.2); each condition's requirement is a ConformanceRequirement.</param>
    /// <returns>The conditions, one node spanning them.</returns>
    internal static SyntaxFormKoto ParseConformanceConditions(ref TokenReader reader, IsKoto head)
    {
        if (!IsRecoveredType(ref reader, head.Left) && !(head.Left is IdentifierNameKoto subjectName && subjectName.IdentifierName == TokenKind.Self.ToText()) &&
            head.Left.Expected(SyntaxForm.ConformanceSubject) is { } subject && reader.CodeContext.RecoveryCause(head) is null)
        {
            reader.CodeContext.RecordRecovery(head, subject);
        }

        RecoverContractReference(ref reader, head.Right);
        reader.Advance();
        var conditions = new List<Koto>();
        do
        {
            var condition = ParseTypeConstraint(ref reader);
            if (reader.CodeContext.RecoveryCause(condition) is null && !IsConformanceRequirement(condition.Right) &&
                condition.Right.Expected(SyntaxForm.ConformanceRequirement) is { } cause)
            {
                reader.CodeContext.RecordRecovery(condition.Right, cause);
            }

            conditions.Add(condition);
        }
        while (reader.TryConsume(TokenKind.Comma));
        return new SyntaxFormKoto(ref reader, SourceSpan.FromBounds(conditions[0].Span.Start, conditions[^1].Span.End), KotoKind.ConditionalConformance, string.Empty, conditions.ToArray());

        // ConformanceRequirement := ConformanceAtom ("and" ConformanceAtom)*; ConformanceAtom := ... | "(" ConformanceRequirement ")". Its
        // atoms are RequirementAtom's (F.6.2: the productions differ only in "not" and "or"), so any other node is an atom.
        static bool IsConformanceRequirement(Koto node) => node switch
        {
            BinaryKoto { Akind: KotoKind.And } both => IsConformanceRequirement(both.Left) && IsConformanceRequirement(both.Right),
            BinaryKoto { Akind: KotoKind.Or } or UnaryKoto { Akind: KotoKind.Not } => false,
            ParenthesizedKoto group => IsConformanceRequirement(group.Operand),
            _ => true,
        };
    }

    /// <summary>Parses an associated Type's specification after its <c>associate</c>: <c>AssociatedTypeName OriginParameters? is requirement</c>.</summary>
    /// <param name="reader">The token reader positioned at the Name.</param>
    /// <param name="container">The Container whose body holds the item.</param>
    /// <returns>The parsed specification, retained as a recovery when any required part is invalid.</returns>
    internal static IsKoto ParseAssociatedConstraint(ref TokenReader reader, DeclarationContainerKoto container)
    {
        var lastError = reader.Diagnostic.LastError;
        // AssociatedTypeName := Name | ContractSelector "." Name (F.6.2), read so that its selector is one node: a dotted path that "is"
        // follows by the subject reader (G489's copy), else the one ContractSelector reader (ParseContractSelectorPath, shared with an
        // EffectSpecification), with the Origin parameters after it; the selector is judged once complete.
        Koto name;
        if (HasSimpleConstraintSubject(ref reader))
        {
            name = ParseConstraintSubject(ref reader);
        }
        else
        {
            name = ParseContractSelectorPath(ref reader);
            if (reader.CurrentTokenKind == TokenKind.OpenBrace)
            {
                // A refused list fails its parameters, not the item, which still names its associated Type.
                var failed = ReportedSince(ref reader, lastError, out _);
                name = ParseAssociatedParameters(ref reader, name, DeclaresAssociatedType(container, name) ? InDeclaration : InSpecification);
                lastError = failed ? lastError : reader.Diagnostic.LastError;
            }
        }

        if ((name is OriginApplicationKoto application ? application.Type : name) is MemberAccessKoto { Left: { } selector })
        {
            RecoverContractSelector(ref reader, selector);
        }

        if (!ReportedSince(ref reader, lastError, out _) && !IsAssociatedTypeName(name, out _) && name.Expected(SyntaxForm.Name) is { } rejected)
        {
            // A head that is no AssociatedTypeName (a primitive Type, Self, a group or a path without its `. Name`, a Name with Type
            // arguments) is rejected here for every owner; the specification rests on this Error.
            reader.CodeContext.RecordRecovery(name, rejected);
        }

        var ends = reader.CurrentTokenKind == TokenKind.Is;
        var constraint = RecoverUngroupedNegation(ref reader, FinishConstraint(ref reader, name, lastError));
        if (!ends)
        {
            reader.SkipLine(); // No production derives the line behind the head, where the "is" was expected.
        }

        return constraint;
    }

    /// <summary>Parses a Type slot's requirement at its <c>is</c> (SPEC F.5, 8.2.1): one Constraint Clause for each operand of its top <c>and</c>,
    /// as lines of a body would write them, since a conjunction supplies each of its parts (SPEC 8.3.2).</summary>
    /// <param name="reader">The token reader positioned at <c>is</c>.</param>
    /// <param name="slot">The slot, the subject of each clause.</param>
    /// <param name="constraints">The list that takes the clauses, each spanning its own part; a requirement that failed stays whole.</param>
    private static void ParseSlotConstraints(ref TokenReader reader, GenericParameterKoto slot, List<IsKoto> constraints)
    {
        var whole = RecoverUngroupedNegation(ref reader, FinishConstraint(ref reader, new IdentifierNameKoto(slot, slot.Identifier), reader.Diagnostic.LastError));
        var requirement = whole.Right;
        var first = constraints.Count;
        if (reader.CodeContext.RecoveryCause(whole) is null && reader.CodeContext.RecoveryCause(requirement) is null)
        {
            for (; requirement is BinaryKoto { Akind: KotoKind.And } both; requirement = both.Left)
            {
                constraints.Insert(first, new(ref reader, both.Right.Span, new IdentifierNameKoto(slot, slot.Identifier), both.Right) { IsSlotConstraint = true });
            }
        }

        whole = ReferenceEquals(requirement, whole.Right) ? whole : new(ref reader, SourceSpan.FromBounds(slot.Span.Start, requirement.Span.End), whole.Left, requirement);
        whole.IsSlotConstraint = true;
        constraints.Insert(first, whole);
    }

    /// <summary>Ends a Constraint Clause that is an item of a Constraint region: its grouping, its line, its effect list and its place. One on an
    /// ordinary Type slot of the declaration belongs on the slot (SPEC 8.2.1); only an effect list, or a directive of the region, keeps it here
    /// (SPEC 8.11.4, 19.1). A misplaced one stays a Constraint of its declaration: it is well formed, and its place has its record.</summary>
    /// <param name="reader">The token reader after the Constraint.</param>
    /// <param name="constraint">The Constraint.</param>
    /// <param name="slots">The generic parameters of the header above the region; <see langword="null"/> below a directive of the region and where there is no header.</param>
    internal static void EndConstraint(ref TokenReader reader, IsKoto constraint, IReadOnlyList<TypeKoto>? slots)
    {
        RecoverUngroupedNegation(ref reader, constraint);
        reader.ExpectLineEnd(bodyMayFollow: true);
        if (ParseCallableEffects(ref reader, constraint) || constraint.Left is not IdentifierNameKoto subject)
        {
            return;
        }

        for (var i = 0; i < slots?.Count; i++)
        {
            if (slots[i] is GenericParameterKoto { SemanticsParameter: null } slot && slot.Identifier == subject.IdentifierName)
            {
                reader.Unexpected(SyntaxForm.SlotConstraint, subject.Span, related: [reader.Diagnostic.Relate("slot", slot.Span, slot.CodeContext.SourceDocument, "its requirement stands here")]);
                return;
            }
        }
    }

    /// <summary>Judges the IsRequirement of a ConstraintClause, a Type slot or an associated Type's item (SPEC 8.2.2, F.6.2): <c>is not</c> takes one
    /// requirement, so an <c>and</c> or <c>or</c> after it at its level leaves two groupings open, and the record offers both. The parts of a
    /// ConditionalConformance have productions of their own (<see cref="ParseConformanceConditions"/>).</summary>
    /// <param name="reader">The token reader after the Constraint.</param>
    /// <param name="constraint">The Constraint; its requirement is recorded as a recovery when it is ungrouped, so Binding checks the subject
    /// and each operand on its own (DIAGNOSTICS.md §4.3).</param>
    /// <returns><paramref name="constraint"/>.</returns>
    internal static IsKoto RecoverUngroupedNegation(ref TokenReader reader, IsKoto constraint)
    {
        var requirement = constraint.Right;
        var first = requirement;
        while (first is BinaryKoto { Akind: KotoKind.And or KotoKind.Or } combination)
        {
            first = combination.Left;
        }

        if (first != requirement && first is UnaryKoto { Akind: KotoKind.Not } negation && reader.CodeContext.RecoveryCause(constraint) is null)
        {
            var repairs = reader.Group(requirement.Span, negation.Span, SourceSpan.FromBounds(negation.Operand.Span.Start, requirement.Span.End));
            reader.CodeContext.RecordRecovery(requirement, reader.Unexpected(SyntaxForm.UngroupedNegation, requirement.Span, repairs));
        }

        return constraint;
    }

    /// <summary>Whether an associate item's head is F.6.2's <c>AssociatedTypeName := Name | ContractSelector "." Name</c>, with its Origin
    /// parameters; the selector's own form is Binding's (its lookup and its Contract reference).</summary>
    /// <param name="head">The head, below its Origin parameters and transparent wrappers.</param>
    /// <param name="qualified">Whether a selector precedes the Name.</param>
    /// <returns><see langword="true"/> for a Name or a selector's <c>. Name</c>.</returns>
    internal static bool IsAssociatedTypeName(Koto head, out bool qualified)
    {
        head = head is OriginApplicationKoto application ? application.Type : head;
        while (head is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner })
        {
            head = inner;
        }

        qualified = head is MemberAccessKoto;
        var name = head is MemberAccessKoto member ? member.Right : head;
        var self = TokenKind.Self.ToText(); // Self is a TypeName but no Name (F.5); ParseConstraintSubject keeps it as an identifier.
        return name is IdentifierNameKoto identifier ? identifier.IdentifierName != self :
            name is TypeSemanticsKoto { Type: null, IsNamedType: true, HasOrigin: false } leaf && leaf.Identifier != self;
    }

    // SPEC F.6's ConstraintSubject, over what HasSimpleConstraintSubject leaves to the Type path: a Type with no Type arguments (a primitive
    // Type, or a Name no `is` follows) or an AssociatedTypeReference, rooted or not, whose qualifier may be a constructed Type, ending in a
    // Name with its Origins, which stand above a root name.
    private static bool IsConstraintSubject(Koto type)
    {
        var rooted = false;
        var braces = false;
        while (true)
        {
            if (type is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner } layer)
            {
                braces |= layer.HasOrigin;
                type = inner;
            }
            else if (type is SyntaxFormKoto { Akind: KotoKind.RootName } root)
            {
                rooted = true;
                type = root.Operands[0];
            }
            else
            {
                break;
            }
        }

        return type is TypeSemanticsKoto { Type: null, HasOrigin: false } name ? !braces && (!rooted || name.IsNamedType) :
            type is MemberAccessKoto { Right: TypeSemanticsKoto { Type: null } };
    }

    // The keys are compared as values; comparing with the nullable key would box it for every Constraint after an Error.
    private static bool ReportedSince(ref TokenReader reader, DiagnosticKey? before, out DiagnosticKey cause)
    {
        var last = reader.Diagnostic.LastError;
        cause = last.GetValueOrDefault();
        return last.HasValue && (before is not { } previous || !cause.Equals(previous));
    }

    private static IsKoto FinishConstraint(ref TokenReader reader, Koto subject, DiagnosticKey? lastError)
    {
        if (!reader.TryConsume(TokenKind.Is, out var isRange, false))
        {
            // A `when` list calls directly, without prefix lookahead. Keep the failed premise rather than weakening the list.
            reader.Expect(SyntaxForm.IsKeyword);
        }

        var condition = ParseOr(ref reader);
        var constraint = new IsKoto(ref reader, SourceSpan.FromBounds(subject.Span.Start, Math.Max(isRange.End, condition.Span.End)), subject, condition);
        if (ReportedSince(ref reader, lastError, out var cause))
        {
            // A part of the Constraint failed: the Constraint is a recovery, so Binding judges none of its parts (DIAGNOSTICS.md §4.3).
            reader.CodeContext.RecordRecovery(constraint, cause);
        }

        return constraint;

        static Koto ParseOr(ref TokenReader reader)
        {
            var left = ParseAnd(ref reader);
            while (reader.CurrentTokenKind == TokenKind.Or)
            {
                var token = reader.Read();
                left = KotoHelper.NewBinaryKoto(ref reader, token, left, ParseAnd(ref reader));
            }

            return left;
        }

        static Koto ParseAnd(ref TokenReader reader)
        {
            var left = ParsePrimary(ref reader);
            while (reader.CurrentTokenKind == TokenKind.And)
            {
                var token = reader.Read();
                left = KotoHelper.NewBinaryKoto(ref reader, token, left, ParsePrimary(ref reader));
            }

            return left;
        }

        static Koto ParsePrimary(ref TokenReader reader)
        {
            if (reader.CurrentTokenKind == TokenKind.Not)
            {
                var token = reader.Read();
                return KotoHelper.NewUnaryKoto(ref reader, token, ParsePrimary(ref reader));
            }

            if (reader.CurrentTokenKind == TokenKind.OpenParenthesis)
            {
                if (IsParenthesizedTypeRequirement(ref reader))
                {
                    return ParseType(ref reader, TypeContext.Type);
                }

                // A grouped requirement is a delimiter region of its own, as a grouped expression is (SPEC F.4.4).
                var region = reader.EnterRegion();
                var openRange = reader.CurrentTokenRange;
                reader.Advance();
                var operand = ParseOr(ref reader);
                reader.ExpectCloser(TokenKind.CloseParenthesis, out var closeRange);
                reader.RestoreRegion(region);
                return new ParenthesizedKoto(ref reader, SourceSpan.FromBounds(openRange.Start, Math.Max(operand.Span.End, closeRange.End)), operand);
            }

            if (!reader.CanRead ||
                reader.CurrentTokenKind is TokenKind.Invalid or
                TokenKind.Separator or
                TokenKind.EndBlock or
                TokenKind.CloseParenthesis ||
                IsTypeClose(reader.CurrentTokenKind))
            {
                reader.Expect(SyntaxForm.Expression);
                return reader.NewErrorKoto();
            }

            if (reader.CurrentTokenKind.IsPrimitiveType() || reader.PeekKind(1) is TokenKind.Slash or TokenKind.OpenBrace ||
                reader.CurrentTokenKind is TokenKind.OpenBracket or TokenKind.OpenBrace or TokenKind.Self)
            {
                return ParseType(ref reader, TypeContext.Type);
            }

            // SPEC F.6.2 RequirementAtom: the head word (a Name, a Semantics word, a SemanticsCategory, Callable: Binding classifies it,
            // with the subject reader's dotted path, such as I.(LendingIterator).LentItem, SPEC 8.5), then F.5's suffixes through their
            // one owner (ParseTypeSuffixes: Type arguments, PathSuffixes), then AnnotatedType's tail.
            var name = ParseTypeSuffixes(ref reader, ParseConstraintSubject(ref reader), disambiguateGenerics: false);
            name = ParseTypeOrigin(ref reader, name);
            if (name is not TypeSemanticsKoto && reader.CurrentTokenKind == TokenKind.Question)
            {
                name = new TypeSemanticsKoto(ref reader, name.Span, name);
            }

            return ParseOptionalSuffix(ref reader, name);
        }
    }

    /// <summary>
    /// Determines whether the reader is positioned at a Type followed by <c>is</c>: a Constraint in a dedicated declaration region, where a
    /// Type that is no subject is reported as such (DECISIONS BU-119).
    /// </summary>
    /// <param name="reader">The token reader to inspect.</param>
    /// <returns><see langword="true"/> for Type syntax followed by <c>is</c>.</returns>
    public static bool IsTypeConstraintStart(ref TokenReader reader)
    {
        if (HasSimpleConstraintSubject(ref reader))
        {
            return true;
        }

        var first = reader.CurrentTokenKind;
        // An associated declaration or specification owns its following "is": `associate` before a start of its AssociatedTypeName
        // (a Name or a ContractSelector, F.6.2) introduces it, so no Type subject includes it. Other uses, such as associate<T>, are Names.
        if (first == TokenKind.Associate && StartsType(reader.PeekKind(1)))
        {
            return false;
        }

        if (!StartsType(first))
        {
            return false;
        }

        var parentheses = 0;
        var brackets = 0;
        var arguments = 0;
        var braces = 0;
        for (var offset = 0; ; offset++)
        {
            var kind = reader.PeekKind(offset);
            if (kind is TokenKind.Invalid or TokenKind.StartBlock or TokenKind.EndBlock || (kind == TokenKind.Separator && parentheses == 0 && brackets == 0 && arguments == 0 && braces == 0))
            {
                return false;
            }

            if (kind == TokenKind.Is)
            {
                return parentheses == 0 && brackets == 0 && arguments == 0 && braces == 0;
            }

            if (kind == TokenKind.OpenBrace)
            {
                braces++;
            }
            else if (kind == TokenKind.CloseBrace)
            {
                if (--braces < 0)
                {
                    return false;
                }
            }
            else if (braces > 0)
            {
                continue;
            }
            else if (kind == TokenKind.OpenParenthesis)
            {
                parentheses++;
            }
            else if (kind == TokenKind.CloseParenthesis)
            {
                if (--parentheses < 0)
                {
                    return false;
                }
            }
            else if (kind == TokenKind.OpenBracket)
            {
                brackets++;
            }
            else if (kind == TokenKind.CloseBracket)
            {
                if (--brackets < 0)
                {
                    return false;
                }
            }
            else if (brackets == 0 && kind == TokenKind.LessThan)
            {
                arguments++;
            }
            else if (brackets == 0 && kind is TokenKind.GreaterThan or TokenKind.GreaterThanGreaterThan)
            {
                arguments -= kind == TokenKind.GreaterThan ? 1 : 2;
                if (arguments < 0)
                {
                    return false;
                }
            }
            else if (parentheses == 0 && brackets == 0 && arguments == 0 &&
                !(kind.IsIdentifierOrContextualKeyword() || kind.IsPrimitiveType() || kind is TokenKind.Self or TokenKind.Slash or TokenKind.Dot or TokenKind.ColonColon or TokenKind.MinusGreaterThan))
            {
                return false;
            }
        }
    }

    // SPEC 8.5.4: whether an item is a Constraint with `_` in the braces of its subject, which no expression has, so the Type reader reads it.
    private static bool IsOpenConstraint(ref TokenReader reader)
    {
        var (unused, offset) = (false, 0);
        for (var braces = 0; reader.PeekKind(offset) is var kind and not (TokenKind.Is or TokenKind.Separator or TokenKind.StartBlock or TokenKind.EndBlock or TokenKind.Invalid); offset++)
        {
            braces += kind == TokenKind.OpenBrace ? 1 : kind == TokenKind.CloseBrace ? -1 : 0;
            unused |= kind == TokenKind.Underscore && braces > 0;
        }

        return unused && IsTypeConstraintStart(ref reader);
    }

    // SPEC 7.5, F.6.2: whether an expression operand also reads as an AssociatedTypeReference, the one ConstraintSubject that the expression
    // parser reads: a TypeQualifier (Names, Self and root Names, `. Name` and `.(C).Name` suffixes, Type arguments, a PathQualifier head)
    // ending in `. Name`; its braces follow it. A call, an index or a group anywhere, `Box<U>` or `f(x)` alone are expressions.
    private static bool IsAssociatedTypeReference(Koto operand)
    {
        return operand is MemberAccessKoto { Right: IdentifierNameKoto } reference && IsTypeQualifier(reference.Left);

        // TypeQualifier := ContainerPath | PathQualifier (F.5), as the expression parser builds it.
        static bool IsTypeQualifier(Koto node) => node switch
        {
            IdentifierNameKoto or TypeSemanticsKoto { Type: null } or SyntaxFormKoto { Akind: KotoKind.RootName } => true,

            // PathQualifier heads (F.5): Unit, a Tuple and a FixedArray `[N of T]`. `(FunctionType)` has no expression node: its group fails
            // as an expression and stays one (a named limit).
            UnitLiteralKoto or TupleLiteralKoto or ArrayLiteralKoto { FillLength: not null } or TupleTypeKoto => true,
            TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } segment } => IsTypeQualifier(segment), // A segment with its braces.
            GenericsKoto { Identifier: var head } => IsTypeQualifier(head),
            MemberAccessKoto { Right: IdentifierNameKoto or ParenthesizedTypeKoto } member => IsTypeQualifier(member.Left),
            _ => false,
        };
    }

    // The tokens that start a Type (F.5); a TypeQualifier, a ContractSelector and an AssociatedTypeName start with the same tokens.
    private static bool StartsType(TokenKind kind)
        => kind.IsIdentifierOrContextualKeyword() || kind.IsPrimitiveType() || kind is TokenKind.Self or TokenKind.ColonColon or TokenKind.OpenParenthesis or TokenKind.OpenBracket;

    private static bool HasSimpleConstraintSubject(ref TokenReader reader)
    {
        var offset = reader.CurrentTokenKind == TokenKind.ColonColon ? 1 : 0;
        if (!reader.PeekKind(offset).IsIdentifierOrContextualKeyword() && reader.PeekKind(offset) != TokenKind.Self)
        {
            return false;
        }

        offset++;
        while (reader.PeekKind(offset) == TokenKind.Dot && reader.PeekKind(offset + 1).IsIdentifierOrContextualKeyword())
        {
            offset += 2;
        }

        return reader.PeekKind(offset) == TokenKind.Is;
    }

    // SPEC 7.5: after a body's leading region, a Constraint Clause rooted in a generic parameter of the function or of the declaring Type is
    // a misplaced Constraint, and any other is an expression: the subject's first Name is one of them (a destructor declares none).
    private static bool IsRootedInGenericParameter(ref TokenReader reader, FunctionKoto? function)
    {
        if (function is not { IsDestructor: false } || !reader.CurrentTokenKind.IsIdentifierOrContextualKeyword())
        {
            return false;
        }

        // The token's text is compared without interning it: the statement that follows reads and validates the identifier itself.
        var name = reader.GetSpan(reader.CurrentToken);
        return function.IsGenericParameter(name) || function.IsDeclaringTypeParameter(name);
    }
}
