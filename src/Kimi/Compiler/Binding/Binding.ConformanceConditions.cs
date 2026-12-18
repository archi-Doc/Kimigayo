// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A conformance's Origin conditions (SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1, 15.6.4 step 3; the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN
// G2242).
// - Responsibility: each declared path publishes the Origin relations that its associated-Type bindings and its bound reference's Type
//   arguments need to be well formed and that its Type's premises do not prove, the one writer of the column
//   BoundConformancePath.OriginConditions (PublishConformanceConditions; O-833 (A)); a path's conditions at a
//   Type (PathConditions) and the supplied premises (SupplyPremises), one level, which select and prove nothing (G2389, O-860 (A)):
//   OweEvidence's walk and a record's closure read them; and whoever proves
//   `T is C` in a body by a declared conformance owes them, substituted, at that use (OweEvidence), as rows of the body, which A5 judges.
// - Inputs: the pass's paths with their bindings; the use's atom as its proof read it (ConformanceInput) and the proof's own answers, the
//   selected conformance and each path's conditions, which are asked again and never carried.
// - Outputs: the column, and the rows (FormBodyRelation) with the conformance's clause related.
// - Invariants: the conditions take no part in selection, applicability or a slot's solution: they are owed after the call's solve, and one
//   can bound a local region alone. A subject that a premise of the scope proves owes nothing: whoever gave the premise did. What an atom
//   supplies to the callee (ContractSupply: `contract Use<E>` with `E is K`, `associate Elem is K`) is owed as an atom of its own. No pass
//   that publishes no condition walks anything (publishesConditions). An atom owed before the pass publishes, its publication's own walk
//   included, is held and owed at the publication (earlyEvidence), never dropped but by a selection query's rollback, as its rows would be
//   (EndSelectionQuery); only BindDeclarations holds one, and it ends with none held.
// - Temporary, until PLAN G2242's second commit's later parts and its third: a Type's formation, a family's clause, a signature's projection
//   and what another conformance's bindings and bodies use, beside what its Contract supplies, owe nothing.
// - Must not: record or fail; decide by a declaration's kind what a use is (the sites call it).
public sealed partial class Binding
{
    // The rows of each atom of the use being read, as its proof reads it: an atom that two of them rest on is walked once. An atom being
    // walked has none yet, and its depth.
    private readonly Dictionary<(BoundType Type, BindingSymbol Contract), (List<OriginRelation>? Rows, int Depth)> evidenceRows = new();

    // SPEC 8.3.3: the declared conformances whose supply is being walked, each with the depth of its atom and its Type's height. One that is met
    // again at a Type that is no smaller supplies nothing: it was verified without itself, and a walk that followed it need not end.
    private readonly Dictionary<BoundConformance, (int Depth, int Height)> evidenceSupplies = new();

    // SPEC 8.6.1, 11.6 (PLAN G2242, G2426): what a body owed before its pass published the columns, each atom with its scope, use and body:
    // an inferred stored Property's initializer binds with its header, which the publication's own inputs may demand (a witness's header
    // that PrepareAssociatedInference or ValidateConformances reads), so no place of the publication precedes every such body. Owed at the
    // publication, in its own body, by OweEvidence as every other atom.
    private readonly List<(BoundConstraint Constraint, BindingScope Scope, Koto Use, ExecutableBody Body)> earlyEvidence = new();

    // SPEC 8.3.3: the least depth of an atom being walked that the walk in progress met again (int.MaxValue: none).
    private int evidenceRests = int.MaxValue;

    // Whether some path of the pass publishes a condition; null until the pass publishes (HoldConformanceConditions). The library's publish
    // none (KimiLibraryShapeTest), so a pass that reads its frozen paths misses none.
    private bool? publishesConditions;

    // Whether BindDeclarations runs, from its start (HoldConformanceConditions) to its end (EndConformanceConditions): the only time an owe
    // may be held (publishesConditions null).
    private bool holdsEvidence;

    private int evidencePaths;

    /// <summary>Gets the paths whose conditions were read at a Type (PathConditions) in the latest pass, read by the scaling tests.</summary>
    internal int EvidencePathWork => this.evidencePaths;

    // Each row once: the parts that a Type shares give theirs at every level.
    private static void Join(List<OriginRelation> rows, List<OriginRelation> more)
    {
        foreach (var row in more)
        {
            if (!rows.Contains(row))
            {
                rows.Add(row);
            }
        }
    }

    // The pass's columns are not yet published (BindDeclarations' start): an owe is held until they are.
    private void HoldConformanceConditions()
    {
        this.publishesConditions = null;
        this.holdsEvidence = true;
        this.earlyEvidence.Clear();
    }

    // BindDeclarations' end (SPEC 8.6.1): the pass has published its columns and owed every atom it held; else a held owe would be owed
    // nowhere.
    private void EndConformanceConditions()
    {
        this.holdsEvidence = false;
        if (this.publishesConditions is null || this.earlyEvidence.Count != 0)
        {
            throw new InvalidOperationException($"A pass's declarations ended with {this.earlyEvidence.Count} owed atoms held and its conformances' conditions {(this.publishesConditions is null ? "unpublished" : "published")} (InternalInvariant; PLAN G2242).");
        }
    }

    // SPEC 15.3.3, 8.6.1 (O-820 (B'), O-833 (A); DECISIONS R7-M<g2242c2>): the column of every declared path of the pass, once its Types and
    // premises are formed and before any body that the publication does not depend on; an owe before it (earlyEvidence) is owed here, in its
    // body. A path's column is the well-formedness of each of its bindings, written or inferred, and of each Type argument of its bound
    // reference, in every Semantics case: its own rows (FormationRow over the conforming declaration, as a formation's; a family's are its
    // specification's, SPEC 8.5.4, and one over a projection without evidence rests on that projection's record), less those its
    // declaration's premises prove. Its declaration walk formed the same rows at their roots and left them (MoveFormationRows). An inherited
    // path's is its declared path's, at the declared Self (EvidenceRows).
    private void PublishConformanceConditions()
    {
        if (this.publishesConditions is not null)
        {
            throw new InvalidOperationException("A pass published its conformances' conditions twice (InternalInvariant; PLAN G2242).");
        }

        var publishes = false; // Assigned after the walk, so an owe during it is held as any before it.
        foreach (var path in this.impls.InPass.Paths)
        {
            path.OriginConditions.Clear();
            path.Evidence.Clear();
            if (path.InheritedFrom is not null || path.Invalid)
            {
                continue;
            }

            foreach (var associated in path.Contract.Contract!.AssociatedStorage)
            {
                // The binding as formed, so that one fixed to a projection (`associate P.V is I`, a Contract's or a specification's) is the Type it stands for.
                if (path.AssociatedStorage.ContainsKey(associated) && this.FormedBinding(path, associated) is { } type)
                {
                    PublishWellFormed(path, type);
                }
            }

            for (var i = 0; IsBoundContractReference(path.Contract) && i < path.Contract.Type!.Components.Count; i++)
            {
                PublishWellFormed(path, path.Contract.Type!.Components[i]);
            }
        }

        this.publishesConditions = publishes;
        this.originStateVersion += publishes ? 1 : 0; // A specification's 8.5.4 proof assumes the column (AddAssociatedRequirementPremises).
        for (var i = 0; publishes && i < this.earlyEvidence.Count; i++)
        {
            var (constraint, scope, use, body) = this.earlyEvidence[i];
            var saved = this.EnterBody(body);
            try
            {
                this.OweEvidence(constraint, scope, use);
            }
            finally
            {
                this.formingBody = saved;
            }
        }

        this.earlyEvidence.Clear();

        void PublishWellFormed(BoundConformancePath path, BoundType type)
        {
            if (!type.StoresOrigin)
            {
                return;
            }

            foreach (var premise in new WellFormedPremises(this, type, default, type, null, null, WellFormedSubject.InferredType, null, path.Declaration, default))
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
            var row = new OriginRelation(longer, shorter, false, path.Declaration, condition);
            if (FormationRow(longer, shorter, path.Type.Declaration!) is true && !path.OriginConditions.Contains(row) &&
                !this.ProvesOriginOutlives(longer, shorter, path.Declaration, default, condition))
            {
                path.OriginConditions.Add(row);
                publishes = true;
            }
        }
    }

    // The conditions of the conformances that prove `clauses`, a callee's own, at the use's substitution.
    private void OweEvidence(IReadOnlyList<Koto> clauses, in CallSubstitution substitution, BoundType? self, BindingScope scope, Koto use)
    {
        for (var i = 0; this.publishesConditions != false && i < clauses.Count; i++)
        {
            if (clauses[i] is IsKoto clause && HirTables.Constraint(clause) is { } constraint)
            {
                this.OweEvidence(this.ContractConstraint(this.SubstituteConstraint(constraint, substitution), scope, self), scope, use);
            }
        }
    }

    // SPEC 8.8.2: those of the conformances that prove a conditional member's conditions, at its declaring Type.
    private void OweMemberEvidence(BindingSymbol member, BoundType? declaringType, BindingScope scope, Koto use)
    {
        if (this.publishesConditions != false && member.ConditionalDeclaration?.Operands[1] is SyntaxFormKoto premises && declaringType is not null)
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
        if (this.publishesConditions != false && !type.OriginArguments.Contains(null!))
        {
            this.OweEvidence(this.InternConstraint(new(ConstraintKind.Contract, type, contract: contract)), scope, use);
        }
    }

    private void OweEvidence(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        if (this.publishesConditions is null)
        {
            if (!this.holdsEvidence)
            {
                throw new InvalidOperationException($"An owe at `{use}` met no publication of its pass (InternalInvariant; PLAN G2242).");
            }

            this.earlyEvidence.Add((constraint, scope, use, this.formingBody));
            return;
        }

        this.evidenceRows.Clear();
        this.evidenceSupplies.Clear();
        foreach (var row in this.EvidenceRows(constraint, scope, use))
        {
            this.FormBodyRelation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, row.Longer, row.Shorter, Clause: row.Syntax, Condition: row.Condition));
        }
    }

    // A conjunction owes both operands' rows; a disjunction, a negation and an identity give nothing that a conformance's binding names.
    private List<OriginRelation> EvidenceRows(BoundConstraint constraint, BindingScope scope, Koto use) => constraint switch
    {
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => [.. this.EvidenceRows(left, scope, use), .. this.EvidenceRows(right, scope, use)],
        { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } => this.EvidenceRows(subject, contract, scope, use),
        _ => [],
    };

    // The rows that the evidence of `type is contract` owes at `use` (AddEvidenceRows), each once. An atom met again while it is walked
    // gives none: what it owes is that walk's, and what rests on it is kept for that walk alone.
    private List<OriginRelation> EvidenceRows(BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
    {
        this.ConformanceInput(ref type, ref contract, scope);
        var depth = this.evidenceRows.Count;
        if (!this.evidenceRows.TryAdd((type, contract), (null, depth)))
        {
            var (known, open) = this.evidenceRows[(type, contract)];
            this.evidenceRests = known is null ? Math.Min(this.evidenceRests, open) : this.evidenceRests;
            return known ?? [];
        }

        var (rows, enclosing) = (new List<OriginRelation>(), this.evidenceRests);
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
    private void AddEvidenceRows(List<OriginRelation> rows, int depth, BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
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
        foreach (var premise in new SupplyPremises(this, shape, type, scope))
        {
            Join(rows, this.EvidenceRows(premise, scope, use));
        }

        this.evidenceSupplies[identity] = enclosing;

        var (met, resting, available) = (this.evidenceRests, int.MaxValue, false);
        List<OriginRelation> owed = [], rested = []; // What the paths that stand alone leave, and those that rest on a walk in progress.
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

            available = true;
            Join(owed, left);
            if (left.Count == 0)
            {
                owed.Clear();
                break;
            }
        }

        Join(rows, available ? owed : rested); // Where no path stands alone, what the walk in progress lacks is still owed.
        this.evidenceRests = available ? met : Math.Min(met, resting);
    }

    // The conditions of one path at `type` (PathConditions; the proof of the path's conditions formed its declared Self) and of the evidence
    // for its `when` premises that the use's premises do not prove.
    private List<OriginRelation> PathRows(BoundConformancePath path, BoundType type, BindingScope scope, Koto use)
    {
        List<OriginRelation> rows = [];
        var (own, premises) = this.PathConditions(path, type, scope, use)!.Value;
        foreach (var row in own)
        {
            Add(row);
        }

        foreach (var premise in premises)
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
        void Add(OriginRelation row)
        {
            var (longer, shorter, body) = (this.RegionValueAtUse(row.Longer, use, default), this.RegionValueAtUse(row.Shorter, use, default), this.formingBody);
            if (!HeldAlone(longer, shorter) && longer.Kind != OriginKind.Static && !(FixedIn(longer, body) && BodyLocalIn(shorter, body) && !HasAnchor(shorter)) &&
                (ConstrainsRegions(longer, shorter, body) || !this.ProvesOriginOutlives(row.Longer, row.Shorter, use, body)))
            {
                rows.Add(row);
            }
        }
    }

    // SPEC 15.6.1, "Conditions of a conformance path", one level: the path read at its declared path and Self (DeclaredPathAt), its own
    // conditions there as a Type's formation is read at its occurrence (RelationAt, its Semantics cases at `use`), each with its clause, and
    // its `when` premises as atoms, which `scope` only forms; null where the declared Self does not form. It selects and proves nothing.
    private (List<OriginRelation> Rows, List<BoundConstraint> Premises)? PathConditions(BoundConformancePath path, BoundType type, BindingScope scope, Koto use)
    {
        if (this.DeclaredPathAt(path, type) is not (var declared, var at))
        {
            return null;
        }

        this.evidencePaths++;
        (List<OriginRelation> Rows, List<BoundConstraint> Premises) conditions = ([], []);
        foreach (var relation in declared.OriginConditions)
        {
            var slot = 0;
            do
            {
                if (this.RelationAt(at, relation, slot, use, out var row, out slot))
                {
                    conditions.Rows.Add(row);
                }
            }
            while (slot != 0);
        }

        for (var i = 0; i < declared.Premises?.Operands.Length; i++)
        {
            if (this.SubstitutedPremise((IsKoto)declared.Premises.Operands[i], at, scope) is { } premise)
            {
                conditions.Premises.Add(premise);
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

    // SPEC 8.6.1, 8.3.2: the premises that `self is shape`'s reference supplies (ContractSupply), each an atom that `scope` only forms, when
    // reached. A clause on a family (`Elem(step) is K`) holds for every `step`, so its specification proves it (SPEC 8.5.4; PLAN G2242's
    // second commit). It selects and proves nothing.
    private ref struct SupplyPremises(Binding binding, BoundContract shape, BoundType self, BindingScope scope)
    {
        private ContractSupply supply = new(binding, shape, self, scope);

        public BoundConstraint Current { get; private set; } = null!;

        public readonly SupplyPremises GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.supply.MoveNext())
            {
                if (this.supply.Current is { Premise: { } premise, Clause: { } clause } && AssociatedHead(clause) is not OriginApplicationKoto)
                {
                    this.Current = binding.ContractConstraint(premise, scope, self);
                    return true;
                }
            }

            return false;
        }
    }
}
