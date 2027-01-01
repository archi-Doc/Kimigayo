// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // A record and the list that it stands in are one unit.

// Where the declarations of one text are written: what the tree cannot say, since a merged container is one node for its fragments and a
// declaration whose header cannot be read has none. The parser keeps it, asked for alone.
// Input: the calls while one document is read: the lexer's for each literal or comment that is not closed (Unclosed), then the parser's,
// which are the hook of every written declaration (TokenReader.Declare), each #if (Control), the end of each item (Parser.ParseItems)
// with what was left on its line (Leave), and each item that could not be read (Omit). Output: the declarations by Start, and the #if
// directives by theirs (Directives): an entry for each #if, so two above one item end together; its entry ends with what was skipped for
// the item (Omit, Leave). A #case has none: without its line another arm would be selected, and a #switch whose arm is emptied is an Error.
// Invariants: two ranges are apart or one holds the other; a parse that nobody asks (Compilation.Declarations is null) pays nothing.
// Prohibitions: no node, no kind, no exclusion and no enclosing declaration in a record; a reader asks the tree, or the ranges.

/// <summary>Where one written declaration and its parts stand. <see cref="Start"/>, <see cref="Header"/> and <see cref="End"/> are the
/// layout's and always exact; the other parts are a recovery's where it is <see cref="Guessed"/>.</summary>
/// <param name="header">The start of its header's line: the first modifier, or else the introducer.</param>
/// <param name="name">Its Name.</param>
internal sealed class WrittenDeclaration(int header, SourceSpan name)
{
    /// <summary>Gets or sets the start of the first token of its item, an Attribute's or a directive's, or of its documentation comment (SPEC 2.3).</summary>
    public int Start { get; set; }

    /// <summary>Gets the start of its header's line behind Attributes and directives: the first modifier, or else the introducer.</summary>
    public int Header => header;

    /// <summary>Gets its Name as written, a path whole; empty for an item that could not be read as a declaration.</summary>
    public SourceSpan Name => name;

    /// <summary>Gets the entries of its generic list, or null where it writes none.</summary>
    public SourceSpan[]? Generics { get; init; }

    /// <summary>Gets each parameter's Type, or its Name where it writes none, or null where it takes no list.</summary>
    public SourceSpan[]? Parameters { get; init; }

    /// <summary>Gets or sets the end of its last token before the body, or <see cref="End"/> without one.</summary>
    public int SignatureEnd { get; set; }

    /// <summary>Gets or sets its body, the expression behind <c>=&gt;</c> or the items of the block, the first one's documentation comment included;
    /// empty without one.</summary>
    public SourceSpan Body { get; set; }

    /// <summary>Gets or sets the end of its last token.</summary>
    public int End { get; set; }

    /// <summary>Gets or sets a value indicating whether a syntax Error begins in its signature, no body follows its <c>=&gt;</c>, or a literal that
    /// is not closed ends it, so that its Name, lists, signature and body are a recovery's.</summary>
    public bool Guessed { get; set; }
}

/// <summary>Where one written <c>#if</c> stands, and what it controls: the item or the block below its line (SPEC 19.1).</summary>
/// <param name="Start">The start of its <c>#</c>.</param>
/// <param name="ConditionEnd">The end of its Condition.</param>
/// <param name="End">The end of the last token that it controls.</param>
internal readonly record struct WrittenDirective(int Start, int ConditionEnd, int End);

/// <summary>The written declarations of one text, in the order of their starts.</summary>
internal sealed class WrittenDeclarations
{
    private readonly List<WrittenDeclaration> items = [];
    private readonly Stack<WrittenDeclaration> open = []; // Each within the one before it.
    private readonly List<WrittenDirective> directives = [];
    private readonly Stack<WrittenDirective> controlling = []; // Each within the one before it or above the same item, without its End.
    private readonly Dictionary<int, SourceSpan> unclosed = []; // What each literal or comment that is not closed took, by the end of its one token.
    private (int Before, SourceSpan First, int End) rest; // What was skipped behind the item that ends: where that ended, the first token, the end.

    /// <summary>Gets the declarations, each before those it holds.</summary>
    public IReadOnlyList<WrittenDeclaration> Items => this.items;

    /// <summary>Gets the <c>#if</c> directives, each before those within what it controls.</summary>
    public IReadOnlyList<WrittenDirective> Directives => this.directives;

    /// <summary>Gets a value indicating whether the text has no syntax Error, so that no declaration and no directive of it is missing here; an unknown
    /// Name of a Condition is none.</summary>
    public bool Complete { get; private set; }

    /// <summary>Lists the declarations of one text, read alone and for no target.</summary>
    /// <param name="kimigayo">The compiler service.</param>
    /// <param name="document">The text.</param>
    /// <returns>The declarations.</returns>
    public static WrittenDeclarations Of(Kimigayo kimigayo, SourceDocument document)
        => Of(new Compilation(kimigayo, new Project(kimigayo)).Kotonoha, document);

    /// <summary>Lists the declarations of a text while it is added to a module.</summary>
    /// <param name="module">The module of a compilation without another text.</param>
    /// <param name="document">The text.</param>
    /// <returns>The declarations, the same whatever the target of the compilation.</returns>
    internal static WrittenDeclarations Of(Kotonoha module, SourceDocument document)
    {
        var written = new WrittenDeclarations();
        var compilation = module.Compilation;
        compilation.CollectDocumentation = true;
        compilation.Declarations = written;
        module.AddSource(document);
        compilation.Declarations = null;
        written.Finish(compilation.Diagnostics);
        return written;
    }

    /// <summary>Opens the record of the declaration whose signature the reader has read; the end of its item closes it.</summary>
    /// <param name="reader">The reader, where the body follows or none does.</param>
    /// <param name="declaration">The declaration, a function's for its parameters.</param>
    /// <param name="name">Its Name.</param>
    /// <param name="generics">Its generic list.</param>
    /// <param name="comment">Its documentation comment.</param>
    internal void Open(in TokenReader reader, Koto declaration, SourceSpan name, List<TypeKoto>? generics, DocumentationComment? comment)
    {
        var header = reader.TokenSpanAt(reader.HeaderPosition).Start;
        var ahead = reader;
        this.open.Push(new(header, name)
        {
            Start = comment?.Span.Start ?? header,
            Generics = generics?.Select(static x => x.Span).ToArray(),
            Parameters = declaration is FunctionKoto { IsDestructor: false } function ? function.Parameters.Select(static x => x.Type.Span).ToArray() : null,
            SignatureEnd = this.EndOf(reader.PreviousSyntaxEnd),
            Body = ahead.TryConsume(TokenKind.EqualsGreaterThan) || ahead.TrySkipSeparatorsTo(TokenKind.StartBlock) ? new(this.StartOf(ahead.CurrentTokenRange), 0) : default,
        });
    }

    /// <summary>Opens the entry of an <c>#if</c>; the end of the item in front of which it stands closes it.</summary>
    /// <param name="start">The start of its <c>#</c>.</param>
    /// <param name="conditionEnd">The end of its Condition.</param>
    internal void Control(int start, int conditionEnd) => this.controlling.Push(new(start, this.EndOf(conditionEnd), 0));

    /// <summary>Ends an item: closes the entries of the directives before it, and the record of the declaration it is, if it is one.</summary>
    /// <param name="start">The start of the item's first token.</param>
    /// <param name="end">The end of its last token.</param>
    internal void EndItem(int start, int end)
    {
        var (before, first, last) = this.rest;
        this.rest = default;
        while (this.controlling.TryPeek(out var directive) && directive.Start >= start)
        {
            this.directives.Add(this.controlling.Pop() with { End = this.EndOf(end) });
        }

        if (!this.open.TryPeek(out var item) || item.Header < start)
        {
            return; // It declared nothing; an enclosing declaration's record stays open.
        }

        this.open.Pop();
        end = last != 0 ? before : end;
        item.Start = Math.Min(item.Start, start);
        item.End = this.EndOf(end);
        if (item.Body.Start < item.End && item.Body != default)
        {
            item.Body = SourceSpan.FromBounds(item.Body.Start, item.End);
            item.Guessed = this.unclosed.GetValueOrDefault(end).Length != 0;
        }
        else
        {
            item.Guessed = item.Body != default;
            (item.SignatureEnd, item.Body) = (item.End, default);
        }

        this.items.Add(item);
        if (last != 0)
        {
            this.Unread(first, last);
        }

        if (this.open.TryPeek(out var outer))
        {
            Debug.Assert(outer.Header < start, "An item is at most one declaration.");
            if (item.Start < outer.Body.Start)
            {
                outer.Body = new(item.Start, 0); // A comment is no token, so the hook did not see the first member's.
            }
        }
    }

    /// <summary>Records an item that could not be read as a declaration, once it is skipped: from its header's line to its end, without a Name.</summary>
    /// <param name="reader">The reader behind the item.</param>
    internal void Omit(in TokenReader reader) => this.Unread(reader.TokenSpanAt(reader.HeaderPosition), reader.PreviousSyntaxEnd);

    /// <summary>Takes what is left on the line of an item that is about to end, once it is skipped: behind a declaration it is an item that could not be read.</summary>
    /// <param name="before">The end of the item's last token.</param>
    /// <param name="first">The first token that is left.</param>
    /// <param name="end">The end of the last one; that of the item where none is.</param>
    internal void Leave(int before, SourceSpan first, int end) => this.rest = before < end ? (before, first, end) : default;

    /// <summary>Takes what a literal or a comment that is not closed took of the text; the parser sees of it one token at the opening that failed.</summary>
    /// <param name="opening">The token.</param>
    /// <param name="taken">The text, from the literal's start; of a comment, which is no part of an item, the empty place behind the token before it, or what
    /// that one took.</param>
    internal void Unclosed(SourceSpan opening, SourceSpan taken) => this.unclosed[opening.End] = this.unclosed.GetValueOrDefault(taken.End, taken);

    private void Unread(SourceSpan first, int last)
    {
        var end = this.EndOf(last);
        if (first.Start < end)
        {
            // Else a closer that the lexer inserted, or a comment that is not closed, is the whole item, and nothing of it is read.
            var header = this.StartOf(first);
            this.items.Add(new(header, default) { Start = header, SignatureEnd = end, End = end });
        }
    }

    private int StartOf(SourceSpan token) => this.unclosed.GetValueOrDefault(token.End, token).Start;

    private int EndOf(int end) => this.unclosed.TryGetValue(end, out var taken) ? taken.End : end;

    // Which Conditions a target or a project gives is no fact of the text: without them each Name of a Condition is unknown.
    private void Finish(DiagnosticOwner diagnostics)
    {
        var errors = diagnostics.Finalize(DiagnosticPartition.Syntax, DiagnosticPartition.Syntax).Diagnostics
            .Where(static x => x.Severity == DiagnosticSeverity.Error && x.Code != nameof(DiagnosticCode.UnknownCompileTimeName_Kd))
            .Select(x => this.EndOf(x.Span?.Start ?? 0)).Order().ToArray();
        this.Complete = errors.Length == 0;
        Debug.Assert(this.open.Count == 0 && this.controlling.Count == 0, "Every item was ended.");
        foreach (var item in this.items)
        {
            var first = Array.BinarySearch(errors, item.Header);
            first = first < 0 ? ~first : first;
            item.Guessed |= first < errors.Length && errors[first] <= item.SignatureEnd;
        }

        this.items.Sort(static (x, y) => x.Start != y.Start ? x.Start.CompareTo(y.Start) : y.End.CompareTo(x.End));
        this.directives.Sort(static (x, y) => x.Start.CompareTo(y.Start));
    }
}
