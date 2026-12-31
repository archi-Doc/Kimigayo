// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns one source unit (a module): its documents, merged syntax tree and diagnostics, its sources' logical names (IMPL 20.1) and
// their logical declaration order (SPEC 6.2.1).
// Input: source documents (disk, in-memory, deserialized, generated) and its compilation's project. Output: RootKoto, Syntax, Hir
// (the module's HIR store, which only Binding's HirTables reads and writes and Kotonoha empties when it replaces its table; DECISIONS
// R7-M244), DiagnosticCollection, Base (the directory its logical names are relative to), LogicalName(document), which every reader of a
// source's name asks (the location table, the test catalog, documentation, hover, the collection name), and SourceDocuments in logical
// declaration order, the order RootKoto merges their declarations in.
// Invariants: AddSources records and parses one call's documents sorted by logical name under UnicodeNameHelper.ScalarOrder (stable,
// so equal names keep their given order), after every earlier call's; a producer adds a module's ordinary
// sources in one call, so a generated fragment (CodeContext.Parse, recorded later) follows them all.
// A name is a pure function of the document's path and Base; Base is stored and recomputed only at a change point
// (creation, OnDeserialized, a new Project.Directory value, which the getter detects by reference); a root module whose project has
// no directory takes the current directory its compilation captured when created; names are memoized until Base is recomputed or
// the source analysis is revoked, so a warm read allocates nothing. Must not read the process's current directory itself, and no
// Path call it makes for a name throws. A frozen library module is detached (Detach): its Compilation and DiagnosticCollection throw
// the internal-invariant form.

using Arc.Collections;
using Kimi.Checking;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

#pragma warning disable SA1401 // Fields should be private: the HIR columns are indexed in place.

namespace Kimi.Compiler;

/// <summary>
/// Represents a named library source unit built from one or more Kimi source documents.
/// </summary>
/// <remarks>
/// A Kotonoha is the compiler's library boundary. It owns one merged Koto syntax tree,
/// diagnostics, and any generated function used to contain executable top-level syntax.
/// A project's application output is represented by its primary Kotonoha; referenced
/// libraries are represented by additional Kotonoha instances.
/// Serialization stores the original source documents, including their paths and text.
/// Syntax-tree edits are not persisted; <see cref="OnDeserialized"/> reparses the documents.
/// </remarks>
[TinyhandObject]
public sealed partial class Kotonoha
{
    /// <summary>
    /// Gets the diagnostics associated with this source unit; a detached frozen library module has none (the internal-invariant form).
    /// </summary>
    [IgnoreMember]
    public DiagnosticCollection DiagnosticCollection { get => this.diagnosticCollection ?? throw Detached("diagnostic collection"); private set => this.diagnosticCollection = value; }

    /// <summary>
    /// Gets the compilation that owns this source unit; a detached frozen library module has none (the internal-invariant form).
    /// </summary>
    [IgnoreMember]
    public Compilation Compilation { get => this.compilation ?? throw Detached("compilation"); private set => this.compilation = value; }

    /// <summary>
    /// Gets the stable identifier derived from the source unit name.
    /// </summary>
    [Key(0)]
    public uint Id { get; private set; }

    /// <summary>
    /// Gets the source unit name.
    /// </summary>
    [Key(1)]
    public string Name { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the source unit URL or path.
    /// </summary>
    [Key(2)]
    public string Url { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the root of the parsed Koto tree.
    /// </summary>
    [IgnoreMember]
    public GroupKoto RootKoto { get; private set; }

    /// <summary>Gets the SyntaxId numbering of this source unit's syntax.</summary>
    [IgnoreMember]
    public SyntaxTable Syntax { get; private set; }

    /// <summary>
    /// Gets the generated function that owns executable top-level syntax.
    /// </summary>
    [IgnoreMember]
    public FunctionKoto? GeneratedFunction { get; private set; }

    /// <summary>Gets the original source documents in logical declaration order (SPEC 6.2.1), which is their parsing order: each
    /// <see cref="AddSources"/> call's documents by logical name, after every earlier call's.</summary>
    [IgnoreMember]
    public IReadOnlyList<SourceDocument> SourceDocuments => this.sourceDocuments;

    /// <summary>Gets the syntax Errors at which the parser skipped a declaration of this source unit, each with the Name that it read of
    /// a root one, if any; a check over the member set rests on them.</summary>
    [IgnoreMember]
    internal IReadOnlyList<(DiagnosticKey Cause, Koto? Read)>? OmittedDeclarations => this.omittedDeclarations;

    /// <summary>Gets the marker of this module's first directive outside excluded syntax whose selection did not complete because a
    /// Condition is an Error only through parts the syntax depth limit cut (IMPL 21.3.2, SPEC 19.3): its Compilation analyzes no
    /// semantic check (<see cref="Compilation.RestsOnSelection"/>). Its writer is the directive selection (Parser.Directives).</summary>
    [IgnoreMember]
    internal CompileTimeSwitchKoto? RestingSelection => this.restingSelection;

    /// <summary>Gets the base of this module's logical source names (IMPL 20.1): its project's directory, normalized; for a
    /// module without a <see cref="Url"/> (the root) and a project without a directory, the current directory its compilation
    /// captured when created; empty for a module whose <see cref="Url"/> is not a full path (library, <c>$abort</c>, tests).
    /// It is stored and recomputed only at a change point: creation, <see cref="OnDeserialized"/>, and a new
    /// <see cref="Project.Directory"/> value, which this getter itself detects by reference, so no reader sees a stale base.</summary>
    [IgnoreMember]
    internal string Base
    {
        get
        {
            if (this.Url.Length == 0 && !ReferenceEquals(this.baseSource, this.Compilation.Project.Directory))
            {
                this.SetBase();
            }

            return this.baseDirectory;
        }
    }

    /// <summary>Gets the name hover shows for a source, asked live: its logical name, but none for a built-in (<c>compiler://</c>) or
    /// Mod-generated document, which hover identifies otherwise. No path makes it throw.</summary>
    /// <param name="document">A document of this module.</param>
    /// <returns>The name, or <see langword="null"/>.</returns>
    internal string? HoverSourceName(SourceDocument document)
    {
        if (document.Path.StartsWith(Checking.SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) ||
            this.generatedSourceLocations?.ContainsKey(this.sourceDocuments.IndexOf(document)) == true)
        {
            return null;
        }

        return this.LogicalName(document);
    }

    /// <summary>Gets a document's logical name (IMPL 20.1): a fully qualified path under <see cref="Base"/> is its remainder, any other
    /// path (outside it, another drive, relative, <c>compiler://</c>) its own text, each with the host's separators as <c>/</c>.
    /// Memoized per document until the base is recomputed or the source analysis is revoked; no path makes it throw.</summary>
    /// <param name="document">A document of this module.</param>
    /// <returns>The logical name.</returns>
    internal string LogicalName(SourceDocument document)
    {
        var directory = this.Base; // First: a new base empties the memo.
        var names = this.names ??= new(ReferenceEqualityComparer.Instance);
        if (!names.TryGetValue(document, out var name))
        {
            name = NameOf(document.Path, directory);
            names.Add(document, name);
        }

        return name;
    }

    /// <summary>Forgets the memoized names when the source analysis is revoked, so the memo holds only current documents.</summary>
    internal void ForgetNames()
        => this.names?.Clear();

    /// <summary>Checks this module's source names (IMPL 20.1) before any of its sources is consumed and reports each independent failure
    /// (SPEC 23.1.2): every name not in NFC (one that is not well-formed UTF-16 named by its position in logical declaration order), and
    /// every group of names equal under simple case folding, twins included, as one failure naming the whole group; a name not in NFC
    /// joins no group. A pure function of the paths and <see cref="Base"/>: each name is the one <see cref="LogicalName"/> gives a
    /// document at that path (DECISIONS R9-M27).</summary>
    /// <param name="paths">The paths of the module's sources, in any order.</param>
    /// <param name="failed">Receives every path a failure names; its source is not established (SPEC 23.2.2).</param>
    /// <returns>The failures, as project preparation notes naming this module, in logical declaration order; empty when the names are
    /// valid.</returns>
    internal IReadOnlyList<string> CheckNames(IReadOnlyList<string> paths, ISet<string> failed)
    {
        var directory = this.Base;
        var names = new string[paths.Count];
        var sources = new string[paths.Count];
        for (var index = 0; index < paths.Count; index++)
        {
            names[index] = NameOf(paths[index], directory);
            sources[index] = paths[index];
        }

        // Equal names are equal text, so the order among them changes no note.
        Array.Sort(names, sources, Helper.UnicodeNameHelper.ScalarOrder);
        List<string> failures = [];
        var first = new Dictionary<string, int>(names.Length, Helper.UnicodeNameHelper.SimpleCaseFolding);
        Dictionary<int, List<int>>? groups = null;
        for (var index = 0; index < names.Length; index++)
        {
            var name = names[index];
            if (!Helper.UnicodeNameHelper.IsNfc(name))
            {
                // IMPL 20.1: an ill-formed name is named by its position, never echoed: no writer can encode it.
                failures.Add(Helper.UnicodeNameHelper.IsWellFormed(name) ?
                    $"Module '{this.Name}': source name '{name}' is not in Unicode Normalization Form C (IMPL 20.1)." :
                    $"Module '{this.Name}': the name of source {index + 1} in logical declaration order is not well-formed UTF-16; logical names must be in Unicode Normalization Form C (IMPL 20.1).");
                failed.Add(sources[index]);
            }
            else if (!first.TryAdd(name, index))
            {
                var key = first[name];
                if (!(groups ??= new()).TryGetValue(key, out var group))
                {
                    groups.Add(key, group = [key]);
                }

                group.Add(index);
            }
        }

        foreach (var group in groups?.Values ?? Enumerable.Empty<List<int>>())
        {
            failures.Add($"Module '{this.Name}': source names {string.Join(", ", group.Select(x => $"'{names[x]}'"))} are equal under simple case folding (IMPL 20.1).");
            for (var index = 0; index < group.Count; index++)
            {
                failed.Add(sources[group[index]]);
            }
        }

        return failures;
    }

    /// <summary>The module's HIR store: Binding's columns keyed by the ids of <see cref="Syntax"/>, read and written only through
    /// HirTables (<see cref="HirTables.In"/>, <see cref="HirTables.Of"/>) and emptied when the module replaces its table
    /// (<see cref="OnDeserialized"/>); empty for a new table.</summary>
    [IgnoreMember]
    internal HirTables Hir;

    [IgnoreMember]
    private string baseDirectory = string.Empty;

    [IgnoreMember]
    private string? baseSource;

    [IgnoreMember]
    private Dictionary<SourceDocument, string>? names;

    private List<DocumentationSource>? documentationSources;

    // The compilation and collection; both null once the frozen library is detached (Detach).
    [IgnoreMember]
    private Compilation? compilation;

    [IgnoreMember]
    private DiagnosticCollection? diagnosticCollection;

    [IgnoreMember]
    private List<(DiagnosticKey Cause, Koto? Read)>? omittedDeclarations;

    [IgnoreMember]
    private CompileTimeSwitchKoto? restingSelection;

    /// <summary>Gets optional source-backed documentation, including generated source parses.</summary>
    [IgnoreMember]
    public IReadOnlyList<DocumentationSource> DocumentationSources => (IReadOnlyList<DocumentationSource>?)this.documentationSources ?? [];

    /// <summary>Detaches the frozen library's module from its freeze compilation (PLAN G949 Stage 2 U2b; design 5.2): a later read of its
    /// compilation or collection, so a library node's, is the internal-invariant form.</summary>
    internal void Detach() => (this.compilation, this.diagnosticCollection) = (null, null);

    internal void RecordDocumentation(DocumentationSource? documentation)
    {
        if (documentation is not null)
        {
            try
            {
                (this.documentationSources ??= new()).Add(documentation);
            }
            catch (Exception ex) when (this.Compilation.CollectHover && HoverLimits.OptionalHoverFailure(ex))
            {
                this.Compilation.RecordDocumentationFailure(documentation.Source, ex.Message);
            }
        }
    }

    [Key(3)]
    private List<SourceDocument> sourceDocuments = new();

    [Key(5)]
    private int sourceFormat;

    [Key(6)]
    private string? sourceLanguageVersion;

    [Key(7)]
    private string? sourceCompilerVersion;

    [Key(4)]
    private Dictionary<int, (string ModId, int AdditionOrder)>? generatedSourceLocations;

    /// <summary>
    /// Initializes a new instance of the <see cref="Kotonoha"/> class.
    /// </summary>
    /// <param name="compilation">The owning compilation.</param>
    /// <param name="name">The source unit name.</param>
    /// <param name="url">The source unit URL or path.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public Kotonoha(Compilation compilation, string name, string url)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(url);

        this.Syntax = new(this);
        this.DiagnosticCollection = compilation.Diagnostics.GetOrAddCollection(name, this);
        this.Compilation = compilation;
        this.sourceFormat = 1;
        this.sourceLanguageVersion = Compilation.CurrentLanguageVersion;
        this.sourceCompilerVersion = Compilation.CompilerVersion;
        this.Name = name;
        this.Id = (uint)XxHash3Slim.Hash64(name);
        this.Url = url;
        this.SetBase();

        var codeContext = new CodeContext(this);
        this.RootKoto = new(codeContext, default, default);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Kotonoha"/> class for testing.
    /// </summary>
    /// <param name="compilation">The owning compilation.</param>
    public Kotonoha(Compilation compilation)
        : this(compilation, "test", "test")
    {
    }

    /// <summary>
    /// Rebuilds the syntax tree from the saved source documents using the supplied compilation.
    /// </summary>
    /// <param name="compilation">The compilation that will own the restored source unit.</param>
    public void OnDeserialized(Compilation compilation)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        // Even an empty snapshot replaces the tree that earlier analyses certified.
        compilation.InvalidateSourceAnalysis();

        this.DiagnosticCollection = compilation.Diagnostics.GetOrAddCollection(this.Name, this);
        compilation.Diagnostics.InvalidateSyntax(this);
        this.Compilation = compilation;
        this.SetBase(); // A change point: the compilation, so its project, and the deserialized Url are new.
        this.RootKoto = new(new CodeContext(this), default, default);
        // A module's HIR store lives exactly as long as its table (review B1), and so do the table's ids. Syntax is null here only on a
        // Tinyhand-created instance before its first OnDeserialized.
        this.Syntax?.ClearIds();
        this.Syntax = new(this);
        this.Hir = default;
        this.GeneratedFunction = null;
        this.documentationSources = null;
        this.restingSelection = null;

        if (this.sourceFormat != 1 || this.sourceLanguageVersion != Compilation.CurrentLanguageVersion ||
            this.sourceCompilerVersion != Compilation.CompilerVersion)
        {
            compilation.Diagnostics.Report(DiagnosticPartition.Input, DiagnosticCode.IncompatibleSerializedSource_Kd, null);
            return;
        }

        for (var i = 0; i < this.sourceDocuments.Count; i++)
        {
            var location = this.generatedSourceLocations?.GetValueOrDefault(i) ?? default;
            this.ParseSource(this.sourceDocuments[i], location.ModId, location.AdditionOrder);
        }
    }

    /// <summary>
    /// Returns a display string for this source unit.
    /// </summary>
    /// <returns>The source unit name prefixed by its kind.</returns>
    public override string ToString()
        => $"Kotonoha: {this.Name}";

    /// <summary>
    /// Gets a source-less parsing context for this source unit.
    /// </summary>
    /// <param name="diagnosticCollection">An optional diagnostic destination.</param>
    /// <returns>The shared root context, or a new context for a different diagnostic destination.</returns>
    public CodeContext CreateCodeContext(DiagnosticCollection? diagnosticCollection = null)
        => diagnosticCollection is null || ReferenceEquals(diagnosticCollection, this.DiagnosticCollection)
            ? this.RootKoto.CodeContext
            : new(this, diagnosticCollection);

    /// <summary>
    /// Tokenizes and parses a source document into this source unit, after every document added earlier;
    /// the one-document form of <see cref="AddSources"/>.
    /// </summary>
    /// <param name="sourceDocument">The source document to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sourceDocument"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Declarations are merged into <see cref="RootKoto"/>. Executable top-level local bindings,
    /// statements, expressions, and functions are placed in <see cref="GeneratedFunction"/>.
    /// </remarks>
    public void AddSource(SourceDocument sourceDocument)
    {
        ArgumentNullException.ThrowIfNull(sourceDocument);
        this.Add(sourceDocument);
    }

    /// <summary>
    /// Tokenizes and parses source documents into this source unit in logical declaration order (SPEC 6.2.1): sorted by logical name
    /// as UTF-8 byte sequences (a stable sort: equal names keep their given order), after every document added by an earlier call. A
    /// producer adds a module's ordinary sources in one call.
    /// </summary>
    /// <param name="documents">The source documents to add, in any order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="documents"/> or one of its documents is <see langword="null"/>.</exception>
    public void AddSources(IReadOnlyList<SourceDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        foreach (var document in documents)
        {
            ArgumentNullException.ThrowIfNull(document, nameof(documents));
        }

        foreach (var document in documents.OrderBy(this.LogicalName, Helper.UnicodeNameHelper.ScalarOrder))
        {
            this.Add(document);
        }
    }

    /// <summary>Creates the Kimi library's Kotonoha, whose syntax table is the library's from its creation
    /// (<see cref="SyntaxTable.ForLibrary"/>), so its sources parse under the library mark (SPEC 6.7).</summary>
    /// <param name="compilation">The owning compilation.</param>
    /// <param name="url">The library's URL.</param>
    /// <returns>The Kotonoha, before any source is parsed into it.</returns>
    internal static Kotonoha ForKimiLibrary(Compilation compilation, string url)
    {
        var library = new Kotonoha(compilation, "Kimi", url);
        library.Syntax = SyntaxTable.ForLibrary(library);
        return library;
    }

    /// <summary>Records a document parsed into the root for subsequent serialization.</summary>
    /// <param name="sourceDocument">The original source document.</param>
    /// <param name="modId">The generating Mod, or null.</param>
    /// <param name="additionOrder">The addition order within the Mod.</param>
    internal void RecordSource(SourceDocument sourceDocument, string? modId = null, int additionOrder = 0)
    {
        if (modId is not null)
        {
            (this.generatedSourceLocations ??= new()).Add(this.sourceDocuments.Count, (modId, additionOrder));
        }

        this.sourceDocuments.Add(sourceDocument);
    }

    /// <summary>Records that the parser skipped a declaration at a syntax Error, so the member set of this source unit is incomplete.</summary>
    /// <param name="cause">The key of the syntax Error.</param>
    /// <param name="read">The Name that a root declaration's line began with, in its introducer's place, which stands among the root's items.</param>
    internal void RecordOmission(DiagnosticKey cause, Koto? read = null)
        => (this.omittedDeclarations ??= []).Add((cause, read));

    /// <summary>Gets whether a root item is the Name that an omitted declaration's line began with (<see cref="RecordOmission"/>).</summary>
    /// <param name="item">The item.</param>
    /// <returns><see langword="true"/> when what the item's line declares is not known.</returns>
    internal bool BeginsOmission(Koto item)
    {
        for (var i = 0; i < this.omittedDeclarations?.Count; i++)
        {
            if (ReferenceEquals(this.omittedDeclarations[i].Read, item))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Records a directive whose selection did not complete because of a cut Condition; the first one is kept.</summary>
    /// <param name="marker">The directive's marker.</param>
    internal void RecordRestingSelection(CompileTimeSwitchKoto marker)
        => this.restingSelection ??= marker;

    /// <summary>Adds executable top-level syntax to the generated function.</summary>
    /// <param name="codeContext">The parsing context that produced the syntax.</param>
    /// <param name="item">The syntax node to add.</param>
    internal void AddGeneratedFunctionItem(CodeContext codeContext, Koto item)
    {
        var generatedFunction = this.GeneratedFunction;
        if (generatedFunction is null)
        {
            generatedFunction = new FunctionKoto(codeContext, Constants.GeneratedFunctionName) { Parent = this.RootKoto, };
            this.GeneratedFunction = generatedFunction;
        }

        generatedFunction.AddGeneratedItem(item);
    }

    /// <summary>Removes the generated function, if present.</summary>
    internal void ClearGeneratedFunction()
        => this.GeneratedFunction = default;

    // A detached frozen library module's refusal of a read of the fact it no longer holds (its compilation or its diagnostic collection).
    private static InvalidOperationException Detached(string fact) => new($"A node of the frozen Kimi library has no {fact} (InternalInvariant; PLAN G949 Stage 2 U2b).");

    // A fully qualified, NUL-free directory is normalized once; any other value is used as given, so no Path call throws (an
    // API value: Project.TryCreate never produces one), and such a base matches only paths with its exact text.
    private static string Normalize(string directory)
        => Path.IsPathFullyQualified(directory) && !directory.Contains('\0') ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) : directory;

    // The logical name of a path under a base (IMPL 20.1), LogicalName's and CheckNames' one path core: a fully qualified path under the
    // base is its remainder, any other path its own text, each with the host's separators as '/'.
    private static string NameOf(string path, string directory)
    {
        var start = Checking.SourceIdentity.Under(path, directory);
        var name = start == 0 ? path : path[start..];
        return Path.DirectorySeparatorChar == '/' ? name : name.Replace(Path.DirectorySeparatorChar, '/');
    }

    [TinyhandOnDeserializing]
    private void ResetSourceCompatibility()
    {
        // Missing fields must not inherit the destination instance's current version.
        this.sourceFormat = 0;
        this.sourceLanguageVersion = null;
        this.sourceCompilerVersion = null;
    }

    private void Add(SourceDocument sourceDocument)
    {
        this.RecordSource(sourceDocument);
        this.ParseSource(sourceDocument);
    }

    private void ParseSource(SourceDocument sourceDocument, string? modId = null, int additionOrder = 0)
    {
        if (!CompilerThread.IsCurrent)
        {
            CompilerThread.Run((this, sourceDocument, modId, additionOrder), static s =>
            {
                s.Item1.ParseSource(s.sourceDocument, s.modId, s.additionOrder);
                return default(ValueTuple);
            });
            return;
        }

        this.Compilation.BeginSourceParsing(this);

        // One target bound to the document serves the lexer and the parser, so parser recovery can rest on a lexical Error.
        var diagnosticCollection = this.Compilation.Diagnostics.GetOrAddCollection(this.LogicalName(sourceDocument), this).For(sourceDocument);
        var tokenizer = new Tokenizer(diagnosticCollection, sourceDocument) { CollectDocumentation = this.Compilation.CollectDocumentation, OptionalHoverOwner = this.Compilation.CollectHover ? this.Compilation : null };
        var codeContext = new CodeContext(this, diagnosticCollection, sourceDocument);

        // Tokenize and parse
        try
        {
            tokenizer.ReadAll();
            codeContext.Documentation = tokenizer.Documentation;
            var tokenReader = new TokenReader(codeContext, ref tokenizer);
            this.RootKoto.Parse(ref tokenReader);
            SyntaxNesting.Bound(codeContext);
            codeContext.Documentation?.SetLocation(this.LogicalName(sourceDocument), modId, additionOrder);
            codeContext.Documentation?.Finish(this.Compilation.Diagnostics.HasSyntaxErrors(sourceDocument));
            this.RecordDocumentation(codeContext.Documentation);
        }
        finally
        {
            tokenizer.Dispose();
        }
    }

    private void SetBase()
    {
        this.baseSource = this.Compilation.Project.Directory;
        this.baseDirectory = Normalize(this.BaseOrigin());
        this.names?.Clear();
    }

    // The directory the base comes from: for the root (no Url), its project's directory, else the current directory its compilation
    // captured; for another module, its own project's (its Url's); none for a Url that is not a full path.
    private string BaseOrigin()
    {
        if (this.Url.Length == 0)
        {
            return this.baseSource!.Length > 0 ? this.baseSource : this.Compilation.CurrentDirectory;
        }

        if (!Path.IsPathFullyQualified(this.Url))
        {
            return string.Empty;
        }

        return Path.GetDirectoryName(this.Url) ?? string.Empty;
    }
}
