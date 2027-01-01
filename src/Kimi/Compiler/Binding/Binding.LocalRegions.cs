// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The local-region graph (SPEC 15.3.6, 15.4.4): the region slots of a region owner's Type (IsRegionOwner: every local, Pattern binding
// and for slot, and a Subject borrowed in place (its match or for construct; SPEC 15.1.6); LocalRegionSlot, with its row; ValuedRegion,
// one with its value), the bounds recorded on them (RecordLocalRegionBound, RecordRegionBound) and the lower bounds a slot region is
// recorded to outlive (RecordRegionTarget; itself or as a meet's operand), their finite
// sources (LocalRegionSources) and the value that brought a source in
// (LocalRegionSourceUse), and the relations judged through those sources (RegionContains, JudgeLocalRegion). A row is read through one
// find (Region) and written through one create (WrittenRegion); whether a bound that is no own relation is recorded on it is one read (LocalRegion.BoundAbove; HasBoundAbove).
// The rows are a pass part's (PassPart.Regions; DECISIONS BU-220's D-9 line): the find reads the library layer's part first, then the
// running pass's, and a new row goes into the running pass's. The Types that carry the regions are Binding.LocalRegions.Types.cs's.
// Output (PLAN G492-a (ii); R7-O2 A1, A4-L): a `let` local's region has a value, the Origin its declaration fixes for the slot
// (PublishRegionValue: an unwritten slot's, the initializer's Origin there, LocalBorrowType; a slot its written Type omits, the
// candidate of SPEC 15.3.6's table over the bounds its declaration recorded, FixDeclaredRegions), also recorded as a bound of
// the region, an inclusion (the value outlives the region), or none where it has no bound: the region is then fixed
// with no candidate (FixedWithNoCandidate), whatever bound a later use records on it, and its own body reads the region itself; a
// published value's regions take the bounds recorded on the region before (HandBounds; O-725 (a)), as InferLocalOrigins hands them on, and
// each Origin that a region published as an inclusion is recorded to outlive after (RecordRegionTarget; PLAN G2255);
// a slot that the local's equality fixes, `let` or `var`, is a region whose
// value is the equality's other end as the body reads it, an equality, or an inclusion where that end holds a region published as one
// (FixedRegion, LocalRegion.Equality; SPEC 15.3.6 "Unless fixed by equality", PLAN G1369); a `let` slot that is one variable with a `var`
// region has that region as an equality too (VarEqual, LetCandidate; 15.3.6 "equal and solved as one", PLAN G3149). Its
// readers at a use: RegionValueAtUse (an Origin, at the case its judgment holds: the value where it is one Origin in every case from
// there up, else the region; SuppliedAtUse and so OriginAtUse read through it) and RegionValuesAt (a Type),
// RegionalAt and NamesOperand (a conversion's operand reading, 13.5.6, 15.4.2)
// through it. RegionValue, read through the region table (Table: Request, At, Ceiling), is the
// one reading of any local region's SPEC 15.3.6 value: a published value as published, none for a `let` region without one, a row of
// the call-fixed column (SourcesAreValue: a call's region fixed at its call or its open region) its sources' meet in the request's least
// case where each case of the request proves it, else the region itself (R7-M369); a call's region published at its call (R7-M395) reads
// as the column, equal to its published value (PublishCallValue); any other `var` region's its own candidate
// (SPEC 15.3.6: its row's candidate over its recorded bounds and what they lead to, VarCandidate); a body nested in the region's
// (OuterRegion) reads it so (the view's row 6, the body's oracle, StaticOrigin through ValueIn). CandidateEntries is RegionValue's
// second reader, the fill of the table's floor (Floor): the same candidate as entries, and the meet of every upper entry, present or not,
// is one member (EveryEntry). PositionValue reads a region of a Closure's body, or a meet of
// regions (its operands' meet in each case, one above where each region operand is; R7-M254), at the Closure's published position
// (LocalRegions.Types' Resolve; DECISIONS R7-M249, R7-M251, R7-M254): at a contravariant or invariant position, its values at its
// occurrences' weakest cases (WeakestCases), at a covariant one an Origin it outlives in every case from each on (PublishedEnd; the
// owner's O-726 (A)), as (Value, Exact, Differs): Exact where they are one Origin that is its value in every case
// containing them, Differs where its values over fixed atoms provably differ by case or one has no end the position can name (ValueAt),
// and its floor over every case elsewhere (FloorEnd at no borrow, Rule P: any other position, Many, an unresolved comparison). Output also
// (RegionLimit; PLAN G1584 P1, G1801; the owner's O-653 (A)): a region published at one Origin where none is exact in every case (a `let`
// region whose case-free ends differ, a Closure's published slot whose values differ) is the located Unsupported_Kd at the region's binder
// and the region's Unbound image, which rests on it. A region's value is RegionValue's, and a value reader never reads a region by its
// recorded bounds unless they bound that value (SPEC 15.3.6, 15.4.4, 15.6.5, 15.8.2; PLAN G2191): only a call's region, fixed at its call
// or open (SourcesAreValue), is read by its sources, and SourcesValue is the one owner of its meet of its sources present in a case,
// read through the table's call-fixed column (RegionValue, CandidateEntries) but for its direct readers: the view's ReadAt, step five's
// CaseValue, ChainEnds and StrongestEnd's floor (every source, for a Binders step and a told end), RecordCarriedWithin, and Retention's
// BodyLocal and AddRegionMeet; those sources are the region's candidate: the walk from a
// call's region reads a met region whose value is published as that value, and follows any other met node's recorded bounds only where
// they bound that node's own value, never a raw anchor's or a meet's own row, whose later bounds stay requirements (FollowsRow; the
// owner's O-766 (B); PLAN G2164); a met region with no candidate in the walk's cases, a `let` one fixed so or a call's region fixed at
// its call with no bound there (ReachedWithoutBound), counts as reached: a source, never followed (ReachedRegion). A `let` region with no
// candidate and a raw anchor have no value of their own: a value reader keeps the region itself. From any other start the walk is the
// chain read, which no value reader reads: 15.8.2's publication (ReadPublishedEnd, SourcesInCase), AnchorSources, Retention's
// AddRegionMeet (an Origin with no value and no lower reading) and the body's own chain judgments. A position (regionPositions) is its
// root's, its read (positionValues, publishedRows) a row of the region table.
// Each bound and target holds the Condition of the Semantics
// cases it exists in (R1), and Sources each source's minimal Conditions; a request (Table.Request) reads its cases (LetEntries'
// entries of a `let` slot, ChainCandidate of a `var` region). A request names the numbers of its least case (a binder's two, PairBinder.Bit and Other), so one that is
// `owner` there by neither; RegionValue and CandidateEntries clip it to the region's pair binders once where it enters (ScopeNumbers), so the case with every pair
// binder an owner is None and every value below the entry is one key per case (an entry's own memo, requestRows, keys a lower row
// by the request before the clip and an upper row by its clipped least case, RegionTable's partition rule; the clipped value read below
// is the same). Cases and Conditions are BorrowPatterns, tested by its one
// presence test (PresentIn); the one complement is the cycle walk's key (All.Less(cycleConditions)). The entry rule (SPEC 15.6.5): a
// conjunctive reading over the up-set of a request's case k judges each entry (o, c) at k | c (the join, its least case there).
// An outlives cycle is one variable only in the cases whose bounds close it (CaseSet, the one membership test): a case request's upper
// entries are those of the members on the reader's cycle of that case's bounds, a member off it read in turn where its bound holds
// (UpperEntries, CaseValue), so no upper entry names a member of its own outlives variable at any case. Its direction is the case's too
// (CaseLowers): the positions there of the members joined there. Each request reads both in each of its cases; a `let` close's reading cycles read the joined
// cycles.
// The lower bounds of a `var` region are its chain ends, what the body's relations lead to from it (SPEC 15.3.6, 15.6.5; the owner's O-730
// (A)): Binding.LocalRegions.Chains.cs.
// ValueIn reads RegionValue's result, completed in RegionValue's returns
// (ResolveReceiver(CompletedOrigin(x))), and a deferred result slot's atom (R7-O2 O2-F) that Final has not proven as a reading with no
// answer yet (the deferral fact). A `let` region that merges a stored part met on several of the local's paths is marked so
// (LocalRegion.Merged, LocalBorrowType), read by a name in a Closure outside its body alone, the located
// limit (UnmergedSelection). A call's region that a published value names,
// itself or a meet's operand, is marked fixed by that declaration (LocalRegion.FixedBy, Declaration; SPEC 15.3.6, 15.4.4), read by
// OriginClasses' FormingCallRegion, once no body is being bound; a call's open region (Open) with an upper bound recorded at its
// call in every case, or valued there by its evidence (Valued), is fixed at its call once the call's last relation is formed
// (FixCallRegions; FixedBy, Call; R7-M256 as amended, R7-M327, PLAN G1862): its value is its 15.3.6 row's candidate over them (RegionValue:
// SourcesValue), it records no later bound (RecordLocalRegionBound, RecordRegionBound), and its own body reads it as that value: a fixed
// Origin where the value is one, else the value's class (the view's ClassifyAtom), equal in each case to its value there (the body's
// oracle). Where its value is known, by the call's evidence or at its end, the call publishes it, an entry for each case that it
// differs by, as a `let` region's is (PublishCallValue; PLAN G2334, G3167), an equality, so that every reader at a use takes it
// there, before the body is bound.
// FixDeclaredRegions (R7-O2 A4-L) reads a local's declaration once its last bound is recorded (its fit, its Type's well-formedness, the
// equalities of its open slots, which it records itself as region bounds) and publishes each of a `let` local's regions with no value with its own
// candidate, or leaves it without one; a sibling region that reads back to it stays that variable (FixWaiting; the owner's O-544 (b)).
// It adds no obligation row. Where a reading set's values need an answer not yet formed, an own `var` region read by its lower bounds or a
// `Pending` region (Unanswered), the set's regions are fixed by their declaration's bounds with no value yet (RegionFixing.Pending: no later
// bound, no answer) and their close runs at the body's end with the body's other waiting ones, as one pass over its now complete
// relations (CompletePendingCloses; the owner's O-799 (P), within O-758 (B): one candidate rule, two completion times). So are those of a `let` local
// without an initializer, whose declaration's bounds are complete there alone: a relation formed in an assignment to it (Initializes) is one of them.
// Invariants: a value holds no region of its own body that publishes a value (each is read through once, when published), so a read at
// a use is one step; it may hold a `var` region of its own body that publishes none (a `let` initializer, or an equality, naming a `var`
// local), which a use in that body reads as the region and RegionValue as its value, its own candidate in its reading cycle; a value
// names no region whose value names it back, at any case (CaseSet, StrongestEnd), so every in-turn read ends, a read through a carried region moving one body outward (DECISIONS R8-M56 (ii) fact
// (a), as amended); values and bounds are reset each pass
// (ResetLocalRegions), and so are the outlives tables with their kept prefix; an outlives-cycle run starts at BeginOutlivesRun, and
// TableHolds is the one staleness test of ValueIn's reads, the request rows, the kept walk and the kept prefix
// (Binding.LocalRegions.Table.cs); a `var` region publishes no value unless its slot is fixed by equality (SPEC 15.3.6): a use in its
// own body reads the region, and only RegionValue (where a body carries it, or its own body's oracle) reads its value, its own candidate;
// a lower reading's value is an Origin the region outlives,
// and its other end one proven to outlive each thing the region must outlive (ChainCandidate), so a reader takes each claim from its
// own end. A bound's parent is stored as its store read it at the bound's use (the owner's
// O-385 (a): a body row's ends as the row reads them, SuppliedAtUse with the row; a `let` value as published; an initializer alias as
// its producers read it) and read as held: LocalRegionSources, LocalRegionBound and LocalRegionSourceUse apply the receiver resolution
// alone over its completion (ResolveReceiver over CompletedOrigin; a Closure is classified after its body's bounds are stored, which
// moves the graph's version), never OriginAtUse (DECISIONS R4-M133 as amended).
// A written Origin binds as the slot it names, not its value (BindOrigin through SlotAtUse): the value is read at each use, by the
// readers above, and a written Origin's region is what a comparison constrains.
// Must not: let a reader at a use in the local's own body take a `let` slot as written. The one exception, decided at one place
// (Binding.OriginProof's OriginAtUse with the comparison): a Callable comparison's relation, in its walk and its conditions alike, is a
// later use that constrains the slot, so it reads the region, an inference variable (the owner's O-363 (a)), unless the region equals its
// value (LocalRegion.Equality), which it then reads in its ends and premises (EqualValue; PLAN G2255). It constrains
// the region only where the region is named, so a read elsewhere still takes the value (O-375 Q1 (a)). A body inside the declaring part
// of the region's owner (a local's initializer) reads it as its value, as the owner's own body does: the rows it forms over the owner's
// Origins are the declaration's bounds (SPEC 15.6.5's `let` sentence, 15.8.2; PLAN G2269; ReadsAsValue). Any other nested function's
// signature or body reads the region, fixed there (SPEC 15.3.4, DECISIONS BU-28), as a fixed Origin equal to its value, captured or only named
// (OuterRegion; SPEC 15.6.5). Where a Closure's entries carry a `let` region whose value names a call region fixed at
// its call, that value outlives, in the region's own body, the value the carrying body reads (the call region as its value): one judged
// relation at the literal (RecordCarriedWithin; SPEC 15.6.5: "A region whose candidate a Closure body ... takes as its value outlives
// that candidate in its own body"; PLAN G2167).
public sealed partial class Binding
{
    // A waiting region's entry in regionVariables before OutlivesCycles visits it.
    private const int Unvisited = int.MinValue;

    private readonly List<BoundOrigin> regionWork = new();
    private readonly HashSet<BoundOrigin> regionVisited = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Koto? Value, BoundOrigin? Parent)> regionEvidence = new();

    // LocalRegionSources' walk (r2.4): its work items (node, cases), and the reached map, each node's minimal ones as chains in
    // sourceCases (Next: the node's next stored one, -1 at its end); scratches reused per walk.
    private readonly List<RegionEntry> sourceWork = new();
    private readonly Dictionary<BoundOrigin, int> sourceReached = new(ReferenceEqualityComparer.Instance);
    private readonly List<(RegionCases Cases, int Next)> sourceCases = new();

    // The bound atoms with their Conditions (BoundEntries' and the entries' readers) and the chain ends being compared, one range per
    // reader, read by index and removed, as runs nest; reused.
    private readonly List<RegionEntry> valueAtoms = new();
    private readonly List<(BoundOrigin Region, BorrowPattern Least)> readingValues = new(); // The regions whose value RegionValueIn is reading, each in its case.
    private readonly List<RegionCases> aloneCases = new(); // The sets of AloneCases, PresentCases and KeepGiving, one range per reader as in valueAtoms.

    // LocalRegions.Types' Resolve's positions, one per region of the body per resolved root (PositionOf; DECISIONS R7-M249, R7-M251):
    // cleared at each root's query, so a region's OccurrenceOf walk runs once per root.
    private readonly Dictionary<(BoundType Root, BoundOrigin Origin), RegionPosition> regionPositions = new();
    private readonly Dictionary<BoundOrigin, BoundOrigin?> argumentOrigins = new(ReferenceEqualityComparer.Instance); // ArgumentOrigin's answers, one collection's scratch

    // LocalResultReading.InTurn's path: the regions whose published value is being read in turn, innermost last; empty between reads.
    private readonly List<BoundOrigin> operandPath = new();

    // The walk's reading (ReadAbove, which SourcesAbove and LeadsTo read) of each entry, its Condition, Absent and slots parts of the key, for the
    // running root by the walk's borrows and the supply it is asked for (Asked, null but in SuppliedEnds): its range of sourceReadings, Count -1 while it is read, and Row, the request the walk made of the region (its
    // At and whether it reads its lower bounds; NoOneEnd reads it) (PLAN G2722):
    // ArgumentOrigin's collection's scratch, cleared at each root's query with argumentOrigins, as what stands above a region holds their
    // answers. The readings share one list that every root reuses, so a warm Bind stores them without allocating.
    private readonly Dictionary<(RegionEntry Entry, BorrowPattern Borrows, BoundOrigin? Asked), (int Start, int Count, (BoundOrigin? At, bool Lowers) Row)> sourcesAbove = new();

    // Of the root that ResolveLocalResultOrigins read last (NoteSupplies): each supply of a nested body that a published position's value does not name,
    // with that value (FitResultSources).
    // suppliedBodies: the bodies with a region that a nested body supplies (LocalRegion.Supplied; RecordSupply); the regions of any other have no supplied ends.
    // checkedBodies: those with a region that has CheckedTargets (LowersLead).
    private readonly HashSet<(RegionEntry Supply, BoundOrigin Value)> unnamedSupplies = new();
    private readonly HashSet<ExecutableBody> suppliedBodies = new();
    private readonly HashSet<ExecutableBody> checkedBodies = new();

    // The Type of each returned value of the Closure whose result is being published, as its fit to that result reads it (FittedSource); null where it carries no Origin.
    // Formed with the result (PublishedResult), read by its fit (FitResultSources); no publication stands between the two.
    private readonly List<BoundType?> fittedSources = new();

    private readonly Dictionary<BoundOrigin, BoundOrigin> supplyReads = new(); // SupplyTargets' slots of one target read in turn, each once.
    private readonly List<(BoundOrigin End, RegionCases Cases, BoundOrigin? Meet, BoundOrigin Value)> supplyTargets = new(); // SupplyTargets' answer, reused: read before the next.
    private readonly List<RegionEntry> sourceReadings = new();

    // PositionValue's Read: the weakest cases, each with its value once read; one range per Read, read by index and removed, as valueAtoms' ranges are; reused.
    private readonly List<(BorrowPattern Case, BoundOrigin? Value)> positionCases = new();

    // The outlives cycles (SPEC 15.3.6, chapter 15 :445): OutlivesCycles' strongly connected sets over the upper bounds BoundAtoms reads of
    // the regions read through (ReadThrough), each set one variable whose members keep their own rows (the joined cycles; a case's upper
    // bounds read CaseSet). regionVariables: a region's
    // variable, an index into outlivesVariables; while the pass's visit of it is open, its outlivesStack position complemented (< 0); a
    // waiting region not yet visited, Unvisited. outlivesMembers: each variable's members, one run per variable in closing order. A run
    // (FixDeclaredRegions' close, RegionValue's `var` candidate, CandidateEntries) records both list counts on entry (BeginOutlivesRun)
    // and, in a `finally`, keeps its closed variables or truncates both lists to those counts (EndOutlivesRun), so a run nested in another
    // leaves the outer one intact. Readers reach the tables by index only, as a nested run appends to them. outlivesKept: the first
    // Members members and Variables variables, a prefix of the lists (emptied with them, ResetLocalRegions), earlier runs' closed
    // variables, which later runs meet as closed; they hold while the region table does (TableHolds; DECISIONS R7-M185).
    private readonly Dictionary<BoundOrigin, int> regionVariables = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundOrigin> outlivesMembers = new();
    private readonly List<OutlivesVariable> outlivesVariables = new();
    private readonly List<(BoundOrigin Region, bool Bounded, bool Always, bool Leaves, BorrowPattern Split, BorrowPattern Absent)> outlivesStack = new();

    // The case variables (CaseSet): each member's state in a case, keyed by (member, the case's borrows): its preorder index complemented
    // while its visit is open, its set once closed, the set's first row in caseSets, which holds each closed set's members together
    // (CaseMember); one range of rows and keys per reader (UpperEntries, FixWaiting's close, RegionValue's stored region), read by index
    // and removed at its end (EndCaseSets), as runs nest; the visit's stack. Reused.
    private readonly Dictionary<(BoundOrigin, BorrowPattern), int> caseMembers = new();
    private readonly List<CaseMember> caseSets = new();

    // The bounds of the case variables read so far, each set's one range (CaseMember.Bounds, CaseBounds). Cleared only when no row of caseSets
    // is left (EndCaseSets, ResetLocalRegions): a nested range may have read an outer set's bounds first, so its end cuts nothing here.
    private readonly List<BoundOrigin> caseBounds = new();
    private readonly List<BoundOrigin> caseStack = new();

    // The rings of a close at its body's end (VisitRing; its stack is a range of caseStack): each region's preorder complemented while its visit
    // is open, then its set's root's with the set's `var` region, at a case's borrows. Cleared at the close's end. Reused.
    private readonly Dictionary<(BoundOrigin, BorrowPattern), (int Open, BoundOrigin? Var)> ringWalk = new();

    // UpperEntries' reads in turn, cleared at its return: (member, `Under`: the joined Condition and Absent of the entries read there;
    // its Origin is the member) in caseWork; the case variables
    // read, (set, `Under`), and each fellow kept as an entry, (its set complemented, that entry), in caseReads, each read or kept once. Reused.
    private readonly List<RegionEntry> caseWork = new();
    private readonly HashSet<(int, RegionEntry)> caseReads = new();

    // The one reading-cycle partition (ReadingCycle; O-758 (B), RS-4b R1) over the read edges present at a borrows, keyed by (region,
    // borrows), one entry per member of a variable, as a variable's number is its run's and goes back with it (EndOutlivesRun; PLAN G2458):
    // its preorder complemented while its visit is open, its set's root preorder once closed. Its nodes at each completion time:
    // a close's open variables (OpenInPass), kept for the members of the set it closes (FixWaiting), as a
    // reader's case variables are kept for its range; at body time the variables of the body's regions with a candidate and an answer
    // (CycleNode) and the regions that stand as operands between them (Stands), kept with the table. Both are cleared with the table's rows
    // (KeepTable; a close's set reads at a key of its own), and, where the table does not hold, the body-time ones are removed once read
    // (cycleKeys: their keys). The visit's stack, the regions of the nodes whose sets are open, and the Conditions of a close's edges followed
    // (cycleConditions, below); reused.
    private readonly Dictionary<(BoundOrigin, BorrowPattern), int> cycleWalk = new();
    private readonly List<BoundOrigin> cycleStack = new();
    private readonly List<(BoundOrigin, BorrowPattern)> cycleKeys = new();

    // The reading-cycle pass's scratch (FixWaiting, FixDeclaredRegions' pass, which is not reentrant): the visit's stack of the variables not
    // yet fixed (waitingSet), the value each `let` member's declaration fixes (LetCandidate: its entries in waitingEntries; none for a `var`
    // member, which publishes none) as a range at its outlivesMembers index, read at its set's close (waitingCandidates, grown at a close,
    // emptied at the pass's end), the members a close publishes (waitingMembers, PublishWaiting) and the visit counter (waitingVisits,
    // below); reused.
    private readonly List<int> waitingSet = new();
    private readonly List<(int Start, int Count)> waitingCandidates = new();
    private readonly List<RegionEntry> waitingEntries = new();
    private readonly List<BoundOrigin> premiseEnds = new(); // PremiseBits' ends, appended and removed per read
    private readonly Dictionary<BoundOrigin, int> waitingMembers = new(ReferenceEqualityComparer.Instance);

    // SPEC 15.3.6, 15.4.4 (the owner's O-799 (P), within O-758 (B)): the `let` regions whose close waits for their body's relations
    // (RegionFixing.Pending: Unanswered, PublishRegionValue), in formation order, the slots of the declaration being fixed last while its
    // close runs, each with the count of the pass's obligations at its entry (Rows: the body's later relations, re-recorded once its value
    // is published). CompletePendingCloses closes a body's entries at its end, wherever they stand: a nested function's header, bound
    // before every body, may name a slot of a body bound after others, or of one that no binding enters (EndUnboundBodies). An entry left once
    // every body has ended is a broken contract (CheckPendingCloses): each ends in LeaveBody. One entry per region, keyed by it (pendingIndex), so a test of membership is one
    // lookup; both change only through AddPendingMember, RemovePublishedMembers and CompletePendingCloses, which reorders them.
    private readonly List<PendingMember> pendingCloses = new();
    private readonly Dictionary<BoundOrigin, int> pendingIndex = new(ReferenceEqualityComparer.Instance);

    // The Closures formed in a body that carry a region (CarryRegions): the last one's number, one past its place in the chain, which holds that of the one before (0: none). BindCarried's scratch: the regions they carry and the values it gives them, each with its
    // cases; and, while its scope is open, each row that it wrote with the lower bounds that the body recorded there.
    private readonly Dictionary<ExecutableBody, int> carriers = [];
    private readonly List<(FunctionKoto Literal, int Before)> carrierChain = [];
    private readonly List<(BoundOrigin Region, ulong Cases)> carriedCases = [];
    private readonly List<(BoundOrigin Region, BoundOrigin Value, ulong Cases)> carriedValues = [];
    private readonly List<(LocalRegion Row, RegionEntry? Target)> unboundTargets = [];

    // The running pass's part of the call regions fixed at their calls, per body that formed them (PassPart.CallFixedRegions; FixAtCall,
    // CallRegionsFixedIn), beside its rows, so reset (ResetLocalRegions: its lists emptied, kept) and frozen with them (F's c1 review B2).
    private Dictionary<ExecutableBody, List<BoundOrigin>> callFixedRegions;

    // The running pass's part of the rows (PassPart.Regions), which its steps write and reset; the driver hands it over (EnterPass),
    // Binding's own between Binds.
    private Dictionary<BoundOrigin, LocalRegion> localRegions;
    private int regionVersion;

    // The published region values the find (Region) reaches: the library layer's, frozen with it (LibraryLayer.RegionValues), and the
    // running pass's. Zero: no region has a value, so a read keeps every region (RegionValueAtUse, EqualValue's fast path).
    private int regionValues;
    private (int Members, int Variables) outlivesKept; // The outlives cycles' kept variables (above).
    private int waitingVisits; // The reading-cycle pass's visit counter (above).
    private bool valuesByCase; // whether some `let` region of the pass has a value per case
    private BorrowPattern? cycleConditions; // the partition's followed Conditions in the running close (above).
    private int waitingStart; // the closing reading-cycle set's first index in waitingSet (CycleConditions)
    private int closeStart = -1; // the first entry of pendingCloses the running close fixes (Closing, DeclaredInput; not reentrant); -1: none
    private ExecutableBody completedBody; // the body whose relations are complete while CompletePendingCloses closes it, SettleSignatureRows judges its rows or FitResultSources fits its result (RegionBounded)

    // The deferral fact (R7-O2 A1+A2; the owner's O-471 (a)): whether a ValueIn reading since its reader cleared it met a region with no
    // answer yet (NoAnswerYet: a deferred atom or a local region whose bounds are incomplete), which stays the region: the reader's
    // answer depends on that body's binding (StaticOrigin).
    private bool readsUnboundedRegion;

    // PLAN G1801, G1904: the first region whose value at a published position has no end the position can name (ValueAt), which PositionValue
    // takes and resets per weakest case and records as the located limit (RegionLimit).
    private BoundOrigin? limitedRead;

    // The published inferred result of the body being resolved, until ArgumentOrigin has collected its regions; null where it has none yet.
    private BoundType? publishedType;

    // Whether ArgumentOrigin's collection is open: a published position's read made meanwhile is not stored (DECISIONS R7-M524).
    private bool collectingArguments;

    // A row's entry (RegionBound, RegionEntry) as R1's one merge (MergeEntry) reads and replaces it.
    private interface IRegionEntry<TEntry>
        where TEntry : struct, IRegionEntry<TEntry>
    {
        BoundOrigin Origin { get; }

        RegionCases Cases { get; }

        bool Own { get; }

        bool Formed { get; }

        bool Equal { get; }

        BoundOrigin? Beside { get; }

        TEntry InCasesOf(TEntry entry);
    }

    // The region graph's version: every recorded bound moves it, so a body's last one is the whole-body graph.
    internal int RegionVersion => this.regionVersion;

    internal static bool IsLocalRegion(BoundOrigin origin)
        => origin.Open || (origin is { Kind: OriginKind.Inference, Binder: { } binder, Slot: < 0 } && IsRegionOwner(binder));

    // SPEC 14.8.2, 14.6.1, 15.4.4, 15.6.5, 15.1.6: the declarations whose Types have region slots, the body locals (DeclaringPart).
    internal static bool IsRegionOwner(Koto declaration) => DeclaringPart(declaration) is not null;

    // The region owners, one row each, and each one's declaring part, the node a use within is "the one being declared" (LocalRegionOf;
    // ruling G922-34): every local, every Pattern binding (a BindingPattern form) and every for slot (a name a ForKoto declares, never its
    // Iterable) is its own; a Subject borrowed in place (SPEC 15.1.6) is owned by its match, named term or for construct and declared by its
    // Subject, the match's Expression, the term's operand or the for construct's Iterable. Any other declaration owns no region: null.
    internal static Koto? DeclaringPart(Koto declaration)
        => declaration switch
        {
            VariableKoto or SyntaxFormKoto { Akind: KotoKind.BindingPattern } => declaration,
            IdentifierNameKoto { Parent: ForKoto loop } when !ReferenceEquals(loop.Iterable, declaration) => declaration,
            MatchKoto match => match.Expression,
            SyntaxFormKoto { Akind: KotoKind.NamedTerm } term => term.Operands[0],
            ForKoto loop => loop.Iterable,
            _ => null,
        };

    internal bool RegionContains(BoundOrigin expression, BoundOrigin origin)
    {
        if (ReferenceEquals(expression, origin))
        {
            return true;
        }

        if (this.HasRegionBounds(expression))
        {
            foreach (var source in this.LocalRegionSources(expression))
            {
                if (ReferenceEquals(source.Origin, origin) || (this.ReachedRegion(source.Origin, source.Cases.Fixed, expression) && this.RegionContains(source.Origin, origin)))
                {
                    return true;
                }
            }
        }

        for (var i = 0; i < expression.Operands.Count; i++)
        {
            if (this.RegionContains(expression.Operands[i], origin))
            {
                return true;
            }
        }

        return false;
    }

    // The graph stores contract bounds, never a current value. Ownership separately follows the definitions reaching each use.
    // Each source with the Condition of the path that reaches it (R2, r2.4: a work item is (node, cases), what the sets of its path's entries
    // share (And), a meet's operands inheriting them). An item is skipped iff it lies within a reached one of its node (ReachSource);
    // otherwise it replaces every reached one it lies within and the node is expanded again, so each node keeps its minimal ones,
    // and Sources keeps them per Origin by R1's merge. With every Condition 0 each node has one item: dev's walk, order and Sources. Kept per
    // region-graph version and completed defaults (SourcesDefaults). From a call's region (SourcesAreValue) the walk reads the region's
    // candidate: a node met past the start whose value is published is read as that value, and any other is followed only where its
    // recorded bounds bound its own value (FollowsRow).
    internal ReadOnlySpan<RegionEntry> LocalRegionSources(BoundOrigin origin)
    {
        if (this.Region(origin) is not { } region)
        {
            return [];
        }

        if (!Current(region.Version, this.regionVersion) || (region.Version != FrozenRegion && region.SourcesDefaults != this.completedDefaults))
        {
            region.SourcesDefaults = this.completedDefaults;
            region.Sources.Clear();
            this.sourceWork.Clear();
            this.sourceReached.Clear();
            this.sourceCases.Clear();
            this.sourceWork.Add(new(origin));
            while (this.sourceWork.Count != 0)
            {
                var item = this.sourceWork[^1];
                var (current, condition) = (item.Origin, item.Cases.Fixed);
                this.sourceWork.RemoveAt(this.sourceWork.Count - 1);
                if (!this.ReachSource(item))
                {
                    continue;
                }

                if (!ReferenceEquals(current, origin) && (EnclosingAtom(current, origin.Body) || this.ReachedRegion(current, condition, origin)))
                {
                    MergeEntry(region, region.Sources, item); // SPEC 15.6.5, 15.3.6: fixed in the region's own body, or reached, so a source there, never followed.

                    // SPEC 15.3.6, 8.15.2 (PLAN G3167): in the further cases where a reached slot has a value, that value is the source.
                    foreach (var entry in !EnclosingAtom(current, origin.Body) && this.Region(current) is { } cased && CasedValue(cased) ? cased.Published : [])
                    {
                        this.FollowUnder(item, entry, this.sourceWork);
                    }

                    continue;
                }

                // SPEC 15.3.6, 15.4.4 (PLAN G2191): from a call's region, a node met past the start whose value is published
                // (RegionValueIn answers other than the node in the item's cases) is read as that value: each published entry, completed
                // and resolved as Parents are, in its own cases, and itself where some case of the item has no entry (8.15.2: "Cases are never
                // merged"; the reader leaves it out where an entry stands, EntryIn); its own row is never followed.
                if (!ReferenceEquals(current, origin) && current.Kind != OriginKind.Intersection && this.SourcesAreValue(origin) &&
                    this.Region(current) is { } valued && !ReferenceEquals(this.RegionValueIn(current, valued.Body, condition), current))
                {
                    if (!this.StandInEach(valued.Published, valued.Body, item.Cases))
                    {
                        MergeEntry(region, region.Sources, item);
                    }

                    foreach (var entry in valued.Published)
                    {
                        this.FollowUnder(item, entry, this.sourceWork);
                    }

                    continue;
                }

                if ((ReferenceEquals(current, origin) || this.FollowsRow(current, origin)) && this.Region(current) is { } parents)
                {
                    // A call's region reads a node met past its start by its candidate (SourcesAreValue), so by the bounds that form it.
                    var bounds = !ReferenceEquals(current, origin) && this.SourcesAreValue(origin) ? this.TakenBounds(current) : CollectionsMarshal.AsSpan(parents.Parents);
                    for (var i = bounds.Length - 1; i >= 0; i--)
                    {
                        this.FollowUnder(item, bounds[i].Entry, this.sourceWork);
                    }
                }

                if (current.Kind == OriginKind.Intersection)
                {
                    for (var i = 0; i < current.Operands.Count; i++)
                    {
                        this.sourceWork.Add(item with { Origin = current.Operands[i] });
                    }
                }
                else if (!IsLocalRegion(current) && current.Kind != OriginKind.Inference)
                {
                    // A finite Origin keeps its own Loan anchor in addition to constraints reaching it.
                    MergeEntry(region, region.Sources, item);
                }
            }

            region.Version = this.regionVersion;
        }

        return CollectionsMarshal.AsSpan(region.Sources);
    }

    // The `index`-th bound recorded as outliving `origin` directly, as stored, its receivers resolved (LocalRegionSources follows them to
    // the finite sources), with the Semantics cases it exists in (R1; SPEC 8.15.2, 15.6.5): a reader that makes it a
    // premise holds it in those cases only (J1); null past the last.
    internal RegionEntry? LocalRegionBound(BoundOrigin origin, int index)
        => this.Region(origin) is { } region && index < region.Parents.Count
            ? new RegionEntry(this.ResolveReceiver(this.CompletedOrigin(region.Parents[index].Origin)), region.Parents[index].Cases) : null;

    internal bool HasRegionBounds(BoundOrigin origin)
        => IsLocalRegion(origin) || this.HasBoundAbove(origin);

    // SPEC 15.6.5 ("A region whose candidate a Closure body ... takes as its value outlives that candidate in its own body"; BU-303; PLAN
    // G2167): `region`, a region the entries of the Closure `literal` carry (CarryRegions), where its value is fixed: a `let` region's
    // published value (SPEC 15.4.4). A body carrying it reads a call region fixed at its call that the value names as its own value
    // (FixedAtCall), read so in turn. Where that reading differs from the value, the value outlives it in the region's own body: one
    // relation of that body at the literal, judged as any (AddObligation: the value's sources, its later bounds among them, must each
    // outlive the reading). A raw anchor is a fixed Origin with no premise in a carrying body (SPEC 15.6.5's raw sentence; no pointer on
    // its path states an Origin, RawAnchor), so a value naming one owes none. A `var` region's candidate is still forming while its body
    // is bound: none.
    internal void RecordCarriedWithin(BoundOrigin region, FunctionKoto literal)
    {
        foreach (var entry in this.Region(region) is { } row ? row.Published : [])
        {
            if (this.CarriedRead(entry.Origin, entry.Cases) is { } read && !ReferenceEquals(read, entry.Origin))
            {
                this.AddObligation(new(BindingObligationKind.OriginOutlives, literal, BindingDeadline.BodyOrigins, null, entry.Origin, read) { Cases = entry.Cases });
            }
        }
    }

    // The value that brought `source` into the region graph `region` reads, by LocalRegionSources' walk (each parent as stored, its
    // receivers resolved at its bound's value, meet operands expanded, a meet `region` through its region operands): the value of the bound
    // whose parent is `source` or a meet holding it, with that parent as stored (before the receiver resolution, the atom a record's Borrow
    // carries; DECISIONS R4-M133); null when `region` holds `source` itself or does not reach it. A local's own initializer stands for its
    // declaration.
    internal (Koto Value, BoundOrigin Parent)? LocalRegionSourceUse(BoundOrigin region, BoundOrigin source)
    {
        this.regionWork.Clear();
        this.regionEvidence.Clear();
        this.regionVisited.Clear();
        this.regionWork.Add(region);
        this.regionEvidence.Add((null, null));
        while (this.regionWork.Count != 0)
        {
            var current = this.regionWork[^1];
            var evidence = this.regionEvidence[^1];
            this.regionWork.RemoveAt(this.regionWork.Count - 1);
            this.regionEvidence.RemoveAt(this.regionEvidence.Count - 1);
            if (ReferenceEquals(current, source))
            {
                return Use(evidence.Value, evidence.Parent);
            }

            if (!this.regionVisited.Add(current))
            {
                continue;
            }

            if (this.Region(current) is { } bounds)
            {
                for (var i = 0; i < bounds.Parents.Count; i++)
                {
                    var parent = this.ResolveReceiver(this.CompletedOrigin(bounds.Parents[i].Origin));
                    if (ReferenceEquals(parent, source))
                    {
                        return Use(bounds.Parents[i].Evidence, bounds.Parents[i].Origin); // A direct parent first, before a longer path.
                    }

                    this.regionWork.Add(parent);
                    this.regionEvidence.Add((bounds.Parents[i].Evidence, bounds.Parents[i].Origin));
                }
            }

            for (var i = 0; i < current.Operands.Count; i++)
            {
                this.regionWork.Add(current.Operands[i]);
                this.regionEvidence.Add(evidence);
            }
        }

        return null;

        static (Koto Value, BoundOrigin Parent)? Use(Koto? value, BoundOrigin? parent)
            => value is null || parent is null ? null : (value is VariableKoto { InitializerKoto: { } initializer } ? initializer : value, parent);
    }

    // SPEC 15.3.6, 15.4.4 (PLAN G492-a (ii), revision 2): the Origin a region of a `let` local stands for where its own body reads it, its
    // value, which its declaration fixes (the initializer's Origin at that slot, or the slot's solved annotation candidate), and so does a
    // body inside the local's own initializer (ReadsAsValue; 15.6.5's `let` sentence: the rows it forms over the local's Origins are the
    // declaration's bounds, 15.8.2, PLAN G2269): any other body nested in that body, or a named function's signature, reads the region
    // itself, fixed there (15.3.4; DECISIONS BU-28; equal to its value where the body carries it, which the oracle and ValueIn read, not
    // this). A value holds no region of its own body with a value
    // (PublishRegionValue reads each through once), so a read is one step per region and a meet's operands are read once each per read (in
    // the least case, and in the others where that read changes the Origin). A Callable
    // comparison's relation reads the region where that may lie inside its value (EqualValue; the owner's O-363 (a); the contract above).
    // SPEC 8.15.2, 15.6.5 (Rule 3's equality; RS-7d): a judgment required in `cases` (Every: a case-free use) reads the value where it is one
    // Origin in every one of them (ReadsOneAbove; the same object, as Meet interns); else the region itself, which the graph and A5 judge
    // case by case (rule B). Each caller passes the cases its judgment holds in; none chooses them.
    internal BoundOrigin RegionValueAtUse(BoundOrigin origin, Koto use, RegionCases cases)
    {
        if (this.regionValues != 0 && origin.Projection is { } projection)
        {
            return this.ProjectionAtom(this.RegionValuesAt(projection, use)); // SPEC 8.2.3 (PLAN G2414): the atom of the projection as it is read there.
        }

        if (this.regionValues == 0 || origin.Kind is not (OriginKind.Inference or OriginKind.Intersection))
        {
            return origin;
        }

        var body = BodyOwner(use);
        var read = this.RegionValueIn(origin, body, cases.Fixed);
        return ReferenceEquals(read, origin) || this.ReadsOneAbove(origin, body, read, cases) ? read : origin;
    }

    // SPEC 15.3.6, 15.6.5 (R7-O2 A1+A2): an Origin with each region that the body of `function` reads as its value read so: a `let` region
    // of that body as its published value (as its own body reads it, RegionValueAtUse), a `var` region of that body as its candidate
    // (RegionValue: once the body is bound, A2's own-body half), a region of that body fixed at its call (OwnCallRegion) as its value, a
    // region of a local of a body around it (OuterRegion) as its candidate in the request's own case (the binders the
    // definition's cases vary outside the request no borrow: an exact row's value differs above it; RS-7f c2, D5's family), itself or a
    // meet's operand, each region of that candidate read so in turn (O-466
    // (b)); a region with no value stays, and so does one with no answer yet
    // (NoAnswerYet), which sets the deferral fact (readsUnboundedRegion). A value names no region whose value names it back (RegionValue), so
    // each read in turn ends; where the region table holds each is read once per key (valueInReads, ValueInRow). StaticOrigin's Owned
    // judgment reads it for a `request`, a borrow pattern's case, whose borrows the request is (RegionValue(origin, request)): no reader
    // asks the case-free value (D1). SPEC 15.3.6, 8.15.2 (PLAN G1667, D; G1942): `Cased`, whether the read takes a per-case
    // value, whatever the request: one of that body fixed at its call
    // (OwnCallRegion), a `var` region of that body or a region of a body around it that has a candidate (CandidateRegion) or a
    // published value per case (CasedValue), or one whose value, a published value included, is read so in turn; a meet where an operand is.
    // Not Cased, the read is one Origin in every case: a parameter's, `static`, a Type's or a signature's universal, a call's open region, a
    // published value one in every case. StaticOrigin judges a Cased read in each
    // borrow pattern of its definition's cases.
    internal (BoundOrigin Read, bool Cased) ValueIn(BoundOrigin origin, Koto? function, BorrowPattern request)
    {
        this.KeepTable();
        return this.TableHolds() ? this.ValueInRow(origin, function, request) : this.ReadValueIn(origin, function, request);
    }

    // SPEC 15.3.6, 15.6.5: whether `origin`, a region or a meet with one, is `static` as the body that binds it reads it once it is bound: whether in each case it, or
    // each operand, leads to `static` alone (LeadsToStatic). No premise is asked, so an Origin that one makes equal to `static` is another.
    internal bool ReadsStatic(BoundOrigin origin)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!this.ReadsStatic(origin.Operands[i]))
            {
                return false;
            }
        }

        if (!IsLocalRegion(origin))
        {
            return origin.Kind == OriginKind.Intersection;
        }

        var (held, varying, borrows, alone) = (this.readsUnboundedRegion, BorrowPattern.None, BorrowPattern.None, true);
        do
        {
            alone = this.LeadsToStatic(origin, borrows, ref varying) == true;
        }
        while (alone && !(borrows = borrows.Next(varying)).IsNone);
        this.readsUnboundedRegion = held;
        return alone;
    }

    // SPEC 15.3.6, 15.8.2, 8.15.2, 23.1 (PLAN G2601, G1801; DECISIONS R7-M527, R7-M249, R7-M251, R7-M265; the owner's O-653 (A), O-656 (A)): the
    // Origin that a Closure's published position (`position`, PositionOf) reads for `origin`, a region of `body` or a meet that a published slot
    // names regions inside. A published Origin is one for all admitted cases (15.8.2) and cases are never merged (8.15.2), so at a contravariant
    // or an invariant position it is an Origin that is the region's value in every case that has the position: Exact, the value at each weakest
    // case (WeakestCases), which is the value in every case containing that one (OneValueAbove), and one Origin over the weakest cases (SameAt; no
    // third Origin is searched for, PLAN G1801 (15)). Differs, the located limit (LocalRegions.Types' OperandAt, until a published Type carries
    // per-case Origins, O-653 (C)), is every other region that some case gives a value (Valued): values that differ or are not shown to be one, a
    // value in some cases alone (but a `let` region's own, where the position is contravariant and the region stands in the weakest case:
    // StandsBelowItsValue), and a value with no end the position can name (ValueAt). With a value in no case Value is null, and the region
    // stays for the published result's fixed Origin (ClosureResults' PublishedOrigin). No bound that names a region is followed to serve a case
    // without a value, so nothing is published that a case leaves open.
    // A meet's value is its operands' meet, none where one has none. A value may name a region of `body` that has no candidate, as the bound was
    // recorded (15.3.6); OperandAt reads that region at the same position in turn. A covariant position of a region publishes an Origin
    // that the region outlives in every case (PublishedEnd; the owner's O-726 (A)), a meet its operands'. An invariant position is a covariant one
    // too, so every source above a part outlives the value there (SourcesOutlive), else it Differs, and so it does where the value does not outlive a
    // lower bound that its reading left out (OutlivesOpenMeets). An unused position, one with no occurrence in any case and a region with no answer
    // yet read the same case-free value; a value that rests on a failed input decides the position (SPEC 23.1.2).
    // A row of the region table per origin, body, variance, held and weakest cases (positionValues; DECISIONS R7-M524), since a region read in turn
    // takes the position it is read at; a read made while ArgumentOrigin's collection is open is not stored. NoAnswer checks each region part
    // before the memo, so n reads of a meet of n regions cost O(n^2) there (no counter). k weakest cases cost k reads, each proving every entry
    // absent there once (OneValueAbove), and at most k^2 SameAt proofs; a failing read asks each case once more (Valued).
    internal (BoundOrigin? Value, bool Exact, bool Differs) PositionValue(BoundOrigin origin, RegionPosition position, ExecutableBody body)
    {
        var count = origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;
        var shorter = position.At == OriginVariance.Covariant;
        // SPEC 15.8.2 ("where one of these positions is contravariant, the rules above for a contravariant position decide that Origin"): what leads to a
        // region without a candidate (PresentLeads), else what the place holds (HeldValue).
        var holds = position.At == OriginVariance.Invariant && !position.Types.Has(OriginVariance.Contravariant);
        if ((position.At is not (OriginVariance.Contravariant or OriginVariance.Invariant) && !shorter) || NoAnswer())
        {
            return (ValueIn(null), false, false);
        }

        var (binders, zero) = this.WeakestCases(position.Pairs, SlotScope.In(body));
        if (binders.IsNone && !zero)
        {
            return (ValueIn(null), false, false); // no occurrence exists in any case
        }

        this.KeepTable();
        var (key, at) = ((origin, body, position.At, holds, binders, zero), this.tableAt);
        if (!this.positionValues.TryGetValue(key, out var read))
        {
            read = shorter ? Shorter() : Read();
            if (this.TableHolds() && this.tableAt == at && !this.collectingArguments)
            {
                this.positionValues.TryAdd(key, read);
            }
        }
        else
        {
            Debug.Assert(this.Recomputes(read, (origin, position, body), static (b, s) => b.PositionValue(s.origin, s.position, s.body)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
        }

        return read;

        // SPEC 15.8.2, 8.15.2 (the owner's O-726 (A)): at a covariant position, the meet over the weakest cases of an Origin that the region
        // outlives in every case from that one on (PublishedEnd); Differs where one has none and lower bounds.
        (BoundOrigin? Value, bool Exact, bool Differs) Shorter()
        {
            BoundOrigin? meet = null;
            for (var (rest, every) = (binders, zero); every || !rest.IsNone; (rest, every) = (every ? rest : rest.Less(rest.Lowest), false))
            {
                for (var i = 0; i < count; i++)
                {
                    var (value, differs) = RegionIn(Part(i), body) ? this.PublishedEnd(Part(i), every ? BorrowPattern.None : rest.Lowest, body) : (Part(i), false);
                    if (differs && count == 1)
                    {
                        return (null, false, true);
                    }

                    value ??= count == 1 ? null : Part(i);
                    meet = value is null ? meet : this.Meet(meet ?? BoundOrigin.Static, value);
                }
            }

            return (meet, false, false);
        }

        // Each weakest case's value, where it is the value in every case that contains that one; then the one that each other one equals in its
        // own case.
        (BoundOrigin? Value, bool Exact, bool Differs) Read()
        {
            if (ValueIn(null) is { } failed && this.Rests(failed))
            {
                return (failed, false, false);
            }

            var (reads, start, held) = (this.positionCases, this.positionCases.Count, this.limitedRead);
            try
            {
                for (var (rest, every) = (binders, zero); every || !rest.IsNone; (rest, every) = (every ? rest : rest.Less(rest.Lowest), false))
                {
                    reads.Add((every ? BorrowPattern.None : rest.Lowest, null));
                }

                for (var k = start; k < reads.Count; k++)
                {
                    this.limitedRead = null;
                    var value = ValueIn(new(reads[k].Case));
                    if (value is null && this.limitedRead is null && !Valued(start))
                    {
                        return (null, false, count == 1 && Undecided());
                    }

                    if (value is null || this.limitedRead is not null || !OneAbove(reads[k].Case, value) || !this.OutlivesOpenMeets(origin, reads[k].Case, body))
                    {
                        return (null, false, true);
                    }

                    reads[k] = (reads[k].Case, value);
                }

                for (var i = start; i < reads.Count; i++)
                {
                    var all = true;
                    for (var j = start; all && j < reads.Count; j++)
                    {
                        all = this.SameAt(reads[i].Value!, reads[j].Value!, RegionPart(), reads[j].Case) is true;
                    }

                    if (all)
                    {
                        return (WithStanding(reads[i].Value!, start), true, false);
                    }
                }

                return (null, false, true);
            }
            finally
            {
                reads.RemoveRange(start, reads.Count - start);
                this.limitedRead = held;
            }
        }

        // SPEC 15.8.2: whether the region, with a value in no case, is the located limit and not published as a fixed Origin of its own (FixedResultOrigin): it has lower
        // bounds, read with every borrow (LowerWithoutCandidate), and one is a region that has no answer yet or, at an invariant position alone, a source stands
        // beside them, in whatever case each stands, as for a supplied one (HeldValue).
        bool Undecided()
            => this.LowerWithoutCandidate(origin, BorrowPattern.All, body) is (true, var open) && (open || (holds && this.SourcesInCase(origin, null, body) is not null));

        // `value`, met with each region part that stands (StandsIn) in one of the weakest cases (Read's range from `start`), where `value` is its
        // sources': no source's Origin is the value of a region without a
        // candidate (SPEC 15.3.6, "never replaced by `static`"), so the part stays an operand, for which AdmissibleSources puts the fixed Origin, and
        // Owned fails there. The parts join after the comparisons above, which judge the sources. At a contravariant position this join is
        // temporary (dev's contravariant keep, moved here): removed once PLAN G2769 (unit A) publishes the contravariant row by the joined SPEC
        // text (artifacts/units/o1024/spec-review2.md, section 5).
        BoundOrigin WithStanding(BoundOrigin value, int start)
        {
            for (var i = 0; i < count; i++)
            {
                var stands = false;
                for (var k = start; !stands && k < this.positionCases.Count && RegionIn(Part(i), body); k++)
                {
                    stands = this.StandsIn(Part(i), this.positionCases[k].Case, body);
                }

                value = stands ? this.Meet(value, Part(i)) : value;
            }

            return value;
        }

        // Whether some admitted case that has the position, one above a weakest case of Read's range from `start`, gives it a value. A read that
        // sets limitedRead found one there (ValueAt: a value in the request's least case with no end the position can name), so it counts: the
        // position Differs, the located limit, never "a value in no case" (SPEC 23: a valid form the rule cannot decide is Unsupported_Kd).
        bool Valued(int start)
        {
            var (pattern, mask) = (BorrowPattern.None, this.PairMask(RegionPart()));
            if (!mask.WithinCaseBound)
            {
                return true; // the definition failed CheckCaseBound
            }

            do
            {
                for (var i = start; i < this.positionCases.Count; i++)
                {
                    if (this.positionCases[i].Case.PresentIn(pattern) && (ValueIn(RegionCases.Exact(pattern, BorrowPattern.All)) is not null || this.limitedRead is not null))
                    {
                        return true;
                    }
                }
            }
            while (!(pattern = pattern.Next(mask)).IsNone);

            return false;
        }

        BoundOrigin Part(int i) => origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;

        // The meet of the parts' values over the case set `cases` (a fixed part as itself), null where a region part has none; case-free where it is
        // null: a region variable's case-free value, a call's region's and a `let` region's sources of every case.
        // In a case a part the body's view does not class (ClassedIn: another declaration's per-call atom, row 1, or another body's root,
        // row 9; a returned literal's own input in a meet of its signature) is no Origin of the body (SPEC 15.3.4: inner per-call
        // Origins never escape their binder) and reads as `static`, the meet's unit (DECISIONS R7-M265; recheck C1: only a meet operand
        // of `origin`, never a region's value read in turn). The read is exact: every key of a place holding the meet holds its
        // operands (OriginPosition.CommonMeet) and meets that one again at each call, so the meet's value over the body's Origins
        // gives each slot SPEC's value (At; tw-c3-leak); no premise of the body names it, so SameAt and OneValueAbove read alike with
        // it or without it.
        BoundOrigin? ValueIn(RegionCases? cases)
        {
            var image = new PartValueImage(this, body, cases, position.At, holds);
            var value = this.MeetImage(origin, ref image, out var none);
            return none ? null : value;
        }

        // Whether `value`, the value in the case whose borrows are `borrows`, is the value in every case containing that one: each region
        // part's entries absent there outlive it (OneValueAbove), or, where the part has a value of its own in each case, `origin`'s value in each is `value`.
        bool OneAbove(BorrowPattern borrows, BoundOrigin value)
        {
            for (var i = 0; i < count; i++)
            {
                if (RegionIn(Part(i), body) && ((StandsBelowItsValue(Part(i), borrows) || this.Region(Part(i)) is { Exact.IsNone: false } ? !PublishedAbove(Part(i), borrows, value)
                    : this.OneValueAbove(Part(i), new(borrows), value, body) is not true) ||
                    (position.At == OriginVariance.Invariant && !this.SourcesOutlive(Part(i), borrows, value, body))))
                {
                    return false;
                }
            }

            return true;
        }

        // SPEC 15.8.2, 15.3.6 (RS-7f c2): whether `part`, at a contravariant position, stands in the case whose borrows are `borrows` though its
        // declaration fixed an entry in another one (LocalRegion.Published): here it is what leads to it (LeadsTo), and a larger case may give it its own value.
        bool StandsBelowItsValue(BoundOrigin part, BorrowPattern borrows)
            => position.At == OriginVariance.Contravariant && CasedValue(this.Region(part)) && this.StandsIn(part, borrows, body);

        // Whether `value` is what the position may publish in each larger case too: the same Origin, but where `part` stands in the case of `borrows` alone, so that `value` is
        // its sources', one that outlives the part's own value there, which is all that a contravariant position asks of an argument.
        // The latter is temporary, removed by PLAN G2769 with the contravariant join (WithStanding).
        bool PublishedAbove(BoundOrigin part, BorrowPattern borrows, BoundOrigin value)
        {
            var (above, below) = (borrows.Beside(this.PairMask(part)), StandsBelowItsValue(part, borrows));
            if (!above.WithinCaseBound)
            {
                return true; // the definition failed CheckCaseBound
            }

            for (var more = BorrowPattern.None.Next(above); !more.IsNone; more = more.Next(above))
            {
                var inCase = borrows | more;
                if (ValueIn(RegionCases.Exact(inCase, BorrowPattern.All)) is not { } there || this.Unresolved(value) || this.Unresolved(there) ||
                    !(!below || this.StandsIn(part, inCase, body) ? this.SameAt(value, there, part, inCase) is true
                        : this.ProvesOriginOutlives(value, there, part.Binder!, part.Body, new(inCase))))
                {
                    return false;
                }
            }

            return true;
        }

        bool NoAnswer()
        {
            for (var i = 0; i < count; i++)
            {
                if (RegionIn(Part(i), body) && this.NoAnswerYet(Part(i)))
                {
                    return true;
                }
            }

            return false;
        }

        // The region whose premises SameIn reads: the first region part. Harmless for a meet: every region part is a region of `body`,
        // and SameIn compares values over fixed atoms only (Unresolved), whose premises (the contract's and the case's pair layers') every
        // binder in `body` sees alike. Every caller reads a region of `body` or a meet naming one (Resolve checks RegionIn first).
        BoundOrigin RegionPart()
        {
            for (var i = 0; i < count; i++)
            {
                if (RegionIn(Part(i), body))
                {
                    return Part(i);
                }
            }

            throw new InvalidOperationException("A published position's read names a region of the body (InternalInvariant; PLAN G1801).");
        }
    }

    // SPEC 15.3.6, 15.6.4 (DECISIONS: G570, R7-M249): a call's open region's value in the one case whose borrows are `borrows`: the meet
    // of its sources present there (LocalRegionSources' entries, BorrowPattern.PresentIn); what holds in every case is EveryValue. Of a region
    // without a value, which retention alone asks (BodyLocal; AddRegionMeet, at each borrow pattern of its view), the meet of all that its values
    // may hold there (15.8.2), which is no value of it (ValueSources). Null with none.
    internal BoundOrigin? SourcesValue(BoundOrigin origin, BorrowPattern borrows) => this.PresentMeet(this.SourceEntries(origin), this.RegionBody(origin), borrows);

    // SPEC 15.3.6, 15.8.2, 15.6.5 (DECISIONS R7-M249): the position of `origin`, a region of a Closure's body, in `root`, the Type the
    // Closure publishes (OccurrenceOf), once per root (regionPositions, which Resolve clears at its root's query).
    internal RegionPosition PositionOf(BoundType root, BoundOrigin origin)
    {
        if (!this.regionPositions.TryGetValue((root, origin), out var position))
        {
            position = this.OccurrenceOf(root, origin, null);
            this.regionPositions[(root, origin)] = position;
        }

        return position;
    }

    // A target's position in a Type (OriginDeclarations' OccurrenceOf, the one representation of its walk), its occurrences grouped by the
    // Origin that names the target there (DECISIONS R7-M254): those named by the target itself, the whole group, with their variance (At)
    // and the pair layers whose outer slot they are (Pairs), whose weakest cases the Closure's body numbers (WeakestCases), and each
    // distinct meet that names it as an operand with its group (Meets). Every joins the groups: every occurrence's variance and layers.
    // Positions holds, for each place of a part's Origin where a meet names it, that place's own groups (OriginPosition, R7-M259): the
    // parts of the walk's own root (a Closure argument's signature walk keeps its signature's, which OccurrenceOf's row never reads).
    // Types holds the variances of the target's places before any join (PLAN G2772): each place of the root's Types that names it, through a
    // Closure Type's argument and a held slot by their signature's own places; an input premise's side (SPEC 15.3.5, Input premises) is no
    // place, and At joins it. PublishedResult reads Types (SPEC 15.8.2 asks X's positions).
    internal readonly record struct RegionPosition(
        OriginVariance At,
        PairOccurrences Pairs,
        MeetPosition? Meets = null,
        OriginPosition? Positions = null,
        VarianceSet Types = default)
    {
        internal RegionPosition Every
        {
            get
            {
                var every = this with { Meets = null, Positions = null };
                for (var meet = this.Meets; meet is not null; meet = meet.Next)
                {
                    every = every.Join(meet.Position.At, meet.Position.Pairs);
                }

                return every;
            }
        }

        // This group with occurrences of variance `at` and pair layers `pairs` joined in.
        internal RegionPosition Join(OriginVariance at, PairOccurrences pairs) => this with { At = JoinVariance(this.At, at), Pairs = this.Pairs.Join(pairs) };

        // This position with `other`'s groups joined in, each into the group of its key (`other`'s Positions are not read), and its occurrences'
        // variances.
        internal RegionPosition Join(RegionPosition other)
        {
            var joined = this.Join(other.At, other.Pairs) with { Types = this.Types.With(other.Types) };
            for (var meet = other.Meets; meet is not null; meet = meet.Next)
            {
                joined = joined with { Meets = MeetPosition.Join(joined.Meets, meet.Meet, meet.Position.At, meet.Position.Pairs) };
            }

            return joined;
        }
    }

    // SPEC 15.3.5 (PLAN G2772): a set of variances, one bit each (Unused has none), as a walk meets a target's occurrences before any join
    // (RegionPosition.Types). Composed reads each through an enclosing position (ComposeVariance); One is the variance where
    // there is exactly one, else Unused.
    internal readonly record struct VarianceSet(byte Bits)
    {
        internal OriginVariance One => this.Bits switch
        {
            1 << (int)OriginVariance.Covariant => OriginVariance.Covariant,
            1 << (int)OriginVariance.Contravariant => OriginVariance.Contravariant,
            1 << (int)OriginVariance.Invariant => OriginVariance.Invariant,
            _ => OriginVariance.Unused,
        };

        // The positions that a value's fit bounds from one side: from above, or from below.
        internal static VarianceSet Related => Of(OriginVariance.Covariant).With(Of(OriginVariance.Contravariant));

        internal static VarianceSet Of(OriginVariance at) => at == OriginVariance.Unused ? default : new((byte)(1 << (int)at));

        internal bool Has(OriginVariance at) => (this.Bits & (1 << (int)at)) != 0;

        internal VarianceSet With(VarianceSet other) => new((byte)(this.Bits | other.Bits));

        internal VarianceSet Composed(OriginVariance outer)
        {
            var composed = default(VarianceSet);
            foreach (var at in (ReadOnlySpan<OriginVariance>)[OriginVariance.Covariant, OriginVariance.Contravariant, OriginVariance.Invariant])
            {
                composed = this.Has(at) ? composed.With(Of(ComposeVariance(outer, at))) : composed;
            }

            return composed;
        }
    }

    // SPEC 15.8.2, 15.3.6 (PLAN G2772): the bounds a region of the body has in its graph: an upper bound; a source, an upper bound whose chain
    // reaches a fixed or finite Origin (LocalRegionSources: a source's fit and a well-formedness relation alike, until PLAN G2769 tells them
    // apart; one that reaches only regions without a source, such as a call's, gives none), or what a nested body supplies (SuppliedEnds); a lower
    // bound whose chain leads to a fixed or finite Origin or to a meet (LowersLead). PublishedResult's per-call table reads them for the regions
    // its fixed Origin stands for.
    internal RegionBounds BoundsOf(BoundOrigin region)
        => this.Region(region) is { } graph ? new(graph.Parents.Count != 0, this.LocalRegionSources(region).Length != 0 || this.IsSupplied(region, region.Body), this.LowersLead(region)) : default;

    // A region's bounds for the per-call table (BoundsOf); With joins several regions', Meets reads whether one of `any` is a bound of a row.
    internal readonly record struct RegionBounds(bool Upper, bool Source, bool Lower)
    {
        internal RegionBounds With(RegionBounds other) => new(this.Upper || other.Upper, this.Source || other.Source, this.Lower || other.Lower);

        internal bool Meets(RegionBounds any) => (this.Upper && any.Upper) || (this.Source && any.Source) || (this.Lower && any.Lower);
    }

    // SPEC 8.15.2, 15.3.6: whether `region`'s outlives variable is another one in some Semantics case (Split), a bound of it leaves in one, or it may read its upper bounds
    // in one and its lower ones in another, so that its reading with no borrow (CandidateEntries) is not its reading in every case.
    internal bool VariesByCase(BoundOrigin region) => this.VariableOf(region) is var run && (!run.Binders.IsNone || run.Leaves || (run.Uppers && run.Lowers));

    // DEBUG (S-presence S-p1, R-2): whether `at`, a request's value of `origin` over `cases`, is the entry standing in every case of the set
    // restricted to the row's exact bits, read by rule B; true for any other row, for no value, and for a call's region, whose request proves its one value by
    // premises, not by identity (OneValueAbove).
    internal bool ExactReadHolds(BoundOrigin origin, RegionCases cases, BoundOrigin? at)
    {
        if (at is null || this.SourcesAreValue(origin) || this.Region(origin) is not { Exact: { IsNone: false } exact } row)
        {
            return true;
        }

        var (bits, s) = (cases.Beside(exact), BorrowPattern.None);
        do
        {
            if (!ReferenceEquals(this.PublishedValue(origin, row, cases.Fixed | s), at))
            {
                return false;
            }
        }
        while (!(s = s.Next(bits)).IsNone);
        return true;
    }

    // SPEC 15.3.6, 15.6.5 (RS-7f c2, B's N1): whether the body's own bounds relate the published row `row`'s region and its value both ways in
    // the case `k`: one entry stands there (In), and from its Condition up (no Absent). R-7 writes no pair there in the region's own body (AddRegionPairs).
    private static bool StatedByRow(ReadOnlySpan<RegionEntry> row, BorrowPattern k)
    {
        RegionEntry? one = null;
        foreach (var entry in row)
        {
            if (entry.Cases.In(k))
            {
                if (one is not null)
                {
                    return false;
                }

                one = entry;
            }
        }

        return one is { Cases.Absent.IsNone: true };
    }

    // Whether `origin` is a region slot of a region owner's Type (LocalRegionSlot), a local input among them, not a call's open region: the one test of the owner
    // role (FixDeclaredRegions, MarkMerged, MergedElsewhere) and of the candidate role (OwnVarRegion, CandidateRegion, LocalRegions.Types' Resolve, OuterRegion).
    private static bool SlotRegion(BoundOrigin origin)
        => origin is { Kind: OriginKind.Inference, Open: false, Binder: { } binder, Slot: < 0 } && IsRegionOwner(binder);

    // SPEC 15.3.6, 15.4.4: whether the recorded relations of `body` are followed through `origin`, as LocalRegionSources follows them: a
    // region of the body (RegionIn), a raw anchor of it (15.6.5: an inner node of a chain; PLAN G1997), or an Origin that a
    // local's annotation or initializer omitted, an alias of the bounds that solved it (ResolveInitializerOrigins), which a relation formed
    // before its solution names.
    private static bool FollowedIn(BoundOrigin origin, ExecutableBody body) => FollowedKind(origin) && !EnclosingAtom(origin, body);

    // The kinds whose recorded relations are followed (FollowedIn) and whose readers may read them by their sources (RegionTable.Binders'
    // RowBinders; M's rs-6b ruling 7): a region (Inference) or a raw anchor. A meet is read as its operands, any other Origin as itself.
    private static bool FollowedKind(BoundOrigin origin) => origin.Kind is OriginKind.Inference or OriginKind.Anchor;

    // Whether `origin` is of a followed kind, or a meet that holds one.
    private static bool NamesFollowed(BoundOrigin origin)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (NamesFollowed(origin.Operands[i]))
            {
                return true;
            }
        }

        return FollowedKind(origin);
    }

    // SPEC 15.8.2: whether `origin` is a raw anchor that `body` formed, a source that gives no bound ("a raw Borrow gives the published Origin
    // no bound and is not judged against it"): SourcesAbove's test of what it keeps.
    private static bool RawFormedIn(BoundOrigin origin, ExecutableBody body) => origin.Kind == OriginKind.Anchor && FormedIn(origin, body);

    // SPEC 15.8.2: the entries of `into` from `start` as every reader gets them: none that is a raw anchor of `body` beside one that is not, and where raw
    // anchors are all, the first under each Condition (SourcesAbove).
    private static void KeepBounds(List<RegionEntry> into, int start, ExecutableBody body)
    {
        var rawAlone = true;
        for (var i = start; i < into.Count && rawAlone; i++)
        {
            rawAlone = RawFormedIn(into[i].Origin, body);
        }

        var kept = start;
        for (var i = start; i < into.Count; i++)
        {
            if (rawAlone ? !StandsUnder(into, start, kept, into[i]) : !RawFormedIn(into[i].Origin, body))
            {
                into[kept++] = into[i];
            }
        }

        into.RemoveRange(kept, into.Count - kept);

        // Whether a kept raw Borrow already stands in the cases of `entry`.
        static bool StandsUnder(List<RegionEntry> entries, int start, int kept, RegionEntry entry)
        {
            for (var k = start; k < kept; k++)
            {
                if (entries[k].Cases == entry.Cases)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6, 15.4.4: whether a region variable takes RegionValue's `var` path, its candidate over all its recorded bounds, rather than
    // FixDeclaredRegions' `let` one: a reassignable region owner's region (O-422 (a)), and a local input (BoundOrigin.IsLocalInput).
    private static bool VarRegion(BoundOrigin origin) => origin.IsLocalInput || IsMutableDeclaration(origin.Binder!);

    // SPEC 15.3.6, 15.4.4, 8.15.2: whether `region`, a row, publishes a value that differs by Semantics case: entries, none of which stands in
    // every case (LocalRegion.Value null). Its own body reads it at each case (LocalRegion.ByCase, ReadValueIn, EntryIn, OrderedByBody, the
    // publication's valuesByCase); a nested body reads it per case by R-7's pairs at its interning (AddRegionPairs; RS-7f c2, PLAN G2760).
    private static bool CasedValue([NotNullWhen(true)] LocalRegion? region) => region is { Published.IsEmpty: false, Value: null };

    // SPEC 15.4.4: whether `region`, the row of `origin`, publishes a value that `body` reads in its place (ReadsAsValue). The one test of
    // ValueRow and ReadValueIn.
    private static bool PublishedValueIn(BoundOrigin origin, [NotNullWhen(true)] LocalRegion? region, Koto? body)
        => region is { Published.IsEmpty: false } && ReadsAsValue(origin, region, body);

    // SPEC 15.4.4, 15.1.6: whether `use` lies in the declaration of `owner`, a region owner: in its declaring part, or in an assignment that counts as its
    // initializer (Initializes). The one test that tells a region's declaration from its uses.
    private static bool DeclaredAt(Koto use, Koto owner) => DeclaringPart(owner) is { } part && (IsWithin(use, part) || Initializes(use, owner));

    // SPEC 15.4.4 ("the assignments that initialize it count as its initializer"): whether `use` is, or lies in, an assignment to `owner`, a `let` local
    // without an initializer.
    private static bool Initializes(Koto? use, Koto owner)
    {
        for (var node = owner is VariableKoto { VariableKind: VariableKind.Let, InitializerKoto: null } ? use : null; node is not null && !ReferenceEquals(node, owner.Parent); node = node.Parent)
        {
            if (ReferenceEquals(AssignedLocal(node)?.Declaration, owner))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.5 ("in its own body it is read as that candidate, ... and in a nested body it is a fixed Origin equal to that candidate"),
    // 15.8.2: whether `body` reads `region`, the row of `origin`, as the value its declaration fixes or waits to publish, not as the region:
    // the region's own body, or a body inside the declaration of the region's owner (DeclaredAt: a local's initializer), whose rows
    // over the owner's Origins are the declaration's bounds, which formed the value (PLAN G2269). The one test of PublishedValueIn and
    // WaitingValueImage. Replaced by the whole `let` sentence for every nested body (PLAN G2397's second form), where the declaring-part
    // test goes; G2269's rows stop needing it once they are judged in the declaring body (SPEC 15.8.2's split; PLAN G2269's owner).
    private static bool ReadsAsValue(BoundOrigin origin, LocalRegion region, Koto? body)
        => ReferenceEquals(region.Body, body) || (body is not null && origin.Binder is { } owner && DeclaredAt(body, owner));

    // SPEC 15.3.6, 15.4.4: whether `origin`, whose row is `region`, has a candidate for its value, which a request reads in each Semantics
    // case (RegionValue's pass): a region variable on the `var` path that publishes no value. Any other Origin's value is fixed: a published
    // value, or none. ReadsVarPath's first test, and the one test of ValueIn's Cased, CaseEnds (which asks the role alone: RegionValue's own
    // arms then answer a region with no answer yet) and the reading-cycle partition's body-time nodes (CycleNode).
    private static bool CandidateRegion(BoundOrigin origin, [NotNullWhen(true)] LocalRegion? region)
        => SlotRegion(origin) && VarRegion(origin) && region is { Published.IsEmpty: true };

    // SPEC 15.3.6: whether a candidate read at a position of variance `at` is the strongest lower bound rather than the meet of the upper
    // bounds: at a contravariant position, and at an invariant one or at none without an upper bound (`bounded` false); a covariant one
    // reads only the meet. The one reading of which bounds the table takes (CaseLowers).
    private static bool ReadsLowerBounds(OriginVariance at, bool bounded) => at == OriginVariance.Contravariant || (at != OriginVariance.Covariant && !bounded);

    // The innermost function whose body holds `node`: a nested function's signature and body are its own, an anonymous function's body alone.
    // Its header and captures are the evaluating body's (Binding.ExecutableBodies.cs), and its written result is a Type of that body (SPEC
    // 15.3.4; PLAN G2309), so a relation over a `let` region named there is judged on its value, as one of a Function Type written there. Which
    // body reads the name is another question (ReadingBody).
    private static Koto? BodyOwner(Koto node)
    {
        for (var (child, current) = (node, node.Parent); current is not null; (child, current) = (current, current.Parent))
        {
            if (current is FunctionKoto function && (!function.IsAnonymous || ReferenceEquals(child, function.Body) || ReferenceEquals(child, function.ExpressionBody)))
            {
                return current;
            }
        }

        return null;
    }

    // SPEC 15.6.5 ("in any other nested body, as where a nested signature names a region"): the innermost function whose signature or body holds
    // `name`, whose body reads the region the name selects: for a literal's own header the literal, though the body around it judges the
    // header's relations (BodyOwner).
    private static Koto? ReadingBody(Koto name)
    {
        for (var current = name.Parent; current is not null; current = current.Parent)
        {
            if (current is FunctionKoto)
            {
                return current;
            }
        }

        return null;
    }

    // An Origin of atoms of the frozen library table only: such an atom, or a meet of such (contract C's library-only key).
    private static bool LibraryOnly(BoundOrigin origin)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return origin.Binder?.SyntaxOwner is { Frozen: true };
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!LibraryOnly(origin.Operands[i]))
            {
                return false;
            }
        }

        return true;
    }

    // Whether an entry of `entries` is `region` or a meet naming it.
    private static bool Names(ReadOnlySpan<RegionEntry> entries, BoundOrigin region)
    {
        foreach (var entry in entries)
        {
            if (ReferenceEquals(entry.Origin, region) || entry.Origin.Operands.Contains(region))
            {
                return true;
            }
        }

        return false;
    }

    // Contract C (PLAN G949 S1-1, s11-design 4.1): a row of the layer's part is frozen (FrozenRegion, FreezeLocalRegions; a program row
    // never is), so a new parent or solution on it, which the region graph's two mutations would write, is the internal-invariant form.
    // An identical re-record writes nothing and is not refused.
    private static void EnsureWritable(LocalRegion? region)
    {
        if (region is { Version: FrozenRegion })
        {
            throw new InvalidOperationException("A pass wrote a frozen library region (InternalInvariant; PLAN G949 S1-1).");
        }
    }

    // R1 (t4d-j3; SPEC 8.1.2, 15.3.1): records `entry` among a row's entries, which keep per Origin the largest sets of cases,
    // pairwise incomparable. A stored entry of its Origin within it makes it redundant, and nothing is written. Otherwise the first stored one it
    // lies within takes its cases in place (its index and evidence kept, so the walks' order and LocalRegionSourceUse's evidence are
    // dev's, save where the new one alone is an argument's own statement, RegionBound.Formed), the others it lies within are removed (equal entries keep one), and with none it is added. A replacement or a removal is a
    // write like an add: EnsureWritable precedes it, and the caller moves the graph's version when it wrote. A Closure's own entries
    // (ClosureDef.Carried, `region` null) are no row of the graph.
    private static bool MergeEntry<TEntry>(LocalRegion? region, List<TEntry> entries, TEntry entry)
        where TEntry : struct, IRegionEntry<TEntry>
    {
        var at = -1;
        for (var i = 0; i < entries.Count; i++)
        {
            if (!ReferenceEquals(entries[i].Origin, entry.Origin) || !ReferenceEquals(entries[i].Beside, entry.Beside))
            {
                continue;
            }

            if (entry.Cases.Within(entries[i].Cases) && (entry.Own || !entries[i].Own) && (entries[i].Formed || !entry.Formed) && (entries[i].Equal || !entry.Equal))
            {
                return false; // Present wherever the new one is; stored entries are incomparable, so none before it was replaced.
            }

            if (entries[i].Cases.Within(entry.Cases) && (entries[i].Own || !entry.Own) && (entry.Formed || !entries[i].Formed) && (entry.Equal || !entries[i].Equal))
            {
                EnsureWritable(region);
                if (at < 0)
                {
                    at = i;
                    entries[i] = entries[i].InCasesOf(entry);
                }
                else
                {
                    entries.RemoveAt(i--);
                }
            }
        }

        if (at < 0)
        {
            EnsureWritable(region);
            entries.Add(entry);
        }

        return true;
    }

    // SPEC 8.15.2: the binders by which some of `entries` leaves in a larger case (RegionCases.Absent).
    private static BorrowPattern Leaving(ReadOnlySpan<RegionEntry> entries)
    {
        var leaving = BorrowPattern.None;
        foreach (var entry in entries)
        {
            leaving |= entry.Cases.Absent;
        }

        return leaving;
    }

    // A walk's own range of `into`, from `start`, without the entries that it replaced (no Origin), in their order: the reads of one list nest, so an
    // enclosing walk's entries stay as they are.
    private static void DropReplaced(List<RegionEntry> into, int start)
    {
        var kept = start;
        for (var i = start; i < into.Count; i++)
        {
            if (into[i].Origin is not null)
            {
                into[kept++] = into[i];
            }
        }

        into.RemoveRange(kept, into.Count - kept);
    }

    // SPEC 15.3.6: whether `row` has a form an own relation has: a borrow layer's own well-formedness or a one-way Origin condition that a declared Type
    // publishes. Which local's own relation it is, its ends decide (OwnRelation).
    private static bool OwnRelationForm(in BindingObligation row) => !row.Equality && (row.WellFormed || row.Clause is not null);

    // SPEC 15.8.2: whether a Type or a clause of the body only states `row`'s relation, which is then no source (RecordSupply); an equality makes its ends one.
    private static bool OnlyStated(in BindingObligation row) => row.Stated && !row.Equality;

    // SPEC 15.3.6, 15.6.5 (M's 12-21 14:17 ruling on RS-7f c2: design-r4's "Rule B at None read as the value in every case" row): the meet of
    // `origin`'s value in each case of its binders (RegionTable.Binders, in turn), each case read alone by the one per-case reader (At over
    // Exact(k, All)). The region outlives it in every case, so it is `static` exactly where every case's value is; null where a case has
    // no value. StaticEnd's read.
    private BoundOrigin? EveryCaseMeet(BoundOrigin origin)
    {
        var (binders, k, meet) = (this.Table.Binders(origin), BorrowPattern.None, (BoundOrigin?)null);
        do
        {
            if (this.Table.At(origin, RegionCases.Exact(k, BorrowPattern.All)) is not { } value)
            {
                return null;
            }

            meet = meet is null ? value : this.Meet(meet, value);
        }
        while (!(k = k.Next(binders)).IsNone);

        return meet;
    }

    // SPEC 15.3.6, 8.15.2 (RS-7f c2, R-2): whether `origin`, read through `body`'s published rows as `read` in the least case of `cases` (RegionValueIn),
    // reads that one Origin in every case of `cases`, whose least is the case `least`: at the last of them, and at each case between them on the bits the rows'
    // entries differ by (EntryConditions), so a middle case of an exact row is asked as well as its top.
    private bool ReadsOneAbove(BoundOrigin origin, Koto? body, BoundOrigin read, RegionCases cases)
    {
        var (least, free) = (cases.Fixed, cases.Beside(BorrowPattern.All));
        var bits = this.EntryConditions(origin, body) & free;
        if (!bits.WithinCaseBound || !ReferenceEquals(read, this.RegionValueIn(origin, body, least | BorrowPattern.None.Before(free))))
        {
            return false; // a Condition without a number (PairBinder.Bit All) is present in no case
        }

        for (var s = BorrowPattern.None.Next(bits); !s.IsNone; s = s.Next(bits))
        {
            if (!ReferenceEquals(read, this.RegionValueIn(origin, body, least | s)))
            {
                return false;
            }
        }

        return true;
    }

    // Whether the own body of `origin` reads it as its value in each Semantics case: a region fixed at its call, or a `let` one whose value differs by case (LocalRegion.ByCase).
    private bool ReadByCase(BoundOrigin origin, ExecutableBody body) => this.FixedAtCall(origin) || (this.Region(origin) is { ByCase: true } && !EnclosingAtom(origin, body));

    // SPEC 15.3.6, 15.4.4 (RS-4b R3): whether the value of `origin`, whose row is `region`, is read by RegionValue's `var` path, its candidate
    // over all its recorded bounds: a CandidateRegion, not a row of the call-fixed column (SourcesAreValue: its value is its call's sources;
    // such a row is never a CandidateRegion today, so the test states RegionValue's arm order), with an answer (NoAnswerYet: RS-4b R3's
    // located Binding-time limit). The one test of that path's readers: RegionValue's gate (its arms apart), the floor fill (CandidateEntries),
    // PathRegions, ReadEnds, the case-set harvests (RegionValue's, and ReadsSetAt's: EndCaseSets', FloorOf's), RowBinders and the exclusion's
    // check (LeavesOut).
    private bool ReadsVarPath(BoundOrigin origin, [NotNullWhen(true)] LocalRegion? region)
        => !this.SourcesAreValue(origin) && CandidateRegion(origin, region) && !this.NoAnswerYet(origin);

    // SPEC 15.3.4: the function whose body owns `origin`, a local region (BoundOrigin.Body, the body that formed it), named as BodyOwner and a
    // scope's Function name a body: its definition where that is a function, else the function enclosing it (an accessor's body, a Property's
    // initializer), a module's generated function for its top-level statements.
    private Koto? RegionBody(BoundOrigin origin) => this.BodyFunction(origin.Body);

    // The function that owns the body `body`, as RegionBody and BodyOwner name it; null for no body.
    private Koto? BodyFunction(ExecutableBody body) => this.BodyRoot(body) is { } root ? root as FunctionKoto ?? BodyOwner(root) : null;

    // Whether `origin` is a `var` region of `body` (a region variable on the `var` path; O-422 (a)).
    private bool OwnVarRegion(BoundOrigin origin, Koto? body)
        => SlotRegion(origin) && VarRegion(origin) && ReferenceEquals(this.RegionBody(origin), body);

    // Whether `origin` is a region of `body` fixed at its call (FixedAtCall), which that body reads as its value in each case, as its oracle
    // does (UniversalRelations.OwnFixed).
    private bool OwnCallRegion(BoundOrigin origin, Koto? body) => this.FixedAtCall(origin) && ReferenceEquals(this.RegionBody(origin), body);

    // The outlives variable of `region` (OutlivesCycles), in a run of its own.
    private OutlivesVariable VariableOf(BoundOrigin region)
    {
        var (members, variables, at) = this.BeginOutlivesRun();
        this.OutlivesCycles(region, this.RegionBody(region));
        var run = this.outlivesVariables[this.regionVariables[region]];
        this.EndOutlivesRun(members, variables, at);
        return run;
    }

    // Whether `a` and `b`, two weakest cases' values over fixed atoms (PositionValue), are one Origin in the case whose borrows are
    // `borrows`, from that case's premises as the binder of `region`, in its own body, sees them (SPEC 15.3.6's solver, 15.6.5).
    private bool SameIn(BoundOrigin a, BoundOrigin b, BoundOrigin region, BorrowPattern borrows)
        => this.ProvesOriginOutlives(a, b, region.Binder!, region.Body, new(borrows)) && this.ProvesOriginOutlives(b, a, region.Binder!, region.Body, new(borrows));

    // Whether a value PositionValue would compare is not over fixed atoms (DECISIONS R7-M251): it holds a region or a pending atom
    // (HasLocalRegion: outside a comparison the solver reads no region bound), or an Unbound atom resting on a failure (Rests: a check over it is
    // that failure's dependent, SPEC 23.1.2). Such a comparison is not shown, so the position is the limit unless the value itself rests.
    private bool Unresolved(BoundOrigin value) => HasLocalRegion(value) || this.Rests(value);

    // Whether `a` and `b` are one Origin in the case whose borrows are `borrows`: identity, else SameIn over fixed atoms, null where either
    // is not over fixed atoms (Unresolved). PositionValue's comparison of two weakest values, and LocalRegions.Types' OneOrigin's of a
    // key's image with a group's exact value (DECISIONS R7-M276).
    private bool? SameAt(BoundOrigin a, BoundOrigin b, BoundOrigin region, BorrowPattern borrows)
        => ReferenceEquals(a, b) ? true : this.Unresolved(a) || this.Unresolved(b) ? null : this.SameIn(a, b, region, borrows);

    // RecordCarriedWithin's value as a carrying body reads it in each of `cases`, those of its entry; null where it names an anchor.
    private BoundOrigin? CarriedRead(BoundOrigin value, RegionCases cases)
    {
        if (value.Kind == OriginKind.Anchor)
        {
            return null;
        }

        if (value.Kind == OriginKind.Intersection)
        {
            var image = new CarriedReadImage(this, cases);
            var meet = this.MeetImage(value, ref image, out var none);
            return none ? null : meet;
        }

        return this.FixedAtCall(value) && this.EveryValue(value, cases) is { } called && !ReferenceEquals(called, value) &&
            this.CarriedRead(called, cases) is { } turn && !ReferenceEquals(turn, called) ? turn : value;
    }

    private readonly struct CarriedReadImage(Binding binding, RegionCases cases) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom) => binding.CarriedRead(atom, cases);
    }

    // SPEC 15.3.6: an operand without a value in the read case stays that region in the meet, as the bound was recorded.
    private readonly struct ValueAtImage(Binding binding, RegionCases cases, OriginVariance at, ExecutableBody body) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom) => binding.ValueAt(atom, cases, at, body) ?? atom;
    }

    private readonly struct SourcesImage(Binding binding, BorrowPattern borrows, ExecutableBody body) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom) => RegionIn(atom, body) || RawFormedIn(atom, body) ? binding.SourcesInCase(atom, borrows, body) ?? atom : atom;
    }

    // PositionValue's ValueIn of a part: a region part's value (ValueAt over `cases`; case-free where that is null: its floor at no borrow,
    // FloorEnd), and at a contravariant or invariant position where it has none, "whatever its row" (SPEC 15.8.2), or that value stands (EachStands: a
    // `let` region without a candidate, as itself, or a region solved from its lower bounds with such a candidate; an Origin of the body alone that no
    // position can name) what leads to the part (PresentLeads; DECISIONS R7-M489, R7-M605), never to its candidate, which bounds the part from below, or
    // at a place that holds a value (`held`) its sources (HeldValue); null where nothing does, and where raw Borrows
    // under a recorded bound are all that stands there, the located limit (RawUnderBound, until PLAN G2769); a fixed part itself, `static` where the
    // body's view does not class it in a case (the meet's unit, DECISIONS R7-M265).
    private readonly struct PartValueImage(Binding binding, ExecutableBody body, RegionCases? cases, OriginVariance at, bool held) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom)
        {
            if (!RegionIn(atom, body))
            {
                return cases is null || binding.ClassedIn(atom, body) ? atom : BoundOrigin.Static;
            }

            var value = cases is { } set ? binding.ValueAt(atom, set, at, body)
                : binding.FixedWithNoEntry(atom) ? atom : binding.FloorEnd(atom, BorrowPattern.None).Value;
            var least = cases?.Fixed ?? BorrowPattern.All;
            if (value is null && held)
            {
                return binding.HeldValue(atom, cases?.Fixed, body);
            }

            if (value is null ? at is not (OriginVariance.Contravariant or OriginVariance.Invariant) : !binding.EachStands(value, body, cases?.Fixed))
            {
                return value;
            }

            var sources = binding.PresentLeads(atom, cases?.Fixed, body);
            if (sources is null || !binding.EachStands(sources, body, least))
            {
                return sources;
            }

            // Temporary, removed by PLAN G2769 (the standing read's contract at a contravariant or invariant position): raw Borrows alone, one under a
            // recorded bound (RawUnderBound), are the located limit, never "a value in no case" (`o1024/p/c1r`).
            if (cases is not null && binding.RawUnderBound(sources, body))
            {
                binding.limitedRead ??= atom;
            }

            return null;
        }
    }

    // SPEC 15.3.6, 8.15.2 (DECISIONS R7-M265; PLAN G1801 (11)): `origin` in the least case of its caller's request `cases` (Fixed; PositionValue's
    // weakest case over its up-set), each region of `body` it names read in turn there (SPEC 15.3.6: a bound that is another variable
    // is that variable, whose own candidate is read in turn; 8.15.2: in that case's analysis) as a position of variance `at` (contravariant
    // or invariant) reads it: a region variable as its RegionValue there where it is one Origin at both of the request's ends, or, at a
    // contravariant position, whose argument outlives the region, as `Every` where the request has no case above this one; a value with no
    // such end sets limitedRead, the located limit (with a case above, `Every` can ask more of an argument than one case does, and that
    // case's own premise answers it: lopub-prem-v), and so does a region that reads its lower bounds and has a value in some case above
    // alone. A row reading its upper bounds, of the call-fixed column too, is read at its `every` (for a column row its sources' meet in
    // the least case), each value read so again; a `let` region with no candidate is itself, which counts as reached (15.3.6;
    // never read by its sources, 15.4.4, PLAN G2191; PLAN G2601), and so is any other Origin (a region's value names only Origins of the body's frame, ClassedIn's contract, so no atom is
    // mapped here: PositionValue's ValueIn reads a meet operand the view does not class); null where a region has no value there; as an
    // operand of a meet it stays that region (ValueAtImage), and the meet has a value where it reaches anything (ReachesAny). A value
    // names no other region whose value names it back, at any case, and no self value is read, so the reads end. LongerRead reads a region
    // fixed in the body at its longer end, as a contravariant position does.
    private BoundOrigin? ValueAt(BoundOrigin origin, RegionCases cases, OriginVariance at, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new ValueAtImage(this, cases, at, body);
            var value = this.MeetImage(origin, ref image, out _);
            return this.ReachesAny(value, body, cases.Fixed) ? value : null;
        }

        if (!RegionIn(origin, body) || this.FixedWithNoCandidate(origin, cases.Fixed))
        {
            return origin;
        }

        // The caller's request (rs-6g ruling 03:0x: its contract's case set): PositionValue's equality read the case's up-set, LongerRead
        // the case alone; `top`: no case above this one in the up-set (no number left to take beside it), also for a one-case request, where it
        // is conservative: more limitedRead, a precision loss, never an over-read (rs-6g ruling 08:5x item 5). A row reading its upper
        // bounds is read at its `every`, its value in the least case, which a larger case only shortens: its floor over the request is
        // proven once, against the value that reads it (PositionValue's Weakest, OneValueAbove; rs-6g ruling 13:5x), so a column row's
        // self value (unfloored against its own value) is not read here; a lower row's At is its floor there already (E3). A row with a value of its own in
        // each case (Exact) has none for the request and is read in the least case alone, which PositionValue compares with each larger one (PublishedAbove).
        var top = cases.Fixed.Beside(this.PairMask(origin)).IsNone;
        var table = this.Table;
        var (one, every, lowers) = table.Request(origin, this.Region(origin) is { Exact: { IsNone: false } exact } ? cases.And(RegionCases.Exact(cases.Fixed, exact)) : cases);
        var read = !lowers || ReferenceEquals(one, every) || (at == OriginVariance.Contravariant && top) ? every : null;
        this.limitedRead ??= (one is null ? lowers && !top && table.At(origin, new(BorrowPattern.All)) is not null : read is null) ? origin : null;
        return read is null ? null : this.ValueAt(read, cases, at, body);
    }

    // SPEC 15.3.6: whether `value`, a meet's operands each read in turn (ValueAt), reaches anything: an operand that no reader reads in turn
    // (RegionInTurn), an Origin outside `body` or a `let` region without a candidate in the case whose borrows are `borrows`, which counts as reached.
    private bool ReachesAny(BoundOrigin value, ExecutableBody body, BorrowPattern borrows)
    {
        for (var i = 0; i < Math.Max(value.Operands.Count, 1); i++)
        {
            if (this.RegionInTurn(value.Kind == OriginKind.Intersection ? value.Operands[i] : value, body, borrows) is null)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.8.2, 15.3.6, 8.15.2 (the owner's O-726 (A); DECISIONS R7-M303, R7-M527; PLAN G2722): the Origin that a covariant position whose weakest case has
    // the borrows `borrows` publishes for `region`, a region of `body` of any kind: the meet of every source above it (SourcesAbove), in whatever
    // case each stands, so one that the region outlives in every case from that one on; a region that reads its lower bounds there is its value in
    // the request. Differs, the located limit (OperandAt, where the position names the region whole; an operand of a meet stays in it and is judged
    // by itself): some case has a candidate and no one Origin holds in all, or lower bounds and no candidate, where 15.8.2 does not say what is
    // published. Null with no source. Each region is read once per case (publishedRows, a row of the region table); a read made while
    // ArgumentOrigin's collection is open is not stored.
    private (BoundOrigin? Value, bool Differs) PublishedEnd(BoundOrigin region, BorrowPattern borrows, ExecutableBody body)
    {
        this.KeepTable();
        var (key, at) = ((region, borrows), this.tableAt);
        if (!this.publishedRows.TryGetValue(key, out var known))
        {
            known = this.ReadPublishedEnd(region, borrows, body);
            if (this.TableHolds() && this.tableAt == at && !this.collectingArguments)
            {
                this.publishedRows.TryAdd(key, known);
            }
        }
        else
        {
            Debug.Assert(this.Recomputes(known, (region, borrows, body), static (b, s) => b.PublishedEnd(s.region, s.borrows, s.body)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
        }

        return known;
    }

    // PublishedEnd's one reading: every source's meet, in whatever case it stands; the located limit where no one end is known (NoOneEnd, over
    // the rows that the walk requested, so each region is requested once).
    private (BoundOrigin? Value, bool Differs) ReadPublishedEnd(BoundOrigin region, BorrowPattern borrows, ExecutableBody body)
    {
        var (entries, start) = (this.valueAtoms, this.valueAtoms.Count);
        try
        {
            this.SourcesAbove(region, borrows, body, entries);
            return this.NoOneEnd(region, borrows, body) ? (null, true) : (this.EveryEntry(CollectionsMarshal.AsSpan(entries)[start..]), false);
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }
    }

    // SPEC 15.8.2, 15.3.6, 8.15.2 (the owner's O-726 (A)): whether `region`, or the region that is its whole value in turn from the case whose borrows are
    // `borrows` on, has lower bounds and no candidate there, or a candidate in another case alone: 15.8.2 does not say what a covariant position of it
    // publishes. Beside another Origin such a region gives nothing (SourcesAbove). A call's region is its sources, a `let` region with a value per case
    // (LocalRegion.Exact) is what the walk read in each (EntriesInEachCase), and relations of two cases may lead back to a region: each ends the read.
    // Each region is read by the row that its walk requested (WalkedRow), never requested again.
    private bool NoOneEnd(BoundOrigin region, BorrowPattern borrows, ExecutableBody body)
    {
        var scratch = this.RentRegionScratch();
        try
        {
            var turn = this.RegionInTurn(region, body, borrows);
            while (turn is not null && !this.SourcesAreValue(turn) && this.Region(turn) is not { Exact.IsNone: false } && scratch.Reads.Add(new(turn)))
            {
                var (value, lowers) = this.FloorEnd(turn, borrows, this.WalkedRow(turn, borrows, body));
                if (value is null)
                {
                    return this.LowerEndsAlone(turn, borrows, lowers);
                }

                turn = this.RegionInTurn(value, body, borrows);
            }

            return false;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }
    }

    // SPEC 15.8.2 (the owner's O-726 (A), O-1040 (A)): whether `region`, with no value in the case whose borrows are `borrows`, where its row reads
    // its lower bounds or not (`lowers`), has lower bounds that reach an end and no candidate there, or a candidate in another case alone. Such a
    // region is published neither from its sources nor as a per-call Origin, which 15.8.2 gives only a region "whose lower bounds reach no fixed or
    // finite Origin": whole, it is the located limit (NoOneEnd); reached above another region, it is no end of that region's walk (ReadAbove).
    private bool LowerEndsAlone(BoundOrigin region, BorrowPattern borrows, bool lowers)
        => (lowers && this.LowerEnds(region, borrows).Any) || this.Table.At(region, new(BorrowPattern.All)) is not null;

    // The request that the walk of `region` (SourcesAbove's, under no Condition) made of it in the case whose borrows are `borrows`: the
    // walk's record for the running root, the region walked first where no walk has read it.
    private (BoundOrigin? At, bool Lowers) WalkedRow(BoundOrigin region, BorrowPattern borrows, ExecutableBody body)
    {
        (RegionEntry Entry, BorrowPattern Borrows, BoundOrigin? Asked) key = (new(region), borrows, null);
        if (!this.sourcesAbove.TryGetValue(key, out var known))
        {
            var start = this.valueAtoms.Count;
            this.ReadAbove(key.Entry, borrows, null, body, this.valueAtoms);
            this.valueAtoms.RemoveRange(start, this.valueAtoms.Count - start);
            known = this.sourcesAbove[key];
        }

        Debug.Assert(known.Count >= 0, "NoOneEnd reads a closed walk's record, never one still open (InternalInvariant; rs-reader re-read N2).");
        return known.Row;
    }

    // SPEC 15.8.2: whether every source above `region` (SourcesAbove) outlives `value`, its value in the case whose borrows are `borrows`, each in
    // the cases where it stands: an invariant position is a covariant one too, and a candidate may leave out a bound that a source comes through
    // (15.3.6's exclusion). A region without a candidate that `value` names, or a raw anchor the body formed (a source that gives no bound), is read by
    // its sources, as the published position reads it (ClosureResults' AnchorSources): a candidate that is a raw anchor publishes what stands above it.
    // A region of the body left above it is its own end (EndsItself): no value is supplied there, so it is no source ("the Origin, other than the region
    // itself, of a value"). From one of a body around it values do come: the fit of what the body returns asks it to outlive what is published (r-enc-i). The relation that a bound that names it asks is the body's own (ReadsShorter).
    private bool SourcesOutlive(BoundOrigin region, BorrowPattern borrows, BoundOrigin value, ExecutableBody body)
    {
        var (entries, start) = (this.valueAtoms, this.valueAtoms.Count);
        try
        {
            var image = new SourcesImage(this, borrows, body);
            value = this.MeetImage(value, ref image, out _);
            this.SourcesAbove(region, borrows, body, entries);
            for (var i = start; i < entries.Count; i++)
            {
                if (!entries[i].Supplied && entries[i].Origin.Kind != OriginKind.Inference && !this.ProvesOriginOutlives(entries[i].Origin, value, region.Binder!, this.formingBody, new(borrows | entries[i].Cases.Fixed)))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }
    }

    // SPEC 15.8.2 (PLAN G2722, G2601): what the body's published inferred result (publishedType, whichever root of the body is resolved) asks of an argument
    // at `region`, where a contravariant or an invariant position, a captured value's included, names it, a region that is it in turn, or a meet that has it
    // as an operand: what the region itself publishes at that position (PositionValue), met, whatever its value in another case, or the region itself where
    // it has none there or the position is the located limit; null where no such position names it or the body publishes no result yet. A source of what
    // comes out (SourcesAbove), never of what an input publishes (LeadsTo; PLAN G2877). What comes in at a meet outlives the meet, not an operand, so the
    // meet's value is given to none. Collected at the first question of a root's query (argumentOrigins, the collection's scratch); a published position's
    // read made meanwhile is not stored (collectingArguments; DECISIONS R7-M524), and the finished readings of SourcesAbove made meanwhile are dropped, as
    // they read what stands above a region before every argument is known.
    private BoundOrigin? ArgumentOrigin(BoundOrigin region, ExecutableBody body)
    {
        if (this.publishedType is { } root)
        {
            this.publishedType = null;
            this.collectingArguments = true;
            var scratch = this.RentRegionScratch();
            var (named, query) = (scratch.Work, 0U);
            try
            {
                query = this.visitedParts.Begin(this.storageVersion);
                try
                {
                    Collect(root, OriginVariance.Covariant);
                }
                finally
                {
                    this.visitedParts.End(query);
                }

                for (var i = 0; i < named.Count; i++)
                {
                    var position = this.PositionOf(root, named[i]);
                    Put(named[i], position);
                    for (var meet = position.Meets; meet is not null; meet = meet.Next)
                    {
                        Put(named[i], meet.Position);
                    }
                }
            }
            finally
            {
                this.collectingArguments = false;
                foreach (var (key, read) in this.sourcesAbove)
                {
                    // A walk still open keeps its mark.
                    if (read.Count >= 0)
                    {
                        this.sourcesAbove.Remove(key);
                    }
                }

                this.ReturnRegionScratch(scratch);
            }

            void Collect(BoundType type, OriginVariance polarity)
            {
                var parts = this.PartsOf(type);
                Add(type.Origin, polarity);
                for (var i = 0; i < parts.Origins.Count; i++)
                {
                    Add(parts.Origins[i], ComposeVariance(polarity, this.OriginArgumentOccurrence(type, i).Every.At));
                }

                for (var i = 0; i < parts.Types.Count; i++)
                {
                    var at = ComposeVariance(polarity, this.PartVariance(type, i, this, null, default));
                    if (parts.Types[i].CarriesOrigin && this.FirstVisit(parts.Types[i], query, (byte)(1 << (int)at)))
                    {
                        Collect(parts.Types[i], at);
                    }
                }
            }

            void Add(BoundOrigin? origin, OriginVariance at)
            {
                for (var i = 0; origin is not null && Takes(at) && i < Math.Max(origin.Operands.Count, 1); i++)
                {
                    var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
                    if (RegionIn(atom, body) && this.argumentOrigins.TryAdd(atom, null))
                    {
                        named.Add(atom);
                    }
                }
            }

            // Gives `origin`, or each operand where it is a meet, what that region itself publishes at `position`, never the meet's value; then the same for
            // the region or the meet that the region is in turn.
            void Put(BoundOrigin origin, RegionPosition position)
            {
                for (var i = 0; Takes(position.At) && i < Math.Max(origin.Operands.Count, 1); i++)
                {
                    var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
                    if (RegionIn(atom, body))
                    {
                        var published = this.PositionValue(atom, position, body).Value ?? atom;
                        var known = this.argumentOrigins.GetValueOrDefault(atom);
                        var met = known is null ? published : this.Meet(known, published);
                        if (!ReferenceEquals(met, known))
                        {
                            this.argumentOrigins[atom] = met;
                            if (this.Table.Request(atom, new(BorrowPattern.All)).At is { } turn)
                            {
                                Put(turn, position);
                            }
                        }
                    }
                }
            }
        }

        return this.argumentOrigins.GetValueOrDefault(region);

        static bool Takes(OriginVariance at) => at is OriginVariance.Contravariant or OriginVariance.Invariant;
    }

    // SPEC 15.8.2 ("outlived by every source of the returned values"), 15.3.6 (PLAN G2722, G2601): what stands above `region`, a region or a raw
    // anchor of `body`, appended to `into` as Origins with Conditions: the one reading of a covariant position (PublishedEnd), of a region without a
    // candidate that a value compared with them names (SourcesImage) and of a raw anchor (SourcesInCase); an input reads LeadsTo.
    // It asks which Origins may come out at `region`, so which must outlive what a result publishes for
    // it; OutlivesOpenMeets asks the other end, which lower bounds the Origin that an input publishes must outlive, also a meet that gave the
    // candidate no choice: a bound that is a meet puts its region above the meet, not above one operand. Each recorded upper bound, whether it
    // took part in a candidate or not, is read through to the Origins that lead there, and each region on the way, `region` itself among them, counts by
    // what it is, whether anything comes in there or not. One that reads its lower bounds in the case (`borrows` with its entry's Condition) is its
    // candidate, as a bound that is another variable is that variable, "whose own candidate is read in turn", and each bound above it is checked against
    // that where it is recorded; but not one whose candidate stands (StandsIn, asked of that candidate, so the region is requested once), as what
    // stands above that never enters the region. A `let` region with a candidate is that candidate (15.6.5), and a pending slot is none, as the chain
    // read has them. A raw anchor the body formed is a source that gives no bound: a raw Borrow "gives the published Origin no bound and is
    // not judged against it" (15.8.2). The reading every consumer gets (KeepBounds: PublishedEnd, SourcesInCase, SourcesOutlive, AnchorSources,
    // FittedSource through the resolved Type, and LeadsTo's) names none beside another source, and where raw Borrows are all that leads there,
    // for each Condition they are reached under the first the walk meets, which ClosureResults publishes as the call's own region
    // (R7-M307) as it would each of them: in every case a raw Borrow stands in the reading where one of them does, so a reader that keeps the case's
    // entries alone (SourcesInCase's PresentMeet) reads one where the whole reading would. The cached walk (ReadAbove) keeps them all, so a walk that
    // meets a region whose sources are raw Borrows alone reaches a source. So no reader walks each anchor again (round 3: the anchors that the reading
    // kept were each walked again by AnchorSources, n^2/2 steps for a chain of n anchors).
    // A region whose own reading reaches no source, a raw anchor among them, and whose lower bounds reach no end (LowerEndsAlone; one that has them
    // has no source and is no per-call Origin either, so it gives nothing) is its own end, itself, its per-call Origin, beside what an argument brings
    // there (never its source): 15.8.2 publishes a region at a position of the result that has no source, "alone or as an
    // operand of a meet", as one per-call Origin, which ClosureResults' AdmissibleSources gives a region of the body still named. The walk decides it
    // once, after its own reading, and a walk that meets such a region keeps it where that reading names it (EndsItself). An anchor's walk decides none:
    // a region above an anchor is what stands above it, and one that leads nothing gives nothing (15.6.5, 15.8.2; `l9-one-v`, `l9-cyc-v`).
    // What stands above a raw anchor is, wherever the walk starts, the anchor's own walk: the bounds that lead there as recorded, no candidate due on
    // the way. That is dev's AnchorSources reading ("the meet of the sources that the body's relations put above it"), one reading of an anchor for
    // every walk that meets it, interim until PLAN G2168 ends the walk at the anchor; 15.6.5 ("constrains it but takes no part in its candidate")
    // gives the anchor itself no candidate and says nothing of a region above it. An anchor's walk reads its way in place and starts no other walk but
    // through ArgumentOrigin's first question, the one way a walk meets an anchor whose own walk is open: it reads it in place, as a region in a cycle,
    // so the regions above it with their candidates (no program of the review's 60 reaches it; PLAN G2722 keeps it open).
    // Beside either stands what a region publishes where the Closure takes an argument (ArgumentOrigin): an argument that outlives that comes out below it,
    // and no bound of the body says so. The walk notes it (Brought), a region without a value too (ReachedSources), and goes no further, so that LeadsTo
    // reads the same walk without it; here each region that it names is read after the walk, by its own reading, so a ring of regions without a source, which
    // are one variable (15.3.6), is one per-call Origin whichever way it is reached. Each entry read through a region joins that region's cases to its own
    // (R7-M507, as ReadEntries joins them), so a reader of its presence in a case (EntryIn) reads both; so does what an argument brings.
    // Each region is read once per root, `borrows`, joined cases (sourcesAbove): a walk that does not start at a raw anchor takes the reading of
    // each region on its way whole, as that region's own walk is the rest of its walk, and reads in its place only one being read, so relations that
    // lead back to a region end (the Front's review B1: a chain of n regions read n times each was cubic).
    private void SourcesAbove(BoundOrigin region, BorrowPattern borrows, ExecutableBody body, List<RegionEntry> into)
    {
        var (start, scratch) = (into.Count, this.RentRegionScratch());
        this.ReadAbove(new(region), borrows, null, body, into);
        try
        {
            for (var i = start; i < into.Count; i++)
            {
                var entry = into[i];
                if (!entry.Brought)
                {
                    continue;
                }

                into[i] = default;
                var own = entry with { Brought = false };
                if (!scratch.Reads.Add(own))
                {
                    continue;
                }

                if (own.Origin.Kind == OriginKind.Intersection)
                {
                    for (var k = 0; k < own.Origin.Operands.Count; k++)
                    {
                        into.Add(entry with { Origin = own.Origin.Operands[k] });
                    }
                }
                else if (FollowedIn(own.Origin, body))
                {
                    this.ReadAbove(own, borrows, null, body, into);
                }
                else
                {
                    into[i] = own;
                }
            }
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        DropReplaced(into, start);
        KeepBounds(into, start, body);
    }

    // SPEC 15.8.2 ("the fixed Origins that lead to it: each fixed Origin, other than one of the inferred result"; PLAN G2877): what leads to `region`, which
    // an input of the published result names, through the body's relations alone: SourcesAbove's walk without what an argument brings or a nested body
    // supplies (15.6.5: its relation gives the region no bound), sources of what comes out, never Origins that lead to an input.
    // The one reading of an input's region that stands (PartValueImage, OneValueAbove). A row that only checks (BindingObligation.OnlyChecks) is left out with a nested body's: what is read here
    // is what a caller must outlive at that input, the meet of these Origins, so without one the caller is asked for more, never for less.
    private void LeadsTo(BoundOrigin region, BorrowPattern borrows, ExecutableBody body, List<RegionEntry> into)
    {
        var start = into.Count;
        this.ReadAbove(new(region), borrows, null, body, into);
        var kept = start;
        for (var i = start; i < into.Count; i++)
        {
            if (!into[i].Brought && !into[i].Supplied)
            {
                into[kept++] = into[i];
            }
        }

        into.RemoveRange(kept, into.Count - kept);
        KeepBounds(into, start, body);
    }

    // The walk from `from` that SourcesAbove and LeadsTo read, its reading cached for the running root (sourcesAbove): a raw anchor the body formed
    // stays in it, a source that gives no bound, so a walk that meets it through another region's reading reaches a source there. What an argument
    // brings to a region on the way is noted, never followed (Brought): SourcesAbove reads it.
    // SPEC 15.8.2: what a nested body supplies at a region on the way, or at a meet that names it (RecordSupply), is a source of it beside its bounds. "A
    // region among these sources, alone or in a meet, brings its own sources in turn, also where it is read as its candidate, so a value supplied at one
    // region is supplied at each region and each meet that takes a value from it, whichever body stores it there": a region of the nested body is read as
    // the body's own are, complete by now, but it is no end, and an Origin that `body` does not name (a per-call one of the nested body, 15.3.4) is none
    // either (Pass). `asked`, a supply that this walk is asked for (SuppliedEnds; "one supplied at a meet that meet"): it takes no step into a meet where
    // `asked` outlives what stands beside the region; null in the walk that a published value is read from.
    private void ReadAbove(RegionEntry from, BorrowPattern borrows, BoundOrigin? asked, ExecutableBody body, List<RegionEntry> into)
    {
        if (this.sourcesAbove.TryGetValue((from, borrows, asked), out var known) && known.Count >= 0)
        {
            into.AddRange(CollectionsMarshal.AsSpan(this.sourceReadings).Slice(known.Start, known.Count));
            return;
        }

        this.sourcesAbove[(from, borrows, asked)] = (0, -1, default);
        var start = into.Count;
        into.Add(from);
        var scratch = this.RentRegionScratch();
        try
        {
            var read = scratch.Reads; // the regions read by joined cases
            var fromRow = default((BoundOrigin? At, bool Lowers)); // the request of `from` itself (NoOneEnd's row)
            for (var i = start; i < into.Count; i++)
            {
                var entry = into[i];
                var at = into.Count;
                if (entry.Brought)
                {
                    continue; // a nested reading's, kept as it is
                }

                if (entry.Origin.Kind == OriginKind.Intersection)
                {
                    into[i] = default;
                    for (var k = 0; k < entry.Origin.Operands.Count; k++)
                    {
                        into.Add(entry with { Origin = entry.Origin.Operands[k] });
                    }
                }
                else if (FollowedIn(entry.Origin, body))
                {
                    var named = this.ClassedIn(entry.Origin, body); // else a nested body's, read as the body's own are, but no end
                    var own = named && !entry.Relayed;
                    into[i] = !own || (entry.Origin.Kind == OriginKind.Inference && !this.EndsItself(entry, borrows, asked)) ? default : entry;
                    if (!read.Add(entry))
                    {
                        continue;
                    }

                    if (from.Origin.Kind != OriginKind.Anchor && !(this.sourcesAbove.TryGetValue((entry, borrows, asked), out var open) && open.Count < 0))
                    {
                        this.ReadAbove(entry, borrows, asked, body, into); // its Conditions joined, its ends read
                        into[i] = !own || (entry.Origin.Kind == OriginKind.Inference && !this.EndsItself(entry, borrows, asked)) ? default : entry;
                        var fresh = at; // each once, as a region met twice on the way is read once
                        for (var k = at; k < into.Count; k++)
                        {
                            if (read.Add(into[k]))
                            {
                                into[fresh++] = into[k];
                            }
                        }

                        into.RemoveRange(fresh, into.Count - fresh);
                        continue;
                    }

                    var cases = new RegionCases(borrows | entry.Cases.Fixed);
                    var brought = this.ArgumentOrigin(entry.Origin, body); // asked first: its first question drops the readings made meanwhile
                    // Of a call's region the walk asks only whether it has a value there: that the value holds in each case above is a proof for its readers (OneValueAbove).
                    var row = from.Origin.Kind == OriginKind.Anchor ? default
                        : this.SourcesAreValue(entry.Origin) ? (this.SourcesValue(entry.Origin, cases.Fixed), null, false) : this.Table.Request(entry.Origin, cases);
                    fromRow = i == start ? (row.At, row.Lowers) : fromRow;
                    var whole = true;
                    if (row is ({ } value, _, true) && !this.StandsIn(value, cases.Fixed, body))
                    {
                        into.Add(new(value));
                    }
                    else if (this.Region(entry.Origin) is { Published.IsEmpty: false } published)
                    {
                        this.EntriesInEachCase(entry.Origin, published, into);
                    }
                    else
                    {
                        whole = false;
                    }

                    if (!whole)
                    {
                        // Every recorded bound, an own relation's included: each is a source (15.8.2) whether a candidate takes it or not. R7-M507's
                        // rule that an own bound counts only as an edge of the cycles (BoundAtoms) asks of candidate formation, another question.
                        this.OriginProofMetrics?.CandidateStep();
                        this.RecordedBounds(entry.Origin, default, into);
                    }

                    if (!own)
                    {
                        Pass(at, entry.Relayed, false);
                    }

                    foreach (var (supply, meet) in CollectionsMarshal.AsSpan(this.Region(entry.Origin)?.Supplied))
                    {
                        if (supply.Own && meet is null && (named || !whole))
                        {
                            continue; // read above; of a nested body's region "also where it is read as its candidate" (15.8.2), as that body may prove more
                        }

                        this.OriginProofMetrics?.CandidateStep();
                        if (asked is not null && meet is not null &&
                            this.ProvesOriginOutlives(asked, this.MeetBeside(meet, entry.Origin), this.BodyFunction(body)!, this.formingBody, new(supply.Cases.Fixed | entry.Cases.Fixed)))
                        {
                            continue; // `asked` outlives this meet whatever the region is
                        }

                        var next = into.Count;
                        this.BoundEntries(supply, this.BodyFunction(body), into);
                        Pass(next, supply.Own && named, !(supply.Own && named));
                    }

                    this.JoinUnder(entry, borrows, into, at);
                    if (own && brought is not null)
                    {
                        into.Add(new(brought, entry.Cases) { Brought = true });
                    }
                }
            }

            // A region whose own reading reaches nothing is its own end, its per-call Origin (15.8.2; 15.3.6: "where there is none, the region
            // itself, which then counts as reached"), where its lower bounds reach no end either (LowerEndsAlone), whatever an argument brings there or
            // above it, which is no such end.
            if (from.Origin.Kind == OriginKind.Inference && !from.Relayed && this.ClassedIn(from.Origin, body) && !Reaches(into, start + 1)
                && !(fromRow.At is null && this.LowerEndsAlone(from.Origin, borrows | from.Cases.Fixed, fromRow.Lowers)))
            {
                into[start] = from;
            }

            var kept = start; // its own range alone, as reads of `into` nest
            for (var i = start; i < into.Count; i++)
            {
                if (Ends(into[i]))
                {
                    into[kept++] = into[i];
                }
            }

            into.RemoveRange(kept, into.Count - kept);
            this.sourcesAbove[(from, borrows, asked)] = (this.sourceReadings.Count, into.Count - start, fromRow);
            this.sourceReadings.AddRange(CollectionsMarshal.AsSpan(into)[start..]);
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        // Keeps, of the entries from `at`, the regions to read and what `body` names; `relayed`, the regions alone; each marked as RegionEntry says.
        void Pass(int at, bool relayed, bool supplied)
        {
            var kept = at;
            for (var k = at; k < into.Count; k++)
            {
                for (var m = 0; m < into[k].Origin.Operands.Count; m++)
                {
                    into.Add(into[k] with { Origin = into[k].Origin.Operands[m] }); // a meet as its operands
                }

                if (FollowedIn(into[k].Origin, body) || (!relayed && into[k].Origin.Kind != OriginKind.Intersection && this.ClassedIn(into[k].Origin, body)))
                {
                    into[kept++] = into[k] with { Relayed = relayed, Supplied = supplied };
                }
            }

            into.RemoveRange(kept, into.Count - kept);
        }

        // Whether `entries` from `at` hold an end that relations lead from.
        static bool Reaches(List<RegionEntry> entries, int at)
        {
            for (var k = at; k < entries.Count; k++)
            {
                if (Ends(entries[k]) && !entries[k].Brought)
                {
                    return true;
                }
            }

            return false;
        }

        // An entry the walk keeps: what an argument brings, and as an end any Origin but a variable that is no local region.
        static bool Ends(RegionEntry entry) => entry.Origin is { } origin && (entry.Brought || origin.Kind != OriginKind.Inference || IsLocalRegion(origin));
    }

    // SPEC 15.6.5, 15.8.2, 8.15.2: what leads to `region`, whose row `row` its declaration fixed with an entry in some case, appended to `into`:
    // each published entry where it stands (PublishedEntries), as the region is its value there, and in each case where it has none, an inner node
    // (RowInCase), its recorded bounds there, a later use's included, under that case alone.
    private void EntriesInEachCase(BoundOrigin region, LocalRegion row, List<RegionEntry> into)
    {
        this.PublishedEntries(row.Published, into);
        if (row.Value is not null)
        {
            return; // one value in every case
        }

        var (bits, inCase) = (this.Table.Binders(region), BorrowPattern.None);
        do
        {
            if (this.RowInCase(region, inCase).Inner)
            {
                this.OriginProofMetrics?.CandidateStep();
                this.RecordedBounds(region, RegionCases.Exact(inCase, bits), into);
            }
        }
        while (!(inCase = inCase.Next(bits)).IsNone);
    }

    // SPEC 15.3.6, 15.6.5, 15.8.2, 8.15.2 ("each case keeps its own bounds"): what `region`, a region of a body, is in the case alone whose borrows are
    // `inCase`: its value there; a region that reads its lower bounds there and has none (Lowers), to which no bound leads; or an inner node (Inner), to
    // which its bounds present there lead. The one member that decides it. What an inner node's reader takes is its own: the walk goes on through
    // the recorded bounds (EntriesInEachCase), a call's contract takes the meet of the sources there (Retention's AddRegionMeet, SourcesValue).
    private (BoundOrigin? Value, bool Lowers, bool Inner) RowInCase(BoundOrigin region, BorrowPattern inCase)
    {
        var (value, _, lowers) = this.Table.Request(region, RegionCases.Exact(inCase, BorrowPattern.All));
        return (value, lowers, value is null && !lowers);
    }

    // Each of `published`, entries that a region's declaration or call fixed, completed and its receivers resolved, where it stands, appended to `into`: as
    // stored, for what a value may hold (EntriesInEachCase), or what each gives its value (ValueSources: CandidateEntries).
    private void PublishedEntries(ReadOnlySpan<RegionEntry> published, List<RegionEntry> into)
    {
        foreach (var entry in published)
        {
            into.Add(new(this.ResolveReceiver(this.CompletedOrigin(entry.Origin)), entry.Cases));
        }
    }

    // Every bound recorded on `region`, an own relation's and a later use's included, in `cases`, as atoms (BoundEntries).
    private void RecordedBounds(BoundOrigin region, RegionCases cases, List<RegionEntry> into)
    {
        foreach (var bound in CollectionsMarshal.AsSpan(this.Region(region)?.Parents))
        {
            this.BoundEntries(bound.Entry with { Cases = bound.Cases.And(cases) }, this.RegionBody(region), into);
        }
    }

    // SPEC 15.8.2: of the sources of `origin`, a region or a raw anchor of `body` or a meet of such, those that nested bodies supply (LocalRegion.Supplied), in
    // whatever case each stands (RegionEntry.Cases), appended to `into` by a walk asked for `asked` where it is one (ReadAbove); none that is itself a region
    // of the body without a source, which brings no value.
    private void SuppliedEnds(BoundOrigin origin, BoundOrigin? asked, ExecutableBody body, List<RegionEntry> into)
    {
        if (!this.suppliedBodies.Contains(body))
        {
            return;
        }

        var start = into.Count;
        for (var i = 0; i < Math.Max(origin.Operands.Count, 1); i++)
        {
            var operand = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
            if (FollowedIn(operand, body))
            {
                this.ReadAbove(new(operand), BorrowPattern.All, asked, body, into);
                this.ReadAbove(new(operand), BorrowPattern.None, asked, body, into); // keeps each entry that stands in some case (JoinUnder)
            }
        }

        var kept = start;
        for (var i = start; i < into.Count; i++)
        {
            if (into[i] is { Supplied: true, Brought: false } entry && !FollowedKind(entry.Origin))
            {
                into[kept++] = entry;
            }
        }

        into.RemoveRange(kept, into.Count - kept);
    }

    // Whether a nested body supplies a source of `region` (LocalRegion.Supplied; SuppliedEnds).
    private bool IsSupplied(BoundOrigin region, ExecutableBody body)
    {
        var (entries, start) = (this.valueAtoms, this.valueAtoms.Count);
        try
        {
            this.SuppliedEnds(region, null, body, entries);
            return entries.Count > start;
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }
    }

    // `value`, what a published position that names `named` reads, noted where a nested body supplies a source of a region there. "Every source of the region must outlive it, one supplied at a meet that meet" (15.8.2), which no relation of the body asks of
    // a supply that the value does not name: that one is asked (FitResultSources) unless it outlives what stands beside the region on each way to it. One
    // walk more for each supply that is not proven to outlive the value itself (Reached).
    private void NoteSupplies(BoundOrigin named, BoundOrigin value, ExecutableBody body)
    {
        var (entries, start) = (this.valueAtoms, this.valueAtoms.Count);
        try
        {
            this.SuppliedEnds(named, null, body, entries);
            for (var (i, end) = (start, entries.Count); i < end; i++)
            {
                var supply = entries[i]; // by index: Reached and the proofs append to the list and remove what they appended
                if (!ReferenceEquals(value, supply.Origin) && !value.Operands.Contains(supply.Origin) &&
                    (this.ProvesOriginOutlives(supply.Origin, value, this.BodyFunction(body)!, this.formingBody, new(supply.Cases.Fixed)) || Reached(supply.Origin)))
                {
                    this.unnamedSupplies.Add((supply, value));
                }
            }
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }

        bool Reached(BoundOrigin supply)
        {
            var (own, reached) = (entries.Count, false);
            this.SuppliedEnds(named, supply, body, entries);
            for (var i = own; !reached && i < entries.Count; i++)
            {
                reached = ReferenceEquals(entries[i].Origin, supply);
            }

            entries.RemoveRange(own, entries.Count - own);
            return reached;
        }
    }

    // SPEC 15.8.2 (DECISIONS Q110; PLAN G3966, G4053): `value`, what a published position that names `named` reads, without the regions of `body` in it where
    // another Origin is a source: a region that no value reached "is no source, unless an argument enters at it or at a meet that names it" (ArgumentOrigin),
    // here or on the way to `named` (Brought). The sources are the walk's, as a meet leaves `static` out. A literal inside a local's initializer asks without
    // a published result (PublishedBound), so no argument enters there.
    private BoundOrigin ReachedSources(BoundOrigin named, BoundOrigin value, ExecutableBody body)
    {
        var region = false;
        for (var i = 0; i < AtomCount(value); i++)
        {
            if (RegionIn(AtomAt(value, i), body))
            {
                region = true;
                if (this.ArgumentOrigin(AtomAt(value, i), body) is not null)
                {
                    return value;
                }
            }
        }

        if (!region)
        {
            return value;
        }

        var (entries, start, sources) = (this.valueAtoms, this.valueAtoms.Count, (BoundOrigin?)null);
        try
        {
            this.ReadAbove(new(named), BorrowPattern.All, null, body, entries);
            this.ReadAbove(new(named), BorrowPattern.None, null, body, entries); // keeps each entry that stands in some case (JoinUnder)
            for (var i = start; i < entries.Count; i++)
            {
                if (FirstRegionIn(entries[i].Origin, body) is null)
                {
                    sources = RawFormedIn(entries[i].Origin, body) ? sources : this.Meet(sources ?? BoundOrigin.Static, entries[i].Origin);
                }
                else if (entries[i].Brought)
                {
                    return value;
                }
            }
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }

        for (var i = 0; sources is not null && i < AtomCount(value); i++)
        {
            sources = RegionIn(AtomAt(value, i), body) ? sources : this.Meet(sources, AtomAt(value, i));
        }

        return sources ?? value;
    }

    // Whether the reading of `entry`'s region (SourcesAbove, read already for the running root) names the region itself: it has no source of its own.
    private bool EndsItself(RegionEntry entry, BorrowPattern borrows, BoundOrigin? asked)
        => this.sourcesAbove.TryGetValue((entry, borrows, asked), out var known) && known.Count > 0 && CollectionsMarshal.AsSpan(this.sourceReadings).Slice(known.Start, known.Count).Contains(entry);

    // SPEC 15.8.2, 15.3.6, 8.15.2: the meet of the sources above `region` present in the case whose borrows are `borrows` (SourcesAbove), or, where that is null, of those
    // present in some case, read with every borrow, as a region above is its value there, and with none, which keeps each entry that leaves (JoinUnder): what a value compared
    // with them reads for a region that stands (SourcesImage) and a published position for a raw anchor (ClosureResults' AnchorSources, an input's too,
    // interim until PLAN G2168); null with none, and where each stands: a raw Borrow "gives the published Origin no bound and is not judged
    // against it" (15.8.2).
    private BoundOrigin? SourcesInCase(BoundOrigin region, BorrowPattern? borrows, ExecutableBody body)
    {
        var (entries, start) = (this.valueAtoms, this.valueAtoms.Count);
        try
        {
            this.SourcesAbove(region, borrows ?? BorrowPattern.All, body, entries);
            if (borrows is null && this.valuesByCase)
            {
                this.SourcesAbove(region, BorrowPattern.None, body, entries);
            }

            var read = CollectionsMarshal.AsSpan(entries)[start..];
            var meet = borrows is { } at ? this.PresentMeet(read, this.RegionBody(region), at) : this.EveryEntry(read);
            return meet is null || this.EachStands(meet, body, borrows ?? BorrowPattern.All) ? null : meet;
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }
    }

    // SPEC 15.8.2 ("Each such Origin is published from the sources"): what an invariant position publishes for `region`, one without a candidate where a
    // nested body supplies a source (SuppliedEnds), or a callable that the body calls by its contract (15.6.4: what a Type bound to its parameter needs, an own relation, 15.3.6), in the case whose
    // borrows are `borrows` (null: every case): the meet of its sources, which the place that a caller gives there then holds, where one is no region read in turn (ReachesAny); else null, the region an
    // Origin of its own. One with lower bounds is the located limit, as a position that names it alone is (LowerWithoutCandidate). LocalRegionSources also holds what a Type alone states, no source by
    // 15.8.2: that makes no Origin too long, as each value that enters the region is a source of its own in the meet, and at most fixes here what a use could have decided.
    private BoundOrigin? HeldValue(BoundOrigin region, BorrowPattern? borrows, ExecutableBody body)
    {
        if ((!this.IsSupplied(region, body) && this.LocalRegionSources(region).IsEmpty) || this.SourcesInCase(region, borrows, body) is not { } held || !this.ReachesAny(held, body, borrows ?? BorrowPattern.All))
        {
            return null;
        }

        this.limitedRead ??= this.LowerWithoutCandidate(region, borrows ?? BorrowPattern.All, body).Any ? region : null;
        return held;
    }

    // SPEC 15.8.2: the meet of what leads to `region`, which an input names, in the case whose borrows are `borrows` (LeadsTo), or, where that is null, in some
    // case (SourcesInCase), whether each stands or not (PartValueImage); null with none.
    private BoundOrigin? PresentLeads(BoundOrigin region, BorrowPattern? borrows, ExecutableBody body)
    {
        var (entries, start) = (this.valueAtoms, this.valueAtoms.Count);
        try
        {
            this.LeadsTo(region, borrows ?? BorrowPattern.All, body, entries);
            if (borrows is null && this.valuesByCase)
            {
                this.LeadsTo(region, BorrowPattern.None, body, entries);
            }

            var read = CollectionsMarshal.AsSpan(entries)[start..];
            return borrows is { } at ? this.PresentMeet(read, this.RegionBody(region), at) : this.EveryEntry(read);
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }
    }

    // SPEC 15.8.2, 5.2.2 (the owner's O-1024 (B); PLAN G2769): whether `sources`, what leads in a case to a region that stands (PresentLeads), are raw
    // Borrows that `body` formed alone (KeepBounds keeps them only so), one of them under a recorded bound (HasBoundAbove). A raw Borrow gives
    // no bound and its walk reads no candidate above it, but O-1024 (B)'s contravariant chain reads the fixed Origins that lead to the region through
    // those bounds and the candidates on the way, so the position has no end that the walk can name. A raw Borrow with no bound above it leads
    // nothing (`launret-i`): the reading stands.
    private bool RawUnderBound(BoundOrigin sources, ExecutableBody body)
    {
        var bound = false;
        for (var i = 0; i < Math.Max(sources.Operands.Count, 1); i++)
        {
            var atom = sources.Kind == OriginKind.Intersection ? sources.Operands[i] : sources;
            if (!RawFormedIn(atom, body))
            {
                return false;
            }

            bound |= this.HasBoundAbove(atom);
        }

        return bound;
    }

    // SPEC 15.3.6, 15.8.2 (DECISIONS R7-M489): whether `region` in the case whose borrows are `borrows`, or its value there in turn, stands (EachStands):
    // an Origin of the body alone, so `region` is published by what stands above it.
    private bool StandsIn(BoundOrigin region, BorrowPattern borrows, ExecutableBody body) => this.EachStands(this.LastInTurn(region, borrows, body).Value ?? region, body, borrows);

    // SPEC 15.8.2, 15.3.6, 8.15.2 (Rule P, RS-6g; the owner's O-726 (A); DECISIONS R7-M303): an Origin that `region`, a region of a body,
    // outlives in every case from the one whose borrows are `borrows` on, read through the region table, and whether the region's row reads
    // its lower bounds there (Lowers: ReadsLowers, the row's polarity in that least case): its At over that case's up-set where it does (a lower
    // row's value is its floor there; its Floor, what a nested body is told, is not filled for it, as that is one more solve per region), else
    // the meet of every entry of its Floor, present there or not (EveryEntry): every
    // upper entry of a `var` row, every published entry, every source of a row of the call-fixed column. A `let` region fixed with no
    // candidate has no row and no floor (15.4.4): a published input reads what leads to it (PresentLeads). The table's floor: at no borrow,
    // every case, a published position's case-free reading (PositionValue), and NoOneEnd's floor of each region in turn, over the row that
    // the region's walk requested (below). A covariant published position takes the meet of the sources above the region instead (SourcesAbove;
    // PLAN G2722 amends R7-M510's Rule P there): an argument at a published input is a source that no row records. Null with no such Origin.
    private (BoundOrigin? Value, bool Lowers) FloorEnd(BoundOrigin region, BorrowPattern borrows)
    {
        if (region.Kind == OriginKind.Anchor)
        {
            throw new InvalidOperationException("A published position reads a region by its sources, never a raw anchor (InternalInvariant; D-1, BU-303, O-766 (B)).");
        }

        return this.FloorEnd(region, borrows, this.ReadsLowers(region, borrows) ? (this.Table.At(region, new(borrows)), true) : default);
    }

    // FloorEnd over `row`, the region's request in the case whose borrows are `borrows`: its At where it reads its lower bounds there, else every
    // entry of its Floor.
    private (BoundOrigin? Value, bool Lowers) FloorEnd(BoundOrigin region, BorrowPattern borrows, (BoundOrigin? At, bool Lowers) row)
        => row.Lowers ? row : (this.EveryEntry(this.Table.Floor(region, borrows).Entries), false);

    // SPEC 8.15.2, 15.6.5, 15.3.6 (DECISIONS R7-M249, R7-M251, R7-M254): whether `value`, the value of `origin` or of a meet with `origin`
    // an operand in the least case of the request `cases` (Fixed; PositionValue asks its up-set, the call-fixed column and ChainCandidate's floor any
    // request), is that value in each case of the request, each judged from its own premises: every entry of its floor absent there, read in turn
    // (EntriesInTurn), or Origin that leads to a region that stands (StandsIn, LeadsTo; not asked of a call's region, whose row asks this), is proven, in
    // the case where it appears, to outlive `value`, so the meet there is `value` (`(a and b) outlives c` exactly when each operand does). Null
    // where such an entry, or `value` beside one, is a region or a pending or resting atom (Unresolved). A lower row's own value is read as its one
    // entry like any other region's (DECISIONS R7-M501); a published value is one entry. The solver is pure (PLAN G74), so the entries read stay.
    private bool? OneValueAbove(BoundOrigin origin, RegionCases cases, BoundOrigin value, ExecutableBody body)
    {
        if (cases.Beside(this.PairMask(origin)).IsNone)
        {
            return true; // no case above this one
        }

        var entries = this.valueAtoms;
        var start = entries.Count;
        try
        {
            // A call's region is not read here: its row asks this (Request).
            if (!this.SourcesAreValue(origin) && this.StandsIn(origin, cases.Fixed, body))
            {
                this.LeadsTo(origin, cases.Fixed, body, entries);
            }
            else
            {
                this.EntriesInTurn(origin, cases.Fixed, body, entries);
            }

            return this.AbsentAbove(entries, start, cases, value, origin);
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }
    }

    // Whether `value` is the value in each case of the request `cases`: each entry of `entries` from `start` (each a leaf: no meet, no
    // region read in turn) absent at its least case and present in some case of it is proven, in the case where it appears, to outlive `value` from
    // the premises of `region`'s binder in its own body, so the meet there is `value` (`(a and b) outlives c` exactly when each operand does); null where `value` or such
    // an entry is a pending or resting atom or a region (Unresolved). OneValueAbove's proof over EntriesInTurn's leaves (DECISIONS
    // R7-M280).
    private bool? AbsentAbove(List<RegionEntry> entries, int start, RegionCases cases, BoundOrigin value, BoundOrigin region)
    {
        var (one, left, body) = (true, BorrowPattern.None, this.RegionBody(region));
        for (var i = start; i < entries.Count; i++)
        {
            // The request's cases only (rs-6g ruling (i), R7-M369): an entry present at the least case is in `value`, and one present in
            // no case of the request, the other number of a binder that Fixed names included, leaves its value there unchanged.
            var condition = entries[i].Cases.Fixed;
            if (condition.PresentIn(cases.Fixed) || !(condition & cases.Absent).IsNone || !(condition | cases.Fixed).IsCase)
            {
                // One that is there at the least case and leaves above (Absent) leaves the value of a larger case without it, which is asked below.
                if (this.EntryIn(entries[i], body, cases.Fixed))
                {
                    (one, left) = (one && this.EntryIn(entries[i], body, BorrowPattern.All.Less(cases.Absent | entries[i].Cases.Absent)), left | cases.Beside(entries[i].Cases.Absent));
                }

                continue;
            }

            if (this.Unresolved(value) || this.Unresolved(entries[i].Origin))
            {
                return null;
            }

            one = one && this.ProvesOriginOutlives(entries[i].Origin, value, region.Binder!, region.Body, new(cases.Fixed | condition));
        }

        // SPEC 15.3.6 ("each case keeps its own bounds"): in each case without such an entry, `region`'s own value there is `value`.
        var u = left | (left.IsNone ? left : this.RequestBinders(region, cases));
        for (var s = BorrowPattern.None.Next(u); one && !s.IsNone; s = s.Next(u))
        {
            if ((s & left).IsNone)
            {
                continue;
            }

            if (this.Table.At(region, RegionCases.Exact(cases.Fixed | s, BorrowPattern.All)) is not { } there)
            {
                return false;
            }

            if (this.SameAt(value, there, region, cases.Fixed | s) is not { } same)
            {
                return null;
            }

            one = same;
        }

        return one;
    }

    // The entries of `origin`, a region of `body`, read in turn (DECISIONS R7-M265, R7-M501; PLAN G1801 (11)), appended to `into`: a meet as its
    // operands, and an entry naming a region of `body` as that region's own entries under the entry's Condition joined to theirs, since
    // the region's value in a case is the meet of its entries present there (SPEC 15.3.6, 8.15.2), as ValueAt reads a value; each region
    // is read once per joined Condition (`read`: two paths to one region append its entries once, so a ladder of diamonds costs its
    // regions, not its paths; UpperEntries names no member of a region's own outlives variable). A `let` region fixed with no candidate is
    // a leaf, never read in turn (FixedWithNoCandidate: RegionValue gives it none; PLAN G2191). A region that reads its lower bounds in that
    // case, `origin` included, gives its value there, which it outlives in each larger case, as its one entry, and one with no value there is
    // itself, a leaf, as it counts as reached (15.3.6; PLAN G2601, amending R7-M501 Rule 1). The meets and regions it read are then removed
    // (DropReplaced), so the range holds leaves only, in their order (OneValueAbove's AbsentAbove).
    private void EntriesInTurn(BoundOrigin origin, BorrowPattern borrows, ExecutableBody body, List<RegionEntry> into)
    {
        var (start, scratch) = (into.Count, this.RentRegionScratch());
        into.Add(new(origin));
        try
        {
            var read = scratch.Reads; // the regions read in turn by joined cases
            for (var i = start; i < into.Count; i++)
            {
                var entry = into[i];
                if (entry.Origin.Kind == OriginKind.Intersection)
                {
                    into[i] = default;
                    for (var k = 0; k < entry.Origin.Operands.Count; k++)
                    {
                        into.Add(entry with { Origin = entry.Origin.Operands[k] });
                    }
                }
                else if (RegionIn(entry.Origin, body) && !this.FixedWithNoCandidate(entry.Origin, borrows | entry.Cases.Fixed))
                {
                    into[i] = default;
                    var from = into.Count;
                    if (read.Add(entry) && !this.ReadEntries(entry.Origin, entry, borrows, into))
                    {
                        into.RemoveRange(from, into.Count - from);
                        if (this.Table.At(entry.Origin, new(borrows | entry.Cases.Fixed)) is { } floor)
                        {
                            into.Add(entry with { Origin = floor });
                        }
                        else
                        {
                            into[i] = entry; // no value there: the region itself
                        }
                    }
                }
            }

            DropReplaced(into, start);
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }
    }

    // The entries of `into` from `start`, read through `under`, the entry naming the region whose they are: its cases
    // joined to each one's (SPEC 8.15.2; RS-7f c2, R-6 (e)), and Supplied where either is; one that then stands
    // in no case from the one whose borrows are `borrows` on is dropped. The one join of every read in turn (ReadEntries, UpperEntries, ReadAbove).
    private void JoinUnder(RegionEntry under, BorrowPattern borrows, List<RegionEntry> into, int start)
    {
        var kept = start;
        for (var i = start; i < into.Count; i++)
        {
            var joined = into[i] with { Cases = into[i].Cases.And(under.Cases), Supplied = into[i].Supplied || under.Supplied };
            if (joined.Cases.StandsFrom(borrows))
            {
                into[kept++] = joined;
            }
        }

        into.RemoveRange(kept, into.Count - kept);
    }

    // The entries of `origin`, a region of a body, appended to `into` under `under`, the entry naming it (JoinUnder): its floor in the table
    // (Floor), a call's region's sources that take part (ValueSources, the call-fixed column's fill), a region variable's upper entries
    // (CandidateEntries), none for a `let` region with no candidate, never read by its sources (15.4.4; PLAN G2191); false for a row
    // reading its lower bounds.
    private bool ReadEntries(BoundOrigin origin, RegionEntry under, BorrowPattern borrows, List<RegionEntry> into)
    {
        var start = into.Count;
        var floor = this.Table.Floor(origin, borrows);
        into.AddRange(floor.Entries);
        if (floor.Reading != OriginVariance.Covariant)
        {
            return false;
        }

        this.JoinUnder(under, borrows, into, start);
        return true;
    }

    // SPEC 15.8.2 (DECISIONS R7-M303): whether `region`, a region of `body`, or the one that is its whole value in turn, reads its lower bounds
    // in the case whose borrows are `borrows`, has some and has no candidate: an invariant position that names it whole has then no Origin
    // to publish, and completing the slot as `static` would ask nothing of it; a contravariant one so completed asks more of a caller,
    // never less, but where one of those bounds is open around the body (LowerEnds) no candidate is known to be missing.
    private (bool Any, bool Open) LowerWithoutCandidate(BoundOrigin region, BorrowPattern borrows, ExecutableBody body)
        => this.LastInTurn(region, borrows, body) is ({ } last, null) ? this.LowerEnds(last, borrows) : default;

    // SPEC 15.3.6 ("whose own candidate is read in turn"): the last region that `region` is as its whole value in turn (RegionInTurn) in the case
    // whose borrows are `borrows`, with its value there, null where it has none; no region where `region` is none that is read so. The walk is
    // ValueAt's own chain at that case: a row reading its upper bounds at its `every` (a column row's its sources' meet, never its self value;
    // rs-6g ruling 13:5x), a lower row at its At, so no value names its own region and the walk ends (InternalInvariant otherwise).
    private (BoundOrigin? Region, BoundOrigin? Value) LastInTurn(BoundOrigin region, BorrowPattern borrows, ExecutableBody body)
    {
        var last = default((BoundOrigin? Region, BoundOrigin? Value));
        for (var turn = this.RegionInTurn(region, body, borrows); turn is not null; turn = this.RegionInTurn(last.Value, body, borrows))
        {
            var (at, every, lowers) = this.Table.Request(turn, new(borrows));
            last = (turn, lowers ? at : every);
            if (ReferenceEquals(last.Value, turn))
            {
                throw new InvalidOperationException("LastInTurn walks ValueAt's chain, whose values never name their own region (InternalInvariant; rs-6g rulings 08:5x, 13:5x).");
            }
        }

        return last;
    }

    // SPEC 15.8.2, 15.3.6 ("whose own candidate is read in turn"): `origin` where it is one region of `body` whose value a reader reads
    // in turn, a region variable or a row of the call-fixed column (not a meet, nor a `let` region fixed with no candidate, which a published
    // position reads by its sources, SourcesAbove, or, an input, by what leads to it, LeadsTo); else null.
    // A region that is a value whole answers for it (`let q = o`, `return q` as `return o`): the one
    // test of LastInTurn, of NoOneEnd, of OutlivesOpenMeets and of ValueAt's meet (ReachesAny).
    private BoundOrigin? RegionInTurn(BoundOrigin? origin, ExecutableBody body, BorrowPattern borrows)
        => origin is { Kind: not OriginKind.Intersection } && RegionIn(origin, body) && !this.FixedWithNoCandidate(origin, borrows) ? origin : null;

    // A walk's step from `item`, a region met on it, to `above`, an entry or a bound of that region, appended to `work` in the cases where both stand; none where
    // no case has both (LocalRegionSources, RawValue).
    private void FollowUnder(RegionEntry item, RegionEntry above, List<RegionEntry> work)
    {
        var next = new RegionEntry(this.ResolveReceiver(this.CompletedOrigin(above.Origin)), item.Cases.And(above.Cases));
        if (next.Cases.StandsFrom(BorrowPattern.None))
        {
            work.Add(next);
        }
    }

    // LocalRegionSources' visit test (r2.4): false iff `item` lies within a reached one of its node (MergeEntry's test); otherwise its cases
    // replace every reached one that lies within it (left equal, which the test reads as one), or are added, and the node is expanded again.
    private bool ReachSource(RegionEntry item)
    {
        var head = this.sourceReached.GetValueOrDefault(item.Origin, -1);
        var replaced = false;
        for (var at = head; at >= 0; at = this.sourceCases[at].Next)
        {
            var stored = this.sourceCases[at];
            if (item.Cases.Within(stored.Cases))
            {
                return false;
            }

            if (stored.Cases.Within(item.Cases))
            {
                (this.sourceCases[at], replaced) = ((item.Cases, stored.Next), true);
            }
        }

        if (!replaced)
        {
            this.sourceReached[item.Origin] = this.sourceCases.Count;
            this.sourceCases.Add((item.Cases, head));
        }

        return true;
    }

    // Whether each Origin that `origin` leads to in the case whose borrows are `borrows` is `static`, null where it leads to none. A region leads on by one step in the body that
    // declares it (ReadOnce), and what it leads to is a row of its own, so regions that lead to each other, each asked, are read once each; one without an answer yet leads to
    // another. A row found while a region of its own way was open is not kept. `varying` gains the numbers of each definition with a region that reads by case.
    private bool? LeadsToStatic(BoundOrigin origin, BorrowPattern borrows, ref BorrowPattern varying)
    {
        origin = this.InitializerSlot(origin);
        bool? leads = null;
        for (var i = 0; i < origin.Operands.Count && leads != false; i++)
        {
            leads = this.LeadsToStatic(origin.Operands[i], borrows, ref varying) ?? leads;
        }

        if (origin.Kind == OriginKind.Intersection)
        {
            return leads;
        }

        if (!IsLocalRegion(origin))
        {
            return origin.Kind == OriginKind.Static || this.DeferredAtom(origin) is not null;
        }

        this.KeepTable();
        var (key, at) = ((origin, borrows), this.tableAt);
        if (this.NoAnswerYet(origin))
        {
            return false;
        }

        if (!this.staticOpen.Add(origin))
        {
            this.staticCut = true;
            return null;
        }

        if (!this.staticRows.TryGetValue(key, out var row))
        {
            var (own, outer) = (this.RegionBody(origin), this.staticCut);
            this.staticCut = false;
            var (next, cased) = this.ReadOnce(origin, own, borrows);
            row.Varying = cased ? this.VaryingBinders(origin.Binder!) ?? BorrowPattern.None : BorrowPattern.None;
            row.Static = next is null || ReferenceEquals(next, origin) ? null : this.LeadsToStatic(next, borrows, ref row.Varying);
            if (!this.staticCut && this.TableHolds() && this.tableAt == at)
            {
                this.staticRows[key] = row;
            }

            this.staticCut |= outer;
        }

        this.staticOpen.Remove(origin);
        varying |= row.Varying;
        return row.Static;
    }

    // ValueIn's one reading of `origin` in the body of `function`, for `request`, and whether it is Cased (ValueIn).
    private (BoundOrigin Read, bool Cased) ReadValueIn(BoundOrigin origin, Koto? function, BorrowPattern request)
    {
        this.OriginProofMetrics?.ValueInRead();
        if (origin.Kind != OriginKind.Intersection)
        {
            // A self value (a column row unfloored over ↑request; vi-own-i) is that region, a fixed Origin (TB's invariant; rs-6g ruling 03:0x B2).
            var (next, cased) = this.ReadOnce(origin, function, request);
            var value = next is null || ReferenceEquals(next, origin) ? (Read: origin, Cased: false) : this.ValueIn(next, function, request);
            return (value.Read, cased || value.Cased);
        }

        var image = new ValueInImage(this, function, request);
        var read = this.MeetImage(origin, ref image, out _);
        return (read, image.Cased);
    }

    // ValueIn's one step at `origin`, no meet: what the body of `function` reads it as for `request`, null where it stays itself, and whether that is Cased.
    private (BoundOrigin? Next, bool Cased) ReadOnce(BoundOrigin origin, Koto? function, BorrowPattern request)
    {
        var region = this.Region(origin);
        var call = this.OwnCallRegion(origin, function);
        if (PublishedValueIn(origin, region, function))
        {
            var published = this.PublishedValue(origin, region, request);
            return (published, published is null || call || CasedValue(region));
        }

        // A region of a local of a body around it (OuterRegion) is read as its value in the request's own case, a pattern of `varying`
        // (Exact(request, varying): an exact row's value differs above it; RS-7f c2), so a
        // published value per case is Cased; a region of this body at its least case (`varying` none: RegionTable's partition rule).
        var own = this.OwnVarRegion(origin, function);
        var outer = !own && !call && function is not null && this.symbols.TryGetValue(function, out var nested) && OuterRegion(origin, new(nested));
        var varying = outer ? this.VaryingBinders(function!) ?? BorrowPattern.None : BorrowPattern.None;
        var cased = call || (outer && CasedValue(region)) || ((own || outer) && CandidateRegion(origin, region));
        var candidate = own || call || outer ? this.Table.At(origin, RegionCases.Exact(request, varying)) : null;

        // A call's region: its sources' value, a `var` region among them by its bounds so far. R7-O2 O2-F: a deferred slot's atom Final has not proven has no answer yet
        // (DeferredIn), as a local region with no bound; a proven one was read completed by its reader (StaticOrigin) or by RegionValue.
        this.readsUnboundedRegion |= (candidate is null || call) && this.NoAnswerYet(origin);
        return (candidate, cased);
    }

    // ValueIn's Read of each atom, with whether any of them reads by case.
    private struct ValueInImage(Binding binding, Koto? function, BorrowPattern request) : IOriginImage
    {
        internal bool Cased;

        public BoundOrigin Of(BoundOrigin atom)
        {
            var (read, cased) = binding.ValueIn(atom, function, request);
            this.Cased |= cased;
            return read;
        }
    }

    // SPEC 15.3.6 (R7-O2 A1): whether a local region's recorded bounds are complete, so that its candidate has an answer: its body is not
    // being bound, that is the forming body is neither its body nor evaluated or declared in it (a Closure's body, bound at its literal, or
    // a named function's: the EvaluatingBody chain, R7-O3 O3-A), or its body is a Closure whose binding has ended
    // (ClosureDef.Classified; its publication's fit re-enters it), or it is a call's region that its call completed (R1-a:
    // CallRegionComplete, Binding.OpenOrigins; a value that names a `var`'s region is complete with its body), or a `let` region its declaration fixed, with a candidate in every case, in some or in none (SPEC
    // 15.4.4; FixedWithNoCandidate). The one gate of a candidate's Binding-time reading: RegionValue, ValueIn's deferral fact,
    // SolvedStatic read it, and OutlivesCycles (ReadThrough), which reads a `var` region
    // without an answer as an atom: so a `let` declaration's close at the declaration (FixDeclaredRegions) reads a `var` region of its own
    // body as itself (R7-O2 A4-L, F's B1), and a set that needs its value waits (Unanswered). A `Pending` region has no answer until
    // its close publishes it (O-799 (P)); a body whose relations are complete (completedBody, while CompletePendingCloses closes it)
    // bounds its own regions.
    private bool RegionBounded(BoundOrigin region)
    {
        if (this.Region(region) is { FixedBy: RegionFixing.Pending })
        {
            return false;
        }

        var owner = this.RegionBody(region);
        if (!this.formingBody.IsBody || (owner is FunctionKoto { IsAnonymous: true } literal && HirTables.ClosureStorage(literal) is { Classified: true }) ||
            this.CallRegionComplete(region) || (SlotRegion(region) && !VarRegion(region) && this.Region(region) is { FixedBy: RegionFixing.Declaration }))
        {
            return true;
        }

        for (var body = this.formingBody; body.IsBody; body = EvaluatingBody(body))
        {
            if (body == region.Body)
            {
                return body == this.completedBody;
            }
        }

        return true;
    }

    // SPEC 15.3.6's value of a local region (R7-O2 A1: the one reading, read through the region table's reads, Table; DECISIONS BU-127, the
    // owner's O-422 (a), O-466 (b)) over `request`, a set of cases (RegionCases; RS-6b c2a), its least case's borrows Fixed clipped
    // to the region's pair binders where it enters, or null for the case-free value (D1: the member read at its row's every-case request,
    // EveryCase, over that case's up-set); `Every` is the request's other end in
    // each of its cases (VarCandidate's, or null; a published value is both ends) and `Lowers` whether its least case reads its lower bounds
    // (CaseLowers); a row of the region table where it holds (requestRows; the owner's O-426 (a), PLAN G1584's per-(region, cases) memo), a
    // frozen row of the library layer's as any other's (contract C, PLAN G949 S1-1). Null for any other Origin, for a region without a
    // candidate and for one with no answer yet, its bounds as recorded, a bound that is another variable staying that variable, which a
    // reader reads in turn: a `let` region's value as published, fixed at its declaration (SPEC 15.4.4); a region fixed at its call its
    // sources' meet in the request's case (SourcesValue; R7-M256 as amended); a `var` region's candidate in its outlives cycle by its row
    // (OutlivesCycles, VarCandidate: SPEC 15.3.6's table): the upper bounds' meet, a bound that is another variable staying it, or the
    // strongest of its chain ends (ChainCandidate, StrongestEnd over LocalRegion.Targets, which reads every bound that the relations lead to;
    // the owner's O-730 (A)), so it has no answer until its body is bound (RegionBounded, the gate SolvedStatic reads too; a nested body
    // never bounds an environment region, BU-28): a Binding-time judgment in a body nested in it, as a Closure's body bound at its literal,
    // reads the region, and Final reads the candidate. Each bound is read as stored with its receivers resolved and a `let` region of its
    // own body as its value. A body nested in the region's reads it as this value (OuterRegion: the view's row 6, A5's split at a longer end,
    // the body's oracle, StaticOrigin through ValueIn), the case-free value at the row's own polarity and for reach (the walk of what is carried): every entry for an upper row, L_∅ for a lower one; a Closure's published position reads PositionValue
    // (DECISIONS R7-M249). A value naming a call region still forming (FormingCallRegion; PLAN G936's J2: the waiting part gives its bounds
    // after selection) is a value here, read as recorded by every reader (PLAN G2678): A5's split meets that region as the located limit
    // (MirOrigins.NestedLimit). A call-fixed row's Value may be the region itself, read as that region (a fixed Origin; rs-6g ruling 03:0x
    // B2); where such a region has no bound in a case, another call's walk in its own body keeps it there as a reached local region
    // (ReachedWithoutBound; rs-7 c1b-3 ruling C amends B2 for the own body), which a nested body reads as that fixed Origin. No read of a
    // value ends in any other region whose value names it back: an upper reader's names no member of its cycle, and no lower reader's is
    // a meet that names it in turn (StrongestEnd). Each result is read as a judging reader reads it, its receivers resolved over its
    // completion (ResolveReceiver over CompletedOrigin; DECISIONS R4-M133; PLAN G922 envr R1.2), as stored values are raw:
    // so every reader of a value, the view's row 6, the oracle's and ValueIn's included, reads a classified Closure's receiver atoms by its
    // receiver. Its gate is ReadsVarPath, with its three arms apart: the call-fixed column (SourcesAreValue), then a published value, then none.
    private (BoundOrigin? Value, BoundOrigin? Every, bool Lowers) RegionValue(BoundOrigin origin, RegionCases? request)
    {
        var region = this.Region(origin);
        if (this.SourcesAreValue(origin))
        {
            // R7-M256 (amended; R7-M369, rs-6g ruling (i)): the call-fixed column, its sources' meet in the request's least case where each
            // case of the request proves it (OneValueAbove over the request, G2175's one floor proof), else the region itself, a fixed
            // Origin read as that region, with that read as Every; EveryValue where the request is case-free. A request with no case
            // beyond its least one within the region's pair binders is that case alone, floored by its own case (no proof to run).
            var value = request is { Fixed: var least } ? this.SourcesValue(origin, least) : this.EveryValue(origin, RegionCases.Every);
            return request is not { } cases || value is null || cases.Beside(this.PairMask(origin)).IsNone ||
                this.OneValueAbove(origin, cases, value, origin.Body) is true ? Both(value) : (origin, value, false);
        }

        if (!CandidateRegion(origin, region))
        {
            // SPEC 15.3.6, 8.15.2: a published value that differs by case over the request is that region, read as its value in the least case.
            if (region is { Exact.IsNone: false })
            {
                // RS-7f c2, R-2: an exact row's value over the request (every case where none) where it is one Origin there; else none.
                var cases = request ?? RegionCases.Every;
                var atLeast = this.RegionValueIn(origin, region.Body, cases.Fixed);
                return !ReferenceEquals(atLeast, origin) && this.ReadsOneAbove(origin, region.Body, atLeast, cases) ? Both(this.PublishedValue(origin, region, cases.Fixed)) : Both(null);
            }

            var value = region is null ? null : request is { } over0 ? this.PublishedValue(origin, region, over0.Fixed) : this.EveryCaseValue(origin, region);
            return value is null || region!.Value is not null || request is not { } over || ReferenceEquals(value, this.PublishedValue(origin, region, BorrowPattern.All.Less(over.Absent))) ? Both(value) : (origin, value, false);
        }

        if (this.NoAnswerYet(origin))
        {
            return default;
        }

        // M's G2188 rulings 4.3 (6) and 8: no value of an own `var` region is read while its variable is open in the running close (InTurn
        // reads it as that variable). Debug only: zero is the contract.
        if (this.Closing && VarRegion(origin) && this.regionVariables.TryGetValue(origin, out var open) && open >= 0 && this.OpenInPass(open))
        {
            this.OriginProofMetrics?.OpenPassVarRead();
            Debug.Assert(false, "A value of a `var` region open in the running close was read (OpenPassVarReads; G2188 rulings 4.3 (6), 8).");
        }

        // The memo key, RegionTable's partition rule: an upper row at its least case's key (UpperRow), a lower or case-free row at its request's. A region
        // without pair binders has one case, so its case-free read is that case's.
        var read = (origin, request);
        this.KeepTable();
        if (this.requestRows.TryGetValue(read, out var row))
        {
            Debug.Assert(this.Recomputes((row.Value, row.Every, row.Lowers), read, static (b, s) => b.RegionValue(s.origin, s.request)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return (row.Value, row.Every, row.Lowers);
        }

        var mask = this.PairMask(origin);
        if ((request is not null || mask.IsNone) && this.UpperRow(origin, (request?.Fixed ?? BorrowPattern.None) & mask, out row))
        {
            Debug.Assert(this.Recomputes((row.Value, row.Every, row.Lowers), read, static (b, s) => b.RegionValue(s.origin, s.request)), "A row is what its read answers now: its key names all that it reads (InternalInvariant; RS-4b c3b).");
            return (row.Value, row.Every, row.Lowers);
        }

        var (body, sets, (members, variables, at)) = (this.RegionBody(origin), this.caseSets.Count, this.BeginOutlivesRun());
        try
        {
            this.OutlivesCycles(origin, body);
            var variable = this.regionVariables[origin];
            var cases = request ?? new RegionCases(this.EveryCase(origin, variable, body));
            var borrows = cases.Fixed & mask;
            var ends = this.VarCandidate(origin, variable, body, new(borrows, cases.Absent | cases.Fixed.Less(mask)));
            var fellow = request is null && !ends.Lowers && this.NamesFellow(variable, body);
            if (fellow && !this.CaseLowers(this.CaseSet(origin, variable, body, BorrowPattern.None), variable, body))
            {
                // SPEC 15.6.5 (D1): the meet of every entry read with no borrow (UpperEntries), present there or not.
                var start = this.valueAtoms.Count;
                this.UpperEntries(origin, variable, body, BorrowPattern.None, this.valueAtoms);
                ends.Value = ends.Every = this.EveryEntry(CollectionsMarshal.AsSpan(this.valueAtoms)[start..]);
                this.valueAtoms.RemoveRange(start, this.valueAtoms.Count - start);
            }

            var raw = ends.Lowers ? null : ends.Value;
            ends = (ends.Value is null ? null : this.ResolveReceiver(this.CompletedOrigin(ends.Value)), ends.Every is null ? null : this.ResolveReceiver(this.CompletedOrigin(ends.Every)), ends.Lowers);
            var key = ends.Lowers || request is null ? read : (origin, new(borrows));
            if (this.TableHolds() && this.tableAt == at)
            {
                this.requestRows.TryAdd(key, (ends.Value, ends.Every, ends.Lowers, raw));
                if (request is null && !ends.Lowers && !fellow)
                {
                    // The upper bounds' meet is the case set's one value (CaseValue): each member whose own case-free read asks the same
                    // set takes it now, as FixWaiting writes a closed set's, so a cycle's meet is formed once, not once per member (PLAN G2055).
                    var set = this.CaseSet(origin, variable, body, borrows);
                    for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
                    {
                        var member = this.caseSets[k].Member;
                        if (this.ReadsVarPath(member, this.Region(member)) &&
                            this.EveryCase(member, variable, body) == borrows)
                        {
                            this.requestRows.TryAdd((member, null), (ends.Value, ends.Value, false, raw));
                        }
                    }
                }
            }

            return ends;
        }
        finally
        {
            this.EndCaseSets(sets, at);
            this.EndOutlivesRun(members, variables, at);
        }

        static (BoundOrigin? Value, BoundOrigin? Every, bool Lowers) Both(BoundOrigin? value) => (value, value, false);
    }

    // The region table's floor fill (FloorOf, its one caller, into the table's own list floorAtoms; Table.Floor): SPEC 15.3.6's candidate
    // of a carried region slot as entries (Origin, Condition) in the case whose borrows are `borrows` (clipped to the region's pair binders
    // where it enters, as RegionValue's request), appended to `into`, whose range the caller copies and removes. Returns `Reading`, the
    // candidate's polarity in the request's least case (CaseLowers, as VarCandidate reads it), and `Opposite`, its other end in every case
    // (r4.1). A published value or a call's region: what the value is the meet of (ValueSources), each entry in its own cases, completed, Covariant, `Opposite` what it
    // outlives in each case from there on (EveryValue). A row reading its upper bounds: its upper entries (UpperEntries) and its own one for each larger case that parts from them
    // (OwnCases), `Opposite` their meet (EveryEntry), value(0), only where it has a value in every case; none otherwise. A row reading its lower bounds (SPEC 15.6.5;
    // the owner's O-730 (A)): what the region is told to outlive there, each entry alone (ToldEnds, with the request's value where that is
    // a meet), with Condition 0, also where it has no candidate; `Opposite` that request's every-case end. A region RegionValue's gate
    // refuses (ReadsVarPath) reads its published entries alone, none without a value: one with no candidate (SPEC 15.3.6, 15.4.4, 15.6.5;
    // R7-M305, for every reader), or one with no answer yet (RS-4b R3's located Binding-time limit), as RegionValue reads it (R7-M352). The
    // oracle and PositionValue's parts (ReadPublishedEnd, ReadEntries) read it so. A value that names a call's region without a source is
    // an entry as recorded (FormingCallRegion; PLAN G2678). For a row reading its upper bounds whose case variable at `borrows` is the whole joined
    // variable, as in every larger case (its Split present), where no bound leaves in one (Leaves) and no larger case parts from it (OwnCases: such an entry
    // is its own region's), `mates` gets each other member whose own fill at `borrows` is this one (ReadsSetAt; SPEC 15.3.6: one variable, one candidate):
    // that set stands in the run's order whichever
    // member asks, so the row, its entries' order too, is each mate's own. A set that is a part of a split variable stands in the order of
    // the read that formed it (CaseMembers), and PositionValue reads that order (AboveCases: the first case wins), so each of its members
    // fills its own row. A row reading its lower bounds has no mates: what a region is told to outlive is its own (ToldEnds); that they are one
    // the oracle reads from NextOfVariable.
    private (OriginVariance Reading, BoundOrigin? Opposite) CandidateEntries(BoundOrigin origin, BorrowPattern borrows, List<RegionEntry> into, List<BoundOrigin> mates)
    {
        var region = this.Region(origin);
        if (region is { Published.IsEmpty: false } || this.SourcesAreValue(origin))
        {
            this.PublishedEntries(this.ValueSources(origin), into);
            return (OriginVariance.Covariant, this.EveryValue(origin, new(borrows)) is { } every ? this.ResolveReceiver(this.CompletedOrigin(every)) : null);
        }

        if (!this.ReadsVarPath(origin, region))
        {
            return (OriginVariance.Covariant, null); // RegionValue's gate: no candidate (R7-M305), or no answer yet (RS-4b R3), reads no entry.
        }

        var (members, variables, at) = this.BeginOutlivesRun();
        var body = this.RegionBody(origin);
        try
        {
            this.OutlivesCycles(origin, body);
            var (variable, sets, least) = (this.regionVariables[origin], this.caseSets.Count, borrows);
            borrows &= this.PairMask(origin);
            var lowers = this.CaseLowers(this.CaseSet(origin, variable, body, borrows), variable, body);
            this.EndCaseSets(sets, at);
            if (lowers)
            {
                var (lower, every, _) = this.RegionValue(origin, new(borrows));
                var first = into.Count;
                this.ToldEnds(origin, variable, body, borrows, into);
                for (var i = first; i < into.Count; i++)
                {
                    into[i] = new(this.ResolveReceiver(this.CompletedOrigin(into[i].Origin)));
                }

                if (lower is { Kind: OriginKind.Intersection })
                {
                    into.Add(new(lower));
                }

                return (OriginVariance.Contravariant, every);
            }

            // Nb: a region whose upper entries are all absent in `borrows` appends none. A covariant row has no candidate there (SPEC 15.3.6),
            // so A5 records a failed source so (Oracle.SplitValue); for an invariant or unused row SPEC reads L_k, and a valid program
            // reaching it owes the located Unsupported_Kd, not UnprovenOriginRelation_Kd (PLAN G1584's Nb).
            // `Opposite` is the meet of every entry, present in `borrows` or not: in each larger case the value is the meet of some of them, a fellow
            // that joined the variable there being the region itself, as each case that parts from them has its own entry (OwnCases).
            var start = into.Count;
            this.UpperEntries(origin, variable, body, borrows, into);
            var upper = into.Count;
            var some = this.OwnCases(origin, variable, body, borrows, into, start);
            var run = this.outlivesVariables[variable];
            for (var m = run.Start; into.Count == upper && !run.Leaves && run.Whole(borrows) && m < run.Start + run.Count; m++)
            {
                if (this.outlivesMembers[m] is var mate && !ReferenceEquals(mate, origin) && this.ReadsSetAt(mate, least, borrows))
                {
                    mates.Add(mate);
                }
            }

            var meet = this.EveryEntry(CollectionsMarshal.AsSpan(into)[start..]);
            for (var i = start; i < into.Count; i++)
            {
                into[i] = into[i] with { Origin = this.ResolveReceiver(this.CompletedOrigin(into[i].Origin)) };
            }

            // Na: with no entry present in some case, value(0) is not the region's value there, so no edge claims it.
            return (OriginVariance.Covariant, some ? this.ResolveReceiver(this.CompletedOrigin(meet!)) : null);
        }
        finally
        {
            this.EndOutlivesRun(members, variables, at);
        }
    }

    // SPEC 15.3.6's table for a local region's candidate (R7-O2 A1, A4-L): the candidate of `member`'s variable (OutlivesCycles) in the
    // request over the set `cases`, whose least case has the borrows `borrows` = Fixed, read in that case's direction (CaseLowers) over the bounds of all its members
    // there (CaseSet, in its caller's range), read by RegionValue (a waiting `let` region's is CaseCandidate's, per case: LetEntries), a bound that is
    // another variable staying that variable: the meet of its upper bounds (CaseValue; none without one: "never replaced by static"), or
    // its strongest lower bound, the strongest of its chain ends (ChainCandidate; the owner's O-730 (A)), where a `let` slot has
    // the strongest its declaration recorded (CaseStrongest). An invariant position's proven equality is its upper bounds' meet where it has one
    // (an equality records both directions). A call's variables have their own reader of the table (CallCandidate), a comparison's until PLAN G2962 too (RowCandidate). Null with no candidate. `every` is an Origin that outlives the region in every case of the request; for the upper
    // bounds the meet, which a larger case only shortens where no bound leaves: its readers ask one case (LastInTurn), or the floor's (Opposite).
    private (BoundOrigin? Value, BoundOrigin? Every, bool Lowers) VarCandidate(BoundOrigin member, int variable, Koto? body, RegionCases cases)
    {
        var borrows = cases.Fixed;
        var set = this.CaseSet(member, variable, body, borrows);
        if (!this.CaseLowers(set, variable, body))
        {
            var meet = this.CaseValue(set, variable, body);
            return (meet, meet, false);
        }

        if (this.OpenInPass(variable))
        {
            throw new InvalidOperationException("A variable open in a `let` close has no case-free candidate (InternalInvariant; RS-7f c2, R-5).");
        }

        return this.ChainCandidate(member, variable, body, cases);
    }

    // SPEC 15.6.5 (D1): the numbers of the request a region's case-free value answers, clipped to its pair binders as a request is: none
    // where its variable reads its lower bounds in the case with no borrow (L_∅, CaseLowers) and, for a `var` region, at every number
    // too; else every number, no case but every case's bounds together, where the upper bounds' meet reads each entry. Its
    // case variables are its caller's range.
    private BorrowPattern EveryCase(BoundOrigin region, int variable, Koto? body)
    {
        var (run, mask) = (this.outlivesVariables[variable], this.PairMask(region));
        return !run.Lowers || mask.IsNone ? mask
            : !run.Uppers || (Lowers(BorrowPattern.None) && (!VarRegion(region) || Lowers(mask))) ? BorrowPattern.None
            : mask;

        bool Lowers(BorrowPattern borrows) => this.CaseLowers(this.CaseSet(region, variable, body, borrows), variable, body);
    }

    // SPEC 15.6.5 (D1): whether the case-free value of a member of `variable`, a `var` one, may name a fellow, which is one variable with
    // it in some cases alone (Split): one that has no value with no borrow, or may read its lower bounds; or where a bound of it leaves in a larger
    // case (Leaves). Elsewhere each fellow is read in turn in every case, and a larger case has each bound of a smaller one, so the value at
    // every number (EveryCase) is the meet of every entry.
    private bool NamesFellow(int variable, Koto? body)
    {
        var (run, names) = (this.outlivesVariables[variable], this.outlivesVariables[variable].Leaves);
        for (var m = run.Start; !run.Binders.IsNone && run.Count > 1 && !names && m < run.Start + run.Count; m++)
        {
            names = run.Lowers || this.CaseValue(this.CaseSet(this.outlivesMembers[m], variable, body, BorrowPattern.None), variable, body) is null;
        }

        return names;
    }

    // SPEC 15.6.5 (D1), 15.8.2: the meet of every upper entry of a region read in one request, `entries`, present in that request's
    // case or not; null with none. The one meet of RegionValue's case-free value where a variable may name a fellow (NamesFellow), of
    // CandidateEntries' `Opposite` and of PublishedEnd's value at a covariant position (ReadPublishedEnd). PresentMeet at All is it only for a list
    // without an exact entry (RegionCases.Absent).
    private BoundOrigin? EveryEntry(ReadOnlySpan<RegionEntry> entries)
    {
        BoundOrigin? meet = null;
        foreach (var entry in entries)
        {
            meet = meet is null ? entry.Origin : this.Meet(meet, entry.Origin);
        }

        return meet;
    }

    // SPEC 15.3.6, 8.15.2 ("each case keeps its own bounds"; PLAN G3087, G3975): the row of `region`, of `variable`, is read for every case from the one whose borrows are
    // `borrows` on, where it reads its upper bounds, `into` from `start`. A larger case parts from it where a bound leaves (Absent), which can part the region from the
    // variable that reads them, or be the last one, and where a place or a bound that is added turns the variable to its lower bounds (CaseLowers): the value there is not their meet.
    // This adds what it is there, one entry a case at most, standing in the cases with that choice of the parting binders alone (what it is there, where StandInEach asks a call's
    // region only whether it is something in each): the value it outlives in each of them (ChainCandidate), or, where it has none, the region itself, which a reader reads in turn at
    // that case. The binders of a turn are the row's (RegionBinders), as VariesBy names none of a lower bound, which gives the candidate too. False where it has no value in some
    // case, the least one included: no Origin is then one that it outlives in all.
    private bool OwnCases(BoundOrigin region, int variable, Koto? body, BorrowPattern borrows, List<RegionEntry> into, int start)
    {
        var (end, valued) = (into.Count, this.StandsAt(CollectionsMarshal.AsSpan(into)[start..], body, borrows));
        var run = this.outlivesVariables[variable];
        var parting = borrows.Beside(run.Absent | Leaving(CollectionsMarshal.AsSpan(into)[start..]) | (run.Lowers ? this.RegionBinders(region) : BorrowPattern.None));
        for (var s = BorrowPattern.None.Next(parting); !s.IsNone; s = s.Next(parting))
        {
            var lowers = this.CaseLowers(this.CaseSet(region, variable, body, borrows | s), variable, body);
            if (lowers || !this.StandsAt(CollectionsMarshal.AsSpan(into)[start..end], body, borrows | s))
            {
                var value = lowers ? this.RegionValue(region, RegionCases.Exact(borrows | s, parting)).Value : null;
                valued &= value is not null;
                into.Add(new(value ?? region, RegionCases.Exact(s, parting)));
            }
        }

        return valued;
    }

    // Whether some of `entries`, composed for `body`, stands in the case whose borrows are `borrows` (EntryIn).
    private bool StandsAt(ReadOnlySpan<RegionEntry> entries, Koto? body, BorrowPattern borrows)
    {
        var stands = false;
        foreach (var entry in entries)
        {
            stands |= this.EntryIn(entry, body, borrows);
        }

        return stands;
    }

    // SPEC 15.3.6, 8.15.2 ("Cases are never merged"): whether in each case of `cases` some of `entries` stands: asked for each choice of the binders by which
    // one leaves and that the set leaves open, as no other binder takes one away.
    private bool StandInEach(ReadOnlySpan<RegionEntry> entries, Koto? body, RegionCases cases)
    {
        var (leaving, b, stands) = (cases.Beside(Leaving(entries)), BorrowPattern.None, true);
        do
        {
            stands = this.StandsAt(entries, body, cases.Fixed | b);
        }
        while (stands && !(b = b.Next(leaving)).IsNone);
        return stands;
    }

    // SPEC 15.3.6, 15.6.5, 8.15.2 (PLAN G3078): whether `entry` of a list that BoundEntries or ValueEntries composed for `body` is there in the case of `borrows`.
    // It leaves out a region exactly where the list holds the region's value beside it, so it asks what they compose by, whether `body` reads the region as its
    // value (ValueRow). Such a region, with a value in some cases alone, stands itself only where it has none. In any other body it is a
    // fixed Origin, which stands in every case: no value stands beside it. A reader that asks the region's own row instead loses that bound.
    private bool EntryIn(RegionEntry entry, Koto? body, BorrowPattern borrows)
    {
        if (!entry.Cases.In(borrows))
        {
            return false;
        }

        if (this.ValueRow(entry.Origin, body) is not { Value: null } row)
        {
            return true;
        }

        foreach (var value in row.Published)
        {
            if (value.Cases.In(borrows))
            {
                return false;
            }
        }

        return true;
    }

    // The raw meet of the entries present in the cases whose borrows include `borrows` (BorrowPattern.PresentIn), in their order; one
    // entry: its Origin itself. Null with none. `body` is the one that the list was composed for (EntryIn): a row's own list, its region's
    // body, never the body that reads the row. The one loop of a call's open region's value (SourcesValue), of a published row's
    // (RegionValueIn, PublishedValue) and of every entry (EveryEntry).
    private BoundOrigin? PresentMeet(ReadOnlySpan<RegionEntry> entries, Koto? body, BorrowPattern borrows)
    {
        BoundOrigin? meet = null;
        foreach (var entry in entries)
        {
            if (this.EntryIn(entry, body, borrows))
            {
                meet = meet is null ? entry.Origin : this.Meet(meet, entry.Origin);
            }
        }

        return meet;
    }

    // The upper entries of `member`, of `variable`, in the case whose borrows are `borrows` (SPEC 15.3.6 :441, 8.15.2; DECISIONS R7-M285):
    // each atom BoundAtoms reads of the bounds of the members one variable with `member` in that case (its case variable, CaseSet), with
    // its bound's Condition (R1; a published value read through adds 0), but such a member's, which is the variable itself. A member of
    // `variable` outside it is a bound that is another variable of the case, read in turn (15.3.6): its own case variable's entries in
    // the case where its bound holds (the case's borrows with the bound's Condition), each under that Condition joined to its own.
    // One that reads its lower bounds there, or has no value, stays that region under its bound's Condition, as CaseValue keeps it, whose
    // own candidate its reader reads (never `member` itself, where the two are one variable there). Each case variable is read once per
    // joined cases (caseReads); the reads end, as a case's case variables form an acyclic graph and every other step adds a borrow.
    // Appended to `into`, the caller's range.
    private void UpperEntries(BoundOrigin member, int variable, Koto? body, BorrowPattern borrows, List<RegionEntry> into)
    {
        var (work, sets, at, slice) = (this.caseWork, this.caseSets.Count, this.tableAt, BorrowPattern.None);
        var leaving = borrows.Beside(this.outlivesVariables[variable].Absent);
        do
        {
            work.Add(new(member, RegionCases.Exact(slice, leaving)));
        }
        while (!(slice = slice.Next(leaving)).IsNone);
        for (var w = 0; w < work.Count; w++)
        {
            var under = work[w];
            var (reader, asked) = (under.Origin, borrows | under.Cases.Fixed);
            var set = this.CaseSet(reader, variable, body, asked);
            if (!this.caseReads.Add((set, under with { Origin = member })))
            {
                continue;
            }

            var start = into.Count;
            this.CaseAtoms(set, body, into);
            this.JoinUnder(under, borrows, into, start);
            var kept = start;
            for (var i = start; i < into.Count; i++)
            {
                var (entry, recorded) = (new RegionEntry(into[i].Origin, into[i].Cases), into[i].Recorded);
                var (atom, condition) = (entry.Origin, entry.Cases.Fixed);
                if (!this.InVariable(atom, variable))
                {
                    // SPEC 15.3.6: a `let` region that `body` reads as its value there stands beside that value (BoundEntries), which may be this variable itself:
                    // it is no entry of its own in any case of the entry.
                    if (ReferenceEquals(this.RegionValueIn(atom, body, borrows | condition), atom))
                    {
                        into[kept++] = entry with { Recorded = recorded };
                    }
                }
                else if (this.caseMembers.GetValueOrDefault((atom, asked), -1) != set)
                {
                    var fellow = this.CaseSet(atom, variable, body, borrows | condition);
                    if (!this.CaseLowers(fellow, variable, body) && this.CaseValue(fellow, variable, body) is not null)
                    {
                        work.Add(entry);
                        continue;
                    }

                    if (this.CaseSet(member, variable, body, borrows | condition) != fellow && this.caseReads.Add((~fellow, entry with { Origin = member })))
                    {
                        into[kept++] = entry;
                    }
                }
            }

            into.RemoveRange(kept, into.Count - kept);
        }

        work.Clear();
        this.caseReads.Clear();
        this.EndCaseSets(sets, at);
    }

    // SPEC 15.3.6, 8.15.2 (DECISIONS R7-M285: "Variables connected by a cycle of `outlives` relations are equal and solved as one" in each
    // Semantics case, on that case's own graph). Responsibility: the one answer to which variable `member`, of the joined `variable`
    // (OutlivesCycles, the cycles over every case's bounds), is in the case whose borrows are `borrows`, and, for a variable reading its
    // upper bounds, what its candidate there is (CaseValue). Two members are one variable in a case only where each reaches the other
    // along the bounds between members present there, and every cycle of a case's graph lies in one joined variable. Output: the case
    // variable's set, named by its first row in caseSets, its members in consecutive rows: all the members of `variable`, read from no
    // bound, where each bound between members stands (OutlivesVariable.Whole), else its set of CaseMembers'
    // partition, which grows by visits from other members. Invariant: a row holds until its caller's range ends (EndCaseSets), while no
    // value is published. Must not: be read by NamesWaiting, which reads a close's joined membership.
    private int CaseSet(BoundOrigin member, int variable, Koto? body, BorrowPattern borrows)
    {
        if (this.caseMembers.TryGetValue((member, borrows), out var set))
        {
            return set;
        }

        var run = this.outlivesVariables[variable];
        if (run.Whole(borrows))
        {
            var at = this.caseStack.Count;
            this.caseStack.AddRange(CollectionsMarshal.AsSpan(this.outlivesMembers).Slice(run.Start, run.Count));
            this.CloseCaseSet(at, borrows);
        }
        else
        {
            this.CaseMembers(member, variable, body, borrows);
        }

        return this.caseMembers[(member, borrows)];
    }

    // CaseSet's partition where a bound between members is absent: Tarjan's strongly connected sets from `region`, unvisited in the case,
    // over the bounds between members of `variable` present at `borrows`, each closed as a set (CloseCaseSet). Returns the low link.
    private int CaseMembers(BoundOrigin region, int variable, Koto? body, BorrowPattern borrows)
    {
        var (stack, atoms, own) = (this.caseStack, this.valueAtoms, this.caseMembers.Count);
        var (low, at, start) = (own, stack.Count, atoms.Count);
        this.caseMembers[(region, borrows)] = ~own;
        stack.Add(region);
        this.BoundAtoms(region, body, atoms);
        var end = atoms.Count;
        for (var i = start; i < end; i++)
        {
            if (atoms[i].Cases.In(borrows) && this.InVariable(atoms[i].Origin, variable)
                && this.caseMembers.GetValueOrDefault((atoms[i].Origin, borrows), Unvisited) is < 0 and var entry)
            {
                low = Math.Min(low, entry == Unvisited ? this.CaseMembers(atoms[i].Origin, variable, body, borrows) : ~entry);
            }
        }

        atoms.RemoveRange(start, end - start);
        if (low == own)
        {
            this.CloseCaseSet(at, borrows);
        }

        return low;
    }

    // The rows of the case variable at `set`, its members in order: a span of caseSets, which a nested read only appends past and truncates
    // back, so the set's rows read the same through it until its caller's range ends (EndCaseSets).
    private ReadOnlySpan<CaseMember> CaseRows(int set)
    {
        var end = set;
        while (end < this.caseSets.Count && this.caseSets[end].Set == set)
        {
            end++;
        }

        return CollectionsMarshal.AsSpan(this.caseSets)[set..end];
    }

    // Closes caseStack's range from `at` as one case variable at `borrows`: a row of caseSets per member, each keyed to the set's first.
    private void CloseCaseSet(int at, BorrowPattern borrows)
    {
        var set = this.caseSets.Count;
        for (var k = at; k < this.caseStack.Count; k++)
        {
            this.caseMembers[(this.caseStack[k], borrows)] = set;
            this.caseSets.Add(new(this.caseStack[k], borrows, set));
        }

        this.caseStack.RemoveRange(at, this.caseStack.Count - at);
    }

    // The end of a caller's range of case variables, the rows of caseSets from `start`, with their keys: a run nested in another removes
    // its own alone. Where the region table holds at the key the range began at (`at`), the range's upper sets first write their members'
    // request rows (HarvestCaseSets).
    private void EndCaseSets(int start, RegionTableKey at)
    {
        if (this.TableHolds() && this.tableAt == at)
        {
            this.HarvestCaseSets(start);
        }

        for (var k = start; k < this.caseSets.Count; k++)
        {
            this.caseMembers.Remove((this.caseSets[k].Member, this.caseSets[k].Borrows));
        }

        this.caseSets.RemoveRange(start, this.caseSets.Count - start);
        if (start == 0)
        {
            this.caseBounds.Clear();
        }
    }

    // SPEC 15.3.6's table (PLAN G1504): whether the case variable at `set`, of `variable`, reads its lower bounds in its case
    // (ReadsLowerBounds): its members' positions there joined (CasePosition), and whether it uses its upper bounds there (UsesUppers). The one
    // answer of every reader of a region's direction, once per set; it reads rows only, and whether they give a candidate, never a candidate.
    private bool CaseLowers(int set, int variable, Koto? body)
    {
        if (this.caseSets[set].Lowers is { } known)
        {
            return known;
        }

        var run = this.outlivesVariables[variable];
        var lowers = run.Lowers && (!this.Closing || this.VarEqual(set, body) is null);
        if (lowers && run.Uppers)
        {
            var at = this.CasePosition(set);
            lowers = ReadsLowerBounds(at, at is OriginVariance.Invariant or OriginVariance.Unused && this.UsesUppers(set, variable, body));
        }

        this.caseSets[set] = this.caseSets[set] with { Lowers = lowers };
        return lowers;
    }

    // SPEC 15.3.6 ("an invariant one uses its upper bounds for the covariant candidate, else its lower bounds for the contravariant candidate"; "No candidate":
    // "read as what the row forms from them as recorded"): whether the case variable at `set`, which may read either side, reads its upper bounds: it has
    // some there, and one of them gives it a candidate (UppersGive), or its lower bounds give it none either.
    private bool UsesUppers(int set, int variable, Koto? body)
    {
        if (this.UppersGive(set, variable, body))
        {
            return true;
        }

        var uses = this.CaseBounds(set, variable, body).Count != 0;
        for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
        {
            uses &= !this.HasCandidateBy(this.caseSets[k].Member, true, this.caseSets[k].Borrows);
        }

        return uses;
    }

    // SPEC 15.3.6: whether an upper bound of the case variable at `set` gives it a candidate: Gives, asked of the bounds from outside the variable, as a member's own
    // answer comes back to the variable through its fellow and finds the lower bounds (PLAN G3984).
    private bool UppersGive(int set, int variable, Koto? body)
    {
        var (start, count) = this.CaseBounds(set, variable, body);
        for (var i = start; !this.caseSets[set].Recorded && i < start + count; i++)
        {
            if (this.Gives(this.caseBounds[i], this.caseSets[set].Member.Body, this.caseSets[set].Borrows))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6 ("counted in each Semantics case"): the position of the case variable at `set` in its case: its members' joined (RegionRow.At).
    private OriginVariance CasePosition(int set)
    {
        var row = default(RegionRow);
        for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
        {
            row = row.Join(this.Region(this.caseSets[k].Member)?.Row ?? default);
        }

        return row.At(this.caseSets[set].Borrows);
    }

    // SPEC 15.6.5 (the owner's O-725 (a): "a region that its declaration makes equal to a `var` local's region stays that region, an inferred
    // one"): the `var` region of `body` that the case variable at `set`, with a `let` slot in a close, is equal to there, whose value the
    // variable has: its other bounds do not choose another, they are that region's (HandBounds); null with none. At a declaration, the one it
    // is bounded by both ways, each bound read as every reader of one reads it (ReadTarget), so a slot that closed before as such a region's
    // equal names that region. At the body's end, the one on its ring (VisitRing). Once per set.
    private BoundOrigin? VarEqual(int set, Koto? body)
    {
        if (this.caseSets[set].Equal is { Read: true } known)
        {
            return known.Value;
        }

        var (borrows, slot, equal) = (this.caseSets[set].Borrows, false, default(BoundOrigin));
        for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
        {
            slot |= !VarRegion(this.caseSets[k].Member);
            if (this.completedBody.IsBody)
            {
                if (!this.ringWalk.ContainsKey((this.caseSets[k].Member, borrows)))
                {
                    this.VisitRing(this.caseSets[k].Member, body, borrows);
                }

                equal ??= this.ringWalk[(this.caseSets[k].Member, borrows)].Var;
                continue;
            }

            foreach (var bound in this.Region(this.caseSets[k].Member)!.Parents)
            {
                if (equal is null && bound.Cases.In(borrows) && this.ReadTarget(bound.Origin, body, borrows) is var read &&
                    this.OwnVarRegion(read, body) && !this.DeclaredInput(read) && (!bound.Own || this.OwnEdge(read, this.caseSets[k].Member, borrows)) && Outlived(read))
                {
                    equal = read;
                }
            }
        }

        equal = slot ? equal : null;
        this.caseSets[set] = this.caseSets[set] with { Equal = (equal, true) };
        return equal;

        // Whether a member of the set is recorded to outlive `region` there.
        bool Outlived(BoundOrigin region)
        {
            for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
            {
                foreach (var target in this.Region(this.caseSets[k].Member)!.Targets)
                {
                    if (target.Cases.In(borrows) && ReferenceEquals(this.ReadTarget(target.Origin, body, borrows), region) && (!target.Own || this.OwnEdge(this.caseSets[k].Member, region, borrows)))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"), 15.4.4 (PLAN G2718): the rings of a close
    // at its body's end in the case whose borrows are `borrows`, keyed in ringWalk to their `var` region: Tarjan's strongly connected sets from
    // `region` over what each region the close reads through (ReadThrough) is recorded to outlive, by an own relation where it is an edge (OwnEdge). A waiting `let` slot holds its own
    // declaration's bounds, a `var` region every one of the body, and so does a slot on a `var`'s ring (Waited, followed once each before the
    // set would close): no other bound past a slot's declaration makes a ring. Returns the low link and, of an open set, its `var` region so
    // far, the first that is no local input of the close (DeclaredInput).
    private (int Low, BoundOrigin? Var) VisitRing(BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        var (stack, own, at, record) = (this.caseStack, this.ringWalk.Count, this.caseStack.Count, this.Region(region));
        var link = (Low: own, Var: this.OwnVarRegion(region, body) && !this.DeclaredInput(region) ? region : null);
        this.OriginProofMetrics?.CandidateStep();
        this.ringWalk[(region, borrows)] = (~own, null);
        stack.Add(region);
        for (var i = 0; record is not null && i < record.BelowCount; i++)
        {
            Follow(region, record.Below(i));
        }

        for (var k = at; link.Low == own && link.Var is not null && k < stack.Count; k++)
        {
            if (this.ringWalk[(stack[k], borrows)] is (var open, null))
            {
                this.ringWalk[(stack[k], borrows)] = (open, link.Var); // followed
                foreach (var bound in CollectionsMarshal.AsSpan(this.Region(stack[k])?.Waited))
                {
                    Follow(stack[k], bound);
                }
            }
        }

        if (link.Low != own)
        {
            return link;
        }

        for (var k = at; k < stack.Count; k++)
        {
            this.ringWalk[(stack[k], borrows)] = (own, link.Var);
        }

        stack.RemoveRange(at, stack.Count - at);
        return (own, null);

        void Follow(BoundOrigin longer, RegionEntry target)
        {
            if (target.Cases.In(borrows) && this.ReadTarget(target.Origin, body, borrows) is var read && this.ReadThrough(read, body)
                && (!target.Own || this.OwnEdge(longer, read, borrows))
                && (this.ringWalk.TryGetValue((read, borrows), out var entry) ? entry.Open : Unvisited) is < 0 and var open)
            {
                var (low, equal) = open == Unvisited ? this.VisitRing(read, body, borrows) : (~open, null);
                link = (Math.Min(link.Low, low), link.Var ?? equal);
            }
        }
    }

    // Whether the case variable at `set` holds `origin`, an atom or an operand of a meet: a bound naming the variable itself is none (SPEC
    // 15.3.6: `a outlives a`, `a outlives (a and b)`).
    private bool SetNamed(BoundOrigin origin, int set)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            if (this.caseMembers.GetValueOrDefault((origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin, this.caseSets[set].Borrows), -1) == set)
            {
                return true;
            }
        }

        return false;
    }

    // The atoms of the upper bounds of the case variable at `set` (BoundEntries), as what each gives its candidate (CaseTaking), appended to `into`. Without a
    // candidate they are its bounds as recorded, by which it is read ("No candidate", SPEC 15.3.6), though it gives another variable nothing (HasCandidateBy).
    private void CaseAtoms(int set, Koto? body, List<RegionEntry> into)
    {
        for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
        {
            this.OriginProofMetrics?.CandidateStep();
        }

        this.CaseTaking(set, false, body, into);
    }

    // SPEC 15.3.6: the upper bounds of the case variable at `set`, of `variable`, a range of caseBounds: each atom of a member's bound
    // (CaseAtoms) present in its case that names something outside the variable (a bound naming the variable itself is none). Rows only,
    // never a candidate; once per set. CaseValue's meet and CaseLowers' "an upper bound of the set is present" read it (PLAN G2199).
    private (int Start, int Count) CaseBounds(int set, int variable, Koto? body)
    {
        if (this.caseSets[set].Bounds is { } known)
        {
            return known;
        }

        var (atoms, start, first, borrows) = (this.valueAtoms, this.valueAtoms.Count, this.caseBounds.Count, this.caseSets[set].Borrows);
        this.CaseAtoms(set, body, atoms);
        var (end, recorded) = (atoms.Count, false);
        for (var i = start; i < end; i++)
        {
            if (this.EntryIn(atoms[i], body, borrows) && !(this.InVariable(atoms[i].Origin, variable) && this.CaseSet(atoms[i].Origin, variable, body, borrows) == set))
            {
                this.caseBounds.Add(atoms[i].Origin);
                recorded |= atoms[i].Recorded; // beside a bound that gives something none stands here (KeepGiving)
            }
        }

        atoms.RemoveRange(start, end - start);
        var bounds = (first, this.caseBounds.Count - first);
        this.caseSets[set] = this.caseSets[set] with { Bounds = bounds, Recorded = recorded };
        return bounds;
    }

    // SPEC 15.3.6's covariant candidate of the case variable at `set`, of `variable` (CaseSet): the meet of its members' upper bounds
    // present in its case, null with none. A bound naming the variable itself is none; one naming another case variable is that one's
    // candidate, read in turn in the same case, which closed before it (Tarjan's order), so the reads end, where it reads its upper bounds
    // and has one, else that region itself, whose own candidate its reader reads (PLAN G1929). A `let` variable equal to a `var` region is
    // that region (VarEqual). Read once per set (Read), so
    // the sets of a case cost O(the variable's bounds) (the owner's O-715 point 1: linear). It is the meet of UpperEntries' entries
    // present in the case: one read in turn under a Condition absent there stays absent, one under a present Condition is the other case
    // variable's in the same case, and Meet is the union of its atoms.
    private BoundOrigin? CaseValue(int set, int variable, Koto? body)
    {
        if (this.caseSets[set].Read)
        {
            return this.caseSets[set].Value;
        }

        var (borrows, value) = (this.caseSets[set].Borrows, !this.Closing ? null : this.VarEqual(set, body));
        var (start, count) = value is null ? this.CaseBounds(set, variable, body) : default;
        var recorded = count != 0 && this.caseSets[set].Recorded;
        for (var i = start; i < start + count; i++)
        {
            var atom = this.caseBounds[i];
            if (this.InVariable(atom, variable))
            {
                var other = this.CaseSet(atom, variable, body, borrows);
                if (!this.CaseLowers(other, variable, body) && this.CaseValue(other, variable, body) is { } read)
                {
                    (atom, recorded) = (read, recorded || this.caseSets[other].Recorded);
                }
            }

            value = this.Meet(value ?? BoundOrigin.Static, atom);
        }

        this.caseSets[set] = this.caseSets[set] with { Read = true, Value = value, Recorded = recorded };
        return value;
    }

    // The Conditions the reads of the closing reading-cycle set depend on (LetEntries' cases): those of the bounds its variables may read
    // (OutlivesVariable.Uppers, Lowers) that name one waiting open, in a close that holds a `let` slot of every one, as its readers read each other in turn,
    // and, for a variable that may read both, those its direction depends on (VariesBy). Once per close, linear in the bounds.
    private BorrowPattern CycleConditions(Koto? body)
    {
        var (conditions, every) = (BorrowPattern.None, false);
        for (var v = this.waitingStart; !every && v < this.waitingSet.Count; v++)
        {
            every = this.LetVariable(this.waitingSet[v]);
        }

        for (var v = this.waitingStart; v < this.waitingSet.Count; v++)
        {
            var run = this.outlivesVariables[this.waitingSet[v]];
            conditions |= run.Uppers && run.Lowers ? this.VariesBy(this.waitingSet[v]) : run.Binders;
            for (var m = run.Start; m < run.Start + run.Count; m++)
            {
                var record = this.Region(this.outlivesMembers[m])!;
                for (var i = 0; run.Lowers && i < record.Targets.Count; i++)
                {
                    conditions |= every || Waits(record.Targets[i].Origin, record.Targets[i].Cases.Fixed) ? record.Targets[i].Cases.Numbers | this.EntryConditions(record.Targets[i].Origin, body) : BorrowPattern.None;
                }

                foreach (var bound in run.Uppers ? this.TakenBounds(this.outlivesMembers[m]) : [])
                {
                    conditions |= every || Waits(bound.Origin, bound.Cases.Fixed) ? bound.Cases.Numbers | this.EntryConditions(bound.Origin, body) : BorrowPattern.None;
                }
            }
        }

        return conditions;

        // Whether an atom of the bound, in some case (BoundEntries), is a member of a variable waiting open.
        bool Waits(BoundOrigin bound, BorrowPattern condition)
        {
            var (atoms, start, waits) = (this.valueAtoms, this.valueAtoms.Count, false);
            this.BoundEntries(new(bound, new(condition)), body, atoms);
            for (var j = start; !waits && j < atoms.Count; j++)
            {
                waits = this.regionVariables.TryGetValue(atoms[j].Origin, out var next) && next >= 0 && this.OpenInPass(next);
            }

            atoms.RemoveRange(start, atoms.Count - start);
            return waits;
        }
    }

    // The Conditions the direction of `variable`, which may read both its bounds, depends on (CaseLowers): its members' positions' and
    // BoundConditions.
    private BorrowPattern VariesBy(int variable)
    {
        var (run, bits) = (this.outlivesVariables[variable], this.BoundConditions(variable));
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            var row = this.Region(this.outlivesMembers[m])!.Row;
            bits |= (row.Covariant.Zero ? BorrowPattern.None : row.Covariant.Binders) | (row.Contravariant.Zero ? BorrowPattern.None : row.Contravariant.Binders);
        }

        return bits;
    }

    // The binders every case's CaseSet and CaseValue of `variable` read by: those of the bounds between its members and its members' upper bounds' (RegionTable.Binders of
    // a row reading its upper bounds alone; VariesBy).
    private BorrowPattern BoundConditions(int variable)
    {
        var run = this.outlivesVariables[variable];
        var bits = run.Binders;
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            foreach (var bound in this.TakenBounds(this.outlivesMembers[m]))
            {
                bits |= bound.Cases.Numbers | this.EntryConditions(bound.Origin, this.RegionBody(this.outlivesMembers[m]));
            }
        }

        return bits;
    }

    // Whether `origin`, or an operand of it, waits and is a member of `variable` or on its reading cycle in the case (M's rs-4b rulings 7.1, 8.1).
    private bool NamesCycle(BoundOrigin origin, int variable, Koto? body, BorrowPattern borrows)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin;
            if (this.Waiting(atom) && (this.InVariable(atom, variable) ||
                this.OnCycle(atom, variable, body, borrows | BorrowPattern.All.Less(this.cycleConditions ??= this.CycleConditions(body)))))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `region`, an atom waiting in the closing set, is on the reading cycle of `variable` in the case whose borrows are `at`.
    private bool OnCycle(BoundOrigin region, int variable, Koto? body, BorrowPattern at)
        => this.CycleSet(this.outlivesMembers[this.outlivesVariables[variable].Start], body, at) is var cycle && this.regionVariables.TryGetValue(region, out var named) && named >= 0
            && this.OpenInPass(named) && this.cycleWalk.GetValueOrDefault((region, at), -1) == cycle;

    // The set of `member`, of a variable of the running run, in the partition at `borrows` (cycleWalk), walked from its variable first where
    // no walk reached it.
    private int CycleSet(BoundOrigin member, Koto? body, BorrowPattern borrows)
    {
        if (!this.cycleWalk.TryGetValue((member, borrows), out var cycle))
        {
            this.ReadingCycle(member, this.regionVariables[member], body, borrows);
            cycle = this.cycleWalk[(member, borrows)];
        }

        return cycle;
    }

    // CycleSet's walk: Tarjan's strongly connected sets from the node of `region` over the bounds read in turn at the borrows `borrows`
    // (SPEC 15.3.6), between the nodes of its completion time: the variables waiting open in the pass (FixWaiting's visits; joined membership,
    // as the reading-cycle sets) where `variable`, the region's, is one, else the body's (CycleNode) and, without a variable, the regions
    // without a candidate (HasNoChoice), each "an inner node of the chains through it" (SPEC 15.6.5): as an operand it gives its own ends (OwnEnds), so a ring
    // closes through it as through any other. Each member's edges by its case variable's direction there
    // (CaseLowers, the one direction answer): its Parents where it reads its upper bounds; where it reads its lower bounds, a waiting
    // member's Targets, any other's chain ends' meets (ChainsOf, kept ends that do not lie within it, LeadsUp: what EndsIn reads in
    // turn), each present there read at `borrows` (ReadTarget); those too of a `var` member that reads its upper bounds and has no candidate by
    // them (HasUpperCandidate, over the rows alone), as each is an operand's own end in its place. At body time the edges are every operand that
    // OwnEnds reads on (the two change together), so no value comes back to a region being read, whichever is asked first. Each member's set is
    // its root's preorder in cycleWalk at `borrows`. Linear in the edges it reaches; each member read is counted (CandidateSteps). Returns the
    // low link.
    private int ReadingCycle(BoundOrigin region, int? variable, Koto? body, BorrowPattern borrows)
    {
        var (stack, own, pass) = (this.cycleStack, this.cycleWalk.Count, variable is { } asked && this.OpenInPass(asked));
        var (low, at) = (own, stack.Count);
        var run = variable is { } its ? this.outlivesVariables[its] : default;
        stack.AddRange(variable is null ? [region] : CollectionsMarshal.AsSpan(this.outlivesMembers).Slice(run.Start, run.Count));
        var end = stack.Count;
        for (var m = at; m < end; m++)
        {
            this.cycleWalk[(stack[m], borrows)] = ~own;
            if (!pass)
            {
                this.cycleKeys.Add((stack[m], borrows));
            }
        }

        for (var m = at; m < end; m++)
        {
            this.OriginProofMetrics?.CandidateStep();
            var (member, record, lowers) = (stack[m], this.Region(stack[m])!, Lowers(stack[m]));
            for (var i = 0; lowers && pass && i < record.Targets.Count; i++)
            {
                Edge(member, record.Targets[i]);
            }

            foreach (var bound in lowers ? [] : this.TakenBounds(member))
            {
                Edge(member, bound.Entry);
            }
        }

        for (var m = at; !pass && m < end; m++)
        {
            var member = stack[m];
            if (Lowers(member) || !this.HasUpperCandidate(member, borrows))
            {
                var (atoms, start, mask) = (this.valueAtoms, this.valueAtoms.Count, this.PairMask(member));
                var set = this.ChainsOf(member, member, body, borrows & mask);
                for (var e = set.Start; e < set.Start + set.Count; e++)
                {
                    if (this.keptEnds[e].End is { Kind: OriginKind.Intersection } meet && !this.LeadsUp(meet, member, body, borrows & mask))
                    {
                        atoms.Add(new(meet));
                    }
                }

                for (var a = start; a < atoms.Count; a++)
                {
                    Edge(member, new(atoms[a].Origin));
                    for (var i = 0; i < atoms[a].Origin.Operands.Count; i++)
                    {
                        if (this.HasNoChoice(atoms[a].Origin.Operands[i], member.Body, borrows))
                        {
                            Link(atoms[a].Origin.Operands[i], null);
                        }
                    }
                }

                atoms.RemoveRange(start, atoms.Count - start);
            }
        }

        if (low == own)
        {
            for (var k = at; k < stack.Count; k++)
            {
                this.cycleWalk[(stack[k], borrows)] = own;
            }

            stack.RemoveRange(at, stack.Count - at);
        }

        return low;

        // Whether the lower bounds of `member` are read: by its case variable's direction; a region that stands gives nothing else.
        bool Lowers(BoundOrigin member) => variable is not { } of || this.CaseLowers(this.CaseSet(member, of, body, borrows), of, body);

        // The edge to the node of `atom`, whose variable is `next`: one whose set is open lowers the low link, one not reached yet is walked first.
        void Link(BoundOrigin atom, int? next)
        {
            var entry = this.cycleWalk.GetValueOrDefault((atom, borrows), Unvisited);
            low = entry >= 0 ? low : Math.Min(low, entry == Unvisited ? this.ReadingCycle(atom, next, body, borrows) : ~entry);
        }

        // A member's edge to `bound`; in a pass a `var` member's only where the bound takes part in its candidate (R2: Gives, as
        // VisitWaiting reads it).
        void Edge(BoundOrigin member, RegionEntry bound)
        {
            var read = bound.Cases.In(borrows) ? this.ReadTarget(bound.Origin, body, borrows) : null;
            for (var j = 0; read is not null && j < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); j++)
            {
                var atom = read.Kind == OriginKind.Intersection ? read.Operands[j] : read;
                if (pass && VarRegion(member) && !this.Gives(atom, member.Body, borrows))
                {
                    continue;
                }

                if (pass ? this.regionVariables.TryGetValue(atom, out var next) && next >= 0 && this.OpenInPass(next)
                    : this.CycleNode(atom, body) is { } node && (next = node) >= 0)
                {
                    Link(atom, next);
                }
            }
        }
    }

    // The partition, emptied with the table (KeepTable), so at the set's own key in a close (FixWaiting).
    private void ClearCycleWalk()
    {
        this.cycleWalk.Clear();
        this.cycleKeys.Clear();
        this.cycleConditions = null;
    }

    // SPEC 15.3.6 (RS-4b R1): whether `atom`, an operand of a meet end of `region`, lies on `region`'s reading cycle in the case whose borrows
    // are `borrows`: both are body-time nodes of the partition (CycleNode) and one set there (as OnCycle compares a close's). In a run of its
    // own (CycleNode's variables); where the table does not hold, the walk's entries are removed once read.
    private bool OnRegionCycle(BoundOrigin atom, BoundOrigin region, Koto? body, BorrowPattern borrows)
    {
        if (!FollowedIn(atom, region.Body))
        {
            return false;
        }

        var (sets, (members, variables, at)) = (this.caseSets.Count, this.BeginOutlivesRun());
        var mark = this.cycleKeys.Count; // after the run's KeepTable, which may clear the partition's body-time entries
        try
        {
            if (this.CycleNode(region, body) is not { } root || this.CycleNode(atom, body) is not { } node)
            {
                return false;
            }

            var cycle = this.CycleSet(region, body, borrows);
            if (cycle < 0)
            {
                throw new InvalidOperationException("A reading-cycle read began inside an open walk of the same partition (InternalInvariant; RS-4b R1).");
            }

            return node == root || this.cycleWalk.GetValueOrDefault((atom, borrows), -1) == cycle;
        }
        finally
        {
            Debug.Assert(mark <= this.cycleKeys.Count, "A reading-cycle read's scratch keys were cleared inside the read (InternalInvariant; RS-4b R1).");
            if (!(this.TableHolds() && this.tableAt == at))
            {
                for (var i = mark; i < this.cycleKeys.Count; i++)
                {
                    this.cycleWalk.Remove(this.cycleKeys[i]);
                }

                this.cycleKeys.RemoveRange(mark, this.cycleKeys.Count - mark);
            }

            this.EndCaseSets(sets, at);
            this.EndOutlivesRun(members, variables, at);
        }
    }

    // `origin` as a body-time node of the partition: the variable (OutlivesCycles, in the running run) of a region of `body` with a candidate
    // and an answer, not open in a pass; null otherwise.
    private int? CycleNode(BoundOrigin origin, Koto? body)
    {
        if (!CandidateRegion(origin, this.Region(origin)) ||
            (this.regionVariables.TryGetValue(origin, out var open) && open >= 0 && this.OpenInPass(open)) || this.NoAnswerYet(origin))
        {
            return null;
        }

        this.OutlivesCycles(origin, body);
        return this.regionVariables.TryGetValue(origin, out var variable) && variable >= 0 && !this.OpenInPass(variable) ? variable : null;
    }

    // The one writer of a closed outlives variable's Visit after its creation, in a close: each change is a waiting step of the table's key
    // (RegionTableKey.Waits).
    private void WaitsAt(int variable, int visit)
    {
        this.outlivesVariables[variable] = this.outlivesVariables[variable] with { Visit = visit };
        this.waitingSteps++;
    }

    // Whether `variable` waits open in the running pass: visited by FixWaiting and not closed (a `let` close's variable: VarCandidate,
    // ReadingCycle). No existence question reads it: those read a visit through Waiting alone (reachWaits).
    private bool OpenInPass(int variable)
    {
        Debug.Assert(this.reachOpen == 0, "An existence question reads a close's visits through Waiting alone (InternalInvariant; reachWaits).");
        return this.outlivesVariables[variable].Visit is >= 0 and not int.MaxValue;
    }

    // SPEC 15.3.6, 15.6.5, 8.15.2 (plan-r9 §5.3: a request over the cases above its least one; the owner's O-758, case interpretation): over
    // the cases k | s for each non-empty s within u, k | u first, then descending (BorrowPattern.Before), stopping at the first
    // case with no candidate: whether every case has one (All), and whether the request's ceiling, read in that case (LeastIn), outlives each
    // case's candidate there too (Exact). The walk's request loop (ChainCandidate), which reads each case's candidate and compares two of them
    // through `cases`.
    private (bool All, bool Exact, bool Least) RequestEnds(BorrowPattern k, BorrowPattern u, ref ChainCases cases)
    {
        var (exact, least) = (true, true);
        for (var s = BorrowPattern.None.Before(u); !s.IsNone; s = s.Before(u))
        {
            var end = cases.End(s);
            if (end.End is null)
            {
                return (false, false, false);
            }

            exact = exact && cases.Outlives(cases.LeastIn(s), end, k | s);
            least = least && (!this.valuesByCase || cases.Outlives(end, cases.LeastIn(s), k | s)); // an end read through a value per case holds in its own case alone
        }

        return (true, exact, least);
    }

    // SPEC 15.3.6's contravariant candidate of the case variable at `set`, `member`'s, of `variable`, in its case: the strongest of the
    // Targets present there of all its members (CaseTaking), each read as stored with its receivers resolved and a `let` region of `body` as its value;
    // null with none, and where it gives nothing (Giving): a region without a candidate is one of the lower bounds that a candidate is proven to outlive, and is none.
    // Where the own ones beside them leave none, the candidate of the others stays ("Own relations then join the candidate's bounds"). One naming the
    // variable itself, or a meet naming it (SetNamed), is no bound. A waiting region of another variable on
    // the reading cycle, as an atom, is not compared: it stays that variable, is no proven lower bound and is none of the other lower
    // bounds a candidate is proven to outlive (SPEC 15.3.6; the owner's O-643 (A)); nor is a fellow off the variable's cycle in the case
    // that reads its upper bounds there, as one bound is an edge both ways. One off the reading cycle there is read in turn (InTurn). None
    // where the strongest is a meet naming such a member (no value is read through a member; O-544 (b), BU-301). Once per set.
    private BoundOrigin? CaseStrongest(BoundOrigin member, int variable, Koto? body, int set)
    {
        if (this.caseSets[set].Strongest is { Read: true } known)
        {
            return known.Value;
        }

        var (borrows, bounds, start) = (this.caseSets[set].Borrows, this.valueAtoms, this.valueAtoms.Count);
        this.CaseTaking(set, true, body, bounds);
        var count = bounds.Count - start;
        var (lowers, recorded, present) = (this.originScratch.Rent(Math.Max(count, 1)), this.originScratch.Rent(Math.Max(count, 1)), 0);
        try
        {
            Compare(false);
            var ordinary = present;
            Compare(true);

            // SPEC 15.3.6 ("a bound that is another variable stays that variable, whose own candidate is read in turn"): an answered `var`
            // region (R3), or a meet naming one, read in turn (off the reading cycle: Compared) is compared by its value and is the candidate
            // as recorded, the region itself; one compared as recorded keeps the test below.
            var chosen = Strongest(present);
            chosen = chosen < 0 && ordinary != present ? Strongest(ordinary) : chosen;
            var strongest = chosen < 0 ? null : lowers[chosen];
            strongest = chosen >= 0 && !ReferenceEquals(lowers[chosen], recorded[chosen]) && this.NamesAnsweredVar(recorded[chosen]!) ? recorded[chosen]
                : strongest is not null && this.NamesWaiting(strongest) ? null : strongest;
            this.caseSets[set] = this.caseSets[set] with { Strongest = (strongest, true) };
            return strongest;
        }
        finally
        {
            bounds.RemoveRange(start, count);
            this.originScratch.Return(recorded, clearArray: true);
            this.originScratch.Return(lowers, clearArray: true);
        }

        // The present bounds of one kind, own or not, as they are compared.
        void Compare(bool own)
        {
            for (var i = start; i < start + count; i++)
            {
                if (bounds[i].Own == own && bounds[i].Cases.In(borrows) && this.ReadTarget(bounds[i].Origin, body, borrows) is var read && Compared(read) is { } bound)
                {
                    recorded[present] = read;
                    lowers[present++] = bound;
                }
            }
        }

        // The strongest of the first `ends` that gives something, -1 with none. Of equal ones one recorded as a fixed Origin is taken: a use of the slot is
        // then judged against that Origin alone, not through a region of the body too.
        int Strongest(int ends)
        {
            var chosen = this.StrongestEnd(lowers.AsSpan(0, ends), member, borrows, -1);
            var best = chosen < 0 ? 0 : Rank(chosen);
            for (var k = 0; best is 1 or 2 && k < ends; k++)
            {
                if (Rank(k) > best && this.OrderedInBody(lowers[k]!, lowers[chosen]!, member, new(borrows)))
                {
                    (chosen, best) = (k, Rank(k));
                }
            }

            return best > 1 ? chosen : -1;
        }

        int Rank(int k) => this.Giving(recorded[k]!, member.Body, borrows) is null ? 1 : FixedIn(recorded[k]!, member.Body) ? 3 : 2;

        // What `read`, a Target's, is compared as in the case; null where it is no bound there.
        BoundOrigin? Compared(BoundOrigin read)
        {
            var fellow = this.InVariable(read, variable);
            if (fellow && !this.CaseLowers(this.CaseSet(read, variable, body, borrows), variable, body))
            {
                return null;
            }

            if (read.Kind == OriginKind.Intersection)
            {
                // Row 10 (i) (RS-4b R1): a meet naming a waiting region off the reading cycle is read in turn, as such an atom is; one naming
                // a member of the cycle or a fellow is compared as recorded and is no candidate (NamesWaiting, above).
                return (this.NamesWaiting(read) || this.NamesAnsweredVar(read)) && !this.NamesCycle(read, variable, body, borrows) ? this.InTurn(read, body, borrows) : read;
            }

            return !fellow && this.NamesCycle(read, variable, body, borrows) ? null : this.InTurn(read, body, borrows); // itself, or an answered `var` region's value (R3)
        }
    }

    // SPEC 15.3.6 ("A lower bound proven to outlive every other lower bound"; "the body's Proven relations, with the premises, also prove the one they lead from to
    // outlive the other"): which of `ends`, as the lower bounds of `member`, a `let` region, are compared in the case, outlives every other (OrderedInBody, with its
    // `variable`); -1 with none. One that does replaces each held before it, and only one equal to it replaces it.
    private int StrongestEnd(ReadOnlySpan<BoundOrigin> ends, BoundOrigin member, BorrowPattern borrows, int variable)
    {
        var held = ends.Length - 1;
        for (var i = held - 1; i >= 0; i--)
        {
            held = this.OrderedInBody(ends[i], ends[held], member, new(borrows), variable) ? i : held;
        }

        for (var i = 0; held >= 0 && i < ends.Length; i++)
        {
            held = i == held || this.OrderedInBody(ends[held], ends[i], member, new(borrows), variable) ? held : -1;
        }

        return held;
    }

    // SPEC 15.3.6 ("a bound that is another variable is that variable, whose own candidate is read in turn"): `origin`, a region waiting in a
    // `let` close or a meet that names one, as its candidate in the case whose borrows are `borrows`; itself where it has none. It ends: a
    // lower reading follows no bound on its own reading cycle in the case (CaseStrongest), and a cycle of upper readings alone is one
    // variable there (CaseSet), whose value names no member of it.
    private BoundOrigin InTurn(BoundOrigin origin, Koto? body, BorrowPattern borrows)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new InTurnImage(this, body, borrows);
            return this.MeetImage(origin, ref image, out _);
        }

        // R3 (O-799 (P); G2208 ruling 1.3): an own `var`-path region with an answer (a body-end close's, waiting or closed before the
        // reader's set; at a declaration none has one) is read in turn through its one value reading, RegionValue's `var` path (its chain
        // ends for a lower reader, O-730 (A)), never the close's Targets-only CaseStrongest or CaseValue. Contract (M's G2188 rulings 8.1,
        // 9.4 (a)): a value read of a `var` region whose variable is open in the running pass reads as that variable, with no value yet;
        // tested first, before its value is read (RegionValue counts a value read of an open one: OpenPassVarReads, zero). It is this
        // prototype's rule, not 15.3.6's reading-cycle sentence (an open question on K's SPEC list): off the case's cycle 15.3.6 reads the
        // candidate in turn; no program is known to move by it.
        if (this.AnsweredVar(origin))
        {
            return this.OpenInPass(this.regionVariables[origin]) ? origin : this.Table.At(origin, new(borrows)) ?? origin;
        }

        if (!this.Waiting(origin))
        {
            return origin;
        }

        var variable = this.regionVariables[origin];
        return this.CaseCandidate(origin, variable, body, this.CaseSet(origin, variable, body, borrows)) switch
        {
            (null, _) => origin,
            (var read, var lowers) => lowers ? read : this.InTurn(read, body, borrows),
        };
    }

    // SPEC 15.3.6: the candidate of the case variable at `set`, `member`'s, of `variable`, in its case, as that case reads it (CaseLowers):
    // its strongest lower bound (CaseStrongest, Lowers) or its upper bounds' meet (CaseValue), whose own candidates a reader reads in turn;
    // null with none. The one per-case dispatch: InTurn and a `let` close's case (LetEntries) read it.
    private (BoundOrigin? Value, bool Lowers) CaseCandidate(BoundOrigin member, int variable, Koto? body, int set)
        => this.CaseLowers(set, variable, body) ? (this.CaseStrongest(member, variable, body, set), true) : (this.CaseValue(set, variable, body), false);

    private readonly struct InTurnImage(Binding binding, Koto? body, BorrowPattern borrows) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.InTurn(atom, body, borrows);
    }

    // The atoms of a region's recorded bounds as OutlivesCycles and the case variables read them, unfiltered, appended to `into` (each
    // reader reads its own range by index and removes it, as runs nest): each ordinary bound's BoundEntries, and an own relation's where it is an
    // edge (OwnEdge), from the least cases on, marked (RegionEntry.Own). Counted (CandidateSteps).
    private void BoundAtoms(BoundOrigin region, Koto? body, List<RegionEntry> into)
    {
        this.OriginProofMetrics?.CandidateStep();
        foreach (var bound in CollectionsMarshal.AsSpan(this.Region(region)?.Parents))
        {
            var start = into.Count;
            this.BoundEntries(bound.Entry, body, into);
            var end = bound.Own ? into.Count : start;
            for (var i = start; i < end; i++)
            {
                var (atom, condition) = (into[i].Origin, into[i].Cases.Fixed);
                if (this.ReadThrough(atom, body) && this.OwnEdge(atom, region, this.PairMask(region)))
                {
                    var (cases, from) = (this.leastCases, this.leastCases.Count);
                    this.LeastCases(region, condition, new OwnEdgeIn(atom, region), cases);
                    for (var k = from; k < cases.Count; k++)
                    {
                        into.Add(into[i] with { Cases = new(cases[k], into[i].Cases.Absent), Own = true });
                    }

                    cases.RemoveRange(from, cases.Count - from);
                }
            }

            into.RemoveRange(start, end - start);
        }
    }

    // SPEC 15.3.6, 8.15.2 (rule B's read with no case, RegionSolution; RS-7c): the recorded bound `bound`, present in its cases, as
    // `body` reads it in every case at once, appended to `into` as atoms with Conditions: its receivers resolved over its completion and
    // read at its Condition c (RegionValueIn: a `let` region of `body` with a published value as the meet of its entries present there, else
    // the region itself, which a reader at a case reads there), a meet as its operands, each under c; then each entry of such a
    // region absent at c, as its operands, under c joined with the entry's. Exact for an upper bound (`r <= (a and b)`
    // exactly when `r <= a` and `r <= b`); where no entry of the region is present at c, it stands itself (15.3.6). A lower
    // bound's readers here (CycleConditions, VisitWaiting) read only the set of atoms, which is the union over the cases for any row (a lower
    // row's Floor is RS-7f's). The one composition rule for reading through an earlier `let` region (RS-7f c1 moves PublishRegionValue's
    // read-through onto it). A row's one entry at None is present under every c: the bound read at None, flattened.
    private void BoundEntries(RegionEntry bound, Koto? body, List<RegionEntry> into)
    {
        var resolved = this.WaitingValue(this.ResolveReceiver(this.CompletedOrigin(bound.Origin)), body);
        var exact = this.ExactBits(resolved, body);
        var b = BorrowPattern.None;
        do
        {
            // RS-7f c2, R-6 (e): each slice b of the exact bits that can stand under the bound (all one slice where none), as up-set rows are read.
            var cases = bound.Cases.And(RegionCases.Exact(b, exact));
            if ((bound.Cases.Fixed & exact.Less(b)).IsNone && (bound.Cases.Absent & b).IsNone)
            {
                for (var a = 0; a < (resolved.Kind == OriginKind.Intersection ? resolved.Operands.Count : 1); a++)
                {
                    var atom = resolved.Kind == OriginKind.Intersection ? resolved.Operands[a] : resolved;
                    Atoms(new(this.RegionValueIn(atom, body, cases.Fixed), cases) { Recorded = this.OnlyRead(atom, body, cases.Fixed) }, into);
                    foreach (var entry in this.ValueRow(atom, body) is null ? [] : this.ValueSources(atom))
                    {
                        if (!entry.Cases.Fixed.PresentIn(cases.Fixed) && !RegionCases.Exact(b, exact).And(entry.Cases).IsEmpty)
                        {
                            Atoms(new(entry.Origin, cases.And(entry.Cases)) { Recorded = entry.Recorded }, into);
                        }
                    }
                }
            }
        }
        while (!(b = b.Next(exact)).IsNone);

        static void Atoms(RegionEntry entry, List<RegionEntry> into)
        {
            for (var k = 0; k < (entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands.Count : 1); k++)
            {
                into.Add(entry.Origin.Kind == OriginKind.Intersection ? entry with { Origin = entry.Origin.Operands[k] } : entry);
            }
        }
    }

    // SPEC 15.3.6, chapter 15 :445 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"): the outlives
    // cycle of `root`, Tarjan's strongly connected sets over the upper bounds BoundAtoms reads, whose nodes are the regions ReadThrough
    // admits and `root`. An edge to an admitted atom not yet visited visits it; one to an open atom (on outlivesStack, so in the visit's
    // set) lowers the low link; any other atom (a fixed Origin, a region not admitted, a closed variable) marks the visit Bounded, but an
    // own relation's, which is an edge alone (OwnEdge); and Always, where it stands in every case (RegionCases.IsEvery) and gives a candidate
    // (Gives, asked of the bound itself, as in UsesUppers): a bound that is present gives none by itself (SPEC 15.3.6: "uses its upper bounds for the
    // covariant candidate, else its lower bounds"). Each set closes at its root as one variable (OutlivesVariable, created fixed), its members in stack order. A root that has a variable already, a kept one (outlivesKept) included, is not visited again. A run
    // starts with an empty stack: a visit reads no candidate (BoundAtoms), so no run nests in it.
    private void OutlivesCycles(BoundOrigin root, Koto? body)
    {
        if (this.outlivesStack.Count != 0)
        {
            throw new InvalidOperationException("An outlives-cycle run started inside another run's open visit (InternalInvariant).");
        }

        if (this.regionVariables.GetValueOrDefault(root, Unvisited) == Unvisited)
        {
            this.VisitOutlives(root, body);
        }
    }

    // OutlivesCycles' visit of `region`: returns its low link, an outlivesStack position.
    private int VisitOutlives(BoundOrigin region, Koto? body)
    {
        var (stack, atoms, own) = (this.outlivesStack, this.valueAtoms, this.outlivesStack.Count);
        this.regionVariables[region] = ~own;
        stack.Add((region, false, false, false, BorrowPattern.None, BorrowPattern.None));
        var (low, bounded, always, leaves, split, absent, start) = (own, false, false, false, BorrowPattern.None, BorrowPattern.None, atoms.Count);
        this.BoundAtoms(region, body, atoms);
        var end = atoms.Count;
        for (var i = start; i < end; i++)
        {
            // An admitted atom that is no key is unvisited: in a `var` run, an own `var` region with an answer; in a close, whose forming
            // body is an own `var` region's Body (so RegionBounded is false), a local input of the declaration alone, as each waiting `let`
            // region of it is a key.
            var atom = atoms[i].Origin;
            leaves |= !atoms[i].Cases.Absent.IsNone;
            if (this.ReadThrough(atom, body) && this.regionVariables.GetValueOrDefault(atom, Unvisited) is < 0 and var entry)
            {
                var reached = entry == Unvisited ? this.VisitOutlives(atom, body) : ~entry;
                if (this.regionVariables[atom] < 0)
                {
                    (low, split, absent) = (Math.Min(low, reached), split | atoms[i].Cases.Fixed, absent | atoms[i].Cases.Absent); // a bound between members (Whole)
                    continue;
                }
            }

            if (!atoms[i].Own)
            {
                (bounded, always) = (true, always || (atoms[i] is { Recorded: false, Cases.IsEvery: true } && this.Gives(atom, region.Body, BorrowPattern.None)));
            }
        }

        // Asked of the bounds alone: a slot that exists only where a pair is a borrow (SPEC 8.1.2) has a bound in every case too, one that its
        // declaration published (OneValue) or that an adaptation's case row recorded (FitsResult): it stands in each case the slot exists in.
        always = always && this.CandidateLasts(region);
        atoms.RemoveRange(start, end - start);
        stack[own] = (region, bounded, always, leaves, split, absent);
        if (low != own)
        {
            return low;
        }

        var (variable, first, row, uppers, lowers) = (this.outlivesVariables.Count, this.outlivesMembers.Count, default(RegionRow), false, false);
        for (var k = own; k < stack.Count; k++)
        {
            var member = this.Region(stack[k].Region)?.Row ?? default;
            this.outlivesMembers.Add(stack[k].Region);
            this.regionVariables[stack[k].Region] = variable;
            (bounded, always, leaves, row) = (bounded | stack[k].Bounded, always | stack[k].Always, leaves | stack[k].Leaves, row.Join(member));
            (split, absent) = (split | stack[k].Split, absent | stack[k].Absent);
            uppers |= member.Contravariant == default || member.Covariant != default;
            lowers |= member.Covariant == default || member.Contravariant != default;
        }

        if (split.IsNone && absent.IsNone)
        {
            // One variable in every case, so its joined positions decide: each polarity alone in some case reads its own bounds, and both, or
            // none, the upper ones exactly where they give a candidate (ReadsLowerBounds; CaseLowers in each case, Always in every one).
            var (up, down) = (row.Covariant, row.Contravariant);
            var both = (up != default && down != default) || row == default;
            uppers = (!down.Zero && (up.Zero || !up.Binders.Less(down.Binders).IsNone)) || (both && bounded);
            lowers = (!up.Zero && (down.Zero || !down.Binders.Less(up.Binders).IsNone)) || (both && !always);
        }

        // The variables a close's own visits form hold its waiting `let` regions and local inputs (ReadThrough) and, at the body's end, its
        // own `var` regions with an answer: each that waits for FixWaiting (WaitsInClose) is born waiting (Waiting).
        var waits = this.VisitsInClose && this.WaitsInClose(first, stack.Count - own);
        this.outlivesVariables.Add(new OutlivesVariable(first, stack.Count - own, uppers, lowers, split, absent, leaves, waits ? -1 : int.MaxValue));
        stack.RemoveRange(own, stack.Count - own);
        return own;
    }

    // The start of an outlives-cycle run: the list counts its EndOutlivesRun returns to, and the key it began at (after KeepTable). A run
    // that begins on the kept variables where the region table does not hold (TableHolds; a new key) drops them
    // (KeepTable). Kept variables beyond the lists are a broken contract (InternalInvariant).
    private (int Members, int Variables, RegionTableKey At) BeginOutlivesRun()
    {
        if (this.outlivesKept.Variables > this.outlivesVariables.Count)
        {
            throw new InvalidOperationException("An outlives-cycle run began on kept variables the tables no longer hold (InternalInvariant).");
        }

        this.KeepTable();
        return (this.outlivesMembers.Count, this.outlivesVariables.Count, this.tableAt);
    }

    // The end of an outlives-cycle run that began at these list counts and key: a run that began below the kept variables, or on them while
    // they hold at that key, adds its closed variables to them; any other has the keys of the members it added removed and both lists
    // truncated, so the enclosing run's entries stay. O(the run's members).
    private void EndOutlivesRun(int members, int variables, RegionTableKey at)
    {
        var kept = this.outlivesKept;
        if (variables < kept.Variables || (variables == kept.Variables && this.TableHolds() && this.tableAt == at))
        {
            this.outlivesKept = (this.outlivesMembers.Count, this.outlivesVariables.Count);
            return;
        }

        for (var m = members; m < this.outlivesMembers.Count; m++)
        {
            this.regionVariables.Remove(this.outlivesMembers[m]);
        }

        this.outlivesMembers.RemoveRange(members, this.outlivesMembers.Count - members);
        this.outlivesVariables.RemoveRange(variables, this.outlivesVariables.Count - variables);
    }

    // OutlivesCycles' admission: whether a region its visit meets is read through its bounds, one variable with the regions of its cycle
    // (SPEC 15.3.6, chapter 15 :445: every member of a cycle, at whatever position): a waiting `let` region, or a `var` region of `body`
    // with an answer (RegionBounded; a cycle of definitions, which share one solved value) or, in a close, a local input of the local being
    // fixed, whose recorded bounds fix the slots it is one variable with (DeclaredInput). Any other is read as itself, an upper bound
    // outside the cycle: in a close a `var` region of the body (R7-O2 A4-L, F's B1; the owner's O-725 (a)).
    private bool ReadThrough(BoundOrigin origin, Koto? body)
        => this.Waiting(origin) || (this.OwnVarRegion(origin, body) && (this.RegionBounded(origin) || this.DeclaredInput(origin)));

    // Whether `origin` is a local input (BoundOrigin.IsLocalInput) of a local the running close fixes (ClosePending).
    private bool DeclaredInput(BoundOrigin origin)
    {
        for (var i = this.closeStart; origin.IsLocalInput && i >= 0 && i < this.pendingCloses.Count; i++)
        {
            if (ReferenceEquals(origin.Binder, this.pendingCloses[i].Region.Binder))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a `let` close runs (ClosePending): at a declaration, or at its body's end (CompletePendingCloses).
    private bool Closing => this.closeStart >= 0;

    // Whether the open visit is the running close's own: its root is a region the close fixes (ClosePending's OutlivesCycles), so the sets
    // it forms are the close's.
    private bool VisitsInClose
        => this.Closing && this.outlivesStack.Count != 0 && this.pendingIndex.TryGetValue(this.outlivesStack[0].Region, out var at) && at >= this.closeStart;

    // Whether `origin` is a region a pass is fixing that has no value fixed yet: a `let` region FixDeclaredRegions fixes unvisited or open
    // in the pass, or a member of a variable that is not closed (at a set's close, the set's members), or of a variable a close formed that
    // waits (WaitsInClose): a close decides its sets at one moment, so each is born waiting and stays so until the close ends (M 12-21
    // 02:22). Any other closed set's members have no value yet but are not waiting: their variable is created fixed (Visit int.MaxValue),
    // so an edge to them marks the visit Bounded; a pass's admission marks a `var` variable waiting.
    // An existence question that reads it says so (reachWaits), and counts a read that a run makes and undoes (reachVisits): a member of an
    // open visit, but one that makes the set a close forms wait (the rule in Binding.LocalRegions.Table.cs's Validity).
    private bool Waiting(BoundOrigin origin)
    {
        var waits = this.regionVariables.TryGetValue(origin, out var entry) && (entry < 0 || this.outlivesVariables[entry].Visit != int.MaxValue);
        this.reachWaits |= this.reachOpen != 0;
        this.reachVisits += this.reachOpen != 0 && entry is < 0 and not Unvisited && !(this.VisitsInClose && this.WaitsInClose(origin)) ? 1 : 0;
        return waits;
    }

    // Whether `atom` is a member of `variable` (the case variables, NamesWaiting).
    private bool InVariable(BoundOrigin atom, int variable) => this.regionVariables.TryGetValue(atom, out var entry) && entry == variable;

    // Whether `origin`, an atom or an operand of a meet, is a member of `variable`.
    private bool NamesVariable(BoundOrigin origin, int variable)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            if (this.InVariable(origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin, variable))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `origin` is an own `var`-path region with an answer in a running close: one a body-end close admits (R1) and reads in turn (R3).
    private bool AnsweredVar(BoundOrigin origin)
        => this.Closing && origin.Kind != OriginKind.Intersection && VarRegion(origin) && this.regionVariables.ContainsKey(origin) && this.RegionBounded(origin);

    // Whether `origin`, or an operand of it, is an answered `var` region (AnsweredVar).
    private bool NamesAnsweredVar(BoundOrigin origin)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            if (this.AnsweredVar(origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `origin`, an atom or a meet's operand, is a waiting region (CaseStrongest: an atom on the reading cycle is not compared, and a
    // strongest meet naming a waiting one is no candidate; a fellow off its case's cycle is published apart).
    private bool NamesWaiting(BoundOrigin origin)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            if (this.Waiting(origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `variable` has a `let` slot, which its close publishes (FixDeclaredRegions); a local input joined with it stays inferred
    // (SPEC 15.3.4), so a close stores nothing for it.
    private bool LetVariable(int variable)
    {
        var run = this.outlivesVariables[variable];
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            if (!VarRegion(this.outlivesMembers[m]))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `variable` waits in a close (FixWaiting): it has a `let` slot (LetVariable), which the close publishes, or a member that is an
    // own `var`-path region with an answer (RegionBounded: at its body's end, CompletePendingCloses), which the close reads in turn and
    // never publishes (SPEC 15.3.6, O-799 (P)). A local input joined with neither stays inferred, as at a declaration.
    private bool WaitsInClose(int start, int count)
    {
        for (var m = start; m < start + count; m++)
        {
            if (this.WaitsInClose(this.outlivesMembers[m]))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `member` makes the variable a close forms with it wait (WaitsInClose).
    private bool WaitsInClose(BoundOrigin member) => !VarRegion(member) || this.RegionBounded(member);

    // SPEC 15.3.6 (r2.7; RS-4b R3, "no table yet" is one fact): whether reading `origin` has no answer yet, so it stays the region: a
    // deferred atom (DeferredIn), or a local region whose bounds are incomplete (RegionBounded). It is never asked of a region whose
    // variable waits open in a pass (OpenInPass) with complete bounds (asserted), an own `var` region at its body's end apart. The one pass
    // is a `let` close (ClosePending), run while the local's body is being bound. Its members are waiting `let` slots, local
    // inputs and, at the body's end, own `var` regions, none a call region. RegionBounded's body arms are false for them at a declaration (a
    // Closure's body is classified only once bound); at the body's end the `var` regions have an answer (completedBody) and a `Pending`
    // slot has none until it is published. RegionBounded's per-region arm bounds one member, a `let` initializer slot fixed with no
    // candidate before the close (ResolveInitializerOrigins; FixedWithNoCandidate): it is no CandidateRegion (ReadsVarPath, the floor
    // fill's test too, asks none), and the close reads no ValueIn (ReadValueIn) and no PositionValue (its NoAnswer).
    private bool NoAnswerYet(BoundOrigin origin)
    {
        var none = this.DeferredIn(origin) is not null || (IsLocalRegion(origin) && !this.RegionBounded(origin));
        Debug.Assert(none || !IsLocalRegion(origin) || VarRegion(origin) || !this.regionVariables.TryGetValue(origin, out var entry) || entry < 0 || !this.OpenInPass(entry), "A `let` region open in a pass has no answer yet (RS-4b R3; O-799 (P): an own `var` region a body-end close admits has its whole body's).");
        return none;
    }

    // SPEC 15.3.6, 8.15.2 (rule B's read; RS-7d): `origin` with each region of `body` with a published value, itself or a meet's operand,
    // read as the meet of what its entries present in the case `least` give it (ValueSources, PresentMeet), raw: no completion and no receiver resolution, which
    // SuppliedAtUse and OriginAtUse apply after it (DECISIONS R4-M133); a region with no entry present there stays itself. So does one met again while its value in that
    // case is being read (readingValues; 15.3.6: a bound that names the variable itself is none), as where the case has both numbers of a binder, whose entries no case has
    // together.
    private BoundOrigin RegionValueIn(BoundOrigin origin, Koto? body, BorrowPattern least)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            if (this.ValueRow(origin, body) is not { } row)
            {
                return origin;
            }

            if (this.readingValues.Contains((origin, least)))
            {
                return origin;
            }

            this.readingValues.Add((origin, least));
            var value = this.PresentMeet(this.ValueSources(origin, least), row.Body, least);
            value = value is null ? origin : row.Value is null ? this.RegionValueIn(value, body, least) : value;
            this.readingValues.RemoveAt(this.readingValues.Count - 1);
            return value;
        }

        var image = new RegionValueImage(this, body, least);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly struct RegionValueImage(Binding binding, Koto? body, BorrowPattern least) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.RegionValueIn(atom, body, least);
    }

    // SPEC 15.3.6, 8.15.2 (RS-7f c2): the exact bits of the rows of `origin`'s regions of `body`, itself or a meet's operand (LocalRegion.Exact):
    // the bits a reader through them reads slice by slice (BoundEntries, ValueEntries).
    private BorrowPattern ExactBits(BoundOrigin origin, Koto? body)
    {
        var bits = BorrowPattern.None;
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            bits |= this.ValueRow(origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin, body)?.Exact ?? BorrowPattern.None;
        }

        return bits;
    }

    // The row of `origin` where it has a published value that `body` reads as the value (PublishedValueIn); null otherwise.
    private LocalRegion? ValueRow(BoundOrigin origin, Koto? body)
        => this.Region(origin) is var region && PublishedValueIn(origin, region, body) ? region : null;

    // SPEC 15.3.6, 15.4.4, 8.15.2 (Rule 3's equality over an up-set; RS-7a, RS-7d): a published row's value in the case `least` (All: in
    // every case), its receivers resolved and its defaults completed: the meet of its entries present there (PresentMeet, RegionValueIn's
    // raw read); null with none. An entry absent there is not read here: whether the value stands in the cases above too is AbsentAbove's proof.
    private BoundOrigin? PublishedValue(BoundOrigin origin, LocalRegion region, BorrowPattern least)
        => this.PresentMeet(this.ValueSources(origin), region.Body, least) is { } meet ? this.ResolveReceiver(this.CompletedOrigin(region.Value is null ? this.RegionValueIn(meet, region.Body, least) : meet)) : null;

    // SPEC 15.3.6, 8.15.2 (RS-7f c2, R-2 over every case): a published row's every-case end, the meet of every entry (EveryEntry: PresentMeet
    // at All), each region of its body that the meet names read in turn only where it has one value in every case (ReadsOneAbove), else itself:
    // a region it names with a value in some cases alone (an exact row's gap) is no value of every case. RegionValue's case-free value; null with no entry.
    private BoundOrigin? EveryCaseValue(BoundOrigin origin, LocalRegion region)
    {
        if (this.EveryEntry(this.ValueSources(origin)) is not { } meet)
        {
            return null;
        }

        if (region.Value is not null)
        {
            return this.ResolveReceiver(this.CompletedOrigin(meet));
        }

        var image = new EveryCaseImage(this, region.Body);
        return this.ResolveReceiver(this.CompletedOrigin(this.MeetImage(meet, ref image, out _)));
    }

    private readonly struct EveryCaseImage(Binding binding, Koto? body) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom)
            => binding.RegionValueIn(atom, body, BorrowPattern.None) is var read && binding.ReadsOneAbove(atom, body, read, RegionCases.Every) ? read : atom;
    }

    // The Conditions by which the value of a region of `body` that `origin` names, itself or an operand, differs by case: the bits a reader of that value adds to its own; of the value
    // that BoundEntries and ReadTarget read, a waiting mint's included (WaitingValue).
    private BorrowPattern EntryConditions(BoundOrigin? origin, Koto? body)
    {
        if (origin is null)
        {
            return BorrowPattern.None;
        }

        var (bits, resolved) = (BorrowPattern.None, this.WaitingValue(this.ResolveReceiver(this.CompletedOrigin(origin)), body));
        for (var k = 0; k < (resolved.Kind == OriginKind.Intersection ? resolved.Operands.Count : 1); k++)
        {
            foreach (var entry in this.ValueRow(resolved.Kind == OriginKind.Intersection ? resolved.Operands[k] : resolved, body) is { } row ? row.Published : [])
            {
                bits |= entry.Cases.Numbers;
            }
        }

        return bits;
    }

    // What a `let` region's declaration fixes (SPEC 15.3.6: "a `let` local's region has only the candidate its declaration fixes"; 15.4.4),
    // once per binding of it: the region's value (RegionValueAtUse), `value`'s entries, each under the Condition of the cases it stands in
    // (a value per case, LetCandidate), read through the earlier regions of the same body at its Condition (ValueEntries), one entry per
    // Condition (MeetEntry), each what it gives in its cases (KeepGiving), and one entry in every case where the slot has one Origin in each case it exists in (OneValue); also the
    // region's bounds so far (the bounds its declaration recorded on it before are those of the regions it names too, HandBounds). Entries that give
    // nothing are what the slot is read as without a candidate, in its own body too (15.3.6, "No candidate"; 15.6.5; GivesNothing), so a call's
    // region at several slots is one Origin (DECISIONS R7-M305), and what it outlives is judged of each. Where `value` is none (PublishWaiting,
    // ResolveInitializerOrigins), the region has no value, fixed so (FixedWithNoCandidate). A failed declaration fixes none: its record stands alone. A re-binding publishes the same region again (the same
    // slot) with its value read anew. Published as an inclusion, but as an equality where the value is the `var` region that the slot is one
    // variable with (RegionEntry.Equal; PLAN G3149) or its strongest lower bound in every case (Lower), which the slot outlives as well;
    // FixedRegion sets an equality-fixed slot's relation (LocalRegion.Equality).
    // Each call region the value names, itself or a meet's operand, is marked fixed by this declaration (LocalRegion.FixedBy: Declaration,
    // where its call did not fix it), so it is no call region still forming (OriginClasses' FormingCallRegion, read once no body is being
    // bound).
    private LocalRegion PublishRegionValue(BoundOrigin region, BoundOrigin? value, Koto evidence)
        => this.PublishRegionValue(region, value is null ? [] : [new(value)], evidence);

    private LocalRegion PublishRegionValue(BoundOrigin region, ReadOnlySpan<RegionEntry> value, Koto evidence)
    {
        var record = this.WrittenRegion(region);
        record.Body = BodyOwner(region.Binder!);
        record.Publish([], BorrowPattern.None);
        (record.Equality, record.Merged) = (false, false);
        record.FixedBy = this.RecordedFailure(region.Binder!) == BindingRequirement.None ? RegionFixing.Declaration : RegionFixing.None;
        this.regionSteps++;
        if (value.IsEmpty)
        {
            return record;
        }

        var (entries, start, exact, gives) = (this.valueAtoms, this.valueAtoms.Count, false, false);
        foreach (var entry in value)
        {
            (exact, gives) = (exact || !entry.Cases.Absent.IsNone, gives || !(entry.Recorded || this.Region(entry.Origin) is { GivesNothing: true }));
            if (!entry.Cases.Absent.IsNone)
            {
                // SPEC 15.3.6, 8.15.2 (RS-7f c2, R-1): an exact entry read through the body's earlier published regions at its own case.
                var recorded = entry.Recorded || (!entry.Lower && this.OnlyRead(entry.Origin, record.Body, entry.Cases.Fixed));
                entries.Add(entry with { Origin = this.RegionValueIn(entry.Origin, record.Body, entry.Cases.Fixed), Recorded = recorded });
                continue;
            }

            this.ValueEntries(entry, record.Body, entries, start);
        }

        if (!exact && gives)
        {
            // SPEC 15.3.6 ("What a bound gives"), in each case apart; for good only where nothing was read that waits. A list with a value of its own for some
            // cases holds what its bounds give there already (CaseTaking), and one whose every entry is known to give nothing is not asked again.
            var nothing = this.GivesNothing(region.Body, this.EveryEntry(CollectionsMarshal.AsSpan(entries)[start..])!);
            this.KeepTable();
            gives &= (!nothing && this.KeepGiving(entries, start, region.Body, BorrowPattern.None).Gives) || this.reachWaits || record.FixedBy != RegionFixing.Declaration;
        }

        for (var i = start; !exact && i < entries.Count; i++)
        {
            exact = !entries[i].Cases.Absent.IsNone;
        }

        if (!exact)
        {
            this.OneValue(entries, start, record);
        }

        for (var i = start; i < entries.Count; i++)
        {
            if (this.NamesPending(entries[i].Origin, record.Body))
            {
                // O-799 (P)
                if (this.Closing)
                {
                    throw new InvalidOperationException("A value published at a close names a `Pending` region of its body (InternalInvariant; O-799 (P), G2188 ruling 12).");
                }

                this.Hold(region);
                this.AddPendingMember(new(region, this.obligations.Count, this.formingBody, value[0].Origin, this.WaitingValue(entries[i].Origin, record.Body), evidence, null));
                entries.RemoveRange(start, entries.Count - start);
                return record;
            }
        }

        for (var i = start; !gives && i < entries.Count; i++)
        {
            for (var k = 0; k < (entries[i].Origin.Kind == OriginKind.Intersection ? entries[i].Origin.Operands.Count : 1); k++)
            {
                var atom = entries[i].Origin.Kind == OriginKind.Intersection ? entries[i].Origin.Operands[k] : entries[i].Origin;
                if (IsCallRegion(atom))
                {
                    this.WrittenRegion(atom).GivesNothing = true; // what the value of an unbounded slot names too: each later slot of the declaration reads it
                }
            }
        }

        // The range stays until the end: a nested reader appends after it and removes its own, so the span reads it as it stands.
        var end = entries.Count;
        ReadOnlySpan<RegionEntry> published = CollectionsMarshal.AsSpan(entries)[start..];
        record.Publish(published, this.MovingCases(region, record, this.EveryEntry(published)!));
        record.Equality = value is [{ Equal: true } or { Lower: true }];
        record.GivesNothing = !gives;
        this.valuesByCase |= CasedValue(record);
        Debug.Assert(this.formingBody.IsBody, "A value is published only while a body is being bound (RS-3 R2).");
        this.KeepValue(region);
        foreach (var entry in published)
        {
            for (var i = 0; i < (entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands.Count : 1); i++)
            {
                var atom = entry.Origin.Kind == OriginKind.Intersection ? entry.Origin.Operands[i] : entry.Origin;
                Debug.Assert(
                    !(SlotRegion(atom) && !VarRegion(atom) && this.Region(atom) is { FixedBy: RegionFixing.None } && !this.Waiting(atom) &&
                        this.RecordedFailure(atom.Binder!) == BindingRequirement.None),
                    "A value names a `let` slot region its declaration has not fixed (InternalInvariant): the declaration fixes every region of its initializer before a later mint reads it (FixDeclaredRegions).");
                if (IsCallRegion(atom) && this.WrittenRegion(atom) is { FixedBy: RegionFixing.None } row)
                {
                    row.FixedBy = RegionFixing.Declaration; // a region fixed at its call stays so
                }
            }
        }

        this.HandBounds(region, record, published);
        foreach (var entry in published)
        {
            this.RecordBothEnds(new(entry.Origin, evidence, entry.Cases), region, this.formingBody);
        }

        entries.RemoveRange(start, end - start);
        return record;
    }

    // SPEC 15.3.6, 8.15.2: `value`, an entry, read as `body` reads it: at its Condition (RegionValueIn), what it gives and what is only read there as
    // recorded each as one entry (ReadParts), and each entry of a region it names that is absent there, under the cases of both.
    private void ValueEntries(RegionEntry value, Koto? body, List<RegionEntry> into, int start)
    {
        var exact = this.ExactBits(value.Origin, body);
        var b = BorrowPattern.None;
        do
        {
            // RS-7f c2, R-6 (e): each slice b of the exact bits that can stand under the entry (all one slice where none), as BoundEntries reads.
            var cases = value.Cases.And(RegionCases.Exact(b, exact));
            if (!cases.IsEmpty)
            {
                var (giving, recorded) = this.ReadParts(value, body, cases.Fixed);
                foreach (var part in (ReadOnlySpan<BoundOrigin?>)[giving, recorded])
                {
                    if (part is not null)
                    {
                        this.MeetEntry(into, start, new(this.RegionValueIn(part, body, cases.Fixed), cases) { Lower = value.Lower, Recorded = ReferenceEquals(part, recorded) }, body);
                    }
                }

                for (var a = 0; a < (value.Origin.Kind == OriginKind.Intersection ? value.Origin.Operands.Count : 1); a++)
                {
                    var atom = value.Origin.Kind == OriginKind.Intersection ? value.Origin.Operands[a] : value.Origin;
                    foreach (var entry in this.ValueRow(atom, body) is { } row ? row.Published : [])
                    {
                        if (!entry.Cases.Fixed.PresentIn(cases.Fixed) && !RegionCases.Exact(b, exact).And(entry.Cases).IsEmpty)
                        {
                            this.MeetEntry(into, start, new(entry.Origin, cases.And(entry.Cases)) { Lower = value.Lower, Recorded = value.Recorded || (!value.Lower && entry.Recorded) }, body);
                        }
                    }
                }
            }
        }
        while (!(b = b.Next(exact)).IsNone);
    }

    // SPEC 15.3.6 ("To another variable's candidate it still gives nothing"): `value`, an entry, in the case whose borrows are `borrows` as two parts, the
    // meet of the operands that `body` only reads there as recorded (OnlyRead) apart from that of the others; null for none. Each is formed once from its
    // operands, and one that holds them all is the entry's own Origin.
    private (BoundOrigin? Giving, BoundOrigin? Recorded) ReadParts(RegionEntry value, Koto? body, BorrowPattern borrows)
    {
        if (value.Recorded || value.Lower || !this.OnlyRead(value.Origin, body, borrows))
        {
            return value.Recorded ? (null, value.Origin) : (value.Origin, null);
        }

        var (count, giving) = (value.Origin.Operands.Count, 0);
        var parts = this.originScratch.Rent(count);
        try
        {
            var end = count;
            for (var i = 0; i < count; i++)
            {
                var operand = value.Origin.Operands[i];
                parts[this.OnlyRead(operand, body, borrows) ? --end : giving++] = operand;
            }

            return giving == 0 ? (null, value.Origin) : (this.MeetOf(parts.AsSpan(0, giving)), this.MeetOf(parts.AsSpan(end, count - end)));
        }
        finally
        {
            this.originScratch.Return(parts, clearArray: true);
        }
    }

    // `entry` among the entries from `start`, one per set of cases: the meet of those of that set, a recorded reading apart (Recorded), as it gives nothing beside one
    // that gives (KeepGiving); none that those which stand from its Condition up hold already.
    private void MeetEntry(List<RegionEntry> entries, int start, RegionEntry entry, Koto? body)
    {
        var present = default(BoundOrigin);
        for (var i = start; entry.Cases.Absent.IsNone && i < entries.Count; i++)
        {
            var holds = entries[i].Cases.Absent.IsNone && entries[i].Recorded == entry.Recorded && this.EntryIn(entries[i], body, entry.Cases.Fixed);
            present = holds ? this.Meet(present ?? BoundOrigin.Static, entries[i].Origin) : present;
        }

        if (present is not null && ReferenceEquals(this.Meet(present, entry.Origin), present))
        {
            return;
        }

        for (var i = start; i < entries.Count; i++)
        {
            if (entries[i].Cases == entry.Cases && entries[i].Recorded == entry.Recorded)
            {
                entries[i] = entries[i] with { Origin = this.Meet(entries[i].Origin, entry.Origin) };
                return;
            }
        }

        entries.Add(entry);
    }

    // The entries from `start` as one, in every case, where the slot whose row is `record` has one Origin in each case it exists in.
    private void OneValue(List<RegionEntry> entries, int start, LocalRegion record)
    {
        var slot = record.Row.Covariant.Join(record.Row.Contravariant).Common;
        var span = CollectionsMarshal.AsSpan(entries)[start..];
        if (this.PresentMeet(span, record.Body, slot) is { } value && ReferenceEquals(value, this.EveryEntry(span)))
        {
            var recorded = true;
            foreach (var entry in span)
            {
                recorded &= entry.Recorded;
            }

            entries[start] = new(value) { Lower = span[0].Lower, Recorded = recorded };
            entries.RemoveRange(start + 1, entries.Count - start - 1);
            return;
        }

        for (var i = start; i < entries.Count; i++)
        {
            entries[i] = entries[i] with { Cases = new(entries[i].Cases.Fixed.Less(slot), entries[i].Cases.Absent) };
        }
    }

    // SPEC 15.6.5, 8.15.2 (PLAN G2514, rule D as the Middle's B3 widens it, board 12-20 11:48; DECISIONS R7-M500): the numbers of the pair
    // binders that can move `value`, the value published for `region` (row `row`; the meet of its entries, EveryEntry), which
    // LocalRegion.Publish reads for one entry with no Condition: None where the entry is one value in every case: no pair binder is in
    // scope, or the region is a local's and the entry names no Origin of a pair binder: the region is no pair layer's outer slot (its row
    // names no binder), and each atom of the entry is a fixed Origin other than a pair's outer Origin, or a region published as one value
    // in every case. A call's region keeps every binder in scope.
    private BorrowPattern MovingCases(BoundOrigin region, LocalRegion row, BoundOrigin value)
    {
        var every = this.PairMask(region);
        if (every.IsNone || region.Binder is not VariableKoto || !(row.Row.Covariant.Binders | row.Row.Contravariant.Binders).IsNone)
        {
            return every;
        }

        for (var i = 0; i < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); i++)
        {
            var atom = value.Kind == OriginKind.Intersection ? value.Operands[i] : value;
            if (atom.Kind is OriginKind.Inference or OriginKind.Unbound ? this.Region(atom) is not { OneValueInEveryCase: true } : atom is { Kind: OriginKind.Parameter, Slot: < 0 })
            {
                return every;
            }
        }

        return BorrowPattern.None;
    }

    // SPEC 15.3.6 (the owner's O-940 (A)): "where the upper bounds of a `var` local's covariant region, own relations aside, lead through upper
    // bounds alone to the region of a Borrow of a raw Place ... and to no fixed or finite Origin, ... that region is in every rule a `let`
    // local's region whose declaration fixed no candidate". So it is published as a `let` declaration publishes its regions
    // (PublishRegionValue), and every reader reads both alike. At the start of the Final pass: each bound of the region is recorded, and no
    // candidate is read yet. In the order of the rows, so a copy finds its source's answer; a body without such a Borrow asks nothing.
    private void FixRawRegions()
    {
        var (saved, regions, bodies) = (this.formingBody, this.RentRegionScratch(), (HashSet<ExecutableBody>?)null);
        foreach (var origin in this.localRegions.Keys)
        {
            if (origin.Kind == OriginKind.Anchor && this.Region(origin) is not null)
            {
                (bodies ??= new()).Add(origin.Body);
            }
            else if (SlotRegion(origin) && VarRegion(origin) && this.Region(origin) is not null)
            {
                regions.Work.Add(origin);
            }
            else if (IsPlaceRegion(origin) && this.Region(origin) is { BelowCount: not 0 } && !this.placeRoots[SourceRef.Of(origin.Binder!)].Ended && HirTables.TypeOf(origin.Binder!) is { } type && this.SummaryOf(type).Nodes.Contains(origin))
            {
                this.Record(origin.Binder!, BindingRequirement.Internal, []); // Its root's Type names it, and nobody ended the place (EndPlace).
            }
        }

        var ended = bodies is null ? null : new HashSet<BoundOrigin>();
        for (var i = 0; ended is not null && i < regions.Work.Count; i++)
        {
            if (bodies!.Contains(regions.Work[i].Body))
            {
                this.formingBody = regions.Work[i].Body;
                this.FixRawRegion(regions.Work[i], ended);
            }
        }

        this.formingBody = saved;
        this.ReturnRegionScratch(regions);
    }

    // FixRawRegions' step: `region` published with its raw value (RawValue), and so each region that a `let` declaration made equal to it.
    private void FixRawRegion(BoundOrigin region, HashSet<BoundOrigin> ended)
    {
        if (this.Region(region) is not { Published.IsEmpty: true } row || this.RawValue(region, row, ended) is not { } value)
        {
            return;
        }

        this.PublishRegionValue(region, value, region.Binder!);
        for (var i = 0; i < row.BelowCount; i++)
        {
            if (this.Region(row.Below(i).Origin) is { Published.IsEmpty: false } equal && Names(equal.Published, region))
            {
                var (kept, entries, start) = ((equal.Equality, equal.Merged), this.valueAtoms, this.valueAtoms.Count);
                entries.AddRange(equal.Published); // a copy: the publication below rewrites the row's own entries
                this.PublishRegionValue(row.Below(i).Origin, CollectionsMarshal.AsSpan(entries)[start..], region.Binder!);
                entries.RemoveRange(start, entries.Count - start);
                (equal.Equality, equal.Merged) = kept;
            }
        }
    }

    // What a `let` declaration would fix for `region`, whose row is `row`, where its upper bounds lead as FixRawRegions says in some Semantics
    // case; null elsewhere: the meet of the raw Borrows' regions and the `let` regions without a candidate that they lead to there,
    // and of its own relations' bounds ("Own relations then join"). Where a fixed or finite
    // Origin is above it in another case, it is read so there too, which only refuses more (RS-7f: a value per case). A variable above it
    // that leads to none of them, as one that a later use puts there, is no bound. A region with a published value leads where that value
    // does. `ended`: the regions asked before whose bounds lead to a fixed or finite Origin in every case; this one joins them where its own do.
    private BoundOrigin? RawValue(BoundOrigin region, LocalRegion row, HashSet<BoundOrigin> ended)
    {
        if (row.Row.Contravariant != default || row.Row.Covariant == default)
        {
            return null;
        }

        var work = new List<RegionEntry> { new(region) };
        var (seen, reached, ends) = (new HashSet<RegionEntry>(), new List<RegionEntry>(), new List<RegionEntry>());
        for (var i = 0; i < work.Count; i++)
        {
            var (origin, item) = (work[i].Origin, work[i]);
            if (!seen.Add(item))
            {
                continue;
            }

            this.OriginProofMetrics?.CandidateStep();
            if (origin.Kind == OriginKind.Intersection)
            {
                work.AddRange(origin.Operands.Select(x => item with { Origin = x }));
            }
            else if (this.Stands(origin, region.Body, null))
            {
                reached.Add(work[i]);
            }
            else if (origin.Kind != OriginKind.Inference || !FollowedIn(origin, region.Body) || ended.Contains(origin))
            {
                if (item is { Cases.IsEvery: true })
                {
                    ended.Add(region);
                    return null;
                }

                ends.Add(item);
            }
            else if (this.Region(origin) is { } at)
            {
                foreach (var entry in at.Published)
                {
                    this.FollowUnder(item, entry, work);
                }

                foreach (var bound in at.Published.IsEmpty ? at.Parents : [])
                {
                    if (!bound.Own)
                    {
                        this.FollowUnder(item, bound.Entry, work);
                    }
                }
            }
        }

        reached.RemoveAll(x => ends.Exists(end => x.Cases.Within(end.Cases)));
        if (!reached.Exists(static x => x.Origin.Kind == OriginKind.Anchor))
        {
            return null;
        }

        var value = reached.Aggregate(BoundOrigin.Static, (met, x) => this.Meet(met, x.Origin));
        foreach (var parent in CollectionsMarshal.AsSpan(row.Parents))
        {
            value = parent.Own ? this.Meet(value, this.ReadTarget(parent.Origin, row.Body, BorrowPattern.None)) : value;
        }

        return value;
    }

    // SPEC 15.3.6 ("Each variable's other bounds are then checked against its candidate"), 15.6.5 (the owner's O-725 (a)): from its
    // publication on, `region`'s own body reads `value` in its place, so a relation recorded on it before is one on the regions of the body
    // that `value` names, and is recorded there too: each Origin it outlives, one that `value` outlives (RecordRegionTarget), and, where
    // `value` is one region in each case it has an Origin in, each Origin that outlives it, one that outlives that region; each in its cases joined
    // with the entry's (8.15.2). What was supplied at `region`, or at a meet that names it and not the source, goes on to that value too (15.8.2; RecordSupply), as what only checks `region` does at either end (RecordChecked). Must not: leave a bound on `region` alone, where no
    // walk from another region reaches it (BoundAtoms, CaseStrongest and ChainsOf read a published value). A comparison's later bound names the
    // value itself where `region` equals it (EqualValue), and is handed on where it is recorded where `region` may lie inside it
    // (RecordRegionTarget). Of a call's region that waited for its body's end, a later bound stands beside those that the call recorded (AtCall): HandUnread hands it on.
    private void HandBounds(BoundOrigin region, LocalRegion record, params ReadOnlySpan<RegionEntry> values)
    {
        foreach (var value in values)
        {
            for (var i = 0; i < record.BelowCount; i++)
            {
                var target = record.Below(i);
                if (!ReferenceEquals(target.Origin, value.Origin))
                {
                    this.RecordRegionTarget(value.Origin, target with { Cases = target.Cases.And(value.Cases) }, null, this.formingBody);
                }
            }
        }

        var above = record.ForCandidate.Parents;
        for (var i = 0; i < above.Count; i++)
        {
            this.HandBound(region, values, above[i], this.formingBody);
        }

        this.HandUnread(record);
        foreach (var value in values)
        {
            if (record.OnlyChecked)
            {
                this.MarkChecked(value.Origin);
            }

            for (var i = 0; i < record.CheckedTargets?.Count; i++)
            {
                this.RecordCheckedTarget(value.Origin, record.CheckedTargets[i], region.Body);
            }
        }

        var asked = default(BoundOrigin); // whose ends supplyTargets has: one read for all that is supplied there
        for (var i = 0; i < record.Supplied?.Count; i++)
        {
            var (entry, named) = record.Supplied[i];
            if (named?.Operands.Contains(entry.Origin) == true)
            {
                continue; // it outlives the meet whatever the other slots hold; an Array literal of n nodes puts each at the meet of all (PLAN G2654)
            }

            if (!ReferenceEquals(asked, named ?? region))
            {
                this.SupplyTargets(asked = named ?? region);
            }

            foreach (var (end, cases, meet, value) in this.supplyTargets)
            {
                this.RecordSupply(entry with { Cases = entry.Cases.And(cases) }, end, meet, value, region.Body);
            }
        }
    }

    // SPEC 15.6.5 ("a relation on the Origin so obtained"), 8.15.2 (PLAN G3087): `bound`, an upper bound of `region`, whose value is `values`, goes on to each region
    // of the body that the slot is in some case, in the cases where the slot is it alone (AloneCases), which the recorded bound carries; where it is a meet alone, to that meet's operands (RecordOperands).
    // One that the region has as an own relation stays that: it helped to choose the value, and gives it no candidate (15.3.6).
    private void HandBound(BoundOrigin region, ReadOnlySpan<RegionEntry> values, RegionBound bound, ExecutableBody body)
    {
        foreach (var entry in values)
        {
            var (value, meet) = (entry.Origin, entry.Origin.Kind == OriginKind.Intersection);
            if (meet || (FollowedIn(value, body) && !this.FixedAtCall(value) && !ReferenceEquals(value, bound.Origin)))
            {
                var (cases, start) = (this.aloneCases, this.aloneCases.Count);
                this.AloneCases(values, entry with { Cases = bound.Cases.And(entry.Cases) }, this.Region(region)!.Body, cases);
                var end = cases.Count;
                for (var i = start; i < end; i++)
                {
                    var placed = bound with { Cases = cases[i], Own = bound.Own || this.HasOwn(value, bound.Origin, cases[i]) };
                    if (meet)
                    {
                        this.RecordOperands(placed, value, region, body);
                    }
                    else
                    {
                        this.RecordBothEnds(placed, value, body);
                    }
                }

                cases.RemoveRange(start, end - start);
            }
        }
    }

    // Whether `source` bounds `region` as an own relation (RegionBound.Own) in all of `cases`.
    private bool HasOwn(BoundOrigin region, BoundOrigin source, RegionCases cases)
    {
        foreach (var bound in CollectionsMarshal.AsSpan(this.Region(region)?.Parents))
        {
            if (bound.Own && ReferenceEquals(bound.Origin, source) && cases.Within(bound.Cases))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.5, 8.15.2: the cases of `entry`, of the published row `values`, composed for `body`, where the row's slot is that entry's Origin alone, appended to
    // `into`: those where it is there, less those where another entry is there whose Origin the meet would add.
    private void AloneCases(ReadOnlySpan<RegionEntry> values, RegionEntry entry, Koto? body, List<RegionCases> into)
    {
        var start = into.Count;
        foreach (var other in values)
        {
            for (var k = 0; k < (other.Origin.Kind == OriginKind.Intersection ? other.Origin.Operands.Count : 1); k++)
            {
                var atom = other.Origin.Kind == OriginKind.Intersection ? other.Origin.Operands[k] : other.Origin; // one of a meet may stand beside its own value alone
                if (!ReferenceEquals(this.Meet(entry.Origin, atom), entry.Origin))
                {
                    this.PresentCases(other with { Origin = atom }, body, into);
                }
            }
        }

        var own = into.Count;
        this.PresentCases(entry, body, into);
        for (var i = start; i < own; i++)
        {
            RegionCases.Except(into, own, into[i], BorrowPattern.None);
        }

        into.RemoveRange(start, own - start);
    }

    // The cases where `entry`, of a list composed for `body`, is there (EntryIn's question, asked for every case at once), appended to `into`.
    private void PresentCases(RegionEntry entry, Koto? body, List<RegionCases> into)
    {
        var start = into.Count;
        if (entry.Cases.StandsFrom(BorrowPattern.None))
        {
            into.Add(entry.Cases);
        }

        foreach (var value in this.ValueRow(entry.Origin, body) is { Value: null } row ? row.Published : [])
        {
            RegionCases.Except(into, start, value.Cases, BorrowPattern.None);
        }
    }

    // SPEC 15.4.4, 15.6.5 (O-799 (P), O-747 (A); M's G2188 rulings 7 and 9.1): once a close has published every value, each relation of
    // the body formed after a closed declaration waited records the ends that named that declaration's regions, which took no entry then
    // (RecordBound, RecordRegionTarget: no entry past the declaration's), now read at its use as a relation formed after the value is
    // (SuppliedAtUse): the target's side (RecordRegionParent) where it is the shorter end, the source's (RecordRegionTarget) where it is the
    // longer one. Its other end was recorded once, at formation, and is not read again. A comparison's row is gated first (O-400 (b):
    // ComparedRowHolds, at the close, as the value is chosen there). No row is added or rebuilt. One that only checks (OnlyChecks) bounds neither end; the value has it (HandBounds).
    private void RecordAfterClose()
    {
        for (var r = this.pendingCloses[this.closeStart].Rows; r < this.obligations.Count; r++)
        {
            var row = this.obligations[r];
            if (row is not { Kind: BindingObligationKind.OriginOutlives, OnlyChecks: false, Longer: { } longer, Shorter: { } shorter } || row.Body != this.formingBody)
            {
                continue;
            }

            var (atLonger, atShorter) = (WaitedAt(longer, r), WaitedAt(shorter, r));
            if (!(atLonger || atShorter) || !this.ComparedRowHolds(row))
            {
                continue;
            }

            var bound = this.BoundOf(row);
            var (source, target) = (this.SuppliedAtUse(longer, row), this.SuppliedAtUse(shorter, row));
            End(source, target, shorter, atLonger, atShorter);
            if (row.Equality)
            {
                End(target, source, longer, atShorter, atLonger);
            }

            void End(BoundOrigin from, BoundOrigin to, BoundOrigin named, bool atFrom, bool atTo)
            {
                if (!ReferenceEquals(from, to))
                {
                    if (atTo)
                    {
                        this.RecordRowParent(row, bound with { Origin = from }, to, named);
                    }

                    if (atFrom)
                    {
                        this.RecordRegionTarget(from, bound.Entry with { Origin = to }, row.Use, row.Body);
                    }
                }
            }
        }

        // Whether `origin`, or an operand of it, names a slot region of a declaration the running close fixes that waited when row `r` was
        // formed (formed at or after its close's count, Rows): a region with no entry past its declaration then.
        bool WaitedAt(BoundOrigin origin, int r)
        {
            for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
            {
                var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin;
                if (this.pendingIndex.TryGetValue(atom, out var i) && i >= this.closeStart && r >= this.pendingCloses[i].Rows && !Initializes(this.obligations[r].Use, atom.Binder!))
                {
                    // Debug: a member is published before its rows are replayed (ClosePending), so it takes its entries as dev's value would.
                    Debug.Assert(this.Region(atom) is { FixedBy: not RegionFixing.Pending }, "A replayed end names a region its close published (RecordAfterClose; G2188 ruling 9.1).");
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6 ("What a bound gives"), 15.4.4: whether `value`, what a slot of `body` is read as, gives nothing for a reason that its rows alone show: it leads
    // through open regions of calls alone, each read by its upper bounds in every case. A call's bounds are complete before a declaration publishes
    // (R7-M170, R7-M278), and the existence walk follows those and no others (Meets, Expand), so it need not be asked (KeepGiving). Nearest first, each atom
    // once, counted (CandidateSteps).
    private bool GivesNothing(ExecutableBody body, BoundOrigin value)
    {
        var work = this.regionWork;
        work.Clear();
        this.regionVisited.Clear();
        work.Add(value);
        for (var at = 0; at < work.Count; at++)
        {
            var origin = work[at];
            if (!this.regionVisited.Add(origin))
            {
                continue;
            }

            if (origin.Kind == OriginKind.Intersection)
            {
                work.AddRange(origin.Operands);
                continue;
            }

            var row = this.Region(origin);
            if (!IsCallRegion(origin) || (this.NodeOf(origin, body) & RelationNode.Inner) == RelationNode.None ||
                row is { Published.IsEmpty: false } || (row is not null && (row.Row.Contravariant != default || !(row.Row.Covariant.Zero || row.Row == default))))
            {
                return false;
            }

            this.OriginProofMetrics?.CandidateStep();
            for (var i = 0; row is not null && i < row.Parents.Count; i++)
            {
                if (!row.Parents[i].Own)
                {
                    work.Add(this.ResolveReceiver(this.CompletedOrigin(row.Parents[i].Origin)));
                }
            }
        }

        return true;
    }

    // SPEC 15.3.6, 15.4.4, 15.6.5: the region at `slot` of `owner`'s Type (LocalRegionSlot, at `row`) whose value its declaration fixes,
    // `value` published as that value (PublishRegionValue), as it is declared at `evidence`: a `let` local's slot (LocalBorrowType, InferLocalOrigins) and the layer a
    // `let` Pattern binding's or for slot's reach adds (BindingTypeOf, PLAN G922), and a Subject borrowed in place (SubjectRegion, PLAN
    // G922 tws). The one mint and publish of such a region.
    private BoundOrigin ValuedRegion(Koto owner, int slot, RegionRow row, BoundOrigin value, Koto evidence)
    {
        var region = this.LocalRegionSlot(owner, slot, row);
        this.PublishRegionValue(region, this.DeclaredAtUse(value, evidence), evidence);
        return region;
    }

    // pendingCloses' one writer: `member` appended; a region already waiting is a broken contract (Add throws).
    private void AddPendingMember(PendingMember member)
    {
        this.pendingIndex.Add(member.Region, this.pendingCloses.Count);
        this.pendingCloses.Add(member);
        this.waitingSteps++;
    }

    // SPEC 15.4.4, 23.1.2: `part`, the value of an assignment that initializes `local`, failed or rests, so each slot of the local that waits is bounded by the image
    // that a failed initializer gives it (RestingSlot): what reads the slot rests there, and the bound of another assignment is judged by itself.
    private void RestAssigned(VariableKoto local, Koto part)
    {
        foreach (var member in this.pendingCloses)
        {
            if (member is { Value: null, Region: var region } && ReferenceEquals(region.Binder, local))
            {
                var image = this.RestingSlot(local, region.Slot, part);
                this.RecordBound(image, region, part, BorrowPattern.None, this.formingBody, false);
                this.RecordRegionTarget(region, new(image), part, this.formingBody);
            }
        }
    }

    // pendingCloses' one remover, at a close's end: the entries from `start` on whose regions it published; one that waits keeps its order.
    private void RemovePublishedMembers(int start)
    {
        var kept = start;
        for (var i = start; i < this.pendingCloses.Count; i++)
        {
            var member = this.pendingCloses[i];
            if (this.Region(member.Region) is { FixedBy: RegionFixing.Pending })
            {
                this.pendingIndex[member.Region] = kept;
                this.pendingCloses[kept++] = member;
            }
            else
            {
                this.OriginProofMetrics?.CloseMember();
                this.pendingIndex.Remove(member.Region);
            }
        }

        this.pendingCloses.RemoveRange(kept, this.pendingCloses.Count - kept);
    }

    // A member of a `Pending` close (pendingCloses; M's G2188 ruling 12): a waiting region with the obligation count at its entry (Rows: the
    // body's later relations, replayed once it is published), its body, and, for a region minted from a `Pending` one in
    // PublishRegionValue, its value, the Origin a bound that names it reads until then (Read: names no mint, WaitingValue) and its evidence
    // (null for a declaration's slot, whose value FixWaiting chooses) and FixedRegion's local (its equality kind, FixedKind).
    private readonly record struct PendingMember(BoundOrigin Region, int Rows, ExecutableBody Body, BoundOrigin? Value, BoundOrigin? Read, Koto? Evidence, Koto? Fixed);

    // SPEC 15.3.6 ("In the body that declares the local ... a bound that is that region is instead that candidate"): a bound as `body` reads
    // it, with each waiting region of `body` minted from a `Pending` one (PendingMember.Read), itself or a meet's operand, read as the value
    // it waits to publish: the regions that value names, read in turn as any bound is. So a slot bounded by a mint needs no answer of the
    // mint's at the body's end. Any other nested body reads an enclosing body's mint as itself, a fixed Origin equal to its candidate
    // (15.6.5), as it reads one with a published value (ReadsAsValue, ValueRow's test).
    private BoundOrigin WaitingValue(BoundOrigin origin, Koto? body)
    {
        if (this.pendingCloses.Count == 0)
        {
            return origin;
        }

        var image = new WaitingValueImage(this, body);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly struct WaitingValueImage(Binding binding, Koto? body) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom)
            => binding.pendingIndex.TryGetValue(atom, out var at) && binding.pendingCloses[at].Read is { } read && ReadsAsValue(atom, binding.Region(atom)!, body) ? read : atom;
    }

    // F1 (SPEC 15.3.6, 15.4.4; O-799 (P), M's G2188 ruling 17): whether a value formed from `atom`, an atom of a bound its set has visited
    // (a lower bound where `lower`), needs an answer the close does not have. A lower reader compares its bounds by value, so an own `var`
    // region read as an atom (no answer until its body's relations are complete: ReadThrough does not admit it); every reader reads a `let`
    // region of its body through its value, so one that is `Pending` and not of an open set: an earlier declaration's, or a set of this one
    // that waits. An upper reader keeps a `var` region as recorded and needs none. A nested body reads an enclosing `Pending` region as an
    // enclosing region, fixed there with no answer yet (NoAnswer, the deferral fact), so a nested close never waits for another body (M's
    // ruling 4.1).
    private bool Unanswered(BoundOrigin atom, bool lower, Koto? body)
        => (lower && this.OwnVarRegion(atom, body) && !this.ReadThrough(atom, body)) || (this.NamesPending(atom, body) && !this.Waiting(atom));

    // Whether `origin`, or an operand of it, is a `Pending` region of `body`.
    private bool NamesPending(BoundOrigin origin, Koto? body)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin;
            if (this.Region(atom) is { FixedBy: RegionFixing.Pending } && ReferenceEquals(this.RegionBody(atom), body))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.4.4, 15.3.6 (R7-O2 A4-L): `local`'s declaration fixes its regions once its last bound is recorded (BindVariableCore: after
    // its fit and its Type's well-formedness, in its declaring body). (a) An equality of two of its open slots that the
    // clauses of its declared Types make (OriginDeclaration.Equal), of which SubstituteOriginEqualities substitutes neither, is recorded as a
    // region bound, `let` or `var` alike: both relations, so the two are one variable (15.3.6; DECISIONS R7-M303). It is stamped as
    // AddObligation stamps a row, with no obligation: the clauses are the Type's occurrence's (AddTypeClauseObligations). (b) A `let`
    // local's regions that have no value, of either declaration, each once: the slots its written Type
    // omits (InferLocalOrigins), and the Origins its initializer infers (initializerOrigins, ResolveInitializerOrigins), are published in one
    // close with their candidates (VarCandidate), complete at the declaration (15.4.4), or fixed with none (FixedWithNoCandidate; DECISIONS
    // R4-M112, R7-M305); a failed declaration's are fixed by the same close, which gives them no value (PublishRegionValue), so their readers
    // rest on the failure. (c) Its waiting regions' outlives cycles are read first (OutlivesCycles from each in turn; its variables then wait).
    // Waiting variables whose candidates read each other, a reading cycle (a strongly connected set over the bounds VarCandidate reads;
    // FixWaiting), are each their own variable, a bound that is another member staying that variable and no proven lower bound (the
    // owner's O-544 (b)) and not compared among the other lower bounds (O-643 (A)); the sets close sinks first and each set's candidates
    // are read before any is published, so a value names no region with a value (the invariant above) and the result is the same in
    // every slot order. It is not reentrant: ReadThrough and Waiting read the per-declaration table (regionVariables) that this call
    // fills and, at its end, removes (EndOutlivesRun), so no call may start while another declaration's fix runs.
    // Without an initializer, the local's assignments count as it (15.4.4; Initializes), so its bounds are complete at the body's end alone: each of its
    // regions waits for that close (CompletePendingCloses), and none runs here.
    private void FixDeclaredRegions(VariableKoto local)
    {
        var declaration = this.originDeclarations.GetValueOrDefault(local);
        if (declaration is not null)
        {
            foreach (var (longer, shorter) in declaration.Equal)
            {
                this.RecordLocalRegionBound(this.Stamped(new(BindingObligationKind.OriginOutlives, local, BindingDeadline.BodyOrigins, null, longer, shorter, Equality: true)));
            }
        }

        var start = this.pendingCloses.Count;
        if (declaration is not null)
        {
            foreach (var (_, region) in declaration.SubstitutionPairs)
            {
                if (SlotRegion(region) && !VarRegion(region) && ReferenceEquals(region.Binder, local) && this.Region(region) is { Published.IsEmpty: true, FixedBy: not RegionFixing.Pending })
                {
                    this.AddPendingMember(new(region, this.obligations.Count, this.formingBody, null, null, null, null));
                }
            }
        }

        if (this.initializerOrigins.TryGetValue(local, out var initializer))
        {
            foreach (var (_, region) in initializer.SubstitutionPairs)
            {
                if (SlotRegion(region) && !VarRegion(region) && ReferenceEquals(region.Binder, local) && this.Region(region) is { FixedBy: RegionFixing.None } && !this.pendingIndex.ContainsKey(region))
                {
                    this.AddPendingMember(new(region, this.obligations.Count, this.formingBody, null, null, null, null));
                }
            }
        }

        if (local.InitializerKoto is null)
        {
            for (var i = start; i < this.pendingCloses.Count; i++)
            {
                this.Hold(this.pendingCloses[i].Region);
            }
        }
        else if (this.pendingCloses.Count > start)
        {
            this.ClosePending(start);
        }
    }

    // The close of the `let` declarations pendingCloses holds from `start` on (SPEC 15.3.6, 15.4.4; O-758 (B): one candidate rule, two
    // completion times; O-799 (P)): one reading-cycle pass over their waiting regions and local inputs. At a declaration it is that
    // declaration's alone; at its body's end (CompletePendingCloses) every waiting one of the body's, so a reading cycle through a `var`
    // region and a later declaration is read in no order. A reading set whose values need an answer that has not formed (Unanswered) waits
    // (HoldWaiting) and stays in pendingCloses; any other is published (FixWaiting) and leaves it. It writes nothing into a call's value: an entry that
    // names a `var`'s region keeps the name, whose own candidate a reader reads in turn from the body's end on. It is not reentrant: ReadThrough and
    // Waiting read the per-close table (regionVariables) that this call fills and, at its end, removes (EndOutlivesRun).
    private void ClosePending(int start)
    {
        Debug.Assert(this.formingBody.IsBody, "A close runs only while its body is being bound: the key names its steps there alone (RegionTableKey).");
        this.regionSteps++; // no row of before is read in the close, nor one of it after (below)
        var (table, (members, variables, at), body) = (this.regionVariables, this.BeginOutlivesRun(), BodyOwner(this.pendingCloses[start].Region.Binder!));
        this.closeStart = start;
        try
        {
            for (var i = start; i < this.pendingCloses.Count; i++)
            {
                if (this.pendingCloses[i] is { Value: null, Region: var region })
                {
                    this.waitingSteps += table.TryAdd(region, Unvisited) ? 1 : 0; // a closing region waits (RegionTableKey.Waits)
                }
            }

            for (var i = start; i < this.pendingCloses.Count; i++)
            {
                if (this.pendingCloses[i] is { Value: null, Region: var region } && table.GetValueOrDefault(region) == Unvisited)
                {
                    this.OutlivesCycles(region, body);
                }
            }

            for (var i = start; i < this.pendingCloses.Count; i++)
            {
                if (this.pendingCloses[i] is { Value: null, Region: var region } && table.TryGetValue(region, out var variable) && this.outlivesVariables[variable].Visit < 0)
                {
                    this.FixWaiting(variable, body);
                }
            }

            // M's G2188 ruling 12 (rescope2 §1): each region minted from a `Pending` one waited in PublishRegionValue (a capture slot, a
            // Pattern layer, a Subject, FixedRegion's slot with its kind); now that every value it reads is published, it is published
            // once, read through, in formation order. A declaration's close holds none: its pendingCloses are its slots alone.
            for (var i = start; i < this.pendingCloses.Count; i++)
            {
                if (this.pendingCloses[i] is { Value: { } value, Region: var region } mint)
                {
                    var published = this.PublishRegionValue(region, value, mint.Evidence!);
                    if (mint.Fixed is { } local)
                    {
                        this.FixedKind(published, value, local);
                    }
                }
            }

            // Once every value of the pass is chosen and published, so that no choice read a later relation: the body's later relations
            // over them, recorded from their own rows (RecordAfterClose).
            this.RecordAfterClose();

            this.RemovePublishedMembers(start);
        }
        finally
        {
            this.closeStart = -1;
            this.waitingSet.Clear();
            this.waitingCandidates.Clear();
            this.ringWalk.Clear();
            this.waitingEntries.Clear();
            this.waitingVisits = 0;
            this.regionSteps++;
            this.EndOutlivesRun(members, variables, at);
        }
    }

    // SPEC 15.3.6, 15.4.4, 15.6.5 (O-799 (P): "the choice and publication may wait until the body's relations are complete"): the closes
    // of the body being bound that wait, moved behind the others in their order and closed as one pass now that its relations are complete.
    // The order at a body's end: its waiting closes, then its waiting calls (SolveWaitedCalls), as a close gives a call that waits for its region the value it reads, while a close
    // reads a call's region that waits by what the call recorded (ForCandidate; PLAN G3240). Its nested signatures' rows are settled before each of the two, as a row that is the body's
    // bounds a region that they read, and after the last, as a value that these publish can move another region's (SettleSignatureRows; SPEC 15.3.4, 15.6.5).
    // Called once, by LeaveBody, the one exit of a body, while the body is still being bound (PublishRegionValue's RS-3 R2) and before any
    // reader takes it as bound (a Closure's ClassifyReceiver, the enclosing body's reads). Its own
    // `var` regions have answers here (completedBody, RegionBounded), so the pass admits them (ReadThrough) and none waits again.
    private void CompletePendingCloses()
    {
        var settled = this.SettleSignatureRows();
        var (start, count) = (0, this.pendingCloses.Count);
        for (var i = 0; i < count; i++)
        {
            var member = this.pendingCloses[i];
            if (member.Body == this.formingBody)
            {
                this.pendingCloses.Add(member);
            }
            else
            {
                this.pendingCloses[start++] = member;
            }
        }

        this.pendingCloses.RemoveRange(start, count - start);
        if (start != this.pendingCloses.Count)
        {
            for (var i = 0; i < this.pendingCloses.Count; i++)
            {
                this.pendingIndex[this.pendingCloses[i].Region] = i;
            }

            for (var r = this.pendingCloses[start].Rows; r < this.obligations.Count; r++)
            {
                var row = this.obligations[r];
                if (InnerBoundEnd(row) is { } slot && this.pendingIndex.TryGetValue(slot, out var at) && at >= start && Initializes(row.Use, slot.Binder!) && this.PublishedBound(row) is { } published)
                {
                    this.RecordInitializerBound(slot, published, row.Use, row.Cases.Fixed, row.Own); // SPEC 15.4.4: inside an assignment as inside an initializer; this body reads a `let` slot as its value, so it needs no row.
                }
            }

            var saved = this.completedBody;
            this.completedBody = this.formingBody;
            try
            {
                this.ClosePending(start);
            }
            finally
            {
                this.completedBody = saved;
            }

            if (this.pendingCloses.Count != start)
            {
                throw new InvalidOperationException("A close waited at its body's end (InternalInvariant; O-799 (P)).");
            }

            this.AddOwnAtomRows(); // SPEC 15.3.6: each is checked against the value that its slot has now.
            settled = this.SettleSignatureRows();
        }

        if (this.waitedRegions.ContainsKey(this.formingBody))
        {
            this.SolveWaitedCalls();
            settled = this.SettleSignatureRows();
        }

        if (settled)
        {
            this.signatureRows.Remove(this.formingBody); // The signatures prove what is left. A row without an answer stays, for CheckPendingCloses.
        }
    }

    // One waiting variable's visit in a close's reading-cycle pass (ClosePending; Tarjan's strongly connected sets over the
    // variables, the reading cycles): the variable is the root of a set of its own until a bound reaches below it. The visit follows the
    // bounds CaseCandidate reads (SPEC 15.3.6) in some case, for every member: the upper bounds where the variable may read them
    // (OutlivesVariable.Uppers) and the lower ones where it may read them (Lowers). The root closes the set: each `let` member's candidate
    // (CaseCandidate, each case variable read once) is read while every variable of the set is still waiting, so no member is read through
    // another variable's candidate and no slot order enters (CaseStrongest), and becomes the value its declaration
    // fixes (LetCandidate), before any is published; a `var` member publishes none (O-799 (P), R1), so none is read for it. Each variable is
    // then published (PublishWaiting). Where a bound the visits of the
    // set read needs an answer that has not formed (Unanswered, the one reading of the bounds), the set waits instead (HoldWaiting; the
    // owner's O-799 (P), M's G2188 ruling 17). Returns the low link and, of a visit in an open set, whether the set so far waits.
    private (int Low, bool Waits) FixWaiting(int variable, Koto? body)
    {
        var (set, run, own) = (this.waitingSet, this.outlivesVariables[variable], this.waitingVisits++);
        var (link, start) = ((Low: own, Waits: false), set.Count);
        this.WaitsAt(variable, own);
        set.Add(variable);
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            var record = this.Region(this.outlivesMembers[m])!;
            foreach (var bound in run.Uppers ? this.TakenBounds(this.outlivesMembers[m]) : [])
            {
                link = this.VisitWaiting(this.outlivesMembers[m], bound.Entry, false, body, link);
            }

            for (var i = 0; run.Lowers && i < record.Targets.Count; i++)
            {
                // The bounds that CaseTaking reads: an own one only beside a candidate by the ordinary ones.
                link = record.Targets[i].Own && !this.HasCandidateBy(this.outlivesMembers[m], true, BorrowPattern.All) ? link : this.VisitWaiting(this.outlivesMembers[m], record.Targets[i], true, body, link);
            }
        }

        if (link.Low != own)
        {
            return link;
        }

        if (link.Waits)
        {
            this.HoldWaiting(start);
            return (own, false);
        }

        while (this.waitingCandidates.Count < this.outlivesMembers.Count)
        {
            this.waitingCandidates.Add(default);
        }

        var sets = this.caseSets.Count;
        this.waitingStart = start;
        this.KeepTable(); // the set's own key, its partition included (cycleWalk): every row of the loop reads the set as it stands here
        for (var k = start; k < set.Count; k++)
        {
            var each = this.outlivesVariables[set[k]];
            for (var m = each.Start; m < each.Start + each.Count; m++)
            {
                var member = this.outlivesMembers[m];
                var first = this.waitingEntries.Count;
                if (!VarRegion(member))
                {
                    this.LetCandidate(member, set[k], body, this.waitingEntries);
                }

                this.waitingCandidates[m] = (first, this.waitingEntries.Count - first);
                this.waitingMembers[member] = m; // its index, complemented while those that its value names are published first, removed then
            }
        }

        this.EndCaseSets(sets, NoTableKey); // before a value is published; a close's case variables give no member's row (InTurn reads its value)
        for (var k = start; k < set.Count; k++)
        {
            this.PublishWaiting(set[k]);
        }

        set.RemoveRange(start, set.Count - start);
        return (own, false);
    }

    // A closing set (FixWaiting) that needs an answer its declaration does not have: its variables close with no candidate, its `let` members
    // `Pending`, fixed by the declaration's bounds (RegionFixing), until the body's end closes them (CompletePendingCloses). A later set that
    // reads one waits too (Unanswered).
    private void HoldWaiting(int start)
    {
        for (var k = start; k < this.waitingSet.Count; k++)
        {
            var run = this.outlivesVariables[this.waitingSet[k]];
            this.WaitsAt(this.waitingSet[k], int.MaxValue);
            for (var m = run.Start; m < run.Start + run.Count; m++)
            {
                if (!VarRegion(this.outlivesMembers[m]))
                {
                    this.Hold(this.outlivesMembers[m]);
                }
            }
        }

        this.waitingSet.RemoveRange(start, this.waitingSet.Count - start);
    }

    // `region`, a `let` region whose value waits for its body's end (RegionFixing.Pending; CompletePendingCloses).
    private void Hold(BoundOrigin region)
    {
        this.WrittenRegion(region).FixedBy = RegionFixing.Pending;
        this.regionSteps++; // a region fixed (RegionTableKey.Steps)
    }

    // A closing set's variable (FixWaiting), closed. A `let` member is published with the value its declaration fixes (LetCandidate) once each
    // region that value names is, at any depth, so that its value reads theirs through (PublishRegionValue) and names no region with a value.
    // A region named is of another variable of the set, or of one closed already, a candidate's waiting atoms being bounds the visit
    // followed, or a fellow off the member's cycle in the case its value was read at (CaseValue). Two members of the set whose
    // values name each other, each read in a case where the other's bound is absent, have no one value, fellows or not: the located limit (RegionLimit;
    // PLAN G3180). A `var` region named has none to wait for: a `let` member of its variable may name this one in another case. With no value the member
    // is fixed with none. A local input joined with a `let` slot (DeclaredInput) stays inferred. Every set's values are read
    // before any of its members is published, so this order changes none.
    private void PublishWaiting(int variable)
    {
        var run = this.outlivesVariables[variable];
        if (run.Visit == int.MaxValue)
        {
            return;
        }

        this.WaitsAt(variable, int.MaxValue);
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            for (var e = this.waitingCandidates[m].Start; e < this.waitingCandidates[m].Start + this.waitingCandidates[m].Count; e++)
            {
                var candidate = this.waitingEntries[e].Origin;
                for (var k = 0; k < (candidate.Kind == OriginKind.Intersection ? candidate.Operands.Count : 1); k++)
                {
                    var atom = candidate.Kind == OriginKind.Intersection ? candidate.Operands[k] : candidate;
                    if (!VarRegion(atom) && this.regionVariables.TryGetValue(atom, out var named) && named >= 0)
                    {
                        this.PublishWaiting(named);
                    }
                }
            }
        }

        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            _ = Publish(this.outlivesMembers[m]);
        }

        // Publishes `member` after those of the set that its value names; false while its own publication waits for them.
        bool Publish(BoundOrigin member)
        {
            if (!this.waitingMembers.TryGetValue(member, out var at))
            {
                return true;
            }

            if (at < 0)
            {
                return false;
            }

            this.waitingMembers[member] = ~at;
            var limited = false;
            var (first, count) = this.waitingCandidates[at]; // none for a `var` member, which publishes none (O-799 (P), R1)
            for (var e = first; e < first + count; e++)
            {
                var value = this.waitingEntries[e].Origin;
                for (var k = 0; k < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); k++)
                {
                    limited |= !Publish(value.Kind == OriginKind.Intersection ? value.Operands[k] : value);
                }
            }

            this.waitingMembers.Remove(member);
            if (!VarRegion(member))
            {
                this.PublishRegionValue(member, limited ? [new(this.RegionLimit(member))] : CollectionsMarshal.AsSpan(this.waitingEntries).Slice(first, count), member.Binder!);
            }

            return true;
        }
    }

    // SPEC 15.4.4, 15.3.6, 15.6.5 (RS-7f c2, R-1, R-5): the value the declaration of `member`, a `let` slot of `variable`, fixes, as entries
    // appended to `into` (none where it fixes none). Where the variable is equal to a `var` region with no borrow, so in every case
    // (VarEqual): that region, which is one variable with it, so its value as an equality, and takes its positions. Else each case's own
    // value (LetEntries): no case answers for another, and no case-free candidate is read.
    private void LetCandidate(BoundOrigin member, int variable, Koto? body, List<RegionEntry> into)
    {
        if (this.VarEqual(this.CaseSet(member, variable, body, BorrowPattern.None), body) is { } equal)
        {
            this.JoinRow(equal, this.Region(member)!.Row);
            into.Add(new(equal) { Equal = true });
            return;
        }

        this.LetEntries(member, variable, body, into);
    }

    // SPEC 15.3.6 ("a `let` local's region has only the candidate its declaration fixes"; "positions are counted in each Semantics case";
    // "each case keeps its own bounds and the premises of its proofs"), 15.6.5, 8.15.2 (RS-7f c2, R-1; M's ruling 14.2): what the declaration
    // of `member`, a `let` slot of `variable`, fixes in each case b of E, the bits its candidate may differ on (those of every bound that its
    // closing set reads, CycleConditions) and the binders a comparison of its bounds may vary by (PremiseBits): b's own candidate (CaseCandidate, a region that waits staying that region), its proofs reading
    // b's premises, with no test over the cases above b, appended as the exact entry (V_b, b), standing exactly where a case's bits of E are
    // b (RegionCases.Exact); none where b has none, which reads the region itself there. Where every case of E has
    // one Origin, that Origin under None: today's one value. It is the first case's, which the premises of each other case prove to be that case's own
    // (SameAt; SPEC 15.2.2: "`a and b = b` when `a outlives b` is proven"); another case's need not be the first one's, as its premises may not hold there.
    private void LetEntries(BoundOrigin member, int variable, Koto? body, List<RegionEntry> into)
    {
        var bits = (this.cycleConditions ??= this.CycleConditions(body)) & this.PairMask(member);
        bits |= this.PremiseBits(member, variable, bits);
        if (!bits.WithinCaseBound)
        {
            return; // the definition failed CheckCaseBound
        }

        var (start, mask, more, one) = (into.Count, this.PairMask(member), true, true);
        while (more)
        {
            // Each value is read through at its case (PublishRegionValue), so E holds the bits its earlier rows differ by too.
            (more, one) = (false, true);
            into.RemoveRange(start, into.Count - start);
            var b = BorrowPattern.None;
            do
            {
                var set = this.CaseSet(member, variable, body, b);
                var (value, lowers) = this.CaseCandidate(member, variable, body, set);
                var recorded = lowers ? value is null : this.caseSets[set].Recorded;
                value = recorded && lowers ? this.RecordedLower(member, variable, body, set) : value;
                if (value is not null)
                {
                    into.Add(new(value, RegionCases.Exact(b, bits)) { Lower = lowers, Recorded = recorded });
                    more |= !(this.EntryConditions(value, body) & mask).Less(bits).IsNone;
                }

                if ((value is null || recorded) && (value ?? member) is { Kind: OriginKind.Inference } at && this.CasePosition(set) != OriginVariance.Covariant && this.LowersExist(member, body, b))
                {
                    var told = this.WrittenRegion(at).Told ??= new();
                    var first = told.Count;
                    this.StrongestEnd(member, body, b, told);
                    for (var i = first; i < told.Count; i++)
                    {
                        told[i] = new(told[i].Origin, RegionCases.Exact(b, bits));
                    }
                }

                one = one && value is not null && this.SameAt(value, into[start].Origin, member, b) is true && (lowers, recorded) == (into[start].Lower, into[start].Recorded);
            }
            while (!(b = b.Next(bits)).IsNone);
            for (var i = start; more && i < into.Count; i++)
            {
                bits |= this.EntryConditions(into[i].Origin, body) & mask;
            }
        }

        if (one)
        {
            into.RemoveRange(start + 1, into.Count - start - 1);
            into[start] = into[start] with { Cases = default };
        }
    }

    // SPEC 15.3.6 ("No candidate": "Where its row has bounds and none gives anything, it is read as what the row forms from them as recorded, if it forms one, as if
    // that were its candidate"): what `member`, a `let` region of `variable` that reads its lower bounds in the case of `set` and has no candidate there
    // (CaseStrongest), is read as: the one of its lower bounds as recorded that is proven to outlive every other (StrongestEnd). Null where one that does not
    // wait gives a candidate something (Giving), and where the strongest names a waiting `let` region, which is read as this one in turn.
    private BoundOrigin? RecordedLower(BoundOrigin member, int variable, Koto? body, int set)
    {
        var (borrows, bounds, start) = (this.caseSets[set].Borrows, this.valueAtoms, this.valueAtoms.Count);
        this.CaseTaking(set, true, body, bounds);
        var (ends, count, none) = (this.originScratch.Rent(Math.Max(bounds.Count - start, 1)), 0, true);
        for (var i = start; none && i < bounds.Count; i++)
        {
            if (bounds[i].Cases.In(borrows) && this.ReadTarget(bounds[i].Origin, body, borrows) is var read)
            {
                none = !this.NamesVariable(read, variable) && (this.NamesWaiting(read) || this.Giving(read, member.Body, borrows) is null);
                ends[count++] = read;
            }
        }

        bounds.RemoveRange(start, bounds.Count - start);
        var strongest = none && this.StrongestEnd(ends.AsSpan(0, count), member, borrows, variable) is >= 0 and var chosen ? ends[chosen] : null;
        this.originScratch.Return(ends, clearArray: true);
        for (var k = 0; k < (strongest?.Kind == OriginKind.Intersection ? strongest.Operands.Count : 1); k++)
        {
            var atom = strongest?.Kind == OriginKind.Intersection ? strongest.Operands[k] : strongest;
            strongest = atom is not null && this.Waiting(atom) && !VarRegion(atom) ? null : strongest;
        }

        return strongest;
    }

    // SPEC 15.6.5, 8.15.2 (RS-7f c2, R-1's premise axis; RS-6b's Binders column, M's rs-6b ruling 11.1): the pair binders beyond `bits` that a
    // comparison among the lower bounds of `variable`'s members may vary by (PremiseCases over their Targets), the rule RowBinders reads for a
    // lower `var` row; none where `bits` holds every pair binder.
    private BorrowPattern PremiseBits(BoundOrigin member, int variable, BorrowPattern bits)
    {
        var mask = this.PairMask(member);
        if (mask.Less(bits).IsNone)
        {
            return BorrowPattern.None;
        }

        var (run, ends, start) = (this.outlivesVariables[variable], this.premiseEnds, this.premiseEnds.Count);
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            foreach (var target in this.Region(this.outlivesMembers[m])!.Targets)
            {
                ends.Add(this.ResolveReceiver(this.CompletedOrigin(target.Origin)));
            }
        }

        var cases = ends.Count == start ? BorrowPattern.None : this.PremiseCases(member, ends, start);
        ends.RemoveRange(start, ends.Count - start);
        return cases & mask.Less(bits);
    }

    // SPEC 23.1, 15.3.6 (PLAN G1584 P1; DECISIONS R4-M118, R7-M251): a region published at one Origin where none is exact in every case (a
    // `let` region whose case-free ends differ, PublishWaiting; a Closure's published slot that Differs, OperandAt, or whose place has no
    // single Origin for its groups, LocalRegions.Types' At, DECISIONS R7-M276):
    // the located Unsupported_Kd at its binder (a local's or a parameter's declaration, or the call forming an open region), recorded once
    // (an equal problem is its first), and the region's Unbound image, which rests on that failure (UnboundCause), so a published
    // position over it is the image (ClosureResults' PublishedOrigin; R7-M277) and no relation read through it is reported beside it,
    // except where a source the Closure's body formed was left out at that position: the position is then the Closure's call result
    // atom, the left-out source's judged end, whose relation to the image is read through it (PLAN G1920).
    // Binding's records are collected (CountStates) and published before A5 runs (Compilation.Check), so a record made from A5 is never
    // reported while its image changes the answer: the oracle must not call it.
    // The after-pass rule, decided here once for every reader (M's ruling 12; RefuseProof's): it records while the pass produces
    // its failures (producing); a query after the pass (a lint, MIR, emission, the editor) fails no node (Binding.Check), so the image
    // rests as UnboundCause reads it: on the first failed part of the binder's Origin declaration where it has one, else on the binder's
    // record where the pass made one, else on nothing, and a judgment reading an image that rests on nothing answers Unknown, as without
    // the analysis (StaticOrigin's and SolvedStatic's readers read it through RestingPart).
    private BoundOrigin RegionLimit(BoundOrigin region)
    {
        if (this.producing)
        {
            this.Record(region.Binder!, BindingRequirement.Unsupported, []);
        }

        return this.OriginAtom(region.Binder!, OriginKind.Unbound, region.Slot);
    }

    // FixWaiting's visit of one recorded bound of `member`, a lower one where `lower`, read in every case at once (BoundEntries: its
    // receivers resolved, a `let` region of `body` as its entries, a meet as its operands): each waiting variable whose member it names is
    // visited, or, on the stack, lowers the link to its visit (a closed one's, int.MaxValue, is above every visit; its own variable's its
    // own); and each atom, once visited, is asked for the answer a value formed from it needs (Unanswered). Returns the link.
    private (int Low, bool Waits) VisitWaiting(BoundOrigin member, RegionEntry bound, bool lower, Koto? body, (int Low, bool Waits) link)
    {
        var (atoms, start) = (this.valueAtoms, this.valueAtoms.Count);
        this.BoundEntries(bound, body, atoms);
        var end = atoms.Count;
        for (var k = start; k < end; k++)
        {
            // R1 (O-799 (P)): an own `var` region with an answer, met first through a lower bound, joins the pass as its variables, which
            // wait; at a declaration none has an answer (RegionBounded), so a lower reader's set waits (Unanswered).
            var atom = atoms[k].Origin;
            if (this.OwnVarRegion(atom, body) && this.RegionBounded(atom) && !this.regionVariables.ContainsKey(atom))
            {
                var first = this.outlivesVariables.Count;
                this.OutlivesCycles(atom, body);
                for (var v = first; v < this.outlivesVariables.Count; v++)
                {
                    this.WaitsAt(v, -1);
                }
            }

            // R2 (SPEC 15.3.6's no-bound sentence; R7-M409, one owner): a `var` member's edge counts only where the bound takes part in its
            // candidate (Gives).
            if (this.regionVariables.TryGetValue(atom, out var variable) && (!VarRegion(member) || this.Gives(atom, member.Body, BorrowPattern.All)))
            {
                var visit = this.outlivesVariables[variable].Visit;
                var reached = visit < 0 ? this.FixWaiting(variable, body) : (Low: visit, Waits: false);
                link = (Math.Min(link.Low, reached.Low), link.Waits || reached.Waits);
            }

            link.Waits = link.Waits || this.Unanswered(atom, lower, body);
        }

        atoms.RemoveRange(start, end - start);
        return link;
    }

    // O25 (PLAN G949 S1-1, R): every row of the running part has its sources for the run's version, so no later pass forms a source
    // list on a row another pass made.
    private void CompleteLocalRegions()
    {
        foreach (var origin in this.localRegions.Keys)
        {
            this.LocalRegionSources(origin);
        }
    }

    // PLAN G949 S1-1's freeze of the layer's part (FreezeLibrary, after CompleteLocalRegions): each row with its sources for the run
    // reads current in every later pass (FrozenRegion, never the "never computed" -1), and its published values count in every later
    // pass's regionValues, so a library body reads a region as its value in every program alike.
    private void FreezeLocalRegions()
    {
        this.Library.Layer.RegionValues = this.regionValues;
        foreach (var region in this.localRegions.Values)
        {
            if (region.Version == this.regionVersion)
            {
                region.Version = FrozenRegion;
            }
        }
    }

    // The running pass's rows and the outlives tables with their kept prefix, emptied in place, so a pass that threw leaves no entry for
    // the next OutlivesCycles; the version starts again per run (BeginRun).
    private void ResetLocalRegions()
    {
        foreach (var region in this.localRegions.Values)
        {
            region.Parents.Clear();
            region.Targets.Clear();
            region.MeetTargets?.Clear();
            region.Supplied?.Clear();
            region.CheckedTargets?.Clear();
            region.MeetParents?.Clear();
            region.Unread?.Clear();
            region.Waited?.Clear();
            region.Told?.Clear();
            region.Sources.Clear();
            region.Row = default;
            region.Version = -1;
            region.Publish([], BorrowPattern.None);
            (region.Equality, region.Merged, region.Named, region.FixedBy) = (false, false, false, RegionFixing.None);
            region.Body = null;
            (region.Solved, region.StaticClause, region.Taken, region.OnlyChecked, region.ByCase, region.AtCall, region.Place) = (null, null, 0, false, false, null, null);
        }

        foreach (var fixedAtCall in this.callFixedRegions.Values)
        {
            fixedAtCall.Clear();
        }

        this.regionValues = ReferenceEquals(this.localRegions, this.Library.Layer.Part.Regions) ? 0 : this.Library.Layer.RegionValues;
        this.suppliedBodies.Clear();
        this.checkedBodies.Clear();
        this.carriers.Clear();
        this.carrierChain.Clear();
        (this.reachOpen, this.casesOpen) = (0, 0);
        this.taken.Clear();
        this.regionWork.Clear();
        this.regionVisited.Clear();
        this.regionVariables.Clear();
        this.outlivesMembers.Clear();
        this.outlivesVariables.Clear();
        this.outlivesStack.Clear();
        this.outlivesKept = (0, 0);
        (this.tableAt, this.floorFill) = (NoTableKey, (0, 0, NoTableKey));
        this.caseMembers.Clear();
        this.caseSets.Clear();
        this.caseBounds.Clear();
        this.endStack.Clear();
        this.omittedValues.Clear();
        this.pendingCloses.Clear(); // a pass that threw (CheckPendingCloses is the bound pass's test)
        this.pendingIndex.Clear();
        this.waitedRegions.Clear();
        this.placePaths.Clear();
        this.placeRoots.Clear();
        this.placeParts.Clear();
    }

    // Whether a `let` close waits for its body's end, a call (SolveWaitedCalls), a nested signature's row (SettleSignatureRows) or a row over an atom (AddOwnAtomRows).
    private bool EntriesWait => this.pendingCloses.Count != 0 || this.waitedRegions.Count != 0 || this.signatureRows.Count != 0 || this.ownAtomRows.Count != 0;

    // O-799 (P): once every body of the pass has ended (LeaveBody; EndUnboundBodies), nothing waits: each called CompletePendingCloses. Nor does anything once the
    // pass's failures are produced: a row that what they owe forms then (OweCaptures, OweCopies) stands in the body, never in a nested signature, and
    // one that waited would be judged by nobody.
    private void CheckPendingCloses()
    {
        if (this.EntriesWait)
        {
            throw new InvalidOperationException("A `let` close, a call or a row waited past its body (InternalInvariant; O-799 (P): CompletePendingCloses).");
        }
    }

    // The one find of a target Origin's row (PassPart.Find): the library layer's part first, then the running pass's; null when no
    // bound or slot was recorded on it.
    private LocalRegion? Region(BoundOrigin origin)
    {
        _ = PassPart.Find(PassPart.Parts(this.Library.Layer.Part.Regions, this.localRegions), origin, out var region);
        return region;
    }

    // SPEC 15.3.6: whether a relation that can give `origin` a candidate is recorded on its row as a bound (LocalRegion.BoundAbove): own relations, which give none, do not count. HasRegionBounds,
    // CallRegionComplete (Binding.OpenOrigins) at a use and RawUnderBound read it.
    private bool HasBoundAbove(BoundOrigin origin) => this.Region(origin) is { BoundAbove: true };

    // R7-M256 (amended; SPEC 15.3.6, 15.4.4, 8.15.2; PLAN G1862): whether `origin` is a call's region fixed at its call (LocalRegion.FixedBy,
    // Call, which only FixCallRegions writes, with the key test) or valued there by its evidence (Valued, RecordOpenings): in each
    // Semantics case its value is the meet of its call's bounds present there (RegionValue: SourcesValue), and its own body reads it as
    // that value (ClassifyAtom: a fixed Origin where the value is one). Whether it still takes a bound is the recorders' test (TakesNoLaterBound).
    private bool FixedAtCall(BoundOrigin origin) => this.Region(origin) is { FixedBy: RegionFixing.Valued or RegionFixing.Call };

    // RS-6b (M's ruling 2.2): the regions `body` formed that its view's row 5 reads by value (ClassifyAtom): those fixed at their calls
    // (FixedAtCall) and those whose value differs by case (LocalRegion.ByCase); and those that a reader takes in one case and not in another
    // (TakenBinders). Complete after MarkTaken, so for A5 alone; a re-check may list one twice. The span is valid until a region is added.
    // Read by OriginRows (ValueBinders' row-5 half). The library layer's part first, then the running pass's (PassPart.Find, as Region).
    private ReadOnlySpan<BoundOrigin> CallRegionsFixedIn(ExecutableBody body)
        => PassPart.Find(PassPart.Parts(this.Library.Layer.Part.CallFixedRegions, this.callFixedRegions), body, out var regions) is null ? [] : CollectionsMarshal.AsSpan(regions);

    // The one writer of a call region's fixing at its call (FixedAtCall: Valued, RecordOpenings; Call, FixCallRegions): it publishes
    // `region` in its body's set (CallRegionsFixedIn) where it was not fixed at its call before.
    private void FixAtCall(BoundOrigin region, LocalRegion row, RegionFixing fixing)
    {
        if (row.FixedBy is not (RegionFixing.Valued or RegionFixing.Call))
        {
            this.ValuedRegions(region.Body).Add(region);
        }

        row.FixedBy = fixing;
        this.regionSteps++;
    }

    // The set that CallRegionsFixedIn reads for `body`, of the running pass's part.
    private List<BoundOrigin> ValuedRegions(ExecutableBody body) => CollectionsMarshal.GetValueRefOrAddDefault(this.callFixedRegions, body, out _) ??= [];

    // SPEC 15.3.6, 15.4.4 (O-747 (A): "a solved region fixed by its call or by a `let` declaration takes no later bound through its
    // solution"; O-751 (a)): whether a later relation leaves `origin` unbounded, judged against its value: a call's region fixed at its
    // call (FixedBy, Call). A solved region (one that waits beside its evidence candidate, RecordOpening) is fixed at its
    // call before its `let` declaration (FixCallRegions; PLAN G1921, R7-M334), so this test holds it too, and the walk ends there as at
    // any region fixed at its call (FixedAtCall, CloseChains). The one test of both recorders: a bound of the solution `(E and region)`
    // (J2, RecordRegionBound) and a bound of the region itself, the solution where E is `static` (RecordLocalRegionBound).
    private bool TakesNoLaterBound(BoundOrigin origin) => this.Region(origin) is { FixedBy: RegionFixing.Call };

    // SPEC 15.6.5 ("a relation on the Origin so obtained"; PLAN G3234): whether `origin` is such a region whose value its body's end gives (LocalRegion.AtCall), so that a later bound,
    // which its call's value never takes, has no Origin to go to yet and is held (HoldUnread).
    private bool HoldsLaterBound(BoundOrigin origin) => this.Region(origin) is { FixedBy: RegionFixing.Call, AtCall: not null };

    // SPEC 15.3.6, 15.4.4: whether `origin` is a `let` region whose declaration fixed neither a candidate nor what it is read as without one (PublishRegionValue): no
    // later bound gives it one, so its own body reads the region itself, which counts as reached, and any other body a fixed Origin
    // with no premise (15.6.5). A `let` fact: a `var` slot that PublishRegionValue fixes with no value (FixedRegion's equality) stays a
    // `var` region, whose candidate RegionValue reads over its recorded bounds. A failed declaration fixes none. RS-7f c2, R-6 (c)'s case-free form: no
    // entry in any case (an empty row), the fact that a reader of completeness asks (RegionBounded), and
    // the union's empty half (OrderedByBody); in one case: FixedWithNoCandidate.
    private bool FixedWithNoEntry(BoundOrigin origin)
        => SlotRegion(origin) && !VarRegion(origin) && this.Region(origin) is { FixedBy: RegionFixing.Declaration, Published.IsEmpty: true };

    // SPEC 15.3.6, 8.15.2 (RS-7f c2, R-6 (c)): whether `origin` is a `let` local's region its declaration fixed with no value in the case
    // whose borrows are `borrows`, neither a candidate nor what it is read as without one: no entry of its row stands there (RegionCases.In). FixedWithNoEntry: in no case.
    private bool FixedWithNoCandidate(BoundOrigin origin, BorrowPattern borrows)
    {
        if (!SlotRegion(origin) || VarRegion(origin) || this.Region(origin) is not { FixedBy: RegionFixing.Declaration } row)
        {
            return false;
        }

        foreach (var entry in row.Published)
        {
            if (entry.Cases.In(borrows))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 15.3.6 ("If its row has no candidate, the variable is a local region"), 15.6.5, 8.15.2 (rs-7 c1b-3 ruling C, amending rs-6g
    // ruling 03:0x B2 for the own body): whether `region`, met by a call's walk, is reached with no bound in the cases whose least is
    // `least`, so it has no candidate there: a `let` region its declaration fixed with none there (FixedWithNoCandidate, RS-7f c2's R-6 (c)), or a
    // call's region fixed at its call (FixedAtCall) with no bound present there, so no source: its value there (SourcesValue) is none. The
    // own-body half of both kinds, one test (ReachedRegion): its own body reads it as itself, a local region that counts as reached, so as
    // a meet operand it offers no choice (SPEC's earlierLet), and a reader reads it in turn in each case (where a call's region has a value,
    // that value). The call's value names it there, so any other body reads it there as a fixed Origin with no premise (15.6.5's Closure
    // sentence, earlierLetInClosure; rs-6g B2 stands there).
    private bool ReachedWithoutBound(BoundOrigin region, BorrowPattern least)
    {
        if (!this.FixedAtCall(region))
        {
            return this.FixedWithNoCandidate(region, least);
        }

        foreach (var bound in this.Region(region)!.Parents)
        {
            if (bound.Cases.In(least))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 15.3.6, 15.4.4, 8.15.2 (rs-6g rulings 17:3x item 2 and 05:3x (2): D4's one test; PLAN G2191): whether `origin`, a region of a
    // body, is a row of the region table's call-fixed column, whose value in a case is its sources' meet there (SourcesValue): a call's
    // region fixed at its call (FixedAtCall) or a call's open region (BoundOrigin.Open). The first test of RegionValue's column
    // arm, CandidateEntries' and ReadsVarPath's, of ChainCandidate's call-fixed end (one rule with the column's fill, rs-6g ruling 08:5x
    // item 6) and of RowBinders', and the start test of the walk's value rules (ReachedRegion, FollowsRow, LocalRegionSources'
    // published read): no value reader reads a region by its sources but through the column and SourcesValue's direct readers (named in
    // the header), and none walks a `var` or `let` start by them. A `let` region with no candidate is no row of it (At none, 15.4.4).
    private bool SourcesAreValue(BoundOrigin origin) => this.FixedAtCall(origin) || origin.Open;

    // SPEC 15.3.6 (a candidate's bound that is another variable is read in turn), 15.4.4, 15.6.5 (the owner's O-766 (B), O-747 (A); PLAN
    // G2164): whether the walk from `from` follows the recorded bounds of `node`, a node met past its start. From a call's region,
    // whose value is its candidate (SourcesAreValue), a node's bounds are followed only where they bound its own value: not a raw anchor's (no
    // upper bound of its own: each bound recorded on it is a later use's, a requirement over what its values hold) nor a meet's own row
    // (its value is its operands', read in turn; a meet on the right is never split: what outlives `(A and y)` is a requirement over it, no
    // bound of the region below). A meet that holds `from` is no such node: the walk reached it as an Origin that outlives `from`, which
    // outlives it as its operand, so the two are one variable and its bounds are `from`'s (15.3.6; PLAN G2338). Each other one stays as
    // the walk otherwise reads it: an anchor a source, a meet its operands; with ReachedRegion's region with no candidate, these
    // are the nodes a call's value reads as fixed. A walk that starts at the node follows them (AnchorSources, a `let` region's sources:
    // 15.8.2), and its own body's chains judge them.
    private bool FollowsRow(BoundOrigin node, BoundOrigin from)
        => !this.SourcesAreValue(from) || (node.Kind == OriginKind.Intersection ? HoldsOrigin(node, from) : node.Kind != OriginKind.Anchor);

    // SPEC 15.3.6: whether `region`, a region of the body met while following the bounds of `from`, a call's region, in the cases whose
    // least is `least`, ends that following: a region with no candidate there (ReachedWithoutBound) counts as reached, whatever bound a
    // later use records on it, so it is a source of `from` and the call's value names it (a `var` b = wait(.Some(t)); `jw(.Some(p1(y)), z)`
    // where p1's region has no bound in the case), where `from` is formed outside the region's declaration; a `let` region its declaring
    // part formed (DeclaringPart: a local's initializer, a match's Subject, a for's Iterable) is a variable of that declaration, followed
    // (15.3.6: its own fit at an invariant slot reaches nothing). A call's region has no declaring part (its Binder is its call): it is no
    // variable of a declaration's fit but its call's, solved first by its own contract and read as the value that call fixed (15.6.4 step
    // 3), so no declaration test applies to it. What such a source holds is read through its own sources (RegionContains,
    // JudgeLocalRegion, Retention's AddRegionMeet).
    private bool ReachedRegion(BoundOrigin region, BorrowPattern least, BoundOrigin from)
        => this.SourcesAreValue(from) && !EnclosingAtom(region, from.Body) &&
            this.ReachedWithoutBound(region, least) && !DeclaredAt(from.Binder!, region.Binder!);

    // A write's row: the one the find returns, else a new row in the running pass's part, so an Origin has one row.
    private LocalRegion WrittenRegion(BoundOrigin origin)
    {
        if (this.Region(origin) is { } region)
        {
            return region;
        }

        region = new();
        if (LibraryOnly(origin))
        {
            // Contract C (s11-design 4.1; n55-design 2.3 rule 6): no pass after the freeze records a bound on a target of frozen library
            // atoms only, whose row the layer's part would hold; a frozen Sources would miss it silently.
            throw new InvalidOperationException("A pass after the freeze made a region row of library atoms only (InternalInvariant; PLAN G949 S1-1).");
        }

        this.localRegions.Add(origin, region);
        return region;
    }

    // A region slot of `owner`'s Type with its row (JoinRow).
    private BoundOrigin LocalRegionSlot(Koto owner, int slot, RegionRow row)
    {
        var origin = this.OriginAtom(owner, OriginKind.Inference, slot);
        this.JoinRow(origin, row);
        return origin;
    }

    // A region variable's row (SPEC 15.3.6's table: its positions in its declaration's Type, as RelationWalk composes them), joined with the
    // row written in the pass so far: each polarity's positions are both rows' (an anonymous function's parameters write one per Type).
    private void JoinRow(BoundOrigin origin, RegionRow row)
    {
        var region = this.WrittenRegion(origin);
        var joined = region.Row.Join(row);
        if (region.Row != joined)
        {
            EnsureWritable(region);
            region.Row = joined;
            this.regionSteps++;
        }
    }

    // SPEC 15.3.6: whether `row`, an Origin relation of a body, is an own relation: one that its producer marks (BindingObligation.Own), what a compared Type needs for itself (CallableInstance.Needing), or one of the well-formedness of a local's Type or of a
    // one-way condition that a declared Type in it publishes (OwnRelationForm), an end of it holding a slot region of that local (OwnEnd).
    private bool OwnRelation(in BindingObligation row)
        => row.Own || (OwnRelationForm(row) && (row.Compared || this.OwnEnd(row.Longer!, row.Use, row.Body) || this.OwnEnd(row.Shorter!, row.Use, row.Body)));

    // Whether `end`, as a row of `body` at `use` names it, holds a slot region of the local, one that no equality fixes, whose Type `use` is or
    // lies in, or at a row of the region's body whose use lies within the local's initializer: a Type written in a local's initializer is the
    // local's (SPEC 15.4.4, the owner's O-1041 (B); its declaration block records such rows over its regions again, RecordReplacedRows).
    private bool OwnEnd(BoundOrigin end, Koto use, ExecutableBody body)
    {
        for (var i = 0; i < end.Operands.Count; i++)
        {
            if (this.OwnEnd(end.Operands[i], use, body))
            {
                return true;
            }
        }

        return SlotRegion(end) && this.Region(end) is not { FixedByEquality: true } &&
            (end.Binder is not VariableKoto local ? ReferenceEquals(use, end.Binder)
                : (local.TypeKoto is { } type ? IsWithin(use, type) : ReferenceEquals(use, local.InitializerKoto)) ||
                    (local.InitializerKoto is { } initializer && end.Body == body && IsWithin(use, initializer)));
    }

    // SPEC 15.3.4, 15.6.1, 15.6.5 (PLAN G2309): the bound that a relation of an executable body gives the region graph. A declaration's row
    // (Body.IsBody false) gives none: what a nested named function's signature states (a layer, its result's too, a clause, a Constraint's
    // Type) is its own premise, which each use proves, never a relation of the body whose region it names. So every bound is a relation that
    // its body judges or that the premises at its fit prove, which the readers of a region's bounds rest on (AddRegionBounds, RegionValue). One of
    // cases where a binder is `owner` bounds the region, and is a source of it, in those cases alone (BoundOf).
    // SPEC 15.8.2, 15.3.6, 15.6.5 (PLAN G2896, G1971): the fit of a Closure's own result (FitResultSources names its body in completedBody) asks its
    // relations and bounds no region of that body, whatever its ends are: the Type it fits to is published from those regions, so a bound taken from
    // it would prove a region's relation from what was published for it. What two returned values ask of each other is bounded at their join, before.
    // What such a value holds at a region of a body around it is supplied there, as by any other relation of the body (RecordSupply).
    // SPEC 15.3.6 ("What is only checked"): a row that only checks (BindingObligation.OnlyChecks) bounds neither end and stands at both, apart from the bounds (RecordRowSupply, RecordChecked): no
    // reader of the bounds has to know of it, and the two that must see it (ReadAbove, LowersLead) read it.
    // SPEC 15.4.4: an Origin that a local's open declaration still infers is no bound of the other end, where it would stay as an Origin that no
    // walk follows: the row gives that bound once the Origin is a region of the local (RecordReplacedRows).
    private void RecordLocalRegionBound(in BindingObligation obligation)
    {
        if (obligation is not { Kind: BindingObligationKind.OriginOutlives, Body.IsBody: true, Longer: { } longer, Shorter: { } shorter })
        {
            return;
        }

        var (row, body) = (obligation, obligation.Body);
        var bound = this.BoundOf(obligation);
        longer = this.SuppliedAtUse(longer, obligation);
        shorter = this.SuppliedAtUse(shorter, obligation);
        Add(longer, shorter, obligation.Shorter!);
        if (obligation.Equality)
        {
            Add(shorter, longer, obligation.Longer!);
        }

        void Add(BoundOrigin source, BoundOrigin target, BoundOrigin named)
        {
            if (ReferenceEquals(source, target))
            {
                return;
            }

            var finished = body == this.completedBody;
            var (upper, lower) = (finished || !Omitted(source), finished || !Omitted(target)); // of an omitted end the row recorded again gives the rest (RecordReplacedRows)
            var bounds = !finished && !row.OnlyChecks;
            if (bounds && upper)
            {
                this.RecordRowParent(row, bound with { Origin = source }, target, named);
            }

            if (bounds && lower)
            {
                this.RecordRegionTarget(source, bound.Entry with { Origin = target }, row.Use, body); // A fixed region is judged there, as a fixed Origin is.
            }

            if (!upper || !lower)
            {
                return;
            }

            if (row.OnlyChecks)
            {
                this.RecordChecked(source, target, body);
                this.Take(target, BorrowPattern.None); // The clause was proven with the end's value, as Owned is.
            }
            else if (finished && row.Stated)
            {
                this.MarkChecked(target); // A late use's (JudgeOpenUses): every result is published, so the judge alone still reads it. What a result's fit asks is none: the published Origin "is no end of a chain of a region that the result names" (15.8.2).
            }

            if (!OnlyStated(row))
            {
                this.RecordRowSupply(bound with { Origin = source }, target, row);
            }
        }

        // Whether `end` is, or has as an operand, an Origin that the open declaration of a local of `body` still infers; in a nested body it is fixed.
        bool Omitted(BoundOrigin end)
        {
            for (var i = 0; i < end.Operands.Count; i++)
            {
                if (Omitted(end.Operands[i]))
                {
                    return true;
                }
            }

            return end is { Kind: OriginKind.Inference, Open: false } && end.Body == body && this.OpenInitializer(end, row.Use) is not null;
        }
    }

    // SPEC 15.3.6 ("What is only checked"): `source outlives target`, a relation of `body` that gives no bound, at both of its ends.
    private void RecordChecked(BoundOrigin source, BoundOrigin target, ExecutableBody body)
    {
        this.MarkChecked(target);
        this.RecordCheckedTarget(source, target, body);
    }

    // The longer end of RecordChecked: each inner node of `body` that `source` is or, a meet, names, and each that a slot's value names there (LocalRegion.CheckedTargets), as RecordRegionTarget puts a
    // bound there. A region of a body around `body` is a fixed Origin in it, which the row is judged with.
    private void RecordCheckedTarget(BoundOrigin source, BoundOrigin target, ExecutableBody body)
    {
        for (var i = 0; i < AtomCount(source); i++)
        {
            var atom = AtomAt(source, i);
            if (InnerNodeIn(atom, body) && !ReferenceEquals(atom, target) && this.WrittenRegion(atom) is var row && row.CheckedTargets?.Contains(target) != true)
            {
                EnsureWritable(row);
                (row.CheckedTargets ??= new()).Add(target);
                this.checkedBodies.Add(body);
                foreach (var entry in row.Published)
                {
                    this.RecordCheckedTarget(entry.Origin, target, body);
                }
            }
        }
    }

    // The shorter end of RecordChecked, of a late use's row and of a relation that a slot's meet gives alone (MarkGiven): `target`, a region, and each that a slot's value names there
    // (LocalRegion.OnlyChecked).
    private void MarkChecked(BoundOrigin target)
    {
        for (var i = 0; i < target.Operands.Count; i++)
        {
            this.MarkChecked(target.Operands[i]);
        }

        if (this.Region(target) is { OnlyChecked: false } row)
        {
            row.OnlyChecked = true;
            foreach (var entry in row.Published)
            {
                this.MarkChecked(entry.Origin);
            }
        }
    }

    // The bound that `row` gives, its Origin yet to name: in the cases that the row is owed in. An own relation (OwnRelation) is none that an argument of a call states (RegionBound.Formed): marked so
    // too, it would stand beside the ordinary bound that gives the same in its cases (MergeEntry).
    private RegionBound BoundOf(in BindingObligation row)
    {
        var own = this.OwnRelation(row);
        return new(BoundOrigin.Static, row.Use, this.InBody(row.Cases, row.Use, row.Body)) { Own = own, Formed = !own && OwnRelationForm(row) && !row.OfSignature, Equal = row.Equality };
    }

    // The relation `source outlives target` on both of its sides: the target's (RecordBound) and the source's (RecordRegionTarget). `body` is
    // the body the relation is formed in (RecordRegionTarget).
    private void RecordRegionBound(BoundOrigin source, BoundOrigin target, Koto evidence, BorrowPattern condition, ExecutableBody body, bool own)
        => this.RecordBothEnds(new(source, evidence, new(condition)) { Own = own }, target, body);

    private void RecordBothEnds(RegionBound bound, BoundOrigin target, ExecutableBody body)
    {
        if (!ReferenceEquals(bound.Origin, target))
        {
            this.RecordBound(bound, target, body);
            this.RecordRegionTarget(bound.Origin, bound.Entry with { Origin = target }, bound.Evidence, body);
        }
    }

    // SPEC 15.6.5 ("a relation on the Origin so obtained"), 8.15.2: the target's side of `row`'s relation `source outlives target` (RecordRegionParent). A slot
    // that the row reads as its value hands the bound on to that value's entries, each in its own cases (HandBound; the bound stays on the slot too, which has the
    // cases without an entry): one of the use's body (PublishedValueIn), but for one that a comparison keeps as the slot (EqualValue).
    // One whose value is a meet in every case gives the row that meet, and the bound its operands (RecordOperands); a meet that the relation names itself (`named`, the end as formed) only the
    // region that it is alone in a case (8.15.2: `(t and b)` is b where t is b).
    // So a `var`'s region that a call's value names takes each later bound of the slot, in the cases where the slot is that region alone.
    private void RecordRowParent(in BindingObligation row, RegionBound bound, BoundOrigin target, BoundOrigin named)
    {
        this.RecordParent(bound, target, named, row.Body);
        if (!row.Compared || this.Region(target) is { EqualsValue: true })
        {
            this.HandOn(bound, target, row.Body);
        }
    }

    // RecordRowParent's first two steps: `bound` on the row of `target` itself and, where it is a meet, on its operands.
    private void RecordParent(in RegionBound bound, BoundOrigin target, BoundOrigin named, ExecutableBody body)
    {
        this.RecordRegionParent(bound, target, body);
        if (target.Kind == OriginKind.Intersection && this.BoundableIn(bound.Origin, target, body))
        {
            this.RecordOperands(bound, target, named, body);
        }
    }

    // RecordRowParent's last step: `bound`, of the slot `target`, on the entries of the value that the body of its evidence reads there.
    private void HandOn(in RegionBound bound, BoundOrigin target, ExecutableBody body)
    {
        var slot = this.Region(target);
        if (PublishedValueIn(target, slot, BodyOwner(bound.Evidence)) && this.BoundableIn(bound.Origin, target, body))
        {
            this.HandBound(target, slot.Published, bound, body);
        }
    }

    // What stands beside `end`, an operand of `meet`, there.
    private BoundOrigin MeetBeside(BoundOrigin meet, BoundOrigin end)
    {
        var (others, count) = (new BoundOrigin[meet.Operands.Count], 0);
        for (var i = 0; i < meet.Operands.Count; i++)
        {
            if (!ReferenceEquals(meet.Operands[i], end))
            {
                others[count++] = meet.Operands[i];
            }
        }

        return this.MeetOf(others.AsSpan(0, count));
    }

    // SPEC 15.8.2, 15.6.4: what a callee may supply by the premise `row` of a parameter, a row's or one that the argument proves (RequireInputPremises): no bound (RecordSupply).
    private void RecordContractSupply(in BindingObligation row)
    {
        if (!row.Body.IsBody)
        {
            return;
        }

        var bound = this.BoundOf(row);
        var (longer, shorter) = (this.SuppliedAtUse(row.Longer!, row), this.SuppliedAtUse(row.Shorter!, row));
        this.RecordRowSupply(bound with { Origin = longer }, shorter, row);
        if (row.Equality)
        {
            this.RecordRowSupply(bound with { Origin = shorter }, longer, row);
        }
    }

    // SPEC 15.8.2, 15.6.5: `row`, formed now, supplies `bound`'s Origin, in its cases, at each end of `target` (SupplyTargets); Own, as no body nested in its body does, and read there
    // by its bound; a row that only checks has none, so what it supplies at a region of its own body is not (LocalRegion.Supplied). A finished body (completedBody) supplies only at
    // the regions of the bodies around it: its rows ask what its own regions hold and are no new source there. What was supplied there before goes on to a region's value all the same (HandBounds).
    // A region that a clause read as its candidate once every region had closed (ProveClause) is no source of that candidate, which names what the region holds.
    private void RecordRowSupply(in RegionBound bound, BoundOrigin target, in BindingObligation row)
    {
        if (row.OnlyChecks && this.closedRegions >= 0)
        {
            return;
        }

        foreach (var (end, cases, meet, value) in this.SupplyTargets(target))
        {
            if (row.Body != this.completedBody || EnclosingAtom(end, row.Body))
            {
                this.RecordSupply(new(bound.Origin, bound.Cases.And(cases)) { Own = !row.OnlyChecks }, end, meet, value, row.Body);
            }
        }
    }

    // SPEC 15.8.2 (a source of a region is what a nested body "may supply .. at the region or at a meet that names it"), 15.6.5 (its relation "gives a
    // region of a body around it no bound"): `given`, supplied in `body` at `end`, a region or a raw anchor, alone or at `meet`, which names it. The nested body may prove the relation
    // from a captured Type's well-formedness and a candidate that it reads as a region's value, so no chain of the region's own body need lead from the source to what that body
    // publishes. What `body` itself puts at a meet of its own regions is marked Own, as its value's fit asks it there (R7-M312; RegionEntry.Relayed), and so is what a value of a
    // nested body puts at one region of it, which is a bound there; `given` is Own where a row that bounds in `body` supplies it, not a body nested in it, whose supply `body`'s slot hands on
    // (HandBounds). A Type or a clause that only states the relation "is no source" (15.8.2), of whichever body the region is (OnlyStated), and what goes into a slot whose `value` is a
    // meet with that very Origin is none at the meet's others: it is one of the slot's own sources, and the slot never becomes one of the others (a Closure literal's layer has the meet of what
    // the Closure holds). A row that names such a meet itself puts it there (15.8.2). A supply that the graph takes moves the
    // Origin state, as a row does (AddRow): the walk of an input's premises hands each on (SupplyInput) and asks its session's environment between two
    // (WellFormedPremises.StatedWhole), which is then built anew (PLAN G3371).
    private void RecordSupply(RegionEntry given, BoundOrigin end, BoundOrigin? meet, BoundOrigin value, ExecutableBody body)
    {
        var (source, own) = (given.Origin, given.Own && !EnclosingAtom(end, body));
        if (!given.Cases.StandsFrom(BorrowPattern.None) || (own && meet is null && !EvaluatingBody(body).IsBody))
        {
            return; // a case in which the slot is another Origin; or a bound of the region in its own body, which no body around it reads as a source
        }

        if (!own)
        {
            this.suppliedBodies.Add(end.Body);
        }

        var region = this.WrittenRegion(end);
        for (var k = 0; k < Math.Max(source.Operands.Count, 1); k++)
        {
            var atom = source.Kind == OriginKind.Intersection ? source.Operands[k] : source;
            var supply = (given with { Origin = atom, Own = own }, meet);
            if (!value.Operands.Contains(atom) && region.Supplied?.Contains(supply) != true)
            {
                EnsureWritable(region);
                (region.Supplied ??= new()).Add(supply);
                this.regionVersion++;
                this.originStateVersion++;
            }
        }
    }

    // SPEC 15.8.2, 15.6.5: each region or raw anchor that `target` is or, a meet, names, with the cases and that meet: where what is supplied at `target` is a source. A `let` region
    // with a candidate is that candidate wherever a body reads it, so it stands for each region that the candidate names; a slot whose value differs by case is read in each (8.15.2).
    // Value is what that one of `target`'s own Origins is there through which the end is reached (RecordSupply). The list is reused: read it before the next question.
    private List<(BoundOrigin End, RegionCases Cases, BoundOrigin? Meet, BoundOrigin Value)> SupplyTargets(BoundOrigin target)
    {
        var (read, ends) = (this.supplyReads, this.supplyTargets);
        read.Clear();
        ends.Clear();
        var bits = Bits(target);
        var valued = read.Count != 0; // whether the target names a slot with a value
        var (varying, inCase) = (bits.WithinCaseBound ? bits : BorrowPattern.None, BorrowPattern.None); // beyond it the definition failed CheckCaseBound
        do
        {
            read.Clear();
            var whole = valued ? Read(target) : target;
            for (var i = 0; i < Math.Max(target.Operands.Count, 1); i++)
            {
                var part = target.Kind == OriginKind.Intersection ? target.Operands[i] : target;
                var value = read.GetValueOrDefault(part, part);
                for (var k = 0; k < Math.Max(value.Operands.Count, 1); k++)
                {
                    var end = value.Kind == OriginKind.Intersection ? value.Operands[k] : value;
                    if (IsLocalRegion(end) || end.Kind == OriginKind.Anchor)
                    {
                        ends.Add((end, RegionCases.Exact(inCase, varying), whole.Kind == OriginKind.Intersection ? whole : null, value));
                    }
                }
            }
        }
        while (!(inCase = inCase.Next(varying)).IsNone);
        return ends;

        // The bits by which `origin`, read in turn, may differ by case, each region once.
        BorrowPattern Bits(BoundOrigin origin)
        {
            var found = BorrowPattern.None;
            for (var i = 0; i < Math.Max(origin.Operands.Count, 1); i++)
            {
                var end = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
                if (this.Region(end) is { Published.IsEmpty: false } row && read.TryAdd(end, end))
                {
                    foreach (var entry in row.Published)
                    {
                        found |= entry.Cases.Numbers | Bits(this.ResolveReceiver(this.CompletedOrigin(entry.Origin)));
                    }
                }
            }

            return found;
        }

        // `origin` with each region that has a value in the case read as that value in turn, each region once; one with none there stands itself.
        BoundOrigin Read(BoundOrigin origin)
        {
            if (origin.Kind == OriginKind.Intersection)
            {
                var (operands, count) = (this.originScratch.Rent(origin.Operands.Count), origin.Operands.Count);
                for (var i = 0; i < count; i++)
                {
                    operands[i] = Read(origin.Operands[i]);
                }

                var meet = this.MeetOf(operands.AsSpan(0, count));
                this.originScratch.Return(operands, clearArray: true);
                return meet;
            }

            if (this.Region(origin) is not { Published.IsEmpty: false } row)
            {
                return origin;
            }

            if (!read.TryGetValue(origin, out var value))
            {
                read[origin] = origin; // Met again while it is read, it is itself, as in ValueInTurnImage.
                read[origin] = value = this.PresentMeet(row.Published, row.Body, inCase) is { } present ? Read(this.ResolveReceiver(this.CompletedOrigin(present))) : origin;
            }

            return value;
        }
    }

    // The target's side of the relation `source outlives target` formed in `body` (RecordRowParent), where `body`
    // may bound it (BoundableIn) and it takes a later bound (TakesNoLaterBound), or holds it for its value (HoldsLaterBound); the source's side is RecordRegionTarget's.
    private void RecordRegionParent(RegionBound bound, BoundOrigin target, ExecutableBody body)
    {
        if (!this.BoundableIn(bound.Origin, target, body))
        {
            return;
        }

        if (this.HoldsLaterBound(target))
        {
            this.HoldUnread(target, bound, target);
        }
        else if (!this.TakesNoLaterBound(target))
        {
            this.RecordBound(bound, target, body);
        }
    }

    // SPEC 15.4.4: whether `bound` names an Origin that one of the two declarations of `region`'s local has replaced, `region` a slot region of it.
    // No bound of a slot region does: the one hand-over reads each end as both declarations resolve it (HandOmittedBounds).
    private bool NamesReplaced(BoundOrigin region, BoundOrigin bound)
    {
        for (var i = 0; SlotRegion(region) && i < (bound.Kind == OriginKind.Intersection ? bound.Operands.Count : 1); i++)
        {
            var atom = bound.Kind == OriginKind.Intersection ? bound.Operands[i] : bound;
            if ((this.initializerOrigins.TryGetValue(region.Binder!, out var inferred) && inferred.Substitution(atom) is not null) ||
                this.originDeclarations.GetValueOrDefault(region.Binder!)?.Substitution(atom) is not null)
            {
                return true;
            }
        }

        return false;
    }

    // RecordRegionBound's target side: `source` as a bound of `target` (LocalRegion.Parents), and of its solution (J2).
    private void RecordBound(BoundOrigin source, BoundOrigin target, Koto evidence, BorrowPattern condition, ExecutableBody body, bool own)
        => this.RecordBound(new(source, evidence, new(condition)) { Own = own }, target, body);

    private void RecordBound(RegionBound bound, BoundOrigin target, ExecutableBody body)
    {
        // O-799 (P): a `Pending` region takes no bound past its declaration's, which those of an assignment that initializes its local are (Initializes); the other
        // end's entry is recorded at once, and the relation's row records this end once the value is published (RecordAfterClose).
        Debug.Assert(!this.NamesReplaced(target, bound.Origin), "A bound of a slot region names an Origin its local's declaration replaced (HandOmittedBounds).");
        var region = this.WrittenRegion(target);
        if ((region.FixedBy != RegionFixing.Pending || Initializes(bound.Evidence, target.Binder!)) && MergeEntry(region, region.Parents, bound))
        {
            this.regionVersion++;
        }

        // J2: a bound of a waited variable's own solution `(E and region)` bounds its region too (RecordOpening), until its call or a `let`
        // declaration fixes the region: from then on the solution is the Origin that fixing gives (SPEC 15.3.6; O-747 (A)), which a later
        // relation reads.
        if (region.Solved is { } solved && !this.TakesNoLaterBound(solved) && BoundsSolved(bound.Origin, target, solved))
        {
            this.RecordBothEnds(bound, solved, body);
        }
    }

    // SPEC 15.3.6, 15.6.5: an inner node of a chain (InnerNodeIn) at the longer end of a bound recorded in `body` has its shorter end as a
    // lower bound (RecordTarget), a fixed Origin included, which no region row bounds, under the bound's Condition (R1's merge), only
    // where `body` may bound it (BoundableIn, as the upper end): a relation of a nested body over an enclosing region, fixed there, is
    // judged, never a bound; each such operand of a meet at the longer end.
    // SPEC 15.4.4, 15.6.5 (PLAN G2255): where the longer end has a published value, the bound is recorded on that value too, as every walk
    // reads the value in the region's place (ReadTarget): on each published entry, raw, at the bound's Condition joined with the entry's.
    // The region keeps the bound as well, since a comparison's row names a region published as an inclusion after its publication (O-363
    // (a)) and is judged there. One direction, the inclusion's: the value outlives the region, so it outlives what the region outlives,
    // which adds no requirement; what outlives the region need not outlive the value, and the comparison leaves no row for it that the
    // values do not prove (LeavesBodyRows, O-400 (b)). A region equal to its value is read as the value by the comparison (EqualValue). A
    // value names no region with a value, so this ends after one step.
    private void RecordRegionTarget(BoundOrigin source, RegionEntry target, Koto? use, ExecutableBody body)
    {
        Debug.Assert(body.IsBody, "Only a relation of an executable body bounds a region (RecordLocalRegionBound; InternalInvariant; PLAN G2309).");
        var meet = source.Kind == OriginKind.Intersection;
        for (var i = 0; i < (meet ? source.Operands.Count : 1); i++)
        {
            var longer = meet ? source.Operands[i] : source;
            if (!InnerNodeIn(longer, body))
            {
                continue;
            }

            var region = this.WrittenRegion(longer);
            if (region.FixedBy == RegionFixing.Pending && this.WaitingValue(longer, region.Body) is var value && !ReferenceEquals(value, longer))
            {
                this.RecordRegionTarget(value, target, use, body); // one minted from a waiting region is read as its value
            }
            else if (region.FixedBy == RegionFixing.Pending && !Initializes(use, longer.Binder!))
            {
                _ = MergeEntry(region, region.Waited ??= new(), target); // O-799 (P), as RecordBound
            }
            else if (this.RecordTarget(source, region, target))
            {
                foreach (var entry in region.Published)
                {
                    if (!ReferenceEquals(entry.Origin, target.Origin))
                    {
                        this.RecordRegionTarget(entry.Origin, target with { Cases = target.Cases.And(entry.Cases) }, use, body);
                    }
                }
            }
        }
    }

    // SPEC 15.3.6, 15.6.5: `entry`, a lower bound of `region`, an inner node at `source`, a relation's longer end: one of its Targets, or of its
    // MeetTargets where `source` is a meet of which it is an operand (`(a and b) outlives c` exactly when each operand does). Whether the graph took a
    // new entry, which moves its version, as a region's value reads every one the walk reaches (ChainsOf). The one write of a region's lower bound
    // (RecordRegionTarget, which keeps one that waits apart).
    private bool RecordTarget(BoundOrigin source, LocalRegion region, RegionEntry entry)
    {
        Debug.Assert(!this.NamesReplaced(source, entry.Origin), "A bound of a slot region names an Origin its local's declaration replaced (HandOmittedBounds).");
        if (!MergeEntry(region, source.Kind == OriginKind.Intersection ? region.MeetTargets ??= new() : region.Targets, entry))
        {
            return false;
        }

        this.regionVersion++;
        return true;
    }

    // J2 (SPEC 15.3.6, 15.2.2; the owner's O-358 (a), O-362 (a); PLAN G936): the record of a region of the selected call that
    // waits beside the evidence candidate `bound` (OriginInference.Opened). The region lies within `bound`, and within the longer
    // end of every relation whose shorter end is the variable's own solution `(bound and region)`: the waiting part's fit, recorded
    // at its completion before this (one formed in a waiting Closure's body where this body classes its longer end, BoundableIn; PLAN
    // G2352), a well-formedness relation over the solution, and any relation formed later
    // (RecordRegionBound reads Solved). Both are free: with the shorter end exactly the solution, replacing the region by its meet
    // with the longer end keeps every requirement over the solution (SPEC 15.2.2). So the region has the sources that the oracle's
    // reading of a region needs (UniversalRelations.Outlives, SourcesIn), and no row is added. `bound` is an upper bound in every case, and the
    // call fixes the region after its last relation, every waiting fit
    // in its value (FixCallRegions; PLAN G1921). A trial records nothing.
    private void RecordOpening(BoundOrigin region, BoundOrigin bound, Koto call)
    {
        this.RecordRegionBound(bound, region, call, BorrowPattern.None, this.formingBody, false);
        var solution = this.Meet(bound, region);
        if (ReferenceEquals(solution, region))
        {
            return; // `bound` is static: the solution is the region itself, whose bounds are recorded on it.
        }

        var entry = this.WrittenRegion(solution);
        if (!ReferenceEquals(entry.Solved, region))
        {
            EnsureWritable(entry);
            entry.Solved = region;
        }

        for (var i = 0; i < entry.Parents.Count; i++)
        {
            if (BoundsSolved(entry.Parents[i].Origin, solution, region))
            {
                this.RecordBothEnds(entry.Parents[i], region, this.formingBody);
            }
        }
    }

    // SPEC 10.8, 10.8.1, 15.3.6, 15.6.4 step 3 (PLAN G1862, G2043, G2334; DECISIONS R7-M278, R7-M327): the one point that fixes a formed call's
    // regions at their call, after which no relation bounds them. Input: the call, after its last relation (its result premises), and its formed
    // Types: the result, the declaring Type (a construction's own slots, DeclaringSlotRegion) and the instantiated inputs. Each open
    // region that those Types name whose binder is the call (the family's one key: BoundOrigin.Open, a call region or a stand-in OpenOrigin mints, an
    // annotated outer region included) is solved once more where it has no value yet, over the bounds that its body has recorded on it, those of J2's evidence
    // candidate and of its waiting parts' fits among them (SolveCallRegions; one that the result alone gives a side, after the others: PlaceBelow), and then fixed (FixedBy, Call) where its solve gave it a value, before the call's
    // relations or now, or a relation that is not its own bounds it from above: a later relation over it, or over a meet holding it, is judged against its value (FixedAtCall:
    // RecordLocalRegionBound, RecordRegionBound's Solved), and one that was recorded on it before it had a value goes on to that value (HandBounds). Must not: fix any other, which is a local region of the body (BU-104), another call's region (its
    // binder is that call), or an unformed call's. A value may name a region of
    // the body that later relations bound, a `var`'s: it is complete with its body (LocalRegion.Unsettled), and takes no later bound but through what it names. A region a
    // `let` declaration fixed already keeps its fixing. "The call" is a waited part of a place too (SPEC 14.9.2 step 3; PLAN
    // G2947), its regions PartRegion's, fixed once the part is bound (PlaceWaited): again for a part that is itself a call, which has published its own.
    // `own`: the Types whose inference variables these regions are, a call's Type arguments or a place's common Type, whose own relations stand beside them (RecordOwnRelations).
    private void FixCallRegions(Koto call, BoundType? result, BoundType? declaringType, ReadOnlySpan<BoundArgumentOperation> inputs, ReadOnlySpan<BoundDefaultArgument> defaults, ReadOnlySpan<BoundType?> own = default)
    {
        var scratch = this.RentRegionScratch();
        try
        {
            this.RecordOwnRelations(own, call);
            Gather(result);
            Gather(declaringType);
            foreach (var input in inputs)
            {
                Gather(input.ParameterType);
                this.PlaceBelow(input.ParameterType, call, scratch, 0);
            }

            foreach (var input in defaults)
            {
                Gather(input.ParameterType);
                this.PlaceBelow(input.ParameterType, call, scratch, 0);
            }

            this.SolveCallRegions(call, scratch, 0);
            if (this.PlaceBelow(result, call, scratch, 1) | this.PlaceBelow(declaringType, call, scratch, 1))
            {
                this.SolveCallRegions(call, scratch, 1);
            }

            foreach (var region in scratch.Work)
            {
                if (this.Region(region) is { } row && (row.FixedBy == RegionFixing.Valued || (row.FixedBy == RegionFixing.None && (!row.Published.IsEmpty || row.BoundAbove))))
                {
                    this.FixAtCall(region, row, RegionFixing.Call);
                    this.HandBounds(region, row, row.Published);
                }
            }
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        // The call's open regions that `type` names, a meet and its operands each once (Binding.OriginSummaries).
        void Gather(BoundType? type)
        {
            foreach (var node in type is null ? [] : this.SummaryOf(type).Nodes)
            {
                if (node.Open && ReferenceEquals(node.Binder, call) && scratch.Index.TryAdd(node, 0))
                {
                    scratch.Work.Add(node);
                }
            }
        }
    }

    // SPEC 15.3.6 ("own relations are those of every Type that has inference variables of its own"): what the layers and the published conditions of `types` ask of a region of `at` that
    // has no value yet, or that such a region needs, recorded before its solve: it joins the bounds that give the region a candidate and gives none itself (RegionBound.Own, CallUpper). A local's are its slots' (OwnRelation).
    // What a conformance needs as evidence is none: it bounds no Origin of a Type argument (SPEC 10.8, 15.6.4 step 3; the owner's O-831 (B)), and the row that it is owed as only checks (RequireClause).
    private void RecordOwnRelations(ReadOnlySpan<BoundType?> types, Koto at)
    {
        foreach (var type in types)
        {
            if (type is not { FormsRelation: true })
            {
                continue;
            }

            foreach (var premise in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.Bounds, null, at, default))
            {
                if (!premise.Equality && premise.Rule != OriginPremiseRule.Evidence && (Open(premise.Substituted) || Open(premise.Value)))
                {
                    this.RecordBothEnds(new(premise.Value, at, this.InBody(premise.Cases, at, this.formingBody)) { Own = true }, premise.Substituted, this.formingBody);
                }
            }
        }

        bool Open(BoundOrigin end) => end.Open && ReferenceEquals(end.Binder, at) && this.Region(end) is { Published.IsEmpty: true };
    }

    // SPEC 15.3.6 ("an input position that gives a lower bound is contravariant"; "else its lower bounds for the contravariant candidate"): the positions in `type`, one of the
    // Types of `call`, of each open region of it (Gather) without a value that no relation of the call bounds from above, but another region of it by a relation that a layer of a Type or the callee
    // states (RegionBound.Formed), and that one bounds from below, in `pass` of the call's solve (SolveCallRegions). An input's are placed before it (pass 0): they are 15.3.6's, and join the region's row, each in its cases (RowsOf). The contravariant ones of
    // the result and the declaring Type are the one departure from it, for a result reverses, so that the region has no candidate and gives none to another: each of its
    // readers stands at a place that reads its lower ends, through it as an inner node of the chain, and its value is what each of them would come to, so it is read once the
    // others have theirs (pass 1). None counts in a case where an input names the region at a covariant position: that input's argument bounds it from above there, though it gives
    // nothing (`.None`, bound at the region itself). So what pass 1 reads is a row of its own (RegionScratch.Placed). Returns whether `type` places one so.
    private bool PlaceBelow(BoundType? type, Koto call, RegionScratch scratch, int pass)
    {
        var (rows, placed) = ((Dictionary<BoundOrigin, RegionRow>?)null, false);
        foreach (var node in type is null ? [] : this.SummaryOf(type).Nodes)
        {
            if (scratch.Index.ContainsKey(node) && this.Region(node) is { Published.IsEmpty: true, BelowCount: not 0 } row && UnderLayersAlone(row, call))
            {
                var at = (rows ??= this.RowsOf(type!, SlotScope.At(call, default))).GetValueOrDefault(node);
                if (pass == 0)
                {
                    this.JoinRow(node, at);
                }
                else if (at.Contravariant != default)
                {
                    scratch.Index[node] = pass;
                    placed = true;
                }

                scratch.Placed[node] = scratch.Placed.GetValueOrDefault(node).Join(pass == 0 ? new(at.Covariant, default) : new(default, at.Contravariant));
            }
        }

        return placed;

        // Whether nothing bounds the region of `row` from above but relations that a layer of a Type or the callee states between it and other regions of `call` (RegionBound.Formed).
        static bool UnderLayersAlone(LocalRegion row, Koto call)
        {
            foreach (var bound in row.Parents)
            {
                if (!bound.Formed || !ReferenceEquals(bound.Origin.Binder, call))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // SPEC 15.6.5: `longer`, a region judged through its sources, outlives `shorter` in the request's case `condition` (k) when each source
    // does, each at the entry rule's k | its Condition. k is numbered by the use's pair binders, a source's Condition by the region's body
    // (InBody), whose list is a prefix of the use's, so the join reads one numbering. `comparison`: JudgeOriginRelation's.
    private OriginJudgment JudgeLocalRegion(BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, BorrowPattern condition, in CallableInstance comparison)
    {
        if (!FixedIn(shorter, body))
        {
            return OriginJudgment.Proven;
        }

        var sources = this.LocalRegionSources(longer);
        var result = OriginJudgment.Proven;
        foreach (var source in sources)
        {
            if (!source.Cases.StandsFrom(condition))
            {
                continue; // no source in any case of the request
            }

            var judgment = this.ReachedRegion(source.Origin, source.Cases.Fixed, longer) ? this.JudgeLocalRegion(source.Origin, shorter, use, body, condition | source.Cases.Fixed, comparison)
                : this.JudgeOriginAtoms(source.Origin, shorter, use, body, condition | source.Cases.Fixed, comparison);
            if (judgment == OriginJudgment.Refuted)
            {
                return judgment;
            }

            if (judgment == OriginJudgment.Unknown || (judgment == OriginJudgment.Undecided && result == OriginJudgment.Proven))
            {
                result = judgment;
            }
        }

        return result;
    }

    // A bound recorded on a row (LocalRegion.Parents): its Origin, the use whose record brought it (LocalRegionSourceUse's evidence) and the
    // Semantics cases it exists in (SPEC 8.1.2, 15.3.1, 15.6.5, 8.15.2; PLAN G3087; the row's body binders, InBody): its row is owed there only (BoundOf), a `let` slot
    // that handed it on is the row's region alone there only (HandBound), or the meet that it was recorded on is (RecordOperands, TakeOperandBound).
    internal readonly record struct RegionBound(BoundOrigin Origin, Koto Evidence, RegionCases Cases = default) : IRegionEntry<RegionBound>
    {
        // SPEC 15.3.6: whether the bound is an own relation of the local or the call whose slot region it names (BoundOf, the one writer): it joins the candidate that others give and gives none.
        public bool Own { get; init; }

        // SPEC 15.3.6, 15.6.5: of a bound recorded on a meet (LocalRegion.MeetParents), that meet as its operands are read in the bound's cases, so whether the bound is
        // the row's region's is `Giving`'s answer (TakenBounds); null where the region is the whole end there; of one to be read again (LocalRegion.Unread), the meet as named; null in every other bound.
        public BoundOrigin? Beside { get; init; }

        // SPEC 15.6.1, 15.6.4 step 3: whether an argument whose own Type states it brings the bound: a layer's relation or a clause of the Type's declaration, none that the called
        // signature alone asks (BoundOf writes it; Binding.StatedAtArgument). The evidence of such a bound stays with the entry.
        public bool Formed { get; init; }

        // SPEC 15.3.6 ("Unless fixed by equality"), 15.6.4 step 3: whether the row that gives the bound is an equality (BoundOf), which fixes a call's region at every position (SolveCallRegions).
        public bool Equal { get; init; }

        internal RegionEntry Entry => new(this.Origin, this.Cases) { Own = this.Own };

        RegionBound IRegionEntry<RegionBound>.InCasesOf(RegionBound entry) => this with { Evidence = entry.Formed && !this.Formed ? entry.Evidence : this.Evidence, Cases = entry.Cases, Own = entry.Own, Formed = entry.Formed, Equal = entry.Equal };
    }

    // An Origin a slot region is recorded to outlive (LocalRegion.Targets) with its Semantics cases, as RegionBound's. An exact entry of a `let` row
    // (LetEntries; SPEC 15.3.6, 8.15.2; RS-7f c2, R-6 (a)) stands exactly in the cases whose bits of the row's E are its Condition (RegionCases.Exact), any other
    // from its Condition up. A composition carries the cases with the entry (R-6 (e)).
    internal readonly record struct RegionEntry(BoundOrigin Origin, RegionCases Cases = default) : IRegionEntry<RegionEntry>
    {
        public bool Own { get; init; }

        // SPEC 15.8.2: whether an argument brings the entry (ArgumentOrigin), so no relation of the body leads from it (SourcesAbove, LeadsTo).
        public bool Brought { get; init; }

        // SPEC 15.3.6 (RS-7f c2, R-1's side): whether an entry is its case's strongest lower bound (false: its upper bounds' meet), which the variable's candidate
        // is whole, also where it gives another variable's nothing (KeepGiving), and which the slot equals where it is that in every case (LocalRegion.Equality).
        public bool Lower { get; init; }

        // SPEC 15.3.6 ("No candidate"): whether the entry is what a region without a candidate is read as (RecordedLower), which gives another variable's
        // candidate nothing (LocalRegion.GivesNothing).
        public bool Recorded { get; init; }

        // SPEC 15.3.6 ("equal and solved as one"): whether the entry's Origin is the `var` region that the region is one variable with
        // (VarEqual), so its value is an equality (LocalRegion.Equality).
        public bool Equal { get; init; }

        // SPEC 15.8.2: whether the region's own body put the entry at a meet of its regions, so that only what nested bodies supply at it counts there: its
        // recorded bounds are asked by the value's fit (DECISIONS R7-M312; ReadAbove).
        public bool Relayed { get; init; }

        // SPEC 15.8.2: whether a nested body supplies the entry (LocalRegion.Supplied; ReadAbove), so no relation of the body leads from it: it decides nothing that an input
        // publishes (LeadsTo), and the published Origin is asked of it (SuppliedEnds).
        public bool Supplied { get; init; }

        bool IRegionEntry<RegionEntry>.Formed => false;

        BoundOrigin? IRegionEntry<RegionEntry>.Beside => null;

        RegionEntry IRegionEntry<RegionEntry>.InCasesOf(RegionEntry entry) => this with { Cases = entry.Cases, Own = entry.Own };
    }

    // SPEC 15.3.6, 15.3.5, 8.1.2, 8.15.2 (RS-F5a; DECISIONS R7-M339): a region variable's positions in its declaration's Type (RowOf), of
    // each polarity with the cases that have them, numbered as the region's body numbers its pair binders. Default: no position.
    internal readonly record struct RegionRow(PositionCases Covariant, PositionCases Contravariant)
    {
        // The row of a position of `variance` in every case. An opened pair slot, which exists only where its layer is a borrow, has it too:
        // each bound of such a region carries its layer's Condition, so no case without the slot reads a bound of it, and a variable it
        // joins by such a bound is joined in the cases that have the slot alone (CaseSet).
        internal static RegionRow Of(OriginVariance variance)
            => new(new(BorrowPattern.None, variance is OriginVariance.Covariant or OriginVariance.Invariant), new(BorrowPattern.None, variance is OriginVariance.Contravariant or OriginVariance.Invariant));

        internal RegionRow Join(RegionRow other) => new(this.Covariant.Join(other.Covariant), this.Contravariant.Join(other.Contravariant));

        // SPEC 8.15.2, 15.6.5 (O-751 (a)): whether the region has a position in the case whose borrows are `borrows`, so exists there: a pair
        // layer's slot exists only where its binder is a borrow. The one existence test: At reads it, and Missing.
        internal bool ExistsIn(BorrowPattern borrows) => this.Covariant.In(borrows) || this.Contravariant.In(borrows);

        // SPEC 8.15.2, 15.6.5 (O-751 (a)): the binders beyond `borrows` whose borrow cases have the region, where the case of `borrows` has
        // it not (ExistsIn): each position is a pair slot of one binder, so it exists where one of them is a borrow. None where it exists
        // there or has no position. Read by the oracle's meet arm, which asks an operand in those cases (Oracle.OutlivesWhere).
        internal BorrowPattern Missing(BorrowPattern borrows) => this.ExistsIn(borrows) ? BorrowPattern.None : (this.Covariant.Binders | this.Contravariant.Binders).Less(borrows);

        // SPEC 15.3.6 ("a pair layer's outer Origin is a position only in the cases where its binder is a borrow"): the variance in the case whose borrows
        // are `borrows`; with no position there (ExistsIn), Unused: the covariant candidate, else the contravariant one.
        internal OriginVariance At(BorrowPattern borrows) => !this.ExistsIn(borrows) ? OriginVariance.Unused
            : !this.Contravariant.In(borrows) ? OriginVariance.Covariant : this.Covariant.In(borrows) ? OriginVariance.Invariant : OriginVariance.Contravariant;
    }

    // One outlives cycle's variable (OutlivesCycles): its members (outlivesMembers[Start..Start+Count]), whether its candidate may read its
    // upper bounds (Uppers) and its lower bounds (Lowers) in some Semantics case (VisitOutlives; CaseLowers says which in a case), the OR of
    // the Conditions and of the Absents of the bounds between its members (Split, Absent: it is one variable in a case exactly where each stands there,
    // Whole; CaseSet), whether some bound of a member leaves in a larger case (Leaves),
    // and FixWaiting's visit (-1 waiting and unvisited, from 0 open in a pass, int.MaxValue fixed; a variable is created fixed, a close's
    // variables with a `let` slot wait, FixDeclaredRegions).
    private readonly record struct OutlivesVariable(int Start, int Count, bool Uppers, bool Lowers, BorrowPattern Split, BorrowPattern Absent, bool Leaves, int Visit)
    {
        // The binders that decide which bounds between the members stand.
        internal BorrowPattern Binders => this.Split | this.Absent;

        // Whether each bound between the members stands in the case whose borrows are `borrows` (RegionCases.In of them all).
        internal bool Whole(BorrowPattern borrows) => new RegionCases(this.Split, this.Absent).In(borrows);

        // Whether each stands in every case of `cases`.
        internal bool Whole(RegionCases cases) => cases.Within(new(this.Split, this.Absent));
    }

    // One member's row of a case variable (CaseSet) in the case whose borrows are Borrows: its set's first row (Set) and, on that row alone,
    // the variable's direction once asked (Lowers, CaseLowers), its upper bounds once read (Bounds, CaseBounds), the `var` region it is equal
    // to once read (Equal, VarEqual), whether its upper candidate is read (Read) and that candidate (Value, CaseValue), whether its upper bounds
    // are what a region without a candidate is only read as (Recorded, RegionEntry.Recorded) and its strongest lower bound there once read (Strongest, CaseStrongest).
    private readonly record struct CaseMember(BoundOrigin Member, BorrowPattern Borrows, int Set)
    {
        internal bool? Lowers { get; init; }

        internal (int Start, int Count)? Bounds { get; init; }

        internal bool Read { get; init; }

        internal BoundOrigin? Value { get; init; }

        internal bool Recorded { get; init; }

        internal (BoundOrigin? Value, bool Read) Equal { get; init; }

        internal (BoundOrigin? Value, bool Read) Strongest { get; init; }
    }

    // A target Origin's row: the bounds recorded on it (Parents, each with its evidence and its Semantics case, R1), for a local region
    // the Origins it is recorded to outlive (Targets, each with its case) and its slot's positions (Row, LocalRegionSlot), the memo of its
    // sources (Sources, current while Version is the graph's version) and, for a `let` region (PublishRegionValue) or a call's
    // (FixCallRegions), its value and the body that reads it so.
    // Pending (the owner's O-799 (P)): a `let` region fixed by its declaration's bounds whose value its body's end publishes
    // (CompletePendingCloses); it takes no entry past its declaration's (RecordBound, RecordRegionTarget: the relation's row records it once
    // the value is published, RecordAfterClose) and has no answer until then (RegionBounded).
    internal enum RegionFixing : byte
    {
        None,
        Declaration,
        Valued,
        Call,
        Pending,
    }

    internal sealed class LocalRegion
    {
        private RegionEntry published; // Published's one entry; an Origin of null: none, or several (entries)
        private List<RegionEntry>? entries; // Published's entries where there are several, reused

        // SPEC 15.6.5, 8.15.2 (R-6 (d)'s one member, RS-7f c2; PLAN G2514's rule D, B3): whether the one entry, at None with no Absent, is the
        // region's value in every Semantics case, read in turn: an Anchor, or a value MovingCases finds no pair binder can move (each atom a
        // fixed Origin other than a pair's outer one, or a region with one value in every case). A body nested in the region's own shares its
        // value's node (EqualRaw, R-7's every-case instance); any other row gets R-7's pairs per case (AddRegionPairs). Written with the
        // entries (Publish).
        internal bool OneValueInEveryCase { get; private set; }

        internal List<RegionBound> Parents { get; } = new();

        // Whether a relation other than an own one bounds the region from above: an own one gives it nothing (SPEC 15.3.6).
        internal bool BoundAbove => this.Parents.Exists(static x => !x.Own);

        // The bounds recorded on a meet that names this region in some case (RecordOperands), null before the first. Apart from Parents, which the existence walk and
        // the outlives cycles read: such a bound counts only for a region that has a candidate without it, and is read by TakenBounds alone.
        internal List<RegionBound>? MeetParents { get; set; }

        // The bounds of this region, where its call waits (RecordRegionParent), and of meets that name it (RecordOperands), taken before it had its value, each beside that end
        // (RegionBound.Beside), null before the first: read again once it is published (HandUnread), and no bound of the region, so no walk and no candidate reads them.
        internal List<RegionBound>? Unread { get; set; }

        internal List<RegionEntry> Targets { get; } = new();

        // The Origins a meet with this region as an operand is recorded to outlive, each of which the region outlives (RecordRegionTarget;
        // SPEC 15.3.6), null before the first. Apart from Targets, which a `let` slot's CaseStrongest compares: a call's region there is compared
        // as an atom, never read in turn. The walk reads both (ChainsOf).
        [Transitional("PLAN G1589", Reason = "CaseStrongest compares a call's region as an atom; the entries join Targets when it reads a call's region in turn.")]
        internal List<RegionEntry>? MeetTargets { get; set; }

        // What nested bodies and the rows that only check (BindingObligation.OnlyChecks), of whichever body, supply at this region or at a meet that names it (RecordSupply), each a source
        // of the region and no bound of it (SPEC 15.8.2, 15.6.5; ReadAbove and Retention's AddRegionMeet read them), null before the first; where a reader says "a nested body supplies", it
        // means both. Own, what another row of the region's own body puts there (RecordSupply), whose bounds, at a meet, its value's fit asks.
        // Meet: that meet, null at the region alone.
        internal List<(RegionEntry Entry, BoundOrigin? Meet)>? Supplied { get; set; }

        // SPEC 15.3.6 ("What is only checked"): the Origins that the relations which give no bound have at their shorter end, this region at the longer one (RecordChecked; OnlyChecked is that
        // of the region at the shorter end): none of its Targets, and read beside them where 15.8.2 asks whether the body's relations lead from the region to an Origin (LowersLead), the one
        // reader. In whatever case each stands, as no entry keeps its cases: one that is there in some case alone is read as there, which asks more and never less. Null before the first.
        internal List<BoundOrigin>? CheckedTargets { get; set; }

        // The Origins a `Pending` region is recorded to outlive past its declaration (RecordRegionTarget), no bound of its value: a close at its
        // body's end reads them where the region is equal to a `var` region (VisitRing), which has them too. Null before the first.
        internal List<RegionEntry>? Waited { get; set; }

        // SPEC 15.6.5 ("a region solved from its lower bounds outlives each fixed or finite one"), 15.3.6, 8.15.2: of a `let` region without a candidate that is solved
        // from its lower bounds, so not by own relations alone (LowersExist), what its declaration leads to, each in its case (LetEntries); null before the first. A nested body's graph says it (AddRegionPairs).
        internal List<RegionEntry>? Told { get; set; }

        // Every lower bound of the region, Targets then MeetTargets (Below): the one read of a walk that takes both (PLAN G2199).
        internal int BelowCount => this.Targets.Count + (this.MeetTargets?.Count ?? 0);

        internal RegionRow Row { get; set; } // a call's region: its positions in the call's signature (RecordOpenings; an input's, PlaceBelow)

        internal List<RegionEntry> Sources { get; } = new();

        // SPEC 15.3.6, 15.4.4, 8.15.2 (RegionSolution Rule 3's floor form, the owner's O-727 (a); RS-7a, DECISIONS R7-M347): what a `let`
        // region's declaration fixes (or an equality, FixedRegion; or a call's region's call, FixCallRegions), as entries (Origin, Condition): in each Semantics case the region's
        // value outlives the meet of the entries present there, and is that meet for a row reading its upper bounds; a lower
        // `let` row has one exact entry per case (RegionCases.Exact, Lower; LetEntries). Written by each
        // publication alone (Publish: PublishRegionValue, FixCallRegions, reset with the values by ResetLocalRegions); empty where the declaration fixes no
        // value or none is published. No reader keeps the span across a publication or the pass's reset. Raw: each read completes its
        // entries (CompletedOrigin), as Final's proof of a deferred default completes an atom with no new publication. A single
        // entry is held in the row.
        internal ReadOnlySpan<RegionEntry> Published => this.published.Origin is not null ? new(in this.published) : (ReadOnlySpan<RegionEntry>)CollectionsMarshal.AsSpan(this.entries);

        // SPEC 15.3.6, 8.15.2 (RS-7f c2, R-6 (d)): the row's one value in every case, null with none (an empty row, a row with an entry per
        // case or an exact one), which FixedRegion, its case-free reader, never meets (a broken contract there).
        internal BoundOrigin? Value => this.published is { Origin: { } one, Cases.IsEvery: true } ? one : null;

        // How the value is published (DECISIONS R8-M56 as amended, PLAN G1369, C-548): an inclusion (false: the value outlives the region,
        // which may lie inside it), or an equality (true: a slot fixed by equality, FixedRegion, bounded both ways, SPEC 15.3.6 "Unless
        // fixed by equality", where no inclusion is read through the equality's end; an end that holds an inclusion makes it one; a `let` slot
        // that is one variable with a `var` region, 15.3.6 "equal and solved as one", PLAN G3149, or whose value is its strongest lower bound in
        // every case; and a call's region, which is its candidate, 15.6.4 step 3). Written with the value (PublishRegionValue; FixedKind and FixCallRegions for theirs). Read by ReadsLetValue (O-400
        // (b)'s limit, FixedKind's reading of an equality's end) and EqualValue (what a Callable comparison reads).
        internal bool Equality { get; set; }

        // SPEC 15.3.6 ("No candidate": "after `let t = e`, where `e` is `.None`, t's region is e's"): whether the region is its value: by the value's kind, or as
        // it has no candidate and is only read as what its row forms. No equality fixes it for that (FixedByEquality). Read by a Callable comparison's ends.
        internal bool EqualsValue => this.Equality || this.GivesNothing;

        // SPEC 15.3.6 ("Unless fixed by equality"): whether an equality fixes the region. None fixes a slot that equals its strongest lower bound (RegionEntry.Lower):
        // that is its candidate, so what bounds it stays an own relation of the local. Read by OwnEnd, HandOmittedBounds and LocalSlot.
        internal bool FixedByEquality => this.Equality && !this.published.Lower;

        // A `let` local's region that merges a stored part met on several of its paths (DECISIONS R8-M56; LocalBorrowType's MarkMerged), read
        // by a name outside its body alone (UnmergedSelection: the owner's O-534 (a) interim limit). Written with the value (PublishRegionValue resets it).
        internal bool Merged { get; set; }

        // SPEC 15.3.4, 15.4.4: whether a Name that the local's annotation declares stands for the region. Written where the declaration forms the
        // region of an Origin it leaves open (DeclaredRegion), reset with the values; read by MarkMerged.
        internal bool Named { get; set; }

        // SPEC 15.3.6, 15.4.4 (DECISIONS R8-M56, R7-M225, R7-M256 as amended, R7-M305): whether a `let` region's declaration has fixed it
        // (Declaration, PublishRegionValue; with no Value: FixedWithNoCandidate), and how a call's region is fixed: by a `let` declaration
        // that fixes it as the Origin it fixes for a region (Declaration: fixed in the bodies nested in its own), or by its call (its value
        // known at the call in each case, in its own body too; PLAN G1862): valued by the call's evidence, it takes its call's further relations
        // as bounds (Valued, RecordOpenings), until the call has formed its last (Call, FixCallRegions, with each region bounded in every
        // case; PLAN G2043). Reset with the values (ResetLocalRegions); read by FormingCallRegion (not None) and FixedAtCall (Valued or
        // Call), and by the bound recorders (Call alone).
        internal RegionFixing FixedBy { get; set; }

        internal Koto? Body { get; set; }

        internal int Version { get; set; } = -1;

        // The completed defaults Sources were walked at: Sources store completed Origins, so a completed default (Final's proof of a deferred
        // slot) makes them stale, as it moves the region table's key (TableHolds; RS-3 M8).
        internal int SourcesDefaults { get; set; }

        // J2: for a waited variable's own solution `(E and region)`, its region (RecordOpening); null for any other Origin.
        internal BoundOrigin? Solved { get; set; }

        // SPEC 15.3.6, 23.1 (the owner's O-835 (A)): for a call's region whose variable a clause made `static` (CloseStatics), that clause,
        // published with the call's openings (RecordOpenings) or by its construction (JoinOwnerBounds); a fit to it relates it (CallFitRow).
        // Reset with Solved.
        internal Koto? StaticClause { get; set; }

        // SPEC 15.3.6, 8.15.2 (RS-7f c2, R-1): E, the pair binders an exact row's entries (LetEntries) are told apart by, each standing exactly
        // where a case's bits of E are its Condition; None for any other row. Written with Published.
        internal BorrowPattern Exact { get; private set; }

        // SPEC 14.9.2 step 3, 15.3.6: of a waited part's region (PartRegion), the Origin at its position of the Type that its place has from its typed parts;
        // of a place's own region (PlaceRegion), what such a part reads there: the Origin that the typed parts state alike, or itself; null for any other.
        internal BoundOrigin? Place { get; set; }

        // SPEC 15.3.6, 15.4.4 ("a `let` local's region has only the candidate its declaration fixes"): whether the declaration that published this region, or
        // published one whose value names it, a call's, found that no entry of the value gives a candidate anything in any case (KeepGiving), reading no
        // region that waits: it has no candidate, for good. PublishRegionValue writes it; the existence walk ends there (Meets). Reset with Published.
        internal bool GivesNothing { get; set; }

        // SPEC 15.3.6, 15.6.4 step 3 ("with each region that value names read in turn"), 8.15.2: for a region fixed at its call, whether a later statement of the body can
        // still change what its value gives: an entry names an Origin that is not settled (Settled), a `var`'s region, or a case has no entry as its value is not known yet
        // (one without a candidate for good has none either). Such a value is complete with its body. Written with Published by a call's publication, read by CallRegionComplete, reset with Published.
        internal bool Unsettled { get; set; }

        // SPEC 15.3.6 ("a relation of its result's destination or of a later use giving them none"): of a call's region that waits for its body's end in some case, the bounds
        // that the call itself recorded and, as its Row, the place that the call's Types give it (AsRecorded, SolveCallRegions; RegionScratch.Placed), over which it is solved there
        // (SolveWaitedCalls); null for any other, and after that solve.
        internal LocalRegion? AtCall { get; set; }

        // The row that a candidate reads the region by: while it waits, what its call recorded (AtCall), as what a later use gives a `let` slot that holds it takes no part there.
        internal LocalRegion ForCandidate => this.AtCall ?? this;

        // SPEC 15.6.5 ("A region whose candidate a nested body or a Constraint proof takes as its value ... outlives that candidate in its own body"),
        // 8.15.2: the cases, patterns of its definition's varying binders (PatternsIn's bits), in which its candidate was used, in turn included. The one record of
        // that use, by each reader of a candidate: a proof of Owned (StaticOrigin: a Constraint, a conformance's condition, a late use's too, an erasure, a capture, a runtime
        // test) from the judgment on (Take), a nested body that carries the region (MarkTaken). No other judgment uses one:
        // an identity proof reads published values alone (IdentityProven), and applicability only structural parts (15.6.1). Read by A5 (ReadsShorter).
        internal ulong Taken { get; set; }

        // SPEC 15.3.6 ("What is only checked"), 15.6.5 (PLAN G2658): whether a relation of its body that gives it no bound, as it only checks (RecordChecked), as every region there had
        // closed (completedBody), or as a slot's meet gives it alone at the end (MarkGiven), has it at its shorter end: no candidate read that relation, so A5 checks it against the
        // region's value (ReadsShorter).
        internal bool OnlyChecked { get; set; }

        // SPEC 15.3.6, 8.15.2 (PLAN G3721): whether what its published value is read as at the end of Final differs by Semantics case (ValueNumbers), also where it was
        // published as one value in every case, so that its own body reads it at each (ReadByCase). Written by MarkGiven.
        internal bool ByCase { get; set; }

        // Published's one writer (PublishRegionValue, FixCallRegions, ResetLocalRegions): the value the declaration or the call fixes, or null with none,
        // and OneValueInEveryCase by `every`, the numbers that can move it (MovingCases), for one entry with no Condition alone (Value).
        internal void Publish(ReadOnlySpan<RegionEntry> value, BorrowPattern every)
        {
            (this.Exact, this.GivesNothing, this.Unsettled) = (BorrowPattern.None, false, false);
            foreach (var entry in value)
            {
                this.Exact |= entry.Cases.Absent.IsNone ? BorrowPattern.None : entry.Cases.Numbers;
            }

            this.published = value.Length == 1 ? value[0] : default;
            this.entries?.Clear();
            if (value.Length > 1)
            {
                (this.entries ??= new()).AddRange(value);
            }

            this.OneValueInEveryCase = this.Value is { } one && (one.Kind == OriginKind.Anchor || every.IsNone);
        }

        // A row of its own with the bounds recorded so far, which no later relation joins, at the place `placed` (AtCall).
        internal LocalRegion AsRecorded(RegionRow placed)
        {
            var row = new LocalRegion { Row = placed, MeetTargets = this.MeetTargets is null ? null : [.. this.MeetTargets] };
            row.Parents.AddRange(this.Parents);
            row.Targets.AddRange(this.Targets);
            return row;
        }

        // The `i`-th lower bound, below BelowCount.
        internal RegionEntry Below(int i) => i < this.Targets.Count ? this.Targets[i] : this.MeetTargets![i - this.Targets.Count];
    }
}
