// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Arc.Collections;
using Kimi.Compiler.Backend;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Compiler.Target;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

/// <summary>
/// Represents one target-specific compilation of a <see cref="Project"/>.
/// </summary>
/// <remarks>
/// A compilation owns the project's primary <see cref="Kotonoha"/>, records configured
/// external Kotonoha dependencies, exposes conditional-compilation variables, and carries
/// the target information used by later LLVM IR and binary-emission stages.
/// A compilation's library is the one given before its Binding (<see cref="UseLibrary"/>), else the process's library for its
/// target (<see cref="KimiLibrary"/>'s store, PLAN G949 Stage 2 U3); it is fixed when the Binding is made.
/// </remarks>
public partial class Compilation
{
    /// <summary>The only language version currently implemented by this compiler.</summary>
    public const string CurrentLanguageVersion = "0.0.2";

    // The two Conditions of the Debug setting, whose use is marked (ReadsDebug).
    private const string DebugCondition = "debug";
    private const string ReleaseCondition = "release";

    // The built-in Conditions (SPEC 19.2.1; os and arch by the triple's IMPL 20.2.1 families), one row per name: Prepare builds them
    // from the target and the Debug setting, and checks each compile-time setting against their names, which no target changes. A string
    // Condition lists its values, which no target changes either.
    private static readonly (string Name, Func<TargetTriple, IrTarget, bool, BasicValue> Value, IReadOnlyList<string>? Listed)[] Conditions =
    [
        ("os", static (triple, _, _) => new(triple.OsFamily), TargetTriple.OsValues),
        ("arch", static (triple, _, _) => new(triple.ArchFamily), TargetTriple.ArchValues),
        ("windows", static (triple, _, _) => new(triple.OsFamily == "windows"), null),
        ("linux", static (triple, _, _) => new(triple.OsFamily == "linux"), null),
        ("macos", static (triple, _, _) => new(triple.OsFamily == "macos"), null),
        ("pointerWidth", static (_, target, _) => new(target.PointerWidth), null),
        (DebugCondition, static (_, _, debug) => new(debug), null),
        (ReleaseCondition, static (_, _, debug) => new(!debug), null),
    ];

    // The Kimi library's Conditions in a compilation without a target (the Tatara plan's F1 (a), B7b6): windows-x64's built-in Conditions
    // under the default preparation (Debug off, as KimiLibrary.Of's freeze), SPEC 22 ¶1's validity basis, as DECISIONS BU-130 derives the
    // target-less width from the profile's target. Only the library's Kotonoha reads them: its declarations are selected by Conditions
    // (Kimi.Windows where `windows` holds), and only tests, benchmarks and the library store's TargetTriple.Invalid key make a compilation
    // without a target (every product path prepares one before any Binding, Project.CheckFrontEnd), so this never decides a user
    // program's validity; a program source keeps the compilation's own Conditions (none: its Condition Names stay unknown).
    private static readonly IReadOnlyDictionary<string, BasicValue> TargetlessLibraryConditions = LibraryConditions(TargetProfile.Windows.Target)!;

    /// <summary>Gets the version and deterministic module identity of this compiler build.</summary>
    public static string CompilerVersion { get; } =
        $"{CompilerRelease.Version} ({typeof(Compilation).Module.ModuleVersionId:D})";

    #region FieldAndProperty

    /// <summary>Gets the owning compiler service, which renders finalized diagnostics.</summary>
    public Kimigayo Kimigayo { get; }

    /// <summary>Gets the diagnostic owner of this compilation's check request (SPEC 23.1).</summary>
    public DiagnosticOwner Diagnostics { get; }

    /// <summary>
    /// Gets the project being compiled.
    /// </summary>
    public Project Project { get; }

    /// <summary>Gets or sets a value indicating whether subsequent parses collect optional documentation. Disabled by default.</summary>
    public bool CollectDocumentation { get; set; }

    /// <summary>Gets or sets a value indicating whether the primary project's test declarations are checked. Changing mode revokes prior analysis.</summary>
    public bool IsTestBuild
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                this.InvalidateSourceAnalysis();
            }
        }
    }

    /// <summary>
    /// Gets the parsed target triple.
    /// </summary>
    public TargetTriple TargetTriple { get; private set; } = TargetTriple.Invalid;

    /// <summary>
    /// Gets the intermediate-representation target configuration.
    /// </summary>
    public IrTarget IrTarget { get; private set; } = IrTarget.Invalid;

    /// <summary>
    /// Gets the primary source unit for the project.
    /// </summary>
    public Kotonoha Kotonoha { get; }

    /// <summary>
    /// Gets the variables available to conditional compilation, with ordinal case-sensitive name lookup. Preparation sets them, or, for a text that is read alone
    /// under the values of its module (<see cref="WrittenDeclarations.Excluded"/>), who makes the compilation.
    /// </summary>
    public IReadOnlyDictionary<string, BasicValue> Variables { get; internal set; } =
        ReadOnlyDictionary<string, BasicValue>.Empty;

    /// <summary>Gets the inputs recorded on successful preparation, or null when preparation failed.</summary>
    public CompilationBuildMetadata? BuildMetadata { get; private set; }

    private readonly UInt32Hashtable<Kotonoha> kotonohaIdToKotonoha = new();

    // Identifier text repeats heavily across a compilation; sharing one string per spelling
    // keeps the syntax tree small. The table is thread-safe for concurrent parsing.
    private readonly IdentifierTable identifiers = new();

    private bool hasParsedSource;
    private bool namesDebug;
    private Binding? binding;

    // The compilation's library (PLAN G949 Stage 2 U3; DECISIONS R8-M55): the one given before its Binding (UseLibrary: the
    // freeze compilation's own, made by KimiLibrary.Unfrozen; a test's library frozen through the seam), else, when the Binding is made,
    // the process's library for its target (KimiLibrary.Of, the key's one reader); fixed when the Binding is made. The default is the
    // input's definition, not a fallback: a late or second UseLibrary refuses, and so does Prepare once the Binding exists (B4).
    private KimiLibrary? library;

    /// <summary>Gets reusable semantic analysis storage for this compilation.</summary>
    public Binding Binding => this.binding ?? this.MakeBinding();

    /// <summary>Gets this compilation's compiler-owned Kimi requirement identities.</summary>
    public KimiLibrary Library => this.Binding.Library;

    /// <summary>Gives this compilation its library before its Binding is made (PLAN G949 Stage 2 U3): the freeze compilation's own
    /// (<see cref="KimiLibrary.Unfrozen"/>) or a library frozen through the seam.</summary>
    /// <param name="library">The library, made for this compilation's target.</param>
    /// <exception cref="InvalidOperationException">The Binding exists or a library was given (InternalInvariant).</exception>
    internal void UseLibrary(KimiLibrary library)
    {
        if (this.binding is not null || this.library is not null)
        {
            throw new InvalidOperationException("A compilation's library is given once, before its Binding is made (InternalInvariant; PLAN G949 Stage 2 U3).");
        }

        this.library = library;
    }

    /// <summary>Reads a detached library's data into this compilation (PLAN G949 Stage 2 U3; design R2.2): the one reader of a library's
    /// detached data, called once where the Binding is made over a library given frozen or refused (MakeBinding); Binding reads none. It
    /// registers the library module's syntax list read-only in this compilation's owner, each record renumbered into its source table
    /// (<see cref="DiagnosticOwner.AddLibrary"/>), and keeps the library's documentation failures and hover anchors for the composed
    /// readers (Compilation.Hover.cs). A compilation that made its library reads its own data instead.</summary>
    /// <param name="library">The library, frozen or refused, so detached.</param>
    internal void ReadLibrary(KimiLibrary library)
    {
        this.Diagnostics.AddLibrary(library.Kotonoha, library.SyntaxRecords);
        this.ReadHoverData(library);
    }

    /// <summary>Gets a value indicating whether a Condition of a parsed source, a dependency's too, was answered <c>debug</c> or <c>release</c>
    /// (SPEC 19.2.1); null where nothing was parsed.</summary>
    internal bool? ReadsDebug => this.hasParsedSource ? this.namesDebug : null;

    /// <summary>Gets or sets the record that the parser keeps of the written declarations, or null, as in every check: only
    /// <see cref="WrittenDeclarations.Of(Kotonoha, SourceDocument)"/> asks for one.</summary>
    internal WrittenDeclarations? Declarations { get; set; }

    /// <summary>Gets the process's current directory, captured once before the root module is created: the base of a project
    /// without a directory (<see cref="Kotonoha.Base"/>), so a later change of the process's directory renames nothing.</summary>
    internal string CurrentDirectory { get; } = Directory.GetCurrentDirectory();

    internal Testing.TestCatalog Tests => field ??= new();

    private SourceLocationTable? locations;

    /// <summary>Gets the runtime location texts of this compilation's syntax (SPEC 22.5.1), which code generation reads.</summary>
    internal SourceLocationTable Locations => this.locations ??= new(this);

    private Layout? layout;

    /// <summary>Gets the storage layout of this compilation's closed Types (IMPL 21.1), which the collector and code generation read.</summary>
    internal Layout Layout => this.layout ??= new(this.Types);

    /// <summary>Gets the facts Binding publishes to Hover, the LSP and tests.</summary>
    internal SemanticQuery Semantics => this.Binding.Semantics;

    /// <summary>Gets the Type context: interned Types and substitutions, which the MIR builder reads without Binding.</summary>
    internal TyCtxt Types => this.Binding.Types;

    #endregion

    /// <summary>
    /// Creates a compilation with an empty test project.
    /// </summary>
    /// <param name="useConsoleService">
    /// <see langword="true"/> to use <see cref="ConsoleService"/>;
    /// otherwise, use <see cref="EmptyConsoleService"/>.
    /// </param>
    /// <returns>A compilation configured for tests.</returns>
    public static Compilation CreateForTest(bool useConsoleService = false)
    {
        IConsoleService consoleService = useConsoleService ? new ConsoleService() : new EmptyConsoleService();
        var kimigayo = new Kimigayo(consoleService);
        var project = new Project(kimigayo);
        var compilation = new Compilation(kimigayo, project);

        return compilation;
    }

    // IMPL 20.2.2: a LangVersion, when present, names a supported version; the one predicate of a project's effective version (Prepare)
    // and a solution's own (Solution.ReadFile). This revision supports only the current version.
    internal static bool IsSupportedLanguageVersion(string version) => version == CurrentLanguageVersion;

    /// <summary>
    /// Initializes a new instance of the <see cref="Compilation"/> class.
    /// </summary>
    /// <param name="kimigayo">The owning compiler service.</param>
    /// <param name="project">The project to compile.</param>
    /// <param name="diagnostics">The diagnostic owner of the check request, or <see langword="null"/> for a new one.</param>
    public Compilation(Kimigayo kimigayo, Project project, DiagnosticOwner? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(kimigayo);
        ArgumentNullException.ThrowIfNull(project);

        this.Kimigayo = kimigayo;
        this.Diagnostics = diagnostics ?? new();
        this.Project = project;
        this.Kotonoha = new(this, this.Project.Name, string.Empty);
        this.SourceModules = [this.Kotonoha];
        this.kotonohaIdToKotonoha.AddOrUpdate(this.Kotonoha.Id, this.Kotonoha);
    }

    /// <summary>
    /// Returns the shared string instance for identifier text, creating it on first use.
    /// </summary>
    /// <param name="text">The identifier text.</param>
    /// <returns>A string equal to <paramref name="text"/> shared across this compilation.</returns>
    public string Intern(ReadOnlySpan<char> text)
        => this.identifiers.Intern(text);

    /// <summary>
    /// Configures the compilation for a target triple.
    /// </summary>
    /// <param name="target">The target triple text.</param>
    /// <returns>
    /// <see langword="true"/> when the language version and settings are supported and the target has an IR target (a pointer width);
    /// otherwise, <see langword="false"/> and the target state is reset to invalid.
    /// </returns>
    /// <remarks>
    /// Successful preparation rebuilds the <c>os</c>, <c>windows</c>, <c>linux</c>,
    /// <c>macos</c>, <c>arch</c>, <c>pointerWidth</c>, <c>debug</c>, <c>release</c>, and Project settings.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="target"/> is empty or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Source parsing has already started in this compilation.</exception>
    public bool Prepare(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        this.EnsureNoBinding();
        if (this.hasParsedSource)
        {
            throw new InvalidOperationException("Create a new Compilation to change inputs after parsing source.");
        }

        this.Variables = ReadOnlyDictionary<string, BasicValue>.Empty;
        this.TargetTriple = TargetTriple.Invalid;
        this.IrTarget = IrTarget.Invalid;
        this.BuildMetadata = null;
        // SPEC 23.1.2: each failure is its own record. The configuration, the graph, the language version, the target and each
        // compile-time setting (checked against the fixed Condition names) are independent; an unsupported target leaves out its Conditions.
        var invalid = DependencyConfiguration.Validate(this.Project.ProjectFile);
        for (var i = 0; i < invalid.Count; i++)
        {
            this.Diagnostics.Report(DiagnosticPartition.Input, DiagnosticCode.InvalidDependencyConfiguration_Kd, this.Project.Input, note: invalid[i]);
        }

        var failed = invalid.Count != 0;
        if (!failed && this.Project.ProjectFile.Dependencies.Count != 0 && this.dependencyGraph is null)
        {
            this.Diagnostics.Report(DiagnosticPartition.Input, DiagnosticCode.UnresolvedDependencyGraph_Kd, this.Project.Input);
            failed = true;
        }

        var languageVersion = this.Project.LanguageVersion;
        if (!IsSupportedLanguageVersion(languageVersion))
        {
            this.Diagnostics.Report(DiagnosticPartition.Input, DiagnosticCode.UnsupportedLanguageVersion_Kd, this.Project.Input, languageVersion, CurrentLanguageVersion);
            failed = true;
        }

        List<(string Name, BasicValue Value)>? settings = null;
        foreach (var (name, setting) in this.Project.ProjectFile.CompileTimeSettings)
        {
            if (this.TryGetSetting(this.Project.Input, name, setting, out var value))
            {
                (settings ??= []).Add((name, value));
            }
            else
            {
                failed = true;
            }
        }

        var targetTriple = TargetTriple.Parse(target);
        var irTarget = IrTarget.Create(targetTriple);
        if (irTarget.PointerWidth == 0)
        {
            this.Diagnostics.Report(DiagnosticPartition.Input, DiagnosticCode.UnsupportedTarget_Kd, this.Project.Input, target);
            failed = true;
        }

        if (!failed)
        {
            // Rebuild target-dependent conditional compilation variables.
            var debug = this.Project.KimiOptions.Debug;
            var variables = BuiltInConditions(targetTriple, irTarget, debug);
            for (var i = 0; i < (settings?.Count ?? 0); i++)
            {
                variables.Add(settings![i].Name, settings[i].Value);
            }

            this.TargetTriple = targetTriple;
            this.IrTarget = irTarget;
            this.Variables = new ReadOnlyDictionary<string, BasicValue>(variables);
            this.BuildMetadata = new(target, debug, languageVersion, CompilerVersion, this.Variables);
        }

        // The graph's checks read its modules' configurations and its shape, never the root's target, language version or settings, so
        // they follow the root's failures (SPEC 23.1.2). A configuration failure leaves them out: they read the root's configuration, and
        // a resolved graph never holds a failed one (DependencyResolver validates every module's).
        return invalid.Count == 0 && this.PrepareModules(failed);
    }

    /// <summary>
    /// Attempts to find a source unit by its identifier.
    /// </summary>
    /// <param name="kotonohaId">The source unit identifier.</param>
    /// <param name="kotonoha">The matching source unit, if found.</param>
    /// <returns><see langword="true"/> when a matching source unit is found.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetKotonoha(uint kotonohaId, [MaybeNullWhen(false)] out Kotonoha kotonoha)
    {
        return this.kotonohaIdToKotonoha.TryGetValue(kotonohaId, out kotonoha);
    }

    /// <summary>Runs final Binding and Bound checking for the complete selected source.</summary>
    /// <returns>The final Binding summary; incomplete semantics never certify success.</returns>
    public BindingResult Bind()
    {
        // No Mod execution exists yet, so there is no reader or mutation between provisional
        // and final Binding. The final pass resets every semantic field; do not run it twice.
        // When Mods are implemented, bind provisionally before their queries and after append,
        // then run this final pass over the complete selected declaration set (SPEC 20).
        return this.Binding.Bind(BindingMode.Final);
    }

    // The values SPEC 19.2.1 lists for a built-in string Condition; null for any other Name.
    internal static IReadOnlyList<string>? ListedValues(string name)
        => Array.Find(Conditions, x => x.Name == name).Listed;

    /// <summary>Gives the values of the library's Conditions for a target, as its freeze has them (<see cref="KimiLibrary.Of"/>): without <c>Debug</c> and without a setting.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The values; null for a target that the compiler does not support.</returns>
    internal static IReadOnlyDictionary<string, BasicValue>? LibraryConditions(string target)
    {
        var triple = TargetTriple.Parse(target);
        var irTarget = IrTarget.Create(triple);
        return irTarget.PointerWidth == 0 ? null : BuiltInConditions(triple, irTarget, debug: false);
    }

    internal bool TryGetIdentifier(ReadOnlySpan<char> text, [NotNullWhen(true)] out string? identifier)
        => this.identifiers.TryGetIdentifier(text, out identifier);

    internal void InvalidateSourceAnalysis()
    {
        this.Diagnostics.InvalidateSemantics();
        this.binding?.Invalidate();
        this.InvalidateMir();
        this.locations?.Clear();
        this.layout?.Clear();
        foreach (var module in this.SourceModules)
        {
            module.ForgetNames();
        }
    }

    /// <summary>Records a syntax edit. Every edit revokes the edited parent's row (<see cref="HirTables.Revoke"/>) and the whole
    /// source analysis, since Types, Origins, effects and certificates published by one declaration are used everywhere, and
    /// renumbers the edited module at the next Bind; only Binding's own normalization of the syntax it is binding is not an
    /// edit.</summary>
    /// <param name="parent">The node whose children changed.</param>
    internal void NoteSyntaxEdit(Koto parent)
    {
        if (this.binding is { IsRunning: true })
        {
            return;
        }

        HirTables.Revoke(parent);

        // Structural ownership, established on attachment, decides which source analysis and numbering an edit revokes.
        parent.Kotonoha.Syntax.Edit();
        this.InvalidateSourceAnalysis();
    }

    internal void BeginSourceParsing(Kotonoha module)
    {
        this.hasParsedSource = true;
        module.Syntax.Edit();
        this.InvalidateSourceAnalysis();
    }

    /// <summary>Gets the values of a module's Conditions: its own settings with the target's built-in ones (SPEC 19.2).</summary>
    /// <param name="module">The module.</param>
    /// <returns>The values; none where preparation failed before it had them. A text that is read alone has those that it is given (<see cref="Declarations"/>).</returns>
    internal IReadOnlyDictionary<string, BasicValue> ConditionsOf(Kotonoha module)
        => this.moduleVariables?.GetValueOrDefault(module) ??
            (module.Syntax.IsLibrary && this.TargetTriple == TargetTriple.Invalid && this.Declarations is null ? TargetlessLibraryConditions : this.Variables);

    internal bool TryResolveValue(IdentifierNameKoto koto, out BasicValue basicValue)
    {
        if (!this.ConditionsOf(koto.CodeContext.Kotonoha).TryGetValue(koto.IdentifierName, out basicValue))
        {
            return false;
        }

        if (koto.IdentifierName is DebugCondition or ReleaseCondition)
        {
            this.namesDebug = true; // Written, never cleared: sources may be parsed at once.
        }

        return true;
    }

    // The built-in Conditions of a target and a Debug setting, one value per row of the one table.
    private static Dictionary<string, BasicValue> BuiltInConditions(TargetTriple triple, IrTarget target, bool debug)
    {
        var variables = new Dictionary<string, BasicValue>(StringComparer.Ordinal);
        foreach (var (name, value, _) in Conditions)
        {
            variables.Add(name, value(triple, target, debug));
        }

        return variables;
    }

    private static bool IsCondition(string name)
        => Array.Exists(Conditions, x => x.Name == name);

    // IMPL 20.2.1: a module's CompileTimeSettings entry is an identifier that reuses no built-in Condition Name, with one value. The
    // Names are fixed (SPEC 19.2.1), so the rule reads no target; the root's and each dependency's entries follow it, each failure its
    // own record, the root's at the unit's input and a dependency's at its project file (SPEC 23.1.2).
    private bool TryGetSetting(string? path, string name, CompileTimeSetting setting, out BasicValue value)
    {
        if (this.TryGetIdentifier(name, out _) && TokenHelper.GetKeywordOrIdentifierKind(name).IsIdentifierOrContextualKeyword() &&
            !IsCondition(name) && setting.TryGetValue(out value))
        {
            return true;
        }

        this.Diagnostics.Report(DiagnosticPartition.Input, DiagnosticCode.InvalidCompileTimeSetting_Kd, path, name);
        value = default;
        return false;
    }

    // B4 (PLAN G949 Stage 2 U3): a compilation's library is fixed when its Binding is made, so Prepare after it is a broken contract,
    // refused before any input changes.
    private void EnsureNoBinding()
    {
        if (this.binding is not null)
        {
            throw new InvalidOperationException("Prepare after the Binding is made: the compilation's library is fixed with its Binding (InternalInvariant; PLAN G949 Stage 2 U3).");
        }
    }

    // The Binding's construction (PLAN G949 Stage 2 U3): over the library given, else the process's for this compilation's target;
    // a library given frozen or refused is detached, so this compilation reads its detached data (ReadLibrary), once.
    private Binding MakeBinding()
    {
        var library = this.library ??= KimiLibrary.Of(this.TargetTriple);
        var binding = new Binding(this, library);
        if (library.Frozen || library.Layer.Refusal is not null)
        {
            this.ReadLibrary(library);
        }

        return this.binding = binding;
    }
}
