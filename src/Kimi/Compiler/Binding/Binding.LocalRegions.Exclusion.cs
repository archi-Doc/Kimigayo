// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// What a bound gives a variable's candidate (SPEC 15.3.6: "a bound that is a region without a candidate gives the candidate nothing"; PLAN G2973).
// - Responsibility: the one answer to whether a region has a candidate in a Semantics case, by either side of its row (HasCandidateBy; both sides of the
//   row, HasCandidateByRow), and what a bound gives by it: an upper one (Giving), a lower one (Gives), two of a solve (CandidateMeet), a variable's list
//   (KeepGiving: a case variable's bounds, CaseTaking; the entries of a region's value, ValueSources). By the same answer the upper bounds that a candidate
//   reads (TakenBounds: an own relation's only beside a candidate, PLAN G2483).
// - Inputs: the region graph's recorded rows (Binding.LocalRegions.cs), what a met node is (NodeOf, Stands: Chains.cs), a published value's entries, a
//   call's region's answer while a body is being bound (CallRegionComplete).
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
    private readonly List<BorrowPattern> leastCases = new(); // LeastCases' answers: each reader reads its own range by index and removes it, as runs nest.
    private readonly List<BoundOrigin?> givingWork = new(); // KeepGiving's answers, a range per list, as a bound's read may form another.
    private readonly List<BoundOrigin> settledWork = new(); // Settled's Origins, a range per question.
    private readonly List<RegionEntry> givenWork = new(); // GivenEntries' lists while they are formed, a range each, as givingWork.
    private ReachWalk reachExists = new(); // HasCandidateBy's walk, kept with its answers (reachRows; KeepTable), a store of the table (ExistenceAside).
    private ReachWalk? reachSpare; // DEBUG: the walk a check reads (ExistenceAside).
    private int reachOpen; // The existence questions open, whose walk KeepTable does not clear.
    private int casesOpen; // LeastCases' lists open, whose met binders (ReachWalk.Binders) KeepTable does not clear.
    private bool reachWaits; // Whether a question read Waiting since the existence rows were cleared: a waiting step then ends them (KeepTable).
    private int reachVisits; // Waiting's reads by open questions of a member a run makes and undoes (Waiting): a question that made one stores no answer.
    private int reachWalkVisits; // reachVisits where the walk was last cleared: a walk past it holds nodes no row may read.

    // A question LeastCases asks in each case: one of HasCandidateBy's answers, by value, so that no case allocates.
    private interface ICaseAnswer
    {
        bool Has(Binding binding, BorrowPattern borrows);
    }

    // SPEC 15.3.6 ("Every bound of a variable, a meet as a whole, is checked against its candidate"), 15.6.5 (O-747 (A); PLAN G2297, G2420): whether what a
    // reader takes as the value of `origin`, a region of a body, in the case whose borrows are `borrows` (A5's class), may not be outlived by every Origin
    // the body puts above the region, so that A5 relates each of the region's in-edges to that value (ReadMeetIn), as a meet's: a call's region leaves out
    // one of its sources (ValueSources), or a bound gives another's candidate less than the bound is (Giving), which bounds the region alone and its
    // candidate only where a reader takes that as the region's value (Taken); or a relation that gives the region no bound only checks that value (OnlyChecked). A
    // function of the rows, so of no reader's order.
    internal bool ReadsShorter(BoundOrigin origin, BorrowPattern borrows)
        => this.SourcesAreValue(origin) ? this.OnlyChecked(origin) || this.ValueSources(origin) != this.LocalRegionSources(origin)
            : this.TakenIn(origin, borrows) && this.Shortens(origin, borrows);

    // SPEC 15.3.6 ("What is only checked"): whether a relation that gives `origin` no bound has it at its shorter end (LocalRegion.OnlyChecked): no reader of the
    // region's candidate took with it what that relation names (MarkTaken).
    internal bool OnlyChecked(BoundOrigin origin) => this.Region(origin) is { OnlyChecked: true };

    // SPEC 15.6.5, 8.15.2: whether `origin`, a region of a body around the reader's, outlives its candidate in its own body in each of `cases`: no region that is one variable with it there
    // (VariableRegions, as where it is captured) has a bound that the candidate leaves out (Shortens), or that body checks it for a Closure that carries it (Taken). A nested body that
    // only names the region is told no more than that (UniversalRelations.ValueEdge).
    internal bool OutlivesCandidate(BoundOrigin origin, RegionCases cases)
    {
        var (varying, borrows, regions, start, outlives) = (this.VaryingBinders(origin.Binder!) ?? BorrowPattern.None, BorrowPattern.None, this.walkPath, this.walkPath.Count, true);
        var asked = PatternsIn(varying, cases);
        do
        {
            if ((asked & PatternAt(varying, borrows)) != 0)
            {
                var there = varying.IsNone ? BorrowPattern.All : borrows;
                regions.Add(origin); // also where it has a value of its own
                this.VariableRegions(origin, there, regions);
                for (var i = start; outlives && i < regions.Count; i++)
                {
                    outlives = this.TakenIn(regions[i], borrows) || !this.Shortens(regions[i], there);
                }

                regions.RemoveRange(start, regions.Count - start);
            }
        }
        while (outlives && !(borrows = borrows.Next(varying)).IsNone);
        return outlives;
    }

    // SPEC 15.6.5: whether a reader takes the value of `origin`, a region variable, in the case whose borrows are `borrows` (LocalRegion.Taken).
    private bool TakenIn(BoundOrigin origin, BorrowPattern borrows)
        => SlotRegion(origin) && this.Region(origin) is { Taken: not 0 and var taken } &&
            (taken & PatternAt(this.VaryingBinders(origin.Binder!) ?? BorrowPattern.None, borrows)) != 0;

    // SPEC 15.3.6: whether the candidate of `origin`, a region variable, in the case whose borrows are `borrows` may not be outlived by what the body puts above the region: a bound of it gives
    // the candidate less than it is (LeavesOut), or a relation only checks it (OnlyChecked).
    private bool Shortens(BoundOrigin origin, BorrowPattern borrows) => this.OnlyChecked(origin) || this.LeavesOut(origin, borrows);

    // Take in each case of `origin`'s region (VaryingBinders at its binder) where the slot `slot` is one; of an Origin without a region nobody reads the mark.
    private void Take(BoundOrigin origin, BorrowPattern slot)
    {
        var (varying, borrows) = (RegionOperand(origin) is { } region ? this.VaryingBinders(region.Binder!) ?? BorrowPattern.None : BorrowPattern.None, BorrowPattern.None);
        do
        {
            if ((slot & varying).PresentIn(borrows))
            {
                this.Take(origin, varying, borrows);
            }
        }
        while (!(borrows = borrows.Next(varying)).IsNone);
    }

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

    // SPEC 15.6.5 ("A region outlives its candidate .. in its own body where a Closure captures a value whose Type carries the region, whatever its body does with
    // the value", and each region that this names in turn; the owner's O-1215 (A)), 15.8.2: gives each region of `body`, the body of `function`, that a Closure
    // formed in it carries and that is read by its upper bounds its value as a lower bound, in exactly the cases where it is carried with that value, so that what
    // the inferred result publishes at an input is read with every end that the region leads to. The body's own relations never read it: a value that A5 judges with
    // it (Taken) keeps its candidate, one that a finite end of the body left without one included. So it stands while the result is published and the returned
    // values are read with it (PublishedResult), and the scope takes it back. Every value is read before the first is written, so none is formed
    // of another's lower bound.
    private CarriedScope BindCarried(FunctionKoto function, ExecutableBody body)
    {
        var (carried, values, entries, first) = (this.carriedCases, this.carriedValues, this.caseEntries, this.caseEntries.Count);
        Debug.Assert(this.unboundTargets.Count == 0, "One publication stands at a time: its scope takes back what the regions were given (InternalInvariant).");
        carried.Clear();
        values.Clear();
        var varying = this.carriers.ContainsKey(body) ? this.VaryingBinders(function) ?? BorrowPattern.None : BorrowPattern.None;
        for (var number = this.carriers.GetValueOrDefault(body); number != 0; number = this.carrierChain[number - 1].Before)
        {
            var at = -1;
            foreach (var entry in ClosurePlan(this.carrierChain[number - 1].Literal)!.Carried)
            {
                Carry(carried, entry.Origin, PatternsIn(varying, new(entry.Cases.Fixed)), ref at);
            }
        }

        this.CarryInTurn(varying, carried);
        foreach (var (region, cases) in carried)
        {
            if (region.Body != body || this.Region(region) is not { Published.IsEmpty: true, FixedBy: not RegionFixing.Pending })
            {
                continue;
            }

            var (start, borrows, bit) = (values.Count, BorrowPattern.None, 1UL);
            do
            {
                if ((cases & bit) != 0 && this.Table.Request(region, RegionCases.Exact(borrows, varying)) is ({ } value, _, false))
                {
                    var at = start;
                    while (at < values.Count && !ReferenceEquals(values[at].Value, value))
                    {
                        at++;
                    }

                    if (at == values.Count)
                    {
                        values.Add((region, value, 0));
                    }

                    values[at] = (region, value, values[at].Cases | bit);
                }

                bit <<= 1;
            }
            while (!(borrows = borrows.Next(varying)).IsNone);
        }

        foreach (var (region, value, cases) in values)
        {
            var row = this.Region(region)!;
            if (this.unboundTargets.Count == 0 || !ReferenceEquals(this.unboundTargets[^1].Row, row))
            {
                this.unboundTargets.Add((row, null));
                foreach (var target in row.Targets)
                {
                    this.unboundTargets.Add((row, target));
                }
            }

            CaseEntries(cases, varying, entries);
            for (var k = first; k < entries.Count; k++)
            {
                this.RecordTarget(region, row, new(value, entries[k]));
            }

            entries.RemoveRange(first, entries.Count - first);
        }

        return new(this);
    }

    // SPEC 15.3.6 ("the operand must outlive the candidate too"), 15.6.5 (PLAN G3721): a declaration or a call publishes a meet whole while its body may still give each region of
    // it a bound (Gives), and once every body has ended the value is read as what the meet gives (ValueSources). Where that is one region alone, what outlives the slot has that
    // region at its shorter end, a relation that no bound of the region says: it only checks it (MarkChecked), whoever reads the slot, as what leaves the slot leaves that region.
    // A meet that is left is checked as a meet. What it gives can differ by Semantics case (8.15.2) however it was published, so a region that is read so is marked here too
    // (LocalRegion.ByCase), with those published by case, and joins the regions that its body reads by value (ValuedRegions).
    private void MarkGiven()
    {
        foreach (var (region, row) in this.localRegions)
        {
            row.ByCase = !this.FixedAtCall(region) && !row.Published.IsEmpty && !this.ValueNumbers(region).IsNone;
            if (row.ByCase)
            {
                this.ValuedRegions(region.Body).Add(region);
            }

            foreach (var entry in row.Published.IsEmpty ? [] : this.ValueSources(region))
            {
                if (entry.Origin.Kind != OriginKind.Intersection && !row.Published.Contains(entry))
                {
                    this.MarkChecked(entry.Origin);
                }
            }
        }
    }

    // SPEC 15.6.5: marks every region that Final's bodies take as its value (LocalRegion.Taken), after the last proof has named its own (Take): those that a
    // Closure carries, and those that are read with a proof's (ReadWith), in turn; one that is taken by case joins those that its body reads by case (ValuedRegions).
    private void MarkTaken()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (ClosurePlan(this.nodes[i]) is { Published: true } plan)
            {
                foreach (var entry in plan.Carried)
                {
                    this.Take(entry.Origin, entry.Cases.Fixed);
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

        foreach (var (region, _) in this.localRegions)
        {
            if (!this.TakenBinders(region).IsNone)
            {
                this.ValuedRegions(region.Body).Add(region);
            }
        }
    }

    // SPEC 8.15.2, 15.6.5: the pair binders of the definition of `origin`, a region variable that is taken in one case and not in another (TakenIn), so that A5 judges
    // its body in each of its cases (ValueBinders); none for a region that is taken in every case or in none.
    private BorrowPattern TakenBinders(BoundOrigin origin)
        => SlotRegion(origin) && this.Region(origin) is { Taken: not 0 and var taken } && this.VaryingBinders(origin.Binder!) is { } every &&
            taken != PatternsIn(every, RegionCases.Every) ? every : BorrowPattern.None;

    // SPEC 8.15.2, 15.6.5 (PLAN G3630): the binders of the value that a reader takes for `origin`, a region of the body that A5 judges, where A5 relates what reaches the
    // region to that value (MirOrigins.MeetLaw): it is an operand of a meet (`inMeet`), or it reads shorter in one of its cases (ReadsShorter). None for any other: its
    // value holds each of its bounds, so its chains alone are judged, alike in every case.
    private BorrowPattern TakenValueBinders(BoundOrigin origin, bool inMeet)
    {
        var (binders, borrows) = (this.Region(origin) is { Taken: not 0 } ? this.Table.Binders(origin) : BorrowPattern.None, BorrowPattern.None);
        while (!inMeet && !binders.IsNone && !this.ReadsShorter(origin, borrows))
        {
            borrows = borrows.Next(binders);
            binders = borrows.IsNone ? BorrowPattern.None : binders;
        }

        return binders;
    }

    // SPEC 14.9.2 step 2, 15.3.6: whether one of `types`, a join's sources, names an Origin of the body being bound without a candidate.
    private bool NamesCandidateless(ReadOnlySpan<BoundType> types)
    {
        for (var i = 0; this.formingBody.IsBody && i < types.Length; i++)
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

    // SPEC 15.3.6: whether two different ones of `types` name an Origin that gives something, and one names an Origin that gives nothing. Where one alone gives, the common Type is its Type.
    private bool GivesBesideNone(ReadOnlySpan<BoundType> types)
    {
        var (first, two) = ((BoundType?)null, false);
        for (var i = 0; !two && i < types.Length; i++)
        {
            var gives = false;
            foreach (var origin in !ReferenceEquals(first, types[i]) && types[i].CarriesOrigin ? this.SummaryOf(types[i]).Nodes : [])
            {
                gives |= this.Giving(origin, this.formingBody, null) is not null;
            }

            (first, two) = gives ? (types[i], first is not null) : (first, two);
        }

        return two && this.NamesCandidateless(types);
    }

    // SPEC 15.3.6 ("What a bound gives"): what `bound`, a whole upper bound of a variable as `body` reads it, gives the variable's candidate in the
    // case whose borrows are `borrows`: itself; of a meet, the meet of the operands that give one; null, nothing, where it is a region without a
    // candidate, or a meet of such regions alone. `borrows` null: a solve's bound, which has no one case and is read while the body still gives its
    // regions bounds (Gives). It answers with the bound's names, of which the candidate is formed; the value of an equality's partner is FinalValue's.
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
    // such Origins. A region of a call with a recorded failure is none: the record stands alone (23.1.2). It is asked of every case at once, and two regions may
    // name each other, each in cases of its own (ValueSources), so each Origin is read once. Must not: ask whether it gives anything (Gives).
    private bool Settled(BoundOrigin atom, ExecutableBody body)
    {
        var (work, start, settled) = (this.settledWork, this.settledWork.Count, true);
        work.Add(atom);
        for (var i = start; settled && i < work.Count; i++)
        {
            var origin = work[i];
            if (FixedIn(origin, body) || FormedIn(origin, body))
            {
                continue;
            }

            settled = RegionIn(origin, body) && (!origin.Open || this.RecordedFailure(origin.Binder!) == BindingRequirement.None) && this.RegionBounded(origin);
            foreach (var entry in settled && this.Region(origin) is { GivesNothing: false } row ? row.Published : [])
            {
                for (var k = 0; !entry.Recorded && k < (entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands.Count : 1); k++)
                {
                    var named = entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands[k] : entry.Origin;
                    if (work.IndexOf(named, start) < 0)
                    {
                        work.Add(named);
                    }
                }
            }
        }

        work.RemoveRange(start, work.Count - start);
        return settled;
    }

    // SPEC 15.3.6: whether `atom`, an Origin that bounds a variable of `body`, gives the variable's candidate something in the case: the existence walk's
    // answer to that one bound (Meets), so HasCandidateBy's of a region; a fixed Origin and a Borrow's give themselves in every case.
    // `borrows` null: a solve's: whether it gives something in some case, or is not
    // Settled, so that it stays in the value, whose reader leaves it out once the body has ended (KeepGiving). A call's region without a published value,
    // or with one that is only what it is read as (GivesNothing), gives nothing; such a bound is then checked by its own row alone.
    private bool Gives(BoundOrigin atom, ExecutableBody body, BorrowPattern? borrows)
    {
        if (FixedIn(atom, body) || BodyLocalIn(atom, body))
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

        var (every, cases) = (this.VaryingBinders(atom.Binder!) ?? BorrowPattern.None, BorrowPattern.None);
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
    // what each gives (Giving); as recorded where neither gives anything ("No candidate"). The order of the bounds does not matter.
    private BoundOrigin CandidateMeet(BoundOrigin candidate, BoundOrigin bound)
        => (this.Giving(candidate, this.formingBody, null), this.Giving(bound, this.formingBody, null)) switch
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

                // A pattern with both numbers of a binder, a reader's of every case, is no case, and none is later than it.
                if (at.IsCase && !this.Gives(operand, body, at))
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
    // One that is a single vacant region, as it is named and as it is read, does not count (IsVacant; PLAN G4335). A meet always does: its row does not have what stands above a shorter one.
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
            left = left || (read is not null && (this.OnlyRead(bound.Origin, this.RegionBody(origin), borrows) || !ReferenceEquals(this.Giving(read, origin.Body, borrows), read)) &&
                !(this.IsVacant(this.ResolveReceiver(this.CompletedOrigin(bound.Origin))) && this.IsVacant(read)));
        }

        if (this.reachVisits == visits && this.TableHolds() && this.tableAt == at)
        {
            this.leftRows[(origin, borrows)] = left;
        }

        return left;
    }

    // SPEC 15.6.5: whether `origin` is one region whose own row has nothing above it, in whatever case: no bound (Parents, MeetParents), none that only checks it, and nothing that a body puts at it or at a
    // meet that names it (Supplied: also for an operand that its call fixed, which RecordOperands passes over; what a Type only states of such a meet is not there, and no value comes by that).
    private bool IsVacant(BoundOrigin origin)
        => IsLocalRegion(origin) && this.Region(origin) is null or { Parents.Count: 0, MeetParents: null or { Count: 0 }, Supplied: null or { Count: 0 }, OnlyChecked: false };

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

        return this.GivenEntries(region, null) is { } given ? CollectionsMarshal.AsSpan(given) : sources;
    }

    // SPEC 8.15.2 ("Cases are never merged"): the same for a reader of the case `least` alone that reads what the entries name in turn (RegionValueIn): of the numbers
    // that they stand by, those that stand there. Two regions may name each other, each in cases where the other's value does not name it back, so a list of every
    // case would read itself, also one of a single entry. A pattern with both numbers of a binder is no case, and every entry is read.
    private ReadOnlySpan<RegionEntry> ValueSources(BoundOrigin region, BorrowPattern least)
    {
        var sources = this.RecordedValue(region);
        var numbers = BorrowPattern.None;
        foreach (var entry in sources)
        {
            numbers |= entry.Cases.Numbers;
        }

        var stands = least & numbers;
        return numbers.IsNone || !stands.IsCase ? this.ValueSources(region)
            : this.GivenEntries(region, stands) is { } given ? CollectionsMarshal.AsSpan(given) : sources;
    }

    // The entries of the value of `region` as its row records them, before what each gives it is read (ValueSources): a published value's, else a call's region's sources,
    // which are none for one that a declaration found without a candidate (LocalRegion.GivesNothing): each is a later use's (15.4.4).
    private ReadOnlySpan<RegionEntry> RecordedValue(BoundOrigin region)
        => this.Region(region) is { Published.IsEmpty: false } row ? row.Published
            : this.SourcesAreValue(region) && this.Region(region) is not { GivesNothing: true } ? this.LocalRegionSources(region) : [];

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

    // ValueSources' row of the table (givenRows): what the entries that the value of `region` is the meet of (RecordedValue), those of the case `least` alone where one is asked,
    // give it (KeepGiving), null where each gives itself, so that they stand for it. So do those of a local's region that an equality fixes: it is the Origin that it is fixed
    // to, whatever that gives a candidate (15.3.6, "Equalities of a local declaration or call"). Read and written as each row is (TableHolds; reachVisits, as it asks the
    // existence walk).
    private List<RegionEntry>? GivenEntries(BoundOrigin region, BorrowPattern? least)
    {
        if (this.Region(region) is { FixedBy: RegionFixing.Declaration, FixedByEquality: true })
        {
            return null;
        }

        this.KeepTable();
        var (began, visits) = (this.tableAt, this.reachVisits);
        if (this.TableHolds() && this.givenRows.TryGetValue((region, least), out var known))
        {
            Debug.Assert(this.Recomputes(true, (region, least, known), static (b, s) => Same(b.GivenEntries(s.region, s.least), s.known)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return known;
        }

        var (work, start) = (this.givenWork, this.givenWork.Count);
        foreach (var entry in this.RecordedValue(region))
        {
            if (least is not { } borrows || entry.Cases.In(borrows))
            {
                work.Add(entry);
            }
        }

        var given = this.KeepGiving(work, start, region.Body, least ?? BorrowPattern.None).Less ? work.GetRange(start, work.Count - start) : null;
        work.RemoveRange(start, work.Count - start);
        if (this.reachVisits == visits && this.TableHolds() && this.tableAt == began)
        {
            this.givenRows[(region, least)] = given;
        }

        return given;

        static bool Same(List<RegionEntry>? now, List<RegionEntry>? known)
            => known is null ? now is null : now is not null && CollectionsMarshal.AsSpan(now).SequenceEqual(CollectionsMarshal.AsSpan(known));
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
        if (this.Region(met.Origin) is not { } row)
        {
            return;
        }

        var position = row.Row.At(met.Borrows);
        var either = position is not (OriginVariance.Covariant or OriginVariance.Contravariant) && (row.Row != default || SlotRegion(met.Origin));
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
            this.MeetsEnd(walk, node, read, null, met.Borrows, met.Body);
            return;
        }

        for (var k = 0; k < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); k++)
        {
            this.Meets(walk, node, read.Kind == OriginKind.Intersection ? read.Operands[k] : read, below, met.Borrows, met.Body);
        }
    }

    // SPEC 15.3.6, 15.6.5: `end`, an end of a chain met by `node` in the case. A region with a value there is that value, read in turn. A meet is "a meet once for
    // each choice of its operands": reached where each operand has a choice and one is reached; "a meet with an operand that has no choice gives none", and one that
    // names the region it is an end of has none. An operand that is none in the case (AtNoPosition) needs none, nor, in the value of `slot` (null: a bound as recorded),
    // does one solved from its upper bounds: without a candidate it gives the value nothing ("What a bound gives"), and with one it has a choice. Any other is
    // reached by its chains below or by its own row.
    private void MeetsEnd(ReachWalk walk, int node, BoundOrigin end, BoundOrigin? slot, BorrowPattern borrows, ExecutableBody body)
    {
        if (end.Kind != OriginKind.Intersection)
        {
            if (this.ValueMet(walk, end, borrows, body) is { } value)
            {
                this.MeetsEnd(walk, node, value, end, borrows, body);
                return;
            }

            this.Meets(walk, node, end, false, borrows, body);
            this.Meets(walk, node, end, true, borrows, body);
            return;
        }

        var need = 1;
        for (var k = 0; k < end.Operands.Count; k++)
        {
            need += Needs(end.Operands[k]) ? 1 : 0;
        }

        var (each, one) = (walk.Add(need), walk.Add(1));
        walk.Wait(each, node);
        walk.Wait(one, each);
        for (var k = 0; k < end.Operands.Count; k++)
        {
            var choice = walk.Add(1);
            this.MeetsEnd(walk, choice, end.Operands[k], null, borrows, body);
            walk.Wait(choice, one);
            if (Needs(end.Operands[k]))
            {
                walk.Wait(choice, each);
            }
        }

        bool Needs(BoundOrigin operand) => !this.AtNoPosition(operand, borrows) &&
            !(slot is not null && this.Region(operand) is { } row && row.Row.At(borrows) == OriginVariance.Covariant && this.ValueMet(walk, operand, borrows, body) is null);
    }

    // The value of `atom` in the case as the existence walk reads it below: the meet of its row's entries that stand there (PresentMeet), null for none.
    private BoundOrigin? ValueMet(ReachWalk walk, BoundOrigin atom, BorrowPattern borrows, ExecutableBody body)
    {
        if (this.ValueRow(atom, this.BodyFunction(body)) is not { } row)
        {
            return null;
        }

        BoundOrigin? value = null;
        walk.Binders |= row.Row.Covariant.Binders | row.Row.Contravariant.Binders;
        foreach (var entry in row.Published)
        {
            walk.Binders |= entry.Cases.Numbers;
            value = !entry.Cases.In(borrows) ? value : value is null ? entry.Origin : this.Meet(value, entry.Origin);
        }

        return value;
    }

    // What `atom`, met in the case by `node` of `walk`, below a region read by its lower bounds (`below`) or to be read by its own row, is to it (NodeOf): an
    // end reaches it; so does an Origin that rests on a failure, whose record stands alone (23.1.2), and one whose bounds are not all known, a `var` region
    // whose body still gives it bounds, or an Origin that an open initializer infers (InitializerForms):
    // its reader keeps it. A region with a published value in the case is that value (15.4.4), whatever a later use adds: above, each entry that gives; below, one
    // end (MeetsEnd). One without a candidate that its declaration fixed so, or that is none in the case (AtNoPosition), gives nothing, and below leads on as an inner node (15.6.5).
    // Any other is read by its own bounds (Expand), a region fixed at its call below by its sources too (FloorEnd).
    private void Meets(ReachWalk walk, int node, BoundOrigin atom, bool below, BorrowPattern borrows, ExecutableBody body)
    {
        var (row, valued) = (this.Region(atom), false);
        if (!below && row is { GivesNothing: true } && RegionIn(atom, body))
        {
            return; // in no case, and for good
        }

        walk.Binders |= row is null ? BorrowPattern.None : row.Row.Covariant.Binders | row.Row.Contravariant.Binders;
        if (below && this.ValueMet(walk, atom, borrows, body) is { } value)
        {
            this.MeetsEnd(walk, node, value, atom, borrows, body);
            return;
        }

        foreach (var entry in !below && this.ValueRow(atom, this.BodyFunction(body)) is { } published ? published.Published : [])
        {
            walk.Binders |= entry.Cases.Numbers;
            valued |= entry.Cases.In(borrows);
            for (var k = 0; entry.Cases.In(borrows) && !entry.Recorded && k < (entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands.Count : 1); k++)
            {
                this.Meets(walk, node, entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands[k] : entry.Origin, false, borrows, body);
            }
        }

        if (valued)
        {
            return;
        }

        var kind = this.NodeOf(atom, body);
        if (kind == RelationNode.None || this.InitializerForms(atom) || (SlotRegion(atom) && !this.RegionBounded(atom) && !this.Waiting(atom)) ||
            ((kind & RelationNode.End) != 0 && !((kind & RelationNode.Inner) != 0 && this.FixedAtCall(atom))))
        {
            walk.Reach(node);
            return;
        }

        var none = this.AtNoPosition(atom, borrows);
        if (!below && (none || this.Stands(atom, body, borrows)))
        {
            return;
        }

        walk.Wait(walk.Region(atom, below, borrows, body), node);
        if (below && !none && this.FixedAtCall(atom))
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
            met = met.IsNone ? met : met & (every ??= this.VaryingBinders(region.Binder!) ?? BorrowPattern.None);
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
    // (15.4.4), and a call's region that such a value names without a candidate has none (LocalRegion.GivesNothing). The binders that the walk met
    // (ReachWalk.Binders) are all that "no" depends on. A row of the region table (reachRows), read and written as each is (TableHolds); the walk goes on from
    // the questions asked before at the key.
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
        if (!row.Published.IsEmpty || row.GivesNothing || (SlotRegion(region) && !VarRegion(region) && row.FixedBy == RegionFixing.Declaration))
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

    // BindCarried's scope: its end takes back what the regions were given, a row whole, as an entry may have joined the cases of one that stood (MergeEntry).
    private readonly struct CarriedScope(Binding binding) : IDisposable
    {
        public void Dispose()
        {
            foreach (var (row, target) in binding.unboundTargets)
            {
                if (target is { } entry)
                {
                    row.Targets.Add(entry);
                }
                else
                {
                    row.Targets.Clear();
                    binding.regionVersion++;
                }
            }

            binding.unboundTargets.Clear();
        }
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
