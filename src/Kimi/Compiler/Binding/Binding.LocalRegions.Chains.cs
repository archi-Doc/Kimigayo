// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The one walk for lower bounds (SPEC 15.3.6, 15.6.5; the owner's O-730 (A)): the chain ends of a region solved from its lower bounds (a `var`
// region reading them in a case, CaseLowers), and what each reader takes from them.
// Inputs: the region graph (LocalRegion.Targets and MeetTargets, each with its Condition) and the premises of a case. Outputs: the kept ends
// per (region, case) (ChainsOf), the strongest of them in a case (StrongestEnd) with the floor a Closure is told, the two ends of a request
// (ChainCandidate), all of them for a reader of the region's own body (RegionEnds) and the regions on the path to the candidate
// (PathRegions).
// Invariants: a region outlives each of its ends in every case above the one it is read in, since a present relation stays present; an end is
// a fixed Origin, a finite Origin of the body or a meet, each once; the ends hold for one graph version. Each comparison of two ends reads
// both at its own case (LongerRead), and a request's bits count the binders of each region it so reads (RegionTable.Binders; RS-6a c3 R1). A read
// ends: a meet end's operand on the reading cycle of the region asked in the case is read through its chain ends, which read no
// candidate, one end per choice (EndsIn; RS-4b R1); any other operand is read at its own case as every LongerRead reader reads it.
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
    // the sets it reaches, while it closes. The walk is the region table's (TableHolds, KeepTable):
    // kept where it holds, and while it does not, nothing is kept past a request, as premises are still formed.
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern Borrows), int> endIndex = new();
    private readonly List<ChainSet> endSets = new();
    private readonly List<(BoundOrigin End, int Length)> keptEnds = new();
    private readonly List<(BoundOrigin End, int Length)> gatheredEnds = new();
    private readonly List<(BoundOrigin End, int Length)> passedEnds = new();
    private readonly List<BoundOrigin> endStack = new();

    // Whether `region` reads its lower bounds in the case whose borrows are `borrows` and has some (RegionEnds).
    internal bool HasLowerEnds(BoundOrigin region, BorrowPattern borrows)
    {
        var start = this.valueAtoms.Count;
        var ends = this.RegionEnds(region, borrows, this.valueAtoms);
        this.valueAtoms.RemoveRange(start, this.valueAtoms.Count - start);
        return ends;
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

    // SPEC 15.6.5 ("each region that candidate reaches, or that lies on a path from the region to that candidate, is read in turn"), 8.15.2:
    // the region variables of the body that the candidate of `region` in the case whose borrows are `borrows` names, or that lie on a path to
    // it there, appended to `into`: each inner node of the region's set there, and each one reached from the path whose set holds the
    // candidate over a shorter path (the tie rule, ruling 23.1: the path is a shortest one, so an end equal to the candidate over another path
    // reads no region in turn). The case alone decides, whatever a larger one has. None where the region reads its upper bounds there or has
    // no candidate, or where that names a call region still forming. Read once no body is being bound, so the kept walk stays.
    internal void PathRegions(BoundOrigin region, BorrowPattern borrows, List<BoundOrigin> into)
    {
        if (!this.ReadsVarPath(region, this.Region(region)))
        {
            return;
        }

        var (body, sets, (members, variables, at)) = (this.RegionBody(region), this.caseSets.Count, this.BeginOutlivesRun());
        try
        {
            this.OutlivesCycles(region, body);
            var (variable, k) = (this.regionVariables[region], borrows & this.EveryBorrow(region.Binder!));
            if (!this.CaseLowers(this.CaseSet(region, variable, body, borrows), variable, body) ||
                this.StrongestEnd(region, body, k) is not ({ } candidate, _) || this.FormingCallRegion(candidate))
            {
                return;
            }

            for (var i = 0; candidate.Kind == OriginKind.Intersection && i < candidate.Operands.Count; i++)
            {
                if (RegionVariable(candidate.Operands[i]))
                {
                    into.Add(candidate.Operands[i]);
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
        var read = BoundOrigin.Static;
        for (var i = 0; i < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); i++)
        {
            var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
            read = this.Meet(read, this.CaseEnds(atom, borrows) is ({ } value, _, true) ? value : atom);
        }

        return read;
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

    // Each inner node of `body`'s chains (InnerNodeIn) that `origin` is or names, appended to the scratch's Work once (its Index).
    private static void QueueInnerNodes(RegionScratch scratch, BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; i < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); i++)
        {
            var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
            if (InnerNodeIn(atom, body) && scratch.Index.TryAdd(atom, scratch.Work.Count))
            {
                scratch.Work.Add(atom);
            }
        }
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
    // cases k | s for each s within u, the set's Free bits RegionTable.Binders names (no other bit changes a case): every bit above k for an
    // up-set, none for a class whose F covers them. Value: the strongest end at k, where every case k | s has a candidate: its own strongest end, or, where
    // the variable reads its upper bounds there, their meet, proven to outlive it; each comparison reads both ends at its own case (RS-6a c3
    // R1 (a)). Value is an Origin the region outlives in every case of the request (PLAN G2175; SPEC 15.3.6, 15.6.5, 15.4.4): the end, or for an
    // end fixed at its call its k-read (its sources' meet at k, which a larger case only shortens) where each source absent at k is proven,
    // in its own case, to outlive it (OneValueAbove; SPEC 15.6.1: a premise some cases give holds in those; M's rs-6b ruling 25), else the
    // end itself, read in turn at each case. Every: an Origin that outlives the region in every case of the request: the one of k or of
    // k | u, or, where the direction changes with the case (so that a larger case need not have the longer one), of another case, proven to
    // outlive each case's in that case (that Origin read by CeilingRead); null otherwise.
    // Each such proof reads the Origin it publishes (RS-6b c2a rv4 R1): the one of k is L_k, the request's ceiling (its Value where floored:
    // the end, or a call-fixed end's k-read), read in each case k | s (ReadEnd) above that case's end, published as itself, or for a meet
    // as its CeilingRead over the up-set of k (RS-6a c3-3's temporary).
    private (BoundOrigin? Value, BoundOrigin? Every, bool Lowers) ChainCandidate(BoundOrigin member, int variable, Koto? body, (BorrowPattern Fixed, BorrowPattern Free) cases)
    {
        var (run, mask, borrows) = (this.outlivesVariables[variable], this.EveryBorrow(member.Binder!), cases.Fixed);
        var k = borrows & mask;
        var u = (cases.Free & mask).IsNone ? BorrowPattern.None : this.RegionBinders(member) & cases.Free;
        var least = this.StrongestEnd(member, body, k);
        if (least.End is null)
        {
            return (null, null, true);
        }

        // RequestEnds and the mixed arm below visit the non-empty s within u from u down (u less each step of Next ascending), so the Every
        // found first is the one of the largest such case, as before the type (RS-1 c3 keeps every loop's order). `high`: the top end as the
        // one Origin the fallback proves above each case's end; `ceiling`, a row lookup, comes first, as the cases read it (LeastIn).
        var ceiling = this.FixedAtCall(least.End) ? least.Read! : least.End;
        var chains = new ChainCases(this, member, variable, body, borrows, k, least, ceiling);
        var top = u.IsNone ? least : chains.End(u);
        var high = top.End is null || u.IsNone ? top : Ceiled(top, k | u);
        var value = ReferenceEquals(ceiling, least.End) || this.OneValueAbove(least.End, k, ceiling, least.End.Body) is true ? ceiling : least.End;
        var (all, exact, every) = this.RequestEnds(least, top, high, k, u, ref chains);
        if (!all)
        {
            return (null, null, true);
        }

        if (exact)
        {
            return (value, ceiling.Kind == OriginKind.Intersection ? this.CeilingRead(least.End, member, body, k) : ceiling, true);
        }

        // Where the direction changes with the case, another case's candidate may be the one that outlives each.
        var read = every.Read;
        for (var step = BorrowPattern.None; run.Uppers && read is null && u.Less(step) is { IsNone: false } s; step = step.Next(u))
        {
            var end = Ceiled(chains.End(s), k | s);
            read = this.EndOutlives(end, least, member, k) && Dominates(end) ? end.Read : null;
        }

        return (value, read, true);

        // `end`, read in the case `c`, as the one Origin the fallback proves above each case's end (CeilingRead).
        (BoundOrigin? End, BoundOrigin? Read) Ceiled((BoundOrigin? End, BoundOrigin? Read) end, BorrowPattern c)
            => (end.End, this.CeilingRead(end.End!, member, body, c));

        bool Dominates((BoundOrigin? End, BoundOrigin? Read) end)
        {
            for (var step = BorrowPattern.None; u.Less(step) is { IsNone: false } s; step = step.Next(u))
            {
                if (!this.EndOutlives(end, chains.End(s), member, k | s))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // A walk's cases (ChainCandidate) above k, `borrows & mask`, with `least` the strongest end at k and `ceiling` the request's ceiling: the
    // candidate of case k | s, read there: its strongest end where its case variable reads its lower bounds there (CaseLowers), else its upper
    // bounds' meet where it is proven to outlive the one at k read there (LongerRead), none otherwise; the ceiling read in that case (ReadEnd);
    // compared by the one comparison of two ends (EndOutlives).
    private readonly struct ChainCases(
        Binding binding, BoundOrigin member, int variable, Koto? body, BorrowPattern borrows, BorrowPattern k, (BoundOrigin? End, BoundOrigin? Read) least, BoundOrigin ceiling)
        : IRequestCases
    {
        public (BoundOrigin? End, BoundOrigin? Read) End(BorrowPattern s)
        {
            var at = binding.CaseSet(member, variable, body, borrows | s);
            if (binding.CaseLowers(at, variable, body))
            {
                return binding.StrongestEnd(member, body, k | s);
            }

            return binding.CaseValue(at, variable, body) is { } meet &&
                binding.OrderedInBody(binding.ShorterRead(meet, k | s), binding.LongerRead(least.End!, member, body, k | s), member, k | s)
                ? binding.ReadEnd(meet, member, body, k | s) : default;
        }

        public (BoundOrigin? End, BoundOrigin? Read) LeastIn(BorrowPattern s) => binding.ReadEnd(ceiling, member, body, k | s);

        public bool Outlives((BoundOrigin? End, BoundOrigin? Read) a, (BoundOrigin? End, BoundOrigin? Read) b, BorrowPattern borrows)
            => binding.EndOutlives(a, b, member, borrows);
    }

    // RowBinders' own bits for `member`, a `var` region of `variable` that may read its lower bounds (RegionTable.Binders' step for such a
    // row): its pair binders & the Conditions of the relations the walk meets and of what the variable's membership and direction depend on
    // (VariesBy and UpperConditions where it may read its upper bounds, else its Split), its upper bounds' atoms appended to `into`
    // (UpperConditions: an upper meet's operand is read in turn at a case, as CaseEnd's ReadEnd reads it; the column's closure, RegionBinders).
    private BorrowPattern ChainBits(BoundOrigin member, int variable, Koto? body, List<BoundOrigin> into)
    {
        var (run, mask) = (this.outlivesVariables[variable], this.EveryBorrow(member.Binder!));
        var others = run.Uppers ? this.VariesBy(variable) | this.UpperConditions(member, body, into) : run.Split;
        return (this.ChainsOf(member, member, body, mask).Conditions | others) & mask;
    }

    // What the comparisons of `member`'s request, a `var` region that may read its lower bounds, read in turn in any case (RowBinders' step;
    // M's rs-6b ruling 11), appended to `into`: each end its walk gathers in the case with every borrow, kept or not (ChainSet.Gathered),
    // with a meet end's own operands and an end fixed at its call with the operands of its sources' meet over every case (SourcesValue at
    // All: LocalRegionSources, kept per region-graph version and completed defaults); a meet end's operand stands for what EndsIn reads of
    // it, its own Binders covering its chain ends (RS-4b R1).
    private void ChainEnds(BoundOrigin member, Koto? body, List<BoundOrigin> into)
    {
        var (mask, start) = (this.EveryBorrow(member.Binder!), into.Count);
        this.GatheredEnds(this.ChainsOf(member, member, body, mask), mask, into);
        for (int i = start, ends = into.Count; i < ends; i++)
        {
            var read = into[i].Kind == OriginKind.Intersection ? into[i] : this.FixedAtCall(into[i]) ? this.SourcesValue(into[i], BorrowPattern.All) : null;
            for (var o = 0; read is not null && o < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); o++)
            {
                into.Add(read.Kind == OriginKind.Intersection ? read.Operands[o] : read);
            }
        }
    }

    // Every end that `set`, a walk with `borrows`, gathers, kept or not (ChainSet.Gathered), and those of each set it reaches, appended to
    // `into`: the one reading of a walk's chains (ChainEnds, Choices). A set the walk reaches is read once, through the link its reacher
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
        var (start, mask) = (into.Count, this.EveryBorrow(region.Binder!));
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
                    conditions |= row.Parents[p].Condition;
                    var start = atoms.Count;
                    this.BoundEntries(row.Parents[p].Origin, row.Parents[p].Condition, body, atoms);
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

    // The Conditions that the order of `region`'s ends may depend on in any case (OrderedInBody): where the body's relations join the region to
    // a raw Borrow's, those of every relation met, either way, through inner nodes, AddBodyRelations' among them; none where they join none.
    private BorrowPattern OrderConditions(BoundOrigin region)
    {
        var (conditions, raw, body, scratch) = (BorrowPattern.None, false, this.RegionBody(region), this.RentRegionScratch());
        try
        {
            QueueInnerNodes(scratch, region, region.Body);
            for (var i = 0; i < scratch.Work.Count; i++)
            {
                var row = this.Region(scratch.Work[i]);
                raw |= scratch.Work[i].Kind == OriginKind.Anchor;
                for (var b = 0; b < row?.Parents.Count + row?.BelowCount; b++)
                {
                    var (origin, condition) = b < row!.Parents.Count ? (row.Parents[b].Origin, row.Parents[b].Condition) : (row.Below(b - row.Parents.Count).Origin, row.Below(b - row.Parents.Count).Condition);
                    conditions |= condition;
                    QueueInnerNodes(scratch, this.ReadTarget(origin, body, BorrowPattern.All), region.Body);
                }
            }

            return raw ? conditions : BorrowPattern.None;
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
    // also what a nested body is told that the region outlives there (15.6.5): that end where it is fixed or finite, else, with none, each
    // fixed or finite end; a call's region with the meet of all its sources, which it outlives in every case. Kept where the region table
    // holds (strongestRows), read there where no floor is asked; Retention reads it
    // at each borrow pattern of its view (AddRegionMeet).
    private (BoundOrigin? End, BoundOrigin? Read) StrongestEnd(BoundOrigin region, Koto? body, BorrowPattern borrows, List<RegionEntry>? floor = null)
    {
        this.KeepTable();
        var (key, at, holds) = ((region, borrows), this.tableAt, this.TableHolds());
        if (holds && floor is null && this.strongestRows.TryGetValue(key, out var row))
        {
            return row;
        }

        this.OriginProofMetrics?.CaseSolve();
        var (ends, start) = (this.valueAtoms, this.valueAtoms.Count);
        this.EndsIn(region, body, borrows, ends);
        var count = ends.Count - start;
        for (var i = 0; i < count; i++)
        {
            var read = this.LongerRead(ends[start + i].Origin, region, body, borrows);
            ends.Add(new(read, BorrowPattern.None));
        }

        var held = this.StrongestOf(start, count, region, borrows);
        var strongest = held < 0 ? default : Pair(held);
        Debug.Assert(strongest.End is not { Kind: OriginKind.Intersection } meet || !this.NamesRingOperand(meet, region, body, borrows), "A gathered end names no operand on the region's reading cycle: EndsIn reads it per choice (InternalInvariant; RS-4b R1).");

        for (var i = 0; floor is not null && i < count; i++)
        {
            var end = ends[start + i].Origin;
            if (end.Kind != OriginKind.Intersection && (strongest.End is null || ReferenceEquals(end, strongest.End)))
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

        (BoundOrigin? End, BoundOrigin? Read) Pair(int i) => (ends[start + i].Origin, ends[start + count + i].Origin);
    }

    // SPEC 15.3.6 ("a lower bound proven to outlive every other lower bound"): of the `count` ends of valueAtoms from `start`, each compared as
    // the Origin `count` further on, the index of the one proven to outlive each other in the case whose borrows are `borrows`
    // (EndOutlives), the first of equals; -1 with none. One pass leaves the only end that may be it (MayBeCandidate), a second asks it: 2n
    // proofs.
    private int StrongestOf(int start, int count, BoundOrigin region, BorrowPattern borrows)
    {
        var held = count == 0 ? -1 : 0;
        for (var i = 1; i < count; i++)
        {
            held = this.MayBeCandidate(Pair(held).End!, region, borrows) && this.EndOutlives(Pair(held), Pair(i), region, borrows) ? held : i;
        }

        held = held >= 0 && this.MayBeCandidate(Pair(held).End!, region, borrows) ? held : -1;
        for (var i = 0; held >= 0 && i < count; i++)
        {
            held = i == held || this.EndOutlives(Pair(held), Pair(i), region, borrows) ? held : -1;
        }

        return held;

        (BoundOrigin? End, BoundOrigin? Read) Pair(int i) => (this.valueAtoms[start + i].Origin, this.valueAtoms[start + count + i].Origin);
    }

    // SPEC 15.3.6: whether `end`, one of `region`'s, may be its candidate. A meet may not that names a raw Borrow's region which the region
    // outlives and which takes part in its candidate (TakesPart): that region is no end (NodeOf) but a bound all the same, and the meet is not
    // proven to outlive it (PLAN G2477). It goes when such a region is an end itself (PLAN G2199 U4, G2458).
    private bool MayBeCandidate(BoundOrigin end, BoundOrigin region, BorrowPattern borrows)
    {
        for (var i = 0; end.Kind == OriginKind.Intersection && i < end.Operands.Count; i++)
        {
            var operand = end.Operands[i];
            if (operand.Kind == OriginKind.Anchor && this.LeadsUp(operand, region, this.RegionBody(region), borrows) && this.TakesPart(region, operand))
            {
                return false;
            }
        }

        return true;
    }

    // `region`'s ends in the case (ChainsOf), appended to `into`: its set's kept ones but a meet, or a call's region, that lies within the
    // region whatever its value is (LeadsUp); with none, the one that rests on a failure, so that no second record arises (23.1.2). The one
    // reader of a set's kept ends, so the one place R1 reads a ring (SPEC 15.3.6's reading-cycle sentence, 15.6.5's choices; RS-4b R1, M's
    // rs-4b ruling 17): a meet end once per choice of its operands on the region's reading cycle there (Choices), read once the walk has
    // closed, as an operand's own walk may reach a set still open.
    private void EndsIn(BoundOrigin region, Koto? body, BorrowPattern borrows, List<RegionEntry> into)
    {
        var (set, start) = (this.ChainsOf(region, region, body, borrows), into.Count);
        for (var i = set.Start; i < set.Start + set.Count; i++)
        {
            if (!this.LeadsUp(this.keptEnds[i].End, region, body, borrows))
            {
                into.Add(new(this.keptEnds[i].End, BorrowPattern.None));
            }
        }

        if (into.Count == start && set.Resting is { } resting)
        {
            into.Add(new(resting, BorrowPattern.None));
        }

        var raw = into.Count;
        for (var i = start; i < raw; i++)
        {
            this.Choices(into[i].Origin, region, body, borrows, into);
        }

        into.RemoveRange(start, raw - start);
    }

    // SPEC 15.6.5 (fixed and finite Origins, inferred regions), 15.3.6: what `origin`, met over `body`'s recorded relations, is to the walk for
    // lower bounds (CloseChains): one row per kind, the first that holds; the one place that decides it. A meet is no inner node; an Origin
    // resting on a failure is an end only where it is fixed or finite, so that no second record arises (23.1.2).
    private RelationNode NodeOf(BoundOrigin origin, ExecutableBody body)
    {
        // Ends: a fixed Origin (an enclosing body's region too), a Borrow's Origin, a call's region (its value is its sources), and a pending
        // Origin that rests on no failure. Any other inner node is followed only: a `var` region, a local input, an open call's, a `let` one,
        // an omitted Origin, a raw anchor.
        var inner = origin.Kind != OriginKind.Intersection && InnerNodeIn(origin, body) ? RelationNode.Inner : RelationNode.None;
        return FixedIn(origin, body) || BodyLocalIn(origin, body) || this.FixedAtCall(origin) ? RelationNode.End | inner
            : inner == RelationNode.None ? (this.Rests(origin) ? RelationNode.None : RelationNode.End)
            : inner;
    }

    // SPEC 15.3.6 ("every variable on that reading cycle ... takes its own candidate, in which a bound that is another of them stays that
    // variable, its candidate not read in turn"), 15.6.5 ("for each choice of one fixed or finite Origin per operand that a chain from it
    // reaches"): `end`, an end of `region`, appended to `into` once per choice of its operands on `region`'s reading cycle in the case
    // (OnRegionCycle): each fixed or finite Origin, or region fixed at its call, that the operand's chains reach there (every end of its walk
    // that is no meet, kept or not: GatheredEnds; that walk reads no candidate, so it cannot come back to `region`), each once, the other
    // operands as they are; none where such an operand reaches none. Any other end once, as it is.
    private void Choices(BoundOrigin end, BoundOrigin region, Koto? body, BorrowPattern borrows, List<RegionEntry> into)
    {
        var (scratch, rest, any) = (this.RentRegionScratch(), BoundOrigin.Static, false);
        try
        {
            var work = scratch.Work; // the products [0, p), the ends reached [p, r), the next products from r on
            for (var i = 0; end.Kind == OriginKind.Intersection && i < end.Operands.Count; i++)
            {
                var operand = end.Operands[i];
                if (!this.OnRegionCycle(operand, region, body, borrows))
                {
                    rest = this.Meet(rest, operand);
                    continue;
                }

                if (!any)
                {
                    work.Add(BoundOrigin.Static);
                    any = true;
                }

                var p = work.Count;
                this.GatheredEnds(this.ChainsOf(operand, region, body, borrows), borrows, work);
                var r = work.Count;
                scratch.Reads.Clear();
                for (var c = p; c < r; c++)
                {
                    if (work[c].Kind == OriginKind.Intersection || !scratch.Reads.Add(new(work[c], BorrowPattern.None)))
                    {
                        continue;
                    }

                    for (var q = 0; q < p; q++)
                    {
                        work.Add(this.Meet(work[q], work[c]));
                    }
                }

                work.RemoveRange(0, r);
            }

            if (!any)
            {
                into.Add(new(end, BorrowPattern.None));
                return;
            }

            foreach (var choice in work)
            {
                into.Add(new(this.Meet(choice, rest), BorrowPattern.None));
            }
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }
    }

    // Whether `meet`, an end of `region`, names an operand on `region`'s reading cycle in the case (StrongestEnd's assertion).
    private bool NamesRingOperand(BoundOrigin meet, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        for (var i = 0; i < meet.Operands.Count; i++)
        {
            if (this.OnRegionCycle(meet.Operands[i], region, body, borrows))
            {
                return true;
            }
        }

        return false;
    }

    // RegionEnds' ends as the walk keeps them, appended to `into`.
    private void ReadEnds(BoundOrigin region, BorrowPattern borrows, List<RegionEntry> into)
    {
        if (!this.ReadsVarPath(region, this.Region(region)))
        {
            return;
        }

        var (body, sets, (members, variables, at)) = (this.RegionBody(region), this.caseSets.Count, this.BeginOutlivesRun());
        try
        {
            this.OutlivesCycles(region, body);
            var variable = this.regionVariables[region];
            if (this.CaseLowers(this.CaseSet(region, variable, body, borrows), variable, body))
            {
                this.EndsIn(region, body, borrows & this.EveryBorrow(region.Binder!), into);
            }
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
    // at the case; the fallback's one Origin on the left, CeilingRead): `a` is fixed in the region's body and `b` is finite there or a meet with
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
    // of the body among its operands as its value there (OperandAt; M's rs-6a ruling 9), itself where it has none there (15.3.6: a region
    // with no candidate). An operand on `region`'s reading cycle is read so too (RS-4b R1, M's rs-4b ruling 12.2): where the meet is gathered,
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
            var value = this.ValueAt(origin, borrows, OriginVariance.Contravariant, origin.Body);
            value = this.limitedRead is null ? value : null;
            this.limitedRead = limited;
            return value ?? origin;
        }

        var meet = BoundOrigin.Static;
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            var operand = origin.Operands[i];
            meet = this.Meet(meet, FollowedIn(operand, region.Body) ? this.OperandAt(operand, borrows) ?? operand : operand);
        }

        return meet;
    }

    // SPEC 15.3.6, 15.4.4 (PLAN G2191): the value of `operand`, a meet operand followed in the body, in the case whose borrows are `borrows`:
    // a call's region (SourcesAreValue) as its sources' meet there (SourcesValue, its value's owner, as ValueAt and RegionTable.Binders read
    // it), any other as RegionTable.At reads it; null where it has none, so the reader keeps the operand. The one read of a meet's operand
    // by LongerRead and CeilingRead.
    private BoundOrigin? OperandAt(BoundOrigin operand, BorrowPattern borrows)
        => this.SourcesAreValue(operand) ? this.SourcesValue(operand, borrows) : this.Table.At(operand, CaseSet(borrows, BorrowPattern.None));

    // The second read of `end`, an end of `region` (design-c3 §7's temporary; M's rs-6a rulings 8.2 and 9.1), kept only for the one Origin
    // ChainCandidate returns as Every and proves above each case's end, from the case whose borrows are `borrows` on: a meet with each
    // operand followed in the body read by its request, as its ceiling where it reads its lower bounds and has one (RegionTable.Ceiling),
    // else as its value there (OperandAt), itself where it has none; any other end as LongerRead reads it. An operand that reads its lower
    // bounds with neither a ceiling nor a value offers the meet no choice (SPEC 15.3.6), which no common rule covers yet: the read is
    // `region`'s located limit (RegionLimit; PLAN G2191). Final's carried walk reads it while the pass produces (ProduceFailures), so a read
    // after the pass finds the binder failed; one that does not is a broken contract.
    [Transitional("RS-6a c3-3", Reason = "It keeps the fallback's one Origin on today's ceiling until c3-3 removes the top fallback, the M_k loop and Dominates, c3-2's assertion its proof.")]
    private BoundOrigin CeilingRead(BoundOrigin end, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        if (end.Kind != OriginKind.Intersection)
        {
            return this.LongerRead(end, region, body, borrows);
        }

        var meet = BoundOrigin.Static;
        for (var i = 0; i < end.Operands.Count; i++)
        {
            var (operand, followed) = (end.Operands[i], FollowedIn(end.Operands[i], region.Body));
            var request = followed ? this.Table.Request(operand, CaseSet(borrows, BorrowPattern.None)) : default;

            var read = followed ? (request is (_, { } ceiling, true) ? ceiling : this.OperandAt(operand, borrows)) : null;
            if (followed && read is null && request is (null, null, true))
            {
                if (!this.producing && this.RecordedFailure(region.Binder!) == BindingFailure.None)
                {
                    throw new InvalidOperationException("A located limit CeilingRead reads after the pass has no recorded failure at its binder: Final's carried walk decides it (InternalInvariant; PLAN G2191).");
                }

                read = this.RegionLimit(region); // Temporary (PLAN G2191): removed with R3 (Choices reading operands off the region's cycle) and G2199's P18.
            }

            meet = this.Meet(meet, read ?? operand);
        }

        return meet;
    }

    // SPEC 15.3.6 (`a outlives (a and b)`): whether `end`, a meet or a call's region, lies within `region` whatever its value is: an operand, or
    // the call's region, leads up to the region by the upper bounds present in the case, so the relation to it follows from the others. A
    // finite Origin alone never does, though the region is a bound of it. Nor does a meet by a raw Borrow's region: it is no end (NodeOf), so
    // no other relation stands for the meet, and it "stays an operand of a meet that names it" (PLAN G2477). Asked of such a region alone,
    // whether `region` outlives it (MayBeCandidate).
    private bool LeadsUp(BoundOrigin end, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        if (end.Kind is not (OriginKind.Intersection or OriginKind.Anchor) && !this.FixedAtCall(end))
        {
            return false;
        }

        var scratch = this.RentRegionScratch();
        try
        {
            var work = scratch.Work;
            if (end.Kind != OriginKind.Intersection)
            {
                Add(end);
            }

            for (var k = 0; k < end.Operands.Count; k++)
            {
                if (end.Operands[k].Kind != OriginKind.Anchor)
                {
                    Add(end.Operands[k]);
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
                    if (row.Parents[p].Condition.PresentIn(borrows))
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
    // RS-7c): its receivers resolved, a `let` region of `body` as its value there (RegionValueIn).
    private BoundOrigin ReadTarget(BoundOrigin origin, Koto? body, BorrowPattern borrows) => this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(origin)), body, borrows);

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
    // that is fixed in the body, finite there or a meet, and a region fixed at its call, a solved one its `let` holds included (PLAN G1921;
    // O-751 (a)); those of each set reached. An inferred region, a
    // `let` one with no value and a raw anchor are followed alone; one resting on a failure is no end (Resting). Where one end that names
    // no region of the body is proven by the premises to outlive each other such one, it stands for them, in a nested body too; a finite end
    // that a fixed one contains (EndOutlives) stays, as no premise tells a nested body so. One that names a region is compared where it is
    // asked (StrongestEnd), as its region's set may be open here. The tie rule (ruling 23.1): the ends are ordered by the length of the
    // shortest path to them, a set's own bound first, `static` before another at the same length, and of equal ones the first stands. The
    // ends it does not keep, and a link to each set it reaches (the reached node, length 0), are stored after the kept ones
    // (ChainSet.Gathered; ChainEnds, RegionTable.Binders).
    private void CloseChains(int own, BoundOrigin asked, Koto? body, BorrowPattern borrows)
    {
        var (ends, start, resting, conditions, passed) = (this.gatheredEnds, this.gatheredEnds.Count, default(BoundOrigin), BorrowPattern.None, this.passedEnds.Count);
        for (var m = own; m < this.endStack.Count; m++)
        {
            var row = this.Region(this.endStack[m]);
            for (var i = 0; row is not null && i < row.BelowCount; i++)
            {
                var target = row.Below(i);
                conditions |= target.Condition;
                if (!target.Condition.PresentIn(borrows))
                {
                    continue;
                }

                var read = this.ReadTarget(target.Origin, body, borrows);
                var node = this.NodeOf(read, asked.Body);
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
                    (resting, conditions) = (resting ?? set.Resting, conditions | set.Conditions);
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
            longest = NamesBodyRegion(ends[i].End, asked.Body) || (longest >= 0 && Outlives(longest, i)) ? longest : i;
        }

        for (var i = start; longest >= 0 && i < end; i++)
        {
            longest = i == longest || NamesBodyRegion(ends[i].End, asked.Body) || Outlives(longest, i) ? longest : -1;
        }

        var first = this.keptEnds.Count;
        for (var i = start; i < end; i++)
        {
            (longest < 0 || i == longest || NamesBodyRegion(ends[i].End, asked.Body) ? this.keptEnds : this.passedEnds).Add(ends[i]);
        }

        var kept = this.keptEnds.Count - first;
        this.keptEnds.AddRange(CollectionsMarshal.AsSpan(this.passedEnds)[passed..]);
        this.passedEnds.RemoveRange(passed, this.passedEnds.Count - passed);
        ends.RemoveRange(start, ends.Count - start);
        for (var m = own; m < this.endStack.Count; m++)
        {
            this.endIndex[(this.endStack[m], borrows)] = this.endSets.Count;
        }

        this.endStack.RemoveRange(own, this.endStack.Count - own);
        this.endSets.Add(new(first, kept, this.keptEnds.Count - first, resting, conditions));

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

        bool Outlives(int a, int b) => this.ProvesOriginOutlives(
            this.LongerRead(ends[a].End, asked, body, borrows), this.LongerRead(ends[b].End, asked, body, borrows), asked.Binder!, this.formingBody, borrows);

        static int Rank((BoundOrigin End, int Length) end) => (2 * end.Length) + (ReferenceEquals(end.End, BoundOrigin.Static) ? 0 : 1);
    }

    // A closed set of the walk (ChainsOf): its kept ends, the range of keptEnds from Start, then to Gathered the ends it gathered and did not
    // keep and, with length 0, a link to each set it reaches (the reached node: what its comparisons may read in another case, ChainEnds),
    // the first end met that rests on a failure, and the Conditions of every relation met from it, present in its case or not.
    private readonly record struct ChainSet(int Start, int Count, int Gathered, BoundOrigin? Resting, BorrowPattern Conditions);
}
