// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding.ContractSolver's derived conformances (the entry file states the contract; PLAN G3285, G170).
// - Responsibility: the conformances that a scope's supply gives and its list does not hold (SPEC 8.3.2). The list (SupplyScope) holds the written
//   premises, the first step of each, and deeper what a question cannot find from its subject: whatever is no conformance, and each conformance
//   to a Contract that leads to such a fact (Tells). A conformance `P.q is E` that leads to conformances alone is found here from `P is D` and
//   D's clause on `Self.q`: the declarations have it, so a list of it would only repeat them, in every scope that has the premise.
// - Inputs: the listed rows (AddListedRows), the clauses of the Contracts (ContractSupply), the request's identity classes.
// - Outputs: rows of a subject beside its listed ones (AddRows), those that the view moves to another Type (IndexMoved); the supply of a scope,
//   conformance by conformance, for what a callee's contract hands (HandedSignatures); the references given to a Type by the
//   declarations alone (SuppliedReferences), for the Origin premises.
// - Invariants: an answer is a function of the view's facts, the declarations and the table, so no order of uses shows. Nothing is written
//   in an environment. No Contract supplies itself again (CheckRecursiveContracts), so each walk ends, each (Type, Contract) once; before the
//   Contracts are checked a supply that comes through its own Contract ends there, as SupplyScope's does.
// - Prohibitions: a walk demands nothing (no request, no judgment, no normalization); it derives no fact but a conformance.
public sealed partial class Binding
{
    // The walk's nodes, each the asked class's key or a prefix of a projection of a node's class, by key; its rows; and the Contract rows still to be read,
    // each with the one it comes from. Scratch of one walk: a walk starts no other.
    private readonly Dictionary<BoundType, int> derivedNodes = new(ReferenceEqualityComparer.Instance);
    private readonly List<(BoundType Type, BoundType Key)> derivedTypes = new();
    private readonly List<List<PremiseRow>> derivedRows = new();
    private readonly List<(int Node, PremiseRow Row, int From)> derivedQueue = new();
    private readonly List<BoundType> derivedMembers = new(); // a node's members, or the prefixes to be read (SuppliedReferences); each use clears it first
    private readonly List<BoundType> movedSeeds = new(); // IndexMoved's Types, each asked in every round
    private readonly List<PremiseRow> movedRows = new(); // one of them's rows
    private readonly List<(BoundType Subject, BindingSymbol Contract)> suppliedConformances = new(); // HandedSignatures' walk, a queue

    private readonly List<BindingSymbol> suppliedReferences = new(); // AddSuppliedPremises' answers, a stack of ranges
    private readonly List<(BindingSymbol Contract, bool Listed)> references = new(); // SuppliedReferences' answers for one state of a view, each Type's a range
    private readonly Dictionary<BoundType, (int Start, int Count)> referencesAt = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundType> contractTypes = new(); // AddInstancePremises' Types
    private readonly HashSet<BoundType> namedTypes = new(ReferenceEqualityComparer.Instance); // AddNamedPremises' Types

    // Whether a Contract leads to a fact that the list must hold (Tells), to a callable (Hands) and to an Origin premise (Ties): "yes" for good, "no" for the clauses bound then.
    private readonly Dictionary<BindingSymbol, (int Clauses, bool Leads)> tellingContracts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BindingSymbol, (int Clauses, bool Leads)> handingContracts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BindingSymbol, (int Clauses, bool Leads)> tyingContracts = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<BindingSymbol> leadsMet = new(ReferenceEqualityComparer.Instance);
    private readonly List<(BindingSymbol Contract, int From)> leadsWalk = new();
    private (BindingScope? Scope, int Serial) referencesView; // the view that they are of

    // Whether the walk so far is a function of its view: every availability it read was Complete, and it did nothing for its asker's site alone.
    private bool WalkRepeats => this.enumerateCompletion == Completion.Complete && !this.enumerateSited;

    // SPEC 8.3.2: whether what `contract` supplies, at any depth, holds a fact that is no conformance of Self or of an associated Type of Self: a Type identity, a
    // negation, a Semantics or Callable premise, `or`, a fact about another Type (a longer path among them), a family's pattern, or what an arithmetic
    // Contract brings. So each derived conformance is one step from its subject or from the subject's own.
    private bool Tells(BindingSymbol contract) => this.Leads(contract, this.tellingContracts, static (binding, shape) => binding.TellsItself(shape));

    // Whether a Contract that `contract` supplies, itself among them, requires a function or a Property (SPEC 15.6.4: what it hands a body that may call it).
    private bool Hands(BindingSymbol contract) => this.Leads(contract, this.handingContracts, static (_, shape) => shape.RequirementStorage.Count != 0);

    // Whether a Contract that `contract` supplies, itself among them, can bring an Origin premise at its subject (SPEC 15.2.3; AddContractFact): one with
    // arguments, or Owned.
    private bool Ties(BindingSymbol contract) => this.Leads(contract, this.tyingContracts, static (binding, shape) => HasArguments(shape.Symbol) || ReferenceEquals(shape.Symbol, binding.Library.Owned));

    private bool Ties(BoundConstraint premise) => premise.Kind == ConstraintKind.And ? this.Ties(premise.Left!) || this.Ties(premise.Right!) : this.Ties(premise.Contract!);

    // Whether a Contract declaration that `contract` leads to by its supply `ends` the search. One walk over the declarations, each once, with no depth.
    private bool Leads(BindingSymbol contract, Dictionary<BindingSymbol, (int Clauses, bool Leads)> known, Func<Binding, BoundContract, bool> ends)
    {
        if (HirTables.Symbol(contract.Declaration) is not { Contract: not null } declaration)
        {
            return false;
        }

        if (Known(declaration) is { } answer)
        {
            return answer;
        }

        try
        {
            this.leadsMet.Add(declaration);
            this.leadsWalk.Add((declaration, -1));
            for (var at = 0; at < this.leadsWalk.Count; at++)
            {
                var shape = this.leadsWalk[at].Contract.Contract!;
                if (Known(shape.Symbol) == true || ends(this, shape))
                {
                    for (var up = at; up >= 0; up = this.leadsWalk[up].From)
                    {
                        known[this.leadsWalk[up].Contract] = (this.contractClauses, true);
                    }

                    return true;
                }

                for (var i = 0; i < shape.Ancestors.Count; i++)
                {
                    this.Lead(shape.Ancestors[i], at);
                }

                for (var i = 0; i < shape.ClauseStorage.Count; i++)
                {
                    var first = this.SuppliedConjuncts(shape.ClauseStorage[i]);
                    for (var c = first; c < this.conjuncts.Count; c++)
                    {
                        if (this.conjuncts[c] is { Kind: ConstraintKind.Contract, Contract: { } reference })
                        {
                            this.Lead(reference, at);
                        }
                    }

                    this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
                }
            }

            foreach (var (met, _) in this.leadsWalk)
            {
                known[met] = (this.contractClauses, false);
            }

            return false;
        }
        finally
        {
            this.leadsMet.Clear();
            this.leadsWalk.Clear();
        }

        bool? Known(BindingSymbol symbol) => known.TryGetValue(symbol, out var kept) && (kept.Leads || kept.Clauses == this.contractClauses) ? kept.Leads : null;
    }

    private void Lead(BindingSymbol reference, int from)
    {
        if (HirTables.Symbol(reference.Declaration) is { Contract: not null } declaration && this.leadsMet.Add(declaration))
        {
            this.leadsWalk.Add((declaration, from));
        }
    }

    // A pass starts: what the declarations said is asked again.
    private void ForgetSupplies()
    {
        this.tellingContracts.Clear();
        this.handingContracts.Clear();
        this.tyingContracts.Clear();
        this.references.Clear();
        this.referencesAt.Clear();
        this.referencesView = default;
    }

    // The conjuncts of what a Contract's clause supplies, on `conjuncts` from the returned place.
    private int SuppliedConjuncts(IsKoto clause)
    {
        var first = this.conjuncts.Count;
        if (HirTables.Constraint(clause) is { } constraint && this.RolePart(clause, constraint, RoleColumn.Supplied) is { } supplied)
        {
            AddConjuncts(this.conjuncts, supplied);
        }

        return first;
    }

    private bool TellsItself(BoundContract shape)
    {
        var tells = ArithmeticContractSyntax.Identity(shape.Symbol) is not null;
        for (var i = 0; !tells && i < shape.ClauseStorage.Count; i++)
        {
            var first = this.SuppliedConjuncts(shape.ClauseStorage[i]);
            for (var c = first; !tells && c < this.conjuncts.Count; c++)
            {
                tells = this.conjuncts[c] is not { Kind: ConstraintKind.Contract, Contract: not null, Subject: { } subject } ||
                    !IsContractSelf(subject is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: 0 } ? subject.Components[0] : subject);
            }

            this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
        }

        return tells;
    }

    // Whether the list leaves out `premise`, a conformance that one of `self`, itself supplied, gives `self` or an associated Type of it (SupplyScope): its
    // reader finds it from there. What stands at a family's pattern is listed, since each application of the family is asked by another subject (FactAt).
    private bool Derives(BoundConstraint premise, BoundType self)
    {
        return premise.Kind == ConstraintKind.And ? this.Derives(premise.Left!, self) && this.Derives(premise.Right!, self)
            : premise is { Kind: ConstraintKind.Contract, Contract: { } contract, Subject: { } subject } && Own(subject) && !IsFamilyPattern(subject) && !this.Tells(contract);

        bool Own(BoundType subject)
            => ReferenceEquals(subject, self) || (subject is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: 0 } && ReferenceEquals(subject.Components[0], self));
    }

    // The rows of `subject` in the view, listed and derived, each once from `start`: the request's walk (FirstRows).
    private void AddRows(BoundType subject, BoundType key, EvidenceView view, ViewIndex index, List<PremiseRow> into, int start)
    {
        this.AddListedRows(subject, key, view, index, into, start);
        if (index.Unlisted)
        {
            this.AddClassRows(key, view, index, into, start);
        }
    }

    // The rows of the class of `key`, by one walk from the key, whichever of its Types asks: a Kept entry keeps them (ViewIndex.Derived) under the
    // conditions of the kept rows (the entry file's Kept rows), each with its own limit.
    private void AddClassRows(BoundType key, EvidenceView view, ViewIndex index, List<PremiseRow> into, int start)
    {
        var keeps = index.Kept && this.KeptRegion && this.enumerateDepth == 1;
        try
        {
            if (!keeps || !index.Derived.TryGetValue(key, out var rows))
            {
                this.OpenNodes(key, this.enumerateClasses);
                this.ClassRowWork += this.derivedTypes.Count;
                for (var n = 0; n < this.derivedTypes.Count; n++)
                {
                    this.AddListedRows(this.derivedTypes[n].Type, this.derivedTypes[n].Key, view, index, this.derivedRows[n], 0);
                }

                this.Saturate(view.Premises, this.enumerateClasses);
                rows = this.derivedRows[0];
                if (keeps && this.WalkRepeats)
                {
                    index.KeepDerived(key, rows);
                }
            }

            foreach (var row in rows)
            {
                AddRow(into, start, row);
            }
        }
        finally
        {
            this.CloseNodes();
        }
    }

    // Whether the view leaves out of its lists a conformance that can bring an Origin premise.
    private bool LacksTies(BindingScope scope)
    {
        var ties = false;
        for (var at = scope; at is not null && !ties; at = at.Parent)
        {
            ties = at.Constraints is { UnlistedTies: true };
        }

        return ties && this.contractsChecked;
    }

    // SPEC 8.3.2 by the declarations alone: the Contract references that the facts from `scope` outward give the projection `subject` and no list holds, into `into`:
    // no class, no normalized fact and no availability is read (a failed fact has its own record), so an Origin premise that names one rests on
    // no identity and waits for no table. The references of a Type are read once for one state of a view, each prefix's before.
    private void SuppliedReferences(BoundType subject, BindingScope scope, List<BindingSymbol> into)
    {
        if (!this.LacksTies(scope))
        {
            return;
        }

        var view = (scope, SerialOf(scope));
        if (this.referencesView != view)
        {
            this.references.Clear();
            this.referencesAt.Clear();
            this.referencesView = view;
        }

        this.derivedMembers.Clear();
        for (var at = subject; !this.referencesAt.ContainsKey(at); at = at.Components[0])
        {
            this.derivedMembers.Add(at);
            if (at.Kind != BoundTypeKind.AssociatedProjection)
            {
                break;
            }
        }

        for (var i = this.derivedMembers.Count - 1; i >= 0; i--)
        {
            this.ReadReferences(this.derivedMembers[i], scope);
        }

        var (start, count) = this.referencesAt[subject];
        for (var i = start; i < start + count; i++)
        {
            if (!this.references[i].Listed)
            {
                into.Add(this.references[i].Contract);
            }
        }
    }

    // The references of `type`, listed and supplied, onto `references`: what those of its subject give it, then what its own give it.
    private void ReadReferences(BoundType type, BindingScope scope)
    {
        var start = this.references.Count;
        for (var at = scope; at is not null; at = at.Parent)
        {
            for (var place = at.Constraints?.FirstOf(type) ?? -1; place >= 0;)
            {
                (var fact, place) = at.Constraints!.ContractFact(place);
                Add(fact.Contract!, listed: true);
            }
        }

        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            var (first, count) = this.referencesAt[type.Components[0]];
            for (var i = first; i < first + count; i++)
            {
                Supply(this.references[i].Contract, type.Components[0]);
            }
        }

        for (var i = start; i < this.references.Count; i++)
        {
            Supply(this.references[i].Contract, type);
        }

        this.referencesAt.Add(type, (start, this.references.Count - start));

        void Supply(BindingSymbol contract, BoundType self)
        {
            foreach (var (ancestor, declaration, premise, clause) in new ContractSupply(this, contract.Contract!, self, scope))
            {
                if (premise is null)
                {
                    if (ancestor >= 0 && ReferenceEquals(self, type))
                    {
                        Add(declaration.Symbol, listed: false);
                    }

                    continue;
                }

                var first = this.conjuncts.Count;
                AddConjuncts(this.conjuncts, premise);
                for (var c = first; c < this.conjuncts.Count; c++)
                {
                    if (this.conjuncts[c] is { Kind: ConstraintKind.Contract, Contract: { } supplied, Subject: { } at } && ReferenceEquals(at, type) && this.RefusedClause(clause) is null)
                    {
                        Add(supplied, listed: false);
                    }
                }

                this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
            }
        }

        void Add(BindingSymbol contract, bool listed)
        {
            for (var i = start; i < this.references.Count; i++)
            {
                if (ReferenceEquals(this.references[i].Contract, contract))
                {
                    return;
                }
            }

            this.references.Add((contract, listed));
        }
    }

    // The walk's nodes: `key`, and by class each prefix of every projection that a node may be written as.
    private void OpenNodes(BoundType key, IdentityClasses? classes)
    {
        this.AddNode(key, key);
        for (var n = 0; n < this.derivedTypes.Count; n++)
        {
            this.derivedMembers.Clear();
            this.derivedMembers.Add(this.derivedTypes[n].Type);
            classes?.ProjectionMembers(this.derivedTypes[n].Type, this.derivedMembers);
            foreach (var member in this.derivedMembers)
            {
                if (member.Kind == BoundTypeKind.AssociatedProjection)
                {
                    this.AddNode(member.Components[0], this.RequestKey(member.Components[0], classes));
                }
            }
        }
    }

    private void AddNode(BoundType type, BoundType key)
    {
        if (!this.derivedNodes.TryAdd(key, this.derivedTypes.Count))
        {
            return;
        }

        if (this.derivedRows.Count == this.derivedTypes.Count)
        {
            this.derivedRows.Add(new());
        }

        this.derivedTypes.Add((type, key));
    }

    private void CloseNodes()
    {
        for (var n = 0; n < this.derivedTypes.Count; n++)
        {
            this.derivedRows[n].Clear();
        }

        this.derivedNodes.Clear();
        this.derivedTypes.Clear();
        this.derivedQueue.Clear();
    }

    // What the nodes' Contract rows supply to the nodes, until no row is new: a row found for a node that was read already is read again at it. A clause that its Contract's
    // own view refuses gives its row and nothing below it.
    private void Saturate(BindingScope scope, IdentityClasses? classes)
    {
        for (var n = 0; n < this.derivedTypes.Count; n++)
        {
            foreach (var row in this.derivedRows[n])
            {
                this.Read(n, row, -1);
            }
        }

        for (var at = 0; at < this.derivedQueue.Count; at++)
        {
            var (node, row, _) = this.derivedQueue[at];
            var self = this.derivedTypes[node].Type;
            foreach (var (ancestor, declaration, premise, clause) in new ContractSupply(this, row.Symbol!.Contract!, self, scope))
            {
                if (premise is null)
                {
                    if (ancestor >= 0)
                    {
                        this.Derive(at, node, declaration.Symbol, null);
                    }

                    continue;
                }

                var first = this.conjuncts.Count;
                AddConjuncts(this.conjuncts, premise);
                for (var c = first; c < this.conjuncts.Count; c++)
                {
                    if (this.conjuncts[c] is { Kind: ConstraintKind.Contract, Contract: { } contract, Subject: { } subject } &&
                        this.derivedNodes.TryGetValue(this.RequestKey(subject, classes), out var target))
                    {
                        this.Derive(at, target, contract, clause);
                    }
                }

                this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
            }
        }
    }

    // One derived row: `contract` at `node`, from the row at `from` in the queue by `clause` (null: an ancestor's). It stands where that row, the clause and its own Contract do.
    private void Derive(int from, int node, BindingSymbol contract, IsKoto? clause)
    {
        var source = this.derivedQueue[from].Row;
        var refused = this.RefusedClause(clause);
        var row = new PremiseRow(contract, this.AvailableRow(contract, source, refused, out var limit)) { Stated = source.Stated, Limit = limit };
        if (AddRow(this.derivedRows[node], 0, row) && refused is null)
        {
            this.Read(node, row, from);
        }
    }

    // Whether a conformance to `contract` that `source` supplies by a clause (`refused`: what its refusal rests on) stands, and what it rests on if not.
    private bool AvailableRow(BindingSymbol contract, in PremiseRow source, PremiseFailure? refused, out ICheckCause? limit)
    {
        var outer = this.SetAsideLimit();
        var available = this.WalkAvailable(this.AvailableContractPremise(contract, out var read), read) && source.Available && refused is null;
        limit = available ? null : source.Limit ?? refused ?? this.ScopeReads.Limit;
        this.ScopeReads.Limit = outer;
        return available;
    }

    // A Contract row to be read, but, until the Contracts are checked, one that comes through its own Contract.
    private void Read(int node, PremiseRow row, int from)
    {
        if (row.Symbol?.Contract is null)
        {
            return;
        }

        for (var at = from; !this.contractsChecked && at >= 0; at = this.derivedQueue[at].From)
        {
            if (ReferenceEquals(this.derivedQueue[at].Row.Symbol!.Declaration, row.Symbol.Declaration))
            {
                return;
            }
        }

        this.derivedQueue.Add((node, row, from));
    }

    // SPEC 8.2.3 ("a Contract fact about a Type is evidence for an identical one, also where that Type is constructed"): the derived conformances that the view
    // reads at another Type. `T.(J).W is Box<U>` makes `T.(J).W.(K).X` the U that Box binds, which nothing leads back from: so each constructed Type
    // that has rows, a fact's subject or a member of a class with a projection, gives its derived conformances here, read in the view (Reading, IndexNormalized's), and one whose
    // subject is another Type is filed there (ViewIndex.Moved). A filed row can give a constructed Type a row, so all are asked again until none
    // is new; the pairs of a Type and a Contract are finite, since no Contract supplies itself again.
    private bool IndexMoved(ViewIndex index, EvidenceView view, ref int? serial)
    {
        if (!index.Unlisted)
        {
            return true;
        }

        var seeds = this.movedSeeds.Count;
        foreach (var bucket in index.Buckets.Keys)
        {
            if (bucket is { Kind: ConstraintKind.Contract, Symbol: null, Type: { } type })
            {
                this.AddSeed(type, seeds);
            }
        }

        this.enumerateClasses?.ConstructedMembers(this.movedSeeds);
        if (this.movedSeeds.Count == seeds)
        {
            return true;
        }

        var (completion, sited) = (this.enumerateCompletion, this.enumerateSited);
        (this.enumerateCompletion, this.enumerateSited) = (Completion.Complete, false);
        try
        {
            for (var moved = true; moved;)
            {
                moved = false;
                for (var s = seeds; s < this.movedSeeds.Count; s++)
                {
                    moved |= this.MoveRows(this.movedSeeds[s], seeds, index, view, ref serial);
                }
            }

            return this.WalkRepeats;
        }
        finally
        {
            this.movedSeeds.RemoveRange(seeds, this.movedSeeds.Count - seeds);
            (this.enumerateCompletion, this.enumerateSited) = (completion, sited);
        }
    }

    private void AddSeed(BoundType type, int seeds)
    {
        if (type.Kind is not (BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection) && !IsContractSelf(type) && this.movedSeeds.IndexOf(type, seeds) < 0)
        {
            this.movedSeeds.Add(type);
        }
    }

    // One round of IndexMoved at the constructed Type `type`: whether a row was filed that is new.
    private bool MoveRows(BoundType type, int seeds, ViewIndex index, EvidenceView view, ref int? serial)
    {
        var (start, first, moved) = (this.movedRows.Count, this.conjuncts.Count, false);
        this.AddRows(type, this.RequestKey(type, this.enumerateClasses), view, index, this.movedRows, start);
        for (var r = start; r < this.movedRows.Count; r++)
        {
            if (this.movedRows[r] is not { Symbol.Contract: { } shape } row)
            {
                continue;
            }

            foreach (var (_, _, premise, clause) in new ContractSupply(this, shape, type, view.Premises))
            {
                if (premise is null)
                {
                    continue;
                }

                var refused = this.RefusedClause(clause);
                AddConjuncts(this.conjuncts, premise);
                for (var c = first; c < this.conjuncts.Count; c++)
                {
                    if (this.conjuncts[c] is { Kind: ConstraintKind.Contract, Contract: { } contract, Subject: { } subject } fact && !ReferenceEquals(subject, type) &&
                        this.Reading(fact, view.Premises, ref serial) is { Kind: ConstraintKind.Contract, Contract: { } read, Subject: { } at } && !ReferenceEquals(at, subject))
                    {
                        var available = this.AvailableRow(contract, row, refused, out var limit);
                        moved |= index.Move(this.RequestKey(at, this.enumerateClasses), new(read, available) { Stated = row.Stated, Limit = limit });
                        this.AddSeed(at, seeds);
                    }
                }

                this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
            }
        }

        this.movedRows.RemoveRange(start, this.movedRows.Count - start);
        return moved;
    }
}
