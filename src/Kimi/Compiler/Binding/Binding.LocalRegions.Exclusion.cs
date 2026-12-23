// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What a bound gives a variable's candidate (SPEC 15.3.6: "a bound that is a region without a candidate gives the candidate nothing"; PLAN G2973).
// - Responsibility: the one answer to whether a region has a candidate in a Semantics case, by either side of its row (HasCandidateBy; both sides of the
//   row, HasCandidateByRow), and what a bound gives by it: an upper one (Giving), a lower one (Gives), two of a solve (CandidateMeet), a variable's list
//   (KeepGiving: a case variable's bounds, CaseTaking; the entries of a region's value, ValueSources). By the same answer the upper bounds that a candidate
//   reads (TakenBounds: an own relation's only beside a candidate, PLAN G2483), and, for one call's own variables in its solve, the cases in which each has a
//   candidate (CallTakingCases, O-1048 (D′)), over the call's rows (IndexCallRows) through one row source with the region table's (ReachRow).
// - Inputs: the region graph's recorded rows (Binding.LocalRegions.cs), what a met node is (NodeOf, Stands: Chains.cs), a published value's entries, a
//   call's region's answer while a body is being bound (CallRegionComplete), and for a call's variables its solve's bounds by side, input premises and rows.
// - Outputs: the bounds that form a candidate, a meet above without the operands that give nothing; whether a region's reading in a case leaves a bound out
//   or shortens it (ReadsShorter; leftRows); whether a region has a candidate (reachRows, with the walk that answered it, reachExists, which KeepTable
//   clears with the rows where no question of it is open, reachOpen). They read a close's waiting only through Waiting, which says what they read
//   (reachWaits, reachVisits; the rule: Table.cs's Validity).
// - Invariants: a question reads rows alone, never a candidate and never a proof, so no answer depends on the order of reading or on the variable that is
//   bounded, and none needs a pass of its own per asker. A region with a published value is that value, whatever a later use adds (15.4.4). While a body is
//   being bound, a region whose bounds are not all known gives something: the value keeps it, and its reader leaves it out once the body has ended.
//   A variable all of whose bounds give nothing is read as those bounds as recorded, and still gives nothing to another ("No candidate"). Every bound, a
//   meet whole, is checked against the candidate by its own row: where the variable is fixed as the candidate the row's shorter end is that; where it stays
//   a node of the body's chains, A5 relates the row's longer end to it (ReadsShorter; 15.6.5).
// - Prohibitions: no bound is left out where the value may be held (LocalRegionSources, RegionContains, Loans: all sources). No other component decides
//   whether a region has a candidate.
public sealed partial class Binding
{
    private readonly Dictionary<BoundOrigin, LocalRegion?> callRows = new(ReferenceEqualityComparer.Instance); // IndexCallRows: the call's variables' rows (null: waited), while TakeCallBounds asks.
    private readonly List<LocalRegion> callRowPool = new(); // IndexCallRows' rows, reused.
    private readonly ReachWalk callWalk = new(); // CallTakingCases' walk over them: its nodes name the callee's own Origins, the same for each call of it, so it ends with the rows (EndCallRows).
    private readonly List<BorrowPattern> leastCases = new(); // LeastCases' answers: each reader reads its own range by index and removes it, as runs nest.
    private readonly List<BoundOrigin?> givingWork = new(); // KeepGiving's answers, a range per list, as a bound's read may form another.
    private readonly List<RegionEntry> givenWork = new(); // GivenEntries' lists while they are formed, a range each, as givingWork.
    private ReachWalk reachExists = new(); // HasCandidateBy's walk, kept with its answers (reachRows; KeepTable), a store of the table (ExistenceAside).
    private ReachWalk? reachSpare; // DEBUG: the walk a check reads (ExistenceAside).
    private int reachOpen; // The existence questions open, whose walk KeepTable does not clear.
    private int casesOpen; // LeastCases' lists open, whose met binders (ReachWalk.Binders) KeepTable does not clear.
    private bool reachWaits; // Whether a question read Waiting since the existence rows were cleared: a waiting step then ends them (KeepTable).
    private int reachVisits; // Waiting's reads by open questions of a member a run makes and undoes (Waiting): a question that made one stores no answer.
    private int reachWalkVisits; // reachVisits where the walk was last cleared: a walk past it holds nodes no row may read.
    private BorrowPattern callEvery; // IndexCallRows: the definition's varying binders, the cases CallTakingCases asks.

    // A question LeastCases asks in each case: one of HasCandidateBy's answers, by value, so that no case allocates.
    private interface ICaseAnswer
    {
        bool Has(Binding binding, BorrowPattern borrows);
    }

    // SPEC 15.3.6 ("Every bound of a variable, a meet as a whole, is checked against its candidate"), 15.6.5 (O-747 (A); PLAN G2297, G2420): whether what a
    // reader takes as the value of `origin`, a region of a body, in the case whose borrows are `borrows` (A5's class), may not be outlived by every Origin
    // the body puts above the region, so that A5 relates each of the region's in-edges to that value (ReadMeetIn), as a meet's: a call's region leaves out
    // one of its sources (ValueSources), or a bound gives another's candidate less than the bound is (Giving), which bounds the region alone and its
    // candidate only where a reader takes that as the region's value (Taken). A function of the rows, so of no reader's order.
    internal bool ReadsShorter(BoundOrigin origin, BorrowPattern borrows)
        => this.SourcesAreValue(origin) ? this.ValueSources(origin) != this.LocalRegionSources(origin)
            : RegionVariable(origin) && this.Region(origin) is { Taken: not 0 and var taken } &&
                (taken & PatternAt(this.VaryingBinders(this.RegionBody(origin)) ?? BorrowPattern.None, borrows)) != 0 && this.LeavesOut(origin, borrows);

    // SPEC 15.6.5: a Constraint proof takes the value of `origin`, or of a meet's operand, in the case whose borrows are `borrows` of `varying`: each region
    // of it is taken there (LocalRegion.Taken), and what is read with it is, once Final has judged (MarkTaken).
    private void Take(BoundOrigin origin, BorrowPattern varying, BorrowPattern borrows)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            this.Take(origin.Operands[i], varying, borrows);
        }

        var pattern = PatternAt(varying, borrows);
        if (this.Region(origin) is { } row && (row.Taken & pattern) == 0)
        {
            row.Taken |= pattern;
            this.taken.Add((origin, varying, borrows));
        }
    }

    // SPEC 15.6.5: marks every region that Final's bodies take as its value (LocalRegion.Taken), after the last proof has named its own (Take): those that a
    // Closure carries, and those that are read with a proof's (ReadWith), in turn.
    private void MarkTaken()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (ClosurePlan(this.nodes[i]) is { Published: true } plan)
            {
                foreach (var (region, cases) in this.CarriedRegions(plan, this.nodes[i]))
                {
                    this.Region(region)!.Taken |= cases;
                }
            }
        }

        var (with, start, scratch) = (this.walkPath, this.walkPath.Count, this.RentRegionScratch());
        try
        {
            for (var i = 0; i < this.taken.Count; i++)
            {
                var (region, varying, borrows) = this.taken[i];
                this.ReadWith(region, varying, borrows, scratch.Reads, with);
                for (var j = start; j < with.Count; j++)
                {
                    this.Take(with[j], varying, borrows);
                }

                with.RemoveRange(start, with.Count - start);
            }
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
            this.taken.Clear();
        }
    }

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

    // SPEC 15.3.6 ("What a bound gives"): what `bound`, a whole upper bound of a variable as `body` reads it, gives the variable's candidate in the
    // case whose borrows are `borrows`: itself; of a meet, the meet of the operands that give one; null, nothing, where it is a region without a
    // candidate, or a meet of such regions alone. `borrows` null: a solve's bound, which has no one case and is read while the body still gives its
    // regions bounds (Gives).
    private BoundOrigin? Giving(BoundOrigin bound, ExecutableBody body, BorrowPattern? borrows)
    {
        if (bound.Kind != OriginKind.Intersection)
        {
            return this.Gives(bound, body, borrows) ? bound : null;
        }

        var every = true;
        for (var i = 0; every && i < bound.Operands.Count; i++)
        {
            every = this.Gives(bound.Operands[i], body, borrows);
        }

        var given = every ? bound : null; // each gives, as almost always: no meet is formed
        for (var i = 0; !every && i < bound.Operands.Count; i++)
        {
            given = !this.Gives(bound.Operands[i], body, borrows) ? given : given is null ? bound.Operands[i] : this.Meet(given, bound.Operands[i]);
        }

        return given;
    }

    // SPEC 15.3.6, 15.4.4, 15.6.4 step 3: whether nothing that `body` relates later changes what `atom` gives: an Origin fixed in the body, a Borrow's or a
    // raw Borrow's that it formed, or a region whose bounds are complete (RegionBounded) and whose value names, in a case where it gives (Recorded), only
    // such Origins. A region of a call with a recorded failure is none: the record stands alone (23.1.2). The reads end, as a value names no region whose
    // value names it back. Must not: ask whether it gives anything (Gives).
    private bool Settled(BoundOrigin atom, ExecutableBody body)
    {
        if (FixedIn(atom, body) || FormedIn(atom, body))
        {
            return true;
        }

        if (!RegionIn(atom, body) || (atom.IsOpenStandIn && this.RecordedFailure(atom.Binder!) != BindingFailure.None) || !this.RegionBounded(atom))
        {
            return false;
        }

        foreach (var entry in this.Region(atom) is { GivesNothing: false } row ? row.Published : [])
        {
            for (var k = 0; !entry.Recorded && k < (entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands.Count : 1); k++)
            {
                if (!this.Settled(entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands[k] : entry.Origin, body))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // SPEC 15.3.6: whether `atom`, an Origin that bounds a variable of `body`, gives the variable's candidate something in the case: the existence walk's
    // answer to that one bound (Meets), so HasCandidateBy's of a region. `borrows` null: a solve's: whether it gives something in some case, or is not
    // Settled, so that it stays in the value, whose reader leaves it out once the body has ended (KeepGiving). A call's region without a published value,
    // or with one that is only what it is read as (GivesNothing), gives nothing; such a bound is then checked by its own row alone.
    private bool Gives(BoundOrigin atom, ExecutableBody body, BorrowPattern? borrows)
    {
        if (FixedIn(atom, body))
        {
            return true;
        }

        if (borrows is { } at)
        {
            this.KeepTable();
            var question = this.OpenQuestion();
            this.Meets(this.reachExists, question, atom, false, at, body);
            return this.CloseQuestion(question);
        }

        if (!this.Settled(atom, body))
        {
            return true;
        }

        if (!RegionIn(atom, body) || !SlotRegion(atom))
        {
            return RegionIn(atom, body) ? this.Region(atom) is { Published.IsEmpty: false, GivesNothing: false } : !this.Stands(atom, body, null);
        }

        var (every, cases) = (this.VaryingBinders(Definition(atom.Binder!)) ?? BorrowPattern.None, BorrowPattern.None);
        while (!this.Gives(atom, body, cases))
        {
            if ((cases = cases.Next(every)).IsNone)
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 15.3.6 ("To another variable's candidate it still gives nothing"): whether `origin`, or an operand of it, is a region that `body` reads in the case
    // only as what its row forms without a candidate (Recorded; in every case, GivesNothing). It is asked of the region that stands in the bound: the reading
    // put in its place may have a candidate of its own.
    private bool OnlyRead(BoundOrigin origin, Koto? body, BorrowPattern borrows)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.OnlyRead(origin.Operands[i], body, borrows))
            {
                return true;
            }
        }

        var row = this.ValueRow(origin, body);
        var only = row is { GivesNothing: true };
        foreach (var entry in only || row is null ? [] : row.Published)
        {
            only |= entry.Recorded && entry.Cases.In(borrows);
        }

        return only;
    }

    // SPEC 15.3.6: the meet of a variable's upper bounds read so far, `candidate`, and one more whole bound `bound`, in a solve of the body being bound, as
    // what each gives (Giving); as recorded where neither gives anything ("No candidate"). The order of the bounds does not matter. A contract comparison
    // (15.3.7) has no `former`: it is solved over the regions as they are named (PLAN G2962).
    private BoundOrigin CandidateMeet(BoundOrigin candidate, BoundOrigin bound, Koto? former)
        => (former is null ? candidate : this.Giving(candidate, this.formingBody, null), former is null ? bound : this.Giving(bound, this.formingBody, null)) switch
        {
            ({ } first, { } second) => this.Meet(first, second),
            (var first, var second) => first ?? second ?? this.Meet(candidate, bound),
        };

    // SPEC 15.3.6 ("What a bound gives", "No candidate"): the bounds of a variable of `body`, `bounds` from `start` on, each under its Condition, become
    // what each gives the variable's candidate in the case whose borrows are `borrows` joined with its Condition: an upper one what Giving says, and an
    // operand that gives nothing there from its least later cases on where it gives something. One that gives nothing, or that a region without a candidate is
    // only read as (Recorded), stays as recorded in the cases where none that gives something stands (RegionCases.Except); a lower bound that is a value (Lower) stays
    // whole. The one former of every such list: a case variable's upper bounds (CaseTaking), the entries of a region's value (ValueSources). `Less`: whether
    // a bound gives less than it is; `Gives`: whether one gives something in some case from there on.
    private (bool Less, bool Gives) KeepGiving(List<RegionEntry> bounds, int start, ExecutableBody body, BorrowPattern borrows)
    {
        var (work, from, end, less, gives) = (this.givingWork, this.givingWork.Count, bounds.Count, false, false);
        for (var i = start; i < end; i++)
        {
            var at = borrows | bounds[i].Cases.Fixed;
            if (borrows.IsCase && !at.IsCase)
            {
                work.Add(bounds[i].Origin); // It stands in no case from there on, so it gives nothing.
                continue;
            }

            var read = this.ReadTarget(bounds[i].Origin, this.BodyFunction(body), at);
            var given = bounds[i].Recorded ? null : this.Giving(read, body, at);
            given = bounds[i].Lower && !bounds[i].Recorded ? read : given;
            work.Add(ReferenceEquals(given, read) ? bounds[i].Origin : given);
            (less, gives) = (less || !ReferenceEquals(given, read), gives || given is not null);
            for (var k = 0; !ReferenceEquals(given, read) && k < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); k++)
            {
                var (operand, cases, first) = (read.Kind == OriginKind.Intersection ? read.Operands[k] : read, this.leastCases, this.leastCases.Count);
                if (!this.Gives(operand, body, at))
                {
                    this.LeastCases(operand, at, new GivesIn(operand, body), cases);
                    gives |= cases.Count > first;
                    for (var c = first; c < cases.Count; c++)
                    {
                        if (bounds[i].Cases.StandsFrom(cases[c]))
                        {
                            bounds.Add(bounds[i] with { Origin = operand, Cases = new(cases[c], bounds[i].Cases.Absent) });
                        }
                    }

                    cases.RemoveRange(first, cases.Count - first);
                }
            }
        }

        var (count, sets, kept) = (bounds.Count, this.aloneCases, this.aloneCases.Count);
        for (var i = start; less && i < count; i++)
        {
            var given = i < end ? work[from + i - start] : bounds[i].Origin;
            sets.Add(bounds[i].Cases);
            for (var j = start; given is null && j < count; j++)
            {
                if (j >= end || work[from + j - start] is not null)
                {
                    RegionCases.Except(sets, kept, bounds[j].Cases, borrows);
                }
            }

            for (var k = kept; k < sets.Count; k++)
            {
                bounds.Add(bounds[i] with { Origin = given ?? bounds[i].Origin, Cases = sets[k] });
            }

            sets.RemoveRange(kept, sets.Count - kept);
        }

        bounds.RemoveRange(start, less ? count - start : 0);
        work.RemoveRange(from, work.Count - from);
        return (less, gives);
    }

    // SPEC 15.3.6: the bounds that form the candidate of the case variable at `set` (its rows in one case, CaseRows), on the side asked, appended to
    // `into`, none that names the variable itself (SetNamed), so no member is asked whether its fellow gives: the upper ones that each member's candidate reads
    // (TakenBounds), in order, as atoms (BoundEntries), as what each gives (KeepGiving); the lower ones, whole, each an end that the candidate is proven to
    // outlive, whether or not it gives something (CaseStrongest), an own one only beside a candidate by the ordinary ones (HasCandidateBy; PLAN G2483). The
    // candidates read it (CaseAtoms; CaseStrongest, a slot's lower side), and what a slot without one is read as (RecordedLower).
    private void CaseTaking(int set, bool lowers, Koto? body, List<RegionEntry> into)
    {
        var members = this.CaseRows(set);
        var (start, has) = (into.Count, false);
        for (var m = 0; lowers && !has && m < members.Length; m++)
        {
            has = this.HasCandidateBy(members[m].Member, true, members[m].Borrows);
        }

        foreach (var member in members)
        {
            foreach (var bound in lowers ? CollectionsMarshal.AsSpan(this.Region(member.Member)!.Targets) : [])
            {
                if (has || !bound.Own)
                {
                    into.Add(bound);
                }
            }

            foreach (var bound in lowers ? [] : this.TakenBounds(member.Member))
            {
                this.BoundEntries(bound.Entry, body, into);
            }
        }

        var kept = start;
        for (var i = start; i < into.Count; i++)
        {
            into[kept] = into[i];
            kept += this.SetNamed(this.ReadTarget(into[i].Origin, body, members[0].Borrows), set) ? 0 : 1;
        }

        into.RemoveRange(kept, into.Count - kept);
        if (!lowers)
        {
            _ = this.KeepGiving(into, start, members[0].Member.Body, members[0].Borrows);
        }
    }

    // SPEC 15.3.6 ("What is only checked"): whether one of the whole bounds recorded on `origin`, a region variable, present in the case whose borrows are
    // `borrows`, gives its candidate there less than it is (Giving), where the variable has one (HasCandidateBy): without one each bound stays as recorded.
    private bool LeavesOut(BoundOrigin origin, BorrowPattern borrows)
    {
        borrows &= this.PairMask(origin);
        this.KeepTable();
        if (this.TableHolds() && this.leftRows.TryGetValue((origin, borrows), out var known))
        {
            Debug.Assert(this.Recomputes(known, (origin, borrows), static (b, s) => b.LeavesOut(s.origin, s.borrows)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return known;
        }

        var (left, at, visits) = (false, this.tableAt, this.reachVisits);
        foreach (var bound in this.HasCandidateBy(origin, false, borrows) ? this.TakenBounds(origin) : [])
        {
            var read = bound.Cases.In(borrows) ? this.ReadTarget(bound.Origin, this.RegionBody(origin), borrows) : null;
            left = left || (read is not null && (this.OnlyRead(bound.Origin, this.RegionBody(origin), borrows) || !ReferenceEquals(this.Giving(read, origin.Body, borrows), read)));
        }

        if (this.reachVisits == visits && this.TableHolds() && this.tableAt == at)
        {
            this.leftRows[(origin, borrows)] = left;
        }

        return left;
    }

    // SPEC 15.3.6, 15.4.4, 15.6.4: the entries that the value of `region` is the meet of, as what each gives it (KeepGiving), the one list for every value
    // reader: a published value's (LocalRegion.Published; RegionValueIn, PublishedValue, EveryCaseValue, PublishedEntries), else a call's region's sources
    // (LocalRegionSources; SourcesValue, CandidateEntries, step five's CaseValue, Owned's OpensWithoutCandidate, a nested body's oracle). Any other region has no
    // value, so none: a bound that a later use records on a `let` region fixed without a candidate, or on a raw Borrow's, never becomes one. Must not: be read
    // for what a value may hold (SourcesValue). A list that leaves something out is a row of the table (GivenEntries), a new one at each fill, so a reader's
    // span outlives the key.
    private ReadOnlySpan<RegionEntry> ValueSources(BoundOrigin region)
    {
        var sources = this.RecordedValue(region);
        if (sources.IsEmpty || (sources.Length == 1 && sources[0].Origin.Kind != OriginKind.Intersection))
        {
            return sources;
        }

        return this.GivenEntries(region, sources) is { } given ? CollectionsMarshal.AsSpan(given) : sources;
    }

    // The entries of the value of `region` as its row records them, before what each gives it is read (ValueSources): a published value's, else a call's region's sources.
    private ReadOnlySpan<RegionEntry> RecordedValue(BoundOrigin region)
        => this.Region(region) is { Published.IsEmpty: false } row ? row.Published : this.SourcesAreValue(region) ? this.LocalRegionSources(region) : [];

    // SourcesValue's entries, in whatever case each stands: what the value of `origin` is the meet of, else what its values may hold.
    private ReadOnlySpan<RegionEntry> SourceEntries(BoundOrigin origin)
        => this.SourcesAreValue(origin) || this.Region(origin) is { Published.IsEmpty: false } ? this.ValueSources(origin) : this.LocalRegionSources(origin);

    // SPEC 15.3.6, 15.6.5 ("equal to its candidate ... when it has one"), 8.15.2: what a call's region outlives in each of `cases`: the meet of every entry of
    // its value that stands in one of them (ValueSources), as the case with every borrow has entries of its own and lacks others'; null where it has no value
    // in one of them (StandInEach). Its value in one case is SourcesValue. Every premise about the region reads it.
    private BoundOrigin? EveryValue(BoundOrigin origin, RegionCases cases)
    {
        var sources = this.ValueSources(origin);
        if (!this.StandInEach(sources, this.RegionBody(origin), cases))
        {
            return null;
        }

        BoundOrigin? meet = null;
        foreach (var entry in sources)
        {
            meet = entry.Cases.And(cases).IsEmpty ? meet : meet is null ? entry.Origin : this.Meet(meet, entry.Origin);
        }

        return meet;
    }

    // ValueSources' row of the table (givenRows): what `sources`, the entries that the value of `region` is the meet of, give it (KeepGiving), null where each
    // gives itself, so that they stand for it. Read and written as each row is (TableHolds; reachVisits, as it asks the existence walk).
    private List<RegionEntry>? GivenEntries(BoundOrigin region, ReadOnlySpan<RegionEntry> sources)
    {
        this.KeepTable();
        var (began, visits) = (this.tableAt, this.reachVisits);
        if (this.TableHolds() && this.givenRows.TryGetValue(region, out var known))
        {
            Debug.Assert(this.Recomputes(true, (region, known), static (b, s) => Same(b, s.region, s.known)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return known;
        }

        var (work, start) = (this.givenWork, this.givenWork.Count);
        work.AddRange(sources);
        var given = this.KeepGiving(work, start, region.Body, BorrowPattern.None).Less ? work.GetRange(start, work.Count - start) : null;
        work.RemoveRange(start, work.Count - start);
        if (this.reachVisits == visits && this.TableHolds() && this.tableAt == began)
        {
            this.givenRows[region] = given;
        }

        return given;

        static bool Same(Binding binding, BoundOrigin region, List<RegionEntry>? known)
        {
            var row = binding.Region(region)!;
            var now = binding.GivenEntries(region, row.Published.IsEmpty ? binding.LocalRegionSources(region) : row.Published);
            return known is null ? now is null : now is not null && CollectionsMarshal.AsSpan(now).SequenceEqual(CollectionsMarshal.AsSpan(known));
        }
    }

    // SPEC 15.3.6, 8.1.2 (the owner's O-1048 (D′)): TakeCallBounds' rows of the call's variables, one row source of the walk beside the region table
    // (ReachRow): each variable's upper bounds (the bounds whose shorter end it is, its input premises), its lower bounds (the bounds whose longer end it
    // is), each with its Condition, and its row in each case, the call's instantiated signature's (OriginInference.RowOf); none (null) for a variable the
    // waiting set names (`waited`, J2's), whose bounds come after the opening, so that it gives something (Meets).
    private void IndexCallRows(OriginInference inference, WaitedNames? waited)
    {
        Debug.Assert(this.callRows.Count == 0 && this.callWalk.IsEmpty, "One call's rows are indexed at a time, and no node of another call's walk answers for them (InternalInvariant; EndCallRows).");
        this.callEvery = this.VaryingBinders(Definition(inference.Use)) ?? BorrowPattern.None;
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
            row.Row = default;
            rows.Add(variable.Origin, row);
        }

        // SPEC 15.3.6 ("Lower bounds in an executable body": every fixed Origin that "the body's relations lead to from it"): a use of the result gives a
        // variable that the result names (OriginInference.Positions' Later) lower ends that are not known at the call, and so each variable that leads to
        // it. In those cases (Row.Covariant until the rows are placed below) a contravariant one is read by both sides of its row, as an invariant one is,
        // so an upper bound that it has in the case gives something too.
        var led = false;
        foreach (var (variable, _, later) in inference.Positions)
        {
            led |= Lead(variable, later);
        }

        while (led)
        {
            led = false;
            for (var i = inference.Bounds.Count - 1; i >= 0; i--)
            {
                led |= inference.Bounds[i] is { LongerVariable: true, ShorterVariable: true } bound && Lead(bound.Longer, Later(bound.Shorter));
            }
        }

        foreach (var (variable, row) in rows)
        {
            if (row is not null)
            {
                var (later, own) = (row.Row.Covariant, inference.RowOf(variable));
                row.Row = own.Contravariant == default ? own : own.Join(new(later.Zero ? own.Contravariant : later, default));
            }
        }

        foreach (var bound in inference.Bounds)
        {
            if (bound.ShorterVariable && OriginInference.UpperBounded(bound) is { } upper && rows.GetValueOrDefault(upper) is { } shorter)
            {
                shorter.Parents.Add(new(End(bound.Longer, bound.LongerVariable), inference.Use, new(bound.Condition)));
            }

            if (bound.LongerVariable && OriginInference.LowerBounded(bound) is { } lower && rows.GetValueOrDefault(lower) is { } longer)
            {
                longer.Targets.Add(new(End(bound.Shorter, bound.ShorterVariable), new(bound.Condition)));
            }
        }

        foreach (var premise in inference.WellFormed)
        {
            if (rows.GetValueOrDefault(premise.Shorter) is { } shorter)
            {
                shorter.Parents.Add(new(End(premise.Longer, premise.LongerVariable), inference.Use, new(premise.Cases.Fixed)));
            }
        }

        // The cases in which `end`, or an operand of it, leads to what the result names, and those added to it: whether one is new.
        PositionCases Later(BoundOrigin end)
        {
            var later = rows.GetValueOrDefault(end)?.Row.Covariant ?? default;
            for (var i = 0; i < end.Operands.Count; i++)
            {
                later = later.Join(Later(end.Operands[i]));
            }

            return later;
        }

        bool Lead(BoundOrigin end, PositionCases later)
        {
            var (row, more) = (rows.GetValueOrDefault(end), false);
            if (row is not null && row.Row.Join(new(later, default)) is var joined && joined != row.Row)
            {
                (row.Row, more) = (joined, true);
            }

            for (var i = 0; i < end.Operands.Count; i++)
            {
                more |= Lead(end.Operands[i], later);
            }

            return more;
        }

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

    // The end of TakeCallBounds' questions, however it leaves: the call's rows leave the walk's row source (ReachRow reads the region table alone again), and
    // what the walk read of them ends with them.
    private void EndCallRows()
    {
        this.callRows.Clear();
        this.callWalk.Clear();
    }

    // The row the reach walk reads for `origin`: a variable of the call TakeCallBounds asks about, its row from the call's solve
    // (IndexCallRows); else the region table's. While a call's rows are indexed each read is one step of its questions (CallReachSteps:
    // once per row Expand reads and per case CallTakingCases asks), so a question's cost is a count.
    private LocalRegion? ReachRow(BoundOrigin origin)
    {
        if (this.callRows.Count == 0)
        {
            return this.Region(origin);
        }

        this.OriginProofMetrics?.CallReachStep();
        return this.callRows.TryGetValue(origin, out var row) ? row : this.Region(origin);
    }

    // SPEC 15.3.6, 8.15.2 (the owner's O-1048 (D′)): the Semantics cases in which `variable`, one of a call's own variables, has a candidate by its own row
    // in the call's rows (IndexCallRows), so gives something to the candidate of another that a relation of the call puts it beside, appended to `taking` as
    // their least cases (Conditions: None, every case; none, no case), asked in each case of the definition's varying binders alone (beyond the case bound
    // one case is read). One that the waiting set names (its row null) gives in every case: its bounds come after the opening. It forms candidates only:
    // what each case's check judges is the solve's.
    private void CallTakingCases(BoundOrigin variable, List<BorrowPattern> taking)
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

            if (!least)
            {
                var question = this.callWalk.Add(1);
                this.Meets(this.callWalk, question, variable, false, cases, this.formingBody);
                if (this.Answer(this.callWalk, question))
                {
                    taking.Add(cases);
                }
            }
        }
        while (!(cases = cases.Next(this.callEvery)).IsNone);
    }

    // The existence walk's question to be asked, its walk kept while it is open (KeepTable), and its answer. A walk ended here leaves its binders: the answers
    // kept (reachRows) depend on them (LeastCases), and KeepTable ends both.
    private int OpenQuestion()
    {
        Debug.Assert(this.reachOpen != 0 || this.reachWalkVisits == this.reachVisits, "The existence walk holds no node read while a run's visit was open (InternalInvariant; reachVisits).");
        this.reachOpen++;
        return this.reachExists.Add(1);
    }

    private bool CloseQuestion(int question)
    {
        var stack = this.outlivesStack.Count;
        var has = this.Answer(this.reachExists, question);
        this.reachOpen--;
        Debug.Assert(this.outlivesStack.Count == stack, "A question opens and closes no run's visit, so whether it read Waiting while one was open is its own (InternalInvariant; reachVisits).");
        if (this.reachOpen == 0 && this.reachWalkVisits != this.reachVisits)
        {
            this.EndExistence();
        }

        return has;
    }

    // Reads `walk` on until `question` is reached or nothing is open, each node as the body that met it reads it: one left open by an earlier question may be
    // another body's.
    private bool Answer(ReachWalk walk, int question)
    {
        while (!walk.Reached(question) && walk.Next(out var node, out var met))
        {
            this.Expand(walk, node, met);
        }

        return walk.Reached(question);
    }

    // SPEC 15.3.6 ("each variable met followed by the bounds of its own row in turn"), 15.6.5: the bounds of the region `met`, in its case, that `node` is
    // reached through, each one enough: those of its own row there (RegionRow.At: a covariant one its upper bounds, a contravariant one its lower ones, an
    // invariant or unplaced one both, as it uses the upper ones "for the covariant candidate, else" the lower). Below: met below a region read by its
    // lower bounds, whose ends are those that the body's relations lead to through the inner nodes of a chain, so it is read by its lower ones in turn.
    private void Expand(ReachWalk walk, int node, (BoundOrigin Origin, bool Below, BorrowPattern Borrows, ExecutableBody Body) met)
    {
        this.OriginProofMetrics?.CandidateStep();
        if (this.ReachRow(met.Origin) is not { } row)
        {
            return;
        }

        var position = row.Row.At(met.Borrows);
        var either = position is not (OriginVariance.Covariant or OriginVariance.Contravariant) && (row.Row != default || RegionVariable(met.Origin) || this.callRows.ContainsKey(met.Origin));
        var lowers = met.Below || either || position == OriginVariance.Contravariant;
        for (var i = lowers && (met.Below || !either) ? row.Parents.Count : 0; i < row.Parents.Count + (lowers ? row.BelowCount : 0); i++)
        {
            this.ExpandBound(walk, node, met, row, i);
        }
    }

    // One bound of `row`, `met`'s, for Expand and HasCandidateBy: the `i`-th of its upper bounds, then of its lower ones, below a `var` region's or a call's
    // the ends of their chains (15.3.6's "other than a `let` local's region"). An own relation is none (15.3.6: "Whether a variable has a candidate ... is
    // determined without own relations"). A meet is each of its operands, one enough ("the other operands give the candidate"; "a meet of such regions
    // alone" gives nothing), but an end of a chain is it "once for each choice of its operands" (Choices).
    private void ExpandBound(ReachWalk walk, int node, (BoundOrigin Origin, bool Below, BorrowPattern Borrows, ExecutableBody Body) met, LocalRegion row, int i)
    {
        var upper = i < row.Parents.Count;
        var bound = upper ? row.Parents[i].Entry : row.Below(i - row.Parents.Count);
        walk.Binders |= bound.Own ? BorrowPattern.None : bound.Cases.Numbers;
        if (bound.Own || !bound.Cases.In(met.Borrows))
        {
            return;
        }

        var read = this.WaitingValue(this.ResolveReceiver(this.CompletedOrigin(bound.Origin)), this.RegionBody(met.Origin));
        var below = !upper && (met.Below || !SlotRegion(met.Origin) || VarRegion(met.Origin));
        if (below && read.Kind == OriginKind.Intersection)
        {
            this.MeetsChoices(walk, node, read, met.Borrows, met.Body);
            return;
        }

        for (var k = 0; k < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); k++)
        {
            this.Meets(walk, node, read.Kind == OriginKind.Intersection ? read.Operands[k] : read, below, met.Borrows, met.Body);
        }
    }

    // SPEC 15.3.6, 15.6.5: `meet`, an end of a chain met by `node` in the case, "a meet once for each choice of its operands": reached where each operand has a
    // choice and one is reached, by its chains below or by its own row; "a meet with an operand that has no choice gives none". One that is none in the
    // case (AtNoPosition) needs none.
    private void MeetsChoices(ReachWalk walk, int node, BoundOrigin meet, BorrowPattern borrows, ExecutableBody body)
    {
        var need = 1;
        for (var k = 0; k < meet.Operands.Count; k++)
        {
            need += this.AtNoPosition(meet.Operands[k], borrows) ? 0 : 1;
        }

        var (each, one) = (walk.Add(need), walk.Add(1));
        walk.Wait(each, node);
        walk.Wait(one, each);
        for (var k = 0; k < meet.Operands.Count; k++)
        {
            this.Meets(walk, one, meet.Operands[k], false, borrows, body);
            this.Meets(walk, one, meet.Operands[k], true, borrows, body);
            if (!this.AtNoPosition(meet.Operands[k], borrows))
            {
                var choice = walk.Add(1);
                this.Meets(walk, choice, meet.Operands[k], false, borrows, body);
                this.Meets(walk, choice, meet.Operands[k], true, borrows, body);
                walk.Wait(choice, each);
            }
        }
    }

    // What `atom`, met in the case by `node` of `walk`, below a region read by its lower bounds (`below`) or to be read by its own row, is to it (NodeOf): an
    // end reaches it; so does an Origin that rests on a failure, whose record stands alone (23.1.2), and one whose bounds are not all known, a `var` region
    // whose body still gives it bounds, a variable of the call that waits (IndexCallRows) or an Origin that an open initializer infers (InitializerForms):
    // its reader keeps it. A region with a published value in the case is that value (15.4.4), whatever a later use adds. One without a candidate that its
    // declaration fixed so gives nothing, and below leads on as an inner node (15.6.5). Any other is read by its own bounds (Expand), a region fixed at its
    // call below by its sources too (FloorEnd).
    private void Meets(ReachWalk walk, int node, BoundOrigin atom, bool below, BorrowPattern borrows, ExecutableBody body)
    {
        if (this.callRows.TryGetValue(atom, out var call))
        {
            if (call is null)
            {
                walk.Reach(node);
            }
            else
            {
                walk.Wait(walk.Region(atom, below, borrows, body), node);
            }

            return;
        }

        var (row, valued) = (this.Region(atom), false);
        if (!below && row is { GivesNothing: true } && RegionIn(atom, body))
        {
            return; // in no case, and for good
        }

        walk.Binders |= row is null ? BorrowPattern.None : row.Row.Covariant.Binders | row.Row.Contravariant.Binders;
        foreach (var entry in this.ValueRow(atom, this.BodyFunction(body)) is { } value ? value.Published : [])
        {
            walk.Binders |= entry.Cases.Numbers;
            valued |= entry.Cases.In(borrows);
            for (var k = 0; entry.Cases.In(borrows) && k < (entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands.Count : 1); k++)
            {
                var operand = entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands[k] : entry.Origin;
                if (below || !entry.Recorded)
                {
                    this.Meets(walk, node, operand, false, borrows, body);
                }

                if (below)
                {
                    this.Meets(walk, node, operand, true, borrows, body);
                }
            }
        }

        if (valued)
        {
            return;
        }

        var kind = this.NodeOf(atom, body);
        if (kind == RelationNode.None || this.InitializerForms(atom) || (RegionVariable(atom) && !this.RegionBounded(atom) && !this.Waiting(atom)) ||
            ((kind & RelationNode.End) != 0 && !((kind & RelationNode.Inner) != 0 && this.FixedAtCall(atom))))
        {
            walk.Reach(node);
            return;
        }

        if (!below && this.Stands(atom, body, borrows))
        {
            return;
        }

        walk.Wait(walk.Region(atom, below, borrows, body), node);
        if (below && this.FixedAtCall(atom))
        {
            walk.Wait(walk.Region(atom, false, borrows, body), node);
        }
    }

    // DEBUG (Recomputes): the existence walk is a store of the table (M 12-21 00:58): a check with no question open reads an empty spare walk,
    // and the walk and its facts come back as they were (PutExistenceBack). Under an open question, which holds indices into the walk, the check
    // reads the walk as it stands (null).
    private ExistenceAside? SetExistenceAside()
    {
        if (this.reachOpen != 0)
        {
            return null;
        }

        var aside = new ExistenceAside(this.reachExists, this.reachWaits, this.reachVisits, this.reachWalkVisits);
        (this.reachExists, this.reachWalkVisits) = (this.reachSpare ?? new(), this.reachVisits);
        return aside;
    }

    private void PutExistenceBack(ExistenceAside aside)
    {
        this.EndExistence();
        this.reachExists.Binders = BorrowPattern.None;
        this.reachSpare = this.reachExists;
        (this.reachExists, this.reachWaits, this.reachVisits, this.reachWalkVisits) = (aside.Walk, aside.Waits, aside.Visits, aside.WalkVisits);
    }

    // The existence walk emptied, its binders left, where no question of it is open: its caller keeps or ends the rows that it answered, and the binders
    // that they depend on (KeepTable).
    private void EndExistence()
    {
        this.reachWalkVisits = this.reachVisits;
        this.reachExists.Clear();
    }

    // SPEC 15.3.6 ("Own relations then join the candidate's bounds of the same side"): the upper bounds of `region` that may form its candidate, the one read
    // of them for every former of it: each ordinary one, and each own one from the least cases on where the region has a candidate by the ordinary ones
    // (CandidateCases); none of a contravariant region, whose upper bounds only check the fit. The row's own list where none joins it, else a row of the table
    // (takenRows), read and written as the existence rows are, a new list at each fill, as a reader may hold the last one's span while it publishes another
    // region (VisitWaiting): the one allocation, per fill of a row that one joins.
    // A meet's row gives its ordinary bounds alone: a candidate is a variable's, and an own relation recorded on a meet joins that of the local's
    // variable that it names. Read from a call's region (LocalRegionSources), which its call fixed before that variable existed (15.6.4 step 3), it is none.
    // A bound recorded on a meet that names the region (LocalRegion.MeetParents) joins them once its body has ended, in the cases where it is the region's (TakeOperandBound).
    private ReadOnlySpan<RegionBound> TakenBounds(BoundOrigin region)
    {
        var row = this.Region(region);
        var beside = row?.MeetParents is { Count: not 0 } && this.RegionBounded(region) ? row.MeetParents : null;
        if (row is null || (beside is null && !row.Parents.Exists(static x => x.Own)))
        {
            return row is null ? [] : CollectionsMarshal.AsSpan(row.Parents);
        }

        this.KeepTable();
        var (began, visits) = (this.tableAt, this.reachVisits);
        if (this.TableHolds() && this.takenRows.TryGetValue(region, out var known))
        {
            Debug.Assert(this.Recomputes(true, (region, known), static (b, s) => b.TakenBounds(s.region).SequenceEqual(CollectionsMarshal.AsSpan(s.known))), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return CollectionsMarshal.AsSpan(known);
        }

        var own = row.Parents.Exists(static x => x.Own);
        var (taken, cases, count) = (own ? new List<RegionBound>(row.Parents.Count) : row.Parents, this.leastCases, own ? row.Parents.Count : 0);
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
            this.CandidateCases(region, bound.Cases.Fixed, cases);
            for (var k = from; k < cases.Count; k++)
            {
                taken.Add(bound with { Cases = new(cases[k], bound.Cases.Absent) });
            }

            cases.RemoveRange(from, cases.Count - from);
        }

        for (var i = 0; i < beside?.Count; i++)
        {
            this.TakeOperandBound(region, beside[i], row.Parents, ref taken);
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
    // The binders that any question of the list met count, one answer asking several, whether or not the walk stays from one to the next (casesOpen).
    private void LeastCases<T>(BoundOrigin region, BorrowPattern from, T has, List<BorrowPattern> into)
        where T : struct, ICaseAnswer
    {
        Debug.Assert(from.Less(this.PairMask(region)).IsNone, "A region's candidate is asked by the numbers of the pair binders in its scope (InternalInvariant; SPEC 8.15.2).");
        var (start, every, step, within) = (into.Count, default(BorrowPattern?), BorrowPattern.None, BorrowPattern.None);
        this.casesOpen++;
        do
        {
            if (!Listed(from | step, false) && has.Has(this, from | step))
            {
                into.Add(from | step);
            }

            // A case that meets one binder more starts the cases again, each answer kept.
            var met = from.Beside(this.reachExists.Binders);
            met = met.IsNone ? met : met & (every ??= this.VaryingBinders(Definition(region.Binder!)) ?? BorrowPattern.None);
            (step, within) = ((met == within ? step : BorrowPattern.None).Next(met), met);
        }
        while (!step.IsNone && !Listed(from, true));

        this.casesOpen--;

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

    // SPEC 15.3.6: whether `region`, where it has an own bound, has a candidate by its ordinary ones in the last case (BorrowPattern.Before), where each binder is a borrow if it can be: in a larger case the
    // exclusion may leave the bound out that gave the candidate, and the own bound would then stand alone. One that has none there takes no own bound, and
    // has none, in any case: a valid program lost at worst. It asks the top case alone: where the candidate ends in one case and another bound brings it back
    // in a larger one, the own bound still stands alone in the first (an invalid program accepted; the value per case, RS-7f c1b-2).
    private bool CandidateLasts(BoundOrigin region)
        => !this.Region(region)!.Parents.Exists(static x => x.Own) || this.HasCandidateBy(region, false, BorrowPattern.None.Before(this.PairMask(region)));

    // SPEC 15.3.6 ("A variable has a candidate in a Semantics case where its row gives one from bounds that lead, each variable met followed by the bounds of
    // its own row in turn, to a fixed or finite Origin or to `static`; this does not depend on the variable that it bounds"): whether the ordinary bounds of
    // `region`'s own row on the side asked, present in the case whose borrows are `borrows`, give it one: the one answer, for both sides, for every reader,
    // the least fixed point over the rows. A region that a declaration has fixed has the candidate of its published value alone, whatever a later use adds
    // (15.4.4). The binders that the walk met (ReachWalk.Binders) are all that "no" depends on. A row of the region table (reachRows), read and written as each
    // is (TableHolds); the walk goes on from the questions asked before at the key.
    private bool HasCandidateBy(BoundOrigin region, bool lowers, BorrowPattern borrows)
    {
        this.KeepTable();
        var (key, began, visits) = ((region, lowers, borrows), this.tableAt, this.reachVisits);
        if (this.TableHolds() && this.reachRows.TryGetValue(key, out var known))
        {
            Debug.Assert(this.Recomputes(known, (region, lowers, borrows), static (b, s) => b.HasCandidateBy(s.region, s.lowers, s.borrows)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return known;
        }

        var (question, row) = (this.OpenQuestion(), this.Region(region)!);
        if (!row.Published.IsEmpty || (SlotRegion(region) && !VarRegion(region) && row.FixedBy == RegionFixing.Declaration))
        {
            this.Meets(this.reachExists, question, region, false, borrows, region.Body);
        }
        else
        {
            for (var i = lowers ? row.Parents.Count : 0; !this.reachExists.Reached(question) && i < row.Parents.Count + (lowers ? row.BelowCount : 0); i++)
            {
                this.ExpandBound(this.reachExists, question, (region, false, borrows, region.Body), row, i);
            }

            if (!this.reachExists.Reached(question))
            {
                this.OriginProofMetrics?.CandidateStep(); // a row one of whose bounds is an end itself answers alone: the reader that takes its bounds counts it
            }
        }

        var has = this.CloseQuestion(question);
        if (this.reachVisits == visits && this.TableHolds() && this.tableAt == began)
        {
            this.reachRows[key] = has;
        }

        return has;
    }

    // KeepGiving's question: whether an operand that gives a variable of `body` nothing in one case gives it something in a larger one (Gives).
    private readonly struct GivesIn(BoundOrigin atom, ExecutableBody body) : ICaseAnswer
    {
        public bool Has(Binding binding, BorrowPattern borrows) => binding.Gives(atom, body, borrows);
    }

    // The existence walk and its facts, set aside while a check reads a spare walk (SetExistenceAside).
    private readonly record struct ExistenceAside(ReachWalk Walk, bool Waits, int Visits, int WalkVisits);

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

    // SPEC 15.3.6, 15.6.5: what is reached over the rows, as a least fixed point: a node is reached once `Need` of the nodes it waits for are, so
    // one that waits for itself alone never is. A region's node needs one bound, a meet's the choice of every operand that does not give itself, and one
    // reached. Reaching is passed on once per edge, so a walk is linear in the regions and relations it meets.
    private sealed class ReachWalk
    {
        private readonly Dictionary<(BoundOrigin Origin, bool Below, BorrowPattern Borrows, ExecutableBody Body), int> regions = new(); // Per body: what an Origin is to a node depends on the body that reads it (NodeOf).
        private readonly List<(int Need, bool Reached, int Waits)> nodes = new(); // Waits: the first of its edges, by `Next`, -1 none.
        private readonly List<(int To, int Next)> edges = new();
        private readonly Queue<(int Node, (BoundOrigin Origin, bool Below, BorrowPattern Borrows, ExecutableBody Body) Met)> open = new();
        private readonly Stack<int> passing = new();

        // The binders of the relations and positions met, present in their case or not: a walk of a case with no other of them a borrow reads the same.
        internal BorrowPattern Binders { get; set; }

        internal bool IsEmpty => this.nodes.Count == 0 && this.regions.Count == 0 && this.open.Count == 0;

        internal bool Reached(int node) => this.nodes[node].Reached;

        internal int Add(int need)
        {
            this.nodes.Add((need, false, -1));
            return this.nodes.Count - 1;
        }

        // The node of a met region, open until it is read (Next).
        internal int Region(BoundOrigin origin, bool below, BorrowPattern borrows, ExecutableBody body)
        {
            var key = (origin, below, borrows, body);
            if (!this.regions.TryGetValue(key, out var node))
            {
                this.regions.Add(key, node = this.Add(1));
                this.open.Enqueue((node, key));
            }

            return node;
        }

        internal bool Next(out int node, out (BoundOrigin Origin, bool Below, BorrowPattern Borrows, ExecutableBody Body) met)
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
