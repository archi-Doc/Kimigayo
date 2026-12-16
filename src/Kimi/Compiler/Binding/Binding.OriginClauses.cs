// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding's own judgment of declared Origin relations (SPEC 15.3.3, 15.3.6, 15.6.1, 15.6.5; DECISIONS BU-26, R4-M101, R7-M66): once
// per pass, after the bodies, the clauses of each completed declaration that proof alone does not establish, then the declaration rows.
// - Responsibility: ValidateOriginRelations takes a clause proof alone does not establish by its owner's part: a Field's, Case's,
//   alias's or associated formation's it judges over FailedDeclaredRelation (JudgeDeclaredRelation), a local's it forms as the clause's
//   row (FormLocalClause, a body relation A5 judges); and it forms the own clauses' rows of each written Type formed in a declaration
//   frame at its root (DeclarationTypeRoot, AddTypeClauseObligations); JudgeDeclarationRows is the one judge of the Origin rows Binding
//   formed with no executable body (DeclarationAtom, UnboundAtom), through R4-M118's chain rule for a row with an Unbound end
//   (Binding.OriginClauses.Chains.cs; DECISIONS BU-62).
// - Inputs: the completed Origin declarations, the pass's obligations, the pass's nodes with their FormedTypes rows' frames, and the proof
//   and relation judge (Binding.OriginProof.cs, JudgeDeclarationPosition).
// - Outputs: Origin relation records (RecordOrigin; a declaration row's and a chain's through PublishCallRelations), a row with an
//   Unbound end resting on its atom's failed cause (UnboundCause; rule W, no failure), or the located Unsupported limit where the atom
//   has none, obligations for the clauses the judge leaves to region inference, and a local clause's row (FormLocalClause; a body
//   relation, which A5 judges, DECISIONS R7-M66).
// - Invariants: a clause is taken by its owner's part only, and FailedDeclaredRelation takes no steering flag; a clause's rows are its
//   owner's body's (a local's, or none for a declaration's); the declaration judge judges in its own frame (ExecutableBody.Declarations,
//   DECISIONS BU-89), a judged declaration row leaves the obligations, and a row whose ends are not declaration atoms stays for the
//   view's validation (R4-M101 E2).
// - Prohibitions: no proof or judgment of its own (the proof and the judge decide); no message text (the diagnostics adapter writes it).
public sealed partial class Binding
{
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
                if (this.nodes[i] is { } node && HirTables.TypeOf(node) is { } type && this.DeclarationTypeRoot(node))
                {
                    this.AddTypeClauseObligations(type, node);
                }
            }
        }
        finally
        {
            this.formingBody = frame;
        }

        this.JudgeDeclarationRows();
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
        if (!row.Equality && longer.Kind == OriginKind.Intersection && !this.FitOriginOutlives(this.OriginAtUse(longer, at, condition), this.OriginAtUse(shorter, at, condition), at, default, condition))
        {
            for (var i = 0; i < longer.Operands.Count; i++)
            {
                this.JudgeDeclarationPosition(row, longer.Operands[i], shorter, condition);
            }

            return;
        }

        var forwardProven = this.FitOriginOutlives(this.OriginAtUse(longer, at, condition), this.OriginAtUse(shorter, at, condition), at, default, condition);
        var backwardProven = !row.Equality || this.FitOriginOutlives(this.OriginAtUse(shorter, at, condition), this.OriginAtUse(longer, at, condition), at, default, condition);
        if (ConstrainsRegions(longer, shorter, this.formingBody))
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, longer, shorter, Equality: row.Equality, WellFormed: row.WellFormed, Condition: condition));
            return;
        }

        var forward = forwardProven ? OriginJudgment.Proven : this.JudgeOriginRelation(longer, shorter, at, this.formingBody, condition);
        var backward = backwardProven ? OriginJudgment.Proven : this.JudgeOriginRelation(shorter, longer, at, this.formingBody, condition);
        if (forward is OriginJudgment.Refuted or OriginJudgment.Unknown || backward is OriginJudgment.Refuted or OriginJudgment.Unknown)
        {
            var refuted = forward == OriginJudgment.Refuted || backward == OriginJudgment.Refuted;
            var fact = new OriginRelationFact(
                at, longer, this.SuppliedAtUse(longer, at, condition), shorter, row.Equality, null, refuted, row.Clause, WellFormed: row.WellFormed, LongerNode: this.StandInNode(longer), ShorterNode: this.StandInNode(shorter));
            this.callRelationScratch.Add((at, fact));
            return;
        }

        if (forward == OriginJudgment.Unrepresentable)
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, longer, shorter, WellFormed: row.WellFormed, Condition: condition));
        }

        if (backward == OriginJudgment.Unrepresentable)
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, shorter, longer, WellFormed: row.WellFormed, Condition: condition));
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
        this.RelateProjections();
        this.CollectDeclarationRows();
        var frame = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            foreach (var (row, longer, shorter) in this.fixedRows)
            {
                this.JudgeDeclarationPosition(row, longer, shorter, row.Condition);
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
                this.AddPrerequisite(row.Obligation.Use, row.Atom.Binder!);
                this.Fail(row.Obligation.Use, BindingFailure.Unsupported);
            }
        }

        this.unboundRows.Clear();
        this.fixedRows.Clear();
    }

    // SPEC 15.2.3, 15.6.1 (PLAN G2264): consumes the pass's rows over a projection's atom (OwnedOrigin), in any body: one that the published
    // premises at its use state whole holds, and any other is replaced by its parts' rows (RetainParts) in its body. A nested
    // projection's row, added there, is read in turn, once: its key stays in the obligation set. So no later reader meets an atom: the
    // declaration judge below, A5's views. Temporary until O-757's 2c judges the atom's row as a row like any other.
    private void RelateProjections()
    {
        var session = this.OpenPremiseSession(); // PLAN G778: the rows at one anchor share its premise environment.
        var related = 0;
        try
        {
            for (var i = 0; i < this.obligations.Count; i++)
            {
                if (this.obligations[i] is not { Longer: { OwnedType: { } projection } longer, Shorter: { } shorter } row)
                {
                    continue;
                }

                related++;
                var body = this.EnterBody(row.Body);
                try
                {
                    if (!this.PublishedPremise(row, longer, shorter))
                    {
                        this.RetainParts(row, projection);
                    }
                }
                finally
                {
                    this.formingBody = body;
                }
            }
        }
        finally
        {
            session?.Close();
        }

        if (related != 0)
        {
            this.obligations.RemoveAll(static row => row.Longer?.OwnedType is not null);
        }
    }

    // Consumes the pass's declaration rows. One whose relation the published premises at its use entail (a signature's well-formed input,
    // BU-26 E3) is Binding's direct proof and forms no edge, as a relation Binding proves forms no row for A5 (2a0-D D1); region inference
    // and the rejected clauses never decide a row. A fixed-fixed row waits to be judged at once, one with an Unbound end for JudgeChains.
    // A fixed-fixed HeldResult row its premises do not entail is the located limit at its use, the written borrow layer (F's ruling
    // O3-24), so no program is accepted on the part of a result premise no comparison proves; one with an Unbound end rests on its atom's
    // failed cause with no record (rule W), and is the limit there too where its atom has none (JudgeDeclarationRows).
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
                    !DeclarationAtom(longer = this.OriginAtUse(longer, obligation.Use, obligation.Condition)) ||
                    !DeclarationAtom(shorter = this.OriginAtUse(shorter, obligation.Use, obligation.Condition)))
                {
                    this.obligations[remaining++] = obligation;
                    continue;
                }

                this.obligationSet.Remove(new(obligation));
                if (obligation.Discharge == OriginDischarge.CallBorrows || this.PublishedPremise(obligation, longer, shorter))
                {
                    continue;
                }

                if ((UnboundAtom(longer) ?? UnboundAtom(shorter)) is { Binder: not null } unbound)
                {
                    this.unboundRows.Add((obligation, longer, shorter, unbound));
                }
                else if (obligation.Discharge == OriginDischarge.HeldResult)
                {
                    this.Fail(obligation.Use, BindingFailure.Unsupported);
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

    // Whether the published premises at the row's use entail its relation, both ways for an equality. A HeldResult row's exclude the held
    // Function Type parts of a result premise (OriginPremiseRule.HeldResult), the one part no comparison proves
    // (WellFormedPremises.EnterStored): a relation the other premises prove, another component's stored Origins and the result Type's
    // clauses included, is the uses' too, as each use proves those premises for its instantiation (SPEC 15.6.1, 15.3.7, 15.6.4 step 3;
    // DECISIONS BU-73's amendment, F's rulings O3-24, O3-27).
    private bool PublishedPremise(BindingObligation row, BoundOrigin longer, BoundOrigin shorter)
    {
        var excluded = row.Discharge == OriginDischarge.HeldResult ? OriginPremiseRule.HeldResult : OriginPremiseRule.Target;
        return this.ProvesOriginOutlives(longer, shorter, row.Use, this.formingBody, default(CallableInstance), row.Condition, excluded) &&
            (!row.Equality || this.ProvesOriginOutlives(shorter, longer, row.Use, this.formingBody, default(CallableInstance), row.Condition, excluded));
    }

    // The clauses of one completed declaration that proof alone does not establish, taken by their owner's part.
    private void ValidateOriginRelations(OriginDeclaration declaration)
    {
        foreach (var relation in declaration.Relations)
        {
            if ((declaration.IsLocal && Chains(relation)) ||
                !this.ProvesOriginOutlives(relation.Longer, relation.Shorter, relation.Syntax, this.formingBody) ||
                (relation.Equality && !this.ProvesOriginOutlives(relation.Shorter, relation.Longer, relation.Syntax, this.formingBody)))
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
            var (longer, shorter) = (this.OriginAtUse(relation.Longer, relation.Syntax, BorrowPattern.None), this.OriginAtUse(relation.Shorter, relation.Syntax, BorrowPattern.None));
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
        var resolvedLonger = this.OriginAtUse(relation.Longer, use, BorrowPattern.None);
        var resolvedShorter = this.OriginAtUse(relation.Shorter, use, BorrowPattern.None);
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

        var written = reversed ? relation.Shorter : relation.Longer;
        var longer = this.OriginAtUse(written, use, BorrowPattern.None);
        var shorter = this.OriginAtUse(reversed ? relation.Longer : relation.Shorter, use, BorrowPattern.None);
        var refuted = RefutesOriginRelation(longer, shorter, this.formingBody);
        return new OriginRelationFact(
            use, longer, this.SuppliedAtUse(written, use, BorrowPattern.None), shorter, relation.Equality, null, refuted, use, LongerNode: this.StandInNode(longer), ShorterNode: this.StandInNode(shorter));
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

    // A local clause's row (FormLocalClause; FixDeclaredRegions records it as a region bound): its ends are the clause's as written,
    // which the view resolves at the clause (its Supplier, R4-M133, is the written longer end). Its record is at the clause, or at the
    // initializer when that supplies one of its ends, an Origin the local's Type omits (one the declaration resolves to a region slot of
    // the local that no equality fixed, LocalRegion.Equality, or a meet holding one), as the value that does not fit (H11b D5).
    private BindingObligation LocalClauseRow(OriginDeclaration local, OriginRelation relation)
    {
        var use = relation.Syntax;
        var supplied = OmittedEnd(relation.Longer) || OmittedEnd(relation.Shorter);
        var site = supplied && local.Owner is VariableKoto { InitializerKoto: { } initializer } ? initializer : null;
        return new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, relation.Longer, relation.Shorter, Equality: relation.Equality, Clause: use, Site: site);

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
            => SlotRegion(origin) && ReferenceEquals(origin.Binder, local.Owner) && this.Region(origin) is not { Equality: true };
    }
}
