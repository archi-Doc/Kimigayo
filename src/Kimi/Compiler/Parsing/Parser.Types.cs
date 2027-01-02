// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The Type grammar (SPEC 3, Appendix F.5): a Type in the grammar context of its position, and the angle-bracket lists of Type arguments
// and parameters.
// Input: a reader at a Type and its TypeContext. Output: a TypeKoto, an ArrayLength where the context admits one, or an ErrorKoto where no
// Type was read.
// Invariants: every Type is read by ParseType, and its context alone decides which productions follow the head; where `<` could also
// compare values, it applies Type arguments only when adjacent to what it follows, with its list read by the tokenizer (SPEC F.9.3).
// Prohibitions: Origin annotations belong to Parser.Origins, Names and fixed Array Types to Parser.Syntax, Container references and Type
// suffixes to Parser.ContainerReferences.
public static partial class Parser
{
    /// <summary>The grammar context of a Type (SPEC F.5, F.9.4): which productions its position admits around the head.</summary>
    internal enum TypeContext
    {
        /// <summary>A complete Type, a Function Type or an AnnotatedType, in a declaration slot.</summary>
        Type,

        /// <summary>A Constraint's subject (SPEC F.6), read as a Type: the names on its path admit <c>{_}</c> (SPEC 8.5.4).</summary>
        Subject,

        /// <summary>A GenericArgument: an ArrayLength, or else a complete Type.</summary>
        Argument,

        /// <summary>An AnnotatedType, which leaves a following <c>-&gt;</c> to its enclosing construct.</summary>
        AnnotatedType,

        /// <summary>An adaptation's OpenTarget (SPEC F.9.4): <c>&lt;</c> takes Type arguments only adjacent;
        /// a group or a fixed array is a DelimitedTarget, which takes no PathSuffix.</summary>
        Target,

        /// <summary>The SemanticsType after <c>Semantics /</c>, whose <c>?</c> belongs to the enclosing AnnotatedType.</summary>
        SemanticsOperand,

        /// <summary>A SemanticsOperand inside a Target.</summary>
        TargetOperand,
    }

    /// <summary>Parses a Type in the grammar context of its position (SPEC F.5: Type := FunctionType | AnnotatedType).</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="context">The grammar context of the Type's position.</param>
    /// <returns>The parsed Type, an ArrayLength in an Argument, or an <see cref="ErrorKoto"/>.</returns>
    internal static Koto ParseType(ref TokenReader reader, TypeContext context)
    {
        if (context == TypeContext.Argument)
        {
            if (reader.CurrentTokenKind == TokenKind.NumericLiteral || IsLengthExpression(ref reader))
            {
                return ParseArrayLength(ref reader);
            }

            context = TypeContext.Type;
        }

        if (context is not (TypeContext.Type or TypeContext.Subject))
        {
            return ParseAnnotatedType(ref reader, context, out _, out _);
        }

        var head = ParseFunctionTypeHead(ref reader, context);
        if (reader.CurrentTokenKind != TokenKind.MinusGreaterThan)
        {
            return EndType(ref reader, head);
        }

        // A Function Type's result is a Type, so `->` nests to the right: the links are read in this loop and nested from the last, as
        // a recursive read would build them, so a chain takes no recursion (PLAN G444 U2b).
        (FunctionTypeHead Head, SourceSpan Arrow)? link = null;
        Stack<(FunctionTypeHead Head, SourceSpan Arrow)>? outer = null;
        do
        {
            if (!head.IsList)
            {
                // A bare or Semantics-applied Type cannot replace the Function Parameter List: ref/(T) -> U is invalid (SPEC 3.2).
                head.Inputs.Expected(SyntaxForm.FunctionParameterList);
            }

            if (link is { } enclosing)
            {
                (outer ??= new()).Push(enclosing);
            }

            link = (head, reader.CurrentTokenRange);
            reader.Advance();
            reader.Depth++; // The rest of the chain lies one level below its link (DECISIONS BU-112).
            head = ParseFunctionTypeHead(ref reader, TypeContext.Type);
        }
        while (reader.CurrentTokenKind == TokenKind.MinusGreaterThan);

        var type = EndType(ref reader, head);
        while (link is { } frame)
        {
            reader.Depth--;
            var functionType = new FunctionTypeKoto(
                ref reader,
                SourceSpan.FromBounds(frame.Head.OriginHeader?.Span.Start ?? frame.Head.Inputs.Span.Start, Math.Max(frame.Arrow.End, type.Span.End)),
                frame.Head,
                type);
            reader.Hover(functionType, frame.Arrow);
            type = functionType;
            link = outer is { Count: > 0 } ? outer.Pop() : null;
        }

        return type;

        // SPEC F.5: without an arrow a Type is the AnnotatedType alone. A header and Names belong to a Function Type, whose arrow and result are then missing: it keeps them.
        static Koto EndType(ref TokenReader reader, in FunctionTypeHead head)
        {
            if (head is { OriginHeader: null, Names: null } or { Inputs: ErrorKoto })
            {
                return head.Inputs;
            }

            RestHeader(ref reader, head.OriginHeader, reader.Expect(SyntaxForm.FunctionArrow));
            var result = reader.NewErrorKoto();
            return new FunctionTypeKoto(ref reader, SourceSpan.FromBounds(head.OriginHeader?.Span.Start ?? head.Inputs.Span.Start, head.Inputs.Span.End), head, result);
        }
    }

    // SPEC F.5: FunctionType := OriginHeader? FunctionParameters "->" Type, up to the arrow, or an AnnotatedType.
    private static FunctionTypeHead ParseFunctionTypeHead(ref TokenReader reader, TypeContext context)
    {
        var header = ParseSignatureHeader(ref reader);
        return new(header, ParseAnnotatedType(ref reader, context, out var parameterList, out var names), names, parameterList);
    }

    // SPEC F.5: AnnotatedType := SemanticsType "?"*, with the parts its context admits; parameterList reports a bare group,
    // which can be a Function Type's FunctionParameters, with the Names of its inputs.
    private static Koto ParseAnnotatedType(ref TokenReader reader, TypeContext context, out bool parameterList, out FunctionInputName[]? names)
    {
        names = null;
        var start = reader.CurrentTokenRange.Start;
        var target = context is TypeContext.Target or TypeContext.TargetOperand;
        var admitted = context == TypeContext.Subject ? InSubject : InType;
        Koto type;
        parameterList = false;
        var grouped = reader.CurrentTokenKind == TokenKind.OpenParenthesis;

        // SPEC F.9.4: in a Target, a group or a fixed array is a DelimitedTarget, whose "." is the adapted value's PostfixSuffix.
        var delimitedTarget = context is TypeContext.Target or TypeContext.TargetOperand && (grouped || reader.CurrentTokenKind == TokenKind.OpenBracket);
        if (grouped)
        {
            // SPEC F.5: a grouped head takes suffixes only as ContinuesGroupedType allows.
            type = ParseBareParenthesizedType(ref reader, context is TypeContext.Type or TypeContext.Subject, out names);
            parameterList = true;
            if (!delimitedTarget && ContinuesGroupedType(ref reader, type))
            {
                type = ParseTypeSuffixes(ref reader, type, target, admitted);
                parameterList = false;
            }
        }
        else
        {
            // A written Type outside its grammar (RecoverWrittenType) read its own suffixes, so the rest is the enclosing construct's.
            type = ParseTypeHead(ref reader, context);
            if (!IsRecoveredType(ref reader, type) && !delimitedTarget)
            {
                type = ParseTypeSuffixes(ref reader, type, target, admitted);
            }
        }

        // A head that read no Type ends the Type at its Error; a failed member Name is a recovered Type (ParseTypeSuffixes), which reads
        // its Origin and '?' as any Type does.
        if (type is ErrorKoto)
        {
            return type;
        }

        if (type is not (TypeKoto or ErrorKoto))
        {
            type = new TypeSemanticsKoto(ref reader, SourceSpan.FromBounds(start, type.Span.End), type);
        }

        var annotated = ParseTypeOrigin(ref reader, type, admitted);
        // An Origin annotation or a preceding Container suffix both stop this
        // parenthesized list from acting as a Function Parameter List (SPEC 3.2).
        parameterList &= ReferenceEquals(annotated, type);
        if (context is TypeContext.SemanticsOperand or TypeContext.TargetOperand)
        {
            return annotated;
        }

        parameterList &= reader.CurrentTokenKind != TokenKind.Question;
        return ParseOptionalSuffix(ref reader, annotated);
    }

    // A Type's head (SPEC F.5): a root-qualified path, a fixed array, a Name, a primitive Type or Self, or a Semantics prefix and its
    // operand; a group is ParseAnnotatedType's. A Target's head reads the Target's inner rows.
    private static Koto ParseTypeHead(ref TokenReader reader, TypeContext context)
    {
        var target = context is TypeContext.Target or TypeContext.TargetOperand;
        if (reader.CurrentTokenKind == TokenKind.ColonColon)
        {
            // SPEC F.5, F.9.4: "::"? TypeSegment PathSuffix*: only a TypeSegment follows '::', never a group, a fixed array, a second
            // '::' or a Semantics prefix. The path's Origin and '?' belong to the enclosing Type (SPEC 3.2.3, 3.3.2).
            var rootStart = reader.Read().Span.Start;
            var name = reader.CurrentToken;
            if (!(name.Kind.IsPrimitiveType() || name.Kind.IsIdentifierOrContextualKeyword() || name.Kind == TokenKind.Self))
            {
                var cause = reader.Expect(SyntaxForm.Name);
                if (name.Kind is not (TokenKind.OpenParenthesis or TokenKind.OpenBracket or TokenKind.ColonColon))
                {
                    return new ErrorKoto(ref reader, reader.InsertionSpan) { Cause = cause };
                }

                // A group, a fixed array or a second '::' written there is read as the Type it writes, so nothing of it is left to the
                // enclosing construct, and that Type is a written Type outside its grammar: '::' roots only a TypeSegment.
                var written = ParseAnnotatedType(ref reader, target ? TypeContext.TargetOperand : TypeContext.SemanticsOperand, out _, out _);
                return RecoverRejectedPart(ref reader, SourceSpan.FromBounds(rootStart, written.Span.End), written, cause);
            }

            reader.Advance();
            var path = ParseTypeSuffixes(ref reader, new TypeSemanticsKoto(ref reader, name), target, context == TypeContext.Subject ? InSubject : InType);
            if (path is not (TypeKoto or ErrorKoto))
            {
                path = new TypeSemanticsKoto(ref reader, path.Span, path);
            }

            return new SyntaxFormKoto(ref reader, SourceSpan.FromBounds(rootStart, path.Span.End), KotoKind.RootName, "::", [path]);
        }

        if (reader.CurrentTokenKind == TokenKind.OpenBracket)
        {
            return ParseFixedArrayType(ref reader);
        }

        var token = reader.CurrentToken;
        if (!(token.Kind.IsPrimitiveType() || token.Kind.IsIdentifierOrContextualKeyword() || token.Kind == TokenKind.Self))
        {
            // A token that starts no Type is where the Type was expected. A literal, '_' or a token the lexer rejected stands where
            // the Type was written and is consumed with the report; any other token is left to end the enclosing construct.
            var cause = reader.Expect(SyntaxForm.Type);
            var span = reader.InsertionSpan;
            if ((token.Kind.IsLiteralToken() || token.Kind is TokenKind.Underscore or TokenKind.Invalid) && reader.CanRead)
            {
                reader.Advance();
            }

            return new ErrorKoto(ref reader, span) { Cause = cause };
        }

        reader.Advance();

        if (token.Kind.IsIdentifierOrContextualKeyword() && KindAfterOrigins(ref reader, 0) == TokenKind.Slash)
        {// Attachment is chosen by the enclosing AnnotatedType, not this recursion.
            var semantics = reader.GetSpan(token);
            string? semanticsParameter = default;
            DiagnosticKey? cause = null;
            if (!SemanticsMaskHelper.TryParse(semantics, out SemanticsKind semanticsKind))
            {
                if (AtWords.KindOf(semantics) is var kind && (kind == AtWordKind.Acquisition || (kind == AtWordKind.Handle && context == TypeContext.Target)))
                {
                    // An operation such as @move or @clone is never a Semantics prefix (SPEC §13.5.1); the Type after the prefix is a
                    // written Type outside its grammar.
                    cause = reader.Unexpected(SyntaxForm.OperationAsSemanticsPrefix, token.Span);
                }

                semanticsParameter = reader.GetIdentifier(token);
            }

            OriginEntries? origins = null;
            DiagnosticKey? malformed = null;
            if (reader.CurrentTokenKind == TokenKind.OpenBrace)
            {
                origins = ParseTypeBraces(ref reader, out malformed);
                malformed = CheckLayerOrigin(ref reader, origins, semanticsKind, malformed);
            }

            reader.Advance(); // The slash that selected this path.
            var type = ParseAnnotatedType(ref reader, target ? TypeContext.TargetOperand : TypeContext.SemanticsOperand, out _, out _);
            if (cause is { } operationCause)
            {
                return RecoverRejectedPart(ref reader, SourceSpan.FromBounds(token.Span.Start, type.Span.End), type, operationCause);
            }

            if (type is TypeSemanticsKoto
                { IsTransparentWrapper: true, Type: not null, HasOrigin: false } transparentType)
            {
                type = transparentType.Type;
            }

            var result = new TypeSemanticsKoto(
                ref reader,
                SourceSpan.FromBounds(token.Span.Start, type.Span.End),
                type,
                semanticsKind,
                semanticsParameter);
            if (origins is not null)
            {
                result.SetOrigins(origins);
                RecoverItem(ref reader, result, malformed);
            }

            reader.Hover(result, token.Span);
            return result;
        }

        return new TypeSemanticsKoto(ref reader, token);
    }

    private static Koto ParseOptionalSuffix(ref TokenReader reader, Koto type)
    {
        var count = 0;
        var suffixPosition = reader.Position;
        var end = type.Span.End;
        while (reader.CurrentTokenKind == TokenKind.Question)
        {
            end = reader.Read().Span.End;
            count++;
        }

        for (var i = 0; i < count; i++)
        {
            type = new OptionalTypeKoto(ref reader, SourceSpan.FromBounds(type.Span.Start, end), type);
            reader.Hover(type, reader.TokenSpanAt(suffixPosition + i));
        }

        return type;
    }

    /// <summary>Parses <c>&lt;T1, T2&gt;</c> after an identifier and wraps the identifier in a generic node.</summary>
    private static GenericsKoto ParseGenericsPostfix(ref TokenReader reader, Koto left)
    {
        Debug.Assert(reader.CurrentTokenKind == TokenKind.LessThan);
        reader.Advance();
        var typeList = default(TemporaryKotoList);
        var end = reader.CurrentTokenRange.End;
        Koto type;
        reader.Depth++; // The Type arguments lie one level below their generic node (DECISIONS BU-112).
        while (true)
        {
            // A line boundary ends an unrecognized list: the tokenizer joins the lines of a recognized one (SPEC F.4.1).
            type = reader.PastLimit ? reader.SkipPastLimit(typeArguments: true) : ParseType(ref reader, TypeContext.Argument);
            typeList.Add(type);
            end = type.Span.End;
            if (!reader.TryConsume(TokenKind.Comma) || IsTypeClose(reader.CurrentTokenKind))
            {
                break;
            }
        }

        reader.Depth--;

        // The closer is checked only after a complete last argument; a failed argument explains an absent closer (DIAGNOSTICS.md §4.3).
        if (reader.TryConsumeTypeClose(out var range, report: type is not ErrorKoto))
        {
            end = Math.Max(end, range.End);
        }
        else
        {
            // The argument before what the closer's report blamed is a recovery, as a list item is (DIAGNOSTICS.md §4.4).
            RecoverItem(ref reader, type, reader.Diagnostic.LastError);
        }

        return new GenericsKoto(ref reader, SourceSpan.FromBounds(left.Span.Start, Math.Max(left.Span.End, end)), left, typeList.ToArray());
    }

    /// <summary>
    /// Determines whether the current <c>&lt;</c> applies Type arguments to the syntax that ends at <paramref name="targetSpan"/>: it is
    /// adjacent to it, and the tokenizer read its list (SPEC F.9.3, <see cref="Token.OpensTypeArguments"/>). Otherwise it compares
    /// values, so spaces around a comparison avoid the ambiguity.
    /// </summary>
    private static bool OpensAdjacentTypeArguments(ref TokenReader reader, SourceSpan targetSpan)
        => reader.CurrentToken.OpensTypeArguments && reader.CurrentTokenRange.Start == targetSpan.End;

    /// <summary>
    /// Parses a parenthesized Type or Tuple Type by itself: no Origin annotation, Function Type arrow, Container suffix or
    /// optional suffix follows it here, because the caller continues the enclosing form (an AnnotatedType, or a
    /// Contract-qualified projection such as <c>I.(LendingIterator).LentItem</c>, SPEC 8.5).
    /// </summary>
    /// <param name="reader">The token reader at the opening parenthesis.</param>
    /// <param name="asInputs">Whether an <c>-&gt;</c> may follow, so that an element may be a FunctionInput (SPEC F.5).</param>
    /// <param name="names">The elements' Names by their places, or null where none has one.</param>
    private static Koto ParseBareParenthesizedType(ref TokenReader reader, bool asInputs, out FunctionInputName[]? names)
    {
        List<FunctionInputName>? named = null;
        // Each element is a delimiter region of its own, as an element in parentheses is (SPEC F.4.4), so an enclosing if body's
        // else ends none of them; the nesting levels are unchanged.
        var region = reader.EnterRegion();
        var openRange = reader.CurrentTokenRange;
        reader.Advance();

        var elements = default(TemporaryKotoList);
        Koto? firstElement = null;
        var lastEnd = openRange.End;
        var hasComma = false;
        reader.Depth++; // The elements lie one level below their group (DECISIONS BU-112).
        while (reader.CanRead && reader.CurrentTokenKind is not (TokenKind.CloseParenthesis or TokenKind.Separator or TokenKind.EndBlock))
        {
            if (asInputs && NamesSlot(ref reader))
            {
                // SPEC F.5: FunctionInput := (Name ":")? Type, also a Name that F.3.2 lists.
                NameUpTo(elements.Count);
                named!.Add(new(reader.GetIdentifier(reader.CurrentToken), reader.CurrentToken.Span));
                reader.Advance(2);
            }

            var element = reader.PastLimit ? reader.SkipPastLimit() : ParseType(ref reader, TypeContext.Type);
            firstElement ??= element;
            lastEnd = element.Span.End;
            elements.Add(element);
            if (reader.CurrentTokenKind == TokenKind.Comma)
            {
                hasComma = true;
                reader.Advance();
            }
            else if (reader.CurrentTokenKind != TokenKind.CloseParenthesis)
            {
                reader.Expect(SyntaxForm.Comma);
                reader.SkipListItem();
                if (!reader.TryConsume(TokenKind.Comma))
                {
                    break;
                }
            }
        }

        reader.Depth--;
        reader.ExpectCloser(TokenKind.CloseParenthesis, out var closeRange);
        reader.RestoreRegion(region);
        var end = Math.Max(Math.Max(openRange.End, lastEnd), closeRange.End);
        if (named is not null)
        {
            NameUpTo(elements.Count);
        }

        names = named?.ToArray();
        var range = SourceSpan.FromBounds(openRange.Start, end);
        if (elements.Count == 1 && !hasComma)
        {
            return new ParenthesizedTypeKoto(ref reader, range, firstElement!);
        }

        var tuple = new TupleTypeKoto(ref reader, range, elements.ToArray());
        reader.Hover(tuple, openRange);
        return tuple;

        // The elements before `count` that write no Name have none.
        void NameUpTo(int count)
        {
            named ??= new();
            while (named.Count < count)
            {
                named.Add(default);
            }
        }
    }

    /// <summary>Parses a declaration's Type parameters at their <c>&lt;</c> (SPEC F.5 GenericParameters).</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="constraints">The Constraint Clauses written on the slots, in their order, or <see langword="null"/> when there is none.</param>
    /// <param name="allowLength">Whether the declaration takes length slots: a function does (SPEC 4.4), a Container does not.</param>
    /// <returns>The parameters read, or <see langword="null"/> when there is none; a failed parameter is reported and left out.</returns>
    private static List<TypeKoto>? ParseGenericParameters(ref TokenReader reader, out List<IsKoto>? constraints, bool allowLength = false)
    {
        constraints = null;
        Debug.Assert(reader.CurrentTokenKind == TokenKind.LessThan);
        var open = reader.Read();

        List<TypeKoto>? list = default;
        var skipped = false;
        while (reader.CanRead)
        {
            if (TryEndGenericList(ref reader, list is null && !skipped ? SyntaxForm.Name : null))
            {
                return list;
            }

            if (ParseGenericParameter(ref reader, ref constraints) is not { } parameter)
            {
                // The failed parameter is skipped within the list, which continues after its comma.
                reader.SkipListItem(typeArguments: true);
                reader.TryConsume(TokenKind.Comma);
                skipped = true;
            }
            else
            {
                if (!allowLength && parameter is LengthParameterKoto && parameter.Unexpected(SyntaxForm.LengthParameter) is { } cause)
                {
                    // The slot stays in the list as a recovery: Binding keeps it out of the Type's components and rests on the Error.
                    reader.CodeContext.RecordRecovery(parameter, cause);
                }

                (list ??= new(2)).Add(parameter);
                if (!ContinueGenericList(ref reader, open))
                {
                    break;
                }
            }
        }

        reader.Expect(SyntaxForm.CloseAngleBracket);
        return list;
    }

    /// <summary>Parses one Type parameter (SPEC F.5 GenericParameter): a Name with its requirement, a pair <c>Name / Name</c> or a length slot
    /// <c>length Name</c>.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="constraints">The list's Constraint Clauses so far, to which a slot's are added.</param>
    /// <returns>The parameter, or <see langword="null"/> where its Name is missing (reported here, by the Name read); the list skips the item.</returns>
    private static TypeKoto? ParseGenericParameter(ref TokenReader reader, ref List<IsKoto>? constraints)
    {
        if (reader.IsCurrentIdentifier("length") && reader.PeekKind(1).IsIdentifierOrContextualKeyword())
        {
            var start = reader.Read().Span.Start;
            var slot = ParseName(ref reader);
            var slotName = (slot as IdentifierNameKoto)?.IdentifierName ?? string.Empty;
            return new LengthParameterKoto(ref reader, SourceSpan.FromBounds(start, slot.Span.End), slotName);
        }

        string? semantics = null;
        var nameSpan = reader.CurrentTokenRange;
        if (reader.TryReadName(out var name, out var first) && reader.TryConsume(TokenKind.Slash))
        {
            semantics = name;
            nameSpan = reader.CurrentTokenRange;
            name = reader.TryReadName(out var semanticsName, out _) ? semanticsName : null;
        }

        if (name is null)
        {
            return null;
        }

        var parameter = new GenericParameterKoto(ref reader, SourceSpan.FromBounds(first.Start, reader.PreviousSyntaxEnd), name, semantics);
        reader.Hover(parameter, nameSpan);
        if (semantics is null && reader.CurrentTokenKind == TokenKind.Is)
        {
            ParseSlotConstraints(ref reader, parameter, constraints ??= []);
        }

        return parameter;
    }

    /// <summary>
    /// Parses a specialization's Type arguments at their <c>&lt;</c> (SPEC F.6.3 SpecializationDeclaration, F.5 TypeArguments) as the header's
    /// list: each GenericArgument a <see cref="TypeKoto"/>, an ArrayLength wrapped in one. A Type's own arguments are read by
    /// <see cref="ParseGenericsPostfix"/>, whose recovery differs, until PLAN G804.
    /// </summary>
    private static List<TypeKoto>? ParseSpecializationArguments(ref TokenReader reader)
    {
        Debug.Assert(reader.CurrentTokenKind == TokenKind.LessThan);
        var open = reader.Read();

        List<TypeKoto>? list = default;
        while (reader.CanRead)
        {
            if (TryEndGenericList(ref reader, list is null ? SyntaxForm.Type : null))
            {
                return list;
            }

            var argument = ParseType(ref reader, TypeContext.Argument);
            (list ??= new(2)).Add(argument as TypeKoto ?? new TypeSemanticsKoto(ref reader, argument.Span, argument));
            if (!ContinueGenericList(ref reader, open))
            {
                break;
            }
        }

        reader.Expect(SyntaxForm.CloseAngleBracket);
        return list;
    }

    /// <summary>
    /// Ends a declaration header's generic list where no item starts: at its closer, which is consumed, or without one at a token of
    /// the code after the list, where the missing closer is reported and nothing is consumed.
    /// </summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="missingItem">The item's form, reported at the closer of a list with no item read or skipped; otherwise <see langword="null"/>.</param>
    /// <returns>Whether the list ended.</returns>
    private static bool TryEndGenericList(ref TokenReader reader, SyntaxForm? missingItem)
    {
        if (IsTypeClose(reader.CurrentTokenKind))
        {
            if (missingItem is { } form)
            {
                reader.Expect(form);
            }

            reader.TryConsumeTypeClose(out _);
            return true;
        }

        var unclosed = reader.CurrentTokenKind switch
        {
            TokenKind.Separator or TokenKind.StartBlock or TokenKind.EndBlock => true, // The line or a body ends.
            TokenKind.Equals or TokenKind.EqualsGreaterThan or TokenKind.Colon => true, // The header goes on after the list.
            TokenKind.CloseParenthesis or TokenKind.CloseBracket or TokenKind.CloseBrace => !reader.CurrentToken.ClosesNothing, // An enclosing grouping closes.
            _ => false,
        };
        if (unclosed)
        {
            // The list ends without its closer; the caller consumes nothing more of it.
            reader.Expect(SyntaxForm.CloseAngleBracket);
        }

        return unclosed;
    }

    /// <summary>
    /// Reads what follows an item of a declaration header's generic list: its comma, or nothing before the closer. Anything else is
    /// reported as a missing comma and skipped with the next one where the list goes on behind it.
    /// </summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="open">The list's <c>&lt;</c>.</param>
    /// <returns><see langword="false"/> where neither a comma nor the closer follows in the list: it ends here, unclosed.</returns>
    private static bool ContinueGenericList(ref TokenReader reader, in Token open)
    {
        if (!IsTypeClose(reader.CurrentTokenKind) && !reader.TryConsume(TokenKind.Comma))
        {
            // A '=>' is the declaration's body only where its header can go on at this token, else a part of what does not belong here
            // (`<F: (i32) => i32>`); so is a deeper line where the tokenizer found the list's '>'.
            var header = reader.CurrentTokenKind is TokenKind.OpenParenthesis or TokenKind.OpenBrace;
            var lines = open.OpensTypeArguments;
            var rest = reader;
            SkipRest(ref rest, header, lines);
            if (rest.CurrentTokenKind != TokenKind.Comma && !IsTypeClose(rest.CurrentTokenKind))
            {
                return false;
            }

            reader.Expect(SyntaxForm.Comma);
            SkipRest(ref reader, header, lines);
            reader.TryConsume(TokenKind.Comma);
        }

        return true;

        static void SkipRest(ref TokenReader reader, bool header, bool lines)
        {
            reader.SkipListItem(typeArguments: true);
            while (reader.CurrentTokenKind switch { TokenKind.EqualsGreaterThan => !header, TokenKind.Separator or TokenKind.StartBlock => lines, _ => false })
            {
                if (reader.CurrentTokenKind == TokenKind.StartBlock)
                {
                    reader.SkipCurrentBlock();
                }
                else
                {
                    reader.Advance();
                }

                reader.SkipListItem(typeArguments: true);
            }
        }
    }

    private static bool IsTypeClose(TokenKind kind)
        => kind is TokenKind.GreaterThan or TokenKind.GreaterThanGreaterThan or TokenKind.GreaterThanEquals or TokenKind.GreaterThanGreaterThanEquals;
}
