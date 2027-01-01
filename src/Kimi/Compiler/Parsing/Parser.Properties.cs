// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// A Property and its accessors (SPEC 11, Appendix F.7): the declaration, the inline accessor list, the accessor block, and one accessor's
// header, parameters and body.
// Input: a reader after the Property keyword, with the prefix pending, and the Declaration Container the Property is declared in. Output:
// a PropertyKoto with its accessors, or null after an error.
// Invariants: SPEC 11.1's initializer column is judged here alone: a computed Property or requirement takes none, and a static stored
// Property (its container's members are static) requires one, missing at the header's insertion point and blaming no token, which a
// recovery initializer stands for; after an accessor header without its get or set keyword the accessor set is unknown, so its accessor
// checks rest on the Error; an access modifier on an accessor that takes none is the one Error, with the accessor and its Property kept
// as recoveries.
public static partial class Parser
{
    /// <summary>Parses a Property declaration and its optional accessor list.</summary>
    /// <param name="reader">The token reader positioned after the declaration keyword.</param>
    /// <param name="token">The Property declaration keyword token.</param>
    /// <param name="container">The Declaration Container the Property is declared in.</param>
    /// <returns>The parsed Property, or <see langword="null"/> after an error.</returns>
    public static PropertyKoto? ParseProperty(ref TokenReader reader, ref Token token, DeclarationContainerKoto container)
    {
        var propertyContext = reader.TakeContext();
        if (ParseDeclarationName(ref reader) is not { } nameKoto)
        {
            return null;
        }

        var computed = token.Kind is TokenKind.Computed or TokenKind.Property;
        Koto typeKoto;
        if (reader.TryConsume(TokenKind.Colon, out _, false))
        {
            reader.ReportMisplacedAttributes();
            typeKoto = ParseType(ref reader, TypeContext.Type);
        }
        else
        {
            // SPEC 11.6: every Property and requirement states its Type; the recovery Type stands for the missing annotation (SPEC 23.1.2), so
            // the Property's uses rest on this Error and its initializer is bound with no expected Type.
            typeKoto = new ErrorKoto(ref reader, new SourceSpan(nameKoto.Span.End, 0)) { Cause = reader.Expect(SyntaxForm.TypeAnnotation) };
        }

        Koto? initializerKoto = default;
        if (reader.TryConsume(TokenKind.Equals, out var equalsSpan, false))
        {
            initializerKoto = ParseVariableInitializer(ref reader);
            if (computed)
            {
                // The value of a computed Property comes from get; the written initializer is discarded.
                reader.Unexpected(SyntaxForm.ComputedInitializer, SourceSpan.FromBounds(equalsSpan.Start, initializerKoto.Span.End));
                initializerKoto = null;
            }
        }
        else if (!computed && container.HasStaticMembersOnly)
        {
            // SPEC 11.1, 11.8: a group's or rootgroup's stored Property needs an initializer. The rule expects no token, so the initializer
            // is missing at the insertion point after the header and a token that follows keeps its own check (SPEC 23.1.2). The recovery
            // initializer stands for it, so the static's value rests on this Error.
            var at = reader.PreviousSyntaxEnd;
            initializerKoto = new ErrorKoto(ref reader, new SourceSpan(at, 0)) { Cause = reader.Missing(SyntaxForm.Initializer, at) };
        }

        var hasInlineAccessors = reader.TryConsume(TokenKind.Has, out var hasSpan, false);

        var property = new PropertyKoto(ref reader, propertyContext, token, nameKoto, typeKoto, initializerKoto, hasInlineAccessors);
        reader.Hover(property, nameKoto.Span);

        var unavailableAccessor = false;
        if (hasInlineAccessors)
        {
            if (!property.IsContractRequirement)
            {
                reader.Unexpected(SyntaxForm.InlineAccessors, hasSpan);
            }

            unavailableAccessor = ParseInlinePropertyAccessors(ref reader, property);
        }

        // The accessor list behind a token left on the header's line is the Property's own; behind inline accessors none is.
        var blamed = reader.TrySkipSeparatorsTo(TokenKind.StartBlock) ? null : reader.ExpectLineEnd(bodyMayFollow: !hasInlineAccessors);
        reader.Declare(property, token.Kind, nameKoto.Span, nameKoto.Span.End, propertyContext.ModifierKind, propertyContext.AttributeKoto);
        if (reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            if (hasInlineAccessors)
            {
                reader.Unexpected(SyntaxForm.IndentedBody);
                reader.SkipCurrentBlock();
            }
            else
            {
                unavailableAccessor = ParsePropertyAccessorBlock(ref reader, property, blamed);
            }
        }

        if (unavailableAccessor)
        {
            return null;
        }

        if (property.DeclarationKind is PropertyDeclarationKind.Computed or PropertyDeclarationKind.Requirement &&
            property.GetAccessor(PropertyAccessorKind.Get) is null && reader.CodeContext.RecoveryCause(property) is null)
        {
            reader.CodeContext.RecordRecovery(property, reader.Expect(SyntaxForm.Getter));
        }

        return property;
    }

    private static bool ParseInlinePropertyAccessors(ref TokenReader reader, PropertyKoto property)
    {
        var parsedAny = false;
        var unavailableAccessor = false;
        while (reader.CanRead)
        {
            if (ScanHeaderModifiers(ref reader, HeaderWord.AccessorIntroducer) == HeaderScan.Reported)
            {
                unavailableAccessor = true;
                parsedAny = true;
                reader.SkipUntil(TokenKind.Comma, TokenKind.Separator, TokenKind.EndBlock);
                if (reader.TryConsume(TokenKind.Comma))
                {
                    continue;
                }

                break;
            }

            parsedAny = true;
            if (!TryParseAccessorHeader(ref reader, out var header))
            {
                reader.CodeContext.RecordRecovery(property, reader.Expect(SyntaxForm.Accessor));
                reader.SkipUntil(TokenKind.Comma, TokenKind.Separator, TokenKind.EndBlock);
                break;
            }

            var accessor = new PropertyAccessorKoto(
                ref reader,
                SourceSpan.FromBounds(header.Start, header.Keyword.Span.End),
                header.Modifier,
                header.Kind,
                default);
            if (header.Modifier != ModifierKind.NoModifier)
            {
                RejectAccessorModifier(ref reader, property, accessor, header);
            }

            AddPropertyAccessor(ref reader, property, accessor, header.Keyword);

            if (!reader.TryConsume(TokenKind.Comma))
            {
                break;
            }

            if (!reader.CanRead || reader.CurrentTokenKind is TokenKind.Separator or TokenKind.EndBlock)
            {
                reader.Expect(SyntaxForm.Accessor);
                break;
            }
        }

        if (!parsedAny)
        {
            reader.Expect(SyntaxForm.Accessor);
        }

        return unavailableAccessor;
    }

    // The indented accessor list. A line of it that is no accessor is told at its first token, each by itself; up to the first accessor it
    // rests on `blamed`, the token left on the header's line, whose text it continues (`computed area() -> i32` before statements).
    private static bool ParsePropertyAccessorBlock(ref TokenReader reader, PropertyKoto property, DiagnosticKey? blamed)
    {
        var unavailableAccessor = false;
        var blockStart = reader.CurrentTokenRange;
        reader.Advance();
        while (reader.CanRead)
        {
            reader.SkipSeparators();

            if (reader.CurrentTokenKind == TokenKind.EndBlock)
            {
                var blockEnd = reader.PreviousSyntaxEnd;
                reader.Advance();
                property.CompleteSpan(blockEnd);
                return unavailableAccessor;
            }

            if (IsOriginRelationStart(ref reader))
            {
                // SPEC 15.3.3: a Property owns no clause, an accessor its own.
                ParseOriginRelation(ref reader).Unexpected(SyntaxForm.OriginClause);
                continue;
            }

            if (ScanHeaderModifiers(ref reader, HeaderWord.AccessorIntroducer) == HeaderScan.Reported)
            {
                unavailableAccessor = true;
                SkipItemForRecovery(ref reader);
                continue;
            }

            if (!TryParseAccessorHeader(ref reader, out var header))
            {
                reader.CodeContext.RecordRecovery(property, blamed ?? reader.Expect(SyntaxForm.Accessor));
                reader.SkipLine();
                continue;
            }

            blamed = null;
            ParseAccessor(ref reader, property, header);
        }

        property.CompleteSpan(Math.Max(property.Span.End, blockStart.End));
        reader.Expect(SyntaxForm.Accessor);
        return unavailableAccessor;
    }

    // One accessor of an indented accessor list after its header (SPEC F.7): its signature, its body and the line's end.
    private static void ParseAccessor(ref TokenReader reader, PropertyKoto property, in AccessorHeader header)
    {
        var accessorToken = header.Keyword;
        var accessorKind = header.Kind;
        var originHeader = ParseSignatureHeader(ref reader);
        AccessorParameters? parameters = reader.CurrentTokenKind == TokenKind.OpenParenthesis ? ParseAccessorParameters(ref reader, accessorKind) : null;
        var hasSignature = parameters is not null;

        if (reader.CurrentTokenKind == TokenKind.MinusGreaterThan)
        {
            // An accessor writes no result (SPEC 11.3, 11.4): the Type is read for its extent alone.
            var arrow = reader.Read().Span;
            var end = IsExpressionBoundary(ref reader) ? arrow.End : ParseType(ref reader, TypeContext.Type).Span.End;
            reader.Unexpected(SyntaxForm.AccessorResult, SourceSpan.FromBounds(arrow.Start, end));
        }

        var accessor = new PropertyAccessorKoto(
            ref reader,
            SourceSpan.FromBounds(header.Start, parameters?.End ?? accessorToken.Span.End),
            header.Modifier,
            accessorKind,
            null,
            hasSignature,
            parameters?.ReceiverType,
            parameters?.ValueType)
        {
            ParameterNames = parameters?.Names ?? default,
        };
        reader.Written?.Head(accessor.Span);
        accessor.SetOriginHeader(originHeader);
        RestHeader(ref reader, originHeader, hasSignature && accessorKind == PropertyAccessorKind.Set && accessor.ValueType is null ? reader.Diagnostic.LastError : null);
        Koto? body = default;
        if (reader.CurrentTokenKind == TokenKind.EqualsGreaterThan)
        {
            body = ParseSingleBodyItem(ref reader);
        }
        else if (property.IsContractRequirement)
        {
            ParseAttachedOriginBlock(ref reader, accessor); // RequiredSignature := .. OriginClauses? (SPEC F.7).
        }
        else if (reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            body = ParseFunctionBlock(ref reader, null, accessor);
        }

        // An accessor that needs a signature, or that carries a body or a header, lacks its parameter list right after the keyword.
        if (!hasSignature &&
            (body is not null || originHeader is not null || property.IsContractRequirement || property.DeclarationKind == PropertyDeclarationKind.Computed))
        {
            RestHeader(ref reader, originHeader, reader.Missing(SyntaxForm.AccessorParameters, accessorToken.Span.End));
        }

        if (property.IsContractRequirement)
        {
            // A requirement accessor is a bare signature: no access modifier and no body.
            if (header.Modifier != ModifierKind.NoModifier)
            {
                RejectAccessorModifier(ref reader, property, accessor, header);
            }

            if (body is not null)
            {
                body.Unexpected(SyntaxForm.RequirementBody);
            }
        }
        else if (hasSignature && body is null)
        {
            reader.Expect(SyntaxForm.Body);
        }

        accessor.SetBody(body);
        AddPropertyAccessor(ref reader, property, accessor, accessorToken);

        if (body is not CodeBlockKoto)
        {
            reader.ExpectLineEnd();
        }
    }

    /// <summary>The parameter list of a GetterSignature or a SetterSignature (SPEC F.7).</summary>
    /// <param name="ReceiverType">The Type of the AccessorReceiver, <c>self: Type</c>, or <see langword="null"/> without one.</param>
    /// <param name="ValueType">The Type of a setter's <c>value: Type</c>, or <see langword="null"/> without one.</param>
    /// <param name="Names">The written receiver and setter input names.</param>
    /// <param name="End">The end of the list: its closer, or the last part read before a missing one.</param>
    private readonly record struct AccessorParameters(Koto? ReceiverType, Koto? ValueType, (SourceSpan Receiver, SourceSpan Value) Names, int End);

    // SPEC F.7: "(" AccessorReceiver? ")" of a GetterSignature, "(" (AccessorReceiver ",")? "value" ":" Type ")" of a SetterSignature; the
    // reader stands at "(".
    private static AccessorParameters ParseAccessorParameters(ref TokenReader reader, PropertyAccessorKind kind)
    {
        // Each parameter is a delimiter region of its own, as a function's is (SPEC F.4.4).
        var region = reader.EnterRegion();
        var end = reader.Read().Span.End;
        (SourceSpan Receiver, SourceSpan Value) names = default;
        Koto? receiverType = null;
        Koto? valueType = null;
        if (reader.IsCurrentIdentifier("self"))
        {
            names.Receiver = reader.Read().Span;
            if (!reader.Expect(TokenKind.Colon))
            {
                goto CloseParameters;
            }

            receiverType = ParseType(ref reader, TypeContext.Type);
            end = Math.Max(end, receiverType.Span.End);
            if (kind == PropertyAccessorKind.Set && !reader.Expect(TokenKind.Comma))
            {
                goto CloseParameters;
            }
        }

        if (kind == PropertyAccessorKind.Set)
        {
            if (reader.IsCurrentIdentifier("value"))
            {
                names.Value = reader.Read().Span;
                if (!reader.Expect(TokenKind.Colon))
                {
                    goto CloseParameters;
                }

                valueType = ParseType(ref reader, TypeContext.Type);
                end = Math.Max(end, valueType.Span.End);
            }
            else
            {
                reader.Expect(SyntaxForm.SetterValueParameter);
            }
        }

CloseParameters:
        // Whatever remains of the list is skipped after the one report at its first token.
        reader.ExpectCloser(TokenKind.CloseParenthesis, out var close);
        reader.RestoreRegion(region);

        return new(receiverType, valueType, names, Math.Max(end, close.End));
    }

    /// <summary>The header of one accessor: an optional access modifier and the get or set keyword.</summary>
    /// <param name="Start">The start of the header.</param>
    /// <param name="Modifier">The access modifier, or none.</param>
    /// <param name="ModifierEnd">The end of the modifier.</param>
    /// <param name="Keyword">The get or set keyword.</param>
    /// <param name="Kind">The accessor kind.</param>
    private readonly record struct AccessorHeader(int Start, ModifierKind Modifier, int ModifierEnd, Token Keyword, PropertyAccessorKind Kind);

    /// <summary>
    /// Reads an accessor's optional access modifier and its get or set keyword. Without the keyword the Property's accessor set is
    /// unknown after this: the caller records the Property as a recovery, on whose Error its accessor checks rest, and skips the text.
    /// </summary>
    private static bool TryParseAccessorHeader(ref TokenReader reader, out AccessorHeader header)
    {
        // An accessor list takes no attributes (SPEC 6.7): one is reported and kept for the accessor, which is still read.
        reader.ReportMisplacedAttributes();
        var start = reader.CurrentTokenRange.Start;
        var modifier = ParseAccessorAccessibility(ref reader);
        var modifierEnd = reader.PreviousEnd;
        var keyword = reader.CurrentToken;
        if (!TryGetPropertyAccessorKind(keyword.Kind, out var kind))
        {
            header = default;
            return false;
        }

        reader.Advance();
        header = new(start, modifier, modifierEnd, keyword, kind);
        return true;
    }

    /// <summary>
    /// Reports an access modifier on an accessor that takes none (an inline accessor, or a requirement accessor). The accessor and
    /// its Property are checked as recoveries: the modifier is the one Error.
    /// </summary>
    private static void RejectAccessorModifier(ref TokenReader reader, PropertyKoto property, PropertyAccessorKoto accessor, in AccessorHeader header)
    {
        var decorated = reader.Unexpected(SyntaxForm.AccessorAccessibility, SourceSpan.FromBounds(header.Start, header.ModifierEnd));
        reader.CodeContext.RecordRecovery(accessor, decorated);
        reader.CodeContext.RecordRecovery(property, decorated);
    }

    private static ModifierKind ParseAccessorAccessibility(ref TokenReader reader)
    {
        var modifier = GetAccessibilityModifier(reader.CurrentTokenKind);
        if (modifier != ModifierKind.NoModifier)
        {
            reader.Advance();
            if (modifier == ModifierKind.Protected && reader.TryConsume(TokenKind.Internal))
            {
                modifier = ModifierKind.ProtectedOrInternal;
            }
            else if (modifier == ModifierKind.Private && reader.TryConsume(TokenKind.Protected))
            {
                modifier = ModifierKind.ProtectedAndInternal;
            }
        }

        return modifier;
    }

    private static bool TryGetPropertyAccessorKind(TokenKind tokenKind, out PropertyAccessorKind accessorKind)
    {
        accessorKind = tokenKind == TokenKind.Get ? PropertyAccessorKind.Get : PropertyAccessorKind.Set;
        return tokenKind is TokenKind.Get or TokenKind.Set;
    }

    private static void AddPropertyAccessor(
        ref TokenReader reader,
        PropertyKoto property,
        PropertyAccessorKoto accessor,
        Token accessorToken)
    {
        if (property.DeclarationKind == PropertyDeclarationKind.Let && accessor.AccessorKind == PropertyAccessorKind.Set)
        {
            reader.Diagnostic.Add(accessorToken.Span, DiagnosticCode.LetPropertyCannotHaveSetter_Kd);
        }

        if (!property.TryAddAccessor(accessor))
        {
            reader.Diagnostic.Add(accessorToken.Span, DiagnosticCode.DuplicatePropertyAccessor_Kd, accessor.AccessorText);
        }
    }
}
