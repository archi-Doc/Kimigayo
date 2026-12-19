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
//   a call's region read by its sources, ValueSources), and over its lower ones, the regions that stand (EndsIn).
// - Inputs: the region graph's recorded rows (Binding.LocalRegions.cs), a call's region's answer (CallRegionComplete, PLAN G2334: its value,
//   no candidate, none yet), the declaration that forms the bound (FormingPart) and the one that the variable belongs to (DeclarationOf);
//   for the check, the case variable that a region's read takes at a case (LocalRegions' outlives run: OutlivesCycles, CaseSet, CaseRows).
// - Outputs: the bounds that take part; whether a region's reading in a case may leave one out (ReadsShorter), a function of its rows, kept
//   per member and case where the table holds (RegionTable's leftRows).
// - Invariants: rows alone are read, never a candidate and never a proof, so no answer depends on the order of reading; a query reads them in
//   each admitted Semantics case apart (ReachesNothing), each region met by its own row there (LeadsToOrigin, Bounded), one read by its lower
//   bounds by the ends below it, as its candidate is formed (SPEC 15.3.6's "instead"). Nothing is left out
//   where nothing else remains: the variable is then that region, which has no candidate either (SPEC 15.6.5: "A region that the declaration
//   makes equal to another inferred region remains that region"); a `var` region alone, whose declaration makes it equal to none, may be left
//   with no bound, so no candidate. What is left out is checked against the candidate as every other bound is, by its own row: where the
//   variable is fixed as the candidate the row's shorter end is that; where it stays a node of the body's chains, A5 relates the row's longer
//   end to it (ReadsShorter; SPEC 15.6.5), asking with the input the candidate read (CaseTaking over the region's case variable in A5's
//   case; PLAN G2420). The storage below is reused: no query of the component nests in another; what a walk keeps for the
//   next (exclusionDone, exclusionBounded) lives as long as the open member list, or the one query without one.
// - Prohibitions: no bound is left out where the value may be held (LocalRegionSources, RegionContains, Loans: all sources).
public sealed partial class Binding
{
    private readonly List<(BoundOrigin Origin, bool Below)> exclusionWork = new(); // LeadsToOrigin's walk, its starts first; Below: met below a region read by its lower bounds.
    private readonly HashSet<(BoundOrigin, bool)> exclusionSeen = new(); // LeadsToOrigin's visited Origins, each with Below.
    private readonly List<BoundOrigin> exclusionMembers = new(); // LeaveOut's variable, whose members a walk does not pass (PassedIn).
    private readonly List<int> exclusionLeft = new(); // LeaveOut's bounds that take no part, by index (complemented: kept), until the next LeaveOut.
    private readonly HashSet<(BoundOrigin, bool, BorrowPattern)> exclusionDone = new(); // The open member list's regions whose walk reached nothing, with Below, per case.
    private readonly Dictionary<(BoundOrigin, BorrowPattern), bool> exclusionBounded = new(); // Bounded's answers per cycle member and case, kept as exclusionDone.
    private readonly List<BoundOrigin> exclusionCycleWork = new(); // Bounded's walks over a met region's cycle in a case.
    private readonly HashSet<BoundOrigin> exclusionAbove = new(ReferenceEqualityComparer.Instance); // Bounded: what the region's upper bounds reach.
    private readonly HashSet<BoundOrigin> exclusionCycle = new(ReferenceEqualityComparer.Instance); // Bounded: the region's cycle in the case.
    private int exclusionAsked = -1; // The case set that CaseTaking hands as LeaveOut's variable; -1: exclusionMembers are it in every case.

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
    // region with none yet takes the safe answer, undecided: it has a candidate (F's ruling R4).
    private bool Candidateless(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; origin.Kind == OriginKind.Intersection && i < origin.Operands.Count; i++)
        {
            if (!this.Candidateless(origin.Operands[i], body))
            {
                return false;
            }
        }

        return origin.Kind == OriginKind.Intersection || this.Stands(origin, body) ||
            (origin.IsOpenStandIn && RegionIn(origin, body) && this.RecordedFailure(origin.Binder!) == BindingFailure.None && this.CallRegionComplete(origin) &&
                this.Region(origin) is not { Published.IsEmpty: false });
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
    // region alone, during an open cycle visit, where CaseTaking asks for a case variable's earliest member on whole bounds; where the two
    // differ, a bound read as taking part only withholds `always`'s lower bounds: a valid program lost at worst.
    private bool TakesPart(BoundOrigin region, BoundOrigin bound)
    {
        Debug.Assert(this.exclusionMembers.Count == 0, "TakesPart clears the shared member list: no other exclusion query is open (the contract's storage rule).");
        this.exclusionMembers.Add(region);
        var part = !this.TakesNoPart(bound, DeclaringPart(region.Binder!) ?? region.Binder!, region.Body);
        this.exclusionMembers.Clear();
        this.exclusionDone.Clear();
        this.exclusionBounded.Clear();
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
        var (starts, row, cases, reached) = (this.exclusionWork, this.Region(origin), BorrowPattern.None, false);
        starts.Clear();
        if (SlotRegion(origin))
        {
            starts.Add((origin, false));
        }

        for (var i = 0; i < row?.BelowCount; i++)
        {
            var slot = row.Below(i).Origin;
            foreach (var entry in SlotRegion(slot) && this.Region(slot) is { } fixing ? fixing.Published : [])
            {
                if (ReferenceEquals(entry.Origin, origin) || entry.Origin.Operands.Contains(origin))
                {
                    starts.Add((origin, false));
                    starts.Add((slot, false));
                    starts.Add((entry.Origin, false));
                }
            }
        }

        if (starts.Count == 0)
        {
            return true;
        }

        var (count, every) = (starts.Count, this.VaryingBinders(Definition(origin.Binder!)) ?? BorrowPattern.None);
        do
        {
            reached = this.LeadsToOrigin(body, cases);
            starts.RemoveRange(count, starts.Count - count);
        }
        while (!reached && !(cases = cases.Next(every)).IsNone);

        if (this.exclusionMembers.Count == 0)
        {
            this.exclusionBounded.Clear(); // without a member list Bounded's answers are this query's: the rows may grow between queries
        }

        return !reached;
    }

    // SPEC 15.3.6 ("followed without passing that other or the variable itself"; "at each variable reached, only the bounds of the variable's own
    // row"): whether the bounds present in the case whose borrows are `borrows` of the starts in exclusionWork, variables of `body` without a
    // candidate, lead there to a fixed or finite Origin or `static`: all of a start's, its lower ones and later uses' too; then each region met
    // by its own row there (RegionRow.At: a covariant one its upper bounds, a contravariant one its lower ones, an invariant or unplaced one
    // its upper bounds where Bounded, else its lower ones), each bound read in the case, a region with a published value there as that value.
    // A region read by its lower bounds, a start's not, is read by the ends the body's relations lead to below it through the inner nodes of a
    // chain ("instead"): each region met below it (Below) by its lower ones in turn, never again by its own row. A meet there is one end: an
    // operand gives its candidate as a choice (15.6.5), so it is read by its own row too, as the region's own candidate reads it (Choices).
    // An Origin without a candidate ends the way, and so does one that rests on a failure (Rests), whose record stands alone (23.1.2); a `var`
    // region whose body still gives it bounds counts as reached; a member of the asking variable in that case (PassedIn) is not passed. A walk
    // that ends with nothing reached keeps what it met, with its case, for each later walk in that case with the same member list
    // (exclusionDone), which ends there: from each of those every way present there was followed to nothing or to a member, and a later walk
    // follows no more (its own starts it does not pass); so the member list's walks are linear in the regions they meet together, per case.
    private bool LeadsToOrigin(ExecutableBody body, BorrowPattern borrows)
    {
        var (work, seen) = (this.exclusionWork, this.exclusionSeen);
        var (count, owner) = (work.Count, this.RegionBody(work[0].Origin));
        seen.Clear();
        this.PassedIn(borrows);
        for (var i = 0; i < count; i++)
        {
            seen.Add((work[i].Origin, false));
            seen.Add((work[i].Origin, true));
        }

        for (var w = 0; w < work.Count; w++)
        {
            var ((at, below), row) = (work[w], this.Region(work[w].Origin));
            this.OriginProofMetrics?.CandidateStep();
            if (row is null)
            {
                continue;
            }

            var lowers = w < count || below || (row.Row.At(borrows) is var position && (position == OriginVariance.Contravariant ||
                (position != OriginVariance.Covariant && (row.Row != default || RegionVariable(at)) && !this.Bounded(at, body, borrows))));
            for (var i = w < count || !lowers ? 0 : row.Parents.Count; i < row.Parents.Count + (lowers ? row.BelowCount : 0); i++)
            {
                var (bound, condition) = i < row.Parents.Count ? (row.Parents[i].Origin, row.Parents[i].Condition) : (row.Below(i - row.Parents.Count).Origin, row.Below(i - row.Parents.Count).Condition);
                if (!condition.PresentIn(borrows))
                {
                    continue;
                }

                var (read, end) = (this.ReadTarget(bound, owner, borrows), w >= count && lowers);
                var meet = read.Kind == OriginKind.Intersection;
                for (var k = 0; k < (meet ? read.Operands.Count : 1); k++)
                {
                    var atom = meet ? read.Operands[k] : read;
                    if ((end && Reaches(atom, true)) || ((meet || !end) && Reaches(atom, false)))
                    {
                        return true;
                    }
                }
            }
        }

        for (var w = 0; this.exclusionMembers.Count != 0 && w < work.Count; w++)
        {
            this.exclusionDone.Add((work[w].Origin, work[w].Below, borrows));
        }

        return false;

        // Whether `atom`, met as an inner node below a region read by its lower bounds (`under`) or to be read by its own row, is reached; a region
        // that the way goes on through joins the walk.
        bool Reaches(BoundOrigin atom, bool under)
        {
            if (!seen.Add((atom, under)) || this.Rests(atom) || this.exclusionDone.Contains((atom, under, borrows)) || this.Stands(atom, body))
            {
                return false;
            }

            if (atom.Kind == OriginKind.Anchor || !FollowedIn(atom, body) || (RegionVariable(atom) && !this.RegionBounded(atom) && !this.Waiting(atom)))
            {
                return true;
            }

            work.Add((atom, under));
            return false;
        }
    }

    // SPEC 15.3.6 ("followed without passing that other"): that other in the case whose borrows are `borrows`, which a walk there does not pass
    // (exclusionSeen): where the asker hands a case variable (CaseTaking), the one that its earliest member, whose declaration the variable
    // takes ("variables solved as one take the earliest declaration among them"), is in that case; else the open member list in every case.
    private void PassedIn(BorrowPattern borrows)
    {
        if (this.exclusionAsked >= 0)
        {
            var first = this.EarliestMember();
            foreach (var member in this.CaseRows(this.CaseSet(first, this.regionVariables[first], this.RegionBody(first), borrows)))
            {
                this.exclusionSeen.Add((member.Member, false));
                this.exclusionSeen.Add((member.Member, true));
            }

            return;
        }

        foreach (var member in this.exclusionMembers)
        {
            this.exclusionSeen.Add((member, false));
            this.exclusionSeen.Add((member, true));
        }
    }

    // The earliest declared member of the open member list.
    private BoundOrigin EarliestMember()
    {
        var first = this.exclusionMembers[0];
        foreach (var member in this.exclusionMembers)
        {
            first = member.Binder!.Span.Start < first.Binder!.Span.Start ? member : first;
        }

        return first;
    }

    // SPEC 15.3.6 ("an invariant one without a proven equality uses its upper bounds for the covariant candidate, else its lower bounds"; a
    // bound naming the variable itself is none): ReadsLowerBounds' `bounded` for `region`, a region of `body` met by LeadsToOrigin, in the
    // case whose borrows are `borrows`, over the rows alone: whether a member of its cycle there (the regions its upper bounds present there
    // lead to that lead back to it) has an upper bound there that names none of the cycle. One answer per cycle and case, which each member
    // keeps (exclusionBounded) while exclusionDone's entries live.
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
                    bounded |= parent.Condition.PresentIn(borrows) && !Names(parent.Origin);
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
                            (up || above.Contains(next)) && into.Add(next))
                        {
                            work.Add(next);
                        }
                    }
                }
            }
        }

        // Whether `bound`, or an operand of it, is a member of the cycle (SetNamed's reading).
        bool Names(BoundOrigin bound)
        {
            for (var k = 0; k < (bound.Kind == OriginKind.Intersection ? bound.Operands.Count : 1); k++)
            {
                if (this.exclusionCycle.Contains(bound.Kind == OriginKind.Intersection ? bound.Operands[k] : bound))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6: removes from `bounds`, past `tail`, the whole bounds of the variable whose members are exclusionMembers (a region, or the
    // members of a case variable), each present under its Condition and read in `body` (RegionValueIn), that take no part in its candidate;
    // false where none does. The variable's bounds are those past `start`, which `tail` is or follows (EndsIn: its ends, those that stand past
    // `tail`). Left out: each that takes no part for the earliest declared member ("variables solved as one take the earliest declaration
    // among them"; a meet takes part where one operand does, of which the others stay operands), where another of its bounds stays in each
    // of its cases, or the variable is a `var` region (the contract above). The members are cleared, and what their walks met.
    private bool LeaveOut(List<RegionEntry> bounds, int start, int tail, Koto? body)
    {
        var (members, left, first, vars) = (this.exclusionMembers, this.exclusionLeft, this.EarliestMember(), true);
        Debug.Assert(this.exclusionDone.Count == 0 && this.exclusionBounded.Count == 0, "No member list nests in another (the storage rule).");
        foreach (var member in members)
        {
            vars &= VarRegion(member);
        }

        left.Clear();
        var former = DeclaringPart(first.Binder!) ?? first.Binder!;
        for (var i = tail; i < bounds.Count; i++)
        {
            if (this.TakesNoPart(this.ReadTarget(bounds[i].Origin, body, bounds[i].Condition), former, first.Body))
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
        this.exclusionAsked = -1;
        this.exclusionDone.Clear();
        this.exclusionBounded.Clear();
        return any;
    }

    // SPEC 15.3.6: the exclusion's input for a variable, `members` (a case variable's rows, CaseRows): every whole bound recorded on each
    // member, in order, appended to `into`, the members the variable; those that take no part removed (LeaveOut, their indices in
    // exclusionLeft). The one builder of that input: the candidate (CaseAtoms) and the check of what it leaves out (LeavesOut) both read it,
    // so the check never asks with other members than the candidate (PLAN G2420).
    private void CaseTaking(ReadOnlySpan<CaseMember> members, Koto? body, List<RegionEntry> into)
    {
        var start = into.Count;
        foreach (var member in members)
        {
            for (var i = 0; this.Region(member.Member) is { } row && i < row.Parents.Count; i++)
            {
                into.Add(new(row.Parents[i].Origin, row.Parents[i].Condition));
            }

            this.exclusionMembers.Add(member.Member);
        }

        this.exclusionAsked = members[0].Set;
        _ = this.LeaveOut(into, start, start, body);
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
    // ReadEntries, CandidateEntries, step five's CaseValue, Owned's OpensOnOwnAnchor): LocalRegionSources, those that take part (LeaveOut, into the row's own list,
    // Taking); from any other start (an anchor, a `let` region without a candidate: all that its values may hold, 15.8.2) every source. Must
    // not: be read for what a value may hold. The span is valid until the next read of the same region, which refills Taking.
    private ReadOnlySpan<RegionEntry> ValueSources(BoundOrigin region)
    {
        var sources = this.LocalRegionSources(region);
        if (sources.Length < 2 || !this.SourcesAreValue(region) || this.Region(region) is not { } row)
        {
            return sources;
        }

        (row.Taking ??= new()).Clear();
        row.Taking.AddRange(sources);
        this.exclusionMembers.Add(region);
        return this.LeaveOut(row.Taking, 0, 0, this.RegionBody(region)) ? CollectionsMarshal.AsSpan(row.Taking) : sources;
    }
}
