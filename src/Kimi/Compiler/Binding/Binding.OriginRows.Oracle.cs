// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The C1-F4 view's fixed-fixed oracle (2a0-D §4, D8; DECISIONS R4-M101 E9): one premise environment rented at a body's root (a layer's at
// its struct), the catalog's premises from there outward (R1-R4 and the law of a projection; no R5), queried by Close from a target
// in one Semantics case and then Outlives per source.
// Input: a body (ExecutableBody). Output: UniversalRelations, disposed after use; oracles open at once are disposed in reverse order.
// Invariants: a request changes no inference or obligation state (originStateVersion); the structural instances (I1-I4) answer first; a
// local region the body carries, in turn included (CarriedIn, the Closure's one walk per region-graph version; the owner's O-466 (b)), is
// read through its value (RegionValue, SPEC 15.3.6's candidate; 15.6.5's Closure sentence; R7-O2 A1): Open and Close add its value edges
// (below) to the rented environment alone (Equate), so it is read so at either end and at an inner node, also where the value names a
// call's region without a source, which stays in it as recorded (PLAN G2678); any other
// region of an enclosing body, an enclosing body's local input included, is a node no premise names (PLAN G1756). A region is carried in
// some Semantics cases (CarriedIn): one the relation names is read so under B where every case of the Close's case set under B carries it,
// one reached in turn through such a region's candidate where some case does (Carried, the one test over a case set). A carried region the closure did not reach reads as its candidate's
// entries (Table.Floor, behind Value), a call's region, the body's own or an enclosing body's, as its value's (SourcesAreValue, ValueSources;
// SPEC 15.6.5, PLAN G2090) and any other region of the body itself as its sources (BU-127's
// each-bound reading; at Final SolvedStatic asks it for a call's open region only, R7-O2 A1+A2, removed with PLAN G936's late solve): some
// entry present in the reading's condition, each outliving the target under that condition joined with its own (SPEC 15.6.5; t4d-j3 (s2));
// each condition a reading states is closed once per Close from the target, its reached set kept at its size. A carried region that reads its
// lower bounds outlives each of its entries alone (the owner's O-730 (A): its candidate, or without one each fixed or finite end), so one
// that outlives the target is enough. A5's split reads a failed carried source as its value in the Close's case (SplitValue; PLAN G1667). A
// Close stands for a case set (B, F) (RS-6b): the cases above B that agree with B on the binders F, none for a proof (every case above B),
// the body's ValueBinders for an A5 class (MirOrigins.Classify), every binder for one view (B's case alone: a refusal, MirOrigins.AtStatic,
// and a call's retention, MirOrigins.Outlives; R7-M319), and
// reads each region it judges at its value over that set, the entries present there alone (an entry with a binder of F outside B is absent),
// where it is the first Close at its B in the Open or, for a region equated later, the Close that equated it: the walk is keyed by B alone
// (closedConditions; R3 out, M's rs-6b ruling 23.4), so a later Close at that B with another F walks nothing new and follows only the
// stamps it lies within, which can lose a V, never accept an I.
// A carried region's value edges read the region graph over the Close's case set under the closed condition B (t4d-j3 R5; RS-6b c2a's
// fourth commit, M's rs-6b ruling 24), in the direction of its candidate's reading (its floor's), and have one producer, ValueEdge, under
// each closed B over whose case set (B, F) every case carries it, each stamped with that set, so that only a Close within it follows the
// edge (rule 4): a row reading its upper bounds (covariant) has `r outlives value(0)` (its reading's longer end) and `value(B, F) outlives
// r`; a row reading its lower bounds (contravariant) has `every_∅ outlives r`, `r outlives` each entry of B's reading and `every_(B, F)
// outlives r` (the ends of the request with no borrow and of the request over (B, F), ChainCandidate); such a row, and one without a value, also outlives
// the next region of its variable (Table.NextOfVariable), equated in turn, so that all are equal. An A5 class whose F covers a
// region's Binders so reads `r == At(r, (B, F))`, its one value in every case of the class (SPEC 8.15.2, 15.3.6, 15.6.5). Each
// entry and edge reads its own case, where a region with no candidate or no answer yet reads
// none (Table.Floor); which regions it reads is its callers' admission (Carried; a region fixed at its call that the graph names, own
// or enclosing, an enclosing one at its shorter end alone: its value outlives it, R7-M357).
// Output: Outlives' bool.
// Must not: be used after its disposal or after a change of Origin state (an InvalidOperationException).

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<UniversalRelations> universalRelations = [];

    // A body's fixed-fixed oracle (2a0-D §4, D8): one premise environment rented at the body's root, the catalog's premises from there
    // outward (R1-R4 and the law of a projection; no R5), queried per target and Semantics case.
    internal UniversalRelations UniversalRelationsOf(ExecutableBody body)
    {
        var root = this.BodyRoot(AccessorBody(body)) ?? throw new InvalidOperationException("A body without a root has no premises.");
        foreach (var relations in this.universalRelations)
        {
            if (!relations.Active)
            {
                return relations.Open(root, body);
            }
        }

        var created = new UniversalRelations(this);
        this.universalRelations.Add(created);
        return created.Open(root, body);
    }

    // A body's fixed-fixed oracle (2a0-D §4): Close from a target in one Semantics case, then ask which sources it reached. The structural
    // instances (I1-I4) answer first, as in EntailsOrigin (an anchor only in its own body, AnchorsTopIn); a request changes no inference or
    // obligation state (originStateVersion).
    internal sealed class UniversalRelations(Binding binding) : IDisposable
    {
        private readonly Dictionary<(BoundOrigin Region, BorrowPattern Condition, bool InTurn), bool> solved = new(); // Per Close: a region's answer per condition and reading.
        // Per Open: the regions read as values, with their reading and its other end in every case (Equate, with no borrow: the floor's
        // reading, and its meet or, for a lower reading, the request's Ceiling).
        private readonly Dictionary<BoundOrigin, (OriginVariance Reading, BoundOrigin? Opposite)> equated = new(ReferenceEqualityComparer.Instance);
        private readonly List<BoundOrigin> equating = new(); // Equate's work.

        // Per reading: the entries being proven, one range per reader (EntriesOutlive), read by index and removed, as readers nest.
        private readonly List<RegionEntry> entries = new();

        // Per Open: the conditions B closed, keyed by B alone (R3 out, M's rs-6b ruling 23.4): each equated region's walk (Walk, its ValueEdge)
        // runs once per B, over the case set of the first Close at that B or, for a region equated later, the Close that equated it. Per Close:
        // the conditions whose reached sets are kept, each with its Size (the closure's NodeCount when it ran) and its bitset's Offset in
        // keptReached.
        private readonly List<BorrowPattern> closedConditions = new();
        private readonly List<(BorrowPattern Condition, int Size, int Offset)> kept = new();
        private ulong[] keptReached = [];
        private int keptWords;
        private BorrowPattern condition; // The Close's borrows B.
        private BorrowPattern live; // The condition the closure's stamp holds, of size liveSize.
        private int liveSize;
        private int targetNode;
        private (int Stamp, int Nodes, int Edges) closedAt = (-1, 0, 0); // The graph and closure the live condition's closure left (CloseUnder).
        private bool? atStatic; // Per Close: whether the target is at `static` (AtStatic).
        private BorrowPattern numbers; // Per Close: F, the binders its cases take from its borrows (all: that case alone; none: a proof).
        private Koto? carrier; // Per Open: the Closure whose body carries regions (CarriedIn, the one walk); none while a body is being bound.
        private OriginPremiseEnvironment? environment;
        private BoundOrigin target = BoundOrigin.Static;
        private ExecutableBody body;
        private int version;

        internal bool Active => this.environment is not null;

        // The binders the body's premises split its classes by (OriginPremiseClosure.OwnerCases; Binding.ValueBinders), read before any Close
        // forms a value edge, which fixes its Close's F.
        internal BorrowPattern OwnerCases => this.Rented().Closure.OwnerCases;

        // Returns the environment; oracles open at once are disposed in the reverse order of opening, as premise environments nest.
        public void Dispose()
        {
            if (this.environment is { } rented)
            {
                this.environment = null;
                binding.ReturnPremises(rented);
            }
        }

        // The closure from `target` under `borrows` over the cases that agree with them on `numbers` (that case alone where every binder
        // is fixed): the Close's readings start again,
        // and the closure is formed unless the live one is the same target's, condition's and case set's on the graph it was formed on
        // (closedAt: no closure, node or edge since), which a new one would equal. A5 asks each edge between two fixed Origins at its
        // head (MirOrigins.Direct), a meet's operands one after another, so a chain of n regions fixed at their calls closes once per
        // head, not once per edge (PLAN G2113: n(n + 5) / 2 closures before, 4.7x the time at n = 800).
        internal void Close(BoundOrigin target, BorrowPattern borrows, BorrowPattern numbers = default)
        {
            var closure = this.Rented().Closure;
            var held = ReferenceEquals(target, this.target) && borrows == this.live && numbers == this.numbers &&
                this.closedAt == (closure.Stamp, closure.NodeCount, closure.EdgeCount);
            this.target = target;
            this.solved.Clear();
            (this.condition, this.keptWords, this.atStatic, this.numbers) = (borrows, 0, null, numbers);
            this.kept.Clear();
            if (held)
            {
                return;
            }

            var from = closure.NodeCount;
            this.targetNode = closure.Node(target, out _);
            this.Equate(from);
            this.CloseUnder(this.condition);
            Debug.Assert(numbers.IsNone || closure.OwnerCases.Less(borrows | numbers).IsNone, "An A5 class's graph fixes as no borrow a binder the class leaves free (InternalInvariant; RS-7f c2, S-presence S-F).");
        }

        internal UniversalRelations Open(Koto root, ExecutableBody body)
        {
            this.environment = binding.RentPremises(root, body) ?? throw new InvalidOperationException("The premise environment of a body's oracle is not ready.");
            this.body = body;
            this.equated.Clear();
            this.closedConditions.Clear();
            this.closedAt = (-1, 0, 0);
            this.carrier = binding.formingBody.IsBody ? null : body.Definition?.Declaration;
            binding.CollectOriginResolvers(this.environment);
            binding.ExtractOriginPremises(this.environment, root);
            this.Equate(0);
            this.version = binding.originStateVersion;
            return this;
        }

        // Whether `source` outlives the target in the Close's case. `inTurn`: A5's split reached `source` as an operand of a carried region's
        // value (Carried).
        internal bool Outlives(BoundOrigin source, bool inTurn = false) => this.Outlives(source, this.condition, inTurn);

        // A5's split (MirOrigins.Split; SPEC 15.3.6, 15.6.5; RS-6b R1, M's ruling 12 N3): `value`, a failed fixed source's one value over the
        // Close's case set, the class's (TyCtxt.ClassKind, read once), where the Close reads the source as that value: a call's region of this
        // body fixed at its call (OwnFixed; R7-M256 as amended), its value's regions as the relation names them, or a region every case above
        // the Close's carries (Carried; `inTurn` as Outlives takes it), its value's operands then reached in turn (`inTurn`). None for any
        // other source, a fixed Origin with no premise there: the source itself is unproven (PLAN G1667).
        internal BoundOrigin? SplitValue(BoundOrigin source, BoundOrigin value, ref bool inTurn)
        {
            if (this.OwnFixed(source))
            {
                return value;
            }

            if (!this.Carried(source, new(this.condition), inTurn))
            {
                return null;
            }

            inTurn = true;
            return value;
        }

        // Outlives under the condition `k`, the Close's borrows joined with the Conditions of the entries read on the way ((s2)); `inTurn`:
        // `source` is reached as an entry of a carried region's reading, not named by the relation (Carried).
        private bool Outlives(BoundOrigin source, BorrowPattern k, bool inTurn)
        {
            var closure = this.Rented().Closure;
            if (AnchorsTopIn(source, this.body) && OriginOutlives(source, this.target))
            {
                return true;
            }

            var named = closure.TryNode(source, out var node) && node < this.Closed(k);
            if (named && this.Reached(node, k))
            {
                return true;
            }

            if (!named && source.Kind == OriginKind.Anchor && AnchorsTopIn(source, this.body))
            {
                return OriginPremiseClosure.TopOutlives(source, this.AtStatic()); // SPEC 15.6.5, I3: an anchor of the body no premise names.
            }

            // A carried region the closure did not reach is its candidate's entries; a call's region is its value's, any other region of the
            // body itself its sources; a `let` region with no candidate has no answer in any body (SPEC 15.3.6, 15.2.3), nor has a
            // region of an enclosing body the body does not carry, an enclosing body's
            // local input included (SPEC 15.3.4, 15.6.5: a region variable read only as its value, PLAN G1756). Each region's answer once
            // per Close and condition. A region is read so where every case of the Close's case set under `k` carries it (Carried).
            var isCarried = this.Carried(source, RegionCases.Exact(k, this.numbers), inTurn);
            if (IsLocalRegion(source) && (isCarried || source.IsOpenStandIn || !EnclosingAtom(source, this.body)) && !binding.FixedWithNoCandidate(source, k))
            {
                if (this.solved.TryGetValue((source, k, inTurn), out var known))
                {
                    return known;
                }

                var (start, lowers) = (this.entries.Count, false);
                if (!isCarried)
                {
                    // SPEC 15.6.5: "A region fixed by a call is read as the value the call fixed", in any body: what the value leaves out is
                    // checked against it in its own (15.3.6 "What is only checked"; ReadsShorter, the call's rows), not asked of its readers.
                    this.entries.AddRange(binding.SourcesAreValue(source) ? binding.ValueSources(source) : binding.LocalRegionSources(source));
                }
                else
                {
                    // Its floor at `k` (SPEC 15.3.6, 15.6.5; t4d-j3 (s2)), copied: EntriesOutlive reads and removes the range.
                    var floor = binding.Table.Floor(source, k);
                    this.entries.AddRange(floor.Entries);
                    lowers = floor.Reading == OriginVariance.Contravariant;
                }

                var holds = this.EntriesOutlive(source, start, k, inTurn || isCarried, lowers);
                this.solved[(source, k, inTurn)] = holds;
                return holds;
            }

            if (!named && binding.PairedRegion(source))
            {
                // An enclosing `let` region the graph does not name yet enters it with R-7's pairs (AddRegionPairs at its interning; RS-7f c2,
                // design r6 §3: "a node no premise names" holds only for a region without a published row), each region its values are there
                // equated, and the Close starts again.
                var from = closure.NodeCount;
                closure.Node(source, out _);
                this.Equate(from);
                this.Close(this.target, this.condition, this.numbers);
                return this.Outlives(source, k, inTurn);
            }

            if (!named && source.Projection is not null)
            {
                // A projection's atom the graph does not name yet enters it with its edges (RelateAtoms), and the Close starts again.
                closure.Node(source, out _);
                this.Close(this.target, this.condition, this.numbers);
                return this.Outlives(source, k, inTurn);
            }

            if (source.Kind != OriginKind.Intersection)
            {
                return false; // No premise names it.
            }

            // A meet outlives the target exactly where each operand does, one the graph names too: an operand carried in some cases alone has
            // no edge in the others (ValueEdge), so a closure that does not reach the meet does not decide it (lo3-long-v). An operand is
            // asked where it exists among the cases the Close stands for, as an entry is (OutlivesWhere; SPEC 8.15.2, 15.6.5; O-751 (a)): under
            // `k` where it exists there, else under `k` joined with each binder whose borrow case has it (its row, RegionRow.Missing), so a
            // one-case Close without it has it as no operand.
            for (var i = 0; i < source.Operands.Count; i++)
            {
                var (operand, missing) = (source.Operands[i], binding.Region(source.Operands[i])?.Row.Missing(k) ?? BorrowPattern.None);
                do
                {
                    if (!this.OutlivesWhere(operand, missing.Lowest, k, inTurn, true))
                    {
                        return false;
                    }

                    missing = missing.Less(missing.Lowest);
                }
                while (!missing.IsNone);
            }

            return true;
        }

        // The entries of a reading of `source`, entries[start..]: some stands in each case that the Close stands for under `k` (StandInEach), and each outlives the target under `k`
        // joined with its own Condition ((s2); SPEC 15.6.5), or, for one case, each present there (RegionCases.StandsFrom); a case with none has no answer. With `any` (a region reading its lower
        // bounds, which outlives each entry) one that does is enough, one absent in the one case none. The range is removed on every exit.
        private bool EntriesOutlive(BoundOrigin source, int start, BorrowPattern k, bool inTurn, bool any)
        {
            binding.OriginProofMetrics?.RegionRead();
            var (end, all) = (this.entries.Count, binding.StandInEach(CollectionsMarshal.AsSpan(this.entries)[start..], binding.RegionBody(source), RegionCases.Exact(k, this.numbers)));
            for (var i = start; all && i < end; i++)
            {
                var (origin, cases) = this.entries[i];
                all = cases.StandsFrom(k) ? this.OutlivesWhere(origin, cases.Fixed, k, inTurn, !any) : !any; // no entry of a case where it is absent
                if (any && all)
                {
                    Debug.Assert(cases.Absent.PresentIn(RegionCases.Exact(k, this.numbers).Absent), "A lower reading's entry proved a relation over cases where it does not stand (InternalInvariant; RS-7f c2, S-presence S-p3).");
                    break;
                }

                all |= any && i + 1 < end;
            }

            this.entries.RemoveRange(start, end - start);
            return all;
        }

        // Outlives of an Origin that exists in the cases whose borrows include `at` (SPEC 15.6.5 (s2), 8.15.2): asked under `k | at`, the cases
        // the Close stands for where it exists; where it needs a borrow of a binder the Close's cases fix as no borrow (in F, outside `k`), it
        // exists in none of them: `absent` (RS-6b rule 5). The one form of EntriesOutlive's entry and of the meet arm's operand.
        private bool OutlivesWhere(BoundOrigin origin, BorrowPattern at, BorrowPattern k, bool inTurn, bool absent)
            => !(at & RegionCases.Exact(k, this.numbers).Absent).IsNone ? absent : this.Outlives(origin, k | at, inTurn);

        // Whether the body reads `source` as its candidate (its floor) over the case set `cases` (SPEC 15.6.5, 8.15.2): carried (CarriedIn) in
        // every case of the set (each of its patterns, PatternsIn), where the relation holds one proof for them all; reached in turn (`inTurn`),
        // in some case: the region it is an entry of is read in every case of the set, and in each outlives that entry, whether that case's
        // own candidate names it or a stronger one ("each region that candidate reaches is read in turn"). The one test of a carried region
        // over a case set (M's rs-6b ruling 23.3): a proof Close's up-set new(k) is every case above k, an A5 class's its class.
        private bool Carried(BoundOrigin source, RegionCases cases, bool inTurn)
            => binding.CarriedIn(source, this.carrier, out var varying) is not 0 and var carried && (inTurn || (PatternsIn(varying, cases) & ~carried) == 0);

        // R7-M256 (amended; SPEC 15.3.6, 15.4.4): whether `origin` is a call's region of this body fixed at its call (FixedAtCall), whose
        // value edges are both ends as a carried region's are (ValueEdge: its upper bounds are its call's); Equate admits any region fixed
        // at its call that the graph names, and an enclosing one gets its shorter end alone (ValueEdge; R7-M357), its value's sources at a
        // longer end (R7-M225).
        private bool OwnFixed(BoundOrigin origin) => binding.FixedAtCall(origin) && !EnclosingAtom(origin, this.body);

        // Whether the Close's target is at `static` (OriginPremiseClosure.AtStatic), asked once per Close, the live closure formed again.
        private bool AtStatic()
        {
            if (this.atStatic is not { } known)
            {
                var k = this.live;
                this.atStatic = known = this.environment!.Closure.AtStatic(this.targetNode, this.condition);
                this.CloseUnder(k);
            }

            return known;
        }

        // The size of `k`'s closure from the target in this Close, closing it first where no reading stated it yet: the live condition's
        // reached set is kept before the closure's stamp moves (the oracle's closures never stop early, so its reached nodes are the
        // last closure's insertions).
        private int Closed(BorrowPattern k)
        {
            if (k == this.live)
            {
                return this.liveSize;
            }

            var keptLive = false;
            for (var i = 0; i < this.kept.Count; i++)
            {
                if (this.kept[i].Condition == k)
                {
                    return this.kept[i].Size;
                }

                keptLive |= this.kept[i].Condition == this.live;
            }

            if (!keptLive)
            {
                var (closure, words) = (this.environment!.Closure, (this.liveSize + 63) >> 6);
                if (this.keptReached.Length < this.keptWords + words)
                {
                    Array.Resize(ref this.keptReached, Math.Max(this.keptWords + words, this.keptReached.Length * 2));
                }

                Array.Clear(this.keptReached, this.keptWords, words);
                for (var i = 0; i < closure.LastWork.Insertions; i++)
                {
                    var reached = closure.ReachedNode(i);
                    this.keptReached[this.keptWords + (reached >> 6)] |= 1UL << (reached & 63);
                }

                this.kept.Add((this.live, this.liveSize, this.keptWords));
                this.keptWords += words;
            }

            this.CloseUnder(k);
            return this.liveSize;
        }

        // Whether `k`'s closure reached `node`, a node below its size (Closed).
        private bool Reached(int node, BorrowPattern k)
        {
            if (k == this.live)
            {
                return this.environment!.Closure.Reached(node);
            }

            for (var i = 0; i < this.kept.Count; i++)
            {
                if (this.kept[i].Condition == k)
                {
                    return (this.keptReached[this.kept[i].Offset + (node >> 6)] & (1UL << (node & 63))) != 0;
                }
            }

            throw new InvalidOperationException("An oracle reading's condition was not closed (InternalInvariant).");
        }

        // Closes the target under `k`, first, where `k` is new in this Open, walking each equated region under it (R5; Walk) and equating
        // what that walk reaches.
        private void CloseUnder(BorrowPattern k)
        {
            var closure = this.environment!.Closure;
            if (!this.closedConditions.Contains(k))
            {
                this.closedConditions.Add(k);
                foreach (var region in this.equated.Keys)
                {
                    this.Walk(region, k);
                }

                this.EquateWork();
            }

            this.RelateAtoms();
            (this.live, this.liveSize) = (k, closure.NodeCount);
            closure.Close(this.targetNode, -1, RegionCases.Exact(k, this.numbers));
            this.closedAt = (closure.Stamp, closure.NodeCount, closure.EdgeCount);
            binding.OriginProofMetrics?.OracleClosure();
        }

        // SPEC 15.2.3's first implication at each projection's atom that entered the graph since the last closure, as a source (Outlives), an end
        // of a region's value (ValueEdge) or a part of another atom: its edges (AddProjectionPremises, from the environment's first node the law
        // was not applied to), each region they name equated, until no node is left. So no closure reads an atom without its parts.
        private void RelateAtoms()
        {
            var (environment, closure) = (this.environment!, this.environment!.Closure);
            while (environment.Projections < closure.NodeCount)
            {
                var from = closure.NodeCount;
                binding.AddProjectionPremises(environment);
                this.Equate(from);
            }
        }

        // The walk under the closed condition `k` (RS-6b c2a's fourth commit, M's rs-6b rulings 23 and 24): `region`'s value edges over the
        // Close's case set (ValueEdge), and each atom of its value over that set (Table.At) that every case of the set carries (Carried) or
        // that is fixed at its call, to be equated (EquateWork). It replaces the walk of each value in the case with every borrow.
        private void Walk(BoundOrigin region, BorrowPattern k)
        {
            var cases = RegionCases.Exact(k, this.numbers);
            if (!this.ValueEdge(region, k, cases) || binding.Table.At(region, cases) is not { } value)
            {
                return;
            }

            for (var i = 0; i < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); i++)
            {
                var atom = value.Kind == OriginKind.Intersection ? value.Operands[i] : value;
                if ((this.Carried(atom, cases, false) || binding.FixedAtCall(atom)) && !this.equated.ContainsKey(atom))
                {
                    this.equating.Add(atom);
                }
            }
        }

        // R5: an equated region's edges under the borrows `k` over the Close's case set `cases` (Exact(k, F)), the one producer of value
        // edges: its reading's other end in every case (equated's, with no borrow), and its two ends in the request over `cases`, in its
        // least case's direction (Table.Request): a region reading its lower bounds outlives each entry of its floor at `k` (Table.Floor,
        // over the up-set of k, which holds the set) and is outlived by the request's end over the set (Ceiling) where it has one; any other
        // one's value there outlives it, and it outlives the end with no borrow, or `k`'s floor meet where that one is none or the variable
        // is another one by case (VariesByCase). For an A5 class whose F covers the region's Binders that is `r == At(r, (B, F))` (M's rs-6b
        // ruling 24). None, and false, where some case of the set does not carry the region (Carried)
        // unless it is fixed at its call (below).
        private bool ValueEdge(BoundOrigin region, BorrowPattern k, RegionCases cases)
        {
            var own = this.Carried(region, cases, false) || this.OwnFixed(region);
            if (!own && !binding.FixedAtCall(region))
            {
                return false;
            }

            var ((reading, opposite), node) = (this.equated[region], this.environment!.Closure.Node(region, out _));
            if (!own)
            {
                // An enclosing region fixed at its call that an admitted value names (read in turn, SPEC 15.6.5): its value in `k` alone (rs-6g
                // RC1 (a)) outlives it; its longer end is its value's sources' (Outlives' source arm; R7-M225 for that end).
                if (binding.Table.Request(region, RegionCases.Exact(k, BorrowPattern.All)).At is { } sources)
                {
                    this.ValueEdge(node, sources, false, cases);
                }

                return true;
            }

            if (opposite is not null && (reading != OriginVariance.Contravariant || this.IsShown(opposite, region, cases)))
            {
                this.ValueEdge(node, opposite, reading != OriginVariance.Contravariant, cases);
            }

            var table = binding.Table;
            var (value, every, lowers) = table.Request(region, cases);
            if (value is null || lowers)
            {
                var floor = table.Floor(region, k);
                lowers = floor.Reading == OriginVariance.Contravariant;
                for (var i = 0; lowers && i < floor.Entries.Length; i++)
                {
                    this.ValueEdge(node, floor.Entries[i].Origin, true, cases);
                }

                // No end that its reading gives is one that it has in common with the others of its variable: the edges from each to the next close a ring.
                if (table.NextOfVariable(region, cases) is var next && !ReferenceEquals(next, region))
                {
                    this.ValueEdge(node, next, true, cases);
                    this.equating.Add(next);
                }
            }
            else
            {
                this.ValueEdge(node, value, false, cases);
            }

            var end = lowers ? every : value is not null && !k.IsNone && (opposite is null || binding.VariesByCase(region)) ? table.Floor(region, k).Meet : null;
            if (!lowers && (end ?? opposite) is null && binding.RequestBinders(region, cases).IsNone)
            {
                end = value; // SPEC 15.3.6, 8.15.2: no end in every case, as a bound leaves in one (OwnCases); in the one case that the set is to the region, its value
            }

            if (end is not null && (!lowers || this.IsShown(end, region, cases)))
            {
                this.ValueEdge(node, end, !lowers, cases);
            }

            // A region named that the body carries in this case alone has no edge (Carried): what it outlives here stands for it, as it is read
            // in turn. A call's region names its value's as the relation itself does (SplitValue), which are told nothing more.
            if (!lowers && !this.OwnFixed(region) && (end ?? opposite) is { } named && binding.LowerInTurn(named, k) is var read && !ReferenceEquals(read, named))
            {
                this.ValueEdge(node, read, true, cases);
            }

            return true;
        }

        // SPEC 15.3.6, 15.6.5 (PLAN G3212): whether `candidate`, the strongest lower bound of `region`, outlives it for this body: of a region of a body around
        // it, where that body's own relations show it (Binding.OutlivesBelow).
        private bool IsShown(BoundOrigin candidate, BoundOrigin region, RegionCases cases)
            => !EnclosingAtom(region, this.body) || binding.OutlivesBelow(candidate, region, cases);

        // One value edge of a region, `node`, and its end `end`, which it outlives (`outlives`) or which outlives it, stamped with `cases`, the
        // case set its ends were read over: the closure follows it only in a Close whose case set lies within it (OriginPremiseClosure's
        // RegionCases.Within), so no Close at another case set follows a class's edge (RS-6b rule 4; M's rs-6b ruling 24).
        private void ValueEdge(int node, BoundOrigin end, bool outlives, RegionCases cases)
        {
            var other = this.environment!.Closure.Node(end, out _);
            AddPremiseEdge(this.environment.Closure, outlives ? node : other, outlives ? other : node, OriginPremiseRule.Value, cases);
        }

        // Each node from `from` on that is a region the body carries in some case (CarriedIn) or a region fixed at its call (FixedAtCall) is
        // equated (EquateWork): it gets its value edges under each closed condition over whose case set every case carries it (SPEC 15.3.6's
        // candidate; the header's R5 reading: ValueEdge), and so does each such region, or region fixed at its call (R7-M357), that its value
        // names there (O-466 (b); Walk), whether the graph named it before or not. Each region once per Open. An enclosing body's region fixed
        // at its call enters the graph as a value that a region names, by the walk or at the node of a region of that body that is that value
        // in every case (EqualRaw; SPEC 15.6.5: "a region fixed by a call is read as the value the call fixed"), or as a premise's or a
        // request's end; on any path it is read in turn at its shorter end alone (ValueEdge; R7-M357).
        private void Equate(int from)
        {
            var closure = this.environment!.Closure;
            this.equating.Clear();
            for (var node = from; node < closure.NodeCount; node++)
            {
                if (closure.Origin(node) is { } origin && (binding.CarriedIn(origin, this.carrier, out _) != 0 || binding.FixedAtCall(origin)))
                {
                    this.equating.Add(origin);
                }
            }

            this.EquateWork();
        }

        // Equates each region of Equate's work once per Open (its reading and other end in every case, the floor's with no
        // borrow) and walks it under each closed condition (Walk), which adds what its value names to the work.
        private void EquateWork()
        {
            var (work, table) = (this.equating, binding.Table);
            while (work.Count != 0)
            {
                var region = work[^1];
                work.RemoveAt(work.Count - 1);
                if (!this.equated.TryAdd(region, default))
                {
                    continue;
                }

                Debug.Assert(RegionVariable(region) || binding.FixedAtCall(region), "The oracle equates a region its callers do not admit (InternalInvariant; R7-M352).");
                binding.OriginProofMetrics?.RegionRead();
                var floor = table.Floor(region, BorrowPattern.None);
                this.equated[region] = (floor.Reading, floor.Reading == OriginVariance.Contravariant ? table.Ceiling(region, RegionCases.Every) : floor.Meet);
                for (var i = 0; i < this.closedConditions.Count; i++)
                {
                    this.Walk(region, this.closedConditions[i]);
                }
            }
        }

        private OriginPremiseEnvironment Rented()
            => this.environment is { } rented && this.version == binding.originStateVersion ? rented
                : throw new InvalidOperationException("A body's fixed-fixed oracle is used after its disposal or after a change of Origin state.");
    }
}
