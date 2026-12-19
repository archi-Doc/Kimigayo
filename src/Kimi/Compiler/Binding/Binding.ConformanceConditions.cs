// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A conformance's Origin conditions (SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1, 15.6.4 step 3; the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN
// G2242).
// - Responsibility: each declared path publishes the Origin relations that its associated-Type bindings and its bound reference's Type
//   arguments need to be well formed and that its Type's premises do not prove, the conditions of the conformances that the formation of
//   those Types uses as evidence included, the one writer of the column BoundConformancePath.OriginConditions (PublishConformanceConditions;
//   O-833 (A)); a struct's or enum's formation publishes those of its stored Types the same way, the one writer of
//   OriginDeclaration.FormationEvidence (PublishEvidence; SPEC 15.6.1, O-826 (A)); a path's conditions at a Type (PathConditions) and the
//   supplied premises (SupplyPremises), one level, which select and prove nothing (G2389, O-860 (A)): OweEvidence's walk and a record's
//   closure read them; and whoever proves `T is C` in a body by a declared conformance, or forms a Type whose formation uses one
//   (OweFormation), owes its conditions, substituted, at that use (OweEvidence), as rows of the body, which A5 judges.
// - Inputs: the pass's paths with their bindings; the use's atom as its proof read it (ConformanceInput) and the proof's own answers, the
//   selected conformance and each path's conditions, which are asked again and never carried.
// - Outputs: the two columns, relations in their declaration's terms, and the rows (FormBodyRelation) with the conformance's clause related.
// - Invariants: the conditions take no part in selection, applicability or a slot's solution: they are owed after the call's solve, and one
//   can bound a local region alone. A subject that a premise of the scope proves owes nothing: whoever gave the premise did. What an atom
//   supplies to the callee (ContractSupply: `contract Use<E>` with `E is K`, `associate Elem is K`) is owed as an atom of its own. No pass
//   that publishes no condition walks anything (publishesConditions). What is owed before the pass publishes is held and owed at the
//   publication, never dropped but by a selection query's rollback, as its rows would be (EndSelectionQuery); only BindDeclarations holds
//   one, and it ends with none held. A formation's evidence is owed alone: no premise, no bound of a solve and no applicability reads it, so a
//   Type that a definition assumes proves nothing for another Type's (a named loss, PLAN G2242).
// - Temporary, until PLAN G2242's second commit's later parts and its third: a family's clause and a condition over its Origin, a signature's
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

    // SPEC 8.6.1, 11.6 (PLAN G2242, G2426): what a body owed before its pass published the columns, each an atom (Constraint) or a Type that it
    // formed (Formed), with its scope, use and body: an inferred stored Property's initializer binds with its header, which the publication's
    // own inputs may demand (a witness's header that PrepareAssociatedInference or ValidateConformances reads), so no place of the publication
    // precedes every such body. Owed at the publication, in its own body, as every other.
    private readonly List<(BoundConstraint? Constraint, BoundType? Formed, BindingScope Scope, Koto Use, ExecutableBody Body)> earlyEvidence = new();

    // The Types whose formation's evidence the pass publishes (PublishEvidence): each part of a path's bindings and bound reference, with the
    // path, and of the Types at a struct's or enum's formation roots or of a function's signature, with that declaration, and the use it is read at.
    private readonly List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part)> evidenceParts = new();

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
    // the declaration judge (DeclarationTypeRoot). What such a Type's evidence gives proves no other Type's (PLAN G2242).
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
        this.evidenceParts.Clear();
        foreach (var path in this.impls.InPass.Paths)
        {
            path.OriginConditions.Clear();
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

        if (publishes)
        {
            this.PublishEvidence();
        }

        this.publishesConditions = publishes;
        this.originStateVersion += publishes ? 1 : 0; // A specification's 8.5.4 proof assumes the column (AddAssociatedRequirementPremises).
        for (var i = 0; publishes && i < this.earlyEvidence.Count; i++)
        {
            var (constraint, formed, scope, use, body) = this.earlyEvidence[i];
            var saved = this.EnterBody(body);
            try
            {
                if (constraint is not null)
                {
                    this.OweEvidence(constraint, scope, use);
                }
                else
                {
                    this.OweFormation(formed!, use);
                }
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

            this.AddEvidenceParts(path, path.Type.Declaration!, path.Declaration, type);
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

    // SPEC 15.3.2, 15.3.5, 15.6.1, 8.6.1 (O-826 (A), O-829 (D); DECISIONS R7-M<g2242c2>): the Origin conditions of the conformances that a
    // formation uses as evidence, published in its declaration's terms: a struct's or enum's (OriginDeclaration.FormationEvidence), those of
    // the Types at its formation roots, a declared path's (its column), those of its bindings and bound reference, and a function's, those of its
    // signature, which each call's solve takes as bounds of the callee's own Origins (CollectDeclaredRelations; SPEC 15.6.4 step 3). Each is the least set
    // that holds its Types' own (FormationEvidence) at every occurrence in it: one fixed point over the declarations, never over instances,
    // which ends as a formation's does (Holds), since a set is of relations over one declaration's Origins. The evidence is chosen here, by
    // the declaration's own premises, and no later occurrence chooses it again (O-829, gap 1). A family's own Origin is its specification's
    // (FormationRow; SPEC 8.5.4; PLAN G2242's part 2b).
    private void PublishEvidence()
    {
        foreach (var node in this.nodes)
        {
            if (node is FunctionKoto { IsAnonymous: false } function && HirTables.Symbol(function) is { } symbol)
            {
                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    this.AddEvidenceParts(null, function, function, this.BoundInputType(function, i));
                }

                this.AddEvidenceParts(null, function, function, function.IsConstructor ? this.SelfType(HirTables.Symbol(symbol.Scope.Owner)!) : symbol.Type);
            }
            else if (node is not null && HirTables.TypeOf(node) is { } type && FormationOwner(node) is (var owner, false) && this.DeclarationTypeRoot(node))
            {
                this.AddEvidenceParts(null, owner, node, type);
            }
        }

        var saved = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            for (var (grew, sweep) = (true, 0); grew; sweep++)
            {
                grew = false;
                for (var i = 0; i < this.evidenceParts.Count; i++)
                {
                    // Every second sweep runs backward, so a chain of holders ends in three, whatever way it is declared.
                    var (path, owner, use, part) = this.evidenceParts[(sweep & 1) == 0 ? i : ^(i + 1)];
                    foreach (var row in this.FormationEvidence(part, this.ConstraintScope(use), use))
                    {
                        var (longer, shorter) = (this.OriginAtUse(row.Longer, use, row.Condition), this.OriginAtUse(row.Shorter, use, row.Condition));
                        if (DeclarationAtom(longer) && DeclarationAtom(shorter) && (UnboundAtom(longer) ?? UnboundAtom(shorter)) is null && (owner is FunctionKoto || FormationRow(longer, shorter, owner) is true))
                        {
                            var rows = path?.OriginConditions ?? Evidence(owner);
                            if (!this.Holds(rows, longer, shorter, new(BindingObligationKind.OriginOutlives, use, default, Longer: longer, Shorter: shorter, Condition: row.Condition)))
                            {
                                rows.Add(row with { Longer = longer, Shorter = shorter });
                                grew = true;
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            this.formingBody = saved;
        }

        // SPEC 15.6.1: a use of a conformance forms its Type, so what that Type's own formation publishes holds there already. The rows that the
        // path's own Types need stay, since its specifications assume them (AddAssociatedRequirementPremises).
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.OriginConditions.Count != 0)
            {
                path.OriginConditions.RemoveAll(row => !ReferenceEquals(row.Syntax, path.Declaration) && HoldsEqual(Evidence(path.Type.Declaration!), row.Longer, row.Shorter, row.Equality, row.Condition));
            }
        }

        List<OriginRelation> Evidence(Koto owner) => this.FormationDeclaration(owner).Forming.FormationEvidence;
    }

    // The parts of `type`, a Type whose formation's evidence `path` or else `owner` publishes, written or inferred at `use` (evidenceParts), but
    // one that the definition there assumes (AssumesFormation), which only a function's column holds: its calls form it.
    private void AddEvidenceParts(BoundConformancePath? path, Koto owner, Koto use, BoundType? type)
    {
        if (type is { StoresOrigin: true })
        {
            foreach (var part in new WellFormedPremises(this, type, default, type, null, null, WellFormedSubject.InferredType, null, use, default).Parts)
            {
                if (part.StoresOrigin && part.Symbol?.Declaration is DeclarationContainerKoto && this.SlotsBound(part) && (owner is FunctionKoto || !this.AssumesFormation(part, use)))
                {
                    this.evidenceParts.Add((path, owner, use, part));
                }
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

    // SPEC 15.6.1, 15.3.2, 8.6.1 (the owner's O-826 (A); DECISIONS R7-M<g2242c2>): the conditions of the conformances that the formation of one
    // Type, `formed`, uses as evidence at `use` (FormationEvidence), owed as every use of a conformance is. Its callers are the sites that
    // owe the Type's own clauses, each for the parts whose clauses it owes: a written Type (AddTypeClauseObligations), a construction or a
    // written occurrence in an expression (FormOwnClauses), and a call's instantiated inputs, result and slot solutions (OweFormations). A
    // formation root of a declaration owes none: the publication reads its Type (PublishEvidence).
    private void OweFormation(BoundType formed, Koto use)
    {
        if (this.publishesConditions == false || !formed.StoresOrigin || formed.Symbol?.Declaration is not DeclarationContainerKoto || this.AssumesFormation(formed, use))
        {
            return;
        }

        if (this.publishesConditions is null)
        {
            if (FormationOwner(use) is null)
            {
                this.HoldEvidence(null, formed, this.ConstraintScope(use), use);
            }
        }
        else if (this.SlotsBound(formed))
        {
            this.FormEvidence(this.FormationEvidence(formed, this.ConstraintScope(use), use), use);
        }
    }

    // Those of each part of the Types that a call's walk `parts` meets (WellFormedPremises.Parts).
    private void OweFormations(in WellFormedPremises walk, Koto use)
    {
        foreach (var part in walk.Parts)
        {
            this.OweFormation(part, use);
        }
    }

    // SPEC 15.6.1, 15.3.2, 8.2.3: the Origin conditions of the conformances that the formation of `formed` uses for its Constraints, at its
    // occurrence `use`: those that prove the Constraints of its declaration and of each container enclosing it, at its arguments (as
    // EndTypeFormation proves them), and those its declaration publishes (OriginDeclaration.FormationEvidence), less what the premises at
    // `use` prove.
    private List<OriginRelation> FormationEvidence(BoundType formed, BindingScope scope, Koto use)
    {
        List<OriginRelation> rows = [];
        this.evidenceRows.Clear();
        this.evidenceSupplies.Clear();
        var declaration = (DeclarationContainerKoto)formed.Symbol!.Declaration;
        for (var container = declaration; container is { IsRoot: false }; container = container.Parent as DeclarationContainerKoto)
        {
            for (var i = 0; i < container.ConstraintNodes.Count; i++)
            {
                var clause = container.ConstraintNodes[i];
                if (HirTables.Constraint(clause) is { } condition && this.RolePart(clause, condition, RoleColumn.Formed) is { } part)
                {
                    Join(rows, this.EvidenceRows(this.ContractConstraint(this.StoredConstraint(part, formed), scope, self: null), scope, use));
                }
            }
        }

        if (this.originDeclarations.TryGetValue(declaration, out var stated))
        {
            foreach (var row in this.RelationsAt(formed, stated.FormationEvidence, use))
            {
                if (this.Remains(row, use) && !rows.Contains(row))
                {
                    rows.Add(row);
                }
            }
        }

        return rows;
    }

    private void HoldEvidence(BoundConstraint? constraint, BoundType? formed, BindingScope scope, Koto use)
    {
        if (!this.holdsEvidence)
        {
            throw new InvalidOperationException($"An owe at `{use}` met no publication of its pass (InternalInvariant; PLAN G2242).");
        }

        this.earlyEvidence.Add((constraint, formed, scope, use, this.formingBody));
    }

    private void OweEvidence(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        if (this.publishesConditions is null)
        {
            this.HoldEvidence(constraint, null, scope, use);
            return;
        }

        this.evidenceRows.Clear();
        this.evidenceSupplies.Clear();
        this.FormEvidence(this.EvidenceRows(this.ContractConstraint(constraint, scope, self: null), scope, use), use);
    }

    private void FormEvidence(List<OriginRelation> rows, Koto use)
    {
        foreach (var row in rows)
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

        void Add(OriginRelation row)
        {
            if (this.Remains(row, use))
            {
                rows.Add(row);
            }
        }
    }

    // O-829 (D) point 2: nothing is left of a relation between fixed Origins that the premises established at the use prove, nor of one that
    // holds in every body and constrains none of its regions: `static` outlives every Origin and a fixed Origin each Borrow of a local
    // (SPEC 15.6.5). Any other relation of the body is left, whatever the body has related its regions to so far.
    private bool Remains(in OriginRelation row, Koto use)
    {
        var (longer, shorter, body) = (this.RegionValueAtUse(row.Longer, use, default), this.RegionValueAtUse(row.Shorter, use, default), this.formingBody);
        return !HeldAlone(longer, shorter) && longer.Kind != OriginKind.Static && !(FixedIn(longer, body) && BodyLocalIn(shorter, body) && !HasAnchor(shorter)) &&
            (ConstrainsRegions(longer, shorter, body) || !this.ProvesOriginOutlives(row.Longer, row.Shorter, use, body));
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
        List<BoundConstraint> premises = [];
        for (var i = 0; i < declared.Premises?.Operands.Length; i++)
        {
            if (this.SubstitutedPremise((IsKoto)declared.Premises.Operands[i], at, scope) is { } premise)
            {
                premises.Add(premise);
            }
        }

        return (this.RelationsAt(at, CollectionsMarshal.AsSpan(declared.OriginConditions), use), premises);
    }

    // The images of relations published over `type`'s declaration at its occurrence `use` (RelationAt, its Semantics cases there).
    private List<OriginRelation> RelationsAt(BoundType type, ReadOnlySpan<OriginRelation> relations, Koto use)
    {
        List<OriginRelation> rows = [];
        foreach (var relation in relations)
        {
            var slot = 0;
            do
            {
                if (this.RelationAt(type, relation, slot, use, out var row, out slot))
                {
                    rows.Add(row);
                }
            }
            while (slot != 0);
        }

        return rows;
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
