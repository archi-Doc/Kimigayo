// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding's own judgment of declared Origin relations (SPEC 15.3.3, 15.3.6, 15.6.1, 15.6.5; DECISIONS BU-26, R4-M101, R7-M66): once
// per pass, after the bodies, the clauses of each completed declaration that proof alone does not establish, then the declaration rows.
// - Responsibility: ValidateOriginRelations takes a clause proof alone does not establish by its owner's part: a Field's, Case's,
//   alias's or associated formation's it judges over FailedDeclaredRelation (JudgeDeclaredRelation), a local's it forms as the clause's
//   row (FormLocalClause, a body relation A5 judges); and it forms the own clauses' rows of each written Type formed in a declaration
//   frame at its root (DeclarationTypeRoot, AddTypeClauseObligations); PublishFormations, after the declaration headers and before every
//   body (PLAN G2426), decides which declaration rows are a struct's or enum's published formation (FormationOwner; SPEC 15.3.2, 15.3.3,
//   O-757 (A)), which a conformance's column publishes instead (SPEC 8.6.1, O-820 (B')) and which it judges;
//   JudgeDeclarationRows is the one judge of the other Origin rows Binding formed with no executable body (DeclarationAtom, UnboundAtom),
//   through R4-M118's chain rule for a row with an Unbound end (Binding.OriginClauses.Chains.cs; DECISIONS BU-62).
// - Inputs: the completed Origin declarations, the pass's obligations, the pass's nodes with their FormedTypes rows' frames, and the proof
//   and relation judge (Binding.OriginProof.cs, JudgeDeclarationPosition).
// - Outputs: a struct's or enum's formation (OriginDeclaration.FormationRows, its one writer), its where clauses' Types included: a
//   declaration's where clause writes Types whose well-formedness is part of its public well-formedness (SPEC 15.3.3, 15.3.7, 8.15.1;
//   owner O-789 (P)), a function's premises beside its signature Types (ExtractOriginPremises), Origin relation records (RecordOrigin;
//   a declaration row's and a chain's through PublishCallRelations), a row with an
//   Unbound end resting on its atom's failed cause (UnboundCause; rule W, no failure), or the located Unsupported limit where the atom
//   has none, obligations for the clauses the judge leaves to region inference, and a local clause's row (FormLocalClause; a body
//   relation, which A5 judges, DECISIONS R7-M66).
// - Invariants: a clause is taken by its owner's part only, and FailedDeclaredRelation takes no steering flag; a clause's rows are its
//   owner's body's (a local's, or none for a declaration's); the declaration judge judges in its own frame (ExecutableBody.Declarations,
//   DECISIONS BU-89), a judged or published declaration row leaves the obligations (a row is published or judged, never both; a nested
//   signature's result is judged wherever it is written, SPEC 15.3.4, 15.6.1), and a row whose ends are not declaration atoms stays for
//   the view's validation (R4-M101 E2).
// - Prohibitions: no proof or judgment of its own (the proof and the judge decide); no message text (the diagnostics adapter writes it).
public sealed partial class Binding
{
    private readonly Dictionary<BoundOrigin, List<Koto>> itemRegions = new(); // the calls that brought each region (JudgeItemRows)
    private readonly List<(BindingObligation Obligation, BoundOrigin Longer, BoundOrigin Shorter)> fixedRows = new();

    // R4-M101 E2 as BU-89 widens it: an end of a declaration's row: an Unbound atom, an Origin fixed in the declaration judge's frame (a
    // parameter, input or static, or an enclosing body's Origin the declaration names, SPEC 15.3.4), or a meet of them.
    private static bool DeclarationAtom(BoundOrigin origin)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return origin.Kind == OriginKind.Unbound || FixedIn(origin, ExecutableBody.Declarations);
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!DeclarationAtom(origin.Operands[i]))
            {
                return false;
            }
        }

        return true;
    }

    // The first Unbound atom of an end, an Origin its declaration left pending at its binder, the Type occurrence that omits it.
    private static BoundOrigin? UnboundAtom(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Unbound)
        {
            return origin;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (UnboundAtom(origin.Operands[i]) is { } atom)
            {
                return atom;
            }
        }

        return null;
    }

    // SPEC 15.3.2, 15.3.3, 8.5.4, 8.6.1 (O-757 (A), O-819 (B), O-789 (P), O-820 (B'), O-833 (A)): whose well-formedness the rows of a
    // declaration Type `node` are, and the struct or enum that declares it: its formation's, for a Type written in one of its Field's
    // (instance storage) or payload's declared Types, in one of its where clauses' requirements or in its base Type; one of its
    // conformances', for a Type written in an associated specification or a conformance's argument; through every Type argument, outside
    // a nested Function Type (whose result is judged where it occurs, SPEC 15.6.1); null for every other Type, a Field initializer's
    // included. The walk ends at the first parent that is no Type argument's (FormationEnd): its formation root's (FormationRoot).
    private static (Koto Declaration, bool Conformance)? FormationOwner(Koto node) => FormationRoot(FormationEnd(node));

    // Where the written Type that holds `node` ends, the one owner of that end: the first node whose parent is a Function Type, a declaration,
    // a clause or a syntax form of which it is no Type component (a rooted name is a part of its Type, SPEC 9.6), else the outermost node (no
    // parent). Its parent is a Function Type exactly when `node` is written inside a nested signature (SPEC 15.3.4).
    private static Koto FormationEnd(Koto node)
    {
        var current = node;
        while (current.Parent is { } parent && parent is not (FunctionTypeKoto or DeclarationKoto or IsKoto or SyntaxFormKoto { TypeComponentCount: 0 }))
        {
            current = parent;
        }

        return current;
    }

    // SPEC 15.3.2, 8.5.4, 15.3.3, 8.15.1, 8.6.1 (O-757 (A), O-819 (B), O-789 (P), O-820 (B'), O-833 (A); DECISIONS R7-M422 L1,
    // R7-M460): the root `node` is, with the struct or enum that declares it, which FormationRow's container walk reads. Its
    // formation's: a Type written directly as one of its Field's (instance storage) or payload's declared Types, as the requirement of one of
    // its where clauses or as its base. A conformance's (Conformance), whose own rows its column publishes (PublishConformanceConditions)
    // and no formation holds: a Type written as an associated specification, at the declaration's level or in a conditional conformance's
    // block, or as a conformance's bound reference `Self is C<...>` (ConformingDeclaration). It is FormationOwner's first step, which
    // FormationOwner reads at the end of its walk; null for every other node, a Type nested in a root included.
    private static (Koto Declaration, bool Conformance)? FormationRoot(Koto node) => node.Parent switch
    {
        PropertyKoto { Parent: StructKoto container } field => IsStoredVariable(field) && ReferenceEquals(field.TypeKoto, node) ? (container, false) : null,
        SyntaxFormKoto { Akind: KotoKind.EnumCase, Parent: SyntaxFormKoto { Akind: KotoKind.EnumCase, Parent: EnumKoto container } } => (container, false),
        IsKoto clause when !ReferenceEquals(clause.Right, node) => null,
        IsKoto clause when clause.IsAssociatedConstraint || IsSelfConstraint(clause) => ConformingDeclaration(clause) is { } declaration ? (declaration, true) : null, // Parser.ParseAssociatedTypeItem's form too.
        IsKoto { Parent: StructKoto or EnumKoto } clause => (clause.Parent!, false),
        StructKoto { BaseClause: { } clause } heir => ReferenceEquals(clause, node) ? (heir, false) : null,
        _ => null,
    };

    // The struct or enum whose conformance a conformance clause or an associated specification is: written at its level, or as a conditional
    // conformance or in its block (SPEC 8.8.2); null anywhere else (a Contract's, a function's where clause).
    private static Koto? ConformingDeclaration(IsKoto clause) => clause.Parent switch
    {
        StructKoto or EnumKoto => clause.Parent,
        SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: StructKoto or EnumKoto } conditional => conditional.Parent,
        CodeBlockKoto { Parent: SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: StructKoto or EnumKoto } conditional } => conditional.Parent,
        _ => null,
    };

    // Whether `owner` or a container enclosing it declares the parameter `origin`: a slot, or a Type parameter's owned atom.
    private static bool Declares(Koto owner, BoundOrigin origin)
    {
        var declaring = origin.Declaration;
        while (declaring is not (null or DeclarationContainerKoto or FunctionKoto))
        {
            declaring = declaring.Parent;
        }

        Koto? container = owner;
        while (container is DeclarationContainerKoto { IsRoot: false } && !ReferenceEquals(container, declaring))
        {
            container = container.Parent;
        }

        return container is DeclarationContainerKoto { IsRoot: false };
    }

    // Whether the row `longer outlives shorter` of a formation root is `owner`'s formation row: it names a declaration parameter of `owner`,
    // a slot (a pair's `o` included) of it or of a container enclosing it, or the owned atom of a Type parameter one of them declares (by
    // its Declaration), a meet's operand included, and no associated family's own Origin parameter (its Declaration the specification,
    // AssociatedHead). Such a row is that specification's, judged there with the requirement's parameters substituted by
    // position (SPEC 8.5.4), never published. Null for a row that names any other owned atom, which only a projection without evidence
    // leaves (a closed one's, its Declaration a Contract, or the parameter's it was not substituted for, OwnedImage): it rests on that
    // projection's record (SPEC 23.1.2). Any other Parameter end is InternalInvariant_Kd.
    private static bool? FormationRow(BoundOrigin longer, BoundOrigin shorter, Koto owner)
    {
        var (own, family, failed) = (false, false, false);
        Read(longer);
        Read(shorter);
        return failed ? null : own && !family;

        void Read(BoundOrigin origin)
        {
            if (origin is { Kind: OriginKind.Parameter, Declaration: { } declaring } && !(family |= AssociatedHead(declaring) is OriginApplicationKoto))
            {
                if (Declares(owner, origin))
                {
                    own = true;
                }
                else if (origin.OwnedType is not null)
                {
                    failed = true;
                }
                else
                {
                    // SPEC 15.3.2, 6: a formation root names its owner's, an enclosing container's or a family's Origins only, so another
                    // declaration's slot is a broken substitution (OccurrenceOrigins), never a row (DECISIONS R7-M422).
                    throw new InvalidOperationException($"The formation row of `{owner}` names `{origin}`, another declaration's Origin (InternalInvariant; PLAN G2138).");
                }
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                Read(origin.Operands[i]);
            }
        }
    }

    // Whether the formation holds a row equal to `longer outlives shorter` (`==` when `equality`) in `cases` or in every case, or,
    // for `outlives`, a row whose longer end is a meet with `longer` as an operand (a meet outlives `shorter` only where each operand does).
    // A domain row holds a relation only as a domain (`domain`; OriginPremiseRule.Domain), and the row of a pair's own layer only that layer's
    // (`layer`; OriginRelation.Layer: a use may owe less of it), so the order of the Fields never decides a rule. Each half of the cases is `cases`' or none (PLAN G3216): a
    // row of cases where a binder is `owner` holds it in those alone.
    private static bool HoldsEqual(
        List<OriginRelation> rows, BoundOrigin longer, BoundOrigin shorter, bool equality, RegionCases cases, bool domain = true, BindingSymbol? layer = null)
    {
        foreach (var held in rows)
        {
            if ((ReferenceEquals(held.Longer, longer) || (!equality && held.Longer.Kind == OriginKind.Intersection && held.Longer.Operands.Contains(longer))) &&
                ReferenceEquals(held.Shorter, shorter) && held.Equality == equality && (held.Cases.Fixed == cases.Fixed || held.Cases.Fixed.IsNone) && (held.Cases.Absent == cases.Absent || held.Cases.Absent.IsNone) && (domain || held.Rule != OriginPremiseRule.Domain) &&
                (held.Layer is null || ReferenceEquals(held.Layer, layer)))
            {
                return true;
            }
        }

        return false;
    }

    // A formation is a set of relations up to implication (DECISIONS R7-M422; SPEC 15.3.5, 15.2.3; PLAN G2421): a row equal to one it holds,
    // whatever its syntax, adds nothing, nor does an `outlives` row over a projection's owned atom, or a meet of such atoms and Origins,
    // that the formation's leaf implies (SPEC 15.2.3's forward implication through held projection rows, PartsOutlive), so the
    // publication's repetition ends once a pass adds no new relation: a projection that grows through an occurrence of the Type in its own
    // storage (`S<T.(N).Next>`, `S<T.(N).Next(a)>`) adds no row its subject's row implies.
    private bool Holds(List<OriginRelation> rows, BoundOrigin longer, BoundOrigin shorter, in BindingObligation row, BindingSymbol? layer)
        => HoldsEqual(rows, longer, shorter, row.Equality, new(row.Cases.Fixed), row.Domain, layer) || (!row.Equality &&
            (longer.Kind == OriginKind.Intersection || longer.Projection is not null) && new FormationLeaf(this, rows, row.Use).Holds(longer, shorter, row.Cases.Fixed));

    // A root of the declaration judge's walk, a written Type formed in a declaration frame (SPEC 15.3.3, 15.6.1): a Function Type's written
    // result, of any owner (R4-M162), or an outermost Type (its parent no Type) at no signature position (TypeContext: a parameter's or
    // receiver's, a result's, a specialization's argument; SPEC 15.4.2), whose Types are premises; a Constraint clause's Type is one. The
    // root's walk forms the Types below it (AddTypeClauseObligations), so each written Type is one root's.
    private bool DeclarationTypeRoot(Koto node)
        => FormedTypeRows.Frame(node) == FormationFrame.Declaration && (node.Parent is FunctionTypeKoto function ? ReferenceEquals(function.ReturnType, node) :
            node.Parent is not TypeKoto && (node.Parent is null || !FormedTypeRows.Contains(node.Parent)) &&
            this.TypeContext(node, this.ConstraintScope(node)).Position is not (TypePosition.Parameter or TypePosition.Result));

    // SPEC 15.3.3: the clauses of each completed declaration that proof alone does not establish, in declaration order, taken by
    // their owner's part: a local's (a FieldKoto, the parser's local declaration) formed as its row by the local part, FormLocalClause,
    // and any other owner's, a Field's, Case's, alias's or associated formation's, judged by the declaration part, JudgeDeclaredRelation:
    // a declaration's own clause, which Binding alone judges. Then the declaration's rows, JudgeDeclarationRows.
    private void ValidateOriginRelations()
    {
        foreach (var declaration in this.originDeclarations.Values.In(this.pass))
        {
            if (!declaration!.Completed || declaration.Owner is FunctionKoto or PropertyAccessorKoto or DeclarationContainerKoto || IsAssociatedRequirement(declaration.Owner))
            {
                continue;
            }

            // A clause's rows are its owner's body's: a local's, or none for a declaration's (DECISIONS R4-M101 E1).
            var saved = this.EnterBody(declaration.Body);
            try
            {
                this.ValidateOriginRelations(declaration);
            }
            finally
            {
                this.formingBody = saved;
            }
        }

        // DECISIONS R4-M162, BU-26: each written Type formed in a declaration frame is the declaration judge's after Completion: its own
        // clauses' rows at each root, in the judge's frame (FormedTypeRows' frame, the one its producer published).
        var frame = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            for (var i = 0; i < this.nodes.Count; i++)
            {
                if (this.nodes[i] is { } node && HirTables.TypeOf(node) is { } type && this.DeclarationTypeRoot(node) && FormationOwner(node) is null)
                {
                    this.AddDeclaredTypeObligations(type, node); // A formation root's rows were walked once, by PublishFormations.
                }
            }
        }
        finally
        {
            this.formingBody = frame;
        }

        this.JudgeDeclarationRows();
    }

    // SPEC 15.6.1, 8.2.3: the clauses of the declared Type at the root `node`: as written, whose applied projections state their own domains
    // (CountsOutside), and as the declaration owes it (OwedType; PLAN G2863), whose rows are the same where nothing is resolved.
    private void AddDeclaredTypeObligations(BoundType type, Koto node)
    {
        this.AddTypeClauseObligations(type, node);
        if (this.OwedType(type, node) is var owed && !ReferenceEquals(owed, type))
        {
            this.AddTypeClauseObligations(owed, node);
        }
    }

    // SPEC 15.3.2, 15.3.3, 15.3.5, 15.6.1, 8.5.4 (O-757 (A), O-819 (B); PLAN G2138; DECISIONS R7-M422): a struct's or enum's formation, the
    // rows of its Fields', payloads', where clauses' and base Types (each layer's stored-Origin rows, formed at the layer's binding, and each
    // nested Type's clauses and formation, AddTypeClauseObligations) over its own Origins (FormationRow): published, never judged.
    // NextClause enumerates it after the declared clauses, so every reader of that one enumeration proves it where the Type is formed and
    // assumes it where the Type is assumed well formed, the Type's own members (R1) included. SPEC 8.6.1 (O-820 (B'), O-833 (A); DECISIONS
    // R7-M460): the same walk forms a conformance's roots, its associated specifications and its bound reference, whose own rows leave
    // the obligations, its column's (PublishConformanceConditions), never a formation's. A closed row and a family's stay this judge's
    // (JudgeDeclarationRows), as does a Field's or Case's attached clause (JudgeDeclaredRelation). Run after the
    // declaration headers and before every body (BindDeclarations; PLAN G2426); the walk repeats while a formation grew, since a holder's
    // rows read its stored Types' formations. Rule W (O-774 (A)): while the walk builds them no formation is a premise (FormationPublished),
    // so every remaining condition is computed from the declarations' public premises, whatever the Field order; the walk ends because a
    // formation is a set up to SPEC 15.2.3's implication (Holds: a pass that adds no new row to any set grew nothing) and a declaration's
    // atoms are finite up to it, but for a projection family that a nested occurrence grows and no held row implies (PLAN G2421 (C),
    // pending). Then every declaration of the pass publishes its formation at once, the one write of FormationPublished, with one
    // originStateVersion bump, so no premise environment built before is reused after; a frozen library declaration's stays published.
    private void PublishFormations()
    {
        var frame = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            for (var grew = true; grew; grew = this.MoveFormationRows())
            {
                for (var i = 0; i < this.nodes.Count; i++)
                {
                    if (this.nodes[i] is { } node && HirTables.TypeOf(node) is { } type && FormationOwner(node) is not null && this.DeclarationTypeRoot(node))
                    {
                        this.AddDeclaredTypeObligations(type, node);
                    }
                }
            }

            foreach (var declaration in this.originDeclarations.Values.In(this.pass))
            {
                declaration!.Forming.Published = true;
            }

            this.originStateVersion++;
        }
        finally
        {
            this.formingBody = frame;
        }
    }

    // The Origin declaration that carries `owner`'s formation: a struct or enum with no clause and no Origin set has none yet
    // (PrepareOriginDeclarations), so it is made and completed empty by the formation's own steps, as BindTypeOriginContracts does.
    private OriginDeclaration FormationDeclaration(Koto owner)
    {
        var declaration = this.OriginDeclarationFor(owner);
        if (!declaration.Completed)
        {
            var frame = this.EnterBody(default);
            try
            {
                this.CompleteOriginDeclaration(this.BeginOriginDeclaration(owner, this.scopes[owner]));
            }
            finally
            {
                this.formingBody = frame;
            }
        }

        return declaration;
    }

    // Moves each declaration row of a formation root (FormationOwner) whose ends are declaration atoms, neither Unbound, and that is its
    // owner's formation row (FormationRow) from the obligations into the owner's formation, unless the premises at its use entail it (the
    // owner's public premises, R1: its clauses and its containers', never a formation not yet published, rule W). Its Syntax is the clause
    // it substitutes, else its layer, the related location of a use's record. A compiler-managed representation's own rule joins its
    // formation the same way.
    // Whether a formation grew.
    private bool MoveFormationRows()
    {
        var (remaining, grew) = (0, false);
        var session = this.OpenPremiseSession();
        try
        {
            for (var i = 0; i < this.obligations.Count; i++)
            {
                var row = this.obligations[i];
                if (row is not { Kind: BindingObligationKind.OriginOutlives, Body.IsBody: false, Longer: { } longer, Shorter: { } shorter } ||
                    FormationOwner(row.Use) is not { } owner ||
                    !DeclarationAtom(longer = this.OriginAtUse(longer, row.Use, new(row.Cases.Fixed))) || !DeclarationAtom(shorter = this.OriginAtUse(shorter, row.Use, new(row.Cases.Fixed))) ||
                    (UnboundAtom(longer) ?? UnboundAtom(shorter)) is not null || FormationRow(longer, shorter, owner.Declaration) is not true)
                {
                    this.obligations[remaining++] = row;
                    continue;
                }

                this.obligationSet.Remove(new(row));
                if (owner.Conformance)
                {
                    continue; // SPEC 8.6.1 (O-820 (B')): a conformance's own row is its column's, owed at each use, never a formation's or judged here.
                }

                grew |= Publish(owner.Declaration, row, longer, shorter);
            }

            // SPEC 22.1, 15.3.5, 15.3.2 (DECISIONS R7-M460): the own rule of a representation the compiler manages
            // (ManagesRepresentation) is its formation: the layer its Type forms at every occurrence (WellFormedLayer), each Origin stored
            // below it outliving the layer's Origin. Slice<T>{source} views `ref/T during source`; the others form no layer.
            foreach (var node in this.nodes)
            {
                var at = new UseScope(node);
                if (node is DeclarationContainerKoto && HirTables.Symbol(node) is { } symbol && KimiLibraryCatalog.ManagesRepresentation(symbol) &&
                    this.WellFormedLayer(this.SelfType(symbol), ref at, default) is { Target.StoresOrigin: true } layer)
                {
                    foreach (var stored in new StoredOrigins(this, layer.Target, ref at, default))
                    {
                        if (stored.Origin is { } origin)
                        {
                            var own = new BindingObligation(BindingObligationKind.OriginOutlives, node, default, Longer: origin, Shorter: layer.Outer) { Cases = new(layer.Condition | stored.Case) };
                            grew |= Publish(node, own, origin, layer.Outer);
                        }
                    }
                }
            }
        }
        finally
        {
            session?.Close();
        }

        this.obligations.RemoveRange(remaining, this.obligations.Count - remaining);
        return grew;

        // The row joins `owner`'s formation unless its premises entail it or the formation holds it.
        bool Publish(Koto owner, in BindingObligation row, BoundOrigin longer, BoundOrigin shorter)
        {
            if (this.PublishedPremise(row, longer, shorter))
            {
                return false;
            }

            var layer = row.WellFormed ? OwnLayer(HirTables.TypeOf(row.Use)) : row.Layer;
            var rows = this.FormationDeclaration(owner).Forming.FormationRows;
            if (this.Holds(rows, longer, shorter, row, layer))
            {
                return false;
            }

            rows.Add(new(longer, shorter, row.Equality, row.Clause ?? row.Use, new(row.Cases.Fixed), row.Domain ? OriginPremiseRule.Domain : null, Layer: layer));
            this.originStateVersion++; // A premise environment is versioned by the declarations' state.
            return true;
        }
    }

    // SPEC 15.3.3, 15.6.5 (OJ1): the declaration judge's position for `row`, `longer outlives shorter` (`==` when the row's Equality) at
    // the row's use in the declaration frame: a meet at the longer end decomposes, each failing operand its own record (SPEC 15.3.6); a
    // premise-proven relation holds; a body chain is an obligation; a Refuted or Unknown one is the Origin relation record
    // PublishCallRelations publishes, a clause row's (a Type's own clause substituted at an occurrence, AddTypeClauseObligations) with
    // the source `declared` and its clause related (SPEC 23.1); an Unrepresentable one is an obligation. The row gives the position's
    // facts (Use, Equality, WellFormed, Clause); the ends and the condition are the operands judged, a meet's or a chain pair's. Body
    // relations are never judged here (FormBodyRelation, R7-O1).
    private void JudgeDeclarationPosition(in BindingObligation row, BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
    {
        if (ReferenceEquals(longer, shorter))
        {
            return;
        }

        var at = row.Use;
        if (!row.Equality && longer.Kind == OriginKind.Intersection && this.FitOriginOutlives(this.OriginAtUse(longer, at, new(condition)), this.OriginAtUse(shorter, at, new(condition)), at, default, condition) == ConjunctFit.None)
        {
            for (var i = 0; i < longer.Operands.Count; i++)
            {
                this.JudgeDeclarationPosition(row, longer.Operands[i], shorter, condition);
            }

            return;
        }

        var forwardProven = this.FitOriginOutlives(this.OriginAtUse(longer, at, new(condition)), this.OriginAtUse(shorter, at, new(condition)), at, default, condition) != ConjunctFit.None;
        var backwardProven = !row.Equality || this.FitOriginOutlives(this.OriginAtUse(shorter, at, new(condition)), this.OriginAtUse(longer, at, new(condition)), at, default, condition) != ConjunctFit.None;
        if (ConstrainsRegions(longer, shorter, this.formingBody))
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, longer, shorter, Equality: row.Equality, WellFormed: row.WellFormed) { Cases = new(condition) });
            return;
        }

        var forward = forwardProven ? OriginJudgment.Proven : this.JudgeOriginRelation(longer, shorter, at, this.formingBody, condition);
        var backward = backwardProven ? OriginJudgment.Proven : this.JudgeOriginRelation(shorter, longer, at, this.formingBody, condition);
        if (forward is OriginJudgment.Refuted or OriginJudgment.Unknown || backward is OriginJudgment.Refuted or OriginJudgment.Unknown)
        {
            var refuted = forward == OriginJudgment.Refuted || backward == OriginJudgment.Refuted;
            var fact = new OriginRelationFact(
                at, longer, this.SuppliedAtUse(longer, at, new(condition)), shorter, row.Equality, null, refuted, row.Clause, WellFormed: row.WellFormed, LongerNode: this.StandInNode(longer), ShorterNode: this.StandInNode(shorter));
            this.callRelationScratch.Add((at, fact));
            return;
        }

        if (forward == OriginJudgment.Undecided || backward == OriginJudgment.Undecided)
        {
            this.LimitRelation(at);
            return;
        }

        if (forward == OriginJudgment.Unrepresentable)
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, longer, shorter, WellFormed: row.WellFormed) { Cases = new(condition) });
        }

        if (backward == OriginJudgment.Unrepresentable)
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, shorter, longer, WellFormed: row.WellFormed) { Cases = new(condition) });
        }
    }

    // SPEC 15.3.2, 15.3.4, 15.6.1, 15.6.5 (DECISIONS BU-26, BU-62): the one judge of a declaration's rows, the Origin relations Binding
    // formed with no executable body (a Field's, payload's or base's declared Type, a signature's well-formedness, a clause's unrepresentable
    // end, a nested signature's per-call relation formed in a body, SPEC 15.3.4, R7-O3 U-O3), which consumes each in every pass. A row
    // each call discharges (CallBorrows) is left to the calls, and one the published
    // premises at its use entail is its declaration's premise, not an obligation (CollectDeclarationRows). Every other row goes to R4-M118's
    // rule: a fixed-fixed one, the rule's Fixed -> Fixed edge, is judged by the position judge (JudgeDeclarationPosition; each failing
    // operand of a meet its own record), and one with an Unbound end is never judged itself, only the chains through it (JudgeChains), and rests on the part its
    // Unbound atom rests on (UnboundCause). The rule judges from the premises at the use, a failed clause's declaration's included (its
    // bound clauses; H11b-0 B1). It judges in its own frame (ExecutableBody.Declarations; DECISIONS BU-89), where an enclosing body's
    // Origin a declaration names is fixed (SPEC 15.3.4); a judgment made while a header is bound keeps the forming body's classes and
    // leaves such a relation to this judge as a row. A row whose ends are not declaration atoms (R4-M101 E2) stays, a broken contract
    // the view throws at (DECISIONS BU-102).
    private void JudgeDeclarationRows()
    {
        this.callRelationScratch.Clear();
        this.CollectDeclarationRows();
        var frame = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            foreach (var (row, longer, shorter) in this.fixedRows)
            {
                this.JudgeDeclarationPosition(row, longer, shorter, row.Cases.Fixed);
            }

            this.JudgeChains();
            this.PublishCallRelations();
        }
        finally
        {
            this.formingBody = frame;
        }

        foreach (var row in this.unboundRows)
        {
            if (this.UnboundCause(row.Atom) is { } cause)
            {
                this.RestOnPart(row.Obligation.Use, cause); // SPEC 23.1.2 rule W: an Unbound end's row reads only its atom's failed cause.
            }
            else
            {
                this.Record(row.Obligation.Use, BindingRequirement.Unsupported, this.FailedInput(row.Atom.Binder) is { } input ? [input] : []);
            }
        }

        this.unboundRows.Clear();
        this.fixedRows.Clear();
        this.JudgeItemRows();
    }

    // SPEC 15.3.4, 15.8.2 (PLAN G2954; until a Function Item's Type lists the Origins around its declaration, R4-M159): a row of a body with an end that,
    // read at its use, names a region that a called Item's signature brought from another body (itemRegions): A5's view gives that region no
    // class, so the call is the located limit, and the rows stay for every other judgment. A call that leaves no such row has none.
    private void JudgeItemRows()
    {
        for (var i = 0; i < this.obligationsView.Count && this.itemRegions.Count != 0; i++)
        {
            if (this.obligationsView[i] is { Kind: BindingObligationKind.OriginOutlives, Body.IsBody: true, Longer: { } longer, Shorter: { } shorter } row &&
                this.OriginAtUse(longer, row) is var above && this.OriginAtUse(shorter, row) is var below && !ReferenceEquals(above, below))
            {
                Limit(above, row.Body);
                Limit(below, row.Body);
            }
        }

        // Each region once: its calls are limited together.
        void Limit(BoundOrigin end, ExecutableBody body)
        {
            for (var i = 0; i < end.Operands.Count; i++)
            {
                Limit(end.Operands[i], body);
            }

            if (this.itemRegions.TryGetValue(end, out var calls) && end.Body != body && !EnclosingAtom(end, body))
            {
                foreach (var call in calls)
                {
                    this.RecordBeside(call, BindingRequirement.Unsupported, [LocatedFact(call, call.Span)]);
                }

                this.itemRegions.Remove(end);
            }
        }
    }

    // Consumes the pass's declaration rows. One whose relation the published premises at its use entail (a signature's well-formed input,
    // BU-26 E3) is Binding's direct proof and forms no edge, as a relation Binding proves forms no row for A5 (2a0-D D1); region inference
    // and the rejected clauses never decide a row. A fixed-fixed row waits to be judged at once, one with an Unbound end for JudgeChains.
    // One with an Unbound end rests on its atom's failed cause with no record (rule W), and is the limit where its atom has none
    // (JudgeDeclarationRows). A formation root's row over a projection without evidence (FormationRow) rests on that projection's record.
    // An abstract Type's owned atom forms no row at a held declaration site outside every Function Type (StoredTypeSite, PLAN G2134),
    // whichever walk formed it: a layer's stored Origins or a nested Type's clause or formation (NextClause), so the site's condition has
    // one verdict (owner O-875 (A)). Inside a Function Type the row is judged here: a nested signature's result, in a Field as at a parameter, is a
    // Type of the declaration that contains it, judged where it is written, for every choice of its per-call Origins (SPEC 15.3.4 "Nested
    // signatures", 15.6.1 "Published conditions"). But one in a Type for which a conformance publishes, a Contract's own included, is owed at each use of
    // it (SPEC 8.6.1), and only a condition on a per-call Origin, which no use names, is judged where it is written.
    private void CollectDeclarationRows()
    {
        var remaining = 0;
        var session = this.OpenPremiseSession(); // PLAN G778: the rows at one anchor share its premise environment.
        try
        {
            for (var i = 0; i < this.obligations.Count; i++)
            {
                var obligation = this.obligations[i];
                if (obligation is not { Kind: BindingObligationKind.OriginOutlives, Body.IsBody: false, Longer: { } longer, Shorter: { } shorter } ||
                    !DeclarationAtom(longer = this.OriginAtUse(longer, obligation.Use, new(obligation.Cases.Fixed))) ||
                    !DeclarationAtom(shorter = this.OriginAtUse(shorter, obligation.Use, new(obligation.Cases.Fixed))))
                {
                    this.obligations[remaining++] = obligation;
                    continue;
                }

                this.obligationSet.Remove(new(obligation));
                if (obligation.Discharge == OriginDischarge.CallBorrows || this.PublishedPremise(obligation, longer, shorter) ||
                    (FormationOwner(obligation.Use) is { } owner && FormationRow(longer, shorter, owner.Declaration) is null) ||
                    (HoldsOwnedAtom(longer) && !QuantifiedBy(shorter, obligation.Use) && this.StoredTypeSite(obligation.Use)))
                {
                    continue;
                }

                if ((UnboundAtom(longer) ?? UnboundAtom(shorter)) is { Binder: not null } unbound)
                {
                    this.unboundRows.Add((obligation, longer, shorter, unbound));
                }
                else
                {
                    this.fixedRows.Add((obligation, longer, shorter));
                }
            }
        }
        finally
        {
            session?.Close();
        }

        this.obligations.RemoveRange(remaining, this.obligations.Count - remaining);
    }

    // SPEC 15.3.4, 15.6.1 (PLAN G974, G2309, G2414; the owner's O-954 (A)): whether `row`, formed in a body, is judged in a nested signature (a Function
    // Type's, a Callable's or an anonymous function's: its result's layer or a clause of its result's Type; its inputs' are judged outside
    // it, JudgedAt) and proven by the premises there, the signature's own well-formed inputs among them. It then holds for every choice of
    // the signature's per-call Origins and is no relation of the body: neither a row, which A5 would judge from the body's premises alone, nor
    // a bound of a region at its end. The premises start at a signature other than the body's own (PremiseSignature against BodyRoot; a
    // named function nested in a body has a body of its own; an accessor's own rows are taken too, where its body's root is its
    // function view, and proven from the premises that A5 reads).
    private bool ProvenInSignature(in BindingObligation row) => this.InSignature(row) && this.PublishedPremise(row, row.Longer!, row.Shorter!);

    // Whether `row`, an Origin relation formed in a body, is judged in a nested signature: one other than the body's own (ProvenInSignature).
    private bool InSignature(in BindingObligation row)
        => row is { Kind: BindingObligationKind.OriginOutlives, Longer: { }, Shorter: { } } && this.formingBody.IsBody &&
            PremiseSignature(JudgedAt(row.Use)) is { } signature && !ReferenceEquals(signature, this.BodyRoot(this.formingBody));

    // SPEC 15.3.4, 15.3.6, 15.6.5 (PLAN G2918): whether `row`, stamped, is a nested signature's, no own relation of a local, whose shorter end is an inferred
    // region of the body or a meet that names one: whether that signature proves it is known only at the region's value (SettleSignatureRows).
    private bool WaitsForValue(in BindingObligation row)
        => row is { Body.IsBody: true, Equality: false } && this.InSignature(row) && FirstRegionIn(this.SuppliedAtUse(row.Shorter!, row), row.Body) is not null && !this.OwnRelation(row);

    // SPEC 15.3.4 ("under that declaration's premises and the nested signature's own well-formed inputs"; "never a premise of the containing body"), 15.6.5
    // (PLAN G2918): decides the waiting rows of the body that ends (signatureRows; CompletePendingCloses). One that the premises of its signature prove at its
    // region's value (ProvenAtValue) is that signature's, neither a row nor a bound, and stays among those that wait, to be asked again; so does one whose
    // region waits for a call of the body, which has no answer yet (the result: whether every row has one); any other is the body's, with its bound. A row
    // that is added can change another region's value, so a round judges every row that is left in one state, that of the body with its relations complete
    // (completedBody), and adds all that fail together: the order of declaration takes no part. Each round adds a row or is the last, so n rows take n + 1
    // rounds at most, and one where all are proven.
    private bool SettleSignatureRows()
    {
        if (!this.signatureRows.TryGetValue(this.formingBody, out var rows))
        {
            return true;
        }

        var (saved, settled, failing) = (this.completedBody, true, new List<BindingObligation>());
        do
        {
            var kept = 0;
            settled = true;
            failing.Clear();
            this.completedBody = this.formingBody;
            this.regionSteps++; // The body's `var` regions have answers from here to the restore alone: no region row of before is read there, nor one of it after.
            try
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    var proven = this.ProvenAtValue(rows[i]);
                    settled &= proven is not null;
                    if (proven is not false)
                    {
                        rows[kept++] = rows[i];
                    }
                    else
                    {
                        failing.Add(rows[i]);
                    }
                }
            }
            finally
            {
                this.completedBody = saved;
                this.regionSteps++;
            }

            rows.RemoveRange(kept, rows.Count - kept);
            failing.ForEach(row => this.KeepRow(row)); // As a later relation of the body: a completed body's rows bound no region (RecordLocalRegionBound).
        }
        while (failing.Count != 0 && rows.Count != 0);
        Debug.Assert(settled || this.waitedRegions.ContainsKey(this.formingBody), "A nested signature's row has no answer though no call of its body waits (InternalInvariant).");
        return settled;
    }

    // SPEC 15.6.5, 15.6.4 step 3 (DECISIONS R4-M162): whether the premises where `row` is judged prove it at the value of its region, which is what a nested body
    // reads the region as, in every Semantics case that has the row; a meet is read so in each region that it names (OperandsAt). No call of the signature proves its
    // result again, so a region without a value there, or with one that they do not prove, leaves the row to the body. What the region must outlive needs no question
    // of its own: the body judges it from the value. Null, no answer yet: it waits for a call (AwaitsCall).
    private bool? ProvenAtValue(in BindingObligation row)
    {
        var (use, longer, shorter) = (JudgedAt(row.Use), this.SuppliedAtUse(row.Longer!, row), this.SuppliedAtUse(row.Shorter!, row));
        if (FirstRegionIn(shorter, row.Body) is not { } region || this.FixedAtCall(shorter))
        {
            return this.ProvenInSignature(row); // Its declaration or its call has given it a value since.
        }

        var (free, step) = (BorrowPattern.None, BorrowPattern.None);
        for (var i = 0; i < AtomCount(shorter); i++)
        {
            free |= this.RequestBinders(AtomAt(shorter, i), row.Cases);
        }

        do
        {
            var borrows = row.Cases.Fixed | step;
            var value = this.OperandsAt(shorter, region, borrows);
            if (ReferenceEquals(value, shorter) || !this.ProvesOriginOutlives(longer, value, use, row.Body, row.Cases.And(RegionCases.Exact(borrows, free))))
            {
                return this.AwaitsCall(shorter, row.Body, borrows) ? null : false;
            }
        }
        while (!(step = step.Next(free)).IsNone);
        return true;
    }

    // Whether `end` names a region of `body` that has no value in the case whose borrows are `borrows` and reads to a region of a call of `body` that waits for
    // the body's end (LocalRegion.AtCall, SolveWaitedCalls).
    private bool AwaitsCall(BoundOrigin end, ExecutableBody body, BorrowPattern borrows)
    {
        for (var i = 0; i < AtomCount(end); i++)
        {
            var atom = AtomAt(end, i);
            if (RegionIn(atom, body) && this.OperandAt(atom, borrows) is null && this.ReadTarget(atom, this.RegionBody(atom), borrows) is var read && RegionIn(read, body) &&
                this.Region(read) is { AtCall: not null })
            {
                return true;
            }
        }

        return false;
    }

    // Whether the published premises where the row is judged entail its relation, both ways for an equality.
    private bool PublishedPremise(BindingObligation row, BoundOrigin longer, BoundOrigin shorter)
    {
        var use = JudgedAt(row.Use);
        return this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, default(CallableInstance), new(row.Cases.Fixed)) &&
            (!row.Equality || this.ProvesOriginOutlives(shorter, longer, use, this.formingBody, default(CallableInstance), new(row.Cases.Fixed)));
    }

    // The clauses of one completed declaration that proof alone does not establish, taken by their owner's part. A published row of cases where a binder
    // is `owner` is no clause: it is a premise in its cases alone (HoldsInItsCases).
    private void ValidateOriginRelations(OriginDeclaration declaration)
    {
        foreach (var relation in declaration.Relations)
        {
            if (!this.HoldsInItsCases(relation, relation.Syntax, default) && ((declaration.IsLocal && Chains(relation)) ||
                !this.ProvesOriginOutlives(relation.Longer, relation.Shorter, relation.Syntax, this.formingBody) ||
                (relation.Equality && !this.ProvesOriginOutlives(relation.Shorter, relation.Longer, relation.Syntax, this.formingBody))))
            {
                if (declaration.IsLocal)
                {
                    this.FormLocalClause(declaration, relation);
                }
                else
                {
                    this.JudgeDeclaredRelation(relation);
                }
            }
        }

        // A local's clause over an Origin of its body is the body's relation whatever the premises prove of an end alone, as a fit's is
        // (FormBodyRelation's rule (3)): an anchor is above every Origin of the body (DECISIONS R7-M318, PLAN G2002).
        bool Chains(OriginRelation relation)
        {
            var (longer, shorter) = (this.OriginAtUse(relation.Longer, relation.Syntax, RegionCases.Every), this.OriginAtUse(relation.Shorter, relation.Syntax, RegionCases.Every));
            return !ReferenceEquals(longer, shorter) && ConstrainsRegions(longer, shorter, this.formingBody);
        }
    }

    // SPEC 15.3.3, 15.6.1, 15.6.5: a declared clause is checked against established evidence and assumes no new facts. A chain the judge
    // leaves to region inference is an obligation, which ownership reports as a located limit; a Refuted or Unknown relation is the
    // Origin relation record returned, with the source `declared` and the clause related, located at the clause.
    private OriginRelationFact? FailedDeclaredRelation(OriginRelation relation)
    {
        var use = relation.Syntax;
        var obligation = new BindingObligation(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, relation.Longer, relation.Shorter, Equality: relation.Equality);
        obligation = obligation with { Body = this.formingBody }; // Judged in the body that forms it (SPEC 15.6.5; DECISIONS BU-28).
        var resolvedLonger = this.OriginAtUse(relation.Longer, use, RegionCases.Every);
        var resolvedShorter = this.OriginAtUse(relation.Shorter, use, RegionCases.Every);
        if (RegionChain(resolvedLonger, resolvedShorter, this.formingBody) || !FixedIn(resolvedShorter, this.formingBody))
        {
            this.AddObligation(obligation with { Longer = resolvedLonger, Shorter = resolvedShorter, Clause = use });
            return null;
        }

        var judgment = this.JudgeOriginObligation(obligation, out var reversed);
        if (judgment == OriginJudgment.Proven)
        {
            return null;
        }

        if (judgment == OriginJudgment.Unrepresentable)
        {
            this.AddObligation(obligation);
            return null;
        }

        if (judgment == OriginJudgment.Undecided)
        {
            this.LimitRelation(use);
            return null;
        }

        var written = reversed ? relation.Shorter : relation.Longer;
        var longer = this.OriginAtUse(written, use, RegionCases.Every);
        var shorter = this.OriginAtUse(reversed ? relation.Longer : relation.Shorter, use, RegionCases.Every);
        var refuted = RefutesOriginRelation(longer, shorter, this.formingBody);
        return new OriginRelationFact(
            use, longer, this.SuppliedAtUse(written, use, RegionCases.Every), shorter, relation.Equality, null, refuted, use, LongerNode: this.StandInNode(longer), ShorterNode: this.StandInNode(shorter));
    }

    // The declaration part: a Field's, Case's, alias's or associated formation's own clause, which Binding alone judges, is recorded
    // at the clause.
    private void JudgeDeclaredRelation(OriginRelation relation)
    {
        if (this.FailedDeclaredRelation(relation) is { } failed)
        {
            this.RecordOrigin(relation.Syntax, new(failed, null));
        }
    }

    // The local part (SPEC 15.3.6, 15.6.5; R7-O1): a local's clause in a body is a relation of the body, a row A5 judges, never Binding's
    // record. The caller found it a chain, or unproven by the premises, the proof a clause takes (SPEC 15.3.3: it assumes no new facts, so it bounds
    // no open initializer as a fit's answer does, FormBodyRelation's step 2), so the row forms directly (LocalClauseRow).
    private void FormLocalClause(OriginDeclaration local, OriginRelation relation) => this.AddObligation(this.LocalClauseRow(local, relation));

    // A local clause's row (FormLocalClause; FixDeclaredRegions records it as a region bound): its ends are the clause's as written
    // (a moved clause's are its set's one Origin, OneOrigin), which the view resolves at the clause (its Supplier, R4-M133, is the written
    // longer end). Its record is at the use of a Type whose published condition alone makes it fail (OriginDeclaration.ProvenAtUse,
    // CloseEqualities' site), that condition related; else at the clause, or at the initializer when that supplies one of its ends, an
    // Origin the local's Type omits (one the declaration resolves to a region slot of the local that no equality fixed,
    // LocalRegion.FixedByEquality, or a meet holding one), as the value that does not fit (H11b D5).
    private BindingObligation LocalClauseRow(OriginDeclaration local, OriginRelation relation)
    {
        var use = relation.Syntax;
        var supplied = OmittedEnd(relation.Longer) || OmittedEnd(relation.Shorter);
        var (site, related) = local.ProvenAtUse(use) is { } proven ? (proven.Use, proven.Condition) :
            (supplied && local.Owner is VariableKoto { InitializerKoto: { } initializer } ? initializer : null, use);
        return new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, relation.Longer, relation.Shorter, Equality: relation.Equality, Clause: related, Site: site) { Stated = true };

        bool OmittedEnd(BoundOrigin end)
        {
            var resolved = this.ResolveOrigin(end, local);
            if (LocalSlot(resolved))
            {
                return true;
            }

            for (var i = 0; i < resolved.Operands.Count; i++)
            {
                if (LocalSlot(resolved.Operands[i]))
                {
                    return true;
                }
            }

            return false;
        }

        bool LocalSlot(BoundOrigin origin)
            => SlotRegion(origin) && ReferenceEquals(origin.Binder, local.Owner) && this.Region(origin) is not { FixedByEquality: true };
    }

    // The formation's leaf of PartsOutlive: a part outlives the row's shorter end when it is that end at the use (SPEC 15.2.2), a meet when
    // each operand does, and a projection's atom when the formation holds that row or the atom's own parts outlive the end (this walk
    // again). A Type parameter's atom or a public premise implies nothing here, so a row over a written projection stays its readers'
    // premise (G2421 probe proj-rc-noself).
    private readonly struct FormationLeaf(Binding binding, List<OriginRelation> rows, Koto use)
    {
        public bool Holds(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
        {
            if (longer.Kind == OriginKind.Intersection && longer.Operands.Count != 0)
            {
                for (var i = 0; i < longer.Operands.Count; i++)
                {
                    if (!this.Holds(longer.Operands[i], shorter, condition))
                    {
                        return false;
                    }
                }

                return true;
            }

            return ReferenceEquals(binding.OriginAtUse(longer, use, new(condition)), shorter) || (longer.Projection is { } projection &&
                (HoldsEqual(rows, longer, shorter, false, new(condition)) || binding.PartsOutlive(projection, shorter, use, condition, this)));
        }
    }
}
