// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Inline layouts (SPEC 6.2 Finite inline storage; PLAN G310; DECISIONS BU-65): the struct and enum declarations whose storage, their own
// parameters open, reaches the same declaration again, with any Type arguments, through by-value positions: Fields, the base, Case
// payloads, Tuple and fixed-array elements, and the parts a declaration stores inline of its arguments, a projection's included as SPEC
// 8.6.1 completes it. A borrow, raw pointer, object handle or sequence is an indirection. An associated binding whose storage reaches
// itself the same way is invalid at the binding, used or not (SPEC 6.2, the owner's O-70 (a); DECISIONS BU-128).
// - Inputs: the prepared storage (AdtDef.Types, after PrepareStorage), the conformance paths, their completed bindings and an inherited
//   path's source (InheritedBindingSource), ProjectionReading's outcome (a Type the scope identifies a projection with, else
//   ProjectionSpecification's: a binding with its Subject, conformance path and identity), the premise proof of a node's scope, and
//   Binding.IsRecursive (SPEC 8.3.3).
// - Outputs: AdtDef.InlineCycle and one InvalidInlineLayout_Kd at each such declaration, in storageDeclarations order, and one at each
//   such binding: its specification (SpecificationPart, SPEC 8.5.1), else its conformance clause, an inherited path's at the heir's
//   base clause after that clause's own checks (ReportInheritedInlineCycles, SPEC 8.6.2); and AssociatedBinding.InlineCycle on a
//   declared path's binding on a cycle, which an inferred binding's readers read (a written one's failed specification already fails its
//   conformance's environment), so either kind names no Type after the failed Binding; CheckConformance's guard reads an inferred one
//   through InlineCycleAtClause, so the conformance's own check does not run over it (G1141-B2).
// - Representation: a node per struct or enum declaration (its storage walked and proven in the declaration's scope) and per associated
//   binding of a conformance path, inherited paths included (BindingNode; walked and proven in that path's Scope, SPEC 8.8.2's D + P,
//   which Binding.InheritedConformances builds for an inherited path; keyed by the path and the identity; a binding's Origin arguments
//   never change what it stores inline), each with its summary: the abstract parts its storage reaches by value. A declared path's node
//   walks its completed binding; an inherited path's walk is the edge to its source's node (InheritedBindingSource, the one owner of the
//   source and its original identity) under the base clause's instance (SPEC 8.6.2; DECISIONS BU-141, R7-M232). Every node is a
//   root, declarations first. An instance at a by-value position adds the edge to its declaration and walks that summary under the
//   instance; a completed projection adds the edge to its binding's node and walks that summary under the Subject. A node is invalid iff
//   it lies on a cycle of the edges, a declaration and a binding alike.
// - Invariants: Tarjan over the edges the walks discover, each summary computed before its first read (every read follows its edge, so
//   dependencies are edges), a cyclic component re-walked until no summary grows: the result is the cycles of the least-fixpoint edge
//   graph, whatever the declaration order. Termination: nodes are finite, a walk visits the written DAG, its substituted subterms and
//   the projections it resolves to nodes, and a summary holds a node's parameters, pair applications and their formable projections
//   through non-recursive Contracts, finitely many (AddInlinePart). Each walk is one query of layoutParts (DECISIONS BU-19), so it is
//   linear in the distinct parts of its storage. A warm pass reuses its nodes and allocates nothing.
// - Prohibitions: no instance walk of a declaration's storage, no instance-level fact for Layout (a conformance resting on its failed
//   binding names no Type after the failed Binding), no limit, no read of TyCtxt.RecursiveContracts' post-Bind memo inside Bind.
public sealed partial class Binding
{
    private readonly Dictionary<InlineNode, InlineSummary> inlineSummaries = new();
    private readonly List<InlineSummary> inlineSummaryPool = new();
    private readonly List<InlineSummary> inlineComponents = new(); // Tarjan's stack: the nodes whose component is open.
    private readonly Dictionary<BindingSymbol, bool> inlineRecursive = new(ReferenceEqualityComparer.Instance);
    private readonly TypeMemo<BoundType, bool> layoutParts = new(); // The composite parts one node's storage walk met.
    private int inlineIndex;
    private long inlineGrowth;

    private void ValidateInlineLayouts()
    {
        this.inlineSummaries.Clear();
        this.inlineRecursive.Clear();
        this.inlineIndex = 0;
        foreach (var container in this.storageDeclarations)
        {
            HirTables.Symbol(container)!.Adt!.InlineCycle = false;
        }

        foreach (var container in this.storageDeclarations)
        {
            if (this.Summary(new(HirTables.Symbol(container), null, default), null, this.scopes[container]) is { Index: 0 } summary)
            {
                // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): a walk's Types form in a site frame at its node's site where none is open, so
                // one past the limit is refused there (the declaration, else the path's use).
                var site = this.OpenQuerySite(summary.Site);
                this.SummarizeInlineStorage(summary);
                this.CloseQuerySite(site);
            }
        }

        foreach (var conformance in this.impls.InPass.Identities)
        {
            for (var p = 0; p < this.impls.PathsOf(conformance).Count; p++)
            {
                var path = this.impls.PathsOf(conformance)[p];
                var shape = path.Contract.Contract!;
                for (var i = 0; i < shape.AssociatedTypes.Count; i++)
                {
                    if (this.BindingNode(path, shape.AssociatedTypes[i]) is { Index: 0 } summary)
                    {
                        var site = this.OpenQuerySite(summary.Site); // As above (F2).
                        this.SummarizeInlineStorage(summary);
                        this.CloseQuerySite(site);
                    }
                }
            }
        }

        foreach (var container in this.storageDeclarations)
        {
            if (this.Summary(new(HirTables.Symbol(container), null, default), null, this.scopes[container]).Cyclic)
            {
                HirTables.Symbol(container)!.Adt!.InlineCycle = true;
                this.Record(container, BindingFailure.InvalidInlineLayout, []);
            }
        }

        for (var i = 0; i < this.inlineSummaries.Count; i++)
        {
            if (this.inlineSummaryPool[i] is { Path: { InheritedBase: null } path, Cyclic: true } node)
            {
                this.Fail(this.BindingSite(path, node.Identity), BindingFailure.InvalidInlineLayout);
                if (this.AssociatedBindingOf(path.RootPath, node.Identity) is { } binding)
                {
                    binding.InlineCycle = true;
                }
            }
        }
    }

    // SPEC 6.2: an inferred binding of the clause on an inline cycle is invalid at the clause (the loop above: BindingSite's clause arm,
    // with InlineCycle on the root's binding at the same moment); the conformance's own check is not run over it (CheckConformance's
    // guard), so its requirements never read the binding. A written binding's cycle fails its specification instead.
    private bool InlineCycleAtClause(BoundConformancePath root)
    {
        if (root.AssociatedBindings is { } bindings)
        {
            for (var i = 0; i < bindings.Count; i++)
            {
                if (this.AssociatedBindingOf(root, bindings[i].Associated) is { InlineCycle: true } && this.SpecificationPart(root, bindings[i].Associated) is null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 6.2, 8.6.2 (PLAN G631): an inherited binding on an inline cycle is invalid at its conformance, whose site is the heir's base
    // clause (Use), written after that clause's own checks (ValidateBaseDeclarations), so their independent records keep its one slot
    // (DIAGNOSTICS rule 4); a clause that failed by itself keeps it, the heir's binding being read from that clause's instance (rule W).
    // The judge decided the node (Cyclic); only the write waits, until the judge writes inherited paths' records with the declared ones.
    [Transitional("R7", Reason = "Writes after the base clause's own checks while a node keeps one failure (PLAN G262), until it records with the clause as its named cause (R7-E2: E2-3's form, after D-834).")]
    private void ReportInheritedInlineCycles()
    {
        for (var i = 0; i < this.inlineSummaries.Count; i++)
        {
            if (this.inlineSummaryPool[i] is { Path: { InheritedBase: not null } path, Cyclic: true } node)
            {
                this.Fail(this.BindingSite(path, node.Identity), BindingFailure.InvalidInlineLayout);
            }
        }
    }

    // A node's summary in this run, taken from the pool on its first request: a declaration's (no identity, binding null) or an
    // associated binding's, walked and proven in `scope`.
    private InlineSummary Summary(InlineNode key, BoundType? binding, BindingScope scope)
    {
        if (!this.inlineSummaries.TryGetValue(key, out var summary))
        {
            var count = this.inlineSummaries.Count;
            if (count == this.inlineSummaryPool.Count)
            {
                this.inlineSummaryPool.Add(new());
            }

            summary = this.inlineSummaryPool[count];
            summary.Reset(key, binding, scope);
            this.inlineSummaries.Add(key, summary);
        }

        return summary;
    }

    // Tarjan's visit: the node's walk, then, at a component's root, its members re-walked while a summary grows (a cyclic component only:
    // a node on no cycle reads only finished summaries). A re-walk that reaches a node below the root merges the component into the
    // enclosing one, whose root re-walks the union.
    private void SummarizeInlineStorage(InlineSummary summary)
    {
        summary.Index = summary.Low = ++this.inlineIndex;
        var start = this.inlineComponents.Count;
        this.inlineComponents.Add(summary);
        summary.OnStack = true;
        this.WalkInlineStorage(summary);
        if (summary.Low != summary.Index)
        {
            return;
        }

        var cyclic = this.inlineComponents.Count - start > 1 || summary.SelfEdge;
        for (var growth = -1L; cyclic && growth != this.inlineGrowth;)
        {
            growth = this.inlineGrowth;
            for (var i = start; i < this.inlineComponents.Count; i++)
            {
                this.WalkInlineStorage(this.inlineComponents[i]);
                summary.Low = Math.Min(summary.Low, this.inlineComponents[i].Low);
            }

            if (summary.Low != summary.Index)
            {
                return;
            }
        }

        for (var i = start; i < this.inlineComponents.Count; i++)
        {
            (this.inlineComponents[i].OnStack, this.inlineComponents[i].Cyclic) = (false, cyclic);
        }

        this.inlineComponents.RemoveRange(start, this.inlineComponents.Count - start);
    }

    // One walk of a node's storage, its parameters open, as one query of layoutParts: a part adds the same edges and summary parts wherever
    // it is met, given the summaries it reads, so each distinct composite part is walked once per walk (DECISIONS BU-19), and a
    // component's last round, which reads fixed summaries, is exact.
    private void WalkInlineStorage(InlineSummary summary)
    {
        var query = this.layoutParts.Begin(this.storageVersion);
        try
        {
            if (summary.Binding is { } binding)
            {
                this.VisitInlinePart(summary, binding, query);
                return;
            }

            if (summary.Path is { InheritedBase: { } inheritedBase } path)
            {
                // SPEC 8.6.2: an inherited binding is its source's on the base clause's instance, so the heir's walk is the edge to its
                // source's node under that instance.
                if (this.InheritedBindingSource(path, summary.Identity, out _) is { } source && this.BindingNode(source.Source, source.Original) is { } node)
                {
                    this.VisitInlineNode(summary, node, inheritedBase, query);
                }

                return;
            }

            var shape = summary.Declaration!.Adt!;
            for (var i = 0; i < shape.Types.Count; i++)
            {
                this.VisitInlinePart(summary, HirTables.TypeOf(shape.Types[i]), query);
            }
        }
        finally
        {
            this.layoutParts.End(query);
        }
    }

    private void VisitInlinePart(InlineSummary summary, BoundType? part, uint query)
    {
        if (part is null)
        {
            return;
        }

        var instance = (AdtDef.IsStruct(part) || AdtDef.IsEnum(part)) && part.Symbol!.Adt is not null;
        var projection = part.Kind == BoundTypeKind.AssociatedProjection;
        if (part.IsAbstract && !projection)
        {
            this.AddInlinePart(summary, part); // A parameter, a pair application or target: the instance decides what it stores.
            return;
        }

        if ((!instance && !projection && part.Kind is not (BoundTypeKind.Tuple or BoundTypeKind.FixedArray)) ||
            (part.Components.Count != 0 && this.layoutParts.TryGet(part, query, out _)))
        {
            return; // Primitives, borrows, objects, sequences and raw pointers store no inline copy of a declaration.
        }

        if (part.Components.Count != 0)
        {
            this.layoutParts.Set(part, query, true);
        }

        if (projection)
        {
            this.VisitInlineProjection(summary, part, query);
        }
        else if (instance)
        {
            var declaration = (DeclarationContainerKoto)part.Symbol!.Declaration;
            this.VisitInlineNode(summary, this.Summary(new(HirTables.Symbol(declaration), null, default), null, this.scopes[declaration]), part, query);
        }
        else
        {
            for (var i = 0; i < part.Components.Count; i++)
            {
                this.VisitInlinePart(summary, part.Components[i], query);
            }
        }
    }

    // A projection at a by-value position, read in the walking node's scope (ProjectionReading; SPEC 8.6.1): a binding adds the edge to
    // its node and walks that node's summary under the Subject; a Type with no Subject (one the scope identifies the projection with by a
    // premise, or a builtin output) is walked; a pending projection is a summary part (AddInlinePart); a Failed one is Error resting on its
    // record (ProjectionOutcome.Rest) and stores nothing, as one with no Type (O-639 (e) A4-2). R7-C3 (F's C2 ruling 304, the
    // Middle's RP17 B1; SPEC 6.2, 8.2.3): so `struct S2<V>` with `V.(Has2).Out is S2<V>` storing `V.(Has2).Out` reaches S2 again.
    private void VisitInlineProjection(InlineSummary summary, BoundType part, uint query)
    {
        var outcome = this.ProjectionReading(part, summary.Scope, summary.Site);
        if (outcome.Type is not { } specified)
        {
            if (outcome.Pending)
            {
                this.AddInlinePart(summary, part);
            }
        }
        else if (outcome.Subject is not { } subject)
        {
            this.VisitInlinePart(summary, specified, query);
        }
        else if (this.BindingNode(outcome.Path!, outcome.Identity) is { } node)
        {
            this.VisitInlineNode(summary, node, subject, query);
        }
    }

    // A binding node of this run (SPEC 6.2, 8.6.2; DECISIONS BU-141, R7-M232): a declared path's node stores its completed binding, in
    // its subject declaration's terms, and a path with none has no node; an inherited path keeps a node of its own, whose walk is the edge
    // to its source's node (InheritedBindingSource) under the base clause's instance. So the heir is on a cycle the heir's base arguments
    // close, and its source is on every cycle it closes itself.
    private InlineSummary? BindingNode(BoundConformancePath path, BoundRequirement identity)
    {
        var binding = path.InheritedBase is null ? this.ResolveAssociated(path, identity).Type : null;
        return binding is null && path.InheritedBase is null ? null : this.Summary(new(null, path, identity), binding, path.Scope);
    }

    // SPEC 6.2, 8.5.1 (DECISIONS BU-128, BU-141, R7-M233): the node a binding's own record is placed at, one owner for its three readers
    // (the inline walk's two judges and an Owned binding node's sites): its specification (SpecificationPart), else its conformance clause,
    // an inherited path's at the heir's base clause (Use).
    private Koto BindingSite(BoundConformancePath path, BoundRequirement identity)
        => path.InheritedBase is not null ? path.Use : this.SpecificationPart(path, identity) ?? path.RootPath.Declaration;

    // The edge from `summary` to `target` (a Tarjan step), then the target's summary under `instance`, an instance of its declaration.
    private void VisitInlineNode(InlineSummary summary, InlineSummary target, BoundType instance, uint query)
    {
        if (target.Index == 0)
        {
            this.SummarizeInlineStorage(target);
            summary.Low = Math.Min(summary.Low, target.Low);
        }
        else if (target.OnStack)
        {
            summary.Low = Math.Min(summary.Low, target.Index);
        }

        summary.SelfEdge |= ReferenceEquals(target, summary);
        for (var i = 0; i < target.Parts.Count; i++)
        {
            this.VisitInlinePart(summary, this.InlinePartUnder(target.Parts[i], instance), query);
        }
    }

    // A summary part under an instance of its node's declaration: a projection with its components substituted (its subject completed),
    // for VisitInlineProjection to resolve as a by-value projection; any other part as a stored part reads it (KeptType).
    private BoundType? InlinePartUnder(BoundType part, BoundType instance)
    {
        if (part.Kind != BoundTypeKind.AssociatedProjection)
        {
            return this.KeptType(part, instance);
        }

        var result = part;
        for (var i = 0; i < part.Components.Count; i++)
        {
            if (this.KeptType(part.Components[i], instance) is not { } component)
            {
                return null;
            }

            result = this.WithComponent(result, i, component);
        }

        return result;
    }

    // A Type with its component at `index` replaced.
    private BoundType WithComponent(BoundType type, int index, BoundType component)
    {
        if (ReferenceEquals(type.Components[index], component))
        {
            return type;
        }

        var components = this.RentTypes(type.Components.Count);
        try
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                components[i] = i == index ? component : type.Components[i];
            }

            return this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), type.Origin, (BoundOrigin[])type.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // A summary part (SPEC 8.3.3): a pending projection is recorded only when each step's subject is a parameter, a pair target or a
    // projection of one, proven in the node's scope to conform to the step's Contract, a non-recursive one. A recursive Contract's
    // projection never completes for a concrete argument (none conforms), so it adds no edge; an unproven step, or a pending step over a
    // constructed subject, is a dependent of the node's own requirement error (an instance's obligations make each substituted step
    // formable). The parts left are finitely many: an unbounded formable path repeats a Contract that supplies a conformance of a
    // projection of Self to itself, which makes it recursive.
    private void AddInlinePart(InlineSummary summary, BoundType part)
    {
        if (summary.Parts.Contains(part))
        {
            return;
        }

        for (var step = part; step.Kind == BoundTypeKind.AssociatedProjection; step = step.Components[0])
        {
            var subject = step.Components[0];
            var contract = this.AssociatedIdentity(step)!.Value.Contract; // the step's reference, never its declaration's own (PLAN G2646)
            if (!subject.IsProofDecided ||
                this.RecursiveInStorage(HirTables.Symbol(contract.Declaration)!) ||
                this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, subject, contract: contract)), summary.Scope, summary.Site) != ConstraintProof.Proven)
            {
                return;
            }
        }

        summary.Parts.Add(part);
        this.inlineGrowth++;
    }

    // Whether a Contract is recursive (SPEC 8.3.3) under the pass's premise supply as it stands, the supply AddInlinePart's proofs read;
    // judged once per run, outside TyCtxt.RecursiveContracts' post-Bind memo, which a judgment inside Bind would fix before the source
    // states are final.
    private bool RecursiveInStorage(BindingSymbol contract)
    {
        if (!this.inlineRecursive.TryGetValue(contract, out var recursive))
        {
            this.inlineRecursive.Add(contract, recursive = contract.Contract is { } shape && this.IsRecursive(shape));
        }

        return recursive;
    }

    // A node of one run (DECISIONS BU-220, R7-N5 B8): a struct or enum declaration by its symbol, or an associated binding by its
    // conformance path and identity. The walk reaches library declarations in a program pass, so a declaration is keyed by its symbol,
    // its identity in inlineRecursive and MirDefKey, never its node.
    private readonly record struct InlineNode(BindingSymbol? Declaration, BoundConformancePath? Path, BoundRequirement Identity);

    // A node's state in one run (ValidateInlineLayouts), pooled across runs.
    private sealed class InlineSummary
    {
        internal BindingSymbol? Declaration { get; private set; } // A declaration node's declaration.

        internal BoundConformancePath? Path { get; private set; } // A binding node's conformance path.

        internal BoundRequirement Identity { get; private set; } // A binding node's associated identity in that path.

        internal BoundType? Binding { get; private set; } // A declared path's node's binding, in its subject declaration's terms; an inherited path's node has none.

        internal BindingScope Scope { get; private set; } = null!;

        internal Koto Site => this.Declaration?.Declaration ?? this.Path!.Use; // The node of its proofs' judgment (QuerySite): the declaration, else the path's use.

        internal List<BoundType> Parts { get; } = new(); // The abstract parts its storage reaches by value.

        internal int Index { get; set; }

        internal int Low { get; set; }

        internal bool OnStack { get; set; }

        internal bool SelfEdge { get; set; }

        internal bool Cyclic { get; set; }

        internal void Reset(InlineNode key, BoundType? binding, BindingScope scope)
        {
            (this.Declaration, this.Path, this.Identity) = key;
            (this.Binding, this.Scope) = (binding, scope);
            (this.Index, this.Low, this.OnStack, this.SelfEdge, this.Cyclic) = (0, 0, false, false, false);
            this.Parts.Clear();
        }
    }
}
