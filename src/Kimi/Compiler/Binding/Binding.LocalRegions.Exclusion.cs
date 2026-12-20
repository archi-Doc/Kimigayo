// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The exclusion of SPEC 15.3.6: "A variable of that declaration, the local's or one that its initializer or Subject forms, is no bound in the
// candidate of another variable of that declaration or of an earlier one when ... its own bounds ... reach nothing, or only regions of
// `let` locals without a candidate" (PLAN G2267).
// - Responsibility: the one answer to whether a whole bound of a variable takes no part in that variable's candidate (TakesNoPart), and each
//   former's use of it over the variable's upper bounds: the meet of two (CandidateMeet: a call's Origins, a construction's slots, an Origin
//   an initializer omits, a join's covariant Origins, NamesCandidateless) and a region's bounds (LeaveOut: a case variable's whole bounds,
//   CaseTaking, the one builder of that input, which the candidate (CaseAtoms) and the check of what it leaves out (LeavesOut) both read;
//   a call's region read by its sources, ValueSources, a source met through a `var` region's row read in turn by that region's candidate,
//   InTurn), and over its lower ones, the regions that stand and the meets of them (EndsIn).
// - Inputs: the region graph's recorded rows (Binding.LocalRegions.cs), a call's region's answer (CallRegionComplete, PLAN G2334: its value,
//   no candidate, none yet), the declaration that forms the bound (FormingPart) and the one that the variable belongs to (DeclarationOf);
//   for the check, the case variable that a region's read takes at a case (LocalRegions' outlives run: OutlivesCycles, CaseSet, CaseRows).
// - Outputs: the bounds that take part; whether a region's reading in a case may leave one out (ReadsShorter), a function of its rows, kept
//   per member and case where the table holds (RegionTable's leftRows).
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
    private Koto? exclusionFormer; // LeaveOut's former, which LeadsOn's walk asks TakesNoPart with.
    private BoundOrigin? exclusionOther; // "That other" of the bound asked: the member it is recorded on (exclusionRecorded); null: exclusionMembers in every case.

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
        var part = SlotRegion(origin) ? DeclarationOf(DeclaringPart(origin.Binder!)) : DeclarationOf(origin.Binder);
        while (part is not null && VarDeclaration(part))
        {
            part = SlotRegion(origin) ? null : DeclarationOf(part.Parent);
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

    // SPEC 14.9.2 step 2, 15.3.6: whether one of `types`, a join's sources, names an Origin of the body being bound without a candidate.
    private bool NamesCandidateless(List<BoundType> types)
    {
        for (var i = 0; this.formingBody.IsBody && i < types.Count; i++)
        {
            foreach (var origin in types[i].CarriesOrigin ? this.SummaryOf(types[i]).Nodes : [])
            {
                if (this.Candidateless(origin, this.formingBody))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 15.3.6: the meet of a variable's upper bounds read so far, `candidate`, and one more whole bound `bound`, for a variable formed at
    // `former` in the body being bound: one that takes no part is left out beside one that does. The order of the bounds does not matter: the
    // candidate read so far takes no part exactly where none of its bounds does.
    private BoundOrigin CandidateMeet(BoundOrigin candidate, BoundOrigin bound, Koto former)
    {
        var (first, second) = (this.TakesNoPart(candidate, former, this.formingBody), this.TakesNoPart(bound, former, this.formingBody));
        return first == second ? this.Meet(candidate, bound) : first ? bound : candidate;
    }

    // SPEC 15.3.6, 15.6.5: whether `origin`, or every operand of it, is an inferred region of `body` without a candidate: the Origin of a shared
    // Borrow of a raw Place, which has "no upper bound of its own", a `let` local's region whose declaration fixed none, or a call's region
    // that has none by G2334's answer (CallRegionComplete: complete with no published value, open or fixed at its call, PLAN G2369). A call's
    // region with none yet takes the safe answer, undecided: it has a candidate (F's ruling R4). A `let` region whose close waits for its
    // body (RegionFixing.Pending; O-799 (P)) has none where the bounds recorded on it, followed without passing the asker's members, reach
    // nothing (ReachesNothing). They are its declaration's bounds alone: a later use's, which 15.3.6 follows too where the asker is of an
    // earlier declaration, is recorded only after the close (RecordAfterClose), so a region that only a later use bounds takes no part. This
    // answer is the exclusion's alone, never Stands': a walk asks Stands of what it meets, and this one starts a walk.
    private bool Candidateless(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; origin.Kind == OriginKind.Intersection && i < origin.Operands.Count; i++)
        {
            if (!this.Candidateless(origin.Operands[i], body))
            {
                return false;
            }
        }

        return origin.Kind == OriginKind.Intersection || this.Stands(origin, body) || (RegionIn(origin, body) &&
            ((this.Region(origin) is { FixedBy: RegionFixing.Pending } && this.ReachesNothing(origin, body)) ||
                (origin.IsOpenStandIn && this.RecordedFailure(origin.Binder!) == BindingFailure.None && this.CallRegionComplete(origin) &&
                    this.Region(origin) is not { Published.IsEmpty: false })));
    }

    // SPEC 15.3.6: whether `bound`, one whole bound of a variable formed at `former` in `body`, takes no part in that variable's candidate:
    // each of its atoms (1) has no candidate (Candidateless), (2) is formed by a `let` declaration (FormingPart; RawPart: a `var` one that is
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

        // SPEC 15.8.2: an Origin without a candidate that an anonymous function's body forms "gives the published Origin no bound".
        var function = former is FunctionKoto { IsAnonymous: true };
        if (bound.Kind == OriginKind.Intersection || !this.Candidateless(bound, body) || (function ? former : this.RawPart(bound) ?? FormingPart(bound)) is not { } part)
        {
            return bound.Kind == OriginKind.Intersection;
        }

        var declaration = function ? former : DeclarationOf(former);
        return ReferenceEquals(declaration, part) ||
            ((declaration is null ? former.Span.Start < part.Span.End : declaration.Span.Start < part.Span.Start) && this.ReachesNothing(bound, body));
    }

    // SPEC 15.3.6: whether `bound`, one recorded on `region`, takes part in the region's candidate, the region alone its variable: the outlives
    // cycles' `always` (VisitOutlives), as a bound that takes no part bounds the variable in no case. It asks TakesNoPart per atom, for the
    // region alone, during an open cycle visit, where CaseTaking asks of whole bounds, that other a case variable in each case; where the two
    // differ, a bound read as taking part only withholds `always`'s lower bounds: a valid program lost at worst.
    private bool TakesPart(BoundOrigin region, BoundOrigin bound)
    {
        Debug.Assert(this.exclusionMembers.Count == 0 && this.exclusionOther is null, "TakesPart clears the shared member list: no other exclusion query is open (the contract's storage rule).");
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
            this.Expand(walk, question, (start, false, at), true, body);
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
        this.MeetsChoices(this.exclusionBelow, question, meet, new(borrows, -1, false), body);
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
    // Bounded, else its lower ones). Below: met below a region read by its lower bounds, which "are instead" the ends that the body's relations
    // lead to through the inner nodes of a chain, so it is read by its lower ones in turn, never by its own row. An upper bound that is a meet
    // is each of its operands; a lower one is one bound, "once for each choice of its operands", and "a meet with an operand that has no choice
    // gives none" (MeetsChoices). For LeadsOn's walk a choice that only stands counts too, where the meet is no bound that the open member
    // list's variable leaves out (TakesNoPart); there a region that stands is met by its own row as an operand alone, and read as a start.
    private void Expand(ReachWalk walk, int node, (BoundOrigin Origin, bool Below, ReachCase At) met, bool start, ExecutableBody body)
    {
        var (row, owner) = (this.Region(met.Origin), this.RegionBody(met.Origin));
        this.OriginProofMetrics?.CandidateStep();
        if (row is null)
        {
            return;
        }

        start |= !met.Below && this.Stands(met.Origin, body);
        var lowers = start || met.Below || (row.Row.At(met.At.Borrows) is var position && (position == OriginVariance.Contravariant ||
            (position != OriginVariance.Covariant && (row.Row != default || RegionVariable(met.Origin)) && !this.Bounded(met.Origin, body, met.At.Borrows))));
        for (var i = start || !lowers ? 0 : row.Parents.Count; i < row.Parents.Count + (lowers ? row.BelowCount : 0); i++)
        {
            var upper = i < row.Parents.Count;
            var (bound, condition) = upper ? (row.Parents[i].Origin, row.Parents[i].Condition) : (row.Below(i - row.Parents.Count).Origin, row.Below(i - row.Parents.Count).Condition);
            if (!condition.PresentIn(met.At.Borrows))
            {
                continue;
            }

            var read = this.ReadTarget(bound, owner, met.At.Borrows);
            if (read.Kind != OriginKind.Intersection)
            {
                this.Meets(walk, node, read, !upper && !start, met.At, body);
            }
            else if (!upper)
            {
                var counts = ReferenceEquals(walk, this.exclusionBelow) && !this.TakesNoPart(read, this.exclusionFormer!, body);
                this.MeetsChoices(walk, node, read, counts ? met.At with { Stands = true } : met.At, body);
            }

            for (var k = 0; upper && k < read.Operands.Count; k++)
            {
                this.Meets(walk, node, read.Operands[k], false, met.At, body);
            }
        }
    }

    // SPEC 15.3.6, 15.6.5: `meet`, a lower bound met by `node` of `walk` in the case `at`: reached where each operand has a choice and one is
    // reached, by its chains below or by its own row. An operand that stands, or is none in the case (AtNoPosition), needs nothing reached. By rows
    // alone a candidate that only stands is not decided (15.3.6's order and its own exclusion form it), so LeadsToOrigin's walks count an operand with
    // no other choice as without one; LeadsOn's counts it as one that has ("also gives that candidate as a choice"), and reads each operand that
    // stands by all its bounds there, as LeadsToOrigin reads a start: it may only keep a bound, a valid program lost at worst.
    private void MeetsChoices(ReachWalk walk, int node, BoundOrigin meet, ReachCase at, ExecutableBody body)
    {
        var (need, keeps) = (1, ReferenceEquals(walk, this.exclusionBelow));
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
            this.Meets(walk, one, operand, false, at, body);
            this.Meets(walk, one, operand, true, at, body);
            if (!GivesItself(operand))
            {
                var (choice, has) = (walk.Add(1), at with { Stands = keeps });
                this.Meets(walk, choice, operand, false, has, body);
                this.Meets(walk, choice, operand, true, has, body);
                walk.Wait(choice, each);
            }
            else if (keeps)
            {
                walk.Wait(walk.Region(operand, false, at), one);
            }
        }

        // Whether `operand` needs nothing reached: it stands, so it is a choice itself, or is no operand in the case.
        bool GivesItself(BoundOrigin operand) => this.Stands(operand, body) || this.AtNoPosition(operand, at.Borrows);
    }

    // What `atom`, met in the case by `node` of `walk`, below a region read by its lower bounds (`below`) or to be read by its own row, is to it
    // (NodeOf): an end reaches it, and a region that stands where one counts (ReachCase.Stands) or, below in LeadsOn's walk, where the open member
    // list's variable does not leave it out (TakesNoPart: one declared before that variable, "gives itself as a choice", which stays a bound);
    // else that one ends the way by its own row, and below leads on as an inner node (15.6.5); an inner node
    // leads on, "that other" and the starts that the walk does not pass apart; one that rests on a failure is none, so the failure's
    // record stands alone (23.1.2). A `var` region whose body still gives it bounds counts as reached: not all of them are known.
    private void Meets(ReachWalk walk, int node, BoundOrigin atom, bool below, ReachCase at, ExecutableBody body)
    {
        var (kind, stands) = (this.NodeOf(atom, body), this.Stands(atom, body));
        var choice = stands && (at.Stands || (below && ReferenceEquals(walk, this.exclusionBelow) && !this.TakesNoPart(atom, this.exclusionFormer!, body)));
        if (kind == RelationNode.None || (stands && !below && !choice) ||
            (at.Other < 0 ? this.exclusionMembers.Contains(atom) : this.caseMembers.GetValueOrDefault((atom, at.Borrows), -1) == at.Other) ||
            (ReferenceEquals(walk, this.exclusionOwn) && this.exclusionStarts.Contains(atom)))
        {
            return;
        }

        if (choice || (!stands && (kind & RelationNode.End) != 0 && !((kind & RelationNode.Inner) != 0 && this.FixedAtCall(atom))) ||
            (RegionVariable(atom) && !this.RegionBounded(atom) && !this.Waiting(atom)))
        {
            walk.Reach(node);
            return;
        }

        walk.Wait(walk.Region(atom, below, at), node);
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

        var (work, above, cycle, bounded) = (this.exclusionCycleWork, this.exclusionAbove, this.exclusionCycle, false);
        Debug.Assert(work.Count == 0 && above.Count == 0 && cycle.Count == 0, "Bounded's storage is free: no Bounded nests in another.");
        try
        {
            Walk(region, true, above);
            Walk(region, false, cycle);
            foreach (var member in cycle)
            {
                foreach (var parent in this.Region(member)!.Parents)
                {
                    bounded |= parent.Condition.PresentIn(borrows) && Leaves(parent.Origin);
                }
            }

            foreach (var member in cycle)
            {
                this.exclusionBounded[(member, borrows)] = bounded;
            }

            return bounded;
        }
        finally
        {
            work.Clear();
            above.Clear();
            cycle.Clear();
        }

        // The regions of `body` with a row that `region` leads to over the bounds present in the case: upward over upper bounds (into `into`),
        // a meet's operands, which lie above it as BoundAtoms reads them; else downward over lower ones among those upward, a meet one bound,
        // never split (SPEC 15.3.6: "A meet on the right is never split"), so no member. A published `let` region is its value, no member.
        void Walk(BoundOrigin start, bool up, HashSet<BoundOrigin> into)
        {
            into.Add(start);
            work.Clear();
            work.Add(start);
            for (var w = 0; w < work.Count; w++)
            {
                this.OriginProofMetrics?.CandidateStep();
                var row = this.Region(work[w])!;
                for (var i = 0; i < (up ? row.Parents.Count : row.Targets.Count); i++)
                {
                    var (bound, condition) = up ? (row.Parents[i].Origin, row.Parents[i].Condition) : (row.Targets[i].Origin, row.Targets[i].Condition);
                    var split = up && bound.Kind == OriginKind.Intersection;
                    for (var k = 0; condition.PresentIn(borrows) && k < (split ? bound.Operands.Count : 1); k++)
                    {
                        var next = split ? bound.Operands[k] : bound;
                        if (next.Kind == OriginKind.Inference && FollowedIn(next, body) && this.Region(next) is { Published.IsEmpty: true } &&
                            !this.Stands(next, body) && (up || above.Contains(next)) && into.Add(next))
                        {
                            work.Add(next);
                        }
                    }
                }
            }
        }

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

    // SPEC 15.3.6: removes from `bounds`, past `tail`, the whole bounds of the variable whose members are exclusionMembers (a region, or the
    // members of a case variable), each present under its Condition and read in `body` (ReadTarget), that take no part in its candidate;
    // false where none does. The variable's bounds are those past `start`, which `tail` is or follows (EndsIn: its ends, those that stand past
    // `tail`). Left out: each that takes no part for the earliest declared member ("variables solved as one take the earliest declaration
    // among them"; a meet takes part where one operand does, of which the others stay operands), its bounds followed without passing the member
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
            if (this.TakesNoPart(read, former, first.Body) && !(ends is { } at && read.Kind == OriginKind.Intersection && this.LeadsOn(read, first.Body, at)))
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
                (p, stays) = (isLeft ? p + 1 : p, !isLeft && !members.Contains(bounds[i].Origin) && bounds[i].Condition.PresentIn(bounds[left[l]].Condition));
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
    // member, in order, appended to `into`, the members the variable, and the member kept as its "that other" where it has a case variable
    // (CaseMember.Set); those that take no part removed (LeaveOut, their indices in exclusionLeft). The one builder of that input: the
    // candidate (CaseAtoms) and the check of what it leaves out (LeavesOut) both read it, so the check never asks with other members than the
    // candidate (PLAN G2420).
    private void CaseTaking(ReadOnlySpan<CaseMember> members, Koto? body, List<RegionEntry> into)
    {
        var start = into.Count;
        foreach (var member in members)
        {
            for (var i = 0; this.Region(member.Member) is { } row && i < row.Parents.Count; i++)
            {
                into.Add(new(row.Parents[i].Origin, row.Parents[i].Condition));
                if (member.Set >= 0)
                {
                    this.exclusionRecorded.Add(member.Member);
                }
            }

            this.exclusionMembers.Add(member.Member);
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
            some = this.Candidateless(this.ReadTarget(row.Parents[i].Origin, body, row.Parents[i].Condition), origin.Body);
        }

        if (!some)
        {
            return false;
        }

        borrows &= this.EveryBorrow(origin.Binder!);
        this.KeepTable();
        if (this.TableHolds() && this.leftRows.TryGetValue((origin, borrows), out var known))
        {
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
            this.CaseTaking(rows, body, bounds);
            var (left, from, p, keep) = (false, start, 0, this.TableHolds() && this.tableAt == at);
            foreach (var member in rows)
            {
                var (to, leaves) = (from + (this.Region(member.Member)?.Parents.Count ?? 0), false);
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
    // ReadEntries, CandidateEntries, step five's CaseValue, Owned's OpensOnOwnAnchor, a nested body's oracle): LocalRegionSources, those that
    // take part, into the row's own list (Taking): one met through a `var` region's row as that region's candidate reads it (InTurn), first;
    // past them (`tail`) every other as the region's own exclusion reads it (LeaveOut); from any other start (an anchor, a `let` region without
    // a candidate: all that its values may hold, 15.8.2) every source. Must not: be read for what a value may hold. The span is valid until the
    // next read of the same region, which refills Taking.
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
    // how the value of `region`, a call's region, reads `source`, one of its sources, where the walk met it through the whole row of a `var`
    // region (VarRegion: LocalRegionSources follows every bound of one, which takes part in `region`'s candidate, never Candidateless): as that
    // region's candidate does, never by `region`'s own exclusion. Kept (true) where one such region keeps it: it takes part there (TakesPart, the
    // region alone its variable; a meet's operand stays), or the region has no candidate without it (CandidateBeside), so that the value names
    // a region without a candidate, which it stands for; left out (false) where each leaves it out beside a candidate and no other row records
    // it; else (null) `region`'s own exclusion's: one that no `var` region's row records, or that `region` or another row records as well.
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

            if (ReferenceEquals(bound, region) || !RegionVariable(bound) || !VarRegion(bound))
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
    }

    // Whether `region` has a candidate without `source` where `condition` is: another bound recorded on it and present there is a fixed or
    // finite Origin that takes part (TakesPart). A region there is read in turn and may have none (a `var` region with no value), so it gives
    // no answer here: `source` then stays.
    private bool CandidateBeside(BoundOrigin region, BoundOrigin source, BorrowPattern condition)
    {
        for (var i = 0; this.LocalRegionBound(region, i) is { } bound; i++)
        {
            if (!ReferenceEquals(bound.Origin, source) && bound.Origin.Kind != OriginKind.Intersection && !IsLocalRegion(bound.Origin) &&
                bound.Condition.PresentIn(condition) && this.TakesPart(region, bound.Origin))
            {
                return true;
            }
        }

        return false;
    }

    // A case as a walk reads it: its borrows, the set that "that other" is there (CaseSet), which it does not pass (-1: exclusionMembers), and
    // whether a region that stands counts as reached (MeetsChoices).
    private readonly record struct ReachCase(BorrowPattern Borrows, int Other, bool Stands);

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
            this.regions.Clear();
            this.nodes.Clear();
            this.edges.Clear();
            this.open.Clear();
        }
    }
}
