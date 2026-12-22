// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The one walk for lower bounds (SPEC 15.3.6, 15.6.5; the owner's O-730 (A)): the chain ends of a region solved from its lower bounds (a `var`
// region reading them in a case, CaseLowers), and what each reader takes from them.
// Inputs: the region graph (LocalRegion.Targets and MeetTargets, each with its Condition) and the premises of a case. Outputs: the kept ends
// per (region, case) (ChainsOf), the strongest of them in a case (StrongestEnd) with the floor a Closure is told, the two ends of a request
// (ChainCandidate), all of them for a reader of the region's own body (RegionEnds) and the regions of its variable and on the path to the candidate
// (PathRegions, CandidatePath).
// Invariants: a region outlives each of its ends in every case above the one it is read in, since a present relation stays present; an end is
// a fixed Origin, a finite Origin of the body or a meet, each once; the ends hold for one graph version. Each comparison of two ends reads
// both at its own case (LongerRead), and a request's bits count the binders of each region it so reads (RegionTable.Binders; RS-6a c3 R1). A read
// ends: a meet end is read once per choice of its operands (Choices; RS-4b R1, PLAN G2458, G2199), one on the reading cycle of the region asked
// in the case, or one with no candidate, through its own ends, which read no candidate; any other operand is read at its own case as every
// LongerRead reader reads it.
// One table says what a node met is to the walk (NodeOf).
// Must not: record, read the candidate of a region while its set is open (VisitChains forms no value but of an enclosing body's region; a
// request's bits are read once its walk has closed), take a relation absent in the case, or decide elsewhere than in NodeOf what a met node
// is to CloseChains. A
// `let` region's declaration keeps LowerEnds (15.3.6's exception).
public sealed partial class Binding
{
    // What a node of a body's recorded relations is to the walk for lower bounds (NodeOf): an end (End) and followed (Inner). None: it rests
    // on a failure and is no end.
    [Flags]
    private enum RelationNode : byte
    {
        None = 0,
        End = 1,
        Inner = 2,
    }

    // The kept walk: each (region, the case's borrows) its set of regions that reach each other there, an index into endSets, complemented
    // endStack position while open; each set's ends, one range of keptEnds, each with the length of the shortest path from the set to it; the
    // graph it holds for. gatheredEnds: CloseChains' ends while it gathers them; passedEnds: the ends a set does not keep and its links to
    // the sets it reaches, while it closes. The walk is the region table's (TableHolds, KeepTable).
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern Borrows), int> endIndex = new();
    private readonly List<ChainSet> endSets = new();
    private readonly List<(BoundOrigin End, int Length)> keptEnds = new();
    private readonly List<(BoundOrigin End, int Length)> gatheredEnds = new();
    private readonly List<(BoundOrigin End, int Length)> passedEnds = new();
    private readonly List<BoundOrigin> endStack = new();

    // The regions of the variable each kept set is, a range per set (ChainSet.Members): its members but an end as itself (a region that stands,
    // a call's region) and an anchor on the cycle. Cleared with the sets.
    private readonly List<BoundOrigin> endMembers = new();

    // SPEC 15.8.2, 15.3.6: whether `region` reads its lower bounds in the case whose borrows are `borrows`, has some (RegionEnds) and a candidate by them
    // (LowersExist), so a published position with no value there is undecided (ReadPublishedEnd, LowerWithoutCandidate).
    internal bool HasLowerEnds(BoundOrigin region, BorrowPattern borrows)
    {
        var start = this.valueAtoms.Count;
        var ends = this.RegionEnds(region, borrows, this.valueAtoms);
        this.valueAtoms.RemoveRange(start, this.valueAtoms.Count - start);
        return ends && this.LowersExist(region, this.RegionBody(region), borrows & this.PairMask(region));
    }

    // SPEC 15.3.6, 15.6.5, 8.15.2: the ends of `region`, a region variable on the `var` path, in the case whose borrows are `borrows`, appended
    // to `into`, completed as a judging reader reads them; whether there is one. None where the region has no answer yet or reads its upper
    // bounds there.
    internal bool RegionEnds(BoundOrigin region, BorrowPattern borrows, List<RegionEntry> into)
    {
        var start = into.Count;
        this.ReadEnds(region, borrows, into);
        return this.CompleteEnds(into, start);
    }

    // SPEC 15.3.6 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"), 15.6.5, 8.15.2: what a body that carries
    // `region` in the case whose borrows are `borrows` carries with it, appended to `into`: each region that is one variable with it there
    // (CaseSet), so whichever of them a body captures or names is that one, whatever bounds it reads and also with no candidate; and, where the
    // variable reads its lower bounds there, the regions of each one's path to its candidate (CandidatePath); where it reads its upper ones,
    // its candidate names the others. The case alone decides, whatever a larger one has. Asked once per case variable: its set and what each
    // region of it adds are the same whichever is asked, so a region in `asked`, those of the variables asked before, adds nothing. Read once no
    // body is being bound, so the kept walk stays.
    internal void PathRegions(BoundOrigin region, BorrowPattern borrows, HashSet<BoundOrigin> asked, List<BoundOrigin> into)
    {
        if (asked.Contains(region) || !this.ReadsVarPath(region, this.Region(region)))
        {
            return;
        }

        var (body, sets, (members, variables, at)) = (this.RegionBody(region), this.caseSets.Count, this.BeginOutlivesRun());
        try
        {
            this.OutlivesCycles(region, body);
            var variable = this.regionVariables[region];
            var set = this.CaseSet(region, variable, body, borrows);
            var fellows = this.CaseRows(set);
            foreach (var fellow in fellows)
            {
                asked.Add(fellow.Member);
                into.Add(fellow.Member);
            }

            for (var i = 0; i < fellows.Length && this.CaseLowers(set, variable, body); i++)
            {
                this.CandidatePath(fellows[i].Member, body, borrows, into);
            }
        }
        finally
        {
            this.EndCaseSets(sets, at);
            this.EndOutlivesRun(members, variables, at);
        }
    }

    // SPEC 15.3.6 ("whose own candidate is read in turn"), 15.6.5: `origin`, which a region of its body outlives in the case whose borrows are
    // `borrows`, with each region that reads its lower bounds there as its value in the request of that case, which that region outlives in
    // every larger one too; itself where it names none.
    internal BoundOrigin LowerInTurn(BoundOrigin origin, BorrowPattern borrows)
    {
        var image = new LowerInTurnImage(this, borrows);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly struct LowerInTurnImage(Binding binding, BorrowPattern borrows) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.CaseEnds(atom, borrows) is ({ } value, _, true) ? value : atom;
    }

    // SPEC 15.6.5: whether `origin` is an inner node of a chain of `body`: an inferred region or a raw anchor (FollowedIn), or a finite Origin
    // formed there. Its users: what gets Targets (RecordRegionTarget) and what the walk follows.
    private static bool InnerNodeIn(BoundOrigin origin, ExecutableBody body) => FollowedIn(origin, body) || FormedIn(origin, body);

    // The atoms of `origin` that `work` lacks, appended.
    private static void AddAtoms(List<BoundOrigin> work, BoundOrigin origin)
    {
        for (var i = 0; i < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); i++)
        {
            var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
            if (!work.Contains(atom))
            {
                work.Add(atom);
            }
        }
    }

    // Whether `origin`, or an operand of it, is followed in `body` (FollowedIn).
    private static bool NamesFollowed(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; i < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); i++)
        {
            if (FollowedIn(origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin, body))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `origin`, or an operand of it, is a region of `body`, whose value a comparison reads in turn.
    private static bool NamesBodyRegion(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; i < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); i++)
        {
            if (RegionIn(origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin, body))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.5 ("each region that candidate reaches, or that lies on a path from the region to that candidate, is read in turn"), 8.15.2:
    // the region variables of `body` that the candidate of `region`, which reads its lower bounds in the case whose borrows are `borrows`,
    // names, or that lie on a path to it there, appended to `into`: each inner node of the region's set there, and each one reached from the
    // path whose set holds the candidate over a shorter path (the tie rule, ruling 23.1: the path is a shortest one, so an end equal to the
    // candidate over another path reads no region in turn). None where the region has no candidate.
    private void CandidatePath(BoundOrigin region, Koto? body, BorrowPattern borrows, List<BoundOrigin> into)
    {
        var k = borrows & this.PairMask(region);
        if (!this.ReadsVarPath(region, this.Region(region)) || this.StrongestEnd(region, body, k) is not ({ } candidate, _))
        {
            return;
        }

        for (var i = 0; i < (candidate.Kind == OriginKind.Intersection ? candidate.Operands.Count : 1); i++)
        {
            var atom = candidate.Kind == OriginKind.Intersection ? candidate.Operands[i] : candidate;
            if (RegionVariable(atom))
            {
                into.Add(atom);
            }
        }

        var work = this.regionWork;
        work.Clear();
        this.regionVisited.Clear();
        this.regionVisited.Add(region);
        work.Add(region);
        for (var w = 0; w < work.Count; w++)
        {
            var (row, length, set) = (this.Region(work[w]), this.EndLength(work[w], region, candidate, body, k), this.endIndex[(work[w], k)]);
            for (var i = 0; row is not null && i < row.BelowCount; i++)
            {
                var target = row.Below(i);
                var next = target.Condition.PresentIn(k) ? this.ReadTarget(target.Origin, body, k) : region;
                if (next.Kind != OriginKind.Intersection && InnerNodeIn(next, region.Body) && !this.regionVisited.Contains(next)
                    && this.EndLength(next, region, candidate, body, k) is >= 0 and var shorter && (shorter < length || this.endIndex[(next, k)] == set))
                {
                    this.regionVisited.Add(next);
                    work.Add(next);
                    if (RegionVariable(next))
                    {
                        into.Add(next);
                    }
                }
            }
        }
    }

    // The length of the shortest path from the set of `node` in the case to `candidate`, `region`'s, among its kept ends; -1 where they do
    // not hold it.
    private int EndLength(BoundOrigin node, BoundOrigin region, BoundOrigin candidate, Koto? body, BorrowPattern borrows)
    {
        var set = this.ChainsOf(node, region, body, borrows);
        for (var i = set.Start; i < set.Start + set.Count; i++)
        {
            if (ReferenceEquals(this.keptEnds[i].End, candidate))
            {
                return this.keptEnds[i].Length;
            }
        }

        return -1;
    }

    // SPEC 15.3.6, 15.6.5, 8.15.2 (the owner's O-730 (A)): the candidate of `member`, a `var` region of `variable` that reads its lower bounds in
    // the case whose borrows are `borrows`, in the request over the case set `cases` (CL's (Fixed, Free), least case Fixed; RS-6b c2a): the
    // cases k | s for each s within u, the set's Free bits RegionTable.Binders names (RequestBinders: no other bit changes a case): every bit above k for an
    // up-set, none for a class whose F covers them. Value: the strongest end at k, where every case k | s has a candidate: its own strongest end, or, where
    // the variable reads its upper bounds there, their meet, proven to outlive it; each comparison reads both ends at its own case (RS-6a c3
    // R1 (a)). Value is an Origin the region outlives in every case of the request (PLAN G2175; SPEC 15.3.6, 15.6.5, 15.4.4): the end, or for an
    // end of the call-fixed column (SourcesAreValue, as the column's fill reads it: one rule, rs-6g ruling 08:5x item 6) its k-read (its
    // sources' meet at k, which a larger case only shortens) where each source absent at k is proven,
    // in its own case, to outlive it (OneValueAbove; SPEC 15.6.1: a premise some cases give holds in those; M's rs-6b ruling 25), else the
    // end itself, read in turn at each case. Every: the request's exact ceiling, an Origin that outlives the region in every case of the request: the
    // ceiling of the end at k, L_k (its Value where floored: the end, or a call-fixed end's k-read), where it is proven, read in each case
    // k | s (ReadEnd), to outlive that case's end, and so the region there; a meet as its one read at k (MeetCeiling); none
    // otherwise: no other case's end stands for the request. Each proof reads the Origin it publishes (RS-6b c2a rv4 R1).
    private (BoundOrigin? Value, BoundOrigin? Every, bool Lowers) ChainCandidate(BoundOrigin member, int variable, Koto? body, (BorrowPattern Fixed, BorrowPattern Free) cases)
    {
        var (mask, borrows) = (this.PairMask(member), cases.Fixed);
        var k = borrows & mask;
        var u = this.RequestBinders(member, cases.Free);
        var least = this.StrongestEnd(member, body, k);
        if (least.End is null)
        {
            return (null, null, true);
        }

        var ceiling = this.SourcesAreValue(least.End) ? least.Read! : least.End;
        var value = ReferenceEquals(ceiling, least.End) || this.OneValueAbove(least.End, (k, cases.Free), ceiling, least.End.Body) is true ? ceiling : least.End;
        var chains = new ChainCases(this, member, variable, body, borrows, k, least, ceiling);
        var (all, exact, lowest) = this.RequestEnds(k, u, ref chains);
        return !all || !lowest ? (null, null, true) : (value, !exact ? null : ceiling.Kind == OriginKind.Intersection ? this.MeetCeiling(ceiling, least.Read!, member, u) : ceiling, true);
    }

    // SPEC 15.3.6, 8.15.2: the ceiling of an exact request of `member` whose end is the meet `end`: `read`, its read at the least case (LongerRead), where
    // each operand that it reads there has one value in every case of the request, those that add borrows of `u` (RegionTable.Binders, which
    // covers what the operand names in turn), so that the region is `read` in each; none otherwise. The end itself is one too, but a nested
    // body cannot read an open call's region that it names (cao-v), and a published position would read its operands in the weakest case alone.
    [Transitional("RS-6a c3-4", Reason = "The end itself is the ceiling once a published position reads its entries in turn from each case on (PLAN G2601) and a nested body's oracle reads an open call's region without a source (PLAN G2678).")]
    private BoundOrigin? MeetCeiling(BoundOrigin end, BoundOrigin read, BoundOrigin member, BorrowPattern u)
    {
        for (var i = 0; !u.IsNone && i < end.Operands.Count; i++)
        {
            if (FollowedIn(end.Operands[i], member.Body) && !(this.RegionBinders(end.Operands[i]) & u).IsNone)
            {
                return null;
            }
        }

        return read;
    }

    // A walk's cases (ChainCandidate) above k, `borrows & mask`, with `least` the strongest end at k and `ceiling` the request's ceiling: the
    // candidate of case k | s, read there: its strongest end where its case variable reads its lower bounds there (CaseLowers), else its upper
    // bounds' meet where it is proven to outlive the one at k read there (LongerRead), none otherwise; the ceiling read in that case (ReadEnd);
    // compared by the one comparison of two ends (EndOutlives). A case whose upper row the region table keeps at its partition key is read
    // from that row (UpperRow, its raw meet; RS-7f c2 D7), so a case variable is solved once per (component, case) whichever read comes first;
    // any other case is solved in this run (CaseMeet).
    private readonly struct ChainCases(
        Binding binding, BoundOrigin member, int variable, Koto? body, BorrowPattern borrows, BorrowPattern k, (BoundOrigin? End, BoundOrigin? Read) least, BoundOrigin ceiling)
    {
        public (BoundOrigin? End, BoundOrigin? Read) End(BorrowPattern s)
        {
            var kept = binding.UpperRow(member, k | s, out var row);
            Debug.Assert(!kept || (this.CaseMeet(s) is (false, var run) && ReferenceEquals(run, row.Raw)), "A walk's case read from the region table's row is the case variable's meet in the run (InternalInvariant; RS-7f c2 D7).");
            var (lowers, meet) = kept ? (false, row.Raw) : this.CaseMeet(s);
            if (lowers)
            {
                return binding.StrongestEnd(member, body, k | s);
            }

            return meet is not null &&
                binding.OrderedInBody(binding.ShorterRead(meet, k | s), binding.LongerRead(least.End!, member, body, k | s), member, k | s)
                ? binding.ReadEnd(meet, member, body, k | s) : default;
        }

        public (BoundOrigin? End, BoundOrigin? Read) LeastIn(BorrowPattern s) => binding.ReadEnd(ceiling, member, body, k | s);

        public bool Outlives((BoundOrigin? End, BoundOrigin? Read) a, (BoundOrigin? End, BoundOrigin? Read) b, BorrowPattern borrows)
            => binding.EndOutlives(a, b, member, borrows);

        // Case k | s as this run solves it: whether its case variable reads its lower bounds there (CaseLowers), else its upper bounds' meet
        // (CaseValue, raw).
        private (bool Lowers, BoundOrigin? Meet) CaseMeet(BorrowPattern s)
        {
            var at = binding.CaseSet(member, variable, body, borrows | s);
            return binding.CaseLowers(at, variable, body) ? (true, null) : (false, binding.CaseValue(at, variable, body));
        }
    }

    // RowBinders' own bits for `member`, a `var` region of `variable` that may read its lower bounds (RegionTable.Binders' step for such a
    // row): its pair binders & the Conditions of the relations the walk meets and of what the variable's membership and direction depend on
    // (VariesBy and UpperConditions where it may read its upper bounds, else its Split), its upper bounds' atoms appended to `into`
    // (UpperConditions: an upper meet's operand is read in turn at a case, as CaseEnd's ReadEnd reads it; the column's closure, RegionBinders).
    private BorrowPattern ChainBits(BoundOrigin member, int variable, Koto? body, List<BoundOrigin> into)
    {
        var (run, mask) = (this.outlivesVariables[variable], this.PairMask(member));
        var others = run.Uppers ? this.VariesBy(variable) | this.UpperConditions(member, body, into) : run.Split;
        return (this.ChainsOf(member, member, body, mask).Conditions | others) & mask;
    }

    // What the comparisons of `member`'s request, a `var` region that may read its lower bounds, read in turn in any case (RowBinders' step;
    // M's rs-6b ruling 11), appended to `into`: each end its walk gathers in the case with every borrow, kept or not (ChainSet.Gathered),
    // with a meet end's own operands, and all that a region among these may hold in any case (LocalRegionSources, kept per region-graph
    // version and completed defaults), which its read there names; a meet end's operand stands for what EndsIn reads of it, its own Binders
    // covering its chain ends (RS-4b R1).
    private void ChainEnds(BoundOrigin member, Koto? body, List<BoundOrigin> into)
    {
        var (mask, start) = (this.PairMask(member), into.Count);
        this.GatheredEnds(this.ChainsOf(member, member, body, mask), mask, into);
        for (int i = start, ends = into.Count; i < ends; i++)
        {
            for (var o = 0; o < into[i].Operands.Count; o++)
            {
                into.Add(into[i].Operands[o]);
            }
        }

        for (int i = start, ends = into.Count; i < ends; i++)
        {
            foreach (var source in IsLocalRegion(into[i]) ? this.LocalRegionSources(into[i]) : [])
            {
                into.Add(source.Origin);
            }
        }
    }

    // SPEC 15.8.2 ("proving that an argument's Origin outlives each of those lower bounds does not establish that it outlives the region itself"),
    // 15.3.6 (PLAN G2267): whether the value of `origin`, a region of `body`, in the case whose borrows are `borrows` outlives each bound that its reading
    // left out: a meet with a `var` region without a candidate among its operands gives no choice (Choices), in that case or a larger one, but a later
    // bound of that operand gives it one, and the fit of a published Type is later than its reading. So the candidate of each region read in turn for the
    // value, and of each that an end of such a region names, is compared here with the open meets among that region's own ends: those candidates then meet
    // every lower bound, whatever the operands without one become. It asks which lower bounds a published input must outlive; which Origins a published result
    // must be outlived by is SourcesAbove's question (PLAN G2722).
    private bool OutlivesOpenMeets(BoundOrigin origin, BorrowPattern borrows, ExecutableBody body)
    {
        var scratch = this.RentRegionScratch();
        try
        {
            var (work, read) = (scratch.Work, scratch.Reads);
            work.Add(origin);
            for (var i = 0; i < work.Count; i++)
            {
                if (work[i].Kind == OriginKind.Intersection)
                {
                    work.AddRange(work[i].Operands);
                    continue;
                }

                if (this.RegionInTurn(work[i], body, borrows) is not { } region || !read.Add(new(region, BorrowPattern.None)))
                {
                    continue;
                }

                var (one, all, lowers) = this.Table.Request(region, CaseSet(borrows, BorrowPattern.None)); // each row as LastInTurn reads it
                if ((lowers ? one : all) is not { } candidate)
                {
                    continue;
                }

                work.Add(candidate);
                if (!lowers)
                {
                    continue;
                }

                var (start, owner, every) = (work.Count, this.RegionBody(region), this.PairMask(region));
                var (at, held) = (borrows & every, this.ReadEnd(candidate, region, owner, borrows & every));
                this.GatheredEnds(this.ChainsOf(region, region, owner, every), every, work);
                for (var k = start; k < work.Count; k++)
                {
                    if (IsOpen(work[k], at, every) && !this.LeadsUp(work[k], region, owner, at) &&
                        !this.EndOutlives(held, this.ReadEnd(work[k], region, owner, at), region, at))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        bool IsOpen(BoundOrigin end, BorrowPattern at, BorrowPattern every)
        {
            for (var i = 0; i < end.Operands.Count; i++)
            {
                if (RegionIn(end.Operands[i], body) && !this.Stands(end.Operands[i], body, borrows) &&
                    (this.OperandAbove(end.Operands[i], at) is null || this.OperandAbove(end.Operands[i], every) is null))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // Every end that `set`, a walk with `borrows`, gathers, kept or not (ChainSet.Gathered), and those of each set it reaches, appended to
    // `into`: the one reading of a walk's chains (ChainEnds, OutlivesOpenMeets, Choices). A set the walk reaches is read once, through the link its reacher
    // stores (Length 0), so the work is linear in the walk's sets and ends.
    private void GatheredEnds(ChainSet set, BorrowPattern borrows, List<BoundOrigin> into)
    {
        var scratch = this.RentRegionScratch();
        try
        {
            Read(set.Start, set.Start + set.Gathered);
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        void Read(int from, int to)
        {
            for (var i = from; i < to; i++)
            {
                var (end, length) = this.keptEnds[i];
                if (length != 0)
                {
                    into.Add(end);
                }
                else if (this.endIndex[(end, borrows)] is var linked && scratch.Sets.Add(linked))
                {
                    Read(this.endSets[linked].Start + this.endSets[linked].Count, this.endSets[linked].Start + this.endSets[linked].Gathered);
                }
            }
        }
    }

    // SPEC 15.6.5 (a region solved from its lower bounds "outlives each fixed or finite one"), 8.15.2: what a nested body is told that `region`,
    // of `variable`, outlives in the case whose borrows are `borrows` and each larger one (StrongestEnd's floor), appended to `into`: where a
    // larger case reads the variable's upper bounds, only an end their meet there is proven to outlive, as that meet is its value there, each
    // end read at that case over the request's bits (RegionTable.Binders).
    private void ToldEnds(BoundOrigin region, int variable, Koto? body, BorrowPattern borrows, List<RegionEntry> into)
    {
        var (start, mask) = (into.Count, this.PairMask(region));
        this.StrongestEnd(region, body, borrows & mask, into);
        var turns = this.outlivesVariables[variable].Uppers ? this.RegionBinders(region).Less(borrows) : BorrowPattern.None;
        for (var step = BorrowPattern.None; turns.Less(step) is { IsNone: false } s && into.Count != start; step = step.Next(turns))
        {
            var (at, set) = ((borrows | s) & mask, this.CaseSet(region, variable, body, borrows | s));
            if (!this.CaseLowers(set, variable, body))
            {
                var meet = this.CaseValue(set, variable, body) is { } value ? this.ShorterRead(value, at) : null;
                for (var i = into.Count - 1; i >= start; i--)
                {
                    if (meet is null ||
                        !this.OrderedInBody(meet, this.LongerRead(into[i].Origin, region, body, at), region, at))
                    {
                        into.RemoveAt(i);
                    }
                }
            }
        }
    }

    // RegionValue of `region` in the request whose least case has the borrows `borrows`; nothing for an Origin that is no `var` region.
    private (BoundOrigin? Value, BoundOrigin? Every, bool Lowers) CaseEnds(BoundOrigin region, BorrowPattern borrows)
        => CandidateRegion(region, this.Region(region)) ? this.RegionValue(region, CaseSet(borrows, BorrowPattern.None)) : default;

    // The Conditions of the upper bounds that lead to `region`, through the regions of the body (ShorterRead's: no other bit changes it),
    // each bound's atoms in every case (BoundEntries), each appended to `into` (ChainBits: an upper meet's operand is read in turn at a case,
    // as CaseEnd's ReadEnd reads it).
    private BorrowPattern UpperConditions(BoundOrigin region, Koto? body, List<BoundOrigin> into)
    {
        var (conditions, atoms, scratch) = (BorrowPattern.None, this.valueAtoms, this.RentRegionScratch());
        try
        {
            var work = scratch.Work;
            work.Add(region);
            for (var i = 0; i < work.Count; i++)
            {
                for (var p = 0; this.Region(work[i]) is { } row && p < row.Parents.Count; p++)
                {
                    conditions |= row.Parents[p].Condition | this.EntryConditions(row.Parents[p].Origin, body) | this.EntryConditions(row.Parents[p].Through, body);
                    var start = atoms.Count;
                    this.BoundEntries(row.Parents[p].Entry, body, atoms);
                    for (var a = start; a < atoms.Count; a++)
                    {
                        AddAtoms(work, atoms[a].Origin);
                    }

                    atoms.RemoveRange(start, atoms.Count - start);
                }
            }

            into.AddRange(CollectionsMarshal.AsSpan(work)[1..]);
            return conditions;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }
    }

    // `origin`, a meet of upper bounds, with each region of the body read as its own candidate in the case whose borrows are `borrows`, in turn
    // (SPEC 15.3.6): an Origin that `origin` outlives there; a region with none stays itself.
    // Each atom once.
    private BoundOrigin ShorterRead(BoundOrigin origin, BorrowPattern borrows)
    {
        var (scratch, meet) = (this.RentRegionScratch(), BoundOrigin.Static);
        try
        {
            var work = scratch.Work;
            AddAtoms(work, origin);
            for (var i = 0; i < work.Count; i++)
            {
                var (value, _, lowers) = this.CaseEnds(work[i], borrows);
                if (value is not null && !lowers)
                {
                    AddAtoms(work, value);
                }
                else
                {
                    meet = this.Meet(meet, value ?? work[i]);
                }
            }

            return meet;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }
    }

    // SPEC 15.3.6 ("a lower bound proven to outlive every other lower bound"), 15.6.5: the strongest of `region`'s ends in the case whose
    // borrows are `borrows` (EndsIn), with what it is compared as (ReadEnd); none where no end is proven to outlive each other (StrongestOf).
    // No end names an operand on the region's reading cycle there (EndsIn's choices), so no read of a value ends in itself. Of equal strongest
    // ends the first is taken: the ends are kept in the tie rule's order. `floor`:
    // also what a nested body is told that the region outlives there (15.6.5): that end where it is no meet, else, with none, each fixed or
    // finite end; a call's region with the meet of all its sources, which it outlives in every case. Kept where the region table
    // holds (strongestRows), read there where no floor is asked; Retention reads it
    // at each borrow pattern of its view (AddRegionMeet).
    private (BoundOrigin? End, BoundOrigin? Read) StrongestEnd(BoundOrigin region, Koto? body, BorrowPattern borrows, List<RegionEntry>? floor = null)
    {
        this.KeepTable();
        var (key, at, holds) = ((region, borrows), this.tableAt, this.TableHolds());
        if (holds && floor is null && this.strongestRows.TryGetValue(key, out var row))
        {
            Debug.Assert(this.Recomputes(row, (region, body, borrows), static (b, s) => b.StrongestEnd(s.region, s.body, s.borrows)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return row;
        }

        this.OriginProofMetrics?.CaseSolve();
        var (ends, start) = (this.valueAtoms, this.valueAtoms.Count);
        this.EndsIn(region, body, borrows, ends, false);
        var strongest = this.StrongestOf(start, region, body, borrows);
        Debug.Assert(strongest.End is null || !this.NamesRingOperand(strongest.End, region, body, borrows), "A gathered end names no operand on the region's reading cycle: EndsIn reads it per choice (InternalInvariant; RS-4b R1).");

        for (var i = start; floor is not null && i < ends.Count; i++)
        {
            var end = ends[i].Origin;
            if (end.Kind != OriginKind.Intersection && (strongest.End is null ? !this.Stands(end, region.Body, borrows) : ReferenceEquals(end, strongest.End)))
            {
                floor.Add(new(end, BorrowPattern.None));
                if (this.FixedAtCall(end) && this.SourcesValue(end, BorrowPattern.All) is { } sources)
                {
                    floor.Add(new(sources, BorrowPattern.None));
                }
            }
        }

        ends.RemoveRange(start, ends.Count - start);
        if (holds && this.TableHolds() && this.tableAt == at)
        {
            this.strongestRows.TryAdd(key, strongest);
        }

        return strongest;
    }

    // SPEC 15.3.6 ("a lower bound proven to outlive every other lower bound"): of `region`'s ends in valueAtoms from `start`, each compared as it is
    // read in the case whose borrows are `borrows` (LongerRead), the one proven to outlive each other there (EndOutlives), the first of equals,
    // with its read; none with none. One pass leaves the only end that may be it, a second asks it: 2n proofs.
    private (BoundOrigin? End, BoundOrigin? Read) StrongestOf(int start, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        var (ends, count) = (this.valueAtoms, this.LowersExist(region, body, borrows) ? this.valueAtoms.Count - start : 0);
        for (var i = 0; i < count; i++)
        {
            var read = this.LongerRead(ends[start + i].Origin, region, body, borrows);
            ends.Add(new(read, BorrowPattern.None));
        }

        var held = count == 0 ? -1 : 0;
        for (var i = 1; i < count; i++)
        {
            held = this.EndOutlives(Pair(held), Pair(i), region, borrows) ? held : i;
        }

        for (var i = 0; held >= 0 && i < count; i++)
        {
            held = i == held || this.EndOutlives(Pair(held), Pair(i), region, borrows) ? held : -1;
        }

        var strongest = held < 0 ? default : Pair(held);
        ends.RemoveRange(start + count, count);
        return strongest;

        (BoundOrigin? End, BoundOrigin? Read) Pair(int i) => (ends[start + i].Origin, ends[start + count + i].Origin);
    }

    // SPEC 15.3.6 ("determined without own relations"): whether `region`, read by its lower bounds in the case, has a candidate (HasCandidateByRow: one that
    // has it by its upper bounds and is read here is on a ring, by an own relation as an edge, whose only bounds outside are lower ones), asked where its walk
    // met an own relation (ChainSet.Own): where it met none, the ends that it has are the answer. Its ends, which what it outlives is read by, stay all of them.
    private bool LowersExist(BoundOrigin region, Koto? body, BorrowPattern borrows)
        => !this.ChainsOf(region, region, body, borrows).Own || this.HasCandidateByRow(region, borrows);

    // `region`'s bounds in the case (SPEC 15.3.6's list), appended to `into`, a meet once per choice of its operands: one that has a value there
    // gives itself, read in turn by that value (LongerRead); one on the region's reading cycle (OnRegionCycle), or without a candidate there, its
    // own ends (OwnEnds), and, unless `ownCandidate` (Choices), its candidate in the case too where that is a region that stands
    // (StandingCandidate). The one place R1 reads a ring (SPEC 15.3.6's reading-cycle sentence, 15.6.5's choices; RS-4b R1, M's rs-4b ruling 17).
    // The bounds: the kept ends of `region`'s set (ChainsOf) but a meet, or a call's region, that lies within the region whatever its value is
    // (LeadsUp), and a region that stands, or a meet of such ones, that takes no part in the candidate of the variable that `region` and the set's members are ("that
    // other" in every case, ChainSet.Members; LeaveOut, which reads every end as a bound of that variable that may stay beside it); with none,
    // the one that rests on a failure, so that no second record arises (23.1.2).
    // The choices are read once the walk has closed, as an operand's own walk may reach a set still open.
    private void EndsIn(BoundOrigin region, Koto? body, BorrowPattern borrows, List<RegionEntry> into, bool ownCandidate)
    {
        var (set, start, stands) = (this.ChainsOf(region, region, body, borrows), into.Count, 0);
        for (var i = set.Start; i < set.Start + set.Count; i++)
        {
            var end = this.keptEnds[i].End;
            var standing = this.EachStands(end, region.Body, borrows); // last, so that LeaveOut reads them alone; each part keeps the tie rule's order
            if (standing || !this.LeadsUp(end, region, body, borrows))
            {
                into.Insert(into.Count - (standing ? 0 : stands), new(end, BorrowPattern.None));
                stands += standing ? 1 : 0;
            }
        }

        if (stands != 0)
        {
            Debug.Assert(this.exclusionMembers.Count == 0 && this.exclusionOther is null, "EndsIn fills the shared member list: no other exclusion query is open (the contract's storage rule).");
            this.exclusionMembers.Add(region);
            foreach (var member in CollectionsMarshal.AsSpan(this.endMembers).Slice(set.Members, set.MemberCount))
            {
                this.exclusionMembers.Add(member);
            }

            _ = this.LeaveOut(into, start, into.Count - stands, body, borrows);
        }

        if (into.Count == start && set.Resting is { } resting)
        {
            into.Add(new(resting, BorrowPattern.None));
        }

        this.Choices(region, body, borrows, into, start, ownCandidate);
    }

    // SPEC 15.6.5 (fixed and finite Origins, inferred regions), 15.3.6: what `origin`, met over `body`'s recorded relations, is to the walk for
    // lower bounds (CloseChains) and to the exclusion's (Meets): one row per kind, the first that holds; the one place that decides it. A meet is
    // no inner node; an Origin resting on a failure is an end only where it is fixed or finite, and else followed by neither walk, so that no
    // second record arises (23.1.2).
    private RelationNode NodeOf(BoundOrigin origin, ExecutableBody body, BorrowPattern? borrows)
    {
        // Ends: a fixed Origin (an enclosing body's region too), a Borrow's Origin, an exclusive one's of a raw Place too (a finite Origin: 15.6.5), a
        // call's region (its value is its sources), a region that stands (Stands), and a pending Origin that rests on no failure. Any other inner
        // node is followed only: a `var` region, a local input, an open call's, a `let` one with a value, an omitted Origin.
        var inner = origin.Kind != OriginKind.Intersection && InnerNodeIn(origin, body) ? RelationNode.Inner : RelationNode.None;
        return FixedIn(origin, body) || BodyLocalIn(origin, body) || this.FixedAtCall(origin) || (inner != RelationNode.None && (origin.Exclusive || this.Stands(origin, body, borrows))) ? RelationNode.End | inner
            : this.Rests(origin) ? RelationNode.None
            : inner == RelationNode.None ? RelationNode.End : inner;
    }

    // SPEC 15.3.6, 5.2.2: whether `origin`, or an operand of it, is an Origin of `body` that nothing but the body's relations orders: "a region
    // without a candidate or a finite Origin whose bound excludes only `static`", so a raw Borrow's, shared or exclusive, or a `let` region whose
    // declaration fixed no candidate. Those relations order it (OrderedInBody). SPEC 8.15.2 (RS-7f c2, R-6 (c)): a `let` region's "without a
    // candidate" is a fact of the case whose borrows are `borrows` (FixedWithNoCandidate); null: in some case (the union, R-6 (f)).
    private bool OrderedByBody(BoundOrigin origin, ExecutableBody body, BorrowPattern? borrows)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.OrderedByBody(origin.Operands[i], body, borrows))
            {
                return true;
            }
        }

        return origin.Kind == OriginKind.Anchor ? FormedIn(origin, body)
            : (borrows is { } at ? this.FixedWithNoCandidate(origin, at) : this.FixedWithNoEntry(origin) || CasedValue(this.Region(origin))) && !EnclosingAtom(origin, body);
    }

    // SPEC 15.3.6: whether `origin` is a region of `body` without a candidate that a variable's candidate may name itself, a `let` local's or, "in
    // every rule" as one, a shared raw Borrow's: it is a bound of each region that outlives it (NodeOf) and takes part in its candidate (LeaveOut),
    // "gives itself as a choice", and is no "end of a chain", so no choice of an operand that outlives it (OwnEnds).
    private bool Stands(BoundOrigin origin, ExecutableBody body, BorrowPattern? borrows) => origin.Kind != OriginKind.Intersection && !origin.Exclusive && this.OrderedByBody(origin, body, borrows);

    // SPEC 15.3.6: whether `end` stands, or each operand of it does, so that EndsIn asks the exclusion whether it takes part, a meet whole: it takes none
    // where no operand does (TakesNoPart) and none leads on to another choice (LeadsOn). It reads Stands, the fact that the exclusion reads
    // (Candidateless), and decides neither itself.
    private bool EachStands(BoundOrigin end, ExecutableBody body, BorrowPattern? borrows)
    {
        for (var i = 0; i < end.Operands.Count; i++)
        {
            if (!this.Stands(end.Operands[i], body, borrows))
            {
                return false;
            }
        }

        return end.Operands.Count != 0 || this.Stands(end, body, borrows);
    }

    // SPEC 15.3.6 ("a meet once for each choice of its operands"; "every variable on that reading cycle ... takes its own candidate, in which a
    // bound that is another of them stays that variable, its candidate not read in turn"), 15.6.5: the ends of `region` in `into` from
    // `start`, once per choice of their operands: while an operand of an end gives others in place of itself (OwnEnds), the meet of
    // the others with each of those, a meet being one end and read on, stands in the end's place, none where it has none. A choice that names
    // every operand of an end met before, or the region itself, lies within it and is not read again: so an operand being read gives nothing,
    // and the reading ends, each set of the body's atoms being an end once. An end is the set of its atoms' numbers here, `static` none, and
    // an Origin again only where no operand of it gives more; each operand is asked once. `ownCandidate` names which of 15.3.6's readings
    // `region`'s bounds are for: false, its own variable's, where such an operand gives its candidate too where that stands (StandingCandidate);
    // true, the candidate of an operand that gives its own ends (StandingCandidate's bounds), where each gives its ends alone, "its candidate
    // not read in turn".
    private void Choices(BoundOrigin region, Koto? body, BorrowPattern borrows, List<RegionEntry> into, int start, bool ownCandidate)
    {
        var scratch = this.RentRegionScratch();
        try
        {
            var (atoms, own, met, open) = (scratch.Atoms, scratch.Own, scratch.Met, scratch.Choices);
            met.Add(SetOf(region));
            for (var i = into.Count - 1; i >= start; i--)
            {
                open.Add(SetOf(into[i].Origin));
            }

            met.AddRange(open);
            into.RemoveRange(start, into.Count - start);
            while (open.Count != 0)
            {
                var (end, at, atom) = (open[^1], open.Count - 1, -1);
                open.RemoveAt(at);
                do
                {
                    atom = end.Next(atom + 1);
                }
                while (atom >= 0 && !Gives(atom));

                if (atom < 0)
                {
                    var meet = BoundOrigin.Static;
                    for (var i = end.Next(0); i >= 0; i = end.Next(i + 1))
                    {
                        meet = this.Meet(meet, atoms[i].Atom);
                    }

                    into.Add(new(meet, BorrowPattern.None));
                    continue;
                }

                var (rest, choices) = (end.Toggle(atom), 0);
                for (var o = atoms[atom].Start; o < atoms[atom].End; o++)
                {
                    choices += LiesWithin(rest.Union(own[o]), CollectionsMarshal.AsSpan(met)) ? 0 : 1;
                }

                for (var o = atoms[atom].Start; o < atoms[atom].End; o++)
                {
                    var choice = choices > 1 ? Joined(rest, own[o]) : rest.Union(own[o]);
                    if (!LiesWithin(choice, CollectionsMarshal.AsSpan(met)))
                    {
                        met.Add(choice);
                        open.Insert(at, choice);
                    }
                }
            }
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        // The numbers of `origin`'s atoms, each given at its first meeting.
        OrdinalSet SetOf(BoundOrigin origin)
        {
            var (set, count) = (default(OrdinalSet), origin.Kind == OriginKind.Intersection ? origin.Operands.Count : origin.Kind == OriginKind.Static ? 0 : 1);
            for (var i = 0; i < count; i++)
            {
                var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
                if (!scratch.Index.TryGetValue(atom, out var number))
                {
                    scratch.Index.Add(atom, number = scratch.Atoms.Count);
                    scratch.Atoms.Add((atom, Unvisited, 0));
                }

                set = set.Toggle(number);
            }

            return set;
        }

        // `rest` met with `choice`, without each fixed or finite Origin of `choice` proven to outlive one of `rest`: the same Origin (SPEC 15.2.2), so
        // a ring whose regions each have such an end reads one end, not one for each region. Asked where an operand leaves more than one choice,
        // as one alone multiplies no end; each pair is proven once.
        OrdinalSet Joined(OrdinalSet rest, OrdinalSet choice)
        {
            var joined = rest;
            for (var a = choice.Next(0); a >= 0; a = choice.Next(a + 1))
            {
                var adds = rest.Next(a) != a;
                for (var b = adds && IsEnd(a) ? rest.Next(0) : -1; adds && b >= 0; b = rest.Next(b + 1))
                {
                    if (IsEnd(b) && !scratch.Apart.TryGetValue((a, b), out adds))
                    {
                        var (longer, shorter) = (scratch.Atoms[a].Atom, scratch.Atoms[b].Atom);
                        scratch.Apart.Add((a, b), adds = !this.EndOutlives((longer, longer), (shorter, shorter), region, borrows));
                    }
                }

                joined = adds ? joined.Toggle(a) : joined;
            }

            return joined;
        }

        bool IsEnd(int number) => FixedIn(scratch.Atoms[number].Atom, region.Body) || BodyLocalIn(scratch.Atoms[number].Atom, region.Body);

        // Whether the atom numbered `number` gives its own ends, asked at its first reading: they are Own's [Start, End) then, else End is below Start.
        bool Gives(int number)
        {
            var (atom, first, last) = scratch.Atoms[number];
            if (first == Unvisited)
            {
                (first, last) = (scratch.Own.Count, -1);
                if (this.OwnEnds(atom, region, body, borrows, scratch.Work))
                {
                    if (!ownCandidate && this.StandingCandidate(atom, region, body, borrows) is { } candidate)
                    {
                        scratch.Work.Add(candidate);
                    }

                    foreach (var end in scratch.Work)
                    {
                        scratch.Own.Add(SetOf(end));
                    }

                    last = scratch.Own.Count;
                }

                scratch.Atoms[number] = (atom, first, last);
            }

            return last >= first;
        }

        // Whether `choice` names every atom of one of `ends`, the last met first, as an end that it repeats is often the one being read.
        static bool LiesWithin(OrdinalSet choice, ReadOnlySpan<OrdinalSet> ends)
        {
            for (var i = ends.Length - 1; i >= 0; i--)
            {
                if (choice.Contains(ends[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.6.5, 15.3.6: whether `operand`, of an end of `region`, gives its own ends in the case: one on `region`'s reading cycle
    // (OnRegionCycle), or one that has no candidate there, whatever its own row (HasCandidate); they are then `own`: each end that its chains
    // reach there, kept or not (GatheredEnds; that walk reads no candidate, so it cannot come back to `region`), but one that lies within it
    // (LeadsUp, as EndsIn leaves it out), so that every value read for them lies past the cycle in the partition (ReadingCycle's edges), and a
    // region that stands, no end of a chain (Stands). With none its meet is no bound. Any other operand gives itself: one with a candidate, read in turn by
    // its value (LongerRead), and a `let` region without one (the owner's O-813 (A)).
    private bool OwnEnds(BoundOrigin operand, BoundOrigin region, Koto? body, BorrowPattern borrows, List<BoundOrigin> own)
    {
        if (!this.OnRegionCycle(operand, region, body, borrows) &&
            !(FollowedIn(operand, region.Body) && this.ReadsVarPath(operand, this.Region(operand)) && !this.HasCandidate(operand, borrows)))
        {
            return false;
        }

        own.Clear();
        this.GatheredEnds(this.ChainsOf(operand, region, body, borrows), borrows, own);
        for (var i = own.Count - 1; i >= 0; i--)
        {
            if (this.Stands(own[i], region.Body, borrows) || this.LeadsUp(own[i], operand, body, borrows))
            {
                own.RemoveAt(i);
            }
        }

        return true;
    }

    // SPEC 15.3.6: whether `region`, a region variable on the `var` path, has a candidate in the case whose borrows are `borrows`: where it reads its
    // lower bounds, one entry over that case's up-set (OperandAbove: a larger case without one leaves it none), else by its upper ones
    // (HasUpperCandidate), a variable met that reads its lower bounds judged by its own reader.
    private bool HasCandidate(BoundOrigin region, BorrowPattern borrows)
        => this.ReadsLowers(region, borrows) ? this.OperandAbove(region, borrows) is not null : this.HasUpperCandidate(region, borrows & this.PairMask(region));

    // SPEC 15.3.6: whether `region`, read by its upper bounds in the case, has a candidate by them, so that it reads its bounds (CaseAtoms) and nothing
    // stands in its place as an operand (OwnEnds); or has no position there (AtNoPosition), so that it is no operand.
    private bool HasUpperCandidate(BoundOrigin region, BorrowPattern borrows)
        => this.AtNoPosition(region, borrows) || (this.HasCandidateBy(region, false, borrows) && this.CandidateLasts(region));

    // SPEC 8.1.2, 15.3.6 ("a pair layer's outer Origin is a position only in the cases where its binder is a borrow"): whether `region` has positions,
    // but none in the case whose borrows are `borrows` (RegionRow.ExistsIn).
    private bool AtNoPosition(BoundOrigin region, BorrowPattern borrows)
        => this.Region(region) is { } row && row.Row != default && !row.Row.ExistsIn(borrows);

    // SPEC 15.6.5 ("An operand that is an inferred region with a candidate ... also gives that candidate as a choice, as one Origin"), 15.3.6 ("every
    // variable on that reading cycle ... takes its own candidate, in which a bound that is another of them stays that variable, its candidate not
    // read in turn"): the candidate of `operand`, which gives its own ends (OwnEnds: on the reading cycle of `region`, or with no one Origin over
    // the case's up-set, which a larger case without one leaves it), in the case alone, where it is none of the operand's ends: a region that
    // stands; null with none. In its bounds each operand gives its own ends alone, so it reads no other such candidate, and one row holds it for
    // every region that asks (standingRows, kept as strongestRows). Asked only where the operand outlives a region that stands; null where its
    // upper bounds alone form its candidate (CovariantIn): what its chains reach is then none.
    private BoundOrigin? StandingCandidate(BoundOrigin operand, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        var (set, stands) = (this.ChainsOf(operand, region, body, borrows), false);
        for (var i = set.Start; !stands && i < set.Start + set.Count; i++)
        {
            stands = this.Stands(this.keptEnds[i].End, region.Body, borrows);
        }

        if (!stands || this.CovariantIn(operand, borrows))
        {
            return null;
        }

        this.KeepTable();
        var (key, at, holds) = ((operand, borrows), this.tableAt, this.TableHolds());
        if (!holds || !this.standingRows.TryGetValue(key, out var candidate))
        {
            var (ends, start) = (this.valueAtoms, this.valueAtoms.Count);
            this.EndsIn(operand, body, borrows, ends, true);
            candidate = this.StrongestOf(start, operand, body, borrows).End is { } end && this.Stands(end, region.Body, borrows) ? end : null;
            ends.RemoveRange(start, ends.Count - start);
            if (holds && this.TableHolds() && this.tableAt == at)
            {
                this.standingRows.TryAdd(key, candidate);
            }
        }
        else
        {
            Debug.Assert(this.Recomputes(candidate, (operand, region, body, borrows), static (b, s) => b.StandingCandidate(s.operand, s.region, s.body, s.borrows)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
        }

        return candidate;
    }

    // Whether `end`, an end of `region`, names an operand on `region`'s reading cycle in the case (Choices; StrongestEnd's assertion).
    private bool NamesRingOperand(BoundOrigin end, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        for (var i = 0; end.Kind == OriginKind.Intersection && i < end.Operands.Count; i++)
        {
            if (this.OnRegionCycle(end.Operands[i], region, body, borrows))
            {
                return true;
            }
        }

        return false;
    }

    // RegionEnds' ends as the walk keeps them, appended to `into`.
    private void ReadEnds(BoundOrigin region, BorrowPattern borrows, List<RegionEntry> into)
    {
        if (this.ReadsLowers(region, borrows))
        {
            this.EndsIn(region, this.RegionBody(region), borrows & this.PairMask(region), into, false);
        }
    }

    // SPEC 15.3.6: whether `region` is on the `var` path and reads its lower bounds in the case whose borrows are `borrows` (CaseLowers).
    private bool ReadsLowers(BoundOrigin region, BorrowPattern borrows) => this.RowIn(region, borrows).Lowers;

    // Whether `region` is on the `var` path and its variable covariant in the case whose borrows are `borrows`: no lower bound forms its candidate
    // there, also where its upper ones reach nothing.
    private bool CovariantIn(BoundOrigin region, BorrowPattern borrows) => this.RowIn(region, borrows).At == OriginVariance.Covariant;

    // The position of `region`'s variable in the case whose borrows are `borrows` (CasePosition) and its direction there (CaseLowers), over the
    // rows alone; Unused and false off the `var` path (ReadsVarPath).
    private (OriginVariance At, bool Lowers) RowIn(BoundOrigin region, BorrowPattern borrows)
    {
        if (!this.ReadsVarPath(region, this.Region(region)))
        {
            return default;
        }

        var (body, sets, (members, variables, at)) = (this.RegionBody(region), this.caseSets.Count, this.BeginOutlivesRun());
        try
        {
            this.OutlivesCycles(region, body);
            var variable = this.regionVariables[region];
            var set = this.CaseSet(region, variable, body, borrows);
            return (this.CasePosition(set), this.CaseLowers(set, variable, body));
        }
        finally
        {
            this.EndCaseSets(sets, at);
            this.EndOutlivesRun(members, variables, at);
        }
    }

    // The ends of `into` from `start` completed as a judging reader reads them; whether there is one.
    private bool CompleteEnds(List<RegionEntry> into, int start)
    {
        for (var i = start; i < into.Count; i++)
        {
            into[i] = new(this.ResolveReceiver(this.CompletedOrigin(into[i].Origin)), BorrowPattern.None);
        }

        return into.Count != start;
    }

    // SPEC 15.6.5 ("A fixed Origin contains every point of the body"): whether end `a` outlives end `b` in the case, each with its read (ReadEnd
    // at the case): `a` is fixed in the region's body and `b` is finite there or a meet with
    // a finite operand, or the case's premises or the body's relations prove it (OrderedInBody). The one comparison of two ends.
    private bool EndOutlives((BoundOrigin? End, BoundOrigin? Read) a, (BoundOrigin? End, BoundOrigin? Read) b, BoundOrigin region, BorrowPattern borrows)
        => (BodyLocalIn(b.End!, region.Body) && FixedIn(a.End!, region.Body)) ||
            this.OrderedInBody(a.Read!, b.Read!, region, borrows);

    // `end`, an end of `region`, with its read in the case (LongerRead).
    private (BoundOrigin? End, BoundOrigin? Read) ReadEnd(BoundOrigin end, BoundOrigin region, Koto? body, BorrowPattern borrows)
        => (end, this.LongerRead(end, region, body, borrows));

    // `origin`, an end of `region`, as a comparison of ends in the case whose borrows are `borrows` reads it (SPEC 15.3.6: "a bound that is
    // another variable is that variable, whose own candidate is read in turn"; 8.15.2; RS-6a c3 R1 (a)): an Origin it outlives there and in
    // each case of the request that case stands for, whose bits count the binders of each region so read (RegionTable.Binders). A region
    // fixed in the body as its longer end in its own (ValueAt: a call's region fixed at its call as its value there), a meet with each region
    // of the body among its operands as its value there in the case alone, in turn (OperandsAt; M's rs-6a ruling 9, rs-6g ruling 03:0x B1), a
    // call's region the call-fixed column's row (SourcesAreValue), itself where it has none there (15.3.6: a region with no candidate; a `let`
    // region with no candidate or a raw anchor, never by its sources: PLAN G2191). An operand on `region`'s reading cycle is read so too (RS-4b R1, M's rs-4b ruling 12.2): where the meet is gathered,
    // EndsIn has read it per choice already, and elsewhere (an upper meet of a larger case, a floor entry) its own read ends, as its own
    // ends read `region` per choice.
    private BoundOrigin LongerRead(BoundOrigin origin, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            if (!IsLocalRegion(origin))
            {
                return origin;
            }

            var limited = this.limitedRead;
            this.limitedRead = null;
            var value = this.ValueAt(origin, CaseSet(borrows, BorrowPattern.All), OriginVariance.Contravariant, origin.Body);
            value = this.limitedRead is null ? value : null;
            this.limitedRead = limited;
            return value ?? origin;
        }

        return this.OperandsAt(origin, region, borrows);
    }

    // SPEC 15.3.6, 15.4.4 (PLAN G2191; rs-6g ruling 03:0x B1): the value of `operand`, a meet operand followed in the body, in the case whose
    // borrows are `borrows` alone (RegionTable.At over that one case): a call's region the call-fixed column's row, floored by its own case
    // (SourcesAreValue: its sources' meet there); null for a `let` region with no candidate or a raw anchor, never read by its sources, and
    // for a region with no value there, so the reader keeps the operand. The one read of a meet's operand in one case (over an up-set: OperandAbove).
    private BoundOrigin? OperandAt(BoundOrigin operand, BorrowPattern borrows) => this.Table.At(operand, CaseSet(borrows, BorrowPattern.All));

    // SPEC 15.3.6 (PLAN G2267, W-612's OutlivesOpenMeets; rs-6g ruling 12-20 09:32): the entry of `operand`, a meet operand followed in the body,
    // over every case at or above the case whose borrows are `borrows` (RegionTable.At over that case's up-set); null where it has no one entry
    // over them, so the operand stays open in that case or a larger one. The one read of a meet's operand over an up-set (IsOpen, HasCandidate).
    // Where the up-set's other bits change no row of it (RequestBinders), the request is that case alone, its row OperandAt's: one solve per
    // operand and case where the two reads agree.
    private BoundOrigin? OperandAbove(BoundOrigin operand, BorrowPattern borrows)
    {
        var cases = CaseSet(borrows, BorrowPattern.None);
        return this.RequestBinders(operand, cases.Free).IsNone ? this.OperandAt(operand, borrows) : this.Table.At(operand, cases);
    }

    // SPEC 15.6.5 ("as one Origin, the regions it names read in turn"): `origin`, a meet that `region` outlives, with each operand followed in the
    // body as its value in the case (OperandAt), at every level, so that no region with a candidate is left in it. Each Origin is read once, so
    // the reading ends whatever the values name; one without a value, or that its value names, stays, and `origin` itself where no operand has
    // one (R7-M447: an unchanged meet forms none). A value none of whose operands is followed is met whole, not operand by operand: n ends over
    // one `var` cycle read its value, a meet of n Origins, n times (PLAN G2208).
    private BoundOrigin OperandsAt(BoundOrigin origin, BoundOrigin region, BorrowPattern borrows)
    {
        var (scratch, meet, changed) = (this.RentRegionScratch(), BoundOrigin.Static, false);
        try
        {
            var work = scratch.Work;
            AddAtoms(work, origin);
            for (var i = 0; i < work.Count; i++)
            {
                if (FollowedIn(work[i], region.Body) && this.OperandAt(work[i], borrows) is { } value && !HoldsOrigin(value, work[i]))
                {
                    for (var j = 0; !changed && j < i; j++)
                    {
                        meet = this.Meet(meet, work[j]);
                    }

                    changed = true;
                    if (NamesFollowed(value, region.Body))
                    {
                        AddAtoms(work, value);
                    }
                    else
                    {
                        meet = this.Meet(meet, value);
                    }
                }
                else if (changed)
                {
                    meet = this.Meet(meet, work[i]);
                }
            }

            return changed ? meet : origin;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }
    }

    // SPEC 15.3.6 (`a outlives (a and b)`): whether `end`, a meet or a call's region, lies within `region` whatever its value is: an operand, or
    // the call's region, leads up to the region by the upper bounds present in the case, so the relation to it follows from the others. A
    // finite Origin alone never does, though the region is a bound of it. Nor does a meet by an operand that the body alone orders (OrderedByBody):
    // that one may take no part in the region's candidate, and "it stays an operand of a meet that names it".
    private bool LeadsUp(BoundOrigin end, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        if (end.Kind != OriginKind.Intersection && !this.FixedAtCall(end))
        {
            return false;
        }

        var scratch = this.RentRegionScratch();
        try
        {
            var work = scratch.Work;
            for (var k = end.Operands.Count == 0 ? -1 : 0; k < end.Operands.Count; k++)
            {
                if (k < 0 || !this.OrderedByBody(end.Operands[k], region.Body, borrows))
                {
                    Add(k < 0 ? end : end.Operands[k]);
                }
            }

            for (var i = 0; i < work.Count; i++)
            {
                if (ReferenceEquals(work[i], region))
                {
                    return true;
                }

                this.OriginProofMetrics?.CandidateStep();
                var row = this.Region(work[i]);
                for (var p = 0; row is not null && p < row.Parents.Count; p++)
                {
                    if (row.Parents[p].Condition.PresentIn(borrows) && this.SlotsAlone(row.Parents[p].Through, borrows))
                    {
                        Add(this.ReadTarget(row.Parents[p].Origin, body, borrows));
                    }
                }
            }

            return false;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        void Add(BoundOrigin origin)
        {
            for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
            {
                var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin;
                if (InnerNodeIn(atom, region.Body) && !scratch.Work.Contains(atom))
                {
                    scratch.Work.Add(atom);
                }
            }
        }
    }

    // An Origin recorded on a row as the region's own body reads it in the case whose borrows are `borrows` (rule B's read at a case;
    // RS-7c): its receivers resolved, a `let` region of `body` as its value there (RegionValueIn), one of `body` that waits to publish a
    // value read from another region as that value (WaitingValue).
    private BoundOrigin ReadTarget(BoundOrigin origin, Koto? body, BorrowPattern borrows)
        => this.RegionValueIn(this.WaitingValue(this.ResolveReceiver(this.CompletedOrigin(origin)), body), body, borrows);

    // The kept set of `node`, an inner node of `asked`'s body, in the case whose borrows are `borrows` (within the pair binders), walked where it
    // is not kept (KeepTable). Its ends are read before any other walk starts.
    private ChainSet ChainsOf(BoundOrigin node, BoundOrigin asked, Koto? body, BorrowPattern borrows)
    {
        this.KeepTable();
        if (!this.endIndex.TryGetValue((node, borrows), out var set))
        {
            this.VisitChains(node, asked, body, borrows);
            set = this.endIndex[(node, borrows)];
        }

        return this.endSets[set];
    }

    // ChainsOf's walk: Tarjan's strongly connected sets from `node` over the relations present in the case between inner nodes, each closed as a
    // set (CloseChains). Each region is visited once per case and graph, counted (CandidateSteps). Returns the low link, a endStack
    // position.
    private int VisitChains(BoundOrigin node, BoundOrigin asked, Koto? body, BorrowPattern borrows)
    {
        var own = this.endStack.Count;
        var (low, row) = (own, this.Region(node));
        this.endStack.Add(node);
        this.endIndex[(node, borrows)] = ~own;
        this.OriginProofMetrics?.CandidateStep();
        for (var i = 0; row is not null && i < row.BelowCount; i++)
        {
            var target = row.Below(i);
            if (target.Condition.PresentIn(borrows) && this.ReadTarget(target.Origin, body, borrows) is { Kind: not OriginKind.Intersection } read &&
                InnerNodeIn(read, asked.Body) && this.endIndex.GetValueOrDefault((read, borrows), Unvisited) is < 0 and var entry)
            {
                low = Math.Min(low, entry == Unvisited ? this.VisitChains(read, asked, body, borrows) : ~entry);
            }
        }

        if (low == own)
        {
            this.CloseChains(own, asked, body, borrows);
        }

        return low;
    }

    // Closes endStack's range from `own` as one set: the ends its members' relations present in the case lead to (SPEC 15.6.5): each Origin
    // that is fixed in the body, finite there or a meet, a region fixed at its call, a solved one its `let` holds included (PLAN G1921;
    // O-751 (a)), and one that stands (Stands), which is followed too; those of each set reached. Any other inferred
    // region is followed alone; one resting on a failure is no end (Resting). Where one end that names
    // no region of the body is proven by the premises to outlive each other such one, it stands for them, in a nested body too; the set is kept
    // for every region that asks, so never by the body's relations, which OrderedInBody asks for one region (StrongestOf); a finite end
    // that a fixed one contains (EndOutlives) stays, as no premise tells a nested body so. One that names a region is compared where it is
    // asked (StrongestEnd), as its region's set may be open here, and so is a region that stands, which may take no part there. The tie rule (ruling 23.1): the ends are ordered by the length of the
    // shortest path to them, a set's own bound first, `static` before another at the same length, and of equal ones the first stands. The
    // ends it does not keep, and a link to each set it reaches (the reached node, length 0), are stored after the kept ones
    // (ChainSet.Gathered; ChainEnds, RegionTable.Binders).
    private void CloseChains(int own, BoundOrigin asked, Koto? body, BorrowPattern borrows)
    {
        var (ends, start, resting, conditions, passed, owns) = (this.gatheredEnds, this.gatheredEnds.Count, default(BoundOrigin), BorrowPattern.None, this.passedEnds.Count, false);
        for (var m = own; m < this.endStack.Count; m++)
        {
            var row = this.Region(this.endStack[m]);
            for (var i = 0; row is not null && i < row.BelowCount; i++)
            {
                var target = row.Below(i);
                conditions |= target.Condition | this.EntryConditions(target.Origin, body);
                if (!target.Condition.PresentIn(borrows))
                {
                    continue;
                }

                owns |= target.Own;
                var read = this.ReadTarget(target.Origin, body, borrows);
                var node = this.NodeOf(read, asked.Body, borrows);
                var inner = (node & RelationNode.Inner) != 0;
                if ((node & RelationNode.End) != 0)
                {
                    Add(read, 1);
                }
                else if (!inner)
                {
                    resting ??= read;
                }

                if (inner && this.endIndex[(read, borrows)] is >= 0 and var closed)
                {
                    var set = this.endSets[closed];
                    (resting, conditions, owns) = (resting ?? set.Resting, conditions | set.Conditions, owns || set.Own);
                    for (var k = set.Start; k < set.Start + set.Count; k++)
                    {
                        Add(this.keptEnds[k].End, this.keptEnds[k].Length + 1);
                    }

                    this.passedEnds.Add((read, 0));
                }
            }
        }

        var (end, longest) = (ends.Count, -1);
        for (var i = start + 1; i < end; i++)
        {
            for (var j = i; j > start && Rank(ends[j]) < Rank(ends[j - 1]); j--)
            {
                (ends[j], ends[j - 1]) = (ends[j - 1], ends[j]);
            }
        }

        for (var i = start; i < end; i++)
        {
            longest = ComparedLater(ends[i].End) || (longest >= 0 && Outlives(longest, i)) ? longest : i;
        }

        for (var i = start; longest >= 0 && i < end; i++)
        {
            longest = i == longest || ComparedLater(ends[i].End) || Outlives(longest, i) ? longest : -1;
        }

        var first = this.keptEnds.Count;
        for (var i = start; i < end; i++)
        {
            (longest < 0 || i == longest || ComparedLater(ends[i].End) ? this.keptEnds : this.passedEnds).Add(ends[i]);
        }

        var kept = this.keptEnds.Count - first;
        this.keptEnds.AddRange(CollectionsMarshal.AsSpan(this.passedEnds)[passed..]);
        this.passedEnds.RemoveRange(passed, this.passedEnds.Count - passed);
        ends.RemoveRange(start, ends.Count - start);
        for (var m = own; m < this.endStack.Count; m++)
        {
            this.endIndex[(this.endStack[m], borrows)] = this.endSets.Count;
        }

        var members = this.endMembers.Count;
        foreach (var member in CollectionsMarshal.AsSpan(this.endStack)[own..])
        {
            if (member.Kind == OriginKind.Inference && (this.NodeOf(member, asked.Body, borrows) & RelationNode.End) == 0)
            {
                this.endMembers.Add(member);
            }
        }

        this.endStack.RemoveRange(own, this.endStack.Count - own);
        this.endSets.Add(new(first, kept, this.keptEnds.Count - first, resting, conditions, members, this.endMembers.Count - members, owns));

        void Add(BoundOrigin origin, int length)
        {
            for (var i = start; i < ends.Count; i++)
            {
                if (ReferenceEquals(ends[i].End, origin))
                {
                    ends[i] = (origin, Math.Min(length, ends[i].Length));
                    return;
                }
            }

            ends.Add((origin, length));
        }

        bool ComparedLater(BoundOrigin end) => NamesBodyRegion(end, asked.Body) || this.Stands(end, asked.Body, borrows);

        bool Outlives(int a, int b) => this.ProvesOriginOutlives(
            this.LongerRead(ends[a].End, asked, body, borrows), this.LongerRead(ends[b].End, asked, body, borrows), asked.Binder!, asked.Body, borrows);

        static int Rank((BoundOrigin End, int Length) end) => (2 * end.Length) + (ReferenceEquals(end.End, BoundOrigin.Static) ? 0 : 1);
    }

    // A closed set of the walk (ChainsOf): its kept ends, the range of keptEnds from Start, then to Gathered the ends it gathered and did not
    // keep and, with length 0, a link to each set it reaches (the reached node: what its comparisons may read in another case, ChainEnds),
    // the first end met that rests on a failure, the Conditions of every relation met from it, present in its case or not, and the regions of
    // the variable it is (the range of endMembers; EndsIn's exclusion).
    private readonly record struct ChainSet(int Start, int Count, int Gathered, BoundOrigin? Resting, BorrowPattern Conditions, int Members, int MemberCount, bool Own);
}
