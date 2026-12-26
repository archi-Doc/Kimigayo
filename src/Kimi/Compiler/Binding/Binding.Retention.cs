// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The computation behind TyCtxt.Retains, under its contract (TyCtxt.Retention.cs): a contract's Origin atoms and carriers
// (Binding.Retention.Atoms.cs), the premises its callee's body is checked under in one premise environment (its instantiated own part,
// then the premise catalog's walk outward from its binder's parent), the relations of its erased callables, and the rows
// (Binding.Retention.Rows.cs). Each entry point, Retains for a callee's contract and RetainsErased for an erased callable's, runs its
// own steps between BeginRetention and EndRetention. The computation's views (retentionViews) are its own state: the callee's declared
// reading (Kept) and the instance's reading (Instantiated: the premise scope TyCtxt read it under and the view's cases restricted to the
// pair binders the call reads, TyCtxt.CasesOf). Only Retains and RetainsErased set them, at their entry, from their own argument; EndRetention resets
// them, so outside a computation the cases are unset (distinct from the empty view []) and a read of them is an InternalInvariant
// (RetentionView.Cases). The cases are read only at the walk's direct calls of the producer (HeldRun, StoredRun, RetentionType, or the
// `view` a walk position already takes); the producer and A5's key path never read the field. No computation starts while one is open.
// The erased signature (an instantiated signature Type with the Binder of its per-call Origins: a handed callable's HandedCallable, an
// erased callee's ErasedCallee; DECISIONS R4-M154, Revision 9) is the one representation of a callable whose implementation the call
// cannot see:
// - Responsibility: what such a callable relates: each fixed Origin of an input outlives each fixed Origin of an output
//   (AddErasedRelations), and the fixed Origins of its inputs are one where an output names a per-call Origin (JoinLent), both read from its
//   signature alone; and, for an erased callee, what its declaration's own clauses state (AddClausePremises).
// - Inputs: the instantiated signature Type and the declaration whose syntax binds its per-call Origins, its Binder: a Function Type's
//   FunctionTypeKoto (BoundType.Binder, null where it binds none), a requirement's or a Virtual's own declaration, a Property
//   accessor's Binder (BoundAccessor.Binder: its declaration, else its Property's), never the accessor's FunctionKoto. TyCtxt.ErasedCallee
//   gives one for a requirement or Virtual callee on an abstract Self, TyCtxt.Retains for a
//   Value callee's signature, and HandedSignatures (with TyCtxt.RequirementSignatures) and HandedCallables for each callable a contract
//   hands its body.
// - Outputs: the relations (premise edges) the contract's environment takes.
// - Invariants: an Origin is per-call exactly when it is an input or parameter Origin whose binder is the signature's Binder (IsFixed);
//   any other Origin but `static` (a contract Type argument's, the calling contract's own) and a carrier's hidden Origins are fixed.
// - Prohibitions: no reader decides by a declaration's kind (IsRequirement, IsVirtual, a MIR callee kind or the syntax) whether a callee
//   is erased or an Origin per-call; each reads the pair.
public sealed partial class Binding
{
    // RetentionState's value once the pass's bodies are bound and checked: outside every region version within a run.
    internal const int RetentionComplete = int.MaxValue;

    // The occurrences in the contract being computed (RetentionAtom), the callables it hands its body (HandedCallable: its Callable bounds
    // and requirements, then the Function parts its Types hold, the list TyCtxt completes before the computation; Compose reads their Declared
    // in the callee's kept view and their records, PLAN G2301; the relations their Signature's) and each
    // carrier's node, reused.
    private readonly List<RetentionAtom> retentionAtoms = new();
    private readonly List<HandedCallable> retentionHanded = new();
    private readonly Dictionary<BoundType, int> retentionCarriers = new(ReferenceEqualityComparer.Instance);

    // NeverFinite's walk and the regions it has read, reused.
    private readonly List<BoundOrigin> finiteWork = new();
    private readonly HashSet<BoundOrigin> finiteReached = new(ReferenceEqualityComparer.Instance);

    // The local regions AddRegionMeet has read, and the (part, layer above) pairs AddEnvironmentPremises has entered, in the retention
    // computation being made (EndRetention clears them), reused.
    private readonly HashSet<BoundOrigin> retentionRegions = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(BoundType Type, int Above)> retentionEnvironments = new();

    // The ReachedNode of each part that names what an abstract part hides (HiddenParts: a carrier, an associated projection with Origin
    // arguments; DECISIONS R4-M154, Revision 3): the storage a value of it may refer to that the body does not own, reached only by a
    // relation whose output is a writable carrier position (an erased writer's, AddErasedRelations) and, for a projection, by its sources
    // (ReachedNode), which fills the Abstract entry (the storage walk's Abstract positions); a carrier's own node (retentionCarriers) is
    // its value's. Reused.
    private readonly Dictionary<BoundType, int> retentionReachedNodes = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundType> retentionHides = new(); // HiddenParts' answers, a stack: each caller reads its run and removes it.

    // LendRelations' nodes of one entry, reused: what its result lends, and the lending inputs' storage.
    private readonly List<int> retentionLending = new();
    private readonly List<int> retentionLenders = new();

    // The Origins the call's Type arguments, Self and declaring Type bring (Instantiation), reused.
    private readonly HashSet<BoundOrigin> retentionInstantiated = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ExecutableBody, BoundOrigin> solvedLocals = new(); // Solve's atom for each body.

    // EvidenceAt's answers, which a requirement's own record and each record that is handed the requirement ask (AddEvidence), at their
    // state (RetentionState), kept as they are (ForgetRecords).
    private readonly Dictionary<(BoundConstraint Atom, BindingScope Scope, int State), (HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> Owed, HashSet<BoundConstraint> Callables, List<BoundType> Selves, List<List<EvidencePath>> ByPath)> retentionEvidence = new();

    // The walked signature as its declaration writes it (DeclareSignature): its inputs, then its result, each the declared counterpart
    // the walks pair with an instantiated position (StorageAt.Signature, RetentionAtom.Signature; DECISIONS BU-113); empty for an erased
    // signature and where the declaration's parameters are not the contract's inputs (a `drop`'s receiver). Reused.
    private readonly List<BoundType> retentionDeclared = new();

    // The (subject, Contract) premises whose requirement signatures HandedSignatures has listed, and the Types the contract reaches
    // (Reach), as a set and in the order reached (the walk's list: the signature's first), and the forms in the callee's view of the
    // Types the walk has walked (its set key only, never read outside the walk), reused.
    private readonly HashSet<(BoundType Subject, BindingSymbol Contract)> retentionContracts = new();
    private readonly HashSet<BoundType> retentionReached = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundType> retentionWalk = new();
    private readonly HashSet<BoundType> retentionForms = new(ReferenceEqualityComparer.Instance);

    // The associated declarations whose bounds that walk has read, each at a Contract reference and a subject that something names; null: one for all others (HandedAssociated).
    private readonly HashSet<(BindingSymbol Associated, BoundType Reference, BoundType? Subject)> retentionAssociated = new();

    // The Types that a clause or the signature names, or an identity that a walked Contract supplies, and their parts, by form (Name); and the projections that the walk went on to.
    private readonly HashSet<BoundType> retentionNamedParts = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<BoundType> retentionSteps = new(ReferenceEqualityComparer.Instance);
    private readonly List<(BoundType Subject, BindingSymbol Contract)> retentionPassed = new(); // The subjects that nothing had named when the walk met them (HandedLate).

    // The positions the atom walk of the contract or erased signature being walked has met (RetentionWalk), so each is walked once.
    private readonly HashSet<(BoundType Type, RetentionAtom At, OriginVariance Variance, bool Callable)> retentionPositions = new();
    private readonly HashSet<(BoundType Type, RetentionAtom At)> retentionStored = new(); // StoredLayers' visits, once per Type and position.

    // G408B-16, G408B-17: the subjects of the findings a walk of the computation left undecided, from the walks that list its handed
    // callables before it opens (TyCtxt.HandedSubjects: HandedSignatures' and TyCtxt.InstanceParts', each list beginning them empty) to
    // its rows: where a walk met a state past its bound where it asks and never entered it within the bound (Enters, the walks' Past
    // reads), the Type of the value the missing finding concerns: the argument for the input fold and Hidden, `position` for Writes,
    // the declared Type for ViewedDeclared, each part TyCtxt.HandedCallables left unentered past HandedBound, and each Type whose premise
    // rows HandedSignatures read cut at the round bound (SPEC 8.3.3, G1406-70).
    // The contract is Deep (its rows, CallRetention.IsDeep) only where a holder the rows name and one of these subjects can carry a Loan or
    // an address (HolderCarries, AnyCarries, after RetentionRows): a finding about a value that carries neither retains nothing, whatever
    // the walk would have found, and elsewhere no verdict reads it (G408B-6 (3)). Cleared when the computation ends (EndRetention); the
    // list's subjects, read before it opens, begin it.
    // Each subject carries the cases of the view it was read in (its writer's RetentionView.Cases), the one member MayCarry reads.
    private readonly List<(BoundType? Type, PairCase[] Cases)> retentionPast = new();

    // SPEC 15.6.4's abstract-Type sentence (DECISIONS BU-66): the computation is an erased callee's own (RetainsErased), whose
    // implementation may retain any input at any abstract part (Binding.Retention.Rows.cs, Storages' erased arm, HiddenFill); a handed callable's
    // rows are composed by its record (Binding.Retention.Handed.cs).
    private bool retentionErased;
    private bool retentionLimit; // Whether a walk of the computation was incomplete (CallRetention.Limit).
    private bool retentionUnformed; // Whether a side of a premise that the computation read does not form at its instance.
    private bool retentionUnsupported; // Whether the computation read a Limited premise table (PremiseClassesOf; CallRetention.Unsupported).
    private BoundOrigin?[] retentionLocals = []; // BarFinite's answers by node, reused.
    private OriginAtomKind[] retentionNodeKinds = [];

    // The views Identical judges in (SPEC 8.2.3: identity in the body the comparison stands in), set once per computation: the callee's
    // constraint scope for its kept reading (its declared Types: Parametric, OutputRetention.Handed), and for the instantiated one the
    // scope TyCtxt read the instance under, the one decision of whose premises the instance's Types are read under (TyCtxt.Retains:
    // the calling definition's where the call brings an abstract part, else the callee's own; a Value callee's declaration's). An erased
    // signature declares no Type of its own, so it has no kept view (a read of its cases is an InternalInvariant): nothing is composed there, and
    // a callable it is handed is compared in the instantiated view alone, as everywhere a Type is asked as the call binds it. Each view also holds its
    // cases (RetentionView.Cases): Instantiated the instance's, Kept the callee's declared reading's (KeptCases). Only Retains and
    // RetainsErased set them, at their entry, from their own argument; EndRetention resets them.
    private (RetentionView Kept, RetentionView Instantiated) retentionViews;

    // Whether the running pass's bodies are bound and checked (RunPass after Check; StartPass clears it): true between Binds.
    private bool retentionComplete;

    // The key field of TyCtxt's retention memo (DECISIONS G570): until the pass's bodies are bound and checked, the region graph's version,
    // which only rises within a run, so distinct states have distinct keys; Complete afterwards, which no mid-binding answer has.
    internal int RetentionState => this.retentionComplete ? RetentionComplete : this.regionVersion;

    // The retention computations begun (BeginRetention), a test-visible work count (TyCtxt.Record's fixpoint: records computed per round).
    internal int RetentionWork { get; private set; }

    // The closures that compared the paths of a conformance (ProvenByEach), for the records' evidence and for what a Type gives (Common), a
    // test-visible work count.
    internal int EvidenceCloseWork { get; private set; }

    // CI-F3 R3-Q1 (DECISIONS R7-M208): the cases of a callee's kept reading (Kept; the subjects HandedSignatures reads before the
    // computation), whose Types are written over its definition's binders (DeclareSignature): [], since a call's cases speak of the caller's
    // binders (R4-M246), but for a Closure that no instance holds (`types` null), whose binders are the caller's own: the call's.
    internal static PairCase[] KeptCases(FunctionKoto callee, Subst? types, PairCase[] cases)
        => DeclaredTarget(callee, types) is null ? cases : [];

    // Whether an Origin is a per-call Origin of an erased signature or, at any depth, a meet of one (SPEC 15.4.3: an elided result's).
    internal static bool NamesPerCall(BoundOrigin? origin, Koto? binder)
    {
        for (var i = 0; origin is not null && i < origin.Operands.Count; i++)
        {
            if (NamesPerCall(origin.Operands[i], binder))
            {
                return true;
            }
        }

        return origin is { Kind: OriginKind.Input or OriginKind.Parameter } && binder is not null && ReferenceEquals(origin.Binder, binder);
    }

    // SPEC 15.6.4: the retention of a callee's contract whose inputs and result are instantiated (a function, or the closure or item a
    // Value call names), under the premises its body is checked under: its own part, its clauses substituted under the declaring Type,
    // the relations its own Constraint scopes supply as the call instantiates them (AddConstraintPremises; o757 2c-R: retention holds every
    // relation the body that runs may assume), and the catalog's walk from its binder's parent outward. An output retains an input when
    // the premises entail that an atom of the input outlives an atom of the output, or when both name one carrier. Its Callable bounds
    // (HandedSignatures), instantiated as its inputs, are erased callables its body may call. `types`: the call's Subst (null: a Value
    // callee's declared signature), whose Type
    // arguments, Self and declaring Type bring the Origins a fit may relate under the call's solved Origins (Instantiation). Each local
    // region its premises name is read at its value (AddRegionMeet), for every callee. `held`: the instance that holds a Value callee
    // (TyCtxt.HeldType; null on the declared path), read by ExtractHeldPremises, which enters its premises as an input's and reads the
    // walk under it; never one of `inputs`, the declaring Type (types?.Declaring) or its Origins
    // (Instantiation). `clauses`: the Subst its own clauses and the Types its where clause names are read under: `types`, or an Item's (a
    // Closure states none). `bounds`: HandedSignatures' callables and declared parts, each instantiated as its inputs (its Signature, TyCtxt's
    // HandedInstances) beside its declared signature, then the parts of the instance's Types no entry's Signature is (TyCtxt.InstanceParts,
    // Declared null); the subjects of those walks (TyCtxt.HandedSubjects, the same query's) begin the computation's (retentionPast).
    // `kept`: the kept reading's cases (KeptCases), those HandedSignatures read the subjects in. `view`: the instantiated reading
    // (TyCtxt.Retains): the scope TyCtxt read the instance under (TyCtxt.InstanceScope) and the view's cases.
    internal CallRetention Retains(
        FunctionKoto callee,
        ReadOnlySpan<BoundType> inputs,
        BoundType result,
        Subst? types,
        Subst? clauses,
        BoundType? held,
        ReadOnlySpan<HandedCallable> bounds,
        PairCase[] kept,
        RetentionView view)
    {
        var use = OriginBinder(callee);
        var declaring = types?.Declaring;
        var target = DeclaredTarget(callee, types);
        OriginPremiseEnvironment? environment = null;
        try
        {
            this.retentionPast.AddRange(this.types.HandedSubjects);
            this.retentionViews = (new(this.ConstraintScope(callee), kept, ShownTypes.Kept), view);
            this.DeclareSignature(callee, target, inputs);
            environment = this.BeginRetention(use, callee, view.Premises!, inputs, result);
            this.retentionParts.Clear();
            foreach (var type in types is null ? [] : types.Types)
            {
                this.Instantiation(type);
            }

            this.Instantiation(types?.Self);
            this.Instantiation(declaring);
            this.CollectOriginResolvers(environment);
            this.OwnPremises(environment, callee, inputs, result, declaring);
            this.HandedPremises(environment, bounds);
            this.AddClausePremises(environment, use, clauses);
            this.AddInstancePremises(environment, callee, types);
            if (callee.IsRequirement && types is { Self.HasAbstractPart: false, Declaring: not null })
            {
                this.AddEvidence(environment, types, OriginPremiseRule.Evidence);
            }

            if (this.retentionLimit)
            {
                return CallRetention.Limit;
            }

            var nodes = this.RetentionNodes(environment);
            this.ExtractHeldPremises(environment, use.Parent, held);
            this.AddFormPremises(environment);
            this.AddOwnedParts(environment);
            for (var node = 0; node < environment.Closure.NodeCount; node++)
            {
                // Each local region the premises name, below a raw layer or under a held instance included, is read at its value or
                // sources (SPEC 15.3.6: a local `s = H.init(t: t, ...)` is an H<Eq{..}>{..} over its own regions, whose Eq `==` relates
                // the contract's Origins only through their values; PLAN G2045).
                this.AddRegionMeet(environment, environment.Closure.Origin(node));
            }

            this.BarFinite(environment, use, use);
            return this.RetentionRows(environment, nodes, inputs, result, callee);
        }
        finally
        {
            this.EndRetention(environment);
        }
    }

    // An erased signature's retention (its instantiated inputs and result, and the `callee` it calls, ErasedCallee): it reads its own
    // well-formedness, the clauses that the callee's Binder states (AddClausePremises: an erased callee's public contract binds every
    // implementation, SPEC 15.6.4) under the Type or Contract reference that declares it (null for a Function value and a destruction, which
    // state none), the relations its own Constraints supply where a call's substitution names it (AddConstraintPremises; SPEC 15.6.4,
    // o757 2c-R: a requirement's, a virtual's), and the relations of its fixed Origins (AddErasedRelations, JoinLent), which make the
    // premises of `view`'s scope, the one its Types are read under (TyCtxt.InstanceScope), redundant except for its pair layers' admitted cases.
    // The declaring Type's own formation does not enter: a virtual's comes with its receiver's, and a Contract reference's relates fixed
    // Origins alone, which JoinLent joins.
    // Its implementation is unknown, so any abstract part of its outputs may hold each raw source's own value (rule 3, the owner's
    // reading of SPEC 15.6.4; DECISIONS BU-66).
    // `bounds`: the Function parts its Types hand it (TyCtxt.InstanceParts, Declared null: no declaration states them), whose subjects
    // (TyCtxt.HandedSubjects) begin the computation's; it has no premise walk (HandedSignatures). `view`: the instantiated
    // reading that its inputs and result are formed in; it has no declared Type, so no kept reading.
    internal CallRetention RetainsErased(
        ReadOnlySpan<BoundType> inputs,
        BoundType result,
        in ErasedCallee callee,
        ReadOnlySpan<HandedCallable> bounds,
        RetentionView view)
    {
        OriginPremiseEnvironment? environment = null;
        try
        {
            this.retentionDeclared.Clear();
            this.retentionPast.AddRange(this.types.HandedSubjects);
            this.retentionViews = (default, new(view.Premises, view.Cases, callee: view.Callee, solved: view.Solved)); // ShownTypes.Instance: its implementation is written for one binding, also where a contract's own reading hands it.
            if (callee.Binder is FunctionKoto declaration)
            {
                this.DeclareSignature(declaration, HirTables.Symbol(declaration), inputs); // Read by the atom walk alone (RetentionAtom.Own).
            }

            environment = this.BeginRetention(view.Premises!.Owner, null, view.Premises, inputs, result);
            this.retentionErased = true; // Before any ReachedNode, which reads it: the implementation itself writes what a projection hides.
            this.retentionDeclared.Clear();
            this.OwnPremises(environment, null, inputs, result, null);
            this.HandedPremises(environment, bounds);
            this.AddClausePremises(environment, callee.Binder, callee.Types);
            this.AddInstancePremises(environment, callee.Types is null ? null : callee.Binder, callee.Types); // A Function value's, an abstract F's and a destruction's state none.
            if (this.retentionLimit)
            {
                return CallRetention.Limit;
            }

            var nodes = this.RetentionNodes(environment);
            this.AddErasedRelations(environment, 0, callee.Binder, OriginPremiseRule.Input);
            if (callee.Relates)
            {
                this.JoinLent(environment, 0, callee.Binder, OriginPremiseRule.Input);
            }

            this.AddFormPremises(environment);
            this.AddOwnedParts(environment);
            this.BarFinite(environment, callee.Binder, callee.Host);
            return this.RetentionRows(environment, nodes, inputs, result, null);
        }
        finally
        {
            this.EndRetention(environment);
        }
    }

    // SPEC 8.10, 8.4, 15.6.4 (β′; DECISIONS R4-M52, R4-M154): the callables the premises at `use` hand its body, each one erased callable:
    // in its constraint scope and those enclosing it, each available Callable fact's signature and each requirement signature of each
    // available Contract fact on its subject (TyCtxt.RequirementSignatures: those the Contract itself declares; an inherited one is its
    // ancestor's fact's, which the premises supply too), any subject; then, by the premises' rows (FirstRows; R7-C2c2 c2-3c), of each Type
    // the contract reaches: each available Contract row's
    // requirement signatures there and each available Callable row's signature (SPEC 8.3.2: a clause at every depth, in any premise
    // order, through identities, a cycle through a projection included: the rows' contract, ContractSolver's row (5) and its least
    // fixpoint, PLAN G881, G881b; a row of a written
    // fact is the fact's, listed above). The contract reaches its own Types (`signature`, its declared inputs and result) and those of each signature it hands, each
    // component at any depth (Reach): a body holds a value of a Type only from them. A requirement without `self` needs no value: it is called by the
    // Type alone, so the contract reaches the associated Types of each Contract that bounds a reached Type too (HandedAssociated; PLAN G3440), and the
    // Types that the clauses of a contract without a body name (`named`). A Type reached only through a handed signature
    // whose projection chain repeats an associated declaration (Recurs: `associate Next is Mk`) is not walked, a subject just below an
    // own recursing Type included (an own `T.(Mk).Next.(Mk).Next` skips `T.(Mk).Next.(Mk).Next.(Mk).F`): its rows are those of its
    // first occurrence, Self one link deeper, so the walk is finite (probed for raw writers; an Origin writer at such a level is
    // unprobed). O-639 (e) S1-R (SPEC 8.2.3; DECISIONS R7-M255): a reached Type is walked only when its form in the callee's view (ClassForm in
    // its constraint scope, its Completion discarded) is new (retentionForms, the form's one reader here and the set's key only: no form
    // leaves the walk): a Type the view identifies with a walked one has the class's rows (FirstRows) and its signatures are the walked
    // one's in every view that reads them. So the walk skips same-form duplicates, and with them the signatures Recurs leaves out for an
    // identical Type: a skipped member's deeper chain is its walked mate's, Recurs-bounded, so the depth follows the first-walked member's
    // spelling. Each (subject, Contract) once; whether each substitutes (false: CallRetention.Limit). e2-7 (SPEC 8.3.3, 15.6.4;
    // G1406-70, BU-274, R7-M125): a reading cut at the round bound (FirstRows' Limited) keeps the rows it found, identities obtained
    // before the limit, and lacks only rows past it, so the Type it read is a part past the bound (`subjects`), Deep where a holder
    // can carry (RetentionRows). That subject carries exactly when a missing row can matter: such a row hands a callable, a Function,
    // which MayCarry counts as carrying, and the Type names a parameter (a Type rooted in none has no row), which it counts too, so the
    // holders decide. The walk refuses once while the pass produces (ReadIdentityLimit at `use`, G1406-18 C2): the contract's one walk
    // that refuses. Then the callee's declared Types (`signature`, its declared inputs and result) and the callables found are
    // viewed (DeclaredParts) and their Function parts listed; a Closure's environment is listed as its instance shows it
    // (TyCtxt.InstanceParts). It returns its callables in `handed`, each in the callee's terms (Signature; Declared in its view: TyCtxt
    // instantiates the Signature, HandedInstances), and the subjects of its walks in `subjects`, both begun empty, which Retains takes
    // first (retentionPast), so a walk no computation followed (its `false`, or an instance that does not substitute) leaves none to the
    // next. `cases`: the kept reading's cases (KeptCases, read before the computation sets its views, CI-F2), in which each such subject
    // is read (DECISIONS R7-M208, class i-s).
    internal bool HandedSignatures(
        Koto use,
        ReadOnlySpan<BoundType> signature,
        List<HandedCallable> handed,
        List<(BoundType? Type, PairCase[] Cases)> subjects,
        PairCase[] cases)
        => this.HandedSignatures(use, this.ConstraintScope(use), signature, [], handed, subjects, cases);

    // HandedSignatures under the premises of `scope`: those at `use`, or a conformance path's scope, which adds its conditions to its Type's. The walk
    // begins with `named` too, Types of which the callee is given no value (NamedTypes): their bounds count, a Function part of theirs is no callable of it.
    internal bool HandedSignatures(
        Koto use,
        BindingScope scope,
        ReadOnlySpan<BoundType> signature,
        ReadOnlySpan<BoundType> named,
        List<HandedCallable> handed,
        List<(BoundType? Type, PairCase[] Cases)> subjects,
        PairCase[] cases)
    {
        handed.Clear();
        subjects.Clear();
        this.retentionContracts.Clear();
        this.retentionReached.Clear();
        this.retentionWalk.Clear();
        this.retentionForms.Clear();
        this.retentionAssociated.Clear();
        this.retentionNamedParts.Clear();
        this.retentionSteps.Clear();
        this.retentionPassed.Clear();
        foreach (var type in (BoundType[])[.. signature, .. named, .. this.NamedTypes(scope)])
        {
            this.Name(type, scope);
        }

        foreach (var type in (BoundType[])[.. signature, .. named])
        {
            this.Reach(type);
        }

        var own = this.retentionWalk.Count;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } constraints)
            {
                continue;
            }

            foreach (var fact in constraints.Facts)
            {
                if (fact.Kind == ConstraintKind.Callable && this.AvailableConstraintFact(constraints, fact, out _))
                {
                    this.Hand(fact.Subject!, fact, handed);
                }
                else if (fact is { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } &&
                    this.AvailableConstraintFact(constraints, fact, out _) && !this.HandedContract(subject, contract, scope, handed))
                {
                    return false;
                }
            }
        }

        for (var i = 0; ; i++)
        {
            if (i == this.retentionWalk.Count)
            {
                if (!this.HandedLate(scope))
                {
                    return false;
                }

                if (i == this.retentionWalk.Count)
                {
                    break;
                }
            }

            var type = this.retentionWalk[i];
            if (!type.ContainsParameter || (i >= own && !this.retentionSteps.Contains(type) && Recurs(type)) || !this.retentionForms.Add(this.ClassForm(type, scope, out _)))
            {
                // A Type rooted in no parameter has no row (a closed proposition is never a premise); one the callee's view identifies
                // with a walked Type has its rows and signatures (SPEC 8.2.3: FirstRows reads the class's rows).
                // The form is claimed after the two skip tests, so a Type the walk skips claims none (F's OE-110).
                continue;
            }

            var start = this.premiseRows.Count;
            if (this.FirstRows(type, scope, this.premiseRows) is { Limited: true } limited)
            {
                subjects.Add((type, cases));
                this.ReadIdentityLimit(use, scope, limited);
            }

            var end = this.premiseRows.Count; // A nested request's range is above it and gone when the request returns.
            try
            {
                for (var r = start; r < end; r++)
                {
                    var row = this.premiseRows[r];
                    if (row is { Available: true, Symbol: { } contract } && !this.HandedContract(type, contract, scope, handed))
                    {
                        return false;
                    }

                    if (row is { Available: true, Raw: null, Clause: { Kind: ConstraintKind.Callable } clause })
                    {
                        this.Hand(type, clause, handed);
                    }
                }
            }
            finally
            {
                this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
            }
        }

        this.DeclaredParts(scope, signature, handed, subjects, cases);
        return true;
    }

    // SPEC 15.6.4, 8.6.1, 8.3.2 (t-restart plan revision 1, R1.2; design-t 13.3, 14.4): whether a handed requirement is read at its
    // conformance (HandedRow.Conformance, TyCtxt.RecordOf's one test): a function requirement, not a Property's accessor, at a Self with no
    // abstract part whose atom `Self is reference` (EvidenceAtom) has a declared or built-in evidence (HasEvidence). That atom alone: it says
    // which conformance the entry is read at, while a clause of the requirement (AddEvidence) may be about its own Type parameters, for which
    // its own premise stands at every key, never evidence. Any other entry takes 15.6.4's erased reading (R4-M52): a known Self whose atom
    // has none is a rejected program's, whose use has its record.
    internal bool HasHandedEvidence(in HandedCallable entry)
        => entry.Function is { Self.HasAbstractPart: false } requirement && this.HasEvidence(this.EvidenceAtom(requirement));

    // Per conformance that gives a requirement's atom at a known Self, its paths, each with the premises that what runs may rest on (EvidenceAt).
    internal List<List<EvidencePath>> EvidencePaths(Subst requirement)
        => this.EvidenceOf(this.EvidenceAtom(requirement), this.ConstraintScope(requirement.Target.Declaration)).ByPath;

    // Whether the Types that an instance hands its function name an own Origin of `binder`.
    internal bool NamesOwn(Subst types, Koto binder)
    {
        var names = Names(types.Self) || Names(types.Declaring);
        for (var i = 0; !names && i < types.Types.Length; i++)
        {
            names = Names(types.Types[i]);
        }

        return names;

        bool Names(BoundType? type)
        {
            foreach (var node in type is null ? [] : this.SummaryOf(type).Nodes)
            {
                if (NamesPerCall(node, binder))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // Drops Solve's atoms and the evidence at the records' keys, at an edit, with the records that name them (TyCtxt.ResetRetentions).
    internal void ForgetRecords()
    {
        this.solvedLocals.Clear();
        this.retentionEvidence.Clear();
    }

    // SPEC 15.6.4 (step 3: the call fixes the callee's Origins), 15.6.5: which of the callee's own Origins a direct call fixes at a finite Origin of
    // the calling body, read once the call's Origins are solved and that body checked (RetentionComplete); null for none, and where the
    // callee encloses that body (a recursive call), whose Types may name the same Origins as the body's fixed ones. One atom stands for each
    // body, so calls that agree share a record.
    internal SolvedOrigins? Solve(Subst subst)
    {
        if (!this.retentionComplete || Innermost(subst.Inputs, Innermost(subst.Origins, null)) is not { } local || this.InContract(subst.Target.Declaration, local.Body))
        {
            return null;
        }

        if (!this.solvedLocals.TryAdd(local.Body, local))
        {
            local = this.solvedLocals[local.Body];
        }

        return new(subst.Target, local, Bits(subst.Origins), Bits(subst.Inputs));

        BoundOrigin? Innermost(ReadOnlySpan<BoundOrigin> origins, BoundOrigin? local)
        {
            foreach (var origin in origins)
            {
                local = this.BodyLocal(origin) is { } found && (local is null || EnclosingAtom(local, found.Body)) ? found : local;
            }

            return local;
        }

        ulong Bits(ReadOnlySpan<BoundOrigin> origins)
        {
            var bits = 0UL;
            for (var i = 0; i < origins.Length && i < 64; i++)
            {
                bits |= this.BodyLocal(origins[i]) is { } found && found.Body == local.Body ? 1UL << i : 0;
            }

            return bits;
        }
    }

    // The declaration that states a callee's signature (DeclareSignature's `target`): a call's target, else the callee's own symbol; null
    // for a Closure.
    private static BindingSymbol? DeclaredTarget(FunctionKoto callee, Subst? types)
        => types?.Target ?? (ClosureDef.Of(callee) is null ? HirTables.Symbol(callee) : null);

    // A fixed Origin of an erased signature (Revision 9): a carrier's hidden Origins (R4-M36), or an Origin neither top (IsTop) nor one of its
    // per-call Origins, an input or parameter Origin its own syntax binds (`binder`, the signature's Binder; SPEC 8.10, 15.3.4).
    private static bool IsFixed(in RetentionAtom atom, Koto? binder)
        => atom.Carrier is not null || (atom.Origin is { } origin && !IsTop(origin) && (origin.Operands.Count != 0 || !NamesPerCall(origin, binder)));

    // Whether a projection's chain repeats an associated declaration (HandedSignatures' bound on the Types it walks).
    private static bool Recurs(BoundType type)
    {
        for (var link = type; link.Kind == BoundTypeKind.AssociatedProjection; link = link.Components[0])
        {
            for (var below = link.Components[0]; below.Kind == BoundTypeKind.AssociatedProjection; below = below.Components[0])
            {
                if (ReferenceEquals(below.Symbol, link.Symbol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 8.2.3, 8.6.1 (design-t 13.3): a Contract argument is invariant, so at a Self with no abstract part the premise's reference and
    // the reference the Self's conformance states are one: `agreed` takes the Origins at each same place of the two, which are related both
    // ways, with the entry's other relations, so the Whole closure, the gate's, joins them and the Own closure does not. The two images of a
    // callee's Type identity are related by the same walk (AddConstraintPremises).
    private static void ConformanceArguments(List<(BoundOrigin Reference, BoundOrigin Conformance)> agreed, BoundType reference, BoundType conformance)
    {
        if (reference.IsAbstractType || conformance.IsAbstractType)
        {
            return; // An abstract Type has no places: identical projections identify neither subjects nor arguments (SPEC 8.2.3).
        }

        if (reference.Origin is { } a && conformance.Origin is { } b)
        {
            agreed.Add((a, b));
        }

        for (var i = 0; i < reference.OriginArguments.Count && i < conformance.OriginArguments.Count; i++)
        {
            agreed.Add((reference.OriginArguments[i], conformance.OriginArguments[i]));
        }

        for (var i = 0; i < reference.Components.Count && i < conformance.Components.Count; i++)
        {
            ConformanceArguments(agreed, reference.Components[i], conformance.Components[i]);
        }
    }

    // A row that some use must prove: the relation of an Origin to itself or to `static` constrains none (O-829 (D) point 2).
    private static void AddOwed(HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> rows, BoundOrigin longer, BoundOrigin shorter)
    {
        if (!HeldAlone(longer, shorter) && longer.Kind != OriginKind.Static)
        {
            rows.Add((longer, shorter));
        }
    }

    // SPEC 15.6.4, 8.6.1 (PLAN G3147): the way of an atom that no conformance gives, resting on `needs`: what every use that proved it proved with it.
    //   an identity                    the Origins at each same place are one (ConformanceArguments; SPEC 8.2.3)
    //   Callable                       what a callable that is handed over with this signature may keep (AddEvidence)
    //   Contract                       nothing: its proof is a leaf's or the Type structure's
    //   Semantics, or, not             nothing: no Origin; no premise of a body (AddConstraintPremises)
    // A kind gives nothing only where it is named here.
    private static EvidenceWay OwnWay(BoundConstraint atom, List<EvidenceNode> needs)
    {
        EvidenceWay way = new([], needs, Kept: false);
        switch (atom.Kind)
        {
            case ConstraintKind.TypeIdentity:
                List<(BoundOrigin Reference, BoundOrigin Conformance)> agreed = [];
                ConformanceArguments(agreed, atom.Subject!, atom.RequiredType!);
                foreach (var (a, b) in agreed)
                {
                    AddOwed(way.Rows, a, b);
                    AddOwed(way.Rows, b, a);
                }

                return way;
            case ConstraintKind.Callable:
                return way with { Callable = atom };
            case ConstraintKind.Contract or ConstraintKind.Semantics or ConstraintKind.Or or ConstraintKind.Not or ConstraintKind.Error or ConstraintKind.Unresolved:
                return way;
            default:
                throw new InvalidOperationException($"No rule says what a use of {atom.Kind} proved (InternalInvariant).");
        }
    }

    // A Contract premise's requirement signatures on its subject (HandedSignatures), once per (subject, Contract), each reached;
    // whether each substitutes.
    private bool HandedContract(BoundType subject, BindingSymbol contract, BindingScope scope, List<HandedCallable> handed)
    {
        if (contract.Contract is null || !this.retentionContracts.Add((subject, contract)))
        {
            return true;
        }

        var start = handed.Count;
        if (!this.types.RequirementSignatures(subject, contract, scope, handed))
        {
            return false;
        }

        for (var i = start; i < handed.Count; i++)
        {
            this.Reach(handed[i].Signature!);
        }

        return this.HandedAssociated(subject, contract, scope);
    }

    // SPEC 8.3.2 (Contract refinement), 15.6.4: `T is C` supplies `T.(C).X is R` for every `associate X is R` of C, at any depth. A requirement without
    // `self` is called by the Type alone, so a body needs no value of `T.(C).X` to call one of R's: the walk goes on to it, also where the chain repeats a declaration.
    // A bound may differ by its subject (`associate B is Mv<X, Self.Ot>`), so each subject that something names is walked; of the others no node speaks, and one answers
    // for all at a reference. False past FlowBound steps: what the rest hands is not known. A Contract without an associated Type may name such a subject too.
    // A clause that the Contract's declaration refuses (one that forms a cycle, SPEC 8.3.3) supplies nothing here as in Supplied: the declaration has the record.
    private bool HandedAssociated(BoundType subject, BindingSymbol contract, BindingScope scope)
    {
        var declared = contract.Contract!;
        foreach (var supplied in new ContractSupply(this, declared, subject, scope))
        {
            if (supplied is { Clause: { } clause, Premise: { } premise } && HirTables.Constraint(clause) is { } origin && this.FailedClauseRead(clause, origin) is not null)
            {
                this.PassRefused(premise);
                continue;
            }

            if (supplied.Premise is { Kind: ConstraintKind.TypeIdentity, Subject: { } side, RequiredType: { } other })
            {
                this.Name(side, scope);
                this.Name(other, scope);
            }
        }

        if (declared.AssociatedTypes.Count == 0)
        {
            return true;
        }

        var one = this.Named(subject, scope) ? subject : null;
        if (one is null)
        {
            this.retentionPassed.Add((subject, contract));
        }

        for (var i = 0; i < declared.AssociatedTypes.Count; i++)
        {
            var associated = declared.AssociatedTypes[i];
            if (declared.Declares(associated) && this.retentionAssociated.Add((associated.Symbol, contract.Type!, one)))
            {
                var projection = this.types.Intern(BoundTypeKind.AssociatedProjection, associated.Symbol, SemanticsKind.Owner, [subject, contract.Type!], originArguments: this.AssociatedParameters(associated.Symbol.Declaration));
                if (this.retentionSteps.Count >= TyCtxt.FlowBound)
                {
                    return false;
                }

                this.retentionSteps.Add(projection);
                this.Reach(projection);
            }
        }

        return true;
    }

    // Walks each subject that the walk passed for another one, and that a Contract it met later names (`associate D is W<X, Self.C, T>` with `Y.(G<X>).Ot is T` in W). False as HandedAssociated.
    private bool HandedLate(BindingScope scope)
    {
        var late = this.retentionPassed.FindAll(x => this.Named(x.Subject, scope));
        this.retentionPassed.RemoveAll(x => this.Named(x.Subject, scope));
        return late.TrueForAll(x => this.HandedAssociated(x.Subject, x.Contract, scope));
    }

    // The Contracts that a refused clause states count as walked (HandedContract), so a cycle of Contracts ends at each clause that forms it.
    private void PassRefused(BoundConstraint clause)
    {
        List<BoundConstraint> refused = [];
        AddConjuncts(refused, clause);
        foreach (var atom in refused)
        {
            if (atom is { Subject: { } subject, Contract: { } contract })
            {
                this.retentionContracts.Add((subject, contract));
            }
        }
    }

    private bool Named(BoundType type, BindingScope scope) => this.retentionNamedParts.Contains(this.ClassForm(type, scope, out _));

    // Every part of a Type, the subject of each projection among them, as it is and by its form in `scope`, as one that something names (HandedAssociated).
    private void Name(BoundType type, BindingScope scope)
    {
        if (type.ContainsParameter && this.retentionNamedParts.Add(type))
        {
            this.retentionNamedParts.Add(this.ClassForm(type, scope, out _));
            for (var i = 0; i < type.Components.Count; i++)
            {
                this.Name(type.Components[i], scope);
            }
        }
    }

    // SPEC 8.10, 15.6.4 (design-t 13.2): a Callable premise's signature on its subject F (HandedSignatures), reached, as one entry whose
    // Declared and Signature have the call receiver at parameter 0, read once from the fact's mask (CallableReceiver): `uniq/F` or `ref/F`,
    // F itself under `owner`; then the signature's parameters. Its Instance is F, the value the receiver acquires.
    private void Hand(BoundType subject, BoundConstraint fact, List<HandedCallable> handed)
    {
        handed.Add(this.HandedCallableOf(subject, fact.RequiredType!, fact.Mask));
        this.Reach(fact.RequiredType!);
    }

    // The entry of the callable `subject` under a Callable condition's signature and mask: a premise's (Hand) and that of an atom of the evidence (AddEvidence).
    private HandedCallable HandedCallableOf(BoundType subject, BoundType callable, SemanticsMask mask)
    {
        var kind = CallableReceiver(mask);
        var receiver = kind == SemanticsKind.Owner ? subject : this.types.Reference(kind, subject);
        var signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [this.types.Tuple([receiver, .. TyCtxt.Inputs(callable)]), callable.Components[1]], binder: callable.Binder);
        return new(signature, signature, callable.Binder, subject, null, null);
    }

    // The kept reading of what HandedSignatures found, before the computation opens (PLAN G2301): the callee's declared Types, a Closure's
    // its definition's (PLAN G2618; its environment's parts are still listed from its instance alone, TyCtxt.InstanceParts, Declared null:
    // PLAN G2311), then each callable's Declared, each in the callee's view where its scope's premises identify Types (Viewed, SPEC 8.2.3; a part left
    // unviewed past the bound is a subject, the declared Type, as Viewed publishes it), and the Function parts each gives (TyCtxt.Given, HandedFunctions,
    // its parts past HandedBound subjects), each once in the list, in the callee's terms, which TyCtxt instantiates (HandedInstances). A
    // callable's own signature is no part of it.
    private void DeclaredParts(BindingScope scope, ReadOnlySpan<BoundType> signature, List<HandedCallable> handed, List<(BoundType? Type, PairCase[] Cases)> subjects, PairCase[] cases)
    {
        var views = HasTypeIdentity(scope);
        var bounds = handed.Count;
        foreach (var type in signature)
        {
            this.DeclaredPart(views ? this.ViewedDeclared(type, subjects, cases) : type, handed, subjects, cases);
        }

        for (var i = 0; i < bounds; i++)
        {
            var viewed = views ? this.ViewedDeclared(handed[i].Declared!, subjects, cases) : handed[i].Declared!;
            handed[i] = handed[i] with { Declared = viewed };
            TyCtxt.Given(viewed).ForEach(part => this.DeclaredPart(part, handed, subjects, cases));
        }
    }

    // The Function parts of a declared Type into the list, each once among the Declared (DeclaredParts).
    private void DeclaredPart(BoundType type, List<HandedCallable> handed, List<(BoundType? Type, PairCase[] Cases)> subjects, PairCase[] cases)
    {
        foreach (var part in this.types.HandedFunctions(type, subjects, cases))
        {
            var listed = false;
            for (var k = 0; !listed && k < handed.Count; k++)
            {
                listed = ReferenceEquals(handed[k].Declared, part);
            }

            if (!listed)
            {
                handed.Add(new(part, part, part.Binder, part, null, null));
            }
        }
    }

    // Begins a retention computation of `callee` (null: an erased one) at `use`: resets the per-computation fields, registers each input's
    // atoms and the result's atoms, then rents the premise environment, which EndRetention returns.
    private OriginPremiseEnvironment BeginRetention(Koto use, FunctionKoto? callee, BindingScope writer, ReadOnlySpan<BoundType> inputs, BoundType result)
    {
        this.RetentionWork++;
        this.ResetRetention(callee, writer);
        for (var i = 0; i < inputs.Length; i++)
        {
            this.RetentionInput(inputs[i], i, this.SignatureInput(i));
        }

        var atom = new RetentionAtom(CallRetention.ResultOutput, RetentionKind.Value, Writable: false, null, null, null, Signature: this.SignatureResult);
        this.RetentionWalk(result, atom, OriginVariance.Covariant, callable: false);
        return this.RentRetention(use);
    }

    // Rents a retention computation's premise environment at `use` (BeginRetention; SPEC 15.5's fact, which registers no atoms), which
    // EndRetention returns.
    private OriginPremiseEnvironment RentRetention(Koto use)
        => this.RentPremises(use, this.formingBody) ??
            throw new InvalidOperationException($"The premise environment of a retention at `{use}` is not ready: it depends on itself (PLAN G74).");

    // Resets the per-computation fields a retention computation begins with (BeginRetention; SPEC 15.5's fact), its callee among them
    // (retentionCallee; null for an erased signature, whose implementation is unknown) and the scope that wrote its Types' abstract parts
    // (retentionWriter; null where no premise of a part is asked).
    private void ResetRetention(FunctionKoto? callee, BindingScope? writer)
    {
        (this.retentionCallee, this.retentionWriter) = (callee, writer);
        this.retentionAtoms.Clear();
        this.retentionHanded.Clear();
        this.retentionCarriers.Clear();
        this.retentionReachedNodes.Clear();
        this.retentionRawSources.Clear();
        this.retentionStoredParts.Clear();
        this.retentionErased = false;
        this.retentionPositions.Clear();
        this.retentionStored.Clear();
        (this.retentionLimit, this.retentionUnsupported) = (false, false);
    }

    // Ends a retention computation, from each entry point's `finally`: returns its premise environment where one was rented and clears
    // what it registered, the views included (their cases unset outside a computation).
    private void EndRetention(OriginPremiseEnvironment? environment)
    {
        if (environment is not null)
        {
            this.ReturnPremises(environment);
        }

        this.retentionViews = default;
        this.retentionAtoms.Clear();
        this.retentionHanded.Clear();
        this.retentionCarriers.Clear();
        this.retentionReachedNodes.Clear();
        this.retentionRawSources.Clear();
        this.retentionStoredParts.Clear();
        this.retentionErased = false;
        this.retentionInstantiated.Clear();
        this.retentionDeclared.Clear();
        this.retentionApart.Clear();
        this.retentionCarried.Clear(); // CanCarryLoan's walk holds no Type past its computation (KimiLibraryShapeTest).
        this.retentionHolders.Clear();
        this.retentionPast.Clear();
        this.retentionRegions.Clear();
        this.retentionEnvironments.Clear();
        this.retentionParts.Clear();
        this.EndCompose();
    }

    // The walked signature as its declaration writes it (retentionDeclared): its function's parameter Types and result without any
    // substitution (`target`: a call's target, else the callee's own symbol, also for a Value call of a Function Item, whose signature
    // binds the generic's arguments; SPEC 7); none where the declaration's parameters are not the inputs. Each is taken in the callee's view,
    // a Closure's too, where its scope's premises identify Types (Viewed, SPEC 8.2.3; Binding.Retention.Declared.cs): `value: T`
    // under `T is Option<V>` is an `Option<V>`; the subjects of that view are HandedSignatures' (DeclaredParts), which reads the same
    // declared Types before the computation. TyCtxt.Signature reads the declaration in place, so without such a premise this allocates
    // nothing. A Closure's (`target` null) are its definition's, after its call receiver, which no parameter declares: the one its input 0
    // has, over the definition's environment. The instance that holds it is its substitution, as a Function Item's is, which its inputs and
    // result alone have (SPEC 15.6.4: its public contract "with its Type arguments, Origins and other bindings applied"); so what its
    // premises hand it, declared over the definition's binders, meets them (Meets; PLAN G2618).
    private void DeclareSignature(FunctionKoto callee, BindingSymbol? target, ReadOnlySpan<BoundType> inputs)
    {
        this.retentionDeclared.Clear();
        var views = HasTypeIdentity(this.retentionViews.Kept.Premises!); // The callee's scope (null for an erased signature: no view).
        if (target is null)
        {
            var receiver = inputs[0].Kind == BoundTypeKind.Closure ? SemanticsKind.Owner : inputs[0].Semantics;
            this.retentionDeclared.Add(this.ClosureReceiver(callee, receiver, ClosureDef.Of(callee)!.EnvironmentType!));
            target = HirTables.Symbol(callee)!;
            inputs = inputs[1..];
        }

        var declared = this.types.Signature(target, null, -1, out var count);
        for (var i = 0; declared is not null && count == inputs.Length && i < count; i++)
        {
            if (this.types.Signature(target, null, i, out _) is not { } input)
            {
                this.retentionDeclared.Clear();
                return;
            }

            this.retentionDeclared.Add(views ? this.Viewed(input, out _)! : input);
        }

        if (declared is not null && count == inputs.Length)
        {
            this.retentionDeclared.Add(views ? this.Viewed(declared, out _)! : declared);
        }
    }

    // A declared Type as its function's body sees it, where the reading views it (DeclareSignature, DeclaredParts; Viewed): a part left unviewed past the
    // bound leaves the view undecided (SPEC 8.3.3; G408B-2 C1: Declared publishes it and reads no retentionLimit), with the declared Type
    // as its subject, in the kept reading's cases: such a part matters only where it names an abstract Type, which MayCarry counts as
    // carrying.
    private BoundType ViewedDeclared(BoundType declared, List<(BoundType? Type, PairCase[] Cases)> subjects, PairCase[] cases)
    {
        var viewed = this.Viewed(declared, out var past)!;
        if (past)
        {
            subjects.Add((declared, cases));
        }

        return viewed;
    }

    // The declared counterpart of input `index` and of the result (retentionDeclared), null for none.
    private BoundType? SignatureInput(int index) => index >= 0 && index < this.retentionDeclared.Count - 1 ? this.retentionDeclared[index] : null;

    private BoundType? SignatureResult => this.retentionDeclared.Count > 0 ? this.retentionDeclared[^1] : null;

    // The Origins a Type of the call's Subst brings (retentionInstantiated; DECISIONS R4-M154, Revision 2): the caller's, whose relations
    // its solved Origins hold, each part once (retentionParts).
    private void Instantiation(BoundType? type)
    {
        if (type is null || !(type.CarriesOrigin || type.CarriesRawOrigin) || !this.retentionParts.TryAdd(type, 0))
        {
            return;
        }

        if (type.Origin is { } origin && !IsTop(origin))
        {
            this.retentionInstantiated.Add(origin);
        }

        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            var argument = type.OriginArguments[i];
            this.retentionInstantiated.Add(argument);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            var part = type.Components[i];
            this.Instantiation(part);
        }
    }

    // The contract's own premises (SPEC 15.6.4 step 3, 15.6.1): each input's well-formedness and Types' relations (R2; a Closure's call
    // receiver as its body reads it, AddEnvironmentPremises; Retains reads each region its premises name at its value or sources), the
    // declaring Type's relations and the result's well-formedness (R3; null: no premise), each read from the declaration's written Types. Its clauses (R1)
    // are AddClausePremises'; the relations of the callables it may call, HandedPremises'. The enclosing declarations' premises follow
    // from the catalog's walk (ExtractOriginPremises).
    private void OwnPremises(OriginPremiseEnvironment environment, FunctionKoto? callee, ReadOnlySpan<BoundType> inputs, BoundType? result, BoundType? declaring)
    {
        for (var i = 0; i < inputs.Length; i++)
        {
            var site = this.OpenRetentionSite(callee, i); // PLAN G651 U2b R11 OP1: the input's whole read at its parameter.
            if (i == 0 && callee is not null && ClosureDef.Of(callee) is not null)
            {
                this.AddEnvironmentPremises(environment, inputs[i], -1); // The call receiver (TyCtxt.HasReceiverInput).
            }
            else
            {
                this.AddTypePremises(environment, inputs[i], OriginPremiseRule.Input);
            }

            this.Restore(site);
        }

        if (declaring is not null)
        {
            this.AddTypePremises(environment, declaring, OriginPremiseRule.Input);
        }

        if (result is null)
        {
            return;
        }

        var output = this.OpenRetentionSite(callee, -1);
        this.AddDefinitionResultPremises(environment, result);
        this.Restore(output);
    }

    // SPEC 15.6.4 step 3: the relations of each erased callable a contract's body may call, after its own premises (OwnPremises): each
    // entry of `bounds`, the list TyCtxt completed before the computation (retentionHanded): its Callable bounds and requirements and the
    // Function parts of its declared Types (HandedSignatures, instantiated by TyCtxt.HandedInstances), then the parts of the instance's
    // Types no entry's Signature is (TyCtxt.InstanceParts; an erased signature's only entries).
    private void HandedPremises(OriginPremiseEnvironment environment, ReadOnlySpan<HandedCallable> bounds)
    {
        this.retentionHanded.AddRange(bounds);
        foreach (var bound in bounds)
        {
            this.AddErasedSignature(environment, bound, bound.Record is null ? OriginPremiseRule.Input : OriginPremiseRule.Handed);
        }
    }

    // SPEC 15.6.4, 8.3.1, 15.6.1 (R1; PLAN G2278): the relations that the callee's own clauses state, which every body it may run
    // assumes and its call proves, visible or erased: those of `binder` (OriginBinder; a Function Type states none) with the slots of the
    // declaring Type of `types`, the call's Subst, substituted, the callee's own Origins kept as the call's fresh regions, and the
    // well-formedness of the Types its where clause names, instantiated by `types` (AddWherePremises). The retention's key holds both, as
    // the Subst (RetentionKey). The clauses of a callable that a contract hands its body are not read (AddErasedSignature): the
    // body's call of it proves them from the body's own premises, which the graph holds; but the evidence for one is there no relation, so a
    // requirement's record at a known Self reads it (AddEvidence).
    private void AddClausePremises(OriginPremiseEnvironment environment, Koto? binder, Subst? types)
    {
        if (binder is null)
        {
            return;
        }

        this.AddWherePremises(environment, binder, types, OriginPremiseRule.Associated);
        this.AddStatedPremises(environment, binder, types is null ? SubstitutionOf(binder, null, default, default) : SubstitutionOf(binder, types.Declaring, types.Types, types.Lengths));
    }

    // The relations of `binder`'s contract under `substitution`, as AddClausePremises states it, or at the bound reference of a conformance
    // whose comparison assumes a requirement's (AddRequirementPremises): its clauses, the domains of the associated Types that its signature
    // applies (StateDomains, PLAN G2498) and what it chose of its Types' evidence (StateEvidence), each under PremiseRule, as an enclosing
    // declaration's (AddDeclarationPremises).
    private void AddStatedPremises(OriginPremiseEnvironment environment, Koto binder, in CallSubstitution substitution)
    {
        if (this.StatedClauses(binder) is not { Completed: true } declaration)
        {
            return;
        }

        foreach (var row in new RelationImages(this, substitution, declaration.Relations, environment.Use, environment.Comparison))
        {
            this.AddPremise(environment, row.Longer, row.Shorter, row.Equality, PremiseRule(row.Rule, OriginPremiseRule.Declaration), row.Cases);
        }
    }

    // SPEC 15.8.2, 15.6.1, 15.6.4 (DECISIONS R7-M324): what a Closure contract's call receiver gives its body, so its retention: the
    // environment as that body sees it (ClosureEnvironment, whose Origins the signature names; never the Closure Type a local opened into
    // its own regions) is well formed below the receiver's layer (AddEnclosedPremises), and so is, in turn, the environment of each Closure
    // it holds at any depth, below the nearest borrow layer; a held one, and a held Item of a nested function, also brings the premises of
    // its enclosing declarations (ExtractHeldPremises; the callee's in Retains): a call the body makes of it carries what its body proves.
    // No other callee's input reads one: its body sees the Closure as an abstract Type, whose calls its bounds relate (AddErasedSignature).
    private void AddEnvironmentPremises(OriginPremiseEnvironment environment, BoundType type, int above)
    {
        if (!type.ContainsNested || !this.retentionEnvironments.Add((type, above)))
        {
            return;
        }

        if (type is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem, Symbol.Declaration: { } definition } &&
            !ReferenceEquals(definition, environment.Use))
        {
            this.ExtractHeldPremises(environment, definition.Parent, TyCtxt.HeldType(type));
        }

        if (type.Kind == BoundTypeKind.Closure)
        {
            type = this.RetentionType(this.ClosureEnvironment(type));
            this.AddEnclosedPremises(environment, type, above);
        }
        else if (this.BorrowReferent(type, out var outer, out _) is not null && outer is not null)
        {
            above = this.PremiseNode(environment, outer);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddEnvironmentPremises(environment, type.Components[i], above);
        }
    }

    // SPEC 6.1.3, 15.6.4, 15.3.6 (PLAN G2045): the walk of a nested definition's enclosing declarations from `from` (ExtractOriginPremises)
    // read under `held`, the Type instance that holds it (TyCtxt.HeldType; null: as written): the frames inside that Type state their
    // premises over its Origin slots (an enclosing Type's too, SlotImage), while the contract names the instance's Origin arguments. The
    // instance itself is well formed, as an input is, which brings what no frame states: its Type arguments' clauses (`H<T>` with
    // T := `Eq{t.a, t.b}` makes t.a and t.b one).
    private void ExtractHeldPremises(OriginPremiseEnvironment environment, Koto? from, BoundType? held)
    {
        if (held is not null)
        {
            this.AddTypePremises(environment, held, OriginPremiseRule.Input);
        }

        environment.Instance = held;
        this.ExtractOriginPremises(environment, from);
        environment.Instance = null;
    }

    // The Types a contract's Type reaches, each component at any depth (a projection's base among them), into retentionReached and the
    // walk's list (HandedSignatures).
    private void Reach(BoundType type)
    {
        if (this.retentionReached.Add(type))
        {
            this.retentionWalk.Add(type);
            for (var i = 0; i < type.Components.Count; i++)
            {
                var component = type.Components[i];
                this.Reach(component);
            }
        }
    }

    // An erased signature's own atoms, walked after the contract's, its relations added under `rule`, then dropped with its raw sources,
    // which are no inputs of the contract: OriginPremiseRule.Handed for an entry with a record, which Compose reads in their place (a
    // contract's Own closure leaves them out, its Whole closure, the gate's, follows them), else Input, as an erased callee's own (an entry
    // with no Declared, or one through which nothing that can carry a Loan passes: design-t section 4). Its per-call Origins are
    // `entry`'s Binder's; `callee`: the Binder of the Origins of the callee that hands it; a bound's call receiver is its Signature's
    // parameter 0 (Hand). A requirement read at its conformance (HandedRow.Conformance, its record's row) relates its Contract
    // arguments to those of the conformance its reference selects (KnownConformance, ConformanceArguments) and assumes what that evidence
    // owes (EvidenceAt, reading G2389's PathConditions and SupplyPremises), in place of an erased callee's relations (R4-M52's,
    // AddErasedRelations and, as for a direct call, JoinLent where its implementation may relate its inputs, HandedCallable.Relates;
    // design-t 14.4, 15.1), which any other entry reads (15.6.4).
    private void AddErasedSignature(OriginPremiseEnvironment environment, in HandedCallable entry, OriginPremiseRule rule)
    {
        var (signature, binder) = (entry.Signature, entry.Binder);
        var atoms = this.retentionAtoms;
        var (start, raws) = (atoms.Count, this.retentionRawSources.Count);
        var inputs = TyCtxt.Inputs(signature);
        this.retentionPositions.Clear();
        this.retentionStored.Clear();
        for (var i = 0; i < inputs.Length; i++)
        {
            this.RetentionInput(inputs[i], i, declared: null);
        }

        var result = new RetentionAtom(CallRetention.ResultOutput, RetentionKind.Value, Writable: false, null, null, null, HiddenWritable: true);
        this.RetentionWalk(signature.Components[1], result, OriginVariance.Covariant, callable: false); // An erased signature has no declared counterpart.
        this.LendRelations(environment, start, entry, rule);
        if (entry.Row == HandedRow.Conformance)
        {
            // In place of R4-M52's relations: a known Self is no erased callee. Nothing is discharged: a record has no premise of a use.
            this.AddEvidence(environment, entry.Member!, rule);
        }
        else
        {
            this.AddErasedRelations(environment, start, binder, rule);
            if (entry.Relates)
            {
                this.JoinLent(environment, start, binder, rule);
            }
        }

        atoms.RemoveRange(start, atoms.Count - start);
        this.retentionRawSources.RemoveRange(raws, this.retentionRawSources.Count - raws);
    }

    // SPEC 8.6.1, 15.6.4: what every use of a requirement at a known Self owes for its evidence (EvidenceAt): its atom's and that of its own
    // clauses (MemberAtoms, which each call owes and the comparison of its implementation assumes; PLAN G2676), each read by itself, so that one
    // that has none takes nothing from another. So the requirement's own contract may assume it there beside its inputs' well-formedness,
    // which may complete a chain (`p` above B's Origin, B's above a per-call one), and the contract that is handed it may assume it of its
    // Origins. A call that has no Contract reference, a tuple operator's (SPEC 13.4, TyCtxt.Synthesized), names no evidence.
    private void AddEvidence(OriginPremiseEnvironment environment, Subst requirement, OriginPremiseRule rule)
    {
        var scope = this.ConstraintScope(requirement.Target.Declaration);
        this.AddEvidence(environment, this.EvidenceAtom(requirement), scope, rule);
        if (requirement.Target.Declaration is FunctionKoto { TypeConstraints.Count: > 0 })
        {
            var stated = this.ConformanceReference(requirement.Self!, requirement.Declaring!) ?? requirement.Declaring; // A clause's `Self.E` is read there.
            foreach (var atom in this.MemberAtoms(requirement.Target, this.SubstitutionOf(requirement) with { Self = requirement.Self, Declaring = stated }, null, scope))
            {
                this.AddEvidence(environment, atom, scope, rule);
            }
        }
    }

    // What every use of the evidence for `atom` in `scope` owes (EvidenceAt), kept per state. First, the well-formedness of each Self read,
    // which the signature may name below a projection alone (SPEC 15.6.1; T of `gw<T>(x: T.In) -> T.Out`): the callee's own premise, as its
    // where clause's Types are (AddWherePremises), and under their rule, since a Type is entered once, whatever the rule.
    private void AddEvidence(OriginPremiseEnvironment environment, BoundConstraint atom, BindingScope scope, OriginPremiseRule rule)
    {
        var evidence = this.EvidenceOf(atom, scope);
        evidence.Selves.ForEach(x => this.AddTypePremises(environment, x, OriginPremiseRule.Associated));
        foreach (var (longer, shorter) in evidence.Owed)
        {
            this.AddPremise(environment, longer, shorter, equality: false, rule, RegionCases.Every);
        }

        // SPEC 15.6.4 (PLAN G3147): what a callable that is handed over with the atom's signature may keep (DECISIONS R4-M52): its own premises, which
        // the comparison does not name; and what each Function part of the signature may keep, which the body gets from it, as for a handed
        // callable. A limit of the key, not the language's rule: Self fixes the callable, whose body may keep less (O-1082 (A)), but a
        // computation is open here, so its own record cannot be asked for (PLAN G3171).
        foreach (var callable in evidence.Callables)
        {
            List<HandedCallable> handed = [this.HandedCallableOf(callable.Subject!, callable.RequiredType!, callable.Mask)];
            this.DeclaredPart(handed[0].Signature, handed, this.retentionPast, this.retentionViews.Instantiated.Cases);
            handed.ForEach(x => this.AddErasedSignature(environment, x, rule));
        }
    }

    // EvidenceAt's answer for an atom judged in a scope, once per retention state.
    private (HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> Owed, HashSet<BoundConstraint> Callables, List<BoundType> Selves, List<List<EvidencePath>> ByPath) EvidenceOf(BoundConstraint atom, BindingScope scope)
    {
        var key = (atom, scope, this.RetentionState);
        if (!this.retentionEvidence.TryGetValue(key, out var evidence))
        {
            this.retentionEvidence.Add(key, evidence = this.EvidenceAt(atom, scope));
        }

        return evidence;
    }

    // SPEC 15.6.4 ("where the result of such a callable, or a part of it, may be an exclusive borrow formed within an input's storage,
    // that storage keeps whatever the body or a handed callable may write there", O-838 (A)), 15.3.5 (T3, design 3.2): what stands below
    // an exclusive layer of the entry's result is the lending input's storage, not a copy, so each fixed Origin of the result there (Lent:
    // its AtomNode), each carrier of it reached through no shared layer (HiddenWritable: its ReachedNode, which may hide such a layer) and
    // what each part hides that the storage walk of it meets, a projection in a Field or a payload among them (HiddenNodes; PLAN G2484),
    // outlives each fixed writable atom of each input that the entry's record's Result keeps (every input for an entry with no record; the
    // lenders), as AddErasedRelations' writable ends: an Origin's or a carrier's AtomNode where it is writable, a carrier's ReachedNode
    // where its hidden storage is written. Under `rule`, the entry's: Handed edges only the Whole closure (the gate's) follows. A shared
    // input has no writable atom, so it lends nothing; for a record-less entry every path through a lent atom already runs from its inputs
    // to its writable atoms (AddErasedRelations), so it adds no reach. Beside both branches of AddErasedSignature: a known Self lends too.
    private void LendRelations(OriginPremiseEnvironment environment, int start, in HandedCallable entry, OriginPremiseRule rule)
    {
        var (atoms, binder, record, lent, lenders) = (this.retentionAtoms, entry.Binder, entry.Record, this.retentionLending, this.retentionLenders);
        if (record is { IsLimit: true })
        {
            return; // It states no row, and the contract is the Limit or Unsupported with it (Compose).
        }

        lenders.Clear();
        for (var i = start; i < atoms.Count; i++)
        {
            if (atoms[i].Input < 0 || (record is not null && Row(record.Result, atoms[i].Input) == RetentionKind.None) || !IsFixed(atoms[i], binder))
            {
                continue;
            }

            if (atoms[i].Writable)
            {
                lenders.Add(this.AtomNode(environment, atoms[i]));
            }

            if (atoms[i] is { HiddenWritable: true, Carrier: { } carrier })
            {
                lenders.Add(this.ReachedNode(environment, carrier));
            }
        }

        if (lenders.Count == 0)
        {
            return;
        }

        this.HiddenNodes(environment, entry.Signature.Components[1], lent);
        for (var i = start; i < atoms.Count; i++)
        {
            if (atoms[i].Input != CallRetention.ResultOutput || !IsFixed(atoms[i], binder))
            {
                continue;
            }

            if (atoms[i].Lent)
            {
                lent.Add(this.AtomNode(environment, atoms[i]));
            }

            if (atoms[i] is { HiddenWritable: true, Carrier: { } carrier } && this.ReachedNode(environment, carrier) is var node && !lent.Contains(node))
            {
                lent.Add(node);
            }
        }

        foreach (var longer in lent)
        {
            foreach (var shorter in lenders)
            {
                AddPremiseEdge(environment.Closure, longer, shorter, rule, RegionCases.Every);
            }
        }
    }

    // SPEC 15.6.4, the instantiated signature (PLAN G2411): what the Constraints in scope state of a contract's Types (AddConstraintPremises):
    // those of `callee`'s own scopes (null: it states none) as the call's substitution `types` instantiates them, and of each abstract part
    // that the instance brings the Contract facts of the scope that wrote it (retentionWriter), as written, the callee's own scope in a call
    // of itself too. These relate the caller's Origins and make no value an argument's, so they are of rule Associated (TieLeavesOut). The
    // writer's identities are the view's (InView, AddFormPremises).
    private void AddInstancePremises(OriginPremiseEnvironment environment, Koto? callee, Subst? types)
    {
        this.AddConstraintPremises(environment, callee, types);
        if (types is null || TyCtxt.HasAbstractPart(types))
        {
            for (var scope = this.retentionWriter; scope is not null; scope = scope.Parent)
            {
                if (scope.Constraints is { } constraints)
                {
                    this.AddContractFacts(environment, constraints, scope.Owner, null, OriginPremiseRule.Associated);
                }
            }
        }
    }

    // SPEC 8.2.3, 15.2.3 (PLAN G2515): an abstract Type to which the instantiated view gives a form is that form, so its owned atom and what
    // the form stores outlive each other, as a written identity's sides do (IdentityPremises). The contract's positions name the form's
    // Origins, while an instantiated premise and the law of an unresolved projection (AddProjectionPremises) name the Type's atom. Asked of
    // each node of the graph once, whichever premise named it and however the view found the form (a written fact, a chain of them, a family,
    // a selected path); the atoms that a form brings are asked in turn, with their own law. The edges tie nothing (rule Associated, as
    // AddConstraintPremises' equalities of an identity's images).
    private void AddFormPremises(OriginPremiseEnvironment environment)
    {
        if (!GivesForms(this.retentionViews.Instantiated))
        {
            return;
        }

        foreach (var part in this.retentionStoredParts)
        {
            foreach (var stored in new StoredOrigins(this, part, ref environment.At, environment.Comparison))
            {
                if (stored.Origin is { } origin)
                {
                    this.PremiseNode(environment, origin); // The walks read the part in its form alone, so its atom enters the graph here.
                }
            }
        }

        for (var node = 0; node < environment.Closure.NodeCount; node++)
        {
            this.AddProjectionPremises(environment);
            if (environment.Closure.Origin(node)?.OwnedType is { } type)
            {
                var form = this.InView(type, this.retentionViews.Instantiated);
                this.AddMeetPremises(environment, node, form, [], OriginPremiseRule.Associated, this.retentionViews.Instantiated.Premises!.Owner); // A Type that is its own form adds no edge.
                this.AddStoredPremises(environment, form, node, OriginPremiseRule.Associated);
            }
        }
    }

    // Whether each atom of `premise` has evidence that a record reads without PLAN G2677's fold (EvidenceWay.Kept; EvidenceAt's Temporary): a declared conformance's Origin-free match
    // (KnownConformance, exact by SPEC 8.9.1) or a built-in row (ImplTable.Builtin). A premise that is no Contract atom selects none.
    private bool HasEvidence(BoundConstraint premise) => premise switch
    {
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => this.HasEvidence(left) && this.HasEvidence(right),
        { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } =>
            this.KnownConformance(subject, contract.Type!, out _) is not null || ImplTable.Builtin(subject, contract).Kind != ImplTable.BuiltinKind.None,
        _ => true,
    };

    // A requirement's atom `Self is reference`: its Declaring, a bound reference, or its Contract's own reference as the key binds it.
    private BoundConstraint EvidenceAtom(Subst requirement)
        => this.InternConstraint(new(ConstraintKind.Contract, requirement.Self, contract: this.BoundContractReference(requirement.Declaring!)));

    // SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.4 (O-829 (D), O-860 (A); design-t 15.1; PLAN G2677): what a use of `atom` may owe at a record's key,
    // which has no abstract part and no premise of a use, judged in `scope`, the declaration's: the published conditions of the conformances
    // it rests on. A least fixpoint over those atoms and conformances (EvidenceNode), each read once: which are out and which are free, then
    // the relations of all their ways; within these, the greatest one of what every path of a conformance proves (Share; PLAN G2923). So one
    // that rests on itself (8.3.3) is neither out nor free, and no order of paths or conformances decides. One met again within its own supply owes
    // nothing there (AtomWays), with which Share takes the relations of the circle away (g2677/rescope p/c2-i; open: PLAN G3021). They
    // are read by need, a level at a time: nothing is formed past one that is out or free, but what is kept. A supply that grows without an
    // end is read as the use's walk (EvidenceRows) reads one (EvidenceSupply); what is kept is read past it, as before. That walk is no
    // reading of a key: it selects by complete Types, takes an Unknown atom for no path and discharges by the premises and body of its use.
    // Callables: the Callable atoms that a use may have proved with it (EvidenceNode); Selves: the Types whose conformances are kept.
    // ByPath: the paths of each conformance that gives the atom, all that are not out, also where one is free.
    // Temporary, until PLAN G2677's second unit, which can remove them now that a Type publishes what its formation takes (PLAN G2242): the
    // kept ways (EvidenceWay.Kept, HasEvidence), what the record read before the fold, which stay assumed beside a free one.
    private (HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> Owed, HashSet<BoundConstraint> Callables, List<BoundType> Selves, List<List<EvidencePath>> ByPath) EvidenceAt(BoundConstraint atom, BindingScope scope)
    {
        Dictionary<(object Of, object At), EvidenceNode> nodes = [];
        var root = Node(atom, scope, null);
        var kept = Reached(x => (x.Ways = Ways(x, null)).Where(static y => y.Kept).SelectMany(static y => y.Needs));
        var needed = kept;
        Settle(static x => x.Decide());
        for (var read = true; read;)
        {
            var level = Needed().FindAll(static x => x.Ways is null);
            level.ForEach(x => x.Ways = Ways(x, x.Supplies));
            read = level.Count > 0;
            needed = Needed(); // With a Type's clauses, which are read as they are made (TypeClauses) and decided here.
            Settle(static x => x.Decide());
        }

        Settle(x => x.Gather(this.ProvenByEach));
        Settle(x => x.Share(this.ProvenByEach));
        var given = root.Ways!.Where(static x => !x.Out).SelectMany(static x => x.Needs).Where(static x => x.Of is BoundConformance).Distinct();
        return ([.. root.Kept, .. root.Rows], root.Callables, [.. kept.Where(static x => x.Of is BoundConformance).Select(static x => (BoundType)x.At)],
            [.. given.Select(x => (x.Ways ??= Ways(x, x.Supplies)).FindAll(static y => !y.Out).ConvertAll(static y => y.Path!.Value))]);

        EvidenceNode Node(object of, object at, EvidenceSupply? supplies)
        {
            if (!nodes.TryGetValue((of, at), out var node))
            {
                nodes.Add((of, at), node = new(of, at, supplies));
            }

            return node;
        }

        List<EvidenceWay> Ways(EvidenceNode node, EvidenceSupply? supplies) => node is { Of: BoundConformance identity, At: BoundType self }
            ? this.PathWays(node, identity, self, (of, at) => Node(of, at, supplies)) : this.AtomWays(node, (BoundConstraint)node.Of, (BindingScope)node.At, supplies, Node);

        // What is kept, all read at once, and what the root rests on by the ways of what is not free.
        List<EvidenceNode> Needed() => [.. kept.Union(Reached(static x => x.Free ? [] : (x.Ways ?? []).Where(static y => !y.Out).SelectMany(static y => y.Needs.Concat(y.Given))))];

        List<EvidenceNode> Reached(Func<EvidenceNode, IEnumerable<EvidenceNode>> by)
        {
            HashSet<EvidenceNode> met = [root];
            List<EvidenceNode> reached = [root];
            for (var i = 0; i < reached.Count; i++)
            {
                reached.AddRange(by(reached[i]).Where(met.Add));
            }

            return reached;
        }

        // The last reached first: a node is mostly reached before what it rests on.
        void Settle(Func<EvidenceNode, bool> grow)
        {
            for (var grew = true; grew;)
            {
                grew = false;
                for (var i = needed.Count - 1; i >= 0; i--)
                {
                    grew |= grow(needed[i]);
                }
            }
        }
    }

    // The ways that give an atom: its parts, a conjunction's or a composed built-in row's; else each declared conformance that its reference
    // selects but for Origins (KnownConformance; those whose reference it is, where one's is: any other is another conformance, 8.6.1), with
    // the two references related at each same place (ConformanceArguments; 8.2.3: every use that took it proved the atom), what the reference
    // supplies (SupplyPremises; its ancestors by the child's paths, PathWays) and the conformance's paths, one met again within its own supply
    // (EvidenceSupply) resting on itself; else its proof: none where it is Refuted, so no use has it. One that is neither Proven nor Refuted there is open,
    // a way that rests on itself: a use may prove it (`D is Owned` at an Origin that is `static` there), so it is neither free nor out. A
    // capability that the Type's structure decides (IntrinsicContract.Judged) holds by its proof whatever a clause declares (8.7.1): its
    // conformances never take it out, and free it only where it is Proven.
    private List<EvidenceWay> AtomWays(EvidenceNode node, BoundConstraint premise, BindingScope scope, EvidenceSupply? supplies, Func<object, object, EvidenceSupply?, EvidenceNode> at)
    {
        if (premise is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
        {
            return [new([], [at(left, scope, supplies), at(right, scope, supplies)], Kept: true)];
        }

        var (subject, contract) = premise.Kind == ConstraintKind.Contract ? (premise.Subject!, premise.Contract) : default;
        List<(BoundConformance Identity, BoundType Reference)> known = [];
        var asked = contract?.Type;
        var one = asked is null ? null : this.KnownConformance(subject!, asked, out known);
        var declared = known.Count > 0 && !IntrinsicContract.Of(contract!.Intrinsic).Judged;
        var proof = declared ? ConstraintProof.Proven : this.ProveConstraint(premise, scope, QuerySite.AfterPass);
        if (proof == ConstraintProof.Refuted)
        {
            return [];
        }

        if (known.Count == 0 && contract is not null && ImplTable.Builtin(subject!, contract).Kind == ImplTable.BuiltinKind.Composed)
        {
            return [new([], [.. subject!.Components.Select(part => at(this.InternConstraint(new(ConstraintKind.Contract, part, contract: contract)), scope, supplies))], Kept: true)];
        }

        node.Open = proof != ConstraintProof.Proven;
        List<EvidenceNode> open = node.Open ? [node] : [];
        if (known.Count == 0)
        {
            // SPEC 3.5.2, 8.6.1: the Copy of a Tuple, a fixed array or a Closure rests on that of its parts, which each use owes (AddCopyRows).
            // Temporary, until PLAN G3105, whose one walk of a structure's parts replaces this.
            List<EvidenceNode> parts = [];
            if (contract?.Intrinsic == IntrinsicKind.Copy && !JudgedByDeclaration(subject!) && !this.TryLeafCapability(subject!, IntrinsicKind.Copy, out _))
            {
                for (var i = 0; i < subject!.Components.Count; i++)
                {
                    if (subject.Components[i] is { StoresOrigin: true } part)
                    {
                        parts.Add(at(this.Proposition(part, contract), scope, supplies));
                    }
                }
            }

            return [OwnWay(premise, [.. open, .. parts])];
        }

        List<EvidenceWay> ways = declared ? [] : [new([], [node], Kept: false)];
        var owner = this.ConstraintScope(subject!.Symbol!.Declaration);
        var matches = known.ConvertAll(x =>
        {
            List<(BoundOrigin Reference, BoundOrigin Conformance)> agreed = [];
            ConformanceArguments(agreed, asked!, x.Reference);
            return (x.Identity, x.Reference, Apart: agreed.FindAll(static y => !ReferenceEquals(y.Reference, y.Conformance)));
        });
        var exact = matches.FindAll(static x => x.Apart.Count == 0);
        node.One |= exact.Count > 1; // SPEC 8.6.1: of one bound reference here, so the paths of one conformance.
        foreach (var (identity, reference, apart) in exact.Count > 0 ? exact : matches)
        {
            var met = supplies;
            while (met is not null && !(ReferenceEquals(met.Identity, identity) && subject.Height >= met.Height))
            {
                met = met.Outer;
            }

            if (met is not null)
            {
                ways.Add(new([], [node], Kept: false));
                continue;
            }

            EvidenceWay way = new([], [at(identity, subject, supplies), .. open], ReferenceEquals(identity, one?.Identity));
            foreach (var (a, b) in apart)
            {
                AddOwed(way.Rows, a, b);
                AddOwed(way.Rows, b, a);
            }

            foreach (var (supplied, ancestor, _) in new SupplyPremises(this, this.BoundContractReference(reference).Contract!, subject, owner))
            {
                if (!ancestor)
                {
                    way.Needs.Add(at(supplied, owner, new(identity, subject.Height, supplies)));
                }
            }

            ways.Add(way);
        }

        return ways;
    }

    // The ways that give a conformance: its available paths (8.9.2; Unavailable), each with its own conditions (PathConditions, in the
    // scope of the declaration of `self`), those of the ancestors that its clause entails (8.8.3) and its `when` atoms. An ancestor is proven by the child's own clause
    // (RootPath), never by one that names the ancestor itself, so its paths are sought under every identity of the Type: a reference with a
    // projection has one for each clause that spells it, and two may differ by Origins alone. Their atoms are the clause's, read once. A
    // path past the height limit has no content there: it rests on itself. On each path the clauses of `self`, and of the base that declares
    // an inherited one, hold (TypeClauses).
    private List<EvidenceWay> PathWays(EvidenceNode node, BoundConformance identity, BoundType self, Func<object, object, EvidenceNode> at)
    {
        List<EvidenceWay> ways = [];
        var scope = this.ConstraintScope(self.Symbol!.Declaration);
        var ancestors = HirTables.Symbol(identity.Contract.Declaration)!.Contract!.Ancestors;
        var entailed = this.ConformancesOf(self.Symbol)!.SelectMany(this.impls.PathsOf).Where(x => ancestors.Any(y => ReferenceEquals(y.Declaration, x.Contract.Declaration))).ToList();
        foreach (var path in this.impls.PathsOf(identity))
        {
            if (this.Unavailable(path, self, scope))
            {
                continue;
            }

            if (this.PathConditions(path, self, new(scope, self.Symbol.Declaration)) is not { } conditions || this.DeclaredPathAt(path, self) is not { Path: var stating, Type: var declared })
            {
                ways.Add(new([], [node], Kept: false) { Path = new(path.Scope, null) });
                continue;
            }

            EvidenceWay way = new([], [.. conditions.Premises.Select(x => at(x, scope))], conditions.Premises.TrueForAll(this.HasEvidence))
            {
                Given = [this.TypeClauses(self, at), this.TypeClauses(declared, at)],
                Path = new(stating.Scope, declared),
            };
            List<OriginRelation> rows = [.. conditions.Rows, .. entailed.Where(x => ReferenceEquals(x.RootPath, path.RootPath)).SelectMany(x => this.PathConditions(x, self, new(scope, self.Symbol.Declaration))?.Rows ?? [])];
            rows.ForEach(x => AddOwed(way.Rows, x.Longer, x.Shorter));
            ways.Add(way);
        }

        return ways;
    }

    // SPEC 8.8.1, 15.3.3 (PLAN G2923): what the clauses of `type`, and of the containers around it, state there, one node for a Type: its
    // Origin relations, its published formation's among them (NextClause), and what the evidence for each of its Constraints owes. They
    // hold at every use of the Type, so wherever one of its conformances is read, and decide none.
    private EvidenceNode TypeClauses(BoundType type, Func<object, object, EvidenceNode> at)
    {
        var (declaration, scope) = (type.Symbol!.Declaration, this.ConstraintScope(type.Symbol.Declaration));
        var node = at(type, scope);
        if (node.Ways is not null)
        {
            return node;
        }

        EvidenceWay way = new([], [], Kept: false);
        node.Ways = [way];
        for (var cursor = this.GivenClauses(type, declaration, default); this.NextClause(type, ref cursor, declaration, default, out var clause);)
        {
            if (!this.AwaitsPublication(cursor))
            {
                AddOwed(way.Rows, clause.Longer, clause.Shorter);
                AddOwed(way.Rows, clause.Equality ? clause.Shorter : clause.Longer, clause.Equality ? clause.Longer : clause.Shorter);
            }
        }

        for (var stating = scope; stating is { Owner: DeclarationContainerKoto { IsRoot: false } }; stating = stating.Parent)
        {
            way.Given.AddRange((stating.Constraints?.DirectFacts ?? []).Select(x => at(this.ContractConstraint(this.StoredConstraint(x, type), scope, null), scope)));
        }

        return node;
    }

    // SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.4 (PLAN G2923): the relations that each of `ways`, what a path owes, proves by itself (15.3.6), over the
    // Origins that any of them names: one member serves every path of a conformance and is checked under each, so its body has only these; and
    // a Type that no declaration states was formed by a use that may have chosen any of them (Common), so its reader has only these too.
    // No other premise of the record counts: that a Type argument is well formed is no premise of the member.
    private HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> ProvenByEach(List<List<(BoundOrigin Longer, BoundOrigin Shorter)>> ways)
    {
        List<BoundOrigin> named = [.. ways.SelectMany(static x => x).SelectMany(static x => new[] { x.Longer, x.Shorter })];
        HashSet<(BoundOrigin Longer, BoundOrigin Shorter)>? each = null;
        var cases = RegionCases.Every;
        foreach (var way in ways)
        {
            OriginPremiseEnvironment environment = new(shared: false);
            named.ForEach(x => this.PremiseNode(environment, x));
            way.ForEach(x => this.AddPremise(environment, x.Longer, x.Shorter, equality: false, OriginPremiseRule.Handed, RegionCases.Every));
            var graph = environment.Closure;
            HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> proven = [];
            for (var node = 0; node < graph.NodeCount; node++)
            {
                this.EvidenceCloseWork++;
                graph.Close(node, -1, cases, OriginPremiseRules.Of(OriginPremiseRule.Anchor));
                for (var i = 0; i < graph.LastWork.Insertions; i++)
                {
                    AddOwed(proven, graph.Origin(graph.ReachedNode(i))!, graph.Origin(node)!);
                }
            }

            each ??= proven;
            each.IntersectWith(proven);
        }

        return each!;
    }

    // An erased callable's relations (owner decision 2026-10-17, DECISIONS R4-M52): its implementation was compared where it was
    // converted, under premises no view reads, so no absence of a relation among its fixed Origins is proven (SPEC 15.6.4), but that of a
    // finite one above a fixed one (BarFinite): each fixed Origin of an input, among the atoms from `start`, outlives each fixed Origin of
    // an output, its result's, one its inputs let it write or one that a value written there carries (RetentionAtom.Gives), and, where it
    // meets a carrier through no shared layer (HiddenWritable, PLAN G963: a writer `absorb(self: uniq/Self, r: E)`, or
    // `set: (T, E)` taking the T by value), that carrier's ReachedNode, the storage its implementation may write through the part's
    // exclusive layers (SPEC 15.6.4 route 2 applied to its own signature); a result it returns replaces a part and reaches none (DECISIONS
    // R4-M154). Its per-call Origins (IsFixed, its Binder's) keep only its own premises: its well-formedness and, for an erased callee,
    // its clauses (AddClausePremises); through them its fixed ones reach an output that lends (JoinLent). `rule`: the edges' rule, `Input`
    // for an erased callee's own, `Handed` for a callable a contract hands its body (AddErasedSignature).
    private void AddErasedRelations(OriginPremiseEnvironment environment, int start, Koto? binder, OriginPremiseRule rule)
    {
        var atoms = this.retentionAtoms;
        for (var i = start; i < atoms.Count; i++)
        {
            if (atoms[i].Input < 0 || !IsFixed(atoms[i], binder))
            {
                continue;
            }

            var longer = this.AtomNode(environment, atoms[i]);
            for (var j = start; j < atoms.Count; j++)
            {
                if (atoms[j].Gives(rule) && IsFixed(atoms[j], binder))
                {
                    AddPremiseEdge(environment.Closure, longer, this.AtomNode(environment, atoms[j]), rule, RegionCases.Every);
                }

                if (atoms[j] is { Input: >= 0, HiddenWritable: true, Carrier: { } carrier } && IsFixed(atoms[j], binder))
                {
                    AddPremiseEdge(environment.Closure, longer, this.ReachedNode(environment, carrier), rule, RegionCases.Every);
                }
            }
        }
    }

    // SPEC 15.6.4, 15.3.7, 15.6.1 (DECISIONS R4-M52 as amended; PLAN G2278): where an output of an erased signature, its result or a writable
    // input position, lends, names a per-call Origin (NamesPerCall), the fixed Origins of its inputs are one: the implementation may relate
    // any two of them, as its conforming Type or its conversion site does, and one that the signature places above the per-call Origin, by a
    // layer or a clause, then carries the others to it. An occurrence inside the binding of the callee's own Type parameter
    // (RetentionAtom.Own) is opaque to every implementation (SPEC 8.15.1). The Origins of a requirement's Self and Contract reference need no
    // join of their own: without Type parameters of its own, it relates only Origins that its inputs or outputs name (its own Constraints are
    // open: PLAN G2278, step c). They meet at a node of their own by an edge each way, never by edges between them: Related drops a layer
    // that a direct edge relates. The closures enter no finite one of the calling body from a fixed one (BarFinite), so the node joins no
    // such pair; finite ones stay one among themselves: a local that stores another's Borrow relates them, and the calling body's premises
    // are no part of a contract's view (its valid loss: PLAN G2278). `rule`: the edges' rule, as AddErasedRelations'.
    private void JoinLent(OriginPremiseEnvironment environment, int start, Koto? binder, OriginPremiseRule rule)
    {
        var atoms = this.retentionAtoms;
        var (first, several, lends) = (-1, false, false);
        for (var i = start; i < atoms.Count; i++)
        {
            lends |= atoms[i].Gives(rule) && NamesPerCall(atoms[i].Origin, binder);
            if (IsJoined(atoms[i], binder))
            {
                var node = this.AtomNode(environment, atoms[i]);
                (first, several) = (node, several || (first >= 0 && node != first));
            }
        }

        if (!lends || !several)
        {
            return;
        }

        var joined = environment.Closure.Node();
        for (var i = start; i < atoms.Count; i++)
        {
            if (IsJoined(atoms[i], binder))
            {
                var node = this.AtomNode(environment, atoms[i]);
                AddPremiseEdge(environment.Closure, node, joined, rule, RegionCases.Every);
                AddPremiseEdge(environment.Closure, joined, node, rule, RegionCases.Every);
            }
        }

        // A fixed input occurrence: no meet of a per-call Origin, and none inside the callee's own Type parameter.
        static bool IsJoined(in RetentionAtom atom, Koto? binder)
            => atom is { Input: >= 0, Own: false } && IsFixed(atom, binder) && !NamesPerCall(atom.Origin, binder);
    }

    // SPEC 15.6.5 ("a chain requiring a finite Origin to outlive a fixed Origin outside its bound" is Refuted), 15.6.4 (PLAN G2692): the kinds
    // of the graph's nodes in the innermost body that formed a finite Origin among them: Finite there (LocalOf), Fixed around it (an Origin:
    // FixedAround, or a region that is NeverFinite; an abstract Type's hidden Origins, a carrier's nodes: where a declaration enclosing the
    // body binds the Type), or neither, which keeps every row: each doubt, and each Origin that a call chooses (Chosen), which is the
    // calling body's own too where the function that binds it encloses that body. The closures then reach no finite node past a fixed one
    // (OriginPremiseClosure.Bar), whatever relation states it. `callee`, `host`: the Binders of the callee's own Origins and of those of the
    // callee that hands it (ErasedCallee.Host).
    private void BarFinite(OriginPremiseEnvironment environment, Koto? callee, Koto? host)
    {
        if (this.retentionViews.Instantiated.Solved is { Callee: null })
        {
            return;
        }

        var closure = environment.Closure;
        var count = closure.NodeCount;
        var locals = Reused(ref this.retentionLocals, count);
        BoundOrigin? local = null;
        for (var node = 0; node < count; node++)
        {
            locals[node] = this.LocalOf(closure.Origin(node));
            local = locals[node] is { } found && (local is null || EnclosingAtom(local, found.Body)) ? found : local;
        }

        if (local is null)
        {
            return;
        }

        var kinds = Reused(ref this.retentionNodeKinds, count);
        for (var node = 0; node < count; node++)
        {
            kinds[node] = locals[node] is { } own && own.Body == local.Body ? OriginAtomKind.Finite
                : closure.Origin(node) is { } origin && (this.FixedAround(origin, local.Body) || (RegionIn(origin, local.Body) && this.NeverFinite(origin, local.Body))) &&
                    !NamesPerCall(origin, callee) && !NamesPerCall(origin, host) && !this.ChosenInside(origin) ? OriginAtomKind.Fixed : OriginAtomKind.Inferred;
        }

        foreach (var nodes in (ReadOnlySpan<Dictionary<BoundType, int>>)[this.retentionCarriers, this.retentionReachedNodes])
        {
            foreach (var (carrier, node) in nodes)
            {
                if (carrier is { Kind: BoundTypeKind.Parameter, Symbol.Scope.Owner: { } owner } && !ReferenceEquals(owner, callee) && !ReferenceEquals(owner, host) &&
                    this.InContract(owner, local.Body))
                {
                    kinds[node] = OriginAtomKind.Fixed;
                }
            }
        }

        closure.Bar(kinds, count);
    }

    // BodyLocal, a called function's own Origin read at the value that the call fixed (SolvedOrigins; SPEC 15.6.4, step 3).
    private BoundOrigin? LocalOf(BoundOrigin? origin)
        => this.BodyLocal(origin) ??
            (this.retentionViews.Instantiated.Solved is { } solved && origin is not null && solved.Names(origin) && !this.ChosenInside(origin) ? solved.Local : null);

    // Whether a callable that the contract hands its body binds an Origin that `origin` names: each call of it chooses the Origin anew.
    private bool ChosenInside(BoundOrigin origin)
    {
        foreach (var entry in this.retentionHanded)
        {
            if (NamesPerCall(origin, entry.Binder))
            {
                return true;
            }
        }

        return false;
    }

    // The finite Origin, in the body that formed it (BoundByItsBody), that outlives `origin` in every Semantics case, so that `origin` ends with
    // that body too; null without one: the Origin itself, an operand of a meet, or a bound that the body recorded for a region and judges
    // (one present in some cases alone does not count).
    private BoundOrigin? BodyLocal(BoundOrigin? origin)
    {
        var region = origin is not null && IsLocalRegion(origin) ? origin : null;
        var (read, leaving) = region is null ? (origin, BorrowPattern.None) : (this.SourcesValue(region, BorrowPattern.None), Leaving(this.SourceEntries(region)));
        for (var i = 0; read is not null && i <= read.Operands.Count; i++)
        {
            var atom = i == read.Operands.Count ? read : read.Operands[i];
            var every = this.BoundByItsBody(this.ResolveReceiver(atom));
            for (var s = BorrowPattern.None.Next(leaving); every && !s.IsNone; s = s.Next(leaving))
            {
                every = this.SourcesValue(region!, s) is { } other && (ReferenceEquals(other, atom) || other.Operands.Contains(atom));
            }

            if (every)
            {
                return this.ResolveReceiver(atom);
            }
        }

        return null;
    }

    // SPEC 15.3.6, 15.6.5 (M's ruling 7 on PLAN G2278): whether no finite Origin outlives `region`, a region of `body`, in any Semantics case: the
    // body's rows are complete (RetentionState), and each bound recorded on the region and its value in each case, read in turn through the
    // body's other regions, each once, is fixed around the body. A doubt answers false: a region with neither, or with no analyzed case, a raw
    // anchor, another declaration's Origin.
    private bool NeverFinite(BoundOrigin region, ExecutableBody body)
    {
        if (!this.retentionComplete)
        {
            return false;
        }

        this.finiteWork.Clear();
        this.finiteReached.Clear();
        this.finiteWork.Add(region);
        while (this.finiteWork.Count != 0)
        {
            var origin = this.finiteWork[^1];
            this.finiteWork.RemoveAt(this.finiteWork.Count - 1);
            if (!this.finiteReached.Add(origin))
            {
                continue;
            }

            var read = this.finiteWork.Count;
            for (var i = 0; this.LocalRegionBound(origin, i) is { } bound; i++)
            {
                this.finiteWork.Add(bound.Origin);
            }

            if (origin.Operands.Count != 0)
            {
                this.finiteWork.AddRange(origin.Operands);
                continue;
            }

            if (!RegionIn(origin, body))
            {
                if (!this.FixedAround(origin, body))
                {
                    return false;
                }

                continue;
            }

            if (this.VaryingBinders(origin.Binder) is not { } varying)
            {
                return false;
            }

            var pattern = BorrowPattern.None;
            do
            {
                if (this.Table.At(origin, RegionCases.Exact(pattern, BorrowPattern.All)) is { } value && !ReferenceEquals(value, origin))
                {
                    this.finiteWork.Add(this.ResolveReceiver(this.CompletedOrigin(value)));
                }
            }
            while (!(pattern = pattern.Next(varying)).IsNone);
            if (this.finiteWork.Count == read)
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 15.6.4, 15.2.3 (PLAN G2264): in a retention's graph each Origin that a projection's Origin arguments and Contract reference name
    // outlives what the projection's atom (OwnedOrigin) does, by an edge of its own: a retention asks which Loans a value may carry, and what
    // the projection stores may be a Borrow at any of them, so the relation is followed here although no premise states it, and the layers of
    // a source's path read direct edges (Related). Its subject is none of them: a value of it gives one of the projection only through a
    // requirement or a callable, whose signature says so, or a Field, which is walked itself (PLAN G2411). Each has the rule of the edge that
    // it comes from, so what a contract's declarations prove rests on it where that is a premise (ContractFlow.Proven). Over the edges it adds
    // too, a nested projection's, each distinct one once; after the computation's last premise and before its regions are read (AddRegionMeet).
    // An atom is the longer end of premises alone.
    private void AddOwnedParts(OriginPremiseEnvironment environment)
    {
        for (var edge = 0; edge < environment.Closure.EdgeCount; edge++)
        {
            this.AddOwnedPart(environment, edge);
        }
    }

    // The same for one edge (AddOwnedParts; FormContract's loop, which leaves out the edges to `static`). A projection at some choice of a callable
    // (Binding.ChoiceOf) stores nothing of its own to read: its edges tell what each one that it may be does (AddProjectionPremises).
    private void AddOwnedPart(OriginPremiseEnvironment environment, int edge)
    {
        if (this.AddOwnedOrigins(environment, edge) is { } projection)
        {
            var (_, shorter, rule, cases) = environment.Closure.Edge(edge);
            this.AddStoredPremises(environment, projection.Components[1], shorter, rule, cases.Fixed);
        }
    }

    // AddOwnedPart of the projection's Origin arguments alone; the projection, null where the edge tells nothing.
    private BoundType? AddOwnedOrigins(OriginPremiseEnvironment environment, int edge)
    {
        var (longer, shorter, rule, cases) = environment.Closure.Edge(edge);
        if (environment.Closure.Origin(longer)?.Projection is not { } projection || environment.Closure.Repeats(edge) ||
            Array.Exists(this.SummaryOf(projection).Nodes, static x => x.IsChoice))
        {
            return null;
        }

        for (var i = 0; i < projection.OriginArguments.Count; i++)
        {
            AddPremiseEdge(environment.Closure, this.PremiseNode(environment, projection.OriginArguments[i]), shorter, rule, cases);
        }

        return projection;
    }

    // An atom's node: an Origin's own, or a carrier's one unnamed node for the computation, the Origins its instances hide (SPEC 15.3.5,
    // R4-M36), so occurrences of one carrier share it.
    private int AtomNode(OriginPremiseEnvironment environment, in RetentionAtom atom)
    {
        if (atom.Carrier is not { } carrier)
        {
            return this.PremiseNode(environment, atom.Origin!);
        }

        if (!this.retentionCarriers.TryGetValue(carrier, out var node))
        {
            node = environment.Closure.Node();
            this.retentionCarriers.Add(carrier, node);
        }

        return node;
    }

    // The ReachedNode (retentionReachedNodes) of a part that names what an abstract part hides (HiddenParts), one per part for the
    // computation. SPEC 15.2.3 (Unresolved projections), 15.6.4 route 2: a use's binding of `F.Pl(a, q)` names Origins of OwnedOrigins(F),
    // a and q, so what it hides is storage of its own, never F's: it may hold what F's may (Input) and a value of a and of q, per-call ones
    // included: under `Input` where the computation is an erased callee's, whose implementation writes there, else under `Handed` (a
    // visible body writes there only through a callable it is handed: its own rows take none, the gate's Whole closure follows them).
    private int ReachedNode(OriginPremiseEnvironment environment, BoundType part)
    {
        if (this.retentionReachedNodes.TryGetValue(part, out var node))
        {
            return node;
        }

        node = environment.Closure.Node();
        this.retentionReachedNodes.Add(part, node);
        if (IsCarrier(part))
        {
            return node;
        }

        var written = this.retentionErased ? OriginPremiseRule.Input : OriginPremiseRule.Handed;
        for (var i = 0; i < part.OriginArguments.Count; i++)
        {
            AddPremiseEdge(environment.Closure, this.PremiseNode(environment, part.OriginArguments[i]), node, written, RegionCases.Every);
        }

        var start = this.retentionHides.Count;
        for (var i = 0; i < part.Components.Count; i++)
        {
            this.HiddenParts(this.RetentionType(part.Components[i]));
        }

        for (var i = start; i < this.retentionHides.Count; i++)
        {
            AddPremiseEdge(environment.Closure, this.ReachedNode(environment, this.retentionHides[i]), node, OriginPremiseRule.Input, RegionCases.Every);
        }

        this.retentionHides.RemoveRange(start, this.retentionHides.Count - start);
        return node;
    }

    // Each atom's node, interned before the catalog's walk, so the law of a projection reaches them (no R5: a contract's environment holds
    // no fact of a body, PLAN G2532); a local region equals its solved value or reaches the meet of its sources (AddRegionMeet), each region
    // read once per computation.
    private int[] RetentionNodes(OriginPremiseEnvironment environment)
    {
        var atoms = this.retentionAtoms;
        var nodes = new int[atoms.Count];
        for (var i = 0; i < atoms.Count; i++)
        {
            nodes[i] = this.AtomNode(environment, atoms[i]);
            this.AddRegionMeet(environment, atoms[i].Origin);
        }

        return nodes;
    }

    // SPEC 15.3.6, 15.6.4, 15.6.5, 8.15.2 (DECISIONS: G570, R7-M351, R7-M444): a local region, or one in a meet, is read at each borrow
    // pattern b its retention view admits (ViewPatterns over its binder's cases: a binder the view fixes to a borrow is in b, one fixed to
    // another Semantics is not, a varying one it leaves free gives both), its value's regions in turn. At b it outlives each of its ends
    // there (RegionEnds; the owner's O-730 (A)); where its variable reads its lower bounds there it equals its strongest end (StrongestEnd,
    // the region table's row, also where At is null only by E3), and with none outlives only those ends (15.6.5's Closure sentence: never
    // its sources, which are its upper bounds); else it equals its value there (At: a `let` region's published value, a `var` region's meet
    // of its upper bounds, a call's open region's sources present there), or with none outlives the meet of its sources present at b, read
    // in the tense of Binding's fit (JudgeLocalRegion), and is outlived by that meet where its body runs in the call: the callee's own body
    // or one nested in it (retentionCallee; 15.8.2: its values hold what its sources hold; 15.6.5: each source outlives it in its body, a
    // relation of that body). It, or the meet that names it, is so outlived too by each source supplied there in a case the view admits, by
    // a nested body or by its own, "also" beside its value (15.8.2; LocalRegion.Supplied, read as ReadAbove reads it; no bound, 15.6.5, so
    // none of SourcesValue, which the candidate, the proof and the capability facts read; PLAN G3130). A body the call does not run, the
    // caller's or one enclosing the callee, supplies the callee none of its inferred relations (15.6.4, 15.6.5; PLAN G2070); a self-call,
    // whose callee's body is the caller's too, reads the caller's (a limit that only adds edges). So a Closure's contract naming an enclosing
    // region retains what its value holds in each case (a capture and a
    // result over one value), and a returned Closure's environment over a region of its maker's body what that region's sources hold. A
    // region with no analyzed case (ViewPatterns null) adds no edge. Every pattern's edges are at Condition 0 in the one retention graph,
    // each relation once: a temporary structure, removed when a retention view fixes the varying binders of every region its contract names
    // (TyCtxt.CasesOf keys them, a Semantics cases component change) or when one closure per pattern group lands. Retention's own edges: its
    // environment is per computation, so no proof reads them.
    private void AddRegionMeet(OriginPremiseEnvironment environment, BoundOrigin? origin)
    {
        for (var i = 0; origin is not null && i < origin.Operands.Count; i++)
        {
            this.AddRegionMeet(environment, origin.Operands[i]);
        }

        if (origin is null || !IsLocalRegion(origin) || !this.retentionRegions.Add(origin) ||
            this.ViewPatterns(origin.Binder, this.retentionViews.Instantiated.Cases) is not var (cases, varying))
        {
            return; // A region is read once per retention computation (the owner's O-426 (a); the Front's C1).
        }

        // The relations' Origins from `start` (valueAtoms, each once): what the region outlives; `equal`, the first Origin it equals.
        var (borrows, free, region, atoms, start) = (cases.Fixed, cases.Beside(varying), this.PremiseNode(environment, origin), this.valueAtoms, this.valueAtoms.Count);
        var runs = false; // Whether its body runs in the call: the callee's own body or one nested in it.
        for (var body = this.RegionBody(origin); body is not null && !runs; body = BodyOwner(body))
        {
            runs = ReferenceEquals(body, this.retentionCallee);
        }

        BoundOrigin? equal = null;
        var pattern = BorrowPattern.None;
        do
        {
            var (inCase, ends) = (borrows | pattern, atoms.Count);
            this.RegionEnds(origin, inCase, atoms);
            for (var i = ends; i < atoms.Count;)
            {
                i = AddOutlives(atoms[i].Origin, i, ends) ? i + 1 : i;
            }

            var (value, lowers, inner) = this.RowInCase(origin, inCase); // per pattern: the case alone (rs-6g B3 (a))
            if (lowers)
            {
                var (end, read) = this.StrongestEnd(origin, this.RegionBody(origin), inCase);
                value = end is null ? null : this.ResolveReceiver(this.CompletedOrigin(this.FixedAtCall(end) ? read! : end));
            }

            if ((value ?? (inner ? this.SourcesValue(origin, inCase) : null)) is { } longer)
            {
                atoms.Add(new(longer));
                AddOutlives(longer, atoms.Count - 1, atoms.Count - 1);
                if ((value is not null || runs) && !ReferenceEquals(longer, equal))
                {
                    equal ??= longer;
                    AddPremiseEdge(environment.Closure, this.PremiseNode(environment, longer), region, OriginPremiseRule.Input, RegionCases.Every);
                }
            }
        }
        while (!(pattern = pattern.Next(free)).IsNone);
        atoms.RemoveRange(start, atoms.Count - start);
        foreach (var (supply, meet) in runs ? CollectionsMarshal.AsSpan(this.Region(origin)?.Supplied) : default)
        {
            this.BoundEntries(supply, this.RegionBody(origin), atoms);
            for (var i = start; i < atoms.Count; i++)
            {
                if (atoms[i] is var source && source.Cases.Fixed.PresentIn(borrows | free) && source.Cases.StandsFrom(borrows))
                {
                    AddPremiseEdge(environment.Closure, this.PremiseNode(environment, source.Origin), this.PremiseNode(environment, meet ?? origin), OriginPremiseRule.Input, RegionCases.Every);
                    this.AddRegionMeet(environment, source.Origin);
                }
            }

            atoms.RemoveRange(start, atoms.Count - start);
        }

        // The edge `region outlives` the Origin at `i` and its read in turn, unless an earlier relation from `start` named it (then it is
        // removed); whether it is kept. A `let` region among a meet's sources with no candidate reaches its own.
        bool AddOutlives(BoundOrigin shorter, int i, int checkedTo)
        {
            for (var j = start; j < checkedTo; j++)
            {
                if (ReferenceEquals(atoms[j].Origin, shorter))
                {
                    atoms.RemoveAt(i);
                    return false;
                }
            }

            AddPremiseEdge(environment.Closure, region, this.PremiseNode(environment, shorter), OriginPremiseRule.Input, RegionCases.Every);
            this.AddRegionMeet(environment, shorter);
            return true;
        }
    }

    // What a call knows of the erased callable it calls beside its instantiated signature (TyCtxt.ErasedCallee for a callee with a
    // declaration): the Binder of its per-call Origins, whose clauses and Constraints it states; the call's substitution (Types: null for a
    // Function value, an abstract F and a destruction), whose declaring Type is the Type or Contract reference that declares it; whether its
    // implementation may relate the fixed Origins of its inputs (JoinLent): a requirement's and a Function value's, not a virtual's; and
    // Host, the Binder of the Origins the call chooses (BarFinite, R7-M389): a direct call's its own Binder, a handed callable's
    // the handing callee's (TyCtxt.RecordOf; PLAN G2301), so a recursive call reads none of the callee's own Origins as fixed around the
    // body. An override that makes two of its declaring Type's arguments one runs only behind a view at its base clause's arguments, all
    // `static` (SPEC 15.8.1), which the struct's variance keeps exact (SPEC 15.3.5, Virtual slots); at `static` no argument carries a Loan
    // of the calling body, since no `uniq` has that Origin (SPEC 15.2.3). So a virtual's retention is the original's signature at the
    // receiver's static Type (O-845 (2)).
    internal readonly record struct ErasedCallee(Koto? Binder, Subst? Types, bool Relates, Koto? Host);

    // SPEC 15.6.4: a callable the contract being computed hands its body, an erased callable it may call (the head's contract), in its two
    // readings: Declared, its signature as the callee's declaration states it, in its view (the reading Compose links by, and HandedTypes);
    // Signature, Declared under the callee's instance, in the view's cases (the
    // instantiated reading, whose relations the computation adds: AddErasedSignature); Binder, the declaration binding its per-call Origins
    // (a Function Type's FunctionTypeKoto, a requirement's own declaration, a Property accessor's Binder); Instance, the callable value's
    // Type there (a Callable bound's subject, a Function part itself), null for a Member's; Member, the member that a call of it names, at its
    // instance there (TyCtxt.Synthesized, case-free: a requirement on its Self and Contract reference), null for a callable value; Record,
    // what it keeps (TyCtxt.RecordOf), ReceiverLift, the reads by which that record's input 0 lies above the entry's parameter 0
    // (RecordOf's lift: 1 or 0), Row, which reading RecordOf took (HandedRow), and Relates, whether its implementation may relate the fixed
    // Origins of its inputs (ErasedCallee.Relates), both decided for every entry it reads, also one with no record. Formed: of a requirement
    // that a scope hands its body, the parts of its Self that it names and that scope's own premises give a form which may relate Origins, for its body knows no other
    // (PartsGivenForm), as a tuple; null for none. Function: the Member
    // where it names a function; a Property's accessor has no declaration that a direct call's contract reads, so its Member is its erased
    // signature's substitution alone (ErasedCallee.Types).
    // HandedSignatures lists the Callable bounds and requirements and the Function parts of the declared Types and of the bounds, in the callee's terms, which TyCtxt instantiates
    // (HandedInstances); TyCtxt.InstanceParts then adds the Function parts of the instance's Types that no entry's Signature is, Declared
    // null: a part only the instance shows (`T := (A) -> B`), which the body cannot call by its declaration; a Closure's own (PLAN
    // G2311); an erased signature's (RetainsErased). The list is complete before the computation opens.
    internal readonly record struct HandedCallable(
        BoundType? Declared, BoundType Signature, Koto? Binder, BoundType? Instance, Subst? Member, CallRetention? Record, int ReceiverLift = 0, HandedRow Row = HandedRow.Erased, bool Relates = true, BoundType? Formed = null)
    {
        internal Subst? Function => this.Member is { Target.Property: null } ? this.Member : null;

        /// <summary>Gets what its calls choose by its own Type parameters, in the contract that hands it (Binding.FormContract, which forms it once for all its readers); None in any other list.</summary>
        internal QuantifiedOrigins Quantified { get; init; } = QuantifiedOrigins.None;
    }

    // SPEC 15.6.4: of the Origins of a callable's signature, those that a call of it chooses by its own Type parameters alone (Own) and those that none does (Given): what its Self, its
    // Contract's arguments and its clauses fix. One in neither the signature chooses itself, or is a projection at such a one (FormQuantified).
    internal sealed record QuantifiedOrigins(HashSet<BoundOrigin> Own, HashSet<BoundOrigin> Given)
    {
        internal static QuantifiedOrigins None { get; } = new([], []);
    }

    // SPEC 15.6.4, 8.6.1 (design-t 13.3, 14.4; T3's c0): the row of a handed callable's record, TyCtxt.RecordOf's one decision, which
    // AddErasedSignature reads: Erased, 15.6.4's erased reading by the entry's signature (R4-M52's relations), every entry RecordOf does not
    // read; Visible, a Closure's or a Function Item's own signature (the Value path's record); Conformance, a function requirement at a Self
    // with no abstract part whose atom has evidence (HasHandedEvidence), read by the Contract's signature at that Self (ContractRetains)
    // and related by its conformance, not as an erased callee.
    internal enum HandedRow : byte
    {
        Erased,
        Visible,
        Conformance,
    }

    // SPEC 8.2.3 (PLAN G2521): what a contract's own identities say of its instance (CalleeFormsOf). Types: the substitution of the instance;
    // Identities: each in the callee's terms, read by AddConstraintPremises; Forms: the form of each abstract Type of the instance that one
    // binds, then each answer of CalleeForm; Past: the Types whose stored parts lie past StorageBound or their storage's Limit, subjects of the computation;
    // Cut: the forms are not decided (StatedClasses), so a retention that reads them is Unsupported (AGENTS Diagnostics), never a missing row.
    internal sealed class CalleeForms(Subst types)
    {
        internal Subst Types { get; } = types;

        internal List<(BoundType Type, BoundType Form)> Identities { get; } = new();

        internal Dictionary<BoundType, BoundType> Forms { get; } = new(ReferenceEqualityComparer.Instance);

        internal List<BoundType> Past { get; } = new();

        internal bool Cut { get; set; }
    }

    // The own Origins of a directly called function (Callee, their Binder) that its call fixes at a finite Origin of the calling body (Local,
    // one for each body): a bit per declared Origin and per input Origin (Solve); one past the 64th is not known. Unknown (no Callee): the
    // record's Types name own Origins of a called function whose values it does not hold (TyCtxt.Handing).
    internal readonly record struct SolvedOrigins(BindingSymbol? Callee, BoundOrigin? Local, ulong Origins, ulong Inputs)
    {
        internal static SolvedOrigins Unknown => default;

        internal bool Names(BoundOrigin origin)
        {
            var names = ReferenceEquals(origin.Binder, OriginBinder((FunctionKoto)this.Callee!.Declaration)) && origin.Kind switch
            {
                OriginKind.Parameter => origin.Slot < 64 && (this.Origins & (1UL << origin.Slot)) != 0,
                OriginKind.Input => origin.InputIndex < 64 && (this.Inputs & (1UL << origin.InputIndex)) != 0,
                _ => false,
            };
            for (var i = 0; !names && i < origin.Operands.Count; i++)
            {
                names = this.Names(origin.Operands[i]);
            }

            return names;
        }
    }

    // Whose abstract Types a retention view shows (RetentionView; SPEC 8.15.1). Instance: those of an instance, a caller's or an erased callee's,
    // each standing for one admitted binding that the code behind the call may know. Own: the reading declaration's own, whose body is checked
    // once for every binding (SPEC 15.5's check, a specialization's bound). Kept: the same as the callee's declared Types state them (the kept
    // reading, beside its instance's).
    internal enum ShownTypes : byte
    {
        Instance,
        Own,
        Kept,
    }

    // A retention computation's reading of its Types (retentionViews, TyCtxt's RetentionKey): the premise scope Identical judges in, and
    // the view's cases (SPEC 8.15.2) restricted by TyCtxt.CasesOf (the pair binders the call reads; for a callee or Type containing a
    // nested definition, the whole view), an interned array, so equality compares it by reference. The cases are read only through
    // Cases, which is unset in default(RetentionView), the state outside a computation: a read there is a broken contract
    // (InternalInvariant), distinct from the empty view []. Whose: whose abstract Types it shows (ShownTypes), which decides how a Type is formed
    // (InView) and whether two Types are compared as written (Fits).
    internal readonly record struct RetentionView
    {
        private readonly PairCase[]? cases;

        internal RetentionView(BindingScope? premises, PairCase[] cases, ShownTypes whose = ShownTypes.Instance, CalleeForms? callee = null, SolvedOrigins? solved = null)
            => (this.Premises, this.cases, this.Whose, this.Callee, this.Solved) = (premises, cases, whose, callee, solved);

        /// <summary>Gets the called function's own Origins that the call fixes at a finite one of its body, null for none.</summary>
        internal SolvedOrigins? Solved { get; init; }

        internal BindingScope? Premises { get; }

        /// <summary>Gets whose abstract Types it shows.</summary>
        internal ShownTypes Whose { get; }

        /// <summary>Gets the callee's own identities and the forms that they give the instance's abstract Types (Binding.CalleeFormsOf), null for
        /// none. They follow from the callee, its instance and Premises, which TyCtxt's RetentionKey holds, so its views are built without them.</summary>
        internal CalleeForms? Callee { get; }

        internal PairCase[] Cases => this.cases ?? throw new InvalidOperationException("A retention walk read the view's cases outside a computation (InternalInvariant).");
    }

    // SPEC 8.8.2: a path as the one that declares it (DeclaredPathAt): its conformance scope and the Type there; null where that does not form.
    internal readonly record struct EvidencePath(BindingScope Scope, BoundType? Type);

    // One way that gives a node: the relations that it owes and the nodes that it needs; Kept: what needs it is read whatever is free; Given:
    // what holds with it and never decides whether it is left (TypeClauses); Path: that of a conformance; Callable: the Callable atom that it is
    // (OwnWay), null for none.
    private readonly record struct EvidenceWay(HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> Rows, List<EvidenceNode> Needs, bool Kept)
    {
        internal List<EvidenceNode> Given { get; init; } = [];

        internal EvidencePath? Path { get; init; }

        internal BoundConstraint? Callable { get; init; }

        internal bool Out => this.Needs.Exists(static x => x.Out);

        internal bool Open => this.Needs.Exists(static x => x.Open);
    }

    // SPEC 8.3.3: a declared conformance whose supply a node is read in, the height of its Type there and the supplies around it. As in the
    // use's walk (evidenceSupplies), one met again within its supply at a Type that is no smaller was verified without itself, and a reading
    // that followed it need not end.
    private sealed record EvidenceSupply(BoundConformance Identity, int Height, EvidenceSupply? Outer);

    // An atom (a BoundConstraint, judged in the BindingScope At), a conformance (a BoundConformance at the Type At) or a Type's clauses (the
    // BoundType, TypeClauses) in the evidence at a record's key (EvidenceAt), its Ways null until it is read, in the Supplies in which it was
    // first needed. SPEC 8.9.2: it is out where no way is left, free where one way owes nothing, open where the key neither proves nor refutes
    // the atom or every way that is left rests on an open node; else its Rows are, of the ways that are left: what all owe for an atom, whose
    // conformances a use takes any of, the open ones only where no other is, and what each proves for one conformance (One), whose paths one member
    // serves and is checked under, the open ones too.
    // Callables: the Callable atoms of the ways that are left, but none where the paths of one conformance have a free one: what the paths of one
    // member bring counts only where each of them proves it, "whether or not the path is available there" (15.6.4, 8.9.2). A limit: a path that
    // this Self does not meet is out and one that it leaves open is not free, so neither frees the others (PLAN G3171).
    // Kept: what its kept ways and its paths' own conditions owe, free or not. Decide, Gather and Share say whether they changed it: the first
    // two only ever add, and Share, after them, only takes away, so Gather joins what the paths of a conformance prove together.
    private sealed class EvidenceNode(object of, object at, EvidenceSupply? supplies)
    {
        internal object Of { get; } = of;

        internal object At { get; } = at;

        internal EvidenceSupply? Supplies { get; } = supplies;

        internal List<EvidenceWay>? Ways { get; set; }

        internal HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> Rows { get; } = [];

        internal HashSet<(BoundOrigin Longer, BoundOrigin Shorter)> Kept { get; } = [];

        internal HashSet<BoundConstraint> Callables { get; } = [];

        internal bool Out { get; private set; }

        internal bool Free { get; private set; }

        internal bool Open { get; set; }

        // Whether its ways are the paths of one conformance (8.9.2).
        internal bool One { get; set; } = of is BoundConformance;

        internal bool Decide()
        {
            var was = (this.Out, this.Free, this.Open);
            this.Out = this.Ways?.TrueForAll(static x => x.Out) == true;
            this.Free = this.Ways?.Exists(static x => x.Rows.Count == 0 && x.Callable is null && x.Needs.Concat(x.Given).All(static y => y.Free)) == true;
            this.Open |= !this.Out && this.Ways?.TrueForAll(static x => x.Out || x.Open) == true;
            return was != (this.Out, this.Free, this.Open);
        }

        internal bool Gather(Func<List<List<(BoundOrigin Longer, BoundOrigin Shorter)>>, HashSet<(BoundOrigin Longer, BoundOrigin Shorter)>> provenByEach)
        {
            var count = this.Rows.Count + this.Kept.Count + this.Callables.Count;
            foreach (var way in this.Ways!.FindAll(static x => !x.Out))
            {
                if (way.Kept || this.Of is BoundConformance)
                {
                    this.Kept.UnionWith(way.Rows);
                }

                if (way.Kept)
                {
                    way.Needs.ForEach(x => this.Kept.UnionWith(x.Kept));
                }

                if (!this.One || !this.Free)
                {
                    this.Callables.UnionWith(way.Needs.Concat(way.Given).SelectMany(static x => x.Callables));
                    this.Callables.UnionWith(way.Callable is { } callable ? [callable] : []);
                }
            }

            var owed = this.Owed();
            List<(BoundOrigin Longer, BoundOrigin Shorter)> all = [.. owed.SelectMany(static x => x)];
            this.Rows.UnionWith(owed.Count > 1 && this.One ? provenByEach([all]) : all);
            return this.Rows.Count + this.Kept.Count + this.Callables.Count > count;
        }

        internal bool Share(Func<List<List<(BoundOrigin Longer, BoundOrigin Shorter)>>, HashSet<(BoundOrigin Longer, BoundOrigin Shorter)>> provenByEach)
        {
            var (count, owed) = (this.Rows.Count, this.Owed());
            this.Rows.IntersectWith(owed.Count > 1 && this.One ? provenByEach(owed) : owed.SelectMany(static x => x));
            return this.Rows.Count < count;
        }

        // What each way that counts owes: none of a free node, else those left, an atom's open ones only where no other is.
        private List<List<(BoundOrigin Longer, BoundOrigin Shorter)>> Owed()
        {
            var left = this.Free ? [] : this.Ways!.FindAll(static x => !x.Out);
            return (!this.One && left.FindAll(static x => !x.Open) is { Count: > 0 } decided ? decided : left).ConvertAll(static x => x.Rows.Concat(x.Needs.Concat(x.Given).SelectMany(static y => y.Rows)).ToList());
        }
    }
}
