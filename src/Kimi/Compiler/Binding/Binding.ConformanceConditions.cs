// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A conformance's Origin conditions (SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1, 15.6.4 step 3; the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN
// G2242).
// - Responsibility: each declared path publishes the Origin relations that its associated-Type bindings and its bound reference's Type
//   arguments need to be well formed and that its Type's premises do not prove, with the conformance atoms that the formation of those
//   Types uses, the one writer of the column BoundConformancePath.OriginConditions and Evidence (PublishConformanceConditions; O-833 (A));
//   a path's conditions at a Type (PathConditions) and the supplied premises (SupplyPremises), one level, which select and prove nothing
//   (G2389, O-860 (A)): OweEvidence's walk and a record's closure read them; the conformance atoms that a Type's formation uses
//   (FormationAtoms; SPEC 15.6.1, O-826 (A)); and whoever proves `T is C` in a body by a declared conformance, or forms a Type whose
//   formation uses one (OweFormation), owes its conditions, substituted, at that use (OweEvidence), as rows of the body, which A5 judges.
// - Inputs: the pass's paths with their bindings; the use's atom as its proof read it (ConformanceInput) and the proof's own answers, the
//   selected conformance and each path's conditions, which are asked again and never carried.
// - Outputs: the column, and the rows (FormBodyRelation) with the conformance's clause related.
// - Invariants: the conditions take no part in selection, applicability or a slot's solution: they are owed after the call's solve, and one
//   can bound a local region alone. A subject that a premise of the scope proves owes nothing: whoever gave the premise did. What an atom
//   supplies to the callee (ContractSupply: `contract Use<E>` with `E is K`, `associate Elem is K`) is owed as an atom of its own. No pass
//   that publishes no condition walks anything (publishesConditions). An atom owed before the pass publishes, its publication's own walk
//   included, is held and owed at the publication, or ends as earlyEvidence says; only BindDeclarations holds one, and it ends with none
//   held. An evidence atom is owed alone: no premise, no bound of a solve and no applicability reads one, so a Type that a definition
//   assumes proves nothing for another Type's atoms (a named loss, PLAN G2242).
// - Temporary, until PLAN G2242's second commit's later parts and its third: a family's clause and an atom over its Origin, a signature's
//   projection, what a conformance's bodies use, and a comparison's implementation (OweInput, OweResult, OweSignature) owe nothing.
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
    // that PrepareAssociatedInference or ValidateConformances reads), so no place of the publication precedes every such body; and what the
    // Types of a formation root owe while PublishFormations walks them (OweFormation; From, the stored Type's atom that it instantiates).
    // An owe leaves the list by one of three ends, or is owed at the publication, in its own body, by OweEvidence as every other atom:
    // - a selection query's rollback, with the obligations of its trials (EndSelectionQuery, by count);
    // - the move into a formation: one held at a struct's or enum's formation root is its FormationEvidence, owed at each use
    //   (MoveFormationRows);
    // - the drop at a conformance's root (MoveFormationRows), which loses no owe: the column's own walk forms the atoms of the same Types
    //   (PublishConformanceConditions), and each use of the conformance owes them.
    // The last two compact the list, so they run with no query open (openSelections), whose count they would break.
    private readonly List<(BoundConstraint Constraint, BindingScope Scope, Koto Use, ExecutableBody Body, FormationPlace? From)> earlyEvidence = new();

    // The atoms of the Types whose formation is being read (FormationAtoms), a stack: each reader drops its own.
    private readonly List<FormationAtom> formationAtoms = new();

    // The selection queries open (BeginSelectionQuery), each with the count of earlyEvidence it truncates to.
    private int openSelections;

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

    // Whether a formation's evidence holds `atom`, once interned.
    private static bool HoldsAtom(ReadOnlySpan<FormationAtom> evidence, BoundConstraint atom)
    {
        foreach (var held in evidence)
        {
            if (ReferenceEquals(held.Atom, atom))
            {
                return true;
            }
        }

        return false;
    }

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

    // Whether every part of `type` has its Origin slots' images, each distinct part read once (a query of visitedParts). One with a slot left
    // open (an omitted Origin that a construction or an annotation binds later, SPEC 10.8, 15.4.4) owes nothing: its atoms are owed where it
    // is bound (StatesClauses' rule for its clauses).
    private bool SlotsBound(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var bound = Bound(type);
        this.visitedParts.End(query);
        return bound;

        bool Bound(BoundType part)
        {
            var origins = OccurrenceOrigins(part, [BoundOrigin.Static]);
            var all = origins.Length == (part.Symbol?.Schema?.Origins.Count ?? origins.Length) && !origins.Contains(null!);
            for (var i = 0; all && i < part.Components.Count; i++)
            {
                all = !FirstVisit(this.visitedParts, part.Components[i], query, 1) || Bound(part.Components[i]);
            }

            return all;
        }
    }

    // The pass's columns are not yet published (BindDeclarations' start): an owe is held until they are.
    private void HoldConformanceConditions()
    {
        this.publishesConditions = null;
        this.holdsEvidence = true;
        this.earlyEvidence.Clear();
        this.formationAtoms.Clear(); // A pass that a limit ended may have left some.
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

    // SPEC 15.6.1 "A definition may assume that the Types of its signature (... and `Self`) and the Types its Constraints name ... are
    // well-formed": whether `type` at `use` is one that the definition assumes, whose rows its premises prove there (ExtractOriginPremises,
    // AddWherePremises), so that its formation owes nothing: a struct's or enum's own Self within its declaration, and a Type that a
    // function's where clause writes (O-789 (P)), which each call proves (RequireWhereTypes). A parameter's and a result's Type is no root of
    // the declaration judge (DeclarationTypeRoot). It reads no atom: one that such a Type gives proves no other Type's (PLAN G2242).
    private bool AssumesFormation(BoundType type, Koto use)
    {
        var clause = use.Parent;
        while (clause is ParenthesizedKoto or BinaryKoto { Akind: KotoKind.And })
        {
            clause = clause.Parent; // SPEC 8.3.2: a conjunction states both.
        }

        if (clause is IsKoto { Parent: FunctionKoto })
        {
            return true;
        }

        var container = use;
        while (container is not (null or DeclarationContainerKoto))
        {
            container = container.Parent;
        }

        return container is StructKoto or EnumKoto && ReferenceEquals(type.Symbol?.Declaration, container) && ReferenceEquals(type, this.SelfType(type.Symbol!));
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
            var (constraint, scope, use, body, _) = this.earlyEvidence[i];
            var saved = this.EnterBody(body);
            try
            {
                this.OweEvidence(constraint, scope, use, null);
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

            // SPEC 8.6.1: what the formation of the same Types uses as evidence and the conforming declaration does not give, by a premise
            // (its Constraints, the path's `when`) or by its own formation, which every use of its Type owes. A family's own Origin is its
            // specification's (SPEC 8.5.4; PLAN G2242's part 2b), as FormationRow says of a row.
            var scope = this.ConstraintScope(path.Declaration);
            foreach (var part in new WellFormedPremises(this, type, default, type, null, null, WellFormedSubject.InferredType, null, path.Declaration, default).Parts)
            {
                var (first, end) = this.FormationAtoms(part, path.Declaration);
                for (var i = first; i < end; i++)
                {
                    var atom = this.formationAtoms[i].Atom;
                    if (!path.Evidence.Contains(atom) && !Given(path, atom, scope) && !this.NamesFamilyOrigin(atom))
                    {
                        path.Evidence.Add(atom);
                    }
                }

                this.formationAtoms.RemoveRange(first, end - first);
            }
        }

        bool Given(BoundConformancePath path, BoundConstraint atom, BindingScope scope)
        {
            var (subject, contract) = (atom.Subject!, atom.Contract!);
            this.ConformanceInput(ref subject, ref contract, scope);
            return this.PremiseRefines(subject, contract, scope) ||
                (this.originDeclarations.TryGetValue(path.Type.Declaration!, out var stated) && HoldsAtom(stated.FormationEvidence, atom));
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
                this.OweEvidence(this.ContractConstraint(this.SubstituteConstraint(constraint, substitution), scope, self), scope, use, null);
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
                    this.OweEvidence(constraint, scope, use, null);
                }
            }
        }
    }

    // Those of the conformance that proves `type is contract`.
    private void OweEvidence(BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
    {
        if (this.publishesConditions != false && !type.OriginArguments.Contains(null!))
        {
            this.OweEvidence(this.InternConstraint(new(ConstraintKind.Contract, type, contract: contract)), scope, use, null);
        }
    }

    // SPEC 15.6.1, 15.3.2, 8.6.1 (the owner's O-826 (A); DECISIONS R7-M<g2242c2>): the conditions of the conformances that the formation of one
    // Type, `formed`, uses as evidence at `use` (FormationAtoms), owed as every use of a conformance is. Its callers are the sites that
    // owe the Type's own clauses, each for the parts whose clauses it owes: a written Type (AddTypeClauseObligations), a construction or a
    // written occurrence in an expression (FormOwnClauses), and a call's instantiated inputs, result and slot solutions (OweFormations). At
    // a formation root of the declaration judge's first walk (PublishFormations) the owe is held, and its formation takes it.
    private void OweFormation(BoundType formed, Koto use)
    {
        if (this.publishesConditions == false || !formed.StoresOrigin)
        {
            return;
        }

        var (first, end) = this.FormationAtoms(formed, use);
        var bound = first < end && this.SlotsBound(formed);
        for (var i = first; bound && i < end; i++)
        {
            this.OweEvidence(this.formationAtoms[i].Atom, this.ConstraintScope(use), use, this.formationAtoms[i].From);
        }

        this.formationAtoms.RemoveRange(first, end - first);
    }

    // Those of each part of the Types that a call's walk `parts` meets (WellFormedPremises.Parts).
    private void OweFormations(in WellFormedPremises walk, Koto use)
    {
        foreach (var part in walk.Parts)
        {
            this.OweFormation(part, use);
        }
    }

    // SPEC 15.6.1, 15.3.2, 8.2.3: where formationAtoms holds the conformance atoms that the formation of `type` uses for its Constraints, in
    // the terms of its occurrence: those of its declaration and of each container enclosing it, at its arguments (as EndTypeFormation proves them), then
    // those its declaration's storage uses (FormationEvidence), each with the entry it instantiates. An atom that names no Origin owes
    // nothing, nor does a Type that the definition at `use` assumes (AssumesFormation). It selects and proves nothing.
    private (int First, int End) FormationAtoms(BoundType type, Koto use)
    {
        var first = this.formationAtoms.Count;
        if (type.Symbol?.Declaration is DeclarationContainerKoto declaration && !this.AssumesFormation(type, use))
        {
            for (var container = declaration; container is { IsRoot: false }; container = container.Parent as DeclarationContainerKoto)
            {
                for (var i = 0; i < container.ConstraintNodes.Count; i++)
                {
                    var clause = container.ConstraintNodes[i];
                    if (HirTables.Constraint(clause) is { } condition && this.RolePart(clause, condition, RoleColumn.Formed) is { } formed)
                    {
                        Add(formed, null);
                    }
                }
            }

            if (this.originDeclarations.TryGetValue(declaration, out var stated))
            {
                for (var i = 0; i < stated.FormationEvidence.Length; i++)
                {
                    Add(stated.FormationEvidence[i].Atom, new(stated, i));
                }
            }
        }

        return (first, this.formationAtoms.Count);

        void Add(BoundConstraint condition, FormationPlace? from)
        {
            if (condition is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
            {
                Add(left, from);
                Add(right, from);
            }
            else if (condition.Kind == ConstraintKind.Contract && this.StoredConstraint(condition, type) is { Subject: { } subject, Contract: { } contract } atom &&
                (subject.StoresOrigin || contract.Type is { StoresOrigin: true }))
            {
                this.formationAtoms.Add(new(atom, from));
            }
        }
    }

    // Whether an atom names an Origin that its associated family declares (SPEC 8.5.4).
    private bool NamesFamilyOrigin(BoundConstraint atom)
    {
        return Names(atom.Subject!) || (atom.Contract is { Type: not null } contract && Names(this.ContractReferenceType(contract)));

        bool Names(BoundType type) => Array.Exists(this.SummaryOf(type).Nodes, static x => x.Declaration is { } declaration && AssociatedHead(declaration) is OriginApplicationKoto);
    }

    // `from`: the stored Type's atom that `constraint` instantiates (FormationAtoms); none for a use's own.
    private void OweEvidence(BoundConstraint constraint, BindingScope scope, Koto use, FormationPlace? from)
    {
        if (this.publishesConditions is null)
        {
            if (!this.holdsEvidence)
            {
                throw new InvalidOperationException($"An owe at `{use}` met no publication of its pass (InternalInvariant; PLAN G2242).");
            }

            this.earlyEvidence.Add((constraint, scope, use, this.formingBody, from));
            return;
        }

        this.evidenceRows.Clear();
        this.evidenceSupplies.Clear();
        foreach (var row in this.EvidenceRows(this.ContractConstraint(constraint, scope, self: null), scope, use))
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
            var left = this.PathRows(path, type, (identity, depth), ref met, scope, use);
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

    // The conditions of one path at `type` (PathConditions; the proof of the path's conditions formed its declared Self), of the evidence
    // for its `when` premises and of the evidence its Types' formations use, that the use's premises do not prove. SPEC 8.6.1, 8.3.3: the
    // last is walked as the supply is (AddEvidenceRows), with `walk`'s conformance and depth registered, so the same conformance met again
    // at a Type that is no smaller ends there; that rest is the walk's (`met`), never the path's, which its `when` premises alone make
    // available.
    private List<OriginRelation> PathRows(BoundConformancePath path, BoundType type, (BoundConformance Identity, int Depth) walk, ref int met, BindingScope scope, Koto use)
    {
        List<OriginRelation> rows = [];
        var (own, premises, evidence) = this.PathConditions(path, type, scope, use)!.Value;
        foreach (var row in own)
        {
            Add(row);
        }

        AddEvidence(premises);
        var (resting, enclosing) = (this.evidenceRests, this.evidenceSupplies[walk.Identity]);
        this.evidenceSupplies[walk.Identity] = (walk.Depth, type.Height);
        this.evidenceRests = met;
        AddEvidence(evidence);
        (met, this.evidenceRests) = (this.evidenceRests, resting);
        this.evidenceSupplies[walk.Identity] = enclosing;
        return rows;

        void AddEvidence(List<BoundConstraint> atoms)
        {
            foreach (var atom in atoms)
            {
                foreach (var row in this.EvidenceRows(atom, scope, use))
                {
                    Add(row);
                }
            }
        }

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
    // its `when` premises and its Types' evidence as atoms, which `scope` only forms; null where the declared Self does not form. It
    // selects and proves nothing.
    private (List<OriginRelation> Rows, List<BoundConstraint> Premises, List<BoundConstraint> Evidence)? PathConditions(BoundConformancePath path, BoundType type, BindingScope scope, Koto use)
    {
        if (this.DeclaredPathAt(path, type) is not (var declared, var at))
        {
            return null;
        }

        this.evidencePaths++;
        (List<OriginRelation> Rows, List<BoundConstraint> Premises, List<BoundConstraint> Evidence) conditions = ([], [], []);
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

        foreach (var atom in declared.Evidence)
        {
            conditions.Evidence.Add(this.ContractConstraint(this.StoredConstraint(atom, at), scope, at));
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
