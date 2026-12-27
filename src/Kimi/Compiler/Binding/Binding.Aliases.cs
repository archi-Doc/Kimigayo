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
    private readonly List<AliasKoto> aliasWarnings = new();
    private readonly ImportedContainerRows importedContainers;
    private Dictionary<SourceDocument, List<AliasImport>> aliasesByDocument; // The running pass's part's (PassPart.AliasesByDocument).
    private ImportedOriginVisitor? importedOriginVisitor;

    // A pass-local selected import: AliasTarget completed before construction, so Declaration's Type is stable. Its environment (SPEC
    // 9.7.1, 18.2.1; F's ruling N1-5 (2)) is that Type when it binds Type or Origin arguments, its outer chain's included; a target binding
    // none carries no environment, so two opened targets binding nothing never differ by environment, and no use records one.
    // Same-candidate/environment merges retain the first actual witness; replacement candidates replace provenance as well.
    // ResetAliases clears every consumer before the next pass or source invalidation. Normalized Type identity carries no syntax.
    internal readonly record struct AliasImport(AliasKoto? Declaration, Koto? WrittenOrigin, ImportWitness? Others = null)
    {
        // The caller has kept the same declaration; whether the environments agree is asked where the use is formed (ImportEnvironment).
        internal AliasImport MergeWitness(AliasImport other) => this with { WrittenOrigin = this.WrittenOrigin ?? other.WrittenOrigin, Others = new(other.Declaration!, this.Others) };
    }

    // One more import that gave a use's declaration in its stage (SPEC 9.5.1).
    internal sealed record ImportWitness(AliasKoto Alias, ImportWitness? Next);

    private void ResetAliases()
    {
        foreach (var list in this.aliasesByDocument.Values)
        {
            list.Clear();
        }

        this.namedAliases.Clear();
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
                    this.namedAliases[(document, alias.Name)] = first.MergeWitness(import);
                }
                else
                {
                    this.namedAliases.Add((document, alias.Name), import);
                }
            }
        }

        foreach (var alias in this.aliases)
        {
            var type = this.AliasType(alias);
            if (type is null || alias.Name is not { } name || alias.CodeContext.SourceDocument is not { } document || this.namedAliases[(document, name)] is not { Declaration: { } first } previous || ReferenceEquals(first, alias))
            {
                continue;
            }

            if (!ReferenceEquals(this.AliasTarget(first), this.AliasTarget(alias)) || !ReferenceEquals(this.ImportedEnvironment(previous), this.ImportedEnvironment(ImportOf(alias))) || HirTables.State(first) == BindingState.Invalid)
            {
                this.FailDuplicate(first, alias, true);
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

    private static AliasImport ImportOf(AliasKoto alias) => new(alias, Parser.WrittenOrigin(alias.TargetSyntax));

    // An alias's target found (SPEC 18.2.1): the container that its names alone select, whatever its formation gives. It publishes nothing.
    private BindingSymbol? AliasTarget(AliasKoto alias)
    {
        if (!this.aliasTargets.Found(alias, out var target))
        {
            target = this.ProbePath(alias.TargetSyntax, this.ModuleScope(alias), UseRow(alias.TargetSyntax), 0).Symbol;
            target = target?.Declaration is DeclarationContainerKoto && (alias.Name is null || target.Declaration is GroupKoto) ? target : null;
            this.aliasTargets.SetFound(alias, target);
        }

        return target;
    }

    private BindingScope? AliasScope(AliasKoto alias) => this.AliasTarget(alias) is { } target ? this.scopes[target.Declaration] : null;

    // Whether an import's target binds Type or Origin arguments, by its declaration alone.
    private bool Binds(in AliasImport import)
        => import.Declaration is { } alias && this.AliasTarget(alias)?.Schema is { } schema && (schema.GenericSlots.Count > 0 || schema.Origins.Count > 0);

    // The environment that an import gives (SPEC 9.7.1): its alias's formed Type, on demand; null where it binds none or its formation failed.
    private BoundType? ImportedEnvironment(in AliasImport import) => this.Binds(import) ? this.AliasType(import.Declaration!) : null;

    // A use of an import whose alias gave no Type: it rests on the alias, or closes the circle of the alias's own formation.
    private BoundType? FailImport(Koto use, AliasKoto alias)
        => this.aliasTargets.Forming(alias) ? this.Record(use, BindingRequirement.Cycle, []) : this.CompleteDependent(use, alias);

    // SPEC 9.5.1, 9.7.1: the environment of an imported use, formed: every import that gave its declaration is asked (AliasImport.Others), so
    // the circle of any one's formation is found here. Null with the use's record where one gives none or two differ (`differ`).
    private BoundType? ImportEnvironment(Koto use, in AliasImport import, BindingRequirement differ)
    {
        if (this.AliasType(import.Declaration!) is not { } environment)
        {
            return this.FailImport(use, import.Declaration!);
        }

        for (var other = import.Others; other is not null; other = other.Next)
        {
            if (this.AliasType(other.Alias) is not { } second)
            {
                return this.FailImport(use, other.Alias);
            }

            if (!ReferenceEquals(second, environment))
            {
                return this.RecordPending(use, differ, []);
            }
        }

        return environment;
    }

    // An alias's target formed (SPEC 18.2.1): its Type, arguments and lengths included, on demand and once; its records are its own.
    private BoundType? AliasType(AliasKoto alias)
    {
        if (this.aliasTargets.Started(alias))
        {
            return this.aliasTargets.Forming(alias) || HirTables.State(alias) == BindingState.Invalid ? null : HirTables.TypeOf(alias);
        }

        this.aliasTargets.Start(alias);
        var scope = this.ModuleScope(alias);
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
            this.PublishType(alias, reference); // Before the gate (PrepareAliases): never held back.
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
            this.aliasTargets.End(alias);
        }
    }

    // SPEC 18.2.1, 23.1.2 (F's ruling N1-7 (2)): a target's selection by the path walk from its module's root, a source alias's and a
    // configured default alias's alike (stages 5-6 off while aliasResolutionDepth is set): the selected symbol; else the node whose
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

    /// <summary>The `aliasTargets` family's one accessor (DECISIONS BU-220): a pass family, an alias's container scope, kept in the alias's
    /// module's NodeColumns at its SyntaxId; a present row is Started, its Scope null while the alias resolves or once it failed. Its
    /// members keep the names its readers use.</summary>
    private readonly struct AliasTargetRows(Binding binding)
    {
        internal bool Found(AliasKoto alias, out BindingSymbol? target)
        {
            var row = this.Row(alias);
            target = row.Target;
            return row.Found;
        }

        internal bool Started(AliasKoto alias) => this.Row(alias).Stage != 0;

        internal bool Forming(AliasKoto alias) => this.Row(alias).Stage == 1;

        internal void SetFound(AliasKoto alias, BindingSymbol? target)
        {
            ref var row = ref HirTables.Of(alias).Families.AliasTargets.Ref(alias.SyntaxId, binding);
            row = (true, target, row.Stage);
        }

        internal void Start(AliasKoto alias) => HirTables.Of(alias).Families.AliasTargets.Ref(alias.SyntaxId, binding).Stage = 1;

        internal void End(AliasKoto alias) => HirTables.Of(alias).Families.AliasTargets.Ref(alias.SyntaxId, binding).Stage = 2;

        private (bool Found, BindingSymbol? Target, byte Stage) Row(AliasKoto alias)
            => alias.SyntaxOwner is { } table ? HirTables.In(table).Families.AliasTargets.Get(alias.SyntaxId, binding) : default;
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
