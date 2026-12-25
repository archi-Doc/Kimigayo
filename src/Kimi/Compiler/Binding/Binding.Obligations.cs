// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding's obligations (DECISIONS BU-85). Responsibility: record each obligation a rule requires (AddObligation), one entry per
// distinct obligation, and judge at the Final pass the obligations still recorded. Inputs: the obligations the Type, Origin, length,
// call and erasure rules form while binding. Outputs: Binding.Obligations, read by the Origin judgment, and the failures published at
// the obligations' uses. Invariants: no obligation has a raw layer's end (SPEC 5.7: a raw layer states no Origin, so no fit relates
// one); each is stamped with the body Binding formed it in, but an Origin relation formed in a
// body with an end foreign to it (ForeignEnd) is its nested signature's declaration row (R7-O3 U-O3); a local's clause is also
// recorded as a region bound at its declaration with no obligation, stamped as one (Stamped; FixDeclaredRegions), and formed as one
// row after its body (FormLocalClause), which A5 judges; a Definition obligation still
// recorded at Final fails its use; an Owned obligation is judged at Final by its discharge: an erasure's Owned condition deferred while
// a body is bound (Judgment), its failure the erasure's Language record at its use (JudgeErasedOwned), or a result slot's default
// deferred at its last resolution (ResultDefault), its failure the slot's missing Origin (JudgeDeferredDefault), or what
// dropped a candidate by the bounds so far alone (Refutation), its failure the selection's (JudgeRefutation); any other obligation
// but an Origin relation with both ends is proven or discharged by Final unless it rests on a failed part, and one that is not fails
// its use as InternalInvariant_Kd. Prohibitions: no consumer decides an obligation's verdict from its own reading; it reads Binding's.
public sealed partial class Binding
{
    // The rows over an atom that names a slot which the local being bound has not fixed yet, until its declaration does (AddOwnAtomRows).
    private readonly List<BindingObligation> ownAtomRows = new();

    // Whether a selection query is open (BeginSelectionQuery). A query relates nothing that is a row or becomes one: its trials record no
    // facts (RecordsFacts), and a header it demands is a declaration of its own, bound with no query open (BindHeader), whose rows stay (SPEC
    // 10.1, 11.6, 15.6.1; DECISIONS R7-M560). So no list of rows is cut at a query's end, and each door of them asserts this (AddObligation,
    // RetainLayerOutlives, HoldEvidence).
    private bool querying;

    internal bool IsVerifiedLengthObligation(BindingObligation obligation)
    {
        if (obligation is not { Kind: BindingObligationKind.TypeFormation, Deadline: BindingDeadline.Instantiation, Length: { } length } ||
            HirTables.State(obligation.Use) != BindingState.Resolved || HirTables.TypeOf(obligation.Use) is not { IsInteger: true })
        {
            return false;
        }

        var function = this.ConstraintScope(obligation.Use).Function;
        return (function is not null && IsSignatureLength(obligation.Use, function)) || this.ProveLength(length, function);
    }

    // Whether the local whose Type or initializer holds `use` bound both, so that BindVariableCore discharged the inferences of the
    // Origins its Type omits (ResolveInitializerOrigins, InferLocalOrigins; SPEC 15.3.6, 15.4.4).
    private static bool LocalBound(Koto use)
    {
        for (var current = use.Parent; current is not null; current = current.Parent)
        {
            if (current is VariableKoto local)
            {
                return local.InitializerKoto is not null && HirTables.State(local.InitializerKoto) == BindingState.Resolved && (local.TypeKoto is null || HirTables.State(local.TypeKoto) == BindingState.Resolved);
            }
        }

        return false;
    }

    // SPEC 8.1.1, 8.1.2, 23.1.2: the Final pass's verdict on the obligations still recorded. A Definition obligation's use fails with
    // its Language cause (FailTypeRole); an Owned obligation is judged here by its discharge (an erasure's, JudgeErasedOwned, SPEC
    // 15.2.3, 8.3.3; a result slot's default, JudgeDeferredDefault, SPEC 15.4.4); an Origin relation with both ends is the Origin
    // judgment's. Any other obligation is proven where it forms or discharged when its local binds, so one left over parts that bound
    // is a broken contract at its use (InternalInvariant_Kd); over a failed part it rests on that failure (rule W, BU-79).
    private void JudgeObligations()
    {
        for (var i = 0; i < this.obligations.Count; i++)
        {
            var obligation = this.obligations[i];
            if (obligation.Deadline == BindingDeadline.Definition)
            {
                this.FailTypeRole(obligation);
            }
            else if (obligation is { Kind: BindingObligationKind.Owned, Discharge: OriginDischarge.ResultDefault })
            {
                this.JudgeDeferredDefault(obligation);
            }
            else if (obligation is { Dropped: { } dropped, Discharge: OriginDischarge.Refutation })
            {
                this.JudgeRefutation(obligation, dropped);
            }
            else if (obligation.Kind == BindingObligationKind.Owned)
            {
                this.JudgeErasedOwned(obligation);
            }
            else if (this.IsUnjudged(obligation))
            {
                this.Record(obligation.Use, BindingRequirement.Internal, []);
            }
        }
    }

    // A candidate that the selection at `use` dropped by the bounds so far alone (OweRefutations), judged with every bound recorded (AskAgain). One that does not
    // fall still is unproven or applies, and one is never dropped so that another wins (SPEC 10.1). Where a clause of its own alone dropped it, that clause's
    // record names it, or, Proven, the located limit, since a selection is not made again here. Where a part of its call did, the call is ambiguous (10.4)
    // with the selected one, its rival; it is that limit where a part's own selection is not decided by one row or this candidate would be
    // strictly best: the call is then valid by a choice that is not made again, and a valid form has no Language record (AGENTS, Diagnostics). A Borrow of a body local refutes Owned (SPEC 15.6.5), but the proof answers Unknown for it still (PLAN G1032), so such a program, valid by
    // its first candidate, has the clause's record here. A reference's candidate is asked at S (`Type`).
    private void JudgeRefutation(in BindingObligation owed, BindingSymbol dropped)
    {
        var (use, clause) = (owed.Use, owed.Refuted);
        var proof = this.AskAgain(new(use, dropped, owed.Type, clause, owed.Parts), use);
        if (proof == ConstraintProof.Refuted)
        {
            return;
        }

        var (failed, sole) = this.ReadFalls(owed.Parts);
        if (proof == ConstraintProof.Error || failed is not null)
        {
            this.RequireConstraint(use, ConstraintProof.Error, BindingMode.Final, failed); // SPEC 23.1.2: a call rests on a part whose own binding failed.
        }
        else if (sole && owed is { Parts.Count: > 0, Rival: { } rival })
        {
            this.CandidateFacts((FunctionKoto)rival.Declaration, null);
            this.CandidateFacts((FunctionKoto)dropped.Declaration, null);
            this.RecordSelection(use, BindingRequirement.Ambiguous);
        }
        else if (proof == ConstraintProof.Unknown && owed.Parts.Count == 0)
        {
            this.FailClauseRecord(use, clause!.Value with { Proof = proof }, BindingState.Invalid);
        }
        else
        {
            this.Record(use, BindingRequirement.Unsupported, []);
        }
    }

    // A reference's candidate at S (`required`) asked whole, once every region of the body has its answer: its verdict, and the clause that says so.
    private (ConstraintProof Proof, ReferenceConstraintFailure? Clause) AskReference(Koto use, BindingSymbol candidate, BoundType required, BindingScope scope)
    {
        var row = this.ReferenceRow(use, candidate, required, scope);
        return (row.State switch
        {
            CandidateApplicability.Applicable => row.PremiseUnknown ? ConstraintProof.Unknown : ConstraintProof.Proven,
            CandidateApplicability.Error => ConstraintProof.Error,
            _ => ConstraintProof.Refuted,
        }, row.ConstraintFailure);
    }

    // DECISIONS BU-85: a length not proven at its resolved use, an Origin inference unresolved although its local bound, or any form
    // other than an Origin relation with both ends.
    private bool IsUnjudged(in BindingObligation obligation) => obligation switch
    {
        { Discharge: OriginDischarge.CallBorrows } or { Kind: BindingObligationKind.OriginOutlives, Longer: not null, Shorter: not null } => false,
        { Length: not null } => HirTables.State(obligation.Use) == BindingState.Resolved && !this.IsVerifiedLengthObligation(obligation),
        { Kind: BindingObligationKind.OriginInference } => LocalBound(obligation.Use) && !this.IsVerifiedOriginObligation(obligation),
        _ => true,
    };

    // SPEC 15.6.1, 15.6.5 (R7-O1; DECISIONS R7-M66): the one rule for a relation formed
    // in an executable body: Binding judges none; it is a row of the body's C1-F4 view, which A5 judges, unless it is a fixed-fixed
    // relation the fit's answer proves both ways. In order: (1) a meet at the longer end of a relation that is no body chain (every operand
    // fixed) and does not fit as a whole decomposes, each operand its own relation (SPEC 15.3.6); a body chain's meet stays one row, whose
    // node and edge per operand A5's MeetNode rule gives (2a0-D D15); (2) the fit's answer at the use, both directions for `==`, by
    // FitConjunct, a use in a nested signature's input read outside it (OutsideInputs): outside candidate trials and collected fits
    // FitOriginOutlives, which bounds an open initializer's omitted Origin (SPEC 15.4.4), inside them the pure FitsOriginOutlives;
    // (3) a body chain (an end not fixed in the body, an Unbound end included,
    // or a region chain) is the row whatever (2) said, since its obligation bounds the region graph (RecordLocalRegionBound), its ends
    // read as the fit reads them, a `let` region of the use's body as its value (RegionValueAtUse; PLAN G492-a (ii)); (4) a fixed-fixed
    // relation (2) proves needs no row; (5) any other is the row, through AddObligation, but for one whose shorter end (2) bounded: the
    // bound's obligation is its row (BoundInitializerOrigin; PLAN G2269). A supply alone (SupplyOnly) asks nothing and is recorded as one.
    private void FormBodyRelation(in BindingObligation row)
    {
        if (row.SupplyOnly)
        {
            this.RecordContractSupply(this.Stamped(row));
            return;
        }

        var (at, longer, shorter, equality, condition) = (OutsideInputs(row.Use), row.Longer!, row.Shorter!, row.Equality, row.Cases.Fixed);
        if (ReferenceEquals(longer, shorter))
        {
            return;
        }

        var chain = this.IsBodyChain(longer, shorter, at, new(condition));
        if (!chain && this.HoldsInItsCases(new(longer, shorter, equality, at, row.Cases), at, default))
        {
            return;
        }

        if (!chain && !equality && longer.Kind == OriginKind.Intersection && this.FitConjunct(this.OriginAtUse(longer, at, new(condition)), this.OriginAtUse(shorter, at, new(condition)), at, default, condition) == ConjunctFit.None)
        {
            for (var i = 0; i < longer.Operands.Count; i++)
            {
                this.FormBodyRelation(row with { Longer = longer.Operands[i] });
            }

            return;
        }

        var (from, to) = (this.OriginAtUse(longer, at, new(condition)), this.OriginAtUse(shorter, at, new(condition)));
        var forward = this.FitConjunct(from, to, at, default, condition);
        if (!equality && forward == ConjunctFit.Initializer)
        {
            Debug.Assert(this.RecordsFacts, "A fit that bounds an omitted Origin recorded its obligation, the relation's one row (InternalInvariant; PLAN G2269).");
            return;
        }

        var backward = !equality || this.FitConjunct(this.OriginAtUse(shorter, at, new(condition)), this.OriginAtUse(longer, at, new(condition)), at, default, condition) != ConjunctFit.None;
        if (chain || forward == ConjunctFit.None || !backward)
        {
            this.AddObligation(row);
        }
    }

    // SPEC 15.6.1, 15.6.5: whether the relation is a body chain at `at` (FormBodyRelation (3)): an end, read there as its value, is not fixed in
    // the forming body, so the row bounds the region graph and A5 alone judges it, with every bound recorded. Where one forms no failure is known,
    // so nothing may rest on one (OriginInference.Marked); of any other relation the premises decide, and an unproven one is its row's record.
    private bool IsBodyChain(BoundOrigin longer, BoundOrigin shorter, Koto at, RegionCases cases)
        => ConstrainsRegions(this.RegionValueAtUse(longer, at, cases), this.RegionValueAtUse(shorter, at, cases), this.formingBody);

    // The door of a declaration's rows, those that wait to become one (ownAtomRows) included.
    private void AddObligation(BindingObligation obligation)
    {
        Debug.Assert(!this.querying, "A selection query forms no row (querying; InternalInvariant; PLAN G2945).");
        if (obligation is { Longer.Projection: { } projection, Equality: false })
        {
            // SPEC 15.3.6: a declaration's own relation is checked against its candidates, so one over a slot it has yet to fix waits for it.
            if (this.NamesOpenSlot(projection))
            {
                this.ownAtomRows.Add(obligation);
                return;
            }

            this.AddAtomRow(obligation, projection);
            return;
        }

        this.AddRow(obligation);
    }

    // The row over the atom of `projection` (SPEC 8.2.3, 15.2.3, 15.6.5; PLAN G2414): whole, over the atom as it is read at the row's use; where
    // that still names an Origin not fixed in the body (AtomsAtUse), its parts' rows, each in its own Semantics cases.
    private void AddAtomRow(in BindingObligation obligation, BoundType projection)
    {
        if (this.SuppliedAtUse(obligation.Longer!, obligation) is { Projection: { } read } atom && this.FixedNodes(read))
        {
            this.AddRow(obligation with { Longer = atom });
        }
        else
        {
            this.RetainParts(obligation, projection);
        }
    }

    // SPEC 15.3.6, 15.4.4: whether a projection names a slot of a `let` local that its declaration has not fixed yet (FixDeclaredRegions).
    private bool NamesOpenSlot(BoundType projection)
    {
        foreach (var node in this.SummaryOf(projection).Nodes)
        {
            if (SlotRegion(node) && !IsMutableDeclaration(node.Binder) && this.Region(node) is { Published.IsEmpty: true, FixedBy: not RegionFixing.Declaration })
            {
                return true;
            }
        }

        return false;
    }

    // The rows a local's declaration kept until it fixed its slots (AddObligation), each formed now.
    private void AddOwnAtomRows()
    {
        for (var i = 0; i < this.ownAtomRows.Count; i++)
        {
            var row = this.ownAtomRows[i];
            this.AddAtomRow(row, row.Longer!.Projection!);
        }

        this.ownAtomRows.Clear();
    }

    // The one door of the rows: a projection's atom is read and split before it (AddAtomRow), and what a nested signature proves by itself is
    // no row (ProvenInSignature).
    private void AddRow(BindingObligation obligation)
    {
        if (this.ProvenInSignature(obligation))
        {
            return;
        }

        obligation = this.Stamped(obligation);
        if (this.obligationSet.Add(new(obligation)))
        {
            this.obligations.Add(obligation);
            this.originStateVersion++;
            this.RecordLocalRegionBound(obligation);
        }
    }

    // A row's body (AddObligation; FixDeclaredRegions' clause bounds): the body Binding formed it in (DECISIONS R4-M101 E1), except a
    // relation formed in a body with an end the view's row 1 classes foreign to it (a nested signature's per-call Origin): that
    // signature's declaration row (SPEC 15.3.4; R7-O3 U-O3), stamped with the declaration judge's frame, where it bounds no local region
    // (BoundableIn), for JudgeDeclarationRows to judge at its use.
    private BindingObligation Stamped(in BindingObligation obligation)
        => obligation with { Body = this.formingBody.IsBody && this.ForeignEnd(obligation) ? ExecutableBody.Declarations : this.formingBody };

    // The obligation list's dedup key (R7-N5 B8, the Front's C-521 form (d); DECISIONS BU-220): the obligation with each node it names
    // as its SourceRef (B7's per-pass memo form), equal exactly when the obligations are, since every such node is numbered when its
    // obligation forms (the probe: none without an id). The set is its pass part's, emptied each pass (ResetPass), so no key outlives a
    // numbering, and a library pass's set keys no library node. A clause row is keyed by being one, not by its clause: two clauses that
    // substitute to one relation at one use are one row, the first its related location (DECISIONS R7-M422; records were already one per
    // relation), but for a pair's own layer beside a plain one, whose rows a holder reads apart (`Layer`).
    internal readonly record struct ObligationKey(BindingObligationKind Kind, SourceRef Use, BindingDeadline Deadline, BoundType? Type, BoundOrigin? Longer, BoundOrigin? Shorter, BoundLength? Length, bool Equality, bool Clause, bool WellFormed, OriginDischarge Discharge, RegionCases Cases, SourceRef FixedBy, SourceRef Site, ExecutableBody Body, bool Compared, bool Stated, BoundConstraint? Refuted, BindingSymbol? Dropped, BindingSymbol? Layer)
    {
        internal ObligationKey(in BindingObligation obligation)
            : this(obligation.Kind, SourceRef.Written(obligation.Use), obligation.Deadline, obligation.Type, obligation.Longer, obligation.Shorter, obligation.Length, obligation.Equality, obligation.Clause is not null, obligation.WellFormed, obligation.Discharge, obligation.Cases, SourceRef.Written(obligation.FixedBy), SourceRef.Written(obligation.Site), obligation.Body, obligation.Compared, obligation.Stated, obligation.Refuted?.Constraint, obligation.Dropped, obligation.Layer)
        {
            Debug.Assert(
                Numbered(obligation.Use, this.Use) && Numbered(obligation.FixedBy, this.FixedBy) && Numbered(obligation.Site, this.Site),
                "Every node an obligation key names is numbered: an unnumbered one would key as no node (SourceRef.Written's default).");
        }

        private static bool Numbered(Koto? node, SourceRef id) => node is null || id != default;
    }

    // Whether an Origin relation has an end that ForeignDeclarationAtom classes foreign to the forming body, a meet by its operands as
    // ClassifyMeet classes them (a Closure's result defaulting to the meet of its borrowed inputs, SPEC 15.4.3 rule 2; meets are flat).
    // A call's argument fit relates the call's images and regions of its callee's Origins, never the callee's own atoms (a composite's
    // value Type formed at the trial's parameter is completed at the call's, CompleteOperationTypes), so no call forms such a row.
    private bool ForeignEnd(in BindingObligation obligation)
    {
        if (obligation is not { Kind: BindingObligationKind.OriginOutlives, Longer: { } longer, Shorter: { } shorter })
        {
            return false;
        }

        return Foreign(longer) || Foreign(shorter);

        bool Foreign(BoundOrigin end)
        {
            for (var i = 0; i < end.Operands.Count; i++)
            {
                if (this.ForeignDeclarationAtom(end.Operands[i], this.formingBody))
                {
                    return true;
                }
            }

            return this.ForeignDeclarationAtom(end, this.formingBody);
        }
    }
}
