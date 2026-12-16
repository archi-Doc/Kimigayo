// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The exclusion of SPEC 15.3.6: "A variable of that declaration, the local's or one that its initializer or Subject forms, is no bound in the
// candidate of another variable of that declaration or of an earlier one when ... its own bounds ... reach nothing, or only regions of
// `let` locals without a candidate" (PLAN G2267).
// - Responsibility: the one answer to whether a whole bound of a variable takes no part in that variable's candidate (TakesNoPart), and each
//   former's use of it over the variable's upper bounds: the meet of two (CandidateMeet: a call's Origins, a construction's slots, an Origin
//   an initializer omits) and a region's bounds (LeaveOut: a case variable's whole bounds, CaseAtoms; a call's region read by its sources,
//   ValueSources); below, a meet that names a raw Borrow's Origin (LowerMeetTakesNoPart, ruling 9.7).
// - Inputs: the region graph's recorded rows (Binding.LocalRegions.cs), a call's region's answer (CallRegionComplete, PLAN G2334: its value,
//   no candidate, none yet), the declaration that forms the bound (FormingPart) and the one that the variable belongs to (DeclarationOf).
// - Outputs: the bounds that take part; whether a region's reading may leave one out (ReadsShorter), a function of its rows.
// - Invariants: rows alone are read, never a candidate and never a proof, so no answer depends on the order of reading. Nothing is left out
//   where nothing else remains: the variable is then that region, which has no candidate either (SPEC 15.6.5: "A region that the declaration
//   makes equal to another inferred region remains that region"); a `var` region alone, whose declaration makes it equal to none, may be left
//   with no bound, so no candidate. What is left out is checked against the candidate as every other bound is, by its own row: where the
//   variable is fixed as the candidate the row's shorter end is that; where it stays a node of the body's chains, A5 relates the row's longer
//   end to it (ReadsShorter; SPEC 15.6.5). The storage below is reused: no query of the component nests in another.
// - Prohibitions: no bound is left out where the value may be held (LocalRegionSources, RegionContains, Loans: all sources).
public sealed partial class Binding
{
    private readonly List<BoundOrigin> exclusionWork = new(); // LeadsToOrigin's walk, its starts first.
    private readonly HashSet<BoundOrigin> exclusionSeen = new(ReferenceEqualityComparer.Instance); // LeadsToOrigin's visited Origins.
    private readonly List<BoundOrigin> exclusionMembers = new(); // LeaveOut's variable, whose members a walk does not pass.
    private readonly List<int> exclusionLeft = new(); // LeaveOut's bounds that take no part, by index.

    // SPEC 15.3.6, 15.6.5 (O-747 (A); PLAN G2297, G2267): whether what a reader takes as the value of `origin`, a region of a body, in the case
    // whose borrows are `borrows` may not be outlived by every Origin the body puts above the region, so that A5 relates each of the region's
    // in-edges to that value (ReadMeetIn), as a meet's: its candidate leaves a bound out, a call's region fewer sources than it has
    // (ValueSources), any other region one of the bounds recorded on it (LeaveOut), or a region fixed at its call has for value a raw anchor
    // Owned read by its sources (anchorReadings). A function of the rows, so of no reader's order.
    internal bool ReadsShorter(BoundOrigin origin, BorrowPattern borrows)
    {
        if (this.SourcesAreValue(origin) ? this.ValueSources(origin).Length < this.LocalRegionSources(origin).Length : RegionVariable(origin) && this.LeavesOut(origin))
        {
            return true;
        }

        var value = this.anchorReadings.Count != 0 && this.FixedAtCall(origin) ? this.SourcesValue(origin, borrows) : null;
        var found = value is not null && this.anchorReadings.ContainsKey(value);
        for (var i = 0; !found && i < value?.Operands.Count; i++)
        {
            found = this.anchorReadings.ContainsKey(value.Operands[i]);
        }

        return found;
    }

    // SPEC 15.3.6: the declaration that `node` belongs to: itself where it declares a local (a local, a Pattern binding, a for slot), else the
    // nearest one around it, within the innermost function: a local, whose initializer or Type holds it, or a Subject (a `match`'s
    // Expression, a `for`'s Iterable); null where none does (an assignment, an expression statement).
    private static Koto? DeclarationOf(Koto? node)
    {
        for (; node is not (null or FunctionKoto); node = node.Parent)
        {
            if (ReferenceEquals(DeclaringPart(node), node) || (node.Parent is { } parent && ReferenceEquals(DeclaringPart(parent), node)))
            {
                return node;
            }
        }

        return null;
    }

    // SPEC 15.3.6: the `let` declaration (or Subject) that forms `origin`, a variable of its body: a local's region its own one, any other
    // Origin the nearest around its node, past a `var`'s; null where none does.
    private static Koto? FormingPart(BoundOrigin origin)
    {
        var part = SlotRegion(origin) ? DeclaringPart(origin.Binder!) : DeclarationOf(origin.Binder);
        while (part is not null && IsMutableDeclaration(part))
        {
            part = SlotRegion(origin) ? null : DeclarationOf(part.Parent);
        }

        return part;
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
    // that has none (CallRegionComplete: complete, not fixed at its call, so with no bound at covariant positions alone) or whose bounds, not
    // complete yet, lead to these alone by its own row.
    private bool Candidateless(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; origin.Kind == OriginKind.Intersection && i < origin.Operands.Count; i++)
        {
            if (!this.Candidateless(origin.Operands[i], body))
            {
                return false;
            }
        }

        return origin.Kind == OriginKind.Intersection || (origin.Kind == OriginKind.Anchor ? !origin.Exclusive && FormedIn(origin, body)
            : origin.Kind == OriginKind.Inference && RegionIn(origin, body) && (this.FixedWithNoCandidate(origin) ||
                (origin.IsOpenStandIn && this.RecordedFailure(origin.Binder!) == BindingFailure.None && (this.CallRegionComplete(origin)
                    ? !this.TakesNoLaterBound(origin) : this.HasRecordedBound(origin) && !this.LeadsToOrigin(origin, body, false)))));
    }

    // SPEC 15.3.6: whether `bound`, one whole bound of a variable formed at `former` in `body`, takes no part in that variable's candidate:
    // each of its atoms (1) has no candidate (Candidateless), (2) is formed by a `let` declaration (FormingPart) that the one `former` belongs
    // to (DeclarationOf; with none, `former` itself) is or precedes and (3) reaches nothing: for a variable of an earlier declaration, by
    // every bound the body's relations give the local's region it is (ReachesNothing); else by its own row, which (1) read.
    private bool TakesNoPart(BoundOrigin bound, Koto former, ExecutableBody body)
    {
        for (var i = 0; bound.Kind == OriginKind.Intersection && i < bound.Operands.Count; i++)
        {
            if (!this.TakesNoPart(bound.Operands[i], former, body))
            {
                return false;
            }
        }

        if (bound.Kind == OriginKind.Intersection || !this.Candidateless(bound, body) || FormingPart(bound) is not { } part)
        {
            return bound.Kind == OriginKind.Intersection;
        }

        var declaration = DeclarationOf(former);
        return ReferenceEquals(declaration, part) ||
            ((declaration is null ? former.Span.Start < part.Span.End : declaration.Span.Start < part.Span.Start) && this.ReachesNothing(bound, body));
    }

    // SPEC 15.3.6 ("it stays an operand of a meet that names it"), 15.6.5: whether `bound`, a meet that bounds a region of `body` from below,
    // reaches no end of the lower walk (CloseChains): no longer than any operand, it reaches none where one operand without a candidate
    // (Candidateless) has no lower bound to follow, as that operand alone reaches none (what is put above it constrains it, no end). The meet
    // stays whole, never read as its other operands.
    private bool LowerMeetTakesNoPart(BoundOrigin bound, ExecutableBody body)
    {
        for (var i = 0; bound.Kind == OriginKind.Intersection && i < bound.Operands.Count; i++)
        {
            if (bound.Operands[i].Kind == OriginKind.Anchor && this.Candidateless(bound.Operands[i], body))
            {
                return true;
            }
        }

        return false;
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

        return starts.Count == 0 || !this.LeadsToOrigin(null, body, true);
    }

    // SPEC 15.3.6 ("followed without passing that other or the variable itself"): whether the bounds of a variable of `body` without a
    // candidate, `origin`'s or those of the starts in exclusionWork (`origin` null), lead to a fixed or finite Origin or `static`: those of its
    // own row or, with `every`, all of them, its lower ones and later uses' too; then each region met by its own row (an invariant one its
    // upper bounds, else its lower ones, so both), a region with a published value as that value. An Origin without a candidate ends the way;
    // a `var` region whose body still gives it bounds counts as reached; a member of the asking variable (exclusionMembers) is not passed. A
    // bound of any Condition is followed, so one answer holds in every case ("excluded by this rule in no case").
    private bool LeadsToOrigin(BoundOrigin? origin, ExecutableBody body, bool every)
    {
        var (work, seen) = (this.exclusionWork, this.exclusionSeen);
        if (origin is not null)
        {
            work.Clear();
            work.Add(origin);
        }

        var (count, owner) = (work.Count, this.RegionBody(work[0]));
        seen.Clear();
        for (var i = 0; i < count + (every ? this.exclusionMembers.Count : 0); i++)
        {
            seen.Add(i < count ? work[i] : this.exclusionMembers[i - count]);
        }

        for (var w = 0; w < work.Count; w++)
        {
            var (at, row) = (work[w], this.Region(work[w]));
            this.OriginProofMetrics?.CandidateStep();
            var (uppers, lowers) = w < count && every ? (true, true) : row is null ? (false, false)
                : (row.Row.Contravariant == default || row.Row.Covariant != default, row.Row.Contravariant != default || (row.Row.Covariant == default && RegionVariable(at)));
            for (var i = uppers ? 0 : row?.Parents.Count ?? 0; i < (row?.Parents.Count ?? 0) + (lowers ? row!.BelowCount : 0); i++)
            {
                var read = this.ReadTarget(i < row!.Parents.Count ? row.Parents[i].Origin : row.Below(i - row.Parents.Count).Origin, owner, BorrowPattern.None);
                for (var k = 0; k < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); k++)
                {
                    var atom = read.Kind == OriginKind.Intersection ? read.Operands[k] : read;
                    if (seen.Add(atom) && !(atom.Kind == OriginKind.Anchor ? !atom.Exclusive && FormedIn(atom, body) : FollowedIn(atom, body) && this.FixedWithNoCandidate(atom)))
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

        return false;
    }

    // SPEC 15.3.6: removes from `bounds`, past `start`, the whole bounds of the variable whose members are exclusionMembers (a region, or the
    // members of a case variable), each present under its Condition and read in `body` (RegionValueIn), that take no part in its candidate;
    // false where none does. Left out: each that takes no part for the earliest declared member ("variables solved as one take the earliest
    // declaration among them"; a meet takes part where one operand does, of which the others stay operands), where another bound stays in
    // each of its cases, or the variable is a `var` region (the contract above). The members are cleared.
    private bool LeaveOut(List<RegionEntry> bounds, int start, Koto? body)
    {
        var (members, left, first, vars) = (this.exclusionMembers, this.exclusionLeft, this.exclusionMembers[0], true);
        foreach (var member in members)
        {
            (first, vars) = (member.Binder!.Span.Start < first.Binder!.Span.Start ? member : first, vars && VarRegion(member));
        }

        left.Clear();
        var former = DeclaringPart(first.Binder!) ?? first.Binder!;
        for (var i = start; i < bounds.Count; i++)
        {
            if (this.TakesNoPart(this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(bounds[i].Origin)), body, bounds[i].Condition), former, first.Body))
            {
                left.Add(i);
            }
        }

        // One that no other bound stays beside is kept, marked by its complement.
        for (var l = 0; !vars && l < left.Count; l++)
        {
            var stays = false;
            for (var i = start; !stays && i < bounds.Count; i++)
            {
                stays = !left.Contains(i) && !left.Contains(~i) && !members.Contains(bounds[i].Origin) && bounds[i].Condition.PresentIn(bounds[left[l]].Condition);
            }

            left[l] = stays ? left[l] : ~left[l];
        }

        var to = start;
        for (var i = start; i < bounds.Count; i++)
        {
            if (!left.Contains(i))
            {
                bounds[to++] = bounds[i];
            }
        }

        var any = to < bounds.Count;
        bounds.RemoveRange(to, bounds.Count - to);
        members.Clear();
        return any;
    }

    // Whether the candidate of `origin`, a region variable, leaves out one of the whole bounds recorded on it (LeaveOut, as CaseAtoms asks it,
    // the region alone its variable).
    private bool LeavesOut(BoundOrigin origin)
    {
        var (row, bounds, start) = (this.Region(origin), this.valueAtoms, this.valueAtoms.Count);
        for (var i = 0; i < row?.Parents.Count; i++)
        {
            bounds.Add(new(row.Parents[i].Origin, row.Parents[i].Condition));
        }

        this.exclusionMembers.Add(origin);
        var left = this.LeaveOut(bounds, start, this.RegionBody(origin));
        bounds.RemoveRange(start, bounds.Count - start);
        return left;
    }

    // SPEC 15.3.6, 15.6.4: the sources that a call's region's value is the meet of, the one list of them for every value reader (SourcesValue,
    // ReadEntries, CandidateEntries, step five's CaseValue): LocalRegionSources, those that take part (LeaveOut, into the row's own list,
    // Taking); from any other start (an anchor, a `let` region without a candidate: all that its values may hold, 15.8.2) every source. Must
    // not: be read for what a value may hold.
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
        return this.LeaveOut(row.Taking, 0, this.RegionBody(region)) ? CollectionsMarshal.AsSpan(row.Taking) : sources;
    }
}
