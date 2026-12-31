// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Resolves aliases (source ones and the opening aliases a configuration declares) to their containers and environments, and rebuilds that
// state for each Binding pass.
// Inputs are alias declarations; outputs are each one's target and Type, and the opening aliases of each document. A named alias is a symbol of
// the scope it stands in (Index), and lookup hands on its target (AddTypeCandidates), with the alias as the step's import.
// An opening target reads no alias; a named one is a use like any other in its scope. Ordinary lookup owns which candidate a use selects.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<AliasKoto> aliases = new();
    private readonly AliasTargetRows aliasTargets;
    private readonly ImportedContainerRows importedContainers;
    private Dictionary<SourceDocument, List<AliasImport>> aliasesByDocument; // The running pass's part's (PassPart.AliasesByDocument).
    private TargetVisitor? targetVisitor;

    // A pass-local selected import: the alias, whose target is found, the Origin that its target writes and, for a named alias that is a member
    // of an opened container, the alias that opened it (Through), whose Type binds that container. Its environment (SPEC 9.7.1,
    // 18.2.1; F's ruling N1-5 (2)) is the alias's formed Type where that binds Type or Origin arguments, its outer chain's included (Binds);
    // a target that binds none carries no environment, so two opened targets binding nothing never differ, and no use records one.
    // Imports of one declaration merge (MergeWitness), the first actual witness first; ResetAliases clears every consumer before the
    // next pass or source invalidation. Normalized Type identity carries no syntax.
    internal readonly record struct AliasImport(AliasKoto? Declaration, Koto? WrittenOrigin, AliasKoto? Through = null, ImportWitness? Others = null);

    // One more import that gave a use's declaration in its stage (SPEC 9.5.1).
    internal sealed record ImportWitness(AliasKoto Alias, AliasKoto? Through, ImportWitness? Next);

    // An alias's target, found by its names (AliasTarget: null once Done where they select none), the states of its search and its
    // formation (AliasType), and the target's failed part (FailedTarget) with whether the pass's final conformance decision was made when it was asked.
    internal readonly record struct AliasTargetRow(DeclState Finding, BindingSymbol? Target, DeclState Formation, bool? Judged, Koto? Failed);

    /// <summary>Gets the Type that a named alias stands for once the pass has judged it: at its declaration as its target completes there, at a use with the bindings of the use's path.</summary>
    /// <param name="alias">The alias.</param>
    /// <param name="node">The alias itself, or a use that selected it (NamedAliasOf).</param>
    /// <returns>The Type; null for a group and a Kotonoha, which are none, and for a target with a failed part (FailedTarget) or one that still waits.</returns>
    internal BoundType? NamedAliasType(AliasKoto alias, Koto node)
        => HirTables.State(node) == BindingState.Resolved && HirTables.TypeOf(node) is { Symbol: not { Kind: BindingSymbolKind.Container } } type && this.FailedTarget(alias) is null &&
            this.StatedType(type, this.ConstraintScope(node)) is var stated && !this.PendingAssociatedType(stated) ? stated : null; // A declaration's own was formed before associated Types were inferred (FormAliases).

    // An alias's import, found through the one that opened its container, if any.
    private static AliasImport ImportOf(AliasKoto alias, in AliasImport opened = default)
        => new(alias, Parser.WrittenOrigin(alias.TargetSyntax) ?? opened.WrittenOrigin, opened.Declaration);

    private void ResetAliases()
    {
        foreach (var list in this.aliasesByDocument.Values)
        {
            list.Clear();
        }
    }

    // The opening aliases of each document, then every target, found before one is formed (SPEC 18.2.1: a length of a target may name what another
    // alias opens) and in source order, so that a circle of named aliases is recorded at its first.
    private void PrepareAliases()
    {
        foreach (var alias in this.aliases)
        {
            if (alias.Name is null && alias.CodeContext.SourceDocument is { } document)
            {
                if (!this.aliasesByDocument.TryGetValue(document, out var list))
                {
                    list = new();
                    this.aliasesByDocument.Add(document, list);
                }

                list.Add(ImportOf(alias));
            }
        }

        foreach (var alias in this.aliases)
        {
            this.AliasTarget(alias);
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

    // Every target that no use has formed.
    private void FormAliases()
    {
        foreach (var alias in this.aliases)
        {
            this.AliasType(alias);
        }
    }

    // The scope in which an alias's target resolves: the one that the alias stands in, its module's root for an opening alias (SPEC 18.2.1)
    // and for one that a configuration declares, which stands in no tree (Compilation.ParseConfiguredPath).
    private BindingScope TargetScope(AliasKoto alias) => alias.Parent is { } container ? this.scopes[container] : this.ModuleScope(alias);

    // An alias's target found (SPEC 18.2.1): the container that its names alone select (FoundByNames), whatever its formation gives. A named alias of any
    // other Type has its own symbol in its place, and so has one without a target (a circle, a Contract, a missing Name): a use forms the alias
    // (AliasType), or rests on it. It publishes nothing but a circle's record, at the first alias asked.
    // A configured default alias (SPEC 18.2.3; F's rulings N1-4, N1-7 (5)) is an alias of its module (IndexConfiguredPaths), so its target,
    // its records and its import are found and formed as a source alias's; a required path's is the library's (Compilation.DefaultAliases;
    // the owner's O-511 (a)), read here from the library's pass.
    private BindingSymbol? AliasTarget(AliasKoto alias)
    {
        var row = this.aliasTargets[alias];
        if (row.Finding == DeclState.Done)
        {
            return row.Target;
        }

        BindingSymbol? target = null;
        if (row.Finding == DeclState.Running)
        {
            this.Record(alias, BindingRequirement.Cycle, []);
        }
        else
        {
            this.aliasTargets[alias] = row with { Finding = DeclState.Running };
            target = this.ProbePath(alias.TargetSyntax, this.TargetScope(alias), UseRow(alias.TargetSyntax), 0).Symbol?.Named;
            target = target?.Declaration is DeclarationContainerKoto && (alias.Name is null || !(target.IsContract || (target.Declaration is GroupKoto && alias.TargetSyntax is ParenthesizedTypeKoto))) ? target : null;
        }

        target ??= alias.Name is null ? null : HirTables.Symbol(alias);
        this.aliasTargets[alias] = this.aliasTargets[alias] with { Finding = DeclState.Done, Target = target };
        return target;
    }

    private BindingScope? AliasScope(AliasKoto alias) => this.AliasTarget(alias) is { } target ? this.scopes[target.Declaration] : null;

    // Two imports of one declaration. The later one is kept where the target binds arguments, so that their environments are compared where the
    // use is formed (ImportEnvironment); targets that bind none give one environment.
    private AliasImport MergeWitness(in AliasImport first, in AliasImport other)
        => this.Binds(first) ? first with { WrittenOrigin = first.WrittenOrigin ?? other.WrittenOrigin, Others = new(other.Declaration!, other.Through, first.Others) } : first;

    // Whether an import's target binds Type or Origin arguments, by its declaration alone.
    private bool Binds(in AliasImport import)
        => import.Declaration is { } alias && this.AliasTarget(alias)?.Schema is { } schema && (schema.GenericSlots.Count > 0 || schema.Origins.Count > 0);

    // SPEC 9.5.1, 9.7.1: the environment of an imported use, formed. Null with the use's record: two environments that differ (`differ`), or an
    // alias that gives no Type, on which the use rests or whose own formation it closes.
    private BoundType? ImportEnvironment(Koto use, in AliasImport import, BindingRequirement differ)
        => this.CommonEnvironment(import, out var failed) is { } environment ? environment
            : failed is null ? this.RecordPending(use, differ, [])
            : this.aliasTargets[failed].Formation == DeclState.Running && this.RecordedFailure(failed) == BindingRequirement.None ? this.Record(use, BindingRequirement.Cycle, []) : this.CompleteDependent(use, failed);

    // The one environment that every import of a use gives (AliasImport.Others), each formed, so the circle of any one's formation is found here.
    // Null where two differ, whatever their order, else with the first alias that gives no Type (`failed`).
    private BoundType? CommonEnvironment(in AliasImport import, out AliasKoto? failed)
    {
        BoundType? environment = null;
        failed = null;
        for (var (alias, through, others) = (import.Declaration!, import.Through, import.Others); ; (alias, through, others) = (others.Alias, others.Through, others.Next))
        {
            var opened = through is null ? null : this.AliasType(through);
            if (through is not null && opened is null)
            {
                failed ??= through;
            }
            else if (this.AliasType(alias) is not { } formed || this.MemberType(formed, opened) is not { } type)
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

        // Found first: a component that is found by its names is judged here, by the layers and the access around it.
        var whole = this.AliasTarget(alias) is { Declaration: not GroupKoto } && alias.Name is not null; // A Type, bound as every written one.
        this.aliasTargets[alias] = this.aliasTargets[alias] with { Formation = DeclState.Running };
        var withheld = false;
        var scope = this.TargetScope(alias);
        var targetSyntax = alias.TargetSyntax;
        var outer = this.SuspendSite(); // The alias's own check, whoever asks: a base clause that does reads its layers here too (RunsIn).
        try
        {
            var originDeclaration = this.BeginOriginDeclaration(alias, scope);
            BindingSymbol? symbol = null;
            BoundType? reference;
            if (whole)
            {
                reference = this.BindType(targetSyntax, scope, this.TypeContext(targetSyntax));
            }
            else
            {
                (symbol, var failed) = this.SelectAliasTarget(targetSyntax, scope);
                if (symbol?.Declaration is not DeclarationContainerKoto)
                {
                    // SPEC 23.1.2 (rule W): the walk's record, where it failed; else no container, the alias's own.
                    _ = failed is null ? this.RecordPending(alias, BindingRequirement.InvalidTypeFormation, []) : this.CompleteDependent(alias, failed);
                    RestPendingOn(originDeclaration, alias);
                    return null;
                }

                if (alias.Name is null)
                {
                    HirTables.WriteSymbol(alias, symbol); // A named alias's is its own (Index).
                }

                reference = this.BindContainerQualifier(targetSyntax, symbol, scope, this.TypeContext(targetSyntax) with { SuppressOuter = true });
            }

            if (reference is null)
            {
                // SPEC 23.1.2 (rule W; F's ruling N1-5 (4)): the target's formation failed with its own record, which the alias reads directly.
                this.CompleteDependent(alias, targetSyntax);
                RestPendingOn(originDeclaration, alias);
                return null;
            }

            reference = this.PublishType(alias, reference)!; // An opening one before the gate (FormAliases): never held back.
            this.CompleteOriginDeclaration(originDeclaration);
            withheld = HirTables.TypeOf(alias) is null; // It names an associated Type that is still to be inferred: formed again when it is asked again.
            if (symbol is not null && (reference.OriginArguments.Count != (symbol.Schema?.Origins.Count ?? 0) || reference.OriginArguments.Contains(null!)))
            {
                // SPEC 18.2.1, 23.1.2 (R7-E5 c2-org): a missing Origin argument is a slot that the target omits, which the qualifier keeps null
                // (ContainerReferences' SuppressOuter): the alias's own record.
                this.Record(alias, BindingRequirement.InvalidOrigin, []);
                return null;
            }

            return HirTables.State(alias) == BindingState.Invalid ? null : reference; // A Duplicate (Index): a use rests on that record.
        }
        finally
        {
            this.EndSite(outer);
            this.aliasTargets[alias] = this.aliasTargets[alias] with { Formation = withheld ? DeclState.NotStarted : DeclState.Done };
        }
    }

    // SPEC 18.2.1, 23.1.2 (F's ruling N1-7 (2)): a target's selection by the path walk from its scope, a source alias's and a
    // configured default alias's alike: the selected symbol; else the node whose
    // record the walk's failure is, the target bound as every Type use is (BindNamedType's miss records where the walk failed,
    // UnselectedTypeSite); else, for a target forming a built-in Type, neither (no Container: the caller's record).
    private (BindingSymbol? Symbol, Koto? Failed) SelectAliasTarget(Koto target, BindingScope scope)
    {
        var path = this.NamePath(target, scope);
        return path.Symbol is not null || this.BindType(target, scope, this.TypeContext(target)) is not null ? (path.Symbol, null) : (null, this.UnselectedTypeSite(target, out _));
    }

    // The failed part of a named alias's target (FailedPart), on which every use of the alias rests (JudgeOccurrence): asked once before the pass's final
    // conformance decision, where an answer may still be held pending, and once from it on, so a ladder of aliases is walked once.
    private Koto? FailedTarget(AliasKoto alias)
    {
        if (this.aliasTargets[alias].Judged != this.conformancesDecided)
        {
            this.aliasTargets[alias] = this.aliasTargets[alias] with { Judged = this.conformancesDecided };
            var failed = this.FailedPart(alias.TargetSyntax);
            this.aliasTargets[alias] = this.aliasTargets[alias] with { Failed = failed };
        }

        return this.aliasTargets[alias].Failed;
    }

    // Read only provenance that ordinary lookup actually selected in this target; no alias lookup or Type reconstruction occurs.
    private Koto? ImportedOrigin(Koto syntax)
        => this.FirstWritten(syntax, default, static (binding, _, node) => binding.importedContainers.TryGetValue(node, out var import) ? import.WrittenOrigin : null);

    // SPEC 9.5, 18.2.2: whether an alias that a base clause names at `use` (InBaseClause) stands for a projection that would be a cycle there (ProjectsThroughItsOwnClause):
    // one that a target writes, formed outside the clause, or one that a path to an alias makes of a projection on a parameter (AliasImage).
    private bool ProjectsThroughClause(Koto use, BindingScope scope)
        => this.FirstWritten(use, (use, scope), static (binding, at, node) =>
            (node is MemberAccessKoto { Left: var receiver } && HirTables.LookupOf(node) == PathEnd.Projection && HirTables.TypeOf(receiver) is { } subject && binding.ProjectsThroughItsOwnClause(at.Use, subject, at.Scope)) ||
            (binding.importedContainers.TryGetValue(node, out var import) && binding.AliasImage(node, import, at.Scope) is { } image && binding.HoldsClauseCycle(image, at.Use, at.Scope)) ? node : null) is not null;

    // A named alias's Type with the bindings of the path at `use`, as substituted: normal form drops a projection that it makes (BindContainerReference).
    private BoundType? AliasImage(Koto use, in AliasImport import, BindingScope scope)
        => use is not MemberAccessKoto member ? this.CommonEnvironment(import, out _)
            : HirTables.TypeOf(UseNode(member.Left)) is { Symbol: { } formed } qualifier ? this.QualifierEnvironment(qualifier, HirTables.Symbol(use)!, formed.Declaration, scope, use, UseRow(use), out _) : null;

    // Whether a part of `type`, as substituted, is such a projection, each distinct part asked once.
    private bool HoldsClauseCycle(BoundType type, Koto use, BindingScope scope)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return Holds(type);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        bool Holds(BoundType part)
        {
            if (!part.NamesAssociatedProjection || !this.FirstVisit(part, query))
            {
                return false;
            }

            var held = part.Kind == BoundTypeKind.AssociatedProjection && this.ProjectsThroughItsOwnClause(use, part.Components[0], scope);
            for (var i = 0; !held && i < part.Components.Count; i++)
            {
                held = Holds(part.Components[i]);
            }

            return held;
        }
    }

    // The first answer of `ask`, put at the use `at`, over what a written Type writes, itself or in the targets of the named aliases it goes through, each once.
    private Koto? FirstWritten(Koto syntax, (Koto Use, BindingScope Scope) at, Func<Binding, (Koto Use, BindingScope Scope), Koto, Koto?> ask)
    {
        var visitor = this.targetVisitor ??= new(this);
        try
        {
            (visitor.At, visitor.Ask) = (at, ask);
            visitor.Visit(syntax);
            return visitor.Found;
        }
        finally
        {
            visitor.Found = null;
            visitor.Aliases.Clear();
        }
    }

    private sealed class TargetVisitor(Binding binding) : KotoVisitor
    {
        internal (Koto Use, BindingScope Scope) At { get; set; }

        internal Func<Binding, (Koto Use, BindingScope Scope), Koto, Koto?> Ask { get; set; } = null!;

        internal Koto? Found { get; set; }

        internal List<AliasKoto> Aliases { get; } = [];

        public override void Visit(Koto node)
        {
            if (this.Found is not null)
            {
                return;
            }

            this.Found = this.Ask(binding, this.At, node);
            if (binding.importedContainers.TryGetValue(node, out var import) && import.Declaration is { Name: not null } alias && !this.Aliases.Contains(alias))
            {
                this.Aliases.Add(alias);
                this.Visit(alias.TargetSyntax);
            }

            node.VisitChildren(this);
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

    /// <summary>The `importedContainers` family's one accessor (DECISIONS BU-220): a pass family, the alias import that a path's
    /// component selected (PublishImport), kept in the use's module's NodeColumns at its SyntaxId (a present row always has its Declaration, so
    /// the column's default is none). Its members keep the names its readers use.</summary>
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
