// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The exclusion of SPEC 15.3.6: "A variable of that declaration, the local's or one that its initializer or Subject forms, is no bound in the
// candidate of another variable of that declaration or of an earlier one when ... its own bounds ... reach nothing, or only regions of
// `let` locals without a candidate" (PLAN G2267).
// - Responsibility: the one answer to whether a whole bound of a variable takes no part in that variable's candidate (TakesNoPart), and each
//   former's use of it over the variable's upper bounds: the meet of two (CandidateMeet: a call's Origins, a construction's slots, a join's
//   covariant Origins, NamesCandidateless) and a region's bounds (LeaveOut: a case variable's whole bounds,
//   CaseTaking, the one builder of that input, which the candidates (CaseAtoms, CaseStrongest) and the check of what one leaves out (LeavesOut) read;
//   a call's region read by its sources, ValueSources, a source met through a `var` region's row read in turn by that region's candidate,
//   InTurn), and over its lower ones, the regions that stand and the meets of them (EndsIn). And the one answer to whether a variable has a
//   candidate in a case, by either side (HasCandidateBy), both questions "determined without own relations" (PLAN G2483; RegionBound.Own), and
//   the upper bounds that its candidate reads by that answer (TakenBounds). And, for one call's own regions in its solve, the Semantics cases in
//   which one of them takes part in another's candidate (CallTakingCases over CallTakesPart, per case and per side of a declared relation:
//   O-1048 (D′), G2842), the reach walk reading the call's rows (IndexCallRows) through one row source with the region table's (ReachRow),
//   which the opening writes as case limits (TakeCallBounds) and the region graph reads through them (OpenedLimit), the call's relations
//   through those it takes in no case (OriginInference.Untaken, CallRelationRow; PLAN G2090).
// - Inputs: the region graph's recorded rows (Binding.LocalRegions.cs), a call's region's answer (CallRegionComplete, PLAN G2334: its value,
//   no candidate, none yet), the declaration that forms the bound (FormingPart) and the one that the variable belongs to (DeclarationOf);
//   for the check, the case variable that a region's read takes at a case (LocalRegions' outlives run: OutlivesCycles, CaseSet, CaseRows).
//   For a call's own regions: its solve's bounds by side, input premises, variables and per-case positions (OriginInference.Positions,
//   PlacePositions the one writer), and J2's waiting set; a call variable is read by its row in the case (RegionRow.At: with no position
//   there, its every-borrow variance, the one the solve forms its candidate from, PLAN G2880).
// - Outputs: the bounds that take part; whether a region's reading in a case may leave one out (ReadsShorter), a function of its rows, kept
//   per member and case where the table holds (RegionTable's leftRows); whether a region has a candidate by a side in a case (HasCandidateBy),
//   kept as a row of the table too (reachRows), with the walk that answered it (reachExists, reachStanding), which KeepTable clears with the
//   rows where no question of it is open (reachOpen), and the upper bounds a candidate reads by it (TakenBounds, the table's takenRows). They
//   read a close's waiting only through Waiting, which says what they read (reachWaits, reachVisits; the rule: Table.cs's Validity).
// - Invariants: rows alone are read, never a candidate and never a proof, so no answer depends on the order of reading; a query reads them in
//   each admitted Semantics case apart (ReachesNothing), each region met by its own row there (Expand, Bounded), one read by its lower bounds by
//   the ends below it (SPEC 15.3.6's "instead"). It answers whether something is reached, never what a region's ends are: those are Chains.cs's
//   (EndsIn), which reads candidates and asks this component itself; the two share NodeOf, what a met node is. Nothing is left out
//   where nothing else remains: the variable is then that region, which has no candidate either (SPEC 15.6.5: "A region that the declaration
//   makes equal to another inferred region remains that region"); a `var` region alone, whose declaration makes it equal to none, may be left
//   with no bound, so no candidate. What is left out is checked against the candidate as every other bound is, by its own row: where the
//   variable is fixed as the candidate the row's shorter end is that; where it stays a node of the body's chains, A5 relates the row's longer
//   end to it (ReadsShorter; SPEC 15.6.5), asking with the input the candidate read (CaseTaking over the region's case variable in A5's
//   case; PLAN G2420). The storage below is reused: no query of the component nests in another; what a walk keeps for the
//   next (exclusionOpen, exclusionBounded) lives as long as the open member list, or the one query without one (EndWalks).
//   Existence is one question inside the exclusion and outside it: its walk passes the open variable's members (Meets), so a case variable that an open
//   member list forms ("that other", LeadsToOrigin's CaseSet), which reads TakenBounds and the own edges (OwnEdge) too, reads the same answer on a hit and a
//   miss. Only a region that stands is judged with the exclusion's storage (KeptBy), so that judgment is asked with no exclusion query open (its assertion).
// - Prohibitions: no bound is left out where the value may be held (LocalRegionSources, RegionContains, Loans: all sources).
public sealed partial class Binding
{
    private readonly HashSet<BoundOrigin> exclusionStarts = new(); // ReachesNothing's starts.
    private readonly ReachWalk exclusionOpen = new(); // LeadsToOrigin's walk that passes the starts, kept for the open member list's next ones.
    private readonly ReachWalk exclusionOwn = new(); // LeadsToOrigin's walk that does not pass its own starts.
    private readonly ReachWalk exclusionBelow = new(); // LeadsOn's walk, kept as exclusionOpen: another choice counts, where LeadsToOrigin asks for an Origin.
    private readonly HashSet<BoundOrigin> exclusionMembers = new(); // LeaveOut's variable, whose members a walk does not pass where exclusionOther is null.
    private readonly List<BoundOrigin> exclusionRecorded = new(); // CaseTaking's members, one per whole bound: the one it is recorded on; else empty.
    private readonly List<int> exclusionLeft = new(); // LeaveOut's bounds that take no part, by index (complemented: kept), until the next LeaveOut.
    private readonly Dictionary<(BoundOrigin, BorrowPattern), bool> exclusionBounded = new(); // Bounded's answers per cycle member and case, kept as exclusionOpen.
    private readonly List<BoundOrigin> exclusionCycleWork = new(); // Bounded's walks over a met region's cycle in a case.
    private readonly HashSet<BoundOrigin> exclusionAbove = new(ReferenceEqualityComparer.Instance); // Bounded: what the region's upper bounds reach.
    private readonly HashSet<BoundOrigin> exclusionCycle = new(ReferenceEqualityComparer.Instance); // Bounded: the region's cycle in the case.
    private readonly Dictionary<BoundOrigin, LocalRegion?> callRows = new(ReferenceEqualityComparer.Instance); // IndexCallRows: the call's variables' rows (null: waited), while TakeCallBounds asks.
    private readonly List<LocalRegion> callRowPool = new(); // IndexCallRows' rows, reused.
    private readonly List<BorrowPattern> leastCases = new(); // LeastCases' answers: each reader reads its own range by index and removes it, as runs nest.
    private ReachWalk reachExists = new(); // HasCandidateBy's walk, kept with its answers (reachRows; KeepTable), a store of the table (ExistenceAside).
    private List<(int Node, BoundOrigin Atom, BoundOrigin At, BorrowPattern Borrows)> reachStanding = new(); // The regions that stand it met, each with the variable met at.
    private (ReachWalk Walk, List<(int Node, BoundOrigin Atom, BoundOrigin At, BorrowPattern Borrows)> Standing)? reachSpare; // DEBUG: the walk a check reads (ExistenceAside).
    private int reachAsked; // reachStanding's entries already asked.
    private int reachOpen; // HasCandidateBy's questions open, whose walk KeepTable does not clear.
    private bool reachWaits; // Whether a question read Waiting since the existence rows were cleared: a waiting step then ends them (KeepTable).
    private int reachVisits; // Waiting's reads by open questions of a member a run makes and undoes (Waiting): a question that made one stores no answer.
    private int reachWalkVisits; // reachVisits where the walk was last cleared: a walk past it holds nodes no row may read.
    private BorrowPattern callEvery; // IndexCallRows: the definition's varying binders, the cases CallTakingCases asks.
    private Koto? exclusionFormer; // LeaveOut's former, which LeadsOn's walk asks TakesNoPart with.
    private BoundOrigin? exclusionOther; // "That other" of the bound asked: the member it is recorded on (exclusionRecorded); null: exclusionMembers in every case.

    // A question LeastCases asks in each case: one of HasCandidateBy's answers, by value, so that no case allocates.
    private interface ICaseAnswer
    {
        bool Has(Binding binding, BorrowPattern borrows);
    }

    // Whether an exclusion query is open: a member list (exclusionMembers) or that other (exclusionOther), whose storage it holds.
    private bool ExclusionOpen => this.exclusionMembers.Count != 0 || this.exclusionOther is not null;

    // SPEC 15.3.6, 15.6.5 (O-747 (A); PLAN G2297, G2267, G2420): whether what a reader takes as the value of `origin`, a region of a body, in
    // the case whose borrows are `borrows` (A5's class), may not be outlived by every Origin the body puts above the region, so that A5 relates
    // each of the region's in-edges to that value (ReadMeetIn), as a meet's: its candidate leaves a bound out, a call's region fewer sources
    // than it has (ValueSources), any other region one of the bounds recorded on it (LeavesOut). A function of the rows, so of no reader's order.
    internal bool ReadsShorter(BoundOrigin origin, BorrowPattern borrows)
        => this.SourcesAreValue(origin) ? this.ValueSources(origin).Length < this.LocalRegionSources(origin).Length : RegionVariable(origin) && this.LeavesOut(origin, borrows);

    // SPEC 15.3.6: the declaration that `node` belongs to: itself where it declares a local (a local, a Pattern binding), else the nearest
    // one around it, within the innermost function: a local, whose initializer or Type holds it, or a Subject (a `match`'s Expression); null
    // where none does (an assignment, an expression statement). A `for` construct is one declaration, as a local with its initializer
    // (15.1.6: its Iterable is its Subject and its slots its locals; F's ruling R2), named by its Iterable: declarations are compared as
    // declarations (ruling 5.2), never by where a slot is written.
    private static Koto? DeclarationOf(Koto? node)
    {
        for (; node is not (null or FunctionKoto); node = node.Parent)
        {
            if (node.Parent is ForKoto loop && (ReferenceEquals(loop.Iterable, node) || ReferenceEquals(DeclaringPart(node), node)))
            {
                return loop.Iterable;
            }

            if (ReferenceEquals(DeclaringPart(node), node) || (node.Parent is { } parent && ReferenceEquals(DeclaringPart(parent), node)))
            {
                return node;
            }
        }

        return null;
    }

    // SPEC 15.3.6: the `let` declaration (or Subject) that forms `origin`, a variable of its body: a local's region its own one, any other
    // Origin the nearest around its node, past a `var`'s (a `for` construct with a `var` slot is one); null where none does.
    private static Koto? FormingPart(BoundOrigin origin)
    {
        if (!SlotRegion(origin))
        {
            return FormingPart(origin.Binder);
        }

        var part = DeclarationOf(DeclaringPart(origin.Binder!));
        return part is not null && VarDeclaration(part) ? null : part;
    }

    // The `let` declaration (or Subject) around `node`, past a `var`'s: the one that forms an Origin `node` binds that is no local's region.
    private static Koto? FormingPart(Koto? node)
    {
        var part = DeclarationOf(node);
        while (part is not null && VarDeclaration(part))
        {
            part = DeclarationOf(part.Parent);
        }

        return part;
    }

    // Whether `part`, a declaration as DeclarationOf names it, is a `var`'s: a `var` local or Pattern binding, or a `for` construct with a
    // `var` slot, whose Iterable is then a `var` local's initializer.
    private static bool VarDeclaration(Koto part)
    {
        var mutable = IsMutableDeclaration(part);
        for (var i = 0; !mutable && part.Parent is ForKoto loop && ReferenceEquals(loop.Iterable, part) && i < loop.Bindings.Count; i++)
        {
            mutable = loop.IsMutableSlot(i);
        }

        return mutable;
    }

    // Whether `origin`, or an operand of it, is an open region of `call` (BoundOrigin.IsOpenStandIn, its binder the call: the family
    // FixCallRegions fixes, an annotated outer region included): the one spelling of "a region of the call" for CallRelationRow and the
    // readers of its answer (LocalRegion.NoPart), so NoPart's invariant holds by this test.
    private static bool NamesRegionOf(BoundOrigin origin, Koto call)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (NamesRegionOf(origin.Operands[i], call))
            {
                return true;
            }
        }

        return origin.IsOpenStandIn && ReferenceEquals(origin.Binder, call);
    }

    // Whether `region` is a region that `call` gave a variable taking no part (CallRelationRow's answer, read, never asked again): the one read of
    // LocalRegion.NoPart but FixCallRegions' check.
    private bool TakesNoPartIn(BoundOrigin region, Koto call) => NamesRegionOf(region, call) && this.Region(region) is { NoPart: true };

    // SPEC 14.9.2 step 2, 15.3.6: whether one of `types`, a join's sources, names an Origin of the body being bound without a candidate.
    private bool NamesCandidateless(List<BoundType> types)
    {
        for (var i = 0; this.formingBody.IsBody && i < types.Count; i++)
        {
            foreach (var origin in types[i].CarriesOrigin ? this.SummaryOf(types[i]).Nodes : [])
            {
                if (this.Giving(origin, this.formingBody, null) is null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 15.3.6: the meet of a variable's upper bounds read so far, `candidate`, and one more whole bound `bound`, for a variable formed at
    // `former` in the body being bound: one that takes no part is left out beside one that does. The order of the bounds does not matter: the
    // candidate read so far takes no part exactly where none of its bounds does. A variable that no declaration forms (`former` none: a contract
    // comparison's, 15.3.7) is none that the exclusion names, so every bound stays, a region without a candidate as that region.
    private BoundOrigin CandidateMeet(BoundOrigin candidate, BoundOrigin bound, Koto? former)
    {
        if (former is null)
        {
            return this.Meet(candidate, bound);
        }

        var (first, second) = (this.TakesNoPart(candidate, former, this.formingBody), this.TakesNoPart(bound, former, this.formingBody));
        return first == second ? this.Meet(candidate, bound) : first ? bound : candidate;
    }

    // SPEC 15.3.6: what `bound`, one whole bound of a variable as `body` reads it, gives where nothing else is asked: itself, or null where it is a region
    // without a candidate or a meet of such ones alone (Candidateless). The one member that every former and reader asks it of.
    private BoundOrigin? Giving(BoundOrigin bound, ExecutableBody body, BorrowPattern? borrows) => this.Candidateless(bound, body, borrows) ? null : bound;

    // SPEC 15.3.6, 15.6.5: whether `origin`, or every operand of it, is an inferred region of `body` without a candidate: the Origin of a shared
    // Borrow of a raw Place, which has "no upper bound of its own", a `let` local's region whose declaration fixed none, or a call's region
    // that has none by G2334's answer (CallRegionComplete: complete with no published value, open or fixed at its call, PLAN G2369). A call's
    // region with none yet takes the safe answer, undecided: it has a candidate (F's ruling R4). A `let` region its declaration has not fixed
    // yet, whose close waits for its body (RegionFixing.Pending; O-799 (P)) or a slot of the running close not yet published (Waiting: an
    // initializer's region read by the column inside its declaration's close, so that no order of the close decides the answer), has none
    // where the bounds recorded on it, followed without passing the asker's members, reach nothing in any admitted case (ReachesNothing): the
    // rule of 15.3.6 itself for TakesNoPart, the one asker that meets a waiting slot, since no solve runs while a close does. They are its
    // declaration's bounds alone: a later use's, which 15.3.6 follows too where the asker is of an earlier declaration, is recorded only after
    // the close (RecordAfterClose), so a region that only a later use bounds takes no part. This answer is the exclusion's alone, never
    // Stands': a walk asks Stands of what it meets, and this one starts a walk. `borrows`: the case asked; null: in some case, the union.
    private bool Candidateless(BoundOrigin origin, ExecutableBody body, BorrowPattern? borrows)
    {
        for (var i = 0; origin.Kind == OriginKind.Intersection && i < origin.Operands.Count; i++)
        {
            if (!this.Candidateless(origin.Operands[i], body, borrows))
            {
                return false;
            }
        }

        return origin.Kind == OriginKind.Intersection || this.Stands(origin, body, borrows) || (RegionIn(origin, body) &&
            (((this.Region(origin) is { FixedBy: RegionFixing.Pending } || (SlotRegion(origin) && !IsMutableDeclaration(origin.Binder) && this.Waiting(origin))) &&
                this.ReachesNothing(origin, body)) ||
                (origin.IsOpenStandIn && this.RecordedFailure(origin.Binder!) == BindingFailure.None && this.CallRegionComplete(origin) &&
                    this.Region(origin) is not { Published.IsEmpty: false })));
    }

    // SPEC 15.3.6: whether `bound`, one whole bound of a variable formed at `former` in `body`, takes no part in that variable's candidate:
    // each of its atoms (1) has no candidate (Candidateless), or is a slot whose declaration fixed it to nothing or only to regions of `let`
    // locals without one, in every case (GivesNoOrigin), (2) is formed by a `let` declaration (FormingPart; RawPart: a `var` one that is
    // read so; an anonymous function's result: the function) that the one `former` belongs to (DeclarationOf; with none, `former` itself) is or precedes and (3) reaches
    // nothing: for a variable of an earlier declaration, by every bound the body's relations give the local's region it is (ReachesNothing);
    // else by its own row, which (1) read.
    private bool TakesNoPart(BoundOrigin bound, Koto former, ExecutableBody body)
    {
        for (var i = 0; bound.Kind == OriginKind.Intersection && i < bound.Operands.Count; i++)
        {
            if (!this.TakesNoPart(bound.Operands[i], former, body))
            {
                return false;
            }
        }

        // SPEC 15.3.6 (O-812 (A); PLAN G2090): a region that the asker's own call gave a variable taking no part takes none: the call's answer
        // (LocalRegion.NoPart), read, never asked again. Every other candidate reads that region as any other.
        if (this.TakesNoPartIn(bound, former))
        {
            return true;
        }

        // SPEC 15.8.2: an Origin without a candidate that an anonymous function's body forms "gives the published Origin no bound".
        var function = former is FunctionKoto { IsAnonymous: true };
        var none = SlotRegion(bound) && !IsMutableDeclaration(bound.Binder) && this.Region(bound) is { FixedBy: RegionFixing.Declaration }
            ? this.GivesNoOrigin(bound, body)
            : this.Giving(bound, body, null) is null;
        if (bound.Kind == OriginKind.Intersection || !none || (function ? former : this.RawPart(bound) ?? FormingPart(bound)) is not { } part)
        {
            return bound.Kind == OriginKind.Intersection;
        }

        var declaration = function ? former : DeclarationOf(former);
        return ReferenceEquals(declaration, part) ||
            ((declaration is null ? former.Span.Start < part.Span.End : declaration.Span.Start < part.Span.Start) && this.ReachesNothing(bound, body));
    }

    // SPEC 15.3.6: TakesNoPart for `bound` as its relation names it and `read`, what `body` reads there: a slot that its declaration fixed as
    // another region is a variable too, of its own declaration, and is asked as one. A relation recorded on that other region itself names no
    // slot (a `var` region's bound, a lower one): there the region stays a bound, a valid program lost at worst.
    private bool TakesNoPart(BoundOrigin bound, BoundOrigin read, Koto former, ExecutableBody body)
        => this.TakesNoPart(read, former, body) || (this.ResolveReceiver(this.CompletedOrigin(bound)) is var slot && !ReferenceEquals(slot, read) &&
            SlotRegion(slot) && this.TakesNoPart(slot, former, body));

    // SPEC 15.3.6 ("in every admitted Semantics case ... reach nothing, or only regions of `let` locals without a candidate"): whether `slot`,
    // which its `let` declaration fixed, reaches no Origin by its own row: in each case of its definition (VaryingBinders) its body reads it as
    // itself, as such a region or as a meet of them, each standing in `body` (EachStands). An Origin in one case is "excluded in no case".
    private bool GivesNoOrigin(BoundOrigin slot, ExecutableBody body)
    {
        var every = this.Region(slot)!.Published.IsEmpty ? BorrowPattern.None : this.VaryingBinders(Definition(slot.Binder!)) ?? BorrowPattern.None;
        var borrows = BorrowPattern.None;
        while (this.EachStands(this.ReadTarget(slot, this.RegionBody(slot), borrows), body, borrows))
        {
            if ((borrows = borrows.Next(every)).IsNone)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6, 8.1.2 (the owner's O-1048 (D′); M's rulings 12-21 points 1-3 and 4r): TakeCallBounds' rows of the call's variables, one
    // row source of the reach walk beside the region table (ReachRow): each variable's upper bounds (the bounds whose shorter end it is, its
    // input premises), its lower bounds (the bounds whose longer end it is), each with its Condition, and its row in each case, the
    // call's instantiated signature's (OriginInference.RowOf); none (null) for a variable the waiting set names (`waited`, J2's), whose bounds
    // come after the opening, so it counts as reached (Meets). False where the per-case answer does not apply: a call no `let` declaration
    // forms (FormingPart: the rule's existing scope, R7-M409); a definition with no varying binder reads one case (G2842: no shortcut).
    private bool IndexCallRows(OriginInference inference, WaitedNames? waited)
    {
        this.callEvery = this.VaryingBinders(Definition(inference.Use)) ?? BorrowPattern.None;
        if (FormingPart(inference.Use) is null)
        {
            return false;
        }

        var rows = this.callRows;
        foreach (var variable in inference.Variables)
        {
            if (rows.ContainsKey(variable.Origin))
            {
                continue;
            }

            if (waited?.Waiting.Contains(OriginNameIndex(inference.Binder, variable.Origin)) == true)
            {
                rows.Add(variable.Origin, null);
                continue;
            }

            var row = this.callRowPool.Count > rows.Count ? this.callRowPool[rows.Count] : new LocalRegion();
            if (this.callRowPool.Count == rows.Count)
            {
                this.callRowPool.Add(row);
            }

            row.Parents.Clear();
            row.Targets.Clear();
            row.Row = inference.RowOf(variable.Origin);
            rows.Add(variable.Origin, row);
        }

        foreach (var bound in inference.Bounds)
        {
            if (bound.ShorterVariable && OriginInference.UpperBounded(bound) is { } upper && rows.GetValueOrDefault(upper) is { } shorter)
            {
                shorter.Parents.Add(new(End(bound.Longer, bound.LongerVariable), inference.Use, bound.Condition));
            }

            if (bound.LongerVariable && OriginInference.LowerBounded(bound) is { } lower && rows.GetValueOrDefault(lower) is { } longer)
            {
                longer.Targets.Add(new(End(bound.Shorter, bound.ShorterVariable), bound.Condition));
            }
        }

        foreach (var premise in inference.WellFormed)
        {
            if (rows.GetValueOrDefault(premise.Shorter) is { } shorter)
            {
                shorter.Parents.Add(new(End(premise.Longer, premise.LongerVariable), inference.Use, premise.Condition));
            }
        }

        return true;

        // The other end of a bound as the walk reads it. An own end is an Origin of the use; in a recursive call it may be the object that is the
        // callee's variable too (BoundOrigins), told apart by its flag alone. There it is a fixed Origin of the body, so it reaches: read as
        // `static`, a meet that holds one too.
        BoundOrigin End(BoundOrigin end, bool variable) => variable || !NamesRow(end) ? end : BoundOrigin.Static;

        bool NamesRow(BoundOrigin end)
        {
            for (var i = 0; i < end.Operands.Count; i++)
            {
                if (NamesRow(end.Operands[i]))
                {
                    return true;
                }
            }

            return rows.ContainsKey(end);
        }
    }

    // The end of TakeCallBounds' questions: the call's rows leave the walk's row source (ReachRow reads the region table alone again).
    private void EndCallRows() => this.callRows.Clear();

    // The row the reach walk reads for `origin`: a variable of the call TakeCallBounds asks about, its row from the call's solve
    // (IndexCallRows); else the region table's. While a call's rows are indexed each read is one step of its questions (CallReachSteps:
    // once per node Expand meets and per row Bounded and CycleOf read), so a question's cost is a count.
    private LocalRegion? ReachRow(BoundOrigin origin)
    {
        if (this.callRows.Count == 0)
        {
            return this.Region(origin);
        }

        this.OriginProofMetrics?.CallReachStep();
        return this.callRows.TryGetValue(origin, out var row) ? row : this.Region(origin);
    }

    // SPEC 15.3.6 (the owner's O-1048 (D′); M's rulings 12-21 4r and 13:4x): the Semantics cases in which `start`, one of a call's own
    // variables, takes part in the candidate of `other`, another, appended to `taking` as their least cases (Conditions: None, every case;
    // none, no case): those where the one reach walk from `start` (CallTakesPart over IndexCallRows' rows) reaches a fixed or finite Origin
    // or `static`, asked in each case of the definition's varying binders alone (beyond the case bound one case is read), so reach in
    // another case keeps no bound in this one. Asked twice per declared relation `X outlives Y` (TakeCallBounds): X in Y's candidate (Y's
    // upper side), Y in X's (X's lower side). It forms candidates only: what each case's check judges is the solve's.
    private void CallTakingCases(BoundOrigin start, BoundOrigin other, List<BorrowPattern> taking)
    {
        var (cases, first) = (BorrowPattern.None, taking.Count);
        do
        {
            var least = false;
            this.OriginProofMetrics?.CallReachStep();
            for (var i = first; !least && i < taking.Count; i++)
            {
                least = taking[i].PresentIn(cases);
            }

            if (!least && this.CallTakesPart(start, other, cases))
            {
                taking.Add(cases);
            }
        }
        while (!(cases = cases.Next(this.callEvery)).IsNone);
    }

    // SPEC 15.3.6 ("followed without passing that other or the variable itself"): whether `start`, a variable of the call, takes part in
    // the candidate of `other`, another, in the case `borrows`: LeadsToOrigin's walk from it, by its own row (Reaches' start rule), not
    // passing `other` (exclusionMembers) or itself (exclusionOwn). A start the waiting set names (its row null, IndexCallRows) reaches: its
    // bounds come after the opening, as a waited variable met does (Meets). The walks end with the question: the next asks with another member.
    private bool CallTakesPart(BoundOrigin start, BoundOrigin other, BorrowPattern borrows)
    {
        Debug.Assert(!this.ExclusionOpen, "CallTakesPart owns the shared member list: no other exclusion query is open (the contract's storage rule).");
        if (this.ReachRow(start) is null)
        {
            return true;
        }

        this.exclusionStarts.Clear();
        this.exclusionStarts.Add(start);
        this.exclusionMembers.Add(other);
        var reached = this.LeadsToOrigin(this.formingBody, borrows);
        this.exclusionMembers.Clear();
        this.EndWalks();
        return reached;
    }

    // SPEC 15.3.6: whether `bound`, one recorded on `region`, takes part in the region's candidate, the region alone its variable, as a bound that
    // takes no part bounds the variable in no case. It asks TakesNoPart per atom, for the region alone, where CaseTaking asks of whole bounds, that
    // other a case variable in each case.
    private bool TakesPart(BoundOrigin region, BoundOrigin bound)
    {
        Debug.Assert(!this.ExclusionOpen, "TakesPart clears the shared member list: no other exclusion query is open (the contract's storage rule).");
        this.exclusionMembers.Add(region);
        var part = !this.TakesNoPart(bound, DeclaringPart(region.Binder!) ?? region.Binder!, region.Body);
        this.exclusionMembers.Clear();
        this.EndWalks();
        return part;
    }

    // SPEC 15.3.6 (the owner's O-940 (A)): the `var` declaration that forms `origin`, a raw Borrow's region that a region of that declaration was
    // fixed to be (FixRawRegions), which is "in every rule a `let` local's region whose declaration fixed no candidate"; null where none does.
    private Koto? RawPart(BoundOrigin origin)
    {
        var (part, row) = (origin.Kind == OriginKind.Anchor ? DeclarationOf(origin.Binder) : null, this.Region(origin));
        for (var i = 0; part is not null && VarDeclaration(part) && i < row?.BelowCount; i++)
        {
            var slot = row.Below(i).Origin;
            foreach (var entry in SlotRegion(slot) && ReferenceEquals(DeclarationOf(DeclaringPart(slot.Binder!)), part) && this.Region(slot) is { } fixing ? fixing.Published : [])
            {
                if (HoldsOrigin(entry.Origin, origin))
                {
                    return part;
                }
            }
        }

        return null;
    }

    // SPEC 15.3.6 ("or of an earlier one when ... its own bounds ... reach nothing"): whether every bound the body's relations give the `let`
    // local's region that `origin` is, its later uses' included, leads to no Origin (LeadsToOrigin), from these starts: a slot itself; for an
    // Origin that a slot's declaration fixed, itself or as an operand, that Origin, the slot and the whole Origin fixed, which a later use's
    // relation names. An Origin that is no local's region reaches nothing past its own row. "In every admitted Semantics case": each case that
    // the definition of `origin`'s binder analyzes (VaryingBinders, CaseLimits' one list; beyond the case bound the definition fails its
    // CaseLimit and one case is read) is walked apart, and the first that reaches ends the loop: "excluded by this rule in no case".
    private bool ReachesNothing(BoundOrigin origin, ExecutableBody body)
    {
        var (starts, row, cases, reached) = (this.exclusionStarts, this.Region(origin), BorrowPattern.None, false);
        starts.Clear();
        if (SlotRegion(origin))
        {
            starts.Add(origin);
        }

        for (var i = 0; i < row?.BelowCount; i++)
        {
            var slot = row.Below(i).Origin;
            foreach (var entry in SlotRegion(slot) && this.Region(slot) is { } fixing ? fixing.Published : [])
            {
                if (ReferenceEquals(entry.Origin, origin) || entry.Origin.Operands.Contains(origin))
                {
                    starts.Add(origin);
                    starts.Add(slot);
                    starts.Add(entry.Origin);
                }
            }
        }

        if (starts.Count == 0)
        {
            return true;
        }

        var every = this.VaryingBinders(Definition(origin.Binder!)) ?? BorrowPattern.None;
        do
        {
            reached = this.LeadsToOrigin(body, cases);
        }
        while (!reached && !(cases = cases.Next(every)).IsNone);

        if (this.exclusionMembers.Count == 0)
        {
            this.EndWalks(); // without a member list what the walks met is this query's: the rows may grow between queries
        }

        return !reached;
    }

    // SPEC 15.3.6 ("followed without passing that other or the variable itself"): whether the bounds present in the case whose borrows are
    // `borrows` of the starts in exclusionStarts, variables of `body` without a candidate, lead there to a fixed or finite Origin or `static`
    // (Expand). That other is the variable in whose candidate the start stands as a bound: the one that the bound is recorded on, in each case
    // the case variable it is there (CaseSet), never one chosen by declaration order (O-818); without one (exclusionOther) the open member list
    // in every case. Asked first of the walk that passes the starts (exclusionOpen), which the open member list's starts share, so together they
    // read each region once per case and that other there; where it reaches and met a start on the way, of a walk of its own that does not pass
    // them (exclusionOwn).
    private bool LeadsToOrigin(ExecutableBody body, BorrowPattern borrows)
    {
        var at = new ReachCase(borrows, this.exclusionOther is { } other ? this.CaseSet(other, this.regionVariables[other], this.RegionBody(other), borrows) : -1, false);
        if (!this.Reaches(this.exclusionOpen, body, at))
        {
            return false;
        }

        foreach (var start in this.exclusionStarts)
        {
            if (this.exclusionOpen.Holds(start, at))
            {
                this.exclusionOwn.Clear();
                return this.Reaches(this.exclusionOwn, body, at);
            }
        }

        return true;
    }

    // LeadsToOrigin's question to one walk, which ends at the first answer (Answer); a later one goes on where it ended.
    private bool Reaches(ReachWalk walk, ExecutableBody body, ReachCase at)
    {
        var question = walk.Add(1);
        foreach (var start in this.exclusionStarts)
        {
            this.Expand(walk, question, (start, false, at), !this.callRows.ContainsKey(start), body); // a `let` region's start: every bound; a call's variable: its own row
        }

        return this.Answer(walk, question, body);
    }

    // SPEC 15.6.5: whether `meet`, an end of the open member list's variable in the case whose borrows are `borrows` (EndsIn) each operand of which is left
    // out, has another choice there that takes part in the variable's candidate: an operand leads on, below itself, to a fixed or finite Origin, to a
    // region without a candidate that is not left out (Meets), or to a meet that has a choice and is not left out either (Expand). An inner node that is left out leaves the ends below it ends of the variable; a
    // meet is no inner node, so what its operands lead to would be no bound at all.
    private bool LeadsOn(BoundOrigin meet, ExecutableBody body, BorrowPattern borrows)
    {
        var question = this.exclusionBelow.Add(1);
        this.MeetsChoices(this.exclusionBelow, question, meet, new(borrows, -1, false), meet, body);
        return this.Answer(this.exclusionBelow, question, body);
    }

    // Reads `walk` on until `question` is reached or nothing is open.
    private bool Answer(ReachWalk walk, int question, ExecutableBody body)
    {
        while (!walk.Reached(question) && walk.Next(out var node, out var met))
        {
            this.Expand(walk, node, met, false, body);
        }

        return walk.Reached(question);
    }

    // SPEC 15.3.6 ("at each variable reached, only the bounds of the variable's own row"), 15.6.5: the bounds of the region `met`, in its case,
    // that `node` is reached through, each one enough: all of a start's, its lower ones and later uses' too; else those of its own row there
    // (RegionRow.At: a covariant one its upper bounds, a contravariant one its lower ones, an invariant or unplaced one its upper bounds where
    // Bounded, else its lower ones; for HasCandidateBy's walk both, as it uses the upper ones "for the covariant candidate, else" the lower).
    // Below: met below a region read by its lower bounds, which "are instead" the ends that the body's relations lead to through the inner nodes
    // of a chain, so it is read by its lower ones in turn, never by its own row. An upper bound that is a meet is each of its operands; a lower
    // one is one bound, "once for each choice of its operands", and "a meet with an operand that has no choice gives none" (MeetsChoices). For
    // LeadsOn's walk a choice that only stands counts too, where the meet is no bound that the open member list's variable leaves out
    // (TakesNoPart); there a region that stands is met by its own row as an operand alone, and read as a start; a call's walk
    // reads one by its own row (Meets), an invariant one by its upper bounds alone, as only another use gave it a lower one.
    private void Expand(ReachWalk walk, int node, (BoundOrigin Origin, bool Below, ReachCase At) met, bool start, ExecutableBody body)
    {
        var row = this.ReachRow(met.Origin);
        this.OriginProofMetrics?.CandidateStep();
        if (row is null)
        {
            return;
        }

        var stands = !met.Below && this.Stands(met.Origin, body, met.At.Borrows);
        start |= stands && this.callRows.Count == 0;
        var (position, exists) = (row.Row.At(met.At.Borrows), ReferenceEquals(walk, this.reachExists));
        var either = position is not (OriginVariance.Covariant or OriginVariance.Contravariant) && (row.Row != default || RegionVariable(met.Origin) || this.callRows.ContainsKey(met.Origin));
        var lowers = start || met.Below || position == OriginVariance.Contravariant || (either && !stands && (exists || !this.Bounded(met.Origin, body, met.At.Borrows)));
        for (var i = start || !lowers || (exists && either && !met.Below) ? 0 : row.Parents.Count; i < row.Parents.Count + (lowers ? row.BelowCount : 0); i++)
        {
            this.ExpandBound(walk, node, met, row, i, start, body);
        }
    }

    // Expand for the one side asked of `met`, a start of HasCandidateBy's: its ordinary bounds there, whatever its row's direction, each variable met by its own row;
    // below a `var` region its lower bounds' chains (15.3.6's "instead", "other than a `let` local's region"). A row one of whose bounds is an end itself answers
    // alone: the reader that takes its bounds counts it.
    private void ExpandSide(ReachWalk walk, int node, (BoundOrigin Origin, bool Below, ReachCase At) met, bool lowers, ExecutableBody body)
    {
        var row = this.Region(met.Origin)!;
        for (var i = lowers ? row.Parents.Count : 0; !walk.Reached(node) && i < row.Parents.Count + (lowers ? row.BelowCount : 0); i++)
        {
            this.ExpandBound(walk, node, met, row, i, false, body);
        }

        if (!walk.Reached(node))
        {
            this.OriginProofMetrics?.CandidateStep();
        }
    }

    // One bound of `row`, `met`'s, for Expand: the `i`-th of its upper bounds, then of its lower ones. An own relation is none (15.3.6: "Whether a variable has a
    // candidate ..., and whether it is excluded as a bound, is determined without own relations").
    private void ExpandBound(ReachWalk walk, int node, (BoundOrigin Origin, bool Below, ReachCase At) met, LocalRegion row, int i, bool start, ExecutableBody body)
    {
        var upper = i < row.Parents.Count;
        var bound = upper ? row.Parents[i].Entry : row.Below(i - row.Parents.Count);
        walk.Binders |= bound.Own ? BorrowPattern.None : bound.Condition;
        if (bound.Own || !bound.Condition.PresentIn(met.At.Borrows) || !this.SlotsAlone(bound.Through, met.At.Borrows))
        {
            return;
        }

        var read = this.ReadTarget(bound.Origin, this.RegionBody(met.Origin), met.At.Borrows);
        var below = !upper && !start && (met.Below || !SlotRegion(met.Origin) || VarRegion(met.Origin));
        var at = ReferenceEquals(walk, this.reachExists) && met.At is { For: null, Stands: false } && below ? met.At with { For = met.Origin } : met.At;
        if (read.Kind != OriginKind.Intersection)
        {
            this.Meets(walk, node, read, below, at, met.Origin, body);
        }
        else if (!upper)
        {
            var counts = ReferenceEquals(walk, this.exclusionBelow) && !this.TakesNoPart(read, this.exclusionFormer!, body);
            this.MeetsChoices(walk, node, read, counts ? at with { Stands = true } : at, met.Origin, body);
        }

        for (var k = 0; upper && k < read.Operands.Count; k++)
        {
            this.Meets(walk, node, read.Operands[k], false, at, met.Origin, body);
        }
    }

    // SPEC 15.3.6, 15.6.5: `meet`, a lower bound met by `node` of `walk` in the case `at`: reached where each operand has a choice and one is
    // reached, by its chains below or by its own row. An operand that stands, or is none in the case (AtNoPosition), needs nothing reached. By rows
    // alone a candidate that only stands is not decided (15.3.6's order and its own exclusion form it), so LeadsToOrigin's walks count an operand with
    // no other choice as without one; LeadsOn's counts it as one that has ("also gives that candidate as a choice"), and reads each operand that
    // stands by all its bounds there, as LeadsToOrigin reads a start: it may only keep a bound, a valid program lost at worst.
    private void MeetsChoices(ReachWalk walk, int node, BoundOrigin meet, ReachCase at, BoundOrigin reader, ExecutableBody body)
    {
        var (need, exists) = (1, ReferenceEquals(walk, this.reachExists));
        var keeps = exists || ReferenceEquals(walk, this.exclusionBelow);
        for (var k = 0; k < meet.Operands.Count; k++)
        {
            need += GivesItself(meet.Operands[k]) ? 0 : 1;
        }

        var (each, one) = (walk.Add(need), walk.Add(1));
        walk.Wait(each, node);
        walk.Wait(one, each);
        for (var k = 0; k < meet.Operands.Count; k++)
        {
            var operand = meet.Operands[k];
            this.Meets(walk, one, operand, false, at, reader, body);
            this.Meets(walk, one, operand, true, at, reader, body);
            if (!GivesItself(operand))
            {
                var (choice, has) = (walk.Add(1), at with { Stands = keeps });
                this.Meets(walk, choice, operand, false, has, reader, body);
                this.Meets(walk, choice, operand, true, has, reader, body);
                walk.Wait(choice, each);
            }
            else if (keeps && !exists)
            {
                walk.Wait(walk.Region(operand, false, at), one);
            }
        }

        // Whether `operand` needs nothing reached: it stands, so it is a choice itself, or is no operand in the case.
        bool GivesItself(BoundOrigin operand) => this.Stands(operand, body, at.Borrows) || this.AtNoPosition(operand, at.Borrows);
    }

    // What `atom`, met in the case by `node` of `walk`, below a region read by its lower bounds (`below`) or to be read by its own row, is to it
    // (NodeOf): an end reaches it, and a region that stands where one counts (ReachCase.Stands) or, below in LeadsOn's walk, where the open member
    // list's variable does not leave it out (TakesNoPart: one declared before that variable, "gives itself as a choice", which stays a bound);
    // else that one ends the way by its own row, and below leads on as an inner node (15.6.5); an inner node
    // leads on, "that other" and the starts that the walk does not pass apart; one that rests on a failure is none, so the failure's
    // record stands alone (23.1.2). A `var` region whose body still gives it bounds counts as reached, and so does an Origin that an open initializer
    // infers (InitializerForms), as a waited variable does: not all of its bounds are known.
    private void Meets(ReachWalk walk, int node, BoundOrigin atom, bool below, ReachCase at, BoundOrigin reader, ExecutableBody body)
    {
        if (this.callRows.Count != 0 && this.callRows.TryGetValue(atom, out var call))
        {
            // A variable of the call TakeCallBounds asks about: an inner node read by its own row (ReachRow), none waited (all its bounds
            // come after the opening, so it counts as reached); "that other" and the starts the walk does not pass apart.
            if (call is null)
            {
                walk.Reach(node);
            }
            else if (!this.exclusionMembers.Contains(atom) && !(ReferenceEquals(walk, this.exclusionOwn) && this.exclusionStarts.Contains(atom)))
            {
                walk.Wait(walk.Region(atom, below, at), node);
            }

            return;
        }

        var (kind, stands) = (this.NodeOf(atom, body, at.Borrows), this.Stands(atom, body, at.Borrows));
        walk.Binders |= this.Region(atom) is { Row: var row } ? row.Covariant.Binders | row.Contravariant.Binders : BorrowPattern.None;
        walk.Stood |= stands;
        if (stands && !at.Stands && ReferenceEquals(walk, this.reachExists))
        {
            this.reachStanding.Add((node, atom, at.For ?? reader, at.Borrows)); // counts where the exclusion keeps it, which HasCandidateBy asks after the walk
        }

        if (kind == RelationNode.None && ReferenceEquals(walk, this.reachExists))
        {
            walk.Reach(node); // it rests on a failure, whose record stands alone (23.1.2)
        }

        var choice = stands && (at.Stands || (below && ReferenceEquals(walk, this.exclusionBelow) && !this.TakesNoPart(atom, this.exclusionFormer!, body)));

        // Temporary (PLAN G2842; M's ruling 7): a call's walk does not end at a region that stands but reads its own row, in the case. SPEC 15.3.6 ends it there
        // ("or only regions of `let` locals without a candidate"); but a waiting argument of a construction completed at the Type that a typed one gave
        // (`S1.init(p1: e, p2: .Some(w))`) leaves w a bound of e's region alone, so that the earlier declaration's value, the meet of both, reads as e's
        // region. A valid call after another use bounds e's region is refused, as before G2842. It goes once a construction's own slots are variables of its
        // call's solve (PLAN G834, a3-2). Stands owns the question, asked in each case (as GivesNoOrigin asks it).
        if (stands && !below && !choice && kind != RelationNode.None && this.callRows.Count != 0)
        {
            walk.Wait(walk.Region(atom, false, at), node);
            return;
        }

        if (kind == RelationNode.None || (stands && !below && !choice) ||
            (at.Other < 0 ? !ReferenceEquals(walk, this.reachExists) && this.exclusionMembers.Contains(atom) : this.caseMembers.GetValueOrDefault((atom, at.Borrows), -1) == at.Other) ||
            (ReferenceEquals(walk, this.exclusionOwn) && this.exclusionStarts.Contains(atom)))
        {
            return;
        }

        if (choice || this.IsOrigin(atom, body, at.Borrows) ||
            (RegionVariable(atom) && !this.RegionBounded(atom) && !this.Waiting(atom)) || this.InitializerForms(atom))
        {
            walk.Reach(node);
            return;
        }

        walk.Wait(walk.Region(atom, below, at), node);
        if (below && ReferenceEquals(walk, this.reachExists) && this.FixedAtCall(atom))
        {
            walk.Wait(walk.Region(atom, false, at), node); // read by its sources too (FloorEnd)
        }
    }

    // SPEC 15.3.6: whether `atom` is a "fixed or finite Origin ... or `static`" to `body`'s candidates: an end (NodeOf) that does not stand, and no region that
    // a call fixed, which is read by its sources.
    private bool IsOrigin(BoundOrigin atom, ExecutableBody body, BorrowPattern? borrows)
        => this.NodeOf(atom, body, borrows) is var kind && (kind & RelationNode.End) != 0 && !this.Stands(atom, body, borrows) && !((kind & RelationNode.Inner) != 0 && this.FixedAtCall(atom));

    // DEBUG (Recomputes): the existence walk is a store of the table (M 12-21 00:58): a check with no question open reads an empty spare walk,
    // and the walk, its standing regions and its facts come back as they were (PutExistenceBack). Under an open question, which holds indices
    // into the walk, the check reads the walk as it stands (null).
    private ExistenceAside? SetExistenceAside()
    {
        if (this.reachOpen != 0)
        {
            return null;
        }

        var (spare, aside) = (this.reachSpare ?? (new(), new()), new ExistenceAside(this.reachExists, this.reachStanding, this.reachAsked, this.reachWaits, this.reachVisits, this.reachWalkVisits));
        (this.reachExists, this.reachStanding, this.reachAsked, this.reachWalkVisits) = (spare.Walk, spare.Standing, 0, this.reachVisits);
        return aside;
    }

    private void PutExistenceBack(ExistenceAside aside)
    {
        this.EndExistence();
        this.reachSpare = (this.reachExists, this.reachStanding);
        (this.reachExists, this.reachStanding, this.reachAsked, this.reachWaits, this.reachVisits, this.reachWalkVisits) = (aside.Walk, aside.Standing, aside.Asked, aside.Waits, aside.Visits, aside.WalkVisits);
    }

    // The existence walk emptied, where no question of it is open: its caller keeps or ends the rows that it answered (KeepTable).
    private void EndExistence()
    {
        (this.reachAsked, this.reachWalkVisits) = (0, this.reachVisits);
        this.reachExists.Clear();
        this.reachStanding.Clear();
    }

    // What the walks of the member list now closed, or of one query without one, kept.
    private void EndWalks()
    {
        this.exclusionOpen.Clear();
        this.exclusionBelow.Clear();
        this.exclusionBounded.Clear();
    }

    // SPEC 15.3.6 ("an invariant one without a proven equality uses its upper bounds for the covariant candidate, else its lower bounds"; a
    // bound naming the variable itself is none): ReadsLowerBounds' `bounded` for `region`, a region of `body` met by Expand, in the
    // case whose borrows are `borrows`, over the rows alone: whether a member of its cycle there (the regions its upper bounds present there
    // lead to that lead back to it; none that stands, which a later use's cycle does not make one variable with another) has an upper bound there
    // outside the cycle. One answer per cycle and case, which each member keeps (exclusionBounded) while exclusionOpen's nodes live.
    private bool Bounded(BoundOrigin region, ExecutableBody body, BorrowPattern borrows)
    {
        if (this.exclusionBounded.TryGetValue((region, borrows), out var known))
        {
            return known;
        }

        var bounded = false;
        this.CycleOf(region, body, borrows);
        foreach (var member in this.exclusionCycle)
        {
            foreach (var parent in CollectionsMarshal.AsSpan(this.ReachRow(member)?.Parents))
            {
                bounded |= !parent.Own && parent.Condition.PresentIn(borrows) && Leaves(parent.Origin);
            }
        }

        foreach (var member in this.exclusionCycle)
        {
            this.exclusionBounded[(member, borrows)] = bounded;
        }

        return bounded;

        // Whether `bound`, or an operand of it, each an upper bound (CaseBounds), is no member of the cycle.
        bool Leaves(BoundOrigin bound)
        {
            for (var k = 0; k < (bound.Kind == OriginKind.Intersection ? bound.Operands.Count : 1); k++)
            {
                if (!this.exclusionCycle.Contains(bound.Kind == OriginKind.Intersection ? bound.Operands[k] : bound))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6: the regions of `body` that `region` is one variable with in the case by its ordinary relations, itself first, in exclusionCycle until the next call: those that
    // its upper bounds present there lead to (exclusionAbove) and that lead back to it. A meet above is its operands, as BoundAtoms reads them; one below is one
    // bound, never split ("A meet on the right is never split"), so no member. A published `let` region is its value and one that stands no member.
    private void CycleOf(BoundOrigin region, ExecutableBody body, BorrowPattern borrows)
    {
        this.exclusionAbove.Clear();
        this.exclusionCycle.Clear();
        Walk(true, this.exclusionAbove);
        Walk(false, this.exclusionCycle);

        void Walk(bool up, HashSet<BoundOrigin> into)
        {
            var work = this.exclusionCycleWork;
            into.Add(region);
            work.Clear();
            work.Add(region);
            for (var w = 0; w < work.Count; w++)
            {
                this.OriginProofMetrics?.CandidateStep();
                var row = this.ReachRow(work[w]);
                for (var i = 0; i < ((up ? row?.Parents.Count : row?.Targets.Count) ?? 0); i++)
                {
                    var bound = up ? row!.Parents[i].Entry : row!.Targets[i];
                    var split = up && bound.Origin.Kind == OriginKind.Intersection;
                    for (var k = 0; !bound.Own && bound.Condition.PresentIn(borrows) && k < (split ? bound.Origin.Operands.Count : 1); k++)
                    {
                        var next = split ? bound.Origin.Operands[k] : bound.Origin;
                        if (next.Kind == OriginKind.Inference && FollowedIn(next, body) && this.Region(next) is { Published.IsEmpty: true } &&
                            !this.Stands(next, body, borrows) && (up || this.exclusionAbove.Contains(next)) && into.Add(next))
                        {
                            work.Add(next);
                        }
                    }
                }
            }
        }
    }

    // SPEC 15.3.6 ("Own relations then join the candidate's bounds of the same side"): the upper bounds of `region` that may form its candidate, the one read
    // of them for every former of it: each ordinary one, and each own one from the least cases on where the region has a candidate by the ordinary ones
    // (CandidateCases); none of a contravariant region, whose upper bounds only check the fit. The row's own list where none is own, else a row of the table
    // (takenRows), read and written as the existence rows are, a new list at each fill, as a reader may hold the last one's span while it publishes another
    // region (VisitWaiting): the one allocation, per fill of a row with an own bound.
    // A meet's row gives its ordinary bounds alone: a candidate is a variable's, and an own relation recorded on a meet joins that of the local's
    // variable that it names. Read from a call's region (LocalRegionSources), which its call fixed before that variable existed (15.6.4 step 3), it is none.
    private ReadOnlySpan<RegionBound> TakenBounds(BoundOrigin region)
    {
        var row = this.Region(region);
        if (row is null || !row.Parents.Exists(static x => x.Own))
        {
            return row is null ? [] : CollectionsMarshal.AsSpan(row.Parents);
        }

        this.KeepTable();
        var (began, visits) = (this.tableAt, this.reachVisits);
        if (this.TableHolds() && this.takenRows.TryGetValue(region, out var known))
        {
            Debug.Assert(this.ExclusionOpen || this.Recomputes(true, (region, known), static (b, s) => b.TakenBounds(s.region).SequenceEqual(CollectionsMarshal.AsSpan(s.known))), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return CollectionsMarshal.AsSpan(known);
        }

        var (taken, cases, count) = (new List<RegionBound>(row.Parents.Count), this.leastCases, row.Parents.Count);
        for (var i = 0; i < count; i++)
        {
            if (!row.Parents[i].Own)
            {
                taken.Add(row.Parents[i]);
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (!row.Parents[i].Own || region.Kind == OriginKind.Intersection || row.Row.At(BorrowPattern.All) == OriginVariance.Contravariant)
            {
                continue;
            }

            var (bound, from) = (row.Parents[i], cases.Count);
            this.CandidateCases(region, bound.Condition, cases);
            for (var k = from; k < cases.Count; k++)
            {
                taken.Add(bound with { Condition = cases[k] });
            }

            cases.RemoveRange(from, cases.Count - from);
        }

        if (this.reachVisits == visits && this.TableHolds() && this.tableAt == began)
        {
            this.takenRows[region] = taken;
        }

        return CollectionsMarshal.AsSpan(taken);
    }

    // SPEC 15.3.6 ("such a cycle merges no variable without a candidate with another for candidate formation"): whether the own relation `longer outlives
    // shorter`, of two regions, is an edge of the cycles in the case: each has a candidate there (HasCandidateByRow).
    private bool OwnEdge(BoundOrigin longer, BoundOrigin shorter, BorrowPattern borrows)
        => this.HasCandidateByRow(longer, borrows) && this.HasCandidateByRow(shorter, borrows);

    // SPEC 15.3.6 ("an invariant one ... uses its upper bounds for the covariant candidate, else its lower bounds"): whether `region` has a candidate in the
    // case by the side of its own row, an invariant or unplaced one by either (HasCandidateBy).
    private bool HasCandidateByRow(BoundOrigin region, BorrowPattern borrows)
        => this.Region(region) is { Row: var row } && row.At(borrows) is var at &&
            ((at != OriginVariance.Contravariant && this.HasCandidateBy(region, false, borrows)) || (at != OriginVariance.Covariant && this.HasCandidateBy(region, true, borrows)));

    // The least cases from `from` on where `region` has a candidate by its ordinary upper bounds (HasCandidateBy), appended to `into`.
    private void CandidateCases(BoundOrigin region, BorrowPattern from, List<BorrowPattern> into)
    {
        if (this.CandidateLasts(region))
        {
            this.LeastCases(region, from, new UpperCandidate(region), into);
        }
    }

    // The least cases from `from` on, of the binders in scope of `region`, where `has` holds, an answer of HasCandidateBy, appended to `into`: `from` alone
    // where it holds there. A "no" changes only with a binder that the walk met, so no other case is asked, and none beyond the case bound (VaryingBinders).
    private void LeastCases<T>(BoundOrigin region, BorrowPattern from, T has, List<BorrowPattern> into)
        where T : struct, ICaseAnswer
    {
        var (start, every, step, within) = (into.Count, default(BorrowPattern?), BorrowPattern.None, BorrowPattern.None);
        do
        {
            if (!Listed(from | step, false) && has.Has(this, from | step))
            {
                into.Add(from | step);
            }

            // A case that meets one binder more starts the cases again, each answer kept.
            var met = this.reachExists.Binders.Less(from);
            met = met.IsNone ? met : met & (every ??= this.VaryingBinders(Definition(region.Binder!)) ?? BorrowPattern.None);
            (step, within) = ((met == within ? step : BorrowPattern.None).Next(met), met);
        }
        while (!step.IsNone && !Listed(from, true));

        // Whether a case listed so far is `at` (exact), else present in it.
        bool Listed(BorrowPattern at, bool exact)
        {
            for (var i = start; i < into.Count; i++)
            {
                if (exact ? into[i] == at : into[i].PresentIn(at))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6: whether `region`, where it has an own bound, has a candidate by its ordinary ones in the case with every borrow: in a larger case the
    // exclusion may leave the bound out that gave the candidate, and the own bound would then stand alone. One that has none there takes no own bound, and
    // has none, in any case: a valid program lost at worst. It asks the top case alone: where the candidate ends in one case and another bound brings it back
    // in a larger one, the own bound still stands alone in the first (an invalid program accepted; the value per case, RS-7f c1b-2).
    private bool CandidateLasts(BoundOrigin region)
        => !this.Region(region)!.Parents.Exists(static x => x.Own) || this.HasCandidateBy(region, false, this.PairMask(region));

    // SPEC 15.3.6: whether `atom`, a region that stands met as a bound of `region` in the case, is a bound there of the variable that `region` is by the ordinary
    // relations: the regions of its cycle (CycleOf), whose earliest declaration the exclusion asks for (TakesNoPart).
    private bool KeptBy(BoundOrigin region, BoundOrigin atom, BorrowPattern borrows)
    {
        Debug.Assert(!this.ExclusionOpen, "KeptBy fills the shared member list: no other exclusion query is open (the contract's storage rule).");
        this.CycleOf(region, region.Body, borrows);
        var first = region;
        foreach (var member in this.exclusionCycle)
        {
            this.exclusionMembers.Add(member);
            first = member.Binder!.Span.Start < first.Binder!.Span.Start ? member : first;
        }

        var kept = !this.TakesNoPart(atom, DeclaringPart(first.Binder!) ?? first.Binder!, first.Body);
        this.exclusionMembers.Clear();
        this.EndWalks();
        return kept;
    }

    // SPEC 15.3.6: whether the ordinary bounds of `region`'s own row on the side asked, present in the case whose borrows are `borrows`, each variable met
    // read by its own row in turn, reach a fixed or finite Origin, or a region that stands and that the exclusion keeps as a bound of the variable
    // it is met at: the one answer to "has a candidate" in a case, for both sides. An asker of the exclusion's walk (ExpandBound, Meets), which never asks
    // the exclusion itself: each region that stands waits (reachStanding), and KeptBy is asked of it once the walk has ended without an Origin. The binders
    // that the walk met (ReachWalk.Binders) are all that "no" depends on: a larger case only joins more regions to one variable, so KeptBy never turns to yes there.
    // A row of the region table (reachRows), read and written as each is (TableHolds); the walk goes on from the questions asked before at the key. A hit
    // is checked with no exclusion query open: a check's walk may judge a region that stands (KeptBy) with the storage an open query holds.
    private bool HasCandidateBy(BoundOrigin region, bool lowers, BorrowPattern borrows)
    {
        this.KeepTable();
        var (key, began) = ((region, lowers, borrows), this.tableAt);
        if (this.TableHolds() && this.reachRows.TryGetValue(key, out var known))
        {
            Debug.Assert(this.ExclusionOpen || this.Recomputes(known, (region, lowers, borrows), static (b, s) => b.HasCandidateBy(s.region, s.lowers, s.borrows)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return known;
        }

        // Below, a region that stands is judged for the variable whose ends are read (ReachCase.For), so each asker walks its own way. So each is first asked
        // with every such region counting: that walk is one for all, and decides where it reaches nothing or has met none (Stood).
        Debug.Assert(this.reachOpen != 0 || this.reachWalkVisits == this.reachVisits, "The existence walk holds no node read while a run's visit was open (InternalInvariant; reachVisits).");
        var (walk, question, visits, stack) = (this.reachExists, this.reachExists.Add(1), this.reachVisits, this.outlivesStack.Count);
        this.reachOpen++;
        this.ExpandSide(walk, question, (region, false, new ReachCase(borrows, -1, true)), lowers, region.Body);
        if (this.Answer(walk, question, region.Body) && walk.Stood)
        {
            question = walk.Add(1);
            this.ExpandSide(walk, question, (region, false, new ReachCase(borrows, -1, false)), lowers, region.Body);
        }

        while (!this.Answer(walk, question, region.Body) && this.reachAsked < this.reachStanding.Count)
        {
            var (node, atom, at, inCase) = this.reachStanding[this.reachAsked++];
            if (!walk.Reached(node) && this.KeptBy(at, atom, inCase))
            {
                walk.Reach(node);
            }
        }

        this.reachOpen--;
        var has = walk.Reached(question);
        Debug.Assert(this.outlivesStack.Count == stack, "A question opens and closes no run's visit, so whether it read Waiting while one was open is its own (InternalInvariant; reachVisits).");
        if (this.reachVisits == visits && this.TableHolds() && this.tableAt == began)
        {
            this.reachRows[key] = has;
        }

        if (this.reachOpen == 0 && this.reachWalkVisits != this.reachVisits)
        {
            this.EndExistence();
        }

        return has;
    }

    // SPEC 15.3.6: removes from `bounds`, past `tail`, the whole bounds of the variable whose members are exclusionMembers (a region, or the
    // members of a case variable), each present under its Condition and read in `body` (ReadTarget), that take no part in its candidate;
    // false where none does. The variable's bounds are those past `start`, which `tail` is or follows (EndsIn: its ends, those that stand past
    // `tail`). Left out: each that takes no part for the earliest declared member ("variables solved as one take the earliest declaration
    // among them"; a meet takes part where one operand does, of which the others stay operands) and is no member itself ("no bound in the
    // candidate of another variable": a member is the variable), its bounds followed without passing the member
    // it is recorded on (exclusionRecorded; LeadsToOrigin), where another of its bounds stays in each of its cases, or the variable is a `var`
    // region (the contract above). `ends`: the case that the bounds are the variable's ends in (EndsIn), where a meet with another choice stays (LeadsOn);
    // null for bounds of its own rows. The members are cleared, and what their walks met.
    private bool LeaveOut(List<RegionEntry> bounds, int start, int tail, Koto? body, BorrowPattern? ends)
    {
        var (members, recorded, left, first, vars) = (this.exclusionMembers, this.exclusionRecorded, this.exclusionLeft, default(BoundOrigin), true);
        Debug.Assert(this.exclusionOther is null && this.exclusionBounded.Count == 0, "No member list nests in another (the storage rule).");
        foreach (var member in members)
        {
            (first, vars) = (first is null || member.Binder!.Span.Start < first.Binder!.Span.Start ? member : first, vars && VarRegion(member));
        }

        left.Clear();
        var former = this.exclusionFormer = DeclaringPart(first!.Binder!) ?? first.Binder!;
        for (var i = tail; i < bounds.Count; i++)
        {
            this.exclusionOther = recorded.Count == 0 ? null : recorded[i - start];
            var read = this.ReadTarget(bounds[i].Origin, body, bounds[i].Condition);
            if (!members.Contains(read) && this.TakesNoPart(bounds[i].Origin, read, former, first.Body) &&
                !(ends is { } at && read.Kind == OriginKind.Intersection && this.LeadsOn(read, first.Body, at)))
            {
                left.Add(i);
            }
        }

        // One that no other bound stays beside is kept, marked by its complement; `left` ascends, so each pass reads it by one index (p).
        for (var l = 0; !vars && l < left.Count; l++)
        {
            var (stays, p) = (false, 0);
            for (var i = start; !stays && i < bounds.Count; i++)
            {
                var isLeft = p < left.Count && (left[p] < 0 ? ~left[p] : left[p]) == i;
                (p, stays) = (isLeft ? p + 1 : p, !isLeft && bounds[i].Condition.PresentIn(bounds[left[l]].Condition) && !members.Contains(this.ReadTarget(bounds[i].Origin, body, bounds[i].Condition)));
            }

            left[l] = stays ? left[l] : ~left[l];
        }

        var (to, q) = (tail, 0);
        for (var i = tail; i < bounds.Count; i++)
        {
            var leftOut = q < left.Count && left[q] == i;
            q += q < left.Count && (left[q] < 0 ? ~left[q] : left[q]) == i ? 1 : 0;
            if (!leftOut)
            {
                bounds[to++] = bounds[i];
            }
        }

        var any = to < bounds.Count;
        bounds.RemoveRange(to, bounds.Count - to);
        members.Clear();
        recorded.Clear();
        (this.exclusionOther, this.exclusionFormer) = (null, null);
        this.EndWalks();
        return any;
    }

    // SPEC 15.3.6: the exclusion's input for a variable, `members` (a case variable's rows, CaseRows): every whole bound recorded on each
    // member on the side asked, in order, appended to `into`, the members the variable, and the member kept as its "that other" where it has a case
    // variable (CaseMember.Set); those that take no part removed (LeaveOut, their indices in exclusionLeft). The one builder of that input: the
    // candidates (CaseAtoms; CaseStrongest, a slot's lower side) and the check of what the upper one leaves out (LeavesOut) read it, so the check never
    // asks with other members than the candidate (PLAN G2420).
    private void CaseTaking(ReadOnlySpan<CaseMember> members, bool lowers, Koto? body, List<RegionEntry> into)
    {
        var start = into.Count;
        foreach (var member in members)
        {
            var from = into.Count;
            if (lowers)
            {
                into.AddRange(this.Region(member.Member)!.Targets);
            }

            foreach (var bound in lowers ? [] : this.TakenBounds(member.Member))
            {
                into.Add(bound.Entry);
            }

            for (; member.Set >= 0 && from < into.Count; from++)
            {
                this.exclusionRecorded.Add(member.Member);
            }
        }

        foreach (var member in members)
        {
            this.exclusionMembers.Add(member.Member); // The member list opens once each member's bounds are read: existence is asked before the exclusion.
        }

        _ = this.LeaveOut(into, start, start, body, null);
    }

    // Whether the candidate of `origin`, a region variable, in the case whose borrows are `borrows` leaves out one of the whole bounds recorded
    // on it: CaseTaking over the variable whose value the read takes there, its answer for every member kept where the table holds
    // (leftRows), so a variable is read once per case. On the `var` path (ReadsVarPath, RegionValue's gate) that is its case variable, formed
    // as RegionValue's read forms it (OutlivesCycles, CaseSet); any other region's value is fixed or none and no cycle is read through it, so
    // it is its own variable. A region none of whose bounds reads as one without a candidate leaves none out (TakesNoPart's first test, in
    // the region's own body, every member's: a cycle reads through the `var` regions of one body, ReadThrough), so it opens no run.
    private bool LeavesOut(BoundOrigin origin, BorrowPattern borrows)
    {
        var (row, body, some) = (this.Region(origin), this.RegionBody(origin), false);
        for (var i = 0; !some && i < row?.Parents.Count; i++)
        {
            some = this.Giving(this.ReadTarget(row.Parents[i].Origin, body, row.Parents[i].Condition), origin.Body, borrows) is null;
        }

        if (!some)
        {
            return false;
        }

        borrows &= this.PairMask(origin);
        this.KeepTable();
        if (this.TableHolds() && this.leftRows.TryGetValue((origin, borrows), out var known))
        {
            Debug.Assert(this.Recomputes(known, (origin, borrows), static (b, s) => b.LeavesOut(s.origin, s.borrows)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return known;
        }

        var (bounds, start, sets, (members, variables, at)) = (this.valueAtoms, this.valueAtoms.Count, this.caseSets.Count, this.BeginOutlivesRun());
        try
        {
            var (alone, path) = (new CaseMember(origin, borrows, -1), this.ReadsVarPath(origin, row));
            if (path)
            {
                this.OutlivesCycles(origin, body);
            }

            var rows = path ? this.CaseRows(this.CaseSet(origin, this.regionVariables[origin], body, borrows)) : new ReadOnlySpan<CaseMember>(ref alone);
            this.CaseTaking(rows, false, body, bounds);
            var (left, from, p, keep) = (false, start, 0, this.TableHolds() && this.tableAt == at);
            foreach (var member in rows)
            {
                var (to, leaves) = (from + this.TakenBounds(member.Member).Length, false);
                for (; p < this.exclusionLeft.Count && (this.exclusionLeft[p] < 0 ? ~this.exclusionLeft[p] : this.exclusionLeft[p]) < to; p++)
                {
                    leaves |= this.exclusionLeft[p] >= 0;
                }

                if (keep)
                {
                    this.leftRows.TryAdd((member.Member, borrows), leaves);
                }

                (left, from) = (ReferenceEquals(member.Member, origin) ? leaves : left, to);
            }

            return left;
        }
        finally
        {
            bounds.RemoveRange(start, bounds.Count - start);
            this.EndCaseSets(sets, at);
            this.EndOutlivesRun(members, variables, at);
        }
    }

    // SPEC 15.3.6, 15.6.4: the sources that a call's region's value is the meet of, the one list of them for every value reader (SourcesValue,
    // CandidateEntries (the column's fill, which ReadEntries reads through the Floor), step five's CaseValue, Owned's OpensOnOwnAnchor, a nested
    // body's oracle): LocalRegionSources, those that take part, into the row's own list (Taking): one met through a `var` region's row as that
    // region's candidate reads it (InTurn), first; past them (`tail`) every other as the region's own exclusion reads it (LeaveOut); from any
    // other start (an anchor, a `let` region without a candidate: all that its values may hold, 15.8.2) every source. A region that the call gave a
    // variable taking no part (TakesNoPartIn) reaches nothing in every case (15.3.6), so beside any other source it is no bound in any: in a case that no
    // other source is present in, the region has no value, as where the relation were not written, never that region's. Must not: be read for
    // what a value may hold. The span is valid until the next read of the same region, which refills Taking.
    private ReadOnlySpan<RegionEntry> ValueSources(BoundOrigin region)
    {
        var sources = this.LocalRegionSources(region);
        if (sources.Length < 2 || !this.SourcesAreValue(region) || this.Region(region) is not { } row)
        {
            return sources;
        }

        var (taking, tail) = (row.Taking ??= new(), 0);
        taking.Clear();
        foreach (var source in sources)
        {
            if (this.TakesNoPartIn(source.Origin, region.Binder!))
            {
                continue;
            }

            if (this.InTurn(source.Origin, region) is not { } kept)
            {
                taking.Add(source);
            }
            else if (kept)
            {
                taking.Insert(tail++, source);
            }
        }

        if (taking.Count == 0)
        {
            return sources; // Nothing is left out where nothing else remains (the contract above).
        }

        this.exclusionMembers.Add(region);
        return this.LeaveOut(taking, 0, tail, this.RegionBody(region), null) || taking.Count < sources.Length ? CollectionsMarshal.AsSpan(taking) : sources;
    }

    // SPEC 15.3.6 ("a bound that is another variable stays that variable, whose own candidate is read in turn"; that other is "the one in whose
    // candidate the variable would otherwise be a bound"), 15.6.5 ("each region that value names read in turn under its own rules"; PLAN G2090):
    // how the value of `region`, a call's region, reads `source`, one of its sources, where the walk met it through the row of a `var` region
    // (VarRegion: LocalRegionSources follows every taken bound of one, TakenBounds, which takes part in `region`'s candidate, never
    // Candidateless): as that region's candidate does, never by `region`'s own exclusion. Kept (true) where one such region keeps it: it takes
    // part there (TakesPart, the region alone its variable; a meet's operand stays), or the region has no candidate without it (CandidateBeside),
    // so that the value names a region without a candidate, which it stands for; left out (false) where each leaves it out beside a candidate and
    // no other row records it; else (null) `region`'s own exclusion's: one that no `var` region's row records, or that `region` or another row
    // records as well. A `var` region whose taken bounds do not hold it (an own bound that its candidate does not take, R7-M507) is a row the walk
    // did not pass: another row.
    private bool? InTurn(BoundOrigin source, BoundOrigin region)
    {
        var (row, kept, inTurn, other) = (this.Region(source), false, false, false);
        for (var i = 0; i < row?.BelowCount; i++)
        {
            var (bound, condition) = row.Below(i);
            if (!IsLocalRegion(bound))
            {
                continue; // a fixed or finite Origin it is recorded to outlive: a requirement on it, no row the walk reads.
            }

            if (ReferenceEquals(bound, region) || !RegionVariable(bound) || !VarRegion(bound) || !Taken(bound))
            {
                other = true;
                continue;
            }

            inTurn = true;
            kept = kept || i >= row.Targets.Count || this.TakesPart(bound, source) || !this.CandidateBeside(bound, source, condition);
        }

        for (var i = 0; inTurn && !kept && !other && this.LocalRegionBound(region, i) is { } recorded; i++)
        {
            other = HoldsOrigin(recorded.Origin, source);
        }

        return !inTurn ? null : kept ? true : other ? null : false;

        // Whether `source` is, or is an operand of, a bound that `through`'s candidate takes, as the walk reads it (resolved).
        bool Taken(BoundOrigin through)
        {
            foreach (var bound in this.TakenBounds(through))
            {
                if (HoldsOrigin(this.ResolveReceiver(this.CompletedOrigin(bound.Origin)), source))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // Whether `region` has a candidate without `source` where `condition` is: another of the bounds its candidate takes (TakenBounds, R7-M507:
    // an own one only where the ordinary ones give a candidate), present there, is a fixed or finite Origin that takes part (TakesPart). A region
    // there is read in turn and may have none (a `var` region with no value), so it gives no answer here: `source` then stays.
    private bool CandidateBeside(BoundOrigin region, BoundOrigin source, BorrowPattern condition)
    {
        foreach (var taken in this.TakenBounds(region))
        {
            var bound = this.ResolveReceiver(this.CompletedOrigin(taken.Origin));
            if (!ReferenceEquals(bound, source) && bound.Kind != OriginKind.Intersection && !IsLocalRegion(bound) &&
                taken.Condition.PresentIn(condition) && this.TakesPart(region, bound))
            {
                return true;
            }
        }

        return false;
    }

    // CandidateCases' question: whether `region` has a candidate by its ordinary upper bounds in the case (HasCandidateBy).
    private readonly struct UpperCandidate(BoundOrigin region) : ICaseAnswer
    {
        public bool Has(Binding binding, BorrowPattern borrows) => binding.HasCandidateBy(region, false, borrows);
    }

    // BoundAtoms' question: whether the own relation `longer outlives shorter` is an edge of the cycles in the case (OwnEdge).
    private readonly struct OwnEdgeIn(BoundOrigin longer, BoundOrigin shorter) : ICaseAnswer
    {
        public bool Has(Binding binding, BorrowPattern borrows) => binding.OwnEdge(longer, shorter, borrows);
    }

    // A case as a walk reads it: its borrows, the set that "that other" is there (CaseSet), which it does not pass (-1: exclusionMembers), and
    // whether a region that stands counts as reached (MeetsChoices).
    private readonly record struct ReachCase(BorrowPattern Borrows, int Other, bool Stands)
    {
        // The variable whose ends are read below it, in HasCandidateBy's walk: "that other" of a region that stands there (null: the region whose row holds the bound).
        public BoundOrigin? For { get; init; }
    }

    // The existence walk and its facts, set aside while a check reads a spare walk (SetExistenceAside).
    private readonly record struct ExistenceAside(ReachWalk Walk, List<(int Node, BoundOrigin Atom, BoundOrigin At, BorrowPattern Borrows)> Standing, int Asked, bool Waits, int Visits, int WalkVisits);

    // SPEC 15.3.6, 15.6.5: what is reached over the rows, as a least fixed point: a node is reached once `Need` of the nodes it waits for are, so
    // one that waits for itself alone never is. A region's node needs one bound, a meet's the choice of every operand that does not give itself, and one
    // reached. Reaching is passed on once per edge, so a walk is linear in the regions and relations it meets.
    private sealed class ReachWalk
    {
        private readonly Dictionary<(BoundOrigin Origin, bool Below, ReachCase At), int> regions = new();
        private readonly List<(int Need, bool Reached, int Waits)> nodes = new(); // Waits: the first of its edges, by `Next`, -1 none.
        private readonly List<(int To, int Next)> edges = new();
        private readonly Queue<(int Node, (BoundOrigin Origin, bool Below, ReachCase At) Met)> open = new();
        private readonly Stack<int> passing = new();

        // The binders of the relations and positions met, present in their case or not: a walk of a case with no other of them a borrow reads the same.
        internal BorrowPattern Binders { get; set; }

        internal bool Stood { get; set; } // Whether a region that stands was met.

        internal bool Reached(int node) => this.nodes[node].Reached;

        // Whether `origin` was met in the case.
        internal bool Holds(BoundOrigin origin, ReachCase at)
            => this.regions.ContainsKey((origin, false, at)) || this.regions.ContainsKey((origin, true, at));

        internal int Add(int need)
        {
            this.nodes.Add((need, false, -1));
            return this.nodes.Count - 1;
        }

        // The node of a met region, open until it is read (Next).
        internal int Region(BoundOrigin origin, bool below, ReachCase at)
        {
            var key = (origin, below, at);
            if (!this.regions.TryGetValue(key, out var node))
            {
                this.regions.Add(key, node = this.Add(1));
                this.open.Enqueue((node, key));
            }

            return node;
        }

        internal bool Next(out int node, out (BoundOrigin Origin, bool Below, ReachCase At) met)
        {
            var any = this.open.TryDequeue(out var next);
            (node, met) = next;
            return any;
        }

        // `to` waits for `node`.
        internal void Wait(int node, int to)
        {
            if (this.nodes[node].Reached)
            {
                this.Reach(to);
                return;
            }

            this.edges.Add((to, this.nodes[node].Waits));
            this.nodes[node] = this.nodes[node] with { Waits = this.edges.Count - 1 };
        }

        // One of those that `to` needs is reached.
        internal void Reach(int to)
        {
            Take(to);
            while (this.passing.TryPop(out var node))
            {
                for (var e = this.nodes[node].Waits; e >= 0; e = this.edges[e].Next)
                {
                    Take(this.edges[e].To);
                }
            }

            void Take(int node)
            {
                var (need, reached, waits) = this.nodes[node];
                this.nodes[node] = (need - 1, reached || need <= 1, waits);
                if (!reached && need <= 1)
                {
                    this.passing.Push(node);
                }
            }
        }

        internal void Clear()
        {
            (this.Binders, this.Stood) = (BorrowPattern.None, false);
            this.regions.Clear();
            this.nodes.Clear();
            this.edges.Clear();
            this.open.Clear();
        }
    }
}
