// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public partial class Compilation
{
    internal static readonly string[] RequiredAliases = ["Kimi"];
    private DependencyPartition? dependencyGraph;
    private Dictionary<Kotonoha, IReadOnlyDictionary<string, BasicValue>>? moduleVariables;
    private Dictionary<Kotonoha, Dictionary<string, Kotonoha>>? moduleReferences;
    private Dictionary<Kotonoha, string[]>? moduleAliases;
    private Dictionary<Kotonoha, ProjectFile>? moduleConfigurations;
    private Dictionary<Kotonoha, DefaultAlias[]>? defaultAliasRows;
    private string[] rootAliases = RequiredAliases;

    /// <summary>Gets the source modules by ordinal. A prepared Compilation may have none (<see cref="AnalyzesNoModule"/>): R5-M25's
    /// <c>SourceModules[0]</c> is <c>Compilation.Kotonoha</c> only when AnalyzesNoModule is false, and <c>Compilation.Check()</c>
    /// never runs on a Compilation without a source module.</summary>
    internal Kotonoha[] SourceModules { get; private set; }

    /// <summary>Gets a value indicating whether a successful preparation established no source module, the one outcome of a refusal
    /// that leaves nothing to analyze (IMPL 21.3.2: the module count's). The configuration is checked; the sources, which the resolver
    /// has read, are neither established nor parsed, and no phase runs: the check is Completed, rejected by the refusal's Error
    /// (SPEC 23.2.2), and no fact of a parsed source exists.</summary>
    internal bool AnalyzesNoModule => this.SourceModules.Length == 0;

    /// <summary>Gets a value indicating whether a source module holds a directive outside excluded syntax that could not complete its
    /// selection because a Condition is an Error only through parts the syntax depth limit cut (<see cref="Kotonoha.RestingSelection"/>;
    /// IMPL 21.3.2): no semantic check is analyzed (<see cref="Check"/>), its source checks run, and the result is Completed, rejected by
    /// the cut's NestingLimit_Kd (SPEC 23.2.2).</summary>
    internal bool RestsOnSelection => Array.Exists(this.SourceModules, static m => m.RestingSelection is not null);

    // A module's effective default-alias paths (SPEC 18.2.3): the required paths and the configured additions, each without a leading
    // `::`, in ordinal order. A module adding no other path gets the RequiredAliases instance itself (never a copy), the key by which
    // DefaultAliases returns the library's rows; a caller never writes the result.
    internal static string[] EffectiveAliases(string[] additions)
    {
        if (additions.Length == 0)
        {
            return RequiredAliases;
        }

        var paths = new HashSet<string>(RequiredAliases, StringComparer.Ordinal);
        foreach (var path in additions)
        {
            paths.Add(path.StartsWith("::", StringComparison.Ordinal) ? path[2..] : path);
        }

        return paths.Count == RequiredAliases.Length ? RequiredAliases : paths.Order(StringComparer.Ordinal).ToArray();
    }

    // A configured path read by the Type production (F.5; the alias target's, GroupKoto) in a configuration document of its module, as
    // KimiLibrary.CreateAbort forms its built-in syntax, and declared as the opening alias the configuration states (SPEC 18.2.3), so its
    // lookup row is an alias target's (UseRow: Qualifier). The document is named by its configuration file and entry and its text is
    // the path (F's ruling N1-9 (1)), so a record in it is located like any source's. A path that does not read whole is reported by
    // the parse in that document, as a source alias's target is (GroupKoto), and gives no alias (N1-9 (4)): null. The loader refused an
    // empty path; the effective path has no leading `::`. The result is the alias, whose TargetSyntax is the path's node.
    internal static AliasKoto? ParseConfiguredPath(Kotonoha module, string configuration, string path)
    {
        var source = new SourceDocument($"{configuration}#Alias[{path}]", path);
        _ = module.LogicalName(source);
        var context = new CodeContext(module, sourceDocument: source);
        var tokenizer = new Tokenizer(context.DiagnosticCollection, source);
        try
        {
            tokenizer.ReadAll();
            var reader = new TokenReader(context, ref tokenizer);
            var target = Parser.ParseType(ref reader, Parser.TypeContext.AnnotatedType);
            if (target is ErrorKoto || context.RecoveryCause(target) is not null)
            {
                return null;
            }

            var whole = !reader.CanRead || reader.CurrentTokenKind is TokenKind.Separator or TokenKind.EndBlock;
            reader.ExpectLineEnd();
            if (!whole)
            {
                return null;
            }

            return new AliasKoto(ref reader, target, null, target.Span);
        }
        finally
        {
            tokenizer.Dispose();
        }
    }

    internal bool Prepare(string target, DependencyPartition graph)
    {
        this.EnsureNoBinding();
        if (this.hasParsedSource)
        {
            throw new InvalidOperationException("Create a new Compilation to change inputs after parsing source.");
        }

        // An unresolved graph's failures are its resolver's caller's records (IMPL 20.5); the root's checks read no graph and still run
        // (SPEC 23.1.2), and the graph's, which read it, are left out.
        if (graph.IsResolved && (graph.Nodes.Length == 0 || !ReferenceEquals(graph.Nodes[0].Input.Configuration, this.Project.ProjectFile)))
        {
            throw new ArgumentException("Compilation requires the graph's root configuration to be its project's.", nameof(graph));
        }

        this.dependencyGraph = graph;
        return this.Prepare(target);
    }

    // The module set this compilation binds (PLAN G949 Stage 2 U3-1; the Front's U0b-6 N2), its one owner: the source modules by ordinal,
    // then its library's module (SyntaxTable.LibraryModule). Binding's readers outside a pass walk it (Binding.Modules), hover reads its
    // documents, HoldsModule tests it and ModuleOf resolves a reference in it; the program pass binds the source modules alone.
    internal (Kotonoha[] Sources, Kotonoha Library) BoundModules => (this.SourceModules, this.Library.Kotonoha);

    // The module of the set that a reference names: the library's for SyntaxTable.LibraryModule, else the source module of its ordinal.
    internal Kotonoha ModuleOf(SourceRef source)
    {
        var (sources, library) = this.BoundModules;
        return source.IsLibrary ? library : sources[source.Module];
    }

    // Whether a module is in the set. Binding.GetDocumentation documents only a declaration of such a module.
    internal bool HoldsModule(Kotonoha module)
    {
        var (sources, library) = this.BoundModules;
        return ReferenceEquals(module, library) || Array.IndexOf(sources, module) >= 0;
    }

    internal Kotonoha? FindReference(Kotonoha module, string name)
        => this.moduleReferences?.GetValueOrDefault(module)?.GetValueOrDefault(name);

    internal Dictionary<string, Kotonoha>? References(Kotonoha module)
        => this.moduleReferences?.GetValueOrDefault(module);

    internal ProjectFile? Configuration(Kotonoha module)
        => ReferenceEquals(module, this.Kotonoha) ? this.Project.ProjectFile : this.moduleConfigurations?.GetValueOrDefault(module);

    // A module's configured default aliases (SPEC 18.2.3). A required path's row is the library's (KimiLibrary.DefaultAliases, the owner's
    // O-511 (a), PLAN G1320): the same alias in every module, which cannot fail, made and evaluated in the library's pass before its table
    // freezes, so a module adding no path reads the library's rows and no Compilation parses or evaluates a required path again. Each path
    // a module adds is parsed once for the Compilation (F's ruling N1-4 (1), (2)): the configuration owner reads it by the Type production
    // in a configuration document of the module, as KimiLibrary forms its built-in syntax; the node lives for the Compilation and
    // Binding's index walk resets its rows each pass. A path the parse refused has no row (N1-9 (4)).
    internal DefaultAlias[] DefaultAliases(Kotonoha module)
    {
        var root = ReferenceEquals(module, this.Kotonoha);
        var paths = ReferenceEquals(module, this.Library.Kotonoha) ? RequiredAliases : root ? this.rootAliases : this.moduleAliases?.GetValueOrDefault(module) ?? RequiredAliases;
        if (ReferenceEquals(paths, RequiredAliases))
        {
            return this.Library.DefaultAliases;
        }

        var rows = this.defaultAliasRows ??= new();
        if (!rows.TryGetValue(module, out var parsed))
        {
            var configuration = root ? this.Project.FilePath ?? this.Project.Name : module.Url;
            var list = new List<DefaultAlias>(paths.Length);
            foreach (var path in paths)
            {
                if (Array.IndexOf(RequiredAliases, path) is var required and >= 0)
                {
                    list.Add(this.Library.DefaultAliases[required]);
                }
                else if (ParseConfiguredPath(module, configuration, path) is { } alias)
                {
                    list.Add(new(path, alias));
                }
            }

            parsed = list.ToArray();
            rows.Add(module, parsed);
        }

        return parsed;
    }

    // failed is the root's verdict. The graph's checks below read no root fact it rests on, so they run after a root failure, each
    // failure its own record (SPEC 23.1.2); the modules are established only when no check failed. A module's variables start from the
    // root's, empty after a root failure, and then stay unused.
    private bool PrepareModules(bool failed)
    {
        this.rootAliases = EffectiveAliases(this.Project.ProjectFile.Alias);
        if (this.dependencyGraph is not { } graph)
        {
            return !failed;
        }

        if (!graph.IsResolved)
        {
            return false;
        }

        var modules = new Kotonoha[graph.Nodes.Length];
        var identities = new Dictionary<string, Kotonoha>(modules.Length, StringComparer.Ordinal);
        this.moduleReferences = new(modules.Length);
        this.moduleVariables = new(modules.Length);
        this.moduleAliases = new(modules.Length);
        this.moduleConfigurations = new(modules.Length);
        for (var i = 0; i < modules.Length; i++)
        {
            var node = graph.Nodes[i];
            var module = i == 0 ? this.Kotonoha : new Kotonoha(this, node.Key, node.Input.Path);
            this.Diagnostics.InvalidateSyntax(module);
            modules[i] = module;
            identities.Add(node.Key, module);
            this.moduleAliases.Add(module, EffectiveAliases(node.Input.Configuration.Alias));
            this.moduleConfigurations.Add(module, node.Input.Configuration);
            if (i == 0)
            {
                continue;
            }

            var variables = new Dictionary<string, BasicValue>(this.Variables, StringComparer.Ordinal);
            foreach (var name in this.Project.ProjectFile.CompileTimeSettings.Keys)
            {
                variables.Remove(name);
            }

            foreach (var (name, setting) in node.Input.Configuration.CompileTimeSettings)
            {
                if (this.TryGetSetting(node.Input.Path, name, setting, out var value))
                {
                    variables.Add(name, value);
                }
                else
                {
                    failed = true;
                }
            }

            this.moduleVariables.Add(module, variables);
        }

        // SPEC 23.1.2: each dependency setting and each supply failure of the graph is its own record, at its module's project file.
        List<(int Module, string Note)>? supplies = null;
        NativeConfiguration.ValidateGraphSupplies(graph.Nodes, ref supplies);
        for (var i = 0; i < (supplies?.Count ?? 0); i++)
        {
            var (module, note) = supplies![i];
            this.Diagnostics.Report(DiagnosticPartition.Input, DiagnosticCode.InvalidDependencyConfiguration_Kd, graph.Nodes[module].Input.Path, note: note);
            failed = true;
        }

        // IMPL A.4, 21.3.2: a module's ordinal is below SyntaxTable.LibraryModule, so a graph of more modules is refused here, before
        // any ordinal is narrowed: one Resource record at the root project file, and no source module is established (AnalyzesNoModule).
        // The module Kotonohas and per-module dictionaries built above stay, unused, until the Compilation is released.
        if (modules.Length > SyntaxTable.LibraryModule)
        {
            this.Diagnostics.Report(
                DiagnosticPartition.Input, DiagnosticCode.ModuleCountLimit_Kd, this.Project.FilePath, (long)modules.Length, (long)SyntaxTable.LibraryModule);
            modules = [];
        }

        if (failed)
        {
            return false;
        }

        for (var i = 0; i < modules.Length; i++)
        {
            var references = new Dictionary<string, Kotonoha>(graph.Nodes[i].Edges.Count, StringComparer.Ordinal);
            foreach (var (name, key) in graph.Nodes[i].Edges)
            {
                references.Add(name, identities[key]);
            }

            this.moduleReferences.Add(modules[i], references);
        }

        this.SourceModules = modules;
        return true;
    }

    /// <summary>A module's configured default alias (SPEC 18.2.3, IMPL 20.2): its effective path and the opening alias that path declares,
    /// read once by the Type production in a configuration document of the module (F's rulings N1-4 (1), N1-15 C5), which Binding indexes
    /// and evaluates as a source alias.</summary>
    internal readonly record struct DefaultAlias(string Path, AliasKoto Alias);
}
