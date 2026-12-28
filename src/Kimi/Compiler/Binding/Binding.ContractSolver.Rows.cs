// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding.ContractSolver's request boundary (the entry file states the contract; split from it without a change, R7-C2c2 c2-3b):
// the requests for the supply's rows (PremiseRefines, SPEC 8.3.2's refinement row; FirstRows, the first walk's rows, which the
// Callable and effect-bound readers read; PremiseRows, the candidate readers' rows over them; ExactAssumption, SPEC 8.3.2's Exact
// assumption over the leaf rows;
// PremiseUse, the premise-row locator a record reads),
// their shared frame (RowsRequest, PrepareRows), the view's index,
// Closure(view) (IndexOf, IndexWritten,
// IndexNormalized, ViewIndex; a closure validator's read, BeginClosureRead to EndClosureRead; DropOwnedEntries, ClearClosure;
// R7-C2e2-1, R7-C2e2-2) and the tables a request owns or keeps (the request tables; the kept rows, ViewIndex.Rows: KeepRows,
// ForgetKeptTables, R7-C2e2 e2-3a). The walk the requests start is the entry file's (AddFactRows and what it calls)
// and, for what the list leaves out, Binding.ContractSolver.Derived.cs's (AddRows; IndexMoved fills ViewIndex.Moved).
public sealed partial class Binding
{
    // Closure(view) (the class header's): the entries the outermost request formed (dropped when it returns unless Kept); the running
    // pass's entry of each view and its free entries, each with its lists and their capacity, are the pass's part's, handed over by
    // EnterPass (enumerateIndex, enumerateIndexPool below; PassPart.EnumerateIndex).
    private readonly List<EvidenceView> enumerateOwned = new();
    private readonly List<(BindingScope Scope, BoundConstraint Raw, BoundConstraint Fact)> enumerateNormalized = new();
    private readonly List<BoundType> enumerateSpellings = new(); // FirstRows' subject as a family's pattern may name it (AddSpellings), a stack of ranges
    private readonly List<PremiseRow> premiseRows = new(); // FirstRows' and PremiseRows' readers' rows, a stack of ranges
    private Dictionary<EvidenceView, ViewIndex> enumerateIndex; // The running pass's Closure(view) entries.
    private Stack<ViewIndex> enumerateIndexPool; // The running pass's free entries.

    private int enumerateDepth;
    private int enumerateWalking;

    // The outermost request's own scratch value (the class header's Kept rows): the meet of its walk's availability reads (WalkAvailable),
    // set at each outermost walk's start and read at its end; no collection, so no store the library-layer dump lists.
    private Completion enumerateCompletion;

    // Whether the outermost walk did what its request's site alone shows (KeepRows' `sited`; with the limit it wrote): a read of a Refuted
    // source, a limit but in the source's own check (AvailableContractPremise; read from the code: no program found needs this one).
    // Set false at each walk's start.
    private bool enumerateSited;
    private IdentityClasses? enumerateClasses; // R7-C2c2: the current request's view's identity classes, or null

    // The scaling rows' measure: the pairs Closure(view)'s entries indexed in this compilation, in every row (a fact of a row kind,
    // TypeIdentity or Semantics as written; a row kind's fact under its class key and a Contract fact as read), the validators' entries
    // included.
    internal int ClosureIndexWork { get; private set; }

    // The Types whose rows the walks of a class read (AddClassRows).
    internal int ClassRowWork { get; private set; }

    // The members of an identity class that ProjectionMembers scanned, once per class and table.
    internal long IdentityMateWork { get; private set; }

    /// <summary>The uses of one binding along one chain of an identity table's binding grounds (SPEC 8.3.3 Limits; IdentityClasses.BindingGrounds).</summary>
    internal const int PremiseClosureLimit = 32;

    // The scope whose view a request outside the class domain reads. No class and no reading enters its rows there: they are a function of
    // the chain's facts and, where a supply holds a Contract's Self, of the Contract around the scope (EnclosingContractSelf). So a scope that
    // states no fact and is no Contract's own reads its parent's view, and the two share one entry, but for the rows of a sited walk
    // (KeepRows), which are the asking scope's.
    private static BindingScope Stating(BindingScope scope)
    {
        while (scope is { Owner: not ContractKoto, Constraints: null or { Facts.Count: 0 }, Parent: { } parent })
        {
            scope = parent;
        }

        return scope;
    }

    // Whether a clause's proposition holds `fact` as itself or as a conjunct (a fact the environment holds of the clause, AddConjuncts).
    private static bool HoldsConjunct(BoundConstraint? root, BoundConstraint fact)
        => ReferenceEquals(root, fact) || (root?.Kind == ConstraintKind.And && (HoldsConjunct(root.Left, fact) || HoldsConjunct(root.Right, fact)));

    // The Alias column of a candidate reader's range (R7-C2c2 c2-3a). Rows whose Contract references are one Type in the request's
    // classes are one Contract (SPEC 8.2.3: `Getter<U>` and `Getter<S>` under `U is S`), by the canonical judge's Proven
    // (IdentityClasses.Same: decomposition and constructed members included; ClassKey is the supply's index of subjects, a key and no
    // judgment, so it cannot answer this). One of them stays non-Alias, the more determined spelling: a closed
    // one first (its members' signatures need no identity reading), then Binding.TypeIdentity's total Order; never premise order
    // (SPEC 8.3.3). Without classes, each reference is its own row; a candidate reader identifies references that are one Type by
    // another ground (SameNormalizedRequirement, NamesReference). A leaf row has no reference and is never Alias.
    private static void FormAliases(List<PremiseRow> rows, int start, IdentityClasses? classes)
    {
        for (var r = start; classes is not null && r < rows.Count; r++)
        {
            if (rows[r].Symbol?.Type is not { } type)
            {
                continue;
            }

            var i = start;
            while (i < r && (rows[i].Alias || rows[i].Symbol?.Type is not { } other || !classes.Same(type, other)))
            {
                i++;
            }

            if (i < r)
            {
                var alias = Spelling(type, rows[i].Symbol!.Type!) < 0 ? i : r;
                rows[alias] = rows[alias] with { Alias = true };
            }
        }

        static int Spelling(BoundType a, BoundType b)
            => a.ContainsParameter != b.ContainsParameter ? (a.ContainsParameter ? 1 : -1) : Order(a, b);
    }

    // SPEC 8.3.2's refinement row over the supply's rows: an available one is a refinement of `contract`. A row's Contract reference and
    // `contract`'s are one Contract where the request's classes make their Types one Type (SPEC 8.2.3, 8.3.1: `Two<T.A, T.B>` is
    // `Two<T.A, T.A>` under `T.A is T.B`), by the identity judge as FormAliases asks it (IdentityClasses.Same): the request is J1's form
    // and a row is as its supply writes it (ContractTypeCore: no identity step), so they meet in the classes, never by reference (R7-C2c3 P4).
    // Outside the class domain no table is the request's, and the same judge answers in the view of `scope` (IdentityProven): two references
    // that differ in Origins alone, each pair proven equal. No judge is asked where a row is a refinement by itself. The rows are premiseRows'
    // from `start`. Where none is available, the answer rests on the refused ones (Stands).
    private bool RowsRefine(int start, BindingSymbol contract, BindingScope scope, IdentityClasses? classes)
    {
        var rows = this.premiseRows;
        ICheckCause? rests = null;
        for (var i = start; i < rows.Count; i++)
        {
            if (this.Stands(rows[i], rows[i].Symbol is { } row && IsRefinement(row, contract), ref rests))
            {
                return true;
            }
        }

        var end = rows.Count; // a judge's own rows are above these and gone when it returns
        for (var i = start; HasArguments(contract) && i < end; i++)
        {
            if (rows[i] is { Symbol: { } row } found && (found.Available || found.Limit is not null) && ReferenceEquals(row.Declaration, contract.Declaration) &&
                this.Stands(found, classes?.Same(row.Type!, contract.Type!) ?? this.IdentityProven(row.Type!, contract.Type!, scope, out _), ref rests))
            {
                return true;
            }
        }

        this.ScopeReads.Limit ??= rests;
        return false;
    }

    // SPEC 23.1.2: whether `row`, which gives what its reader asks where `gives`, is available. A refused one that gives it, or may (IsOpen), is what
    // the open answer rests on (`rests`, the first, the proof's limit): only its repair would give the answer, so a refused premise of
    // anything else hides no record of the question.
    private bool Stands(in PremiseRow row, bool gives, ref ICheckCause? rests)
    {
        rests ??= !row.Available && (gives || this.IsOpen(row)) ? row.Limit : null;
        return gives && row.Available;
    }

    // Whether a refused premise may state whatever is asked: its clause is not bound, or a parent of its Contract is not (SPEC 8.4.3).
    private bool IsOpen(in PremiseRow row)
        => row.Clause?.Kind == ConstraintKind.Error || (row.Symbol is { } contract && HirTables.Symbol(contract.Declaration)! is var declared &&
            (declared.Contract!.HasUnresolvedParents || this.QueryRecord(declared, DeclQueryKind.Refinement) is not null));

    // SPEC 8.3.2's refinement row: the premises of `scope` supply `subject is R` for a refinement R of `contract`, by an available
    // row. The subject is as its reader has it, read beside its class key in the view (the contract's Identity). An unrefined one at a
    // Limited reading is refused (ReadIdentityLimit: AnalysisLimit, SPEC 8.3.3).
    private bool PremiseRefines(BoundType subject, BindingSymbol contract, BindingScope scope)
    {
        var start = this.premiseRows.Count;
        var classes = this.FirstRows(subject, scope, this.premiseRows);
        var refines = this.RowsRefine(start, contract, scope, classes);
        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        if (!refines && this.enumerateDepth == 0)
        {
            this.ReadIdentityLimit(null, scope, classes);
        }

        return refines;
    }

    // R7-C2c2 c2-3b, c2-5b, c2-5b2: SPEC 8.3.2's Exact assumption over the rows, Supply's one rows reader, for a proposition about S
    // and its negation (`negation`), normalized by its caller (Supply's), both polarities in one request. Its domain is the rows' one
    // decision: the atom (RowAtom) of the Not row that would state the proposition or its negation, so every atom and no conjunction,
    // disjunction or Unresolved proposition. An available leaf row of S (a Callable row, a negation's Not row) supplies the
    // proposition where its atom (RowAtom), re-subjected to S (the rows matched it) and read as the proposition's intake reads it
    // (NormalizeProofConstraint: each Type and the Contract reference's arguments in their class's form, a Callable signature as the
    // Callable selection reads it), is the proposition's atom (SameProofPremise) and their polarities agree, and its negation where
    // they differ.
    private (bool Positive, bool Negative) ExactAssumption(BoundConstraint proposition, BoundConstraint negation, BindingScope scope)
    {
        if (RowAtom(proposition.Kind == ConstraintKind.Not ? proposition : negation) is not { Subject: { } subject } atom)
        {
            return default;
        }

        var start = this.premiseRows.Count;
        this.FirstRows(subject, scope, this.premiseRows);
        var (positive, negative) = (false, false);
        ICheckCause? rests = null;
        for (var i = start; !(positive && negative) && i < this.premiseRows.Count; i++)
        {
            var found = this.premiseRows[i];
            var states = found.Clause is { } clause && RowAtom(clause) is { } row && row.Kind == atom.Kind && row.Mask == atom.Mask &&
                this.NormalizeProofConstraint(this.InternConstraint(new(row.Kind, subject, row.RequiredType, row.Contract, row.Mask)), scope, out _) is var read &&
                (this.SameProofPremise(read, atom) || (scope.ReadsNoOrigin && read.Contract is { } x && atom.Contract is { } y && HasArguments(y) &&
                    ReferenceEquals(x.Declaration, y.Declaration) && this.IdentityProven(x.Type!, y.Type!, scope, out _)));
            if (this.Stands(found, states, ref rests))
            {
                var agrees = (found.Clause!.Kind == ConstraintKind.Not) == (proposition.Kind == ConstraintKind.Not);
                (positive, negative) = (positive || agrees, negative || !agrees);
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        this.ScopeReads.Limit ??= positive || negative ? null : rests;
        return (positive, negative);
    }

    // R7-C2c2 c2-3b: the request boundary: the rows of `subject` and of its class key under the premises of `scope`, appended to `into`,
    // each row once (AddRow), whatever their availability and kind: a function of (subject, view). A refused row holds its limit, which its
    // reader joins (Stands); the request joins what a projection's own conformance rests on, a kept hit as the walk did (W6, the class
    // header's Not replayed). No row is Alias and no identity is judged here (the
    // walk's class keys alone). Returns the request's identity classes, in which PremiseRows forms its column. It answers no judgment
    // (SPEC 8.3.3 Limits): a judgment's writer whose answer the rows of a Limited reading could make negative refuses (ReadIdentityLimit,
    // G1406-64), once per reading; ExactAssumption and the adapter answer no rows judgment, and neither does discovery's found member
    // (PremiseRows), whose use is judged afterwards.
    private IdentityClasses? FirstRows(BoundType subject, BindingScope scope, List<PremiseRow> into)
    {
        if (this.ClausesOpen)
        {
            this.SupplyOpenScopes(scope);
        }

        var request = this.RowsRequest(subject, scope);
        if (this.ReadKept(request) is { } kept)
        {
            into.AddRange(kept);
            return request.Classes;
        }

        var enclosing = this.enumerateClasses;
        (this.enumerateClasses, this.enumerateDepth) = (request.Classes, this.enumerateDepth + 1);
        var walking = false;
        try
        {
            var (index, keep) = this.PrepareRows(request);
            this.enumerateWalking++; // No request starts inside the walk (RowsRequest).
            (walking, this.enumerateCompletion, this.enumerateSited) = (true, Completion.Complete, false);
            var (outer, start) = (this.SetAsideLimit(), into.Count);
            this.AddRows(subject, request.Key, request.View, index, into, start);

            // SPEC 23.1.2: a projection reads its prefix's conformance, so whatever is asked of it rests on a refused premise of that conformance.
            for (var (at, own) = (subject, into.Count); this.premiseFailures != 0 && at.Kind == BoundTypeKind.AssociatedProjection; at = at.Components[0], into.RemoveRange(own, into.Count - own))
            {
                var contract = this.BoundContractReference(at.Components[1]);
                this.AddFactRows(at.Components[0], SubjectKey(at.Components[0], this.types), request.View, index, into, own);
                for (var i = own; i < into.Count; i++)
                {
                    _ = this.Stands(into[i], into[i].Symbol is { } row && IsRefinement(row, contract), ref this.ScopeReads.Limit);
                }
            }

            var limit = this.TakeOwnLimit(outer);
            if (keep && this.enumerateCompletion == Completion.Complete)
            {
                this.KeepRows(index, request, CollectionsMarshal.AsSpan(into)[start..], limit);
            }
        }
        finally
        {
            this.enumerateWalking -= walking ? 1 : 0;
            this.enumerateClasses = enclosing;
            if (--this.enumerateDepth == 0)
            {
                this.DropOwnedEntries();
            }
        }

        return request.Classes;
    }

    // The listed rows of `subject` and of its class key, those of a family's pattern that it may be written as, and those that the view moved to it.
    private void AddListedRows(BoundType subject, BoundType key, EvidenceView view, ViewIndex index, List<PremiseRow> into, int start)
    {
        this.AddFactRows(subject, SubjectKey(subject, this.types), view, index, into, start);
        if (!ReferenceEquals(key, subject))
        {
            this.AddFactRows(key, SubjectKey(key, this.types), view, index, into, start);
        }

        if (index.Patterns)
        {
            var spellings = this.enumerateSpellings.Count;
            this.enumerateSpellings.Add(subject);
            this.AddSpellings(subject, this.enumerateSpellings);
            for (var i = spellings; i < this.enumerateSpellings.Count; i++)
            {
                if (this.enumerateSpellings[i] is { Kind: BoundTypeKind.AssociatedProjection } spelling)
                {
                    this.AddFactRows(spelling, PatternKey(spelling, this.types), view, index, into, start);
                }
            }

            this.enumerateSpellings.RemoveRange(spellings, this.enumerateSpellings.Count - spellings);
        }

        if (this.enumerateDepth == 1 && index.Moved.TryGetValue(key, out var moved))
        {
            foreach (var row in moved)
            {
                AddRow(into, start, row);
            }
        }
    }

    // R7-C2c2 c2-3a: the candidate readers' rows (name discovery: FindAssociated, RequirementMember): FirstRows' rows, whatever
    // their availability (a lookup is not a proof: the use is judged, SPEC 9.6, 8.5.2), with one non-Alias row per Contract
    // (FormAliases). A candidate reader demands no Contract, so it never extends. Returns FirstRows' classes, which a miss's writer
    // reads (G1406-64).
    private IdentityClasses? PremiseRows(BoundType subject, BindingScope scope, List<PremiseRow> into)
    {
        var start = into.Count;
        var classes = this.FirstRows(subject, scope, into);
        FormAliases(into, start, classes);
        return classes;
    }

    // PLAN G2646: whether the premises of `scope` supply `subject` a conformance to the Contract `declaration` with any arguments, or to one
    // that refines it: the compiler's own question (an index without a key, SPEC 4.7.1; an operator's Contract, 13.3.4; a recursive
    // Contract, 8.3.3). An unfound one at a Limited reading is refused as PremiseRefines' is.
    private bool PremiseRefinesDeclaration(BoundType subject, Koto declaration, BindingScope scope)
    {
        var start = this.premiseRows.Count;
        var classes = this.FirstRows(subject, scope, this.premiseRows);
        var found = false;
        ICheckCause? rests = null;
        for (var i = start; !found && i < this.premiseRows.Count; i++)
        {
            found = this.Stands(this.premiseRows[i], this.premiseRows[i].Symbol is { } row && RefinesDeclaration(row, declaration), ref rests);
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        this.ScopeReads.Limit ??= found ? null : rests;
        if (!found && this.enumerateDepth == 0)
        {
            this.ReadIdentityLimit(null, scope, classes);
        }

        return found;
    }

    // The premise-row locator (R7-E3 E3b-1 and E3c-1, one component; DECISIONS R7-M75): the location a record relates for a premise.
    // - Input: a premise row and the view it was read in, or a written fact and the scope stating it.
    // - Output: the written use of its fact: in the stating declaration's clause that holds the fact (a conjunction's part included),
    //   the requirement naming its bound Contract reference, else that clause (a premise of another kind, such as a Callable one, has
    //   no Contract: its clause); else the stating scope's owner (a clause instance's or an ancestor's: its Contract row's scope), else
    //   the view's owner.
    // - Prohibitions: no proof and no search beyond the stating declaration's own clauses; read only when a record is written.
    private Koto PremiseUse(PremiseRow row, BindingScope view)
        => row is { Raw: { } raw, Stated: { } where } ? this.PremiseUse(raw, where) : row.Stated?.Owner ?? view.Owner;

    private Koto PremiseUse(BoundConstraint fact, BindingScope scope)
    {
        var clauses = scope.Owner is FunctionKoto function ? function.TypeConstraints : scope.Owner is DeclarationContainerKoto container ? container.ConstraintNodes : [];
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is IsKoto clause && HoldsConjunct(HirTables.Constraint(clause), fact))
            {
                return fact.Contract is { } contract ? ContractUse(clause.Right, contract) ?? clause : clause;
            }
        }

        return scope.Owner;

        // The requirement naming the premise's bound Contract reference (ContractReferenceOf: its Type, else its selection).
        Koto? ContractUse(Koto node, BindingSymbol contract)
            => ReferenceEquals(this.ContractReferenceOf(node), contract) ? node
            : node is BinaryKoto { Akind: KotoKind.And } conjunction ? ContractUse(conjunction.Left, contract) ?? ContractUse(conjunction.Right, contract)
            : node is ParenthesizedKoto parentheses ? ContractUse(parentheses.Operand, contract) : null;
    }

    // A request's terms (RowsTerms, PremiseRefines' and FirstRows'), as `scope` asks for the rows of `subject`. R7-C2c2: a request keys its
    // subject and its view's facts by the view's identity classes (SPEC 8.2.3), whatever the table's finality; finality decides
    // only whether the rows and the view's entry may be kept for a later request.
    private RowsTerms RowsRequest(BoundType subject, BindingScope scope)
    {
        if (this.enumerateWalking > 0)
        {
            throw new InvalidOperationException($"A request for the rows of `{subject}` entered from the rows' walk or a closure validator's read (InternalInvariant; R7-C2a).");
        }

        var classes = this.RequestClasses(scope);
        var final = classes is null ? !HasClassDomain(scope) : classes.Final;
        var view = this.ViewOf(classes is null && final ? Stating(scope) : scope);
        return new(scope, subject, this.RequestKey(subject, classes), view, SerialOf(view.Premises), classes, final);
    }

    // The request over its scope's own view: where the rows of a sited walk stand (KeepRows).
    private RowsTerms AtOwnView(RowsTerms request) => request with { View = this.ViewOf(request.Scope), Serial = SerialOf(request.Scope) };

    // The kept rows (KeepRows) that answer an outermost request, or null: its view's entry's, but a sited walk's only to the scope that asked,
    // else its scope's own entry's. The limit their walk wrote is joined (W6, the class header's Not replayed).
    private List<PremiseRow>? ReadKept(RowsTerms request)
    {
        if (this.enumerateDepth != 0 || !this.KeptRegion || !request.Final)
        {
            return null;
        }

        if (this.enumerateIndex.TryGetValue(request.View, out var entry) && entry.Serial == request.Serial &&
            entry.Rows.TryGetValue(request.Subject, out var kept) && (request.Own || !kept.Sited))
        {
            this.ScopeReads.Limit ??= kept.Limit;
            return kept.Rows;
        }

        return request.Own ? null : this.ReadKept(this.AtOwnView(request));
    }

    // The identity classes a request over `scope` keys by (null: outside the class domain, HasClassDomain) and a subject's key in them,
    // the supply's index of subjects: one rule for the requests (RowsRequest) and for a reader that asks once per key (the arithmetic
    // direction check's seeds; R7-M248).
    private IdentityClasses? RequestClasses(BindingScope scope) => HasClassDomain(scope) ? this.ClassesOf(scope, out _) : null;

    private BoundType RequestKey(BoundType subject, IdentityClasses? classes) => classes is null ? subject : this.ClassKey(subject, classes);

    // An entered request's preparation: the view's entry in Closure(view) and, for an outermost request whose entry is not Kept, the
    // view's readings in it, after which the entry is Kept when every reading the preparation formed was kept and the request's class
    // keys are final (R7-C2e2-1's N1). Returns the entry and whether the rows may be kept: the outermost request's, in the kept region, with
    // final keys and a preparation that formed no reading (every reading it read was a kept one).
    private (ViewIndex Index, bool Keep) PrepareRows(RowsTerms request)
    {
        var index = this.IndexOf(request.View, request.Serial);

        // The walk demands nothing, so a nested demand comes from the outermost request's preparation: it reads the written facts
        // alone, and the rows it left are dropped before the outermost walk reads the whole index. The request's premises are the
        // view it took: a demand of its preparation that moved them is a builder's broken contract. A Kept entry needs no preparation.
        if (this.enumerateDepth != 1)
        {
            return (index, false);
        }

        var keep = this.KeptRegion && request.Final;
        if (!index.Kept)
        {
            var (formations, stores) = (this.readingFormations, this.readingStores);
            int? serial = this.IndexNormalized(index, request.View);
            var settled = this.IndexMoved(index, request.View, ref serial);
            if ((serial ?? SerialOf(request.View.Premises)) != request.Serial)
            {
                throw new InvalidOperationException($"The preparation of the request for `{request.Subject}` moved its own view (InternalInvariant; R7-C2a).");
            }

            keep &= formations == this.readingFormations; // Every reading of the preparation was a kept one.

            // Every reading it formed was kept, and its class keys are final (R7-C2e2-1's N1).
            index.Kept = request.Final && settled && this.readingFormations - formations == this.readingStores - stores;
            keep &= settled;
        }

        return (index, keep);
    }

    // The outermost walk's rows, kept in its view's Kept entry by the request's subject, with the first proof limit the walk wrote (W6, the
    // class header's Not replayed), which a read of them joins. A sited walk (enumerateSited, or it met a refused premise) says more than a
    // function of the view: its rows are kept for the asking scope alone, over a view the scope shares (Stating) in an entry of its own, so
    // the first request of each scope makes its own walk's records.
    private void KeepRows(ViewIndex index, RowsTerms request, ReadOnlySpan<PremiseRow> rows, ICheckCause? limit)
    {
        var sited = this.enumerateSited || limit is not null;
        foreach (var row in rows)
        {
            sited |= row.Limit is not null;
        }

        if (sited && !request.Own)
        {
            var own = this.AtOwnView(request);
            index = this.IndexOf(own.View, own.Serial);
            index.Kept = true; // Outside the class domain: the written facts alone, no key and no reading.
        }

        index.KeepRow(request.Subject, rows, limit, sited);
    }

    // A publication of the source states starts (PublishSourceStates, their one writer): every table kept in the capability phase
    // may rest on a published state, so each is forgotten, the entries and identity tables in place (the same entry per view, warm 0 B).
    private void ForgetKeptTables()
    {
        this.readings.Clear();
        foreach (var index in this.enumerateIndex.Values)
        {
            index.Forget();
        }

        this.ForgetIdentityClasses();
    }

    // The entry of the view value in Closure(view): when the view has none at its serial, its entry is formed in place with the written
    // facts, owned by the outermost request until Kept. A Kept entry's readings are read only in KeptRegion (R7-M20): outside it an
    // outermost request forms its own readings, so it forms the entry again (a nested demand reads written facts alone).
    private ViewIndex IndexOf(EvidenceView view, int serial)
    {
        if (this.enumerateIndex.TryGetValue(view, out var index) && index.Serial == serial &&
            (!index.Readings || this.enumerateDepth != 1 || this.KeptRegion))
        {
            return index;
        }

        index ??= this.enumerateIndexPool.Count != 0 ? this.enumerateIndexPool.Pop() : new();
        index.Open(serial);
        this.enumerateIndex[view] = index;
        this.enumerateOwned.Add(view);
        this.IndexWritten(index, view);
        return index;
    }

    // The view's facts as written into its entry, each row's under its subject and a fact with a row atom (RowAtom) under its atom's
    // subject, then under the open table's keys (IndexClassKeys). A bucket's order is Add's, whatever the filing order of the two.
    private void IndexWritten(ViewIndex index, EvidenceView view)
    {
        for (var scope = view.Premises; scope is not null; scope = scope.Parent)
        {
            if (scope.Constraints is not { } environment)
            {
                continue;
            }

            index.Unlisted |= environment.Unlisted;
            foreach (var fact in environment.Facts)
            {
                if (RowAtom(fact) is { Subject: { } subject })
                {
                    index.Add(scope, fact, fact, subject, this.types);
                    this.ClosureIndexWork++;
                }
                else if (fact is { Kind: ConstraintKind.TypeIdentity or ConstraintKind.Semantics, Subject: not null })
                {
                    index.Add(scope, fact, fact, fact.Subject, this.types);
                    this.ClosureIndexWork++;
                }
            }
        }

        this.IndexClassKeys(index, view);
    }

    // The view's facts with a row atom (RowAtom) whose subject's class key in the open table (enumerateClasses) is another Type, filed
    // also under that key. R7-C2c2 c2-1 meets R7-C2e2-2 here: the class-key copy is the row kinds' alone (c2-3b: a leaf kind's fact
    // too). The other rows keep written subjects, so the validators, which pair facts by bucket, never meet a fact of another written
    // subject.
    private void IndexClassKeys(ViewIndex index, EvidenceView view)
    {
        if (this.enumerateClasses is not { } classes)
        {
            return;
        }

        for (var scope = view.Premises; scope is not null; scope = scope.Parent)
        {
            if (scope.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                if (RowAtom(fact) is { Subject: { } subject } && this.ClassKey(subject, classes) is var at && !ReferenceEquals(at, subject))
                {
                    index.Add(scope, fact, fact, at, this.types);
                    this.ClosureIndexWork++;
                }
            }
        }
    }

    // A closure validator's read of the view `scope` denotes (the class header's Readers): outside any request, and until
    // EndClosureRead nothing may start one. The entry is a Kept one or the read's own.
    private ViewIndex BeginClosureRead(BindingScope scope)
    {
        if (this.enumerateDepth != 0 || this.enumerateWalking != 0)
        {
            throw new InvalidOperationException("A closure validator's read was entered from a request or another read (InternalInvariant; R7-C2e2-2).");
        }

        var index = this.IndexOf(this.ViewOf(scope), SerialOf(scope));
        this.enumerateWalking++;
        return index;
    }

    // The read ended: an entry it formed goes back to the pool.
    private void EndClosureRead()
    {
        this.enumerateWalking--;
        this.DropOwnedEntries();
    }

    // The outermost request returned: the entries it formed go back to the pool unless Kept.
    private void DropOwnedEntries()
    {
        foreach (var key in this.enumerateOwned)
        {
            if (this.enumerateIndex.TryGetValue(key, out var index) && !index.Kept)
            {
                this.enumerateIndex.Remove(key);
                this.enumerateIndexPool.Push(index);
            }
        }

        this.enumerateOwned.Clear();
    }

    // The pass ended (ResetCapabilities, as the pass runs again): every request entry of the pass goes back to the pass's pool.
    private void ClearClosure()
    {
        foreach (var index in this.enumerateIndex.Values)
        {
            this.enumerateIndexPool.Push(index);
        }

        this.enumerateIndex.Clear();
    }

    // The outermost request's view: each fact with a row atom whose reading can differ from it (R7-C2c2 c2-5c: ReadingCanDiffer, J1's test,
    // of the view, then of each fact) as the view reads it (Reading, every reader's), under the subject that it has there, added after all
    // are read. A reading's own demands are nested, so they read written
    // facts alone: the index does not depend on the order of the facts.
    private int IndexNormalized(ViewIndex index, EvidenceView view)
    {
        if (!ReadingCanDiffer(view.Premises))
        {
            return index.Serial;
        }

        int? after = index.Serial; // The loop writes nothing but through Reading.
        var (start, readings) = (this.enumerateNormalized.Count, this.BeginReadings());
        try
        {
            for (var scope = view.Premises; scope is not null; scope = scope.Parent)
            {
                if (scope.Constraints is not { } environment)
                {
                    continue;
                }

                foreach (var fact in environment.Facts)
                {
                    if (RowAtom(fact) is { Subject: not null } && ReadingCanDiffer(fact, view.Premises) &&
                        this.Reading(fact, view.Premises, ref after) is var normalized && !ReferenceEquals(normalized, fact) &&
                        RowAtom(normalized) is { Subject: { } subject })
                    {
                        this.enumerateNormalized.Add((scope, fact, normalized));
                    }
                }
            }
        }
        finally
        {
            this.EndReadings(readings);
        }

        for (var i = start; i < this.enumerateNormalized.Count; i++)
        {
            var (scope, raw, fact) = this.enumerateNormalized[i];
            index.Add(scope, raw, fact, RowAtom(fact)!.Subject!, this.types);
        }

        this.ClosureIndexWork += this.enumerateNormalized.Count - start;
        this.enumerateNormalized.RemoveRange(start, this.enumerateNormalized.Count - start);
        return after ?? SerialOf(view.Premises);
    }

    // A request for premise rows (RowsRequest): the scope that asks and the subject; the view its walk reads, with its serial (the scope's own,
    // or outside the class domain its nearest stating scope's, Stating); the view's identity classes and the subject's key in them; and
    // whether those keys are final, a function of the view and the pass. What a walk shows its asker (a record, a refusal) is `Scope`'s.
    private readonly record struct RowsTerms(BindingScope Scope, BoundType Subject, BoundType Key, EvidenceView View, int Serial, IdentityClasses? Classes, bool Final)
    {
        // Whether the view is the asking scope's own.
        internal bool Own => ReferenceEquals(this.View.Premises, this.Scope);
    }

    // An entry of Closure(view) (the class header's): the serial it was formed at, whether it is Kept, its buckets by (chain scope,
    // kind, SubjectKey) and its kept rows by link. Its lists stay with it, capacity kept.
    internal sealed class ViewIndex
    {
        private readonly List<List<(BoundConstraint Raw, BoundConstraint Fact)>> lists = new();
        private readonly List<List<PremiseRow>> rowLists = new();
        private int used;
        private int rowsUsed;

        internal int Serial { get; private set; }

        internal bool Kept { get; set; }

        internal bool Readings { get; private set; }

        // Whether a fact is filed under a family's pattern (PatternKey).
        internal bool Patterns { get; private set; }

        internal Dictionary<(BindingScope Scope, ConstraintKind Kind, BindingSymbol? Symbol, BoundType Type), List<(BoundConstraint Raw, BoundConstraint Fact)>> Buckets { get; }
            = new();

        // Whether a scope of the view leaves a conformance unlisted (ConstraintEnvironment.Unlisted).
        internal bool Unlisted { get; set; }

        // The derived conformances that the view reads at another Type, by that Type's key (IndexMoved).
        internal Dictionary<BoundType, List<PremiseRow>> Moved { get; } = new(ReferenceEqualityComparer.Instance);

        // The rows of a class with those that no list holds, by its key (Binding.AddClassRows).
        internal Dictionary<BoundType, List<PremiseRow>> Derived { get; } = new(ReferenceEqualityComparer.Instance);

        // The kept rows (the class header's Kept rows) by the subject that asked.
        internal Dictionary<BoundType, KeptRows> Rows { get; } = new(ReferenceEqualityComparer.Instance);

        // A publication started: the entry is formed again in place at its view's next read.
        internal void Forget() => this.Serial = -1;

        internal void Open(int serial)
        {
            this.Serial = serial;
            this.Kept = false;
            this.Readings = false;
            this.Patterns = false;
            this.Unlisted = false;
            this.Moved.Clear();
            this.Derived.Clear();
            this.Buckets.Clear();
            this.used = 0;
            this.Rows.Clear();
            this.rowsUsed = 0;
        }

        // A walk's rows, copied into a pooled list; a subject already kept keeps its first copy, but for a sited one, which gives way.
        internal void KeepRow(BoundType subject, ReadOnlySpan<PremiseRow> rows, ICheckCause? limit, bool sited)
        {
            if (this.Rows.TryGetValue(subject, out var first) && (sited || !first.Sited))
            {
                return;
            }

            var copy = this.TakeRows();
            copy.AddRange(rows);
            this.Rows[subject] = new(copy, limit, sited);
        }

        internal void KeepDerived(BoundType key, List<PremiseRow> rows)
        {
            var copy = this.TakeRows();
            copy.AddRange(rows);
            this.Derived.Add(key, copy);
        }

        // A derived row that the view reads at the Type of `key`: whether it is new or stronger.
        internal bool Move(BoundType key, in PremiseRow row)
        {
            if (!this.Moved.TryGetValue(key, out var rows))
            {
                this.Moved.Add(key, rows = this.TakeRows());
            }

            this.Readings = true;
            return AddRow(rows, 0, row);
        }

        // One fact of an environment of the view in its own kind's bucket under the subject key of `at` (a projection's declaration
        // and receiver, else the Type; its filing atom's subject, FilingAtom, or its class key): `raw` as the environment holds it (its
        // availability), `fact` as the index reads it. A fact with a row atom (RowAtom) is in its kind's row, a negated atom in the
        // Not row (R7-C2c2 c2-5b2), and a row kind's bucket keeps one order whatever the premises' (the class header's Invariants:
        // a row's Source): a fact whose filing atom's subject has the bucket's key before one under its class key or its reading's
        // subject, then Binding.TypeIdentity's Order of the atoms' subjects; equal subjects keep their arrival. Another kind's bucket
        // keeps its environment's order, which its readers' pairs read (ValidateAssociatedOverlapAgreement: each identity with those
        // before it).
        internal void Add(BindingScope scope, BoundConstraint raw, BoundConstraint fact, BoundType at, TyCtxt types)
        {
            var own = SubjectKey(at, types);
            var key = (scope, fact.Kind, own.Symbol, own.Type);
            if (!this.Buckets.TryGetValue(key, out var list))
            {
                if (this.used == this.lists.Count)
                {
                    this.lists.Add(new());
                }

                list = this.lists[this.used++];
                list.Clear();
                this.Buckets[key] = list;
            }

            var position = RowAtom(fact) is not null ? 0 : list.Count;
            for (var end = list.Count; position < end;)
            {
                var middle = (position + end) >> 1;
                if (Before(FilingAtom(raw).Subject!, FilingAtom(list[middle].Raw).Subject!))
                {
                    end = middle;
                }
                else
                {
                    position = middle + 1;
                }
            }

            list.Insert(position, (raw, fact));
            this.Readings |= !ReferenceEquals(raw, fact);
            this.Patterns |= IsFamilyPattern(at);

            bool Before(BoundType subject, BoundType other) => Own(subject) != Own(other) ? Own(subject) : Order(subject, other) < 0;

            bool Own(BoundType subject) => SubjectKey(subject, types) == own;
        }

        // The atom whose subject a fact is filed under, Add's order's own subject: its row atom (RowAtom), else the
        // fact itself (a TypeIdentity or Semantics fact, filed under its written subject: IndexWritten). The bucket's kind is the
        // fact's own (Add): a negation's is Not, whatever its atom's (R7-C2c2 c2-5b2).
        private static BoundConstraint FilingAtom(BoundConstraint fact) => RowAtom(fact) ?? fact;

        private List<PremiseRow> TakeRows()
        {
            if (this.rowsUsed == this.rowLists.Count)
            {
                this.rowLists.Add(new());
            }

            var rows = this.rowLists[this.rowsUsed++];
            rows.Clear();
            return rows;
        }
    }
}
