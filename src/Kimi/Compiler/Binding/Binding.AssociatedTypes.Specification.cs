// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Owns a projection's specification (SPEC 8.5.2, 8.6.1, 8.9.2): the one outcome of what Type an associated projection names on its
// receiver, through the builtin routes (a built-in row's binding, BuiltinBinding: the one statement of each row kind's binding), a
// chain scope's conformance path naming the receiver, or the receiver's rows the gate selects in the reading scope's table
// (SelectedBindings; O-639 (e) A4-2). ProjectionReading is a storage walk's reading of
// a projection: the identity judge (ClassForm), then the specification. Reads the associated bindings (ResolveAssociated(path),
// FormedBinding, HeadBinding, AssociatedInPath: Binding.AssociatedTypes) and the conformance tables.
// Binding selection (SPEC 8.2.3 Projections as revised (4), 8.5.1, 8.6.1, 8.9.1, 8.9.2, 8.3.3 Finality, 13.3.3, 22.1; DECISIONS R7-M245,
// R7-M271, R7-M74): SelectedBindings, the per-node gate: the bindings a projection on a constructed member denotes. Readers: the identity
// table's binding grounds (BindingGrounds, each binding a ground of the projection node, and its RS pass, RestingPass), ContractTypeCore's
// Member specification (the first instance) and ProjectionSpecification's route (its rows, SelectedOutcome; O-639 (e) A4-2), each
// through OuterSelection.
// - Responsibility: the rows of one selection by the projection's Contract declaration: a built-in row of the member, a head with no
//   path and no rival (ImplTable.Builtin; its reference at the member, BuiltinReference; its binding, BuiltinBinding), else every path of
//   every identity of the member's Type to that declaration (ConformancesTo: no judgment; O-639 (e) A3), each path's
//   associated identity (AssociatedInPath with the path's own reference, the one pattern test) and binding (ResolveAssociated(path,
//   identity), its Type as formed, FormedBinding), instanced at the member's arguments and the projection's Origin arguments, of every path
//   its head selects (HeadMatch: MatchHead, the head at the member's instance with the reference pair and the own-selection reads, then
//   the head's Semantics and origin conditions) and no other path blocks. A path blocks unless it is excluded at the node (HeadMatch: an
//   inherited path found ineligible (Refuted), 8.9.1's unification of the member with its head in the view's identity, the reference pair
//   included, or a condition refuted), proven to agree with the selected path on the projected associated Type (HeldAgreement, the held
//   agreement state under the reader's hold; across two identities read with their overlap), or resting in an inference's view (Rests).
//   The selected path's own resting is never read: every condition only grows with the view, so a table's rounds reach one least fixed
//   point in any order.
// - Inputs: the selection's record (OwnRead: the member, the projection, the view's table, with its classes and RS, and the asker), the
//   built-in head rows (ImplTable.Builtin, FixedArgument, BuiltinBinding) and the declarations as published.
// - Outputs: one row per selected path (SelectedBinding), in declaration order, appended to bindingScratch (the caller takes the count
//   before the call and removes its range after reading it): its binding and instance where it passes the gate (equal instances of two
//   paths are two rows; each reader keeps a repeated instance once), else why its binding has no Type; the record's Candidates (a
//   built-in row or a path of the projection's Contract declaration: W5's static gate, for the route, O-639 (e) A4-2); its Pending while
//   a binding, its instance or an agreement read is incomplete or held, or an inherited
//   rival's eligibility unpublished, and Rests when the projection itself rests (a selected binding held pending, or U-SPEC (4) (b)); its
//   Limited: a head's Open verdict resting on an own-selection read past PremiseClosureLimit, the caller's limit fact; its Error, the
//   record the caller's judgment over the unresolved projection rests on (SPEC 8.3.3 Limits, 8.8.2, 23.1.2: a selection that a failed or
//   limited input decides rests on that input's record; O-639 (e) A4-2, DECISIONS R7-M275), the first of: the record of a head's
//   failed input an Open verdict rests on (HeadMatch: its premise error's clause, HeadError, or its Language-failed eligibility's
//   failed path, FailedPath), the rest of an own-selection read an Open head's walk made (WalkRest), the
//   record a blocking rival's published agreement rests on (Blocked: its LimitUse); the own-selection reads the call made, which
//   OuterSelection removes (ForgetReads) and a read's recursion copies.
// - Invariants: a function of the declarations and the view; a path is selected only when its head selects it (an inherited one unless
//   its eligibility is Refuted or Error, HeadMatch), and a built-in row only when its head does (MatchHead: the member, its reference); an
//   inherited rival is excluded once Refuted (A1e) and agrees as any pair (HeldAgreement); the rivals are every candidate path, of any
//   identity. Each (projection, member) is read once per read in progress (its frame), and a
//   record answers only in that frame; MatchHead's walk and Rests read only the records of their path's own head's pass (Walk); a rival
//   path's or a nested gate's same-frame record reaches them as a walk copy, so they read the same records whichever reads were reused
//   and whichever paths came first.
// - Prohibitions: no judgment (ProveConformance, ProveConstraint, RequestCapability, SameConformanceType,
//   NormalizeProof*, IsGenericInteger) but the held agreement's (HeldAgreement) and an inherited path's eligibility (HeadMatch:
//   VerifyConformance: its eligibility entry's state or Unknown until the pass's inferred bindings are stored, then its verification
//   outside an open evidence and Unknown inside one; O-639 (e) A1e, A4-2; read for exclusion and a failed input only, never as a
//   selection premise, A4-2), no class form, no collision
//   verdict, no mode parameter, no second copy of the pattern test, no read of the selected path's own resting, no read inside the walk:
//   the own-selection reads precede it (Unification calls back into nothing).
// Head scopes (SPEC 8.2.3 Projections as revised (4), 8.9.2 (14b); O-639 (e) A1a, DECISIONS R7-M272): HeadScope, the head premises of a
// scope chain (a path's conditions and the Type's Constraints: identity and Semantics atoms, and connectives over identity atoms) in a
// parentless view owned by the Type's declaration, kept on the chain's start (BindingScope.Head; every library path's filled by the library
// pass, CompleteHeads, so no reading compilation writes a frozen path's); JointHeadScope, a pair's two heads
// and, where two references meet, their collision substitution, kept on the pair's left path, with the joint head scope's Types (its
// connectives' atoms' Types and, once its heads may meet, both paths' bindings: SeedBindings) seeded in its tables
// (ConstraintEnvironment.HeadTypes). No judgment
// enters a head: a Contract, capability or Callable atom is no head premise, and no derived supply is read. Reader: ContractAgreement's
// AssociatedTypesAgree. TypeHeadScope (O-639 (e) A1b; DECISIONS R7-M272): the head scope of a Type's Constraints read by the relation of
// two of its bound references through a scope of its own per pair (BindingScope.TypeHeads), its Types the pair's two references;
// Reader: ContractAgreement's ReferencesRelate. HeadScope(path, key) (O-639 (e) AD; DECISIONS R7-M272): a path's head read by the
// inference of one binding through a scope of its own per key (BoundConformancePath.KeyHeads); Reader: AssociatedInference's evidence
// (RunHead, InferredEvidence, SameEvidence).
public sealed partial class Binding
{
    // SelectedBindings appends its rows at the list's end; its caller takes the count before the call and removes that range after reading it,
    // so a nested call (through ResolveAssociated, or BindingGrounds' Add) leaves the list as it found it.
    private readonly List<SelectedBinding> bindingScratch = new();

    // Rests' walks (O-639 (e) A1c), one per nesting depth (a gate's Rests runs inside another's own-selection read, ReadProjections): the
    // classes a walk read and the head parameters it bound. Capacity kept.
    private readonly List<(HashSet<int> Seen, Dictionary<BoundType, BoundType> Bound)> restWalks = new();

    // The open gate calls' scratch (O-639 (e) A2), each call its own range at the lists' ends; capacity kept:
    // - pathReads: each path's head match and resting from the first loop, read by the second loop and Blocked (no walk per rival); removed by
    //   the gate before it returns.
    // - headTerms: one path's head terms at the member's instance (MatchHead's), read by Rests; removed by the first loop per path.
    // - projectionReads: the own-selection reads (ReadProjections), one OwnRead per read in the order the reads start, a reused answer's and
    //   a walk copy's included; the open call's reads start at gateReads, and each path's walk reads those its own head's pass made (Walk ==
    //   walkReads, set by MatchHead). A gate call's reads outlive it: OuterSelection removes them (ForgetReads). The reads in progress are
    //   the Parent chain from readFrame: the frame, the re-entry guard and the limit's uses (Uses).
    // - readInstances: the reads' instances, each read's range.
    // - selectionPaths: each call's candidate paths (O-639 (e) A3), every identity's paths by declaration, its own range read by its two
    //   loops and Blocked; removed by the gate before it returns, so a nested call leaves the list as it found it.
    private readonly List<(HeadMatchKind Kind, bool Rests)> pathReads = new();

    private readonly List<BoundConformancePath> selectionPaths = new();

    private readonly List<BoundType> headTerms = new();

    private readonly List<OwnRead> projectionReads = new();

    private readonly List<BoundType> readInstances = new();

    private int restWalkDepth;

    private int gateReads = int.MaxValue;

    // The open walk: projectionReads' count when MatchHead began this head's reads, the Walk of every record its pass makes. The walk
    // (Unification's collisionReads) and Rests (ReadRests) read only those, so a path's verdict never reads a rival path's reads.
    private int walkReads = int.MaxValue;

    private int readFrame = -1; // the read in progress (its entry), -1 for none

    private int readCuts; // the skips so far (re-entered or past the limit): a fresh read's Cut is a change across its gate

    // TypeHeadScope's scan steps so far (TypeHeadWork).
    private long typeHeadScans;

    // The own-selection reads of this compilation that called a gate (a reuse or a walk copy is none): read by TypeDagScalingTest's two rows
    // and RP8.
    internal int OwnSelectionReads { get; private set; }

    // The most own-selection reads (counted as OwnSelectionReads) and records (projectionReads' entries) one gate call outside any read
    // made (OuterSelection): read by TypeDagScalingTest's per-gate-call row.
    internal (int Reads, int Entries) OwnSelectionPeak { get; private set; }

    // The gate calls outside any read (OuterSelection's) in this compilation: read by TypeDagScalingTest's Doubling row.
    internal int GateCalls { get; private set; }

    // Whether `fact` is an identity atom or a connective (and, or, not) over identity atoms only: HeadPremise's third arm and the operands
    // ContractAgreement's HeadReading reads.
    private static bool IdentityConnective(BoundConstraint fact)
        => fact.Kind == ConstraintKind.TypeIdentity ||
            (fact.Kind is ConstraintKind.And or ConstraintKind.Or or ConstraintKind.Not && IdentityConnective(fact.Left!) && (fact.Right is null || IdentityConnective(fact.Right)));

    // The Types of a connective head premise's identity atoms (IdentityConnective's operands; HeadPremise keeps no other Or or Not in a
    // head), Types of the joint head scope (JointHeadScope).
    private static void AddAtomTypes(ConstraintEnvironment environment, BoundConstraint fact)
    {
        if (fact.Kind == ConstraintKind.TypeIdentity)
        {
            environment.AddHeadType(fact.Subject!);
            environment.AddHeadType(fact.RequiredType!);
            return;
        }

        AddAtomTypes(environment, fact.Left!);
        if (fact.Right is { } right)
        {
            AddAtomTypes(environment, right);
        }
    }

    // SPEC 8.3.3 Limits, 8.8.2 (Error): a head's answer rests on `fact` (its Limited bit: own-selection reads past the limit; its Error bit:
    // the head's premise error) only where the head's final answer is Open, the one answer a projection left unread can still change; an
    // Excluded or matched answer needs no limited analysis, and an Excluded one no premise. Read on a head's final answer: the gate's
    // first loop (HeadMatch's) and a builtin row's arm (MatchHead's).
    private static bool OpenOn(HeadMatchKind kind, HeadMatchKind fact) => (kind & (HeadMatchKind.Matched | HeadMatchKind.Excluded | fact)) == fact;

    // SPEC 8.6.1 (DECISIONS BU-50): what a projection names before its subject substitutes it, asked in the owner declaration's scope, one
    // outcome for every subject. Finality is independence of scope: a Type found there is the answer, since the declaration's premises are
    // each instance's obligations (a builtin arithmetic output or a fixed array's iterator Type, complete, no Subject; else the subject's
    // conformance binding, ResolveAssociated, an inherited conformance's under the base clause's arguments, in the subject declaration's
    // terms with the associated Type's Origin parameters bound to the projection's arguments, for the caller to instantiate under the
    // Subject: as a view, ContractTypeCore, or as a kept part, CompleteProjections); no Type is pending while the pass's evidence is
    // incomplete, the projection has an abstract part (a use scope may carry a premise the declaration's lacks: `T is PrimitiveInteger`
    // for `T.(Addable<T>).Output`), or its subject or Contract reference names an input, an Origin included (NamesInputs; SPEC 6.1.4: the
    // input is assumed in the definition and the projection is selected once its substitution closes it), or it is an open atom
    // (IsOpenAtom; SPEC 10.8: a slot still unbound in a call is no mismatch), else none, final, whatever the reason: the projection
    // names no Type, and the records are the declarations' and the use's (SPEC 23.1.2). No subject-kind test decides pending or none.
    // W5 (ContractSolver's Completion): Complete only where no route applies (each route's static gate, no chain path naming the
    // receiver, no registered conformance for it) or the selection that names the Type is final (SelectedOutcome), else Provisional.
    private ProjectionOutcome ProjectionSpecification(BoundType projection, BindingScope scope, QuerySite site)
    {
        if (this.BuiltinProjection(projection, scope, site, out var completion) is { } builtin)
        {
            return new(builtin, null, false, null, default, completion);
        }

        var resolved = this.ResolveAssociated(projection, scope, site);
        completion = Meet(completion, resolved.Completion);
        if (resolved.Type is not { } binding)
        {
            // Not yet inferred: an image formed over it holds for its call only (unkeyedReads; design R3.1.4, CC-50 N1).
            this.unkeyedReads += resolved.Pending ? 1 : 0;

            // A projection is itself abstract, and one naming an input (an Origin included) waits for its substitution (SPEC 6.1.4), as an open
            // atom waits for its call's (Binding.OpenSlots).
            var subject = projection.Components[0];
            var qualifier = projection.Components.Count == 2 ? projection.Components[1] : null;
            return resolved with { Pending = resolved.Pending || IsOpenAtom(projection) || subject.HasAbstractPart || qualifier is { HasAbstractPart: true } || this.NamesInputs(subject) || this.NamesInputs(qualifier), Completion = completion };
        }

        return resolved with { Type = this.SubstituteStoredOrigins(binding, projection.Symbol!.Declaration, (BoundOrigin[])projection.OriginArguments) };
    }

    // SPEC 13.3.3, 22.1: the binding that the built-in row of the projection's Contract reference gives it (BuiltinConformance, BuiltinBinding):
    // a numeric Type's or `Wrapping<T>`'s Output, a fixed array's IteratorType and Element; null for any other projection. An abstract `T`'s Output is its
    // PrimitiveInteger premise's supplied Constraint (SPEC 8.7.4), no row. This runs on every associated-projection normalization, so the
    // row is read first. W5 (ContractSolver's Completion): Complete at that static gate, Provisional past it (the reference's argument is
    // judged; a witness is read and substituted, or not read yet).
    private BoundType? BuiltinProjection(BoundType projection, BindingScope scope, QuerySite site, out Completion completion)
    {
        completion = Completion.Complete;
        var self = projection.Components[0];
        if (projection.Symbol is not { Scope.Owner: { } owner } associated || HirTables.Symbol(owner) is not { } contract ||
            ImplTable.Builtin(self, contract).Kind == ImplTable.BuiltinKind.None)
        {
            return null;
        }

        completion = Completion.Provisional;
        var reference = projection.Components is [_, var written] ? this.BoundContractReference(written) : contract;
        var row = this.BuiltinConformance(self, reference, scope, site, out var named);
        return named == ConstraintProof.Proven ? this.BuiltinBinding(row, self, associated, projection.OriginArguments, out _) : null;
    }

    // SPEC 13.3.3, 22.1 (DECISIONS R7-M74): the binding a built-in row gives `associated` at `self`, the one statement of each row kind's
    // binding and the one test of an associated Type's name: an arithmetic row's (Target or Entailed) Output is Self; a Library row's Element
    // is its argument (a fixed array's `E`, SPEC 4.7.1) and its IteratorType its witness's result (WitnessResult, `pending` where the
    // witness is not read yet); none otherwise. Read by ProjectionSpecification's
    // builtin route (BuiltinProjection) and SelectedBindings' builtin row.
    private BoundType? BuiltinBinding(in ImplTable.BuiltinRow row, BoundType self, BindingSymbol associated, IReadOnlyList<BoundOrigin> origins, out bool pending)
    {
        pending = false;
        if (row.Kind is ImplTable.BuiltinKind.Target or ImplTable.BuiltinKind.Entailed && KimiLibraryCatalog.IsArithmeticContract(row.Contract))
        {
            return self;
        }

        return row.Kind != ImplTable.BuiltinKind.Library ? null : associated.Name switch
        {
            "Element" => row.Group.TypeArgument,
            "IteratorType" => this.WitnessResult(row.Group, associated, self, origins, out pending),
            _ => null,
        };
    }

    // SPEC 13.3.3, 22.1 (DECISIONS R7-M74 as amended by O-639 (e) A3): a built-in row's Contract reference at `self`, its head's reference:
    // the declaration with the argument the row fixes (ImplTable.FixedArgument; LibraryReference's interned `C<Self>`), else `contract`'s
    // own reference. Read by SelectedBindings' builtin row, which matches it with the projection's reference in the view's classes.
    private BoundType BuiltinReference(in ImplTable.BuiltinRow row, BoundType self, BindingSymbol contract)
        => ImplTable.FixedArgument(row.Contract, self) is { } argument ? this.LibraryReference(row.Contract, argument).Type! : contract.Type!;

    // A projection a storage walk meets at a by-value position, read in the walking node's scope (SPEC 6.2, 8.2.3, 8.6.1; DECISIONS
    // R7-M233): the one identity judge first, so a projection the scope identifies with another Type by a premise is that Type
    // (ClassForm; R7-C3, F's C2 ruling 304), a Type with no Subject; else its specification (ProjectionSpecification). One outcome, which
    // each walk reads by its own contract: the inline walk, a formation fact, reads the Type.
    private ProjectionOutcome ProjectionReading(BoundType projection, BindingScope scope, QuerySite site)
        => this.ClassForm(projection, scope, out var completion) is { Kind: not BoundTypeKind.AssociatedProjection } identified
            ? new(identified, null, false, null, default, completion)
            : this.ProjectionSpecification(projection, scope, site);

    // Binding selection (the file's header): the gate, answering into the selection's record (OwnRead: its member, projection, table and asker
    // in; Rests, Pending, Limited, Error and Candidates out). `read.Classes`: the view's table (BindingGrounds' own, in its rounds; ContractTypeCore's, the one
    // MemberOf read; the route's, ClassesOf in the reading scope), so exclusion always reads the view's identity. Pending: a fact read is not final (a binding or an agreement held or unpublished; a
    // refused instance): the caller's table is Provisional (W7). Rests: the projection itself rests (RS's base, a selected binding held pending in
    // this view, and U-SPEC (4) (b): a path rests and each path not excluded rests), read by the table's RS pass (TestRests) and by Rests
    // (ReadRests). Limited: a head's Open verdict rests on an own-selection read past PremiseClosureLimit (OpenOn), the caller's limit fact.
    // Error: the record the caller's judgment over the unresolved projection rests on (rule W; R7-M275), the first of an Open head's
    // failed input's record (OpenOn; HeadMatch's rest), else its walk's nested rest (WalkRest), and a blocking rival's (Blocked).
    // Candidates: the member has a built-in row or a path of the
    // projection's Contract declaration (W5's static gate, for the route, O-639 (e) A4-2). The rows are appended to bindingScratch. The
    // own-selection reads the call made outlive it: OuterSelection removes them, and a read's recursion copies them (ReadProjections).
    // The candidates (O-639 (e) A3): a built-in row of the member (ImplTable.Builtin; disjoint from the declared conformances by its keying
    // invariant, so it has no rival), else every path of every identity of the member's Type to the projection's Contract declaration
    // (ConformancesTo: no judgment), in selectionPaths' range [first, end); pathReads[kinds + i] is paths[i]'s.
    private OwnRead SelectedBindings(in OwnRead read)
    {
        var member = read.Member;
        var projection = read.Projection;
        var associated = projection.Symbol!;
        var contract = HirTables.Symbol(associated.Scope.Owner)!;
        var (pending, limited, restingPaths, open) = (false, false, 0, 0);
        var outer = (this.gateReads, this.walkReads);
        if (ImplTable.Builtin(member, contract) is { Kind: not ImplTable.BuiltinKind.None } row)
        {
            // A head row: its head is the member with its reference (BuiltinReference) and no head scope, matched by the one head test in
            // this gate's own reads (gateReads, so its records carry this gate's walk); its binding needs no proof of the
            // reference's argument (Wrapping<T>'s T is its formation, SPEC 3.1.1). `pending`: a witness header with no Type yet (W7).
            if (this.BuiltinBinding(row, member, associated, projection.OriginArguments, out pending) is not { } bound)
            {
                return read with { Pending = pending, Candidates = true };
            }

            var terms = this.headTerms.Count;
            this.gateReads = this.projectionReads.Count;
            var kind = this.MatchHead(member, null, this.BuiltinReference(row, member, contract), in read, ref pending);
            var rest = OpenOn(kind, HeadMatchKind.Open) ? this.WalkRest() : null;
            this.headTerms.RemoveRange(terms, this.headTerms.Count - terms);
            (this.gateReads, this.walkReads) = outer;
            if ((kind & HeadMatchKind.Matched) != 0)
            {
                this.bindingScratch.Add(new(null, default, bound, bound));
            }

            return read with { Pending = pending, Limited = OpenOn(kind, HeadMatchKind.Limited), Error = rest, Candidates = true };
        }

        if (member.Symbol is null)
        {
            return read;
        }

        var paths = this.selectionPaths;
        var first = paths.Count;
        foreach (var identity in new ConformancesTo(this, member, contract.Declaration))
        {
            paths.AddRange(this.impls.PathsOf(identity)); // every candidate's paths are rivals
        }

        var end = paths.Count;
        var kinds = this.pathReads.Count - first;
        Koto? error = null;
        var (applying, rivals) = ((BoundConformance?)null, false);
        this.gateReads = this.projectionReads.Count; // this call's reads; they outlive it (OuterSelection removes them: ForgetReads)
        for (var i = first; i < end; i++)
        {
            var terms = this.headTerms.Count;
            var kind = this.HeadMatch(paths[i], in read, ref pending, out var failed); // every view: the Matched bits
            var resting = this.Rests(paths[i], member, terms, read.Classes); // MatchHead's terms; outside a request nothing rests; read on an excluded path too
            this.headTerms.RemoveRange(terms, this.headTerms.Count - terms);
            this.pathReads.Add((kind, resting));
            limited |= OpenOn(kind, HeadMatchKind.Limited);
            error ??= OpenOn(kind, HeadMatchKind.Error) ? failed : OpenOn(kind, HeadMatchKind.Open) ? this.WalkRest() : null;
            restingPaths += resting ? 1 : 0;
            open += (kind & HeadMatchKind.Excluded) != 0 || resting ? 0 : 1;
            if ((kind & HeadMatchKind.Excluded) == 0)
            {
                rivals |= applying is not null && !ReferenceEquals(applying, paths[i].Identity);
                applying = paths[i].Identity;
            }
        }

        (this.gateReads, this.walkReads) = outer; // each path's MatchHead set its own walk
        var rests = restingPaths > 0 && open == 0;
        for (var i = first; i < end; i++)
        {
            var path = paths[i];
            if ((this.pathReads[kinds + i].Kind & (rivals ? HeadMatchKind.Selected : HeadMatchKind.Matched)) == 0)
            {
                continue; // not selected (its head does not match the node, or by what it leaves alone while another conformance may apply: Left)
            }

            BoundRequirement selected = new(associated, path.Contract); // `associated`'s own Contract is the path's (ConformancesTo)
            var formed = this.FormedBinding(path, selected); // the binding as formed (FormedBinding; R7-M271)
            var answer = default(ProjectionOutcome);
            if (formed is null || !this.HasImage(path, selected))
            {
                answer = this.ResolveAssociated(path, selected); // the binding's state for this reader: pending, held, failed
                formed = answer.Type is null ? null : formed;
            }

            var instance = formed is not null ? this.StoredType(this.SubstituteStoredOrigins(formed, associated.Declaration, (BoundOrigin[])projection.OriginArguments), member) : null;
            if (instance is null)
            {
                pending |= formed is not null || answer.Type is not null || answer.Pending; // a refused instance is pending, as ContractTypeCore's route
                rests |= answer.Pending && this.InferenceRequestOpen; // RS's base: a value held pending in this view (8.5.5)
                this.bindingScratch.Add(new(path, selected, null, null) { Failed = answer.Failed, Undecided = answer.Undecided }); // why it has no Type
                continue;
            }

            if (!this.Blocked(first, end, i, selected, ref pending, ref error))
            {
                this.bindingScratch.Add(new(path, selected, formed, instance)); // one row per selected path: equal instances are two rows
            }
        }

        this.pathReads.RemoveRange(kinds + first, end - first);
        paths.RemoveRange(first, end - first);
        return read with { Rests = rests, Pending = pending, Limited = limited, Error = error, Candidates = end > first };
    }

    // Whether the requirement's evidence in progress reads a Type for the binding, one that has a Type as formed, whatever it holds pending: a
    // written binding's is its first candidate's form, an inferred one's the join of its sources' (InferredEvidence), and a source gives one
    // where it stands at the value itself. False: only the image tells (each source gives the value below a written part of another shape, a
    // held clause's grouping, an inherited path's sources). The selection asks this alone, since it reads no part of the image: formed there,
    // the images of a chain of values would enter one another, as deep as the program is long (IMPL A.4).
    private bool HasImage(BoundConformancePath path, BoundRequirement identity)
    {
        if (this.FormationRead)
        {
            return true;
        }

        if (path.InheritedFrom is not null || this.AssociatedBindingOf(path.RootPath, identity) is not { } binding)
        {
            return false;
        }

        foreach (var source in binding.EvidenceSources)
        {
            if (this.GivesType(source))
            {
                return true;
            }
        }

        return binding.Candidates.Count != 0;
    }

    // Whether this source gives a Type at the value: ReadHoles over the source as written, since what InferredEvidence reads is the formed
    // image. Its pairs are its own: the head that follows them is the source's.
    private bool GivesType(in AssociatedEvidence source)
    {
        var reader = new WrittenReader(this);
        var pairs = this.evidencePairs.Begin(this.storageVersion);
        try
        {
            return this.ReadHoles(ref reader, source.Path, source.Identity, source.Required, source.Written, pairs);
        }
        finally
        {
            this.evidencePairs.End(pairs);
        }
    }

    // An own selection outside any read (O-639 (e) A2): BindingGrounds' and TestRests' gate for their node (asker n), and ContractTypeCore's Member
    // arm and ProjectionSpecification's route (asker -1, a closed table's readers; the route since A4-2). Its record is a read's (OwnRead), made in the current frame and never added: no read is in progress
    // for it, so no frame, reuse or walk sees it. The gate answers into it; the own-selection reads the call left are removed here (ForgetReads),
    // and its instances stay in bindingScratch for the caller, who takes the count before the call and removes that range after reading it.
    private OwnRead OuterSelection(BoundType member, BoundType projection, IdentityClasses classes, int asker)
    {
        this.GateCalls++;
        var (reads, mark, fresh) = (this.projectionReads.Count, this.readInstances.Count, this.OwnSelectionReads);
        var selection = this.SelectedBindings(new OwnRead(this.readFrame, this.walkReads, classes, asker, projection, member, mark, mark, -1, Rests: false, Pending: false, Cut: false, Limited: false, Error: null));
        var peak = this.OwnSelectionPeak;
        this.OwnSelectionPeak = (Math.Max(peak.Reads, this.OwnSelectionReads - fresh), Math.Max(peak.Entries, this.projectionReads.Count - reads));
        this.ForgetReads(reads);
        return selection;
    }

    // Whether a candidate path of the gate's range [first, end) of selectionPaths other than its `at` blocks it (SPEC 8.2.3 Projections as
    // revised): not excluded, not resting (the gate's first loop: pathReads' last end - first entries, the range's in order, since a nested
    // gate removes its own before it returns), and not proven to agree on `selected`'s associated Type (HeldAgreement, of one identity's
    // pair or two identities' with their overlap: a held or unpublished agreement blocks and makes the read pending; Unknown, the identity
    // limit or a joint head class cut at the limit, blocks). `rest`: the record a blocking agreement's published answer rests on (its
    // LimitUse; SPEC 8.3.3 Limits, 23.1.2: a selection a limited input decides rests on that input's record; O-639 (e) A4-2, DECISIONS
    // R7-M275), the first one kept. The range's bounds are the gate's own: a nested gate's range lies past `end` while it runs.
    private bool Blocked(int first, int end, int at, BoundRequirement selected, ref bool pending, ref Koto? rest)
    {
        var paths = this.selectionPaths;
        var kinds = this.pathReads.Count - end;
        for (var j = first; j < end; j++)
        {
            if (j == at || (this.pathReads[kinds + j].Kind & HeadMatchKind.Excluded) != 0 || this.pathReads[kinds + j].Rests)
            {
                continue;
            }

            var agreement = this.HeldAgreement(paths[at], paths[j], selected, out var held, out var limitUse);
            pending |= held;
            if (agreement != ConstraintProof.Proven)
            {
                rest ??= limitUse;
                return true;
            }
        }

        return false;
    }

    // A head's nested rest (SPEC 8.3.3 Limits, 23.1.2; O-639 (e) A4-2, DECISIONS R7-M275): the first record of the open walk (its path's
    // head, Walk == walkReads, walk copies included) whose selection rested (its Error), read for a head whose final verdict is Open and
    // that has no premise error of its own (OpenOn), as Limited is: the unresolved head term the verdict depends on rests on it.
    private Koto? WalkRest()
    {
        for (var k = this.walkReads; k < this.projectionReads.Count; k++)
        {
            if (this.projectionReads[k] is { Error: { } rest } read && read.Walk == this.walkReads)
            {
                return rest;
            }
        }

        return null;
    }

    // The first row from `start` of bindingScratch with an Instance, else -1: the first by declaration order (O-639 (e) A1c), read by
    // ContractTypeCore's Member arm, BindingGrounds and ProjectionSpecification's route (SelectedOutcome).
    private int FirstInstanceRow(int start)
    {
        for (var k = start; k < this.bindingScratch.Count; k++)
        {
            if (this.bindingScratch[k].Instance is not null)
            {
                return k;
            }
        }

        return -1;
    }

    // Whether a row from `start` of bindingScratch is Undecided (its path's binding answer is undecided, SelectedBinding.Undecided): the
    // route's outcome with no Type is Undecided (SelectedOutcome).
    private bool UndecidedRow(int start)
    {
        for (var k = start; k < this.bindingScratch.Count; k++)
        {
            if (this.bindingScratch[k].Undecided)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 8.2.3 Projections (revised (4) and (a)), 8.2.3 Conflict and Compared attributes, 8.9.1 steps 2-4 (O-639 (e) A1c, A2; DECISIONS R7-M271): how
    // a head meets the projection on `member`, one walk of 8.9.1's unifier in the view's identity. First the member against the head's conforming Type
    // `headSelf`: the slots of the head scope's Owner (the Type declaration: HeadScope's), own and inherited, are its variables, bound by the member's parts
    // (A1c's binder side); a builtin row's head is the member, with no head scope. Then, in the same substitution, the projection's Contract
    // reference against `headReference` (the head's bound reference at the member's instance; a builtin row's, BuiltinReference), then each identity atom of
    // the head scope's facts. Excluded: no unifier. Selected: an exact unifier (Unification's collisionExact), a pair of head terms that the view
    // proves one Type (IdentityClasses.Same: its Origins and lengths agree by a premise, or a Function Type's quantified Origins by position)
    // counted as exact (8.2.3: the references match in this identity; DECISIONS R7-M659). A top class matches every term,
    // so both bits are set. Left: in place of Selected where the references match but for an Origin of a body, whose agreement is not proven (IdentityClasses.Same,
    // `leaves`). It selects only where every path not Excluded, a resting one too, is of its conformance (SelectedBindings' `rivals`): the proof of `member is C<..>`,
    // which each reader of the projection owes, then goes by that conformance and asks the same agreement, there or with the region's value. Where another
    // conformance may prove it, nothing asks, and the order of two declarations would choose. Open: none of these bits. Selected and Excluded each only grow with
    // the view, and so does what Left selects, since the paths that may apply only grow fewer. Limited: an own-selection read of a head term
    // was past PremiseClosureLimit, a qualifier of the answer that is read with it (OpenOn). Error: the head's failed input (HeadMatch's: its
    // premise error or its Language-failed eligibility's failed path; 8.8.2, 8.3.2: never Selected, and not Excluded by it), read with the
    // answer as Limited is (OpenOn). No judgment: Contract, capability and Callable atoms are the projection's obligations (8.5.2).
    [Flags]
    private enum HeadMatchKind : byte
    {
        Open = 0,
        Selected = 1,
        Excluded = 2,
        Limited = 4,
        Error = 8,
        Left = 16,
        Matched = Selected | Left,
    }

    // MatchHead (the enum's comment):
    // - `read`: the gate's record (its member, projection, table and asker).
    // - The reference and the atoms are read at the member's instance (StoredType), Types of the view that name no head parameter, appended
    //   to headTerms in pairs (the projection's reference and `headReference`, then each atom's sides); the caller reads them (Rests) and
    //   removes them.
    // - A projection of no class among them is read as the class of its instances (ReadProjections, before the walk; the walk's records are
    //   Unification's collisionReads, set for this walk alone).
    // - A refused instance (a null `headReference`, or an atom side) adds no equation: Selected needs every term, so the answer is Open or
    //   Excluded, and `pending`.
    // - Limited: a read was past PremiseClosureLimit; the reader of the final answer counts it for a final Open only (OpenOn).
    private HeadMatchKind MatchHead(BoundType headSelf, BindingScope? head, BoundType? headReference, in OwnRead read, ref bool pending)
    {
        var member = read.Member;
        var projection = read.Projection;
        var first = this.headTerms.Count;
        var (readLimited, left) = (false, false);
        var formed = headReference is not null || projection.Components.Count != 2;
        this.walkReads = this.projectionReads.Count; // this head's walk: read by the walk below and the caller's Rests; the gate restores it
        if (projection.Components.Count == 2 && headReference is not null)
        {
            this.headTerms.Add(projection.Components[1]);
            this.headTerms.Add(headReference);
        }

        if (head?.Constraints is { } atoms)
        {
            foreach (var fact in atoms.DirectFacts)
            {
                if (fact is { Kind: ConstraintKind.TypeIdentity, Subject: { } subject, RequiredType: { } required })
                {
                    formed &= this.HeadAtomTerms(subject, required, member); // every atom's terms, also past a refused one
                }
            }
        }

        for (var i = first; i < this.headTerms.Count; i++)
        {
            this.ReadProjections(this.headTerms[i], read.Classes, read.Asker, ref pending, ref readLimited);
        }

        this.collisionReads = this.walkReads; // the walk's second identity input, for this walk alone
        var unifies = this.MayUnify(member, headSelf, rightBinder: head?.Owner, identity: read.Classes);
        for (var i = first; unifies && i < this.headTerms.Count; i += 2)
        {
            var (asked, stated, exact) = (this.ReadParts(this.headTerms[i]), this.ReadParts(this.headTerms[i + 1]), this.collisionExact);
            unifies = this.UnifyTypes(new(asked, CollisionSide.None), new(stated, CollisionSide.None));
            if (exact && unifies && !this.collisionExact)
            {
                (asked, stated) = (this.ReadPartForm(asked) ?? asked, this.ReadPartForm(stated) ?? stated);
                this.collisionExact = read.Classes.Same(asked, stated);
                if (!this.collisionExact)
                {
                    this.collisionExact = left = read.Classes.Same(asked, stated, leaves: true, out var provisional, out _);
                    pending |= provisional; // The relation's declaration is not complete: the reader's table is Provisional (W7).
                }
            }
        }

        this.collisionReads = int.MaxValue;
        this.collisionIdentity = null; // the walk's end (Unification's collisionIdentity)
        pending |= !formed; // a refused instance (StoredType's frame): as a refused binding's (SelectedBindings)
        return (this.collisionTop ? HeadMatchKind.Selected : !unifies || !formed || !this.collisionExact ? 0 : left ? HeadMatchKind.Left : HeadMatchKind.Selected) | (!unifies ? HeadMatchKind.Excluded : 0) |
            (readLimited ? HeadMatchKind.Limited : 0);
    }

    // SPEC 8.2.3 Projections (revised (4): "an unresolved projection included, taking part as one variable that every Type identical
    // with it shares"), 8.2.3 grounds (O-639 (e) A4-2 (b)): a head term as MatchHead's walk unifies it, its parts in their read forms
    // (ReadForm), the Type rebuilt (interned) only where one changed, so two terms identical in the view are one Type. The partition with
    // MeetRead (Unification), which meets a projection the walk read as the class of its instances: a nested part read with one distinct
    // instance is that instance before the walk; a top-level projection read with an instance, and a part read with several, stay for
    // MeetRead (its occurs check, 8.2.3 Cycles, and its several instances). A Type with no abstract part, or of the view's classes, is
    // itself, as ReadProjections leaves it, so the walk is bounded by ReadProjections'; an instance is never walked into.
    private BoundType ReadParts(BoundType type)
    {
        if (type.Components.Count == 0 || !type.HasAbstractPart || this.collisionIdentity!.ClassOf(type) >= 0 ||
            (type.Kind == BoundTypeKind.AssociatedProjection && this.ReadPartForm(type) is not null))
        {
            return type;
        }

        var components = this.RentTypes(type.Components.Count);
        try
        {
            var changed = false;
            for (var i = 0; i < type.Components.Count; i++)
            {
                components[i] = this.ReadForm(type.Components[i]);
                changed |= !ReferenceEquals(components[i], type.Components[i]);
            }

            return changed ? this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), type.Origin, (BoundOrigin[])type.OriginArguments) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // A nested part's read form (ReadParts): a projection the walk read with an instance as ReadPartForm gives it (its one instance, or
    // itself where it has several), else the part with its own parts read.
    private BoundType ReadForm(BoundType part) => part.Kind == BoundTypeKind.AssociatedProjection && this.ReadPartForm(part) is { } read ? read : this.ReadParts(part);

    // A head identity atom's two sides at the member's instance (StoredType), appended to headTerms; false where the substitution refuses
    // either (that atom adds no equation).
    private bool HeadAtomTerms(BoundType subject, BoundType required, BoundType member)
    {
        if (this.StoredType(subject, member) is not { } x || this.StoredType(required, member) is not { } y)
        {
            return false;
        }

        this.headTerms.Add(x);
        this.headTerms.Add(y);
        return true;
    }

    // The path's head (SPEC 8.2.3 Projections revised (4), 8.6.2, 8.8.2): MatchHead with the path's conforming Type (the Type declaration's
    // Origin parameters under the member's Origins, OccurrenceOrigins: the path's parameters the member binds), its bound reference at the
    // member's instance (ConformanceInstance) and its head scope (HeadScope(path.Scope): its Owner, the Type declaration, is the binder;
    // its facts), then the head's own conditions (HeadConditions), then its failed input (SPEC 8.8.2, 8.3.2, 23.1.2; O-639 (e) A4-2,
    // DECISIONS R7-M275: a selection that a failed input decides rests on that input's record): the head is never Selected over it, nor
    // Excluded by it (Error, read as Limited is, OpenOn), and `rest` is that input's record, the first of its premise error's clause
    // (HeadError) and its Error eligibility's failed path (FailedPath: its record at its use; a Language record, since a limited
    // eligibility is undecided, below). An inherited path's scope holds its declared path's conditions at its declared Self. First (O-639
    // (e) A1e, A2, A4-2) an inherited path's eligibility, read once per (node, path):
    // - Proven or Unknown leaves the head's verdict (U-SPEC (4): an inherited path is excluded once found ineligible). Refuted
    //   excludes. Error counts and never selects: an Invalid path is never evidence that a conformance does not apply (8.3.2).
    // - A limited one (LimitedEligibility: its verdict is its own inference limit) is undecided, Unknown: a resource failure is never
    //   "found ineligible" (8.3.3 Limits), so the path counts and its head selects it, and its binding is read as published.
    // - Unpublished (EligibilityUnpublished) sets `pending`, the reader's table Provisional (W7).
    // - A verification that re-enters the reading table's build reads it as answering nothing (Unknown).
    // - The head scope is filled before the walk, because MayUnify's substitution is shared scratch.
    private HeadMatchKind HeadMatch(BoundConformancePath path, in OwnRead read, ref bool pending, out Koto? rest)
    {
        var eligibility = ConstraintProof.Proven; // a declared path's: its head alone
        if (path.InheritedFrom is not null)
        {
            pending |= this.EligibilityUnpublished(path);
            eligibility = this.VerifyConformance(path);
            eligibility = eligibility == ConstraintProof.Error && this.LimitedEligibility(path) ? ConstraintProof.Unknown : eligibility; // undecided, never found ineligible
        }

        var head = this.HeadScope(path.Scope); // filled before the walk: MayUnify's substitution is shared scratch
        var member = read.Member;
        Span<BoundOrigin> single = [BoundOrigin.Static];
        var self = this.SubstituteStoredOrigins(this.SelfType(path.Type), member.Symbol!.Declaration, OccurrenceOrigins(member, single));
        var kind = this.MatchHead(self, head, this.ConformanceInstance(path.Contract.Type!, member), in read, ref pending);
        kind = this.HeadConditions(head, member, read.Classes, kind, ref pending);
        kind = eligibility is ConstraintProof.Proven or ConstraintProof.Unknown ? kind : kind & ~HeadMatchKind.Matched; // Refuted (found ineligible, 8.6.2) and Error (a failed input, 8.3.2) never select; an undecided eligibility selects by its head ((4))
        rest = head.Constraints!.HeadError ?? (eligibility == ConstraintProof.Error ? FailedPath(path)?.Use : null); // the head's failed input's record
        kind = rest is null ? kind : (kind & ~HeadMatchKind.Matched) | HeadMatchKind.Error;
        return eligibility == ConstraintProof.Refuted ? kind | HeadMatchKind.Excluded : kind;
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.3.3 Limits (O-639 (e) A4-2, DECISIONS R7-M275): whether an inherited path's verdict rests
    // only on a reached limit's record, the route's one reading of a limited eligibility: its own inference limit (HoldsInferenceLimit: the
    // published fields its verification reads at every exit), a limit its use rests on, directly or through rests (RestsOnLimit), or,
    // where neither it, its identity, its declaring Type's context nor its declared path failed on its own (a declared path's failure
    // counts only where it rests on a limit), an inherited source whose eligibility is so limited, with no source failed otherwise (a
    // Language failure of a sibling source still decides). For selection it is undecided (HeadMatch reads Unknown) and no failed input
    // of the path's binding (SelectedOutcome's row test), so the route publishes the binding as it stands (an identity obtained before
    // the limit, 8.3.3 Limits). Two contracts on one path: a judgment of the conformance itself (PathEvidence) still reads the path as
    // failed and rests on its record (ProofRestsOnLimit). A declared path's verdict at its limit stays a failed input: no eligibility is
    // read for it.
    private bool LimitedEligibility(BoundConformancePath path)
    {
        if (path.InheritedFrom is null)
        {
            return false;
        }

        if (this.HoldsInferenceLimit(path, out _) || this.RestsOnLimit(path.Use))
        {
            return true;
        }

        if (path.Invalid || path.Identity.Invalid || this.InvalidDeclarationContext(path.Type.Declaration) || (path.DeclaredPath is { Invalid: true } declared && !this.RestsOnLimit(declared.Use)))
        {
            return false;
        }

        var limited = false;
        for (var s = 0; s < path.InheritedSourceCount; s++)
        {
            var source = path.InheritedSource(s);
            if (this.LimitedEligibility(source))
            {
                limited = true;
            }
            else if (FailedPath(source) is not null)
            {
                return false;
            }
        }

        return limited;
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.3.4, 15.6.5 (O-639 (e) A2): a head's own conditions applied to its match `kind`, each in the
    // view's scope (the table's, IdentityClasses.Scope) and at the member's instance; a match needs every condition, and each only clears
    // it or sets Excluded, so the Limited bit reaches OpenOn:
    // - each Semantics atom: kept where the view admits only Semantics within the atom's set (AdmittedSemantics, fixed per scope, 8.3.4;
    //   a closed subject admits its own Semantics alone, as ProveProposition's closed arm reads it), Excluded where they share none, else
    //   Open, a view that admits none included (the Error of who asks it, 8.3.4).
    // An Origin clause of the member's declaration is none of them: every path of the Type shares it, and it is the member's own formation, which
    // the place that writes the member owes (StateDomains, AddTypeClauseObligations; SPEC 15.6.1).
    private HeadMatchKind HeadConditions(BindingScope head, BoundType member, IdentityClasses classes, HeadMatchKind kind, ref bool pending)
    {
        var view = classes.Scope!;
        foreach (var fact in head.Constraints!.DirectFacts)
        {
            if (fact is not { Kind: ConstraintKind.Semantics, Subject: not null })
            {
                continue;
            }

            if (this.StoredType(fact.Subject, member) is not { } whole)
            {
                pending = true; // a refused instance (StoredType's frame), as a refused head term's (MatchHead)
                kind &= ~HeadMatchKind.Matched;
                continue;
            }

            var admitted = whole.IsAbstract ? this.AdmittedSemantics(whole, view) : whole.Semantics.ToMask(); // a closed subject: its own Semantics
            if (admitted == SemanticsMask.None || (admitted & ~fact.Mask) != 0)
            {
                kind &= ~HeadMatchKind.Matched; // an admitted Semantics outside the atom's set, or none at all: not proven
                kind |= admitted != SemanticsMask.None && (admitted & fact.Mask) == 0 ? HeadMatchKind.Excluded : 0; // none inside it: the path does not apply
            }
        }

        return kind;
    }

    // SPEC 8.2.3 Projections (revised (4) (c)): in an inference's view, `path` rests when a Type on either side of the exclusion test (the
    // member against the path's conforming Type, then the projection's reference and the head's bound reference and identity atoms at the
    // member's instance, MatchHead's head terms from `terms`) contains, in the view's identity, a value held pending or a resting projection:
    // a class holding a node in RS (the table's set; RestingClass), or a projection of no class resting by the gate's own-selection read of
    // it (ReadRests). Its own walk, never MayUnify's: it reads every Type on both sides past a mismatch, and each term's class before its
    // constructed members, each once per walk; a member part aligned with a head parameter's first occurrence only binds it. Every read grows
    // with the view, so RS is a least fixed point. Outside a request nothing rests.
    private bool Rests(BoundConformancePath path, BoundType member, int terms, IdentityClasses classes)
    {
        if (!this.InferenceRequestOpen)
        {
            return false;
        }

        if (this.restWalkDepth == this.restWalks.Count)
        {
            this.restWalks.Add((new HashSet<int>(), new Dictionary<BoundType, BoundType>(ReferenceEqualityComparer.Instance)));
        }

        var walk = this.restWalks[this.restWalkDepth++];
        walk.Seen.Clear();
        walk.Bound.Clear();
        try
        {
            var rests = this.RestsAligned(member, this.SelfType(path.Type), classes, walk);
            for (var i = terms; i < this.headTerms.Count; i++)
            {
                rests |= this.RestsAligned(this.headTerms[i], null, classes, walk); // the head's terms at the member's instance, as MatchHead read them
            }

            return rests;
        }
        finally
        {
            this.restWalkDepth--;
        }
    }

    // Rests' walk of the view's term `type` against the aligned head term `head` (null: `type` read alone). A head parameter met first
    // binds the aligned term (neither read there); met again, it reads the term it bound and the aligned term. A view's term is never
    // substituted: inside the path's Type declaration it may spell the head's parameters alike (MatchHead's binder side).
    private bool RestsAligned(BoundType type, BoundType? head, IdentityClasses classes, (HashSet<int> Seen, Dictionary<BoundType, BoundType> Bound) walk)
    {
        if (head is { Kind: BoundTypeKind.Parameter })
        {
            if (walk.Bound.TryAdd(head, type))
            {
                return false;
            }

            return this.RestsAligned(walk.Bound[head], null, classes, walk) | this.RestsAligned(type, null, classes, walk);
        }

        var root = classes.ClassOf(type);
        if (root < 0)
        {
            var rests = type.Kind == BoundTypeKind.AssociatedProjection && this.ReadRests(type);
            return rests | this.RestsParts(type, head, classes, walk);
        }

        if (!walk.Seen.Add(root))
        {
            return head is not null && this.RestsHead(head, classes, walk); // the class read once per walk; the head side still read
        }

        var resting = classes.RestingClass(root);
        var constructed = false;
        for (var m = classes.ConstructedMember(root, -1); m >= 0; m = classes.ConstructedMember(root, m))
        {
            constructed = true;
            resting |= this.RestsParts(classes.TypeOf(m), head, classes, walk);
        }

        return resting | (!constructed && head is not null && this.RestsHead(head, classes, walk));
    }

    // A head term read alone: a head parameter reads the view's term it bound (none before its first occurrence), a term naming one
    // reads its parts so, and a term naming none is a Type of the view.
    private bool RestsHead(BoundType head, IdentityClasses classes, (HashSet<int> Seen, Dictionary<BoundType, BoundType> Bound) walk)
    {
        if (!head.ContainsParameter)
        {
            return this.RestsAligned(head, null, classes, walk);
        }

        if (head.Kind == BoundTypeKind.Parameter)
        {
            return walk.Bound.TryGetValue(head, out var bound) && this.RestsAligned(bound, null, classes, walk);
        }

        var rests = false;
        for (var i = 0; i < head.Components.Count; i++)
        {
            rests |= this.RestsHead(head.Components[i], classes, walk);
        }

        return rests;
    }

    // `type`'s parts against `head`'s, pairwise where both have one constructor, else each side's parts read alone (past the mismatch).
    private bool RestsParts(BoundType type, BoundType? head, IdentityClasses classes, (HashSet<int> Seen, Dictionary<BoundType, BoundType> Bound) walk)
    {
        var rests = false;
        var pairwise = head is not null && head.Kind == type.Kind && ReferenceEquals(head.Symbol, type.Symbol) && head.Components.Count == type.Components.Count;
        for (var i = 0; i < type.Components.Count; i++)
        {
            rests |= this.RestsAligned(type.Components[i], pairwise ? head!.Components[i] : null, classes, walk);
        }

        for (var i = 0; !pairwise && head is not null && i < head.Components.Count; i++)
        {
            rests |= this.RestsHead(head.Components[i], classes, walk);
        }

        return rests;
    }

    // The own-selection read (SPEC 8.2.3 grounds as revised: a projection of no class has the identity its own selection gives; 8.3.3 Recursion and
    // Limits; O-639 (e) A2). Each projection of no class in the view's Type `type` (its parts at any depth, a projection's own parts first, then
    // the instances read) is read once per member it is selected on (ProjectionMember) and per read in progress (its frame): SelectedBindings,
    // its selected instances moved to readInstances and recorded with its Rests, Pending and Limited for MatchHead's walk (Unification's second
    // identity input) and Rests, which read only the records of their walk's own pass (one path's head: Walk, InWalk). Then the instances' own
    // projections are read under this read, so they find the records its nested gate made under it and copy them into this pass (ReadInFrame's
    // walk copies).
    // - Once per frame: a record answers in the frame it was made under (the same table, asker and reads in progress, so the same answer). In
    //   another frame of the same table and asker it answers only when its gate cut nothing and that frame's reads in progress use no pair more
    //   often than its own (NoFurtherUse): then a fresh read there gives the same answer, so it is appended there as a read without a gate
    //   call. A cut-free answer is read once per walk (WalkHolds): where the open walk already holds one that holds here, no entry is made.
    //   No read's answer, and no walk's set of records or its Limit, depends on the order of the head's terms, on which reads were reused or
    //   on the order of the paths; per gate call the reads are linear in a chain and in a crossing head.
    // - The records outlive the nested gate (this recursion copies them into its caller's pass); OuterSelection removes them (ForgetReads).
    // - Skips (re-entered, past PremiseClosureLimit): no call, the projection its variable alone; past the limit sets `limited` (the head's
    //   limit fact; HeadMatch's final kind carries it, OpenOn).
    private void ReadProjections(BoundType type, IdentityClasses classes, int asker, ref bool pending, ref bool limited)
    {
        if (!type.HasAbstractPart || classes.ClassOf(type) >= 0)
        {
            return; // a closed Type, or one of the view's classes (the walk reads its class)
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.ReadProjections(type.Components[i], classes, asker, ref pending, ref limited); // a projection's parts too: Rests reads them (ReadRests)
        }

        if (type.Kind != BoundTypeKind.AssociatedProjection || this.ReadInFrame(type, classes, asker, ref pending, ref limited))
        {
            return; // read once per frame: by this pass, or by a nested gate's or an earlier path's and copied into this one
        }

        for (var at = -1; this.ProjectionMember(type, classes, ref at) is { } member;)
        {
            if (!this.Skips(type, member, classes, asker, ref limited))
            {
                this.ReadMember(type, member, classes, asker, ref pending, ref limited);
            }
        }
    }

    // The member rule's skips (ReadProjections' and a walk copy's, ReadInFrame): whether (`type`, `member`) is not read in the current frame,
    // re-entered (under read in this table; no coinduction, 8.3.3 Recursion) or past PremiseClosureLimit (its uses on the asker's chain,
    // IdentityClasses.ChainUses, plus this table's reads in progress, Uses, counted before the call; `limited` set). A skip of either kind
    // cuts every read in progress (readCuts): their answers may depend on their frames.
    private bool Skips(BoundType type, BoundType member, IdentityClasses classes, int asker, ref bool limited)
    {
        var reentered = false;
        for (var f = this.readFrame; f >= 0 && !reentered; f = this.projectionReads[f].Parent)
        {
            reentered = this.projectionReads[f].Reads(type, classes);
        }

        var uses = classes.ChainUses(asker, member.Symbol!, type.Symbol!) + this.Uses(this.readFrame, classes, member.Symbol!, type.Symbol!);
        var past = !reentered && uses >= PremiseClosureLimit;
        limited |= past;
        this.readCuts += reentered || past ? 1 : 0;
        return reentered || past;
    }

    // One own-selection read of (`type`, `member`) in the current frame (ReadProjections'): a reused answer (ReusableRead) or its gate
    // (SelectedBindings, counted), recorded with its instances, then its instances' own projections read under it.
    private void ReadMember(BoundType type, BoundType member, IdentityClasses classes, int asker, ref bool pending, ref bool limited)
    {
        if (this.WalkHolds(type, member, classes, asker))
        {
            return; // read once per walk
        }

        var entry = this.projectionReads.Count;
        var mark = this.readInstances.Count;
        var reused = this.ReusableRead(type, member, classes, asker);
        this.projectionReads.Add(reused >= 0
            ? this.projectionReads[reused] with { Parent = this.readFrame, Walk = this.walkReads, Mark = mark }
            : new(this.readFrame, this.walkReads, classes, asker, type, member, mark, mark, -1, Rests: false, Pending: false, Cut: false, Limited: false, Error: null));
        this.readFrame = entry;
        if (reused < 0)
        {
            var (start, cuts) = (this.bindingScratch.Count, this.readCuts);
            this.OwnSelectionReads++;
            var read = this.SelectedBindings(this.projectionReads[entry]); // the entry's member, projection, table and asker; its answer
            var first = this.readInstances.Count; // after its gate's own reads' instances
            for (var i = start; i < this.bindingScratch.Count; i++)
            {
                if (this.bindingScratch[i].Instance is { } instance && this.readInstances.IndexOf(instance, first) < 0)
                {
                    this.readInstances.Add(instance); // the gate's selected instances, a repeated one once (interned: one object)
                }
            }

            this.bindingScratch.RemoveRange(start, this.bindingScratch.Count - start);
            this.projectionReads[entry] = read with { Start = first, End = this.readInstances.Count, Cut = this.readCuts != cuts };
        }

        pending |= this.projectionReads[entry].Pending;
        limited |= this.projectionReads[entry].Limited;
        for (var i = this.projectionReads[entry].Start; i < this.projectionReads[entry].End; i++)
        {
            this.ReadProjections(this.readInstances[i], classes, asker, ref pending, ref limited); // under this read: its nested gate's records are copied
        }

        this.readFrame = this.projectionReads[entry].Parent;
    }

    // "Read once": whether `type` has a record in the current frame in the open gate call's range, true at once for one this walk made (Walk ==
    // walkReads). Else the first match is the read that made it, by an earlier path's walk of this gate call or a nested gate's (a walk copy
    // always comes after what it copies), under the same read in progress, so with the answer a read here would give: each member's record of
    // that read gets a walk copy (that answer, now this walk's; O(1): no gate call, no instance copied), with its Pending and Limited, and its
    // instances' projections are read under the found record, so the next level finds the records that read's own recursion made and copies
    // them in turn. Its skips are met again (the same chain), the members past the limit too (Skips), so the copy's limit is a fresh read's.
    private bool ReadInFrame(BoundType type, IdentityClasses classes, int asker, ref bool pending, ref bool limited)
    {
        var (end, found, frame) = (this.projectionReads.Count, -1, this.readFrame);
        for (var k = this.gateReads; k < end; k++)
        {
            if (!this.projectionReads[k].InFrame(frame, type, classes))
            {
                continue;
            }

            if (this.projectionReads[k].Walk == this.walkReads)
            {
                return true; // this walk read it in this frame
            }

            found = found < 0 ? k : found;
        }

        if (found < 0)
        {
            return false;
        }

        var walk = this.projectionReads[found].Walk;
        for (var k = found; k < end; k++)
        {
            if (this.projectionReads[k] is var read && read.Walk == walk && read.InFrame(frame, type, classes) && !this.WalkHolds(type, read.Member, classes, read.Asker))
            {
                this.projectionReads.Add(read with { Walk = this.walkReads, Mark = this.readInstances.Count }); // the walk copy
                pending |= read.Pending;
                limited |= read.Limited;
                this.readFrame = k;
                for (var i = read.Start; i < read.End; i++)
                {
                    this.ReadProjections(this.readInstances[i], classes, asker, ref pending, ref limited); // under the found read: its recursion's records are copied
                }

                this.readFrame = frame;
            }
        }

        for (var at = -1; this.ProjectionMember(type, classes, ref at) is { } member;)
        {
            this.Skips(type, member, classes, asker, ref limited); // a member with a record is no skip here either (the same frame)
        }

        return true;
    }

    // The uses of (`owner`'s binding, `associated`) by the reads in progress at `frame` in `classes` (its Parent chain): the limit's count beside
    // IdentityClasses.ChainUses, and NoFurtherUse's.
    private int Uses(int frame, IdentityClasses classes, BindingSymbol owner, BindingSymbol associated)
    {
        var uses = 0;
        for (; frame >= 0; frame = this.projectionReads[frame].Parent)
        {
            var read = this.projectionReads[frame];
            uses += ReferenceEquals(read.Classes, classes) && ReferenceEquals(read.Member.Symbol, owner) && ReferenceEquals(read.Projection.Symbol, associated) ? 1 : 0;
        }

        return uses;
    }

    // An open read of (`type`, `member`) in `classes` for `asker` whose answer holds in the current frame (ReadProjections' second rule): complete,
    // its gate cut nothing, and the reads in progress here use no pair more often than its frame's (NoFurtherUse). Else -1.
    private int ReusableRead(BoundType type, BoundType member, IdentityClasses classes, int asker)
    {
        for (var k = 0; k < this.projectionReads.Count; k++)
        {
            if (this.projectionReads[k] is { End: >= 0, Cut: false } read && read.Asks(type, member, classes, asker) && this.NoFurtherUse(read.Parent, classes))
            {
                return k;
            }
        }

        return -1;
    }

    // "Once per walk" (O-639 (e) A2): whether the open walk (Walk == walkReads) holds a complete, cut-free record of (`type`, `member`) in
    // `classes` for `asker` that holds here (NoFurtherUse). It answers as a fresh read here would, so another adds nothing to the walk's
    // records per projection (MeetRead, ReadRests), its Pending (the walk's, already read) or its Limited (a cut-free read has none):
    // ReadMember makes no entry and ReadInFrame no walk copy, and neither reads its instances again. Cut records stay one per frame.
    private bool WalkHolds(BoundType type, BoundType member, IdentityClasses classes, int asker)
    {
        for (var k = this.walkReads; k < this.projectionReads.Count; k++)
        {
            if (this.projectionReads[k] is { End: >= 0, Cut: false } read && read.Walk == this.walkReads && read.Asks(type, member, classes, asker) && this.NoFurtherUse(read.Parent, classes))
            {
                return true;
            }
        }

        return false;
    }

    // Whether each pair the reads in progress in `classes` use is used no more often by them than by the reads in progress at `frame`.
    private bool NoFurtherUse(int frame, IdentityClasses classes)
    {
        for (var f = this.readFrame; f >= 0; f = this.projectionReads[f].Parent)
        {
            var owner = this.projectionReads[f].Member.Symbol!;
            var associated = this.projectionReads[f].Projection.Symbol!;
            if (ReferenceEquals(this.projectionReads[f].Classes, classes) && this.Uses(this.readFrame, classes, owner, associated) > this.Uses(frame, classes, owner, associated))
            {
                return false;
            }
        }

        return true;
    }

    // OuterSelection removes the own-selection reads its gate call left, from `reads` (projectionReads' count before the call), with their
    // instances: the first read the call started holds readInstances' count at that start (Mark).
    private void ForgetReads(int reads)
    {
        if (reads < this.projectionReads.Count)
        {
            this.readInstances.RemoveRange(this.projectionReads[reads].Mark, this.readInstances.Count - this.projectionReads[reads].Mark);
            this.projectionReads.RemoveRange(reads, this.projectionReads.Count - reads);
        }
    }

    // The members a projection is selected on (the own-selection read's and the RS test's rule): each constructed member of its subject's
    // class, else its subject where that has no class and is constructed. `at`: -1 first, then the previous answer's node (-2 after the subject).
    private BoundType? ProjectionMember(BoundType projection, IdentityClasses classes, ref int at)
    {
        var subject = projection.Components[0];
        if (classes.ClassOf(subject) is var root && root < 0)
        {
            var first = at == -1 && !subject.IsAbstractType;
            at = -2;
            return first ? subject : null;
        }

        at = classes.ConstructedMember(root, at);
        return at >= 0 ? classes.TypeOf(at) : null;
    }

    // Rests' read of a projection of no class: whether the gate's own-selection read of it rests on a member, any record of it that the open
    // walk made (its path's head; InWalk, walk copies included: the same records whichever reads were reused and whichever paths came first).
    // An unread one is not resting: every projection Rests meets in the head's terms has a record of the walk unless it was re-entered or past
    // the limit.
    private bool ReadRests(BoundType projection)
    {
        for (var k = this.walkReads; k < this.projectionReads.Count; k++)
        {
            if (this.projectionReads[k].InWalk(this.walkReads, projection) && this.projectionReads[k].Rests)
            {
                return true;
            }
        }

        return false;
    }

    // Head scopes (the file's header). SPEC 8.2.3 Projections (revised (4): path heads), 8.5.5, 8.9.2 (14b): the head scope of the scope
    // chain from `start`, a view of its own (no parent). `start` is a conformance path's scope (the path's head scope), owned by the Type's
    // declaration, the head's Owner.
    // - Premises: the head premises (HeadPremise) among the direct facts of the chain from `start` to its root: a path's conditions (an
    //   inherited path's substituted conditions on its own scope; a block's on the block scope) and the Type's Constraints with its
    //   enclosing declarations' (D: 8.2.3's nominal row); no other scope of the chain holds a Constraint. Never a derived supply
    //   (DerivedFacts), and never a Contract, capability or Callable atom, which are judgments.
    // - Origin relations: D's Origin clauses are no fact; they reach the head through its Owner, where the classes decide the Origin
    //   attribute (OriginsAgree at the table's Owner).
    // - Its Types are compared by HeadIdentityProven alone; its projection nodes ground through SelectedBindings, each path's bindings as
    //   stored (written).
    // Kept on `start` (Head) and refilled in place at its first read after `start`'s Reset: a warm pass allocates nothing. A library path's
    // scope is never reset after the freeze, so its head is filled by the library pass (CompleteHeads), never by a reading compilation.
    private BindingScope HeadScope(BindingScope start)
    {
        var scope = start.Head ??= new BindingScope(start.Owner, start.Owner); // the limit is the Type's (SPEC 8.3.3)
        if (start.HeadFilled)
        {
            return scope;
        }

        start.HeadFilled = true;
        scope.Reset();
        scope.Parent = null;
        var environment = scope.Constraints ??= new();
        for (var current = start; current is not null; current = current.Parent)
        {
            this.AddHeadPremises(environment, current);
        }

        return scope;
    }

    // The library pass's eager step for heads (KimiLibrary: after Freeze no step writes a frozen object; the eager steps run in the library
    // pass; O-639 (e) A4-2): every path of the pass's modules has its head filled (HeadScope), so a reading compilation's gate, which reads
    // the head of any library path a projection names (HeadMatch), finds it filled; SettleViewSerials, after it, settles each head's view.
    // Every path, not those the library read: the paths a later program reads are not known at the seal. The per-pair heads (TypeHeads,
    // JointHeadScopes, KeyHeads) are refilled at each read and are no kept fact; no reading compilation reads one of a frozen owner.
    private void CompleteHeads()
    {
        for (var p = 0; p < this.impls.InPass.Paths.Count; p++)
        {
            this.HeadScope(this.impls.InPass.Paths[p].Scope);
        }
    }

    // SPEC 8.6.1 (11), 8.9.1 (13) as revised (O-639 (e) A1b; DECISIONS R7-M272): the head scope of `type`'s Constraints alone, read by the
    // relation of two of its bound references `a` and `b` through a scope of its own per pair (BindingScope.TypeHeads on the Type's
    // declaration scope), so another pair of the same Type, which Finality evaluates under a larger hold while this one's table is built (a
    // held qualification or a merge a grounded projection reads), builds its own table (TI keeps one build per scope). Content: the Type
    // head's premises (HeadScope of the declaration scope: no condition, no Contract atom) and the pair's two references as its Types
    // (AddHeadType), never another reference of the Type (an unrelated projection never cuts the pair's table). Refilled in place at each
    // read, kept across passes (warm 0 B). Reader: ContractAgreement's ReferencesRelate. Found by a scan of the Type's heads (TypeHeadWork
    // counts its steps).
    private BindingScope TypeHeadScope(BindingSymbol type, BoundType a, BoundType b)
    {
        var start = this.scopes[type.Declaration];
        var heads = start.TypeHeads ??= new();
        BindingScope? scope = null;
        for (var i = 0; i < heads.Count && scope is null; i++)
        {
            this.typeHeadScans++;
            scope = ReferenceEquals(heads[i].A, a) && ReferenceEquals(heads[i].B, b) ? heads[i].Scope : null;
        }

        if (scope is null)
        {
            heads.Add((a, b, scope = new BindingScope(start.Owner, start.Owner))); // the limit is the Type's (SPEC 8.3.3)
        }

        scope.Reset();
        scope.Parent = null;
        var environment = scope.Constraints ??= new();
        foreach (var fact in this.HeadScope(start).Constraints!.DirectFacts)
        {
            this.AddConstraintFact(environment, fact);
        }

        environment.AddHeadType(a);
        environment.AddHeadType(b);
        return scope;
    }

    // SPEC 8.2.3 (4), 8.5.5 (10b, 10c) (O-639 (e) AD; DECISIONS R7-M272; OE-122 C4): the path's head read by the runs of `key`'s binding
    // (CollectRun's images, InferredEvidence, SameEvidence) through a scope of its own per key (BoundConformancePath.KeyHeads), so another
    // binding's run, which a ground of this table's build evaluates nested (R7-M105: under P + {v} the definition's other values are not
    // held), builds its own table (TI keeps one build per scope). Content: the path head's premises (HeadScope(path.Scope)), copied; no
    // Types (a per-path head has none). Refilled in place at its first read in a pass (ResetPass resets the path head with the Stamp),
    // kept across passes (warm 0 B).
    private BindingScope HeadScope(BoundConformancePath path, BoundRequirement key)
    {
        var heads = path.KeyHeads ??= new();
        var at = 0;
        while (at < heads.Count && heads[at].Key != key)
        {
            at++;
        }

        if (at < heads.Count && heads[at].Pass == path.Stamp)
        {
            return heads[at].Scope;
        }

        var scope = at < heads.Count ? heads[at].Scope : new BindingScope(path.Scope.Owner, path.Scope.Owner); // the limit is the Type's (SPEC 8.3.3)
        if (at == heads.Count)
        {
            heads.Add(default);
        }

        heads[at] = (key, scope, path.Stamp);
        scope.Reset();
        scope.Parent = null;
        var environment = scope.Constraints ??= new();
        foreach (var fact in this.HeadScope(path.Scope).Constraints!.DirectFacts)
        {
            this.AddConstraintFact(environment, fact);
        }

        return scope;
    }

    // The head premises among `scope`'s direct facts, added to `environment` (HeadScope's chain, JointHeadScope's overlap); a premise whose
    // binding failed (an Error fact) is no atom but the head's premise error (FailHead, its clause: SPEC 8.8.2 "their premise errors are
    // errors of the conformance all the same"; O-639 (e) A2, DECISIONS R7-M271).
    private void AddHeadPremises(ConstraintEnvironment environment, BindingScope? scope)
    {
        if (scope?.Constraints is not { } facts)
        {
            return;
        }

        foreach (var fact in facts.DirectFacts)
        {
            if (this.HeadPremise(fact) is { } premise)
            {
                this.AddConstraintFact(environment, premise);
            }
            else if (fact.Kind == ConstraintKind.Error && facts.ClauseOf(fact) is { } clause)
            {
                environment.FailHead(clause);
            }
        }
    }

    // A head premise (SPEC 8.2.3 revised (4), 8.3.4, 8.9.1 step 1 and 8.9.2 (14b) as revised): an identity or Semantics atom as written;
    // a Semantics premise written with and, or or not over one subject as the one Semantics atom of its admitted set (SemanticsPremise,
    // SemanticsSet, as ProveProposition reads it), so DisjointConformanceFacts, which compares Semantics atoms by mask, reads it; a
    // connective all of whose atoms are identity atoms (IdentityConnective: `A is i32 or u8`, `A is not i32`) as written: no ground
    // (8.2.3: atoms under or or not are none; IdentityClasses.SeedTypes stops at an identity atom, so no table changes), read only by the
    // joint head scope's contradiction test (ContractAgreement's HeadsNeverMeet), whose atoms' Types the joint head names itself
    // (AddAtomTypes); anything else is none (a connective with a Contract, capability or Callable atom: a judgment).
    private BoundConstraint? HeadPremise(BoundConstraint fact)
        => fact.Kind is ConstraintKind.TypeIdentity or ConstraintKind.Semantics ? fact :
            fact.Kind is ConstraintKind.And or ConstraintKind.Or or ConstraintKind.Not && ClauseSubject(fact) is { } whole && SemanticsPremise(fact, whole)
                ? this.InternConstraint(new(ConstraintKind.Semantics, whole, mask: SemanticsSet(fact))) : IdentityConnective(fact) ? fact : null;

    // SPEC 8.9.2 (14b): a pair's joint head scope, no parent: both paths' head premises and, where two references meet, the overlap's
    // head premises (its collision substitution and the references' identity as written: WrittenOverlap, the agreement entries' and the
    // verdict's one overlap, O-639 (e) A3). Kept with the pair's left path (JointHeadScopes)
    // and refilled in place at each read. The pair's joint head, read by the agreement on `key` through a scope of its
    // own (O-639 (e) A1c; batch-align §3), so a sibling key's agreement, which Finality evaluates under a larger hold while this one's table
    // is built, builds its own table (TI keeps one build per scope).
    private BindingScope JointHeadScope(BoundConformancePath a, BoundConformancePath b, BoundRequirement key, BindingScope? overlap)
    {
        var scopes = a.JointHeadScopes ??= new();
        BindingScope? scope = null;
        for (var i = 0; i < scopes.Count && scope is null; i++)
        {
            scope = ReferenceEquals(scopes[i].Right, b) && scopes[i].Key == key ? scopes[i].Scope : null;
        }

        if (scope is null)
        {
            scopes.Add((b, key, scope = new BindingScope(a.Type.Declaration, a.Type.Declaration)));
        }

        scope.Reset();
        scope.Parent = null;
        var environment = scope.Constraints ??= new();
        foreach (var start in (ReadOnlySpan<BindingScope>)[a.Scope, b.Scope])
        {
            foreach (var fact in this.HeadScope(start).Constraints!.DirectFacts)
            {
                this.AddConstraintFact(environment, fact);
            }
        }

        this.AddHeadPremises(environment, overlap);

        // The Types of its connective premises' identity atoms, which its readings compare (HeadIdentityReading), seeded as nodes of its
        // tables, never premises.
        foreach (var fact in environment.DirectFacts)
        {
            if (fact.Kind is ConstraintKind.Or or ConstraintKind.Not)
            {
                AddAtomTypes(environment, fact);
            }
        }

        return scope;
    }

    // The joint head scope's Types (r1.5): both paths' bindings as the head holds them (HeadBinding: stored, or read now inside the pass's
    // requests; a held one skipped), which its comparisons read (HeadIdentityProven), seeded as nodes of its tables, never premises, and
    // only after the heads' own question (HeadsNeverMeet), which reads the paths' premises alone: a sibling key's limit hides no certain
    // difference (lim-two). Its one caller is AssociatedTypeAgrees.
    private void SeedBindings(BindingScope joint, BoundConformancePath a, BoundConformancePath b)
    {
        foreach (var path in (ReadOnlySpan<BoundConformancePath>)[a, b])
        {
            foreach (var associated in path.Contract.Contract!.AssociatedStorage)
            {
                if (this.HeadBinding(path, associated) is { } type)
                {
                    joint.Constraints!.AddHeadType(type);
                }
            }
        }
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.6.1, 8.8.2, 8.3.2, 8.3.3 Limits, 23.1.2 (O-639 (e) A4-2; DECISIONS BU-50, R7-M233, R7-M245
    // as amended by A4-2): the route of `projection`: a chain scope's own path naming the receiver first (8.8.2, with the projection's
    // declaring Contract reference), else the receiver's rows, the gate's (SelectedBindings through OuterSelection, asker -1) in the
    // reading scope's own table (ClassesOf: with an identity premise the table MemberOf reads; with none the view's base table, asked with
    // no Type, so no closure is read). A re-entered build answers none, Pending and Provisional (ClassesOf's contract). A read past the
    // premise-closure limit in that table refuses through the scope's one limit refusal (RefuseProof, as ContractTypeCore's Member arm;
    // the owner's O-652 (a)). A selection that rested (the gate's Error, else that refusal's record) is Failed resting on that record
    // (SelectedOutcome). SelectedOutcome reads the rows. No proof selects: the head selects the rows, and a written projection's
    // formation is proven where written.
    private ProjectionOutcome ResolveAssociated(BoundType projection, BindingScope scope, QuerySite site)
    {
        var (receiver, associated) = (projection.Components[0], projection.Symbol!);
        var qualifier = projection.Components.Count == 2 ? projection.Components[1] : null;
        var named = false;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.ConformancePath is { } path && ReferenceEquals(path.Type, receiver.Symbol))
            {
                named = true;
                if (this.AssociatedInPath(path, receiver, associated, qualifier, scope, site) is { } selected)
                {
                    var found = this.ResolveAssociated(path, selected);
                    return found.Type is { } type ? new(type, receiver, false, path, selected, Completion.Provisional)
                        : found.Failed ? found with { Path = path, Identity = selected, Rest = this.RejectedRest(path, selected) } : found;
                }
            }
        }

        if (this.ClassesOf(scope, out _) is not { } classes)
        {
            return new(null, null, true, null, default, Completion.Provisional); // a re-entered build answers nothing (ClassesOf's contract)
        }

        var start = this.bindingScratch.Count;
        var selection = this.OuterSelection(receiver, projection, classes, -1);
        var refused = selection.Limited ? this.RefuseProof(scope, BindingRequirement.AnalysisLimit) : null; // a read past the limit (SPEC 8.3.3 Limits)
        var outcome = this.SelectedOutcome(start, receiver, selection with { Error = selection.Error ?? refused }, named);
        this.bindingScratch.RemoveRange(start, this.bindingScratch.Count - start);
        return outcome;
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.3.2, 8.9.1, 23.1.2 (O-639 (e) A4-2; DECISIONS R7-M233, R7-C3 C3-1b): the route's outcome
    // from the gate's rows from `start` of bindingScratch and its record `selection`. The evidence of a path never decides which Type its
    // binding names (SPEC 8.5.2), so a row whose path is a failed input (FailedPath; not a limited eligibility, LimitedEligibility) joins Error
    // resting on it and keeps its instance; the first row that has no instance for good, its binding rejected (Failed) or its path a failed
    // input, makes the outcome Failed with that row's path and identity, resting on the binding's record place (RejectedRest); else the
    // first row with an instance (FirstInstanceRow) names the Type: its binding, the receiver its Subject, its path and identity (a built-in
    // row's complete Type, no Subject); else, where the selection rested (its Error: SPEC 8.3.3 Limits, 23.1.2; O-639 (e) A4-2, DECISIONS
    // R7-M275), Failed resting on that record, joined as a failed input is; else no Type. An outcome with no Type is Undecided when the
    // projection rests or a row is Undecided, and Pending when a read is not final. W5: Complete only where no chain path names the
    // receiver (`named`) and either a row names the Type, no read of the selection is pending, limited or failed, the table that it read is
    // final (W7) and no inference request is open (its answers are its hold's), or the member has no candidate (Candidates), else Provisional.
    // What can still move such an answer in its publication: a selected path fails, a record of its own that refuses the program (ContractSolver's
    // Inputs outside the key, (i)). A head selects or excludes more as the view grows, never less, and two selected paths agree.
    private ProjectionOutcome SelectedOutcome(int start, BoundType receiver, in OwnRead selection, bool named)
    {
        var (pending, undecided) = (this.AssociatedEvidencePending || selection.Pending, selection.Rests || this.UndecidedRow(start));
        var final = !named && !pending && !undecided && !selection.Limited && selection.Error is null && selection.Classes.Final && !this.InferenceRequestOpen;
        for (var k = start; k < this.bindingScratch.Count; k++)
        {
            var row = this.bindingScratch[k];
            var failed = row.Path is { } path ? FailedPath(path) : null;
            var invalid = failed is not null && !this.LimitedEligibility(failed) ? failed : null;
            final &= failed is null;
            if (invalid is not null)
            {
                _ = this.JoinOrSettle(ConstraintProof.Error, invalid, null); // the failed input the outcome rests on (PathEvidence's join)
            }

            if (row.Instance is null && (invalid is not null || row.Failed))
            {
                return new(null, null, pending, row.Path, row.Identity, Completion.Provisional) { Failed = true, Rest = this.RejectedRest(row.Path!, row.Identity), Undecided = undecided };
            }
        }

        if (this.FirstInstanceRow(start) is var first && first >= 0)
        {
            var row = this.bindingScratch[first];
            return new(row.Binding, row.Path is null ? null : receiver, false, row.Path, row.Identity, final ? Completion.Complete : Completion.Provisional);
        }

        if (selection.Error is { } rest)
        {
            this.ErrorFrom(rest); // the record the selection rests on, as a failed input's join
            return new(null, null, pending, null, default, Completion.Provisional) { Failed = true, Rest = rest, Undecided = undecided };
        }

        return new(null, null, pending, null, default, named || selection.Candidates ? Completion.Provisional : Completion.Complete) { Undecided = undecided };
    }

    // SPEC 8.3.3 Finality, 8.6.3, 8.3.1 (R7-C2e2 e2-5b, design R3.1; DECISIONS R7-M47): a comparison's side `type` as the requirement's
    // evidence in progress reads it, the one answer the relations' projection arms ask: a projection whose specification names a Type, as
    // its image in the comparison's scope (ContractType, the evidence query's entry), which the relation reads in its place. The kind
    // test's rule: an image that is itself a projection gives no image, so the relation reads the written side. It is also the relation
    // walk's termination guarantee: an image read in the side's place that were a projection would ask this answer again on the same
    // kind, without end on cyclic bindings. Else none, which keeps the side's verdict (Refuted where a relation reads it): a projection
    // that fails on its own or a Language record, has no conformance or is not yet inferred, any other Type (a rested projection
    // included), and every side in a formation read (the bracket is ConditionalConformances' BeginEvidence and EndEvidence, read through
    // FormationRead). `undecided`: the specification's own Undecided fact, read from the same outcome (HeldSide's first half).
    private BoundType? EvidenceProjection(BoundType type, BindingScope scope, QuerySite site, out bool undecided)
    {
        undecided = false;
        if (this.FormationRead || type.Kind != BoundTypeKind.AssociatedProjection)
        {
            return null;
        }

        var outcome = this.ProjectionSpecification(type, scope, site);
        undecided = outcome.Undecided;
        return outcome.Type is not null && this.ContractType(type, scope) is { Kind: not (BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection) } formed ? formed : null;
    }

    // SPEC 8.6.3 (R7-C2e2 e2-5b, design R3.3.4 (H), CC-57 item 5): the images of a comparison's pair of the implementation's `actual` and
    // the requirement's `expected`, the one answer the judge's and CollectOriginInference's projection arms read: each side's image
    // (EvidenceProjection; null: none), read in its place. A pair that is one Type under the comparison's binders (SignatureEquals, its
    // Origins excluded) has none: its reader relates it structurally, Origins included. Outside a comparison's scope no side has an image.
    // `held` (SPEC 8.2.3 Refuted, 8.3.2, 8.3.3 Limits and Finality, 23.1.2; O-639 (e) A4-2, DECISIONS R7-M275): a side
    // with no image that no evidence decides (HeldSide, which counts it in the held sink) holds the pair: its reader holds it and binds
    // nothing (rule W's failed part), never Refuted for looking different. Per pair: another pair of the comparison that
    // fails on its own keeps its record (23.1.2). Every relation walk's pair, a comparison's or not (OE-414): outside a comparison's scope
    // no evidence is in progress, so only a rested side holds (its walk's root reads the count, RelationWalk.Held).
    private void HeldPair(BoundType actual, BoundType expected, in CallableInstance comparison, QuerySite site, out BoundType? actualImage, out BoundType? expectedImage, out bool held)
    {
        (actualImage, expectedImage, held) = (null, null, false);
        if (comparison.Scope is not { } scope)
        {
            held = this.HeldSide(actual, false, null) || this.HeldSide(expected, false, null);
            return;
        }

        if (this.SignatureEquals(actual, expected, null!, comparison.ExpectedBinder!))
        {
            return; // A comparison without binders compares slots by identity (SameSlot).
        }

        (actualImage, expectedImage) = (this.EvidenceProjection(actual, scope, site, out var actualUndecided), this.EvidenceProjection(expected, scope, site, out var expectedUndecided));
        held = (actualImage is null && this.HeldSide(actual, actualUndecided, scope)) || (expectedImage is null && this.HeldSide(expected, expectedUndecided, scope));
    }

    // SPEC 8.2.3 Refuted, 8.3.2, 8.3.3 Limits and Finality, 23.1.2 (O-639 (e) A4-2; the owner's O-690 (a); DECISIONS R7-M275):
    // R9, the one reading of a comparison side no evidence decides, read by the relation walk and the Origin inference
    // (HeldPair) and identification (SignatureRelation): a side is held, Unknown and binding nothing, never Refuted, where it is a
    // projection whose specification is Undecided (`undecided`: an evidence image still forming, or a value held pending in the run) or
    // is a projection that has no Type for good: a rested one (its record a reached limit's) or, in a comparison's scope, one whose rest is a
    // Language record (ContractRestRead). That record joins the open proof's limit, so an answer the valid facts leave open rests on it
    // (8.3.2: an independent Refuted or Error still decides). Read per part: a side holding a rested
    // projection below its root is related part by part. The held sink's writer (heldPairs), with UnreadLoan for a layer: a side with such a record is counted, so a
    // comparison that read one is Unknown, never Proven (RestsOnHeld), and settles on the joined record; an Undecided side is counted
    // inside an inference request alone, whose evidence would otherwise determine the value it waits for (8.5.5 Completion; PLAN G3554):
    // outside one the run that decides it (8.3.3 Finality) reads the comparison again.
    // Only a projection whose path was selected has such a record: the other dependents of a failed input are PLAN G1913's.
    private bool HeldSide(BoundType type, bool undecided, BindingScope? scope)
    {
        if (type.Kind is not (BoundTypeKind.RestedProjection or BoundTypeKind.AssociatedProjection) || this.ContractRestRead(scope, type, null) is not { } rest)
        {
            this.heldPairs += undecided && this.InferenceRequestOpen ? 1 : 0;
            return undecided;
        }

        this.ScopeReads.Limit ??= rest;
        this.heldPairs++;
        return true;
    }

    // SPEC 8.6.3, 8.3.3 Limits, 15.6.1: whether a layer that states no Origin where the other side states one is unread, as in a contract
    // comparison's scope: a header completes its Origins with its Types (BindType), so one that waits for a value, or holds one that failed,
    // has formed none. The layer is counted in the held sink as a held side is, and its parts are related on, so one that fails on its own
    // still refutes.
    private bool UnreadLoan(in CallableInstance comparison)
    {
        this.heldPairs += comparison.Scope is null ? 0 : 1;
        return comparison.Scope is not null;
    }

    // SPEC 8.5.5, 8.6.3 (R7-C2e2 e2-5b, design R3.3.5, CC-57 item 3; O-639 (e) A4-2): whether `type` is a projection whose binding depends
    // on a missing associated Type of the current definition or rests on a value held pending in the run (ProjectionOutcome.Undecided: a
    // selected path's own undecided binding, or the projection's resting, U-SPEC (4) (b)), HeldSide's first half where no comparison has
    // read the outcome already (identification, SignatureRelation; an input's record selection, InferRequestBindings). No pass-wide flag
    // decides it.
    private bool UndecidedProjection(BoundType type, BindingScope scope, QuerySite site)
        => type.Kind == BoundTypeKind.AssociatedProjection && this.ProjectionSpecification(type, scope, site).Undecided;

    // ProjectionSpecification's one outcome (DECISIONS BU-50): the Type, with the Subject it is instantiated under (none for a builtin's
    // complete Type), the conformance path it comes from (its Scope the binding's conformance scope) and the path's identity it binds (a
    // binding's node, DECISIONS BU-65); else Pending (nothing decides it yet) or none; with its Completion (W5). A path's binding answer
    // (ResolveAssociated(path)) is one too: its Type, Pending and Undecided, the route naming the Subject, Path and Identity.
    private readonly record struct ProjectionOutcome(BoundType? Type, BoundType? Subject, bool Pending, BoundConformancePath? Path, BoundRequirement Identity, Completion Completion)
    {
        // R7-C2e2 e2-5b (design R3.3.5, CC-57 item 3, CC-63; O-639 (e) A4-2): no Type because a selected path has a binding nothing
        // decides yet (a missing associated Type of the current definition, SPEC 8.5.5), published by ResolveAssociated(path) from its own
        // arm and carried by its row, or because the projection rests (U-SPEC (4) (b): a value held pending in the run; the gate's Rests);
        // never from the pass-wide flag (UndecidedProjection reads it). Pending's contract (the pass's evidence in progress) is another:
        // neither implies the other.
        internal bool Undecided { get; init; }

        // R7-C6 c (SPEC 8.3.2, 8.3.3 Limits, 8.6.3, 23.1.2; DECISIONS R7-M233 as amended by O-639 (e) A4-2, R7-M275): no Type because a
        // selected path's binding is rejected (its conformance refused, RefusedConformance, or its specification failed, BU-50's state 3,
        // an inline cycle), the path is a failed input (FailedPath, R7-C3 C3-1b: it or its conformance Invalid, or its declared path
        // Invalid), or the selection rested on a record (the gate's Error, the route's refusal). ResolveAssociated(path) publishes the
        // first, the route's rows carry it, and the route reads the second and the third: an Error resting on Rest, whatever its cause.
        internal bool Failed { get; init; }

        // The record a route's Failed outcome rests on: a row's binding's record place (RejectedRest), else the selection's rest. Read as
        // the outcome's Error: a component summary's node fails on it, ContractTypeCore forms its unresolved image as the rested
        // projection on it where it is a reached limit's record, else keeps it in its column (O-690 (a), O-691 (a)), a stored Field's
        // completion keeps the projection on a reached limit's record (CompletedProjection), and a selection's rest also joined the
        // proof channel where the route answered (SelectedOutcome),
        // so a judgment over the projection (a relation's HeldSide, a proposition's judgment through its limit, ProveProposition) reads
        // Error resting on it where the valid facts leave it open. The inline walk stores nothing at a Failed projection.
        internal Koto? Rest { get; init; }
    }

    // The record place a rejected binding's Failed outcome rests on (DECISIONS R7-M233): the place of its limit's record where its value is
    // at the limit (AtLimit), else its record place (BindingSite) where that failed, else its path's use.
    private Koto RejectedRest(BoundConformancePath path, BoundRequirement identity)
        => path.InheritedFrom is null && this.AssociatedBindingOf(path.RootPath, identity) is { AtLimit: true, ProblemDetail: { } limit } ? limit
            : this.BindingSite(path, identity) is { } site && HirTables.State(site) == BindingState.Invalid ? site : path.Use;

    // An own-selection read (ReadProjections): the read it was made under (Parent, its frame; -1 none); the walk whose own pass made it (Walk,
    // that walk's walkReads: one MatchHead's head terms and their recursion); the table, asker, projection and member it reads; readInstances'
    // count at its start (Mark, for ForgetReads); its instances' range (End -1 while in progress); its gate's Rests and Pending; Cut, whether a
    // read was skipped under its gate, so its answer may depend on its frame (else it is reused in any frame of the same table and asker whose
    // reads in progress use no pair more often, NoFurtherUse). It is also the record of a selection outside any read (OuterSelection), made in
    // the current frame and never added. Limited: a head's Open verdict rests on an own-selection read past PremiseClosureLimit (OpenOn),
    // the reader's limit fact. Error: the record the selection rests on (SelectedBindings' Error), the reader's record to rest on.
    private readonly record struct OwnRead(int Parent, int Walk, IdentityClasses Classes, int Asker, BoundType Projection, BoundType Member, int Mark, int Start, int End, bool Rests, bool Pending, bool Cut, bool Limited, Koto? Error)
    {
        // The member has a candidate: a built-in row or a path of the projection's Contract declaration (W5's static gate, for
        // ProjectionSpecification's route, O-639 (e) A4-2).
        internal bool Candidates { get; init; }

        // Whether this is a record of `projection` that the pass of the walk starting at `walk` made (walk copies included): the one test of
        // what that walk (Unification's MeetRead, ReadInstance) and its path's Rests (ReadRests) read, so they read the same records whichever
        // reads were reused and whichever paths came first.
        public bool InWalk(int walk, BoundType projection) => this.Walk == walk && ReferenceEquals(this.Projection, projection);

        // Whether this reads `projection` in `classes` (the re-entry guard's test).
        public bool Reads(BoundType projection, IdentityClasses classes) => ReferenceEquals(this.Classes, classes) && ReferenceEquals(this.Projection, projection);

        // Whether this reads `projection` in `classes` under the read in progress `frame` ("read once").
        public bool InFrame(int frame, BoundType projection, IdentityClasses classes) => this.Parent == frame && this.Reads(projection, classes);

        // Whether this asks the question (`projection`, `member`, `classes`, `asker`) (ReusableRead's and WalkHolds' candidate).
        public bool Asks(BoundType projection, BoundType member, IdentityClasses classes, int asker)
            => this.Asker == asker && ReferenceEquals(this.Member, member) && this.Reads(projection, classes);
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.6.1, 13.3.3 (O-639 (e) A4; DECISIONS R7-M245 as amended by A4): one row of SelectedBindings,
    // a path the projection's head selects on the member (MatchHead Selected, AssociatedInPath naming its identity), or a built-in head row
    // (Path null: its binding complete, no Subject). Binding: the path's binding as formed (FormedBinding), in its declaration's terms,
    // before the projection's Origin arguments; Instance: that binding instanced at the member (SubstituteStoredOrigins, then StoredType:
    // interned), the Type the grounds and ContractTypeCore's Member arm read. Both are present exactly when the path passed the gate; a row
    // without them is a selected path whose binding answer has no Type (ResolveAssociated(path)), with that answer's Failed (DECISIONS
    // R7-M233) and Undecided (R7-C2e2 e2-5b CC-63). Rows are in declaration order (ConformancesTo's identities as registered, each
    // identity's paths as registered), one per selected path: equal instances of two paths are two rows (each reader reads the first
    // with one; ReadMember and BindingGrounds keep a repeated instance once).
    private readonly record struct SelectedBinding(BoundConformancePath? Path, BoundRequirement Identity, BoundType? Binding, BoundType? Instance)
    {
        // The path's binding answer was rejected (ResolveAssociated(path).Failed, DECISIONS R7-M233).
        internal bool Failed { get; init; }

        // The path's binding answer is undecided (R7-C2e2 e2-5b, CC-63).
        internal bool Undecided { get; init; }
    }

    // GivesType's reader: the source as written, whose first part at a hole answers. A projection in the way is replaced by its binding as
    // formed, one step at a time: each step is the image's own (ContractTypeCore's route, in the same head and evidence), so the image has a
    // part wherever this answers so. One without such a binding is left to the image, and so is every one in an open request, whose states
    // are counted (HeldValue). The steps end: a binding that is its own value stops them, and a longer circle of specifications is refused
    // and gives no Type.
    private readonly struct WrittenReader(Binding binding) : IHoleReader
    {
        public bool Enters(BoundConformancePath path, BoundType required) => required.HasAbstractPart; // A hole is a projection.

        public BoundType? Follow(BoundConformancePath path, BoundRequirement identity, BoundType part)
        {
            while (part.Kind == BoundTypeKind.AssociatedProjection)
            {
                if (binding.InferenceRequestOpen || binding.ProjectionSpecification(part, binding.HeadScope(path, identity), QuerySite.Nested) is not { Type: { } step, Pending: false } outcome ||
                    (outcome.Subject is { } subject ? binding.StoredType(step, subject) : step) is not { } next || ReferenceEquals(next, part))
                {
                    return null;
                }

                part = next;
            }

            return part;
        }

        public bool Take(BoundType part) => true;
    }
}
