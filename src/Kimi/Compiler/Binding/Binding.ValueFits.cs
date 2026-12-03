// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Value fits (SPEC 3.8, 10.2, 15.6.1; DECISIONS BU-4): whether a value of Type `actual` fits a position of Type `expected`.
// - Responsibility: the entries a value position calls: FitsType and FitsTypeAt (a value at an expected Type, at a use whose premises and
//   Origins the fit reads), FitsValueAt (a value at a position that a local region may reach), FitsStructurallyAt (the structural part
//   of a fit, SPEC 15.6.1), FitsStructuralPartAt (that part with every Origin equal: a pre-selection fit, and a contextual array
//   literal's element against its expected element Type, SPEC 4.3.1) and CheckTypeUse, the use-site fit whose differing Origin
//   positions, once the structure holds, are rows of the body that A5 judges and reports at the value (AddOriginFit, FormBodyRelation;
//   R7-O1: Binding judges no body relation), so only a non-position fact (a condition, a limit, a structural failure) fails it. Never
//   fitting (SPEC 3.8) is decided here, at the root: a value of Type Never fits every position (NeverFits); below the root the Type
//   relation decides.
// - Inputs: the two Types, the use, and the Type relation (RelationWalk, Binding.TypeRelations.Walk.cs), which relates Never only to itself.
// - Outputs: the verdict and, for FitsTypeAt and CheckTypeUse, the walk's first failure (ComparisonFailure), which a caller
//   that records the failure passes on (FailMismatch, RecordMismatch); CheckTypeUse records the obligations of a fit whose structure
//   holds, among them the region conjuncts its comparisons that held left in the row sink (FormComparisonRows); the placing fits
//   (FitsValueAt, CheckTypeUse, a placing caller's FitsTypeAt) append the pass's raw fits (rawFits) through their walks' raw-fit sink.
// - Invariants: a fit adds no Constraint, reopens no inference and publishes nothing but CheckTypeUse's obligations and the placing
//   fits' raw fits; nothing below the root fits by Never (a Type holding Never is an ordinary Type). CheckTypeUse walks the relation
//   once, at its root, and forms its rows from that walk's parts and positions (RelationPart, RelationPosition) in one pass. A relation
//   of composite parts the walk meets again is entered once (RelationPart.Same), so a fit is linear in its distinct pairs.
// - Prohibitions: a Type-to-Type comparison calls the relation's entries (IsSubtype, IsSubtypeAt, FitsStructuralPart), not these; the
//   use-site fit's reader walks no Type and reads no variance or shape of its own.
public sealed partial class Binding
{
    // CheckTypeUse's walk's parts and their positions (RelationPart, RelationPosition), read in walk order and truncated back by the
    // reader whose walk appended them (warm 0 B).
    private readonly List<RelationPart> relationParts = new();
    private readonly List<RelationPosition> relationPositions = new();

    // SPEC 5.7 under O-498 Q1 (i) (G147 ruling 75; DECISIONS BU-243): the running pass's raw fits, Binding's record that a value of another
    // Origin is fitted into a raw layer (a fitted pointer keeps its source's authority, which the layer's Origin does not show). Formed
    // by the placing fits (FitsValueAt, CheckTypeUse, JudgeCallFit's decomposition, a join's source fits in ResultPropagation), each at
    // FitOuterOrigins' pointer arm through its walk's raw-fit sink outside Callable comparisons, and by a call's substituted clause that
    // relates an input raw layer's Origin to another (FormCallClauses: the callee's fit its signature summarizes), both through the one
    // entry rule (AddRawFit: outside candidate trials and collected fits, both ends stated and different); an entry may repeat.
    // Read only by the publisher, for LimitMarks.FittedIntoHolder and FittedExclusive (BeginBorrowPublication); emptied at the pass's start
    // (ResetPass), reused (warm 0 B). No HIR column. Removal: Z6's route (a), the fit's source Origins published and read.
    private readonly List<RawFit> rawFits = new();

    // A raw fit (rawFits): a value whose raw layer states `Value` fitted into a raw layer stating `Target`, `==` where the position is
    // invariant, so that both ends receive a value (G147 ruling 75 Q-C). Internal only because FitsTypeAt's signature names it.
    internal readonly record struct RawFit(BoundOrigin Target, BoundOrigin Value, bool Equality);

    /// <summary>Proves the implemented structural subtype rules without performing a value operation.</summary>
    /// <param name="actual">The supplied complete type.</param>
    /// <param name="expected">The required complete type.</param>
    /// <returns>Whether the implemented rules prove the relation.</returns>
    public bool FitsType(BoundType actual, BoundType expected) => NeverFits(actual) || this.IsSubtype(actual, expected);

    // `rawFits`: a placing fit's raw-fit sink (FitsValueAt's; a join's bound source and a waited source's late Type, ResultPropagation);
    // null for a fit that places no value.
    internal bool FitsTypeAt(BoundType actual, BoundType expected, Koto use, out ComparisonFailure failure, List<RawFit>? rawFits)
    {
        this.comparisonFacts.Clear();
        this.comparisonRoot = default;
        this.fitRested = false;
        var walk = new RelationWalk(this, this, use, this.comparisonFacts) { RawFits = rawFits }; // No reader of region conjuncts: FitsValueAt's CheckTypeUse is.
        var fits = NeverFits(actual) || walk.Fits(actual, expected);
        failure = walk.Failure;
        return fits;
    }

    // SPEC 15.6.1: the structural part of a fit at the use, with all Origin bindings treated as equal; only its failure is a Type
    // mismatch. The Origin part of a Function Type, a comparison of whole contracts, is still judged here (SPEC 10.7).
    internal bool FitsStructurallyAt(BoundType actual, BoundType expected, Koto use)
        => NeverFits(actual) || new RelationWalk(this, this, use, OriginPart.Structural).Fits(actual, expected);

    // SPEC 10.1, 10.3, 10.4 step 2, 15.6.1: the one entry of every pre-selection fit (a candidate's result, argument, receiver, its
    // acquisition and adaptation): the structural part alone, every Origin binding equal inside Function Types too, so no Origin relation
    // and no implementation well-formedness (FailedSignatureWellFormedness) drops a candidate for another to win; the selected candidate's
    // own fit judges them (DECISIONS R4-M155, landing review B1). SPEC 4.3.1, 12.3.1: also a contextual array literal's element against the
    // expected element Type (BindContextualArrayLiteral), whose Origin part, a Function's contract included, the element's use-site fit to
    // the place's Type judges (PLAN G1379); its failure is the element's Type mismatch.
    internal bool FitsStructuralPartAt(BoundType actual, BoundType expected, Koto use)
        => NeverFits(actual) || new RelationWalk(this, this, use, OriginPart.Everywhere).Fits(actual, expected);

    // The same fit, with the components down to its failure where it does not hold (ComponentPath; none where it holds).
    internal bool FitsStructuralPartAt(BoundType actual, BoundType expected, Koto use, out ComponentPath failed)
    {
        var walk = new RelationWalk(this, this, use, OriginPart.Everywhere);
        var fits = NeverFits(actual) || walk.Fits(actual, expected);
        failed = fits ? default : walk.FailedComponents;
        return fits;
    }

    // SPEC 5.2, 3.8, 15.6.1 (C-189): normalized Type identity with Origins treated as equal: the structural part alone, no Never
    // root rule, so it is symmetric. It reads no premise; with no use scope the walk reads `use` only in InactiveOuterOrigin, which then
    // reads an adaptation selector's own scope: a use scope only narrows what it admits, so its absence can only turn "same" into
    // "different" (review N2). A reference-equal pair is Discharged by the walk itself.
    internal bool SameStructuralPart(BoundType a, BoundType b) => new RelationWalk(this, this, null, OriginPart.Everywhere).Fits(a, b);

    // SPEC 3.8: an expression of Type Never fits any expected value Type, at the root of a value position only.
    private static bool NeverFits(BoundType actual) => ReferenceEquals(actual, BoundType.Never);

    // The raw fit's one entry rule (G147 ruling 76 C4), for both sources (FitOuterOrigins' pointer arm, a call's substituted clause): a
    // fit of a value whose raw layer states `value` into a raw layer stating `target` forms one where it places (RecordsFacts: outside a
    // candidate trial and a collected fit) and both ends are stated (`null` states none, SPEC 5.1; a layer stating none has no atom) and
    // differ (one atom is no fit of another Origin).
    private void AddRawFit(List<RawFit> fits, BoundOrigin? target, BoundOrigin? value, bool equality)
    {
        if (this.RecordsFacts && (target, value) is ({ } holder, { } source) && !ReferenceEquals(holder, source))
        {
            fits.Add(new(holder, source, equality));
        }
    }

    // SPEC 10.2, 15.4.4, 15.6.1: a value at a value position: the fit at the use, or else the use-site fit at `value`, whose Origin
    // positions are rows A5 judges (R7-O1). A fit that holds by a resting position (fitRested) leaves its positions as rows too, as its
    // failing path does (SPEC 23.1.2, PLAN G739); a pure FitsTypeAt forms none (H11b D2, PLAN G820), its proven body chains bounding the
    // region graph at the fit (FitOrigin). Where a local region takes part at `value` (RegionalAt) the use-site fit decides alone: a body
    // chain is the row whatever the pure fit says, since its obligation bounds the region graph (FormBodyRelation's rule (3); PLAN G1526
    // P2a). `failure` is the use-site fit's, which a caller that records it passes on.
    private bool FitsValueAt(BoundType actual, BoundType expected, Koto use, Koto value, out ComparisonFailure failure)
        => (!this.RegionalAt(actual, expected, value) && this.FitsTypeAt(actual, expected, use, out failure, this.rawFits) && !this.fitRested) ||
            this.CheckTypeUse(actual, expected, value, OriginVariance.Covariant, out failure);

    // SPEC 15.6.1, 15.6.5 (R7-O1): a fit whose structure holds leaves each differing Origin position the premises do not prove as a row
    // that A5 judges and reports at the value (FormBodyRelation); this is the one entry to the positions' rows (RelationWalk forms none).
    // `failure` is the failure of the walk at which the fit failed: the root's, or a part's that the obligations could not take.
    // `root` is the root position's variance: Covariant for a value's fit, Invariant where the written Type is exactly the stored one
    // (SPEC 13.5.6, FitsResult).
    // The relation is walked once, at the root (PLAN G492-a (i)), and its parts (RelationPart) answer each part as a walk rooted there in
    // this fit's orientation would; the facts left for a record (RecordComparisonFacts) are those of the part whose failure is the fit's.
    // The use-site fit is a reader of its comparisons' region conjuncts (a Function value's conversion at the value, a literal's element,
    // a selected call's argument): it forms as the body's rows those of its comparisons that held, also when another part failed (SPEC
    // 23.1.2). Its walk carries the row sink (comparisonRows), whose repeated rows the obligations' set takes once (AddObligation).
    private bool CheckTypeUse(BoundType actual, BoundType expected, Koto use, OriginVariance root, out ComparisonFailure failure)
    {
        var rows = this.comparisonRows.Count;
        failure = default;
        var fits = NeverFits(actual) || this.CheckTypeUseWalk(actual, expected, use, root, out failure);
        this.FormComparisonRows(rows);
        return fits;
    }

    // The relation collects open initializer bounds even beside a local region; regional fits also publish their source edges. Until the
    // facts are trimmed to the failing part's range, only this fit's own walks append to comparisonFacts (at its end), so a read range
    // stays. The walk's parts are read in one pass, in walk order (DECISIONS R7-M<a>):
    // - SPEC 15.6.1, 23.1.2 (PLAN G739): a part that failed, held by a resting position, or has a local region at either side forms one
    //   row per position of its own, at its expected Type; any other part holds, and so do its parts, without resting or a local region,
    //   so they form none. A repeat (Same) forms none: its first meeting formed them.
    // - The fit fails at its first part whose failure is its own (a part with no parts of its own) and no position's: a Function part's
    //   comparison, whose failure is its one fact (SPEC 10.7, 15.6.1), or a structural failure, which ends the walk (its last part). A
    //   position's failure is a row. Where the fit holds, its failure is the root part's (a position's, or none).
    private bool CheckTypeUseWalk(BoundType actual, BoundType expected, Koto use, OriginVariance root, out ComparisonFailure failure)
    {
        var (facts, parts, positions) = (this.comparisonFacts, this.relationParts, this.relationPositions);
        facts.Clear();
        this.comparisonRoot = default;
        this.fitRested = false;
        var (start, positionStart) = (parts.Count, positions.Count);
        var query = this.enteredParts.Begin(this.storageVersion);
        try
        {
            var walk = new RelationWalk(this, this, use, facts, parts, positions, query) { Rows = this.comparisonRows, RawFits = this.rawFits };
            _ = walk.Fits(actual, expected, root);
        }
        finally
        {
            this.enteredParts.End(query);
        }

        var failed = -1;
        for (var i = start; i < parts.Count;)
        {
            var part = parts[i];
            if (part.Same != 0 || (part.Holds && !part.Rested && !this.HasLocalRegion(part.Actual) && !this.HasLocalRegion(part.Expected)))
            {
                i = part.End;
                continue;
            }

            this.FormPositionRows(part, use);
            if (failed < 0 && !part.Holds && part.End == i + 1 && part.Failure.Kind != ComparisonFailureKind.Position)
            {
                failed = i;
            }

            i++;
        }

        failure = failed >= 0 ? parts[failed].Failure : parts.Count > start ? parts[start].Failure : default;
        var (from, to) = failed >= 0 ? (parts[failed].FactStart, parts[failed].FactEnd) : (0, 0);
        facts.RemoveRange(to, facts.Count - to);
        facts.RemoveRange(0, from);
        parts.RemoveRange(start, parts.Count - start);
        positions.RemoveRange(positionStart, positions.Count - positionStart);
        return failed < 0;
    }

    // A part's own Origin positions as the body's rows (RelationPosition: `Longer` outlives `Shorter`, `==` where Equality), each with the
    // part's expected Type as its destination and the Semantics cases its position exists in. A local annotation's fit is recorded at the
    // local's initializer, the value that supplies the longer end (DIAGNOSTICS; H11b D5: the row's Site).
    private void FormPositionRows(in RelationPart part, Koto use)
    {
        var site = use is VariableKoto { InitializerKoto: { } initializer } ? initializer : null;
        for (var p = part.PositionStart; p < part.PositionEnd; p++)
        {
            var position = this.relationPositions[p];
            this.FormBodyRelation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, part.Expected, position.Longer, position.Shorter, Equality: position.Equality, Condition: position.Condition, Site: site));
        }
    }
}
