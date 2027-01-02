// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// RegionTable (RegionSolution Rule 4; the owner's O-727 (a)): the value of each local region of one executable body in each Semantics case,
// read through its borrow pattern (SPEC 8.15.2, 15.3.6, 15.6.5).
// Responsibility: hold, for one key (RegionTableKey), what LocalRegions' solver answered for the body's regions, so that each
// (component, case) is solved once and each read is a lookup.
// Inputs: the region graph (LocalRegion rows, their bounds and targets), the premises of each case, the published values of `let` regions.
// Outputs: the reads (RegionTable, Table): Request(region, cases) the row of the request over the set of cases `cases` (RegionCases,
// RS-6b c2a: the up-set of the case k is new(k), a class's set Exact(B, F)), At its value at its least case Fixed
// (for a row reading its lower bounds, only where every case of the set has one; for a row of the call-fixed column, SourcesAreValue, its
// sources' meet in Fixed where each case of the set proves it, OneValueAbove over the request, else the region itself, read as that
// region: R7-M369, rs-6g ruling (i)), Ceiling an Origin proven in each case of the set to
// outlive that case's value, Lowers whether its least case reads the lower bounds (the floor's reading); Floor(region, least) a
// ReadOnlySpan over the row's write-once entries (CandidateEntries' fill), each case's value outliving the present meet of them, with the
// reading and the floor's meet (none for a lower reading); Binders(region) the binders At(region, ·) depends on, and for an Origin its
// readers read by its sources (SourcesAreValue: a call's region) the binders its sources' meet
// (SourcesValue) depends on (RS-6b, by row kind: a published value's entries' numbers (ValueNumbers) and the Binders of each `var` region
// of the body that one names, which stands there by its name and is read in turn (15.3.6); a row reading its upper bounds, its run's Split
// and its members' bound Conditions, a fellow's that its floor keeps as itself included; for a row that may read its lower bounds, those of
// every input of its comparisons in any case (M's rs-6b ruling 11): its own bits (ChainBits), the binders the graph of its comparisons holds
// in some cases only (PremiseCases), and the Binders of each end its walk gathers, kept or not, and of each region it reads in turn (the
// closure, RS-6a c3-1c); for a row of the call-fixed column (SourcesAreValue), its sources' Conditions and, where a source has one, so that its floor
// is proven (C-a, rs-6g ruling 03:0x item 4), PremiseCases of the graph that compares them, whose ends add no bits of their own (RowBinders);
// none for any other row, a raw anchor's, a meet's and a Borrow's Origin's included, with no row or with no answer yet; with, for each
// enclosing body's `let` region with a published row that a row names (a published entry's atom, an end its walk gathers), that region's
// own Binders, never walked (its per-case pairs are read in turn, SPEC 15.6.5; M's RS-7f c2 A1 ruling): the Conditions
// that computing At(region, ·) and R-7's value (ReadInCase) test for presence, closed over what they read in turn, so no interning of a premise
// graph asks Binders, whose PremiseCases interns: R-7's value depends on ValueNumbers alone (AddRegionPairs); a case-free read
// and a read whose cases Binders does not key add none; each kind's part is one reader's read-set, changed in that reader's commit, and
// BindersCover checks it; PLAN G2191, R7-M376), a row of
// the table per region per key (T6, binderRows; RS-6b c2a rv4 R2), its value the per-read closure's: each stored row equals that closure
// for its own region under that region's own body (M's rs-6b ruling 18.2).
// The rows: the private RegionValue's requests (requestRows: (region, case set) to (Value, Every, Lowers, Raw), Raw the Value before its
// completion, none for a lower row), keyed by the partition rule:
// the row of a least case reading its upper bounds is a function of the region and that least case, so it is kept once at the partition's
// key (region, new(Fixed & the region's pair binders)) and every request with that least case reads it there, whatever its Absent,
// through the rule's one read (UpperRow), a walk's case read (ChainCases.End) its Raw in place of its own solve (RS-7f c2 D7);
// a least case reading its lower bounds, whose value reads Absent, and the case-free request keep a row per request; each completed upper
// case variable's meet written as its members' request rows at the partition's key (EndCaseSets' harvest), the floors (floorRows: (region, least case)
// to a range of floorBlocks, the reading and the meet; by the same partition rule the floor of an upper case variable that is the whole
// joined variable is filled once per least case and written as the row of each member whose own fill reads that variable there (FloorOf's
// harvest); a part of a split variable and a lower floor are each region's own (CaseMembers' order, ToldEnds)), StrongestEnd's rows (strongestRows: (region, borrows) to (End, Read)), the
// kept walk (Chains: endIndex, endSets, keptEnds), Binders' rows (binderRows, T6: region to its Binders), the body-time entries of the
// reading-cycle partition (cycleWalk; RS-4b R1), the kept outlives variables (outlivesKept), ValueIn's reads
// (valueInReads: (Origin, reading body, case), each with whether it set the deferral fact and whether it is Cased), the published
// positions' reads (positionValues: PositionValue's answer per origin, body, variance, whether no place of the region is contravariant
// (Held: SPEC 15.8.2 decides a mixed position by the contravariant rules) and weakest cases; publishedRows: PublishedEnd's per
// region of a body and case) and the exclusion's
// check (leftRows: (member, borrows) to whether the member's case variable there leaves out a bound recorded on the member; written by
// LeavesOut alone, for every member of the set at its run's key; the predicate's answer over the rows, which no candidate's formation
// writes and no candidate reads; PLAN G2420; MarkChecked empties it), and the existence rows (reachRows: (region, side, borrows) to whether the region has a
// candidate by that side's ordinary bounds there, HasCandidateBy, Exclusion.cs; the RS chain's one key, which c1b-1's own key and ends
// gave way to), with the walk that answered them, kept for the next question as the Chains walk is (reachExists), and the
// upper bounds a candidate reads by them (takenRows: region to its list, TakenBounds), and what the entries of a region's value give it
// by them (givenRows: (region, case or every one) to its list, null where each gives itself; GivenEntries). A solver call's
// per-call scratch is no row: it is Binding's nested scratch (RentRegionScratch). The case-free value (D1) is the null request's row (M2's
// one rule). A region with no answer yet (NoAnswerYet) has no row: its reads keep that gate inside them.
// Validity (RS-4b c3b): one table in every context, whose key names all that a row reads there, so a nested body's rows hold while its
// enclosing body is bound, and a close's while it reads its set. One test, TableHolds (the stores are at the current key), gates every read
// and every write of every row. The key (RegionTableKey) is the region graph's version, the published values and the completed defaults (the
// rows store completed Origins); once no body is being bound nothing else that a row reads changes. While a body is being bound it is also
// that body (RegionBounded), the Origin state's version (the premises) and two step counts, which move at each other change of what a row
// reads, by what moved (M's revision, 12-21): the row steps (regionSteps: a node bound (its Type, its failure), a region's positions, its
// fixing or that its call gives it nothing, a close's start and end) and the waiting steps (waitingSteps: a close's visit of a variable, WaitsAt; a pending member,
// AddPendingMember; a closing region, ClosePending). Each store says which parts its rows read: every store reads both, but the existence rows and TakenBounds' lists,
// which read the waiting only through Waiting and say whether they did (reachWaits): a waiting step alone leaves them where they did not.
// A stored row reads only state its key versions: a run's adds, closes and removals of members (OutlivesCycles, EndOutlivesRun) are no
// steps, as the run makes and undoes them, so an existence answer that read Waiting of an open visit's member (reachVisits) is not
// stored, and the walk that read it is not kept past its outermost question (M's ruling 12-21 00:5x). A close decides its sets at one
// moment: each set its own visits form that waits is born waiting and stays so until the close ends, so a member that makes it wait
// reads the same in the visit and after it, and its read is kept (M 12-21 02:22).
// It may move too often, never too seldom. KeepTable is the one clear point; DEBUG recomputes each hit (Recomputes). A row is
// written only under the key its read began at: each read (a run, a range of case sets, a floor) takes tableAt at its start, after its
// KeepTable where it has one (a range UpperEntries or FixWaiting opens takes the current tableAt, which is the current key or none), and
// writes only where the table holds at that same key (TableHolds and tableAt unchanged).
// Invariants: a row is written once per key and never changed; a row's value does not depend on which read filled it (no read cuts a ring
// by the order of reading: the reading-cycle partition does, RS-4b R1); a value names no other region whose value names it back, at any
// case; a call-fixed row's Value may be the region itself, read as that region (rs-6g ruling 03:0x B2). A published value is no row of the table:
// it is read from LocalRegion.Published, its entries completed at each read (ResolveReceiver over CompletedOrigin), so a reader that keeps
// it keeps it per key. A read of ValueIn keeps whether it set the deferral fact, and a hit sets it again (M6's one rule). A Floor span
// stays valid until the key moves: a floor's entries take one range of one block,
// appended at the current key, never moved, and the blocks are reset (kept) at the first store at a new key or run; where the table does
// not hold the same fill writes a scratch range, indexed by no row.
// Prohibitions: no row read or written where TableHolds fails; no change of a fact that a row reads while a body is being bound that moves
// no part of the key; no write
// to a frozen LocalRegion row of the library layer (contract C): its values are the table's rows as any other region's are; no read of a
// region of another body (a carried region is read from its own body's table); no bound recorded and no default completed while a reader
// holds a Floor span; no fill of a floor that reads that floor (one floor per key between clears).
public sealed partial class Binding
{
    // The entries of one block of floorBlocks; a longer floor takes a block of its own length.
    private const int FloorBlock = 64;

    // The key no store holds: the stores were cleared where the table does not hold, or not yet.
    private static readonly RegionTableKey NoTableKey = new(-1, -1, -1, default, 0, 0, 0);

    // The requests' rows (T2) and StrongestEnd's (T1b's strongest end), reused across runs.
    private readonly Dictionary<(BoundOrigin Region, RegionCases? Request), (BoundOrigin? Value, BoundOrigin? Every, bool Lowers, BoundOrigin? Raw)> requestRows = new();
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern Borrows), (BoundOrigin? End, BoundOrigin? Read)> strongestRows = new();

    // Whether a region's candidate leaves out part of a bound of it (above; Exclusion.cs, LeavesOut).
    private readonly Dictionary<(BoundOrigin Member, BorrowPattern Borrows), bool> leftRows = new();

    // The existence rows and the upper bounds a candidate reads by them (above; Exclusion.cs, HasCandidateBy, TakenBounds).
    private readonly Dictionary<(BoundOrigin Region, bool Lowers, BorrowPattern Borrows), bool> reachRows = new();
    private readonly Dictionary<BoundOrigin, List<RegionBound>> takenRows = new();

    // What the entries of a region's value give it (above; Exclusion.cs, GivenEntries).
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern? Least), List<RegionEntry>?> givenRows = new();

    // The published positions' reads (PositionValue, per origin, body, variance, Held and weakest cases; PublishedEnd, per region of a body and case).
    private readonly Dictionary<(BoundOrigin Origin, ExecutableBody Body, OriginVariance At, bool Held, BorrowPattern Binders, bool Zero), (BoundOrigin? Value, bool Exact, bool Differs)> positionValues = new();
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern Borrows), (BoundOrigin? Value, bool Differs)> publishedRows = new();

    // Binders' rows (T6; RegionBinders' fill).
    private readonly Dictionary<BoundOrigin, BorrowPattern> binderRows = new();

    // The floors' rows (T5): each a range (Block, Start, Length) of floorBlocks, with its reading and meet; the blocks, kept across runs, and
    // the one being filled with its used length, at the key it was reset at (floorFill).
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern Least), ((int Block, int Start, int Length) Range, OriginVariance Reading, BoundOrigin? Meet)> floorRows = new();
    private readonly List<RegionEntry[]> floorBlocks = new();

    // A floor's fill (CandidateEntries' entries before they are copied into floorBlocks), one range per fill: not valueAtoms, whose ranges
    // the solver's steps open and remove inside the fill (StrongestEnd's ends, which ToldEnds' floor would be removed with).
    private readonly List<RegionEntry> floorAtoms = new();

    // The regions whose row a floor's fill is (FloorOf's harvest), one range per fill: the region asked and the fill's mates (CandidateEntries).
    private readonly List<BoundOrigin> floorMembers = new();

    // ValueIn's reads (T4), per (Origin, reading body, case): a DAG of regions is read in turn, so an unmemoized reading is exponential
    // in its depth; reused. The body is keyed by its SourceRef (R7-N5 B8; DECISIONS BU-220: one run's memo, within one numbering; a module's
    // top-level statements have no symbol).
    private readonly Dictionary<(BoundOrigin Origin, SourceRef Body, BorrowPattern Request), (BoundOrigin Read, bool Unbounded, bool Cased)> valueInReads = new();

    // What each region leads to in the case whose borrows are `Borrows` (LeadsToStatic), with the numbers it reads by; the regions whose row is being read, and whether
    // the way of one met another of them.
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern Borrows), (bool? Static, BorrowPattern Varying)> staticRows = new();
    private readonly HashSet<BoundOrigin> staticOpen = new();
    private bool staticCut;

    private RegionTableKey tableAt = NoTableKey; // the key the stores were cleared at
    private (int Block, int Used, RegionTableKey At) floorFill = (0, 0, NoTableKey); // floorBlocks' fill (above)
    private bool recomputing; // whether a hit is being checked (Recomputes)
    private int regionSteps; // the row steps (RegionTableKey.Steps)
    private int waitingSteps; // the waiting steps (RegionTableKey.Waits)

    // The region table's reads (above).
    internal RegionTable Table => new(this);

    private RegionTableKey TableKey => this.formingBody.IsBody
        ? new(this.regionVersion, this.regionValues, this.completedDefaults, this.formingBody, this.originStateVersion, this.regionSteps, this.waitingSteps)
        : new(this.regionVersion, this.regionValues, this.completedDefaults, default, 0, 0, 0);

    // DEBUG (BindersCover, NumbersCover): whether two reads are one Origin, a meet by its operands.
    private static bool SameRead(BoundOrigin? a, BoundOrigin? b)
        => ReferenceEquals(a, b) || (a is { Kind: OriginKind.Intersection } && b is { Kind: OriginKind.Intersection } && a.Operands.SequenceEqual(b.Operands));

    // The one test of every read and write of the table's rows (above).
    private bool TableHolds() => this.tableAt == this.TableKey;

    // The one clear point, at each entry of the stores (ValueIn, a request, ChainsOf, BeginOutlivesRun, StrongestEnd, a position's read,
    // HasCandidateBy, TakenBounds) and where a close reads its set (FixWaiting): where
    // the table does not hold, each store with no read of it open is cleared, capacity kept (the walk with no walk open, the existence walk
    // with no question open, its binders with no list of cases open, the kept outlives variables with no run open beyond them), and the
    // stores take the current key where all were cleared; under an open close, whose variables are no kept ones, where none is kept: its
    // rows read those variables as they stand at the key.
    // The existence rows, TakenBounds' lists and the existence walk stay where only the waiting steps moved and they read no Waiting.
    private void KeepTable()
    {
        var key = this.TableKey;
        if (this.tableAt == key)
        {
            return;
        }

        this.ClearRows();
        if (this.cycleStack.Count == 0)
        {
            this.ClearCycleWalk();
        }

        var reach = !this.reachWaits && this.tableAt with { Waits = key.Waits } == key;
        if (!reach)
        {
            this.reachRows.Clear();
            this.takenRows.Clear();
        }

        if (!reach && this.reachOpen == 0)
        {
            (reach, this.reachWaits) = (true, false);
            this.EndExistence();
            if (this.casesOpen == 0)
            {
                this.reachExists.Binders = BorrowPattern.None;
            }
        }

        var walk = this.endStack.Count == 0;
        if (walk)
        {
            this.endIndex.Clear();
            this.endSets.Clear();
            this.keptEnds.Clear();
        }

        var runs = this.outlivesVariables.Count == this.outlivesKept.Variables;
        if (runs)
        {
            for (var m = 0; m < this.outlivesKept.Members; m++)
            {
                this.regionVariables.Remove(this.outlivesMembers[m]);
            }

            this.outlivesMembers.Clear();
            this.outlivesVariables.Clear();
            this.outlivesKept = (0, 0);
        }

        this.tableAt = walk && reach && (runs || (this.Closing && this.outlivesKept.Variables == 0)) ? key : NoTableKey;
    }

    // The stores read by a key of their own, which no open read holds an index of, and which read every part of it.
    private void ClearRows() => this.EachStepRowStore(default(ClearRowStore));

    // Every store: those that read every step, and those that read the waiting steps only through Waiting (KeepTable).
    private void EachRowStore<TAct>(TAct act)
        where TAct : struct, IRowStoreAct
    {
        this.EachStepRowStore(act);
        act.On(this.reachRows);
        act.On(this.takenRows);
    }

    private void EachStepRowStore<TAct>(TAct act)
        where TAct : struct, IRowStoreAct
    {
        act.On(this.requestRows);
        act.On(this.strongestRows);
        act.On(this.leftRows);
        act.On(this.floorRows);
        act.On(this.valueInReads);
        act.On(this.staticRows);
        act.On(this.binderRows);
        act.On(this.positionValues);
        act.On(this.publishedRows);
        act.On(this.givenRows);
    }

    // DEBUG: whether `check` holds over `state`, a check's own reads unseen by what counts or reports the compiler's: no counter counts them, since
    // a check's work is no work of the compiler (OriginProofMetrics set aside), and the deferral fact stays its reader's (readsUnboundedRegion).
    private bool Unseen<TState>(TState state, Func<Binding, TState, bool> check)
    {
        var (held, metrics) = (this.readsUnboundedRegion, this.OriginProofMetrics);
        this.OriginProofMetrics = null;
        try
        {
            return check(this, state);
        }
        finally
        {
            (this.readsUnboundedRegion, this.OriginProofMetrics) = (held, metrics);
        }
    }

    // DEBUG: the check of a hit, in every context: `row` is what its read answers now, over rows emptied first, so nothing that it reads
    // changed while its key stood; and the read left no other answer (the deferral fact). A hit inside a check reads a row as new as the
    // check: every store is set aside (EachRowStore), the existence rows and TakenBounds' lists included, and the existence walk with its
    // facts where no question is open (SetExistenceAside). The Chains walk and the kept variables stay: an open read holds indices into them,
    // as does an open question into the existence walk, whose facts the check then moves, so a Debug build may store fewer existence rows
    // than a Release build. The check leaves the rows as it found them, so
    // the reads that hold them keep them: a check costs its own read, where emptied rows would make each later read of a shared row a solve
    // of its own and the checks inside it more of them (about n^4 over a chain of n regions: rs-6b's itc-*-s100 past 120 s, 47 s now).
    // A check allocates nothing once warm, so the warm allocation rows hold in a Debug build too: `read` is static over `state`, the site's
    // arguments (a capturing read would make every call of the site's method allocate its closure, a hit or not), and the rows are set aside
    // in reused lists (SetRowsAside) and the floors' fill is put back with them: a check's floors would otherwise take a new range of
    // floorBlocks at each check while the key stands.
    private bool Recomputes<TState, T>(T row, TState state, Func<Binding, TState, T> read)
    {
        if (this.recomputing)
        {
            return true;
        }

        var (held, fill, exists) = (this.readsUnboundedRegion, this.floorFill, this.SetExistenceAside());
        this.EachRowStore(default(SetRowsAside));
        this.recomputing = true;
        try
        {
            return this.Unseen((row, state, read, held), static (b, s) => EqualityComparer<T>.Default.Equals(s.row, s.read(b, s.state)) && b.readsUnboundedRegion == s.held);
        }
        finally
        {
            this.EachRowStore(default(PutRowsBack));
            if (exists is { } aside)
            {
                this.PutExistenceBack(aside);
            }

            (this.floorFill, this.recomputing) = (fill, false);
        }
    }

    // ValueIn's reading of `origin` in `body` for `request` kept where the table holds, with whether it set the deferral fact, which a hit
    // sets again (M6's one rule), and whether it is Cased; the fact is detected per read, the caller's own kept apart (R1), as StaticOrigin
    // does.
    private (BoundOrigin Read, bool Cased) ValueInRow(BoundOrigin origin, Koto? function, BorrowPattern request)
    {
        var body = SourceRef.Written(function);
        Debug.Assert(function is null || body != default, "A body ValueIn's memo keys is numbered: an unnumbered one would key as no body (SourceRef.Written's default).");
        var (key, at) = ((origin, body, request), this.tableAt);
        if (!this.valueInReads.TryGetValue(key, out var row))
        {
            row = Fill(this, (origin, function, request));
            if (this.TableHolds() && this.tableAt == at)
            {
                this.valueInReads[key] = row;
            }
        }
        else
        {
            Debug.Assert(this.Recomputes(row, (origin, function, request), static (b, s) => Fill(b, s)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
        }

        this.readsUnboundedRegion |= row.Unbounded;
        return (row.Read, row.Cased);

        static (BoundOrigin Read, bool Unbounded, bool Cased) Fill(Binding binding, (BoundOrigin Origin, Koto? Function, BorrowPattern Request) reading)
        {
            var held = binding.readsUnboundedRegion;
            binding.readsUnboundedRegion = false;
            var (read, cased) = binding.ReadValueIn(reading.Origin, reading.Function, reading.Request);
            (var unbounded, binding.readsUnboundedRegion) = (binding.readsUnboundedRegion, held);
            return (read, unbounded, cased);
        }
    }

    // EndCaseSets' harvest (T1a): each completed set of the range from `start` that reads its upper bounds writes its meet as the request row
    // of each member that is a candidate region with an answer, over the up-set of the set's own case (the partition's key), as the member's
    // own request computes it there (VarCandidate's
    // upper arm, completed, its raw meet the row's Raw); a case variable is so solved once per (component, case), whichever read comes first:
    // a walk's case read in a later run reads the row (UpperRow). Only where the table holds.
    private void HarvestCaseSets(int start)
    {
        for (var k = start; k < this.caseSets.Count; k++)
        {
            var row = this.caseSets[k];
            if (row.Set != k || !row.Read || row.Lowers != false)
            {
                continue;
            }

            var value = row.Value is null ? null : this.ResolveReceiver(this.CompletedOrigin(row.Value));
            for (var m = k; m < this.caseSets.Count && this.caseSets[m].Set == k; m++)
            {
                var member = this.caseSets[m].Member;
                if (this.ReadsSetAt(member, row.Borrows, row.Borrows))
                {
                    this.requestRows.TryAdd((member, new(row.Borrows)), (value, value, false, row.Value));
                }
            }
        }
    }

    // SPEC 15.3.6 (RegionTable's partition rule, its one read; RS-7f c2 D7): `region`'s row at the partition key of the least case `least`
    // (within the region's pair binders) where that row reads its upper bounds: the row every request with that least case reads, whatever
    // its Absent (RegionValue), and whose Raw a walk's case read takes in place of solving that case variable again (ChainCases.End). Only where
    // the table holds.
    private bool UpperRow(BoundOrigin region, BorrowPattern least, out (BoundOrigin? Value, BoundOrigin? Every, bool Lowers, BoundOrigin? Raw) row)
    {
        row = default;
        return this.TableHolds() && this.requestRows.TryGetValue((region, new(least)), out row) && !row.Lowers;
    }

    // The partition rule's member test, the one of both harvests (HarvestCaseSets, FloorOf's): whether `member`, of a case variable at
    // `borrows`, reads that variable in its own request or fill at the borrows `least`: a candidate region with an answer, whose clip of
    // `least` to its pair binders is `borrows`.
    private bool ReadsSetAt(BoundOrigin member, BorrowPattern least, BorrowPattern borrows)
        => this.ReadsVarPath(member, this.Region(member)) && (least & this.PairMask(member)) == borrows;

    // The floor of `region` in the request whose least case has the borrows `least` (T5): CandidateEntries' entries, reading and `Opposite`
    // (the meet, none for a lower reading, whose other end is the request's Ceiling), a row where the table holds, else a scratch range.
    // The harvest (PLAN G2208): the fill is the row of each of its mates too, so the floor of an upper case variable that is the whole joined
    // variable is filled once per least case, not once per member.
    private RegionFloor FloorOf(BoundOrigin region, BorrowPattern least)
    {
        var key = (region, least);
        this.KeepTable();
        var (holds, at) = (this.TableHolds(), this.tableAt);
        if (!holds || !this.floorRows.TryGetValue(key, out var row))
        {
            var (start, members) = (this.floorAtoms.Count, this.floorMembers.Count);
            this.floorMembers.Add(region);
            var (reading, opposite) = this.CandidateEntries(region, least, this.floorAtoms, this.floorMembers);
            row = (this.StoreFloor(start), reading, reading == OriginVariance.Contravariant ? null : opposite);
            this.floorAtoms.RemoveRange(start, this.floorAtoms.Count - start);
            for (var m = members; m < this.floorMembers.Count && holds && this.TableHolds() && this.tableAt == at; m++)
            {
                if (!this.floorRows.TryAdd((this.floorMembers[m], least), row))
                {
                    // The lookup missed at this key, so the region's row exists only if the fill read its own floor: no solver step reads a
                    // floor (Floor's readers are PositionValue's parts and the body's oracle, UniversalRelations, which the solver never
                    // opens: it reads no ValueIn or Owned, so no SolvedStatic). A mate's exists only so, too: being mates is symmetric
                    // (ReadsSetAt, over one set at one case), so the fill that wrote it would have written the region's. Both are a broken
                    // contract.
                    throw new InvalidOperationException("A floor's fill read that floor (InternalInvariant; RS-3: one floor per key between clears).");
                }
            }

            this.floorMembers.RemoveRange(members, this.floorMembers.Count - members);
        }
        else
        {
            Debug.Assert(this.Recomputes((true, row.Reading, row.Meet), (region, least, row.Range), static (b, s) => b.FloorOf(s.region, s.least) is var again ? (again.Entries.SequenceEqual(b.FloorEntries(s.Range)), again.Reading, again.Meet) : default), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
        }

        var entries = this.FloorEntries(row.Range);
        Debug.Assert(entries.Length != 1 || !entries[0].Cases.Absent.IsNone || this.ExactReadHolds(region, new(least), entries[0].Origin), "An exact row's floor holds an entry that does not stand in every case above its key (InternalInvariant; RS-7f c2, S-presence S-p1).");
        return new(entries, row.Reading, row.Meet);
    }

    // SPEC 15.6.5 ("Regions that their own body solves as one variable are one fixed Origin"), 8.15.2: the next region
    // of the variable that `region` is one of, past the last the first, where it is one variable in every case of `cases` (Whole), else `region` itself: a nested
    // body that has each outlive its next has them equal. A `let` region that a later use alone makes one with another is no member (ReadThrough). Read once
    // no body is being bound, so the members' order stays.
    private BoundOrigin NextOfVariable(BoundOrigin region, RegionCases cases)
    {
        if (!this.ReadsVarPath(region, this.Region(region)))
        {
            return region;
        }

        var (members, variables, at) = this.BeginOutlivesRun();
        try
        {
            this.OutlivesCycles(region, this.RegionBody(region));
            var run = this.outlivesVariables[this.regionVariables[region]];
            var next = this.outlivesMembers.IndexOf(region, run.Start, run.Count) + 1;
            return !run.Whole(cases) ? region : this.outlivesMembers[next < run.Start + run.Count ? next : run.Start];
        }
        finally
        {
            this.EndOutlivesRun(members, variables, at);
        }
    }

    private ReadOnlySpan<RegionEntry> FloorEntries((int Block, int Start, int Length) range)
        => range.Length == 0 ? default : new(this.floorBlocks[range.Block], range.Start, range.Length);

    // floorAtoms from `start` copied into one range of floorBlocks: the blocks are reset (kept) at the first store at a new key, and a range
    // goes into the first block from the one being filled with room for it, so no earlier range moves.
    private (int Block, int Start, int Length) StoreFloor(int start)
    {
        var length = this.floorAtoms.Count - start;
        if (this.floorFill.At != this.TableKey)
        {
            this.floorFill = (0, 0, this.TableKey);
        }

        if (length == 0)
        {
            return default;
        }

        var (block, used) = (this.floorFill.Block, this.floorFill.Used);
        while (block < this.floorBlocks.Count && this.floorBlocks[block].Length - used < length)
        {
            (block, used) = (block + 1, 0);
        }

        if (block == this.floorBlocks.Count)
        {
            this.floorBlocks.Add(new RegionEntry[Math.Max(FloorBlock, length)]);
        }

        this.floorAtoms.CopyTo(start, this.floorBlocks[block], used, length);
        this.floorFill = (block, used + length, this.floorFill.At);
        return (block, used, length);
    }

    // RegionTable.Binders (the contract above; RS-6b B1, M's rulings 1.1, 5.2 and rs-6a 6.2; RS-6a c3-1c, M's rs-6a rulings 7 and 13, (B');
    // RS-6b c2a rv4 R2, M's rs-6b rulings 17.2, 18.2 and 19.3): the least fixed point of Binders(R) = own(R) | the Binders of what R reads in
    // turn & R's pair binders, over the regions of R's body that its rows read in turn at a case (RowBinders' `into`, FollowedIn: a region
    // of an enclosing body is an atom, EnclosingAtom, never walked; a `let` one with a published row adds its own row, Visit). A row read at
    // this key (binderRows) is returned; otherwise one walk from
    // `origin` (Tarjan's strongly connected sets, iterative) runs RowBinders once per region it visits, reads a region with a row at this
    // key instead of walking it, and gives each completed set's members the set's own bits and its successors' rows & their pair
    // binders, written only where the table holds at the key the fill began at, so a set is written whole and no read sees a partial one.
    // A binder that one number of it names is there with both (BorrowPattern.Whole): from the case where it is `raw` up it is no borrow, so a
    // bound of its borrow case stands in some case above `owner` and in none above `raw`, and At over the two up-sets may differ (SPEC 8.15.2).
    // Invariant, checked in every build where a successor is admitted: it has the walk's body and pair binders, so a row is a function of
    // its region alone (a nested body's region is never reached from an outer start: BU-28, SPEC 15.3.4); were it to fail, the walk would
    // stop there and read that region's own row (ruling 19.3 (b)). A RowBinders step may reach a request and so another fill: each fill's
    // scratch is its own, the set it rents (RentRegionScratch).
    private BorrowPattern RegionBinders(BoundOrigin origin)
    {
        this.KeepTable();
        var (holds, at) = (this.TableHolds(), this.tableAt);
        if (holds && this.binderRows.TryGetValue(origin, out var known))
        {
            Debug.Assert(this.Recomputes(known, origin, static (b, s) => b.RegionBinders(s)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return known;
        }

        var (body, mask, scratch) = (origin.Body, (BorrowPattern?)null, this.RentRegionScratch());
        var (nodes, edges, open, path, index) = (scratch.Nodes, scratch.Work, scratch.Open, scratch.Path, scratch.Index);
        try
        {
            Visit(origin);
            while (path.Count != 0)
            {
                var v = path[^1];
                if (nodes[v] is { Next: var next, End: var end } && next < end)
                {
                    nodes[v] = nodes[v] with { Next = next + 1 };
                    if (index.TryGetValue(edges[next], out var w))
                    {
                        Link(v, w);
                    }
                    else if (holds && this.binderRows.TryGetValue(edges[next], out var row))
                    {
                        nodes[v] = nodes[v] with { Rest = nodes[v].Rest | row };
                    }
                    else
                    {
                        Visit(edges[next]);
                    }

                    continue;
                }

                path.RemoveAt(path.Count - 1);
                if (nodes[v].Low == v)
                {
                    var (all, i) = (BorrowPattern.None, open.Count);
                    do
                    {
                        i--;
                        all |= nodes[open[i]].Own | nodes[open[i]].Rest;
                    }
                    while (open[i] != v);
                    var bits = all.IsNone ? all : all.Whole & Mask();
                    for (var j = i; j < open.Count; j++)
                    {
                        var m = nodes[open[j]];
                        nodes[open[j]] = m with { Rest = bits, Open = false };
                        if (holds && this.TableHolds() && this.tableAt == at)
                        {
                            this.binderRows.TryAdd(m.Region, bits);
                        }
                    }

                    open.RemoveRange(i, open.Count - i);
                }

                if (path.Count != 0)
                {
                    Link(path[^1], v);
                }
            }

            return nodes[0].Rest;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        // `region` as the walk's next node: its own row, and its successors, each admitted under the invariant above; an enclosing body's
        // `let` region with a published row that the row names (PairedRegion; SPEC 15.6.5: in this body a fixed Origin equal to its candidate in
        // each case, which R-7 reads in turn) is read by its own row, never walked (ruling 19.3 (b); BU-28: it never reaches this body back).
        void Visit(BoundOrigin region)
        {
            var (v, first) = (nodes.Count, edges.Count);
            index.Add(region, v);
            var own = this.RowBinders(region, edges);
            var kept = first;
            for (var e = first; e < edges.Count; e++)
            {
                if (FollowedIn(edges[e], body))
                {
                    if (edges[e].Body != body || (!ReferenceEquals(edges[e].Binder, origin.Binder) && this.PairMask(edges[e]) != Mask()))
                    {
                        throw new InvalidOperationException("RegionTable.Binders' walk reached a region of another body or pair binders (InternalInvariant; RS-6b c2a, M's ruling 19.3).");
                    }

                    edges[kept++] = edges[e];
                }
                else if (this.PairedRegion(edges[e]))
                {
                    own |= this.RegionBinders(edges[e]) & Mask();
                }
            }

            edges.RemoveRange(kept, edges.Count - kept);
            nodes.Add(new(region, own, BorrowPattern.None, v, first, kept, true));
            open.Add(v);
            path.Add(v);
        }

        // An edge from v to w: w open (in v's set or above it), its low link; w's set complete, its row.
        void Link(int v, int w)
            => nodes[v] = nodes[w].Open ? nodes[v] with { Low = Math.Min(nodes[v].Low, nodes[w].Low) } : nodes[v] with { Rest = nodes[v].Rest | nodes[w].Rest };

        BorrowPattern Mask() => mask ??= this.PairMask(origin);
    }

    // The one answer to which numbers of pair binders a reading of `origin` can depend on, total over the keys of the region rows: its binder's (ScopeNumbers), a
    // meet's, which has no binder, its operands', and none for any other Origin without one.
    private BorrowPattern PairMask(BoundOrigin origin)
    {
        var mask = origin.Binder is { } binder ? this.ScopeNumbers(binder) : BorrowPattern.None;
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            mask |= this.PairMask(origin.Operands[i]);
        }

        return mask;
    }

    // The numbers above the least case of the request `cases` that change `region`'s row (RegionTable.Binders; no walk where no pair binder is among them),
    // the one rule of which cases above its least one a request reads (RS-6g c1): a row that depends on no binder above its least case has
    // one value in every case of the request (SPEC 15.6.5, 8.15.2), so the request is that case alone (ChainCandidate's u, OperandAbove).
    private BorrowPattern RequestBinders(BoundOrigin region, RegionCases cases)
        => cases.Beside(this.PairMask(region)).IsNone ? BorrowPattern.None : cases.Beside(this.RegionBinders(region));

    // RegionBinders' step (RS-6b B1, M's rulings 1.1, 5.2 and rs-6a 6.2), by the row kind RegionValue reads, the bits of the facts its value
    // is read from: a published value, its entries' numbers (ValueNumbers), and the atoms that stand in an entry by their name and are read in turn, appended to `into`:
    // each of a call's region, one of an enclosing body and a `var`'s region of this body; a row reading its upper
    // bounds alone, its run's (BoundConditions: what CaseSet
    // and CaseValue read in any case, so also the bounds of a fellow its floor keeps as itself, which a larger case reads in turn; F's c1
    // review B1), none without pair binders; any other such row, as a row that may read its lower bounds, since a meet's reader may read its
    // chains in its place (OwnEnds: on that reader's cycle, or without a candidate in some case), its own bits (ChainBits, the Split included)
    // and the binders its comparisons' graph holds in some cases only (PremiseCases), every end its walk gathers in any case and what it reads
    // in turn appended to `into` (M's rs-6b ruling 11); the Conditions of its sources (LocalRegionSources) for a row of the call-fixed column
    // (SourcesAreValue), and, where a source of it has one, PremiseCases of its sources' atoms, the ends that its floor proof compares
    // (OneValueAbove, of a source absent in some case alone; C-a, rs-6g ruling 03:0x item 4). Those atoms, appended to `into`, add no bits of
    // their own: the walk to the sources follows each region that has a candidate and reads a published one as its value, so a source that is
    // followed here is a raw anchor or a `let` region without a candidate, whose rows have none. None for any
    // other row (whose At is none in every case: F's re-check R3; a meet, read as its operands in turn, and a Borrow's Origin, read as
    // itself: M's rs-6b ruling 7), with no row or with no answer yet. A frozen row of the library layer reads as any row of its kind.
    private BorrowPattern RowBinders(BoundOrigin origin, List<BoundOrigin> into)
    {
        this.OriginProofMetrics?.BinderRow();
        var region = this.Region(origin);
        if (region is null)
        {
            return BorrowPattern.None;
        }

        if (this.ReadsVarPath(origin, region))
        {
            var (body, sets, (members, variables, at)) = (this.RegionBody(origin), this.caseSets.Count, this.BeginOutlivesRun());
            try
            {
                this.OutlivesCycles(origin, body);
                var (variable, mask) = (this.regionVariables[origin], this.PairMask(origin));
                if (!this.outlivesVariables[variable].Lowers && mask.IsNone)
                {
                    return this.BoundConditions(variable) & mask;
                }

                // PremiseCases runs once per region per key, with RowBinders (F's leaf review L2; M's rs-6b ruling 17.4: Binders' rows bound it,
                // OriginProofMetrics.BinderRows).
                var start = into.Count;
                this.ChainEnds(origin, body, into);
                return this.ChainBits(origin, variable, body, into) | (mask.IsNone ? mask : this.PremiseCases(origin, into, start) & mask);
            }
            finally
            {
                this.EndCaseSets(sets, at);
                this.EndOutlivesRun(members, variables, at);
            }
        }

        var (column, first, binders) = (this.SourcesAreValue(origin), into.Count, this.ValueNumbers(origin)); // column: as RegionValue's arm asks, published or not: its one value is proven by premises (OneValueAbove)
        foreach (var entry in this.RecordedValue(origin))
        {
            for (var i = 0; i < (entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands.Count : 1); i++)
            {
                // A published entry's atom of an enclosing body is read in turn (M's A1 ruling: the walk reads its own row), and so is a `var`'s region
                // of this body (SPEC 15.3.6); any other of this body is composed into the entries (ValueEntries), its numbers joined.
                var atom = entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands[i] : entry.Origin;
                if (column || EnclosingAtom(atom, origin.Body) || this.OwnVarRegion(atom, this.RegionBody(origin)))
                {
                    into.Add(atom);
                }
            }
        }

        return column && !binders.IsNone ? binders | (this.PremiseCases(origin, into, first) & this.PairMask(origin)) : binders;
    }

    // SPEC 15.3.6, 15.6.5, 8.15.2: the numbers by which what `origin` is, a published value or a call's region, differs by case, read by its entries in its
    // own body (ReadInCase, SourcesValue): those of the entries, and of the value of each region that an entry names and that body reads as its value (EntryConditions):
    // such an entry stands only where that region has none (EntryIn), and a meet that holds it is read in turn (RegionValueIn). Any other Origin that an entry
    // names stands by its name in every case, a `var`'s region of the body too, so its numbers are none of them. None for a region without a value.
    // Must not: ask a premise graph, whose interning reads it (AddRegionPairs).
    private BorrowPattern ValueNumbers(BoundOrigin origin)
    {
        var (numbers, body) = (BorrowPattern.None, this.Region(origin)?.Body);
        foreach (var entry in this.ValueSources(origin))
        {
            numbers |= entry.Cases.Numbers | this.EntryConditions(entry.Origin, body); // with the cases in which a region that an entry names gives something (KeepGiving)
        }

        foreach (var entry in this.RecordedValue(origin))
        {
            numbers |= entry.Cases.Numbers; // RS-7f c2, R-4: an exact row's numbers are its E
        }

        return numbers;
    }

    // DEBUG (M's rulings 5.2 and rs-6a 6.2): Binders' check, recomputed over the request's cases: in each case k within the region's pair
    // binders its value over the up-set of k, and over k alone, is its value at k's borrows on `binders`, and so is R-7's value of a paired
    // region (NumbersCover, M's A1 ruling), so none differs on a binder outside them, which lie within the pair binders.
    private bool BindersCover(BoundOrigin origin, BorrowPattern binders)
    {
        var (mask, k) = (this.PairMask(origin), BorrowPattern.None);
        do
        {
            if (!SameRead(this.Table.At(origin, new(k)), this.Table.At(origin, new(k & binders))) || !SameRead(this.OperandAt(origin, k), this.OperandAt(origin, k & binders)))
            {
                return false;
            }
        }
        while (!(k = k.Next(mask)).IsNone);
        return binders.Less(mask).IsNone && (!this.PairedRegion(origin) || this.NumbersCover(origin, binders));
    }

    // DEBUG: whether R-7's value of the paired region `origin` (ReadInCase) in each case within its pair binders is its value at the case's part of `numbers`,
    // which lie within them.
    private bool NumbersCover(BoundOrigin origin, BorrowPattern numbers)
    {
        var (mask, body, k) = (this.PairMask(origin), this.Region(origin)!.Body, BorrowPattern.None);
        do
        {
            if (!SameRead(this.ReadInCase(origin, body, k), this.ReadInCase(origin, body, k & numbers)))
            {
                return false;
            }
        }
        while (!(k = k.Next(mask)).IsNone);
        return numbers.Less(mask).IsNone;
    }

    // The reads of the region table (the contract above; design §1.4): a published value as the value, a row of the call-fixed column
    // (SourcesAreValue) as its sources' meet where each case of the request proves it, else as itself, a `var` region as its rows.
    internal readonly struct RegionTable(Binding binding)
    {
        // The row of the request over the set `cases`: At, its value in its least case Fixed; Ceiling, its other
        // end in every case of the set; Lowers, whether the least case reads the lower bounds (the floor's reading).
        internal (BoundOrigin? At, BoundOrigin? Ceiling, bool Lowers) Request(BoundOrigin region, RegionCases cases)
        {
            var read = binding.RegionValue(region, cases);
            Debug.Assert(binding.ExactReadHolds(region, cases, read.Value), "An exact row's request read an entry that does not stand in every case of its set (InternalInvariant; RS-7f c2, S-presence S-p1).");
            return read;
        }

        internal BoundOrigin? At(BoundOrigin region, RegionCases cases) => this.Request(region, cases).At;

        internal BoundOrigin? Ceiling(BoundOrigin region, RegionCases cases) => this.Request(region, cases).Ceiling;

        internal RegionFloor Floor(BoundOrigin region, BorrowPattern least) => binding.FloorOf(region, least);

        internal BoundOrigin NextOfVariable(BoundOrigin region, RegionCases cases) => binding.NextOfVariable(region, cases);

        internal BorrowPattern Binders(BoundOrigin region)
        {
            var binders = binding.RegionBinders(region);
            Debug.Assert(binding.Unseen((region, binders), static (b, s) => b.BindersCover(s.region, s.binders)), "Binders names every binder At(region, ·) depends on (InternalInvariant; RS-6b).");
            Debug.Assert(binders.Less(binding.PairMask(region)).IsNone, "A region's value depends on the numbers of the pair binders in its scope alone (InternalInvariant; SPEC 8.15.2).");
            return binders;
        }
    }

    // The key of the table's rows (Validity, above): the region graph's version, the published values and the completed defaults; while a
    // body is being bound also that body, the Origin state's version and the steps that change what a row reads and move none of these:
    // the row steps (Steps, regionSteps: a node bound, BindAndAdaptNode; a region's positions, JoinRow; a region fixed, PublishRegionValue,
    // FixAtCall, HoldWaiting; a close's start and end, ClosePending; a round's of a settling, SettleSignatureRows; SolveWaitedCalls') and the waiting steps (Waits, waitingSteps: a change of a variable's visit
    // in a close, WaitsAt; a pending member, AddPendingMember; a closing region, ClosePending).
    private readonly record struct RegionTableKey(int Version, int Values, int Defaults, ExecutableBody Body, int State, int Steps, int Waits);

    // A floor (RegionTable.Floor): its entries, valid until the key moves, the reading of the request's least case and the floor's meet.
    internal readonly ref struct RegionFloor(ReadOnlySpan<RegionEntry> entries, OriginVariance reading, BoundOrigin? meet)
    {
        internal ReadOnlySpan<RegionEntry> Entries { get; } = entries;

        internal OriginVariance Reading { get; } = reading;

        internal BoundOrigin? Meet { get; } = meet;
    }

    // A node of RegionBinders' walk: its region, its own row's bits, the bits its completed successors add (its row, once its set is
    // complete), its low link, its next and end successor in the walk's edges, and whether its set is still open.
    private record struct BinderNode(BoundOrigin Region, BorrowPattern Own, BorrowPattern Rest, int Low, int Next, int End, bool Open);

    // A deed on each row store (EachRowStore), generic over the store's Types so that no row is boxed.
    private interface IRowStoreAct
    {
        void On<TKey, TValue>(Dictionary<TKey, TValue> store)
            where TKey : notnull;
    }

    private readonly struct ClearRowStore : IRowStoreAct
    {
        public void On<TKey, TValue>(Dictionary<TKey, TValue> store)
            where TKey : notnull => store.Clear();
    }

    // DEBUG (Recomputes): a store's rows set aside and the store emptied, then put back (PutRowsBack), in one list per store Type and
    // thread (AsideRows), reused: a check is not re-entered, and no two stores share a Type (a list found holding rows is a broken contract).
    private readonly struct SetRowsAside : IRowStoreAct
    {
        public void On<TKey, TValue>(Dictionary<TKey, TValue> store)
            where TKey : notnull
        {
            var aside = AsideRows<TKey, TValue>.Rows;
            if (aside.Count != 0)
            {
                throw new InvalidOperationException("Two row stores share a Type, or a check was re-entered (InternalInvariant; Recomputes).");
            }

            aside.AddRange(store);
            store.Clear();
        }
    }

    private readonly struct PutRowsBack : IRowStoreAct
    {
        public void On<TKey, TValue>(Dictionary<TKey, TValue> store)
            where TKey : notnull
        {
            var aside = AsideRows<TKey, TValue>.Rows;
            store.Clear();
            foreach (var (key, value) in aside)
            {
                store.Add(key, value);
            }

            aside.Clear();
        }
    }

    private static class AsideRows<TKey, TValue>
        where TKey : notnull
    {
        [ThreadStatic]
        private static List<KeyValuePair<TKey, TValue>>? rows;

        internal static List<KeyValuePair<TKey, TValue>> Rows => rows ??= [];
    }
}
