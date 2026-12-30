// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding (P2-P5s, COMPILER_ARCHITECTURE "Target pipeline"): the entry of the pass that resolves the selected syntax and publishes its facts.
// - Responsibility: Bind(mode): its runs and passes through the pass driver (Binding.Passes.cs: BeginBind, then each run's BeginRun
//   and passes, each pass ResetPass, Index, BindDeclarations, BindBodies, ValidateBoundDeclarations, Check and, in a Final pass,
//   WalkLints over its modules), then the conformance table's sweep (ImplTable.Sweep); CheckBound repeats Check on a Final pass;
//   Invalidate revokes the latest pass after an edit. Each step lives in its concern's file (Binding.<Concern>.cs); this file holds the
//   entry points, the state the concerns share and the order of the declaration, body and validation steps.
// - Inputs: the compilation's source modules, the embedded Kimi library (Library) and the mode.
// - Outputs: Result, Issues, Obligations, LibraryImports, the Type context (Types), the facts published to readers outside Binding
//   (Semantics; the HIR tables and Plans), and the diagnostics ReportDiagnostics records (Binding.Diagnostics.Report.cs).
// - Invariants: a pass is never reentered; a pass that does not finish leaves no Result, and the later phases' facts are discarded
//   when a pass starts; storage is reused across passes (ResetPass, Binding.Pass.cs). The published per-pass lists (nodes, issues,
//   derived issues, obligations, imports, the effect obligations' sources, the Contract shapes, the effect bounds and the import
//   declarations) are parts (PassPart, Binding.Passes.cs): a pass writes the part the driver hands it, the
//   library pass LibraryLayer.Part and the program pass Binding's own (PLAN G949 S1-r1b), and a reader outside a pass reads the
//   composed views, both parts.
// - Prohibitions: no read of Mir or the Backend (COMPILER_ARCHITECTURE "Dependency rules"); readers outside Binding use its published
//   facts, never its private state.

/// <summary>Owns reusable Binding storage and updates semantic fields on the existing Koto tree.</summary>
public sealed partial class Binding
{
    // BindDeclarations' header ranks (HeaderRank; PLAN G2426).
    private const int DeclarationRank = 0;
    private const int RootRank = 1;
    private const int BodyRank = 2;

    private readonly Compilation compilation;
    private readonly KeptScopes scopes;

    private readonly DeclaredSymbols symbols;
    private readonly InferenceBatches associatedInference;
    private readonly TyCtxt types;

    // The headers the running BindDeclarations has left for BindDocumentLocalDeclarations (HeaderRank: every rank but DeclarationRank), in
    // declaration order: the first header walk fills it, so the later ranks walk no other node. Emptied after its last reader.
    private readonly List<BindingSymbol> laterHeaders = new();

    // The running pass's part (PassPart), which its steps write; the driver hands it over (EnterPass), Binding's own between Binds.
    private List<Koto> nodes;
    private List<BindingIssue> issues;
    private List<LibraryImport> libraryImports;
    private List<BindingObligation> obligations;
    private HashSet<ObligationKey> obligationSet;
    private List<(Koto Node, BindingState Before, BindingState State)> foreignFailures;
    private bool running;

    // The edit counter: Invalidate alone advances it, never a pass, so an edit column (StampedColumn following EditCounter) holds across
    // passes and reads absent after an edit until its first write.
    private ulong edit;

    internal Binding(Compilation compilation, KimiLibrary library)
    {
        if (library.Target != compilation.TargetTriple)
        {
            throw new InvalidOperationException($"A Binding for `{compilation.TargetTriple.Value}` is given the library of `{library.Target.Value}` (InternalInvariant; PLAN G949 Stage 2 U3).");
        }

        this.compilation = compilation;
        this.Library = library;
        this.impls = new(this.Library.Layer.Impls);
        this.types = new(this, this.Library);
        this.symbols = new(this);
        this.scopes = new(this);
        this.originAtoms = new(this);
        this.openOrigins = new(this);
        this.associatedOrigins = new(this);
        this.shapeContractHeads = new(this);
        this.objectErasures = new(this);
        this.deferredDefaults = new(this);
        this.enumConstructions = new(this);
        this.copyDeclarations = new(this);
        this.copyByType = new(this);
        this.deferredConstraints = new(this);
        this.matches = new(this);
        this.adaptations = new(this);
        this.associatedInference = new(this);
        this.implicitConstructorDecisions = new(this);
        this.specializationsByOriginal = new(this);
        this.specializations = new(this);
        this.virtualEffectBounds = new(this);
        this.overrideEntries = new(this);
        this.virtualOverrides = new(this);
        this.originDeclarations = new(this);
        this.discoveredOrigins = new(this);
        this.initializerOrigins = new(this);
        this.propertyCalls = new(this);
        this.storageProjections = new(this);
        this.propertyUpdateInputs = new(this);
        this.indexerCalls = new(this);
        this.viewRangeCalls = new(this);
        this.rangeCalls = new(this);
        this.resolvedKeys = new(this);
        this.aliasTargets = new(this);
        this.importedContainers = new(this);
        this.pairFollows = new(this);
        this.implicitPairFollows = new(this);
        this.effectBoundRejections = new(this);
        this.receiverOperations = new(this);
        this.reachedThroughBorrow = new(this);
        this.inferredArrayLengths = new(this);
        this.arrayInferenceShapes = new(this);
        this.resultContexts = new(this);
        this.uniqIndexing = new(this);
        this.requirementGroups = new(this);
        this.memberSelections = new(this);
        this.inferredConstructionTargets = new(this);
        this.qualificationStops = new(this);
        this.formationCauses = new(this);
        this.judgedOccurrences = new(this);
        this.resolvedSlices = new(this);
        this.matchPlans = new(this);
        this.indexedPatterns = new(this);
        this.rests = new(this);
        this.prerequisiteVisits = new(this);
        this.duplicateDeclarations = new(this);
        this.resolvingTypes = new(this);
        this.synthesizedCalls = new(this);
        var (own, layer) = (this.programPart, this.Library.Layer.Part);
        this.nodesView = new(own.Nodes, layer.Nodes);
        this.issuesView = new(own.Issues, layer.Issues);
        this.derivedIssuesView = new(own.DerivedIssues, layer.DerivedIssues);
        this.obligationsView = new(own.Obligations, layer.Obligations);
        this.libraryImportsView = new(own.Imports, layer.Imports);
        this.virtualDeclarationsView = new(own.VirtualDeclarations, layer.VirtualDeclarations);
        this.callableEffectUsesView = new(own.CallableEffectUses, layer.CallableEffectUses);
        this.boundedRequirementsView = new(own.BoundedRequirements, layer.BoundedRequirements);
        this.importDeclarationsView = new(own.ImportDeclarations, layer.ImportDeclarations);
        (this.Issues, this.Obligations, this.LibraryImports, this.DerivedIssues) = (this.issuesView, this.obligationsView, this.libraryImportsView, this.derivedIssuesView);
        this.ImportDeclarations = this.importDeclarationsView;
        this.EnterPass(this.ProgramPass);
    }

    /// <summary>Gets the latest pass summary. Results are replaced by the next Bind.</summary>
    public BindingResult Result { get; private set; }

    /// <summary>Gets the compiler-designated requirement identities for this compilation.</summary>
    public KimiLibrary Library { get; }

    /// <summary>Gets final failures; provisional passes do not publish missing-name diagnostics.</summary>
    public IReadOnlyList<BindingIssue> Issues { get; }

    /// <summary>Gets requirements to discharge during subsequent semantic analysis.</summary>
    public IReadOnlyList<BindingObligation> Obligations { get; }

    /// <summary>Gets the valid foreign import declarations of the latest pass (SPEC 22.6), in source order.</summary>
    internal IReadOnlyList<LibraryImport> LibraryImports { get; }

    /// <summary>Gets the facts this Binding publishes to readers outside Binding: the program pass's nodes (BoundNodes).</summary>
    internal SemanticQuery Semantics => field ??= new(this.compilation, this, this.programPart.Nodes, this.symbols, this.impls);

    /// <summary>Gets the Type context: interned Types and substitutions.</summary>
    internal TyCtxt Types => this.types;

    /// <summary>Checks the latest final Binding without resolving names or rebuilding the tree.</summary>
    /// <returns>The final semantic completeness summary.</returns>
    public BindingResult CheckBound()
    {
        if (!CompilerThread.IsCurrent)
        {
            return CompilerThread.Run(this, static s => s.CheckBound());
        }

        if (this.Result.Mode != BindingMode.Final)
        {
            throw new InvalidOperationException("Bound checking requires a final Binding pass.");
        }

        // The program pass's Check publishes both kinds of failure again, on the part the fields hold between Binds, Binding's own; the
        // library pass's records stay in the layer's part.
        this.issues.Clear();
        this.derivedIssues.Clear();
        this.Check(BindingMode.Final);
        return this.Result = this.ComposeResult();
    }

    /// <summary>Rebinds all selected syntax, reusing nodes, symbols, types, scopes, and collection capacity.</summary>
    /// <param name="mode">Whether this is a provisional or final pass.</param>
    /// <returns>The current pass summary.</returns>
    public BindingResult Bind(BindingMode mode)
    {
        if (!CompilerThread.IsCurrent)
        {
            return CompilerThread.Run((this, mode), static s => s.Item1.Bind(s.mode));
        }

        if (this.running)
        {
            throw new InvalidOperationException("Binding cannot be reentered.");
        }

        this.running = true;
        try
        {
            this.BeginBind(mode);
            if (this.Run(mode))
            {
                this.Result = this.ComposeResult();
            }

            // A refused library pass (Run false; PLAN G949 Stage 2 U2a, C2) leaves no Result, as a pass that does not finish.
            this.impls.Sweep(); // No identity or path an edit removed is kept (PLAN G949, DECISIONS BU-220).
            return this.Result;
        }
        finally
        {
            this.EnterPass(this.ProgramPass); // Between Binds, and after a throw, the fields hold Binding's own part.
            this.running = false;
            this.producing = false; // A pass that did not finish produced none.
        }
    }

    internal bool IsRunning => this.running;

    // Whether a node's plans are the current pass's: the node resolved by the running or the last completed pass, not an earlier one.
    internal bool IsCurrent(Koto node) => HirTables.State(node) == BindingState.Resolved && (this.running || this.Result != default);

    internal void Invalidate()
    {
        // A Bind in progress rebuilds everything it published; clearing its state midway would lose its own issues.
        if (this.running)
        {
            return;
        }

        // An edit revokes the program pass of the latest Bind, exactly as the next Bind discards it, unless no pass has finished since the
        // last revocation; the frozen library is never revoked (PLAN G949 S1-1: a source edit never reaches it). Between Binds the
        // fields hold the program pass's part.
        if (this.Result != default)
        {
            this.Result = default;
            this.BeginRun();
            this.ResetPass(BindingMode.Provisional);
        }

        // The facts kept across unchanged passes are revoked by every edit, also after a pass that did not finish (a Bind that throws
        // leaves no result): associated Origin parameters of the edited trees (the edit families: the edit counter's advance leaves every
        // module's edit columns stale, StampedColumn), local regions, member paths (keyed by SyntaxIds the edit renumbers), item contexts
        // with the atoms their plans hold at library binders (programAtoms, G949 ruling 205 N4), the signature parts as written
        // (writtenParts, and programParts at frozen library signatures) and the Type context's view memos.
        this.edit++;
        this.localRegions.Clear();
        this.memberPaths.Clear();
        this.writtenParts.Clear();
        this.programParts.Clear();
        this.functionItemContexts.Clear();
        this.programAtoms.Empty();
        this.types.ResetViews();
    }

    // SPEC 9.3, 8.13.2 (PLAN G2426, G2437, G2588): a header's rank in BindDeclarations: a function declared in an executable body after every
    // step of the Container declarations: one in its document's top-level statements, a root function (SPEC 6.1.1, 22.4.1), then one in a
    // definition's body (a function's, a Closure's or an accessor's), whose header reads what the functions around it declare; every other
    // header before them. A header names no Origin of a local around it (SPEC 15.3.4); a length that reads one's Type
    // binds that local first (SPEC 9.6).
    private static int HeaderRank(BindingSymbol symbol) => symbol switch
    {
        { Kind: BindingSymbolKind.Function, DeclaringBody.Definition: not null } => BodyRank,
        { Kind: BindingSymbolKind.Function, DeclaringBody.IsBody: true } => RootRank,
        _ => DeclarationRank,
    };

    // A declaration step's walk over the ranks lowest to highest (BindDeclarations): a declaration's rank is its HeaderRank, a node with no
    // symbol's is DeclarationRank.
    private static bool InRanks(BindingSymbol? symbol, int lowest, int highest)
        => (symbol is null ? DeclarationRank : HeaderRank(symbol)) is var rank && rank >= lowest && rank <= highest;

    // Declarations, Constraints, Contracts, headers, storage and signatures, before any body is bound.
    private void BindDeclarations(BindingMode mode)
    {
        // Source guards are all indexed now; a removed guard may have become an arm body.
        // Try arms are indexed later, so retain their Pattern scopes until binding finishes.
        this.PruneCandidateScopes();
        this.HoldConformanceConditions(); // SPEC 8.6.1: an owe before the publication is held for it (PublishConformanceConditions).
        this.PrepareOriginDeclarations();
        this.BindSchemas();
        this.PrepareAssociatedOrigins();
        this.PrepareAliases();
        this.PrepareContracts();
        this.BindConstraints();
        this.clausesBindable = true;
        this.VerifyEarlyObjectForms();
        this.RegisterInheritedConformances();
        this.FormAliases(); // SPEC 18.2.1: a target's length may read a constant through a base whose argument is a projection, which the registration answers.
        this.PrepareInheritedScopes(); // SPEC 8.8.2, PLAN G651 a2 (form M): the heir scopes at the end of the registrations.
        this.BindTypeOriginContracts();
        this.PrepareAssociatedInference();
        this.VerifyCollisions(); // ContractAgreement: SPEC 8.6.1, 8.9.1 on completed headers (8.6.3)
        this.JudgeHeldClauses(); // AssociatedTypes: SPEC 8.5.1, a held specification clause's records after completion
        this.PrepareCases();
        this.BindDeclarationHeaders();
        this.PrepareBuiltinTargets();
        this.ValidateVirtualDeclarations();
        this.ValidateLayoutFragments();
        this.ValidateBaseDeclarations();

        // SPEC 15.3.2, 15.3.3 (O-757 (A); PLAN G2426): every Type's formation exists before any body binds, by this order, so a stored
        // Property's accessors bind after it (with the bodies, BindStoredParts), and so do a body's functions' Constraints and headers
        // (HeaderRank). The order is the rule; a read before the publication by no ordered step is G2427's to note (PLAN G2427).
        this.PublishStatedTypes();
        this.FormDeferredLayers();
        this.PublishFormations();
        this.PrepareStorage();
        this.StateContainerClauses(); // SPEC 8.5.4 (PLAN G2498): before the slots, any comparison or any inheritance reads a signature's relations.
        // SPEC 5.7, 15.3.5: the slots' requirements exist before inline layouts substitute instances, and after every relation that a virtual's
        // body is given but its conformances' conditions, whose publication solves again.
        this.ComputeSlotProperties();
        // SPEC 8.3.3, 23.1.2 (PLAN G2588, G2628): the steps over the Container declarations' ranks, the gates a body reads among them (the
        // capabilities, the proofs from contractHeadersReady, the groups' shape contracts), all before any body. Before them
        // only the initializer of a length's static binds, where it may be a constant (MayBeConstant): constant arithmetic, and a path behind
        // a projection, a constant or not.
        this.ValidateInlineLayouts();
        this.ValidateSignatures(DeclarationRank, DeclarationRank);
        this.PrepareVirtualOverrides();
        this.ValidateContractDeclarations(DeclarationRank, DeclarationRank);
        this.PrepareEffectBounds();
        this.contractHeadersReady = true; // The proofs answer from here on (ProofsAnswer).
        this.JudgeHeaderDefaults();
        this.VerifyConformances();
        this.VerifyEarlyProjections();
        this.SettleVirtualOverridePremises(); // R7-C2c2 c2-4: a refuted inherited condition fails the override (SPEC 6.4.3).
        this.JudgeContractSelves(mode); // SPEC 8.2.3: over verified conformances, before a premise `T is C` is judged, which rests on its record.
        _ = this.SettlePremiseFailures(mode, DeclarationRank, DeclarationRank);
        this.PublishConformanceConditions(); // SPEC 8.6.1: over formed bindings and premises, before any body's use (PLAN G2242).

        // SPEC 8.5.5: before a base's instance, a constructor's selection or a body reads one (PLAN G3725).
        if (this.SettleUndecidedValues())
        {
            _ = this.SettlePremiseFailures(mode, DeclarationRank, DeclarationRank); // A premise over a value that failed fails with it.
        }

        this.KeepProjections();
        this.FillVTables();
        this.CompleteImplicitConstructors();
        this.PrepareSpecializations(DeclarationRank, DeclarationRank); // SPEC 8.13.2: each inherits its original's clauses, which are complete from here on.
        this.CompleteDuplicateGroups(DeclarationRank, DeclarationRank); // After PrepareSpecializations, the pass's last pairwise duplicate check (Index declared every scope).
        this.MakeLibraryAccessorFunctions(); // The library's facts a program may demand, complete before any body (PLAN G949 S1-e).
        this.FormLibrarySignatures();
        this.BindDocumentLocalDeclarations(mode);
        this.EndConformanceConditions();
    }

    // SPEC 9.3, 8.13.2 (PLAN G2426, G2437, G2588): the functions declared in a body, after every step of the Container declarations. The root
    // functions are complete before any nested one, as every other declaration is: a nested header reads the names that a root specialization
    // around it inherits. So each rank takes every step before the next; ValidateLibraryImports' walk meets a root function's attribute.
    // The steps behind a rank's headers judge the rank's own functions, but two reach further: the settle fails a premise of any rank over a
    // conformance that PublishConformanceConditions refused, and the cut before it drops the filings that a failed premise left stale. So a rank
    // without a function leaves the steps out only where the settle before it, behind the publication, failed nothing and the change signal stands:
    // a filing stale for another reason (a witness scope filled again) would form again the same (PLAN G3857).
    // A header's supply writes its own scope, and so does an effect selector's (PrepareCallableEffects), so the identity filings made
    // under an earlier serial are cut where these writers end, before SettlePremiseFailures reads them, as the capability phase's first
    // publication cuts the Container ranks' (E27-BOUND (P), G2588).
    private void BindDocumentLocalDeclarations(BindingMode mode)
    {
        var settled = false;
        for (var rank = RootRank; rank <= BodyRank; rank++)
        {
            this.BindBodyFunctionConstraints(rank);
            if (!this.BindLaterHeaders(rank) && settled && this.environmentsJudged == this.invalidations)
            {
                continue;
            }

            this.ValidateSignatures(rank, rank);
            this.ValidateContractDeclarations(rank, rank);
            this.PrepareCallableEffects(rank, rank);
            this.ForgetUnkeptClosures(); // E27-BOUND (P): the writers above moved their scopes' views (G2588)
            settled = !this.SettlePremiseFailures(mode, rank, rank);
            this.PrepareSpecializations(rank, rank);
            this.CompleteDuplicateGroups(rank, rank);
        }

        this.laterHeaders.Clear();
        this.ValidateLibraryImports(); // Reads the C-layout fact and the prepared storage (SPEC 22.6).
    }

    // DeclarationRank's headers, in declaration order; a later rank's symbol goes to laterHeaders. The pass's function and Property nodes
    // and their ranks are the Index's, so no later step adds one.
    private void BindDeclarationHeaders()
    {
        this.laterHeaders.Clear(); // A run that a throw ended left its own.
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (HirTables.Symbol(this.nodes[i]) is not { Kind: BindingSymbolKind.Function or BindingSymbolKind.Property } symbol || !ReferenceEquals(symbol.Declaration, this.nodes[i]))
            {
                continue;
            }

            if (HeaderRank(symbol) == DeclarationRank)
            {
                this.BindHeader(symbol);
            }
            else
            {
                this.laterHeaders.Add(symbol);
            }
        }
    }

    // One later rank's headers and stated clauses, in declaration order. False: the rank has none.
    private bool BindLaterHeaders(int rank)
    {
        var bound = false;
        for (var i = 0; i < this.laterHeaders.Count; i++)
        {
            if (HeaderRank(this.laterHeaders[i]) == rank)
            {
                this.RefuseInheritedNames(this.laterHeaders[i].Declaration);
                this.BindHeader(this.laterHeaders[i]);
                _ = this.StateClauses(this.laterHeaders[i].Declaration);
                bound = true;
            }
        }

        return bound;
    }

    // The pass's bodies: its source modules', then, when it binds the library, the library's declarations it binds
    // (IntrinsicContract.BindsDeclaration).
    private void BindBodies()
    {
        foreach (var module in this.pass.Sources)
        {
            this.BindNode(module.RootKoto, this.scopes[module.RootKoto]);
        }

        if (this.pass.Library is not { } library)
        {
            return;
        }

        var libraryRoot = library.RootKoto;
        for (var i = 0; i < libraryRoot.NestedContainers.Count; i++)
        {
            var declaration = libraryRoot.NestedContainers[i];
            if (HirTables.Symbol(declaration) is { } symbol && IntrinsicContract.BindsDeclaration(symbol.Intrinsic))
            {
                this.BindNode(declaration, this.Library.Scope);
            }
        }

        for (var i = 0; i < libraryRoot.Members.Count; i++)
        {
            this.BindNode(libraryRoot.Members[i], this.Library.Scope);
        }
    }

    // BindBodies' walk into a container, part of the pass order: its members, nested Types, generated function and implicit constructor.
    // SPEC 23.1.2 (DECISIONS G52-1): each is its own declaration, and the container's verdict reads no binding result of them, so they are
    // bound with its site suspended: none is its prerequisite, and one that rests on a syntax recovery leaves the container's
    // own record. Its generic parameters, bases and Constraints stay in the frame (BindNodeCore), since its own checks read them.
    private void BindContainedDeclarations(DeclarationContainerKoto container, BindingScope scope)
    {
        var outer = this.SuspendSite();
        try
        {
            for (var i = 0; i < container.Members.Count; i++)
            {
                this.BindNode(container.Members[i], scope);
                this.BindStoredParts(container.Members[i], scope);
            }

            for (var i = 0; i < container.NestedContainers.Count; i++)
            {
                this.BindNode(container.NestedContainers[i], scope);
            }

            if (container.IsRoot && container.Kotonoha.GeneratedFunction is { } generated)
            {
                this.BindNode(generated, scope);
            }

            if (container is StructKoto { ImplicitConstructor: { } constructor })
            {
                this.BindNode(constructor, scope);
            }
        }
        finally
        {
            this.EndSite(outer);
        }
    }

    // Declaration checks that need the bound bodies: Origin requirements, API access, certificates and witnesses.
    private void ValidateBoundDeclarations(BindingMode mode)
    {
        this.PrunePatternScopes();
        this.PruneMatchPlans();
        this.ClearCapabilityResults();
        this.ValidateOriginRelations();
        this.ValidateAssociatedApplications();
        this.ValidateCopyDeclarations(mode);
        this.ValidateStorageOrigins();
        this.ValidateApiAccess(mode);
        // Base constraints need capability evidence; propagate failures before certificates.
        this.ValidateBaseDeclarations(mode);
        this.ReportInheritedInlineCycles(); // After the base clauses' own checks (DIAGNOSTICS rule 4).
        this.RevalidateImplicitConstructors();
        // Property certificates must include final Origin and declaration API validity.
        this.ValidateProperties(mode);
        this.ValidateConformances(mode);
        this.ValidateConstraintUses(mode);
        this.ClearCapabilityResults();
        this.CollectCallableEffectUses();
        // The declarations' own judgments, once each, after the clauses' records that they read. A failure here fails its declaration with a
        // record, so a verdict formed before it differs only in a rejected program (SPEC 23.1.2; DECISIONS Q13).
        this.ValidateClosedTypeConstraints(mode);
        this.ValidateDeclarationProjectionInputs(mode);
        this.ValidateContractAncestors(mode);
        this.ValidateConstraintEnvironments(mode, DeclarationRank, BodyRank);
        this.ClearCapabilityResults();
        this.ValidateIterationWitnesses();
        this.ValidateExpressionProjectionInputs(mode);
        this.CompleteEnumAcquisitions();
        this.CompletePatternAcquisitions();
        this.CompleteIterationAcquisitions();
        if (mode == BindingMode.Final)
        {
            this.CompleteAliasWarnings();
        }

        this.ValidateVirtualOverrideConditions();
        this.GuardPendingVirtualDeclarations();
    }

    /// <summary>The pass counter a pass family's column follows (StampedColumn, DECISIONS BU-220): storageVersion, which ResetPass
    /// advances.</summary>
    internal readonly struct PassCounter : IStampCounter
    {
        public static ulong Of(Binding binding) => binding.storageVersion;
    }

    /// <summary>The edit counter an edit family's column follows (StampedColumn, DECISIONS BU-220): edit, which only Invalidate
    /// advances.</summary>
    internal readonly struct EditCounter : IStampCounter
    {
        public static ulong Of(Binding binding) => binding.edit;
    }
}
