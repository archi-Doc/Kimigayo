// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Origin syntax (SPEC 8.1.2, 15.3.1, Appendix F.8): relations and attached relation blocks, Origin braces after a Type's or an associated
// Type's declared Name, a Semantics word or a Type, which one reader reads (ParseOriginBraces), borrow suffixes, and the rejection of the
// lists a Callable or an adaptation target takes none of.
// Input: a reader at the Origin syntax, or a parsed Type it annotates. Output: the nodes of the annotation, or the annotated Type.
// Invariants: an item before text that a list's recovery skipped is a recovery (Parser.Recovery).
// Prohibitions: what an Origin Name denotes, and whether a relation holds, belong to Binding and the ownership analyses.
public static partial class Parser
{
    // What a place admits in braces (SPEC 15.3.1, 8.5.4, Admits): a Type name and a layer; an associated Type's declaration; its specification.
    private const OriginEntryKind InType = OriginEntryKind.Reference | OriginEntryKind.Declaration;
    private const OriginEntryKind InDeclaration = OriginEntryKind.Declaration;
    private const OriginEntryKind InSpecification = OriginEntryKind.Declaration | OriginEntryKind.Unused;

    internal static bool IsOriginRelationStart(ref TokenReader reader)
    {
        if (!reader.IsCurrentIdentifier("origin"))
        {
            return false;
        }

        if (reader.PeekKind(1).IsIdentifierOrContextualKeyword())
        {
            return true;
        }

        // Keep ordinary origin(...) calls available, while accepting a grouped left side.
        if (reader.PeekKind(1) == TokenKind.OpenParenthesis)
        {
            var depth = 0;
            for (var offset = 1; offset < reader.Remaining; offset++)
            {
                var kind = reader.PeekKind(offset);
                if (kind == TokenKind.OpenParenthesis)
                {
                    depth++;
                }
                else if (kind == TokenKind.CloseParenthesis && --depth == 0)
                {
                    var next = reader.PeekToken(offset + 1);
                    return next.Kind is TokenKind.EqualsEquals or TokenKind.And || reader.GetSpan(next) is "outlives";
                }
                else if (kind is TokenKind.Separator or TokenKind.EndBlock or TokenKind.Invalid)
                {
                    break;
                }
            }
        }

        return false;
    }

    internal static OriginRelationKoto ParseOriginRelation(ref TokenReader reader)
    {
        var start = reader.Read().Span.Start;
        var left = ParseOriginExpression(ref reader);
        var equality = reader.TryConsume(TokenKind.EqualsEquals);
        DiagnosticKey? cause = null;
        if (!equality)
        {
            if (reader.IsCurrentIdentifier("outlives"))
            {
                reader.Advance();
            }
            else if (reader.CurrentTokenKind is TokenKind.Separator or TokenKind.StartBlock or TokenKind.EndBlock || !reader.CanRead)
            {
                // The line ends after the left operand: the operator is missing at its insertion point, and the right operand,
                // missing at the same point, rests on it (DIAGNOSTICS.md §4.4).
                var at = new SourceSpan(reader.PreviousSyntaxEnd, 0);
                reader.Diagnostic.Add(at, DiagnosticCode.OriginRelationOperator_Kd);
                var missing = new ErrorKoto(ref reader, at) { Cause = reader.Diagnostic.LastError };
                var incomplete = new OriginRelationKoto(ref reader, SourceSpan.FromBounds(start, left.Span.End), left, missing, false);
                RecoverItem(ref reader, incomplete, missing.Cause);
                reader.ExpectLineEnd();
                return incomplete;
            }
            else
            {
                reader.AddDiagnostic(DiagnosticCode.OriginRelationOperator_Kd);
                cause = reader.Diagnostic.LastError;
                // A misspelled relation operator, a comparison operator or `=`, is the cause; preserve the right operand for recovery.
                // A missing operator before an Origin atom does not consume that atom.
                if (IsComparisonOperator(reader.CurrentTokenKind) || reader.CurrentTokenKind == TokenKind.Equals)
                {
                    reader.Advance();
                }
            }
        }

        var right = ParseOriginExpression(ref reader);
        var relation = new OriginRelationKoto(ref reader, SourceSpan.FromBounds(start, Math.Max(left.Span.End, right.Span.End)), left, right, equality);
        RecoverItem(ref reader, relation, cause);
        reader.ExpectLineEnd();
        return relation;
    }

    internal static void ParseAttachedOriginBlock(ref TokenReader reader, Koto owner)
    {
        if (!reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            return;
        }

        reader.Advance();
        while (reader.CanRead)
        {
            reader.SkipSeparators();
            if (reader.TryConsume(TokenKind.EndBlock))
            {
                return;
            }

            if (IsOriginRelationStart(ref reader))
            {
                OriginClauses.Add(owner, ParseOriginRelation(ref reader));
            }
            else if (owner is IsKoto clause && IsEffectStart(ref reader, specification: true))
            {
                clause.AddEffectBound(ParseEffectItem(ref reader, clause));
            }
            else
            {
                reader.AddDiagnostic(DiagnosticCode.AttachedOriginRelation_Kd);
                if (reader.CurrentTokenKind == TokenKind.StartBlock)
                {
                    reader.SkipCurrentBlock();
                }
                else
                {
                    reader.Advance();
                    reader.SkipUntil(TokenKind.Separator, TokenKind.EndBlock);
                }
            }
        }
    }

    private static void ParseBorrowOriginSuffix(ref TokenReader reader, Koto type)
    {
        if (!reader.IsCurrentIdentifier("during") && !reader.IsCurrentIdentifier("from"))
        {
            return;
        }

        var keyword = reader.Read();
        if (reader.GetSpan(keyword) is "from")
        {
            // SPEC 3.3.2, 23.1.3: the annotation keyword is during; the repair candidate replaces the former spelling.
            reader.Diagnostic.AddSyntax(keyword.Span, DiagnosticCode.BorrowOriginKeyword_Kd, repairs: reader.ReplaceToken(keyword.Span, "during"));
            RecoverItem(ref reader, type, reader.Diagnostic.LastError);
        }

        var expression = ParseOriginAtom(ref reader);
        RecoverItem(ref reader, type, expression is ErrorKoto error ? error.Cause : reader.CodeContext.RecoveryCause(expression));
        if (reader.CurrentTokenKind == TokenKind.And && !reader.ConstraintRequirement)
        {
            reader.AddDiagnostic(DiagnosticCode.BorrowOriginIntersection_Kd);
            RecoverItem(ref reader, type, reader.Diagnostic.LastError);
            // Recover the whole malformed intersection here, retaining the first annotation. The enclosing
            // parameter/Type delimiter is still available and is not itself missing.
            while (reader.TryConsume(TokenKind.And))
            {
                _ = ParseOriginAtom(ref reader);
            }
        }

        var span = SourceSpan.FromBounds(keyword.Span.Start, Math.Max(keyword.Span.End, expression.Span.End));
        var origins = new OriginEntries(span, new OriginEntry(OriginEntryKind.Name, expression.Span, expression));
        if (type is TypeSemanticsKoto { HasOrigin: true })
        {
            reader.Diagnostic.Add(keyword.Span, DiagnosticCode.DuplicateBorrowOrigin_Kd); // The Type has braces, which stay.
            RecoverItem(ref reader, type, reader.Diagnostic.LastError);
        }
        else if (type is TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false } target)
        {
            // SPEC 3.3.2: during is accepted on the borrow Semantics, raw (an optional Origin, SPEC 5.7) and a pair binder.
            target.SetOrigins(origins);
            if (!CarriesOrigin(target.SemanticsKind))
            {
                reader.Diagnostic.Add(keyword.Span, DiagnosticCode.BorrowOriginSemantics_Kd);
                RecoverItem(ref reader, type, reader.Diagnostic.LastError);
            }
        }
        else if (type is TypeSemanticsKoto { IsNamedType: true } named)
        {
            // SPEC 3.3.2, 15.3.1: after a named Type, during binds the only slot of a one-slot schema; Binding checks the schema.
            named.SetOrigins(origins);
        }
        else
        {
            reader.Diagnostic.Add(keyword.Span, DiagnosticCode.BorrowOriginTarget_Kd);
            RecoverItem(ref reader, type, reader.Diagnostic.LastError);
        }

        // Consume malformed repetitions locally without changing the first annotation.
        while (reader.IsCurrentIdentifier("during") || reader.CurrentTokenKind == TokenKind.Question)
        {
            var extra = reader.Read();
            var code = extra.Kind == TokenKind.Question
                ? DiagnosticCode.BorrowOriginSuffixOrder_Kd
                : DiagnosticCode.DuplicateBorrowOrigin_Kd;
            reader.Diagnostic.Add(extra.Span, code);
            RecoverItem(ref reader, type, reader.Diagnostic.LastError);
            if (extra.Kind != TokenKind.Question)
            {
                _ = ParseOriginAtom(ref reader);
            }
        }
    }

    /// <summary>Reports and consumes an Origin header written after a function or accessor Name; callables declare no Origin slots (SPEC 15.3.2).</summary>
    /// <param name="reader">The token reader.</param>
    private static void RejectCallableOriginList(ref TokenReader reader)
    {
        if (reader.CurrentTokenKind == TokenKind.OpenBrace)
        {
            reader.AddDiagnostic(DiagnosticCode.CallableOriginList_Kd);
            _ = ParseOriginBraces(ref reader, out _);
        }
    }

    // SPEC 15.3.2, F.8 OriginHeader := "{" TrailingList<OriginDeclaration> "}", or bare names, all or none (temporary: OB-N16). One record a
    // header at its first other entry; every name that an entry writes stays a slot, so what uses the slot keeps its meaning, and a check
    // that counts the slots rests on the record (OriginNameList.Cause).
    private static OriginNameList? ParseOriginHeader(ref TokenReader reader)
    {
        if (reader.CurrentTokenKind != TokenKind.OpenBrace)
        {
            return null;
        }

        var entries = ParseOriginBraces(ref reader, out var cause);
        var names = new OriginNameList { HeaderSpan = entries.Span, Bare = entries.Items[0].Kind != OriginEntryKind.Declaration };
        foreach (var entry in entries.Items)
        {
            var name = WritesName(entry);
            if (cause is null && (!name || entry.Slot is not null || names.Bare != (entry.Kind == OriginEntryKind.Reference)))
            {
                cause = reader.Expect(SyntaxForm.OriginSlotName, new(TokenKind.Identifier, entry.Span));
            }

            if (name)
            {
                var reference = entry.Kind == OriginEntryKind.Reference;
                names.Add((reference ? entry.Slot : null) ?? ((IdentifierNameKoto)entry.Value).IdentifierName, reference ? entry.Span : entry.Value.Span);
            }
        }

        names.Cause = cause;
        return names;
    }

    /// <summary>Judges an adaptation target read as a Type by SPEC 13.5.1's two rules of its own chain, through grouping and Semantics
    /// layers down to its Core: no Origin annotation on a borrow layer, and no bound Container qualifier as the head of the Core's
    /// path (F.5). Types nested in the Core keep both forms. Each form written is one record, and the Type it writes, the annotated
    /// layer or the Core's path, is a written Type outside its grammar (RecoverWrittenType); a recovered part ends the walk.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="type">The parsed target.</param>
    private static void CheckAdaptationTarget(ref TokenReader reader, Koto type)
    {
        while (!IsRecoveredType(ref reader, type))
        {
            if (type is ParenthesizedTypeKoto grouped)
            {
                type = grouped.Type;
            }
            else if (type is TypeSemanticsKoto { Type: { } inner } layer)
            {
                // SPEC 13.5.1: the chain's Origins are inferred, so no layer of it states one, a raw layer included.
                if (!layer.IsTransparentWrapper && layer.HasOrigin)
                {
                    RecoverWrittenType(ref reader, layer, layer.Unexpected(SyntaxForm.AdaptationOrigin));
                }

                type = inner;
            }
            else
            {
                // Stop at a Core. Payloads and function contracts contain independent
                // complete Types; their annotations do not prescribe this operation's borrow.
                // SPEC 13.5.1, F.5: a bound Container qualifier is unavailable as the head of the target's own path, even through
                // grouping. A path's grouped head that is no Function Type is one (ContinuesGroupedType; a Tuple or Unit head is its own node).
                var head = ContainerPathHead(type);
                if (!ReferenceEquals(head, type) && head is ParenthesizedTypeKoto { Type: not FunctionTypeKoto })
                {
                    RecoverWrittenType(ref reader, type, head.Unexpected(SyntaxForm.AdaptationQualifier));
                }

                return;
            }
        }
    }

    // Whether a Semantics carries an Origin: a borrow, raw or a pair binder (SPEC 3.3.2).
    private static bool CarriesOrigin(SemanticsKind semantics)
        => semantics is not (SemanticsKind.Owner or SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc);

    // The kind of the token after the Origin braces at the offset, or at the offset where none stand; Invalid where a list does not close. It tells
    // whose the list is before the list is read: a Semantics prefix's ("/", SPEC F.5), a path's segment's (".", F.5, F.9.1) or a Constraint
    // subject's ("is", F.6). A second list is an error of the same owner's (ParseOriginBraces).
    private static TokenKind KindAfterOrigins(ref TokenReader reader, int offset)
    {
        while (offset >= 0 && reader.PeekKind(offset) == TokenKind.OpenBrace)
        {
            offset = SkipBalanced(ref reader, offset, TokenKind.OpenBrace, TokenKind.CloseBrace);
        }

        return offset < 0 ? TokenKind.Invalid : reader.PeekKind(offset);
    }

    // SPEC F.5 TypeSegment := TypeName TypeArguments? OriginBraces?, F.9.1 PostfixSuffix := OriginBraces "." ..: the braces after a Type that is no
    // layer or after an expression's path; a name alone takes them, and what it denotes is Binding's.
    private static Koto ParseTypeOrigin(ref TokenReader reader, Koto type)
    {
        if (reader.CurrentTokenKind != TokenKind.OpenBrace)
        {
            return type;
        }

        var origins = ParseTypeBraces(ref reader, out var cause);
        var end = type is MemberAccessKoto { Right: ErrorKoto name } ? name : type; // A path whose last Name failed names nothing.
        cause ??= RejectEntry(ref reader, origins, InType) ?? (end is ErrorKoto error ? error.Cause : reader.CodeContext.RecoveryCause(type));
        var annotated = type as TypeSemanticsKoto ?? new TypeSemanticsKoto(ref reader, type.Span, type);
        RecoverItem(ref reader, annotated, cause);
        if (!IsRecoveredType(ref reader, end) && !EndsInName(type))
        {
            reader.Diagnostic.Add(origins.Span, DiagnosticCode.OriginBracesTarget_Kd);
            RecoverItem(ref reader, annotated, reader.Diagnostic.LastError);
        }

        annotated.SetOrigins(origins);
        return annotated;

        static bool EndsInName(Koto path) => path switch
        {
            TypeSemanticsKoto { Type: { } inner } wrapper => wrapper.IsTransparentWrapper && EndsInName(inner),
            MemberAccessKoto member => member.Right is IdentifierNameKoto or TypeSemanticsKoto { Type: null },
            _ => IsPathLeaf(path) || path is GenericsKoto,
        };
    }

    // SPEC 15.3.1: the braces of a Type, a layer's or a name's: a second list is an error of the same Type and is dropped.
    private static OriginEntries ParseTypeBraces(ref TokenReader reader, out DiagnosticKey? cause)
    {
        var origins = ParseOriginBraces(ref reader, out cause);
        while (reader.CurrentTokenKind == TokenKind.OpenBrace)
        {
            var further = ParseOriginBraces(ref reader, out var malformed);
            reader.Diagnostic.Add(further.Span, DiagnosticCode.DuplicateBorrowOrigin_Kd);
            cause ??= malformed ?? reader.Diagnostic.LastError;
        }

        return origins;
    }

    // SPEC 15.3.1 OriginBraces := "{" TrailingList<OriginEntry> "}": the one reader of Origins in braces. It reads one list, any entry of it, and
    // gives the entry its kind; the place judges the kinds (RejectEntry). The entries name their slots all or none. `cause`: the Error of a
    // malformed list, on which its owner rests.
    private static OriginEntries ParseOriginBraces(ref TokenReader reader, out DiagnosticKey? cause)
    {
        var open = reader.Read().Span;
        var items = new OriginEntry[1];
        var count = 0;
        cause = null;
        do
        {
            if (count == items.Length)
            {
                Array.Resize(ref items, count * 2);
            }

            if (count != 0 && cause is null && NamesSlot(ref reader) != (items[0].Slot is not null))
            {
                cause = items[0].Slot is null ? reader.Unexpected(SyntaxForm.OriginSlotName) : reader.Expect(SyntaxForm.OriginSlotName);
            }

            items[count++] = ParseOriginEntry(ref reader, out var failed);
            cause ??= failed;
        }
        while (reader.TryConsume(TokenKind.Comma) && reader.CurrentTokenKind != TokenKind.CloseBrace);

        var unclosed = reader.ExpectCloser(TokenKind.CloseBrace, out var close);
        cause ??= unclosed;
        Array.Resize(ref items, count);
        return new(SourceSpan.FromBounds(open.Start, Math.Max(items[^1].Span.End, close.End)), items);
    }

    // Whether the entry at the reader begins with a slot's Name and ":".
    private static bool NamesSlot(ref TokenReader reader) => reader.CurrentTokenKind.IsIdentifierOrContextualKeyword() && reader.PeekKind(1) == TokenKind.Colon;

    // SPEC 15.3.1 OriginEntry := (Name ":")? ("origin" Name | OriginExpression | "own" | "_"). Inside braces `origin` always begins a
    // declaration and `own` is always the owning mark, so neither names an Origin, also where a value has that name (SPEC 15.3.4).
    private static OriginEntry ParseOriginEntry(ref TokenReader reader, out DiagnosticKey? cause)
    {
        cause = null;
        var start = reader.CurrentToken.Start;
        string? slot = null;
        if (NamesSlot(ref reader))
        {
            slot = reader.GetIdentifier(reader.CurrentToken);
            reader.Advance(2);
        }

        var kind = OriginEntryKind.Reference;
        Koto value;
        if (reader.IsCurrentIdentifier("origin"))
        {
            kind = OriginEntryKind.Declaration;
            reader.Advance();
            var name = reader.CurrentToken;
            value = !name.Kind.IsIdentifierOrContextualKeyword() || name.Kind == TokenKind.Static || IsReserved(ref reader, name) ? NoOrigin(ref reader, name) : ParseName(ref reader);
        }
        else if (reader.PeekKind(1) is TokenKind.Comma or TokenKind.CloseBrace && reader.IsCurrentIdentifier("own"))
        {
            kind = OriginEntryKind.Own;
            value = ParseName(ref reader);
        }
        else if (reader.PeekKind(1) is TokenKind.Comma or TokenKind.CloseBrace && reader.CurrentTokenKind == TokenKind.Underscore)
        {
            kind = OriginEntryKind.Unused;
            value = new IdentifierNameKoto(ref reader, reader.Read(), "_");
        }
        else
        {
            var first = reader.Position;
            value = ParseOriginExpression(ref reader);
            for (var i = first - reader.Position; i < 0; i++)
            {
                if (IsReserved(ref reader, reader.PeekToken(i)))
                {
                    value = NoOrigin(ref reader, reader.PeekToken(i));
                    break;
                }
            }
        }

        if (OriginFailure(ref reader, value) is { } failed)
        {
            cause = failed;
            reader.SkipListItem(); // The rest of the entry is not known, so the closer finds nothing more to report.
        }

        return new(kind, SourceSpan.FromBounds(start, Math.Max(start, value.Span.End)), value, slot);

        static bool IsReserved(ref TokenReader reader, Token token) => reader.IsIdentifierToken(token, "own") || reader.IsIdentifierToken(token, "origin");

        static Koto NoOrigin(ref TokenReader reader, Token found) => new ErrorKoto(ref reader, found.Span) { Cause = reader.Expect(SyntaxForm.Name, found) };
    }

    // The Error of the part of an Origin expression that failed, or null.
    private static DiagnosticKey? OriginFailure(ref TokenReader reader, Koto origin)
    {
        while (origin is BinaryKoto meet)
        {
            if (OriginFailure(ref reader, meet.Right) is { } failed)
            {
                return failed;
            }

            origin = meet.Left;
        }

        return origin is ErrorKoto error ? error.Cause ?? DiagnosticKey.Unresolved
            : reader.CodeContext.RecoveryCause(origin) ?? (origin is ParenthesizedKoto group ? OriginFailure(ref reader, group.Operand) : null);
    }

    // Whether a place takes an entry: one of the kinds that it admits, and a slot's name only where it admits references, which fill slots.
    private static bool Admits(OriginEntryKind admitted, in OriginEntry entry)
        => (entry.Kind & admitted) != 0 && (entry.Slot is null || (admitted & OriginEntryKind.Reference) != 0);

    // The first entry that its place does not admit is one record; a malformed list, whose record stands, is not judged.
    private static DiagnosticKey? RejectEntry(ref TokenReader reader, OriginEntries list, OriginEntryKind admitted)
    {
        foreach (var entry in list.Items)
        {
            if (!Admits(admitted, entry))
            {
                return (entry.Kind & admitted) == 0 ? entry.Value.Expected(SyntaxForm.Name) : reader.Expect(SyntaxForm.Name, new(TokenKind.Identifier, entry.Span));
            }
        }

        return null;
    }

    // Whether an entry's value is one Name, which a declaration can declare: no `static`, mark or longer expression.
    private static bool WritesName(in OriginEntry entry)
        => entry is { Kind: not (OriginEntryKind.Own or OriginEntryKind.Unused), Value: IdentifierNameKoto { IdentifierName: not "static" } };

    // SPEC 3.3.2, 15.3.1: a layer's braces hold one entry without a slot name, on a Semantics that carries an Origin; `raw` also takes the
    // owning mark. What a malformed list (`failed`) holds is not known; the Semantics is judged beside it. Returns the Error that the layer
    // rests on.
    private static DiagnosticKey? CheckLayerOrigin(ref TokenReader reader, OriginEntries origins, SemanticsKind semantics, DiagnosticKey? failed)
    {
        failed ??= RejectEntry(ref reader, origins, semantics == SemanticsKind.Raw ? InType | OriginEntryKind.Own : InType);
        if (!CarriesOrigin(semantics))
        {
            reader.Diagnostic.Add(origins.Span, DiagnosticCode.BorrowOriginSemantics_Kd);
        }
        else if (failed is not null)
        {
            return failed;
        }
        else if (origins.Items[0] is { Slot: not null } named)
        {
            return reader.Unexpected(SyntaxForm.OriginSlotName, named.Span);
        }
        else if (origins.Items is [_, var second, ..])
        {
            reader.Diagnostic.Add(second.Span, DiagnosticCode.DuplicateBorrowOrigin_Kd);
        }
        else
        {
            return null;
        }

        return failed ?? reader.Diagnostic.LastError;
    }

    private static Koto ParseOriginExpression(ref TokenReader reader)
    {
        var left = ParseOriginAtom(ref reader);
        while (reader.CurrentTokenKind == TokenKind.And)
        {
            var op = reader.Read();
            var right = ParseOriginAtom(ref reader);
            left = new BinaryKoto(ref reader, SourceSpan.FromBounds(left.Span.Start, Math.Max(op.Span.End, right.Span.End)), KotoKind.And, left, right);
        }

        return left;
    }

    private static Koto ParseOriginAtom(ref TokenReader reader)
    {
        if (reader.CurrentTokenKind == TokenKind.OpenParenthesis)
        {
            // A grouped Origin expression is a delimiter region of its own, as a grouped expression is (SPEC F.4.4).
            var region = reader.EnterRegion();
            var open = reader.Read().Span;
            var inner = ParseOriginExpression(ref reader);
            var cause = reader.ExpectCloser(TokenKind.CloseParenthesis, out var close);
            reader.RestoreRegion(region);
            var grouped = new ParenthesizedKoto(ref reader, SourceSpan.FromBounds(open.Start, Math.Max(inner.Span.End, close.End)), inner);
            RecoverItem(ref reader, grouped, cause);
            return grouped;
        }

        if (!reader.CurrentTokenKind.IsIdentifierOrContextualKeyword())
        {
            reader.Expect(SyntaxForm.Name);
            return reader.NewErrorKoto();
        }

        var token = reader.Read();
        if (!IdentifierNameKoto.TryCreate(ref reader, token, out var name))
        {
            return new ErrorKoto(ref reader, token.Span) { Cause = reader.Diagnostic.LastError };
        }

        Koto left = name;
        if (reader.TryConsume(TokenKind.Dot))
        {
            if (!reader.CurrentTokenKind.IsIdentifierOrContextualKeyword())
            {
                RecoverItem(ref reader, left, reader.Expect(SyntaxForm.Name));
                return left;
            }

            var member = reader.Read();
            if (!IdentifierNameKoto.TryCreate(ref reader, member, out var right))
            {
                return new ErrorKoto(ref reader, member.Span) { Cause = reader.Diagnostic.LastError };
            }

            left = new MemberAccessKoto(ref reader, SourceSpan.FromBounds(left.Span.Start, right.Span.End), left, right);
        }

        return left;
    }
}
