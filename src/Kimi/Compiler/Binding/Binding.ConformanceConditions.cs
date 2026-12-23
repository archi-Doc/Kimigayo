// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A conformance's Origin conditions (SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1, 15.6.4 step 3; the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN
// G2242).
// - Responsibility: each declared path publishes the Origin relations that its associated-Type bindings and its bound reference, read at
//   its Type, need to be well formed and that its Type's premises do not prove, the conditions of the conformances that the formation of
//   those Types uses as evidence included, the one writer of the column BoundConformancePath.OriginConditions (PublishConformanceConditions;
//   O-833 (A)); a struct's or enum's formation publishes those of its stored Types the same way, the one writer of
//   OriginDeclaration.FormationEvidence (PublishEvidence; SPEC 15.6.1, O-826 (A)); a signature states those of its own Types among its clauses
//   (StateEvidence) once the columns are published and its other clauses are stated: at the publication, or as the last step of its statement
//   after it (StateConditions; Binding.OriginDeclarations.Stated), which its body assumes and every use of it owes; the conditions of the
//   conformances that any other Type's formation uses as evidence are the last rows of the one list of its clauses (NextClause): what a
//   well-formed Type gives (GivenEvidence) and what a use owes (OwedEvidence); a path's conditions at a Type (PathConditions) and the
//   supplied premises (SupplyPremises), one level, which select and prove nothing (G2389, O-860 (A)); and whoever proves `T is C` in a body
//   by a declared conformance owes its conditions, substituted, at that use (OweEvidence), as rows of the body, which A5 judges.
// - Inputs: the pass's paths with their bindings; the use's atom as its proof read it (ConformanceInput) and the proof's own answers, the
//   selected conformance and each path's conditions, which are asked again and never carried.
// - Outputs: the two columns and a signature's clauses, relations in their declaration's terms, and the rows (FormBodyRelation) with the
//   conformance's clause related.
// - Invariants: the conditions take no part in selection, applicability or a slot's solution: they are owed after the call's solve, and one
//   can bound a local region alone. A subject that a premise of the scope proves owes nothing: whoever gave the premise did. What an atom
//   supplies to the callee (ContractSupply: its ancestors, SPEC 8.8.3; `contract Use<E>` with `E is K`, `associate Elem is K`) is owed as an
//   atom of its own. No pass that publishes no condition walks anything (publishesConditions). What is owed before the pass publishes is
//   held and owed at the publication, never dropped but by a selection query's rollback, as its rows would be (EndSelectionQuery); only
//   BindDeclarations holds one, and it ends with none held. No reader takes a condition from beside the lists, and what is given is owed: the paths of a
//   conformance are chosen once (O-829 (D)), by the declaration that publishes or states the result, whose uses owe it and choose nothing,
//   and else where the Type is formed. So a conformance of several paths has three readings (EvidenceUse): owed, none where the use frees a
//   path and else every path's; Given, by a Type that no declaration states (a Function Type's input), what every available path proves
//   (one that is Refuted there is none, Unavailable); Every, by a use of a definition whose choice is not published yet, each path's. A condition is a premise under its own rule
//   (OriginPremiseRule.Evidence): it chooses no path (Remains) and no identity, and no applicability reads it.
// - No Contract is named where a value is Copied (Binding.ConformanceConditions.Copies), and no resolved Type shows what a projection written in
//   a declaration uses (Binding.ConformanceConditions.Projections).
//   What a family's binding and clauses use is read at its specification too (Binding.ConformanceConditions.Families).
// - Temporary, until PLAN G2242's later parts: what a conformance's bodies use owes nothing.
// - Must not: record or fail; decide by a declaration's kind what a use is (the sites call it).
public sealed partial class Binding
{
    // SPEC 8.6.1, 11.6 (PLAN G2242, G2426): what a body owed before its pass published the columns, each an atom (Constraint), a Type that it
    // formed (Formed) or a Closure whose header it bound (neither: StateEvidence), with its use and body: an inferred stored Property's initializer binds with its header, which the publication's
    // own inputs may demand (a witness's header that PrepareAssociatedInference or ValidateConformances reads), so no place of the publication
    // precedes every such body. Owed at the publication, in its own body, as every other.
    private readonly List<(BoundConstraint? Constraint, BoundType? Formed, EvidenceUse At, ExecutableBody Body)> earlyEvidence = new();

    // The Types whose formation's evidence the pass publishes (PublishEvidence): each part of a path's bindings and bound reference, with the
    // path, and of the Types at a struct's or enum's formation roots, with that declaration, and the use it is read at; with Proven, not the
    // part's formation but that atom, which the path's verification proves (AddCopyParts).
    private readonly List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven)> evidenceParts = new();

    // Whether a Type's given conditions are being read (GivenEvidence): a proof that forms its Contract references rests on none of them.
    private bool readsGiven;

    // The rows of each atom of the use being read, as its proof reads it: an atom that two of them rest on is walked once. An atom being
    // walked has none yet, and its depth.
    private Dictionary<(BoundType Type, BindingSymbol Contract), (List<OriginRelation>? Rows, int Depth)> evidenceRows = new();

    // SPEC 8.3.3: the declared conformances whose supply is being walked, each with the depth of its atom and its Type's height. One that is met
    // again at a Type that is no smaller supplies nothing: it was verified without itself, and a walk that followed it need not end.
    private Dictionary<BoundConformance, (int Depth, int Height)> evidenceSupplies = new();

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

    // Where the conditions of a conformance are read: as what a use owes there, or (Given) as what a Type that is well formed there gives. Every: a
    // use of a definition whose own choice of the paths is not known yet, which owes each path's. Comparison: the Callable comparison that it is
    // read in, whose scope is then Scope and whose premises are the use's too (SPEC 15.3.7); default outside one.
    private readonly record struct EvidenceUse(BindingScope Scope, Koto Use, CallableInstance Comparison = default, bool Given = false, bool Every = false);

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

    // SPEC 15.6.1 "A definition may assume that ... the Types its Constraints name ... are well-formed": whether the Type at `use` is one that a
    // function's where clause writes (O-789 (P)), which each call proves (RequireWhereTypes), so that its formation owes nothing there. A
    // parameter's and a result's Type is no root of the declaration judge (DeclarationTypeRoot); a declaration's own Self owes what its
    // premises prove (ExtractOriginPremises).
    private static bool AssumesFormation(Koto use)
    {
        var clause = use.Parent;
        while (clause is ParenthesizedKoto or BinaryKoto { Akind: KotoKind.And })
        {
            clause = clause.Parent; // SPEC 8.3.2: a conjunction states both.
        }

        return clause is IsKoto { Parent: FunctionKoto };
    }

    // Whether every part of `type` has its Origin slots' images, each distinct part read once (a query of visitedParts). One with a slot left
    // open (an omitted Origin that a construction or an annotation binds later, SPEC 10.8, 15.4.4) owes nothing: its atoms are owed where it
    // is bound (StatesClauses' rule for its clauses). A call's written Type argument leaves none open: an Origin that it omits is an inference
    // variable, whose rows it owes where it is written (FormWrittenClauses).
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
        this.boundInBody.Clear();
        this.writtenProjections.Clear();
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

    // SPEC 15.3.3, 8.6.1 (O-820 (B'), O-833 (A); DECISIONS R7-M460): the column of every declared path of the pass, once its Types and
    // premises are formed and before any body that the publication does not depend on; an owe before it (earlyEvidence) is owed here, in its
    // body. A path's column is the well-formedness of each of its bindings, written or inferred, and of its bound reference read at the
    // conforming Type (ReferenceOf; its Containers' clauses with it), the subjects of the projections in them included, as written and as formed, in
    // every Semantics case: its own rows (FormationRow over
    // the conforming declaration, as a formation's; a family's are its specification's, SPEC 8.5.4, and one over a projection without
    // evidence rests on that projection's record), less those its declaration's premises prove. Its declaration walk formed the same rows at their roots and left them (MoveFormationRows). An inherited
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
                // The binding as stored, whose applications of a family need its clauses (SPEC 8.5.4), and as formed, so that one fixed to a
                // projection (`associate P.V is I`, a Contract's or a specification's) is the Type it stands for too.
                if (path.AssociatedStorage.TryGetValue(associated, out var stored) && this.FormedBinding(path, associated) is { } type)
                {
                    PublishWellFormed(path, this.SpecifiedBinding(path, associated, stored));
                    PublishWellFormed(path, this.SpecifiedBinding(path, associated, type));
                }
            }

            // As its comparisons read it (AddConformingPremises): a refinement's reference names the conforming Type by the Contract's Self.
            var reference = this.ReferenceOf(path.Contract, path.Type);
            PublishWellFormed(path, reference);
            PublishWellFormed(path, this.ContractType(reference, path.Scope));
        }

        if (publishes)
        {
            this.PublishEvidence();
        }

        this.publishesConditions = publishes;
        if (!publishes)
        {
            this.boundInBody.Clear();
            this.writtenProjections.Clear();
        }
        else
        {
            this.originStateVersion++; // From here what is published is a premise (GivenEvidence), of the published fact too (PremisesProveStatic).
            this.staticPremises.Clear();
            this.ComputeSlotProperties(); // SPEC 15.3.5, Input premises: a stored signature's inputs give them too, before any body reads a variance.
            this.ProveFixedFamilies();
        }

        for (var i = 0; publishes && i < this.earlyEvidence.Count; i++)
        {
            var (constraint, formed, at, body) = this.earlyEvidence[i];
            var saved = this.EnterBody(body);
            try
            {
                this.OweHeld(constraint, formed, at);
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

            // SPEC 15.3.4, 8.5.4 (PLAN G2498): a nested signature's inputs too, whose calls cannot see the domain once the binding is resolved.
            this.domains.Clear();
            this.projectedSubjects.Clear();
            var query = this.visitedParts.Begin(this.storageVersion);
            this.AddDomains(type, Outside, path.Declaration, query);
            this.visitedParts.End(query);

            // SPEC 8.6.1 (PLAN G3020): a projection's subject is a written Type of the same place, which the resolved Type no longer names.
            PublishParts(path, type);
            foreach (var subject in this.projectedSubjects)
            {
                PublishParts(path, subject);
                PublishParts(path, this.ContractType(subject, path.Scope));
            }

            foreach (var domain in this.domains)
            {
                Publish(path, domain.Longer, domain.Shorter, domain.Condition);
                if (domain.Equality)
                {
                    Publish(path, domain.Shorter, domain.Longer, domain.Condition);
                }
            }
        }

        void PublishParts(BoundConformancePath path, BoundType type)
        {
            foreach (var premise in new WellFormedPremises(this, type, default, type, null, null, WellFormedSubject.InferredType, null, path.Declaration, default))
            {
                Publish(path, premise.Value, premise.Substituted, premise.Condition, premise.Layer);
                if (premise.Equality)
                {
                    Publish(path, premise.Substituted, premise.Value, premise.Condition, premise.Layer);
                }
            }

            this.AddEvidenceParts(path, path.Type.Declaration!, path.Declaration, type);
        }

        void Publish(BoundConformancePath path, BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition, BindingSymbol? layer = null)
        {
            var row = new OriginRelation(longer, shorter, false, path.Declaration, condition, OriginPremiseRule.Evidence, Layer: layer);
            if (FormationRow(longer, shorter, path.Type.Declaration!) is true && !path.OriginConditions.Contains(row) &&
                !this.ProvesOriginOutlives(longer, shorter, path.Declaration, default, condition))
            {
                path.OriginConditions.Add(row);
                publishes = true;
            }
        }
    }

    // SPEC 15.3.2, 15.3.5, 15.6.1, 8.6.1 (O-826 (A), O-829 (D); DECISIONS R7-M460): the Origin conditions of the conformances that a
    // formation uses as evidence, published in its declaration's terms: a struct's or enum's (OriginDeclaration.FormationEvidence), those of
    // the Types at its formation roots, and a declared path's (its column), those of its bindings and bound reference. Each is the least set
    // that holds its Types' own (FormationEvidence) at every occurrence in it: one fixed point over the declarations, never over instances,
    // which ends as a formation's does (Holds), since a set is of relations over one declaration's Origins. The evidence is chosen here, by
    // the declaration's own premises, and no later occurrence chooses it again (O-829, gap 1). Then the rows over a family's own Origins, which
    // are its specification's (FormFamilyRows; SPEC 8.5.4). Last, each named signature's (StateEvidence), which no other declaration reads.
    private void PublishEvidence()
    {
        foreach (var node in this.nodes)
        {
            if (node is not null && HirTables.TypeOf(node) is { } type && FormationOwner(node) is (var owner, false) && this.DeclarationTypeRoot(node))
            {
                this.AddEvidenceParts(null, owner, node, this.OwedType(type, node)); // Its projections are parts of their own (AddProjectionParts).
            }
        }

        this.AddCopyParts();
        this.AddClauseParts();
        this.AddProjectionParts();
        var saved = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            // A path's bound reference, as written and as formed, and its Contract's clauses ask one atom, whose walk may be as long as the
            // program's conformances, so the parts of a use are read together (PartRows).
            List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven)>[] uses =
                this.evidenceParts.Count == 0 ? [] : [.. this.evidenceParts.GroupBy(static x => (x.Path, x.Owner, x.Use)).Select(static x => x.ToList())];
            for (var (grew, sweep) = (true, 0); grew; sweep++)
            {
                grew = false;
                this.familyRows.Clear(); // The last sweep's stay: it reads every column complete.
                for (var i = 0; i < uses.Length; i++)
                {
                    // Every second sweep runs backward, so a chain of holders ends in three, whatever way it is declared.
                    grew |= this.PublishRows(uses[(sweep & 1) == 0 ? i : ^(i + 1)]);
                }
            }

            this.FormFamilyRows();
            foreach (var node in this.nodes)
            {
                if (IsNamedSignature(node) && this.Stated(node))
                {
                    this.StateEvidence(node); // Any other states its own with its clauses (StateConditions).
                }
            }

            this.StateProjections(null);
        }
        finally
        {
            this.formingBody = saved;
        }

        // SPEC 15.6.1: a use of a conformance forms its Type, so what that Type's own formation publishes holds there already. The rows that the
        // path's own Types need stay, since its clause and its specifications assume them (AddConformancePremises).
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.OriginConditions.Count != 0)
            {
                path.OriginConditions.RemoveAll(row => !ReferenceEquals(row.Syntax, path.Declaration) && HoldsEqual(this.FormingEvidence(path.Type.Declaration!, true), row.Longer, row.Shorter, row.Equality, row.Condition, fixedBinders: row.FixedBinders, layer: row.Layer));
            }
        }
    }

    // Publishes for the path of `parts`, all of one use (evidenceParts), or else their owner, what their formation owes there and is not held yet: a
    // container's, its own rows alone (FormationRow); a family's are its specification's (familyRows). Whether it added a row.
    private bool PublishRows(List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven)> parts)
    {
        var (path, owner, use, _, _) = parts[0];
        var rows = path?.OriginConditions ?? this.FormingEvidence(owner, owner is DeclarationContainerKoto);
        var count = rows.Count;
        foreach (var (row, own) in this.PartRows(parts))
        {
            if (!own)
            {
                if (path is not null)
                {
                    this.familyRows.Add((path, use, row));
                }
            }
            else if (!HoldsEqual(rows, row.Longer, row.Shorter, row.Equality, row.Condition, domain: false, row.FixedBinders, row.Layer) && !this.Holds(rows, row.Longer, row.Shorter, new(BindingObligationKind.OriginOutlives, use, default, Longer: row.Longer, Shorter: row.Shorter, Condition: row.Condition), row.Layer))
            {
                rows.Add(row);
            }
        }

        return rows.Count != count;
    }

    // What the formation of each of `parts`, all of one use, owes there, or else the evidence for what it is Proven by, by one walk (EvidenceOf), each
    // end as it is read there, and whether the row is a container's own (FormationRow), each operand of a longer meet by itself where a family's Origin
    // is one of them. A row over a projection without evidence is left out.
    private List<(OriginRelation Row, bool Own)> PartRows(List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven)> parts)
    {
        var (_, owner, use, _, _) = parts[0];
        var at = new EvidenceUse(this.ConstraintScope(use), use);
        List<BoundConstraint> atoms = [];
        List<BoundType> formed = []; // Of `parts` nothing is read once the walk has begun: a proof may state another signature, whose parts take the list (StateEvidence).
        foreach (var (_, _, _, part, proven) in parts)
        {
            if (proven is null)
            {
                formed.Add(part);
                this.AddFormationAtoms(atoms, part);
            }
            else
            {
                atoms.Add(proven);
            }
        }

        var evidence = this.EvidenceOf(atoms, at);
        foreach (var part in formed)
        {
            this.AddStatedEvidence(evidence, part, at);
        }

        List<(OriginRelation Row, bool Own)> rows = [];
        foreach (var row in evidence)
        {
            Place(row with { Longer = this.OriginAtUse(row.Longer, use, row.Condition), Shorter = this.OriginAtUse(row.Shorter, use, row.Condition) });
        }

        return rows;

        void Place(in OriginRelation row)
        {
            if ((UnboundAtom(row.Longer) ?? UnboundAtom(row.Shorter)) is not null)
            {
                return;
            }

            bool? placed = owner is not DeclarationContainerKoto ? true :
                DeclarationAtom(row.Longer) && DeclarationAtom(row.Shorter) ? FormationRow(row.Longer, row.Shorter, owner) : null;
            if (placed == false && row.Longer.Kind == OriginKind.Intersection)
            {
                for (var i = 0; i < row.Longer.Operands.Count; i++)
                {
                    Place(row with { Longer = row.Longer.Operands[i] });
                }
            }
            else if (placed is { } own)
            {
                rows.Add((row, own));
            }
        }
    }

    // SPEC 15.6.1, 8.6.1 (PLAN G2242, G2588, G2869): the last step of a signature's clauses (StateInOrder) stated after the publication (a
    // document-local rank's, in order or on demand): what its Types and its written projections use, by its own premises, complete by
    // then, before any use reads its clauses. The publication does it for each signature stated before it (PublishEvidence).
    private void StateConditions(Koto signature)
    {
        if (this.publishesConditions == true)
        {
            var saved = this.EnterBody(ExecutableBody.Declarations);
            this.StateEvidence(signature);
            this.StateProjections(signature);
            this.formingBody = saved;
        }
    }

    // SPEC 15.6.1 "A definition may assume that the Types of its signature ... are well-formed", 8.6.1 "A declaration that publishes these
    // obligations publishes their conjunction", 8.9.2 (O-829 (D); B's ruling of 12-19): what the conformances that the Types of `signature` use as
    // evidence need (its inputs, the result it assumes, the Types its where clause names), the paths chosen once, by its own premises, as clauses
    // of its own beside its domains (StateDomains): its body assumes them, and a call, a Function Item's or a Closure's, a comparison and a
    // reading of its contract owe or take them substituted, as every clause. A named signature's after the pass's columns (StateConditions); a Closure's, of its
    // inputs, with its header, held until the publication.
    private void StateEvidence(Koto signature)
    {
        if (signature is FunctionKoto { IsAnonymous: true })
        {
            if (this.publishesConditions is null)
            {
                this.HoldEvidence(null, null, new(this.ConstraintScope(signature), signature));
            }

            if (this.publishesConditions != true)
            {
                return;
            }
        }

        this.evidenceParts.Clear();
        for (var i = 0; i < InputCount(signature); i++)
        {
            this.AddEvidenceParts(null, signature, signature, this.BoundInputType(signature, i));
        }

        this.AddEvidenceParts(null, signature, signature, AssumedResult(signature));
        if (this.scopes.GetValueOrDefault(signature)?.Constraints is { } clauses)
        {
            foreach (var fact in clauses.DirectFacts)
            {
                if (WhereType(fact) is { } named)
                {
                    this.AddEvidenceParts(null, signature, signature, clauses.Stated(named)); // Each use proves them (RequireWhereTypes).
                }
            }
        }

        this.StateParts();
    }

    // States what the parts of a signature use (evidenceParts) among its clauses.
    private void StateParts()
    {
        if (this.evidenceParts.Count != 0 && this.PublishRows(this.evidenceParts))
        {
            this.originStateVersion++; // A premise environment is versioned by the declarations' state.
        }
    }

    // Where `owner` publishes its evidence: a container in its own `column` (PublishEvidence), a signature among its clauses (StateEvidence), those of
    // its written projections in its column too (StateProjections).
    private List<OriginRelation> FormingEvidence(Koto owner, bool column)
        => this.FormationDeclaration(owner).Forming is var forming && column ? forming.FormationEvidence : forming.Relations;

    // The parts of `type`, a Type whose formation's evidence `path` or else `owner` publishes, written or inferred at `use` (evidenceParts), but
    // where the definition there assumes it (AssumesFormation).
    private void AddEvidenceParts(BoundConformancePath? path, Koto owner, Koto use, BoundType? type)
    {
        if (type is { StoresOrigin: true } && !AssumesFormation(use))
        {
            foreach (var part in new WellFormedPremises(this, type, default, type, null, null, WellFormedSubject.InferredType, null, use, default).Parts)
            {
                if (part.StoresOrigin && part.Symbol?.Declaration is DeclarationContainerKoto && this.SlotsBound(part))
                {
                    this.evidenceParts.Add((path, owner, use, part, null));
                }
            }
        }
    }

    // The atoms that a use of `member` proves: a function's clauses under `substitution`, and the conditions of the block that holds it at its
    // declaring Type (SPEC 8.8.2): a call's, or an implementation's in the premises of its requirement. Null for none, so that most calls allocate nothing.
    private List<BoundConstraint>? MemberAtoms(BindingSymbol member, in CallSubstitution substitution, BoundType? declaringType, BindingScope scope)
    {
        List<BoundConstraint>? atoms = null;
        for (var i = 0; member.Declaration is FunctionKoto { TypeConstraints: var clauses } && i < clauses.Count; i++)
        {
            if (clauses[i] is IsKoto clause && HirTables.Constraint(clause) is { } constraint)
            {
                (atoms ??= []).Add(this.ContractConstraint(this.SubstituteConstraint(constraint, substitution), scope, null));
            }
        }

        if (declaringType is not null && member.ConditionalDeclaration?.Operands[1] is SyntaxFormKoto premises)
        {
            foreach (var premise in premises.Operands)
            {
                if (this.SubstitutedPremise((IsKoto)premise, declaringType, scope) is { } atom)
                {
                    (atoms ??= []).Add(atom);
                }
            }
        }

        return atoms;
    }

    private void OweMemberEvidence(BindingSymbol member, in CallSubstitution substitution, BoundType? declaringType, BindingScope scope, Koto use)
    {
        foreach (var atom in CollectionsMarshal.AsSpan(this.publishesConditions != false ? this.MemberAtoms(member, substitution, declaringType, scope) : null))
        {
            this.OweEvidence(atom, scope, use);
        }
    }

    private BoundConstraint Proposition(BoundType type, BindingSymbol contract) => this.InternConstraint(new(ConstraintKind.Contract, type, contract: contract));

    // Those of the conformance that proves `type is contract`.
    private void OweEvidence(BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
    {
        if (this.publishesConditions != false && !type.OriginArguments.Contains(null!))
        {
            this.OweEvidence(this.Proposition(type, contract), scope, use);
        }
    }

    // The clauses of `type` that a well-formed Type gives and those that its use owes at `use` (NextClause): the declared ones, which a Type with a slot
    // left open owes where it is bound (StatesClauses), and the conditions of the conformances that its formation uses as evidence.
    private ClauseCursor GivenClauses(BoundType type, Koto use, in CallableInstance comparison) => ClausesOf(type) with { Evidence = this.GivenEvidence(type, use, comparison) };

    private ClauseCursor OwedClauses(BoundType type, Koto use) => (this.StatesClauses(type) ? ClausesOf(type) : default) with { Evidence = this.OwedEvidence(type, use, default) };

    // SPEC 15.6.1, 15.3.5, 8.6.1 (DECISIONS R7-M460; PLAN G2242): those that a well-formed `type` gives at `use` once the pass publishes them, so that
    // no publication rests on another's order (15.6.1, "Conditions of a conformance path"). What it asks of a path (Unavailable) judges
    // nothing and rests on no given evidence (readsGiven), so a premise environment under construction may read it.
    private List<OriginRelation>? GivenEvidence(BoundType type, Koto use, in CallableInstance comparison)
    {
        if (this.publishesConditions != true || this.readsGiven || !this.UsesEvidence(type))
        {
            return null;
        }

        this.readsGiven = true;
        try
        {
            return this.FormationEvidence(type, new(this.RelationScope(use, comparison)!, use, comparison, Given: true));
        }
        finally
        {
            this.readsGiven = false;
        }
    }

    // SPEC 8.6.1, 8.6.3 (PLAN G2676): those of the conformances that prove what a use of `requirement` proves beside its own conformance
    // (MemberAtoms), read at the bound reference: no part of the column, since each call through the Contract owes them (OweMemberEvidence), so
    // the comparison assumes them, and the requirement's record holds them (AddEvidence).
    private List<OriginRelation>? GivenEvidence(BindingSymbol requirement, in CallSubstitution substitution, BindingScope scope, Koto use, in CallableInstance comparison)
    {
        if (this.publishesConditions != true || this.readsGiven)
        {
            return null;
        }

        this.readsGiven = true;
        try
        {
            return this.MemberAtoms(requirement, substitution, null, scope) is { } atoms ? this.EvidenceOf(atoms, new(scope, use, comparison, Given: true)) : null;
        }
        finally
        {
            this.readsGiven = false;
        }
    }

    // SPEC 15.6.4 step 3, 15.3.6, 10.8 (M's ruling of 12-19; O-831 (B)): those that bound a solve at `use`, in the terms of `pattern`, a part that
    // `definition` writes: what that definition states of it (StateEvidence), else what a well-formed Type gives (GivenEvidence); a condition on
    // a Type argument's Origins bounds none. Each holds in the Semantics cases that the call's binding `pairs` selects (BoundingCase).
    private List<OriginRelation>? BoundingEvidence(BoundType pattern, Koto? definition, in CallSubstitution pairs, Koto use, in CallableInstance comparison)
    {
        var signature = definition is FunctionKoto function ? OriginBinder(function) : definition;
        var rows = signature is FunctionKoto { IsAnonymous: false } or PropertyAccessorKoto or DeclarationContainerKoto // Numbered where `pairs` binds them.
            ? this.publishesConditions == true && this.UsesEvidence(pattern) ? this.FormationEvidence(pattern, new(this.ConstraintScope(signature), signature)) : null
            : this.GivenEvidence(pattern, use, comparison);
        if (rows is null)
        {
            return null;
        }

        var bounds = new List<OriginRelation>(rows.Count);
        foreach (var row in rows)
        {
            if (!BoundsNone(row.Longer, row.Shorter) && this.BoundingCase(row, pairs, use, comparison) is { } condition)
            {
                bounds.Add(row with { Condition = condition });
            }
        }

        return bounds;
    }

    // SPEC 15.6.4 step 3, 8.15.2: the Semantics cases, in the binders of `use`, in which a condition that a callee states over its own binders bounds
    // the solve of a call under its binding `pairs`: those in which the call then owes it (RelationAt); null where the binding selects none.
    // Without a binding (a comparison's inputs) the condition is read at its own signature.
    private BorrowPattern? BoundingCase(in OriginRelation row, CallSubstitution pairs, Koto use, in CallableInstance comparison)
        => pairs.Binder is null ? row.Condition : this.FormationCase(ref pairs, row, use, comparison)?.Condition;

    // SPEC 15.6.1, 15.3.2, 8.6.1 (the owner's O-826 (A); DECISIONS R7-M460): those that a use of `type` at `use` owes, as every use of a
    // conformance does; none for a Type that the definition there assumes, and none at a formation root of a declaration or at a conformance's
    // clause, which the publication reads (PublishEvidence). Before the publication they are held for it; `every`: a definition's part, whose choice of the paths
    // is published there too (StateEvidence), so the early use owes each path's. A row that the premises there prove in its own cases is none (HoldsInItsCases).
    private List<OriginRelation>? OwedEvidence(BoundType type, Koto use, in CallableInstance comparison, bool every = false)
    {
        if (this.publishesConditions == false || !this.UsesEvidence(type) || AssumesFormation(use))
        {
            return null;
        }

        if (this.publishesConditions is null)
        {
            if (FormationOwner(use) is null && !(use is IsKoto clause && ConformingDeclaration(clause) is not null))
            {
                this.HoldEvidence(null, type, new(this.RelationScope(use, comparison)!, use, comparison, Every: every));
            }

            return null;
        }

        List<OriginRelation> owed = [];
        foreach (var row in this.FormationEvidence(type, new(this.RelationScope(use, comparison)!, use, comparison, Every: every)))
        {
            if (!this.HoldsInItsCases(row, use, comparison))
            {
                owed.Add(row);
            }
        }

        return owed;
    }

    // Whether the formation of `type` may use a conformance as evidence: it stores an Origin, its slots are bound, and its declaration or one
    // enclosing it states a Constraint, or its declaration publishes (before the publication: may publish) evidence.
    private bool UsesEvidence(BoundType type)
    {
        if (!type.StoresOrigin || type.Symbol?.Declaration is not DeclarationContainerKoto declaration)
        {
            return false;
        }

        var uses = (this.publishesConditions is null && type.Symbol.LibraryDeclaration is null) || (this.originDeclarations.TryGetValue(declaration, out var stated) && stated.FormationEvidence.Length != 0);
        for (var container = declaration; !uses && container is { IsRoot: false }; container = container.Parent as DeclarationContainerKoto)
        {
            uses = container.ConstraintNodes.Count != 0;
        }

        return uses && this.SlotsBound(type);
    }

    // SPEC 8.6.1, 15.3.7 (PLAN G2242): whether a conformance's comparison, refuted, rests on conditions that the pass has not published: a Type of
    // its required signature or the conforming Type may use evidence. The conformance is verified again after the publication
    // (ValidateConformances, each read of it before that), so the refusal is none yet.
    private bool AwaitsConditions(in CallableInstance comparison)
    {
        if (this.publishesConditions is not null)
        {
            return false;
        }

        var query = this.visitedParts.Begin(this.storageVersion);
        var awaits = Uses(this.SelfType(comparison.Requirement.Conformance!.Type)) || Uses(comparison.Expected!);
        this.visitedParts.End(query);
        return awaits;

        bool Uses(BoundType type)
        {
            var uses = this.UsesEvidence(type);
            for (var i = 0; !uses && i < type.Components.Count; i++)
            {
                uses = this.FirstVisit(type.Components[i], query) && Uses(type.Components[i]);
            }

            return uses;
        }
    }

    // SPEC 15.6.1, 15.3.2, 8.2.3: the Origin conditions of the conformances that the formation of `formed` uses for its Constraints, at an
    // occurrence: those that prove the Constraints of its declaration and of each container enclosing it, at its arguments (as
    // EndTypeFormation proves them), and those its declaration publishes (OriginDeclaration.FormationEvidence); what a use owes is less what
    // the premises there prove.
    private List<OriginRelation> FormationEvidence(BoundType formed, in EvidenceUse at)
    {
        List<BoundConstraint> atoms = [];
        this.AddFormationAtoms(atoms, formed);
        var rows = this.EvidenceOf(atoms, at);
        this.AddStatedEvidence(rows, formed, at);
        return rows;
    }

    // The atoms that forming `formed` proves: the clauses of its Containers.
    private void AddFormationAtoms(List<BoundConstraint> atoms, BoundType formed)
    {
        for (var container = (DeclarationContainerKoto?)formed.Symbol!.Declaration; container is { IsRoot: false }; container = container.Parent as DeclarationContainerKoto)
        {
            for (var i = 0; i < container.ConstraintNodes.Count; i++)
            {
                var clause = container.ConstraintNodes[i];
                if (HirTables.Constraint(clause) is { } condition && this.RolePart(clause, condition, RoleColumn.Formed) is { } part)
                {
                    atoms.Add(this.StoredConstraint(part, formed));
                }
            }
        }
    }

    // Adds to `rows` what the declaration of `formed` publishes of its own formation (OriginDeclaration.FormationEvidence), at `formed`.
    private void AddStatedEvidence(List<OriginRelation> rows, BoundType formed, in EvidenceUse at)
    {
        if (this.originDeclarations.TryGetValue(formed.Symbol!.Declaration, out var stated))
        {
            foreach (var row in this.RelationsAt(formed, stated.FormationEvidence, at))
            {
                if ((at.Given || this.Remains(row, at)) && !rows.Contains(row))
                {
                    rows.Add(row);
                }
            }
        }
    }

    // What an owe held for the publication owes (HoldEvidence) once the pass's columns are published: at the publication, or at once after it.
    private void OweHeld(BoundConstraint? constraint, BoundType? formed, in EvidenceUse at)
    {
        if (constraint is not null)
        {
            this.OweEvidence(constraint, at.Scope, at.Use);
        }
        else if (formed is not null)
        {
            this.FormEvidence(this.OwedEvidence(formed, at.Use, at.Comparison, at.Every) ?? [], at.Use);
        }
        else
        {
            this.StateEvidence((FunctionKoto)at.Use);
        }
    }

    private void HoldEvidence(BoundConstraint? constraint, BoundType? formed, in EvidenceUse at)
    {
        Debug.Assert(!this.querying, "A selection query holds no owe (querying; InternalInvariant; PLAN G2945).");
        if (!this.holdsEvidence)
        {
            throw new InvalidOperationException($"An owe at `{at.Use}` met no publication of its pass (InternalInvariant; PLAN G2242).");
        }

        this.earlyEvidence.Add((constraint, formed, at, this.formingBody));
    }

    private void OweEvidence(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        if (this.publishesConditions is null)
        {
            this.HoldEvidence(constraint, null, new(scope, use));
            return;
        }

        this.FormEvidence(this.EvidenceOf([constraint], new(scope, use)), use);
    }

    // The rows of `atoms`, each once: one walk, apart from one in progress whose proof formed a Type or compared a callable.
    private List<OriginRelation> EvidenceOf(List<BoundConstraint> atoms, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        if (atoms.Count == 0)
        {
            return rows;
        }

        var enclosing = (this.evidenceRows, this.evidenceSupplies, this.evidenceRests);
        (this.evidenceRows, this.evidenceSupplies, this.evidenceRests) = (new(), new(), int.MaxValue);
        try
        {
            foreach (var atom in atoms)
            {
                Join(rows, this.EvidenceRows(this.ContractConstraint(atom, at.Scope, self: null), at));
            }

            return rows;
        }
        finally
        {
            (this.evidenceRows, this.evidenceSupplies, this.evidenceRests) = enclosing;
        }
    }

    private void FormEvidence(List<OriginRelation> rows, Koto use)
    {
        foreach (var row in rows)
        {
            if (this.HoldsInItsCases(row, use, default))
            {
                continue;
            }

            this.FormBodyRelation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, row.Longer, row.Shorter, Clause: row.Syntax, Condition: RequiredCondition(row.Condition)));
        }
    }

    // A conjunction owes both operands' rows; a disjunction, a negation and an identity give nothing that a conformance's binding names.
    private List<OriginRelation> EvidenceRows(BoundConstraint constraint, in EvidenceUse at) => constraint switch
    {
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => [.. this.EvidenceRows(left, at), .. this.EvidenceRows(right, at)],
        { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } => this.EvidenceRows(subject, contract, at),
        _ => [],
    };

    // The rows of the evidence of `type is contract` at `at` (AddEvidenceRows), each once. An atom met again while it is walked
    // gives none: what it owes is that walk's, and what rests on it is kept for that walk alone.
    private List<OriginRelation> EvidenceRows(BoundType type, BindingSymbol contract, in EvidenceUse at)
    {
        if (!at.Given)
        {
            this.ConformanceInput(ref type, ref contract, at.Scope);
        }

        var depth = this.evidenceRows.Count;
        if (!this.evidenceRows.TryAdd((type, contract), (null, depth)))
        {
            var (known, open) = this.evidenceRows[(type, contract)];
            this.evidenceRests = known is null ? Math.Min(this.evidenceRests, open) : this.evidenceRests;
            return known ?? [];
        }

        var (rows, enclosing) = (new List<OriginRelation>(), this.evidenceRests);
        this.evidenceRests = int.MaxValue;
        this.AddEvidenceRows(rows, depth, type, contract, at);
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
    // path that rests on the evidence that it is to give is none (SPEC 8.3.3). What a well-formed Type gives (EvidenceUse.Given) where no definition
    // states it (StateEvidence), as a Function Type's input does not, is what every use that formed it owed, also where a premise proves it, since
    // whoever gave the premise owed it: what the conditions of every available path of the conformance prove (Common), since a use may
    // have chosen any of them; a path that is Refuted there is none (Unavailable).
    private void AddEvidenceRows(List<OriginRelation> rows, int depth, BoundType type, BindingSymbol contract, in EvidenceUse at)
    {
        if (contract.Contract is not { } shape || this.DeclarationFailed(contract.Declaration) || (!at.Given && this.PremiseRefines(type, contract, at.Scope)))
        {
            return;
        }

        if (contract.Intrinsic == IntrinsicKind.Copy && !JudgedByDeclaration(type))
        {
            this.AddCopyRows(rows, type, contract, at);
            return;
        }

        if ((at.Given ? ImplTable.Builtin(type, contract) : this.BuiltinConformance(type, contract, at.Scope, at.Use)).Kind == ImplTable.BuiltinKind.Composed)
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                Join(rows, this.EvidenceRows(type.Components[i], contract, at));
            }

            return;
        }

        if (type.Symbol is null || (at.Given ? this.KnownConformance(type, contract.Type!, out _)?.Identity : this.SelectConformance(type, contract.Type!, at.Scope, at.Use, out _)) is not { Invalid: false } identity)
        {
            // No conformance selects, so no row: (a) a Given reading of a Type no declaration states; (b) a call's Constraint whose Step 5
            // judgment is Unknown, decided by the Final check after publication, which records a refutation itself (temporary: PLAN G2794
            // owes it where the Final check proves it); (c) a per-call callable's forced Proven; (d) a Type parameter's atom that PrimitiveInteger
            // or a Wrapping supplies (SPEC 8.7.4, ProveConformance). (c) and (d) are Proven with no declared conformance behind them, so a
            // Proven verdict is no broken contract here.
            return;
        }

        var enclosing = this.evidenceSupplies.GetValueOrDefault(identity, (Depth: int.MaxValue, Height: int.MaxValue));
        if (type.Height >= enclosing.Height)
        {
            this.evidenceRests = Math.Min(this.evidenceRests, enclosing.Depth);
            return;
        }

        this.evidenceSupplies[identity] = (depth, type.Height);
        foreach (var (premise, _) in new SupplyPremises(this, shape, type, at.Scope))
        {
            Join(rows, this.EvidenceRows(premise, at));
        }

        this.evidenceSupplies[identity] = enclosing;

        var (met, resting, available) = (this.evidenceRests, int.MaxValue, false);
        List<OriginRelation> owed = [], rested = []; // What the paths that stand alone leave, and those that rest on a walk in progress.
        List<List<OriginRelation>> ways = []; // What each path that stands alone gives (Given).
        foreach (var path in this.impls.PathsOf(identity))
        {
            if (FailedPath(path) is not null || (at.Given ? this.Unavailable(path, type, at.Scope) : this.ProveConformanceConditions(path, type, at.Scope, at.Use) != ConstraintProof.Proven))
            {
                continue;
            }

            this.evidenceRests = int.MaxValue;
            var left = this.PathRows(path, type, at);
            if (this.evidenceRests != int.MaxValue)
            {
                Join(rested, left);
                resting = Math.Min(resting, this.evidenceRests);
                continue;
            }

            if (left.Count == 0 && !at.Every)
            {
                owed.Clear();
                ways.Clear();
                available = true;
                break;
            }

            if (at.Given)
            {
                ways.Add(left);
            }
            else
            {
                Join(owed, left);
            }

            available = true;
        }

        if (ways.Count > 0)
        {
            owed = ways is [var only] ? only : this.Common(ways, at.Use);
        }

        Join(rows, available ? owed : at.Given ? [] : rested); // Where no path stands alone, what the walk in progress lacks is still owed.
        this.evidenceRests = available ? met : Math.Min(met, resting);
    }

    // What each of `ways`, the conditions of each path, gives by itself: a relation that all have, in the Semantics cases of all, and one that
    // each proves in every case, through others too (ProvenByEach, as a record's evidence reads its paths). One that a path proves only through
    // others and only in some cases is left out, and so is one that no case of all has: the reader assumes less. Each end is read as a comparison reads it at `use`
    // (ComparedAtUse): two slots of an annotation that equalities make one Origin are one.
    private List<OriginRelation> Common(List<List<OriginRelation>> ways, Koto use)
    {
        ways = ways.ConvertAll(way => way.ConvertAll(x => x with { Longer = this.ComparedAtUse(x.Longer, use, x.Condition), Shorter = this.ComparedAtUse(x.Shorter, use, x.Condition) }));
        var common = ways[0];
        for (var i = 1; i < ways.Count; i++)
        {
            var way = ways[i];
            common = [.. common.SelectMany(x => way.Where(y => x == y with { Syntax = x.Syntax, Condition = x.Condition, FixedBinders = x.FixedBinders })
                .Select(y => x with { Condition = x.Condition | y.Condition, FixedBinders = x.FixedBinders | y.FixedBinders })).Where(static x => (x.Condition & x.FixedBinders).IsNone).Distinct()];
        }

        var each = this.ProvenByEach(ways.ConvertAll(static way => way.Where(static x => (x.Condition | x.FixedBinders).IsNone)
            .SelectMany(static x => x.Equality ? new[] { (x.Longer, x.Shorter), (x.Shorter, x.Longer) } : [(x.Longer, x.Shorter)]).ToList()));
        Join(common, [.. each.Select(x => ways[0][0] with { Longer = x.Longer, Shorter = x.Shorter, Equality = false, Condition = BorrowPattern.None, FixedBinders = BorrowPattern.None })]);
        return common;
    }

    // The conditions of one path at `type` (PathConditions; the proof of the path's conditions formed its declared Self) and of the evidence
    // for its `when` premises, for a use's owe those that its premises do not prove.
    private List<OriginRelation> PathRows(BoundConformancePath path, BoundType type, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        if (this.PathConditions(path, type, at) is not (var own, var premises))
        {
            return rows;
        }

        Join(rows, own);
        foreach (var premise in premises)
        {
            Join(rows, this.EvidenceRows(premise, at));
        }

        if (!at.Given)
        {
            var place = at;
            rows.RemoveAll(x => !this.Remains(x, place));
        }

        return rows;
    }

    // O-829 (D) point 2: nothing is left of a relation between fixed Origins that the premises established at the use prove, nor of one that
    // holds in every body and constrains none of its regions: `static` outlives every Origin and a fixed Origin each Borrow of a local
    // (SPEC 15.6.5). Any other relation of the body is left, whatever the body has related its regions to so far, and so is one that only the
    // evidence of the definition's own Types gives (OriginPremiseRule.Evidence): the body's judge reads that premise, the choice of a path does not.
    private bool Remains(in OriginRelation row, in EvidenceUse at)
    {
        var (longer, shorter, body) = (this.RegionValueAtUse(row.Longer, at.Use, default), this.RegionValueAtUse(row.Shorter, at.Use, default), this.formingBody);
        return !HeldAlone(longer, shorter) && longer.Kind != OriginKind.Static && !(FixedIn(longer, body) && BodyLocalIn(shorter, body)) &&
            (ConstrainsRegions(longer, shorter, body) || !this.ProvesOriginOutlives(row.Longer, row.Shorter, at.Use, body, at.Comparison, excluded: OriginPremiseRules.Of(OriginPremiseRule.Evidence)));
    }

    // SPEC 15.6.5: whether a row of cases where some binder is no borrow (OriginRelation.FixedBinders) holds at `use` by the premises there, the evidence of
    // the definition's own Types among them: they prove it in those cases, so a use owes nothing of it in any. A relation of the body (ConstrainsRegions)
    // is never decided so. Asked where a row is about to be owed (never where a path is chosen, Remains), since a body's row names borrows alone.
    private bool HoldsInItsCases(OriginRelation row, Koto use, CallableInstance comparison)
    {
        var body = this.formingBody;
        return !row.FixedBinders.IsNone && !ConstrainsRegions(this.RegionValueAtUse(row.Longer, use, default), this.RegionValueAtUse(row.Shorter, use, default), body) &&
            Proves(row.Longer, row.Shorter) && (!row.Equality || Proves(row.Shorter, row.Longer));

        bool Proves(BoundOrigin longer, BoundOrigin shorter)
            => this.AnswerOriginOutlives(longer, shorter, use, body, comparison, RequiredCondition(row.Condition), default, row.FixedBinders) == OriginEntailment.Proven;
    }

    // SPEC 15.6.1, "Conditions of a conformance path", one level: the path read at its declared path and Self (DeclaredPathAt), its own
    // conditions there as a Type's formation is read at its occurrence (RelationAt, its Semantics cases at `place`), each with its clause, and
    // its `when` premises as atoms, which the scope there only forms; null where the declared Self does not form. It selects and proves nothing.
    private (List<OriginRelation> Rows, List<BoundConstraint> Premises)? PathConditions(BoundConformancePath path, BoundType type, in EvidenceUse place)
    {
        if (this.DeclaredPathAt(path, type) is not (var declared, var at))
        {
            return null;
        }

        this.evidencePaths++;
        List<BoundConstraint> premises = [];
        for (var i = 0; i < declared.Premises?.Operands.Length; i++)
        {
            if (this.SubstitutedPremise((IsKoto)declared.Premises.Operands[i], at, place.Scope) is { } premise)
            {
                premises.Add(premise);
            }
        }

        return (this.RelationsAt(at, CollectionsMarshal.AsSpan(declared.OriginConditions), place), premises);
    }

    // The images of relations published over `type`'s declaration at its occurrence `at` (RelationAt, its Semantics cases there).
    private List<OriginRelation> RelationsAt(BoundType type, ReadOnlySpan<OriginRelation> relations, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        foreach (var row in new RelationImages(this, OccurrenceOf(type, [BoundOrigin.Static]), relations, at.Use, at.Comparison))
        {
            rows.Add(row);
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

    // SPEC 8.6.1, 8.8.3, 8.3.2: the ancestors of `self is shape`'s reference (what uses `self is shape` may use each) and the premises that it
    // supplies (ContractSupply), each an atom that `scope` only forms, when reached, and whether it is an ancestor's. A clause on a family
    // (`Elem(step) is K`) holds for every `step`, so the conformance's verification proves it (SPEC 8.5.4; AddClauseParts). It selects and
    // proves nothing.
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
