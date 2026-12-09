// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns a projection's specification (SPEC 8.5.2, 8.6.1, 8.9.2): the one outcome of what Type an associated projection names on its
// receiver, through the builtin routes (a built-in row's binding, BuiltinBinding: the one statement of each row kind's binding), a
// chain scope's conformance path naming the receiver, or the receiver's conformances registered
// by declaration or selected by a bound reference, whose paths must agree (PathsAgree). ProjectionReading is a storage walk's reading of
// a projection: the identity judge (ClassForm), then the specification. Reads the associated bindings (ResolveAssociated(path),
// FormedBinding, HeadBinding, AssociatedInPath: Binding.AssociatedTypes) and the conformance tables.
// Binding selection (SPEC 8.2.3 Projections as revised (4), 8.5.1, 8.6.1, 8.9.1, 8.9.2, 8.3.3 Finality, 13.3.3, 22.1; DECISIONS R7-M245,
// R7-M271, R7-M74): SelectedBindings, the per-node gate: the bindings a projection on a constructed member denotes; ResolveAssociated's
// by-declaration loop, which also proves path conditions, stays a second selection until O-639 (e) A4-2 makes ProjectionSpecification's
// by-declaration route its reader; until then a binding it chooses inside an inference request is dropped where the gate blocks a rival
// (RivalSelection, Transitional; A4-1m). Readers: the identity table's binding grounds (BindingGrounds, each binding a ground of the
// projection node, and its RS pass, RestingPass), ContractTypeCore's Member specification (the first instance) and, until A4-2,
// RivalSelection's veto (Blocked), each through OuterSelection, which keeps an asker -1 answer for the epoch where every fact it read is
// final, and a later read of the same question reads it there (keptSelections; O-639 (e) A4-2).
// - Responsibility: the rows of one selection by the projection's Contract declaration: a built-in row of the member, a head with no
//   path and no rival (ImplTable.Builtin; its reference at the member, BuiltinReference; its binding, BuiltinBinding), else every path of
//   every identity of the member's Type to that declaration (SelectionMembers by declaration: no judgment; O-639 (e) A3), each path's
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
//   Limited: a head's Open verdict resting on an own-selection read past PremiseClosureLimit, the caller's limit fact; its Error: the
//   clause of a head's premise error an Open verdict rests on (HeadError, SPEC 8.8.2), the record the caller's judgment rests on; its
//   Blocked: a selected path with an instance dropped by a rival, read by RivalSelection only (Transitional, A4-2); the own-selection
//   reads the call made, which OuterSelection removes (ForgetReads) and a read's recursion copies.
// - Invariants: a function of the declarations and the view; a path is selected only when its head selects it (an inherited one unless
//   its eligibility is Refuted or Error, HeadMatch), and a built-in row only when its head does (MatchHead: the member, its reference); an
//   inherited rival is excluded once Refuted (A1e) and agrees as any pair (HeldAgreement); the rivals are every candidate path, of any
//   identity; PathsAgree stays until A4. Each (projection, member) is read once per read in progress (its frame), and a
//   record answers only in that frame; MatchHead's walk and Rests read only the records of their path's own head's pass (Walk); a rival
//   path's or a nested gate's same-frame record reaches them as a walk copy, so they read the same records whichever reads were reused
//   and whichever paths came first.
// - Prohibitions: no judgment (ProveConformance, ProveConstraint, PathConditions, RequestCapability, SameConformanceType,
//   NormalizeProof*, IsGenericInteger) but the held agreement's (HeldAgreement) and an inherited path's eligibility (HeadMatch:
//   VerifyConformance, its held eligibility entry in the open request, else its verification; O-639 (e) A1e), no class form, no collision
//   verdict, no mode parameter, no second copy of the pattern test, no read of the selected path's own resting, no read inside the walk:
//   the own-selection reads precede it (BoundContracts calls back into nothing).
// Head scopes (SPEC 8.2.3 Projections as revised (4), 8.9.2 (14b); O-639 (e) A1a, DECISIONS R7-M272): HeadScope, the head premises of a
// scope chain (a path's conditions and the Type's Constraints: identity and Semantics atoms, and connectives over identity atoms) in a
// parentless view owned by the Type's declaration, kept on the chain's start (BindingScope.Head); JointHeadScope, a pair's two heads
// and, where two references meet, their collision substitution, kept on the pair's left path, with the joint head scope's Types (both
// paths' bindings, its connectives' atoms' Types) seeded in its tables (ConstraintEnvironment.HeadTypes, its one writer). No judgment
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

    // The kept outer selections (O-639 (e) A4-2; TypeDagScalingTest's OwnSelectionReads and GateCalls rows): each answer OuterSelection's
    // gate gave for asker -1 outside an inference request on a Final table, neither Pending, Rests nor Limited and with no Undecided row,
    // whose gate call cut nothing, read every inherited path's eligibility decided or from its entry (callEligibilities: an Unknown one with
    // no entry holds for its call only, EligibilityForCall), raised neither unkeyedReads nor evidenceReads (the stores' rule, as
    // contractParts' base entries and AssociatedBinding.Evidence) and left its table's build and the registration version unchanged;
    // keyed by its question (projection, member, table), the table's build (IdentityClasses.Builds: ReadingOf rebuilds a table object in
    // place) and the registration version (ImplTable.Registrations: a path registered later, such as an heir's inherited one, is a
    // candidate the answer did not read), with its Error, Candidates, Blocked and rows (keptRows' range). Such an answer is a fresh read's
    // in any frame whose reads in progress use no pair of its table (NoFurtherUse from no frame), so OuterSelection and ReadMember read it
    // there instead of calling the gate (KeptKey, KeptSelection, Keep). Ended with the tables (ResetIdentityClasses): no table outlives its
    // epoch. Capacity kept.
    private readonly Dictionary<(BoundType Projection, BoundType Member, IdentityClasses Classes, int Build, int Registrations), (IsKoto? Error, bool Candidates, bool Blocked, int Start, int End)> keptSelections = new();

    private readonly List<SelectedBinding> keptRows = new();

    private int restWalkDepth;

    private int gateReads = int.MaxValue;

    // The open walk: projectionReads' count when MatchHead began this head's reads, the Walk of every record its pass makes. The walk
    // (BoundContracts' collisionReads) and Rests (ReadRests) read only those, so a path's verdict never reads a rival path's reads.
    private int walkReads = int.MaxValue;

    private int readFrame = -1; // the read in progress (its entry), -1 for none

    private int readCuts; // the skips so far (re-entered or past the limit): a fresh read's Cut is a change across its gate

    private int callEligibilities; // the eligibility answers HeadMatch read that hold for their call only (EligibilityForCall), keptSelections' test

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
    // Excluded or Selected answer needs no limited analysis, and an Excluded one no premise. Read on a head's final answer: the gate's
    // first loop (HeadMatch's) and a builtin row's arm (MatchHead's).
    private static bool OpenOn(HeadMatchKind kind, HeadMatchKind fact) => (kind & (HeadMatchKind.Selected | HeadMatchKind.Excluded | fact)) == fact;

    // SPEC 8.6.1 (DECISIONS BU-50): what a projection names before its subject substitutes it, asked in the owner declaration's scope, one
    // outcome for every subject. Finality is independence of scope: a Type found there is the answer, since the declaration's premises are
    // each instance's obligations (a builtin arithmetic output or a fixed array's iterator Type, complete, no Subject; else the subject's
    // conformance binding, ResolveAssociated, an inherited conformance's under the base clause's arguments, in the subject declaration's
    // terms with the associated Type's Origin parameters bound to the projection's arguments, for the caller to instantiate under the
    // Subject: as a view, ContractTypeCore, or as a kept part, CompleteProjections); no Type is pending while the pass's evidence is
    // incomplete, the projection has an abstract part (a use scope may carry a premise the declaration's lacks: `T is PrimitiveInteger`
    // for `T.(Addable<T>).Output`), or its subject or Contract reference names an input, an Origin included (NamesInputs; SPEC 6.1.4: the
    // input is assumed in the definition and the projection is selected once its substitution closes it), else none, final, whatever the
    // reason: the projection names no Type, and the records are the declarations' and the use's (SPEC 23.1.2). No subject-kind test
    // decides pending or none.
    // W5 (ContractSolver's Completion): Complete only where no route applies (each route's static gate, no chain path naming the
    // receiver, no registered conformance for it), Provisional past any gate.
    private ProjectionOutcome ProjectionSpecification(BoundType projection, BindingScope scope, QuerySite site)
    {
        var builtin = this.BuiltinArithmeticOutput(projection, scope, site, out var completion);
        if (builtin is null)
        {
            builtin = this.FixedArrayIteratorType(projection, out var iterator);
            completion = Meet(completion, iterator);
        }

        if (builtin is not null)
        {
            return new(builtin, null, false, null, default, completion);
        }

        var subject = projection.Components[0];
        var qualifier = projection.Components.Count == 2 ? projection.Components[1] : null;
        var resolved = this.ResolveAssociated(projection, scope, site);
        completion = Meet(completion, resolved.Completion);
        if (resolved.Type is not { } binding)
        {
            // Not yet inferred and not held: an image formed over it holds for its call only (unkeyedReads; design R3.1.4, CC-50 N1).
            this.unkeyedReads += resolved.Pending && !resolved.Held ? 1 : 0;

            // A projection is itself abstract, and one naming an input (an Origin included) waits for its substitution (SPEC 6.1.4).
            return resolved with { Pending = resolved.Pending || subject.HasAbstractPart || qualifier is { HasAbstractPart: true } || this.NamesInputs(subject) || this.NamesInputs(qualifier), Completion = completion };
        }

        return resolved with { Type = this.SubstituteStoredOrigins(binding, projection.Symbol!.Declaration, (BoundOrigin[])projection.OriginArguments) };
    }

    // SPEC 13.3.3, 22.1 (DECISIONS R7-M74): the binding a built-in row gives `associated` at `self`, the one statement of each row kind's
    // binding and the one `IteratorType` test: an arithmetic row's (Target or Entailed) Output is Self; a Library row's IteratorType is its
    // witness's result (WitnessResult, `pending` where the witness is not read yet); none otherwise. Read by ProjectionSpecification's
    // builtin routes (BuiltinArithmeticOutput, FixedArrayIteratorType) and SelectedBindings' builtin row.
    private BoundType? BuiltinBinding(in ImplTable.BuiltinRow row, BoundType self, BindingSymbol associated, IReadOnlyList<BoundOrigin> origins, out bool pending)
    {
        pending = false;
        if (row.Kind is ImplTable.BuiltinKind.Target or ImplTable.BuiltinKind.Entailed && KimiLibraryCatalog.IsArithmeticContract(row.Contract))
        {
            return self;
        }

        return row.Kind == ImplTable.BuiltinKind.Library && associated.Name == "IteratorType" ? this.WitnessResult(row.Group, associated, self, origins, out pending) : null;
    }

    // SPEC 13.3.3, 22.1 (DECISIONS R7-M74 as amended by O-639 (e) A3): a built-in row's Contract reference at `self`, its head's reference:
    // the declaration with the argument the row fixes (ImplTable.FixedArgument; ArithmeticReference's interned `C<Self>`), else `contract`'s
    // own reference. Read by SelectedBindings' builtin row, which matches it with the projection's reference in the view's classes.
    private BoundType BuiltinReference(in ImplTable.BuiltinRow row, BoundType self, BindingSymbol contract)
        => ImplTable.FixedArgument(row.Contract, self) is { } argument ? this.ArithmeticReference(row.Contract, argument).Type! : this.ContractReferenceType(contract);

    // A projection a storage walk meets at a by-value position, read in the walking node's scope (SPEC 6.2, 8.2.3, 8.6.1; DECISIONS
    // R7-M233): the one identity judge first, so a projection the scope identifies with another Type by a premise is that Type
    // (ClassForm; R7-C3, F's C2 ruling 304), a Type with no Subject; else its specification (ProjectionSpecification). One outcome, which
    // each walk reads by its own contract: the inline walk, a formation fact, reads the Type, Deferred included.
    private ProjectionOutcome ProjectionReading(BoundType projection, BindingScope scope, QuerySite site)
        => this.ClassForm(projection, scope, out var completion) is { Kind: not BoundTypeKind.AssociatedProjection } identified
            ? new(identified, null, false, null, default, completion)
            : this.ProjectionSpecification(projection, scope, site);

    // Binding selection (the file's header): the gate, answering into the selection's record (OwnRead: its member, projection, table and asker
    // in; Rests, Pending, Limited and Blocked out). `read.Classes`: the view's table (BindingGrounds' own, in its rounds; ContractTypeCore's, the one MemberOf
    // read), so exclusion always reads the view's identity. Pending: a fact read is not final (a binding or an agreement held or unpublished; a
    // refused instance): the caller's table is Provisional (W7). Rests: the projection itself rests (RS's base, a selected binding held pending in
    // this view, and U-SPEC (4) (b): a path rests and each path not excluded rests), read by the table's RS pass (TestRests) and by Rests
    // (ReadRests). Limited: a head's Open verdict rests on an own-selection read past PremiseClosureLimit (OpenOn), the caller's limit fact.
    // Error: the clause of the first head whose Open verdict rests on its premise error (OpenOn; HeadScope's HeadError), whose record the
    // caller's judgment over the unresolved projection rests on (rule W). Candidates: the member has a built-in row or a path of the
    // projection's Contract declaration (W5's static gate, for the route, O-639 (e) A4-2). The rows are appended to bindingScratch. The
    // own-selection reads the call made outlive it: OuterSelection removes them, and a read's recursion copies them (ReadProjections).
    // The candidates (O-639 (e) A3): a built-in row of the member (ImplTable.Builtin; disjoint from the declared conformances by its keying
    // invariant, so it has no rival), else every path of every identity of the member's Type to the projection's Contract declaration
    // (SelectionMembers by declaration: no judgment), in selectionPaths' range [first, end); pathReads[kinds + i] is paths[i]'s.
    private OwnRead SelectedBindings(in OwnRead read)
    {
        var member = read.Member;
        var projection = read.Projection;
        var associated = projection.Symbol!;
        var contract = associated.Scope.Owner.BoundSymbol!;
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
            this.headTerms.RemoveRange(terms, this.headTerms.Count - terms);
            (this.gateReads, this.walkReads) = outer;
            if ((kind & HeadMatchKind.Selected) != 0)
            {
                this.bindingScratch.Add(new(null, default, bound, bound));
            }

            return read with { Pending = pending, Limited = OpenOn(kind, HeadMatchKind.Limited), Candidates = true };
        }

        if (member.Symbol is null)
        {
            return read;
        }

        var paths = this.selectionPaths;
        var first = paths.Count;
        foreach (var identity in new SelectionMembers(this, member, contract, null, member.Symbol.Scope, QuerySite.Nested))
        {
            paths.AddRange(this.impls.PathsOf(identity)); // every candidate's paths are rivals
        }

        var end = paths.Count;
        var kinds = this.pathReads.Count - first;
        IsKoto? error = null;
        this.gateReads = this.projectionReads.Count; // this call's reads; they outlive it (OuterSelection removes them: ForgetReads)
        for (var i = first; i < end; i++)
        {
            var terms = this.headTerms.Count;
            var kind = this.HeadMatch(paths[i], in read, ref pending); // every view: the Selected bit
            var resting = this.Rests(paths[i], member, terms, read.Classes); // MatchHead's terms; outside a request nothing rests; read on an excluded path too
            this.headTerms.RemoveRange(terms, this.headTerms.Count - terms);
            this.pathReads.Add((kind, resting));
            limited |= OpenOn(kind, HeadMatchKind.Limited);
            error ??= OpenOn(kind, HeadMatchKind.Error) ? this.HeadScope(paths[i].Scope).Constraints!.HeadError : null;
            restingPaths += resting ? 1 : 0;
            open += (kind & HeadMatchKind.Excluded) != 0 || resting ? 0 : 1;
        }

        (this.gateReads, this.walkReads) = outer; // each path's MatchHead set its own walk
        var rests = restingPaths > 0 && open == 0;
        var start = this.bindingScratch.Count;
        var blocked = false; // RivalSelection's veto input (Transitional, O-639 (e) A4-2)
        for (var i = first; i < end; i++)
        {
            // The path's identity of `associated` named by the path's own reference (ReferenceEquals decides; the head already matched the
            // projection's reference, so no judgment: NamesReference is never reached from here).
            var path = paths[i];
            if ((this.pathReads[kinds + i].Kind & HeadMatchKind.Selected) == 0 ||
                this.AssociatedInPath(path, member, associated, this.ProjectionContract(associated, path.Contract), path.Scope, QuerySite.Nested) is not { } selected)
            {
                continue; // not selected (its head does not match the node)
            }

            var answer = this.ResolveAssociated(path, selected); // the binding's state: pending, held, failed (unchanged)
            var formed = answer.Type is null ? null : this.FormedBinding(path, selected); // the binding as formed (FormedBinding; R7-M271)
            var instance = formed is not null ? this.StoredType(this.SubstituteStoredOrigins(formed, associated.Declaration, (BoundOrigin[])projection.OriginArguments), member) : null;
            if (instance is null)
            {
                pending |= answer.Type is not null || answer.Pending; // a refused instance is pending, as ContractTypeCore's route
                rests |= answer.Pending && this.InferenceRequestOpen; // RS's base: a value held pending in this view (8.5.5)
                this.bindingScratch.Add(new(path, selected, null, null) { Failed = answer.Failed, Undecided = answer.Undecided }); // why it has no Type
                continue;
            }

            if (this.InstanceRow(start, instance) < 0 && this.Blocked(first, end, i, kinds, selected, ref pending))
            {
                blocked = true;
                continue;
            }

            this.bindingScratch.Add(new(path, selected, formed, instance)); // one row per selected path: equal instances are two rows
        }

        this.pathReads.RemoveRange(kinds + first, end - first);
        paths.RemoveRange(first, end - first);
        return read with { Rests = rests, Pending = pending, Limited = limited, Error = error, Blocked = blocked, Candidates = end > first };
    }

    // An own selection outside any read (O-639 (e) A2): BindingGrounds' and TestRests' gate for their node (asker n), and ContractTypeCore's Member
    // arm (asker -1, a closed table's reader). Its record is a read's (OwnRead), made in the current frame and never added: no read is in progress
    // for it, so no frame, reuse or walk sees it. The gate answers into it; the own-selection reads the call left are removed here (ForgetReads),
    // and its instances stay in bindingScratch for the caller, who takes the count before the call and removes that range after reading it.
    // For asker -1 a kept answer (KeptSelection) is read instead of the gate, and the gate's answer is kept where it may be (Keep).
    private OwnRead OuterSelection(BoundType member, BoundType projection, IdentityClasses classes, int asker)
    {
        var (reads, mark, fresh, rows) = (this.projectionReads.Count, this.readInstances.Count, this.OwnSelectionReads, this.bindingScratch.Count);
        var record = new OwnRead(this.readFrame, this.walkReads, classes, asker, projection, member, mark, mark, -1, Rests: false, Pending: false, Cut: false, Limited: false, Error: null);
        if (this.KeptSelection(in record) is { } kept)
        {
            return kept;
        }

        this.GateCalls++;
        var facts = (this.readCuts, this.callEligibilities, this.unkeyedReads, this.evidenceReads, classes.Builds, this.impls.Registrations);
        var selection = this.SelectedBindings(record);
        var peak = this.OwnSelectionPeak;
        this.OwnSelectionPeak = (Math.Max(peak.Reads, this.OwnSelectionReads - fresh), Math.Max(peak.Entries, this.projectionReads.Count - reads));
        this.ForgetReads(reads);
        if (facts == (this.readCuts, this.callEligibilities, this.unkeyedReads, this.evidenceReads, classes.Builds, this.impls.Registrations))
        {
            this.Keep(in selection, rows); // the gate call cut nothing, read no answer or store entry held for its call, and left its key's facts (KeptKey)
        }

        return selection;
    }

    // The kept outer selections' key of `read`'s question (keptSelections): its projection, member and table, the table's build and the
    // registration version.
    private (BoundType Projection, BoundType Member, IdentityClasses Classes, int Build, int Registrations) KeptKey(in OwnRead read)
        => (read.Projection, read.Member, read.Classes, read.Classes.Builds, this.impls.Registrations);

    // The kept answer to `read`'s question (keptSelections) where it holds in the current frame: asker -1, outside an inference request, no
    // read in progress using its table (NoFurtherUse from no frame); its rows appended to bindingScratch, `read` with its Error, Candidates
    // and Blocked. Else null.
    private OwnRead? KeptSelection(in OwnRead read)
    {
        if (read.Asker >= 0 || this.InferenceRequestOpen || !this.keptSelections.TryGetValue(this.KeptKey(in read), out var kept) || !this.NoFurtherUse(-1, read.Classes))
        {
            return null;
        }

        this.bindingScratch.AddRange(CollectionsMarshal.AsSpan(this.keptRows)[kept.Start..kept.End]);
        return read with { Error = kept.Error, Candidates = kept.Candidates, Blocked = kept.Blocked };
    }

    // Keeps an outer selection's answer whose gate call cut nothing, read no eligibility held for its call, raised no store's read and left
    // its key's facts unchanged (OuterSelection tests those), where keptSelections' rule allows it, with its rows from `rows` of
    // bindingScratch.
    private void Keep(in OwnRead selection, int rows)
    {
        if (selection is { Asker: < 0, Pending: false, Rests: false, Limited: false, Classes.Final: true } && !this.InferenceRequestOpen && !this.UndecidedRow(rows) &&
            this.keptSelections.TryAdd(this.KeptKey(in selection), (selection.Error, selection.Candidates, selection.Blocked, this.keptRows.Count, this.keptRows.Count + this.bindingScratch.Count - rows)))
        {
            this.keptRows.AddRange(CollectionsMarshal.AsSpan(this.bindingScratch)[rows..]);
        }
    }

    // Whether a candidate path of the gate's range [first, end) of selectionPaths other than its `at` blocks it (SPEC 8.2.3 Projections as
    // revised): not excluded, not resting (the gate's first loop, pathReads[kinds + j]), and not proven to agree on `selected`'s associated
    // Type (HeldAgreement, of one identity's pair or two identities' with their overlap: a held or unpublished agreement blocks and makes
    // the read pending; Unknown, the identity limit or a joint head class cut at the limit, blocks, and the comparison's ReadIdentityLimit
    // records the refusal). The range's bounds are the gate's own: a nested gate's range lies past `end` while it runs.
    private bool Blocked(int first, int end, int at, int kinds, BoundRequirement selected, ref bool pending)
    {
        var paths = this.selectionPaths;
        for (var j = first; j < end; j++)
        {
            if (j == at || (this.pathReads[kinds + j].Kind & HeadMatchKind.Excluded) != 0 || this.pathReads[kinds + j].Rests)
            {
                continue;
            }

            var agreement = this.HeldAgreement(paths[at], paths[j], selected, out var held);
            pending |= held;
            if (agreement != ConstraintProof.Proven)
            {
                return true;
            }
        }

        return false;
    }

    // The row from `start` of bindingScratch holding `instance` (interned: one object), else -1: SelectedBindings appends a repeated
    // instance's row without a Blocked call, since the row holding it passed that test.
    private int InstanceRow(int start, BoundType instance)
    {
        for (var k = start; k < this.bindingScratch.Count; k++)
        {
            if (ReferenceEquals(this.bindingScratch[k].Instance, instance))
            {
                return k;
            }
        }

        return -1;
    }

    // The first row from `start` of bindingScratch with an Instance, else -1: the first by declaration order (O-639 (e) A1c), read by
    // ContractTypeCore's Member arm and BindingGrounds.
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

    // Whether a row from `start` of bindingScratch is Undecided (its path's binding answer is undecided, SelectedBinding.Undecided): an
    // answer with one is not kept (Keep), since the binding may still be decided in the pass.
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
    // the head scope's facts. Excluded: no unifier. Selected: an exact unifier (BoundContracts' collisionExact). A top class matches every term,
    // so both bits are set. Open: neither bit. Selected and Excluded each only grow with the view. Limited: an own-selection read of a head term
    // was past PremiseClosureLimit, a qualifier of the answer that is read with it (OpenOn). Error: the head's premise error (HeadMatch's; 8.8.2,
    // 8.3.2: never Selected, and not Excluded by it), read with the answer as Limited is (OpenOn). No judgment: Contract, capability and Callable
    // atoms are the projection's obligations (8.5.2).
    [Flags]
    private enum HeadMatchKind : byte
    {
        Open = 0,
        Selected = 1,
        Excluded = 2,
        Limited = 4,
        Error = 8,
    }

    // MatchHead (the enum's comment):
    // - `read`: the gate's record (its member, projection, table and asker).
    // - The reference and the atoms are read at the member's instance (StoredType), Types of the view that name no head parameter, appended
    //   to headTerms in pairs (the projection's reference and `headReference`, then each atom's sides); the caller reads them (Rests) and
    //   removes them.
    // - A projection of no class among them is read as the class of its instances (ReadProjections, before the walk; the walk's records are
    //   BoundContracts' collisionReads, set for this walk alone).
    // - A refused instance (a null `headReference`, or an atom side) adds no equation: Selected needs every term, so the answer is Open or
    //   Excluded, and `pending`.
    // - Limited: a read was past PremiseClosureLimit; the reader of the final answer counts it for a final Open only (OpenOn).
    private HeadMatchKind MatchHead(BoundType headSelf, BindingScope? head, BoundType? headReference, in OwnRead read, ref bool pending)
    {
        var member = read.Member;
        var projection = read.Projection;
        var first = this.headTerms.Count;
        var readLimited = false;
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
            unifies = this.UnifyTypes(new(this.ReadParts(this.headTerms[i]), CollisionSide.None), new(this.ReadParts(this.headTerms[i + 1]), CollisionSide.None));
        }

        this.collisionReads = int.MaxValue;
        this.collisionIdentity = null; // the walk's end (BoundContracts' collisionIdentity)
        pending |= !formed; // a refused instance (StoredType's frame): as a refused binding's (SelectedBindings)
        return ((unifies && formed && this.collisionExact) || this.collisionTop ? HeadMatchKind.Selected : 0) | (!unifies ? HeadMatchKind.Excluded : 0) |
            (readLimited ? HeadMatchKind.Limited : 0);
    }

    // SPEC 8.2.3 Projections (revised (4): "an unresolved projection included, taking part as one variable that every Type identical
    // with it shares"), 8.2.3 grounds (O-639 (e) A4-2 (b)): a head term as MatchHead's walk unifies it, its parts in their read forms
    // (ReadForm), the Type rebuilt (interned) only where one changed, so two terms identical in the view are one Type. The partition with
    // MeetRead (BoundContracts), which meets a projection the walk read as the class of its instances: a nested part read with one distinct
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

    // The path's head (SPEC 8.2.3 Projections revised (4), 8.6.2, 8.8.2): MatchHead with the path's conforming Type (its Origins under the
    // member's), its bound reference at the member's instance (ConformanceInstance) and its head scope (HeadScope(path.Scope): its Owner, the
    // Type declaration, is the binder; its facts), then the head's own conditions (HeadConditions), then its premise error (HeadError: a
    // failed premise is Error, 8.8.2, 8.3.2, so the head is never Selected, nor Excluded by it; Error, read as Limited is, OpenOn). An
    // inherited path's scope holds its declared path's conditions at its declared Self. First (O-639 (e) A1e, A2, A4-2) an inherited
    // path's eligibility, read once per (node, path):
    // - Proven or Unknown leaves the head's verdict (U-SPEC (4): an inherited path is excluded once found ineligible). Refuted
    //   excludes. Error counts and never selects: an Invalid path is never evidence that a conformance does not apply (8.3.2).
    // - An Unknown selection is pending (a held entry, below) or confined to its call (a record answers only in its frame), so a later
    //   Refuted never meets a kept Selected.
    // - Unpublished (EligibilityUnpublished) sets `pending`, the reader's table Provisional (W7). Unknown with no entry holds for its call
    //   only (EligibilityForCall, counted in callEligibilities): no outer selection over it is kept (keptSelections).
    // - A verification that re-enters the reading table's build reads it as answering nothing (Unknown).
    // - The head scope is filled before the walk, because MayUnify's substitution is shared scratch.
    private HeadMatchKind HeadMatch(BoundConformancePath path, in OwnRead read, ref bool pending)
    {
        var eligibility = ConstraintProof.Proven; // a declared path's: its head alone
        if (path.InheritedFrom is not null)
        {
            pending |= this.EligibilityUnpublished(path);
            eligibility = this.VerifyConformance(path);
            this.callEligibilities += this.EligibilityForCall(path, eligibility) ? 1 : 0;
        }

        var head = this.HeadScope(path.Scope); // filled before the walk: MayUnify's substitution is shared scratch
        var member = read.Member;
        var self = this.SubstituteStoredOrigins(this.SelfType(path.Type), member.Symbol!.Declaration, (BoundOrigin[])member.OriginArguments);
        var kind = this.MatchHead(self, head, this.ConformanceInstance(this.ContractReferenceType(path.Contract), member), in read, ref pending);
        kind = this.HeadConditions(head, member, read.Classes, kind, ref pending);
        kind = eligibility is ConstraintProof.Proven or ConstraintProof.Unknown ? kind : kind & ~HeadMatchKind.Selected; // Refuted (found ineligible, 8.6.2) and Error (a failed input, 8.3.2) never select; an undecided eligibility selects by its head ((4))
        kind = head.Constraints!.HeadError is null ? kind : (kind & ~HeadMatchKind.Selected) | HeadMatchKind.Error;
        return eligibility == ConstraintProof.Refuted ? kind | HeadMatchKind.Excluded : kind;
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.3.4, 15.6.5 (O-639 (e) A2): a head's own conditions applied to its match `kind`, each in the
    // view's scope (the table's, IdentityClasses.Scope) and at the member's instance; Selected needs every condition, and each only clears
    // Selected or sets Excluded, so the Limited bit reaches OpenOn:
    // - each Semantics atom: kept where the view admits only Semantics within the atom's set (AdmittedSemantics, fixed per scope, 8.3.4),
    //   Excluded where they share none, else Open;
    // - each `origin` relation of the member's declaration under the member's Origin arguments: kept where the view's Owner entails it
    //   (OriginOutlivesAt, both ways for `==`), Excluded at a final "no", Open with `pending` at a provisional one (W7).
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
                kind &= ~HeadMatchKind.Selected;
                continue;
            }

            var admitted = this.AdmittedSemantics(whole, view);
            if ((admitted & ~fact.Mask) != 0)
            {
                kind &= ~HeadMatchKind.Selected; // an admitted Semantics outside the atom's set: not proven
                kind |= (admitted & fact.Mask) == 0 ? HeadMatchKind.Excluded : 0; // none inside it: the path does not apply
            }
        }

        var declaration = member.Symbol!.Declaration;
        if (!this.originDeclarations.TryGetValue(declaration, out var origins))
        {
            return kind;
        }

        foreach (var relation in origins.Relations)
        {
            var longer = this.SubstituteStoredOrigin(relation.Longer, declaration, (BoundOrigin[])member.OriginArguments);
            var shorter = this.SubstituteStoredOrigin(relation.Shorter, declaration, (BoundOrigin[])member.OriginArguments);
            var provisional = false;
            if (!this.OriginOutlivesAt(longer, shorter, view.Owner, ref provisional) || (relation.Equality && !this.OriginOutlivesAt(shorter, longer, view.Owner, ref provisional)))
            {
                pending |= provisional;
                kind &= ~HeadMatchKind.Selected;
                kind |= provisional ? 0 : HeadMatchKind.Excluded; // a final "no": the path does not apply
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
    // its selected instances moved to readInstances and recorded with its Rests, Pending and Limited for MatchHead's walk (BoundContracts' second
    // identity input) and Rests, which read only the records of their walk's own pass (one path's head: Walk, InWalk). Then the instances' own
    // projections are read under this read, so they find the records its nested gate made under it and copy them into this pass (ReadInFrame's
    // walk copies).
    // - Once per frame: a record answers in the frame it was made under (the same table, asker and reads in progress, so the same answer). In
    //   another frame of the same table and asker it answers only when its gate cut nothing and that frame's reads in progress use no pair more
    //   often than its own (NoFurtherUse): then a fresh read there gives the same answer, so it is appended there as a read without a gate
    //   call. A cut-free answer is read once per walk (WalkHolds): where the open walk already holds one that holds here, no entry is made.
    //   An outer selection's kept answer (KeptSelection) is such an answer, made in no frame.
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

    // One own-selection read of (`type`, `member`) in the current frame (ReadProjections'): a reused answer (ReusableRead), a kept outer
    // selection's (KeptSelection, asked in the caller's frame) or its gate (SelectedBindings, counted), recorded with its instances, then
    // its instances' own projections read under it.
    private void ReadMember(BoundType type, BoundType member, IdentityClasses classes, int asker, ref bool pending, ref bool limited)
    {
        if (this.WalkHolds(type, member, classes, asker))
        {
            return; // read once per walk
        }

        var entry = this.projectionReads.Count;
        var mark = this.readInstances.Count;
        var reused = this.ReusableRead(type, member, classes, asker);
        var (start, cuts) = (this.bindingScratch.Count, this.readCuts);
        this.projectionReads.Add(reused >= 0
            ? this.projectionReads[reused] with { Parent = this.readFrame, Walk = this.walkReads, Mark = mark }
            : new(this.readFrame, this.walkReads, classes, asker, type, member, mark, mark, -1, Rests: false, Pending: false, Cut: false, Limited: false, Error: null));
        var kept = reused < 0 ? this.KeptSelection(this.projectionReads[entry]) : null;
        this.readFrame = entry;
        if (reused < 0)
        {
            this.OwnSelectionReads += kept is null ? 1 : 0;
            var read = kept ?? this.SelectedBindings(this.projectionReads[entry]); // the entry's member, projection, table and asker; its answer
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
    // - Origin relations: D's `origin` relations are no fact; they reach the head through its Owner, where the classes decide the Origin
    //   attribute (OriginsAgree at the table's Owner).
    // - Its Types are compared by HeadIdentityProven alone; its projection nodes ground through SelectedBindings, each path's bindings as
    //   stored (written).
    // Kept on `start` (Head) and refilled in place at its first read after `start`'s Reset: a warm pass allocates nothing.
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
    // verdict's one overlap, O-639 (e) A3). Kept with the pair's left path (JointHeadScopes,
    // as OverlapScopes) and refilled in place at each read. The pair's joint head, read by the agreement on `key` through a scope of its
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

        // The joint head scope's Types (r1.5): both paths' bindings as the head holds them (HeadBinding: stored, or read now inside the pass's
        // requests; a held one skipped) and the Types of its connective premises' identity atoms, the Types its readings compare
        // (HeadIdentityProven, HeadIdentityReading), seeded as nodes of its tables, never premises.
        for (var side = 0; side < 2; side++)
        {
            var path = side == 0 ? a : b;
            foreach (var associated in path.Contract.Contract!.AssociatedStorage)
            {
                if (this.HeadBinding(path, associated) is { } type)
                {
                    environment.AddHeadType(type);
                }
            }
        }

        foreach (var fact in environment.DirectFacts)
        {
            if (fact.Kind is ConstraintKind.Or or ConstraintKind.Not)
            {
                AddAtomTypes(environment, fact);
            }
        }

        return scope;
    }

    // `qualifier` is the declaring Contract reference of the projection (SPEC 8.6.1); a bound reference of a Contract with Type
    // arguments selects that conformance, and a Contract without them has one conformance per Type. `pending`: a null result is not final
    // (as the path's ResolveAssociated); once the pass's evidence is complete, a Type without the conformance gives none. The paths whose
    // conditions the receiver meets must agree (PathsAgree), else none. Inside an inference request, on a receiver whose declaration has two
    // or more identities of the projection's Contract declaration, a chosen binding is dropped where the gate's selection in the reading
    // scope's table blocks a rival (RivalSelection; O-639 (e) A4-1m, Transitional until A4-2): Pending, Undecided where the gate rests.
    // The path the binding comes from is returned with it, its Scope the
    // conformance scope (SPEC 8.8.2, D + P) the binding was formed in, and the path's associated identity it binds, as the outcome's
    // Type (the binding in the subject declaration's terms), Path and Identity. W5: Complete when no chain path names the receiver and no
    // conformance is registered for it by declaration. SPEC 8.3.3 Finality, 8.6.3 (R7-C2e2 e2-3b Revision 4): in a requirement's
    // evidence, a path the evidence holds pending (PathConditions) names no Type: the projection stays itself there, its outcome Held (the
    // held mark, EvidenceProjection), and only a judgment that reads that part reads the obligation pending. A formation read uses dev's
    // deferred binding, whose retained obligation the written site's formation proves after the conformance holds. A binding chosen
    // without a Proven route is Deferred, except at a receiver holding a value inference has not determined (PendingReceiver; PLAN
    // G1792, until O-639 (e) A4): there an unproven route gives no Type and the outcome is Undecided.
    private ProjectionOutcome ResolveAssociated(BoundType projection, BindingScope scope, QuerySite site)
    {
        var (receiver, associated) = (projection.Components[0], projection.Symbol!);
        var qualifier = projection.Components.Count == 2 ? projection.Components[1] : null;
        var pending = this.AssociatedEvidencePending;
        var named = false;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.ConformancePath is { } path && ReferenceEquals(path.Type, receiver.Symbol))
            {
                named = true;
                if (this.AssociatedInPath(path, receiver, associated, qualifier, scope, site) is { } selected)
                {
                    var found = this.ResolveAssociated(path, selected);
                    return found.Type is { } type ? new(type, receiver, false, path, selected, Completion.Provisional) : found.Failed ? found with { Path = path, Identity = selected } : found;
                }
            }
        }

        var constructed = qualifier is { Kind: BoundTypeKind.Constructed };
        if (receiver.Symbol is null ||
            this.SelectConformance(receiver, associated.Scope.Owner.BoundSymbol!, constructed ? qualifier : null, scope, site, out _) is not { } identity)
        {
            return new(null, null, pending, null, default, named || (receiver.Symbol is not null && constructed) ? Completion.Provisional : Completion.Complete);
        }

        (BoundType Binding, BoundConformancePath Path, BoundRequirement Identity)? available = null;
        (BoundType Binding, BoundConformancePath Path, BoundRequirement Identity)? unproven = null;
        (BoundConformancePath Path, BoundRequirement Identity)? failed = null;
        var conflicting = false;
        var heldRoute = false;
        var undecided = false;
        for (var i = 0; i < this.impls.PathsOf(identity).Count; i++)
        {
            var path = this.impls.PathsOf(identity)[i];
            var condition = this.PathConditions(path, receiver, scope, site, out var held);
            if (condition == ConstraintProof.Error)
            {
                return new(null, null, pending, path, this.AssociatedInPath(path, receiver, associated, qualifier, scope, site) ?? default, Completion.Provisional) { Failed = true };
            }

            if (condition == ConstraintProof.Refuted || this.AssociatedInPath(path, receiver, associated, qualifier, scope, site) is not { } selected)
            {
                continue;
            }

            if (held)
            {
                pending = true;
                heldRoute = true;
                continue;
            }

            var answer = this.ResolveAssociated(path, selected);
            if (answer.Type is not { } binding)
            {
                pending |= answer.Pending;
                undecided |= answer.Undecided;
                failed ??= answer.Failed && condition == ConstraintProof.Proven ? (path, selected) : null;
                continue;
            }

            if (condition == ConstraintProof.Proven)
            {
                if (available is { } agreed && !this.PathsAgree(agreed.Binding, binding, receiver, scope, site))
                {
                    return new(null, null, pending, null, default, Completion.Provisional);
                }

                available = (binding, path, selected);
            }
            else if (this.PendingReceiver(receiver))
            {
                undecided = true; // the route's condition reads a value not determined yet: no Type, as an undecided binding (answer.Undecided above)
                continue;
            }

            conflicting |= unproven is { } other && !this.PathsAgree(other.Binding, binding, receiver, scope, site);
            unproven = (binding, path, selected);
        }

        var chosen = available ?? (conflicting ? null : unproven);
        // A4-1m's veto (RivalSelection, Transitional until O-639 (e) A4-2): a chosen binding the gate blocks is no Type in a request.
        if (chosen is not null && this.InferenceRequestOpen && this.RivalSelection(projection, scope) is { Blocked: true } rival)
        {
            return new(null, null, pending || rival.Pending, null, default, Completion.Provisional) { Undecided = undecided || rival.Rests };
        }

        return chosen is { } chosenRoute ? new(chosenRoute.Binding, receiver, false, chosenRoute.Path, chosenRoute.Identity, Completion.Provisional) { Deferred = available is null }
            : new(null, null, pending, failed?.Path, failed?.Identity ?? default, Completion.Provisional) { Held = heldRoute, Undecided = undecided, Failed = failed is not null };
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.9.1 (O-639 (e) A4-1m): the gate's selection of `projection` in the reading scope's own table
    // (ClassesOf: with an identity premise the table MemberOf reads; with none the view's base table), read by the route above only where
    // the receiver's declaration has another identity of the projection's Contract declaration than the one SelectConformance's member
    // names, a rival the route's paths do not read; else none. A selected row the gate blocks (a rival not proven to agree) leaves the
    // route's binding unnamed.
    [Transitional("R7", Reason = "The old route's rival read through the gate, until O-639 (e) A4-2 replaces the route by the gate's rows.")]
    private OwnRead? RivalSelection(BoundType projection, BindingScope scope)
    {
        var receiver = projection.Components[0];
        _ = this.SelectConformance(receiver, projection.Symbol!.Scope.Owner.BoundSymbol!, null, receiver.Symbol!.Scope, QuerySite.Nested, out var identities);
        if (identities < 2 || (HasTypeIdentity(scope) ? this.ClassesOf(scope, [receiver], out _) : this.ClassesOf(scope, [], out _)) is not { } classes)
        {
            return null;
        }

        var start = this.bindingScratch.Count;
        var selection = this.OuterSelection(receiver, projection, classes, -1);
        this.bindingScratch.RemoveRange(start, this.bindingScratch.Count - start);
        return selection;
    }

    // SPEC 8.2.3, 8.6.1, 8.6.3, 8.3.3 Finality (R7-C2e2 e2-5b, e2-3b Revision 4): a path's conditions at a receiver, and whether the
    // requirement's evidence in progress holds the path pending (`held`): the path's evidence (its conditions and, for a path they do not
    // rule out, the receiver's formation, one answer) depends on an obligation that evidence holds (EndHeldAnswer). A formation read holds
    // none, so it reads the conditions alone. Its `held` is the held mark's one source (ProjectionOutcome.Held, EvidenceProjection).
    private ConstraintProof PathConditions(BoundConformancePath path, BoundType receiver, BindingScope scope, QuerySite site, out bool held)
    {
        held = false;
        if (this.FormationRead)
        {
            return this.PathEvidence(path, receiver, scope, site);
        }

        var mark = this.BeginAnswer();
        var condition = this.PathEvidence(path, receiver, scope, site);
        var evidence = condition is ConstraintProof.Proven or ConstraintProof.Unknown ? CombineProof(condition, this.InstanceFormation(receiver, scope, site), true) : condition;
        held = this.EndHeldAnswer(mark, evidence);
        return condition;
    }

    // SPEC 8.3.3 Finality, 8.6.3, 8.3.1 (R7-C2e2 e2-5b, design R3.1; DECISIONS R7-M47): a comparison's side `type` as the requirement's
    // evidence in progress reads it, the one answer the relations' projection arms ask. Held (true): a projection that evidence keeps as
    // itself because a path its receiver meets rests on an obligation the evidence holds pending (ProjectionOutcome.Held, from
    // PathConditions' `held`); such a part is neither its binding nor absent: a relation reading it holds and binds nothing, and its
    // reader's verdict is Unknown. Else `image`: a projection whose specification names a Type, as its image in the comparison's scope
    // (ContractType, the evidence query's entry), which the relation reads in its place. The kind test's rule: an image that is itself a
    // projection gives no image, so the relation reads the written side. It is also the relation walk's termination guarantee: an image
    // read in the side's place that were a projection would ask this answer again on the same kind, without end on cyclic bindings. Else
    // neither, which keeps the side's verdict (Refuted where a relation reads it): a projection that fails, has no conformance or is not
    // yet inferred, any other Type, and every side in a formation read (it holds none: the bracket is ConditionalConformances'
    // BeginEvidence and EndEvidence, read through FormationRead). Asked inside the evidence that kept the part, so it reads the same open
    // and held obligations.
    private bool EvidenceProjection(BoundType type, BindingScope scope, QuerySite site, out BoundType? image)
    {
        image = null;
        if (this.FormationRead || type.Kind != BoundTypeKind.AssociatedProjection)
        {
            return false;
        }

        var outcome = this.ProjectionSpecification(type, scope, site);
        image = !outcome.Held && outcome.Type is not null && this.ContractType(type, scope) is { Kind: not BoundTypeKind.AssociatedProjection } formed ? formed : null;
        return outcome.Held;
    }

    // SPEC 8.6.3, 8.3.3 Finality (R7-C2e2 e2-5b, design R3.3.4 (H), CC-57 item 5): whether a comparison's pair of the implementation's
    // `actual` and the requirement's `expected` holds, the one answer the judge's and CollectOriginInference's projection arms read. A
    // pair that is one Type under the comparison's binders (SignatureEquals, its Origins excluded) is not held: its reader relates it
    // structurally, Origins included. Else a held side (EvidenceProjection) holds the pair; where neither does, each side's image (null:
    // none) is read in its place. Outside a comparison's scope nothing holds and no side has an image.
    private bool HeldPair(BoundType actual, BoundType expected, in CallableInstance comparison, QuerySite site, out BoundType? actualImage, out BoundType? expectedImage)
    {
        actualImage = null;
        expectedImage = null;

        // A comparison without binders compares slots by identity (SignatureSlotEquals).
        return comparison.Scope is { } scope && !SignatureEquals(actual, expected, comparison.ActualBinder!, comparison.ExpectedBinder!) &&
            (this.EvidenceProjection(actual, scope, site, out actualImage) || this.EvidenceProjection(expected, scope, site, out expectedImage));
    }

    // SPEC 8.5.5, 8.6.3 (R7-C2e2 e2-5b, design R3.3.5, CC-57 item 3): whether `type` is a projection whose binding depends on a missing
    // associated Type of the current definition (ProjectionOutcome.Undecided), the one fact an identification reads as Unknown at that
    // node (SignatureRelation). No held mark (HeldPair's) and no pass-wide flag decide it, and one receiver test only: ResolveAssociated's
    // PendingReceiver arm, an unproven route at a receiver holding a value inference has not determined (PLAN G1792, DECISIONS R7-M246;
    // Transitional until O-639 (e) A4).
    private bool UndecidedProjection(BoundType type, BindingScope scope, QuerySite site)
        => type.Kind == BoundTypeKind.AssociatedProjection && this.ProjectionSpecification(type, scope, site).Undecided;

    // SPEC 8.5.5, 8.3.3 Finality (PLAN G1792; DECISIONS R7-M246): whether ResolveAssociated's fallback skips an unproven route at
    // `receiver` because the receiver holds a value inference has not determined (HoldsPendingProjection, the Type's predicate; a receiver
    // withheld only for a part holds a determined value, 8.3.3 Finality):
    // before its component's request (an Undecided binding) or inside it (a binding the run's hold leaves without a Type). The route's
    // condition reads that value, so it gives no Type and the outcome is Undecided; the projection stays pending, withheld with its receiver
    // (C4 rulings 8-9), and each run normalizes it under its hold. Receiver-wide: while the value is undetermined, a route whose condition
    // reads another argument is skipped too (the fallback is dev's, A4 removes it). The one receiver test that decides Undecided (e2-5b's
    // contract excepted, UndecidedProjection): the held arm never publishes Undecided (CC-64), so a run's undetermined value shows only here.
    [Transitional("R7", Reason = "The Deferred fallback's exception at a receiver holding an undetermined value (PLAN G1792), until O-639 (e) A4 deletes the fallback and ProjectionOutcome.Deferred with it.")]
    private bool PendingReceiver(BoundType receiver) => this.HoldsPendingProjection(receiver);

    // SPEC 8.9.2 (DECISIONS BU-50, revised by bu55): two conformance paths of a receiver agree on an associated Type when their bindings are
    // one Type as written or as the receiver's Types. Each binding is in the subject declaration's terms, normalized under its own path's
    // conditions only: OwningIterator's direct `Self is LendingIterator` binds `I.(LendingIterator).LentItem(step)` and its refinement path
    // through `Self is Iterator when I is Iterator` binds `I.Item` (Iterator's `LendingIterator.LentItem(step) is Item`), both i32 under
    // OwningIterator<Counter>. The instances are judged by SameConformanceType, as the declaration's agreement check judges two paths.
    private bool PathsAgree(BoundType left, BoundType right, BoundType receiver, BindingScope scope, QuerySite site)
        => this.SameCompleteType(left, right) ||
            (this.StoredType(left, receiver) is { } x && this.StoredType(right, receiver) is { } y && this.SameConformanceType(x, y, scope, site));

    // ProjectionSpecification's one outcome (DECISIONS BU-50): the Type, with the Subject it is instantiated under (none for a builtin's
    // complete Type), the conformance path it comes from (its Scope the binding's conformance scope) and the path's identity it binds (a
    // binding's node, DECISIONS BU-65); else Pending (nothing decides it yet) or none; with its Completion (W5). A path's binding answer
    // (ResolveAssociated(path)) is one too: its Type, Pending and Undecided, the route naming the Subject, Path and Identity.
    private readonly record struct ProjectionOutcome(BoundType? Type, BoundType? Subject, bool Pending, BoundConformancePath? Path, BoundRequirement Identity, Completion Completion)
    {
        // R7-C2e2 e2-5b: no Type because the requirement's evidence in progress holds a path the receiver meets pending (PathConditions'
        // `held`), so Pending too; set only by ResolveAssociated's held path, never in a formation read (EvidenceProjection reads it).
        internal bool Held { get; init; }

        // R7-C2e2 e2-5b (design R3.3.5, CC-57 item 3, CC-63): no Type because a route the receiver meets has a binding nothing decides
        // yet (a missing associated Type of the current definition, SPEC 8.5.5), published by ResolveAssociated(path) from its own arm,
        // or, until O-639 (e) A4 (PLAN G1792), by the receiver loop for an unproven route at a receiver holding a value inference has not
        // determined (PendingReceiver, the one receiver test); never from the pass-wide flag or a held path (UndecidedProjection reads
        // it). Pending's contract (the pass's evidence in progress) is another: neither implies the other.
        internal bool Undecided { get; init; }

        // R7-C2e2 e2-5b T (SPEC 8.6.3, 8.8.2, 8.3.3): the Type comes from a route whose conditions are not Proven at the receiver (the
        // fallback of ResolveAssociated): a written Type's formation reads it (8.6.3's deferred binding, whose retained obligation its
        // written site proves); no proof reads it (ContractTypes' Deferred, NormalizeProofTypeCore).
        internal bool Deferred { get; init; }

        // R7-C6 c (SPEC 8.3.2, 8.6.3; DECISIONS R7-M233): no Type because the binding of a route the receiver meets is rejected: its
        // conformance refused (RefusedConformance), its specification failed (BU-50's state 3, an inline cycle) or its path's conditions
        // are Error at the receiver. ResolveAssociated(path) publishes it and the receiver's loop carries it with Path and Identity; only
        // a component summary's reading reads it (Error resting on the failed node), every other reader tests Type first.
        internal bool Failed { get; init; }
    }

    // An own-selection read (ReadProjections): the read it was made under (Parent, its frame; -1 none); the walk whose own pass made it (Walk,
    // that walk's walkReads: one MatchHead's head terms and their recursion); the table, asker, projection and member it reads; readInstances'
    // count at its start (Mark, for ForgetReads); its instances' range (End -1 while in progress); its gate's Rests and Pending; Cut, whether a
    // read was skipped under its gate, so its answer may depend on its frame (else it is reused in any frame of the same table and asker whose
    // reads in progress use no pair more often, NoFurtherUse). It is also the record of a selection outside any read (OuterSelection), made in
    // the current frame and never added. Limited: a head's Open verdict rests on an own-selection read past PremiseClosureLimit (OpenOn),
    // the reader's limit fact. Error: the clause of a head's premise error an Open verdict rests on (OpenOn), the reader's record to rest on.
    private readonly record struct OwnRead(int Parent, int Walk, IdentityClasses Classes, int Asker, BoundType Projection, BoundType Member, int Mark, int Start, int End, bool Rests, bool Pending, bool Cut, bool Limited, IsKoto? Error)
    {
        // The member has a candidate: a built-in row or a path of the projection's Contract declaration (W5's static gate, for
        // ProjectionSpecification's route, O-639 (e) A4-2).
        internal bool Candidates { get; init; }

        // A selected path with an instance was blocked by a rival not proven to agree (Blocked), read by the route's RivalSelection only
        // (O-639 (e) A4-1m; removed with RivalSelection by A4-2).
        [Transitional("R7", Reason = "RivalSelection's veto input, until O-639 (e) A4-2 replaces the route by the gate's rows.")]
        internal bool Blocked { get; init; }

        // Whether this is a record of `projection` that the pass of the walk starting at `walk` made (walk copies included): the one test of
        // what that walk (BoundContracts' MeetRead, ReadInstance) and its path's Rests (ReadRests) read, so they read the same records whichever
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
    // R7-M233) and Undecided (R7-C2e2 e2-5b CC-63). Rows are in declaration order (SelectionMembers' identities as registered, each
    // identity's paths as registered), one per selected path: equal instances of two paths are two rows (each reader reads the first
    // with one; ReadMember and BindingGrounds keep a repeated instance once).
    private readonly record struct SelectedBinding(BoundConformancePath? Path, BoundRequirement Identity, BoundType? Binding, BoundType? Instance)
    {
        // The path's binding answer was rejected (ResolveAssociated(path).Failed, DECISIONS R7-M233).
        internal bool Failed { get; init; }

        // The path's binding answer is undecided (R7-C2e2 e2-5b, CC-63).
        internal bool Undecided { get; init; }
    }
}
