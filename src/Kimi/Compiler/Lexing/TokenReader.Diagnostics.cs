// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Lexing;

/// <summary>
/// The one way the parser reports syntax problems (docs/dev/DIAGNOSTICS.md §4.4). A site names the <see cref="SyntaxForm"/> it
/// expected or found misplaced; these members decide the code and the location, blame a token at most once, rest on a lexical
/// Error the tokenizer already reported, and return the key that the recovery nodes name as their cause.
/// </summary>
public ref partial struct TokenReader
{
    /// <summary>Gets the form of a token the grammar requires at a position; the parser never expects another kind by itself.</summary>
    /// <param name="kind">The token kind.</param>
    /// <returns>The form.</returns>
    public static SyntaxForm FormOf(TokenKind kind)
        => kind switch
        {
            TokenKind.OpenParenthesis => SyntaxForm.OpenParenthesis,
            TokenKind.CloseParenthesis => SyntaxForm.CloseParenthesis,
            TokenKind.CloseBracket => SyntaxForm.CloseBracket,
            TokenKind.CloseBrace => SyntaxForm.CloseBrace,
            TokenKind.GreaterThan => SyntaxForm.CloseAngleBracket,
            TokenKind.Colon => SyntaxForm.Colon,
            TokenKind.Comma => SyntaxForm.Comma,
            TokenKind.Else => SyntaxForm.ElseKeyword,
            TokenKind.In => SyntaxForm.InKeyword,
            TokenKind.Base => SyntaxForm.BaseKeyword,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The grammar expects this token only through a form of its own."),
        };

    /// <summary>Consumes the current token when it has the expected kind; otherwise reports the token's own form as expected and leaves the reader unchanged.</summary>
    /// <param name="kind">The expected token kind, one that <see cref="FormOf"/> names.</param>
    /// <returns><see langword="true"/> when the token was consumed.</returns>
    public bool Expect(TokenKind kind)
        => this.Expect(kind, FormOf(kind));

    /// <summary>Consumes the current token when it has the expected kind; otherwise reports the form as expected and leaves the reader unchanged.</summary>
    /// <param name="kind">The expected token kind.</param>
    /// <param name="form">The form the token stands for.</param>
    /// <returns><see langword="true"/> when the token was consumed.</returns>
    public bool Expect(TokenKind kind, SyntaxForm form)
    {
        if (this.currentToken.Kind == kind && this.CanRead)
        {
            this.AdvanceOne();
            return true;
        }

        this.Expect(form);
        return false;
    }

    /// <summary>
    /// After a complete statement or header, reports the first token that remains on the line and skips the rest of the line with the
    /// indented body behind it: what that line was is not known, so the body is no item of the enclosing one, unless the caller parses
    /// it next. A body at the current token, whose line did end, is reported as misplaced and skipped.
    /// </summary>
    /// <param name="bodyMayFollow">Whether an indented body may follow the header; the reader then stops at its start.</param>
    /// <returns>The key of the Error of the token that remained, or <see langword="null"/>.</returns>
    internal DiagnosticKey? ExpectLineEnd(bool bodyMayFollow = false)
    {
        if (this.currentToken.Kind == TokenKind.Sharp)
        {
            this.ReportMisplacedAttributes(); // An attribute continuing the line is misplaced (SPEC 6.7); the line may end after it.
        }

        if (!this.CanRead || this.currentToken.Kind is TokenKind.Separator or TokenKind.EndBlock)
        {
            return null;
        }

        if (this.currentToken.Kind == TokenKind.StartBlock)
        {
            if (!bodyMayFollow)
            {
                // The block is skipped whole, so its lines are no items of the enclosing body and its end does not end that body.
                this.Unexpected(SyntaxForm.IndentedBody);
                this.SkipCurrentBlock();
            }

            return null;
        }

        var cause = this.Expect(SyntaxForm.LineEnd);
        if (bodyMayFollow)
        {
            this.SkipUntil(TokenKind.StartBlock, TokenKind.Separator, TokenKind.EndBlock);
        }
        else
        {
            this.SkipLine();
        }

        return cause;
    }

    /// <summary>Ends the line of an item of a list, as <see cref="ExpectLineEnd"/> does: what is skipped there is no part of the item, which the record of written
    /// declarations is told.</summary>
    /// <returns>The key of the Error of the token that remained, or <see langword="null"/>.</returns>
    internal DiagnosticKey? ExpectItemEnd()
    {
        var (end, rest) = (this.PreviousSyntaxEnd, this.currentToken.Span);
        var cause = this.ExpectLineEnd();
        this.Written?.Leave(end, rest, this.PreviousSyntaxEnd);
        return cause;
    }

    /// <summary>Skips the rest of a line whose form is not known and the indented body behind it, to the line boundary after them.</summary>
    internal void SkipLine()
    {
        do
        {
            if (this.currentToken.Kind != TokenKind.StartBlock)
            {
                this.SkipUntil(TokenKind.Separator, TokenKind.EndBlock);
            }

            if (!this.TrySkipSeparatorsTo(TokenKind.StartBlock))
            {
                return;
            }

            this.SkipCurrentBlock();
        }
        while (this.CanRead && this.currentToken.Kind is not (TokenKind.Separator or TokenKind.EndBlock)); // A body inside a grouping: its closer is the line's.
    }

    /// <summary>Gets whether an indented body follows the line of a token left on a header's line; the reader is unchanged.</summary>
    /// <returns><see langword="true"/> when the rest of the line can be skipped to the start of an indented body.</returns>
    internal readonly bool IndentedBodyFollows()
    {
        var index = this.HeaderLineEnd();
        while ((uint)index < (uint)this.tokens.Length && this.tokens[index].Kind == TokenKind.Separator)
        {
            index++;
        }

        return (uint)index < (uint)this.tokens.Length && this.tokens[index].Kind == TokenKind.StartBlock;
    }

    /// <summary>
    /// Skips, without reporting, the rest of a header's line after its token was blamed, so an indented body that follows is still
    /// the header's and an aligned else on the next line still continues it. Inside a grouping, the rest of its item is skipped, so
    /// that none of it is read as a suffix of the construct.
    /// </summary>
    /// <returns><see langword="true"/> when the reader stands at the start of an indented body.</returns>
    internal bool SkipHeaderLine()
    {
        var end = this.HeaderLineEnd();
        if (end < 0)
        {
            if (this.currentToken.Kind != TokenKind.Else)
            {
                this.SkipListItem();
            }

            return false;
        }

        this.MoveTo(end);
        return this.TrySkipSeparatorsTo(TokenKind.StartBlock);
    }

    /// <summary>
    /// Reports that a form is expected at the current position. When the line ended before it, the form is missing at an insertion
    /// point after the last written token; otherwise the current token is where the form was expected. The reader is unchanged.
    /// </summary>
    /// <param name="form">The expected form.</param>
    /// <returns>The key of the Error that explains the recovery.</returns>
    internal DiagnosticKey Expect(SyntaxForm form)
        => this.Expect(form, this.currentToken);

    /// <summary>
    /// Reports that a form is expected where a token was found. A line boundary or the end of the source means the form is missing
    /// at an insertion point after the last written token. The reader is unchanged.
    /// </summary>
    /// <param name="form">The expected form.</param>
    /// <param name="found">The token found; the current token, or one the caller has already read.</param>
    /// <returns>The key of the Error that explains the recovery.</returns>
    internal DiagnosticKey Expect(SyntaxForm form, Token found)
    {
        if (found.Kind is TokenKind.Separator or TokenKind.StartBlock or TokenKind.EndBlock || found.Length == 0)
        {
            return this.Missing(form, this.PreviousSyntaxEnd);
        }

        if (ErrorOnlyToken(found.Kind) is { } errorOnly)
        {
            // Recognized but no operator anywhere (SPEC F.2.1, 2.4, 13.8): the token, not the form expected at it, is the problem. Where one
            // operator token replaces it, the repair candidate does so (SPEC 23.1.3).
            return this.Unexpected(errorOnly.Form, found.Span, errorOnly.Replacement is { } replacement ? this.ReplaceToken(found.Span, replacement.ToText()) : null);
        }

        if (IsCloser(form))
        {
            // The tokenizer reported the closer missing at the end of this line, with the grouping it closes: one problem, so the
            // expectation at the token recalls it, and what the parser expects next at that line end rests on it too.
            var lineEnd = this.LineEndInsertionPoint;
            if (this.Diagnostic.RecallError(new SourceSpan(lineEnd, 0), DiagnosticRequirement.SyntaxOf(form)))
            {
                var recalled = this.Diagnostic.LastError!.Value;
                this.lastMissing = (lineEnd, recalled);
                return recalled;
            }
        }

        // A token is blamed once: the lexical Error that rejected it, or an earlier expectation at it, explains this recovery too.
        return this.Diagnostic.RecallError(found.Span) ? this.Diagnostic.LastError!.Value
            : this.Diagnostic.ReportSyntax(found.Span, DiagnosticCode.ExpectedSyntax_Kd, form, this.GetSpan(found).ToString(), this.CodeContext.SourceDocument);
    }

    /// <summary>Reports that a form is missing at an insertion point the caller determined, such as right after a keyword. The reader is unchanged.</summary>
    /// <param name="form">The missing form.</param>
    /// <param name="at">The insertion point.</param>
    /// <returns>The key of the Error that explains the recovery.</returns>
    internal DiagnosticKey Missing(SyntaxForm form, int at)
    {
        // The first form missing at an insertion point is the problem; a later form the parser expects there is its consequence,
        // except a closer: the closers of nested groupings are distinct problems, each merging by its own key.
        if (this.lastMissing is { } last && last.At == at && !IsCloser(form))
        {
            return last.Key;
        }

        // A missing closer offers itself at the insertion point as a repair candidate (SPEC 23.1.3).
        var key = this.Diagnostic.ReportSyntax(new SourceSpan(at, 0), DiagnosticCode.MissingSyntax_Kd, form, null, this.CodeContext.SourceDocument, repairs: IsCloser(form) ? this.InsertToken(at, CloserText(form)) : null);
        this.lastMissing = (at, key);
        return key;
    }

    /// <summary>Reports that a form of syntax is not permitted where it stands. The reader is unchanged.</summary>
    /// <param name="form">The misplaced form.</param>
    /// <param name="span">The misplaced syntax; the current token by default.</param>
    /// <param name="repairs">The repair candidates the report offers (SPEC 23.1.3).</param>
    /// <param name="related">The related locations, such as the place that the form belongs to.</param>
    /// <returns>The key of the Error that explains the recovery.</returns>
    internal DiagnosticKey Unexpected(SyntaxForm form, SourceSpan? span = null, DiagnosticRepairFact[]? repairs = null, DiagnosticRelatedFact[]? related = null)
    {
        var at = span ?? this.currentToken.Span;
        return this.Diagnostic.RecallError(at) ? this.Diagnostic.LastError!.Value
            : this.Diagnostic.ReportSyntax(at, DiagnosticCode.MisplacedSyntax_Kd, form, null, this.CodeContext.SourceDocument, related, repairs);
    }

    /// <summary>Forms the repair candidate that replaces one token with another (SPEC 23.1.3). The replacement is a complete token: a
    /// space separates it from an adjacent non-space character on either side, so <c>a&amp;&amp;b</c> becomes <c>a and b</c>.</summary>
    /// <param name="span">The replaced token.</param>
    /// <param name="replacement">The replacing token.</param>
    /// <returns>The candidate, or <see langword="null"/> when the reader has no document to edit.</returns>
    internal readonly DiagnosticRepairFact[]? ReplaceToken(SourceSpan span, string replacement)
    {
        if (this.CodeContext.SourceDocument is not { } document)
        {
            return null;
        }

        var text = document.SourceText;
        var before = span.Start > 0 && !char.IsWhiteSpace(text[span.Start - 1]);
        var after = span.End < text.Length && !char.IsWhiteSpace(text[span.End]);
        var edit = before || after ? string.Concat(before ? " " : string.Empty, replacement, after ? " " : string.Empty) : replacement;
        return [new(RepairKind.ReplaceToken, [text.Substring(span.Start, span.Length), replacement], [this.Diagnostic.Edit(span, edit, document)], RepairConditionSet.None)];
    }

    /// <summary>Forms the repair candidates that each write one part of a form in parentheses (SPEC 23.1.3).</summary>
    /// <param name="whole">The form, whose text before and after the candidate names it.</param>
    /// <param name="parts">The parts, one candidate each.</param>
    /// <returns>The candidates, or <see langword="null"/> when the reader has no document to edit.</returns>
    internal readonly DiagnosticRepairFact[]? Group(SourceSpan whole, params ReadOnlySpan<SourceSpan> parts)
    {
        if (this.CodeContext.SourceDocument is not { } document)
        {
            return null;
        }

        var text = document.SourceText;
        var candidates = new DiagnosticRepairFact[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            var grouped = $"{text[whole.Start..part.Start]}({text[part.Start..part.End]}){text[part.End..whole.End]}";
            candidates[i] = new(RepairKind.ReplaceToken, [text[whole.Start..whole.End], grouped], [this.Diagnostic.Edit(new(part.Start, 0), "(", document), this.Diagnostic.Edit(new(part.End, 0), ")", document)], RepairConditionSet.None);
        }

        return candidates;
    }

    private static bool IsCloser(SyntaxForm form)
        => form is SyntaxForm.CloseParenthesis or SyntaxForm.CloseBracket or SyntaxForm.CloseBrace or SyntaxForm.CloseAngleBracket;

    private static string CloserText(SyntaxForm form) => form switch
    {
        SyntaxForm.CloseParenthesis => ")",
        SyntaxForm.CloseBracket => "]",
        SyntaxForm.CloseBrace => "}",
        _ => ">",
    };

    // SPEC F.2.1: the tokens recognized only so that every use is reported as an error, each with its form and the operator token that
    // replaces it, if one does (`x += 1` is a statement, so `++` and `--` have none).
    private static (SyntaxForm Form, TokenKind? Replacement)? ErrorOnlyToken(TokenKind kind)
        => kind switch
        {
            TokenKind.AmpersandAmpersand => (SyntaxForm.AmpersandAmpersand, TokenKind.And),
            TokenKind.BarBar => (SyntaxForm.BarBar, TokenKind.Or),
            TokenKind.PlusPlus => (SyntaxForm.PlusPlus, null),
            TokenKind.MinusMinus => (SyntaxForm.MinusMinus, null),
            _ => null,
        };

    // The line boundary after a token left on a header's line, or -1 at a line boundary or inside a grouping that encloses the
    // header: a grouping ends on its line with its closer, so nothing past that closer belongs to the header. In an if's body that if's else
    // ends it too (EndsBranch), so that it is not read as an omitted one (SPEC 14.7).
    private readonly int HeaderLineEnd()
    {
        var (depth, open) = (0, 0);
        var index = this.Position;
        for (; (uint)index < (uint)this.tokens.Length; index++)
        {
            var kind = this.tokens[index].Kind;
            if (kind is TokenKind.Separator or TokenKind.StartBlock or TokenKind.EndBlock || (depth == 0 && this.EndsBranch(kind, ref open)))
            {
                break;
            }

            if (kind is TokenKind.OpenParenthesis or TokenKind.OpenBracket or TokenKind.OpenBrace)
            {
                depth++;
            }
            else if (kind is (TokenKind.CloseParenthesis or TokenKind.CloseBracket or TokenKind.CloseBrace) && depth-- == 0)
            {
                return -1;
            }
        }

        return index == this.Position ? -1 : index;
    }

    // SPEC 23.1.3: the missing token inserted at its insertion point.
    private readonly DiagnosticRepairFact[]? InsertToken(int at, string token)
        => this.CodeContext.SourceDocument is { } document ? [new(RepairKind.InsertToken, [token], [this.Diagnostic.Edit(new(at, 0), token, document)], RepairConditionSet.None)] : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void NoteMissingCloser(int index)
    {
        var token = this.tokens[index];
        if (token.Kind is not (TokenKind.CloseParenthesis or TokenKind.CloseBracket or TokenKind.CloseBrace))
        {
            return;
        }

        // The tokenizer reported the closer right after the last written token before it (Tokenizer.InsertionPoint).
        var at = token.Span.Start;
        for (var i = index - 1; i >= 0; i--)
        {
            if (!this.tokens[i].IsMissing && this.tokens[i].Kind is not (TokenKind.Separator or TokenKind.StartBlock or TokenKind.EndBlock))
            {
                at = this.tokens[i].Span.End;
                break;
            }
        }

        if ((this.lastMissing is { } last && last.At == at) || !this.Diagnostic.RecallError(new SourceSpan(at, 0), DiagnosticRequirement.SyntaxOf(FormOf(token.Kind))))
        {
            return;
        }

        this.lastMissing = (at, this.Diagnostic.LastError!.Value);
    }
}
