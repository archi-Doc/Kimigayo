// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Checking;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // A record, the list that it stands in and what a module's Conditions exclude of the text are one unit.

// Where the declarations of one text are written: what the tree cannot say, since a merged container is one node for its fragments and a
// declaration whose header cannot be read has none. The parser keeps it, asked for alone.
// Input: the calls while one document is read: the lexer's for each literal or comment that is not closed (Unclosed), then the parser's,
// which are the hook of every written declaration (TokenReader.Declare), each access word that no production takes (Bar), each accessor's
// header (Head), each #if (Control), each directive that an Error keeps from selecting (Fail), the end of each item (Parser.ParseItems)
// with what was left on its line (Leave), and each item that could not be read (Omit). Output: the declarations by Start, and the #if
// directives by theirs (Directives): an entry for each #if, so two above one item end together; its entry ends with what was skipped for
// the item (Omit, Leave). A #case has none: without its line another arm would be selected, and a #switch whose arm is emptied is an Error.
// What is excluded is no fact of the text: a second parse, under the values of a module's Conditions, says it (Excluded, ExcludedCode).
// Invariants: two ranges are apart or one holds the other; a parse that nobody asks (Compilation.Declarations is null) pays nothing.
// Prohibitions: no node, no kind but its introducer, no exclusion and no enclosing declaration in a record; a reader asks the tree, or the ranges. Until its
// item ends, and no longer, the list holds a declaration's node beside its record: the node alone knows its clauses (Clauses).

/// <summary>Where one written declaration and its parts stand. <see cref="Start"/>, <see cref="Header"/> and <see cref="End"/> are the
/// layout's and always exact; the other parts are a recovery's where it is <see cref="Guessed"/>.</summary>
/// <param name="header">The start of its header's line: the first modifier, or else the introducer.</param>
/// <param name="introducer">The word that introduces it.</param>
/// <param name="name">Its Name.</param>
/// <param name="access">Its access word.</param>
internal sealed class WrittenDeclaration(int header, TokenKind introducer, SourceSpan name, ModifierKind? access)
{
    /// <summary>Gets or sets the start of the first token of its item, an Attribute's or a directive's, or of its documentation comment (SPEC 2.3).</summary>
    public int Start { get; set; }

    /// <summary>Gets the documentation comment that stands directly above it, in excluded syntax too, which has no documentation (SPEC 2.3); empty without one.</summary>
    public SourceSpan Comment { get; init; }

    /// <summary>Gets its Attributes, in the order of the text, but for those by which the library tells the implementation which declaration it is, how it is defined and
    /// what an Abort in it names: they are no part of its contract (SPEC 22.1).</summary>
    public SourceSpan[] Attributes { get; init; } = [];

    /// <summary>Gets the start of its header's line behind Attributes and directives: the first modifier, or else the introducer.</summary>
    public int Header => header;

    /// <summary>Gets the word that introduces it, as the parser read it: <c>rootgroup</c> and <c>group</c> are two, as <c>let</c> and <c>var</c>;
    /// <see cref="TokenKind.Invalid"/> for a Case, which has none, and for an item that could not be read.</summary>
    public TokenKind Introducer => introducer;

    /// <summary>Gets the access word that it writes, <see cref="ModifierKind.NoModifier"/> where it writes none and so has the default (SPEC 9.4.1),
    /// of which a <c>rootgroup</c> has none (SPEC 6.1.1); null where its production takes none, such as a Case, a requirement, an override or a local function.</summary>
    public ModifierKind? Access => access;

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

    /// <summary>Gets or sets what its body holds of its contract, in the order of the text: its Constraints, Origin clauses, effect bounds and conditional
    /// conformances, and the header of each accessor. An associated Type is a declaration of its own.</summary>
    public WrittenClause[] Clauses { get; set; } = [];

    /// <summary>Gets or sets the end of its last token.</summary>
    public int End { get; set; }

    /// <summary>Gets or sets a value indicating whether a syntax Error begins in its signature, no body follows its <c>=&gt;</c>, or a literal that
    /// is not closed ends it, so that its Name, lists, signature and body are a recovery's.</summary>
    public bool Guessed { get; set; }
}

/// <summary>Where one clause of a declaration stands: a line of its body that says what its use may rely on, whether or not a directive excludes it.</summary>
/// <param name="Start">Its start.</param>
/// <param name="End">Its end, behind its effect bounds; of a conditional conformance, that of its conditions.</param>
/// <param name="BlockEnd">The end of the block of a conditional conformance, whose members it has as its premise (SPEC 8.8.1); else <paramref name="End"/>.</param>
internal readonly record struct WrittenClause(int Start, int End, int BlockEnd);

/// <summary>A part of a text that a directive excludes (SPEC 19.4).</summary>
/// <param name="Range">The part.</param>
/// <param name="Directive">The innermost directive that excludes it: the Condition of an <c>#if</c>, or a <c>#case</c> with what stands on its line.</param>
/// <param name="InError">Whether an Error keeps the directive from selecting; else its Condition is False, or an earlier arm was selected.</param>
internal readonly record struct ExcludedPart(SourceSpan Range, SourceSpan Directive, bool InError);

/// <summary>What the Conditions of a module exclude of one text.</summary>
/// <param name="conditions">The values of the Conditions.</param>
/// <param name="ranges">The excluded ranges, as the parser recorded them.</param>
/// <param name="failed">The directives that an Error keeps from selecting, by their starts.</param>
internal sealed class ExcludedCode(IReadOnlyDictionary<string, BasicValue> conditions, IReadOnlyList<DiagnosticOwner.ExcludedRange> ranges, HashSet<int> failed)
{
    /// <summary>A text of which no values exclude a part.</summary>
    public static readonly ExcludedCode None = new(new Dictionary<string, BasicValue>(), [], []);

    /// <summary>Gets the values under which the text was read.</summary>
    public IReadOnlyDictionary<string, BasicValue> Conditions => conditions;

    /// <summary>Gets the parts, one for each directive that excludes something and for each item that it excludes; one may lie within another.</summary>
    public IEnumerable<ExcludedPart> Parts => ranges.Select(this.PartOf);

    /// <summary>Gets the smallest part that holds a place.</summary>
    /// <param name="start">The place, of a declaration the start of its header: before that may stand the directive itself, and a literal that is not closed ends
    /// further on in a record than in a part.</param>
    /// <returns>The part, or null where the place is selected.</returns>
    public ExcludedPart? At(int start) => DiagnosticOwner.Innermost(ranges, new(start, 0)) is { } range ? this.PartOf(range) : null;

    private ExcludedPart PartOf(DiagnosticOwner.ExcludedRange range) => new(range.Range, range.Directive, failed.Contains(range.Directive.Start));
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
    private readonly Stack<(WrittenDeclaration Record, Koto Node)> open = []; // Each within the one before it.
    private readonly List<WrittenDirective> directives = [];
    private readonly Stack<WrittenDirective> controlling = []; // Each within the one before it or above the same item, without its End.
    private readonly Dictionary<int, SourceSpan> unclosed = []; // What each literal or comment that is not closed took, by the end of its one token.
    private readonly HashSet<int> barred = []; // The headers of the items whose production takes no access word.
    private readonly HashSet<int> failed = []; // The directives that an Error keeps from selecting, by their starts.
    private (int Before, SourceSpan First, int End) rest; // What was skipped behind the item that ends: where that ended, the first token, the end.

    /// <summary>Gets the declarations, each before those it holds.</summary>
    public IReadOnlyList<WrittenDeclaration> Items => this.items;

    /// <summary>Gets the <c>#if</c> directives, each before those within what it controls.</summary>
    public IReadOnlyList<WrittenDirective> Directives => this.directives;

    /// <summary>Gets a value indicating whether the text has no syntax Error, so that no declaration and no directive of it is missing here; an unknown
    /// Name of a Condition is none.</summary>
    public bool Complete { get; private set; }

    /// <summary>Gets a value indicating whether the parse excluded a part of the text. In the list of a text alone, where each Name of a Condition is unknown, it is
    /// false only for a text of which no values exclude a part.</summary>
    public bool Excludes { get; private set; }

    /// <summary>Lists the declarations of one text, read alone and for no target.</summary>
    /// <param name="kimigayo">The compiler service.</param>
    /// <param name="document">The text; with a path of the library it is read as the library's, which alone may leave out a Body (SPEC 7.5, 22.1).</param>
    /// <returns>The declarations.</returns>
    public static WrittenDeclarations Of(Kimigayo kimigayo, SourceDocument document)
        => Of(ModuleOf(new(kimigayo, new Project(kimigayo)), document), document);

    /// <summary>Tells what the Conditions of a module exclude of one text, by a parse of its own.</summary>
    /// <param name="kimigayo">The compiler service.</param>
    /// <param name="document">The text.</param>
    /// <param name="conditions">The values of the module's Conditions (<see cref="Compilation.ConditionsOf"/>).</param>
    /// <returns>The excluded parts.</returns>
    public static ExcludedCode Excluded(Kimigayo kimigayo, SourceDocument document, IReadOnlyDictionary<string, BasicValue> conditions)
    {
        var compilation = new Compilation(kimigayo, new Project(kimigayo)) { Variables = conditions };
        var written = Of(ModuleOf(compilation, document), document);
        return new(conditions, compilation.Diagnostics.ExcludedRangesOf(document), written.failed);
    }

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
        written.Excludes = compilation.Diagnostics.ExcludedRangesOf(document).Count != 0;
        return written;
    }

    /// <summary>Opens the record of the declaration whose signature the reader has read; the end of its item closes it.</summary>
    /// <param name="reader">The reader, where the body follows or none does.</param>
    /// <param name="declaration">The declaration, a function's for its parameters.</param>
    /// <param name="introducer">The word that introduces it.</param>
    /// <param name="name">Its Name.</param>
    /// <param name="modifier">The modifiers that its item took.</param>
    /// <param name="attributes">Its Attributes.</param>
    /// <param name="generics">Its generic list.</param>
    /// <param name="comment">Its documentation comment.</param>
    internal void Open(in TokenReader reader, Koto declaration, TokenKind introducer, SourceSpan name, ModifierKind modifier, AttributeKoto? attributes, List<TypeKoto>? generics, DocumentationComment? comment)
    {
        var header = reader.TokenSpanAt(reader.HeaderPosition).Start;
        var ahead = reader;
        var written = new List<SourceSpan>();
        for (; attributes is not null; attributes = attributes.AttributeChain)
        {
            if (attributes.Kind is not (AttributeKind.Lang or AttributeKind.Intrinsic or AttributeKind.CallerLocation))
            {
                written.Add(attributes.Span);
            }
        }

        this.open.Push((new(header, introducer, name, this.barred.Contains(header) ? null : modifier.ExtractAccessibilityModifiers())
        {
            Comment = comment?.Span ?? default,
            Attributes = [.. written.OrderBy(static x => x.Start)],
            Start = comment?.Span.Start ?? header,
            Generics = generics?.Select(static x => x.Span).ToArray(),
            Parameters = declaration is FunctionKoto { IsDestructor: false } function ? function.Parameters.Select(static x => x.Type.Span).ToArray() : null,
            SignatureEnd = this.EndOf(reader.PreviousSyntaxEnd),
            Body = ahead.TryConsume(TokenKind.EqualsGreaterThan) || ahead.TrySkipSeparatorsTo(TokenKind.StartBlock) ? new(this.StartOf(ahead.CurrentTokenRange), 0) : default,
        }, declaration));
    }

    /// <summary>Takes that the production of the item at the reader has no access word.</summary>
    /// <param name="reader">The reader, before the item takes its prefix.</param>
    internal void Bar(in TokenReader reader) => this.barred.Add(reader.TokenSpanAt(reader.HeaderPosition).Start);

    /// <summary>Takes the header of an accessor in the body of the Property that is open.</summary>
    /// <param name="header">The header.</param>
    internal void Head(SourceSpan header) => this.open.Peek().Record.Clauses = [.. this.open.Peek().Record.Clauses, new(header.Start, header.End, header.End)];

    /// <summary>Takes that an Error keeps a directive from selecting, so that what it excludes is excluded whatever its Condition says (SPEC 19.3, 19.4).</summary>
    /// <param name="directive">The Condition of an <c>#if</c>, or the header of a <c>#case</c>.</param>
    internal void Fail(SourceSpan directive) => this.failed.Add(directive.Start);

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

        if (!this.open.TryPeek(out var declared) || declared.Record.Header < start)
        {
            return; // It declared nothing; an enclosing declaration's record stays open.
        }

        this.open.Pop();
        var (item, node) = declared;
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

        // The node of a container has the clauses of the fragments before this one, too.
        item.Clauses = [.. Clauses.Of(node).Concat(Clauses.InDirectives(node))
            .Where(x => x is not IsKoto { IsAssociatedConstraint: true } && x.Akind != KotoKind.AssociatedType && item.Header <= x.Span.Start)
            .Select(Place).Concat(item.Clauses).OrderBy(static x => x.Start)];
        this.items.Add(item);
        if (last != 0)
        {
            this.Unread(first, last);
        }

        if (this.open.TryPeek(out var outer))
        {
            Debug.Assert(outer.Record.Header < start, "An item is at most one declaration.");
            if (item.Start < outer.Record.Body.Start)
            {
                outer.Record.Body = new(item.Start, 0); // A comment is no token, so the hook did not see the first member's.
            }
        }

        static WrittenClause Place(Koto clause)
        {
            var conditions = clause is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } conditional ? conditional.Operands[1] : clause;
            return new(clause.Span.Start, conditions.Span.End, clause.Span.End);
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

    private static Kotonoha ModuleOf(Compilation compilation, SourceDocument document)
        => document.Path.StartsWith(SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) ? Kotonoha.ForKimiLibrary(compilation, document.Path) : compilation.Kotonoha;

    private void Unread(SourceSpan first, int last)
    {
        var end = this.EndOf(last);
        if (first.Start < end)
        {
            // Else a closer that the lexer inserted, or a comment that is not closed, is the whole item, and nothing of it is read.
            var header = this.StartOf(first);
            this.items.Add(new(header, TokenKind.Invalid, default, null) { Start = header, SignatureEnd = end, End = end });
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
