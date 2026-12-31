// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding.ContractSolver's look-up (the entry file states the contract): the requests for the rows of a subject (FirstRows, which every reader reads; PremiseRows,
// the candidate readers'), their shared frame (RowsRequest, PrepareRows, DropOwnedEntries), the view's index, Closure(view) (IndexOf, IndexWritten,
// IndexNormalized, ViewIndex; a closure validator's read, BeginClosureRead to EndClosureRead; ClearClosure), the kept rows (ViewIndex.Rows: KeepRows,
// ReadKept, ForgetKeptTables) and the premise-row locator that a record reads (PremiseUse).
public sealed partial class Binding
{
    // Closure(view) (the class header's): the entries the outermost request formed (dropped when it returns unless Kept); the running
    // pass's entry of each view and its free entries, each with its lists and their capacity, are the pass's part's, handed over by
    // EnterPass (enumerateIndex, enumerateIndexPool below; PassPart.EnumerateIndex, PassPart.EnumerateIndexPool).
    private readonly List<EvidenceView> enumerateOwned = new();
    private readonly List<(BindingScope Scope, BoundConstraint Raw, BoundConstraint Fact, BoundType At)> enumerateNormalized = new();
    private readonly List<PremiseRow> premiseRows = new(); // FirstRows' readers' rows, a stack of ranges
    private readonly Dictionary<(BindingSymbol? Contract, BoundConstraint? Clause, BindingScope? Stated), int> premiseRowsAt = new(); // where the running look-up's rows stand (AddPremiseRow)
    private readonly List<BoundType> enumerateSpellings = new(); // AddSpellings' projections, a stack of ranges
    private readonly List<FoundFact> foundFacts = new(); // what the look-ups in progress have found, a stack of ranges (AddRows)
    private Dictionary<EvidenceView, ViewIndex> enumerateIndex; // The running pass's Closure(view) entries.
    private Stack<ViewIndex> enumerateIndexPool; // The running pass's free entries.
    private int enumerateWalking;
    private int enumerateRequests; // the requests in progress: one may stand inside another (AddRows)
    private int enumerateOutermost; // the number of the outermost one

    // The outermost request's own scratch value (the class header's Kept rows): the meet of its look-up's availability reads (WalkAvailable),
    // set at each outermost look-up's start and read at its end; no collection, so no store the library-layer dump lists.
    private Completion enumerateCompletion;

    // Whether the outermost look-up did what its request's site alone shows (KeepRows' `sited`; with the limit it wrote): a read of a Refuted
    // source, a limit but in the source's own check (AvailableContractPremise; read from the code: no program found needs this one). Set false
    // at each look-up's start (FirstRows).
    private bool enumerateSited;
    private IdentityClasses? enumerateClasses; // R7-C2c2: the current request's view's identity classes, or null

    // The scaling rows' measure: the pairs Closure(view)'s entries indexed in this compilation, in every row (a fact of a row kind,
    // TypeIdentity or Semantics as written; a row kind's fact under its class key and as read), the validators' entries included.
    internal int ClosureIndexWork { get; private set; }

    /// <summary>The binding grounds of one identity table on one chain (SPEC 8.3.3 Limits; IdentityClasses.Cut), and the rounds of ContractTypes' closed read.</summary>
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

    // R7-C2c2 c2-3b: the request boundary of every reader of the rows: those of `subject` and of its class key under
    // the premises of `scope`, appended to `premiseRows`, each row once (AddPremiseRow), whatever their availability and kind: a function of
    // (subject, view). A kept hit reads the kept rows and joins the limit that their look-up wrote (W6, the class header's Not replayed). No row
    // is Alias and no identity is judged here (the class keys alone).
    // Returns the request's identity classes, in which PremiseRows forms its column. SPEC 8.3.3 Limits: it answers no judgment. Its rows
    // in a cut scope's view (ConstraintEnvironment.Cut) are not all: its readers return these classes, and a judgment's writer
    // whose answer the missing rows could make negative refuses (ReadIdentityLimit, G1406-64), once per reading; the adapter answers no rows
    // judgment, and neither does discovery's found member (PremiseRows), whose use is judged afterwards.
    private IdentityClasses? FirstRows(BoundType subject, BindingScope scope)
    {
        if (this.ClausesOpen && !this.readingForms)
        {
            this.SupplyOpenScopes(scope);
        }

        var (request, start) = (this.RowsRequest(subject, scope), this.premiseRows.Count);
        if (this.ReadKept(request) is { } kept)
        {
            this.premiseRows.AddRange(kept);
            return request.Classes;
        }

        var enclosing = (this.enumerateClasses, this.enumerateCompletion, this.enumerateSited, this.enumerateWalking);
        this.enumerateClasses = request.Classes;
        this.enumerateOutermost += this.enumerateRequests++ == 0 ? 1 : 0;
        try
        {
            var (index, keep) = this.PrepareRows(request);
            (this.enumerateCompletion, this.enumerateSited) = (Completion.Complete, false);
            var outer = this.SetAsideLimit();
            this.AddRows(subject, request.Key, request.View, index);

            // SPEC 23.1.2: a projection reads its prefix's conformance, so what is asked of it rests on a refused premise about the prefix too.
            var own = this.premiseRows.Count;
            for (var at = subject; this.premiseFailures != 0 && at.Kind == BoundTypeKind.AssociatedProjection;)
            {
                at = at.Components[0];
                this.AddRows(at, this.RequestKey(at, request.Classes), request.View, index);
                this.premiseRows.RemoveRange(own, this.premiseRows.Count - own);
            }

            var limit = this.TakeOwnLimit(outer);
            if (keep && this.enumerateCompletion == Completion.Complete)
            {
                this.KeepRows(index, request, CollectionsMarshal.AsSpan(this.premiseRows)[start..], limit);
            }
        }
        finally
        {
            (this.enumerateClasses, this.enumerateCompletion, this.enumerateSited, this.enumerateWalking) = enclosing;
            if (--this.enumerateRequests == 0 && !this.readingForms)
            {
                this.DropOwnedEntries();
            }
        }

        return request.Classes;
    }

    // R7-C2c2 c2-3a: the candidate readers' rows (name discovery: FindAssociated, RequirementMember): FirstRows' rows, whatever
    // their availability (a lookup is not a proof: the use is judged, SPEC 9.6, 8.5.2), with one non-Alias row per Contract
    // (FormAliases). Returns FirstRows' classes, which a miss's writer reads (G1406-64).
    private IdentityClasses? PremiseRows(BoundType subject, BindingScope scope)
    {
        var start = this.premiseRows.Count;
        var classes = this.FirstRows(subject, scope);
        FormAliases(this.premiseRows, start, classes);
        return classes;
    }

    // PLAN G2646: whether the premises of `scope` supply `subject` a conformance to the Contract `declaration` with any arguments, or to one
    // that refines it: the compiler's own question (an index without a key, SPEC 4.7.1; an operator's Contract, 13.3.4; a recursive
    // Contract, 8.3.3), about no atom, so none of Supply's. An unfound one at a Limited reading is refused as Supply's is.
    private bool PremiseRefinesDeclaration(BoundType subject, Koto declaration, BindingScope scope)
    {
        var start = this.premiseRows.Count;
        var classes = this.FirstRows(subject, scope);
        var found = false;
        for (var i = start; !found && i < this.premiseRows.Count; i++)
        {
            found = this.premiseRows[i] is { Available: true, Symbol: { } row } && RefinesDeclaration(row, declaration);
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        if (!found && !this.readingForms)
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

    // A request's terms (RowsTerms, FirstRows'), as `scope` asks for the rows of `subject`. R7-C2c2: a request keys its
    // subject and its view's facts by the view's identity classes (SPEC 8.2.3), whatever the table's finality; finality decides
    // only whether the rows and the view's entry may be kept for a later request.
    private RowsTerms RowsRequest(BoundType subject, BindingScope scope)
    {
        if (this.enumerateWalking > 0)
        {
            throw new InvalidOperationException($"A request for the rows of `{subject}` entered from a look-up's rows or a closure validator's read (InternalInvariant; R7-C2a).");
        }

        var classes = this.RequestClasses(scope);
        var final = classes is null ? !HasClassDomain(scope) : classes.Final;
        var view = this.ViewOf(classes is null && final ? Stating(scope) : scope);
        return new(scope, subject, this.RequestKey(subject, classes), view, SerialOf(view.Premises), classes, final);
    }

    // The request over its scope's own view: where the rows of a sited walk stand (KeepRows).
    private RowsTerms AtOwnView(RowsTerms request) => request with { View = this.ViewOf(request.Scope), Serial = SerialOf(request.Scope) };

    // The kept rows (KeepRows) that answer an outermost request, or null: its view's entry's, but a sited look-up's
    // only to the scope that asked, else its scope's own entry's. The limit their look-up wrote is joined (W6, the class header's Not replayed).
    private List<PremiseRow>? ReadKept(RowsTerms request)
    {
        if (this.readingForms || !this.KeptRegion || !request.Final)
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

    // An entered request's preparation: the view's entry in Closure(view) and the readings that can be among the request's rows (RowsTerms.Contracts), unless
    // they stand in it: the outermost request in progress formed them, or it is Kept and they may be read (an entry's readings are read only in KeptRegion,
    // R7-M20: outside it an outermost request forms its own). The entry is Kept when every reading the preparation formed was kept and the request's class
    // keys are final (R7-C2e2-1's N1). Returns the entry and whether the rows may be kept: in the kept region, over a Kept entry and a preparation that
    // formed no reading (every reading it read was a kept one).
    private (ViewIndex Index, bool Keep) PrepareRows(RowsTerms request)
    {
        var index = this.IndexOf(request.View, request.Serial, request.Final);

        // The look-up demands nothing, so a nested demand comes from a reading that is being formed (FormReading): it reads the written facts alone. The
        // request's premises are the view it took: a demand of its preparation that moved them is a builder's broken contract.
        if (this.readingForms)
        {
            return (index, false);
        }

        var keep = this.KeptRegion;
        if ((request.Contracts && !index.Contracts) || (index.Request != this.enumerateOutermost && !(index.Kept && (keep || !index.Readings))))
        {
            index.DropReadings();
            (index.Request, index.Contracts) = (this.enumerateOutermost, request.Contracts);
            var (formations, stores) = (this.readingFormations, this.readingStores);
            if (this.IndexNormalized(index, request) != request.Serial)
            {
                throw new InvalidOperationException($"The preparation of the request for `{request.Subject}` moved its own view (InternalInvariant; R7-C2a).");
            }

            keep &= formations == this.readingFormations; // Every reading of the preparation was a kept one.

            // Every reading it formed was kept, and its class keys are final (R7-C2e2-1's N1).
            index.Kept = request.Final && this.readingFormations - formations == this.readingStores - stores;
        }

        return (index, keep && index.Kept);
    }

    // The outermost look-up's rows, kept in its view's Kept entry by the request's subject, with the first proof limit it wrote (W6, the
    // class header's Not replayed), which a read of them joins. A sited look-up (enumerateSited, or it wrote a limit) says more than a function of the
    // view: its rows are kept for the asking scope alone, over a view the scope shares (Stating) in an entry of its own, so
    // the first request of each scope makes its own look-up's records.
    private void KeepRows(ViewIndex index, RowsTerms request, ReadOnlySpan<PremiseRow> rows, ICheckCause? limit)
    {
        var sited = this.enumerateSited || limit is not null;
        if (sited && !request.Own)
        {
            var own = this.AtOwnView(request);
            index = this.IndexOf(own.View, own.Serial, own.Final);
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
    // facts and, where the asker's classes are the view's, their keys; it goes with the outermost request unless those are final (`final`).
    private ViewIndex IndexOf(EvidenceView view, int serial, bool final)
    {
        if (this.enumerateIndex.TryGetValue(view, out var index) && index.Serial == serial)
        {
            return index;
        }

        index ??= this.enumerateIndexPool.Count != 0 ? this.enumerateIndexPool.Pop() : new();
        index.Open(serial, final);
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

            foreach (var fact in environment.Facts)
            {
                if (RowAtom(fact) is { Subject: { } subject })
                {
                    index.Add(scope, fact, fact, this.SubjectKey(subject), this);
                    this.ClosureIndexWork++;
                }
                else if (fact is { Kind: ConstraintKind.TypeIdentity or ConstraintKind.Semantics, Subject: not null })
                {
                    index.Add(scope, fact, fact, this.SubjectKey(fact.Subject), this);
                    this.ClosureIndexWork++;
                }
            }
        }

        this.IndexClassKeys(index, view);
    }

    // The view's facts with a row atom (RowAtom) whose subject has another key by the open table's classes (enumerateClasses; SubjectKey), filed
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
                if (RowAtom(fact) is { Subject: { } subject } && this.SubjectKey(subject, classes) is var key && key != this.SubjectKey(subject))
                {
                    index.Add(scope, fact, fact, key, this);
                    this.ClosureIndexWork++;
                }
            }
        }
    }

    // A closure validator's read of the view `scope` denotes (the class header's Readers): outside any request, and until
    // EndClosureRead nothing may start one. The entry is a Kept one or the read's own.
    private ViewIndex BeginClosureRead(BindingScope scope)
    {
        if (this.readingForms || this.enumerateWalking != 0)
        {
            throw new InvalidOperationException("A closure validator's read was entered from a request or another read (InternalInvariant; R7-C2e2-2).");
        }

        var index = this.IndexOf(this.ViewOf(scope), SerialOf(scope), false);
        this.enumerateWalking++;
        return index;
    }

    // The read ended: an entry it formed goes back to the pool.
    private void EndClosureRead()
    {
        this.enumerateWalking--;
        this.DropOwnedEntries();
    }

    // The outermost request returned: the entries it formed go back to the pool unless their keys are final.
    private void DropOwnedEntries()
    {
        foreach (var key in this.enumerateOwned)
        {
            if (this.enumerateIndex.TryGetValue(key, out var index) && !index.Final)
            {
                this.enumerateIndex.Remove(key);
                this.enumerateIndexPool.Push(index);
            }
        }

        this.enumerateOwned.Clear();
    }

    // The pass ended (ResetCapabilities, as the pass runs again): every entry of the pass goes back to the pass's pool.
    private void ClearClosure()
    {
        foreach (var index in this.enumerateIndex.Values)
        {
            this.enumerateIndexPool.Push(index);
        }

        this.enumerateIndex.Clear();
    }

    // The outermost request's view: each fact with a row atom whose subject can read otherwise there (R7-C2c2 c2-5c: ReadingCanDiffer, J1's test,
    // per environment, then per fact) as the view reads it (Reading, every reader's), under the reading's subject, added after all are read. A leaf row's
    // subject alone matters, since its atom is read where it is asked (RowStates). A reading's own demands are nested, so they read written
    // facts alone: the index does not depend on the order of the facts.
    private int IndexNormalized(ViewIndex index, RowsTerms request)
    {
        var view = request.View;
        int? after = index.Serial; // The loop writes nothing but through Reading.
        var typeIdentity = HasTypeIdentity(view.Premises);
        var (start, parts) = (this.enumerateNormalized.Count, this.BeginParts());
        try
        {
            for (var scope = view.Premises; scope is not null; scope = scope.Parent)
            {
                if (scope.Constraints is not { } environment || !ReadingCanDiffer(environment.ReadsView, typeIdentity))
                {
                    continue;
                }

                foreach (var fact in environment.Facts)
                {
                    // R7-M25 (D), R7-C3 C6: a Contract reading whose subject has no abstract part is not filed; a concrete constructed member's
                    // conformance is ResolveConformance's (never Unknown), so its row would repeat it or be a premise error. None is formed for a
                    // request that can meet none (RowsTerms.Contracts).
                    var contract = fact.Kind == ConstraintKind.Contract;
                    if ((!contract || request.Contracts) && RowAtom(fact) is { Subject: { } written } && ReadingCanDiffer(fact.ReadsView, contract && typeIdentity) &&
                        this.Reading(fact, view.Premises, ref after) is var normalized && !ReferenceEquals(normalized, fact) &&
                        RowAtom(normalized) is { Subject: { } subject } && (contract ? subject.HasAbstractPart : !ReferenceEquals(subject, written)))
                    {
                        this.enumerateNormalized.Add((scope, fact, normalized, subject));
                    }
                }
            }
        }
        finally
        {
            this.EndParts(parts);
        }

        for (var i = start; i < this.enumerateNormalized.Count; i++)
        {
            var (scope, raw, fact, subject) = this.enumerateNormalized[i];
            index.Add(scope, raw, fact, this.SubjectKey(subject), this);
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

        // Whether the reading of a Contract fact can be among its rows. One is filed for a subject with an abstract part alone (IndexNormalized), and it is in
        // its class's form: a class that holds a Type without one gives that Type or another such as the form, so a request about it meets none.
        internal bool Contracts => this.Subject.HasAbstractPart;
    }

    // An entry of Closure(view) (the class header's): the serial it was formed at, whether its keys are Final and it is Kept, its buckets by (chain scope,
    // kind, SubjectKey) and its kept rows by subject. Its lists stay with it, capacity kept.
    internal sealed class ViewIndex
    {
        private readonly List<List<(BoundConstraint Raw, BoundConstraint Fact)>> lists = new();
        private readonly List<List<PremiseRow>> rowLists = new();
        private readonly HashSet<List<(BoundConstraint Raw, BoundConstraint Fact)>> read = new(); // the buckets with a reading
        private int used;
        private int rowsUsed;
        private bool writtenPatterns;

        internal int Serial { get; private set; }

        // Whether the keys of its written facts are final (RowsTerms.Final): the facts and the keys then stay as long as the serial and the publication.
        internal bool Final { get; private set; }

        // Whether its readings stay with them: each is a kept one.
        internal bool Kept { get; set; }

        internal bool Readings => this.read.Count != 0;

        // The outermost request (Binding.enumerateOutermost) whose preparation formed its readings, and whether those of its Contract facts are among them.
        internal int Request { get; set; }

        internal bool Contracts { get; set; }

        // Whether a fact is filed under a family's pattern (Binding.IsFamilyPattern), which each application of it may state.
        internal bool Patterns { get; private set; }

        internal Dictionary<(BindingScope Scope, ConstraintKind Kind, int Chain, BoundType Type), List<(BoundConstraint Raw, BoundConstraint Fact)>> Buckets { get; }
            = new();

        // The kept rows (the class header's Kept rows) by the subject that asked.
        internal Dictionary<BoundType, KeptRows> Rows { get; } = new(ReferenceEqualityComparer.Instance);

        // A publication started: the entry is formed again in place at its view's next read.
        internal void Forget() => this.Serial = -1;

        internal void Open(int serial, bool final)
        {
            this.Serial = serial;
            this.Final = final;
            this.Kept = this.Contracts = false;
            this.Request = 0;
            this.read.Clear();
            this.Patterns = this.writtenPatterns = false;
            this.Buckets.Clear();
            this.used = 0;
            this.Rows.Clear();
            this.rowsUsed = 0;
        }

        // The readings of an earlier request go out: the written facts are left as they were filed.
        internal void DropReadings()
        {
            foreach (var list in this.read)
            {
                list.RemoveAll(static pair => !ReferenceEquals(pair.Raw, pair.Fact));
            }

            this.read.Clear();
            this.Patterns = this.writtenPatterns;
        }

        // A look-up's rows, copied into a pooled list; a subject already kept keeps its first copy, but for a sited one, which gives way.
        internal void KeepRow(BoundType subject, ReadOnlySpan<PremiseRow> rows, ICheckCause? limit, bool sited)
        {
            if (this.Rows.TryGetValue(subject, out var first) && (sited || !first.Sited))
            {
                return;
            }

            if (this.rowsUsed == this.rowLists.Count)
            {
                this.rowLists.Add(new(rows.Length));
            }

            var copy = this.rowLists[this.rowsUsed++];
            copy.Clear();
            copy.AddRange(rows);
            this.Rows[subject] = new(copy, limit, sited);
        }

        // One fact of an environment of the view in its own kind's bucket under `own`, the key of its filing atom's subject (FilingAtom;
        // SubjectKey, as written or by the classes): `raw` as the environment holds it (its availability), `fact` as the index reads it. A fact with a row atom (RowAtom) is in its kind's row, a negated atom in the
        // Not row (R7-C2c2 c2-5b2), and a row kind's bucket keeps one order whatever the premises' (the class header's Invariants:
        // a row's Source): a fact whose filing atom's subject has the bucket's key before one under its classes' key or its reading's
        // subject, then Binding.TypeIdentity's Order of the atoms' subjects; equal subjects keep their arrival. Another kind's bucket
        // keeps its environment's order, which its readers' pairs read (ValidateAssociatedOverlapAgreement: each identity with those
        // before it).
        internal void Add(BindingScope scope, BoundConstraint raw, BoundConstraint fact, (int Chain, BoundType Type) own, Binding binding)
        {
            var key = (scope, fact.Kind, own.Chain, own.Type);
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
            this.Patterns |= binding.IsFamilyPattern(FilingAtom(fact).Subject);
            if (ReferenceEquals(raw, fact))
            {
                this.writtenPatterns = this.Patterns;
            }
            else
            {
                this.read.Add(list);
            }

            bool Before(BoundType subject, BoundType other) => Own(subject) != Own(other) ? Own(subject) : Order(subject, other) < 0;

            bool Own(BoundType subject) => binding.SubjectKey(subject) == own;
        }

        // The atom whose subject a fact is filed under, Add's order's own subject: its row atom (RowAtom), else the
        // fact itself (a TypeIdentity or Semantics fact, filed under its written subject: IndexWritten). The bucket's kind is the
        // fact's own (Add): a negation's is Not, whatever its atom's (R7-C2c2 c2-5b2).
        private static BoundConstraint FilingAtom(BoundConstraint fact) => RowAtom(fact) ?? fact;
    }
}
