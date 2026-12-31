// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The Origin solve of a call (SPEC 15.3.6, 8.15.2, 15.6.4 step 3).
// - Responsibility: what each fresh Origin of a call is in each Semantics case, each case solved alone: the classes of variables that the case makes equal,
//   each class's one candidate, and what is read of one without a candidate. Two feeders of one solve: the bounds that a candidate's evidence, clauses and premises
//   give (SolveCall), and those that the body has recorded on the regions of a call after its last relation (SolveCallRegions). Also the equalities that both this
//   solve and a comparison's read before any value (MarkEqualities).
// - Inputs: OriginInference's bounds, premises, positions, clauses and waiting variables; the rows of the body's regions; the premises at the use in the case.
// - Outputs: a value for each variable, or its region with an entry for each case (OriginInference.Opened); of a call's regions, their published values (PublishCallValue).
// - Invariants: no relation is taken away, split or given one side; a candidate depends on no order of the bounds or the variables; a region whose value is not
//   known yet is named, never guessed; the values are told apart by one set of numbers for a call (RegionCases.Exact). One solve is open at a time: its nodes, relations
//   and values end with it (EndCallSolve), and the lists that each case builds its classes and graph in are filled anew before they are read. A solve records nothing: a
//   trial's values are records only once its candidate is selected (RecordOpenings).
// - Prohibitions: no value folded over the cases; no judgment of a relation, which is owed after selection where it stands; no comparison (SolveComparison).
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<CallNode> callNodes = new(); // What the open solve values: the call's variables, in Variables' order, then the regions an earlier run opened.
    private readonly Dictionary<BoundOrigin, int> callIndex = new(ReferenceEqualityComparer.Instance); // Each node by its region.
    private readonly List<CallOutlives> callOutlives = new();
    private readonly List<(int Node, RegionCases Cases, CallValue Value)> callGiven = new(); // Values that stand before the solve, each in its cases; the first of a class that has one.
    private readonly List<int> callClassOf = new(); // The case's class of each node.
    private readonly List<CallClass> callClasses = new(); // The case's classes, reused, a class after each that bounds it from above.
    private readonly List<BorrowPattern> callCases = new(); // The cases solved, in Next's order.
    private readonly List<CallValue> callValues = new(); // Their values, a range of the solved nodes for each case.
    private readonly HashSet<int> callNamed = new(); // The nodes that a value, or a part of the call bound already, names by their region, though they have a value of their own.
    private readonly List<int> callHeads = new(); // The graph of ConnectCall: each node's last edge, an index into callEdges, or -1.
    private readonly List<(int To, int Next)> callEdges = new();
    private readonly List<int> callSets = new(); // ConnectCall's answer: each node's set, in the order in which they close.
    private readonly List<int> callStack = new();
    private readonly List<BoundOrigin> callPartners = new();
    private readonly Dictionary<ExecutableBody, List<BoundOrigin>> waitedRegions = new(); // Per body being bound, the regions of its calls that wait for its end (LocalRegion.AtCall), in their calls' order.
    private OriginInference? callInference; // The inference of the open solve; null for a call's recorded regions (SolveCallRegions).
    private Koto? callUse; // The call of the open solve; null: none is open.
    private int callSolved; // How many of callNodes the solve values.
    private RegionCases callAt; // The case being solved.
    private bool callWaits; // Whether the lower bounds being read lead to a region whose value is not known yet (CallEnds).

    private static int AtomCount(BoundOrigin origin) => origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;

    private static BoundOrigin AtomAt(BoundOrigin origin, int index) => origin.Kind == OriginKind.Intersection ? origin.Operands[index] : origin;

    // G1128 R1.3 (i) (G147 rulings 23, 26): each of the solve's facts over its variables (OriginInference.Marked, Apart) grows from the variables the solve
    // wrote it for (an own equality failed) to every variable whose bounds or premises read one, as an upper or a lower bound, a direct read inside the solve.
    private static void GrowFact(OriginInference inference, List<BoundOrigin> facts)
    {
        for (var grown = facts.Count != 0; grown;)
        {
            grown = false;
            foreach (var variable in inference.Variables)
            {
                if (!OriginInference.Reads(facts, variable.Origin) && ReadsFact(inference, facts, variable.Origin))
                {
                    facts.Add(variable.Origin);
                    grown = true;
                }
            }
        }
    }

    // Whether a bound or an input's premise of `variable` names a variable of `facts` (Marked, Apart) at its other end, itself or as
    // an operand of a meet.
    private static bool ReadsFact(OriginInference inference, List<BoundOrigin> facts, BoundOrigin variable)
    {
        foreach (var bound in inference.Bounds)
        {
            if ((ReferenceEquals(bound.Shorter, variable) && OriginInference.Reads(facts, bound.Longer)) || (ReferenceEquals(bound.Longer, variable) && OriginInference.Reads(facts, bound.Shorter)))
            {
                return true;
            }
        }

        foreach (var premise in inference.WellFormed)
        {
            if (ReferenceEquals(premise.Shorter, variable) && OriginInference.Reads(facts, premise.Longer))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6, 8.15.2, 15.6.4 step 3: the fresh Origins of a call, each Semantics case alone.
    // Input: the bounds, premises, positions and clauses that its producers collected (OriginInference), each with its cases, and the variables that wait
    // (OpensRegion). Output: in the spans each variable's one value, null for none, or its region, whose entries stand in OriginInference.Opened.
    private void SolveCall(OriginInference inference, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
    {
        Debug.Assert(!InComparison(inference.Comparison), "A contract comparison has its own solve (InternalInvariant; SolveComparison).");
        CloseStatics(inference.Statics, inference.StaticClauses, 0);
        this.MarkEqualities(inference);
        this.BeginCallSolve(inference.Use, inference);
        try
        {
            foreach (var (variable, polarity) in inference.Variables)
            {
                if (inference.FixedAt(variable) is { } value)
                {
                    this.callGiven.Add((this.callNodes.Count, RegionCases.Every, new(value)));
                }

                this.AddCallNode(this.CallName(inference, variable), inference.RowOf(variable), inference.OpensRegion.Contains(variable), polarity == 3);
            }

            this.callSolved = this.callNodes.Count;
            foreach (var (region, entry, waits, _) in inference.Opened)
            {
                if (!this.callIndex.TryGetValue(region, out var node))
                {
                    node = this.callNodes.Count;
                    this.callGiven.Add((node, RegionCases.Every, default));
                    this.AddCallNode(region, default, false, false);
                }

                if (node >= this.callSolved)
                {
                    this.callGiven.Add((node, entry.Cases, new(entry.Origin) { Lower = entry.Lower, Recorded = entry.Recorded, Waits = waits }));
                }
            }

            var varying = this.VaryingBinders(inference.Use);
            foreach (var bound in inference.Bounds)
            {
                this.Relate(this.EndAtCall(inference, bound.Longer, bound.LongerVariable), this.EndAtCall(inference, bound.Shorter, bound.ShorterVariable), varying is null ? default : bound.Cases, false);
            }

            foreach (var (longer, shorter, substitute, cases) in inference.WellFormed)
            {
                this.Relate(this.EndAtCall(inference, longer, substitute) with { Own = IsSlotVariable(shorter) }, this.EndAtCall(inference, shorter, true), varying is null ? default : cases, true);
            }

            this.SolveCases(varying ?? BorrowPattern.None);
            this.WriteCallValues(inference, origins, inputs, slotValues);
        }
        finally
        {
            this.EndCallSolve();
        }
    }

    // SPEC 15.3.6, 15.4.4: each call of the body being bound with a region that waits is solved once more, now that the body's relations are complete, in the calls' order, a
    // call's regions together, and what has a value then is fixed as at the call. One whose value is still not known has none in that case, and is read by its bounds:
    // until each call is solved by those that its call recorded (ForCandidate), as a later use's bound takes no part "in the candidate of a variable that a cycle makes it one with".
    // Called at the body's end, after its waiting closes (CompletePendingCloses), so no region of the body is `Pending` then.
    private void SolveWaitedCalls()
    {
        if (!this.waitedRegions.Remove(this.formingBody, out var waited))
        {
            return;
        }

        var (scratch, later, saved) = (this.RentRegionScratch(), this.RentRegionScratch(), this.completedBody);
        this.completedBody = this.formingBody;
        this.regionSteps++; // As SettleSignatureRows': the body's `var` regions have answers from here to the restore alone.
        try
        {
            foreach (var region in waited)
            {
                later.Index.Add(region, 0); // Those still to be solved (ReadInPlace).
            }

            for (var i = 0; i < waited.Count; i++)
            {
                later.Index.Remove(waited[i]);
                scratch.Work.Add(waited[i]);
                scratch.Index.Add(waited[i], 0);
                scratch.Placed.Add(waited[i], this.Region(waited[i])!.AtCall!.Row);
                if (i + 1 < waited.Count && ReferenceEquals(waited[i + 1].Binder, waited[i].Binder))
                {
                    continue;
                }

                this.SolveCallRegions(waited[i].Binder!, scratch, 0);
                foreach (var region in scratch.Work)
                {
                    var row = this.WrittenRegion(region);
                    if (!row.Published.IsEmpty)
                    {
                        if (row.FixedBy == RegionFixing.None)
                        {
                            this.FixAtCall(region, row, RegionFixing.Call);
                        }

                        this.HandBounds(region, row, row.Published);
                        row.AtCall = null;
                    }

                    this.ReadInPlace(region, later.Index);
                }

                scratch.Work.Clear();
                scratch.Index.Clear();
                scratch.Placed.Clear();
            }

            foreach (var region in waited)
            {
                this.WrittenRegion(region).AtCall = null; // Of one that its call gave no value.
            }
        }
        finally
        {
            this.completedBody = saved;
            this.regionSteps++;
            this.ReturnRegionScratch(later);
            this.ReturnRegionScratch(scratch);
        }
    }

    // SPEC 15.6.4 step 3, 15.3.6: the same solve over what the body has recorded on `regions` (Work), regions of `call` after its last relation: those of them
    // that some case leaves without a value; one that a case has already stands there. One that waited is solved over what the call itself recorded (AtCall), as a relation of "a later use" gives it none. Each one of `pass` (Index; PlaceBelow) that has a value now publishes it (PublishCallValue). A lower end of a region at no position that no equality bounds is a variable of the call, for a fit gives such
    // a region none: an inner node, read here by its region where it is one of these, and no end where it stands recorded as the value that it has. An own relation of a region (RegionBound.Own) is a premise here.
    private void SolveCallRegions(Koto call, RegionScratch regions, int pass)
    {
        this.BeginCallSolve(call, null);
        try
        {
            var asks = false;
            foreach (var region in regions.Work)
            {
                if (this.Region(region) is { } open && !this.StandInEach(open.Published, this.BodyFunction(this.formingBody), RegionCases.Every))
                {
                    foreach (var entry in open.Published)
                    {
                        this.callGiven.Add((this.callNodes.Count, entry.Cases, new(entry.Origin) { Lower = entry.Lower, Recorded = entry.Recorded }));
                    }

                    this.AddCallNode(region, open.Row, false, open.ForCandidate.Parents.Exists(static x => x.Equal), regions.Placed.GetValueOrDefault(region));
                    asks |= Asks(open, this.callNodes[^1].Rows);
                }
            }

            if (!asks)
            {
                return;
            }

            this.callSolved = this.callNodes.Count;
            var varying = this.VaryingBinders(call);
            foreach (var node in this.callNodes)
            {
                var row = this.Region(node.Region)!.ForCandidate;
                foreach (var bound in row.Parents)
                {
                    var stated = !this.NamesCall(bound.Origin) || (bound.Formed && IsDeclaringSlot(bound.Origin) && IsDeclaringSlot(node.Region));
                    RelateRead(Recorded(bound.Origin) with { Argument = stated ? bound.Evidence : null, Own = bound.Own }, new(node.Region), varying is null ? default : bound.Cases);
                }

                for (var i = 0; i < row.BelowCount; i++)
                {
                    var end = Recorded(row.Below(i).Origin);
                    // Between two of the regions, it is the end's own bound.
                    if ((node.Tied || node.Rows != default) && !this.callIndex.ContainsKey(end.Origin))
                    {
                        RelateRead(new(node.Region) { Own = row.Below(i).Own }, end, varying is null ? default : row.Below(i).Cases);
                    }
                }
            }

            this.SolveCases(varying ?? BorrowPattern.None);

            // What a value names by its region has published first, so that the value is read through it (ValueEntries).
            foreach (var named in (ReadOnlySpan<bool>)[true, false])
            {
                for (var node = 0; node < this.callSolved; node++)
                {
                    var (region, entries, start) = (this.callNodes[node].Region, this.valueAtoms, this.valueAtoms.Count);
                    if (this.callNamed.Contains(node) == named && regions.Index[region] == pass)
                    {
                        // Without a value in any case, and none that waits, it has no candidate, and no later relation gives it one (15.3.6, 15.6.4 step 3).
                        var (waits, row) = (this.CallEntries(node, entries), this.WrittenRegion(region));
                        var nothing = !waits && entries.Count == start;
                        if (row.GivesNothing != nothing)
                        {
                            row.GivesNothing = nothing;
                            this.regionSteps++; // Without an entry no publication moves the key (RegionTableKey.Steps).
                        }

                        if (waits && row.AtCall is null)
                        {
                            row.AtCall = row.AsRecorded(this.callNodes[node].Placed);
                            (CollectionsMarshal.GetValueRefOrAddDefault(this.waitedRegions, region.Body, out _) ??= new()).Add(region);
                        }

                        this.PublishCallValue(region, entries, start, waits);
                    }
                }
            }
        }
        finally
        {
            this.EndCallSolve();
        }

        // Whether the region, at the positions `at`, may have a value now that the call's first solve did not give it: it has none at all, or none in a case where it has a position or an upper bound.
        // Where no region has one, that solve has answered the call. Where one has, each takes part, for what one is reads the others.
        bool Asks(LocalRegion open, RegionRow at)
        {
            var (numbers, borrows, body) = (Leaving(open.Published) | at.Covariant.Binders | at.Contravariant.Binders, BorrowPattern.None, this.BodyFunction(this.formingBody));
            foreach (var bound in open.Parents)
            {
                numbers |= bound.Cases.Numbers;
            }

            var asks = open.Published.IsEmpty;
            do
            {
                var bounded = at.ExistsIn(borrows);
                foreach (var bound in open.Parents)
                {
                    bounded |= bound.Cases.In(borrows);
                }

                asks |= bounded && !this.StandsAt(open.Published, body, borrows);
            }
            while (!asks && !(borrows = borrows.Next(numbers)).IsNone);
            return asks;
        }

        CallEnd Recorded(BoundOrigin origin) => new(this.ResolveReceiver(this.CompletedOrigin(origin)));

        // An end that an earlier solve of the call gave a value naming one of these regions (Later) bounds as that value, in each case that has it: the classes and their
        // reading cycles then hold what it names, and no value names its own region, itself or through another's.
        void RelateRead(CallEnd longer, CallEnd shorter, RegionCases cases)
        {
            var (names, numbers, borrows) = (false, BorrowPattern.None, BorrowPattern.None);
            foreach (var end in (ReadOnlySpan<BoundOrigin>)[longer.Origin, shorter.Origin])
            {
                for (var i = 0; i < AtomCount(end); i++)
                {
                    foreach (var entry in Value(AtomAt(end, i)))
                    {
                        names |= this.NamesCall(entry.Origin);
                        numbers |= entry.Cases.Numbers;
                    }
                }
            }

            if (!names)
            {
                this.Relate(longer, shorter, cases, longer.Own);
                return;
            }

            do
            {
                var (above, below, at) = (ValueAt(longer.Origin, borrows), ValueAt(shorter.Origin, borrows), cases.And(RegionCases.Exact(borrows, numbers)));
                var own = longer.Own || this.HasOwn(below.Origin, above.Origin, at); // As where the bound is handed on (HandBound).
                this.Relate(above with { Own = own }, below, at, own);
            }
            while (!(borrows = borrows.Next(numbers)).IsNone);
        }

        // `end` in the case `borrows`: each atom as the meet of what its value names there, or itself.
        CallEnd ValueAt(BoundOrigin end, BorrowPattern borrows)
        {
            BoundOrigin? meet = null;
            for (var i = 0; i < AtomCount(end); i++)
            {
                BoundOrigin? value = null;
                foreach (var entry in Value(AtomAt(end, i)))
                {
                    value = !entry.Cases.In(borrows) ? value : value is null ? entry.Origin : this.Meet(value, entry.Origin);
                }

                value ??= AtomAt(end, i);
                meet = meet is null ? value : this.Meet(meet, value);
            }

            return new(meet!);
        }

        ReadOnlySpan<RegionEntry> Value(BoundOrigin atom) => ReferenceEquals(atom.Binder, call) && this.Region(atom) is { } row ? row.Published : [];
    }

    // SPEC 15.3.6, 8.15.2: once `region`, which waited for its body's end, is solved, each value of the body that names it is read again (ValueEntries), where it names no
    // region still to be solved (`later`): once for all that it names, as each reading records the value and hands its bounds on. An entry stood for the cases in which a region had
    // no value yet, and stands beside none that it has (EntryIn; no value holds a region of its own body that publishes one). Each such value's own region is recorded below `region`.
    private void ReadInPlace(BoundOrigin region, Dictionary<BoundOrigin, int> later)
    {
        var (row, body) = (this.Region(region)!, BodyOwner(region.Binder!));
        for (var i = 0; i < row.BelowCount; i++)
        {
            var slot = row.Below(i).Origin;
            if (this.ValueRow(slot, body) is not { AtCall: null } named || !Stands(named.Published))
            {
                continue;
            }

            var value = named.Published.ToArray();
            if (IsCallRegion(slot))
            {
                var start = this.valueAtoms.Count;
                this.valueAtoms.AddRange(value);
                this.PublishCallValue(slot, this.valueAtoms, start, false);
            }
            else
            {
                var equality = named.Equality;
                this.PublishRegionValue(slot, value, region.Binder!).Equality |= equality;
            }
        }

        // Whether `value` names `region`, none of `later`, and one that has a value now.
        bool Stands(ReadOnlySpan<RegionEntry> value)
        {
            var (names, valued) = (false, false);
            foreach (var entry in value)
            {
                for (var k = 0; k < AtomCount(entry.Origin); k++)
                {
                    var atom = AtomAt(entry.Origin, k);
                    if (later.ContainsKey(atom))
                    {
                        return false;
                    }

                    names |= ReferenceEquals(atom, region);
                    valued |= this.ValueRow(atom, body) is not null;
                }
            }

            return names && valued;
        }
    }

    // SPEC 15.6.4 step 3: the one publication of the value that a call fixes for its `region`, `entries` from `start` on, which it takes from the list: what the
    // body reads in its place, so an entry that names a region with a value is read through it (ValueEntries). An entry that names a `Pending` region of the body
    // is left out, as that region has no value before its close (O-799 (P)): until the call is solved once more its cases are read by the region's bounds. Without an entry the row stays open.
    // SPEC 15.3.6, 15.6.5: where a later relation can still change what an entry gives, or a case has none only because its value is not known yet (`waits`, CallEntries),
    // the value is complete with its body (Unsettled). A region that waits is solved once more at its body's end (AtCall, SolveWaitedCalls), whose publication adds those cases to this one.
    private void PublishCallValue(BoundOrigin region, List<RegionEntry> entries, int start, bool waits)
    {
        var (row, body, first, gives, unsettled) = (this.WrittenRegion(region), BodyOwner(region.Binder!), entries.Count, false, waits);

        for (var i = start; i < first; i++)
        {
            if (this.NamesPending(entries[i].Origin, body))
            {
                unsettled = true;
            }
            else
            {
                this.ValueEntries(entries[i], body, entries, first);
            }
        }

        this.LeaveItselfOut(entries, first, region);
        if (entries.Count != first)
        {
            ReadOnlySpan<RegionEntry> published = CollectionsMarshal.AsSpan(entries)[first..];
            foreach (var entry in published)
            {
                gives |= !entry.Recorded;
                for (var k = 0; !unsettled && k < AtomCount(entry.Origin); k++)
                {
                    unsettled = !this.Settled(AtomAt(entry.Origin, k), region.Body);
                }
            }

            row.Publish(published, this.MovingCases(region, row, this.EveryEntry(published)!));
            (row.Body, row.Equality, row.GivesNothing, row.Unsettled) = (body, true, !gives && !unsettled, unsettled);
            this.valuesByCase |= CasedValue(row);
            this.KeepValue(region);
        }

        entries.RemoveRange(start, entries.Count - start);
    }

    // SPEC 15.3.6: of the entries from `start` on, the value of `region`, what names it itself is left out, as a region that they name may have a value that names it:
    // an operand of a meet, as `region` below `a & region` is `region` below `a`, and an entry that is the region alone.
    private void LeaveItselfOut(List<RegionEntry> entries, int start, BoundOrigin region)
    {
        for (var i = entries.Count - 1; i >= start; i--)
        {
            var value = entries[i].Origin;
            if (ReferenceEquals(value, region))
            {
                entries.RemoveAt(i);
            }
            else if (value.Kind == OriginKind.Intersection && value.Operands.Contains(region))
            {
                var (rest, count) = (this.originScratch.Rent(value.Operands.Count), 0);
                for (var k = 0; k < value.Operands.Count; k++)
                {
                    rest[count] = value.Operands[k];
                    count += ReferenceEquals(rest[count], region) ? 0 : 1;
                }

                entries[i] = entries[i] with { Origin = this.MeetOf(rest.AsSpan(0, count)) };
                this.originScratch.Return(rest, clearArray: true);
            }
        }
    }

    private void BeginCallSolve(Koto use, OriginInference? inference)
    {
        Debug.Assert(this.callUse is null && this.callNodes.Count == 0 && this.callValues.Count == 0, "One call is solved at a time, and its rows end with its solve (InternalInvariant; EndCallSolve).");
        (this.callUse, this.callInference) = (use, inference);
    }

    private void EndCallSolve()
    {
        (this.callUse, this.callInference, this.callSolved, this.callAt, this.callWaits) = (null, null, 0, default, false);
        this.callNodes.Clear();
        this.callIndex.Clear();
        this.callOutlives.Clear();
        this.callGiven.Clear();
        this.callCases.Clear();
        this.callValues.Clear();
        this.callNamed.Clear();
    }

    private void AddCallNode(BoundOrigin region, RegionRow row, bool waits, bool tied, RegionRow placed = default)
    {
        this.callIndex.Add(region, this.callNodes.Count);
        this.callNodes.Add(new(region, row, waits, tied, placed));
    }

    // `atom`, an atom of an end that the callee's declaration states, as the solve names it: a variable by its region, so that no Origin of the caller, which in a
    // recursive call may be the same object, is taken for it; any other as the call reads it.
    private BoundOrigin CallName(OriginInference inference, BoundOrigin atom)
        => !inference.IsVariable(atom) ? this.AtomsAtUse(atom, inference.Use) : inference.SolvesSlotVariable(atom) ? atom : this.CallRegion(inference.Use, atom);

    private readonly struct CallNameImage(Binding binding, OriginInference inference) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.CallName(inference, atom);
    }

    // An end of a bound or a premise as the solve reads it: `variable`, the callee's or one that names a slot variable; else the caller's own. One of these that names a
    // region of this call is of a part that waited and was bound at that region (J2), which therefore stays its variable's solution (callNamed).
    private CallEnd EndAtCall(OriginInference inference, BoundOrigin end, bool variable)
    {
        for (var i = 0; !variable && i < AtomCount(end); i++)
        {
            if (this.callIndex.TryGetValue(AtomAt(end, i), out var node))
            {
                this.callNamed.Add(node);
            }
        }

        if (!variable || this.AtomNamesVariable(inference, end))
        {
            return variable ? new(end, true) : new(this.AtomsAtUse(end, inference.Use));
        }

        var image = new CallNameImage(this, inference);
        return new(this.MeetImage(end, ref image, out _));
    }

    // SPEC 15.3.6 ("`(a and b) outlives c` exactly when `a outlives c` and `b outlives c`"): records `longer outlives shorter` for the solve, a longer meet that holds a
    // projection's atom operand by operand, since such an atom is read in each case alone. One that stands in no case is none, and its numbers move nothing.
    private void Relate(CallEnd longer, CallEnd shorter, RegionCases cases, bool premise)
    {
        if (cases.IsEmpty || !cases.Fixed.IsCase)
        {
            return;
        }

        if (!longer.Projects || longer.Origin.Kind != OriginKind.Intersection)
        {
            this.callOutlives.Add(new(longer, shorter, cases, premise));
            return;
        }

        for (var i = 0; i < AtomCount(longer.Origin); i++)
        {
            this.Relate(this.EndAtCall(this.callInference!, AtomAt(longer.Origin, i), true) with { Own = longer.Own }, shorter, cases, premise);
        }
    }

    // SPEC 8.15.2: solves each case of the numbers that move a value of the call (CallNumbers), in one premise session.
    private void SolveCases(BorrowPattern varying)
    {
        var (numbers, borrows, session) = (this.CallNumbers(varying), BorrowPattern.None, this.OpenPremiseSession());
        try
        {
            do
            {
                var classes = this.IndexCallCase(RegionCases.Exact(borrows, numbers));
                this.callCases.Add(borrows);
                for (var at = 0; at < classes; at++)
                {
                    this.CallCandidate(at);
                }

                for (var node = 0; node < this.callSolved; node++)
                {
                    // Of a class without a value, or with none yet (`Waits`), each variable is still the one region ("equal and solved as one").
                    var value = this.CallCandidate(this.callClassOf[node]);
                    value = value.Origin is null && this.callClasses[this.callClassOf[node]].Region is { } one && !ReferenceEquals(one, this.callNodes[node].Region) ? new(one) { Recorded = true } : value;
                    this.callValues.Add(value with { Later = NamesLater(value.Origin) });
                }
            }
            while (!(borrows = borrows.Next(numbers)).IsNone);
        }
        finally
        {
            session?.Close();
        }

        // Whether a value names a class by its region (ReadCallAtom) that has one of its own: it waits, or it lies on the reading cycle of the value's class.
        bool NamesLater(BoundOrigin? value)
        {
            for (var i = 0; value is not null && i < AtomCount(value); i++)
            {
                if (this.callIndex.TryGetValue(AtomAt(value, i), out var node) && this.CallCandidate(this.callClassOf[node]) is { Waits: true } or { Gives: true })
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 8.15.2: the numbers of `varying`, the definition's, that can move a value of the call: those of its relations and positions, those by which a region of
    // the body that an end names differs, by its value or, while a `var` holds that back, by its recorded bounds in turn, and, where some class compares two ends, those of
    // the premises that may order two of them, or of what is read in their place in turn (OriginPremiseClosure.CasesBetween). A premise that leads from none of them to another
    // moves no value, so a call that no binder touches has one case, whatever its definition states. An end that is still the callee's expression (CallEnd.Projects) stands in no
    // graph before its case is read, so there each number that the graph holds counts.
    private BorrowPattern CallNumbers(BorrowPattern varying)
    {
        if (varying.IsNone || this.callNodes.Count == 0)
        {
            return BorrowPattern.None;
        }

        var (numbers, compares, projects, scratch) = (BorrowPattern.None, 0, false, this.RentRegionScratch());
        var (ends, body) = (scratch.Work, this.BodyFunction(this.formingBody));
        try
        {
            foreach (var node in this.callNodes)
            {
                numbers |= node.Rows.Covariant.Binders | node.Rows.Contravariant.Binders;
            }

            foreach (var given in this.callGiven)
            {
                numbers |= given.Cases.Numbers;
            }

            foreach (var relation in this.callOutlives)
            {
                numbers |= relation.Cases.Numbers;
                compares += relation.Premise || !relation.Cases.IsEvery ? 2 : this.NamesCall(relation.Longer.Origin) ? 1 : 0;
                AddEnds(relation.Longer);
                AddEnds(relation.Shorter);
            }

            for (var i = 0; i < ends.Count; i++)
            {
                numbers |= this.EntryConditions(ends[i], body);
                if (!RegionIn(ends[i], this.formingBody) || this.Region(ends[i]) is not { } row)
                {
                    continue;
                }

                foreach (var entry in row.Published)
                {
                    AddEnds(new(entry.Origin));
                }

                if (row.Published.IsEmpty)
                {
                    foreach (var bound in row.Parents)
                    {
                        numbers |= bound.Cases.Numbers;
                        AddEnds(new(bound.Origin));
                    }

                    for (var below = 0; below < row.BelowCount; below++)
                    {
                        numbers |= row.Below(below).Cases.Numbers;
                        AddEnds(new(row.Below(below).Origin));
                    }
                }
            }

            if (compares > 1 && (projects || ends.Count > 1) && !varying.Less(numbers).IsNone)
            {
                var graph = this.PremiseGraph(this.callNodes[0].Region, ends, 0);
                numbers |= graph is null ? varying : projects ? graph.Closure.Cases : graph.Closure.CasesBetween(ends);
                if (graph is not null)
                {
                    this.ReturnPremises(graph);
                }
            }

            return numbers & varying;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        // The ends of a premise that `end` may be: its atoms as a proof request reads them (OriginAtUse), but a region by its name, whose values are ends too.
        void AddEnds(CallEnd end)
        {
            projects |= end.Projects;
            var origin = end.Projects ? end.Origin : this.SlotAtUse(end.Origin, this.callUse!);
            for (var i = 0; i < AtomCount(origin); i++)
            {
                if (!this.callIndex.ContainsKey(AtomAt(origin, i)) && scratch.Index.TryAdd(AtomAt(origin, i), 0))
                {
                    ends.Add(AtomAt(origin, i));
                }
            }
        }
    }

    // The classes of the case `at` and their rows, over the relations that stand in it. SPEC 15.3.6 ("variables connected by a cycle of `outlives` relations are equal
    // and solved as one"): one row for each class, which closes after every class that bounds it from above. A class is named by the place that the call opens for a part that waits
    // (CallNode.Waits, in every case alike), if it has one, for that part is fitted there, else by its first variable. Returns how many there are.
    private int IndexCallCase(RegionCases at)
    {
        this.callAt = at;
        this.BeginCallGraph(this.callNodes.Count);
        foreach (var relation in this.callOutlives)
        {
            for (var i = 0; relation.Cases.In(at.Fixed) && this.callIndex.TryGetValue(relation.Shorter.Origin, out var shorter) && i < AtomCount(relation.Longer.Origin); i++)
            {
                if (this.callIndex.TryGetValue(AtomAt(relation.Longer.Origin, i), out var longer))
                {
                    this.AddCallEdge(shorter, longer);
                }
            }
        }

        var (count, reads) = (this.ConnectCall(), false);
        this.callClassOf.Clear();
        this.callClassOf.AddRange(this.callSets);
        for (var c = 0; c < count; c++)
        {
            if (c == this.callClasses.Count)
            {
                this.callClasses.Add(new());
            }

            this.callClasses[c].Clear(c);
        }

        for (var node = 0; node < this.callNodes.Count; node++)
        {
            var into = this.callClasses[this.callClassOf[node]];
            into.Region = into.Region is null || (this.callNodes[node].Waits && !into.Waits) ? this.callNodes[node].Region : into.Region; // `into.Waits`: named so already.
            into.Row = into.Row.Join(this.callNodes[node].RowAt(at.Fixed));
            into.Waits |= this.callNodes[node].Waits;
            into.Tied |= this.callNodes[node].Tied;
        }

        foreach (var (node, cases, value) in this.callGiven)
        {
            if (cases.In(at.Fixed) && this.callClasses[this.callClassOf[node]] is { Candidate: null or { Origin: null } } into)
            {
                (into.Given, into.Candidate) = (true, value);
            }
        }

        foreach (var (longer, shorter, cases, premise) in this.callOutlives)
        {
            if (!cases.In(at.Fixed))
            {
                continue;
            }

            if (this.callIndex.TryGetValue(shorter.Origin, out var below))
            {
                this.callClasses[this.callClassOf[below]].AddUpper(longer, cases.IsEvery, premise);
            }

            for (var i = 0; (!premise || longer.Own) && i < AtomCount(longer.Origin); i++)
            {
                if (this.callIndex.TryGetValue(AtomAt(longer.Origin, i), out var above))
                {
                    this.callClasses[this.callClassOf[above]].Lowers.Add(shorter with { Argument = longer.Argument, Own = longer.Own });
                }
            }

            reads |= longer.Projects || shorter.Projects || (shorter.Origin.Kind == OriginKind.Intersection && this.NamesCall(shorter.Origin));
        }

        if (reads)
        {
            this.CloseCallReadings(count);
        }

        return count;
    }

    // SPEC 15.3.6 ("where reading in turn comes back to a variable whose candidate is being read, every variable on that reading cycle ... takes its own candidate"): the
    // reading cycles of the case's `count` classes (CallClass.Ring), asked only where a class reads another's value otherwise than as an upper bound of its own: an
    // operand of a shorter meet, or a variable that a projection's atom names. Node c is what class c's candidate reads, count + c what its lower bounds lead to.
    private void CloseCallReadings(int count)
    {
        this.BeginCallGraph(2 * count);
        for (var at = 0; at < count; at++)
        {
            var read = this.callClasses[at];
            if (read.Given)
            {
                continue; // It reads nothing: its value stood before.
            }

            foreach (var upper in read.Uppers)
            {
                AddReads(at, upper);
            }

            if (read.Row.At(this.callAt.Fixed) != OriginVariance.Covariant)
            {
                this.AddCallEdge(at, count + at);
            }

            foreach (var lower in read.Lowers)
            {
                if (this.callIndex.TryGetValue(lower.Origin, out var below))
                {
                    this.AddCallEdge(count + at, count + this.callClassOf[below]);
                }
                else
                {
                    AddReads(count + at, lower);
                }
            }
        }

        this.ConnectCall();
        for (var at = 0; at < count; at++)
        {
            this.callClasses[at].Ring = this.callSets[at];
        }

        // Each class whose candidate `end` reads; below an operand of a meet also what its lower bounds lead to, as its choices are those where it has no candidate.
        void AddReads(int from, CallEnd end)
        {
            for (var i = 0; i < AtomCount(end.Origin); i++)
            {
                var atom = AtomAt(end.Origin, i);
                if (!end.Projects)
                {
                    Read(from, atom);
                    continue;
                }

                foreach (var node in atom.Projection is { } projection ? this.SummaryOf(projection).Nodes : [atom])
                {
                    if (this.callInference!.IsVariable(node))
                    {
                        Read(from, this.CallName(this.callInference, node));
                    }
                }
            }
        }

        void Read(int from, BoundOrigin atom)
        {
            if (this.callIndex.TryGetValue(atom, out var node))
            {
                this.AddCallEdge(from, this.callClassOf[node]);
                if (from >= count)
                {
                    this.AddCallEdge(from, count + this.callClassOf[node]);
                }
            }
        }
    }

    private void BeginCallGraph(int count)
    {
        this.callEdges.Clear();
        this.callHeads.Clear();
        this.callSets.Clear();
        for (var i = 0; i < count; i++)
        {
            this.callHeads.Add(-1);
            this.callSets.Add(Unvisited);
        }
    }

    private void AddCallEdge(int from, int to)
    {
        this.callEdges.Add((to, this.callHeads[from]));
        this.callHeads[from] = this.callEdges.Count - 1;
    }

    // Tarjan's sets of the graph, each numbered after every set that it leads to (callSets); how many there are.
    private int ConnectCall()
    {
        var count = 0;
        for (var node = 0; node < this.callSets.Count; node++)
        {
            if (this.callSets[node] == Unvisited)
            {
                Visit(node);
            }
        }

        return count;

        int Visit(int node)
        {
            var (own, low) = (this.callStack.Count, this.callStack.Count);
            this.callStack.Add(node);
            this.callSets[node] = ~own; // open: its place on the stack
            for (var edge = this.callHeads[node]; edge >= 0; edge = this.callEdges[edge].Next)
            {
                var set = this.callSets[this.callEdges[edge].To];
                low = Math.Min(low, set == Unvisited ? Visit(this.callEdges[edge].To) : set < 0 ? ~set : low);
            }

            if (low == own)
            {
                for (var i = own; i < this.callStack.Count; i++)
                {
                    this.callSets[this.callStack[i]] = count;
                }

                this.callStack.RemoveRange(own, this.callStack.Count - own);
                count++;
            }

            return low;
        }
    }

    // SPEC 15.3.6 ("Candidate", its table): the value of the class `at` in the case, read once, after every class that it reads (a read of a class on its own reading
    // cycle names that class instead: ReadCallAtom, CallChoices).
    private CallValue CallCandidate(int at)
    {
        var row = this.callClasses[at];
        if (row.Candidate is { } known)
        {
            return known;
        }

        this.OriginProofMetrics?.CallCaseStep();
        var value = Solve();
        row.Candidate = value;
        return value;

        CallValue Solve()
        {
            // A contravariant variable reads no upper bound, a covariant one no lower one; any other the lower ones only where no upper one gives something. One that waits may take a covariant place yet.
            var position = row.Row.At(this.callAt.Fixed);
            if ((row.Tied || (this.callInference is null && position is not (OriginVariance.Covariant or OriginVariance.Contravariant))) && this.CallPartner(row) is { } partner)
            {
                return new(partner); // "Unless fixed by equality"
            }

            if (IsPlaceVariable(row.Region!) && this.Region(row.Region!)?.Place is { } equal)
            {
                return new(equal); // "The proven equality", which the part's fit to its place gives (PartRegion).
            }

            var (upper, form, held) = position == OriginVariance.Contravariant && !row.Waits ? default : this.CallUpper(at);
            if (row.Waits || (held && !ReadsLowerBounds(position, upper is not null)))
            {
                return new(upper ?? (held ? form : null)) { Waits = true };
            }

            if (!ReadsLowerBounds(position, upper is not null))
            {
                // Whether an upper bound gives something decides the side, so where only one whose value is not known yet does, the side is not known either.
                return upper is null ? Form() : position == OriginVariance.Covariant || LowersStated(row) || this.WaitingAtoms(upper) < AtomCount(upper) || this.HoldsOpened(upper) ? new(upper) { Static = StaticBeside(upper) } : new(null) { Waits = true };
            }

            var (lower, waits) = this.CallLower(at);
            return waits || (held && lower is null) ? new(null) { Waits = true } : lower is null ? Form() : new(lower) { Lower = true };

            // "No candidate": "read as what the row forms from them as recorded, if it forms one", from the upper bounds alone.
            CallValue Form() => form is null ? default : new(form) { Recorded = true };
        }

        // CallValue.Static of the class, whose upper bounds give `upper`.
        bool StaticBeside(BoundOrigin upper)
        {
            var open = false;
            for (var i = 0; i < AtomCount(upper); i++)
            {
                open |= this.callIndex.TryGetValue(AtomAt(upper, i), out var node) && this.CallCandidate(this.callClassOf[node]) is { Waits: true, Origin: null };
            }

            for (var i = 0; open && i < row.Uppers.Count; i++)
            {
                if (this.ReadCallUpper(row.Uppers[i], at).Gives is { Kind: OriginKind.Static })
                {
                    return true;
                }
            }

            return false;
        }

        // Whether each lower end is one that the Type of the one argument that bounds the class from above states (StatedAtArgument): then it leaves the side to that bound.
        static bool LowersStated(CallClass row)
        {
            foreach (var lower in row.Lowers)
            {
                foreach (var upper in row.Uppers)
                {
                    if (lower.Argument is null || !ReferenceEquals(upper.Argument, lower.Argument))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    // SPEC 15.3.6 ("Invariant | The proven equality"), 15.6.1: the caller's own Origin that the case ties the class to from both sides; of several, which are equal, the
    // one that EqualityValue takes. A premise ties none, as it is an upper bound alone. Only of a class that evidence ties so (Tied, ReadEquality's test): an argument
    // above it and the expected result below it are two relations, of which one that fails is recorded where it is asked.
    // "In the body that declares the local, outside a contract comparison made there, a bound that is that region is instead its candidate": a `let` slot and the Origin
    // that its declaration fixed are one partner. Its name is the one slot that itself stands above and below the class, as a Function Type `(x) -> x` puts it, whose
    // comparison asks for the slot; without one, the one slot above it. An argument's own slot stands above alone, and only where its value differs by case. Where two stand
    // alike it is the value: no comparison proves two slots equal. Each case names its own.
    private BoundOrigin? CallPartner(CallClass row)
    {
        this.callPartners.Clear();
        for (var i = 0; i < row.Bounds; i++)
        {
            var above = Partner(row.Uppers[i]);
            for (var j = 0; above is not null && j < row.Lowers.Count; j++)
            {
                if (ReferenceEquals(above, Partner(row.Lowers[j])))
                {
                    this.callPartners.Add(Name(above));
                    above = null;
                }
            }
        }

        return this.EqualityValue(this.callPartners);

        // An end that no variable stands in, as the body reads it in the case: a `let` slot is there the Origin that its declaration fixed.
        BoundOrigin? Partner(CallEnd end)
            => end.Projects || this.NamesCall(end.Origin) ? null : this.RegionValueIn(end.Origin, this.BodyFunction(this.formingBody), this.callAt.Fixed);

        BoundOrigin Name(BoundOrigin value)
        {
            var (name, both, several) = ((BoundOrigin?)null, false, false);
            for (var i = 0; i < row.Bounds; i++)
            {
                var origin = row.Uppers[i].Origin;
                if (ReferenceEquals(origin, value) || ReferenceEquals(origin, name) || !ReferenceEquals(Partner(row.Uppers[i]), value))
                {
                    continue;
                }

                var below = StandsBelow(origin);
                (name, both, several) = name is null || (below && !both) ? (origin, below, false) : (name, both, several || below == both);
            }

            return name is null || several ? value : name;
        }

        bool StandsBelow(BoundOrigin origin)
        {
            foreach (var lower in row.Lowers)
            {
                if (ReferenceEquals(lower.Origin, origin))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6 ("the meet of all upper bounds"; "What a bound gives"): what the upper bounds of the class `at` give it in the case, null for nothing, and only then
    // what the row forms from them as recorded. The bounds of every case join as they are; one of some cases and a premise only where it is not proven to outlive
    // the meet so far, so that the value names no Origin that it does not depend on (15.2.2). A premise only shortens a value and never is one over a Type's owned Origins (DECISIONS R7-M422), and
    // where it is an own relation (CallEnd.Own), which joins the value that the other bounds give. Held: such a one stands beside bounds whose own value is still to come.
    private (BoundOrigin? Given, BoundOrigin? Form, bool Held) CallUpper(int at)
    {
        var (row, given, form, held) = (this.callClasses[at], (BoundOrigin?)null, (BoundOrigin?)null, false);
        for (var i = 0; i < row.Uppers.Count; i++)
        {
            var (gives, recorded) = this.ReadCallUpper(row.Uppers[i], at);
            if (gives is not null && this.StatedAtArgument(row, row.Uppers[i], gives))
            {
                continue;
            }

            if (row.Uppers[i].Own && (given is null || (this.NamesCall(given) && this.WaitingAtoms(given) == AtomCount(given))))
            {
                held = true;
            }
            else if (gives is not null && (given is not null || i < row.Bounds || !HoldsOwnedAtom(gives)))
            {
                given = given is null ? gives : i < row.Every || !this.OutlivesInCase(gives, given) ? this.Meet(given, gives) : given;
            }

            form = recorded is null || given is not null || row.Uppers[i].Own ? form : form is null ? recorded : this.Meet(form, recorded);
        }

        return (given, given is null ? form : null, held);
    }

    // SPEC 15.3.6, 15.6.1, 15.6.4 step 3: whether the upper bound `end` of `row`, another region of the declaring Type that `gives` its value, comes from an argument whose own Type states it
    // (RegionBound.Formed) and repeats it: that Type holds what bounds both regions, and the value is the one that it gives there, as the body reads both. The Type is asked, not the
    // argument that a bound names: arguments of one Type give one bound, which keeps one of them. The relation was judged or recorded where that Type was formed, so the
    // value of `row` is the argument's own Origin, not its meet with `gives`. The call owes the relation over its values all the same (HandBounds), so leaving the bound out admits no
    // program that the relation refuses.
    private bool StatedAtArgument(CallClass row, CallEnd end, BoundOrigin gives)
    {
        if (!this.callIndex.TryGetValue(end.Origin, out var node) || end.Argument is not { } argument || BoundTypeOf(argument) is not { } type)
        {
            return false;
        }

        var (held, bounded) = (this.SummaryOf(type).Nodes, false);
        for (var i = 0; !bounded && i < row.Uppers.Count; i++)
        {
            bounded = Gives(row.Uppers[i]);
        }

        if (!bounded)
        {
            return false;
        }

        var (of, stated) = (this.callClassOf[node], false);
        foreach (var upper in this.callClasses[of].Uppers)
        {
            if (Gives(upper))
            {
                stated = this.ReadCallUpper(upper, of).Gives is { } read && ReferenceEquals(Read(read), Read(gives));
                if (!stated)
                {
                    return false;
                }
            }
        }

        return stated;

        bool Gives(CallEnd upper)
        {
            var (read, given) = (Read(upper.Origin), false);
            for (var i = 0; !given && !this.NamesCall(upper.Origin) && i < held.Length; i++)
            {
                given = ReferenceEquals(Read(held[i]), read);
            }

            return given;
        }

        BoundOrigin Read(BoundOrigin origin) => this.RegionValueIn(origin, this.BodyFunction(this.formingBody), this.callAt.Fixed);
    }

    // SPEC 15.3.6 ("What a bound gives": "In a meet that is an upper bound, such an operand gives nothing as well: the other operands give the candidate"): what `end`, an
    // upper bound of the class `at`, gives, null for nothing, and only then the end as recorded; neither where the class alone stands in it. The meet is normalized before it is
    // read (LeavesMeet).
    private (BoundOrigin? Gives, BoundOrigin? Recorded) ReadCallUpper(CallEnd end, int at)
    {
        var origin = this.CaseEnd(end, at);
        var count = AtomCount(origin);
        var parts = this.originScratch.Rent(2 * count); // What each atom gives, at its place; then what those are read as that give nothing.
        var (rest, kept, whole) = (count, 0, false);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var (read, gives) = this.ReadCallAtom(AtomAt(origin, i), at);
                parts[i] = gives ? read! : null!;
                if (!gives && read is not null)
                {
                    parts[rest++] = read;
                }
            }

            var nothing = rest == count ? null : this.MeetOf(parts.AsSpan(count, rest - count));
            for (var i = 0; i < count; i++)
            {
                if (parts[i] is { } read && this.LeavesMeet(AtomAt(origin, i), nothing) is var leaves and not true)
                {
                    (parts[kept++], whole) = (read, whole || leaves is null);
                }
            }

            var given = kept == 0 ? null : this.MeetOf(parts.AsSpan(0, kept));
            return given is null ? (null, nothing) : (whole ? this.Meet(given, nothing!) : given, null);
        }
        finally
        {
            this.originScratch.Return(parts, clearArray: true);
        }
    }

    // SPEC 15.2.2 ("removing ... every operand proven to outlive a different remaining operand"): whether `operand`, one of a meet that gives something, leaves it beside
    // `nothing`, what the operands are read as that give nothing, null for none: `(u and static)` is u. A class of the call stays, read as its candidate alone. A region of
    // a body around this one is here its candidate (15.6.5), which is known once that body has ended: null before, so that the end stays whole.
    private bool? LeavesMeet(BoundOrigin operand, BoundOrigin? nothing)
        => nothing is null || this.callIndex.ContainsKey(operand) ? false
            : !IsLocalRegion(operand) || !EnclosingAtom(operand, this.formingBody) ? this.OutlivesInCase(operand, nothing)
            : this.RegionBounded(operand) ? this.OutlivesInCase(this.ValueIn(operand, this.BodyFunction(this.formingBody), this.callAt.Fixed).Read, nothing) : null;

    // SPEC 15.3.6 ("What a bound gives"): one atom of an upper bound of the class `at`, and whether it gives the candidate something. Another class is its candidate; it
    // stands by its region, and gives, where it waits, `static` stands beside one that does (CallValue.Static) or it is on the reading cycle of `at`. A region of the body keeps its name: it gives where its value is not known
    // yet (Settled), else what it gives in the case.
    private (BoundOrigin? Read, bool Gives) ReadCallAtom(BoundOrigin atom, int at)
    {
        if (!this.callIndex.TryGetValue(atom, out var node))
        {
            atom = this.PlaceEnd(atom, at) ?? atom;
            return (atom, !this.KnownAtCall(atom) || (this.Gives(atom, this.formingBody, this.callAt.Fixed) && !this.OnlyRead(atom, this.BodyFunction(this.formingBody), this.callAt.Fixed)));
        }

        var row = this.callClasses[this.callClassOf[node]];
        if (this.callClassOf[node] == at)
        {
            return default;
        }

        if (row.Ring == this.callClasses[at].Ring)
        {
            this.callNamed.Add(this.callIndex[row.Region!]);
            return (row.Region, row.Leads ?? this.CallLeads(this.callClassOf[node]));
        }

        var value = this.CallCandidate(this.callClassOf[node]);
        return value.Waits || value.Static ? (row.Region, true) : (value.Origin ?? row.Region, value.Gives);
    }

    // SPEC 15.3.6 ("a variable has a candidate ... where its row gives one from bounds that lead, each variable met followed by the bounds of its own row in turn, to a fixed or
    // finite Origin"): whether the class `of` on a reading cycle has one. Its members are asked again as long as one more has, so that no answer depends on where it starts.
    private bool CallLeads(int of)
    {
        var ring = this.callClasses[of].Ring;
        foreach (var at in this.callClassOf)
        {
            this.callClasses[at].Leads = this.callClasses[at].Ring == ring ? this.callClasses[at].Waits : this.callClasses[at].Leads;
        }

        for (var grown = true; grown;)
        {
            grown = false;
            foreach (var at in this.callClassOf)
            {
                var row = this.callClasses[at];
                if (row.Ring == ring && row.Leads == false)
                {
                    var position = row.Row.At(this.callAt.Fixed);
                    row.Leads = (position != OriginVariance.Contravariant && this.CallUpper(at).Given is not null) ||
                        (position != OriginVariance.Covariant && this.CallLower(at) is ({ }, _) or (_, true));
                    grown |= row.Leads == true;
                }
            }
        }

        return this.callClasses[of].Leads == true;
    }

    // SPEC 15.3.6 ("a lower bound proven to outlive every other lower bound"; "Lower bounds in an executable body"): the lower candidate of the class `at` in the case, null for
    // none; `Waits`: an end that is not known yet might decide it, which none does beside `static`. Its place's comes first (PlaceEnd). The own relations (CallEnd.Own) join the others
    // where these give one, which stays where none of all is the strongest ("the candidate of the remaining bounds stays") or an own end is still to come.
    private (BoundOrigin? Value, bool Waits) CallLower(int at)
    {
        var lower = this.CallLower(at, false);
        return lower.Value is not null && this.callClasses[at].Lowers.Exists(static x => x.Own) && this.CallLower(at, true) is ({ }, false) joined ? joined : lower;
    }

    private (BoundOrigin? Value, bool Waits) CallLower(int at, bool own)
    {
        var (region, body, ends, start, outer) = (this.callClasses[at].Region!, this.BodyFunction(this.formingBody), this.valueAtoms, this.valueAtoms.Count, this.callWaits);
        var scratch = this.RentRegionScratch();
        this.callWaits = false;
        try
        {
            this.CallEnds(at, scratch.Work, own);
            var meets = false;
            foreach (var end in scratch.Work)
            {
                ends.Add(new(end));
                meets |= end.Kind == OriginKind.Intersection;
            }

            if (meets)
            {
                this.Choices(region, body, this.callAt.Fixed, ends, start);
            }

            var value = this.PlaceEnd(region, at) ?? this.StrongestOf(start, region, body, this.callAt).End;
            return (value, this.callWaits && value is not { Kind: OriginKind.Static });
        }
        finally
        {
            ends.RemoveRange(start, ends.Count - start);
            this.callWaits = outer;
            this.ReturnRegionScratch(scratch);
        }
    }

    // SPEC 14.9.2 steps 2-3, 15.3.6 (O-1175 (A)): what the typed parts of its place state for `region`, a waited part's (LocalRegion.Place), as one more bound of the class
    // `at`, for the forming of its candidate alone: only where it is proven to outlive every lower bound of the class, a place's own region by one of the typed parts' Origins,
    // which bound it (PlaceRegion); null otherwise. Where none of these is the strongest, a class that reads its own lower bounds keeps them. EndPlace checks it.
    private BoundOrigin? PlaceEnd(BoundOrigin region, int at)
    {
        var place = IsPlaceRegion(this.callClasses[at].Region!) ? null : this.Region(region)?.Place;
        var row = place is not null && IsPlaceRegion(place) ? this.Region(place) : null;
        var kept = row is not null && ReferenceEquals(region, this.callClasses[at].Region) && this.StrongestEnd(place!, this.BodyFunction(this.formingBody), this.callAt.Fixed).End is null;
        foreach (var end in this.callClasses[at].Lowers)
        {
            var proven = false;
            for (var i = 0; !kept && place is not null && !proven && i < (row?.BelowCount ?? 1); i++)
            {
                proven = this.OutlivesInCase(row?.Below(i).Origin ?? place, end.Origin);
            }

            place = proven ? place : null;
        }

        if (this.callInference is { } inference)
        {
            inference.AsksPlace |= place is not null; // Counts once its candidate is the call's (RecordOpenings).
        }
        else if (place is not null)
        {
            this.placeAsks++;
        }

        return place;
    }

    // SPEC 15.3.6 ("every fixed Origin, finite Origin and meet that the body's relations lead to from it through the inner nodes of a chain"), 15.6.5: the ends of the class
    // `at` in the case, appended to `into`: another class by its own lower bounds in turn, a region of the body as its value there or, without one, by what the
    // body's chains gather (GatheredEnds). A meet stays whole (Choices takes it apart), each class in it by its region; one that names `at` is none. Where an end is not
    // known yet it is left out and callWaits is set, and so it is where such a chain passes a call's open region (ChainSet.Open), a class too: the body reads that one as what its call
    // fixes, so nothing beyond it bounds `at`, which stays its region.
    private void CallEnds(int at, List<BoundOrigin> into, bool own)
    {
        var (region, borrows, body, scratch) = (this.callClasses[at].Region!, this.callAt.Fixed, this.BodyFunction(this.formingBody), this.RentRegionScratch());
        var (work, met) = (scratch.Work, scratch.Index);
        try
        {
            met.Add(region, 0);
            AddLowers(at);
            for (var i = 0; i < work.Count; i++)
            {
                if (this.callIndex.TryGetValue(work[i], out var node))
                {
                    var (below, row) = (this.callClassOf[node], this.callClasses[this.callClassOf[node]]);
                    if (!met.TryAdd(row.Region!, 0))
                    {
                        continue;
                    }

                    this.callWaits |= row.Waits || (row.Given && row.Candidate is { Waits: true });
                    if (row.Given && row.Candidate is { Gives: true } given)
                    {
                        work.Add(given.Origin!);
                    }
                    else if (!row.Waits && !row.Given)
                    {
                        AddLowers(below);
                    }

                    continue;
                }

                if (!met.TryAdd(work[i], 0))
                {
                    continue;
                }

                var image = new CallClassImage(this);
                var end = this.ReadTarget(this.MeetImage(work[i], ref image, out _), body, borrows);
                if (end.Kind == OriginKind.Intersection)
                {
                    if (this.WaitingAtoms(end) != 0)
                    {
                        this.callWaits = true;
                    }
                    else if (!HoldsOrigin(end, region))
                    {
                        into.Add(end);
                    }
                }
                else if (!ReferenceEquals(end, work[i]))
                {
                    work.Add(end);
                }
                else if (!this.KnownAtCall(end))
                {
                    this.callWaits = true;
                }
                else if ((this.NodeOf(end, this.formingBody) & RelationNode.End) != 0 && !this.FixedAtCall(end))
                {
                    into.Add(end);
                }
                else if (this.ChainsOf(end, region, body, borrows) is { Open: false } set)
                {
                    // Determined without own relations.
                    if (this.LowersExist(end, body, borrows))
                    {
                        this.GatheredEnds(set, borrows, work); // Each is read as any other: the class itself, reached through a recorded value, is none.
                    }
                }
                else
                {
                    this.callWaits = true;
                }
            }
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        void AddLowers(int of)
        {
            foreach (var lower in this.callClasses[of].Lowers)
            {
                if (lower.Own && !own)
                {
                    continue;
                }

                work.Add(this.CaseEnd(lower, at));
            }
        }
    }

    // OwnEnds' answer in the open solve for the node `operand` of a lower meet of the node `region` (SPEC 15.3.6: an inferred region gives its candidate "as an operand of a
    // meet alone"): its candidate in the case as the one choice; without one, or on the reading cycle of `region`, its own ends.
    private void CallChoices(int operand, int region, List<BoundOrigin> own)
    {
        var (of, at) = (this.callClassOf[operand], this.callClassOf[region]);
        own.Clear();
        if (this.callClasses[of].Ring != this.callClasses[at].Ring && this.CallCandidate(of) is var value && (value.Waits || value.Gives))
        {
            this.callWaits |= value.Waits;
            if (!value.Waits)
            {
                own.Add(value.Origin!);
            }

            return;
        }

        this.CallEnds(of, own, false);
    }

    // SPEC 8.2.3 (PLAN G2414): `end` in the case: where a projection's atom in it names variables, each is read as its value, or by its region where it has none, waits or is on the
    // reading cycle of the class `at`, and the atom is then read at the call.
    private BoundOrigin CaseEnd(CallEnd end, int at)
    {
        if (!end.Projects)
        {
            return end.Origin;
        }

        var image = new CaseAtomImage(this, at);
        return this.MeetImage(end.Origin, ref image, out _);
    }

    private readonly struct CaseAtomImage(Binding binding, int at) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.CaseAtom(atom, at);
    }

    private BoundOrigin CaseAtom(BoundOrigin atom, int at)
    {
        var inference = this.callInference!;
        if (atom.Projection is not { } projection || !this.AtomNamesVariable(inference, atom))
        {
            return this.CallName(inference, atom);
        }

        var origins = this.originScratch.Rent(CallOriginCount(inference.Binder));
        var inputs = this.originScratch.Rent(InputOriginCount(inference.Binder));
        var slots = this.originScratch.Rent(inference.SlotVariableCount);
        try
        {
            foreach (var node in this.SummaryOf(projection).Nodes)
            {
                if (inference.IsVariable(node))
                {
                    SetSolved(node, this.ReadCallAtom(this.CallName(inference, node), at).Read ?? this.callClasses[at].Region, origins, inputs, slots.AsSpan(0, inference.SlotVariableCount));
                }
            }

            return this.SubstituteType(this.SubstituteSlotVariables(projection, inference, slots.AsSpan(0, inference.SlotVariableCount)), inference.Binder, [], default, origins, inputs) is { Kind: BoundTypeKind.AssociatedProjection } read
                ? this.AtomsAtUse(this.ProjectionAtom(read), inference.Use) : atom;
        }
        finally
        {
            this.originScratch.Return(slots, clearArray: true);
            this.originScratch.Return(inputs, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // The values of the node over the cases as entries, appended to `into`, each under the fewest numbers by which they differ (SPEC 8.15.2: a later reader asks no number that does not
    // matter); a case without a value has none, and one with `static` beside its value (CallValue.Static) one for each. A number matters where some case's value is not that of the same case without it, which is a case too. Returns whether the
    // node waits in some case.
    private bool CallEntries(int node, List<RegionEntry> into)
    {
        var (numbers, waits) = (BorrowPattern.None, false);
        for (var i = 0; i < this.callCases.Count; i++)
        {
            var value = Value(i);
            waits |= value.Waits;
            for (var left = this.callCases[i]; !left.IsNone; left = left.Less(left.Lowest))
            {
                numbers |= value == Value(this.callCases.IndexOf(this.callCases[i].Less(left.Lowest))) ? BorrowPattern.None : left.Lowest;
            }
        }

        for (var i = 0; i < this.callCases.Count; i++)
        {
            if (this.callCases[i].Less(numbers).IsNone && Value(i) is { Origin: { } origin } value)
            {
                var cases = RegionCases.Exact(this.callCases[i], numbers);
                if (value.Static)
                {
                    into.Add(new(BoundOrigin.Static, cases));
                }

                into.Add(new(origin, cases) { Lower = value.Lower, Recorded = value.Recorded });
            }
        }

        return waits;

        CallValue Value(int i) => this.callValues[(i * this.callSolved) + node];
    }

    // The solve's output for each variable. One value in every case is that Origin; none in any case is null (OpenUnsolvedOrigins gives the region). One that waits in every
    // case alike is its region beside the one value that it has so far (J2: `(E and region)`, OriginInference.Open), and so is one whose E a run before this has kept; but where that
    // value is an argument's own per-call Origin (EvidenceVariable) that nothing bounds and that stands at no other position, it is a region of the call already, shown at the argument, and the variable is that one. Any
    // other, and one that another value or a part bound at it names (callNamed), that several Origins fix (FixedBySeveral) or that has `static` beside its value (CallValue.Static), is its region with an entry for each case that has a value: such a region "is in
    // every case what that case solves", and a case without an entry has no candidate. The position of a variable ends with a value that does not name its region, as nothing reads that region.
    private void WriteCallValues(OriginInference inference, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
    {
        for (var node = 0; node < this.callSolved; node++)
        {
            var (variable, region, entries, start) = (inference.Variables[node].Origin, this.callNodes[node].Region, this.valueAtoms, this.valueAtoms.Count);
            var (waits, one, alike, later, beside) = (this.CallEntries(node, entries), this.callValues[node].Origin, true, false, false);
            for (var i = node; i < this.callValues.Count; i += this.callSolved)
            {
                alike &= ReferenceEquals(this.callValues[i].Origin, one) && this.callValues[i].Waits == waits;
                later |= this.callValues[i].Later;
                beside |= this.callValues[i].Static;
            }

            var solved = one;
            var kept = inference.Reopens && inference.Kept(region) >= 0;
            var several = alike && !waits && one is not null && this.FixedBySeveral(inference, variable);
            for (var i = inference.Opened.Count - 1; !kept && i >= 0; i--)
            {
                if (ReferenceEquals(inference.Opened[i].Region, region))
                {
                    inference.Opened.RemoveAt(i); // An earlier run's.
                }
            }

            if (!kept && alike && waits && one is not null && this.EvidenceOf(one) is not null && inference.PositionOf(one) is >= 0 and var at && inference.Positions[at].Row == default)
            {
                solved = one;
                inference.Positions[at] = (one, inference.RowOf(variable));
            }
            else if (kept || (alike && waits && one is not null))
            {
                solved = this.Meet(inference.Open(region, one!), region);
            }
            else if (!alike || waits || several || beside || (one is not null && this.callNamed.Contains(node)))
            {
                solved = region;
                for (var i = start; i < entries.Count; i++)
                {
                    inference.Opened.Add((region, entries[i], waits || later, several));
                }
            }

            SetSolved(variable, solved, origins, inputs, slotValues);
            entries.RemoveRange(start, entries.Count - start);
            if (solved is not null && !HoldsOrigin(solved, region))
            {
                inference.Positions.RemoveAt(inference.PositionOf(variable));
            }
        }
    }

    // Whether `longer` outlives `shorter` in the case, a meet by its operands (SPEC 15.2.2).
    private bool OutlivesInCase(BoundOrigin longer, BoundOrigin shorter)
    {
        for (var i = 0; i < AtomCount(longer); i++)
        {
            if (!this.ProvesOriginOutlives(AtomAt(longer, i), shorter, this.callUse!, this.formingBody, this.callAt))
            {
                return false;
            }
        }

        return true;
    }

    // Whether what a region of the body gives the call is known: Settled, or a region of this call that has published its value already.
    private bool KnownAtCall(BoundOrigin atom)
        => this.Settled(atom, this.formingBody) || (ReferenceEquals(atom.Binder, this.callUse) && this.Region(atom) is { Published.IsEmpty: false });

    // How many atoms of `end` are not known yet: a class that waits, or a region of the body (KnownAtCall), but for a place's own, which has a candidate whatever its end
    // gives it (PlaceEnd). Where some other one is known, an upper bound gives something whatever these come to.
    private int WaitingAtoms(BoundOrigin end)
    {
        var waiting = 0;
        for (var i = 0; i < AtomCount(end); i++)
        {
            waiting += (this.callIndex.TryGetValue(AtomAt(end, i), out var node) ? this.callClasses[this.callClassOf[node]] is { Waits: true } or { Candidate.Waits: true } : !IsPlaceRegion(AtomAt(end, i)) && !this.KnownAtCall(AtomAt(end, i))) ? 1 : 0;
        }

        return waiting;
    }

    // Whether an atom of `end` is a class that the call opens for a part that waits: it takes its own side after selection, so a class that it bounds from above is it.
    private bool HoldsOpened(BoundOrigin end)
    {
        for (var i = 0; i < AtomCount(end); i++)
        {
            if (this.callIndex.TryGetValue(AtomAt(end, i), out var node) && this.callClasses[this.callClassOf[node]].Waits)
            {
                return true;
            }
        }

        return false;
    }

    private bool NamesCall(BoundOrigin end)
    {
        for (var i = 0; i < AtomCount(end); i++)
        {
            if (this.callIndex.ContainsKey(AtomAt(end, i)))
            {
                return true;
            }
        }

        return false;
    }

    // Each class of a meet by its one region, so that two members of a class are one atom (Choices).
    private readonly struct CallClassImage(Binding binding) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.callIndex.TryGetValue(atom, out var node) ? binding.callClasses[binding.callClassOf[node]].Region! : atom;
    }

    // A variable of the open solve: its region in the body (CallName), its positions and whether the call opens it for a part that waits (J2; OriginInference.OpensRegion), whether
    // evidence states an equality of it (a polarity of 3; of a region that the body has recorded bounds on, a bound that is one, RegionBound.Equal).
    // Placed: what a region at a contravariant place of the result adds, where no input names it at a covariant one (PlaceBelow).
    private readonly record struct CallNode(BoundOrigin Region, RegionRow Row, bool Waits, bool Tied, RegionRow Placed)
    {
        // Every position that some case may read.
        internal RegionRow Rows => this.Row.Join(this.Placed);

        internal RegionRow RowAt(BorrowPattern borrows) => this.Placed.At(borrows) == OriginVariance.Contravariant ? this.Rows : this.Row;
    }

    // An end of a relation as the solve reads it, a variable by its region. Projects: a projection's atom in it names variables, so it is still the callee's expression, read in each case (CaseEnd).
    // Argument: of a bound that the call recorded, the argument, or the receiver, whose fit gives it or, between two regions of the declaring Type, whose Type states it (StatedAtArgument); null for any other.
    private readonly record struct CallEnd(BoundOrigin Origin, bool Projects = false)
    {
        public Koto? Argument { get; init; }

        // SPEC 15.3.6: of a bound, whether it is an own relation of a Type with inference variables of its own (RegionBound.Own).
        public bool Own { get; init; }
    }

    // `Longer outlives Shorter` in `Cases`. Premise: what a layer or an instantiated input needs to be well formed (15.6.4 step 3), an upper bound of its shorter end alone.
    private readonly record struct CallOutlives(CallEnd Longer, CallEnd Shorter, RegionCases Cases, bool Premise);

    // What a class is in a case: its candidate (Lower: from its lower bounds), or what it is only read as without one (Recorded); null for neither. Waits: it may still change, as a part of the
    // call waits or a `var`'s region decides it, so that only the evidence so far stands in Origin. Later: it names another class by its region, whose value comes later (SolveCases).
    // Static: Origin names a class that waits and has no evidence so far, and `static` bounds this class too: it is the value where that one is given nothing, and their meet, which is that one's, does not show it.
    private readonly record struct CallValue(BoundOrigin? Origin)
    {
        public bool Lower { get; init; }

        public bool Recorded { get; init; }

        public bool Waits { get; init; }

        public bool Later { get; init; }

        public bool Static { get; init; }

        internal bool Gives => this.Origin is not null && !this.Recorded && !this.Waits;
    }

    // The row of a class in a case: its name (IndexCallCase), its positions, its upper bounds (Uppers: those of every case, Every; then those of some, Bounds in all; then the premises)
    // and its lower ones; the reading cycle that it lies on (CloseCallReadings; its own number where none was asked) with whether it has a candidate there (Leads; CallLeads) and its value once read, or the one that stood before (Given).
    private sealed class CallClass
    {
        internal BoundOrigin? Region { get; set; }

        internal RegionRow Row { get; set; }

        internal bool Waits { get; set; }

        internal bool Tied { get; set; }

        internal bool Given { get; set; }

        internal CallValue? Candidate { get; set; }

        internal List<CallEnd> Uppers { get; } = new();

        internal List<CallEnd> Lowers { get; } = new();

        internal int Every { get; private set; }

        internal int Bounds { get; private set; }

        internal int Ring { get; set; }

        internal bool? Leads { get; set; }

        internal void Clear(int ring)
        {
            (this.Region, this.Row, this.Waits, this.Tied, this.Given, this.Candidate, this.Every, this.Bounds, this.Ring, this.Leads) = (null, default, false, false, false, null, 0, 0, ring, null);
            this.Uppers.Clear();
            this.Lowers.Clear();
        }

        internal void AddUpper(CallEnd end, bool every, bool premise)
        {
            this.Uppers.Insert(premise ? this.Uppers.Count : every ? this.Every : this.Bounds, end);
            this.Every += every && !premise ? 1 : 0;
            this.Bounds += premise ? 0 : 1;
        }
    }

    // SPEC 15.3.6 ("Unless fixed by equality"), 15.6.1: what a solve knows of its invariant variables' equalities before any value is read: the variables that two
    // partners fix apart (Apart), those whose own equality fails (Marked), each with what reads one, and the value of each such class (Fixed). Facts of every case.
    private void MarkEqualities(OriginInference inference)
    {
        inference.Marked.Clear();
        inference.Apart.Clear();
        inference.Fixed.Clear();
        inference.Partners.Clear();
        foreach (var (variable, polarity) in inference.Variables)
        {
            if (polarity == 3 && inference.StatedAt(variable) is null)
            {
                this.ReadEquality(inference, variable);
            }
        }

        // A call's checks over a marked variable read its class's partners (OweOverMarks), so its value is one of them; a comparison's read the
        // value (ContractFits, CompareCallableContracts), so nothing is fixed there and a marked variable bounds no other (Bounding).
        if (!InComparison(inference.Comparison) && inference.Apart.Count != 0)
        {
            GrowFact(inference, inference.Marked);
            GrowFact(inference, inference.Apart);
            this.FixClasses(inference);
        }
    }

    // Writes an invariant variable whose fixed equality partners are apart, two not proven equal in every case (Apart), and whether its own equality
    // fails (Marked): the premises decide the relation of two partners, which the partners' fits form and record, and do not prove it in the cases
    // that have both places (SPEC 8.15.2). So a mark has a record, on which a check left out over it may rest: were both fits
    // proven, each at the class's one value (Fixed), the two would be equal. A body chain is no failure (IsBodyChain): A5 may accept its row. Every two
    // are asked, whatever the order of the arguments (PLAN G3104, B10), but none beside a region of the body once the variable is apart. The
    // variable's other bounds (a clause, a covariant binding, a premise) are checks of their own.
    private void ReadEquality(OriginInference inference, BoundOrigin variable)
    {
        var apart = false;
        for (var i = inference.NextPartner(variable, 0, out var one); i >= 0; i = inference.NextPartner(variable, i + 1, out one))
        {
            if (apart && this.IsBodyChain(one, one, inference.Use, inference.Bounds[i].Cases))
            {
                continue;
            }

            var each = true;
            for (var j = inference.NextPartner(variable, i + 1, out var other); j >= 0; j = inference.NextPartner(variable, j + 1, out other))
            {
                var cases = inference.Bounds[i].Cases.And(inference.Bounds[j].Cases);
                if (cases.IsEmpty || this.EqualAtUse(inference, one, other, RegionCases.Every))
                {
                    each &= !cases.IsEmpty; // Two that share no case say nothing of each other.
                    continue;
                }

                if (!apart)
                {
                    apart = true;
                    inference.Apart.Add(variable);
                }

                if (!this.IsBodyChain(one, other, inference.Use, cases) && (cases.IsEvery || !this.EqualAtUse(inference, one, other, cases)))
                {
                    inference.Marked.Add(variable);
                    return;
                }
            }

            if (each && !apart)
            {
                return; // Each equals the first.
            }
        }
    }

    private bool EqualAtUse(OriginInference inference, BoundOrigin one, BoundOrigin other, RegionCases cases)
        => this.ProvesOriginOutlives(one, other, inference.Use, this.formingBody, inference.Comparison, cases) && this.ProvesOriginOutlives(other, one, inference.Use, this.formingBody, inference.Comparison, cases);

    // The value that the fixed partners of one equality give, null for none. SPEC 15.3.6, 15.6.1: they are
    // equal, so which of them is the value never depends on which input states it first. An Origin that holds no region of the body is the
    // value and a region alone is checked against it, and that region is the value before a meet that holds one, whose other operands'
    // relations to it are rows of their own. Where no region stands alone, such a meet is the value before one that holds none: it alone
    // says what its region is equal to. The fits and the checks owe that they are equal.
    private BoundOrigin? EqualityValue(List<BoundOrigin> partners)
    {
        var (exact, region, meet) = ((BoundOrigin?)null, (BoundOrigin?)null, (BoundOrigin?)null);
        foreach (var partner in partners)
        {
            ref var first = ref RegionIn(partner, this.formingBody) ? ref region : ref NamesBodyRegion(partner, this.formingBody) ? ref meet : ref exact;
            first ??= partner;
        }

        return region is null ? meet ?? exact : exact ?? region;
    }

    // SPEC 15.3.6, 10.8, 8.3 (the owner's O-1183 (B)): whether several Origins, each final here and not all proven equal, fix `variable` (Partners) of a callee
    // with a Constraint. It equals none of them while the Constraint is judged: it stands by its region, whose one value (Fixed) is recorded once the candidate
    // is selected (RecordOpenings), so a Constraint that needs the value is Unknown before. A partner that has no final value (FinalValue) takes no part.
    private bool FixedBySeveral(OriginInference inference, BoundOrigin variable)
    {
        var (binder, owner) = (inference.Binder, CallSlotOwner(inference.Binder));
        if (inference.StatedAt(variable) is not null || (CandidateClauses(binder, owner, 0) is not { Count: > 0 } && CandidateClauses(binder, owner, 1) is not { Count: > 0 }))
        {
            return false;
        }

        BoundOrigin? first = null;
        foreach (var (member, partner) in inference.Partners)
        {
            if (ReferenceEquals(member, variable) && this.FinalValue(partner) is { } value && !this.EqualAtUse(inference, first ??= value, value, RegionCases.Every))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6, 15.2.2, 15.4.3: what `origin` gives where no later line, of this body or an enclosing one, changes it: the meet of the Origins that it leads
    // to, through a meet's operands and the values published on a region. Each is fixed by the contract or a Projection that is not pending: a Borrow's of a
    // Place, a classified Closure's receiver. A fixed one outlives a Borrow's without a premise (15.6.5), so that the Borrow's alone is their
    // meet. A deferred slot's atom reads as `static`, as once proven (a refuted one has its slot's record), and `origin` stands as itself where a value is one of
    // some cases alone. Anything else gives nothing (null): a `var` local's region while its body is open (RegionBounded), which a later line may still change, a
    // region without a candidate, an Origin that a local's initializer still infers (15.4.4), an unclassified Closure's own atom, a raw Borrow's anchor, which the
    // body's relations order (15.6.5), or one that rests on a failure. Regions may name each other, so each is read once.
    private BoundOrigin? FinalValue(BoundOrigin origin)
    {
        var (work, start, value, one, final) = (this.settledWork, this.settledWork.Count, (BoundOrigin?)null, true, true);
        var body = IsLocalRegion(origin) ? origin.Body : this.formingBody;
        work.Add(origin);
        for (var i = start; final && i < work.Count; i++)
        {
            var at = work[i];
            if (at.Kind == OriginKind.Intersection)
            {
                work.AddRange(at.Operands);
            }
            else if (!IsLocalRegion(at))
            {
                var read = this.DeferredIn(at) is null ? at : BoundOrigin.Static;
                final = FixedOrigin(read) || (read.Kind == OriginKind.Projection && !PendingAtom(read));
                value = value is null || RefutesOriginRelation(read, value, body) ? read : RefutesOriginRelation(value, read, body) ? value : this.Meet(value, read);
            }
            else if (work.IndexOf(at, start) == i)
            {
                var row = this.Region(at);
                final = row is { Published.IsEmpty: false, GivesNothing: false } && this.RegionBounded(at);
                foreach (var entry in final ? row!.Published : [])
                {
                    one &= entry.Cases.IsEvery;
                    work.Add(entry.Origin);
                }
            }
        }

        work.RemoveRange(start, work.Count - start);
        return !final ? null : one ? value : origin;
    }

    // Writes OriginInference.Fixed and Partners from the variables whose partners are apart, each class once.
    private void FixClasses(OriginInference inference)
    {
        foreach (var variable in inference.Apart)
        {
            if (!inference.Fixed.ContainsKey(variable))
            {
                inference.WalkClass(variable);
                var value = this.EqualityValue(inference.ClassPartners);
                foreach (var member in inference.ClassMembers)
                {
                    if (inference.Fixed.TryAdd(member, value))
                    {
                        foreach (var partner in inference.ClassPartners)
                        {
                            inference.Partners.Add((member, partner));
                        }
                    }
                }
            }
        }
    }
}
