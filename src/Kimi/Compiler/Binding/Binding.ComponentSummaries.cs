// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Owns the component summaries of the intrinsics judged over OwnedOrigins' components (IntrinsicContract.Components; SPEC 15.2.3, 15.3.5;
// DECISIONS BU-22, R7-M233): per intrinsic K, a node per struct or enum declaration and per associated binding a projection reads (keyed by
// its conformance path, identity and remaining steps, in the path's formals), each summarizing what its storage or Type adds, in its own
// formals, to an instance's K beyond the instance's Type and Origin arguments: whether it excludes K, the propositions `X is K'` it needs
// (Parts) and, in Owned's alone, the `static` it writes, which no judgment asks and OwnsOrigin does (WritesStatic, or StaticLayers where a pair
// layer's case decides), as the least fixed point over the nodes one solve reaches; K's judgment of a nominal instance through it; the sites of the
// located Unsupported_Kd a summary decides (a projection family, F5 (a); the bound; the owner's option 2 for a pair parameter; a later
// step's Contract reference with no unique anti-substitution), each a limit (L) a proof carries until its answer is settled (EndProof), at
// a declaration's stored Type or a binding's record place (BindingSite); and the cause a summary's Error rests on (ICheckCause): the stored
// Type it reads that failed, that Type's failed operand context, or the rejected binding or failed conformance a node reads.
// Input: a declaration's stored shape (AdtDef.Types) with its Binding states; a path's binding (ResolveAssociated) and its published
// verdict (Limit, Unsupported); the leaves of the question asked (TryLeafCapability), an object layer's second question (CompletePayload) and
// the storage a question passes over (KimiLibraryCatalog.ExemptsRawStorage); the summaries of the nodes it reads; for a projection
// whose root is constructed, the one identity judge and its innermost step's specification (ProjectionReading), whose binding is the
// selected row's (SelectedBindings, R7-M245 as amended by O-639 (e) A4; R7-M216 superseded by A4); an abstract argument's owner reading
// where its Type is declared (IsAbstractBinding, PremiseScope; R7-M224).
// Output: Summary; SummaryCapability, K of D<A, o>, which rests on StorageFormation, the formation of the constrained instances D's storage
// writes and names, judged once per declaration in its formals (InstanceFormation); OwnsOrigin, whether a closed Type's OwnedOrigins has an
// Origin; the sites a settled proof needed, which Binding.Check publishes (FailNeededSites, PublishSites); SummaryWalks, the scaling rows'
// measure.
// Invariants: storage and bindings are walked in their node's formals and never instantiated; a node is read by its parts mapped through
// its instance or Subject (a declaration's instance also walks every argument); a node's summary reads its own scope's premises only (a
// declaration node D's, a binding node its path's D + P as its proofs' scope) and no capability work's verdict for an abstract subject (an
// abstract Type's capability is the request boundary's leaf answer, R7-M224 (2); the identity judge's preparation and a route's condition
// on a constructed receiver can still read one); a binding node decides no option 2 on its own formal (its reader does, at the Subject); a
// summary's part asks of a formal, a pair target, a formal's target, a projection based at one or a binder's layer; a summary belongs to
// one capability epoch
// (ClearCapabilityResults ends it); every node is walked at its first read in a solve (Tarjan's visit; a declaration's families are marked
// at its discovery), and a cyclic component's nodes are re-walked from no exclusion to their least fixed point, which the family cut and
// ProjectionBound keep finite; given the marks fixed before a first walk the order changes no summary, except where ProjectionBound's
// family mark is read mid-walk; a warm rebind allocates nothing; a stored callable is walked as the judgment reads it (JudgedForm: a
// Closure's captures and, for Owned, its signature, an Item's signature), never by a bound or inherited argument.
// Must not instantiate storage or a binding, decide Copy, re-derive a leaf rule, record a Language error or cap a result silently.
public sealed partial class Binding
{
    // A projection of more steps makes its summary a family site too (F-a: a conformance binding can lengthen a projection with no
    // projection link), as does a binding read whose key would have more steps; it only yields the located Unsupported_Kd, never a
    // verdict (DECISIONS BU-22).
    private const int ProjectionBound = 64;

    private readonly Dictionary<ComponentNode, ComponentSummary> summaries = new();
    private readonly List<ComponentSummary> summarySet = []; // The declarations the solve in progress discovered, in discovery order.
    private readonly List<ComponentSummary> summaryComponents = []; // Tarjan's stack: the nodes whose component is open.
    private readonly List<ComponentSite> neededSites = [];
    private readonly List<(ComponentSummary Summary, int Slot)> linkPending = [];
    private readonly HashSet<(ComponentSummary Summary, int Slot)> linkSeen = [];
    private readonly TypeMemo<BoundType, uint> summaryParts = new(); // The parts one summary walk met, a bit per intrinsic asked of each, and one 16 above it for a call signature's (Walk).
    private readonly TypeMemo<BoundType, bool> scannedParts = new(); // The parts one storage scan met.
    private ComponentSummary? walkingSummary; // The node whose walk is open, the reader of a node read.
    private bool solvingSummaries;
    private int summaryIndex;
    private int solveWalks;
    private long summaryGrowth;

    // The scaling rows' measure: the most summary walks one solve made in this compilation, first-read walks and component
    // re-walks included (DECISIONS R7-M233).
    internal int SummaryWalks { get; private set; }

    // SPEC 15.2.3, 22.4.3: whether OwnedOrigins of a closed Type, whose every Origin is `static`, has one: one that the Type stores (StoredOrigins,
    // a callable by its own form, so by its signature and never by an argument that it binds), or one that the storage of a declaration it
    // names adds (Owned's summary: a written one, and its parts mapped to the instance, but for those that an argument answers).
    internal bool OwnsOrigin(BoundType type)
    {
        var query = this.scannedParts.Begin(this.storageVersion);
        try
        {
            return this.OwnsOrigin(type, query);
        }
        finally
        {
            this.scannedParts.End(query);
        }
    }

    // Whether `argument` is a formal of the walking binding node's subject declaration (P'): its reader decides option 2 there.
    private static bool OwnFormal(ComponentSummary summary, BoundType argument)
        => summary.Path is { } path && (argument.Kind == BoundTypeKind.Semantics ? argument.Components[0] : argument) is { Kind: BoundTypeKind.Parameter, Symbol: { } formal } &&
            ContainerSlot(path.Type.Declaration, formal) >= 0;

    // A part of a declaration's node that the instance's own Type argument answers, which every reader asks: a formal under the node's own
    // question. A binding node has none: its reader walks no argument.
    private static bool AnsweredByArgument(ComponentSummary summary, (BoundType Type, IntrinsicKind Intrinsic, bool Signature) part)
        => summary.Declaration is not null && part.Intrinsic == summary.Key.Intrinsic && part.Type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection;

    // The number of a declaration's stored Types a node walks: none where the judgment passes over the declaration's own raw pointers (SPEC
    // 15.2.4's one exception), since what such a Type holds beside them is its Type arguments, which every reader asks.
    private static int StoredCount(ComponentSummary summary)
        => summary.Key.Intrinsic == IntrinsicKind.Transferable && KimiLibraryCatalog.ExemptsRawStorage(summary.Declaration) ? 0 : summary.Declaration!.Adt!.Types.Count;

    // SPEC 8.1.1, 8.2.3, 8.7.2, 8.7.3 (DECISIONS BU-22: R2-1's owner-known split): whether a pair argument's outer Semantics, and so its
    // target, is unknown in D's formals: SPEC 8.2.3's abstract Type (a plain formal, a pair target passed whole, a projection) that no
    // premise proves owner (IsAbstractBinding). An owner-proven one is its own target (DirectTarget) and maps exactly; D's own pair whole is
    // no abstract Type and maps to D's target. Option 2's site reads it (MapPart).
    private bool OuterSemanticsUnknown(BoundType argument) => argument.IsAbstractType && this.IsAbstractBinding(argument);

    // SPEC 10.1: whether what a declaration states of `part`, a Type in its own formals, answers the question before any argument is read: its own
    // scope proves it (`T is Owned`). In a selection's view the instance's part then counts as closed: a declared Type's argument
    // (SummaryCapability) and a Function Item's signature (StructuralCapability).
    private bool DeclarationProves(BoundType part, CapabilityWork work, Koto declaration)
        => this.RequestCapability(part, work.Intrinsic, this.ConstraintScope(declaration).SelectionView, QuerySite.Nested) == ConstraintProof.Proven;

    // SPEC 10.1, "projections in them resolved": whether the argument that a projection D stores starts at (`T.(K).Next`) has the property by its own
    // declaration, whatever its own arguments are: asked at that declaration's Type and in its scope, where a `static` that it writes or requires
    // is known; one that the use writes is not read. A binding that starts at a parameter of that declaration again is asked of its argument.
    private bool ArgumentDeclares(BoundType stored, BoundType instance, CapabilityWork work)
    {
        var root = stored;
        while (root.Kind == BoundTypeKind.AssociatedProjection)
        {
            root = root.Components[0];
        }

        if (stored.Kind != BoundTypeKind.AssociatedProjection || root is not { Kind: BoundTypeKind.Parameter, Symbol: { } formal } || ContainerSlot(instance.Symbol!.Declaration, formal) is not (>= 0 and var slot) ||
            instance.Components[slot] is not { Symbol: { Declaration: DeclarationContainerKoto declaration } symbol } argument)
        {
            return false;
        }

        var own = this.SelfType(instance.Symbol);
        var components = this.RentTypes(own.Components.Count);
        try
        {
            for (var i = 0; i < own.Components.Count; i++)
            {
                components[i] = instance.Components[i] is { CarriesAnyOrigin: false } closed ? closed : own.Components[i]; // The Contract reference may name it (`T.(K<U>).Next`).
            }

            components[slot] = this.SelfType(symbol);
            own = this.types.Rebuild(own, components.AsSpan(0, own.Components.Count), own.Origin, (BoundOrigin[])own.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }

        var scope = this.ConstraintScope(declaration);
        return this.StoredType(stored, own) is { } projected &&
            this.CallableContractType(projected, scope) is var bound &&
            (this.RequestCapability(bound, work.Intrinsic, scope, QuerySite.Nested) == ConstraintProof.Proven || this.ArgumentDeclares(bound, argument, work));
    }

    // K of D<A, o> (SPEC 15.2.3): the conjunction (CombineProof, DECISIONS R7-M286) of the summary's verdict (Error, Refuted where
    // it excludes K, Unknown where unresolved) and its parts', then a site (L) above an Unknown. An Error rests on the node that decided
    // it, a limit's Unknown on the limit (ReadVerdict). Each Type argument (member i), Origin argument and mapped part, in that
    // numbering, is a part (CapabilityWork.Part); what the summary decides in D's formals is no part of an instance. SPEC 10.1: in a
    // selection's view an argument has the property that D requires of its parameter: it is Proven where D's own scope proves the parameter; and a
    // stored projection has the one that its argument's declaration gives it (ArgumentDeclares).
    private ConstraintProof SummaryCapability(CapabilityWork work, DeclarationContainerKoto container)
    {
        if (HirTables.Symbol(container) is not { Adt: not null } symbol)
        {
            return ConstraintProof.Unknown;
        }

        var summary = this.Summary(new(work.Intrinsic.Intrinsic, symbol, null, default, null));
        var result = summary.Error ? this.ReadVerdict(ConstraintProof.Error, summary, null)
            : summary.Excludes ? ConstraintProof.Refuted : summary.Unresolved ? ConstraintProof.Unknown : ConstraintProof.Proven;
        var types = work.Type.Components;
        var origins = work.Type.OriginArguments;
        var declared = work.Row.StaticOrigins && work.Scope.ReadsNoOrigin ? this.SelfType(symbol) : null;
        var provisional = false;
        for (var i = 0; i < types.Count; i++)
        {
            // Every complete Type argument is retained, including unused and inherited slots.
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var proof = declared is not null && this.DeclarationProves(declared.Components[i], work, container) ? ConstraintProof.Proven
                : this.RequestCapability(types[i], work.Intrinsic, work.Scope, QuerySite.Nested, signature: work.Signature);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(i, proof, this.ScopeReads.Origin, saved, types[i]);
        }

        for (var i = 0; work.Row.StaticOrigins && i < origins.Count; i++)
        {
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var proof = declared is not null && this.OriginOutlivesAt(declared.OriginArguments[i], BoundOrigin.Static, container, ref provisional) ? ConstraintProof.Proven : this.StaticOrigin(origins[i], work.Scope, work.Slot);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(types.Count + i, proof, this.ScopeReads.Origin, saved, null);
        }

        if (provisional)
        {
            this.ReadBodyBinding(); // D's premises are not readable yet: no final answer.
        }

        // A formal under the work's own question is the Type argument judged above; every other part is mapped (the instance's own) and
        // judged under its own question: the work's, or Sealed (CompletePayload).
        for (int i = 0, part = types.Count + origins.Count; i < summary.Parts.Count; i++)
        {
            if (AnsweredByArgument(summary, summary.Parts[i]))
            {
                continue;
            }

            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var asked = summary.Parts[i];
            var mapped = this.StoredType(asked.Type, work.Type);
            var proof = mapped is null ? ConstraintProof.Unknown
                : declared is not null && asked.Intrinsic == work.Intrinsic.Intrinsic && this.ArgumentDeclares(asked.Type, work.Type, work) ? ConstraintProof.Proven
                : this.SignatureCapability(
                    work, mapped, this.ProveConstraint(mapped, asked.Intrinsic == IntrinsicKind.Sealed ? this.Library.Sealed : work.Intrinsic, work.Scope, QuerySite.Nested), work.Signature || asked.Signature);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(part++, proof, this.ScopeReads.Origin, saved, mapped);
        }

        if (result == ConstraintProof.Proven)
        {
            // The declaration's stored instances are formed once, in its formals (StorageFormation). The instance judged adds only its own
            // formation (InstanceCapability), which proves the declaration's Constraints at its arguments (SPEC 8.6.1, 8.3.3 Finality).
            result = this.RequestCapability(this.SelfType(symbol), work.Intrinsic, this.ConstraintScope(container), QuerySite.Nested, derivation: true);
        }

        return summary.Limits.Count != 0 && result is ConstraintProof.Proven or ConstraintProof.Unknown
            ? this.ReadVerdict(ConstraintProof.Unknown, summary.Limits[0], null) : result;
    }

    private bool OwnsOrigin(BoundType type, uint query)
    {
        return this.StoresStatic(type) || this.StorageOwnsOrigin(type, query);
    }

    private bool StorageOwnsOrigin(BoundType type, uint query)
    {
        // The Type around a Function Item or a Closure does not say that its signature writes `static` (CarriesOriginOrSlot), so each asks its own.
        var callable = type.Kind is BoundTypeKind.FunctionItem or BoundTypeKind.Closure;
        type = this.StoredSignature(type);
        if (this.scannedParts.TryGet(type, query, out _))
        {
            return false;
        }

        if (callable && this.StoresStatic(type))
        {
            return true;
        }

        this.scannedParts.Set(type, query, true);
        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.StorageOwnsOrigin(type.Components[i], query))
            {
                return true;
            }
        }

        if (!JudgedByDeclaration(type) || type.Symbol!.Adt is null)
        {
            return false;
        }

        var summary = this.Summary(new(IntrinsicKind.Owned, type.Symbol, null, default, null));
        for (var i = 0; i < summary.Parts.Count; i++)
        {
            if (!AnsweredByArgument(summary, summary.Parts[i]) && this.StoredType(summary.Parts[i].Type, type) is { } mapped && this.OwnsOrigin(this.types.Settled(mapped), query))
            {
                return true;
            }
        }

        for (var i = 0; i < summary.StaticLayers.Count; i++)
        {
            if (this.StoredType(summary.StaticLayers[i], type) is { } image && this.StoresStatic(image))
            {
                return true;
            }
        }

        return summary.WritesStatic;
    }

    // Whether a closed Type stores `static` (StoredOrigins).
    private bool StoresStatic(BoundType type)
    {
        var use = default(UseScope); // Of a pair layer alone, which no closed Type has.
        foreach (var stored in new StoredOrigins(this, type, ref use, default))
        {
            if (stored.Origin is { Kind: OriginKind.Static })
            {
                return true;
            }
        }

        return false;
    }

    // K's derivation work of a declaration, as Copy's is its declaration's (ComputeCapability): the formation of each constrained
    // instance its storage writes, as written, under its own premises, and that of each declaration its storage names (SPEC 15.3.5
    // Fixed points: once per declaration, in its own Type parameters, never by expanding instantiations; SPEC 8.3.1: storage that
    // writes a Type not shown valid is no evidence). The engine's fixed point covers recursive storage, non-regular included, and an
    // instance whose formation reads an open obligation leaves the work Pending (SPEC 8.3.3).
    private ConstraintProof StorageFormation(CapabilityWork work, BindingSymbol declaration)
    {
        var summary = this.Summary(new(work.Intrinsic.Intrinsic, declaration, null, default, null));
        var result = ConstraintProof.Proven;
        for (var i = 0; i < summary.Instances.Count; i++)
        {
            result = CombineProof(result, this.InstanceFormation(summary.Instances[i], work.Scope, QuerySite.Nested), true);
        }

        for (var i = 0; i < summary.Components.Count; i++)
        {
            var component = summary.Components[i].Declaration!;
            result = CombineProof(result, this.RequestCapability(this.SelfType(component), work.Intrinsic, this.ConstraintScope(component.Declaration), QuerySite.Nested, derivation: true), true);
        }

        return result;
    }

    // SPEC 23.1.1 (DECISIONS BU-76, BU-81): each site a settled proof needed fails its stored Type: in Binding.Check's Final prologue,
    // where a derived use held on it is settled, and again after the producers' loop for the sites its checks needed. The counting
    // records and counts that Use once, as PublishNeededLimits' limits.
    private void FailNeededSites()
    {
        for (var i = 0; this.capabilityMode == BindingMode.Final && i < this.neededSites.Count; i++)
        {
            var use = this.neededSites[i].Use;
            this.Record(use, BindingRequirement.Unsupported, this.FailedInput(this.UnresolvedPart(use)) is { } input ? [input] : []);
        }
    }

    private void ClearNeededSites()
    {
        foreach (var site in this.neededSites)
        {
            site.Needed = false;
        }

        this.neededSites.Clear();
    }

    // A node's summary: outside a solve, solved with every node it reaches; inside one, visited at its first read (S').
    private ComponentSummary Summary(ComponentNode key)
    {
        if (!this.summaries.TryGetValue(key, out var summary))
        {
            this.summaries.Add(key, summary = new(key));
        }

        if (!this.solvingSummaries)
        {
            if (summary.Epoch != this.capabilityEpoch)
            {
                this.SolveSummaries(summary);
            }

            return summary;
        }

        if (summary.Epoch != this.capabilityEpoch)
        {
            this.Discover(summary);
        }

        // A read in Tarjan's order: an unvisited node is visited at once; one whose component is open is read as it stands.
        var reader = this.walkingSummary;
        var visited = summary.Index == 0;
        if (visited)
        {
            this.VisitSummary(summary);
        }

        if (reader is not null && (visited || summary.OnStack))
        {
            reader.Low = Math.Min(reader.Low, visited ? summary.Low : summary.Index);
            reader.SelfEdge |= ReferenceEquals(reader, summary);
        }

        return summary;
    }

    // A solve visits its root, then every declaration its discoveries added and no read visited, in discovery order, each as a root of
    // Tarjan's visit, so a summary of the current epoch is final outside a solve.
    private void SolveSummaries(ComponentSummary root)
    {
        var set = this.summarySet;
        this.solvingSummaries = true;
        try
        {
            this.Discover(root);
            this.VisitSummary(root);
            for (var i = 0; i < set.Count; i++)
            {
                if (set[i].Index == 0)
                {
                    this.VisitSummary(set[i]);
                }
            }
        }
        finally
        {
            this.solvingSummaries = false;
            this.SummaryWalks = Math.Max(this.SummaryWalks, this.solveWalks);
            (this.solveWalks, this.summaryIndex) = (0, 0);
            this.summaryComponents.Clear();
            set.Clear();
        }
    }

    // A node first read in an epoch, at the bottom (no exclusion). A declaration is discovered with every declaration its written storage
    // names, transitively, and their projection links: (D, i) -> (E, j) when D's storage names E with argument j equal to D's formal i,
    // after one layer, extended by projection steps; its families are marked over that discovery's links before any of them is walked (a
    // link cycle through a new declaration stays among the declarations its discovery adds).
    private void Discover(ComponentSummary root)
    {
        var set = this.summarySet;
        var start = set.Count;
        root.Reset(this.capabilityEpoch);
        if (root.Declaration is null)
        {
            return;
        }

        set.Add(root);
        for (var i = start; i < set.Count; i++)
        {
            var summary = set[i];
            var types = summary.Declaration!.Adt!.Types;
            for (var t = 0; t < StoredCount(summary); t++)
            {
                if (HirTables.State(types[t]) != BindingState.Invalid && HirTables.TypeOf(types[t]) is { } stored)
                {
                    var query = this.scannedParts.Begin(this.storageVersion);
                    try
                    {
                        this.Scan(summary, stored, t, query);
                    }
                    finally
                    {
                        this.scannedParts.End(query);
                    }
                }
            }
        }

        this.MarkFamilies(start);
    }

    private void Scan(ComponentSummary summary, BoundType type, int stored, uint query)
    {
        if (this.scannedParts.TryGet(type, query, out _))
        {
            return;
        }

        this.scannedParts.Set(type, query, true);
        if (type.Kind is not (BoundTypeKind.Array or BoundTypeKind.Dictionary) && type.Symbol is { Adt: not null } declaration &&
            declaration.Declaration is DeclarationContainerKoto)
        {
            var key = new ComponentNode(summary.Key.Intrinsic, declaration, null, default, null);
            if (!this.summaries.TryGetValue(key, out var named))
            {
                this.summaries.Add(key, named = new(key));
            }

            if (named.Epoch != this.capabilityEpoch)
            {
                named.Reset(this.capabilityEpoch);
                this.summarySet.Add(named);
            }

            for (var j = 0; j < type.Components.Count; j++)
            {
                var argument = type.Components[j].Kind == BoundTypeKind.Semantics ? type.Components[j].Components[0] : type.Components[j];
                var root = argument;
                while (root.Kind == BoundTypeKind.AssociatedProjection)
                {
                    root = root.Components[0];
                }

                if (root.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection && root.Symbol is { } formal &&
                    ContainerSlot(summary.Declaration!.Declaration, formal.Root) is >= 0 and var slot)
                {
                    summary.Links.Add(new(slot, named, j, argument.Kind == BoundTypeKind.AssociatedProjection, stored));
                }
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.Scan(summary, type.Components[i], stored, query);
        }
    }

    // F5 (a): a projection link on a cycle of links makes a projection family. Its target's projections are not mapped (the cut), and
    // the stored Type naming the link is the site; readers meet it through the summaries they read. Marked over one discovery's slice.
    private void MarkFamilies(int start)
    {
        for (var i = start; i < this.summarySet.Count; i++)
        {
            var summary = this.summarySet[i];
            foreach (var link in summary.Links)
            {
                if (link.Projection && this.Reaches(link.To, link.Index, summary, link.From))
                {
                    link.To.Family = true;
                    this.AddSite(summary, link.Stored);
                }
            }
        }
    }

    private bool Reaches(ComponentSummary from, int slot, ComponentSummary to, int target)
    {
        this.linkPending.Clear();
        this.linkSeen.Clear();
        this.linkPending.Add((from, slot));
        while (this.linkPending.Count != 0)
        {
            var (summary, index) = this.linkPending[^1];
            this.linkPending.RemoveAt(this.linkPending.Count - 1);
            if (ReferenceEquals(summary, to) && index == target)
            {
                return true;
            }

            if (summary.Epoch == this.capabilityEpoch && this.linkSeen.Add((summary, index)))
            {
                foreach (var link in summary.Links)
                {
                    if (link.From == index)
                    {
                        this.linkPending.Add((link.To, link.Index));
                    }
                }
            }
        }

        return false;
    }

    // Tarjan's visit (SummarizeInlineStorage's form, not shared: that one decides a verdict, this one orders a fixed point): the node's
    // walk, then, at a component's root, its members re-walked while a summary grows (a cyclic component only: a node on no cycle reads
    // only finished summaries). A re-walk that reaches a node below the root merges the component into the enclosing one.
    private void VisitSummary(ComponentSummary summary)
    {
        summary.Index = summary.Low = ++this.summaryIndex;
        var start = this.summaryComponents.Count;
        this.summaryComponents.Add(summary);
        summary.OnStack = true;
        this.WalkSummary(summary);
        if (summary.Low != summary.Index)
        {
            return;
        }

        var cyclic = this.summaryComponents.Count - start > 1 || summary.SelfEdge;
        for (var growth = -1L; cyclic && growth != this.summaryGrowth;)
        {
            growth = this.summaryGrowth;
            for (var i = start; i < this.summaryComponents.Count; i++)
            {
                this.WalkSummary(this.summaryComponents[i]);
                summary.Low = Math.Min(summary.Low, this.summaryComponents[i].Low);
            }

            if (summary.Low != summary.Index)
            {
                return;
            }
        }

        for (var i = start; i < this.summaryComponents.Count; i++)
        {
            this.summaryComponents[i].OnStack = false;
        }

        this.summaryComponents.RemoveRange(start, this.summaryComponents.Count - start);
    }

    // One walk of a node, adding what it finds, as one query of summaryParts: a declaration's storage, or a binding node's Type (its
    // remaining steps over the binding) in its path's Scope. A growth moves summaryGrowth, which a cyclic component's root reads.
    private void WalkSummary(ComponentSummary summary)
    {
        this.solveWalks++;
        var before = (summary.Excludes, summary.Error, summary.Unresolved, summary.Family, summary.WritesStatic, summary.StaticLayers.Count, summary.Parts.Count, summary.Limits.Count);
        var reader = this.walkingSummary;
        this.walkingSummary = summary;
        var query = this.summaryParts.Begin(this.storageVersion);
        try
        {
            if (summary.Declaration is not { } declaration)
            {
                this.WalkStored(summary, null, summary.Steps ?? this.ResolveAssociated(summary.Path!, summary.Identity).Type, 0, query);
                return;
            }

            var types = declaration.Adt!.Types;
            for (var t = 0; t < StoredCount(summary); t++)
            {
                this.WalkStored(summary, types[t], HirTables.TypeOf(types[t]), t, query);
            }
        }
        finally
        {
            this.summaryParts.End(query);
            this.walkingSummary = reader;
            if (before != (summary.Excludes, summary.Error, summary.Unresolved, summary.Family, summary.WritesStatic, summary.StaticLayers.Count, summary.Parts.Count, summary.Limits.Count))
            {
                this.summaryGrowth++;
            }
        }
    }

    // A node's stored Type (a declaration's Field with its syntax, a binding node's Type), as the stored walk judged an instantiated
    // Field: one that failed (FailedStoredType) is Error resting on its node where that is an Invalid syntax or the failed operand
    // context's node (held as it is: Invalid by BU-75's contract, which SettleDerivedUses checks), the only causes a held use settles on
    // (DECISIONS BU-75, BU-76); a missing-information syntax (G2204), none, an unbound or unresolved one, is Unknown; else walked.
    private void WalkStored(ComponentSummary summary, Koto? syntax, BoundType? stored, int site, uint query)
    {
        var failed = this.FailedStoredType(syntax, stored);
        if (failed is not null && (!ReferenceEquals(failed, syntax) || HirTables.State(failed) == BindingState.Invalid))
        {
            summary.Fail(failed);
        }
        else if (stored is null || failed is not null || this.OperandContexts(stored).Unresolved)
        {
            summary.Unresolved = true;
        }
        else
        {
            this.Enter(summary, stored, summary.Key.Intrinsic, site, query, false);
        }
    }

    // A Type that a node's walk enters: a stored Type, a part mapped through its Subject or what a projection reads. Owned's summary also has
    // the written `static` that one stores, which no judgment asks (each passes) and OwnsOrigin does.
    private void Enter(ComponentSummary summary, BoundType type, IntrinsicKind intrinsic, int stored, uint query, bool signature)
    {
        if (intrinsic == IntrinsicKind.Owned && !summary.WritesStatic)
        {
            this.AddStatic(summary, type);
        }

        this.Walk(summary, type, intrinsic, stored, query, signature);
    }

    // Adds each `static` that a Type stores in the node's formals (StoredOrigins): stored in every instance (WritesStatic), or in the borrow
    // cases of a binder alone (Case), where the image of its pair layer in the instance has it or not (StaticLayers).
    private void AddStatic(ComponentSummary summary, BoundType type)
    {
        var use = new UseScope(summary.Path is { } path ? JudgedAt(path.Scope) : summary.Declaration!.Declaration);
        foreach (var stored in new StoredOrigins(this, type, ref use, default))
        {
            if (stored.Origin is not { Kind: OriginKind.Static })
            {
                continue;
            }

            if (stored.Case == BorrowPattern.None)
            {
                summary.WritesStatic = true;
                return;
            }

            summary.AddStaticLayer(stored.Type);
        }
    }

    // `type is intrinsic` for a component of the node's storage or Type, as the capability engine decomposes it (StructuralCapability), in
    // the node's formals; `signature`: it stands in a callable's call signature (SPEC 15.2.3), so a projection met there is a part with the
    // signature's one more proof. A component met outside one is walked again if it was met in one alone.
    private void Walk(ComponentSummary summary, BoundType type, IntrinsicKind intrinsic, int stored, uint query, bool signature = false)
    {
        var outside = 1u << (int)intrinsic;
        var asked = signature ? outside << 16 : outside;
        this.summaryParts.TryGet(type, query, out var met);
        if ((met & (asked | outside)) != 0)
        {
            return;
        }

        this.summaryParts.Set(type, query, met | asked);
        if (this.TryLeafCapability(type, intrinsic, out var leaf))
        {
            summary.Excludes |= leaf == ConstraintProof.Refuted;
            if (leaf == ConstraintProof.Error)
            {
                summary.Fail(this.InvalidOperandContext(type)!); // Sealed's alone: the target's declaration failed, on which the node rests.
            }

            return;
        }

        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            this.WalkProjection(summary, type, intrinsic, stored, query, signature);
            return;
        }

        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection)
        {
            summary.AddPart(type, intrinsic, false); // A formal or a pair target: required as a Type argument, mapped by a binding node's reader.
            return;
        }

        if (type.Kind == BoundTypeKind.SemanticsApplication && intrinsic != IntrinsicKind.Owned)
        {
            this.AddPairLayer(summary, type, intrinsic, stored, query);
            return;
        }

        if (CompletePayload(type, intrinsic) is { } payload)
        {
            this.Walk(summary, payload, IntrinsicKind.Sealed, stored, query);
        }

        if (JudgedByDeclaration(type))
        {
            if (type.Symbol!.Adt is null)
            {
                summary.Unresolved = true;
                return;
            }

            if (type.Components.Count != 0 && type.Symbol!.Declaration is DeclarationContainerKoto { ConstraintNodes.Count: > 0 })
            {
                summary.AddInstance(type);
            }

            this.ReadNode(summary, new(intrinsic, type.Symbol!, null, default, null), type, stored, query, signature);
            return;
        }

        // A callable is the form that the question reads (JudgedForm); one whose signature is not readable is the located limit at the stored
        // Type. An Origin part is judged by the capability proof (StaticOrigin), not summarized.
        if (this.JudgedForm(type, IntrinsicContract.Of(intrinsic), BoundOrigin.Static) is not { } form)
        {
            this.AddSite(summary, stored);
            return;
        }

        for (var i = 0; i < form.Components.Count; i++)
        {
            this.Walk(summary, form.Components[i], intrinsic, stored, query, signature || form.Kind == BoundTypeKind.Function);
        }
    }

    // SPEC 8.15.2, 15.2.4 (DECISIONS R7-M642): a binder's layer `s/X`, under a question that the layer itself answers beside X (Owned asks X
    // and an Origin alone): Transferable's `s` refutes as `rc` or `raw` and needs X Sealed as an object layer, Sealed's refutes as any but
    // `owner`. The reader knows `s`, so the layer is a part for every X (a binding node's reader walks no argument that would show it), and X
    // is walked beside it where the question reads components. Of a concrete X the layer adds only whether X is Sealed, so one layer per
    // binder and that answer stands for the others, and a recursion that grows X ends. An abstract X keeps its own layer; one that can grow
    // without end below `s` (a projection past ProjectionBound or over a constructed Type, a layer within the layer) is the located limit.
    private void AddPairLayer(ComponentSummary summary, BoundType layer, IntrinsicKind intrinsic, int stored, uint query)
    {
        var target = layer.Components[0];
        if (IntrinsicContract.Of(intrinsic).Components)
        {
            this.Walk(summary, target, intrinsic, stored, query);
        }

        if (this.TryLeafCapability(target, IntrinsicKind.Sealed, out var complete))
        {
            if (complete == ConstraintProof.Error)
            {
                summary.Fail(this.InvalidOperandContext(target)!);
                return;
            }

            for (var i = 0; i < summary.Parts.Count; i++)
            {
                if (summary.Parts[i] is ({ Kind: BoundTypeKind.SemanticsApplication } kept, var asked, _) && asked == intrinsic && ReferenceEquals(kept.Symbol, layer.Symbol))
                {
                    if (this.TryLeafCapability(kept.Components[0], IntrinsicKind.Sealed, out var other) && other == complete)
                    {
                        return;
                    }
                }
            }
        }
        else
        {
            var steps = 0;
            for (; target.Kind == BoundTypeKind.AssociatedProjection; target = target.Components[0])
            {
                steps++;
            }

            if (steps > ProjectionBound || target.Kind is not (BoundTypeKind.Parameter or BoundTypeKind.TargetProjection))
            {
                summary.Family |= steps > ProjectionBound;
                this.AddSite(summary, stored);
                return;
            }
        }

        summary.AddPart(layer, intrinsic, false);
    }

    // A node read under its instance or Subject (S', P): its summary (visited at its first read), whose bits and limits join the reader's
    // and whose parts are mapped through the Subject (MapPart). A declaration's instance also walks every argument (SPEC 15.2.3 counts
    // each) and maps the parts that no argument answers (AnsweredByArgument); a binding node walks no argument and maps every part, since a
    // projection's value is its binding's Type, which stores only the formals it names, and lends the reader the declarations its Type names
    // (StorageFormation). A family member's parts are not mapped (the cut).
    private void ReadNode(ComponentSummary summary, ComponentNode key, BoundType subject, int stored, uint query, bool signature)
    {
        var node = this.Summary(key);
        summary.Excludes |= node.Excludes;
        summary.Unresolved |= node.Unresolved;
        summary.WritesStatic |= node.WritesStatic;
        if (node.Error)
        {
            summary.Fail(node.Use);
        }

        for (var i = 0; i < node.Limits.Count; i++)
        {
            summary.AddLimit(node.Limits[i]);
        }

        if (node.Declaration is not null)
        {
            summary.AddComponent(node);
            for (var i = 0; i < subject.Components.Count; i++)
            {
                this.Walk(summary, subject.Components[i], key.Intrinsic, stored, query, signature);
            }
        }
        else
        {
            for (var i = 0; i < node.Components.Count; i++)
            {
                summary.AddComponent(node.Components[i]);
            }
        }

        var count = node.Family ? 0 : node.Parts.Count;
        for (var i = 0; i < count; i++)
        {
            if (!AnsweredByArgument(node, node.Parts[i]))
            {
                this.MapPart(summary, node.Parts[i], subject, stored, query, signature);
            }
        }

        for (var i = 0; i < node.StaticLayers.Count; i++)
        {
            if (this.Image(node.StaticLayers[i], subject) is { } image)
            {
                this.AddStatic(summary, image);
            }
        }
    }

    // A part of a node's summary under a Subject. The summary is a kept fact, so its mapping belongs to no trial that walks it first: a
    // formation that forms none under a layer (DECISIONS BU-240; `s/Box<t/X>` at an unknown `t`) counts no write there and reads no case of an
    // open search (InSplitCase).
    private BoundType? Image(BoundType part, BoundType subject)
    {
        var trial = (this.splitOpen, this.unformedWrites);
        this.splitOpen = false;
        var mapped = this.StoredType(part, subject);
        (this.splitOpen, this.unformedWrites) = trial;
        return mapped;
    }

    // A node's part mapped through its Subject (StoredType) and walked by the reader (P, P'). Option 2 (owner, 2026-10-21) on a part based
    // at a pair target or laid by a binder, met through projections and such layers: the Subject's argument for that pair maps exactly where
    // owner-proven in its declaring scope (OuterSemanticsUnknown); at the walking binding node's own formal it maps untested and stays that
    // node's part, its reader deciding at its own Subject; else the obligation is not recorded and the reading node's site is the limit.
    // Where the mapping forms none under a layer (Image), the walk of the layer's target meets the same `t/X`, whose site is the limit.
    private void MapPart(ComponentSummary summary, (BoundType Type, IntrinsicKind Intrinsic, bool Signature) part, BoundType subject, int stored, uint query, bool signature)
    {
        for (var pair = part.Type; ; pair = pair.Components[0])
        {
            if (pair is { Kind: BoundTypeKind.TargetProjection, Symbol.Kind: BindingSymbolKind.SemanticsTarget } or { Kind: BoundTypeKind.SemanticsApplication } &&
                ContainerSlot(subject.Symbol!.Declaration, pair.Symbol!.Root) is >= 0 and var slot && slot < subject.Components.Count &&
                (pair.Symbol!.Selected is { } selected ? this.StoredType(selected, subject) : subject.Components[slot]) is { } whole &&
                !OwnFormal(summary, whole) && this.OuterSemanticsUnknown(whole))
            {
                this.AddSite(summary, stored);
                return;
            }

            if (pair.Kind is not (BoundTypeKind.AssociatedProjection or BoundTypeKind.SemanticsApplication))
            {
                break;
            }
        }

        if (this.Image(part.Type, subject) is { } mapped)
        {
            this.Enter(summary, mapped, part.Intrinsic, stored, query, signature || part.Signature);
        }
        else
        {
            summary.Unresolved = true;
        }
    }

    // The reading (SPEC 8.2.3, 8.6.1, 15.3.5 Fixed points; DECISIONS R7-M233): a projection at a by-value position of a node's walk. An
    // abstract root makes it a part of the node (past ProjectionBound, the family site). Else its innermost step over the constructed root
    // is read (ProjectionReading, the step the inline walk shares): Failed is Error resting on the outcome's Rest (a rejected binding's
    // record place where that failed, else its clause; a selection's rest, O-639 (e) A4-2); a Type with no Subject is read again with the remaining steps applied to it; a Type with
    // a Path is that binding's node under the Subject (ReadBinding); Pending, Undecided or none is Unknown.
    private void WalkProjection(ComponentSummary summary, BoundType projection, IntrinsicKind intrinsic, int stored, uint query, bool signature)
    {
        var step = projection;
        var later = 0;
        while (step.Components[0].Kind == BoundTypeKind.AssociatedProjection)
        {
            step = step.Components[0];
            later++;
        }

        if (step.Components[0].IsAbstract)
        {
            if (later >= ProjectionBound)
            {
                summary.Family = true; // F-a's closure: the located Unsupported_Kd at the stored Type, never a verdict.
                this.AddSite(summary, stored);
            }
            else
            {
                summary.AddPart(projection, intrinsic, signature);
            }

            return;
        }

        var outcome = this.ProjectionReading(step, summary.Path?.Scope ?? this.ConstraintScope(summary.Declaration!.Declaration), QuerySite.Nested);
        if (outcome is { Failed: true, Rest: { } rest })
        {
            summary.Fail(rest);
        }
        else if (outcome.Type is not { } type)
        {
            summary.Unresolved = true;
        }
        else if (outcome.Subject is null)
        {
            this.Enter(summary, this.WithInnermost(projection, later, type), intrinsic, stored, query, signature);
        }
        else
        {
            this.ReadBinding(summary, outcome, projection, intrinsic, later, stored, query, signature);
        }
    }

    // A binding read under its Subject: the published verdicts first (V: its record place failed, Error resting on it; a root path's
    // Limit or OCC-X, a limit carried in Limits), else its node keyed by the path, the identity and the later steps over its binding
    // (Antisubstitute; none or several is the named limit at the reading node's site; more than ProjectionBound steps, the reading node's
    // family site), read by its parts mapped through the Subject. An inherited path's node is its source's (InheritedBindingSource) under
    // the base clause's instance.
    private void ReadBinding(ComponentSummary summary, in ProjectionOutcome outcome, BoundType projection, IntrinsicKind intrinsic, int later, int stored, uint query, bool signature)
    {
        var (path, identity, subject) = (outcome.Path!, outcome.Identity, outcome.Subject!);
        while (path.InheritedBase is { } inheritedBase)
        {
            if (this.InheritedBindingSource(path, identity, out _) is not { } source || this.StoredType(inheritedBase, subject) is not { } instance)
            {
                summary.Unresolved = true;
                return;
            }

            (path, identity, subject) = (source.Source, source.Original, instance);
        }

        if (this.BindingSite(path, identity) is { } site && HirTables.State(site) == BindingState.Invalid)
        {
            summary.Fail(site); // V: the binding's specification failed (its formation's record): Error resting on it.
        }
        else if ((path.RootPath.Limit ?? (path.Unsupported ? path : null)) is { } limit)
        {
            summary.AddLimit(limit);
        }
        else if (this.ResolveAssociated(path, identity).Type is not { } binding)
        {
            summary.Unresolved = true;
        }
        else if (later > 0 && later + Steps(binding) > ProjectionBound)
        {
            summary.Family = true; // N2: a key past ProjectionBound is the reading node's family site, as an abstract root's (F-a).
            this.AddSite(summary, stored);
        }
        else if ((later == 0 ? binding : this.LaterSteps(projection, later, binding, subject, this.SelfType(path.Type))) is not { } type)
        {
            this.AddSite(summary, stored); // The named limit (DECISIONS R7-M233; PLAN G1775).
        }
        else
        {
            this.ReadNode(summary, new(intrinsic, null, path, identity, later == 0 ? null : type), subject, stored, query, signature);
        }

        static int Steps(BoundType type)
        {
            var steps = 0;
            while (type.Kind == BoundTypeKind.AssociatedProjection)
            {
                type = type.Components[0];
                steps++;
            }

            return steps;
        }
    }

    // A projection's `later` steps above its innermost one, applied to `inner` as written: the innermost step read a Type with no Subject.
    private BoundType WithInnermost(BoundType projection, int later, BoundType inner)
        => later == 0 ? inner : this.WithComponent(projection, 0, this.WithInnermost(projection.Components[0], later - 1, inner));

    // A projection's `later` steps above its innermost one, applied to its binding `inner` in the subject declaration's formals (`self`'s
    // arguments): each step's Contract reference by its unique anti-substitution from the Subject (Antisubstitute), null where one has
    // none or several.
    private BoundType? LaterSteps(BoundType projection, int later, BoundType inner, BoundType subject, BoundType self)
    {
        if (later == 0)
        {
            return inner;
        }

        if (this.LaterSteps(projection.Components[0], later - 1, inner, subject, self) is not { } below)
        {
            return null;
        }

        var result = this.WithComponent(projection, 0, below);
        return projection.Components.Count != 2 ? result
            : this.Antisubstitute(projection.Components[1], subject, self) is { } reference ? this.WithComponent(result, 1, reference) : null;
    }

    // N1' (SPEC 8.3.3, 8.6.1; DECISIONS R7-M233): the one Type r over the subject declaration's formals (`self`'s arguments), Self and closed
    // Types that the Subject substitutes to `type`: a subterm equal to one Subject argument is that argument's formal, any other is kept
    // (closed) or rebuilt. Null when there is none (an abstract part in no Subject argument) or several (a subterm equal to a closed
    // argument, to two arguments, or to one that contains another): never a chosen one. Interned subterms compared by identity; no proof.
    private BoundType? Antisubstitute(BoundType type, BoundType subject, BoundType self)
    {
        var arguments = subject.Components;
        var match = -1;
        for (var i = 0; i < arguments.Count; i++)
        {
            if (ReferenceEquals(type, arguments[i]))
            {
                if (match >= 0 || !type.HasAbstractPart)
                {
                    return null;
                }

                match = i;
            }
        }

        if (match >= 0)
        {
            for (var i = 0; i < arguments.Count; i++)
            {
                if (i != match && Contains(type, arguments[i]))
                {
                    return null;
                }
            }

            return self.Components[match];
        }

        if (type.Components.Count == 0)
        {
            return type.HasAbstractPart ? null : type;
        }

        var result = type;
        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.Antisubstitute(type.Components[i], subject, self) is not { } component)
            {
                return null;
            }

            result = this.WithComponent(result, i, component);
        }

        return result;

        static bool Contains(BoundType type, BoundType part)
        {
            if (ReferenceEquals(type, part))
            {
                return true;
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                if (Contains(type.Components[i], part))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void AddSite(ComponentSummary summary, int stored) => summary.AddLimit(this.OwnSite(summary, stored));

    // The site of the node's own record place, reused across passes: a declaration's stored Type, or a binding node's BindingSite.
    private ComponentSite OwnSite(ComponentSummary summary, int stored)
    {
        var count = summary.Declaration?.Adt!.Types.Count ?? 1;
        if (summary.OwnSites.Length != count)
        {
            summary.OwnSites = new ComponentSite?[count];
        }

        var site = summary.OwnSites[stored] ??= new(this.neededSites);
        site.Use = summary.Declaration is { } declaration ? declaration.Adt!.Types[stored] : this.BindingSite(summary.Path!, summary.Identity);
        return site;
    }

    // A node of the summary graph (DECISIONS R7-M233): the intrinsic it asks of a struct or enum declaration, by its symbol, or of an
    // associated binding, by its conformance path and identity with the read projection's remaining steps over it (Steps: an interned
    // projection in the path's formals, null when none remains).
    private readonly record struct ComponentNode(IntrinsicKind Intrinsic, BindingSymbol? Declaration, BoundConformancePath? Path, BoundRequirement Identity, BoundType? Steps);

    // A link of the projection-link graph: D's formal From reaches argument Index of To, through projection steps when Projection.
    private readonly record struct ComponentLink(int From, ComponentSummary To, int Index, bool Projection, int Stored);

    // A node's summary, the cause its Error rests on: the one node its walk read that decided it (a stored Type, its operand context, or a
    // rejected binding's node), DECISIONS R7-M233.
    private sealed class ComponentSummary(ComponentNode key) : ICheckCause
    {
        public Koto Use { get; private set; } = null!;

        internal ComponentNode Key { get; } = key;

        internal BindingSymbol? Declaration => this.Key.Declaration;

        internal BoundConformancePath? Path => this.Key.Path;

        internal BoundRequirement Identity => this.Key.Identity;

        internal BoundType? Steps => this.Key.Steps;

        internal int Epoch { get; private set; } = -1;

        internal bool Excludes { get; set; }

        internal bool Error { get; private set; }

        internal bool Unresolved { get; set; }

        // A projection family member (F5 (a)) or past the bound: its parts are not mapped by its readers.
        internal bool Family { get; set; }

        // Whether its storage or Type names an Origin of its own, a written `static`, in every instance (SPEC 15.2.3; Owned's node alone, OwnsOrigin).
        internal bool WritesStatic { get; set; }

        // The pair layers of its formals that a `static` is written on, whose slot exists where the binder is a borrow (SPEC 8.1.2): one for
        // each binder, as a layer's target has its own parts (Owned's node alone).
        internal List<BoundType> StaticLayers { get; } = [];

        // The propositions `Type is Intrinsic` that its walk leaves to its reader: of the formals, pair targets, formals' targets,
        // projections based at one and binders' layers (AddPairLayer) that it reaches by value; Signature: a projection met in a callable's
        // call signature, whose reader has the signature's one more proof of it (SPEC 15.2.3); one met outside too is a part of its own.
        internal List<(BoundType Type, IntrinsicKind Intrinsic, bool Signature)> Parts { get; } = [];

        // The instances of generic declarations with Constraints that its storage writes, in its formals, and the declarations its
        // storage names: what its storage's formation is judged over, once (StorageFormation). Nothing is mapped in from a component.
        internal List<BoundType> Instances { get; } = [];

        internal List<ComponentSummary> Components { get; } = [];

        // Its own sites, the path limits it read and those of the nodes it reads, in the order met; a requiring check rests on the first.
        internal List<ICheckCause> Limits { get; } = [];

        internal List<ComponentLink> Links { get; } = [];

        // A site per stored Type of the declaration (one for a binding node), reused across passes.
        internal ComponentSite?[] OwnSites { get; set; } = [];

        internal int Index { get; set; }

        internal int Low { get; set; }

        internal bool OnStack { get; set; }

        internal bool SelfEdge { get; set; }

        public void Rest()
        {
        }

        internal void Fail(Koto use)
        {
            if (!this.Error)
            {
                this.Error = true;
                this.Use = use;
            }
        }

        internal void AddPart(BoundType type, IntrinsicKind intrinsic, bool signature)
        {
            foreach (var part in this.Parts)
            {
                if (part.Intrinsic == intrinsic && part.Signature == signature && ReferenceEquals(part.Type, type))
                {
                    return;
                }
            }

            this.Parts.Add((type, intrinsic, signature));
        }

        internal void AddStaticLayer(BoundType layer)
        {
            if (!this.StaticLayers.Exists(x => ReferenceEquals(x.Symbol, layer.Symbol)))
            {
                this.StaticLayers.Add(layer);
            }
        }

        internal void AddInstance(BoundType type)
        {
            if (!this.Instances.Contains(type))
            {
                this.Instances.Add(type);
            }
        }

        internal void AddComponent(ComponentSummary component)
        {
            if (!ReferenceEquals(component, this) && !this.Components.Contains(component))
            {
                this.Components.Add(component);
            }
        }

        internal void AddLimit(ICheckCause limit)
        {
            if (!this.Limits.Contains(limit))
            {
                this.Limits.Add(limit);
            }
        }

        internal void Reset(int epoch)
        {
            this.Epoch = epoch;
            this.Excludes = false;
            this.Error = false;
            this.Unresolved = false;
            this.Family = false;
            this.WritesStatic = false;
            this.StaticLayers.Clear();
            (this.Index, this.Low, this.OnStack, this.SelfEdge) = (0, 0, false, false);
            this.Parts.Clear();
            this.Instances.Clear();
            this.Components.Clear();
            this.Limits.Clear();
            this.Links.Clear();
        }
    }

    // A record place whose summary is unsupported (a projection family, the bound, the owner's option 2, a later step's reference with
    // no unique anti-substitution), or BU-22's located limit of another reader (a capability's unreadable instance or call signature; the
    // written callee of a call whose step five a Semantics case's own premises leave Unknown, CheckCaseConstraints, G944; a document-local
    // function's clause read before its step's pass began, UnboundClause, PLAN G2497); one Unsupported_Kd at Use.
    private sealed class ComponentSite(List<ComponentSite> needed) : ICheckCause
    {
        public Koto Use { get; set; } = null!;

        internal bool Needed { get; set; }

        public void Rest()
        {
            if (!this.Needed)
            {
                this.Needed = true;
                needed.Add(this);
            }
        }
    }
}
