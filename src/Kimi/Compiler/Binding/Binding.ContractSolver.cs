// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// ContractSolver (PlanB §4.1; DECISIONS BU-29, R7-C2a): premise derivation and evidence availability (SPEC 8.3): what the premises supply
// for a proposition and its negation (Supply) under the request's view (ViewOf, the one derivation point); the rows they supply
// for a subject (FirstRows) and their readers: SPEC 8.3.2's refinement row over them (PremiseRefines, the row's one
// predicate: ProveConformance, SymbolicCapability, and the declaration queries of a parameter's indexing, iteration and arithmetic),
// the rows themselves (R7-C2c2 c2-3b: a value call's Callable Constraints, TryCallable and SelectValueCall; the bounds
// of a Callable premise and of a requirement call, AvailableCallableEffects and AvailableEffectBounds; SPEC 8.3.2's Exact assumption
// over the leaf rows for every atom and its negation, ExactAssumption, which Supply reads (c2-5b, c2-5b2); the callables a contract hands its body, retention's
// HandedSignatures, R7-C2c2 c2-3c) and, over them, the candidate readers' rows (PremiseRows: name discovery, R7-C2c2 c2-3a); the one former of a declaration's supply
// (ExpandContractPremises, ExpandScopeContractPremises, AddContractPremises over a Contract premise's one step, ContractSupply)
// and the availability of a fact (AvailableConstraintFact).
// - The declaration's supply is a finite list (SPEC 8.3.2, 8.3.3; O-1106 no. 8: no Contract supplies itself again): its former writes what
//   a scope's Contract premises supply, at any depth, into the scope's environment (ConstraintEnvironment.DerivedFacts), before any
//   use is judged, but the conformances that their readers derive from it (Binding.ContractSolver.Derived.cs). A supplied fact stands
//   where one of its supplies stands: the clause has not failed, the Contract is a valid source and the premise that it comes from stands (StandingFact). A scope past SupplyLimit supplies is cut there, and
//   its declaration has the limit's one record: a judgment that misses a premise there rests on it (ReadIdentityLimit over a Limited
//   table).
// - Inputs: the view's scope chain (ConstraintEnvironments), derived facts' source Contracts, published source states (BU-59).
// - Outputs: Evidence (Positive, Negative; Invalid, temporary until the phase of repairs: the chain's Invalid environment, the cause it names);
//   FirstRows' rows, the Contracts R with `subject is R` in the view: a Contract's own Self; and each Contract fact of the chain that states
//   the subject or a Type of its identity class, as written and, where its reading can differ from it (a projection or a pair
//   application in one of its Types, or an identity premise in the view: NormalizeProofConstraint's own test, per fact; R7-C2c2 c2-5c), as the view reads it
//   (Reading). A fact of a family's pattern (`T.X{o} is C`; IsFamilyPattern) is one fact and states each application of the pattern, where
//   it is read whole at the Origins there (FactAt; SPEC 8.5.1, 8.5.3); each family link of a supplied fact has parameters of its own
//   (FreshFamilies). A row carries whether it is available (R7-C2c2 c2-3a): its fact and its Contract are; the
//   strongest of its derivations wins. A constraint of another kind with a reader (RowAtom; R7-C2c2 c2-3b: Callable), and the
//   negation of any atom (c2-5b, c2-5b2; SPEC 8.3.2 Exact assumption), gives a leaf row, filed and matched by its
//   atom's subject, a negation in the Not row: its proposition (Clause, the negation as stated) and no Contract. A leaf row is one per proposition and stating scope, never merged and never Alias:
//   SPEC 8.10's weakest receiver is each premise's, 8.11.4's bound list each fact's Statements', and merging by signature is the
//   Callable selection's rule. Every row carries its Source: the fact as its environment holds it (Raw) and the scope stating it (Stated); a Contract's own Self row has none. Refinement reads the available rows (SPEC 8.3.1: only evidence proves), a row's Contract
//   reference being the request's where the request's classes make the two one Type (IdentityClasses.Same); a candidate reader
//   reads every row (a lookup is not a proof: the use is judged; SelectArithmetic reads the available ones, as selection proves the
//   applicable conformances, SPEC 13.3.4), one per Contract: rows whose Contract references are one Type in
//   the request's classes are published as one non-Alias row, the closed spelling first, then Binding.TypeIdentity's Order, never
//   premise order. Whether two references are one Type is the identity judge's question (IdentityClasses.Same); ClassKey is the
//   supply's index of subjects only.
// - Invariants: innermost scope first, each environment in its order; an Invalid environment answers itself to Supply; availability
//   is asked per fact, lazily, in the caller's order. The rows' walk (AddFactRows) is a leaf of the judgment graph: it compares interned Types
//   (FactAt) and their class keys (SameClass: ClassKey reads a built table and interns) and calls no
//   judgment, so a request demands only while it prepares its view (ClassesOf, IndexNormalized); a demand made there is a request
//   over its own view, with its own classes (restored on return), and reads that view's written facts and keys alone; a request
//   (PremiseRefines, FirstRows) entered from a walk is InternalInvariant.
//   A request's view is a value (the scope and its
//   serial, taken once per request), so a scope re-parented within a request is another view; a preparation that moves its own
//   view is InternalInvariant. The caller of Reading holds its view's serial: a loop that writes the chain only through Reading
//   (Supply's, IndexNormalized's) passes its last observation and a formation takes it again; a loop with other writes
//   (SymbolicCapability's judgments) takes one per fact. A write added to such a loop outside Reading breaks this.
//   Rows depend on neither the order of facts or clauses nor on which check asked first (SPEC 8.3.3). Neither does a row's Source
//   (R7-C2c2 c2-3b): it is the first available derivation's, else the first one's, in this order: the
//   Contract's own Self, then the facts innermost scope first and, in one
//   environment, a fact on the subject as written before a class mate's or a reading's, then Binding.TypeIdentity's Order of the
//   facts' subjects (ViewIndex.Add keeps each row kind's bucket so); the subject's rows before its key's. Two facts of one
//   environment on one subject give two rows or are one fact. A Contract row's Source decides no verdict: its one reader is the
//   editor's evidence (AvailableEffectBounds). A leaf row's Source is its own fact's, never a choice (the row is one per
//   proposition and stating scope): its bound list (SPEC 8.11.4) is the union over the fact's Statements in that environment
//   (ConstraintEnvironment.States: the in-place one and each a writer recorded, several where one fact instantiates several
//   written premises), which AvailableCallableEffects reads; SelectValueCall reads the Source for a failed selection's related
//   locations.
// - Identity (R7-C2c2 c2-1; SPEC 8.2.3): a premise's supply reaches every parameter and projection of its identity class. A
//   constructed root's conformance is ResolveConformance's; its projections are their bindings wherever J1 reads a Type, in facts
//   and in demands alike (R7-C2c2 c2-5c: Reading, NormalizeProofConstraint and ProveConformance read it completed, then formed); its
//   premise rows are its class's (c2-4). Each request keys its
//   subject, its view's facts and the walk's comparisons by its own view's classes (ClassKey, Binding.TypeIdentity's: a class's least
//   parameter or projection; an erroneous or incomplete class keys nothing), whatever the table's finality, which decides only kept
//   rows. The written subject is read beside its key and both refine, so a key only adds rows; a family's pattern is filed by its form
//   (PatternKey) and by no class, so the subject is also read as each projection that it may be written as (AddSpellings).
//   A key never leaves the supply: no
//   reader receives it as a Type (on a class match a row reads the fact as it stands). Not yet supplied: a
//   subject only a binding completes beyond Reading's one level (ProjectionSpecification; c2-4), and a leaf row's fact (a Callable
//   fact, a negation) whose subject only its reading, not its class, makes the subject (IndexNormalized reads Contract facts; c2-4).
// - Prohibitions: no judgment, lookup, normalization or inference rule here but the request boundary's normalization of a fact, which
//   only Reading calls (J1's canonical reading of a fact, the owner's O-1029 (A)), and of a leaf row's atom, which only the reader
//   normalizes (ExactAssumption: as the proposition's intake reads it, NormalizeProofConstraint);
//   the rows' walk and what it calls never
//   reach ProveConformance, ProveConstraint, ResolveAssociated, NormalizeProof*, ClassForm or RequestCapability
//   (ArchitectureRulesTest); no mode or bool parameter; no answer kept across requests but a Complete reading and the kept rows,
//   each in the kept region alone, and the view's index when Complete (all below); no second scheduler; no read sets; no Binding
//   writes, syntax-triggered supply or fallback scan.
//
// The view and its closure (DECISIONS R7-C2e1). ViewOf names the state of a scope's chain: the serial changes when an environment's
// Version, a scope's LinkVersion or the parent's serial does (each counted at its writer). Reading is the one caller of the request
// boundary's normalization of a fact (NormalizeProofConstraint): in the capability phase, with normalizingAssociated empty, it keeps
// the reading per (view scope, fact) under the serial taken before the formation (the caller's, above), for
// one publication of the source states (forgotten at the next one's start, ForgetKeptTables; emptied by ResetCapabilities), when its
// derivation is Complete. Any other request forms its readings itself.
// - Completion (C1 §5's, without Resource until f): each function of the normalization gives its answer with one; its zero is
//   Provisional, a composite rule's answer is the meet of its parts', and only these members give Complete (W1-W8;
//   ArchitectureRulesTest): NormalizeProofConstraint (W1); ClassForm (as MemberOf: Complete without an identity
//   premise in the view, else the view's table's W7; a re-entered build answers the Type itself, Provisional, and keeps nothing; forms
//   are kept by their table alone; R7-C2c2 c2-4b, whose deletion of SubstituteIdentity and IdentityPremise left W7 for W2 and W3);
//   ContractType, ContractPart, ContractTypeCore, ContractLength, SubstituteContractReference, InstantiatedType,
//   InstantiatedContract and the ContractConstraint overload taking a `ref Completion`, each meeting its parts' into it (W4);
//   ProjectionSpecification, ResolveAssociated(receiver), BuiltinArithmeticOutput's and FixedArrayIteratorType's gates (W5);
//   AvailableConstraintFact and AvailableContractPremise (W6: the meet of every source state read; a failed or unresolved
//   declaration context Provisional; a failed premise and a Refuted source read as the proof's limit Complete, its table keeping the
//   limit, Not replayed below); the identity classes' Completion (W7); ReadSourceState (W8, SourceStates': a published Proven or Refuted); and
//   an outermost walk, FirstRows' (the meet of its availability reads, which admits its rows; R7-C2e2 e2-3a). Provisional is a
//   conservative superset of C1's: the derivation took a route not shown final in the publication (a source read Pending or in
//   Error; a projection route past its gate; the batched route; StoredType's null). Complete is final within one
//   publication of the source states (SourceStates resets them at each), so every table kept here lives one publication.
// - Within a member an unthreaded call counts as Complete, so a member calls only these besides the members above, each pure or
//   final in the capability phase; each change to a member is reviewed against this list: the view's reads (HasTypeIdentity,
//   EnclosingContractSelf, a chain environment's sets), FactAt, NegateConstraint, InternConstraint, interning and Type rewriting
//   (TyCtxt.Rebuild, Intern, HeldContext, HeldType, InterpolationBound, WithContext, RentTypes, StoredType and SubstituteType where
//   they return a Type), the static gates (KimiLibraryCatalog.IsArithmeticContract, WitnessGroup), SubstituteStoredOrigins (declared
//   Origins), ConformancesTo and OnlyConformanceTo (final after the InheritedConformances query, Binding.cs's
//   RegisterInheritedConformances), and the PrepareTypeStorage memo (per storageVersion); R7-C2c2 c2-4's MemberOf (ContractTypeCore meets its Completion, the
//   table's), SelectedBindings (declarations, the table and the held agreements, O-639 (e) A1c, and the built-in head rows, static,
//   O-639 (e) A3; an unfinished or refused instance, a held agreement or a row's unread witness is its `pending`, the row's through
//   BuiltinBinding's `pending`, met as Provisional),
//   AssociatedInPath and OperandContexts (pure reads).
// - PremiseRefines' answer, and the judges' reads of their subject (JudgedSubject, JudgeConstraintAtom's MemberOf; a read may rest
//   on a Provisional identity table, W6, W7), reach their callers unthreaded, as Complete; PremiseRefines' walk's Completion decides
//   only what is kept here. No judgment answer carries Completion (R7-C2e2 e2-3b): the kept judgment answers are the capability
//   results, which live one epoch (BU-59's staging judges a work that read a Pending state again next round), and the paths' verdicts
//   (IsVerified, Invalid), which keep only decided verdicts and rest on published states that a later publication changes only
//   through a declaration failure, the failure's own record (Inputs outside the key, below). No Provisional table is known to grow
//   after the read within a publication.
//
// Closure(view) (DECISIONS R7-C2e2-1, R7-C2e2-2): a view's index of its facts by kind and subject is one table, an entry per view
// scope, formed at the view's serial and rebuilt in place when the serial moves, its buckets by (chain scope,
// kind, SubjectKey).
// - Rows: a kind has a row when a reader reads it by subject: each row kind (RowKinds: Contract, R7-C2c2 c2-3b's leaf kind
//   Callable and c2-5b2's Not, every negated atom; the rows' walk), TypeIdentity
//   (ValidateAssociatedOverlapAgreement, DisjointConformanceFacts) and Semantics (DisjointConformanceFacts). A row kind's row holds
//   each fact as written, under its atom's subject and its class key in the view (R7-C2c2 c2-1: the forming request's classes,
//   which are the view's), in the Sources' order (the Invariants above), and the Contract row,
//   where its reading can differ from it (row (1) above), each fact as the view reads it (Reading) too. The TypeIdentity and Semantics rows hold each fact as
//   written under its written subject alone, in its environment's order, with no class key and no reading: a bucket of theirs holds
//   the facts of one written subject key (a pattern's form, so a reader compares the subjects), and of no other subject's class.
// - Kept: an entry is Kept when its content is Complete: written facts in every phase (a function of the chain's environments, which
//   the serial counts), their class keys when the view has no identity premise or its identity table is Final (W7, the rule the kept
//   rows ask: a table that is not is rebuilt per read), readings where KeptRegion kept them (the one rule), so an entry whose keys
//   are not final or whose preparation formed a reading that was not kept stays owned by its outermost request and goes when that
//   returns. A Kept entry lasts its publication (forgotten in place at the next one's start, ForgetKeptTables; emptied by ClearClosure
//   in ResetCapabilities) and spares a later outermost request its preparation;
//   its readings are read only in KeptRegion, so outside it an outermost request forms its own (R7-M20) and the entry again. A
//   nested demand reads an entry's written facts and their keys alone (the leaf rule), so it reads any entry.
// - Readers: a request (PremiseRefines, FirstRows) and a closure validator's read (BeginClosureRead to EndClosureRead), which is
//   outside any request and reads the TypeIdentity and Semantics rows. Whoever holds an entry starts no request, since a request's
//   return drops the entries it does not keep: a request entered from a walk or from a validator's read is InternalInvariant, so a
//   validator takes what it needs from the entry before it judges. An entry a validator's read forms is the read's: formed outside a
//   request, its row kinds' rows have no class key and no reading, so no request may read it, and it goes back to the pool when the
//   read ends. A Kept entry serves a read as it is.
// - Retained memory is the pool's high water: an entry keeps the largest buckets and lists any view gave it, flat across warm
//   rebinds. The readings stay (the owner's O-1029 (A)). A view whose identity table is not
//   Final has its entry formed per request: an identity premise read Provisional (W6: a derived fact not found available, even
//   when every source it read was final; a failed or unresolved source context), or a class W7's finality rule leaves open (an
//   Origin "no" while a declaration it read is not complete or the premise environment cannot be rented).
//
// Kept rows (DECISIONS R7-C2a1, the owner's O-206 (a)), a column of the view's Kept entry in Closure(view) (R7-C2e2 e2-3a).
// - What and key: the rows of each subject an outermost request asked, in the entry of its view scope at the
//   entry's serial, with the first proof limit the walk wrote (W6, Not replayed below). Rows are kept only in a
//   Kept entry (both need final keys and every reading kept), so a row lives no longer than its entry.
// - Where: the kept region (KeptRegion, R7-M20's rule, which Reading, ReadKept and PrepareRows ask), an outermost request, a preparation that formed no reading, final keys (no identity premise, or a Final
//   identity table), and a Complete walk: every availability read it made was Complete (W6, W8). Nested demands never read or fill
//   the rows.
// - Not pinned by a row (located invariants; R7-C2e2 e2-3a's implementation review and its W-224 merge review): the admission (FirstRows'
//   test of enumerateCompletion) and W8's Provisional for a Pending state (ReadSourceState)
//   decide only what is kept, and only a walk inside a publication round can keep a row that differs from a fresh walk's: outside a
//   round a Pending state stays as it is until the next publication's start, which forgets the row. Such a row is stale from the
//   source's settling until that start: in the rest of its round, in the later rounds and in the checks that follow the rounds.
//   Its readers read `Available` rows directly, with no shadow, so the admission alone keeps such rows out; no program is known where it does.
// - Lifetime: the entry's, the publication, in the capability phase (KeepsAcrossRequests, the one phase fact); before it one
//   outermost request (a Contract's clauses are still being bound).
// - Inputs outside the key, and what covers a change to each inside a publication: Contract clause storage (ContractSupply): bound before the phase, none. An environment's fact sets and its Invalid: the serial. A published source state:
//   a Complete walk read only Proven or Refuted ones, final in the publication. A Contract's declaration context (and an ancestor's
//   or an enclosing declaration's), which validations fail between publications (ValidateConstraintEnvironments after the phase's
//   first publication; ValidateCopyDeclarations, ValidateApiAccess, ValidateBaseDeclarations and ValidateProperties before the
//   after-bodies one; the declarations' own judgments after it): a valid context only fails, and (i) the
//   failure's own record rejects the program, so an answer kept across it differs only in a rejected program's dependent records
//   (Q13, record selection); (ii) where the failed Contract is named by an environment, that environment goes Invalid, another
//   serial (not shown for an ancestor's or an enclosing declaration's failure: (i) carries the argument). The same holds for every
//   table kept for the publication (readings, entries, identity tables).
// - Not replayed: a kept answer skips the walk's per-check effects, which a capability result replays from its payload. A Complete
//   walk read only Proven or Refuted states and valid contexts, and its one other effect, the proof's limit (W6: a failed premise
//   or a Refuted source read, each published and final), is replayed (DECISIONS R7-M122): each link's kept rows hold the first
//   limit their walk wrote (SetAsideLimit), and a read of them joins it as the walk did (ScopeReads.Limit ??= it), and each refused row
//   its own, which the reader that asks for such a row joins, kept or walked (Stands); as a read of a
//   memoized identity table joins its build's (ClassesOf, W7; R7-C2c2 c2-5b2's b1-r2-failed: a capability work that read rows
//   another reader kept lost the limit its cause rests on)).
//   A supply whose Type the height limit refuses (W4) is recorded at the asker's site, by the first walk of each scope: a sited
//   walk's rows answer the scope that asked alone, also over a view it shares (Stating, KeepRows).
//   So two are left, both records only (Q13): a read outside every proof scope opens and closes its own frame (ReadSourceState at
//   proofNesting 0), and a context failed after the walk would have been consulted (SPEC 23.1.2), the dependent record of (i) above.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The kinds whose constraints give a row, the one list the index and the walk's two sources read (RowAtom; each kind its own row
    // of Closure(view), R7-C2e2-2, a fact in its own kind's: ViewIndex.Add): Contract, each kind with a reader of its own, a leaf kind
    // (R7-C2c2 c2-3b: Callable), and Not, every negated atom (c2-5b, c2-5b2), filed by its atom's subject (one row per meaning, which
    // the walk reads and no validator). A later kind with a reader joins the list here alone.
    private static readonly ConstraintKind[] RowKinds = [ConstraintKind.Contract, ConstraintKind.Callable, ConstraintKind.Not, ConstraintKind.Error]; // Error: an unbound clause's failed fact (R7-C3)

    // The closure's kept readings (Reading), emptied at each publication's start in the capability phase (ForgetKeptTables) and each
    // pass (ResetCapabilities), capacity kept.
    private readonly Dictionary<(BindingScope View, BoundConstraint Fact), (int Serial, BoundConstraint Reading)> readings = new();

    private readonly List<BoundConstraint> supplyPath = new(); // the premises that an availability read has asked, a stack of ranges (StandingFact)
    private int readingFormations;
    private int readingStores;

    // The premises a request reads: the scope its consumer holds. A source's state and its check under way stay on the source
    // (SourceStates, BU-59).
    internal readonly record struct EvidenceView(BindingScope Premises);

    // A link's kept rows (ViewIndex.Rows): the rows, the first proof limit their walk wrote, and whether that walk was sited (KeepRows): then
    // they answer the scope that asked alone.
    internal readonly record struct KeptRows(List<PremiseRow> Rows, ICheckCause? Limit, bool Sited);

    // A row of the supply: a Contract the premises supply for the subject (Symbol), or the proposition of another kind they
    // supply for it (Clause, a leaf row: Symbol is null), and whether its derivation is available (the strongest of its
    // derivations'). Raw and Stated are its Source (the class header's Outputs and Invariants). Alias is the candidate readers'
    // column, formed by PremiseRows alone: another spelling of a published row. Limit is what a refused row rests on (W6; Stands). Internal as ViewIndex is (a pass part's entries hold
    // their kept rows, ViewIndex.Rows).
    internal readonly record struct PremiseRow(BindingSymbol? Symbol, bool Available)
    {
        internal bool Alias { get; init; }

        internal BoundConstraint? Clause { get; init; }

        internal BoundConstraint? Raw { get; init; }

        internal BindingScope? Stated { get; init; }

        internal ICheckCause? Limit { get; init; }
    }

    // Supply's answer: whether the valid premises supply the proposition (Positive) and its negation (Negative).
    private readonly struct Evidence
    {
        internal bool Positive { get; init; }

        internal bool Negative { get; init; }
    }

    // C1 §5: whether an answer rests only on what is final in the pass (Complete) or not (Provisional, the zero).
    internal enum Completion : byte
    {
        Provisional,
        Complete,
    }

    // The atom by whose subject a constraint gives a row, else none: a constraint of one of RowKinds (a Contract one naming its
    // Contract), or the operand of a negation that is an atom of any kind, no conjunction, disjunction or Unresolved (R7-C2c2 c2-5b,
    // c2-5b2; SPEC 8.3.2 Exact assumption and Negation: the negation is a Not row, its Clause; an operand is never a negation,
    // NegateConstraint folding `not not P`).
    internal static BoundConstraint? RowAtom(BoundConstraint constraint)
    {
        if (constraint.Kind == ConstraintKind.Not)
        {
            return constraint.Left!.Kind is ConstraintKind.And or ConstraintKind.Or or ConstraintKind.Unresolved ? null : constraint.Left;
        }

        foreach (var kind in RowKinds)
        {
            if (constraint.Kind == kind)
            {
                return kind != ConstraintKind.Contract || constraint.Contract is not null ? constraint : null;
            }
        }

        return null;
    }

    private static Completion Meet(Completion a, Completion b) => a < b ? a : b;

    // The serial of the view `scope` denotes: changed when the scope's environment, its link or its parent's view changed since the
    // scope last denoted a view; so one serial of one scope names one state of its chain.
    private static int SerialOf(BindingScope scope)
    {
        var parent = scope.Parent is { } next ? SerialOf(next) : 0;
        var state = (scope.Constraints?.Version ?? 0, scope.LinkVersion, parent);
        if (state != scope.ViewState)
        {
            scope.ViewState = state;
            scope.ViewSerial++;
        }

        return scope.ViewSerial;
    }

    // What a fact is filed under by its subject: a projection's declaration and subject, a family's pattern (IsFamilyPattern) its declaration and
    // its subject's form, which every application of it has (PatternKey), any other Type itself. So the projections of one subject through two
    // references of one Contract share a bucket (SPEC 8.9.2 compares them), and a bucket's reader compares the reference.
    private static (BindingSymbol? Symbol, BoundType Type) SubjectKey(BoundType type, TyCtxt types)
        => type.Kind != BoundTypeKind.AssociatedProjection ? (null, type) : IsFamilyPattern(type) ? PatternKey(type, types) : (type.Symbol, type.Components[0]);

    private static (BindingSymbol? Symbol, BoundType Type) PatternKey(BoundType projection, TyCtxt types) => (projection.Symbol, types.Erase(projection.Components[0]));

    // A row joins `list` from `start`: one row per Contract reference, and per proposition and stating scope for a leaf row. A row
    // derived again keeps the strongest availability with that derivation's Source, the earlier derivation's where they are equal
    // (the class header's Invariants give the order), and the first limit of its derivations. Whether the row is new or stronger.
    private static bool AddRow(List<PremiseRow> list, int start, PremiseRow row)
    {
        for (var i = start; i < list.Count; i++)
        {
            var same = list[i];
            if (ReferenceEquals(same.Symbol, row.Symbol) && ReferenceEquals(same.Clause, row.Clause) &&
                (row.Clause is null || ReferenceEquals(same.Stated, row.Stated)))
            {
                var stronger = row.Available && !same.Available;
                list[i] = (stronger ? row : same) with { Limit = same.Limit ?? row.Limit };
                return stronger;
            }
        }

        list.Add(row);
        return true;
    }

    // O28 (PLAN G949 S1-1, E7): every scope of the pass's modules, with its view for selection, which this step forms where no selection has
    // (a program's asks any declaration's, DeclarationProves; PLAN G3970), and the scopes of the pass view's base paths (a path's, its head's,
    // which CompleteHeads filled before, and its requirements' premises), denote their current view, so a later pass's read of one of
    // their view serials writes nothing.
    private void SettleViewSerials()
    {
        foreach (var scope in this.scopes.Values.In(this.pass))
        {
            SerialOf(scope.SelectionView); // Its Parent's, the scope's, first.
        }

        for (var p = 0; p < this.impls.InPass.Paths.Count; p++)
        {
            var path = this.impls.InPass.Paths[p];
            SerialOf(path.Scope);
            SerialOf(path.Scope.Head!);
            for (var i = 0; path.WitnessScopes is { } witnesses && i < witnesses.Count; i++)
            {
                SerialOf(witnesses[i].Premises);
            }
        }
    }

    private EvidenceView ViewOf(BindingScope scope) => new(scope);

    // The kept tables' one phase fact: whether a table may outlive an outermost request. The capability phase (capabilitiesReady,
    // raised once per pass after every Contract clause is bound) keeps readings, entries with their rows, identity tables and head
    // depths for one publication of the source states: PublishSourceStates asks this fact and forgets them in place at each
    // publication's start (ForgetKeptTables). Before the phase no reading, row or head depth outlives an outermost request (the
    // class header's Kept rows); what else was kept before it (a Kept entry's written facts and keys, a Complete identity table)
    // the phase's first publication forgets.
    private bool KeepsAcrossRequests => this.capabilitiesReady;

    // R7-M20's kept region, the one rule every kept table asks (Reading's readings, ReadKept's rows): a table may outlive the
    // request, and no associated normalization is under way (its context is in no key; a ClassForm starts no request, R7-C2c2 c2-4b).
    private bool KeptRegion => this.KeepsAcrossRequests && this.normalizingAssociated.Count == 0;

    // The reading of `fact` in the view `scope` denotes (the class header's closure). `serial` is the view's serial as the caller last
    // took it (null: not taken). Only a formation can write the chain, so a caller whose loop makes no other write takes it once: a
    // formation leaves the serial it took after itself, or null where it took none.
    private BoundConstraint Reading(BoundConstraint fact, BindingScope scope, ref int? serial)
    {
        if (!this.KeptRegion)
        {
            serial = null;
            this.readingFormations++;
            return this.NormalizeProofConstraint(fact, scope, out _);
        }

        var before = serial ??= SerialOf(scope);
        var key = (scope, fact);
        if (this.readings.TryGetValue(key, out var kept) && kept.Serial == before)
        {
            return kept.Reading;
        }

        this.readingFormations++;
        var reading = this.NormalizeProofConstraint(fact, scope, out var completion);
        serial = SerialOf(scope);
        if (completion == Completion.Complete && serial == before)
        {
            this.readings[key] = (before, reading);
            this.readingStores++;
        }

        return reading;
    }

    // `proposition` is normalized by its caller (NormalizeProofConstraint); a fact that files no row (UnfiledFacts) is normalized only where the
    // view's facts can read otherwise (ReadingCanDiffer). There a Contract fact is left to the judge of its Contract, who asks the rows in
    // every view (ProveConformance, WithPremises); a Callable one and a negation are ExactAssumption's below.
    private Evidence Supply(BoundConstraint proposition, EvidenceView view)
    {
        var negation = this.NegateConstraint(proposition);
        var positive = OneType(proposition);
        var negative = OneType(negation);
        var differs = ReadingCanDiffer(view.Premises);
        int? serial = null; // The loop writes nothing but through Reading.
        for (var current = view.Premises; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            positive |= this.AvailableConstraintFact(environment, proposition, out _);
            negative |= this.AvailableConstraintFact(environment, negation, out _);
            if (differs)
            {
                foreach (var fact in environment.UnfiledFacts)
                {
                    // The consult follows the relevance test (F's C2 ruling 273): only a fact read as the proposition or its negation.
                    var identity = this.Reading(fact, view.Premises, ref serial);
                    var (states, refutes) = (this.SameProofPremise(identity, proposition), this.SameProofPremise(identity, negation));
                    if ((states || refutes) && this.AvailableConstraintFact(environment, fact, out _))
                    {
                        positive |= states;
                        negative |= refutes;
                    }
                }
            }
        }

        // R7-C2c2 c2-3b, c2-5b, c2-5b2: an atom's premise evidence at every depth, for the proposition and its negation, is the
        // subject's leaf rows (SPEC 8.3.2 Exact assumption: a clause at every depth, whatever its spelling).
        var rows = this.ExactAssumption(proposition, negation, view.Premises);
        return new() { Positive = positive || rows.Positive, Negative = negative || rows.Negative };

        // SPEC 8.2.3: an identity that the view's classes state, in whose form its sides are written (no identity is an unfiled fact).
        static bool OneType(BoundConstraint fact) => fact is { Kind: ConstraintKind.TypeIdentity, Subject: { } type } && ReferenceEquals(type, fact.RequiredType);
    }

    // R7-C3 (F's C2 ruling 278; SPEC 8.3.2 "evidence for both polarities ... is contradictory evidence", 8.2.3 "never again at uses"):
    // the one rule at the judges' exits (ProveProposition, ProveConformance) for a normalized proposition and the verdict of its valid
    // facts. A Failed premise of the view speaks to the proposition it would decide: read in the view, the proposition or its negation
    // (its polarity); an identity premise of the same subject (identical through the classes, a constructed Type included), which
    // would decide every proposition about it; or an admitted-set premise on the binder of a pair layer of the subject (SPEC 8.3.4,
    // F's C2 ruling 281: `s is obj` decides `s/A`). The last two give no verdict of their own. Unless the valid facts give the verdict
    // the speaking premises give, the answer is Error resting on the declaration's record; where none speaks, the valid facts decide.
    // The Contract judge's exit: the proposition is interned only in a view that holds a Failed premise. Both answer the verdict at once
    // while nothing failed (premiseFailures, the Failed state's census).
    private ConstraintProof SpokenConformance(BoundType type, BindingSymbol contract, BindingScope scope, ConstraintProof verdict)
    {
        if (this.premiseFailures == 0)
        {
            return verdict;
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is { FailedPremise: not null })
            {
                return this.SpokenVerdict(this.InternConstraint(new(ConstraintKind.Contract, type, contract: contract)), scope, verdict);
            }
        }

        return verdict;
    }

    private ConstraintProof SpokenVerdict(BoundConstraint proposition, BindingScope scope, ConstraintProof verdict)
    {
        if (verdict == ConstraintProof.Error || this.premiseFailures == 0)
        {
            return verdict;
        }

        var view = this.ViewOf(scope).Premises;
        var (positive, negative, subject) = (false, false, ClauseSubject(proposition));
        BoundConstraint? negation = null;
        PremiseFailure? failure = null;
        int? serial = null;
        for (var current = view; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { FailedPremise: not null } environment)
            {
                continue;
            }

            for (var i = 0; environment.FailedPremises is { } failed && i < failed.Count; i++)
            {
                var fact = failed[i];
                var reading = this.Reading(fact, view, ref serial);
                var states = this.SameProofPremise(reading, proposition);
                var refutes = this.SameProofPremise(reading, negation ??= this.NegateConstraint(proposition));
                if (states || refutes || (subject is not null && ((reading.Kind == ConstraintKind.TypeIdentity && ReferenceEquals(reading.Subject, subject)) || DecidesPairLayer(reading, subject))))
                {
                    (positive, negative) = (positive | states | !refutes, negative | refutes | !states);
                    failure ??= environment.FailedPremise;
                }
            }
        }

        var spoken = positive ? (negative ? ConstraintProof.Error : ConstraintProof.Proven) : ConstraintProof.Refuted;
        return failure is not null && verdict != spoken ? this.JoinOrSettle(ConstraintProof.Error, failure, null) : verdict;

        // An admitted-set premise (SemanticsPremise) on the binder of a pair layer of `type` or of one of its parts.
        static bool DecidesPairLayer(BoundConstraint premise, BoundType type)
        {
            if (TryPairLayer(type, out var whole, out _) && SemanticsPremise(premise, whole))
            {
                return true;
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                if (DecidesPairLayer(premise, type.Components[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The rows of `subject` in the view, appended to `into`, each once from `start` (AddRow): a Contract's own Self row, then each fact of the
    // chain that states the subject, as written or as normalized in the view (FactAt), or whose atom's subject is of its class. A nested demand
    // reads the written facts and their keys alone (the leaf rule), so an entry that an outermost request prepared serves it too. Each is a row
    // with its Source: a Contract fact its Contract's, a fact of another row kind (RowKinds: a leaf kind's, a negation's) a leaf row.
    private void AddFactRows(BoundType subject, (BindingSymbol? Symbol, BoundType Type) key, EvidenceView view, ViewIndex index, List<PremiseRow> into, int start)
    {
        if (IsContractSelf(subject) && subject.Symbol!.SelfOf is { } self)
        {
            var outer = this.SetAsideLimit();
            var available = this.WalkAvailable(this.AvailableContractPremise(self, out var selfRead), selfRead);
            AddRow(into, start, new(self, available) { Limit = this.ScopeReads.Limit });
            this.ScopeReads.Limit = outer;
        }

        for (var current = view.Premises; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var kind in RowKinds)
            {
                foreach (var (raw, fact) in CollectionsMarshal.AsSpan(index.Buckets.GetValueOrDefault((current, kind, key.Symbol, key.Type))))
                {
                    // A row kind's bucket holds facts with a row atom alone (IndexWritten, IndexNormalized).
                    if ((this.enumerateDepth == 1 || ReferenceEquals(raw, fact)) &&
                        (this.FactAt(fact, subject) ?? (this.SameClass(RowAtom(fact)!.Subject!, subject) ? fact : null)) is { } stated)
                    {
                        var outer = this.SetAsideLimit();
                        var available = this.WalkAvailable(this.AvailableConstraintFact(environment, raw, out var factRead), factRead) &&
                            (kind != ConstraintKind.Contract || this.WalkAvailable(this.AvailableContractPremise(stated.Contract!, out var contractRead), contractRead));
                        var row = kind == ConstraintKind.Contract ? new PremiseRow(stated.Contract, available) : new(null, available) { Clause = stated };
                        AddRow(into, start, row with { Raw = raw, Stated = current, Limit = this.ScopeReads.Limit });
                        this.ScopeReads.Limit = outer;
                    }
                }
            }
        }
    }

    // SPEC 8.2.3, 8.5.3: the projections that `subject` may be written as in the open table, a fact of a family's pattern being filed by its
    // form (SubjectKey) and by no class: the members of its class, and it with its own subject so written. Appended to `into`.
    private void AddSpellings(BoundType subject, List<BoundType> into)
    {
        this.enumerateClasses?.ProjectionMembers(subject, into);
        if (subject.Kind != BoundTypeKind.AssociatedProjection)
        {
            return;
        }

        var start = into.Count;
        this.AddSpellings(subject.Components[0], into);
        for (var i = start; i < into.Count; i++)
        {
            into[i] = this.ProjectionOf(into[i], subject);
        }
    }

    // `projection` of `subject` in place of its own.
    private BoundType ProjectionOf(BoundType subject, BoundType projection)
        => this.types.Rebuild(projection, [subject, projection.Components[1]], projection.Origin, (BoundOrigin[])projection.OriginArguments);

    // R7-C2c2: the walk's identity: two Types of one class of the request's view (ClassKey).
    private bool SameClass(BoundType a, BoundType b)
        => this.enumerateClasses is { } classes && ReferenceEquals(this.ClassKey(a, classes), this.ClassKey(b, classes));

    // A Contract premise is available when the Contract and each ancestor (the deduplicated transitive closure) are valid sources: its
    // declaration context and its published source state (Binding.SourceStates). W6: the meet of the states it read (W8); a failed or
    // unresolved context is Provisional. A failed source supplies no evidence, so neither read of it is the cause of an Error that the valid
    // facts give (SPEC 23.1.2). A Refuted source read as the proof's limit is a published, final fact, so the read is Complete
    // and a table that keeps its answer keeps the limit too (the class header's Not replayed; R7-C2c2 c2-5b2). An available answer, which has
    // no effect, is SourceStates' to keep (standingContracts).
    private bool AvailableContractPremise(BindingSymbol contract, out Completion completion)
    {
        completion = Completion.Complete;
        if (this.standingContracts.TryGetValue(contract, out var signal) && signal == this.invalidations)
        {
            return true;
        }

        var ancestors = contract.Contract?.Ancestors;
        for (var i = -1; i < (ancestors?.Count ?? 0); i++)
        {
            this.sourceReadSteps++;
            var source = i < 0 ? contract : ancestors![i];
            var error = this.ScopeReads.Error;
            this.ScopeReads.Error = null;
            var (state, read) = (ConstraintProof.Error, Completion.Provisional);
            if (!this.InvalidDeclarationContext(source.Declaration) && !UnresolvedTypeDeclarationContext(source.Declaration))
            {
                state = this.ReadSourceState(source, QuerySite.Nested, out read); // The solver answers inside the proof that asks it.
            }

            (error, this.ScopeReads.Error) = (this.ScopeReads.Error, error);
            completion = Meet(completion, read);
            if (state != ConstraintProof.Proven)
            {
                // R7-C3 C3-1b (F's C2 rulings 289-290; SPEC 8.3.1, 23.1.2): a Refuted source is an invalid declaration, read outside its
                // own check as a failed input: the proof's limit, on the cause SourceStates published (ReadVerdict joins none for
                // Refuted; an Error's it joins itself). The source's own checks are the failure's sites (ChecksOwnSite).
                if (state == ConstraintProof.Refuted)
                {
                    this.enumerateSited = true;
                    if (!this.ChecksOwnSite(source.Declaration))
                    {
                        this.ScopeReads.Limit ??= HirTables.Symbol((DeclarationContainerKoto)source.Declaration)!.SourceCause; // Published (RefutedCause).
                    }
                }
                else if (state == ConstraintProof.Error && error is not null && !this.ChecksOwnSite(source.Declaration))
                {
                    this.ScopeReads.Limit ??= error; // An answer that the valid facts leave open rests on the failed source.
                }

                return false;
            }
        }

        if (this.validationStep is not { } step || HirTables.State(step) != BindingState.Invalid)
        {
            this.standingContracts[contract] = this.invalidations; // A failed step's excuse ends with the step (DeclarationFailed).
        }

        return true;
    }

    // R7-C3 (F's C2 rulings 273, 282): a premise derived from a Failed premise is Failed: it is that premise, its origin clause, whose
    // state the origin's environment holds (FailedClauseRead), so its cause is the origin declaration's record. No state is copied.
    private PremiseFailure? DerivedFailure(ConstraintEnvironment environment, BoundConstraint fact)
    {
        if (this.premiseFailures == 0)
        {
            return null; // Nothing failed (the Failed state's census).
        }

        for (var row = environment.FirstRow(fact); row >= 0; row = environment.NextRow(row))
        {
            if (this.RefusedSupply(environment.DerivedFacts[row]) is { } failure)
            {
                return failure;
            }
        }

        return null;
    }

    // What a supply rests on whose clause its Contract's own view refuses (a failed premise, or one that forms a cycle: FailRecursive): it gives nothing.
    private PremiseFailure? RefusedSupply(in DerivedFact supply) => this.RefusedClause(supply.Origin);

    private PremiseFailure? RefusedClause(IsKoto? clause)
        => this.premiseFailures != 0 && clause is not null && HirTables.Constraint(clause) is { } origin ? this.FailedClauseRead(clause, origin) : null;

    // An availability read of the outermost walk: its Completion joins the walk's (the class header's Kept rows).
    private bool WalkAvailable(bool available, Completion completion)
    {
        this.enumerateCompletion = Meet(this.enumerateCompletion, completion);
        return available;
    }

    // W6: Complete when the fact is not in the environment or is direct; a derived fact stands where one of its supplies does: its clause is
    // not refused, its Contract is available and so is, in turn, the premise it comes from (one that the environment does not hold is what a
    // use proved). It is then the meet of every source it read (R7-M20's composite rule); one that does not stand is Provisional while a
    // supply that no clause's refusal ends was read (a Pending source may still supply it).
    // R7-C3 (F's C2 rulings 272-273, 276): the environment's one premise consult. A failed premise is no evidence, and the read is the
    // proof's limit (ScopeReads.Limit, its PremiseFailure; SPEC 23.1.2): an answer the valid facts leave open (Unknown) rests on it where
    // it is no longer combined (EndProof), and one they prove or refute holds or keeps its own record. The failure is published and
    // final, so the read is Complete; a table that keeps its answer keeps the limit (W6; the class header's Not replayed).
    private bool AvailableConstraintFact(ConstraintEnvironment environment, BoundConstraint fact, out Completion completion)
    {
        var asked = this.supplyPath.Count;
        var stands = this.StandingFact(environment, fact, asked, out completion);
        this.supplyPath.RemoveRange(asked, this.supplyPath.Count - asked);
        return stands;
    }

    private bool StandingFact(ConstraintEnvironment environment, BoundConstraint fact, int asked, out Completion completion)
    {
        completion = Completion.Complete;
        if (!environment.Facts.Contains(fact))
        {
            return false;
        }

        if (environment.IsFailed(fact))
        {
            this.ScopeReads.Limit ??= environment.FailedPremise;
            return false;
        }

        if (environment.DirectFacts.Contains(fact))
        {
            return true;
        }

        var (read, open) = (Completion.Complete, false);
        for (var row = environment.FirstRow(fact); row >= 0; row = environment.NextRow(row))
        {
            var supply = environment.DerivedFacts[row];
            if (this.RefusedSupply(supply) is { } failure)
            {
                this.ScopeReads.Limit ??= failure;
                continue;
            }

            open = true;
            var available = this.AvailableContractPremise(supply.Source, out var source);
            read = Meet(read, source);
            if (available && supply.From is { } from && environment.Facts.Contains(from))
            {
                available = this.supplyPath.IndexOf(from, asked) < 0; // each premise once in a read: rows can lead to one from many
                if (available)
                {
                    this.supplyPath.Add(from);
                    available = this.StandingFact(environment, from, asked, out source);
                    read = Meet(read, source);
                }
            }

            if (available)
            {
                completion = read;
                return true;
            }
        }

        completion = open ? Completion.Provisional : Completion.Complete;
        return false;
    }

    private void ExpandContractPremises()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is FunctionKoto or DeclarationContainerKoto or SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto })
            {
                this.ExpandScopeContractPremises(this.scopes[this.nodes[n]]);
            }
        }
    }

    // SPEC 8.3.2, 8.5.2: a question while clauses are being bound (ClausesOpen: a short name in one, FirstRows) reads what the clauses bound so far
    // supply, at any depth: each scope of the chain has the former's list for them, formed again only once a clause that can add to it is bound.
    private void SupplyOpenScopes(BindingScope scope)
    {
        for (var at = scope; at is not null; at = at.Parent)
        {
            if (at.Constraints is { } environment ? environment.SuppliedAt != (this.contractClauses, environment.DirectFacts.Count) : at.Owner is ContractKoto)
            {
                this.SupplyScope(at);
            }
        }
    }

    /// <summary>The rows of one scope's supply, past which its declaration has the limit's one record (SPEC 8.3.3 Limits).</summary>
    internal const int SupplyLimit = 1 << 16;

    // The one former of a scope's supply (SPEC 8.3.2: the premises of `T is C` hold wherever it does, those that they supply in turn among
    // them): in a Contract's own scope `Self is C` first (SPEC 8.7.3: inside a Contract, an inherited Self clause holds for its Self, as one
    // declared directly does; not in a view lent at it, whose pair of the Contract's specifications is compared: CollisionScope), then each Contract fact that the scope writes, then each one that a clause supplies, once, as the list grows, but for one
    // that only refused clauses give. No Contract supplies itself again (SPEC 8.3.3), so the list ends; before the Contracts are checked
    // (CheckRecursiveContracts) a supply that comes through its own Contract ends there. Formed for a question before every clause is bound
    // (SupplyOpenScopes), it goes on from there: a supply is one row. PLAN G651 a2 (C1, BU-161; IMPL 21.3.2): it forms the premises in a site
    // frame at the scope's owner where none is open (a caller's frame keeps them), so a Type past the limit formed there is refused at the owner.
    private void SupplyScope(BindingScope scope)
    {
        var (site, readings) = (this.OpenQuerySite(scope.Owner), this.BeginReadings());
        try
        {
            if (scope.Owner is ContractKoto contract && ReferenceEquals(this.scopes.GetValueOrDefault(contract), scope))
            {
                this.AddContractPremises(HirTables.Symbol(contract)!.Contract!, this.ContractSelfType(HirTables.Symbol(contract)!), scope, null, whole: true);
            }

            if (scope.Constraints is not { } environment)
            {
                return;
            }

            environment.SuppliedAt = (this.contractClauses, environment.DirectFacts.Count);
            foreach (var fact in environment.DirectFacts)
            {
                Supply(fact);
            }

            var supplies = environment.DerivedFacts;
            for (var row = 0; row < supplies.Count && supplies.Count <= SupplyLimit; row++)
            {
                if (!environment.DirectFacts.Contains(supplies[row].Fact) && First(row) && (this.contractsChecked || !Returns(row)))
                {
                    Supply(supplies[row].Fact);
                }
            }

            void Supply(BoundConstraint fact)
            {
                if (fact is { Kind: ConstraintKind.Contract, Contract.Contract: { } shape, Subject: { } subject })
                {
                    this.AddContractPremises(shape, subject, scope, fact, whole: environment.DirectFacts.Contains(fact) || IsFamilyPattern(subject));
                }
            }

            // Whether `row` is the first of its fact's that a clause gives, one not refused. An ancestor's (no clause) supplies nothing of its own:
            // it stands at the subject of a Contract that supplies all that it does (SPEC 8.3.2: its own and inherited Constraints).
            bool First(int row)
            {
                var first = environment.FirstRow(supplies[row].Fact);
                while (first >= 0 && (supplies[first].Origin is null || this.RefusedSupply(supplies[first]) is not null))
                {
                    first = environment.NextRow(first);
                }

                return first == row;
            }

            // Whether the supply of `row` comes through the Contract that it names. A premise's first row is before every row that it gives.
            bool Returns(int row)
            {
                var (at, returns) = (row, false);
                while (at >= 0 && !returns)
                {
                    returns = ReferenceEquals(supplies[at].Source.Declaration, supplies[row].Fact.Contract?.Declaration);
                    at = supplies[at].From is { } from && environment.FirstRow(from) is var first && first < at ? first : -1;
                }

                return returns;
            }
        }
        finally
        {
            this.EndReadings(readings);
            this.CloseQuerySite(site);
        }
    }

    // The whole list of a scope whose clauses are all bound (SupplyScope).
    private void ExpandScopeContractPremises(BindingScope scope)
    {
        this.SupplyScope(scope);
        if (scope.Constraints is { DerivedFacts.Count: > SupplyLimit } environment)
        {
            environment.MarkCut();

            // SPEC 8.3.3 Limits ("reported once ... at the declaration that reaches it"): it is the declaration's, whatever its uses read.
            this.RefuseProof(scope, BindingRequirement.AnalysisLimit);
            if (this.producing)
            {
                RefusalOf(scope, BindingRequirement.AnalysisLimit)!.Record();
            }
        }
    }

    // One step of a scope's supply: what `self is shape`, a fact of it (`from`), gives; null for a Contract's own `Self is C`. Past the first step
    // (`whole`: false) a conformance that leads to conformances alone is not listed (Derives): its reader finds it from `self is shape`.
    private void AddContractPremises(BoundContract shape, BoundType self, BindingScope scope, BoundConstraint? from, bool whole)
    {
        var environment = scope.Constraints ??= new();
        foreach (var (ancestor, declaration, premise, clause) in new ContractSupply(this, shape, self, scope))
        {
            if (premise is not null)
            {
                if (!whole && this.Derives(premise, self))
                {
                    environment.MarkUnlisted(this.Ties(premise));
                    continue;
                }

                this.AddConstraintFact(environment, premise, shape.Symbol, clause, from);
                continue;
            }

            if (!whole && ancestor >= 0 && !this.Tells(declaration.Symbol))
            {
                environment.MarkUnlisted(this.Ties(declaration.Symbol));
                continue;
            }

            if (ancestor >= 0)
            {
                var inherited = this.InternConstraint(new(ConstraintKind.Contract, self, contract: declaration.Symbol));
                this.AddConstraintFact(environment, inherited, shape.Symbol, from: from);
            }

            this.AddArithmeticPremises(declaration, self, environment, shape.Symbol, from);
        }
    }

    // SPEC 8.3.2: what a Contract premise `self is shape` supplies from its declarations, the one enumeration of it, in the order
    // AddContractPremises adds it: the Contract, then each ancestor of its declaration (Ancestor: -1, then the ancestor's index there) as
    // `self` and the shape make it (InstantiatedContract: the declaration's Self is `self`, the shape's arguments keep theirs; G180), each
    // first as itself (Premise null: its own facts, an ancestor's `self is A` and the arithmetic premises, AddContractPremises'), then each
    // of its clause constraints' supplied part (RolePart: its input conditions and implementation requirements) as `self`, `scope` and that reference
    // make it (ContractConstraint, not normalized), evaluated when reached. Its readers: AddContractPremises, the derived conformances' (Derived.cs),
    // HandedSupply, Supplied, SuppliesIdentity and AddClauseParts. The last two do not ask whether a clause failed.
    private ref struct ContractSupply(Binding binding, BoundContract shape, BoundType self, BindingScope scope)
    {
        private int ancestor = -1;
        private int next; // The declaration's next item: 0 the declaration itself, i + 1 its clause i.

        // Clause: the clause Premise instantiates (its origin, a premise of the declaration's environment; R7-C3, ruling 282).
        public (int Ancestor, BoundContract Declaration, BoundConstraint? Premise, IsKoto? Clause) Current { get; private set; }

        // The shape's declaration, whose ancestors are written in its own terms.
        private readonly BoundContract Origin => HirTables.Symbol(shape.Symbol.Declaration)?.Contract ?? shape;

        public readonly ContractSupply GetEnumerator() => this;

        public bool MoveNext()
        {
            for (; this.ancestor < this.Origin.Ancestors.Count; (this.ancestor, this.next) = (this.ancestor + 1, 0))
            {
                if (this.next == 0)
                {
                    var instantiated = this.ancestor < 0 ? shape : binding.InstantiatedContract(this.Origin.Ancestors[this.ancestor], scope, self, normalize: false, shape.Symbol).Contract!;
                    (this.next, this.Current) = (1, (this.ancestor, instantiated, null, null));
                    return true;
                }

                var declaration = this.Current.Declaration;
                for (; this.next <= declaration.ClauseStorage.Count; this.next++)
                {
                    if (declaration.ClauseStorage[this.next - 1] is { } clause && HirTables.Constraint(clause) is { } constraint &&
                        binding.RolePart(clause, constraint, RoleColumn.Supplied) is { } supplied)
                    {
                        this.Current = (this.ancestor, declaration, binding.ContractConstraint(binding.FreshFamilies(supplied, self), scope, self, false, declaration.Symbol), clause);
                        this.next++;
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
