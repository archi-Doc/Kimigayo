// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The associated Types' syntax (Appendix F.6.2, F.8; SPEC 8.5): a Container body's associate item, its Origin parameters and the
// Origin application of an associated Type name.
public static partial class Parser
{
    /// <summary>Parses an <c>associate</c> item of a Container body (Appendix F.6.2): an associated Type requirement
    /// (<c>AssociatedTypeDeclaration</c>), which only a Contract declares and keeps among its Constraints when it has a requirement, or an
    /// associated Type specification (<c>AssociatedTypeSpecification</c>), a member of its owner, whatever the owner (SPEC 8.5.1).</summary>
    /// <param name="reader">The token reader at <c>associate</c>.</param>
    /// <param name="container">The Container whose body holds the item.</param>
    /// <param name="token">The <c>associate</c> token.</param>
    internal static void ParseAssociatedTypeItem(ref TokenReader reader, DeclarationContainerKoto container, Token token)
    {
        // An associate declaration takes no attributes (SPEC 6.7) and no access word (SPEC F.6.2).
        ReportPendingAttributes(ref reader);
        RejectAccessWord(ref reader);
        reader.Advance();
        if (IsTypeConstraintStart(ref reader))
        {
            var associated = ParseAssociatedConstraint(ref reader, container);
            if (associated is not null)
            {
                associated.IsAssociatedConstraint = true;
                ValidateAssociatedParameters(ref reader, associated.Left);
                if (reader.TryConsume(TokenKind.For))
                {
                    associated.FormationType = ParseType(ref reader, TypeContext.Type);
                    associated.FormationType.Parent = associated;
                    associated.Span = SourceSpan.FromBounds(associated.Span.Start, associated.FormationType.Span.End);
                }

                ParseAttachedOriginBlock(ref reader, associated);
                reader.Document(associated, associated.Span.End);

                if (DeclaresAssociatedType(container, associated.Left))
                {
                    container.AddTypeConstraint(associated);
                }
                else
                {
                    container.AddLast(associated);
                }
            }
        }
        else
        {
            if (container is not ContractKoto)
            {
                // Only a Contract declares an associated Type requirement; the declaration is skipped with its line.
                reader.Unexpected(SyntaxForm.AssociatedTypeDeclaration, token.Span);
                SkipDeclarationLine(ref reader);
                return;
            }

            var name = reader.CurrentToken;
            if (!name.Kind.IsIdentifierOrContextualKeyword())
            {
                OmitDeclaration(ref reader, reader.Expect(SyntaxForm.Name));
                return;
            }

            reader.Advance();
            if (!IdentifierNameKoto.TryCreate(ref reader, name, out var identifier))
            {
                OmitDeclaration(ref reader, reader.Diagnostic.LastError); // The invalid identifier is reported once.
            }
            else
            {
                Koto head = reader.CurrentTokenKind switch
                {
                    TokenKind.OpenBrace => ParseAssociatedParameters(ref reader, identifier, InDeclaration),
                    TokenKind.OpenParenthesis => ParseOriginApplication(ref reader, identifier),
                    _ => identifier,
                };
                ValidateAssociatedParameters(ref reader, head);
                var formation = reader.TryConsume(TokenKind.For) ? ParseType(ref reader, TypeContext.Type) : null;
                var associated = new SyntaxFormKoto(
                    ref reader,
                    SourceSpan.FromBounds(name.Span.Start, (formation ?? head).Span.End),
                    KotoKind.AssociatedType,
                    TokenKind.Associate.ToText(),
                    formation is null ? [head] : [head, formation],
                    separator: TokenKind.For.ToText());
                ParseAttachedOriginBlock(ref reader, associated);
                reader.Document(associated, associated.Span.End);
                container.AddLast(associated);
            }
        }
    }

    internal static OriginApplicationKoto ParseOriginApplication(ref TokenReader reader, Koto type)
    {
        // Each argument is a delimiter region of its own (SPEC F.4.4).
        var region = reader.EnterRegion();
        var open = reader.Read().Span.Start;
        var arguments = default(TemporaryKotoList);
        var end = reader.CurrentTokenRange.End;
        if (reader.CurrentTokenKind == TokenKind.CloseParenthesis)
        {
            reader.Expect(SyntaxForm.Name);
        }

        while (reader.CanRead && reader.CurrentTokenKind is not (TokenKind.CloseParenthesis or TokenKind.Separator or TokenKind.EndBlock))
        {
            arguments.Add(ParseOriginAtom(ref reader));
            if (!reader.TryConsume(TokenKind.Comma))
            {
                break;
            }

            if (reader.CurrentTokenKind == TokenKind.CloseParenthesis)
            {
                reader.Expect(SyntaxForm.Name);
            }
        }

        reader.ExpectCloser(TokenKind.CloseParenthesis, out var close);
        reader.RestoreRegion(region);
        end = Math.Max(end, close.End);

        return new(ref reader, SourceSpan.FromBounds(type.Span.Start, end), type, OriginEntries.Names(SourceSpan.FromBounds(open, end), arguments.ToArray()));
    }

    // SPEC 8.5.1: in a Contract a Name with `is` declares its associated Type with that requirement, a Constraint of the Contract; every other
    // item is a specification (8.5.1, 8.5.3), a member of its owner, whatever the owner.
    private static bool DeclaresAssociatedType(DeclarationContainerKoto container, Koto head)
        => container is ContractKoto && IsAssociatedTypeName(head, out var qualified) && !qualified;

    // SPEC 8.5.4, F.6.2: the Origin parameters in braces after an associated Type's Name in its item, one record a refused list. The family keeps
    // its count, and a refused Name its meaning (PrepareAssociatedOrigins); the item, which still names its associated Type, rests on the record.
    private static OriginApplicationKoto ParseAssociatedParameters(ref TokenReader reader, Koto name, OriginEntryKind admitted)
    {
        var entries = ParseOriginBraces(ref reader, out var cause);
        RecoverItem(ref reader, entries.Items[^1].Value, cause); // What follows it in a malformed list is not known.
        cause ??= RejectEntry(ref reader, entries, admitted);
        foreach (ref var entry in entries.Items.AsSpan())
        {
            if (cause is not null && !Admits(admitted, entry))
            {
                if (WritesName(entry))
                {
                    RecoverItem(ref reader, entry.Value, cause);
                }
                else
                {
                    entry.Value = new ErrorKoto(ref reader, entry.Value.Span) { Cause = cause };
                }
            }
        }

        return new(ref reader, SourceSpan.FromBounds(name.Span.Start, entries.Span.End), name, entries);
    }

    // The parameters in parentheses (temporary: OB-N16), one record an entry, once their item is read.
    private static void ValidateAssociatedParameters(ref TokenReader reader, Koto head)
    {
        while (head is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner })
        {
            head = inner;
        }

        if (head is OriginApplicationKoto { OriginEntries.InParentheses: true } application)
        {
            foreach (ref var entry in application.OriginEntries.Items.AsSpan())
            {
                var parameter = entry.Value;
                if (!WritesName(entry) && parameter.Expected(SyntaxForm.Name) is { } cause)
                {
                    // The application keeps a recovery parameter, so Binding's own check of its Origins rests on the Error.
                    parameter.Parent = null;
                    entry.Value = new ErrorKoto(ref reader, parameter.Span) { Cause = cause, Parent = application };
                }
            }
        }
    }
}
