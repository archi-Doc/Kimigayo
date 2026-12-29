// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Value fits (SPEC 3.8, 10.2, 15.6.1; DECISIONS BU-4): whether a value of Type `actual` fits a position of Type `expected`.
// - Responsibility: the entries a value position calls: FitsType and FitsTypeAt (a value at an expected Type, at a use whose premises and
//   Origins the fit reads), FitsValueAt (a value at a position that a local region may reach), FitsStructurallyAt (the structural part
//   of a fit, SPEC 15.6.1), FitsStructuralPartAt (that part with every Origin equal: a pre-selection fit, and a contextual array
//   literal's element against its expected element Type, SPEC 4.3.1) and CheckTypeUse, the use-site fit whose differing Origin
//   positions, once the structure holds, are rows of the body that A5 judges and reports at the value (FormPositionRows,
//   FormBodyRelation; R7-O1: Binding judges no body relation), so only a non-position fact (a condition, a limit, a structural failure)
//   fails it. Never fitting (SPEC 3.8) is decided here, at the root: a value of Type Never fits every position (NeverFits); below the
//   root the Type relation decides.
// - Inputs: the two Types, the use, and the Type relation (RelationWalk, Binding.TypeRelations.Walk.cs), which relates Never only to itself.
// - Outputs: the verdict and, for every entry a recording reader reads (FitsTypeAt, CheckTypeUse, FitsStructurallyAt,
//   FitsStructuralPartAt's and SameStructuralPart's out forms), the walk's first failure (ComparisonFailure; none where the walk held a
//   rested side and failed nowhere else, RelationWalk.Held), which a caller that records the failure passes on (FailMismatch,
//   RecordMismatch, RestedFit; OE-417); CheckTypeUse records the obligations of a fit whose structure
//   holds, among them the region conjuncts its comparisons that held left in the row sink (FormComparisonRows).
// - Invariants: a fit adds no Constraint, reopens no inference and publishes nothing but CheckTypeUse's obligations; nothing below the root fits by Never (a Type holding Never is an ordinary Type). CheckTypeUse walks the relation
//   once, at its root, and forms its rows from that walk's parts and positions (RelationPart, RelationPosition) in one pass. A relation
//   of composite parts the walk meets again is entered once (RelationPart.Same), so a fit is linear in its distinct pairs.
// - Prohibitions: a Type-to-Type comparison calls the relation's entries (IsSubtype, IsSubtypeAt, FitsStructuralPart), not these; the
//   use-site fit's reader relates no Type again and reads no variance or shape of its own.
public sealed partial class Binding
{
    // CheckTypeUse's walk's parts and their positions (RelationPart, RelationPosition), read in walk order and truncated back by the
    // reader whose walk appended them (warm 0 B).
    private readonly List<RelationPart> relationParts = new();
    private readonly List<RelationPosition> relationPositions = new();

    /// <summary>Proves the implemented structural subtype rules without performing a value operation.</summary>
    /// <param name="actual">The supplied complete type.</param>
    /// <param name="expected">The required complete type.</param>
    /// <returns>Whether the implemented rules prove the relation.</returns>
    public bool FitsType(BoundType actual, BoundType expected) => NeverFits(actual) || this.IsSubtype(actual, expected);

    internal bool FitsTypeAt(BoundType actual, BoundType expected, Koto use, out ComparisonFailure failure)
    {
        this.comparisonFacts.Clear();
        this.comparisonRoot = default;
        this.fitLeavesRows = false;
        var (parts, positions) = (this.relationParts, this.relationPositions);
        var (start, positionStart) = (parts.Count, positions.Count);
        var walk = new RelationWalk(this, this, use, this.comparisonFacts, parts, positions, OriginPart.Judged); // No reader of region conjuncts: FitsValueAt's CheckTypeUse is.
        var fits = NeverFits(actual) || walk.Fits(actual, expected);
        failure = walk.Failure;
        parts.RemoveRange(start, parts.Count - start);
        positions.RemoveRange(positionStart, positions.Count - positionStart);
        return fits;
    }

    // SPEC 15.6.1: the structural part of a fit at the use, with all Origin bindings treated as equal; only its failure is a Type
    // mismatch. The Origin part of a Function Type, a comparison of whole contracts, is still judged here (SPEC 10.7).
    internal bool FitsStructurallyAt(BoundType actual, BoundType expected, Koto use, out ComparisonFailure failure)
    {
        var walk = new RelationWalk(this, this, use, OriginPart.Structural);
        var fits = NeverFits(actual) || walk.Fits(actual, expected);
        failure = fits ? default : walk.Failure;
        return fits;
    }

    // SPEC 10.1, 10.3, 10.4 step 2, 15.6.1: the one entry of every pre-selection fit (a candidate's result, argument, receiver, its
    // acquisition and adaptation): the structural part alone, every Origin binding equal inside Function Types too, so no Origin relation
    // and no implementation well-formedness (OweSignature) drops a candidate for another to win; the selected candidate's
    // own fit judges them (DECISIONS R4-M155, landing review B1). SPEC 4.3.1, 12.3.1: also a contextual array literal's element against the
    // expected element Type (BindContextualArrayLiteral), whose Origin part, a Function's contract included, the element's use-site fit to
    // the place's Type judges (PLAN G1379); its failure is the element's Type mismatch.
    // `scope` is the one it is judged in, which forms the two Types (SPEC 8.2.3; J3): a candidate's row's (EvaluatedCandidate.Scope), else the use's.
    internal bool FitsStructuralPartAt(BoundType actual, BoundType expected, Koto use, BindingScope scope)
        => NeverFits(actual) || new RelationWalk(this, this, use, OriginPart.Everywhere, scope).Fits(actual, expected);

    // The same fit, with the walk's failure and the components down to it where it does not hold (ComponentPath; none where it holds).
    internal bool FitsStructuralPartAt(BoundType actual, BoundType expected, Koto use, BindingScope scope, out ComparisonFailure failure, out ComponentPath failed)
    {
        var walk = new RelationWalk(this, this, use, OriginPart.Everywhere, scope);
        var fits = NeverFits(actual) || walk.Fits(actual, expected);
        (failure, failed) = fits ? default : (walk.Failure, walk.FailedComponents);
        return fits;
    }

    // SPEC 5.2, 3.8, 15.6.1 (C-189): normalized Type identity with Origins treated as equal: the structural part alone, no Never
    // root rule, so it is symmetric. It reads no premise; with no use scope the walk reads `use` only in InactiveOuterOrigin, which then
    // reads an adaptation selector's own scope: a use scope only narrows what it admits, so its absence can only turn "same" into
    // "different" (review N2). A reference-equal pair is Discharged by the walk itself.
    // Of two Types that meet as they are: read already (ReadLayers), or case Types; any two Types of a program meet in a scope (below).
    internal bool SameStructuralPart(BoundType a, BoundType b) => this.SameStructuralPart(a, b, out _);

    // SPEC 8.2.3 Structure, 13.5.5 (PLAN G2467): the one comparison of two Types that a program writes: whether they are one Type in `scope`, where
    // a layer whose binder admits owner alone is its target, so both are read there (ReadLayers) before the identity: SameStructuralPart
    // sets Origins aside, SameType compares them as written (SameCompleteType). A relation of two Types without a use, whose walk reads its root's
    // pair (RelationWalk.Form), takes them by InOneForm. ArchitectureRulesTest's ledger names every other comparison with its reason.
    internal bool SameStructuralPart(BoundType a, BoundType b, BindingScope scope) => this.SameStructuralPart(a, b, scope, out _);

    internal bool SameStructuralPart(BoundType a, BoundType b, BindingScope scope, out ComparisonFailure failure)
        => this.SameStructuralPart(this.ReadLayers(a, scope), this.ReadLayers(b, scope), out failure);

    // The same identity with the walk's failure where it does not hold, which a reader that records the difference passes on.
    internal bool SameStructuralPart(BoundType a, BoundType b, out ComparisonFailure failure) => this.SameStructuralPart(a, b, null, null, out failure);

    // The same identity at a use, its two Types formed in `scope` as FitsStructuralPartAt's are: a function reference's input against S's (10.7), a
    // completed argument's context against the fixed construction's (10.8.1).
    internal bool SameStructuralPart(BoundType a, BoundType b, Koto? use, BindingScope? scope, out ComparisonFailure failure)
    {
        var walk = new RelationWalk(this, this, use, OriginPart.Everywhere, scope);
        var fits = walk.Fits(a, b);
        failure = fits ? default : walk.Failure;
        return fits;
    }

    // SPEC 3.8: an expression of Type Never fits any expected value Type, at the root of a value position only.
    private static bool NeverFits(BoundType actual) => ReferenceEquals(actual, BoundType.Never);

    // SameStructuralPart's identity with the Origins compared as written (SameCompleteType), both read in `scope`.
    private bool SameType(BoundType a, BoundType b, BindingScope scope) => this.SameCompleteType(this.ReadLayers(a, scope), this.ReadLayers(b, scope));

    // SPEC 10.2, 15.4.4, 15.6.1: a value at a value position: the fit at `value`, or else the use-site fit there, whose Origin positions
    // are rows A5 judges (R7-O1). Both read and record at `value`, so a relation that both meet is one row (PLAN G2269). A fit that holds
    // by a resting position, or with an inner node of the body's chains at an end (fitLeavesRows), leaves its positions as rows too, as
    // its failing path does (SPEC 23.1.2, PLAN G739; 15.6.5, PLAN G1997). Where a local region takes part at `value` (RegionalAt) the
    // use-site fit decides alone: a body chain is the row whatever the premises answer (FormBodyRelation's rule (3); PLAN G1526 P2a).
    // `failure` is the use-site fit's, which a caller that records it passes on.
    private bool FitsValueAt(BoundType actual, BoundType expected, Koto value, out ComparisonFailure failure)
        => (!this.RegionalAt(actual, expected, value) && this.FitsTypeAt(actual, expected, value, out failure) && !this.fitLeavesRows) ||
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
    // stays. The walk's parts are read in one pass, in walk order (DECISIONS R7-M234):
    // - SPEC 15.6.1, 23.1.2 (PLAN G739), 15.6.5 (PLAN G1997): a part that failed, held with a position that leaves its row
    //   (LeavesRows), or has a local region at either side forms one row per position of its own, at its expected Type; any other part
    //   holds, and so do its parts, without any of these, so they form none. A repeat (Same) forms none: its first meeting formed them.
    // - The fit fails at its first part whose failure is its own (a part with no parts of its own) and no position's: a Function part's
    //   comparison, whose failure is its one fact (SPEC 10.7, 15.6.1), or a structural failure, which ends the walk (its last part). A
    //   position's failure is a row. Where the fit holds, its failure is the root part's (a position's, or none).
    private bool CheckTypeUseWalk(BoundType actual, BoundType expected, Koto use, OriginVariance root, out ComparisonFailure failure)
    {
        var (facts, parts, positions) = (this.comparisonFacts, this.relationParts, this.relationPositions);
        facts.Clear();
        this.comparisonRoot = default;
        this.fitLeavesRows = false;
        var (start, positionStart) = (parts.Count, positions.Count);
        var walk = new RelationWalk(this, this, use, facts, parts, positions, OriginPart.Judged) { Rows = this.comparisonRows };
        _ = walk.Fits(actual, expected, root);

        var failed = -1;
        for (var i = start; i < parts.Count;)
        {
            var part = parts[i];
            if (part.Same != 0 || (part.Holds && !part.LeavesRows && !this.HasLocalRegion(part.Actual) && !this.HasLocalRegion(part.Expected)))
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

        failure = failed >= 0 ? parts[failed].Failure : parts.Count > start && !walk.Held ? parts[start].Failure : default;
        var (from, to) = failed >= 0 ? (parts[failed].FactStart, parts[failed].FactEnd) : (0, 0);
        facts.RemoveRange(to, facts.Count - to);
        facts.RemoveRange(0, from);
        parts.RemoveRange(start, parts.Count - start);
        positions.RemoveRange(positionStart, positions.Count - positionStart);
        return failed < 0 && !walk.Held; // A held rested side: Unknown, the fit's failure a part's own or none (RelationWalk.Held).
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
            var row = new BindingObligation(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, part.Expected, position.Longer, position.Shorter, Equality: position.Equality, Site: site) { Cases = new(position.Condition) };
            if (this.PublishedCases(part.Actual, position) is not { Zero: false } cases)
            {
                this.FormBodyRelation(row);
                continue;
            }

            if (position.Equality)
            {
                this.FormBodyRelation(row = row with { Equality = false });
                row = row with { Longer = position.Shorter, Shorter = position.Longer };
            }

            for (var rest = cases.Binders; !rest.IsNone; rest = rest.Less(rest.Lowest))
            {
                this.FormBodyRelation(row with { Cases = new(rest.Lowest) });
            }
        }
    }
}
