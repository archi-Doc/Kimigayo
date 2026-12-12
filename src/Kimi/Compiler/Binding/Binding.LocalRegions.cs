// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The local-region graph (SPEC 15.3.6, 15.4.4): the region slots of a region owner's Type (IsRegionOwner: every local, Pattern binding
// and for slot, and a Subject borrowed in place (its match or for construct; SPEC 15.1.6); LocalRegionSlot, with its row; ValuedRegion,
// one with its value), the bounds recorded on them (RecordLocalRegionBound, RecordRegionBound) and the lower bounds a slot region is
// recorded to outlive (RecordRegionTarget; itself or as a meet's operand), their finite
// sources (LocalRegionSources) and the value that brought a source in
// (LocalRegionSourceUse), and the relations judged through those sources (RegionContains, JudgeLocalRegion). A row is read through one
// find (Region) and written through one create (WrittenRegion); whether a bound is recorded on it is one read (HasRecordedBound).
// A local input (BoundOrigin.IsLocalInput: SPEC 15.3.4's body inference variable in a local's initialized Type or an anonymous function's
// parameter) is a region variable as a slot is (RegionVariable; PLAN G1756 B): its row is its variance in its declaration's Type, written
// where the Type is bound (LocalInputRows), it records lower bounds, its body is the one that formed it (RegionBody; a literal's parameter's
// is the literal's evaluating body), and it takes RegionValue's `var` path; its Type occurrence stays its proof site (VarCandidate,
// LowerEnds and EveryCase read the premises and pair binders visible there, its declaring body's).
// The rows are a pass part's (PassPart.Regions; DECISIONS BU-220's D-9 line): the find reads the library layer's part first, then the
// running pass's, and a new row goes into the running pass's. The Types that carry the regions are Binding.LocalRegions.Types.cs's.
// Output (PLAN G492-a (ii); R7-O2 A1, A4-L): a `let` local's region has a value, the Origin its declaration fixes for the slot
// (PublishRegionValue: an unwritten slot's, the initializer's Origin there, LocalBorrowType; a slot its written Type omits, the
// candidate of SPEC 15.3.6's table over the bounds its declaration recorded, FixDeclaredRegions), also recorded as a bound of
// the region, an inclusion (the value outlives the region), or none where those bounds reach nothing (Reaches): the region is then fixed
// with no candidate (FixedWithNoCandidate), whatever bound a later use records on it, and its own body reads the region itself;
// a slot that the local's equality fixes, `let` or `var`, is a region whose
// value is the equality's other end as the body reads it, an equality, or an inclusion where that end holds a region published as one
// (FixedRegion, LocalRegion.Equality; SPEC 15.3.6 "Unless fixed by equality", PLAN G1369). Its
// readers at a use: RegionValueAtUse (an Origin; SuppliedAtUse and so OriginAtUse read through it) and RegionValuesAt (a Type),
// RegionalAt and NamesOperand (a typed borrow's or a pointer conversion's operand
// reading, 13.5.6, 5.4) through it. RegionValue is the
// one reading of any local region's SPEC 15.3.6 value: a published value as published, none for a `let` region without one,
// any other `var` region's its own candidate in
// its reading cycle (SPEC 15.3.6: its row's candidate over its recorded bounds, FixWaiting's pass); a body that carries the region
// (CarriedIn) reads it so (the view's row 6, the body's oracle, StaticOrigin through ValueIn). CandidateEntries is RegionValue's
// second reader: it gives the body's oracle the same candidate as entries. PositionValue reads a region of a Closure's body, or a meet of
// regions (its operands' meet in each case, one above where each region operand is; R7-M254), at the Closure's published position
// (LocalRegions.Types' Resolve; DECISIONS R7-M249, R7-M251, R7-M254): at a contravariant or invariant position, its values at its
// occurrences' weakest cases (WeakestCases), as (Value, Exact, Differs): Exact where they are one Origin that is its value in every case
// containing them, Differs where its values over fixed atoms provably differ by case or one has no end the position can name (ValueAt),
// and dev's reading (RegionValue for a region variable,
// SourcesValue over every source for a call's open region) elsewhere (any other position, Many, an unresolved comparison). Output also
// (RegionLimit; PLAN G1584 P1, G1801; the owner's O-653 (A)): a region published at one Origin where none is exact in every case (a `let`
// region whose case-free ends differ, a Closure's published slot whose values differ) is the located Unsupported_Kd at the region's binder
// and the region's Unbound image, which rests on it. SourcesValue is the one owner of a call's open region's meet of its sources present in
// a case, read by Resolve and Retention's AddRegionMeet. Their root-scoped memos (regionPositions, positionReads) are cleared at each
// root's query. Each bound and target holds the Condition of the Semantics
// cases it exists in (R1), and Sources each source's minimal Conditions; RegionValue(origin, cases) reads a request's cases (LowerEnds),
// with their limited cases (LimitedCases, RS-F1b-0), which change no value.
// An outlives cycle is one variable only in the cases whose bounds close it (CaseSet, the one membership test): a case request's upper
// entries are those of the members on the reader's cycle of that case's bounds, a member off it read in turn where its bound holds
// (UpperEntries, CaseValue), so no upper entry names a member of its own outlives variable at any case. Its direction is the case's too
// (CaseLowers): the positions there of the members joined there. LowerEnds reads both in each case of its request; NamesWaiting, C2 and the
// reading-cycle sets read the joined cycles (PLAN G1504).
// ValueIn reads RegionValue's result, completed in RegionValue's returns
// (ResolveReceiver(CompletedOrigin(x))), and a deferred result slot's atom (R7-O2 O2-F) that Final has not proven as a reading with no
// answer yet (the deferral fact). A `let` region that merges a stored part met on several of the local's paths is marked so
// (LocalRegion.Merged, LocalBorrowType), read by a name outside its body alone, which reads its path region where the name has a root
// (PathRegion, PLAN G922 U2), else is the located limit (U1). A call's region that a published value names,
// itself or a meet's operand, is marked fixed by that declaration (LocalRegion.FixedBy, Declaration; SPEC 15.3.6, 15.4.4), read by
// OriginClasses' FormingCallRegion, once no body is being bound; a call's open region (IsOpenStandIn) with an upper bound recorded at its
// call in every case is fixed at its call once its last relation is formed (RecordOpening for case limits, FixCallRegions otherwise;
// FixedBy, Call; DECISIONS R7-M256 as amended, PLAN G1862): its value is its 15.3.6 row's candidate over those bounds (RegionValue:
// SourcesValue), it records no later bound (RecordLocalRegionBound, RecordRegionBound), and its own body reads it as that value: a fixed
// Origin where the value is one, else the value's class (the view's ClassifyAtom), equal in each case to its value there (the body's
// oracle).
// FixDeclaredRegions (R7-O2 A4-L) reads a local's declaration once its last bound is recorded (its fit, its Type's well-formedness, its
// clauses, which it records itself as region bounds) and publishes each of a `let` local's regions with no value with its own
// candidate, or leaves it without one; a sibling region that reads back to it stays that variable (FixWaiting; the owner's O-544 (b)).
// It adds no obligation row.
// Invariants: a value holds no region of its own body that publishes a value (each is read through once, when published), so a read at
// a use is one step; it may hold a `var` region of its own body that publishes none (a `let` initializer, or an equality, naming a `var`
// local), which a use in that body reads as the region and RegionValue as its value, its own candidate in its reading cycle; a value
// names no region whose value names it back, at any case (the pass's cut, C1 and C2, RegionValue), and a case read reads its bounds'
// values at case 0, so every in-turn read ends, a read through a carried region moving one body outward (DECISIONS R8-M56 (ii) fact
// (a), as amended); values and bounds are reset each pass
// (ResetLocalRegions), and so are the outlives tables with their kept prefix; an outlives-cycle run starts at BeginOutlivesRun, and
// ReadsAtVersion is the one staleness test of ValueIn's reads and the kept prefix; a `var` region publishes no value unless its slot
// is fixed by equality (SPEC 15.3.6): a use in its own body reads the region, and only RegionValue (where a body carries it, or its own
// body's oracle) reads its value, its own candidate in its reading cycle; a lower reading's value is an Origin the region outlives,
// whatever its other bounds are, and its other end one proven to outlive the region (CheckedEnd), so a reader takes each claim from its
// own end. A bound's parent is stored as its store read it at the bound's use (the owner's
// O-385 (a): a body row's ends as the row reads them, SuppliedAtUse with the row; a `let` value as published; an initializer alias as
// its producers read it) and read as held: LocalRegionSources, LocalRegionBound and LocalRegionSourceUse apply the receiver resolution
// alone over its completion (ResolveReceiver over CompletedOrigin; a Closure is classified after its body's bounds are stored, which
// moves the graph's version), never OriginAtUse (DECISIONS R4-M133 as amended).
// A written Origin binds as the slot it names, not its value (BindOrigin through SlotAtUse): the value is read at each use, by the
// readers above, and a written Origin's region is what a comparison constrains.
// Must not: let a reader at a use in the local's own body take a `let` slot as written. The one exception, decided at one place
// (Binding.OriginProof's OriginAtUse with the comparison): a Callable comparison's relation, in its walk and its conditions alike, is a
// later use that constrains the slot, so it reads the region, an inference variable (SlotAtUse; the owner's O-363 (a)). It constrains
// the region only where the region is named, so a read elsewhere still takes the value (O-375 Q1 (a)). A nested function's signature or
// body reads the region, fixed there (SPEC 15.3.4, DECISIONS BU-28), as a fixed Origin equal to its value where the body carries it
// (CarriedIn; SPEC 15.6.5's Closure sentence).
public sealed partial class Binding
{
    // A waiting region's entry in regionVariables before OutlivesCycles visits it.
    private const int Unvisited = int.MinValue;

    // A variable's visit (OutlivesVariable.Visit) closed by a pass that stores nothing, still in that pass (above every visit number).
    private const int ClosedInPass = int.MaxValue - 1;

    private readonly List<BoundOrigin> regionWork = new();
    private readonly HashSet<BoundOrigin> regionVisited = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Koto? Value, BoundOrigin? Parent)> regionEvidence = new();

    // LocalRegionSources' walk (r2.4): its work items (node, Condition), and the reached map, each node's minimal Conditions as chains in
    // sourceConditions (Next: the node's next stored one, -1 at its end); LowerReach's too; scratches reused per walk.
    private readonly List<RegionEntry> sourceWork = new();
    private readonly Dictionary<BoundOrigin, int> sourceReached = new(ReferenceEqualityComparer.Instance);
    private readonly List<(ulong Condition, int Next)> sourceConditions = new();

    // The bound atoms BoundAtoms reads with their bounds' Conditions, and LowerReach's ends, one range per reader (OutlivesCycles,
    // UpperEntries, CaseValue, CheckedEnd), read by index and removed, as runs nest; reused.
    private readonly List<RegionEntry> valueAtoms = new();

    // LocalRegions.Types' Resolve's positions, one per region of the body per resolved root (PositionOf; DECISIONS R7-M249, R7-M251),
    // and the reads at them (PositionValue), keyed by the region, the position's variance and its weakest cases: cleared at each root's
    // query, so a region's OccurrenceOf walk and its case passes run once per root and position.
    private readonly Dictionary<BoundOrigin, RegionPosition> regionPositions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(BoundOrigin, OriginVariance, ulong, bool), (BoundOrigin? Value, bool Exact, bool Differs)> positionReads = new();

    // PositionValue's Read: the cases it reads, the weakest cases and those above a case with no value (AboveCases), each with its value
    // once read; one range per Read, read by index and removed, as valueAtoms' ranges are; reused.
    private readonly List<(ulong Case, BoundOrigin? Value)> positionCases = new();

    // The outlives cycles (SPEC 15.3.6, chapter 15 :445): OutlivesCycles' strongly connected sets over the upper bounds BoundAtoms reads of
    // the regions read through (ReadThrough), each set one variable whose members keep their own rows (the joined cycles; a case's upper
    // bounds read CaseSet). regionVariables: a region's
    // variable, an index into outlivesVariables; while the pass's visit of it is open, its outlivesStack position complemented (< 0); a
    // waiting region not yet visited, Unvisited. outlivesMembers: each variable's members, one run per variable in closing order. A run
    // (FixDeclaredRegions' close, RegionValue's `var` candidate, CandidateEntries) records both list counts on entry (BeginOutlivesRun)
    // and, in a `finally`, keeps its closed variables or truncates both lists to those counts (EndOutlivesRun), so a run nested in another
    // leaves the outer one intact. Readers reach the tables by index only, as a nested run appends to them. outlivesKept: the first
    // Members members and Variables variables, a prefix of the lists (emptied with them, ResetLocalRegions), earlier runs' closed
    // variables, which later runs meet as closed; they hold at region-graph version Version (-1 once stale) while no body is being bound
    // (DECISIONS R7-M185).
    private readonly Dictionary<BoundOrigin, int> regionVariables = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundOrigin> outlivesMembers = new();
    private readonly List<OutlivesVariable> outlivesVariables = new();
    private readonly List<(BoundOrigin Region, bool Bounded, bool Always, ulong Split)> outlivesStack = new();

    // The case variables (CaseSet): each member's state in a case, keyed by (member, the case's borrows): its preorder index complemented
    // while its visit is open, its set once closed, the set's first row in caseSets, which holds each closed set's members together
    // (CaseMember); one range of rows and keys per reader (UpperEntries, FixWaiting's close, RegionValue's stored region, LetValue), read
    // by index and removed at its end (EndCaseSets), as runs nest; the visit's stack. UpperEntries' reads in turn: (member, joined
    // Condition) in caseWork and the case variables read, (set, joined Condition), in caseReads, cleared at its return. Reused.
    private readonly Dictionary<(BoundOrigin, ulong), int> caseMembers = new();
    private readonly List<CaseMember> caseSets = new();
    private readonly List<BoundOrigin> caseStack = new();
    private readonly List<(BoundOrigin Member, ulong Joined)> caseWork = new();
    private readonly HashSet<(int, ulong)> caseReads = new();

    // Limited's partition (RS-F1b, ReadingCycle) of the pass's open variables over the read edges present at a borrows, keyed by
    // (variable, borrows): its preorder complemented while its visit is open, its set's root preorder once closed; one partition per
    // (close, borrows), kept for the close's members and cleared at the close's start and end (FixWaiting), as a reader's case
    // variables are kept for its range; the visit's stack, and the Conditions of the edges followed (cycleConditions, below); reused.
    private readonly Dictionary<(int, ulong), int> cycleWalk = new();
    private readonly List<int> cycleStack = new();

    // The reading-cycle pass's scratch (FixWaiting; FixDeclaredRegions' `let` pass, RegionValue's `var` pass), as passes nest: the visit's
    // stack of the variables not yet fixed (waitingSet), each member's two ends and limited cases for the pass's request (VarCandidate:
    // its candidate, its other end in every case of the request, LowerEnds' LimitedCases) at its outlivesMembers index, read at its set's
    // close (waitingCandidates, grown at a
    // close, truncated to its count at a pass's start when the pass ends), C2's member states (waitingExits, one variable's walk), the
    // variables a pass that stores nothing closed (waitingClosed, ClosedInPass until RegionValue's end), the visit counter (waitingVisits,
    // restored when a pass ends) and the running pass's request (the non-borrows of the case it reads, R2, or null for the case-free
    // value, D1), its root's mark, by which a case request admits (SolutionSet), whether it stores (the case-free value at the
    // outermost pass on a row that is not frozen) and the region a case request asks (Asked; null otherwise: the other members' ends are
    // not read, and a `let` slot's later relations are judged against its published value), whose upper end LowerEnds checks (CheckedEnd)
    // (waitingPass), set at its start (below); reused.
    private readonly List<int> waitingSet = new();
    private readonly List<(BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Lowers)> waitingCandidates = new();
    private readonly Dictionary<BoundOrigin, int> waitingExits = new(ReferenceEqualityComparer.Instance);
    private readonly List<int> waitingClosed = new();

    // ValueIn's reads once no body is being bound, per (Origin, body) and region-graph version (valueInVersion; stale at each run's start,
    // BeginRun): a DAG of regions is read in turn, so an unmemoized reading is exponential in its depth; reused. The body is keyed by its
    // SourceRef (R7-N5 B8; DECISIONS BU-220: one run's memo, within one numbering; a module's top-level statements have no symbol).
    private readonly Dictionary<(BoundOrigin Origin, SourceRef Body), BoundOrigin> valueInReads = new();

    // The running pass's part of the rows (PassPart.Regions), which its steps write and reset; the driver hands it over (EnterPass),
    // Binding's own between Binds.
    private Dictionary<BoundOrigin, LocalRegion> localRegions;
    private int regionVersion;
    private int regionValues;
    private int valueInVersion = -1;
    private (int Members, int Variables, int Version) outlivesKept; // The outlives cycles' kept variables (above).
    private int waitingVisits; // The reading-cycle pass's visit counter and the running pass (above).
    private ulong? cycleConditions; // Limited's partition's followed Conditions in the running close (above).
    private (ulong? Request, BoundOrigin? Mark, bool Stores, BoundOrigin? Asked) waitingPass;
    private int waitingStart; // the closing reading-cycle set's first index in waitingSet (Limited's conditions)
    private VariableKoto? fixingLocal; // the local FixDeclaredRegions is fixing (DeclaredInput; not reentrant)

    // The deferral fact (R7-O2 A1+A2; the owner's O-471 (a)): whether a ValueIn reading since its reader cleared it met a region with no
    // answer yet (NoAnswerYet: a deferred atom, a local region whose bounds are incomplete, or one whose variable waits in a pass), which
    // stays the region: the reader's answer depends on that body's binding or on that pass (StaticOrigin).
    private bool readsUnboundedRegion;

    // RS-F1b (PLAN G1904): the first region a judgment's case read met with a limited case (LimitedCases: ReadValueIn at its own case, At;
    // ValueAt over the case's up-set, any), or the one whose value at a published position has no end the position can name (ValueAt),
    // which the judgment takes and resets per case (StaticOrigin's borrow pattern, PositionValue's weakest case) and records as the located
    // limit (RegionLimit).
    private BoundOrigin? limitedRead;

    // A row's entry (RegionBound, RegionEntry) as R1's one merge (MergeEntry) reads and replaces it.
    private interface IRegionEntry<TEntry>
        where TEntry : struct, IRegionEntry<TEntry>
    {
        BoundOrigin Origin { get; }

        ulong Condition { get; }

        TEntry WithCondition(ulong condition);
    }

    // The region graph's version: every recorded bound moves it, so a body's last one is the whole-body graph.
    internal int RegionVersion => this.regionVersion;

    internal static bool IsLocalRegion(BoundOrigin origin)
        => origin.Open || (origin is { Kind: OriginKind.Inference, Binder: { } binder, Slot: < 0 } && IsRegionOwner(binder));

    // SPEC 14.8.2, 14.6.1, 15.4.4, 15.6.5, 15.1.6: the declarations whose Types have region slots, the body locals (DeclaringPart).
    internal static bool IsRegionOwner(Koto declaration) => DeclaringPart(declaration) is not null;

    // The region owners, one row each, and each one's declaring part, the node a use within is "the one being declared" (LocalRegionOf;
    // ruling G922-34): every local, every Pattern binding (a BindingPattern form) and every for slot (a name a ForKoto declares, never its
    // Iterable) is its own; a Subject borrowed in place (SPEC 15.1.6) is owned by its match or for construct and declared by its Subject,
    // the match's Expression or the for construct's Iterable. Any other declaration owns no region: null.
    internal static Koto? DeclaringPart(Koto declaration)
        => declaration switch
        {
            VariableKoto or SyntaxFormKoto { Akind: KotoKind.BindingPattern } => declaration,
            IdentifierNameKoto { Parent: ForKoto loop } when !ReferenceEquals(loop.Iterable, declaration) => declaration,
            MatchKoto match => match.Expression,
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
                if (ReferenceEquals(source.Origin, origin) || (this.ReachedRegion(source.Origin, expression) && this.RegionContains(source.Origin, origin)))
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
    // Each source with the Condition of the path that reaches it (R2, r2.4: a work item is (node, Condition), the OR of its path's entries'
    // Conditions, a meet's operands inheriting it). An item is skipped iff some reached Condition of its node is present in its own;
    // otherwise it replaces every reached one it lies within and the node is expanded again, so each node keeps its minimal Conditions,
    // and Sources keeps them per Origin by R1's merge. With every Condition 0 each node has one item: dev's walk, order and Sources.
    internal ReadOnlySpan<RegionEntry> LocalRegionSources(BoundOrigin origin)
    {
        if (this.Region(origin) is not { } region)
        {
            return [];
        }

        if (!Current(region.Version, this.regionVersion))
        {
            region.Sources.Clear();
            this.sourceWork.Clear();
            this.sourceReached.Clear();
            this.sourceConditions.Clear();
            this.sourceWork.Add(new(origin, 0));
            while (this.sourceWork.Count != 0)
            {
                var (current, condition) = this.sourceWork[^1];
                this.sourceWork.RemoveAt(this.sourceWork.Count - 1);
                if (!this.ReachSource(current, condition))
                {
                    continue;
                }

                if (!ReferenceEquals(current, origin) && (EnclosingAtom(current, origin.Body) || this.ReachedRegion(current, origin)))
                {
                    MergeEntry(region, region.Sources, new RegionEntry(current, condition)); // SPEC 15.6.5, 15.3.6: fixed in the region's own body, or reached, so a source there, never followed.
                    continue;
                }

                if (this.Region(current) is { } parents)
                {
                    for (var i = parents.Parents.Count - 1; i >= 0; i--)
                    {
                        this.sourceWork.Add(new(this.ResolveReceiver(this.CompletedOrigin(parents.Parents[i].Origin)), condition | parents.Parents[i].Condition));
                    }
                }

                if (current.Kind == OriginKind.Intersection)
                {
                    for (var i = 0; i < current.Operands.Count; i++)
                    {
                        this.sourceWork.Add(new(current.Operands[i], condition));
                    }
                }
                else if (!IsLocalRegion(current) && current.Kind != OriginKind.Inference)
                {
                    // A finite Origin keeps its own Loan anchor in addition to constraints reaching it.
                    MergeEntry(region, region.Sources, new RegionEntry(current, condition));
                }
            }

            region.Version = this.regionVersion;
        }

        return CollectionsMarshal.AsSpan(region.Sources);
    }

    // The `index`-th bound recorded as outliving `origin` directly, as stored, its receivers resolved (LocalRegionSources follows them to
    // the finite sources), with its Condition, the Semantics cases it exists in (R1; SPEC 8.15.2, 15.6.5): a reader that makes it a
    // premise holds it in those cases only (J1); null past the last.
    internal RegionEntry? LocalRegionBound(BoundOrigin origin, int index)
        => this.Region(origin) is { } region && index < region.Parents.Count
            ? new RegionEntry(this.ResolveReceiver(this.CompletedOrigin(region.Parents[index].Origin)), region.Parents[index].Condition) : null;

    internal bool HasRegionBounds(BoundOrigin origin)
        => IsLocalRegion(origin) || this.HasRecordedBound(origin);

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
    // value, which its declaration fixes (the initializer's Origin at that slot, or the slot's solved annotation candidate): a body nested
    // in that body, or a nested signature, reads the region itself, fixed there (15.3.4; DECISIONS BU-28; equal to its value where the body
    // carries it, which the oracle and ValueIn read, not this). A value holds no region of its
    // own body with a value (PublishRegionValue reads each through once), so a read is one step per region and a meet's operands are read
    // once each. A Callable
    // comparison's relation does not call it: it reads the region (the owner's O-363 (a); the contract above).
    internal BoundOrigin RegionValueAtUse(BoundOrigin origin, Koto use)
        => this.regionValues == 0 || origin.Kind is not (OriginKind.Inference or OriginKind.Intersection) ? origin : this.RegionValueIn(origin, BodyOwner(use));

    // SPEC 15.3.6, 15.6.5 (R7-O2 A1+A2): an Origin with each region that the body of `function` reads as its value read so: a `let` region
    // of that body as its published value (as its own body reads it, RegionValueAtUse), a `var` region of that body as its candidate
    // (RegionValue: once the body is bound, A2's own-body half), a region of that body fixed at its call (OwnCallRegion) as its value, a
    // region the body carries (CarriedIn) as its candidate, itself or a meet's operand, each region of that candidate read so in turn (O-466
    // (b)); a region a nested signature only names (SPEC 15.3.4) and a region with no value stay, and so does a region with no answer yet
    // (NoAnswerYet), which sets the deferral fact (readsUnboundedRegion). A value names no region whose value names it back (RegionValue), so
    // each read in turn ends; once no body is being bound each is read once per region-graph version (valueInReads). StaticOrigin's Owned
    // judgment reads it for a `request`: the case-free value (null; RegionValue(origin), so memoized), or a borrow pattern's case, whose
    // non-borrows the request is (RegionValue(origin, request)), read at every read (PLAN G1584's per-(region, cases) memo).
    internal BoundOrigin ValueIn(BoundOrigin origin, Koto? function, ulong? request)
    {
        if (this.formingBody.IsBody || request is not null)
        {
            return this.ReadValueIn(origin, function, request);
        }

        this.ReadsAtVersion();
        var body = SourceRef.Written(function);
        Debug.Assert(function is null || body != default, "A body ValueIn's memo keys is numbered: an unnumbered one would key as no body (SourceRef.Written's default).");
        var key = (origin, body);
        if (!this.valueInReads.TryGetValue(key, out var read))
        {
            read = this.ReadValueIn(origin, function, null);
            if (this.waitingSet.Count == 0)
            {
                this.valueInReads[key] = read; // A read while a pass closes may meet its waiting variables (r2.5).
            }
        }

        return read;
    }

    // SPEC 15.3.6, 8.15.2 (PLAN G1667, D): the region whose candidate ValueIn's read of `origin` in the body of `function` takes, by
    // ValueIn's tests and with no pass: a `var` region of that body or a region the body carries that has a candidate (CandidateRegion),
    // itself or a meet's operand, or one that a published value read so names in turn. Its value alone is read per Semantics case, so the
    // read varies by case only through it, in the cases of its declaring definition (StaticOrigin, VaryingBinders). Null where the read is
    // one Origin in every case: a parameter's, `static`, a Type's or a signature's universal, a call's open region, a published value, and a
    // region a nested body only names (SPEC 15.3.4, 15.6.5). A region the body carries in some cases alone (CarriedIn) is itself, a published
    // value too: its read is that value in those cases and the region in the others. So is a region of that body fixed at its call
    // (OwnCallRegion): its value in each case is the meet of its call's bounds there, which may name such a region in turn.
    internal BoundOrigin? CaseRegion(BoundOrigin origin, Koto? function)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            var region = this.Region(origin);
            var carried = this.CarriedIn(origin, function, out var varying);
            var read = (carried != 0 && carried != PatternsAbove(varying, 0)) || this.OwnCallRegion(origin, function) ? origin
                : OwnPublishedValue(region, function) || this.OwnVarRegion(origin, function) || carried != 0
                    ? (CandidateRegion(origin, region) ? origin : this.RegionValue(origin))
                : null;
            return read is null || ReferenceEquals(read, origin) ? read : this.CaseRegion(read, function);
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.CaseRegion(origin.Operands[i], function) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // SPEC 15.3.6's value of a local region (R7-O2 A1: the one reading; DECISIONS BU-127, the owner's O-422 (a), O-466 (b)), null for any
    // other Origin, for a region without a candidate and for one with no answer yet, its bounds as recorded, a bound that is another
    // variable staying that variable, which a reader reads in turn: a `let` region's value as published, fixed at its declaration (SPEC
    // 15.4.4); a `var` region's candidate by its row (VarCandidate, SPEC 15.3.6's table) from the meet of its recorded upper bounds and its
    // strongest recorded lower bound (StrongestLowerBound over LocalRegion.Targets), which reads all of its bounds, so it has no answer
    // until its body is bound (RegionBounded, the gate SolvedStatic reads too; a nested body never bounds an environment region, BU-28):
    // a Binding-time judgment in a body nested in it, as a Closure's body bound at its literal, reads the region, and Final reads the
    // candidate. Each bound is read as stored with its receivers resolved and a `let` region of its own body as its value. A body that
    // carries the region reads it as this value (CarriedIn: the view's row 6, A5's split at a longer end, the body's oracle,
    // StaticOrigin through ValueIn). A value naming a call region still forming (FormingCallRegion; PLAN G936's J2: the waiting part
    // gives its bounds after selection) is a value here: A5's split meets that region as the located limit (MirOrigins.NestedLimit); no
    // region is carried in turn through it and the body's oracle does not equate it (CarriedRegions and UniversalRelations.Value),
    // so that no premise proves what the limit leaves open, until G936's late solve. A `var` region's value is its own candidate in its
    // reading cycle (SPEC 15.3.6; the owner's O-544 (b), as a `let` region's in FixWaiting). The run reads the region's outlives cycle
    // (OutlivesCycles), then the reading cycles from it by FixWaiting's pass, whose edges are the bounds CaseValue and LowerEnds read
    // for the pass's request. Each closing set's members are read with every variable of the set waiting: a member reading its lower
    // bounds takes the strongest present one in each case among those that are no member of another variable of the set (LowerEnds;
    // the owner's O-643 (A)), and none where that strongest is a meet naming one (C1: no proven lower bound; it reads lower bounds only,
    // so an upper bound naming a member stays a reading edge); a `var` member whose own-member lower bounds never leave its outlives
    // variable has no value (C2: a cycle of outlives relations is one variable). A region whose variable waits in a pass, or whose
    // reading reaches one, has no answer yet (NoAnswerYet). The outermost pass of the case-free request (D1: each member read at its
    // row's every-case request, ReadCase) stores each member's value for the graph version (the owner's O-426 (a)) with its set's mark
    // (SolutionSet: the set's root where the set is cyclic). A case request's pass, a pass inside another pass's close, or one on a
    // frozen row of the library layer, which is read, never written (contract C, PLAN G949 S1-1), stores nothing; its closed variables
    // are ClosedInPass until RegionValue's end resets them, so the pass admits each once. A pass inside another pass's close answers only
    // for sets that reach no open variable of the outer pass (the low link); otherwise its root has no answer yet. A case read of a
    // region stored with no mark is its
    // VarCandidate at that case; of a marked one, the pass at that case over the regions of its mark, SPEC's value there because every
    // edge a case request reads is an edge of the case-free pass, so each reading cycle at a case lies inside one stored set; of one with
    // no current mark (frozen, not stored yet, or not stored where the pass cannot store), the pass at that case by reach. A pass costs what it
    // reaches plus K, the kept members, to which it grows the candidate list: at a case read and at each pass after binding (open,
    // PLAN G1669); so a marked set of m members costs O(m·(m + K)) per condition as ValueEdge reads each member (until PLAN G1584's
    // per-(region, cases) memo). A value names no region whose value names it back, at any case, and a case read reads its bounds' values
    // at case 0, so every reader's in-turn read ends. Each result
    // is read as a judging reader reads it, its receivers resolved over its completion
    // (ResolveReceiver over CompletedOrigin; DECISIONS R4-M133; PLAN G922 envr R1.2), as stored values are raw: so every reader of a value,
    // the view's row 6, the oracle's and ValueIn's included, reads a classified Closure's receiver atoms by its receiver.
    // Read at the row's own polarity and for reach (the carried walk, row 6, retention's equality, StaticOrigin's case-free request): every
    // entry for an upper row, L_∅ for a lower one. A Closure's published position reads PositionValue (DECISIONS R7-M249).
    // The D1 readers (Retention's AddRegionMeet, row 6's MeetOperands, ResolveLocalResultOrigins' D1 arms) and CarriedRegions ignore the
    // request's limited cases (LimitedCases): they read dev's value, which the fact never changes (design-p1 §3.3), and their case-blindness
    // is RS-5's and RS-6's (PLAN G1923).
    internal BoundOrigin? RegionValue(BoundOrigin origin) => this.RegionValue(origin, (ulong?)null).Value;

    // RegionValue in the request whose non-borrows are `cases` (R2): its value there and `Every`, its other end in every case of the
    // request (VarCandidate's: LowerEnds' two ends where it reads its lower bounds; null where CheckedEnd finds none), `Limited`, its
    // limited cases (LowerEnds'), and `Lowers`, whether the request's least case reads its lower bounds (CaseLowers); never memoized.
    internal (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Lowers) RegionValue(BoundOrigin origin, ulong cases)
        => this.RegionValue(origin, (ulong?)cases);

    // SPEC 15.3.6, 15.8.2, 8.15.2, 23.1 (PLAN G1801; DECISIONS R7-M249, R7-M251; the owner's O-653 (A)): the Origin a Closure's published
    // position (`position`, PositionOf) reads for a region of `body`. Each occurrence's requirement holds in every case that has it,
    // against the region's value in that case (8.15.2: cases are never merged), whatever Origin a caller's argument has there (RP17's
    // tw-rp-arg-v). So at a contravariant or invariant position the region publishes its value at each occurrence's own weakest case
    // (WeakestCases, Weakest) only where that is its value in every case containing it (OneValueAbove) and the weakest values are one
    // Origin (SameIn; a third Origin is not searched for, PLAN G1801 (15)); such a Value is Exact, the region's value in every case that
    // has the slot. Where they provably differ over fixed
    // atoms, or a value there has no end the position can name (ValueAt), no single published Origin is
    // exact (Differs): the read is dev's reading, and LocalRegions.Types' ResolveAt makes a slot's
    // whole Origin the located limit there (RegionLimit) until a published Type carries per-case Origins (O-653 (C)). `origin` is a region
    // of `body` or a meet a published slot names regions inside (LocalRegions.Types' MeetAt; K's (a) within O-656 (A), PLAN G1801 (14)),
    // read the same way over its parts: its value in a case is its operands' meet there (SPEC 15.3.6), a fixed operand as itself, and it
    // is one above a weakest case where each region operand is (`(a and b) outlives c` exactly when each operand does). Every weakest case
    // is read (DECISIONS R7-M265: a third binder's too), each value with the regions of the body it names read in turn at that case to
    // the body's fixed Origins (ValueAt; OneValueAbove reads their entries), so a compared value, and an Exact one, names no region of the
    // body and no per-call Origin of a definition the body encloses; Exact is the value that each other weakest value equals in that
    // one's case (SameIn), and where values differ the limit is at the region whose read Differs (ResolveAt), never read through another
    // region's value. A weakest case where the region has no value is read at the cases above it where its entries appear (AboveCases;
    // DECISIONS R7-M280, PLAN G1801 (3)): there it is an inferred region with no candidate, so the slot requires nothing of it (tw-na-c-v
    // reads `b`; i3-na2's `b` and `d` differ). A covariant position of a region whose variable may read its lower bounds publishes the meet
    // over its weakest cases of an Origin the region outlives from that case on (PublishedEnd; the owner's O-726 (A)). Any other covariant
    // one, a meet's operands at one, an unused position, a position no occurrence exists at, a region with no answer yet, a case with no
    // value and none above it, a lower row read in turn there, and a comparison over a pending or resting atom (Unresolved) read dev's
    // reading: a region variable's RegionValue, a call's open region's SourcesValue over every source (PLAN G1801's kept parts), a meet's
    // operands' meet of those, neither Exact nor Differs. Dev's reading is case-free, so a region it names need not be the region's value
    // in the cases the slot is read in (recheck-r4 C1: tw-dev-atom-v); ResolveAt reads it as an operand. Value is null only where dev's
    // reading is null. Memoized per root, variance and weakest cases (positionReads), since a region read in turn takes the position it is
    // read at; NoAnswer checks each region part before the memo, so MeetAt's n reads of a meet of n regions cost O(n^2) there (no counter);
    // k cases, the weakest ones and those above a valueless one, cost k reads, each proving every entry absent there once (OneValueAbove)
    // and, at a valueless case, reading each region part's value once more (Above's ValueAt), and at most k^2 SameIn proofs. k is at most
    // the body's Semantics cases, so CaseBound where CheckCaseBound passed (on a definition it failed, the distinct unions of the valueless
    // parts' entry Conditions).
    internal (BoundOrigin? Value, bool Exact, bool Differs) PositionValue(BoundOrigin origin, RegionPosition position, ExecutableBody body)
    {
        var count = origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;
        var shorter = position.At == OriginVariance.Covariant && count == 1 && !this.ReadsSources(origin);
        if ((position.At is not (OriginVariance.Contravariant or OriginVariance.Invariant) && !shorter) || NoAnswer())
        {
            return (ValueIn(null), false, false);
        }

        var (bits, zero) = this.WeakestCases(position.Pairs, body);
        if (bits == 0 && !zero)
        {
            return (ValueIn(null), false, false); // no occurrence exists in any case
        }

        if (!this.positionReads.TryGetValue((origin, position.At, bits, zero), out var read))
        {
            read = shorter ? Shorter() : Read();
            this.positionReads[(origin, position.At, bits, zero)] = read;
        }

        return read;

        // SPEC 15.8.2, 8.15.2 (the owner's O-726 (A)): at a covariant position, the meet over the weakest cases of an Origin that the region
        // outlives in every case from that one on (PublishedEnd); Differs where one has none and lower bounds.
        (BoundOrigin? Value, bool Exact, bool Differs) Shorter()
        {
            BoundOrigin? meet = null;
            for (var k = 0; k < (zero ? 1 : 0) + System.Numerics.BitOperations.PopCount(bits); k++)
            {
                var (value, differs) = this.PublishedEnd(origin, Case(k), body);
                if (differs)
                {
                    return (null, false, true);
                }

                meet = value is null ? meet : this.Meet(meet ?? BoundOrigin.Static, value);
            }

            return (meet, false, false);
        }

        // Each weakest case's value and whether it is one above that case, a case with no value read at the cases above it (Above); then
        // the value each other one equals in its own case.
        (BoundOrigin? Value, bool Exact, bool Differs) Read()
        {
            var (reads, start, held) = (this.positionCases, this.positionCases.Count, this.limitedRead);
            try
            {
                for (var k = 0; k < (zero ? 1 : 0) + System.Numerics.BitOperations.PopCount(bits); k++)
                {
                    reads.Add((Case(k), null));
                }

                var (differs, valued) = (false, false);
                for (var k = start; k < reads.Count; k++)
                {
                    this.limitedRead = null;
                    var (value, one) = Weakest(reads[k].Case);
                    var above = value is null && Above(reads[k].Case, start);
                    if (this.limitedRead is not null)
                    {
                        return (ValueIn(null), false, true); // a weakest case whose up-set holds a limited case: no single Origin is exact (D3)
                    }

                    if (above)
                    {
                        continue;
                    }

                    if (value is null || one is null)
                    {
                        return (ValueIn(null), false, value is null && count == 1 && position.At == OriginVariance.Invariant && this.LowerWithoutCandidate(origin, reads[k].Case));
                    }

                    reads[k] = (reads[k].Case, value);
                    (differs, valued) = (differs || one is false, true);
                }

                if (differs || !valued)
                {
                    return (ValueIn(null), false, differs);
                }

                var unresolved = false;
                for (var i = start; i < reads.Count; i++)
                {
                    var all = reads[i].Value is not null;
                    for (var j = start; all && j < reads.Count; j++)
                    {
                        if (reads[j].Value is { } other)
                        {
                            var same = this.SameAt(reads[i].Value!, other, Binder(), reads[j].Case);
                            unresolved |= same is null;
                            all = !unresolved && same is true;
                        }
                    }

                    if (all)
                    {
                        return (reads[i].Value, true, false);
                    }
                }

                return (ValueIn(null), false, !unresolved);
            }
            finally
            {
                reads.RemoveRange(start, reads.Count - start);
                this.limitedRead = held;
            }
        }

        // A case with no value: the cases above it where the entries of each region part with no value there appear (AboveCases), added
        // to Read's range from `start`. A part with a value there adds none, a lower row or one reading a lower row in turn included, so
        // a meet with such a part is read per case (no program known: an Exact value is SPEC's in every case, a Differs O-656 (A)'s
        // limit; DECISIONS R7-M280). False where a valueless part's row, or a region read in turn, reads its lower bounds, which keeps
        // dev's reading.
        bool Above(ulong borrows, int start)
        {
            for (var i = 0; i < count; i++)
            {
                if (RegionIn(Part(i), body) && this.ValueAt(Part(i), borrows, position.At, body) is null && !this.AboveCases(Part(i), borrows, body, this.positionCases, start))
                {
                    return false;
                }
            }

            return true;
        }

        // The k-th weakest case: 0 first where an occurrence exists in every case, then each binder's bit, lowest first.
        ulong Case(int k)
        {
            if (zero && k-- == 0)
            {
                return 0;
            }

            var rest = bits;
            for (; k > 0; k--)
            {
                rest &= rest - 1;
            }

            return rest & (~rest + 1);
        }

        BoundOrigin Part(int i) => origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;

        // The meet of the parts' values (a fixed part as itself), null where a region part has none: case-free where `borrows` is null
        // (dev's reading, LocalRegions.Types' Resolve before R7-M249: a region variable's case-free value, a call's open region's every
        // source's meet), else in the case whose borrows are `borrows` and no other binder's, a region part read in turn there (ValueAt).
        // There a part the body's view does not class (ClassedIn: another declaration's per-call atom, row 1, or another body's root,
        // row 9; a returned literal's own input in a meet of its signature) is no Origin of the body (SPEC 15.3.4: inner per-call
        // Origins never escape their binder) and reads as `static`, the meet's unit (DECISIONS R7-M265; recheck C1: only a meet operand
        // of `origin`, never a region's value read in turn). The read is exact: every key of a place holding the meet holds its
        // operands (OriginPosition.CommonMeet) and meets that one again at each call, so the meet's value over the body's Origins
        // gives each slot SPEC's value (At; tw-c3-leak); no premise of the body names it, so SameIn and OneValueAbove read alike with
        // it or without it, and MeetAt reads only their flags.
        BoundOrigin? ValueIn(ulong? borrows)
        {
            var value = BoundOrigin.Static;
            for (var i = 0; i < count; i++)
            {
                var part = Part(i);
                var read = !RegionIn(part, body) ? borrows is null || this.ClassedIn(part, body) ? part : BoundOrigin.Static
                    : borrows is { } cases ? this.ValueAt(part, cases, position.At, body)
                    : this.ReadsSources(part) ? this.SourcesValue(part, ulong.MaxValue)
                    : this.RegionValue(part);
                if (read is null)
                {
                    return null;
                }

                value = this.Meet(value, read);
            }

            return value;
        }

        // The value at an occurrence's weakest case, the case whose borrows are `borrows` (ValueIn), and whether it is the value in every
        // case containing that one: each region part's entries absent there outlive it (OneValueAbove; null, a comparison that would read
        // an unresolved region, outweighs a false).
        (BoundOrigin? Value, bool? One) Weakest(ulong borrows)
        {
            if (ValueIn(borrows) is not { } value)
            {
                return (null, null);
            }

            bool? one = true;
            for (var i = 0; i < count && one is not null; i++)
            {
                one = !RegionIn(Part(i), body) ? one : this.OneValueAbove(Part(i), borrows, value, body) is { } above ? one & above : null;
            }

            return (value, one);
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

        // The binder whose premises SameIn reads: the first region part's. Harmless for a meet: every region part is a region of `body`,
        // and SameIn compares values over fixed atoms only (Unresolved), whose premises (the contract's and the case's pair layers') every
        // binder in `body` sees alike. Every caller reads a region of `body` or a meet naming one (Resolve checks RegionIn first).
        Koto Binder()
        {
            for (var i = 0; i < count; i++)
            {
                if (RegionIn(Part(i), body))
                {
                    return Part(i).Binder!;
                }
            }

            throw new InvalidOperationException("A published position's read names a region of the body (InternalInvariant; PLAN G1801).");
        }
    }

    // SPEC 15.3.6, 15.6.4 (DECISIONS: G570, R7-M249): a call's open region's value in the cases whose borrows include `borrows`: the meet
    // of its sources present there (LocalRegionSources' entries, RegionEntry.PresentIn); at ulong.MaxValue every source's, the reading
    // Resolve and Retention's AddRegionMeet take for it. Null with none.
    internal BoundOrigin? SourcesValue(BoundOrigin origin, ulong borrows)
    {
        BoundOrigin? meet = null;
        foreach (var source in this.LocalRegionSources(origin))
        {
            if (RegionEntry.PresentIn(source.Condition, borrows))
            {
                meet = meet is null ? source.Origin : this.Meet(meet, source.Origin);
            }
        }

        return meet;
    }

    // SPEC 15.3.6, 15.8.2, 15.6.5 (DECISIONS R7-M249): the position of `origin`, a region of a Closure's body, in `root`, the Type the
    // Closure publishes (OccurrenceOf), once per root (regionPositions, which Resolve clears with positionReads at its root's query).
    internal RegionPosition PositionOf(BoundType root, BoundOrigin origin)
    {
        if (!this.regionPositions.TryGetValue(origin, out var position))
        {
            position = this.OccurrenceOf(root, origin, null, this);
            this.regionPositions[origin] = position;
        }

        return position;
    }

    // A target's position in a Type (OriginDeclarations' OccurrenceOf, the one representation of its walk), its occurrences grouped by the
    // Origin that names the target there (DECISIONS R7-M254): those named by the target itself, the whole group, with their variance (At)
    // and the pair layers whose outer slot they are (Pairs), whose weakest cases the Closure's body numbers (WeakestCases), and each
    // distinct meet that names it as an operand with its group (Meets). Every joins the groups: every occurrence's variance and layers.
    // Positions holds, for each place of a part's Origin where a meet names it, that place's own groups (OriginPosition, R7-M259): the
    // parts of the walk's own root (a Closure argument's signature walk keeps its signature's, which OccurrenceOf's row never reads).
    // Covariant and Contravariant are the root's positions of each polarity, whichever Origin names the target there, with the cases that
    // have them (SPEC 8.1.2, 15.3.5), which RowOf alone reads: Pairs reads a declared Type's slot as a use, where its arguments select it.
    internal readonly record struct RegionPosition(
        OriginVariance At,
        PairOccurrences Pairs,
        MeetPosition? Meets = null,
        OriginPosition? Positions = null,
        PairOccurrences Covariant = default,
        PairOccurrences Contravariant = default)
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

        // This position with a place of the target of variance `at`, in the cases `pairs` names, joined into its polarities' positions.
        internal RegionPosition Placed(OriginVariance at, PairOccurrences pairs) => this with
        {
            Covariant = at is OriginVariance.Covariant or OriginVariance.Invariant ? this.Covariant.Join(pairs) : this.Covariant,
            Contravariant = at is OriginVariance.Contravariant or OriginVariance.Invariant ? this.Contravariant.Join(pairs) : this.Contravariant,
        };

        // This position with `other`'s groups joined in, each into the group of its key (`other`'s Positions are not read).
        internal RegionPosition Join(RegionPosition other)
        {
            var joined = this.Join(other.At, other.Pairs);
            for (var meet = other.Meets; meet is not null; meet = meet.Next)
            {
                joined = joined with { Meets = MeetPosition.Join(joined.Meets, meet.Meet, meet.Position.At, meet.Position.Pairs) };
            }

            return joined;
        }
    }

    // SPEC 15.3.6's candidate of a carried region slot as entries (Origin, Condition) in the case whose non-borrows are `cases` (R2),
    // appended to `into` (the caller's list: each reader reads its own range by index and removes it, as readers nest). Returns `Reading`,
    // the candidate's polarity in the request's least case (CaseLowers, as VarCandidate reads it), and `Opposite`, its other end in every
    // case (r4.1). A published value (`let`, or fixed by equality): [(value, 0)], Covariant, `Opposite` the value. A row reading its upper
    // bounds: its upper entries (UpperEntries), `Opposite` their meet, value(0), formed in the same walk, only where some entry is present
    // in the request's least case; none without one. A row reading its lower bounds: its value in `cases` as one entry with Condition 0,
    // `Opposite` that request's every-case end (LowerEnds' `every`). `Limited`: the request's limited cases (LowerEnds'), passed on
    // unchanged; none for any other row. Read only where RegionValue answers (Or's gate, Value).
    internal (OriginVariance Reading, BoundOrigin? Opposite, LimitedCases Limited) CandidateEntries(BoundOrigin origin, ulong cases, List<RegionEntry> into)
    {
        var region = this.Region(origin)!;
        if (region.Value is { } value)
        {
            var published = this.ResolveReceiver(this.CompletedOrigin(value));
            into.Add(new(published, 0));
            return (OriginVariance.Covariant, published, LimitedCases.None);
        }

        if (region.FixedBy == RegionFixing.Call)
        {
            // R7-M256 (amended): a region fixed at its call reads its upper bounds, its call's: its sources, each under its Condition, and
            // `Opposite` their meet (RegionValue's case-free value; E is present in every case).
            into.AddRange(this.LocalRegionSources(origin));
            return (OriginVariance.Covariant, this.SourcesValue(origin, ulong.MaxValue), LimitedCases.None);
        }

        var (members, variables) = this.BeginOutlivesRun();
        var body = this.RegionBody(origin);
        try
        {
            this.OutlivesCycles(origin, body);
            var (variable, sets) = (this.regionVariables[origin], this.caseSets.Count);
            var lowers = this.CaseLowers(this.CaseSet(origin, variable, body, ~cases), variable, body);
            this.EndCaseSets(sets);
            if (lowers)
            {
                var (lower, every, limited, _) = this.RegionValue(origin, cases); // LowerEnds' two ends of the request and its limited cases
                if (lower is not null)
                {
                    into.Add(new(lower, 0)); // after RegionValue returns: its proofs may nest readers
                }

                return (OriginVariance.Contravariant, every, limited);
            }

            // Nb: a region whose upper entries are all absent in `cases` appends none. A covariant row has no candidate there (SPEC 15.3.6),
            // so A5 records a failed source so (Oracle.SplitValue); for an invariant or unused row SPEC reads L_k, and a valid program
            // reaching it owes the located Unsupported_Kd, not UnprovenOriginRelation_Kd (PLAN G1584's Nb).
            // `Opposite` is the meet of every entry, present in `cases` or not: in each larger case that reads upper bounds the value is the
            // meet of some of them, a fellow that joined the variable there being the region itself. A larger case that reads the variable's
            // lower bounds has another value, which need not outlive that meet: opp-i, accepted until each case is judged by itself (RS-6b).
            var (start, meet, some) = (into.Count, BoundOrigin.Static, false);
            this.UpperEntries(origin, variable, body, ~cases, into);
            for (var i = start; i < into.Count; i++)
            {
                meet = this.Meet(meet, into[i].Origin);
                some |= RegionEntry.PresentIn(into[i].Condition, ~cases);
                into[i] = new(this.ResolveReceiver(this.CompletedOrigin(into[i].Origin)), into[i].Condition);
            }

            // Na: with no entry present in every case, value(0) is not the region's value in the case with every pair owner, so no edge
            // claims it there.
            return (OriginVariance.Covariant, some ? this.ResolveReceiver(this.CompletedOrigin(meet)) : null, LimitedCases.None);
        }
        finally
        {
            this.EndOutlivesRun(members, variables);
        }
    }

    // SPEC 8.15.2, 15.3.6: whether `region`'s outlives variable is another one in some Semantics case (Split) or may read its upper bounds
    // in one and its lower ones in another, so that its reading with no borrow (CandidateEntries) is not its reading in every case.
    internal bool VariesByCase(BoundOrigin region) => this.VariableOf(region) is var run && (run.Split != 0 || (run.Uppers && run.Lowers));

    // Whether `origin` is a region slot of a region owner's Type (LocalRegionSlot), not a call's open region. The owner role (a local's own
    // slots: FixDeclaredRegions, MarkMerged, MergedElsewhere, OriginClauses' LocalSlot) reads it; the candidate role reads RegionVariable.
    private static bool SlotRegion(BoundOrigin origin)
        => origin is { Kind: OriginKind.Inference, Open: false, Binder: { } binder, Slot: < 0 } && IsRegionOwner(binder);

    // SPEC 15.3.6, 15.4.4: whether the recorded relations of `body` are followed through `origin`, as LocalRegionSources follows them: a
    // region of the body (RegionIn), a raw anchor of it (15.6.5: an inner node of a chain, never its end; PLAN G1997), or an Origin that a
    // local's annotation or initializer omitted, an alias of the bounds that solved it (ResolveInitializerOrigins), which a relation formed
    // before its solution names.
    private static bool FollowedIn(BoundOrigin origin, ExecutableBody body) => origin.Kind is OriginKind.Inference or OriginKind.Anchor && !EnclosingAtom(origin, body);

    // SPEC 15.3.4, 15.3.6 (PLAN G1756 B): whether `origin` is a region variable, a body region that 15.3.6 solves and whose value RegionValue
    // owns: a region slot (SlotRegion) or a local input (BoundOrigin.IsLocalInput: a body inference variable of a local's initialized Type or
    // of an anonymous function's parameter, fixed once). The one test of the candidate role: OwnVarRegion, CandidateRegion,
    // LocalRegions.Types' Resolve, CarriedIn, CarriedRegions, CarryOrigin and the oracle's Value.
    private static bool RegionVariable(BoundOrigin origin) => origin.IsLocalInput || SlotRegion(origin);

    // SPEC 15.3.6, 15.4.4: whether a region variable takes RegionValue's `var` path, its candidate over all its recorded bounds, rather than
    // FixDeclaredRegions' `let` one: a local input (15.3.4 fixes it once, as its candidate; FixDeclaredRegions publishes only a `let`
    // local's own slots) and a reassignable region owner's region (O-422 (a)).
    private static bool VarRegion(BoundOrigin origin) => origin.IsLocalInput || IsMutableDeclaration(origin.Binder!);

    // SPEC 15.4.4: whether `region`, a row, is a region of `body` that publishes its value, which ValueIn reads in its place. The one test of
    // ReadValueIn and of CaseRegion.
    private static bool OwnPublishedValue(LocalRegion? region, Koto? body)
        => region is { Value: not null } && ReferenceEquals(region.Body, body);

    // SPEC 15.3.6, 15.4.4: whether `origin`, whose row is `region`, has a candidate for its value, which a request reads in each Semantics
    // case (RegionValue's pass): a region variable on the `var` path that publishes no value. Any other Origin's value is fixed: a published
    // value, or none. The one test of RegionValue's gate and of CaseRegion.
    private static bool CandidateRegion(BoundOrigin origin, [NotNullWhen(true)] LocalRegion? region)
        => RegionVariable(origin) && VarRegion(origin) && WrittenRow(origin, region) && region.Value is null;

    // Whether a region variable has a row: a local input's is written at its declaration before any reader (LocalInputRows), so a missing
    // or Unused one is a broken contract (InternalInvariant), never read as a covariant row (ReadsLowerBounds).
    private static bool WrittenRow(BoundOrigin origin, [NotNullWhen(true)] LocalRegion? region)
        => origin.IsLocalInput && (region is null || region.Row == default)
            ? throw new InvalidOperationException("A local input's row was read before its declaration wrote it (InternalInvariant; PLAN G1756 B).")
            : region is not null;

    // SPEC 15.3.6: whether a candidate read at a position of variance `at` is the strongest lower bound rather than the meet of the upper
    // bounds: at a contravariant position, and at an invariant one or at none without an upper bound (`bounded` false); a covariant one
    // reads only the meet. The one reading of which bounds the table takes (CaseLowers).
    private static bool ReadsLowerBounds(OriginVariance at, bool bounded) => at == OriginVariance.Contravariant || (at != OriginVariance.Covariant && !bounded);

    // SPEC 15.3.6, 8.15.2 (PLAN G1862): whether an upper bound present in every Semantics case is recorded on `row` (a Parent of Condition 0,
    // RegionEntry.PresentIn), so that its covariant candidate, the meet of its upper bounds present in a case, exists in every case. The
    // one test of FixCallRegions; a use reads whether any bound is recorded (HasRecordedBound).
    private static bool BoundedInEveryCase(LocalRegion row)
    {
        for (var i = 0; i < row.Parents.Count; i++)
        {
            if (RegionEntry.PresentIn(row.Parents[i].Condition, 0))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a variable's visit (OutlivesVariable.Visit) is closed: fixed, or closed in a pass that stores nothing (ClosedInPass).
    private static bool Closed(int visit) => visit >= ClosedInPass;

    // Whether `origin`, an atom or a meet's operand, is `region` (LowerEnds: a bound naming the region itself is none).
    private static bool NamesRegion(BoundOrigin origin, BoundOrigin region)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            if (ReferenceEquals(origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin, region))
            {
                return true;
            }
        }

        return false;
    }

    // The innermost function whose body holds `node`: a Closure's and a nested function's signature and body are their own.
    private static Koto? BodyOwner(Koto node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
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

    // R1 (t4d-j3; SPEC 8.1.2, 15.3.1): records `entry` among a row's entries, which keep per Origin the minimal Conditions, pairwise
    // incomparable. A stored entry of its Origin within it makes it redundant, and nothing is written. Otherwise the first stored one it
    // lies within takes its Condition in place (its index and evidence kept, so the walks' order and LocalRegionSourceUse's evidence are
    // dev's), the others it lies within are removed (equal entries keep one), and with none it is added. A replacement or a removal is a
    // write like an add: EnsureWritable precedes it, and the caller moves the graph's version when it wrote. A Closure's own entries
    // (BoundClosure.Carried, `region` null) are no row of the graph.
    private static bool MergeEntry<TEntry>(LocalRegion? region, List<TEntry> entries, TEntry entry)
        where TEntry : struct, IRegionEntry<TEntry>
    {
        var at = -1;
        for (var i = 0; i < entries.Count; i++)
        {
            if (!ReferenceEquals(entries[i].Origin, entry.Origin))
            {
                continue;
            }

            if (RegionEntry.PresentIn(entries[i].Condition, entry.Condition))
            {
                return false; // Present wherever the new one is; stored entries are incomparable, so none before it was replaced.
            }

            if (RegionEntry.PresentIn(entry.Condition, entries[i].Condition))
            {
                EnsureWritable(region);
                if (at < 0)
                {
                    at = i;
                    entries[i] = entries[i].WithCondition(entry.Condition);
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

    // SPEC 15.3.4: the function whose body owns `origin`, a local region (BoundOrigin.Body, the body that formed it), named as BodyOwner and a
    // scope's Function name a body: its definition where that is a function, else the function enclosing it (an accessor's body, a Property's
    // initializer), a module's generated function for its top-level statements.
    private Koto? RegionBody(BoundOrigin origin)
        => this.BodyRoot(origin.Body) is { } root ? root as FunctionKoto ?? BodyOwner(root) : null;

    // Whether `origin` is a `var` region of `body` (a region variable on the `var` path; O-422 (a)).
    private bool OwnVarRegion(BoundOrigin origin, Koto? body)
        => RegionVariable(origin) && VarRegion(origin) && ReferenceEquals(this.RegionBody(origin), body);

    // Whether `origin` is a region of `body` fixed at its call (FixedAtCall), which that body reads as its value in each case, as its oracle
    // does (UniversalRelations.OwnFixed).
    private bool OwnCallRegion(BoundOrigin origin, Koto? body) => this.FixedAtCall(origin) && ReferenceEquals(this.RegionBody(origin), body);

    // The outlives variable of `region` (OutlivesCycles), in a run of its own.
    private OutlivesVariable VariableOf(BoundOrigin region)
    {
        var (members, variables) = this.BeginOutlivesRun();
        this.OutlivesCycles(region, this.RegionBody(region));
        var run = this.outlivesVariables[this.regionVariables[region]];
        this.EndOutlivesRun(members, variables);
        return run;
    }

    // Whether `a` and `b`, two weakest cases' values over fixed atoms (PositionValue), are one Origin in the case whose borrows are
    // `borrows`, from that case's premises as the region's binder sees them (SPEC 15.3.6's solver, 15.6.5).
    private bool SameIn(BoundOrigin a, BoundOrigin b, Koto binder, ulong borrows)
        => this.ProvesOriginOutlives(a, b, binder, this.formingBody, borrows) && this.ProvesOriginOutlives(b, a, binder, this.formingBody, borrows);

    // Whether a value PositionValue would compare is not over fixed atoms (DECISIONS R7-M251): it holds a region or a pending atom
    // (HasLocalRegion: a region of the body is read in turn only after the position's read; outside a comparison the solver reads no
    // region bound), or an Unbound atom resting on a failure (Rests: a check over it is that failure's dependent, SPEC 23.1.2). Such a
    // comparison keeps dev's reading, so the limit fires only where values over fixed atoms are not shown one Origin.
    private bool Unresolved(BoundOrigin value) => HasLocalRegion(value) || this.Rests(value);

    // Whether `a` and `b` are one Origin in the case whose borrows are `borrows`: identity, else SameIn over fixed atoms, null where either
    // is not over fixed atoms (Unresolved). PositionValue's comparison of two weakest values, and LocalRegions.Types' OneOrigin's of a
    // key's image with a group's exact value (DECISIONS R7-M276).
    private bool? SameAt(BoundOrigin a, BoundOrigin b, Koto binder, ulong borrows)
        => ReferenceEquals(a, b) ? true : this.Unresolved(a) || this.Unresolved(b) ? null : this.SameIn(a, b, binder, borrows);

    // SPEC 15.3.6, 8.15.2 (DECISIONS R7-M265; PLAN G1801 (11)): `origin` in the case whose borrows are `borrows` and no other binder's
    // (PositionValue's weakest case), each region of `body` it names read in turn there (SPEC 15.3.6: a bound that is another variable
    // is that variable, whose own candidate is read in turn; 8.15.2: in that case's analysis) as a position of variance `at` (contravariant
    // or invariant) reads it: a region variable as its RegionValue there where it is one Origin at both of the request's ends, or, at a
    // contravariant position, whose argument outlives the region, as `Every` where the request has no case above this one; a value with no
    // such end sets limitedRead, the located limit (with a case above, `Every` can ask more of an argument than one case does, and that
    // case's own premise answers it: lopub-prem-v), and so does a region that reads its lower bounds and has a value in some case above
    // alone. A call's open region is read as its sources present there (SourcesValue), each value
    // read so again; any other Origin as itself (a region's value names only Origins of the body's frame, ClassedIn's contract,
    // so no atom is mapped here: PositionValue's ValueIn reads a meet operand the view does not class); null where a region has no value
    // there. A value names no region whose value names it back, at any case, so the reads end. CheckedEnd reads a region its bounds name at
    // its longer end, as a contravariant position does.
    private BoundOrigin? ValueAt(BoundOrigin origin, ulong borrows, OriginVariance at, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var value = BoundOrigin.Static;
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (this.ValueAt(origin.Operands[i], borrows, at, body) is not { } operand)
                {
                    return null;
                }

                value = this.Meet(value, operand);
            }

            return value;
        }

        if (!RegionIn(origin, body))
        {
            return origin;
        }

        BoundOrigin? read;
        if (this.ReadsSources(origin))
        {
            read = this.SourcesValue(origin, borrows);
        }
        else
        {
            // PositionValue's equality read covers the case's up-set, so any limited case of the request is its limit (limitedRead; D3).
            var above = this.PairBinderMask(origin.Binder!) & ~borrows;
            var (one, every, limited, lowers) = this.RegionValue(origin, above);
            read = ReferenceEquals(one, every) || (at == OriginVariance.Contravariant && above == 0) ? every : null;
            this.limitedRead ??= limited != LimitedCases.None || (one is null ? lowers && above != 0 && this.RegionValue(origin, 0).Value is not null : read is null) ? origin : null;
        }

        return read is null ? null : this.ValueAt(read, borrows, at, body);
    }

    // SPEC 15.8.2, 15.3.6, 8.15.2 (the owner's O-726 (A); DECISIONS R7-M<n>): the Origin that a covariant position whose weakest case has the
    // borrows `borrows` publishes for `region`, a region variable of `body`: one that the region outlives in every case from that one on.
    // Where it reads its lower bounds there, its value in the request (LowerEnds' L_k); else the meet of every upper entry, present there
    // or not. A region of the body named is read so in turn, and one with no value leaves the meet, or gives the meet of its sources where
    // it has some. Differs, the located limit (ResolveAt, so only where the position names the region whole; an operand of a meet leaves
    // it): some case has a candidate and no one Origin holds in all, or lower bounds and no candidate, where 15.8.2 does not say what is
    // published. Null with no bound that gives one. A variable that reads its upper bounds in every case keeps the case-free value, the
    // meet of every entry.
    private (BoundOrigin? Value, bool Differs) PublishedEnd(BoundOrigin region, ulong borrows, ExecutableBody body)
    {
        if (!this.VariableOf(region).Lowers)
        {
            return (this.RegionValue(region), false);
        }

        var (cases, record) = (this.PairBinderMask(region.Binder!) & ~borrows, this.Region(region)!);
        var (value, _, _, lowers) = this.RegionValue(region, cases);
        if (!lowers)
        {
            var (entries, start) = (this.valueAtoms, this.valueAtoms.Count);
            _ = this.CandidateEntries(region, cases, entries);
            value = entries.Count == start ? null : BoundOrigin.Static;
            for (var i = start; i < entries.Count; i++)
            {
                value = this.Meet(value!, entries[i].Origin);
            }

            entries.RemoveRange(start, entries.Count - start);
        }

        if (value is null)
        {
            return (lowers && record.Targets.Count == 0 ? this.SourcesValue(region, ulong.MaxValue) : null, (lowers && record.Targets.Count != 0) || this.RegionValue(region, 0).Value is not null);
        }

        BoundOrigin? meet = null;
        for (var i = 0; i < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); i++)
        {
            var atom = value.Kind == OriginKind.Intersection ? value.Operands[i] : value;
            var read = !RegionIn(atom, body) ? atom
                : !this.ReadsSources(atom) && this.PublishedEnd(atom, borrows, body) is ({ } end, false) ? end
                : this.SourcesValue(atom, ulong.MaxValue);
            meet = read is null ? meet : this.Meet(meet ?? BoundOrigin.Static, read);
        }

        return (meet, false);
    }

    // SPEC 8.15.2, 15.6.5, 15.3.6 (DECISIONS R7-M249, R7-M251, R7-M254): whether `value`, the value of `origin` or of a meet with `origin`
    // an operand in the case whose borrows are `borrows` (PositionValue's ValueIn, Weakest), is that value in every case containing that
    // one, each judged from its own premises: every source of a call's open region (LocalRegionSources) or upper entry of a region
    // variable's row (CandidateEntries) absent there, read in turn (EntriesInTurn), is proven, in the case where it appears, to outlive
    // `value`, so the meet there is `value` (`(a and b) outlives c` exactly when each operand does). Null where
    // such an entry, or `value` beside one, is a pending or resting atom (Unresolved), or a region read in turn reads its lower bounds,
    // which PositionValue reads as dev's reading. A lower row's own value is one in every such case already (ValueIn reads LowerEnds'
    // `every`); a published value is one entry. The solver is pure (PLAN G74), so the entries read stay as they are.
    private bool? OneValueAbove(BoundOrigin origin, ulong borrows, BoundOrigin value, ExecutableBody body)
    {
        var entries = this.valueAtoms;
        var start = entries.Count;
        try
        {
            // A lower row (false) is one above already: ValueIn read it as its `every`.
            var read = this.EntriesInTurn(origin, borrows, body, entries);
            return read is not true ? (read is null ? null : true) : this.AbsentAbove(entries, start, borrows, value, origin.Binder!);
        }
        finally
        {
            entries.RemoveRange(start, entries.Count - start);
        }
    }

    // Whether `value` is the value in every case containing the one whose borrows are `borrows`: each entry of `entries` from `start`
    // (each a leaf: no meet, no region read in turn) absent there is proven, in the case where it appears, to outlive `value` from
    // `binder`'s premises, so the meet there is `value` (`(a and b) outlives c` exactly when each operand does); null where `value` or such
    // an entry is a pending or resting atom or a region (Unresolved). OneValueAbove's proof over EntriesInTurn's leaves (DECISIONS
    // R7-M280).
    private bool? AbsentAbove(List<RegionEntry> entries, int start, ulong borrows, BoundOrigin value, Koto binder)
    {
        var one = true;
        for (var i = start; i < entries.Count; i++)
        {
            if (RegionEntry.PresentIn(entries[i].Condition, borrows))
            {
                continue;
            }

            if (this.Unresolved(value) || this.Unresolved(entries[i].Origin))
            {
                return null;
            }

            one = one && this.ProvesOriginOutlives(entries[i].Origin, value, binder, this.formingBody, borrows | entries[i].Condition);
        }

        return one;
    }

    // The entries of `origin`, a region of `body`, read in turn (DECISIONS R7-M265; PLAN G1801 (11)), appended to `into`: a meet as its
    // operands, and an entry naming a region of `body` as that region's own entries under the entry's Condition joined to theirs, since
    // the region's value in a case is the meet of its entries present there (SPEC 15.3.6, 8.15.2), as ValueAt reads a value; each region
    // is read once per joined Condition (`read`: two paths to one region append its entries once, so a ladder of diamonds costs its
    // regions, not its paths; UpperEntries names no member of a region's own outlives variable). The meets and regions it read are then removed, so the
    // range holds leaves only, in their order (OneValueAbove's AbsentAbove, AboveCases). False where `origin`'s row reads its lower bounds,
    // null where a region read in turn does.
    private bool? EntriesInTurn(BoundOrigin origin, ulong borrows, ExecutableBody body, List<RegionEntry> into)
    {
        var start = into.Count;
        if (!this.ReadEntries(origin, 0, borrows, into))
        {
            return false;
        }

        HashSet<(BoundOrigin, ulong)>? read = null; // the regions read in turn by joined Condition, made at the first one
        for (var i = start; i < into.Count; i++)
        {
            var entry = into[i];
            if (entry.Origin.Kind == OriginKind.Intersection)
            {
                for (var k = 0; k < entry.Origin.Operands.Count; k++)
                {
                    into.Add(new(entry.Origin.Operands[k], entry.Condition));
                }
            }
            else if (RegionIn(entry.Origin, body))
            {
                read ??= new() { (origin, 0) };
                if (read.Add((entry.Origin, entry.Condition)) && !this.ReadEntries(entry.Origin, entry.Condition, borrows, into))
                {
                    return null;
                }
            }
        }

        var kept = start;
        for (var i = start; i < into.Count; i++)
        {
            if (into[i].Origin.Kind != OriginKind.Intersection && !RegionIn(into[i].Origin, body))
            {
                into[kept++] = into[i];
            }
        }

        into.RemoveRange(kept, into.Count - kept);
        return true;
    }

    // SPEC 15.3.6, 15.6.5, 8.15.2 (DECISIONS R7-M280; PLAN G1801 (3)): PositionValue's cases above the one whose borrows are `borrows`,
    // where `origin`, a region of `body`, has no value: `borrows` joined to the Condition of each entry read in turn (EntriesInTurn) that
    // is absent there, added to `cases` from `start` once each. With no value in a case the region is an inferred region with no
    // candidate there (15.3.6: never replaced by `static`), so a published slot requires nothing of it in that case (15.6.5: a chain with
    // an inferred region at one end is not Refuted); its requirement lies in the cases where its entries give it a value: `b` where s is
    // ref (tw-na-c-v), `b` and `d` where only s or only t is (i3-na2). Each added case holds one more Condition, so the cases end. False
    // where `origin`'s row, or a region read in turn, reads its lower bounds (dev's reading; PLAN G1801 (4)).
    private bool AboveCases(BoundOrigin origin, ulong borrows, ExecutableBody body, List<(ulong Case, BoundOrigin? Value)> cases, int start)
    {
        var (entries, first) = (this.valueAtoms, this.valueAtoms.Count);
        try
        {
            if (this.EntriesInTurn(origin, borrows, body, entries) is not true)
            {
                return false;
            }

            for (var i = first; i < entries.Count; i++)
            {
                var at = borrows | entries[i].Condition;
                var listed = at == borrows;
                for (var k = start; !listed && k < cases.Count; k++)
                {
                    listed = cases[k].Case == at;
                }

                if (!listed)
                {
                    cases.Add((at, null));
                }
            }

            return true;
        }
        finally
        {
            entries.RemoveRange(first, entries.Count - first);
        }
    }

    // The entries of `origin`, a region of a body, appended to `into` under `condition` joined to each one's: a call's open region's
    // sources (LocalRegionSources), a region variable's upper entries (CandidateEntries); false for a row reading its lower bounds.
    private bool ReadEntries(BoundOrigin origin, ulong condition, ulong borrows, List<RegionEntry> into)
    {
        var start = into.Count;
        if (this.ReadsSources(origin))
        {
            into.AddRange(this.LocalRegionSources(origin));
        }
        else if (this.CandidateEntries(origin, this.PairBinderMask(origin.Binder!) & ~borrows, into).Reading != OriginVariance.Covariant)
        {
            return false;
        }

        for (var i = start; condition != 0 && i < into.Count; i++)
        {
            into[i] = new(into[i].Origin, into[i].Condition | condition);
        }

        return true;
    }

    // SPEC 15.8.2 (DECISIONS R7-M<n>): whether `region`, a region variable, reads its lower bounds in the case whose borrows are `borrows`,
    // has some and has no candidate: an invariant position that names it whole has then no Origin to publish, and completing the slot as
    // `static` would ask nothing of it; a contravariant one so completed asks more of a caller, never less.
    private bool LowerWithoutCandidate(BoundOrigin region, ulong borrows)
        => !this.ReadsSources(region) && this.Region(region) is { Targets.Count: not 0 } && this.RegionValue(region, this.PairBinderMask(region.Binder!) & ~borrows) is (null, _, _, true);

    // LocalRegionSources' visit test (r2.4): false iff a reached Condition of `node` is present in `condition`; otherwise `condition`
    // replaces every reached one it lies within (left equal, which the test reads as one), or is added, and the node is expanded again.
    private bool ReachSource(BoundOrigin node, ulong condition)
    {
        var head = this.sourceReached.GetValueOrDefault(node, -1);
        var replaced = false;
        for (var at = head; at >= 0; at = this.sourceConditions[at].Next)
        {
            var stored = this.sourceConditions[at].Condition;
            if (RegionEntry.PresentIn(stored, condition))
            {
                return false;
            }

            if (RegionEntry.PresentIn(condition, stored))
            {
                (this.sourceConditions[at], replaced) = ((condition, this.sourceConditions[at].Next), true);
            }
        }

        if (!replaced)
        {
            this.sourceReached[node] = this.sourceConditions.Count;
            this.sourceConditions.Add((condition, head));
        }

        return true;
    }

    // ValueIn's one reading of `origin` in the body of `function`, for `request` (ValueIn).
    private BoundOrigin ReadValueIn(BoundOrigin origin, Koto? function, ulong? request)
    {
        this.OriginProofMetrics?.ValueInRead();
        if (origin.Kind != OriginKind.Intersection)
        {
            if (OwnPublishedValue(this.Region(origin), function))
            {
                return this.ValueIn(this.RegionValue(origin)!, function, request);
            }

            // A region the body carries is read as its value in the cases that carry it: the request's own (the case-free one is asked where
            // no case varies: the case with every binder a borrow).
            var reads = this.OwnVarRegion(origin, function) || this.OwnCallRegion(origin, function) ||
                (this.CarriedIn(origin, function, out var varying) & PatternAt(varying, ~(request ?? 0))) != 0;
            var (candidate, _, limited, _) = reads ? this.RegionValue(origin, request) : default;
            // Owned (StaticOrigin) judges each borrow pattern at its own case: a limited one is that pattern's limit (limitedRead).
            this.limitedRead ??= limited == LimitedCases.At ? origin : null;
            if (candidate is not null)
            {
                return this.ValueIn(candidate, function, request);
            }

            // R7-O2 O2-F: a deferred slot's atom Final has not proven has no answer yet (DeferredIn), as a local region with no bound; a
            // proven one was read completed by its reader (StaticOrigin) or by RegionValue.
            this.readsUnboundedRegion |= this.NoAnswerYet(origin);
            return origin;
        }

        var read = BoundOrigin.Static;
        var changed = false;
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            var operand = this.ValueIn(origin.Operands[i], function, request);
            changed |= !ReferenceEquals(operand, origin.Operands[i]);
            read = this.Meet(read, operand);
        }

        return changed ? read : origin;
    }

    // ValueIn's reads and the kept outlives variables (outlivesKept) hold for one region-graph version once no body is being bound
    // (valueInVersion; stale at each run's start, BeginRun, and at a completed default): at a new version the reads are cleared, capacity
    // kept, and the kept variables marked stale.
    private void ReadsAtVersion()
    {
        if (this.valueInVersion != this.regionVersion)
        {
            this.valueInReads.Clear();
            (this.valueInVersion, this.outlivesKept.Version) = (this.regionVersion, -1);
        }
    }

    // SPEC 15.3.6 (R7-O2 A1): whether a local region's recorded bounds are complete, so that its candidate has an answer: its body is not
    // being bound, that is the forming body is neither its body nor evaluated or declared in it (a Closure's body, bound at its literal, or
    // a named function's: the EvaluatingBody chain, R7-O3 O3-A), or its body is a Closure whose binding has ended
    // (BoundClosure.Classified; its publication's fit re-enters it), or it is a call's region that its call completed (R1-a:
    // CallRegionComplete, Binding.OpenOrigins), or a `let` region its declaration fixed with no candidate (FixedWithNoCandidate; SPEC
    // 15.4.4). The one gate of a candidate's Binding-time reading: RegionValue, ValueIn's deferral fact,
    // SolvedStatic and the erasure's Final class (RegionLeaf) read it, and OutlivesCycles (ReadThrough), which reads a `var` region
    // without an answer as an atom: so a `let` declaration's regions (FixDeclaredRegions) read a `var` region of their own body as itself
    // (R7-O2 A4-L, F's B1).
    private bool RegionBounded(BoundOrigin region)
    {
        var owner = this.RegionBody(region);
        if (!this.formingBody.IsBody || (owner is FunctionKoto { IsAnonymous: true } literal && HirTables.ClosureStorage(literal) is { Classified: true }) ||
            this.CallRegionComplete(region) || this.FixedWithNoCandidate(region))
        {
            return true;
        }

        for (var body = this.formingBody; body.IsBody; body = EvaluatingBody(body))
        {
            if (body == region.Body)
            {
                return false;
            }
        }

        return true;
    }

    // RegionValue for `request` (waitingPass's): the non-borrows of a case (R2), or null for the case-free value (D1), which alone the memo
    // holds and the outermost pass stores; `every` is the request's other end in each of its cases (a published value is both ends);
    // `limited` its limited cases (LowerEnds') for a case request; the case-free value carries none on either path (PublishWaiting reads
    // the pass's own candidates).
    private (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Lowers) RegionValue(BoundOrigin origin, ulong? request)
    {
        var region = this.Region(origin);
        if (region is { FixedBy: RegionFixing.Call })
        {
            // R7-M256 (amended): a region fixed at its call, its value in the request's cases (the borrows `~cases`), every source's meet
            // where the request is case-free; both ends.
            return Both(this.SourcesValue(origin, request is { } cases ? ~cases : ulong.MaxValue));
        }

        if (!CandidateRegion(origin, region))
        {
            return Both(region?.Value is { } value ? this.ResolveReceiver(this.CompletedOrigin(value)) : null);
        }

        if (this.NoAnswerYet(origin))
        {
            this.readsUnboundedRegion |= this.RegionBounded(origin); // the root waits in a pass (r2.7)
            return default;
        }

        if (request is null && region.SolutionVersion == this.regionVersion)
        {
            return Both(region.Solution is { } solved ? this.ResolveReceiver(this.CompletedOrigin(solved)) : null); // the memo: the case-free value
        }

        var outermost = this.waitingSet.Count == 0 && region.Version != FrozenRegion; // Contract C: a frozen library row is never written.
        var (body, (members, variables)) = (this.RegionBody(origin), this.BeginOutlivesRun());
        var (pass, set, closed, candidates, visits, start) = (this.waitingPass, this.waitingSet.Count, this.waitingClosed.Count, this.waitingCandidates.Count, this.waitingVisits, this.waitingStart);
        (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Lowers) ends = default;
        try
        {
            this.OutlivesCycles(origin, body);
            var (root, current) = (this.regionVariables[origin], region.SolutionVersion == this.regionVersion);
            this.waitingPass.Asked = request is null ? null : origin;
            if (current && region.SolutionSet is null)
            {
                // A case request (a current case-free value is the memo's), stored with no mark: on no reading cycle.
                var sets = this.caseSets.Count;
                ends = this.VarCandidate(origin, root, body, ~request!.Value);
                this.EndCaseSets(sets);
            }
            else
            {
                this.waitingPass = (request, current ? region.SolutionSet : null, request is null && outermost, this.waitingPass.Asked);
                if (this.outlivesVariables[root].Visit == int.MaxValue)
                {
                    this.outlivesVariables[root] = this.outlivesVariables[root] with { Visit = -1 };
                    this.FixWaiting(root, body);
                }

                var run = this.outlivesVariables[root];
                this.readsUnboundedRegion |= !Closed(run.Visit); // the root's set reaches an outer pass's open variable (r2.3)
                for (var m = run.Start; Closed(run.Visit) && m < run.Start + run.Count; m++)
                {
                    ends = ReferenceEquals(this.outlivesMembers[m], origin) ? this.waitingCandidates[m] : ends;
                }
            }
        }
        finally
        {
            for (var k = set; k < this.waitingSet.Count; k++)
            {
                this.outlivesVariables[this.waitingSet[k]] = this.outlivesVariables[this.waitingSet[k]] with { Visit = int.MaxValue };
            }

            for (var k = closed; k < this.waitingClosed.Count; k++)
            {
                this.outlivesVariables[this.waitingClosed[k]] = this.outlivesVariables[this.waitingClosed[k]] with { Visit = int.MaxValue };
            }

            this.waitingSet.RemoveRange(set, this.waitingSet.Count - set);
            this.waitingClosed.RemoveRange(closed, this.waitingClosed.Count - closed);
            this.waitingCandidates.RemoveRange(candidates, this.waitingCandidates.Count - candidates);
            (this.waitingPass, this.waitingVisits, this.waitingStart) = (pass, visits, start);
            this.EndOutlivesRun(members, variables); // after the resets, which index its variables (N4)
        }

        return (ends.Value is null ? null : this.ResolveReceiver(this.CompletedOrigin(ends.Value)), ends.Every is null ? null : this.ResolveReceiver(this.CompletedOrigin(ends.Every)),
            request is null ? LimitedCases.None : ends.Limited, ends.Lowers);

        static (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Lowers) Both(BoundOrigin? value) => (value, value, LimitedCases.None, false);
    }

    // SPEC 15.3.6's table for a local region's candidate (R7-O2 A1, A4-L): the candidate of `member`'s variable (OutlivesCycles) in the
    // request whose least case has the borrows `borrows`, read in that case's direction (CaseLowers) over the bounds of all its members
    // there (CaseSet, in its caller's range), a `var` region's (RegionValue) or a waiting `let` region's (FixWaiting), a bound that is
    // another variable staying that variable: the meet of its upper bounds (CaseValue; none without one: "never replaced by static"), or
    // its strongest lower bound (LowerEnds). An invariant position's proven equality is its upper bounds' meet where it has one (an equality
    // records both directions). The call solve's reading departs from the table (OriginInference's RowCandidate, until PLAN G1208). Null
    // with no candidate. `every` is an Origin that outlives the region in every case of the request (LowerEnds'; the meet, which a larger
    // case only shortens); `limited`: the request's limited cases (LowerEnds'); none for the upper bounds' meet.
    private (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Lowers) VarCandidate(BoundOrigin member, int variable, Koto? body, ulong borrows)
    {
        var set = this.CaseSet(member, variable, body, borrows);
        if (!this.CaseLowers(set, variable, body))
        {
            var meet = this.CaseValue(set, variable, body);
            return (meet, meet, LimitedCases.None, false);
        }

        var (value, every, limited, left) = this.LowerEnds(member, variable, body, set);
        if (left && every is not null && ReferenceEquals(this.waitingPass.Asked, member))
        {
            every = this.CheckedEnd(member, body, member.Binder!, borrows & this.PairBinderMask(member.Binder!), every);
        }

        return (value, every, limited, true);
    }

    // SPEC 15.6.5 (D1): the non-borrows of the request a region's case-free value answers: every pair binder where its variable reads its
    // lower bounds in the case with no borrow (L_∅, LowerEnds) and, for a `var` region, in the one with every borrow too; else none, the
    // value in the case with every borrow, which for the upper bounds' meet reads each entry. Its case variables are its caller's range.
    private ulong EveryCase(BoundOrigin region, int variable, Koto? body)
    {
        var (run, mask) = (this.outlivesVariables[variable], this.PairBinderMask(region.Binder!));
        return !run.Lowers || mask == 0 ? 0
            : !run.Uppers || (Lowers(~mask) && (!VarRegion(region) || Lowers(ulong.MaxValue))) ? mask
            : 0;

        bool Lowers(ulong borrows) => this.CaseLowers(this.CaseSet(region, variable, body, borrows), variable, body);
    }

    // SPEC 15.6.5 (D1): whether the case-free value of a member of `variable`, a `var` one, may name a fellow, which is one variable with
    // it in some cases alone (Split): one that has no value with no borrow, or may read its lower bounds. Elsewhere each fellow is read in
    // turn in every case, as a larger case has each bound of a smaller one, so the value with every borrow is the meet of every entry.
    private bool NamesFellow(int variable, Koto? body)
    {
        var (run, names) = (this.outlivesVariables[variable], false);
        for (var m = run.Start; run.Split != 0 && run.Count > 1 && !names && m < run.Start + run.Count; m++)
        {
            names = run.Lowers || this.CaseValue(this.CaseSet(this.outlivesMembers[m], variable, body, ~this.PairBinderMask(this.outlivesMembers[m].Binder!)), variable, body) is null;
        }

        return names;
    }

    // SPEC 15.6.5 (D1): the case-free value of `member`, a `var` region of `variable` that reads its upper bounds with no borrow and with
    // every one, where it may name a fellow (NamesFellow): the meet of every entry read with no borrow (UpperEntries), present there or
    // not.
    private BoundOrigin? EveryEntry(BoundOrigin member, int variable, Koto? body, ulong owners)
    {
        var (entries, start, meet) = (this.valueAtoms, this.valueAtoms.Count, default(BoundOrigin));
        this.UpperEntries(member, variable, body, owners, entries);
        for (var i = start; i < entries.Count; i++)
        {
            meet = this.Meet(meet ?? BoundOrigin.Static, entries[i].Origin);
        }

        entries.RemoveRange(start, entries.Count - start);
        return meet;
    }

    // The upper entries of `member`, of `variable`, in the case whose borrows are `borrows` (SPEC 15.3.6 :441, 8.15.2; DECISIONS R7-M285):
    // each atom BoundAtoms reads of the bounds of the members one variable with `member` in that case (its case variable, CaseSet), with
    // its bound's Condition (R1; a published value read through adds 0), but such a member's, which is the variable itself. A member of
    // `variable` outside it is a bound that is another variable of the case, read in turn (15.3.6): its own case variable's entries in
    // the case where its bound holds (the case's borrows with the bound's Condition), each under that Condition joined to its own.
    // One that reads its lower bounds there, or has no value, stays that region under its bound's Condition, as CaseValue keeps it, whose
    // own candidate its reader reads (never `member` itself, where the two are one variable there). Each case variable is read once per
    // joined Condition (caseReads); the reads end, as a case's case variables form an acyclic graph and every other step adds a borrow.
    // Appended to `into`, the caller's range.
    private void UpperEntries(BoundOrigin member, int variable, Koto? body, ulong borrows, List<RegionEntry> into)
    {
        var (work, sets) = (this.caseWork, this.caseSets.Count);
        work.Add((member, 0));
        for (var w = 0; w < work.Count; w++)
        {
            var (reader, joined) = work[w];
            var at = borrows | joined;
            var set = this.CaseSet(reader, variable, body, at);
            if (!this.caseReads.Add((set, joined)))
            {
                continue;
            }

            var start = into.Count;
            this.CaseAtoms(set, body, into);
            var kept = start;
            for (var i = start; i < into.Count; i++)
            {
                var (atom, condition) = (into[i].Origin, into[i].Condition | joined);
                if (!this.InVariable(atom, variable))
                {
                    into[kept++] = new(atom, condition);
                }
                else if (this.caseMembers.GetValueOrDefault((atom, at), -1) != set)
                {
                    var fellow = this.CaseSet(atom, variable, body, borrows | condition);
                    if (!this.CaseLowers(fellow, variable, body) && this.CaseValue(fellow, variable, body) is not null)
                    {
                        work.Add((atom, condition));
                    }
                    else if (this.CaseSet(member, variable, body, borrows | condition) != fellow && this.caseReads.Add((~fellow, condition)))
                    {
                        into[kept++] = new(atom, condition);
                    }
                }
            }

            into.RemoveRange(kept, into.Count - kept);
        }

        work.Clear();
        this.caseReads.Clear();
        this.EndCaseSets(sets);
    }

    // SPEC 15.3.6, 8.15.2 (DECISIONS R7-M285: "Variables connected by a cycle of `outlives` relations are equal and solved as one" in each
    // Semantics case, on that case's own graph). Responsibility: the one answer to which variable `member`, of the joined `variable`
    // (OutlivesCycles, the cycles over every case's bounds), is in the case whose borrows are `borrows`, and, for a variable reading its
    // upper bounds, what its candidate there is (CaseValue). Two members are one variable in a case only where each reaches the other
    // along the bounds between members present there, and every cycle of a case's graph lies in one joined variable. Output: the case
    // variable's set, named by its first row in caseSets, its members in consecutive rows: all the members of `variable`, read from no
    // bound, where each bound between members is present (its Split; always in the case with every borrow), else its set of CaseMembers'
    // partition, which grows by visits from other members. Invariant: a row holds until its caller's range ends (EndCaseSets), while no
    // value is published. Must not: be read by NamesWaiting and C2, which read the joined membership (PLAN G1777).
    private int CaseSet(BoundOrigin member, int variable, Koto? body, ulong borrows)
    {
        if (this.caseMembers.TryGetValue((member, borrows), out var set))
        {
            return set;
        }

        var run = this.outlivesVariables[variable];
        if (RegionEntry.PresentIn(run.Split, borrows))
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
    private int CaseMembers(BoundOrigin region, int variable, Koto? body, ulong borrows)
    {
        var (stack, atoms, own) = (this.caseStack, this.valueAtoms, this.caseMembers.Count);
        var (low, at, start) = (own, stack.Count, atoms.Count);
        this.caseMembers[(region, borrows)] = ~own;
        stack.Add(region);
        this.BoundAtoms(region, body, atoms);
        var end = atoms.Count;
        for (var i = start; i < end; i++)
        {
            if (RegionEntry.PresentIn(atoms[i].Condition, borrows) && this.InVariable(atoms[i].Origin, variable)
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

    // Closes caseStack's range from `at` as one case variable at `borrows`: a row of caseSets per member, each keyed to the set's first.
    private void CloseCaseSet(int at, ulong borrows)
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
    // its own alone.
    private void EndCaseSets(int start)
    {
        for (var k = start; k < this.caseSets.Count; k++)
        {
            this.caseMembers.Remove((this.caseSets[k].Member, this.caseSets[k].Borrows));
        }

        this.caseSets.RemoveRange(start, this.caseSets.Count - start);
    }

    // SPEC 15.3.6's table (PLAN G1504): whether the case variable at `set`, of `variable`, reads its lower bounds in its case
    // (ReadsLowerBounds): its members' positions there joined (RegionRow.At), and whether an upper bound of the set is present there, which
    // is where CaseValue gives a candidate. The one answer of every reader of a region's direction, once per set.
    private bool CaseLowers(int set, int variable, Koto? body)
    {
        if (this.caseSets[set].Lowers is { } known)
        {
            return known;
        }

        var run = this.outlivesVariables[variable];
        var lowers = run.Lowers && (this.fixingLocal is null || this.VarEqual(set, body) is null);
        if (lowers && run.Uppers)
        {
            var row = default(RegionRow);
            for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
            {
                row = row.Join(this.Region(this.caseSets[k].Member)?.Row ?? default);
            }

            var at = row.At(this.caseSets[set].Borrows);
            lowers = ReadsLowerBounds(at, at is OriginVariance.Invariant or OriginVariance.Unused && this.CaseValue(set, variable, body) is not null);
        }

        this.caseSets[set] = this.caseSets[set] with { Lowers = lowers };
        return lowers;
    }

    // SPEC 15.6.5 (the owner's O-725 (a): "a region that its declaration makes equal to a `var` local's region stays that region, an inferred
    // one"): the `var` region of `body` that the case variable at `set`, with a `let` slot in a close, is bounded by both ways there, whose
    // value the variable has: its other bounds do not choose another, they are that region's (HandBounds); null with none. Once per set.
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
            foreach (var bound in this.Region(this.caseSets[k].Member)!.Parents)
            {
                if (equal is null && RegionEntry.PresentIn(bound.Condition, borrows) && this.OwnVarRegion(bound.Origin, body) && !this.DeclaredInput(bound.Origin) && Outlived(bound.Origin))
                {
                    equal = bound.Origin;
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
                    if (ReferenceEquals(target.Origin, region) && RegionEntry.PresentIn(target.Condition, borrows))
                    {
                        return true;
                    }
                }
            }

            return false;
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

    // The atoms of the bounds of each member of the case variable at `set` (BoundAtoms), appended to `into`.
    private void CaseAtoms(int set, Koto? body, List<RegionEntry> into)
    {
        for (var k = set; k < this.caseSets.Count && this.caseSets[k].Set == set; k++)
        {
            this.BoundAtoms(this.caseSets[k].Member, body, into);
        }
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

        var (atoms, start, borrows, value) = (this.valueAtoms, this.valueAtoms.Count, this.caseSets[set].Borrows, this.fixingLocal is null ? null : this.VarEqual(set, body));
        if (value is null)
        {
            this.CaseAtoms(set, body, atoms);
        }

        var end = atoms.Count;
        for (var i = start; i < end; i++)
        {
            var (atom, condition) = atoms[i];
            if (!RegionEntry.PresentIn(condition, borrows))
            {
                continue;
            }

            if (this.InVariable(atom, variable))
            {
                var other = this.CaseSet(atom, variable, body, borrows);
                if (other == set)
                {
                    continue;
                }

                atom = this.CaseLowers(other, variable, body) ? atom : this.CaseValue(other, variable, body) ?? atom;
            }

            value = this.Meet(value ?? BoundOrigin.Static, atom);
        }

        atoms.RemoveRange(start, end - start);
        this.caseSets[set] = this.caseSets[set] with { Read = true, Value = value };
        return value;
    }

    // RS-F1b (PLAN G1904, Q3r; SPEC 15.3.6 with D-1641, 8.15.2: a case's reading cycles are those of its own graph). Responsibility: the
    // limited cases of the request LowerEnds reads for `member`, of `variable`, at the borrows `borrows`: each case borrows | s, s within the
    // other pair binders and the Conditions the closing set's reads depend on (CycleConditions), is limited where the variable reads its
    // lower bounds there and a Target of it present there that CaseStrongest leaves out as waiting names a variable off the reader's
    // reading cycle over the read edges present there: SPEC reads that bound in turn, and the pass cannot. Each
    // case reads the close's partition at its borrows (CycleSet), each read edge's Condition being in cycleConditions, so a case where
    // every edge is present (design-p1 §1's fast path) reads the every-case partition, and no member walks the set again.
    // Inputs: a `var` variable (a `let` one reads such a bound in turn, CaseStrongest), only while it waits in a closing set (FixWaiting);
    // elsewhere none of its Targets waits in its set. Output: At where
    // case k is limited, Above where only a case above it is. Invariant: no value is formed or changed. Must not: steer LowerEnds' ends.
    // RS-4b's per-case reading cycles remove it (its removal condition).
    private LimitedCases Limited(BoundOrigin member, int variable, Koto? body, ulong borrows)
    {
        var limited = LimitedCases.None;
        if (!this.OpenInPass(variable))
        {
            return limited;
        }

        var conditions = this.cycleConditions ??= this.CycleConditions(body);
        var u = ~borrows & conditions;
        for (var s = u; ; s = (s - 1) & u)
        {
            var at = borrows | s | ~conditions;
            var set = this.CaseSet(member, variable, body, at);
            for (var m = set; limited != LimitedCases.At && this.CaseLowers(set, variable, body) && m < this.caseSets.Count && this.caseSets[m].Set == set; m++)
            {
                foreach (var target in this.Region(this.caseSets[m].Member)!.Targets)
                {
                    if (RegionEntry.PresentIn(target.Condition, at) && this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(target.Origin)), body) is { Kind: not OriginKind.Intersection } read
                        && this.NamesWaiting(read, variable) && !this.OnCycle(read, variable, body, at))
                    {
                        limited = s == 0 ? LimitedCases.At : LimitedCases.Above;
                    }
                }
            }

            if (s == 0)
            {
                return limited;
            }
        }
    }

    // The Conditions the reads of the closing reading-cycle set depend on (Limited's cases): those of the bounds its variables may read
    // (OutlivesVariable.Uppers, Lowers) that name one waiting open, in a `let` close of every one, as its readers read each other in turn,
    // and, for a variable that may read both, those its direction depends on (VariesBy). Once per close, linear in the bounds.
    private ulong CycleConditions(Koto? body)
    {
        var (conditions, every) = (0UL, this.LetVariable(this.waitingSet[this.waitingStart]));
        for (var v = this.waitingStart; v < this.waitingSet.Count; v++)
        {
            var run = this.outlivesVariables[this.waitingSet[v]];
            conditions |= run.Uppers && run.Lowers ? this.VariesBy(this.waitingSet[v]) : run.Split;
            for (var m = run.Start; m < run.Start + run.Count; m++)
            {
                var record = this.Region(this.outlivesMembers[m])!;
                for (var i = 0; run.Lowers && i < record.Targets.Count; i++)
                {
                    conditions |= every || Waits(record.Targets[i].Origin) ? record.Targets[i].Condition : 0;
                }

                for (var i = 0; run.Uppers && i < record.Parents.Count; i++)
                {
                    conditions |= every || Waits(record.Parents[i].Origin) ? record.Parents[i].Condition : 0;
                }
            }
        }

        return conditions;

        bool Waits(BoundOrigin bound)
        {
            var read = this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(bound)), body);
            for (var j = 0; j < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); j++)
            {
                if (this.regionVariables.TryGetValue(read.Kind == OriginKind.Intersection ? read.Operands[j] : read, out var next) && next >= 0 && this.OpenInPass(next))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The Conditions the direction of `variable`, which may read both its bounds, depends on (CaseLowers): its members' positions', the
    // upper bounds' and the Split's.
    private ulong VariesBy(int variable)
    {
        var run = this.outlivesVariables[variable];
        var bits = run.Split;
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            var record = this.Region(this.outlivesMembers[m])!;
            bits |= (record.Row.Covariant.Zero ? 0 : record.Row.Covariant.Bits) | (record.Row.Contravariant.Zero ? 0 : record.Row.Contravariant.Bits);
            foreach (var bound in record.Parents)
            {
                bits |= bound.Condition;
            }
        }

        return bits;
    }

    // Whether `region`, an atom waiting in the closing set, is on the reading cycle of `variable` in the case whose borrows are `at`.
    private bool OnCycle(BoundOrigin region, int variable, Koto? body, ulong at)
        => this.CycleSet(variable, body, at) is var cycle && this.regionVariables.TryGetValue(region, out var named) && named >= 0 && this.OpenInPass(named)
            && this.cycleWalk.GetValueOrDefault((named, at), -1) == cycle;

    // `variable`'s set in the close's partition at `borrows` (cycleWalk), walked from it first where no walk of the close reached it.
    private int CycleSet(int variable, Koto? body, ulong borrows)
    {
        if (!this.cycleWalk.TryGetValue((variable, borrows), out var cycle))
        {
            this.ReadingCycle(variable, body, borrows);
            cycle = this.cycleWalk[(variable, borrows)];
        }

        return cycle;
    }

    // Limited's walk: Tarjan's strongly connected sets from `variable` over the bounds read at the borrows `borrows` between the variables
    // waiting open in the pass (FixWaiting's visits; joined membership, as the reading-cycle sets): each member's Targets where its case
    // variable reads its lower bounds there, else its Parents (CaseLowers), read as VisitWaiting reads a bound. Each variable's set is its
    // root's preorder in cycleWalk at `borrows`. Linear in the edges it reaches; each member read is counted (CandidateSteps). Returns the
    // low link.
    private int ReadingCycle(int variable, Koto? body, ulong borrows)
    {
        var (stack, own, run) = (this.cycleStack, this.cycleWalk.Count, this.outlivesVariables[variable]);
        var (low, at) = (own, stack.Count);
        this.cycleWalk[(variable, borrows)] = ~own;
        stack.Add(variable);
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            this.OriginProofMetrics?.CandidateStep();
            var record = this.Region(this.outlivesMembers[m])!;
            var lowers = this.CaseLowers(this.CaseSet(this.outlivesMembers[m], variable, body, borrows), variable, body);
            for (var i = 0; lowers && i < record.Targets.Count; i++)
            {
                Edge(record.Targets[i].Origin, record.Targets[i].Condition);
            }

            for (var i = 0; !lowers && i < record.Parents.Count; i++)
            {
                Edge(record.Parents[i].Origin, record.Parents[i].Condition);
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

        void Edge(BoundOrigin bound, ulong condition)
        {
            var read = RegionEntry.PresentIn(condition, borrows) ? this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(bound)), body) : null;
            for (var j = 0; read is not null && j < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); j++)
            {
                var atom = read.Kind == OriginKind.Intersection ? read.Operands[j] : read;
                if (this.regionVariables.TryGetValue(atom, out var next) && next >= 0 && this.OpenInPass(next))
                {
                    var entry = this.cycleWalk.GetValueOrDefault((next, borrows), Unvisited);
                    low = entry >= 0 ? low : Math.Min(low, entry == Unvisited ? this.ReadingCycle(next, body, borrows) : ~entry);
                }
            }
        }
    }

    // Limited's partition, emptied at a close's start and end (FixWaiting): a close nested in another's reads leaves the outer one to walk
    // again, over the open variables of its own pass.
    private void ClearCycleWalk()
    {
        this.cycleWalk.Clear();
        this.cycleConditions = null;
    }

    // Whether `variable` waits open in the running pass: visited by FixWaiting and not closed (Limited, ReadingCycle).
    private bool OpenInPass(int variable) => this.outlivesVariables[variable].Visit is >= 0 and var visit && !Closed(visit);

    // Whether the closing reading-cycle set holds `variable` and publishes it (LetVariable): its members read a region waiting off their
    // reading cycle in turn (InTurn), over the close's partition and conditions, which no other reader has.
    private bool InLetClose(int variable) => this.OpenInPass(variable) && this.LetVariable(variable);

    // SPEC 15.3.6's lower-bound candidate in each case (15.6.5: judged from that case's premises) of the request whose least case has the
    // case variable at `set`, `member`'s, of `variable`, at its borrows k: the request's cases are k | s for each s within u, the other pair
    // binders & the Conditions of the Targets and of what the variable's membership, its direction and, for a `let` one, the bounds it
    // reads in turn depend on (no other bit changes a case). Each case is read as its case variable reads (CaseLowers): its strongest lower
    // bound (CaseStrongest) or its upper bounds' meet (CaseValue). Value: L_k, the strongest present in case k, where every case k | s has
    // a candidate that outlives it (its own strongest lower bound does; its upper bounds' meet is proven to); null otherwise. Every: the
    // candidate in every case k | s: L_k where it is proven to outlive each case's in that case, else the one of case k | u where it is
    // proven to outlive each, L_k included; null otherwise. With u = 0 this is CaseStrongest at k, and Every is L_k. Limited: the request's
    // limited cases (LimitedCases, Limited), which change neither end. Left: a bound was left out (a waiting one, one of a fellow that
    // reads its upper bounds, or one of a meet, MeetTargets), so the asked region's Every is checked against what those bounds lead to
    // (VarCandidate, CheckedEnd); L_k stays, as the region outlives it whatever its other bounds are. Once per set: two members of it are
    // one variable in every case of the request.
    private (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Left) LowerEnds(BoundOrigin member, int variable, Koto? body, int set)
    {
        if (this.caseSets[set].Ends is { } known)
        {
            return known;
        }

        var (run, borrows, binder, close) = (this.outlivesVariables[variable], this.caseSets[set].Borrows, member.Binder!, this.InLetClose(variable));
        var (conditions, waits, left) = (run.Uppers ? this.VariesBy(variable) : run.Split, false, false);
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            var record = this.Region(this.outlivesMembers[m])!;
            left |= record.MeetTargets is { Count: not 0 };
            foreach (var target in record.Targets)
            {
                var read = this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(target.Origin)), body);
                var fellow = this.NamesVariable(read, variable);
                var waiting = read.Kind != OriginKind.Intersection && !fellow && this.NamesWaiting(read, variable);
                (waits, left, conditions) = (waits || waiting, left || waiting || (fellow && run.Split != 0 && run.Uppers), conditions | (fellow || waiting ? 0 : target.Condition));
            }
        }

        conditions |= close && (waits || run.Split != 0) ? this.cycleConditions ??= this.CycleConditions(body) : 0;
        var mask = this.PairBinderMask(binder);
        var (k, u) = (borrows & mask, ~borrows & mask & conditions);
        var ends = (Value: this.CaseStrongest(member, variable, body, set), Every: default(BoundOrigin), Limited: waits && !close ? this.Limited(member, variable, body, borrows) : LimitedCases.None, Left: left);
        var top = u == 0 ? ends.Value : CaseEnd(u);
        var (exact, dominates) = (true, true); // over each non-empty s within u, u first
        for (var s = u; s != 0 && ends.Value is not null; s = (s - 1) & u)
        {
            if ((s == u ? top : CaseEnd(s)) is not { } value)
            {
                ends.Value = null;
                break;
            }

            exact = exact && this.ProvesOriginOutlives(ends.Value, value, binder, this.formingBody, k | s);
            dominates = dominates && (s == u || this.ProvesOriginOutlives(top!, value, binder, this.formingBody, k | s));
        }

        // Exact: each case's candidate outlives L_k, so the two are one Origin in every case, and Every is the one object a `let` member's
        // publication compares (PLAN G1584 P1).
        if (ends.Value is { } lower)
        {
            ends.Every = exact ? lower : dominates && this.ProvesOriginOutlives(top!, lower, binder, this.formingBody, k) ? top : null;
        }

        this.caseSets[set] = this.caseSets[set] with { Ends = ends };
        return ends;

        // The candidate of case k | s, null with none or where it is a meet of upper bounds not proven to outlive L_k there.
        BoundOrigin? CaseEnd(ulong s)
        {
            var at = this.CaseSet(member, variable, body, borrows | s);
            if (this.CaseLowers(at, variable, body))
            {
                return this.CaseStrongest(member, variable, body, at);
            }

            return this.CaseValue(at, variable, body) is { } meet && (close ? this.InTurn(meet, body, borrows | s) : meet) is var read
                && ends.Value is { } least && this.ProvesOriginOutlives(read, least, binder, this.formingBody, k | s) ? read : null;
        }
    }

    // SPEC 15.3.6's contravariant candidate of the case variable at `set`, `member`'s, of `variable`, in its case: the strongest of the
    // Targets present there of all its members, each read as stored with its receivers resolved and a `let` region of `body` as its value;
    // null with none. One naming the variable itself, or a meet naming it (SetNamed), is no bound. A waiting region of another variable on
    // the reading cycle, as an atom, is not compared: it stays that variable, is no proven lower bound and is none of the other lower
    // bounds a candidate is proven to outlive (SPEC 15.3.6; the owner's O-643 (A)); nor is a fellow off the variable's cycle in the case
    // that reads its upper bounds there, as one bound is an edge both ways. A `let` reader reads one off its reading cycle there in turn
    // (InTurn); a `var` reader leaves it out, and the case is limited (Limited). None where the strongest is a meet naming such a member
    // (no value is read through a member; O-544 (b), BU-301). Once per set.
    private BoundOrigin? CaseStrongest(BoundOrigin member, int variable, Koto? body, int set)
    {
        if (this.caseSets[set].Strongest is { Read: true } known)
        {
            return known.Value;
        }

        var (borrows, close, count) = (this.caseSets[set].Borrows, this.InLetClose(variable), 0);
        for (var m = set; m < this.caseSets.Count && this.caseSets[m].Set == set; m++)
        {
            count += this.Region(this.caseSets[m].Member)!.Targets.Count;
        }

        var (lowers, present) = (this.originScratch.Rent(Math.Max(count, 1)), 0);
        try
        {
            for (var m = set; m < this.caseSets.Count && this.caseSets[m].Set == set; m++)
            {
                foreach (var target in this.Region(this.caseSets[m].Member)!.Targets)
                {
                    if (RegionEntry.PresentIn(target.Condition, borrows)
                        && Compared(this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(target.Origin)), body)) is { } bound)
                    {
                        lowers[present++] = bound;
                    }
                }
            }

            var strongest = present == 0 ? null : this.StrongestLowerBound(lowers.AsSpan(0, present), member.Binder!, default, borrows & this.PairBinderMask(member.Binder!), out _);
            strongest = strongest is not null && this.NamesWaiting(strongest, close ? Unvisited : variable) ? null : strongest;
            this.caseSets[set] = this.caseSets[set] with { Strongest = (strongest, true) };
            return strongest;
        }
        finally
        {
            this.originScratch.Return(lowers, clearArray: true);
        }

        // What `read`, a Target's, is compared as in the case; null where it is no bound there.
        BoundOrigin? Compared(BoundOrigin read)
        {
            if (this.SetNamed(read, set))
            {
                return null;
            }

            var fellow = this.InVariable(read, variable);
            if (fellow && !this.CaseLowers(this.CaseSet(read, variable, body, borrows), variable, body))
            {
                return null;
            }

            return read.Kind == OriginKind.Intersection || !(close ? this.Waiting(read) : !fellow && this.Waiting(read)) ? read
                : !close || (!fellow && this.OnCycle(read, variable, body, borrows | ~(this.cycleConditions ??= this.CycleConditions(body)))) ? null
                : this.InTurn(read, body, borrows);
        }
    }

    // SPEC 15.3.6 ("a bound that is another variable is that variable, whose own candidate is read in turn"): `origin`, a region waiting in a
    // `let` close or a meet that names one, as its candidate in the case whose borrows are `borrows`; itself where it has none. It ends: a
    // lower reading follows no bound on its own reading cycle in the case (CaseStrongest), and a cycle of upper readings alone is one
    // variable there (CaseSet), whose value names no member of it.
    private BoundOrigin InTurn(BoundOrigin origin, Koto? body, ulong borrows)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var meet = BoundOrigin.Static;
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                meet = this.Meet(meet, this.InTurn(origin.Operands[i], body, borrows));
            }

            return meet;
        }

        if (!this.Waiting(origin))
        {
            return origin;
        }

        var variable = this.regionVariables[origin];
        var set = this.CaseSet(origin, variable, body, borrows);
        var lowers = this.CaseLowers(set, variable, body);
        return (lowers ? this.CaseStrongest(origin, variable, body, set) : this.CaseValue(set, variable, body)) switch
        {
            null => origin,
            var read => lowers ? read : this.InTurn(read, body, borrows),
        };
    }

    // SPEC 15.3.6 ("Each variable's other bounds are then checked against its candidate"), 15.6.5. Responsibility: the upper end of a lower
    // reading, the Origin that a reader outside `region`'s body takes to outlive the region: it must outlive each Origin that the relations
    // recorded from the region lead to (LowerReach's ends), which the body's own relations were judged by, whichever bounds LowerEnds
    // compared. Inputs: the asked region, the borrows `k` of its request and LowerEnds' `every`. Output: `every` where it is proven to
    // outlive each end in the least case that has it (so in each case of the request that does), else the end that is, else null: no Origin
    // is shown to outlive the region, and a reader has no upper end for it. One proof an end, and one more for each end before the last that
    // took `every`'s place. Invariant: the result outlives `every`, so no reading proves more than by `every`. Must not: change the candidate
    // (LowerEnds' result), which the region outlives whatever its other bounds are, or read a region whose variable is open in the pass.
    private BoundOrigin? CheckedEnd(BoundOrigin region, Koto? body, Koto binder, ulong k, BoundOrigin every)
    {
        var (ends, start, limited) = (this.valueAtoms, this.valueAtoms.Count, this.limitedRead);
        try
        {
            this.LowerReach(region, body, ends);
            var (held, last, count) = (every.Kind == OriginKind.Intersection ? every : Read(every, k), start, ends.Count);
            for (var i = start; i < count; i++)
            {
                if (!Outlives(held, ends[i]))
                {
                    (held, last) = (Read(ends[i].Origin, k | ends[i].Condition), i);
                    every = held;
                }
            }

            for (var i = start; i < last; i++)
            {
                if (!Outlives(held, ends[i]))
                {
                    return null;
                }
            }

            return every;
        }
        finally
        {
            ends.RemoveRange(start, ends.Count - start);
            this.limitedRead = limited;
        }

        bool Outlives(BoundOrigin longer, RegionEntry end)
            => this.ProvesOriginOutlives(longer, Read(end.Origin, k | end.Condition), binder, this.formingBody, k | end.Condition);

        // An Origin that outlives `origin` in the cases from `borrows` on: a region as its longer end in its own body (ValueAt: a call's
        // region fixed at its call as its value), a meet with each region of the body as the meet of its sources, within which each value of
        // it lies; itself where there is none, or a limited one.
        BoundOrigin Read(BoundOrigin origin, ulong borrows)
        {
            if (origin.Kind != OriginKind.Intersection)
            {
                this.limitedRead = null;
                var value = IsLocalRegion(origin) ? this.ValueAt(origin, borrows, OriginVariance.Contravariant, origin.Body) : origin;
                return this.limitedRead is null && value is not null ? value : origin;
            }

            var meet = BoundOrigin.Static;
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                meet = this.Meet(meet, FollowedIn(origin.Operands[i], region.Body) && this.SourcesValue(origin.Operands[i], borrows) is { } sources ? sources : origin.Operands[i]);
            }

            return meet;
        }
    }

    // SPEC 15.3.6, 15.6.5: `region`'s chain ends, the Origins fixed in its body, or meets, that the recorded relations lead to from it, each
    // with the Condition of its path, appended to `into` (the mirror of LocalRegionSources, in its scratch): a region of the body is
    // followed through the Origins it is recorded to outlive, itself (Targets) and as a meet's operand (MeetTargets), each read as LowerEnds
    // reads a Target. An Origin within one the walk reached is no end, as the region outlives it whatever its value is (Within): a meet with
    // a reached operand, and a region fixed at its call with a reached bound, which is then followed; one with none is an end, since a
    // relation to it is judged against its value. A finite Origin of the body is no end (a chain to it never fails, and one past it to a
    // fixed Origin is its own Refuted relation, 15.6.5), nor is one resting on a failure (Rests: that record stands for the chain, 23.1.2).
    // Each region read is counted (CandidateSteps).
    private void LowerReach(BoundOrigin region, Koto? body, List<RegionEntry> into)
    {
        var (work, start) = (this.sourceWork, into.Count);
        work.Clear();
        this.sourceReached.Clear();
        this.sourceConditions.Clear();
        work.Add(new(region, 0));
        while (work.Count != 0)
        {
            var (node, condition) = work[^1];
            work.RemoveAt(work.Count - 1);
            if (this.FixedAtCall(node) && !Within(node, condition))
            {
                into.Add(new(node, condition));
            }
            else if (this.ReachSource(node, condition))
            {
                Follow(node, condition);
            }

            // The ends an Origin reached since has made none.
            var kept = work.Count == 0 ? start : into.Count;
            for (var i = kept; i < into.Count; i++)
            {
                if (!Within(into[i].Origin, into[i].Condition))
                {
                    into[kept++] = into[i];
                }
                else if (RegionIn(into[i].Origin, region.Body))
                {
                    work.Add(into[i]);
                }
            }

            into.RemoveRange(kept, into.Count - kept);
        }

        void Follow(BoundOrigin node, ulong condition)
        {
            if (!FollowedIn(node, region.Body))
            {
                if (FixedIn(node, region.Body) || !(FormedIn(node, region.Body) || BodyLocalIn(node, region.Body) || this.Rests(node)))
                {
                    into.Add(new(node, condition));
                }

                return;
            }

            this.OriginProofMetrics?.CandidateStep();
            var row = this.Region(node);
            for (var i = 0; row is not null && i < row.Targets.Count + (row.MeetTargets?.Count ?? 0); i++)
            {
                var target = i < row.Targets.Count ? row.Targets[i] : row.MeetTargets![i - row.Targets.Count];
                work.Add(new(this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(target.Origin)), body), condition | target.Condition));
            }
        }

        // Whether `origin` lies within an Origin the walk reached in the cases of `condition`.
        bool Within(BoundOrigin origin, ulong condition)
        {
            if (!this.FixedAtCall(origin))
            {
                return origin.Kind == OriginKind.Intersection && Reached(origin, condition);
            }

            foreach (var bound in this.Region(origin)!.Parents)
            {
                if (RegionEntry.PresentIn(bound.Condition, condition) && Reached(this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(bound.Origin)), body), condition))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether the walk reached `origin` or an operand of it in the cases of `condition`.
        bool Reached(BoundOrigin origin, ulong condition)
        {
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (Reached(origin.Operands[i], condition))
                {
                    return true;
                }
            }

            for (var at = origin.Kind == OriginKind.Intersection ? -1 : this.sourceReached.GetValueOrDefault(origin, -1); at >= 0; at = this.sourceConditions[at].Next)
            {
                if (RegionEntry.PresentIn(this.sourceConditions[at].Condition, condition))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The atoms of a region's recorded bounds as OutlivesCycles and the case variables read them, each with its bound's Condition, unfiltered,
    // appended to `into` (each reader reads its own range by index and removes it, as runs nest): each bound as stored, its receivers
    // resolved, a `let` region of `body` as its value (published values only, so no candidate is read here), a meet as its operands.
    // Counted (CandidateSteps).
    private void BoundAtoms(BoundOrigin region, Koto? body, List<RegionEntry> into)
    {
        this.OriginProofMetrics?.CandidateStep();
        for (var i = 0; this.Region(region) is { } bounds && i < bounds.Parents.Count; i++)
        {
            var bound = this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(bounds.Parents[i].Origin)), body);
            for (var k = 0; k < (bound.Kind == OriginKind.Intersection ? bound.Operands.Count : 1); k++)
            {
                into.Add(new(bound.Kind == OriginKind.Intersection ? bound.Operands[k] : bound, bounds.Parents[i].Condition));
            }
        }
    }

    // SPEC 15.3.6, chapter 15 :445 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"): the outlives
    // cycle of `root`, Tarjan's strongly connected sets over the upper bounds BoundAtoms reads, whose nodes are the regions ReadThrough
    // admits and `root`. An edge to an admitted atom not yet visited visits it; one to an open atom (on outlivesStack, so in the visit's
    // set) lowers the low link; any other atom (a fixed Origin, a region not admitted, a closed variable) marks the visit Bounded. Each
    // set closes at its root as one variable (OutlivesVariable, created fixed), its members in stack order. A root that has a variable
    // already, a kept one (outlivesKept) included, is not visited again. A run starts with an empty stack: a visit reads no candidate
    // (BoundAtoms), so no run nests in it.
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
        stack.Add((region, false, false, 0));
        var (low, bounded, always, split, start) = (own, false, false, 0UL, atoms.Count);
        this.BoundAtoms(region, body, atoms);
        var end = atoms.Count;
        for (var i = start; i < end; i++)
        {
            // An admitted atom that is no key is unvisited: in a `var` run, an own `var` region with an answer; in a close, whose forming
            // body is an own `var` region's Body (so RegionBounded is false), a local input of the declaration alone, as each waiting `let`
            // region of it is a key.
            var atom = atoms[i].Origin;
            if (this.ReadThrough(atom, body) && this.regionVariables.GetValueOrDefault(atom, Unvisited) is < 0 and var entry)
            {
                var reached = entry == Unvisited ? this.VisitOutlives(atom, body) : ~entry;
                if (this.regionVariables[atom] < 0)
                {
                    (low, split) = (Math.Min(low, reached), split | atoms[i].Condition); // a bound between members (Split)
                    continue;
                }
            }

            (bounded, always) = (true, always || atoms[i].Condition == 0);
        }

        atoms.RemoveRange(start, end - start);
        stack[own] = (region, bounded, always, split);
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
            (bounded, always, split, row) = (bounded | stack[k].Bounded, always | stack[k].Always, split | stack[k].Split, row.Join(member));
            uppers |= member.Contravariant == default || member.Covariant != default;
            lowers |= member.Covariant == default || member.Contravariant != default;
        }

        if (split == 0)
        {
            // One variable in every case, so its joined positions decide: each polarity alone in some case reads its own bounds, and both, or
            // none, the upper ones exactly where one is present (ReadsLowerBounds).
            var (up, down) = (row.Covariant, row.Contravariant);
            var both = (up != default && down != default) || row == default;
            uppers = (!down.Zero && (up.Zero || (up.Bits & ~down.Bits) != 0)) || (both && bounded);
            lowers = (!up.Zero && (down.Zero || (down.Bits & ~up.Bits) != 0)) || (both && !always);
        }

        this.outlivesVariables.Add(new OutlivesVariable(first, stack.Count - own, uppers, lowers, split, int.MaxValue));
        stack.RemoveRange(own, stack.Count - own);
        return own;
    }

    // Whether the kept outlives variables hold: at their region-graph version, with no body being bound. The one test of both ends of a
    // run (BeginOutlivesRun drops them where they do not, EndOutlivesRun extends them where they do).
    private bool KeptHold() => !this.formingBody.IsBody && this.outlivesKept.Version == this.regionVersion;

    // The start of an outlives-cycle run: the list counts its EndOutlivesRun returns to. A run that begins on the kept variables where
    // they do not hold (stale, or a body being bound) drops them: their keys removed and both lists cleared, capacity kept. Kept
    // variables beyond the lists are a broken contract (InternalInvariant).
    private (int Members, int Variables) BeginOutlivesRun()
    {
        if (!this.formingBody.IsBody)
        {
            this.ReadsAtVersion();
        }

        var kept = this.outlivesKept;
        if (kept.Variables > this.outlivesVariables.Count)
        {
            throw new InvalidOperationException("An outlives-cycle run began on kept variables the tables no longer hold (InternalInvariant).");
        }

        if (this.outlivesVariables.Count == kept.Variables && !this.KeptHold())
        {
            for (var m = 0; m < kept.Members; m++)
            {
                this.regionVariables.Remove(this.outlivesMembers[m]);
            }

            this.outlivesMembers.Clear();
            this.outlivesVariables.Clear();
            this.outlivesKept = (0, 0, this.regionVersion);
        }

        return (this.outlivesMembers.Count, this.outlivesVariables.Count);
    }

    // The end of an outlives-cycle run that began at these list counts: a run that began below the kept variables, or on them while they
    // hold, adds its closed variables to them; any other has the keys of the members it added removed and both lists truncated, so the
    // enclosing run's entries stay. O(the run's members).
    private void EndOutlivesRun(int members, int variables)
    {
        var kept = this.outlivesKept;
        if (variables < kept.Variables || (variables == kept.Variables && this.KeptHold()))
        {
            this.outlivesKept = (this.outlivesMembers.Count, this.outlivesVariables.Count, kept.Version);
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

    // Whether `origin` is a local input (BoundOrigin.IsLocalInput) of the local FixDeclaredRegions is fixing.
    private bool DeclaredInput(BoundOrigin origin) => origin.IsLocalInput && this.fixingLocal is { } local && IsWithin(origin.Binder!, local);

    // Whether `origin` is a region a pass is fixing that has no value fixed yet: a `let` region FixDeclaredRegions fixes unvisited or open
    // in the pass, or a member of a variable that is not closed (at a set's close, the set's members). In OutlivesCycles a closed set's
    // members have no value yet but are not waiting: their variable is created fixed (Visit int.MaxValue), so an edge to them marks the
    // visit Bounded; the close then marks its variables waiting (FixDeclaredRegions), and a pass's admission a `var` variable.
    private bool Waiting(BoundOrigin origin)
        => this.regionVariables.TryGetValue(origin, out var entry) && (entry < 0 || !Closed(this.outlivesVariables[entry].Visit));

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

    // Whether `origin`, an atom or a meet's operand, is a waiting region of another variable than `own`, the reader's (LowerEnds' C1: an
    // atom is not compared, and a strongest meet naming one is no candidate; a cycle of outlives relations is one variable), any where `own`
    // is Unvisited, for a variable with a `let` slot (a fellow off its case's cycle is published apart).
    private bool NamesWaiting(BoundOrigin origin, int own)
    {
        for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
        {
            var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin;
            if (!this.InVariable(atom, own) && this.Waiting(atom))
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

    // SPEC 15.3.6 (r2.7): whether reading `origin` has no answer yet, so it stays the region: a deferred atom (DeferredIn), or a local
    // region whose bounds are incomplete (RegionBounded) or whose variable waits in a pass (visited, not closed).
    private bool NoAnswerYet(BoundOrigin origin)
        => this.DeferredIn(origin) is not null || (IsLocalRegion(origin) && (!this.RegionBounded(origin)
            || (this.regionVariables.TryGetValue(origin, out var entry) && entry >= 0 && this.outlivesVariables[entry].Visit >= 0 && !Closed(this.outlivesVariables[entry].Visit))));

    private BoundOrigin RegionValueIn(BoundOrigin origin, Koto? body)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return this.ValueRow(origin, body)?.Value ?? origin;
        }

        var first = 0;
        var read = origin;
        for (; first < origin.Operands.Count; first++)
        {
            read = this.RegionValueIn(origin.Operands[first], body);
            if (!ReferenceEquals(read, origin.Operands[first]))
            {
                break;
            }
        }

        if (first == origin.Operands.Count)
        {
            return origin;
        }

        var resolved = BoundOrigin.Static;
        for (var i = 0; i < first; i++)
        {
            resolved = this.Meet(resolved, origin.Operands[i]);
        }

        resolved = this.Meet(resolved, read);
        for (var i = first + 1; i < origin.Operands.Count; i++)
        {
            resolved = this.Meet(resolved, this.RegionValueIn(origin.Operands[i], body));
        }

        return resolved;
    }

    // The row of `origin` where it is a region of `body` with a published value, which that body reads as the value; null otherwise.
    private LocalRegion? ValueRow(BoundOrigin origin, Koto? body)
        => this.Region(origin) is { Value: not null } region && ReferenceEquals(region.Body, body) ? region : null;

    // What a `let` region's declaration fixes (SPEC 15.3.6: "a `let` local's region has only the candidate its declaration fixes"; 15.4.4),
    // once per binding of it: the region's value (RegionValueAtUse), `value` read through the earlier regions of the same body, also the
    // region's one bound so far (the bounds its declaration recorded on it before are those of the regions it names too, HandBounds); or,
    // where `value` is null (a slot with no candidate, PublishWaiting, ResolveInitializerOrigins) or reaches nothing (Reaches), the region
    // with no value, fixed so (FixedWithNoCandidate), `value` its bound alone. A failed declaration fixes none: its record stands alone. A
    // re-binding publishes the same region again (the same slot) with its value read anew. Published as an inclusion; FixedRegion sets an
    // equality-fixed slot's relation (LocalRegion.Equality). Each call region the value names, itself or a meet's operand, is marked fixed
    // by this declaration (LocalRegion.FixedBy: Declaration, where its call did not fix it), so it is no call region still forming
    // (OriginClasses' FormingCallRegion, read once no body is being bound).
    private LocalRegion PublishRegionValue(BoundOrigin region, BoundOrigin? value, Koto evidence)
    {
        var record = this.WrittenRegion(region);
        record.Body = BodyOwner(region.Binder!);
        (record.Value, record.Equality, record.Merged) = (null, false, false);
        record.FixedBy = this.RecordedFailure(region.Binder!) == BindingFailure.None ? RegionFixing.Declaration : RegionFixing.None;
        if (value is null)
        {
            return record;
        }

        var read = this.RegionValueIn(value, record.Body);
        if (this.Reaches(region, read))
        {
            record.Value = read;
            this.regionValues++;
            for (var i = 0; i < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); i++)
            {
                var atom = read.Kind == OriginKind.Intersection ? read.Operands[i] : read;
                if (IsCallRegion(atom) && this.WrittenRegion(atom) is { FixedBy: RegionFixing.None } row)
                {
                    row.FixedBy = RegionFixing.Declaration; // a region fixed at its call stays so
                }
            }

            this.HandBounds(region, record, read);
        }

        this.RecordRegionBound(read, region, evidence, 0, this.formingBody);
        return record;
    }

    // SPEC 15.3.6 ("Each variable's other bounds are then checked against its candidate"), 15.6.5 (the owner's O-725 (a)): from its
    // publication on, `region`'s own body reads `value` in its place, so a relation recorded on it before is one on the regions of the body
    // that `value` names, and is recorded there too: each Origin it outlives, one that `value` outlives (RecordRegionTarget), and, where
    // `value` is one region, each Origin that outlives it, one that outlives that region. Must not: leave a bound on `region` alone, where no
    // walk from another region reaches it (BoundAtoms, LowerEnds and LowerReach read a published value).
    private void HandBounds(BoundOrigin region, LocalRegion record, BoundOrigin value)
    {
        for (var i = 0; i < record.Targets.Count + (record.MeetTargets?.Count ?? 0); i++)
        {
            var target = i < record.Targets.Count ? record.Targets[i] : record.MeetTargets![i - record.Targets.Count];
            if (!ReferenceEquals(target.Origin, value))
            {
                this.RecordRegionTarget(value, target.Origin, target.Condition, this.formingBody);
            }
        }

        if (FollowedIn(value, this.formingBody) && !this.FixedAtCall(value))
        {
            foreach (var bound in record.Parents)
            {
                this.RecordRegionBound(bound.Origin, value, bound.Evidence, bound.Condition, this.formingBody);
            }
        }
    }

    // SPEC 15.3.6 ("followed through other variables to fixed or finite Origins and `static`; if none is reached, the variable has no
    // candidate"), 15.4.4: whether `value`, the bounds of `region` as its declaration reads them, reaches an Origin. A call's open region,
    // whose bounds are its call's, complete before the declaration publishes (R7-M170, R7-M278), an Origin the initializer omitted and a
    // region of the same declaration not fixed yet are followed through the Origins recorded to outlive them, and one that a waiting input
    // bounds from below (its Row, LowerBoundRows) through those; any other atom is reached: an Origin fixed in the body, a Borrow's,
    // another region of the body (a `let` one with no candidate counts as reached; a `var` one's bounds are its body's to complete, PLAN
    // G1526 P2b), one written before the declaration, so an earlier local's (a Pattern binding or a `for` slot takes its Subject's call
    // region unchanged, BindingTypeOf), and so is the value of a region published already, whose own declaration followed it, so a chain of
    // `let` locals is followed once. Nearest first, each atom once, counted (CandidateSteps).
    private bool Reaches(BoundOrigin region, BoundOrigin value)
    {
        var work = this.regionWork;
        work.Clear();
        this.regionVisited.Clear();
        this.regionVisited.Add(region);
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
            var waits = SlotRegion(origin) && ReferenceEquals(origin.Binder, region.Binder) && row is { FixedBy: RegionFixing.None };
            if (!FollowedIn(origin, region.Body) || (RegionVariable(origin) && !waits) || origin.Binder!.Span.Start < region.Binder!.Span.Start)
            {
                return true;
            }

            this.OriginProofMetrics?.CandidateStep();
            for (var i = 0; row is not null && i < row.Targets.Count; i++)
            {
                if (SlotRegion(row.Targets[i].Origin) && ReferenceEquals(this.Region(row.Targets[i].Origin)?.Value, origin))
                {
                    return true;
                }
            }

            for (var i = 0; row is not null && i < row.Parents.Count; i++)
            {
                work.Add(this.ResolveReceiver(this.CompletedOrigin(row.Parents[i].Origin)));
            }

            for (var i = 0; row is not null && row.Row.At(ulong.MaxValue) == OriginVariance.Contravariant && i < row.Targets.Count; i++)
            {
                work.Add(this.ResolveReceiver(this.CompletedOrigin(row.Targets[i].Origin)));
            }
        }

        return false;
    }

    // SPEC 15.3.6, 15.4.4, 15.6.5: the region at `slot` of `owner`'s Type (LocalRegionSlot, at `row`) whose value its declaration fixes,
    // `value` published as that value (PublishRegionValue): a `let` local's slot (LocalBorrowType, InferLocalOrigins) and the layer a
    // `let` Pattern binding's or for slot's reach adds (BindingTypeOf, PLAN G922), and a Subject borrowed in place (SubjectRegion, PLAN
    // G922 tws). The one mint and publish of such a region.
    private BoundOrigin ValuedRegion(Koto owner, int slot, RegionRow row, BoundOrigin value, Koto evidence)
    {
        var region = this.LocalRegionSlot(owner, slot, row);
        this.PublishRegionValue(region, value, evidence);
        return region;
    }

    // SPEC 15.4.4, 15.3.6 (R7-O2 A4-L): `local`'s declaration fixes its regions once its last bound is recorded (BindVariableCore: after
    // its fit and its Type's well-formedness). (a) Each of its clauses but an equality (whose slot FixedRegion fixed) is recorded as a
    // region bound, `let` or `var` alike: the clause's row (LocalClauseRow) stamped as AddObligation stamps it, with no obligation
    // (FormLocalClause forms the row after the body). (b) A `let` local's regions that have no value, the slots its written Type omits (InferLocalOrigins), are
    // published with their candidates (VarCandidate), complete at the declaration (15.4.4), or fixed with none (FixedWithNoCandidate;
    // DECISIONS R4-M112, R7-M305). (c) Its waiting regions' outlives cycles are read first (OutlivesCycles from each in turn; its
    // variables then wait).
    // Waiting variables whose candidates read each other, a reading cycle (a strongly connected set over the bounds VarCandidate reads;
    // FixWaiting), are each their own variable, a bound that is another member staying that variable and no proven lower bound (the
    // owner's O-544 (b)) and not compared among the other lower bounds (O-643 (A)); the sets close sinks first and each set's candidates
    // are read before any is published, so a value names no region with a value (the invariant above) and the result is the same in
    // every slot order. It is not reentrant: ReadThrough and Waiting read the per-declaration table (regionVariables) that this call
    // fills and, at its end, removes (EndOutlivesRun), so no call may start while another declaration's fix runs.
    private void FixDeclaredRegions(VariableKoto local)
    {
        if (this.originDeclarations.GetValueOrDefault(local) is not { } declaration)
        {
            return;
        }

        foreach (var relation in declaration.Relations)
        {
            if (!relation.Equality)
            {
                this.RecordLocalRegionBound(this.Stamped(this.LocalClauseRow(declaration, relation)));
            }
        }

        if (IsMutableDeclaration(local))
        {
            return;
        }

        var (table, (members, variables), body) = (this.regionVariables, this.BeginOutlivesRun(), BodyOwner(local));
        var (pass, visits, candidates) = (this.waitingPass, this.waitingVisits, this.waitingCandidates.Count);
        this.fixingLocal = local;
        try
        {
            foreach (var (_, region) in declaration.SubstitutionPairs)
            {
                if (SlotRegion(region) && ReferenceEquals(region.Binder, local) && this.Region(region) is { Value: null })
                {
                    table.TryAdd(region, Unvisited);
                }
            }

            foreach (var (_, region) in declaration.SubstitutionPairs)
            {
                if (table.GetValueOrDefault(region) == Unvisited)
                {
                    this.OutlivesCycles(region, body);
                }
            }

            // The variables created from `variables` on hold this declaration's waiting `let` regions and its local inputs alone
            // (ReadThrough), as the fix is not reentrant. Each with a `let` slot now waits for FixWaiting.
            for (var v = variables; v < this.outlivesVariables.Count; v++)
            {
                this.outlivesVariables[v] = this.LetVariable(v) ? this.outlivesVariables[v] with { Visit = -1 } : this.outlivesVariables[v];
            }

            this.waitingPass = (null, null, true, null);
            foreach (var (_, region) in declaration.SubstitutionPairs)
            {
                if (table.TryGetValue(region, out var variable) && this.outlivesVariables[variable].Visit < 0)
                {
                    this.FixWaiting(variable, body);
                }
            }
        }
        finally
        {
            this.fixingLocal = null;
            this.waitingCandidates.RemoveRange(candidates, this.waitingCandidates.Count - candidates);
            (this.waitingPass, this.waitingVisits) = (pass, visits);
            this.EndOutlivesRun(members, variables);
        }
    }

    // One waiting variable's visit in a reading-cycle pass (FixDeclaredRegions' `let` pass, RegionValue's `var` pass; Tarjan's strongly
    // connected sets over the variables, the reading cycles) for the pass's request (waitingPass): the variable is the root of a set of
    // its own until a bound reaches below it. The visit follows the bounds VarCandidate reads (SPEC 15.3.6) in some case of the request, for
    // every member: the upper bounds where the variable may read them (OutlivesVariable.Uppers), those present at the request's least case
    // where it reads no other, every one where its direction may change above; and every lower bound where it may read them (Lowers;
    // LowerEnds reads each Target in some case of any request). So a set's edges hold its members' reads, and a case request's edges are
    // among the case-free pass's. The root closes the set: each member's candidate (VarCandidate, each case variable read once) is read
    // while every variable of the set is still waiting, so no member is read through another variable's candidate and no slot order enters
    // (C1, LowerEnds); a `var` variable's lower readings whose own-member reading never leaves it have none (C2, CutIntraCycles); a `let`
    // member's candidate becomes the value its declaration fixes (LetCandidate), before any is published; and each variable is then
    // published (PublishWaiting) with the set's mark, its root's first member where the set is cyclic. Returns the variable's low link.
    private int FixWaiting(int variable, Koto? body)
    {
        var (set, run, request) = (this.waitingSet, this.outlivesVariables[variable], this.waitingPass.Request);
        var (own, start, borrows) = (this.waitingVisits++, set.Count, run.Lowers ? ulong.MaxValue : ~(request ?? 0)); // `borrows`: the upper bounds read
        this.outlivesVariables[variable] = run with { Visit = own };
        set.Add(variable);
        var low = own;
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            var record = this.Region(this.outlivesMembers[m])!;
            for (var i = 0; run.Uppers && i < record.Parents.Count; i++)
            {
                low = RegionEntry.PresentIn(record.Parents[i].Condition, borrows) ? this.VisitWaiting(record.Parents[i].Origin, body, low) : low;
            }

            for (var i = 0; run.Lowers && i < record.Targets.Count; i++)
            {
                low = this.VisitWaiting(record.Targets[i].Origin, body, low);
            }
        }

        if (low != own)
        {
            return low;
        }

        while (this.waitingCandidates.Count < this.outlivesMembers.Count)
        {
            this.waitingCandidates.Add(default);
        }

        var cyclic = set.Count - start > 1;
        var sets = this.caseSets.Count;
        this.waitingStart = start;
        this.ClearCycleWalk(); // Limited's partition is this close's (above)
        for (var k = start; k < set.Count; k++)
        {
            var each = this.outlivesVariables[set[k]];
            for (var m = each.Start; m < each.Start + each.Count; m++)
            {
                var member = this.outlivesMembers[m];
                this.waitingCandidates[m] = this.VarCandidate(member, set[k], body, ~(request ?? this.EveryCase(member, set[k], body)));
            }

            var names = request is null && this.NamesFellow(set[k], body);
            for (var m = each.Start; names && m < each.Start + each.Count; m++)
            {
                var (member, owners) = (this.outlivesMembers[m], ~this.PairBinderMask(this.outlivesMembers[m].Binder!));
                if (VarRegion(member) && !this.waitingCandidates[m].Lowers && !this.CaseLowers(this.CaseSet(member, set[k], body, owners), set[k], body))
                {
                    var meet = this.EveryEntry(member, set[k], body, owners);
                    this.waitingCandidates[m] = (meet, meet, LimitedCases.None, false);
                }
            }

            cyclic |= this.CutIntraCycles(set[k]);
            for (var m = each.Start; this.waitingPass.Stores && m < each.Start + each.Count; m++)
            {
                if (!VarRegion(this.outlivesMembers[m]))
                {
                    this.waitingCandidates[m] = this.waitingCandidates[m] with { Value = this.LetCandidate(this.outlivesMembers[m], set[k], body, this.waitingCandidates[m]) };
                }
            }
        }

        this.ClearCycleWalk();
        this.EndCaseSets(sets); // before a value is published
        for (var k = start; k < set.Count; k++)
        {
            this.PublishWaiting(set[k], cyclic ? this.outlivesMembers[run.Start] : null);
        }

        set.RemoveRange(start, set.Count - start);
        return own;
    }

    // C2 (SPEC 15.3.6, chapter 15 :445: a cycle of outlives relations is one variable, its bounds followed to fixed or finite Origins) at
    // the close of a `var` variable with two or more members, one of them reading its lower bounds: such a member with no value, or whose
    // value's own-member atoms are not all exits, has no value (one reading its upper bounds keeps its meet, which names a fellow with no
    // value as that region, CaseValue); an exit is a member with a value whose own-member atoms are all exits. One
    // walk, each member's state in waitingExits (its outlivesMembers index while unknown, -1 open or no exit, -2 an exit), so it is linear
    // in the members and their values' atoms. Returns whether it ran (the set's mark).
    private bool CutIntraCycles(int variable)
    {
        var (run, lowers) = (this.outlivesVariables[variable], false);
        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            lowers |= this.waitingCandidates[m].Lowers;
        }

        if (run.Count < 2 || !lowers || this.LetVariable(variable))
        {
            return false;
        }

        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            this.waitingExits[this.outlivesMembers[m]] = m;
        }

        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            this.waitingCandidates[m] = this.Exit(this.outlivesMembers[m]) || !this.waitingCandidates[m].Lowers ? this.waitingCandidates[m] : (null, null, LimitedCases.None, true);
        }

        this.waitingExits.Clear();
        return true;
    }

    // C2's walk from `member` (CutIntraCycles): whether it is an exit.
    private bool Exit(BoundOrigin member)
    {
        var state = this.waitingExits[member];
        if (state < 0)
        {
            return state == -2;
        }

        this.waitingExits[member] = -1;
        var value = this.waitingCandidates[state].Value;
        var exit = value is not null;
        for (var k = 0; exit && k < (value!.Kind == OriginKind.Intersection ? value.Operands.Count : 1); k++)
        {
            var atom = value.Kind == OriginKind.Intersection ? value.Operands[k] : value;
            exit = !this.waitingExits.ContainsKey(atom) || this.Exit(atom);
        }

        this.waitingExits[member] = exit ? -2 : -1;
        return exit;
    }

    // A closing set's variable (FixWaiting), closed: fixed where the pass stores (waitingPass), otherwise ClosedInPass until RegionValue's
    // end resets it (waitingClosed). A `var` member's candidate (waitingCandidates at its index) is stored raw for the graph version with
    // the set's `mark` (LocalRegion.SolutionSet), so no publication order reads it; a local input joined with a `let` slot (DeclaredInput)
    // stores none, as its bounds are not complete. A `let` member is published with the value its declaration fixes (LetCandidate) once each
    // region that value names is, at any depth, so that its value reads theirs through (PublishRegionValue) and names no region with a value.
    // A region named is of another variable of the set, or of one closed already, a candidate's waiting atoms being bounds the visit
    // followed, or a fellow off the member's cycle in the case its value was read at (CaseValue). Two fellows whose values name each other,
    // each read in a case where the other's bound is absent, have no one value: the located limit (RegionLimit). With no value the member
    // is fixed with none, unless the request has a limited case, whose bound may give one (LimitedCases). Every set's values are read
    // before any of its members is published, so this order changes none.
    private void PublishWaiting(int variable, BoundOrigin? mark)
    {
        var (run, stores, close) = (this.outlivesVariables[variable], this.waitingPass.Stores, this.LetVariable(variable));
        if (Closed(run.Visit))
        {
            return;
        }

        this.outlivesVariables[variable] = run with { Visit = stores ? int.MaxValue : ClosedInPass };
        if (!stores)
        {
            this.waitingClosed.Add(variable);
            return;
        }

        for (var m = run.Start; m < run.Start + run.Count; m++)
        {
            for (var k = 0; this.waitingCandidates[m].Value is { } candidate && k < (candidate.Kind == OriginKind.Intersection ? candidate.Operands.Count : 1); k++)
            {
                if (this.regionVariables.TryGetValue(candidate.Kind == OriginKind.Intersection ? candidate.Operands[k] : candidate, out var named) && named >= 0)
                {
                    this.PublishWaiting(named, mark);
                }
            }

            if (!close)
            {
                var record = this.Region(this.outlivesMembers[m])!;
                (record.Solution, record.SolutionVersion, record.SolutionSet) = (this.waitingCandidates[m].Value, this.regionVersion, mark);
            }
        }

        for (var m = run.Start; close && m < run.Start + run.Count; m++)
        {
            this.waitingExits[this.outlivesMembers[m]] = m; // its index, complemented while its fellows are published first, removed then
        }

        for (var m = run.Start; close && m < run.Start + run.Count; m++)
        {
            _ = Publish(this.outlivesMembers[m]);
        }

        // Publishes `member` after the fellows its value names; false while its own publication waits for them.
        bool Publish(BoundOrigin member)
        {
            if (!this.waitingExits.TryGetValue(member, out var at))
            {
                return true;
            }

            if (at < 0)
            {
                return false;
            }

            this.waitingExits[member] = ~at;
            var (value, _, limited, _) = this.waitingCandidates[at];
            for (var k = 0; value is not null && k < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); k++)
            {
                value = Publish(value.Kind == OriginKind.Intersection ? value.Operands[k] : value) ? value : this.RegionLimit(member);
            }

            this.waitingExits.Remove(member);
            if (!VarRegion(member) && (value is not null || limited == LimitedCases.None))
            {
                this.PublishRegionValue(member, value, member.Binder!);
            }

            return true;
        }
    }

    // SPEC 15.4.4, 15.3.6, 15.6.5 (PLAN G1584 P1, removed by P2, a per-case `let` value): the one value the declaration of `member`, a `let`
    // slot of `variable`, fixes, from its case-free request's `candidate`, or null with none. Where the variable is equal to a `var` region
    // with no borrow, so in every case (VarEqual): that region, which is one variable with it and takes its positions. Where the variable
    // reads its lower bounds in the case with no borrow: the request's two ends where they are one Origin and no case is limited
    // (LimitedCases), else the located limit (RegionLimit). Where it reads its upper bounds there: LetValue.
    private BoundOrigin? LetCandidate(BoundOrigin member, int variable, Koto? body, (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Lowers) candidate)
    {
        var owners = ~this.PairBinderMask(member.Binder!); // the borrows of the case with every pair binder an owner
        if (this.VarEqual(this.CaseSet(member, variable, body, owners), body) is { } equal)
        {
            this.JoinRow(equal, this.Region(member)!.Row);
            return equal;
        }

        if (owners != ulong.MaxValue && !this.CaseLowers(this.CaseSet(member, variable, body, owners), variable, body))
        {
            return this.LetValue(member, variable, body, candidate.Value);
        }

        if (candidate.Value is null)
        {
            return owners != ulong.MaxValue && candidate.Limited == LimitedCases.None && this.VarCandidate(member, variable, body, ulong.MaxValue).Value is not null
                ? this.ValuedInSomeCase(member) : null;
        }

        return ReferenceEquals(candidate.Value, candidate.Every) && candidate.Limited == LimitedCases.None ? candidate.Value : this.RegionLimit(member);
    }

    // What a `let` slot with a value in some cases alone is fixed with (SPEC 15.4.4, 15.3.6): no candidate where its own positions are the
    // same in every case, so that each reader takes the region itself, whose recorded bounds carry each relation on it; the located limit
    // where they vary, as the cases then ask different values of it.
    private BoundOrigin? ValuedInSomeCase(BoundOrigin member)
        => this.Region(member)!.Row is var row && row.At(~this.PairBinderMask(member.Binder!)) == row.At(ulong.MaxValue) ? null : this.RegionLimit(member);

    // SPEC 15.4.4, 8.15.2, 15.6.5 (PLAN G1584 P1, G1801 (7); DECISIONS R7-M290): the value LetCandidate gives a `let` member, `region`,
    // of `variable`, which reads its upper bounds with no borrow, from `candidate`, its value in the case with every borrow, which meets
    // every entry: the region's value only in the case with every borrow. The region's cases start at `common`, the Conditions all its
    // entries share within its slot's own cases (SlotCases), where its value is the meet of its entries present (CaseValue), if
    // any is: its entries are read at the case with every pair binder an owner (UpperEntries), whose Conditions are exact in every case of
    // the slot (RS-F1a), so `common`, the value and the proof read one membership. That is its value in every case where each other entry
    // is proven, in the case it appears in, to outlive it (AbsentAbove, the proof OneValueAbove makes), and it is published (i7-wf-inv-v:
    // `a`, where the candidate `(a and o)` is shorter where s is owner); where one is not, no one Origin is its value in every case (i7-wf:
    // `a` where s is owner, `(a and o)` where s is ref): the located limit (RegionLimit). With no entry at `common` (every entry
    // conditional, or a slot existing in a case below every entry's Condition: q3c-i's y.s, in every case, with its one entry only where s
    // is ref) the region has no value in its own cases' first and one in others (ValuedInSomeCase). Where the value exists, a comparison
    // over an unresolved Origin (Unresolved: a region, as a `var` region of the body is read here, R7-O2 A4-L) keeps the candidate, as
    // PositionValue keeps dev's reading (no program; PLAN G1584's P2 removes it).
    private BoundOrigin? LetValue(BoundOrigin region, int variable, Koto? body, BoundOrigin? candidate)
    {
        var owners = ~this.PairBinderMask(region.Binder!);
        var (atoms, start, common) = (this.valueAtoms, this.valueAtoms.Count, ulong.MaxValue);
        try
        {
            this.UpperEntries(region, variable, body, owners, atoms);
            for (var i = start; i < atoms.Count; i++)
            {
                common &= atoms[i].Condition;
            }

            if (atoms.Count == start)
            {
                return candidate is null ? null : this.ValuedInSomeCase(region);
            }

            // The slot's own cases bound `common` where the entries share a Condition above 0 (SlotCases; 0 is the least already).
            common &= common == 0 ? ulong.MaxValue : this.SlotCases(region);
            for (var i = start; i < atoms.Count; i++)
            {
                atoms[i] = new(this.ResolveReceiver(this.CompletedOrigin(atoms[i].Origin)), atoms[i].Condition);
            }

            var value = this.CaseValue(this.CaseSet(region, variable, body, owners | common), variable, body);
            return value is null ? this.ValuedInSomeCase(region)
                : this.AbsentAbove(atoms, start, common, this.ResolveReceiver(this.CompletedOrigin(value)), region.Binder!) switch
                {
                    true => value,
                    false => this.RegionLimit(region),
                    null => candidate,
                };
        }
        finally
        {
            atoms.RemoveRange(start, atoms.Count - start);
        }
    }

    // SPEC 8.1.1, 15.3.6, 8.15.2 (DECISIONS R7-M290; PLAN G1882): the Condition shared by every case `member`, a waiting `let` region of
    // the local FixDeclaredRegions fixes, exists in: its weakest cases in the local's written Type (OccurrenceOf, WeakestCases, as
    // PositionValue reads a published slot's), which InferLocalOrigins rewrote to name the local's regions before the fix (FixedRegion
    // reads a slot's row there too). 0 where an occurrence exists in every case or the weakest cases name two binders, the binder's bit
    // where they name one, and every case (MaxValue) where no occurrence exists in any case (a slot the Type no longer reaches, DECISIONS
    // R4-M112 (c)), so its entries alone give `common`. One walk of the Type, read only where LetValue's entries share a Condition above 0.
    private ulong SlotCases(BoundOrigin member)
    {
        var type = HirTables.TypeOf(((VariableKoto)member.Binder!).TypeKoto!)!;
        var (bits, zero) = this.WeakestCases(this.OccurrenceOf(type, member, null, this).Every.Pairs, this.formingBody);
        return zero || (bits & (bits - 1)) != 0 ? 0 : bits == 0 ? ulong.MaxValue : bits;
    }

    // SPEC 23.1, 15.3.6 (PLAN G1584 P1; DECISIONS R4-M118, R7-M251): a region published at one Origin where none is exact in every case (a
    // `let` region whose case-free ends differ, PublishWaiting; a Closure's published slot whose values provably differ, ResolveAt, or
    // whose place has no single Origin for its groups, LocalRegions.Types' At, DECISIONS R7-M276):
    // the located Unsupported_Kd at its binder (a local's or a parameter's declaration, or the call forming an open region), recorded once
    // (Fail keeps a node's first failure), and the region's Unbound image, which rests on that failure (UnboundCause), so a published
    // position over it is the image (ClosureResults' PublishedOrigin; R7-M277) and no relation read through it is reported beside it,
    // except where a source the Closure's body formed was left out at that position: the position is then the Closure's call result
    // atom, the left-out source's judged end, whose relation to the image is read through it (PLAN G1920).
    // A region limited in a case (LimitedCases) takes the limit from the Binding judgment that reads that case (P1's PublishWaiting; RS-F1b:
    // Owned, PositionValue's equality and SolvedStatic), never from the pass that computes the case (FixWaiting, LowerEnds, CarriedRegions, a
    // D1 read). Binding's records are collected (CountStates) and published before A5 runs (Compilation.Check), so a Fail called from A5 is
    // never reported while its image changes the answer: the oracle must not call it (RS-F1b, M's ruling 3); it publishes the regions
    // (UniversalRelations.Limits) and A5 records its own located row at the binder (MirOrigins.Derives).
    // The after-pass rule, decided here once for every reader (RS-F1b, M's ruling 12; RefuseProof's): it records while the pass produces
    // its failures (producing); a query after the pass (a lint, MIR, emission, the editor) fails no node (Binding.Check), so the image
    // rests as UnboundCause reads it: on the first failed part of the binder's Origin declaration where it has one, else on the binder's
    // record where the pass made one, else on nothing, and a judgment reading an image that rests on nothing answers Unknown, as without
    // the analysis (StaticOrigin's and SolvedStatic's readers read it through RestingPart).
    private BoundOrigin RegionLimit(BoundOrigin region)
    {
        if (this.producing)
        {
            this.Fail(region.Binder!, BindingFailure.Unsupported);
        }

        return this.OriginAtom(region.Binder!, OriginKind.Unbound, region.Slot);
    }

    // RS-F1b-0 (PLAN G1904, Q3r; SPEC 15.3.6, 8.15.2): the limited cases of a lower row's request, LowerEnds' fact beside its two ends,
    // passed on unchanged by RegionValue and CandidateEntries. A case is limited where a present lower bound waits in the reader's
    // reading-cycle set (FixWaiting) off the reader's reading cycle there: SPEC reads that bound in turn, and the pass cannot. The fact
    // changes no value; a judgment whose answer reads a limited case takes the located limit (RegionLimit). At: the request's own case,
    // so some case; Above: only a case above it. A reader at one case reads At, one over the request's cases either. RS-4b removes it.
    internal enum LimitedCases : byte
    {
        None,
        Above,
        At,
    }

    // FixWaiting's visit of one recorded bound, read as VarCandidate reads it (its receivers resolved, a `let` region of `body` as its
    // value, a meet as its operands): an atom the pass admits (Admits) waits, its outlives cycle read first (OutlivesCycles, whose stack
    // is empty between visits); each waiting variable whose member it names is visited, or, on the stack, lowers `low` to its visit (a
    // closed one's, int.MaxValue or ClosedInPass, is above every visit; its own variable's its own). Returns the low link.
    private int VisitWaiting(BoundOrigin bound, Koto? body, int low)
    {
        var read = this.RegionValueIn(this.ResolveReceiver(this.CompletedOrigin(bound)), body);
        for (var k = 0; k < (read.Kind == OriginKind.Intersection ? read.Operands.Count : 1); k++)
        {
            var atom = read.Kind == OriginKind.Intersection ? read.Operands[k] : read;
            if (this.Admits(atom, body))
            {
                this.OutlivesCycles(atom, body);
                var admitted = this.regionVariables[atom];
                this.outlivesVariables[admitted] = this.outlivesVariables[admitted] with { Visit = -1 };
            }

            if (this.regionVariables.TryGetValue(atom, out var variable))
            {
                var visit = this.outlivesVariables[variable].Visit;
                low = Math.Min(low, visit < 0 ? this.FixWaiting(variable, body) : visit);
            }
        }

        return low;
    }

    // The running pass's admission of `atom` (VisitWaiting): a `var` region of `body` with an answer (RegionBounded; in a close none, a local
    // input of its own declaration included) whose variable is neither open nor closed in the pass, with no value stored for the graph
    // version for the case-free request, and for a case request with the root's current mark (SolutionSet; none where the root has none: by
    // reach).
    private bool Admits(BoundOrigin atom, Koto? body)
    {
        if (!this.OwnVarRegion(atom, body) || !this.RegionBounded(atom) || this.Region(atom) is not { } record
            || (this.regionVariables.TryGetValue(atom, out var entry) && this.outlivesVariables[entry].Visit != int.MaxValue))
        {
            return false;
        }

        var current = record.SolutionVersion == this.regionVersion;
        return this.waitingPass.Request is null ? !current : ReferenceEquals(current ? record.SolutionSet : null, this.waitingPass.Mark);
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
    // reads current in every later pass (FrozenRegion, never the "never computed" -1).
    private void FreezeLocalRegions()
    {
        foreach (var region in this.localRegions.Values)
        {
            if (region.Version == this.regionVersion)
            {
                region.Version = FrozenRegion;
                (region.Solution, region.SolutionVersion, region.SolutionSet) = (null, FrozenRegion, null); // RegionValue computes a frozen row's value per read.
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
            region.Sources.Clear();
            region.Row = default;
            region.Version = -1;
            (region.Value, region.Equality, region.Merged, region.FixedBy) = (null, false, false, RegionFixing.None);
            region.Body = null;
            (region.Solved, region.Opened) = (null, false);
            (region.Solution, region.SolutionVersion, region.SolutionSet) = (null, -1, null);
        }

        this.regionValues = 0;
        this.pathSlots?.Clear();
        this.regionWork.Clear();
        this.regionVisited.Clear();
        this.regionVariables.Clear();
        this.outlivesMembers.Clear();
        this.outlivesVariables.Clear();
        this.outlivesStack.Clear();
        this.outlivesKept = (0, 0, -1);
        this.caseMembers.Clear();
        this.caseSets.Clear();
    }

    // The one find of a target Origin's row (PassPart.Find): the library layer's part first, then the running pass's; null when no
    // bound or slot was recorded on it.
    private LocalRegion? Region(BoundOrigin origin)
    {
        _ = PassPart.Find(PassPart.Parts(this.Library.Layer.Part.Regions, this.localRegions), origin, out var region);
        return region;
    }

    // SPEC 15.3.6: whether a bound is recorded on `origin`'s row (LocalRegion.Parents, whose one writer is RecordRegionBound). The one
    // read of that fact: HasRegionBounds and CallRegionComplete (Binding.OpenOrigins) at a use read it.
    private bool HasRecordedBound(BoundOrigin origin) => this.Region(origin) is { Parents.Count: not 0 };

    // R7-M256 (amended; SPEC 15.3.6, 15.4.4, 8.15.2; PLAN G1862): whether `origin` is a call's region fixed at its call (LocalRegion.FixedBy,
    // Call, which only RecordOpening and FixCallRegions write; FixCallRegions holds the key test): in each Semantics case its value is
    // the meet of its call's bounds present there (RegionValue: SourcesValue), and its own body reads it as that value (ClassifyAtom: a
    // fixed Origin where the value is one).
    private bool FixedAtCall(BoundOrigin origin) => this.Region(origin) is { FixedBy: RegionFixing.Call };

    // SPEC 15.3.6, 15.4.4: whether `origin` is a `let` region whose declaration reaches nothing (PublishRegionValue): it has no candidate,
    // and no later bound gives it one, so its own body reads the region itself, which counts as reached, and any other body a fixed Origin
    // with no premise (15.6.5). A failed declaration fixes none.
    private bool FixedWithNoCandidate(BoundOrigin origin) => SlotRegion(origin) && this.Region(origin) is { FixedBy: RegionFixing.Declaration, Value: null };

    // SPEC 15.8.2 ("outlived by every source of the returned values"): whether a region of a Closure's body reads, at a position the Closure
    // publishes, as the meet of its sources, all that its values may hold: a call's open region, and a `let` region with no candidate.
    private bool ReadsSources(BoundOrigin origin) => !RegionVariable(origin) || this.FixedWithNoCandidate(origin);

    // SPEC 15.3.6: whether `region`, a region of the body met while following the bounds of `from`, a call's open region, ends that
    // following: a `let` region with no candidate counts as reached, whatever bound a later use records on it, so it is a source of `from`
    // and the call's value names it (a `var` b = wait(.Some(t))). What such a source holds is read through its own sources (RegionContains,
    // JudgeLocalRegion, ValueAt, Retention's AddRegionMeet).
    private bool ReachedRegion(BoundOrigin region, BoundOrigin from)
        => from.IsOpenStandIn && !EnclosingAtom(region, from.Body) && this.FixedWithNoCandidate(region);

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
        }
    }

    // SPEC 15.3.4, 15.3.5 (PLAN G1756 B): the row of each local input `type` names (BoundOrigin.IsLocalInput: a body inference variable
    // of a local's initialized Type or of an anonymous function's parameter), written where its declaration binds that Type, in every pass
    // that binds it (ResetLocalRegions empties the rows), before any bound or reader meets the region: its positions in `type`
    // (RowOf; a set names an omitted slot again, also at a pair layer's outer slot and in another parameter, SPEC 15.3.4) at `position`,
    // the Type's own position in its declaration (a local's Type covariant, an anonymous function's parameter contravariant). Each
    // distinct part once (DECISIONS BU-19).
    private void LocalInputRows(BoundType type, OriginVariance position)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.LocalInputRows(type, type, position, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private void LocalInputRows(BoundType declared, BoundType type, OriginVariance position, uint query)
    {
        if (!type.CarriesAnyOrigin)
        {
            return;
        }

        var parts = this.PartsOf(type);
        for (var i = -1; i < parts.Origins.Count; i++)
        {
            if ((i < 0 ? type.Origin : parts.Origins[i]) is { IsLocalInput: true } input)
            {
                var row = this.RowOf(declared, input);
                this.JoinRow(input, position == OriginVariance.Contravariant ? new(row.Contravariant, row.Covariant) : row);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.FirstVisit(parts.Types[i], query))
            {
                this.LocalInputRows(declared, parts.Types[i], position, query);
            }
        }
    }

    private void RecordLocalRegionBound(in BindingObligation obligation)
    {
        if (obligation is not { Kind: BindingObligationKind.OriginOutlives, Longer: { } longer, Shorter: { } shorter })
        {
            return;
        }

        var evidence = obligation.Use;
        var body = obligation.Body;
        var condition = this.BodyCaseMask(obligation.Condition, evidence, body);
        longer = this.SuppliedAtUse(longer, obligation);
        shorter = this.SuppliedAtUse(shorter, obligation);
        Add(longer, shorter);
        if (obligation.Equality)
        {
            Add(shorter, longer);
        }

        void Add(BoundOrigin source, BoundOrigin target)
        {
            if (ReferenceEquals(source, target))
            {
                return;
            }

            if (BoundableIn(target, body) && !this.FixedAtCall(target))
            {
                this.RecordRegionBound(source, target, evidence, condition, body);
            }
            else
            {
                this.RecordRegionTarget(source, target, condition, body); // A region fixed at its call is judged there, as a fixed Origin is.
            }
        }
    }

    // Also publishes solved initializer aliases: call plans keep their original atoms, while every stored value must
    // reach the same checked source through them. An alias contributes no independent finite Loan anchor. `body` is the body the
    // relation is formed in (RecordRegionTarget).
    private void RecordRegionBound(BoundOrigin source, BoundOrigin target, Koto evidence, ulong condition, ExecutableBody body)
    {
        if (ReferenceEquals(source, target))
        {
            return;
        }

        var region = this.WrittenRegion(target);
        if (MergeEntry(region, region.Parents, new(source, evidence, condition)))
        {
            this.regionVersion++;
        }

        this.RecordRegionTarget(source, target, condition, body);

        // J2: a bound of a waited variable's own solution `(E and region)` bounds its region too (RecordOpening).
        if (region.Solved is { } solved && !this.FixedAtCall(solved) && BoundsSolved(source, target, solved))
        {
            this.RecordRegionBound(source, solved, evidence, condition, body);
        }
    }

    // SPEC 15.3.6, 15.6.5: a local region at the longer end of a bound recorded in `body` has its shorter end as a lower bound
    // (LocalRegion.Targets), a fixed Origin included, which no region row bounds, under the bound's Condition (R1's merge), only where
    // `body` may bound it (BoundableIn, as the upper end): a relation of a nested body over an enclosing region, fixed there, is judged,
    // never a bound. A meet at the longer end is recorded on each such operand (MeetTargets: `(a and b) outlives c` exactly when each operand
    // does). A region variable's own Targets move the graph's version, as its value reads them (LowerEnds); every other entry is read only
    // for an upper end (LowerReach), which nothing keeps under the version (a case request's, never memoized).
    private void RecordRegionTarget(BoundOrigin source, BoundOrigin target, ulong condition, ExecutableBody body)
    {
        var meet = source.Kind == OriginKind.Intersection;
        for (var i = 0; i < (meet ? source.Operands.Count : 1); i++)
        {
            var longer = meet ? source.Operands[i] : source;
            if (FollowedIn(longer, body) && this.WrittenRegion(longer) is var region
                && MergeEntry(region, meet ? region.MeetTargets ??= new() : region.Targets, new(target, condition)) && !meet && RegionVariable(longer))
            {
                this.regionVersion++;
            }
        }
    }

    // J2 (SPEC 15.3.6, 15.2.2; the owner's O-358 (a), O-362 (a); PLAN G936): the record of a region the selected call's late solve
    // opened beside the evidence candidate `bound` (OriginInference.Opened). The region lies within `bound`, and within the longer
    // end of every relation whose shorter end is the variable's own solution `(bound and region)`: the waiting part's fit, recorded
    // at its completion before this, a well-formedness relation over the solution, and any relation formed later
    // (RecordRegionBound reads Solved). Both are free: with the shorter end exactly the solution, replacing the region by its meet
    // with the longer end keeps every requirement over the solution (SPEC 15.2.2). So the region has the sources that the oracle's
    // reading of a region needs (UniversalRelations.Outlives, SourcesIn), and no row is added; the region is marked opened
    // (LocalRegion.Opened), so its call does not fix it (FixCallRegions). A trial records nothing. An opening with a
    // Condition is a case limit of a variable the call opened for its case limits (OriginInference.Limit; R7-M256 as amended): it bounds
    // the region in those cases, and the region is fixed at its call (FixedBy, Call), so its bounds are E and its case limits, as the
    // solve gives them (SPEC 15.3.6, 8.15.2), and no later relation bounds it (RecordLocalRegionBound).
    private void RecordOpening(BoundOrigin region, BoundOrigin bound, ulong condition, Koto call)
    {
        if (condition != 0)
        {
            this.RecordRegionBound(bound, region, call, this.BodyCaseMask(condition, call, this.formingBody), this.formingBody);
            this.WrittenRegion(region).FixedBy = RegionFixing.Call;
            return;
        }

        this.WrittenRegion(region).Opened = true;
        this.RecordRegionBound(bound, region, call, 0, this.formingBody);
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
                this.RecordRegionBound(entry.Parents[i].Origin, region, entry.Parents[i].Evidence, entry.Parents[i].Condition, this.formingBody);
            }
        }
    }

    // SPEC 10.8, 10.8.1, 15.3.6, 15.6.4 step 3 (PLAN G1862; DECISIONS R7-M278): the regions of a formed call whose call recorded an upper
    // bound on them in every case are fixed at their call. Input: the call, after its last relation (its result premises), and its formed
    // Types: the result, the declaring Type (a construction's own slots, ConstructionRegion) and the instantiated inputs. Output: each open
    // region (the family's one key, BoundOrigin.IsOpenStandIn: a call region or a stand-in OpenOrigin mints, an annotated outer region
    // included; FixedAtCall, RegionValue and CandidateEntries read the fixing it writes, not the key) those Types name whose binder is the
    // call, with an upper bound recorded on it in every case (BoundedInEveryCase), is FixedBy Call: a later relation over it, or over a meet
    // holding it, is judged against its value (FixedAtCall: RecordLocalRegionBound, RecordRegionBound's Solved), and its value is its 15.3.6
    // row's candidate over those bounds (RegionValue, CandidateEntries). Must not: fix a region with no bound recorded at its call (a local
    // region of the body, BU-104), one whose recorded upper bounds are all case-conditional (in a case without one it has no candidate,
    // 15.3.6), another call's region (its binder is that call), an unformed call's, or one its call opened beside its evidence candidate
    // (LocalRegion.Opened; PLAN G1921). A region fixed already (RecordOpening's case limits, a `let` declaration) keeps its fixing.
    private void FixCallRegions(InvocationKoto call, BoundType? result, BoundType? declaringType, ReadOnlySpan<BoundArgumentOperation> inputs, ReadOnlySpan<BoundDefaultArgument> defaults)
    {
        this.FixCallRegions(call, result);
        this.FixCallRegions(call, declaringType);
        foreach (var input in inputs)
        {
            this.FixCallRegions(call, input.ParameterType);
            this.LowerBoundRows(call, input.ParameterType);
        }

        foreach (var input in defaults)
        {
            this.FixCallRegions(call, input.ParameterType);
            this.LowerBoundRows(call, input.ParameterType);
        }
    }

    // SPEC 15.3.6 ("an input position that gives a lower bound is contravariant"; "else its lower bounds for the contravariant candidate"):
    // an open region of `call` that a relation of the call bounds from below alone, and that `input` names at a contravariant position, has
    // the contravariant row, by which Reaches reads its Targets. A lower bound that a result or a clause gives makes none.
    private void LowerBoundRows(InvocationKoto call, BoundType? input)
    {
        foreach (var node in input is null ? [] : this.SummaryOf(input).Nodes)
        {
            if (node.IsOpenStandIn && ReferenceEquals(node.Binder, call) && this.Region(node) is { Parents.Count: 0, Targets.Count: not 0 } &&
                this.OccurrenceVariance(input!, node, null, this) is OriginVariance.Contravariant or OriginVariance.Invariant)
            {
                this.JoinRow(node, RegionRow.Of(OriginVariance.Contravariant));
            }
        }
    }

    private void FixCallRegions(InvocationKoto call, BoundType? type)
    {
        if (type is null)
        {
            return;
        }

        // A meet and its operands, each once (Binding.OriginSummaries).
        foreach (var node in this.SummaryOf(type).Nodes)
        {
            if (node.IsOpenStandIn && ReferenceEquals(node.Binder, call) && this.Region(node) is { FixedBy: RegionFixing.None, Opened: false } row &&
                BoundedInEveryCase(row))
            {
                row.FixedBy = RegionFixing.Call;
            }
        }
    }

    private OriginJudgment JudgeLocalRegion(BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, ulong condition = 0)
    {
        if (!FixedIn(shorter, body))
        {
            return OriginJudgment.Proven;
        }

        var sources = this.LocalRegionSources(longer);
        var result = OriginJudgment.Proven;
        foreach (var source in sources)
        {
            var judgment = this.ReachedRegion(source.Origin, longer) ? this.JudgeLocalRegion(source.Origin, shorter, use, body, condition)
                : this.JudgeOriginAtoms(source.Origin, shorter, use, body, condition);
            if (judgment == OriginJudgment.Refuted)
            {
                return judgment;
            }

            if (judgment == OriginJudgment.Unknown)
            {
                result = judgment;
            }
        }

        return result;
    }

    // A bound recorded on a row (LocalRegion.Parents): its Origin, the use whose record brought it (LocalRegionSourceUse's evidence) and
    // its Condition, the Semantics cases it exists in (SPEC 8.1.2, 15.3.1; bits of the row's body binders, BodyCaseMask; 0: every case).
    internal readonly record struct RegionBound(BoundOrigin Origin, Koto Evidence, ulong Condition) : IRegionEntry<RegionBound>
    {
        RegionBound IRegionEntry<RegionBound>.WithCondition(ulong condition) => this with { Condition = condition };
    }

    // An Origin a slot region is recorded to outlive (LocalRegion.Targets) with its Condition, as RegionBound's.
    internal readonly record struct RegionEntry(BoundOrigin Origin, ulong Condition) : IRegionEntry<RegionEntry>
    {
        RegionEntry IRegionEntry<RegionEntry>.WithCondition(ulong condition) => this with { Condition = condition };

        // The one presence test (t4d-j3 R1): an entry of Condition `condition` exists in a case whose borrows are `borrows` iff
        // `condition` lies within them (SPEC 8.1.2, 15.3.1).
        internal static bool PresentIn(ulong condition, ulong borrows) => (condition & ~borrows) == 0;
    }

    // SPEC 15.3.6, 15.3.5, 8.1.2, 8.15.2 (RS-F5a; DECISIONS R7-M<n>): a region variable's positions in its declaration's Type (RowOf), of
    // each polarity with the cases that have them, numbered as the region's body numbers its pair binders. Default: no position.
    internal readonly record struct RegionRow(PositionCases Covariant, PositionCases Contravariant)
    {
        // The row of a position of `variance` in every case. An opened pair slot, which exists only where its layer is a borrow, has it too:
        // each bound of such a region carries its layer's Condition, so no case without the slot reads a bound of it, and a variable it
        // joins by such a bound is joined in the cases that have the slot alone (CaseSet).
        internal static RegionRow Of(OriginVariance variance)
            => new(new(0, variance is OriginVariance.Covariant or OriginVariance.Invariant), new(0, variance is OriginVariance.Contravariant or OriginVariance.Invariant));

        internal RegionRow Join(RegionRow other) => new(this.Covariant.Join(other.Covariant), this.Contravariant.Join(other.Contravariant));

        // The variance in the case whose borrows are `borrows`; with no position there, the one with every borrow (Unused: none at all).
        internal OriginVariance At(ulong borrows) => (this.Covariant.In(borrows), this.Contravariant.In(borrows)) switch
        {
            (true, true) => OriginVariance.Invariant,
            (true, false) => OriginVariance.Covariant,
            (false, true) => OriginVariance.Contravariant,
            _ => borrows == ulong.MaxValue ? OriginVariance.Unused : this.At(ulong.MaxValue),
        };
    }

    // One outlives cycle's variable (OutlivesCycles): its members (outlivesMembers[Start..Start+Count]), whether its candidate may read its
    // upper bounds (Uppers) and its lower bounds (Lowers) in some Semantics case (VisitOutlives; CaseLowers says which in a case), the OR of
    // the Conditions of the bounds between its members (Split: it is one variable in a case exactly where Split is present there, CaseSet),
    // and FixWaiting's visit (-1 waiting and unvisited, from 0 open in a pass, ClosedInPass closed in a pass that stores nothing,
    // int.MaxValue fixed; a variable is created fixed, a close's variables with a `let` slot wait, FixDeclaredRegions, and a pass's admitted
    // `var` variables wait, VisitWaiting).
    private readonly record struct OutlivesVariable(int Start, int Count, bool Uppers, bool Lowers, ulong Split, int Visit);

    // One member's row of a case variable (CaseSet) in the case whose borrows are Borrows: its set's first row (Set) and, on that row alone,
    // the variable's direction once asked (Lowers, CaseLowers), the `var` region it is equal to once read (Equal, VarEqual), whether its
    // upper candidate is read (Read) and that candidate (Value, CaseValue), its strongest lower bound there once read (Strongest,
    // CaseStrongest) and the ends of the request from there on once read (Ends, LowerEnds; Left: a bound was left out of them).
    private readonly record struct CaseMember(BoundOrigin Member, ulong Borrows, int Set)
    {
        internal bool? Lowers { get; init; }

        internal bool Read { get; init; }

        internal BoundOrigin? Value { get; init; }

        internal (BoundOrigin? Value, bool Read) Equal { get; init; }

        internal (BoundOrigin? Value, bool Read) Strongest { get; init; }

        internal (BoundOrigin? Value, BoundOrigin? Every, LimitedCases Limited, bool Left)? Ends { get; init; }
    }

    // A target Origin's row: the bounds recorded on it (Parents, each with its evidence and its Semantics case, R1), for a local region
    // the Origins it is recorded to outlive (Targets, each with its case) and its slot's positions (Row, LocalRegionSlot), the memo of its
    // sources (Sources, current while Version is the graph's version) and, for a `let` region, its value and the body that reads it so
    // (PublishRegionValue).
    internal enum RegionFixing : byte
    {
        None,
        Declaration,
        Call,
    }

    internal sealed class LocalRegion
    {
        internal List<RegionBound> Parents { get; } = new();

        internal List<RegionEntry> Targets { get; } = new();

        // The Origins a meet with this region as an operand is recorded to outlive, each of which the region outlives (RecordRegionTarget;
        // SPEC 15.3.6), null before the first. Apart from Targets, which LowerEnds compares: a call's region there is compared as an atom,
        // which no bound is proven to outlive.
        [Transitional("RS-4b (PLAN G1589)", Reason = "LowerEnds compares a call's region as an atom; the entries join Targets once it reads a call's region in turn.")]
        internal List<RegionEntry>? MeetTargets { get; set; }

        internal RegionRow Row { get; set; } // a call's region: contravariant where a lower bound alone gives its candidate (LowerBoundRows)

        internal List<RegionEntry> Sources { get; } = new();

        internal BoundOrigin? Value { get; set; }

        // How the value is published (DECISIONS R8-M56 as amended, PLAN G1369, C-548): an inclusion (false: the value outlives the region,
        // which may lie inside it), or an equality (true: a slot fixed by equality, FixedRegion, bounded both ways, SPEC 15.3.6 "Unless
        // fixed by equality", where no inclusion is read through the equality's end; an end that holds an inclusion makes it one).
        // Written with the value (PublishRegionValue resets it, FixedRegion sets it); read through ReadsLetValue alone (O-400 (b)'s limit,
        // and FixedRegion's reading of an equality's end).
        internal bool Equality { get; set; }

        // A `let` local's region that merges a stored part met on several of its paths (DECISIONS R8-M56; LocalBorrowType's MarkMerged), read
        // by a name outside its body alone (UnmergedSelection: its path region, PLAN G922 U2, or the owner's O-534 (a) interim limit). Written
        // with the value (PublishRegionValue resets it).
        internal bool Merged { get; set; }

        // SPEC 15.3.6, 15.4.4 (DECISIONS R8-M56, R7-M225, R7-M256 as amended, R7-M305): whether a `let` region's declaration has fixed it
        // (Declaration, PublishRegionValue; with no Value: FixedWithNoCandidate), and how a call's region is fixed: by a `let` declaration
        // that fixes it as the Origin it fixes for a region (Declaration: fixed in the bodies nested in its own), or by its
        // call's case limits or the upper bounds its call recorded (Call, RecordOpening and FixCallRegions: fixed in its own body too, its
        // value known at the call in each case; PLAN G1862). Reset with the values (ResetLocalRegions); read by FormingCallRegion (not
        // None) and FixedAtCall (Call), once no body is being bound, and by the bound recorders (Call) while it is.
        internal RegionFixing FixedBy { get; set; }

        internal Koto? Body { get; set; }

        internal int Version { get; set; } = -1;

        // J2: for a waited variable's own solution `(E and region)`, its region (RecordOpening); null for any other Origin.
        internal BoundOrigin? Solved { get; set; }

        // J2 (PLAN G1862; DECISIONS R7-M279): whether this is a region its call opened beside its evidence candidate
        // (RecordOpening with no Condition, the one writer), which FixCallRegions, the one reader, leaves unfixed. Reset with Solved.
        // Removed by PLAN G1921's design, which fixes an opened region with every waiting fit in its value.
        internal bool Opened { get; set; }

        // A `var` region's BU-127 solved value (RegionValue) and the graph version it was computed at (-1: none).
        internal BoundOrigin? Solution { get; set; }

        internal int SolutionVersion { get; set; } = -1;

        // The mark of the reading-cycle set the value was stored in (PublishWaiting): its root's first member where the set is cyclic (two
        // or more variables, or a variable C2 ran on), null otherwise; valid with SolutionVersion. A case read reads it (RegionValue).
        internal BoundOrigin? SolutionSet { get; set; }
    }
}
