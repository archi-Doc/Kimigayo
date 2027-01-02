// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // A module and the project that names it are one unit.

namespace Kimi.Csp;

/// <summary>What the texts of one module say on one state, read alone: no name is resolved, and nothing is checked. What its Conditions exclude is told where the values of these
/// are known.</summary>
/// <param name="kimigayo">The silent compiler service.</param>
/// <param name="name">Its reference name, with which the name of each of its declarations begins; null for the project's own sources.</param>
/// <param name="input">The project's own file, which a failure names where it is of no document.</param>
/// <param name="files">The module's sources, in command order.</param>
/// <param name="stateOf">Gives the state of each.</param>
/// <param name="isForTests">Tells whether one belongs to the tests alone.</param>
/// <param name="conditions">The values of its Conditions for the unit asked about; null where its check ends before it has them and says why.</param>
internal sealed class WrittenModule(Kimigayo kimigayo, string? name, SourceIdentity input, SourceIdentity[] files, Func<SourceIdentity, InputState?> stateOf, Func<SourceIdentity, bool> isForTests, IReadOnlyDictionary<string, BasicValue>? conditions)
{
    private const int MaximumComment = 6_000; // So that an entry fits into an answer.
    private const int MaximumClause = 1_000; // Of a first line that stands alone, too.

    private readonly DeclarationPlaces places = new(kimigayo, name, stateOf);

    /// <summary>Gets its reference name; null for the project's own sources.</summary>
    public string? Name => name;

    /// <summary>Gets a value indicating whether it is known what the Conditions exclude.</summary>
    public bool KnowsConditions => conditions is not null;

    // The groups of which some part says that they are public (SPEC 6.1.2).
    private HashSet<string> PublicGroups => field ??= [.. files.SelectMany(x => this.places.List(x).Items).Where(static x => x.IsGroup && x.Written.Access == ModifierKind.Public).Select(static x => x.Bare)];

    /// <summary>Gets the first Name of a name, which may be that of a module.</summary>
    /// <param name="name">The name.</param>
    /// <returns>What stands before its first dot and its first list.</returns>
    public static string FirstOf(string name) => name.Split('.', '<', '(')[0].Trim();

    /// <summary>Tells whether an outermost declaration has a Name, which then means it and not the library's (SPEC 18.2.3).</summary>
    /// <param name="first">The Name.</param>
    /// <returns><see langword="true"/> when one has.</returns>
    public bool Declares(string first) => files.Any(x => this.places.List(x).Items.Exists(y => y.Depth == 0 && FirstOf(y.Name) == first));

    /// <summary>Tells whether the project's code can use a declaration, as its text and those around it say by their access words (SPEC 9.4.1): what is protected where it can
    /// derive, too. A check decides the same for one use by the tree of the module (<c>Binding.Accessible</c>), which a text that is read alone does not have.</summary>
    /// <param name="one">The declaration.</param>
    /// <returns><see langword="true"/> when it can, and for each of the project's own.</returns>
    public bool Reaches(DeclarationPlaces.Named one)
    {
        if (name is null)
        {
            return true;
        }

        if (one.Outer is { } outer && !(outer.IsContainer && this.Reaches(outer)))
        {
            return false;
        }

        if (one.IsGroup)
        {
            var path = one.Outer?.Bare ?? name;
            return Array.TrueForAll(one.Name.Split('.'), x => this.PublicGroups.Contains(path += "." + x));
        }

        return one.Written.Access switch
        {
            ModifierKind.Public => true,
            ModifierKind.Protected or ModifierKind.ProtectedOrInternal => one.Outer is { Written: { Introducer: TokenKind.Struct } around } && one.In.Text!.SourceText[around.Header..around.Name.Start].Split().Contains("open"),
            null => one.Outer is not null,
            _ => false,
        };
    }

    /// <summary>Gets the members that the language gives a Type of the library and that its text does not declare.</summary>
    /// <param name="one">The declaration.</param>
    /// <returns>The Name and the Type of each.</returns>
    public IEnumerable<(string Name, string Type)> GivenTo(DeclarationPlaces.Named one)
        => name != WrittenProject.Library || one.Depth != 0 ? [] : Binding.MetadataOf(one.Name).Where(x => !one.In.Items.Exists(y => y.Outer == one && y.Name == x.Name));

    /// <summary>Tells whether a source belongs to the tests alone.</summary>
    /// <param name="file">The source.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool IsForTests(SourceIdentity file) => isForTests(file);

    /// <summary>Finds a place.</summary>
    /// <param name="document">One of its sources, or null.</param>
    /// <param name="declaration">The name of a declaration, or null.</param>
    /// <returns>The place; or why it is none, by the rules of an edit's place (<see cref="DeclarationPlaces"/>).</returns>
    public (EditFailure? Failure, WrittenPlace? Place) Find(SourceIdentity? document, string? declaration)
    {
        SourceIdentity[] searched = document is { } only ? [only] : files;
        EditReason? unread = document is not { } file ? null : stateOf(file) switch
        {
            { Absent: true, Established: true } => EditReason.NotThere,
            { Content: { } content } => PathChange.TextOf(content) is null ? EditReason.NotUtf8 : null,
            _ => EditReason.NotRead,
        };
        if (unread is { } reason)
        {
            return (new(0, reason, document!.Value), null);
        }

        if (declaration is null)
        {
            return (null, new(this, Array.ConvertAll(searched, this.places.List), document, null));
        }

        // The name of its document can stand for the module's.
        var whole = name is null || FirstOf(declaration) == name ? declaration : $"{name}.{declaration}";
        var (failure, one) = this.places.Find(0, whole, document ?? input, searched);
        if (failure is null)
        {
            return (null, new(this, [one!.In], one.In.File, one));
        }

        failure = failure with { Name = whole, Module = name };
        return whole.LastIndexOf('.') is > 0 and var dot && failure.Reason == EditReason.NoDeclaration && this.places.Find(0, whole[..dot], document ?? input, searched).One is { } type && this.GivenTo(type).FirstOrDefault(x => x.Name == whole[(dot + 1)..].Trim()) is { Name: { } member } given ?
            (failure with { Reason = EditReason.GivenByTheLanguage, Given = $"{member}: {given.Type}" }, null) : (failure, null);
    }

    /// <summary>Gets the lines of a place in one source.</summary>
    /// <param name="place">The source, or the declaration.</param>
    /// <param name="part">Which part of the declaration.</param>
    /// <param name="quotation">A text in it whose lines are meant, or null.</param>
    /// <returns>The lines; or why the part or the quotation is no place.</returns>
    public (EditFailure? Failure, WrittenText? Text) Text(WrittenPlace place, DeclarationPart part, string? quotation)
    {
        var (source, text) = (place.In[0], place.In[0].Text!);
        var (failure, range, _) = place.Declaration is { } one ? DeclarationPlaces.Find(0, one, part) : (null, new(0, text.SourceText.Length), 0);
        if (failure is null && quotation is not null)
        {
            (failure, range) = DeclarationPlaces.Find(0, source.File, text, quotation, range);
        }

        if (failure is not null)
        {
            return (failure with { Name = place.Declaration?.Called }, null);
        }

        // A place that ends where a line begins has nothing of it.
        var at = text.GetSourceRange(range);
        var (first, behind) = (at.Start.Line, range.Length == 0 ? at.Start.Line : at.End.Line + (at.End.Character == 0 ? 0 : 1));
        var excluded = this.ExcludedOf(source)?.Parts.GroupBy(static x => x.Directive.Start).Select(x => new ExcludedLines(
            x.Min(y => text.GetPosition(y.Range.Start).Line) + 1,
            x.Max(y => text.GetPosition(y.Range.End).Line) + 1,
            Of(text, x.First()))).Where(x => x.Line <= behind && x.EndLine > first).OrderBy(static x => x.Line);
        return (null, new(first + 1, [.. Enumerable.Range(first, behind - first).Select(x => text.GetLineSpan(x).ToString())], excluded?.ToArray() ?? []));
    }

    /// <summary>Forms the entry of a source.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The entry.</returns>
    internal OutlineEntry EntryOf(DeclarationPlaces.Listing source) => new(source.File.Value)
    {
        Declarations = source.Written is null ? null : source.Items.Count(static x => x.Depth == 0),
        Unread = source.Written is not null ? null : stateOf(source.File)?.Content is null ? UnreadReason.NotRead : UnreadReason.NotUtf8,
        SyntaxErrors = source.Written?.Complete == false ? true : null,
        ForTests = this.IsForTests(source.File) ? true : null,
    };

    /// <summary>Forms the entry of a declaration.</summary>
    /// <param name="one">The declaration.</param>
    /// <param name="detail">How much it tells.</param>
    /// <param name="closed">Whether the outline does not show what stands inside.</param>
    /// <returns>The entry.</returns>
    internal OutlineEntry EntryOf(DeclarationPlaces.Named one, OutlineDetail detail, bool closed)
    {
        var (text, written) = (one.In.Text!, one.Written);
        var (shortest, inDocument) = this.places.NameOf(one, files);
        string[] comment = written.Comment.Length == 0 || detail == OutlineDetail.Minimal ? [] : [.. TextEdits.Lines(Cut(written.Comment)).Select(static x => x.TrimStart()[3..]).Select(static x => x is [' ', ..] ? x[1..] : x)];
        var (shown, left) = comment is [] ? (null, 0) : detail == OutlineDetail.Full ? TextEdits.FirstLines(string.Join('\n', comment), int.MaxValue, MaximumComment, 0) : (comment[0], comment.Length - 1);
        var (signature, first) = (Written(SourceSpan.FromBounds(written.Header, written.SignatureEnd)).Split('\n'), written.Guessed || written.Introducer is TokenKind.Let or TokenKind.Var);
        return new(one.In.File.Value)
        {
            ForTests = this.IsForTests(one.In.File) ? true : null,
            Line = text.GetPosition(written.Start).Line + 1,
            EndLine = text.GetPosition(written.End).Line + 1,
            Document = shortest is not null && inDocument ? one.In.File.Value : null,
            Declaration = shortest,
            Path = shortest is null ? one.Called : null,
            Access = written.Access switch
            {
                ModifierKind.NoModifier => written.Introducer == TokenKind.RootGroup ? null : "private",
                null => one.Depth == 0 && written.Introducer == TokenKind.Func ? "document-local" : null,
                { } word => Cut(SourceSpan.FromBounds(written.Header, written.Name.Start)).Contains(word.ToText(), StringComparison.Ordinal) ? null : word.ToText(),
            },
            Premise = one.Premise is { } premise ? DiagnosticText.Bound(Written(SourceSpan.FromBounds(premise.Start, premise.End)), MaximumClause).Text : null,
            Inside = closed && (name is null ? one.Inside : one.In.Items.Count(x => x != one && one.Holds(x) && this.Reaches(x))) is not 0 and var inside ? inside : null,
            Given = this.GivenTo(one).Select(static x => $"{x.Name}: {x.Type}").ToArray() is { Length: > 0 } given ? given : null,
            NoInit = name != WrittenProject.Library && written.Introducer == TokenKind.Struct && (!closed || one.Inside == 0) && !this.places.PartsOf(one, files).Any(x => (x == one || this.ExcludedOf(x.In)?.At(x.Written.Header) is null) && x.In.Items.Exists(y => y.Outer == x && y.Name == "init")) ? true : null,
            Excluded = this.ExcludedOf(one.In)?.At(written.Header) is { } part ? Of(text, part) : null,
            Guessed = written.Guessed ? true : null,
            Comment = shown?.TrimEnd('\n'),
            CommentLinesLeftOut = left == 0 ? null : left,
            Attributes = written.Attributes is [] ? null : Array.ConvertAll(written.Attributes, x => DiagnosticText.Bound(Written(x), MaximumClause).Text),
            Signature = first ? DiagnosticText.Bound(signature[0], MaximumClause).Text : string.Join('\n', signature),
            SignatureLinesLeftOut = first && signature.Length != 1 ? signature.Length - 1 : null,
            Clauses = written.Clauses is [] ? null : Array.ConvertAll(written.Clauses, x => DiagnosticText.Bound(Written(SourceSpan.FromBounds(x.Start, x.End)), MaximumClause).Text),
        };

        string Cut(SourceSpan span) => text.SourceText.Substring(span.Start, span.Length);

        // As it is written, each further line without the indentation of the line on which it begins.
        string Written(SourceSpan span)
        {
            var indent = text.GetLineSpan(text.GetPosition(span.Start).Line).IndexOfAnyExcept(' ');
            return string.Join('\n', TextEdits.Lines(Cut(span)).Select((x, i) => i == 0 ? x : x[Math.Min(indent, x.Length - x.TrimStart(' ').Length)..]));
        }
    }

    private static Exclusion Of(SourceDocument text, ExcludedPart part)
    {
        var written = string.Join(' ', text.SourceText.Substring(part.Directive.Start, part.Directive.Length).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return new(DiagnosticText.Bound(written is ['#', ..] ? written : "#if " + written).Text, text.GetPosition(part.Directive.Start).Line + 1, part.InError ? true : null);
    }

    private ExcludedCode? ExcludedOf(DeclarationPlaces.Listing source) => conditions is null ? null : stateOf(source.File)!.Content!.Excluded(kimigayo, conditions);
}

/// <summary>What the texts of a project say on one state.</summary>
/// <param name="kimigayo">The silent compiler service.</param>
/// <param name="snapshot">The state.</param>
/// <param name="sources">The project's own sources.</param>
/// <param name="target">The target asked about.</param>
/// <param name="conditions">The values of the project's Conditions, or null (<see cref="WrittenModule"/>).</param>
/// <param name="dependencies">Reads the dependencies; it is called once, where one of them is asked about.</param>
internal sealed class WrittenProject(Kimigayo kimigayo, Snapshot snapshot, EditableSources sources, string target, IReadOnlyDictionary<string, BasicValue>? conditions, Func<DirectDependency[]> dependencies)
{
    /// <summary>The library's name as a module.</summary>
    public const string Library = nameof(Kimi);

    /// <summary>What stands for the project's own file where no project is.</summary>
    public static readonly SourceIdentity NoProject = SourceIdentity.FromPath(SourceIdentity.BuiltInPrefix + Library);

    // The library's texts are those of this compiler, so they are of no state, and what is read of them is kept with them.
    private static readonly Dictionary<SourceIdentity, InputState> LibraryTexts = KimiLibrary.Texts.OrderBy(static x => x.Path, StringComparer.Ordinal).ToDictionary(static x => SourceIdentity.FromPath(x.Path), static x => new InputState { Content = SourceContent.FromLibrary(x.Path, x.Text) });

    /// <summary>Gets the targets for which the library is told where no project is: those of this compiler, and this machine's or null.</summary>
    public static (string[] Configured, string? Default) LibraryTargets => (Array.ConvertAll(TargetProfile.Rows, static x => x.Target), Project.ImplicitTarget(null));

    /// <summary>Gets why no source of the project is known; null where they are.</summary>
    public EditReason? Unknown => sources.None;

    /// <summary>Gets the module of the project's own sources.</summary>
    public WrittenModule Own { get; } = new(kimigayo, null, snapshot.Input, sources.All(), snapshot.StateOf, sources.IsForTests, conditions);

    /// <summary>Gets the names of the other modules (<see cref="EditableSources.Modules"/>).</summary>
    public IEnumerable<(string Name, bool ForTests)> Modules => sources.Modules;

    private DirectDependency[] Dependencies => field ??= dependencies();

    /// <summary>Gives the library where no project is, as one for a target has it.</summary>
    /// <param name="target">The target; what the library declares is the same for each.</param>
    /// <returns>The module.</returns>
    public static WrittenModule LibraryAlone(string target) => LibraryFor(Kimigayo.CreateSilent(), NoProject, target);

    /// <summary>Gives one of them.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The module; null for a dependency whose sources are not known, since the graph is not resolved.</returns>
    public WrittenModule? Module(string name)
        => name == Library ? LibraryFor(kimigayo, snapshot.Input, target) :
            Array.Find(this.Dependencies, x => x.Name == name) is { } found ? new(kimigayo, name, snapshot.Input, found.Sources, snapshot.StateOf, _ => found.ForTests, found.Conditions) : null;

    /// <summary>Finds a place of one of them.</summary>
    /// <param name="module">Its name.</param>
    /// <param name="document">One of its sources, or null.</param>
    /// <param name="declaration">The name of a declaration, or null.</param>
    /// <returns>The place, by default the module; or why it is none, as where the sources of the module are not known.</returns>
    public (EditFailure? Failure, WrittenPlace? Place) Find(string module, SourceIdentity? document, string? declaration)
        => this.Module(module)?.Find(document, declaration) ?? (new(0, EditReason.ModuleNotRead, snapshot.Input) { Name = module, Module = module }, null);

    /// <summary>Finds a place. Without a document a declaration of the project goes first; then, as the code of the project has it, that of the module with which the name begins, or the
    /// library's, where no outermost declaration of the project has its first Name (SPEC 18.2.3).</summary>
    /// <param name="document">The source that the client names, or null.</param>
    /// <param name="declaration">The declaration that it names, or null.</param>
    /// <returns>The place; or why it is none.</returns>
    public (EditFailure? Failure, WrittenPlace? Place) Find(SourceIdentity? document, string? declaration)
    {
        if (document is not { } named)
        {
            var own = this.Own.Find(null, declaration);
            if (own.Failure is not { Reason: EditReason.NoDeclaration })
            {
                return own;
            }

            var first = WrittenModule.FirstOf(declaration!);
            if (this.Modules.Any(x => x.Name == first))
            {
                return this.Find(first, null, declaration);
            }

            var library = this.Module(Library)!;
            if (this.Own.Declares(first) || !library.Declares(first))
            {
                return own;
            }

            var (failure, place) = library.Find(null, declaration);
            return (failure, place is null ? null : place with { Asked = declaration });
        }

        if (named.IsBuiltIn)
        {
            return this.Find(Library, named, declaration);
        }

        var reason = sources.Seek(named, out var file);
        return reason == EditReason.DependencyFile && Array.Find(this.Dependencies, x => x.Sources.Contains(file)) is { } other ? this.Find(other.Name, file, declaration) :
            reason is null ? this.Own.Find(file, declaration) : (new(0, reason.Value, file), null);
    }

    // The library as a project for a target has it.
    private static WrittenModule LibraryFor(Kimigayo kimigayo, SourceIdentity input, string target)
        => new(kimigayo, Library, input, [.. LibraryTexts.Keys], static x => LibraryTexts.GetValueOrDefault(x) ?? DiskReader.Absent(x.Value), static _ => false, Compilation.LibraryConditions(target));
}
