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
// - Invariants: rows alone are read, never a candidate and never a proof, so no answer depends on the order of reading. Nothing is left out
//   where nothing else remains: the variable is then that region, which has no candidate either (SPEC 15.6.5: "A region that the declaration
//   makes equal to another inferred region remains that region"); a `var` region alone, whose declaration makes it equal to none, may be left
//   with no bound, so no candidate. What is left out is checked against the candidate as every other bound is, by its own row: where the
//   variable is fixed as the candidate the row's shorter end is that; where it stays a node of the body's chains, A5 relates the row's longer
//   end to it (ReadsShorter; SPEC 15.6.5), asking with the input the candidate read (CaseTaking over the region's case variable in A5's
//   case; PLAN G2420). The storage below is reused: no query of the component nests in another.
// - Prohibitions: no bound is left out where the value may be held (LocalRegionSources, RegionContains, Loans: all sources).
public sealed partial class Binding
{
    private readonly List<BoundOrigin> exclusionWork = new(); // LeadsToOrigin's walk, its starts first.
    private readonly HashSet<BoundOrigin> exclusionSeen = new(ReferenceEqualityComparer.Instance); // LeadsToOrigin's visited Origins.
    private readonly List<BoundOrigin> exclusionMembers = new(); // LeaveOut's variable, whose members a walk does not pass.
    private readonly List<int> exclusionLeft = new(); // LeaveOut's bounds that take no part, by index (complemented: kept), until the next LeaveOut.
    private readonly HashSet<BoundOrigin> exclusionDone = new(ReferenceEqualityComparer.Instance); // The open member list's regions whose walk reached nothing.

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
    // relation names. An Origin that is no local's region reaches nothing past its own row.
    private bool ReachesNothing(BoundOrigin origin, ExecutableBody body)
    {
        var (starts, row) = (this.exclusionWork, this.Region(origin));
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

        return starts.Count == 0 || !this.LeadsToOrigin(body);
    }

    // SPEC 15.3.6 ("followed without passing that other or the variable itself"): whether the bounds of the starts in exclusionWork, variables
    // of `body` without a candidate, lead to a fixed or finite Origin or `static`: all of a start's, its lower ones and later uses' too; then
    // each region met by its own row (an invariant one its upper bounds, else its lower ones, so both), a region with a published value as
    // that value. An Origin without a candidate ends the way, and so does one that rests on a failure (Rests), whose record stands alone
    // (23.1.2); a `var` region whose body still gives it bounds counts as reached; a member of the asking variable (exclusionMembers) is not
    // passed. A bound of any Condition is followed, so one answer holds in every case ("excluded by this rule in no case"). A walk that ends
    // with nothing reached keeps what it met for each later walk with the same member list (exclusionDone), which ends there: from each of
    // those every way was followed to nothing or to a member, and a later walk follows no more (its own starts it does not pass); so the
    // member list's walks are linear in the regions they meet together.
    private bool LeadsToOrigin(ExecutableBody body)
    {
        var (work, seen) = (this.exclusionWork, this.exclusionSeen);
        var (count, owner) = (work.Count, this.RegionBody(work[0]));
        seen.Clear();
        for (var i = 0; i < count + this.exclusionMembers.Count; i++)
        {
            seen.Add(i < count ? work[i] : this.exclusionMembers[i - count]);
        }

        for (var w = 0; w < work.Count; w++)
        {
            var (at, row) = (work[w], this.Region(work[w]));
            this.OriginProofMetrics?.CandidateStep();
            var (uppers, lowers) = w < count ? (true, true) : row is null ? (false, false)
                : (row.Row.Contravariant == default || row.Row.Covariant != default, row.Row.Contravariant != default || (row.Row.Covariant == default && RegionVariable(at)));
            for (var i = uppers ? 0 : row?.Parents.Count ?? 0; i < (row?.Parents.Count ?? 0) + (lowers ? row?.BelowCount ?? 0 : 0); i++)
            {
                var read = this.ReadTarget(i < row!.Parents.Count ? row.Parents[i].Origin : row.Below(i - row.Parents.Count).Origin, owner, BorrowPattern.None);
                for (var k = 0; k < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); k++)
                {
                    var atom = read.Kind == OriginKind.Intersection ? read.Operands[k] : read;
                    if (seen.Add(atom) && !(this.Rests(atom) || this.exclusionDone.Contains(atom) || this.Stands(atom, body)))
                    {
                        if (atom.Kind == OriginKind.Anchor || !FollowedIn(atom, body) || (RegionVariable(atom) && !this.RegionBounded(atom) && !this.Waiting(atom)))
                        {
                            return true;
                        }

                        work.Add(atom);
                    }
                }
            }
        }

        for (var w = 0; this.exclusionMembers.Count != 0 && w < work.Count; w++)
        {
            this.exclusionDone.Add(work[w]);
        }

        return false;
    }

    // SPEC 15.3.6: removes from `bounds`, past `tail`, the whole bounds of the variable whose members are exclusionMembers (a region, or the
    // members of a case variable), each present under its Condition and read in `body` (RegionValueIn), that take no part in its candidate;
    // false where none does. The variable's bounds are those past `start`, which `tail` is or follows (EndsIn: its ends, those that stand past
    // `tail`). Left out: each that takes no part for the earliest declared member ("variables solved as one take the earliest declaration
    // among them"; a meet takes part where one operand does, of which the others stay operands), where another of its bounds stays in each
    // of its cases, or the variable is a `var` region (the contract above). The members are cleared, and what their walks met.
    private bool LeaveOut(List<RegionEntry> bounds, int start, int tail, Koto? body)
    {
        var (members, left, first, vars) = (this.exclusionMembers, this.exclusionLeft, this.exclusionMembers[0], true);
        Debug.Assert(this.exclusionDone.Count == 0, "No member list nests in another (the storage rule).");
        foreach (var member in members)
        {
            (first, vars) = (member.Binder!.Span.Start < first.Binder!.Span.Start ? member : first, vars && VarRegion(member));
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
        this.exclusionDone.Clear();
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
            var (alone, path) = (new CaseMember(origin, borrows, 0), this.ReadsVarPath(origin, row));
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
