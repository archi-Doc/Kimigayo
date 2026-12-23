// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A conformance's Origin conditions (SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1, 15.6.4 step 3; the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN
// G2242).
// - Responsibility: each declared path publishes the Origin relations that its associated-Type bindings, and the Contract reference that a
//   refinement entails, read at its Type, need to be well formed and that its Type's premises do not prove
//   (PublishConformanceConditions, the column BoundConformancePath.OriginConditions); a path's conditions at a
//   Type (PathConditions) and the supplied premises (SupplyPremises), one level, which select and prove nothing (G2389, O-860 (A)):
//   OweEvidence's walk and a record's closure read them; and whoever proves
//   `T is C` in a body by a declared conformance owes them, substituted, at that use (OweEvidence), as rows of the body, which A5 judges; and a
//   Callable condition that the evidence of the use rests on supplies there what its comparison relates (SupplyCallable; SPEC 15.8.2, PLAN G3093).
// - Inputs: the pass's paths with their bindings; the use's atom as its proof read it (ConformanceInput) and the proof's own answers, the
//   selected conformance and each path's conditions, which are asked again and never carried.
// - Outputs: the column, and the rows (FormBodyRelation) with the conformance's clause related.
// - Invariants: the conditions take no part in selection, applicability or a slot's solution: they are owed after the call's solve, and one
//   can bound a local region alone. A subject that a premise of the scope proves owes nothing: whoever gave the premise did. What an atom
//   supplies to the callee (ContractSupply: its ancestors, SPEC 8.8.3; `contract Use<E>` with `E is K`, `associate Elem is K`) is owed as an
//   atom of its own. A pass that publishes no condition walks no conformance (publishesConditions), a callee's own Callable clause alone. A
//   supply is no row: it owes nothing and is no premise.
// - Temporary, until PLAN G2242's second commit: a binding that a specification of its Type writes without a projection publishes nothing,
//   its rows being judged there, as a Contract reference that the clause writes without one; a row over an abstract Type, a per-call Origin
//   or a pair layer is not published, nor the container of a reference; and a Type's formation, a family's clause, a signature's
//   projection, an intrinsic capability and what another conformance's bindings and bodies use, beside what its Contract supplies, owe
//   nothing.
// - Must not: record or fail; decide by a declaration's kind what a use is (the sites call it).
public sealed partial class Binding
{
    // The rows of each atom of the use being read, as its proof reads it: an atom that two of them rest on is walked once. An atom being
    // walked has none yet, and its depth.
    private readonly Dictionary<(BoundType Type, BindingSymbol Contract), (List<EvidenceRow>? Rows, int Depth)> evidenceRows = new();

    // SPEC 8.3.3: the declared conformances whose supply is being walked, each with the depth of its atom and its Type's height. One that is met
    // again at a Type that is no smaller supplies nothing: it was verified without itself, and a walk that followed it need not end.
    private readonly Dictionary<BoundConformance, (int Depth, int Height)> evidenceSupplies = new();

    private readonly List<EvidenceRow> noEvidence = []; // What an atom that owes nothing gives; as every list of the walk, no reader writes it.

    // SPEC 8.3.3: the least depth of an atom being walked that the walk in progress met again (int.MaxValue: none).
    private int evidenceRests = int.MaxValue;

    // Whether some path of the pass publishes a condition, or rests on a Callable one (NamesCallable), by which its use supplies. The library's do neither
    // (KimiLibraryShapeTest), so a pass that reads its frozen paths misses none.
    private bool publishesConditions;

    private int evidencePaths;

    /// <summary>Gets the paths whose conditions were read at a Type (PathConditions) in the latest pass, read by the scaling tests.</summary>
    internal int EvidencePathWork => this.evidencePaths;

    // Whether a Callable Constraint is one of `constraint`'s conjuncts; internal for KimiLibraryShapeTest.
    internal static bool NamesCallable(BoundConstraint? constraint)
        => constraint is { Kind: ConstraintKind.Callable } || (constraint is { Kind: ConstraintKind.And } && (NamesCallable(constraint.Left) || NamesCallable(constraint.Right)));

    private static List<EvidenceRow> Both(List<EvidenceRow> left, List<EvidenceRow> right) => right.Count == 0 ? left : left.Count == 0 ? right : [.. left, .. right];

    // Each row once: the parts that a Type shares give theirs at every level.
    private static void Join(List<EvidenceRow> rows, List<EvidenceRow> more)
    {
        foreach (var row in more)
        {
            if (!rows.Contains(row))
            {
                rows.Add(row);
            }
        }
    }

    // SPEC 15.3.3: the column of every declared path of the pass, once its Types and premises are formed and before any body. An inherited
    // path's is its declared path's, at the declared Self (EvidenceRows).
    private void PublishConformanceConditions()
    {
        this.publishesConditions = false;
        foreach (var path in this.impls.InPass.Paths)
        {
            path.OriginConditions.Clear();
            if (path.InheritedFrom is not null || path.Invalid)
            {
                continue;
            }

            for (var i = 0; !this.publishesConditions && i < path.Premises?.Operands.Length; i++)
            {
                this.publishesConditions = NamesCallable(HirTables.Constraint((IsKoto)path.Premises.Operands[i]));
            }

            for (var i = 0; !this.publishesConditions && path.Type.Declaration is DeclarationContainerKoto { ConstraintNodes: var clauses } && i < clauses.Count; i++)
            {
                this.publishesConditions = NamesCallable(HirTables.Constraint(clauses[i]));
            }

            for (var i = 0; !this.publishesConditions && i < path.Contract.Contract!.ClauseStorage.Count; i++)
            {
                this.publishesConditions = path.Contract.Contract.ClauseStorage[i] is { } clause && NamesCallable(HirTables.Constraint(clause));
            }

            foreach (var associated in path.Contract.Contract!.AssociatedStorage)
            {
                // The binding as formed, so that one fixed to a projection (`associate P.V is I`, a Contract's or a specification's) is the Type it stands for.
                if (path.AssociatedStorage.TryGetValue(associated, out var stored) && this.FormedBinding(path, associated) is { StoresOrigin: true } type &&
                    (stored.NamesAssociatedProjection || this.SpecificationPart(path, associated) is null))
                {
                    PublishWellFormed(path, type);
                }
            }

            // SPEC 8.4.3, 8.6.1 (the owner's O-833 (A)): the Contract reference read at the conforming Type (ReferenceOf). A part that the path's
            // own clause writes without a projection is judged there (Temporary, above).
            for (var i = 0; IsBoundContractReference(path.Contract) && i < path.Contract.Type!.Components.Count; i++)
            {
                if (!ReferenceEquals(path, path.RootPath) || path.Contract.Type.Components[i].NamesAssociatedProjection)
                {
                    PublishWellFormed(path, this.ContractType(this.ReferenceOf(path.Contract, path.Type).Components[i], path.Scope));
                }
            }
        }

        void PublishWellFormed(BoundConformancePath path, BoundType type)
        {
            if (!type.StoresOrigin)
            {
                return;
            }

            foreach (var premise in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.InferredType, null, path.Declaration, default))
            {
                Publish(path, premise.Value, premise.Substituted, premise.Condition);
                if (premise.Equality)
                {
                    Publish(path, premise.Substituted, premise.Value, premise.Condition);
                }
            }
        }

        void Publish(BoundConformancePath path, BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
        {
            if (condition == BorrowPattern.None && TypeLevel(longer) && TypeLevel(shorter) && !path.OriginConditions.Contains((longer, shorter)) &&
                !this.ProvesOriginOutlives(longer, shorter, path.Declaration, default))
            {
                path.OriginConditions.Add((longer, shorter));
                this.publishesConditions = true;
            }
        }

        // An Origin of the conforming Type or of a container of it (SPEC 8.6.1); a family's own parameter is its application's (8.5.4).
        static bool TypeLevel(BoundOrigin origin)
        {
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (!TypeLevel(origin.Operands[i]))
                {
                    return false;
                }
            }

            return origin.Kind is OriginKind.Static or OriginKind.Intersection || (origin.Kind == OriginKind.Parameter && origin.Binder is DeclarationContainerKoto);
        }
    }

    // The conditions of the conformances that prove `clauses`, a callee's own, at the use's substitution.
    private void OweEvidence(IReadOnlyList<Koto> clauses, in CallSubstitution substitution, BindingScope scope, Koto use)
    {
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is IsKoto clause && HirTables.Constraint(clause) is { } constraint && (this.publishesConditions || NamesCallable(constraint)))
            {
                this.OweEvidence(this.ContractConstraint(this.SubstituteConstraint(constraint, substitution), scope, null), scope, use);
            }
        }
    }

    // SPEC 8.8.2: those of the conformances that prove a conditional member's conditions, at its declaring Type.
    private void OweMemberEvidence(BindingSymbol member, BoundType? declaringType, BindingScope scope, Koto use)
    {
        if (this.publishesConditions && member.ConditionalDeclaration?.Operands[1] is SyntaxFormKoto premises && declaringType is not null)
        {
            foreach (var premise in premises.Operands)
            {
                if (this.SubstitutedPremise((IsKoto)premise, declaringType, scope) is { } constraint)
                {
                    this.OweEvidence(constraint, scope, use);
                }
            }
        }
    }

    // Those of the conformance that proves `type is contract`.
    private void OweEvidence(BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
    {
        if (this.publishesConditions && !type.OriginArguments.Contains(null!))
        {
            this.OweEvidence(this.InternConstraint(new(ConstraintKind.Contract, type, contract: contract)), scope, use);
        }
    }

    private void OweEvidence(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        this.evidenceRows.Clear();
        this.evidenceSupplies.Clear();
        foreach (var (longer, shorter, clause) in this.EvidenceRows(constraint, scope, OutsideInputs(use)))
        {
            this.FormBodyRelation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, longer, shorter, Clause: clause));
        }
    }

    // A conjunction owes both operands' rows; a disjunction, a negation and an identity give nothing that a conformance's binding names, nor does a
    // conformance where no path of the pass publishes a condition.
    private List<EvidenceRow> EvidenceRows(BoundConstraint constraint, BindingScope scope, Koto use) => constraint switch
    {
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => Both(this.EvidenceRows(left, scope, use), this.EvidenceRows(right, scope, use)),
        { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } when this.publishesConditions => this.EvidenceRows(subject, contract, scope, use),
        { Kind: ConstraintKind.Callable } => this.SupplyCallable(constraint, scope, use),
        _ => this.noEvidence,
    };

    // SPEC 15.8.2 ("a callable that either calls, hands on or converts may supply, a callable by its contract"): whoever's condition the evidence of the use at `use` rests on,
    // a callee's, a conformance's or a Contract's, may call its subject, so all that the subject's comparison with the required signature relates is supplied there. The proof
    // judged that comparison without a row sink, once for every use; the evidence of this one asks it again with a sink, for its relations alone, each proven: it owes no row.
    private List<EvidenceRow> SupplyCallable(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        var (subject, required) = (this.MemberOf(constraint.Subject!, scope, out _, out _), constraint.RequiredType!);
        if (this.formingBody.IsBody && subject.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Closure && this.Supplies(required, this.comparisonRows, subject))
        {
            var start = this.comparisonRows.Count;
            if (subject.Kind == BoundTypeKind.Function)
            {
                new RelationWalk(this, this, use, OriginPart.Judged).Compare(new(subject), this.ContractComparison(required, this.comparisonRows));
            }
            else
            {
                this.DefinitionContractFits(subject, required, use, this.comparisonRows);
            }

            for (var i = start; i < this.comparisonRows.Count; i++)
            {
                this.RecordContractSupply(this.Stamped(this.comparisonRows[i]));
            }

            this.DropComparisonRows(start);
        }

        return this.noEvidence;
    }

    // The rows that the evidence of `type is contract` owes at `use` (AddEvidenceRows), each once. An atom met again while it is walked
    // gives none: what it owes is that walk's, and what rests on it is kept for that walk alone.
    private List<EvidenceRow> EvidenceRows(BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
    {
        this.ConformanceInput(ref type, ref contract, scope);
        var depth = this.evidenceRows.Count;
        if (!this.evidenceRows.TryAdd((type, contract), (null, depth)))
        {
            var (known, open) = this.evidenceRows[(type, contract)];
            this.evidenceRests = known is null ? Math.Min(this.evidenceRests, open) : this.evidenceRests;
            return known ?? [];
        }

        var (rows, enclosing) = (new List<EvidenceRow>(), this.evidenceRests);
        this.evidenceRests = int.MaxValue;
        this.AddEvidenceRows(rows, depth, type, contract, scope, use);
        if (this.evidenceRests < depth)
        {
            this.evidenceRows.Remove((type, contract));
            this.evidenceRests = Math.Min(this.evidenceRests, enclosing);
        }
        else
        {
            this.evidenceRows[(type, contract)] = (rows, depth);
            this.evidenceRests = enclosing;
        }

        return rows;
    }

    // By its premise none; by a composed built-in row its parts'; by a declared conformance what the reference supplies, and its paths' by
    // SPEC 8.9.2 (O-829 (D)): each available path's conditions, its own and those of the evidence for its `when` premises, less the ones that
    // the use's premises prove; none where a path has none left, else every path's. No order, trial or comparison of two paths decides. A
    // path that rests on the evidence that it is to give is none (SPEC 8.3.3).
    private void AddEvidenceRows(List<EvidenceRow> rows, int depth, BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
    {
        if (contract.Contract is not { } shape || this.DeclarationFailed(contract.Declaration) || this.PremiseRefines(type, contract, scope))
        {
            return;
        }

        if (this.BuiltinConformance(type, contract, scope, use).Kind == ImplTable.BuiltinKind.Composed)
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                Join(rows, this.EvidenceRows(type.Components[i], contract, scope, use));
            }

            return;
        }

        if (type.Symbol is null || this.SelectConformance(type, contract, scope, use, out _) is not { Invalid: false } identity)
        {
            return;
        }

        var enclosing = this.evidenceSupplies.GetValueOrDefault(identity, (Depth: int.MaxValue, Height: int.MaxValue));
        if (type.Height >= enclosing.Height)
        {
            this.evidenceRests = Math.Min(this.evidenceRests, enclosing.Depth);
            return;
        }

        this.evidenceSupplies[identity] = (depth, type.Height);
        foreach (var (premise, _) in new SupplyPremises(this, shape, type, scope))
        {
            Join(rows, this.EvidenceRows(premise, scope, use));
        }

        for (var i = 0; type.Symbol.Declaration is DeclarationContainerKoto { ConstraintNodes: var clauses } && i < clauses.Count; i++)
        {
            if (NamesCallable(HirTables.Constraint(clauses[i])) && this.SubstitutedPremise(clauses[i], type, scope) is { } own)
            {
                _ = this.EvidenceRows(own, scope, use); // The bodies of the Type assume its clauses: a Callable one supplies, and owes nothing.
            }
        }

        this.evidenceSupplies[identity] = enclosing;

        var (met, resting, available, free) = (this.evidenceRests, int.MaxValue, false, false); // free: a path that leaves nothing; each may still supply (SupplyCallable).
        List<EvidenceRow> owed = [], rested = []; // What the paths that stand alone leave, and those that rest on a walk in progress.
        foreach (var path in this.impls.PathsOf(identity))
        {
            if (FailedPath(path) is not null || this.ProveConformanceConditions(path, type, scope, use) != ConstraintProof.Proven)
            {
                continue;
            }

            this.evidenceRests = int.MaxValue;
            var left = this.PathRows(path, type, scope, use);
            if (this.evidenceRests != int.MaxValue)
            {
                Join(rested, left);
                resting = Math.Min(resting, this.evidenceRests);
                continue;
            }

            (available, free) = (true, free || left.Count == 0);
            Join(owed, left);
        }

        Join(rows, !available ? rested : free ? [] : owed); // Where no path stands alone, what the walk in progress lacks is still owed.
        this.evidenceRests = available ? met : Math.Min(met, resting);
    }

    // The conditions of one path at `type` (PathConditions; the proof of the path's conditions formed its declared Self) and of the evidence
    // for its `when` premises that the use's premises do not prove.
    private List<EvidenceRow> PathRows(BoundConformancePath path, BoundType type, BindingScope scope, Koto use)
    {
        List<EvidenceRow> rows = [];
        var (own, premises) = this.PathConditions(path, type, scope)!.Value;
        foreach (var row in own)
        {
            Add(row);
        }

        foreach (var (_, premise) in premises)
        {
            foreach (var row in this.EvidenceRows(premise, scope, use))
            {
                Add(row);
            }
        }

        return rows;

        // O-829 (D) point 2: nothing is left of a relation between fixed Origins that the premises established at the use prove, nor of one
        // that holds in every body and constrains none of its regions: `static` outlives every Origin and a fixed Origin each Borrow of a
        // local (SPEC 15.6.5). Any other relation of the body is left, whatever the body has related its regions to so far.
        void Add(EvidenceRow row)
        {
            var (longer, shorter, body) = (this.RegionValueAtUse(row.Longer, use, default), this.RegionValueAtUse(row.Shorter, use, default), this.formingBody);
            if (!HeldAlone(longer, shorter) && longer.Kind != OriginKind.Static && !(FixedIn(longer, body) && BodyLocalIn(shorter, body)) &&
                (ConstrainsRegions(longer, shorter, body) || !this.ProvesOriginOutlives(row.Longer, row.Shorter, use, body)))
            {
                rows.Add(row);
            }
        }
    }

    // SPEC 15.6.1, "Conditions of a conformance path", one level: the path read at its declared path and Self (DeclaredPathAt), its own
    // conditions substituted there, each with its clause, and its `when` premises as atoms, as declared and at `type`, which `scope` only
    // forms; null where the declared Self does not form. It selects and proves nothing.
    private (List<EvidenceRow> Rows, List<(BoundConstraint Declared, BoundConstraint Atom)> Premises)? PathConditions(BoundConformancePath path, BoundType type, BindingScope scope)
    {
        if (this.DeclaredPathAt(path, type) is not (var declared, var at))
        {
            return null;
        }

        this.evidencePaths++;
        (List<EvidenceRow> Rows, List<(BoundConstraint Declared, BoundConstraint Atom)> Premises) conditions = ([], []);
        Span<BoundOrigin> single = [BoundOrigin.Static];
        var arguments = OccurrenceOrigins(at, single);
        foreach (var (longer, shorter) in declared.OriginConditions)
        {
            conditions.Rows.Add(new(this.SubstituteStoredOrigin(longer, at.Symbol!.Declaration, arguments), this.SubstituteStoredOrigin(shorter, at.Symbol.Declaration, arguments), declared.Declaration));
        }

        for (var i = 0; i < declared.Premises?.Operands.Length; i++)
        {
            var clause = (IsKoto)declared.Premises.Operands[i];
            if (this.SubstitutedPremise(clause, at, scope) is { } premise)
            {
                conditions.Premises.Add((HirTables.Constraint(clause)!, premise));
            }
        }

        return conditions;
    }

    // SPEC 8.8.2: a path at `type` read as the path that declares it: an inherited path as its declared path at the declared Self
    // (BoundConformancePath.DeclaredPath), or, where the generic Self was refused, the instance's formed one base clause at a time; any other
    // as itself. Null where a Type does not form (one past the limit is refused here). The one walk from a path to the path that declares
    // it, each step counted (InheritedPremiseWork).
    private (BoundConformancePath Path, BoundType Type)? DeclaredPathAt(BoundConformancePath path, BoundType type)
    {
        for (; path.InheritedFrom is { } source; path = path.DeclaredSelf is null ? source : path.DeclaredPath!)
        {
            this.inheritedPremiseSteps++;
            if (this.StoredType(path.DeclaredSelf ?? path.InheritedBase!, type) is not { } formed)
            {
                return null;
            }

            type = formed;
        }

        return (path, type);
    }

    // A condition at a use, `Longer outlives Shorter`, of the conformance that `Clause` declares.
    private readonly record struct EvidenceRow(BoundOrigin Longer, BoundOrigin Shorter, IsKoto Clause);

    // SPEC 8.6.1, 8.8.3, 8.3.2: the ancestors of `self is shape`'s reference and the premises that it supplies (ContractSupply), each an atom
    // that `scope` only forms, when reached, and whether it is an ancestor's. A clause on a family (`Elem(step) is K`) holds for every
    // `step`, so its specification proves it (SPEC 8.5.4; PLAN G2242's second commit). It selects and proves nothing.
    private ref struct SupplyPremises(Binding binding, BoundContract shape, BoundType self, BindingScope scope)
    {
        private ContractSupply supply = new(binding, shape, self, scope);

        public (BoundConstraint Atom, bool Ancestor) Current { get; private set; }

        public readonly SupplyPremises GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.supply.MoveNext())
            {
                var (ancestor, inherited, premise, clause) = this.supply.Current;
                if (premise is null ? ancestor >= 0 : clause is not null && AssociatedHead(clause) is not OriginApplicationKoto)
                {
                    var atom = premise ?? binding.InternConstraint(new(ConstraintKind.Contract, self, contract: inherited.Symbol));
                    this.Current = (binding.ContractConstraint(atom, scope, self), premise is null);
                    return true;
                }
            }

            return false;
        }
    }
}
