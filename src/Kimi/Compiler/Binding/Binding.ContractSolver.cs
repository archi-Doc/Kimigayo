// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// ContractSolver (DECISIONS BU-29, R7-C2a, Q-1666): the premises of a scope (SPEC 8.3): the list of all that they supply (ExpandContractPremises, its one
// former), whether a fact of it stands (AvailableConstraintFact), what it says for a proposition and against it (Supply), and of one subject (FirstRows).
//
// The list (SPEC 8.3.2: what `T is C` supplies holds wherever it does, at any depth).
// - A scope's environment (ConstraintEnvironment) holds its written facts (DirectFacts) and a row for each fact that a Contract premise gives (DerivedFacts:
//   the Fact; From, the premise that gives it; Origin, the clause that states it, none for an ancestor or an arithmetic premise): what ContractSupply
//   enumerates for each Contract premise of the scope, one that a row supplies included, until no premise is new. In a Contract's own scope `Self is C` is
//   the first premise. An enclosing scope's list is read where it stands: a view is the chain of its scopes.
// - It is a function of the written premises: no use adds to it, and neither the order of clauses nor of checks changes it (SPEC 8.3.3). It is finite, for no
//   Contract supplies itself (Binding.Contracts.Recursion); PremiseLimit bounds it at one place.
// - A row is evidence where its clause is not refused, its Contract is available (AvailableContractPremise: published source states, BU-59) and so is the premise
//   that gives it, up to a written one. This is asked per fact and lazily, so the list is formed once and a failure met later ends all that rests on it.
// - One step is a reader's own question: what a scope states or takes from a premise directly is ConstraintEnvironment.Obtains.
//
// The look-up.
// - Supply is the one entrance for a proposition: evidence for it (Positive) and for its negation (Negative). An atom is answered by the rows of its subject
//   (RowStates); a fact that files no row (UnfiledFacts: a connective, an unresolved one) is read fact by fact; an identity by the view's classes.
//   Refinement reads the available rows (SPEC 8.3.1: only evidence proves).
// - FirstRows gives the rows of a subject: the view's facts of each row kind (RowKinds) on the subject, on its class (ClassKey, SPEC 8.2.3) and, where the view
//   holds a family's pattern, on each projection that it may be written as (AddSpellings; FactAt instantiates the pattern, SPEC 8.5.3), as written and,
//   where its reading can differ, as the view reads it (Reading); and a Contract's own Self. A Contract row carries its Contract, a leaf row (a Callable fact,
//   a negated atom) its proposition; each carries whether it is available and its Source: the fact as its environment holds it (Raw) and the scope that states
//   it (Stated).
// - Readers: Supply; PremiseRefinesDeclaration (a question that names a declaration and no reference: an index, an operator, a recursive Contract); the
//   candidate readers' PremiseRows, which read every row (a look-up is not a proof: the use is judged), one per Contract; the Callable premises
//   (TryCallable, SelectValueCall, AvailableCallableEffects, AvailableEffectBounds); retention's HandedSignatures.
// - Order: innermost scope first; in one environment a fact on the subject as written before a class mate's or a reading's, then Binding.TypeIdentity's Order of
//   the facts' subjects (ViewIndex.Add); the subject's rows before its class key's. A row met again keeps the first available one's Source (AddPremiseRow), so it
//   depends on no order of facts, clauses or checks. A Contract row's Source decides whether a name's own Constraint is all that gives it (StatedByHolder), and is
//   the editor's evidence (AvailableEffectBounds); a leaf row's is its own fact's, whose bound list (SPEC 8.11.4) is the union over the fact's Statements in that environment.
// - A look-up calls no judgment while its entry or its rows are open. What it demands, it demands while it prepares its view (ClassesOf, IndexNormalized), what a
//   reading asks (FormReading) being a request over its own view that reads that view's written facts and keys alone, and while it compares what it found (AddRows),
//   where the one question is what a pair layer is (IdentityClasses.Target). A request entered from the rows or from a closure validator's read is
//   InternalInvariant, and so is a preparation that moves its own view. The caller of Reading holds its view's serial: a loop that writes
//   the chain only through Reading passes its last observation and a formation takes it again; a loop with other writes takes one per fact.
// - Prohibitions: no judgment, lookup, normalization or inference rule here but the request boundary's normalization of a fact, which only Reading calls (J1's
//   canonical reading of a fact, the owner's O-1029 (A)), and of a leaf row's atom (RowStates: as the proposition's intake reads it, NormalizeProofConstraint);
//   no mode or bool parameter; no answer kept across requests but a Complete reading, the kept rows and a Complete index (all below).
//
// The view and its index (DECISIONS R7-C2e1, R7-C2e2-1, R7-C2e2-2). ViewOf names the state of a scope's chain: the serial changes when an environment's
// Version, a scope's LinkVersion or the parent's serial does (each counted at its writer). Reading is the one caller of the request
// boundary's normalization of a fact (NormalizeProofConstraint): in the capability phase, with normalizingAssociated empty, it keeps
// the reading per (view scope, fact) under the serial taken before the formation (the caller's, above), for
// one publication of the source states (forgotten at the next one's start, ForgetKeptTables; emptied by ResetCapabilities), when its
// derivation is Complete. Any other request forms its readings itself.
// - Completion (C1 §5's, without Resource): each function of the normalization gives its answer with one; its zero is
//   Provisional, a composite rule's answer is the meet of its parts', and only these members give Complete (W1-W8;
//   ArchitectureRulesTest): NormalizeProofConstraint (W1); ClassForm (as MemberOf: Complete without an identity
//   premise in the view, else the view's table's W7; a re-entered build answers the Type itself, Provisional, and keeps nothing; forms
//   are kept by their table alone);
//   ContractType, ContractPart, ContractTypeCore, ContractLength, SubstituteContractReference, InstantiatedType,
//   InstantiatedContract and the ContractConstraint overload taking a `ref Completion`, each meeting its parts' into it (W4);
//   ProjectionSpecification, ResolveAssociated(receiver), BuiltinArithmeticOutput's and FixedArrayIteratorType's gates (W5);
//   AvailableConstraintFact and AvailableContractPremise (W6: the meet of every source state read; a failed or unresolved
//   declaration context Provisional; a failed premise and a Refuted source read as the proof's limit Complete, its table keeping the
//   limit, Not replayed below); the identity classes' Completion (W7); ReadSourceState (W8, SourceStates': a published Proven or Refuted); and
//   an outermost look-up, FirstRows' (the meet of its availability reads, which admits its rows). Provisional is a
//   conservative superset of C1's: the derivation took a route not shown final in the publication (a source read Pending or in
//   Error; a projection route past its gate; the batched route; a Callable fact; StoredType's null). Complete is final within one
//   publication of the source states (SourceStates resets them at each), so every table kept here lives one publication.
// - Within a member an unthreaded call counts as Complete, so a member calls only these besides the members above, each pure or
//   final in the capability phase; each change to a member is reviewed against this list: the view's reads (HasTypeIdentity,
//   EnclosingContractSelf, a chain environment's sets), NegateConstraint, InternConstraint, interning and Type rewriting
//   (TyCtxt.Rebuild, Intern, HeldContext, HeldType, InterpolationBound, WithContext, RentTypes, StoredType and SubstituteType where
//   they return a Type), the static gates (KimiLibraryCatalog.IsArithmeticContract, WitnessGroup), SubstituteStoredOrigins (declared
//   Origins), ConformancesTo (final after the InheritedConformances query, Binding.cs's
//   RegisterInheritedConformances), and the PrepareTypeStorage memo (per storageVersion); MemberOf (ContractTypeCore meets its Completion, the
//   table's), SelectedBindings (declarations, the table and the held agreements, O-639 (e) A1c, and the built-in head rows, static,
//   O-639 (e) A3; an unfinished or refused instance, a held agreement or a row's unread witness is its `pending`, the row's through
//   BuiltinBinding's `pending`, met as Provisional),
//   AssociatedInPath and OperandContexts (pure reads).
// - The judges' answers and their MemberOf reads (ProveConformance, RequestCapability, JudgeConstraintAtom; a read may rest
//   on a Provisional identity table, W6, W7) reach their callers unthreaded, as Complete; the Completion of the look-up decides
//   only what is kept here. No judgment answer carries Completion (R7-C2e2 e2-3b): the kept judgment answers are the capability
//   results, which live one epoch (BU-59's staging judges a work that read a Pending state again next round), and the paths' verdicts
//   (IsVerified, Invalid), which keep only decided verdicts and rest on published states that a later publication changes only
//   through a declaration failure, the failure's own record (Inputs outside the key, below). No Provisional table is known to grow
//   after the read within a publication.
//
// Closure(view): a view's index of its facts by kind and subject is one table, an entry per view scope, formed at the view's serial and rebuilt in place when the
// serial moves, its buckets by (chain scope, kind, SubjectKey), the key that every filer and every reader takes: an entry is a candidate, and its reader confirms it.
// - Rows: a kind has a row when a reader reads it by subject: each row kind (RowKinds), TypeIdentity (ValidateAssociatedOverlapAgreement,
//   DisjointConformanceFacts) and Semantics (DisjointConformanceFacts). A row kind's row holds each fact as written, under its atom's subject and its class key in
//   the view (the forming request's classes, which are the view's), and, where its reading can differ from it, each fact as the view reads it (Reading) too. The
//   TypeIdentity and Semantics rows hold each fact as written under its written subject alone, in its environment's order, with no class key and no reading: a
//   bucket of theirs holds the facts of one written subject key, so a reader that pairs by bucket pairs no other subject's fact.
// - Kept: an entry is Kept when its content is Complete: written facts in every phase (a function of the chain's environments, which
//   the serial counts), their class keys when the view has no identity premise or its identity table is Final (W7, the rule the kept
//   rows ask: a table that is not is rebuilt per read), readings where KeptRegion kept them (the one rule), so an entry whose keys
//   are not final or whose preparation formed a reading that was not kept stays owned by its outermost request and goes when that
//   returns. A Kept entry lasts its publication (forgotten in place at the next one's start, ForgetKeptTables; emptied by ClearClosure
//   in ResetCapabilities) and spares a later outermost request its preparation;
//   its readings are read only in KeptRegion, so outside it an outermost request forms its own (R7-M20) and the entry again. A
//   nested demand reads an entry's written facts and their keys alone (the leaf rule), so it reads any entry.
// - Readers: a request (FirstRows) and a closure validator's read (BeginClosureRead to EndClosureRead), which is
//   outside any request and reads the TypeIdentity and Semantics rows. Whoever holds an entry starts no request, since a request's
//   return drops the entries it does not keep: a request entered from a look-up or from a validator's read is InternalInvariant, so a
//   validator takes what it needs from the entry before it judges. An entry a validator's read forms is the read's: formed outside a
//   request, its row kinds' rows have no class key and no reading, so no request may read it, and it goes back to the pool when the
//   read ends. A Kept entry serves a read as it is.
// - Retained memory is the pool's high water: an entry keeps the largest buckets and lists any view gave it, flat across warm
//   rebinds. The readings stay (the owner's O-1029 (A)). A view whose identity table is not
//   Final has its entry formed per request: an identity premise read Provisional (W6: a supplied fact not found available, even
//   when every source it read was final; a failed or unresolved source context), or a class W7's finality rule leaves open (an
//   Origin "no" while a declaration it read is not complete or the premise environment cannot be rented).
//
// Kept rows (DECISIONS R7-C2a1, the owner's O-206 (a)), a column of the view's Kept entry in Closure(view) (ViewIndex.Rows).
// - What and key: the rows of each subject that an outermost request looked up, in the entry of its view scope at the entry's serial, with the first proof limit
//   the look-up wrote (W6, Not replayed below). Rows are kept only in a Kept entry (both need final keys and every reading kept), so a row lives no longer
//   than its entry.
// - Where: the kept region (KeptRegion, R7-M20's rule, which Reading asks and, for the keeper, FirstRows,
//   ReadKept and PrepareRows ask), an outermost request, a preparation that formed no reading, final keys (no identity premise, or a Final
//   identity table), and a Complete look-up: every availability read it made was Complete (W6, W8). Nested demands never read or fill
//   the rows. A row looked up inside a publication round from a source still Pending is Provisional and is not kept: the source may settle within the round.
// - Lifetime: the entry's, the publication, in the capability phase (KeepsAcrossRequests, the one phase fact); before it one
//   outermost request (a Contract's clauses are still being bound).
// - Inputs outside the key, and what covers a change to each inside a publication: Contract clause storage
//   (ContractSupply): bound before the phase, none. An environment's fact sets and its Invalid: the serial. A published source state:
//   a Complete look-up read only Proven or Refuted ones, final in the publication. A Contract's declaration context (and an ancestor's
//   or an enclosing declaration's), which validations fail between publications (ValidateConstraintEnvironments after the phase's
//   first publication; ValidateCopyDeclarations, ValidateApiAccess, ValidateBaseDeclarations and ValidateProperties before the
//   after-bodies one; the declarations' own judgments after it): a valid context only fails, and (i) the
//   failure's own record rejects the program, so an answer kept across it differs only in a rejected program's dependent records
//   (Q13, record selection); (ii) where the failed Contract is named by an environment, that environment goes Invalid, another
//   serial (not shown for an ancestor's or an enclosing declaration's failure: (i) carries the argument). The same holds for every
//   table kept for the publication (readings, entries, identity tables).
// - Not replayed: a kept answer skips the look-up's per-check effects, which a capability result replays from its payload. A Complete
//   look-up read only Proven or Refuted states and valid contexts, and its one other effect, the proof's limit (W6: a failed premise
//   or a Refuted source read, each published and final), is replayed (DECISIONS R7-M122): the kept rows hold the first
//   limit their look-up wrote (SetAsideLimit), and a read of them joins it as the look-up did (ScopeReads.Limit ??= it), as a read of a
//   memoized identity table joins its build's (ClassesOf, W7). What a look-up writes at the asker's site alone (a Type that the height limit refuses, W4; a read
//   of a Refuted source) makes its rows the asking scope's, also over a view that it shares (Stating, KeepRows).
//   So two are left, both records only (Q13): a read outside every proof scope opens and closes its own frame (ReadSourceState at
//   proofNesting 0), and a context failed after the look-up would have been consulted (SPEC 23.1.2), the dependent record of (i) above.
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    /// <summary>The premises that hold in one scope, those that its enclosing scopes hold among them, past which its declaration is refused (SPEC 8.3.3 Limits).</summary>
    internal const int PremiseLimit = 1 << 17;

    // The kinds whose constraints give a row, the one list that the index and the look-up read (RowAtom; each kind its own row
    // of Closure(view), a fact in its own kind's: ViewIndex.Add): Contract, each kind with a reader of its own, a leaf kind
    // (Callable), and Not, every negated atom, filed by its atom's subject (one row per meaning, which
    // the look-up reads and no validator). A later kind with a reader joins the list here alone.
    private static readonly ConstraintKind[] RowKinds = [ConstraintKind.Contract, ConstraintKind.Callable, ConstraintKind.Not, ConstraintKind.Error]; // Error: an unbound clause's failed fact (R7-C3)

    // The closure's kept readings (Reading), emptied at each publication's start in the capability phase (ForgetKeptTables) and each
    // pass (ResetCapabilities), capacity kept.
    private readonly Dictionary<(BindingScope View, BoundConstraint Fact), (int Serial, BoundConstraint Reading)> readings = new();

    private readonly List<BoundConstraint> premisePath = new(); // the premises that an availability read asks (AvailableConstraintFact)
    private int readingFormations;
    private int readingStores;
    private bool readingForms; // a reading is being formed (FormReading), so a request asked now is nested

    // The premises a request reads: the scope its consumer holds. A source's state and its check under way stay on the source
    // (SourceStates, BU-59).
    internal readonly record struct EvidenceView(BindingScope Premises);

    // A subject's kept rows (ViewIndex.Rows): the rows, the first proof limit their look-up wrote, and whether that was sited (KeepRows): then
    // they answer the scope that asked alone.
    internal readonly record struct KeptRows(List<PremiseRow> Rows, ICheckCause? Limit, bool Sited);

    // One of FirstRows' rows: a Contract the premises supply for the subject (Symbol), or the proposition of another kind they
    // supply for it (Clause, a leaf row: Symbol is null), and whether its derivation is available (the strongest of its
    // derivations'). Raw and Stated are its Source (the class header's Outputs and Invariants). Alias is the candidate readers'
    // column, formed by PremiseRows alone: another spelling of a published row. Internal as ViewIndex is (a pass part's entries hold
    // their kept rows, ViewIndex.Rows).
    internal readonly record struct PremiseRow(BindingSymbol? Symbol, bool Available)
    {
        internal bool Alias { get; init; }

        internal BoundConstraint? Clause { get; init; }

        internal BoundConstraint? Raw { get; init; }

        internal BindingScope? Stated { get; init; }
    }

    // A fact that a look-up found under a key (`Raw` as `Scope` holds it, `Fact` as the entry reads it, then as it states `Type`, null where it does not); without a
    // scope, a Contract's own Self.
    private readonly record struct FoundFact(BoundType Type, BindingScope? Scope, BoundConstraint? Raw, BoundConstraint? Fact);

    // Supply's answer: whether the valid premises supply the proposition (Positive) and its negation (Negative).
    private readonly struct Evidence
    {
        internal bool Positive { get; init; }

        internal bool Negative { get; init; }

        // Both is contradictory evidence (SPEC 8.3.2). SPEC 10.1: in a selection's view it may be of two Types, so it leaves the answer Unknown; what one Type's
        // premises contradict, the proposition's own proof reads (ProveProposition) and the selected candidate owes.
        internal ConstraintProof Verdict(BindingScope scope) => this.Positive
            ? !this.Negative ? ConstraintProof.Proven : scope.ReadsNoOrigin ? ConstraintProof.Unknown : ConstraintProof.Error
            : this.Negative ? ConstraintProof.Refuted : ConstraintProof.Unknown;
    }

    // C1 §5: whether an answer rests only on what is final in the pass (Complete) or not (Provisional, the zero). Internal as
    // IdentityRow is.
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

    // The one key that a fact is filed under by its subject and asked for: a projection's chain, the associated Types from the last to the first, with the
    // form of its first subject; any other Type itself; with `classes`, the Type as its class's key, and so what each projection stands on, where that key is
    // no more projections long: a class may name a constructed Type by a projection of itself (`W<T>.(C).E is W<T>`), and no way down leads through that. It
    // holds no Contract argument and no Origin of a projection, so a projection meets itself by another name of an argument (SPEC 8.2.3) and a family's
    // pattern its applications (8.5.3): too wide, never too narrow. Who reads under a key confirms the fact (FactAt, SameClass; the readers of a pair of
    // facts by their subjects).
    private (int Chain, BoundType Type) SubjectKey(BoundType type, IdentityClasses? classes = null)
    {
        var (chain, at) = (0, classes is null ? type : this.ClassKey(type, classes));
        while (at.Kind == BoundTypeKind.AssociatedProjection)
        {
            (chain, at) = (HashCode.Combine(chain, at.Symbol), at.Components[0]);
            if (classes is not null && this.ClassKey(at, classes) is var named && ProjectionDepth(named) <= ProjectionDepth(at))
            {
                at = named;
            }
        }

        return (chain, chain == 0 ? at : this.types.Erase(at));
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

    // The kept tables' one phase fact: whether a table may outlive an outermost request. The capability phase (ProofsAnswer,
    // raised once per pass after every Contract clause is bound) keeps readings, entries with their rows, identity tables and head
    // depths for one publication of the source states: PublishSourceStates asks this fact and forgets them in place at each
    // publication's start (ForgetKeptTables). Before the phase, and in a Container declaration's header that binds after it, no reading,
    // row or head depth outlives an outermost request (the class header's Kept rows); what else was kept before it (a Kept entry's written facts and keys, a Complete identity table)
    // the phase's first publication forgets.
    private bool KeepsAcrossRequests => this.ProofsAnswer;

    // R7-M20's kept region, the one rule every kept table asks (Reading's readings, ReadKept's rows): a table may outlive the
    // request, and no associated normalization is under way (its context is in no key; a ClassForm starts no request, R7-C2c2 c2-4b).
    private bool KeptRegion => this.KeepsAcrossRequests && this.normalizingAssociated.Count == 0;

    // The reading of `fact` in the view `scope` denotes (the class header's closure). `serial` is the view's serial as the caller last
    // took it (null: not taken). Only a formation can write the chain, so a caller whose loop makes no other write takes it once: a
    // formation leaves the serial it took after itself, or null where it took none. What a kept one's
    // formation read goes to no asker's proof, the first one's as little as a later one's: none hangs on who asked first.
    private BoundConstraint Reading(BoundConstraint fact, BindingScope scope, ref int? serial)
    {
        if (!this.KeptRegion)
        {
            serial = null;
            return this.FormReading(fact, scope, out _);
        }

        var before = serial ??= SerialOf(scope);
        var key = (scope, fact);
        if (this.readings.TryGetValue(key, out var kept) && kept.Serial == before)
        {
            return kept.Reading;
        }

        var reads = this.ScopeReads;
        var reading = this.FormReading(fact, scope, out var completion);
        serial = SerialOf(scope);
        if (completion == Completion.Complete && serial == before)
        {
            this.readings[key] = (before, reading);
            this.readingStores++;
            this.ScopeReads = reads;
        }

        return reading;
    }

    // A request asked while a reading is formed is nested: it reads written facts alone and no kept rows, so a reading is one for all who ask.
    private BoundConstraint FormReading(BoundConstraint fact, BindingScope scope, out Completion completion)
    {
        var outer = this.readingForms;
        this.readingForms = true;
        this.readingFormations++;
        try
        {
            return this.NormalizeProofConstraint(fact, scope, out completion);
        }
        finally
        {
            this.readingForms = outer;
        }
    }

    // SPEC 8.3.2: the one entrance to what the premises of `scope` supply, for the proposition and for its negation. An atom's evidence is the rows of
    // its subject (FirstRows): a Contract row answers an atom that its Contract is or refines, a leaf row the atom that it states (SPEC 8.3.2: a clause at every
    // depth, whatever its spelling). What files no row is read fact by fact (UnfiledFacts), as written and, where its reading can differ (ReadingCanDiffer),
    // as the view reads it; an identity is the classes' and so is an identical pair here. Its callers: the judge (ProveProposition; ProveConformance and the
    // capability judges, whose own evidence stands beside it), AddEvidenceRows, AlternativeRows, a parameter's iteration, and retention's CopyPart. A
    // Contract atom unproven at a Limited reading is refused (ReadIdentityLimit: AnalysisLimit, SPEC 8.3.3).
    private Evidence Supply(BoundConstraint proposition, BindingScope scope)
    {
        var negation = this.NegateConstraint(proposition);
        var (positive, negative) = (OneType(proposition) || this.HoldsPremise(proposition, scope), OneType(negation) || this.HoldsPremise(negation, scope));
        var typeIdentity = HasTypeIdentity(scope);
        int? serial = null; // The loop writes nothing but through Reading.
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            for (var i = 0; ReadingCanDiffer(environment.ReadsView, typeIdentity) && i < environment.UnfiledFacts.Count; i++)
            {
                // The consult follows the relevance test (F's C2 ruling 273): only a fact read as the proposition or its negation.
                var fact = environment.UnfiledFacts[i];
                var reading = this.Reading(fact, scope, ref serial);
                var (states, refutes) = (this.SameProofPremise(reading, proposition), this.SameProofPremise(reading, negation));
                if ((states || refutes) && this.AvailableConstraintFact(environment, fact, out _))
                {
                    positive |= states;
                    negative |= refutes;
                }
            }
        }

        // Every atom's negation files a row, and no conjunction, disjunction or Unresolved proposition's (RowAtom).
        var denied = proposition.Kind == ConstraintKind.Not;
        if (RowAtom(denied ? proposition : negation) is { Subject: { } subject } atom)
        {
            var start = this.premiseRows.Count;
            var classes = this.FirstRows(subject, scope);
            var (stated, refused, missed) = (false, false, default(PremiseRow?));
            for (var i = start; !(stated && refused) && i < this.premiseRows.Count; i++)
            {
                var row = this.premiseRows[i];
                if ((row.Available || this.judgedPart is not null) && this.RowStates(row, atom, scope, classes))
                {
                    var refutes = row.Clause?.Kind == ConstraintKind.Not;
                    (stated, refused) = (stated || (row.Available && !refutes), refused || (row.Available && refutes));
                    missed ??= row.Available || refutes ? null : row;
                }
            }

            this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
            if (!stated && atom.Kind == ConstraintKind.Contract && !this.readingForms)
            {
                this.ReadIdentityLimit(null, scope, classes);
                this.DropOwnFailure(missed);
            }

            (positive, negative) = (positive || (denied ? refused : stated), negative || (denied ? stated : refused));
        }

        return new() { Positive = positive, Negative = negative };

        // SPEC 8.2.3: an identity that the view's classes state, in whose form its sides are written (no identity is an unfiled fact).
        static bool OneType(BoundConstraint fact) => fact is { Kind: ConstraintKind.TypeIdentity, Subject: { } type } && ReferenceEquals(type, fact.RequiredType);
    }

    // SPEC 23.1.2: what an unproven proposition has read so far of a failed premise of a declaration that the judged part stands in is no input of
    // it: a premise that speaks to it is read at the judge's exit (SpokenVerdict); what the evidence asks keeps its own. `missed`, a premise that states
    // it and does not stand, is one: it rests on what refused that premise.
    private void DropOwnFailure(PremiseRow? missed)
    {
        if (this.proofNesting != 1 || this.ScopeReads.Limit is not PremiseFailure { Use: { } failing } || this.judgedPart is not { } part || !IsWithin(part, failing))
        {
            return;
        }

        this.ScopeReads.Limit = null;
        if (missed is { Raw: { } raw, Stated.Constraints: { } environment, Symbol: var contract })
        {
            _ = this.AvailableConstraintFact(environment, raw, out _) && contract is not null && this.AvailableContractPremise(contract, environment.Own, out _);
        }
    }

    // Whether a scope of the view's chain holds `fact`, available, as it is written.
    private bool HoldsPremise(BoundConstraint fact, BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is { } environment && this.AvailableConstraintFact(environment, fact, out _))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a row of the atom's subject speaks of `atom`, for it or, a negation's, against it. A Contract row: its Contract is the atom's or a refinement of it
    // (SPEC 8.3.2). Two references are one Contract where the request's classes make their Types one Type (SPEC 8.2.3, 8.3.1: `Two<T.A, T.B>` is
    // `Two<T.A, T.A>` under `T.A is T.B`), by the identity judge as FormAliases asks it (IdentityClasses.Same): the atom is J1's form and a row is as
    // its supply writes it (ContractTypeCore: no identity step), so they meet in the classes, never by reference (R7-C2c3 P4). Outside the class domain
    // no table is the request's, and the same judge answers in the view of `scope` (IdentityProven): two references that differ in Origins alone, each pair
    // proven equal. No judge is asked where a row is a refinement by itself. A leaf row (a Callable one, a negation's; R7-C2c2 c2-3b, c2-5b): its atom,
    // re-subjected to the atom's subject, whose rows matched it, and read as the proposition's intake reads it (NormalizeProofConstraint: each Type and
    // the Contract reference's arguments in their class's form, a Callable signature as the Callable selection reads it), is the atom (SameProofPremise).
    private bool RowStates(PremiseRow row, BoundConstraint atom, BindingScope scope, IdentityClasses? classes)
    {
        if (row.Symbol is { } contract)
        {
            return atom.Contract is { } asked && (IsRefinement(contract, asked) || (HasArguments(asked) && ReferenceEquals(contract.Declaration, asked.Declaration) &&
                (classes?.Same(contract.Type!, asked.Type!) ?? this.IdentityProven(contract.Type!, asked.Type!, scope, out _))));
        }

        return RowAtom(row.Clause!) is { } clause && clause.Kind == atom.Kind && clause.Mask == atom.Mask &&
            this.NormalizeProofConstraint(this.InternConstraint(new(clause.Kind, atom.Subject, clause.RequiredType, clause.Contract, clause.Mask)), scope, out _) is var read &&
            (this.SameProofPremise(read, atom) || (scope.ReadsNoOrigin && read.Contract is { } x && atom.Contract is { } y && HasArguments(y) &&
                ReferenceEquals(x.Declaration, y.Declaration) && this.IdentityProven(x.Type!, y.Type!, scope, out _)));
    }

    // R7-C3 (F's C2 ruling 278; SPEC 8.3.2 "evidence for both polarities ... is contradictory evidence", 8.2.3 "never again at uses"):
    // the one rule at the judge's exit (ProveProposition) for a normalized proposition and the verdict of its valid
    // facts. A Failed premise of the view speaks to the proposition it would decide: read in the view, the proposition or its negation
    // (its polarity); an identity premise of the same subject (identical through the classes, a constructed Type included), which
    // would decide every proposition about it; or an admitted-set premise on the binder of a pair layer of the subject (SPEC 8.3.4,
    // F's C2 ruling 281: `s is obj` decides `s/A`). The last two give no verdict of their own. Unless the valid facts give the verdict
    // the speaking premises give, the answer is Error resting on the declaration's record, and so is an Error that rests on nothing yet; where
    // none speaks, the valid facts decide. It answers the verdict at once while nothing failed (premiseFailures, the Failed state's census).
    private ConstraintProof SpokenVerdict(BoundConstraint proposition, BindingScope scope, ConstraintProof verdict)
    {
        if (this.premiseFailures == 0 || (verdict == ConstraintProof.Error && this.ScopeReads.Error is not null))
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

            foreach (var fact in environment.FailedPremises ?? [])
            {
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
        return failure is null || (verdict == spoken && verdict != ConstraintProof.Error) ? verdict : this.JoinOrSettle(ConstraintProof.Error, failure, null);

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

    // A row joins the look-up's: one row per Contract reference, and per proposition and stating scope for a leaf row. A row
    // derived again keeps the strongest availability with that derivation's Source, the earlier derivation's where they are equal
    // (the class header's Order).
    private void AddPremiseRow(PremiseRow row)
    {
        ref var at = ref CollectionsMarshal.GetValueRefOrAddDefault(this.premiseRowsAt, row.Symbol is { } contract ? (contract, null, null) : (null, row.Clause, row.Stated), out var met);
        if (!met)
        {
            at = this.premiseRows.Count;
            this.premiseRows.Add(row);
        }
        else if (row.Available && !this.premiseRows[at].Available)
        {
            this.premiseRows[at] = row;
        }
    }

    // The facts that the view's entry holds under `key`, for `type`, appended to foundFacts: a Contract's own Self first, then those of the chain, innermost
    // scope first. A nested demand reads the written facts and their keys alone (the leaf rule), so an entry that an outermost request prepared serves it too.
    private void FindFacts(BoundType type, (int Chain, BoundType Type) key, EvidenceView view, ViewIndex index)
    {
        if (IsContractSelf(type) && type.Symbol!.SelfOf is not null)
        {
            this.foundFacts.Add(new(type, null, null, null));
        }

        for (var current = view.Premises; current is not null; current = current.Parent)
        {
            if (current.Constraints is null)
            {
                continue;
            }

            foreach (var kind in RowKinds)
            {
                foreach (var (raw, fact) in CollectionsMarshal.AsSpan(index.Buckets.GetValueOrDefault((current, kind, key.Chain, key.Type))))
                {
                    if (!this.readingForms || ReferenceEquals(raw, fact))
                    {
                        this.foundFacts.Add(new(type, current, raw, fact));
                    }
                }
            }
        }
    }

    // The rows of `subject`, appended to premiseRows, each once (AddPremiseRow), by every way in which the view's entry holds them: under its own key, under its
    // class's (`key`), and as each projection that it may be written as, a fact of a family's pattern being filed by its form and by no class (AddSpellings). Each
    // is a fact that states the Type (FactAt), or whose atom's subject is of its class, and a row with its Source: a Contract fact its Contract's, a fact of
    // another row kind (RowKinds: a leaf kind's, a negation's) a leaf row. The comparison may ask what a pair layer is, a request of its own
    // (IdentityClasses.Target), so it stands between the walk of the entry and the rows: neither is open while it runs.
    private void AddRows(BoundType subject, BoundType key, EvidenceView view, ViewIndex index)
    {
        var start = this.foundFacts.Count;
        var own = this.SubjectKey(subject);
        this.FindFacts(subject, own, view, index);
        if (this.enumerateClasses is { } classes && this.SubjectKey(subject, classes) is var named && (named != own || !ReferenceEquals(key, subject)))
        {
            this.FindFacts(key, named, view, index);
        }

        if (index.Patterns)
        {
            var spellings = this.enumerateSpellings.Count;
            this.AddSpellings(subject, this.enumerateSpellings);
            for (var i = spellings; i < this.enumerateSpellings.Count; i++)
            {
                if (this.enumerateSpellings[i] is { Kind: BoundTypeKind.AssociatedProjection } spelling)
                {
                    this.FindFacts(spelling, this.SubjectKey(spelling), view, index);
                }
            }

            this.enumerateSpellings.RemoveRange(spellings, this.enumerateSpellings.Count - spellings);
        }

        var end = this.foundFacts.Count;
        for (var i = start; i < end; i++)
        {
            // A row kind's bucket holds facts with a row atom alone (IndexWritten, IndexNormalized).
            if (this.foundFacts[i] is { Fact: { } fact, Type: var type } found)
            {
                this.foundFacts[i] = found with { Fact = this.FactAt(fact, type) ?? (this.SameClass(RowAtom(fact)!.Subject!, type) ? fact : null) };
            }
        }

        this.enumerateWalking++; // No request starts while rows are added (RowsRequest).
        for (var i = start; i < end; i++)
        {
            this.AddFactRow(this.foundFacts[i]);
        }

        this.enumerateWalking--;
        this.foundFacts.RemoveRange(start, end - start);
        this.premiseRowsAt.Clear();
    }

    // The row of what FindFacts found and the comparison left: a Contract's own Self, or `Fact` as it states the Type; none where it does not.
    private void AddFactRow(FoundFact found)
    {
        if (found.Scope is not { } scope)
        {
            var self = found.Type.Symbol!.SelfOf!;
            this.AddPremiseRow(new(self, this.WalkAvailable(this.AvailableContractPremise(self, self, out var selfRead), selfRead)));
        }
        else if (found.Fact is { } stated)
        {
            var environment = scope.Constraints!;
            var contract = stated.Kind == ConstraintKind.Contract ? stated.Contract : null;
            var available = this.WalkAvailable(this.AvailableConstraintFact(environment, found.Raw!, out var factRead), factRead) &&
                (contract is null || this.WalkAvailable(this.AvailableContractPremise(contract, environment.Own, out var contractRead), contractRead));
            this.AddPremiseRow(new(contract, available) { Clause = contract is null ? stated : null, Raw = found.Raw, Stated = scope });
        }
    }

    // SPEC 8.2.3, 8.5.3: the projections that `subject` may be written as in the open table, appended to `into`: the members of its class, and it with its own
    // subject so written.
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
            into[i] = this.types.Rebuild(subject, [into[i], subject.Components[1]], subject.Origin, (BoundOrigin[])subject.OriginArguments);
        }
    }

    // R7-C2c2: the look-up's identity: one Type, or two of one class of the request's view (IdentityClasses.OneClass; a key is no judgment).
    private bool SameClass(BoundType a, BoundType b) => ReferenceEquals(a, b) || this.enumerateClasses?.OneClass(a, b) == true;

    // A Contract premise is available when the Contract and each ancestor (the deduplicated transitive closure) are valid sources: its
    // declaration context and its published source state (Binding.SourceStates). W6: the meet of the states it read (W8); a failed or
    // unresolved context is Provisional. A failed source supplies no evidence, so neither read of it is the cause of an Error that the valid
    // facts give (SPEC 23.1.2). A Refuted source read as the proof's limit is a published, final fact, so the read is Complete
    // and a table that keeps its answer keeps the limit too (the class header's Not replayed; R7-C2c2 c2-5b2). `own`: the Contract whose own premises
    // are asked, `Self is C` and what it states, which rest on no proof of it: a failure of it is recorded at it and takes none away (SPEC 8.2.3, 23.1.2).
    private bool AvailableContractPremise(BindingSymbol contract, BindingSymbol? own, out Completion completion)
    {
        completion = Completion.Complete;
        var ancestors = contract.Contract?.Ancestors;
        for (var i = -1; i < (ancestors?.Count ?? 0); i++)
        {
            var source = i < 0 ? contract : ancestors![i];
            var error = this.ScopeReads.Error;
            var (state, read) = (ConstraintProof.Error, Completion.Provisional);
            if (!this.InvalidDeclarationContext(source.Declaration) && !UnresolvedTypeDeclarationContext(source.Declaration))
            {
                state = this.ReadSourceState(source, QuerySite.Nested, out read); // The solver answers inside the proof that asks it.
            }

            this.ScopeReads.Error = error;
            completion = Meet(completion, read);
            if (state != ConstraintProof.Proven && !ReferenceEquals(source.Declaration, own?.Declaration))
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

                return false;
            }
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

    // What a row of a supply rests on whose clause its Contract's own view refuses (a failed premise, or one that forms a cycle: FailRecursive): it gives nothing.
    private PremiseFailure? RefusedSupply(in DerivedFact supply)
        => this.premiseFailures != 0 && supply.Origin is { } clause && HirTables.Constraint(clause) is { } origin ? this.FailedClauseRead(clause, origin) : null;

    // An availability read of the outermost look-up: its Completion joins the look-up's (the class header's Kept rows).
    private bool WalkAvailable(bool available, Completion completion)
    {
        this.enumerateCompletion = Meet(this.enumerateCompletion, completion);
        return available;
    }

    // W6: Complete when the fact is not in the environment or is direct; a supplied one stands where one of its rows does: its clause is not refused, its
    // Contract is available and so is, in turn, the premise that gives it (`From`), so what a failure or a state ends above it ends it too. It is then the
    // meet of every source it read (R7-M20's composite rule); one that does not stand is Provisional while a row that no clause's refusal ends was read (a
    // Pending source may still supply it). Rows can lead to one premise from many, so a read asks each once (premisePath).
    // R7-C3 (F's C2 rulings 272-273, 276): the environment's one premise consult. A failed premise is no evidence, and the read is the
    // proof's limit (ScopeReads.Limit, its PremiseFailure; SPEC 23.1.2): an answer the valid facts leave open (Unknown) rests on it where
    // it is no longer combined (EndProof), and one they prove or refute holds or keeps its own record. The failure is published and
    // final, so the read is Complete; a table that keeps its answer keeps the limit (W6; the class header's Not replayed).
    private bool AvailableConstraintFact(ConstraintEnvironment environment, BoundConstraint fact, out Completion completion)
    {
        var asked = this.premisePath.Count;
        var available = this.StandingPremise(environment, fact, asked, out completion);
        this.premisePath.RemoveRange(asked, this.premisePath.Count - asked);
        return available;
    }

    private bool StandingPremise(ConstraintEnvironment environment, BoundConstraint fact, int asked, out Completion completion)
    {
        completion = Completion.Complete;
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
            var available = this.AvailableContractPremise(supply.From.Contract!, environment.Own, out var source);
            read = Meet(read, source);
            if (available && !environment.Holds(supply.From))
            {
                available = this.premisePath.IndexOf(supply.From, asked) < 0;
                if (available)
                {
                    this.premisePath.Add(supply.From);
                    available = this.StandingPremise(environment, supply.From, asked, out source);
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

    // SPEC 8.5.2, 8.3.3 Finality: whether the Constraint that holds the name `use` is all that gives `row`: it states nothing before the name is known. It is the
    // requirement in which the name stands, each part of an `and` being one (SPEC 8.3.2), or for a name in the subject the whole clause. The row's Source is followed up to
    // what the scope writes or, in a Contract's own scope, to the clause that a row instantiates (Origin); each premise is asked once (premisePath).
    private bool StatedByHolder(in PremiseRow row, Koto? use)
    {
        var holder = use?.Parent;
        while (holder is not (null or IsKoto))
        {
            holder = holder.Parent;
        }

        if (holder is not IsKoto clause || HirTables.Constraint(clause) is not { } constraint || row.Raw is not { } raw || !ReferenceEquals(row.Stated, this.ConstraintScope(clause)))
        {
            return false;
        }

        var part = IsWithin(use!, clause.Left) ? null : clause.Right;
        while (part is ParenthesizedKoto or BinaryKoto { Akind: KotoKind.And })
        {
            part = part is not BinaryKoto both ? ((ParenthesizedKoto)part).Operand : IsWithin(use!, both.Left) ? both.Left : both.Right;
        }

        var (environment, reference, asked) = (row.Stated.Constraints!, part is null ? null : this.ContractReferenceOf(part), this.premisePath.Count);
        var given = GivenBeside(raw);
        this.premisePath.RemoveRange(asked, this.premisePath.Count - asked);
        return !given;

        bool GivenBeside(BoundConstraint fact)
        {
            var own = part is null || ReferenceEquals(fact.Contract, reference);
            var given = environment.DirectFacts.Contains(fact) && !(own && HoldsConjunct(constraint, fact));
            for (var at = environment.FirstRow(fact); !given && at >= 0; at = environment.NextRow(at))
            {
                var supply = environment.DerivedFacts[at];
                if (!(own && ReferenceEquals(supply.Origin, clause)) && this.premisePath.IndexOf(supply.From, asked) < 0)
                {
                    this.premisePath.Add(supply.From);
                    given = !environment.Facts.Contains(supply.From) || GivenBeside(supply.From);
                }
            }

            return given;
        }
    }

    // SPEC 8.3.2, 8.3.3 Limits: the scopes' premises, once every Contract's clauses are bound and checked: the Contracts first, each behind those that its
    // premises name (WalkContracts' closing order), so one that is cut at the limit is known to all that name it; then the other declarations.
    private void ExpandContractPremises()
    {
        foreach (var contract in this.closedContracts)
        {
            this.ExpandScopeContractPremises(this.scopes[contract]);
        }

        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is FunctionKoto or (DeclarationContainerKoto and not ContractKoto) or SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto })
            {
                this.ExpandScopeContractPremises(this.scopes[this.nodes[n]]);
            }
        }
    }

    // SPEC 8.3.2, 8.5.2: a question while clauses are being bound (ClausesOpen: a short name in one, FirstRows) reads what the clauses bound so far supply, at
    // any depth: the supply of each scope of the chain is formed anew once a clause that can add to it is bound, one of its own or a Contract's.
    private void SupplyOpenScopes(BindingScope scope)
    {
        if (scope.Parent is { } outer)
        {
            this.SupplyOpenScopes(outer);
        }

        if (scope.Constraints is { } environment ? environment.SuppliedAt != (this.contractClauses, environment.DirectFacts.Count) : scope.Owner is ContractKoto)
        {
            this.ExpandScopeContractPremises(scope);
        }
    }

    // The one former of a scope's supply (SPEC 8.3.2: the premises of `T is C` hold wherever it does, those that they supply in turn among them): in a
    // Contract's own scope `Self is C` first (SPEC 8.7.3: inside a Contract, an inherited Self clause holds for its Self, as one declared directly does; not
    // in a view lent at it, CollisionScope's), then each Contract premise that the scope writes, then each one that is supplied, once, as the list grows: by its
    // first row whose clause is not refused, for an ancestor's row (no clause) stands at the subject of a Contract that supplies all that it does. No Contract supplies
    // itself again (SPEC 8.3.3), so the list ends; before the Contracts are checked (CheckRecursiveContracts) a row that comes back to its own Contract
    // supplies nothing. What a premise supplies depends on its subject and its Contract alone, so neither the order of the clauses nor a use changes the
    // list. An enclosing scope's list is read where it stands: what it holds supplies nothing here, but for a premise that this scope writes, whose first
    // step says what the declaration obtains directly (Obtains). Limits (SPEC 8.3.3): a scope in which more than PremiseLimit premises hold, those of its
    // enclosing scopes among them, each once and a conjunction by its parts, is cut there, and its declaration has the limit's one record, whatever its uses
    // read; one that names a cut Contract takes nothing from it and one inside a cut scope takes nothing at all: both rest on that record. PLAN G651 a2 (C1,
    // BU-161; IMPL 21.3.2): it forms the
    // premises in a site frame at the scope's owner where none is open (a caller's frame keeps them), so a Type past the limit formed there is refused at
    // the owner.
    private void ExpandScopeContractPremises(BindingScope scope)
    {
        var own = scope.Owner is ContractKoto contract && ReferenceEquals(this.scopes.GetValueOrDefault(contract), scope) ? HirTables.Symbol(contract) : null;
        if (own is null && scope.Constraints is not { DirectFacts.Count: > 0 })
        {
            return;
        }

        var (environment, held, counted) = (scope.Constraints ??= new(), 0, 0);
        environment.ClearSupply();
        environment.SuppliedAt = (this.contractClauses, environment.DirectFacts.Count);
        (environment.Premises, environment.Own) = (own is null ? 0 : 1, own); // `Self is C`
        var cut = default(BindingScope);
        for (var outer = scope.Parent; outer is not null; outer = outer.Parent)
        {
            held += outer.Constraints?.Premises ?? 0;
            cut ??= outer.Constraints?.Cut;
        }

        var (site, parts) = (this.OpenQuerySite(scope.Owner), this.BeginParts());
        try
        {
            if (own is not null)
            {
                Supply(this.Proposition(this.ContractSelfType(own), own));
            }

            foreach (var fact in environment.DirectFacts)
            {
                environment.Premises += fact.Kind == ConstraintKind.And || Given(fact) ? 0 : 1;
            }

            foreach (var fact in environment.DirectFacts)
            {
                Supply(fact);
            }

            for (var row = 0; cut is null && row < environment.DerivedFacts.Count; row++)
            {
                var fact = environment.DerivedFacts[row].Fact;
                if (!environment.DirectFacts.Contains(fact) && !Given(fact) && First(row) && (this.closedContracts.Count != 0 || !Returns(row)))
                {
                    Supply(fact);
                }
            }

            if (cut is not null)
            {
                environment.MarkCut(cut);
                if (ReferenceEquals(cut, scope))
                {
                    this.RefuseProof(scope, BindingRequirement.AnalysisLimit);
                    if (this.producing)
                    {
                        RefusalOf(scope, BindingRequirement.AnalysisLimit)!.Record();
                    }
                }
            }
        }
        finally
        {
            this.EndParts(parts);
            this.CloseQuerySite(site);
        }

        void Supply(BoundConstraint premise)
        {
            if (cut is null && premise is { Kind: ConstraintKind.Contract, Contract: { Contract: { } shape } named, Subject: { } subject })
            {
                cut = ReferenceEquals(named, own) ? null : this.scopes.GetValueOrDefault(named.Declaration)?.Constraints?.Cut;
                if (cut is null)
                {
                    this.AddContractPremises(shape, subject, scope, premise);
                    for (; counted < environment.DerivedFacts.Count; counted++)
                    {
                        environment.Premises += Counts(counted) ? 1 : 0;
                    }

                    cut = held + environment.Premises > PremiseLimit ? scope : null;
                }
            }
        }

        // Whether `row` is the first to give its fact as a premise that a declaration states: one that an arithmetic Contract entails
        // (AddArithmeticPremises) is none.
        bool Counts(int row)
        {
            var fact = environment.DerivedFacts[row].Fact;
            var first = environment.FirstRow(fact);
            while (first >= 0 && environment.DerivedFacts[first] is { Origin: null, Fact.Kind: not ConstraintKind.Contract })
            {
                first = environment.NextRow(first);
            }

            return first == row && !environment.DirectFacts.Contains(fact) && !Given(fact);
        }

        // Whether an enclosing scope holds `fact`.
        bool Given(BoundConstraint fact)
        {
            var outer = scope.Parent;
            while (outer is not null && outer.Constraints?.Facts.Contains(fact) != true)
            {
                outer = outer.Parent;
            }

            return outer is not null;
        }

        // Whether `row` is the one that its fact supplies by.
        bool First(int row)
        {
            var first = environment.FirstRow(environment.DerivedFacts[row].Fact);
            while (first >= 0 && (environment.DerivedFacts[first].Origin is null || this.RefusedSupply(environment.DerivedFacts[first]) is not null))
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
                var from = environment.DerivedFacts[at].From;
                returns = ReferenceEquals(from.Contract!.Declaration, environment.DerivedFacts[row].Fact.Contract?.Declaration);
                at = environment.FirstRow(from) is var first && first < at ? first : -1;
            }

            return returns;
        }
    }

    // One step of a scope's supply: what `from`, `self is shape`, gives.
    private void AddContractPremises(BoundContract shape, BoundType self, BindingScope scope, BoundConstraint from)
    {
        var environment = scope.Constraints ??= new();
        foreach (var (ancestor, declaration, premise, clause) in new ContractSupply(this, shape, self, scope))
        {
            if (premise is not null)
            {
                this.AddSupply(environment, premise, from, clause);
                continue;
            }

            if (ancestor >= 0)
            {
                this.AddSupply(environment, this.Proposition(self, declaration.Symbol), from);
            }

            this.AddArithmeticPremises(declaration, self, environment, from);
        }
    }

    // Adds what the premise `from` gives: `supplied` conjunct by conjunct. One that is unresolved is not added.
    private void AddSupply(ConstraintEnvironment environment, BoundConstraint supplied, BoundConstraint from, IsKoto? clause = null)
    {
        if (supplied.HasUnresolved)
        {
            return;
        }

        var start = this.conjuncts.Count;
        AddConjuncts(this.conjuncts, supplied);
        for (var i = start; i < this.conjuncts.Count; i++)
        {
            environment.Supply(new(this.conjuncts[i], from, clause));
        }

        this.conjuncts.RemoveRange(start, this.conjuncts.Count - start);
    }

    // SPEC 8.3.2: what a Contract premise `self is shape` supplies from its declarations, the one enumeration of it, in the order
    // AddContractPremises adds it: the Contract, then each ancestor of its declaration (Ancestor: -1, then the ancestor's index there) as
    // `self` and the shape make it (InstantiatedContract: the declaration's Self is `self`, the shape's arguments keep theirs; G180), each
    // first as itself (Premise null: its own facts, an ancestor's `self is A` and the arithmetic premises, AddContractPremises'), then each
    // of its clause constraints' supplied part (RolePart: its input conditions and implementation requirements) as `self`, `scope` and that reference
    // make it (ContractConstraint, not normalized), evaluated when reached; a family whose parameters `self` names stands in a
    // clause that states it at the next depth of them (ClauseOver). Its readers: AddContractPremises, a base path's conditions
    // (ConformanceConditions.Families), SuppliesIdentity and AddClauseParts; the last two do not ask whether a clause failed (PLAN G3285).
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
                        this.Current = (this.ancestor, declaration, binding.ContractConstraint(binding.ClauseOver(supplied, self), scope, self, false, declaration.Symbol), clause);
                        this.next++;
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
