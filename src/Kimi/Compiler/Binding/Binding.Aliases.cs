// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Resolves source aliases and configured default aliases (the opening aliases a configuration declares) to their container scopes
// and environments, and rebuilds that state for each Binding pass.
// Inputs are source-local alias declarations; outputs are the selected containers and named/open alias lookup entries.
// Alias targets never resolve through another alias. Ordinary lookup owns which imported candidate a use selects.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<AliasKoto> aliases = new();
    private readonly AliasTargetRows aliasTargets;
    private readonly Dictionary<(SourceDocument Document, string Name), AliasImport> namedAliases = new();
    private readonly Dictionary<(SourceDocument Document, string Name), AliasKoto> formedAliases = new(); // The first alias of a name that gives a Type (FormAliases).
    private readonly List<AliasKoto> aliasWarnings = new();
    private readonly ImportedContainerRows importedContainers;
    private Dictionary<SourceDocument, List<AliasImport>> aliasesByDocument; // The running pass's part's (PassPart.AliasesByDocument).
    private ImportedOriginVisitor? importedOriginVisitor;

    // A pass-local selected import: the alias, whose target is found, and the Origin that its target writes. Its environment (SPEC 9.7.1,
    // 18.2.1; F's ruling N1-5 (2)) is the alias's formed Type where that binds Type or Origin arguments, its outer chain's included (Binds);
    // a target that binds none carries no environment, so two opened targets binding nothing never differ, and no use records one.
    // Imports of one declaration merge (MergeWitness), the first actual witness first; ResetAliases clears every consumer before the
    // next pass or source invalidation. Normalized Type identity carries no syntax.
    internal readonly record struct AliasImport(AliasKoto? Declaration, Koto? WrittenOrigin, ImportWitness? Others = null);

    // One more import that gave a use's declaration in its stage (SPEC 9.5.1).
    internal sealed record ImportWitness(AliasKoto Alias, ImportWitness? Next);

    // An alias's target: found by its names (AliasTarget; null once Found where they select none) and the state of its formation (AliasType).
    internal readonly record struct AliasTargetRow(bool Found, BindingSymbol? Target, DeclState Formation);

    private static AliasImport ImportOf(AliasKoto alias) => new(alias, Parser.WrittenOrigin(alias.TargetSyntax));

    private void ResetAliases()
    {
        foreach (var list in this.aliasesByDocument.Values)
        {
            list.Clear();
        }

        this.namedAliases.Clear();
        this.formedAliases.Clear();
        this.aliasWarnings.Clear();
    }

    // Every target is found before one is formed (SPEC 18.2.1): a length of a target may name what another alias opens.
    private void PrepareAliases()
    {
        foreach (var alias in this.aliases)
        {
            if (alias.CodeContext.SourceDocument is not { } document)
            {
                continue;
            }

            var import = ImportOf(alias);
            if (alias.Name is null)
            {
                if (!this.aliasesByDocument.TryGetValue(document, out var list))
                {
                    list = new();
                    this.aliasesByDocument.Add(document, list);
                }

                list.Add(import);
            }
            else if (this.AliasTarget(alias) is not null)
            {
                if (this.namedAliases.TryGetValue((document, alias.Name), out var first))
                {
                    this.namedAliases[(document, alias.Name)] = this.MergeWitness(first, import);
                }
                else
                {
                    this.namedAliases.Add((document, alias.Name), import);
                }
            }
        }

        // Reloaded documents must not retain obsolete alias syntax indefinitely.
        foreach (var entry in this.aliasesByDocument)
        {
            if (entry.Value.Count == 0)
            {
                this.aliasesByDocument.Remove(entry.Key);
            }
        }
    }

    // Every target that no use has formed; a later target of one name is a duplicate where it names another Type than the first that gives one:
    // an alias that gives none has its own record, and no other is compared with it.
    private void FormAliases()
    {
        foreach (var alias in this.aliases)
        {
            if (this.AliasType(alias) is { } type && alias.Name is { } name && alias.CodeContext.SourceDocument is { } document &&
                !this.formedAliases.TryAdd((document, name), alias) && this.formedAliases[(document, name)] is var first && !ReferenceEquals(this.AliasType(first), type))
            {
                this.FailDuplicate(first, alias, true);
            }
        }
    }

    private void CompleteAliasWarnings()
    {
        foreach (var alias in this.aliases)
        {
            if (alias.Name is not { } name || HirTables.State(alias) != BindingState.Resolved)
            {
                continue;
            }

            var root = this.ModuleScope(alias);
            var found = false;
            var same = false;
            for (var candidate = root.Types.GetValueOrDefault(name); candidate is not null; candidate = candidate.Next)
            {
                if (!this.Accessible(candidate, root))
                {
                    continue;
                }

                found = true;
                same |= ReferenceEquals(candidate, HirTables.Symbol(alias));
            }

            if (!found && this.ModuleReference(alias, name) is { } reference)
            {
                found = true;
                same = ReferenceEquals(reference, HirTables.Symbol(alias));
            }

            if (found && !same)
            {
                this.aliasWarnings.Add(alias);
            }
        }
    }

    // The scope in which an alias's target resolves: the one that the alias stands in, its module's root for an opening alias (SPEC 18.2.1)
    // and for one that a configuration declares, which stands in no tree (Compilation.ParseConfiguredPath).
    private BindingScope TargetScope(AliasKoto alias) => alias.Parent is { } container ? this.scopes[container] : this.ModuleScope(alias);

    // An alias's target found (SPEC 18.2.1): the container that its names alone select, whatever its formation gives. It publishes nothing.
    // A configured default alias (SPEC 18.2.3; F's rulings N1-4, N1-7 (5)) is an alias of its module (IndexConfiguredPaths), so its target,
    // its records and its import are found and formed as a source alias's; a required path's is the library's (Compilation.DefaultAliases;
    // the owner's O-511 (a)), read here from the library's pass.
    private BindingSymbol? AliasTarget(AliasKoto alias)
    {
        var row = this.aliasTargets[alias];
        if (!row.Found)
        {
            var target = this.ProbePath(alias.TargetSyntax, this.TargetScope(alias), UseRow(alias.TargetSyntax), 0).Symbol;
            row = row with { Found = true, Target = target?.Declaration is DeclarationContainerKoto && (alias.Name is null || target.Declaration is GroupKoto) ? target : null };
            this.aliasTargets[alias] = row;
        }

        return row.Target;
    }

    private BindingScope? AliasScope(AliasKoto alias) => this.AliasTarget(alias) is { } target ? this.scopes[target.Declaration] : null;

    // Two imports of one declaration. The later one is kept where the target binds arguments, so that their environments are compared where the
    // use is formed (ImportEnvironment); targets that bind none give one environment.
    private AliasImport MergeWitness(in AliasImport first, in AliasImport other)
        => this.Binds(first) ? first with { WrittenOrigin = first.WrittenOrigin ?? other.WrittenOrigin, Others = new(other.Declaration!, first.Others) } : first;

    // Whether an import's target binds Type or Origin arguments, by its declaration alone.
    private bool Binds(in AliasImport import)
        => import.Declaration is { } alias && this.AliasTarget(alias)?.Schema is { } schema && (schema.GenericSlots.Count > 0 || schema.Origins.Count > 0);

    // SPEC 9.5.1, 9.7.1: the environment of an imported use, formed. Null with the use's record: two environments that differ (`differ`), or an
    // alias that gives no Type, on which the use rests or whose own formation it closes.
    private BoundType? ImportEnvironment(Koto use, in AliasImport import, BindingRequirement differ)
        => this.CommonEnvironment(import, out var failed) is { } environment ? environment
            : failed is null ? this.RecordPending(use, differ, [])
            : this.aliasTargets[failed].Formation == DeclState.Running ? this.Record(use, BindingRequirement.Cycle, []) : this.CompleteDependent(use, failed);

    // The one environment that every import of a use gives (AliasImport.Others), each formed, so the circle of any one's formation is found here.
    // Null where two differ, whatever their order, else with the first alias that gives no Type (`failed`).
    private BoundType? CommonEnvironment(in AliasImport import, out AliasKoto? failed)
    {
        BoundType? environment = null;
        failed = null;
        for (var (alias, others) = (import.Declaration!, import.Others); ; (alias, others) = (others.Alias, others.Next))
        {
            if (this.AliasType(alias) is not { } type)
            {
                failed ??= alias;
            }
            else if (!ReferenceEquals(environment ??= type, type))
            {
                failed = null;
                return null;
            }

            if (others is null)
            {
                return failed is null ? environment : null;
            }
        }
    }

    // An alias's target formed (SPEC 18.2.1): its Type, arguments and lengths included, on demand and once; its records are its own.
    private BoundType? AliasType(AliasKoto alias)
    {
        var row = this.aliasTargets[alias];
        if (row.Formation != DeclState.NotStarted)
        {
            return row.Formation == DeclState.Running || HirTables.State(alias) == BindingState.Invalid ? null : HirTables.TypeOf(alias);
        }

        this.aliasTargets[alias] = row with { Formation = DeclState.Running };
        var scope = this.TargetScope(alias);
        var targetSyntax = alias.TargetSyntax;
        try
        {
            var originDeclaration = this.BeginOriginDeclaration(alias, scope);
            var (symbol, failed) = this.SelectAliasTarget(targetSyntax, scope);
            if (failed is not null)
            {
                this.CompleteDependent(alias, failed); // SPEC 23.1.2 (rule W): the walk's record, where it failed.
                RestPendingOn(originDeclaration, alias);
                return null;
            }

            if (symbol?.Declaration is not DeclarationContainerKoto || (alias.Name is not null && symbol.Declaration is not GroupKoto))
            {
                this.RecordPending(alias, BindingRequirement.InvalidTypeFormation, []);
                RestPendingOn(originDeclaration, alias);
                return null;
            }

            if (this.BindContainerQualifier(targetSyntax, symbol, scope, this.TypeContext(targetSyntax, scope)) is not { } reference)
            {
                // SPEC 23.1.2 (rule W; F's ruling N1-5 (4)): the target's formation failed with its own record, which the alias reads directly.
                this.CompleteDependent(alias, targetSyntax);
                RestPendingOn(originDeclaration, alias);
                return null;
            }

            HirTables.WriteSymbol(alias, symbol);
            this.PublishType(alias, reference); // Before the gate (FormAliases): never held back.
            this.CompleteOriginDeclaration(originDeclaration);
            reference = HirTables.TypeOf(alias)!;
            if (reference.OriginArguments.Count != (symbol.Schema?.Origins.Count ?? 0) || reference.OriginArguments.Contains(null!))
            {
                // SPEC 18.2.1, 23.1.2 (R7-E5 c2-org): a missing Origin argument is a slot that the target omits, which the qualifier keeps null
                // (ContainerReferences' SuppressOuter): the alias's own record.
                this.Record(alias, BindingRequirement.InvalidOrigin, []);
                return null;
            }

            return reference;
        }
        finally
        {
            this.aliasTargets[alias] = this.aliasTargets[alias] with { Formation = DeclState.Done };
        }
    }

    // SPEC 18.2.1, 23.1.2 (F's ruling N1-7 (2)): a target's selection by the path walk from its module's root, a source alias's and a
    // configured default alias's alike (no import is read there, InAliasTarget): the selected symbol; else the node whose
    // record the walk's failure is, the target bound as every Type use is (BindNamedType's miss records where the walk failed,
    // UnselectedTypeSite); else, for a target forming a built-in Type, neither (no Container: the caller's record).
    private (BindingSymbol? Symbol, Koto? Failed) SelectAliasTarget(Koto target, BindingScope scope)
    {
        var path = this.NamePath(target, scope);
        return path.Symbol is not null || this.BindType(target, scope, this.TypeContext(target, scope)) is not null ? (path.Symbol, null) : (null, this.UnselectedTypeSite(target, out _));
    }

    // Read only provenance that ordinary lookup actually selected in this target; no alias lookup or Type reconstruction occurs.
    private Koto? ImportedOrigin(Koto syntax)
    {
        var visitor = this.importedOriginVisitor ??= new(this);
        try
        {
            visitor.Visit(syntax);
            return visitor.Found;
        }
        finally
        {
            visitor.Found = null;
        }
    }

    private sealed class ImportedOriginVisitor(Binding binding) : KotoVisitor
    {
        internal Koto? Found { get; set; }

        public override void Visit(Koto node)
        {
            if (this.Found is not null)
            {
                return;
            }

            if (binding.importedContainers.TryGetValue(node, out var import) && import.WrittenOrigin is { } written)
            {
                this.Found = written;
            }
            else
            {
                node.VisitChildren(this);
            }
        }
    }

    /// <summary>The `aliasTargets` family's one accessor (DECISIONS BU-220): a pass family, kept in the alias's module's NodeColumns
    /// at its SyntaxId.</summary>
    private readonly struct AliasTargetRows(Binding binding)
    {
        internal AliasTargetRow this[AliasKoto alias]
        {
            get => alias.SyntaxOwner is { } table ? HirTables.In(table).Families.AliasTargets.Get(alias.SyntaxId, binding) : default;
            set => HirTables.Of(alias).Families.AliasTargets.Ref(alias.SyntaxId, binding) = value;
        }
    }

    /// <summary>The `importedContainers` family's one accessor (DECISIONS BU-220): a pass family, the alias import a qualifier's head
    /// selected (PublishPath), kept in the use's module's NodeColumns at its SyntaxId (a present row always has its Declaration, so the
    /// column's default is none). Its members keep the names its readers use.</summary>
    private readonly struct ImportedContainerRows(Binding binding)
    {
        internal AliasImport this[Koto use]
        {
            set => HirTables.Of(use).Families.ImportedContainers.Ref(use.SyntaxId, binding) = value;
        }

        internal bool TryGetValue(Koto node, out AliasImport import)
            => (import = node.SyntaxOwner is { } table ? HirTables.In(table).Families.ImportedContainers.Get(node.SyntaxId, binding) : default).Declaration is not null;
    }
}
