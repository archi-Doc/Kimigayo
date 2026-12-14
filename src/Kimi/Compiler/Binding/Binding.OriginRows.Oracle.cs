// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The C1-F4 view's fixed-fixed oracle (2a0-D §4, D8; DECISIONS R4-M101 E9): one premise environment rented at a body's root (a layer's at
// its struct), the catalog's premises from there outward (R1-R4; R5 for the nodes already in the graph), queried by Close from a target
// in one Semantics case and then Outlives per source.
// Input: a body (ExecutableBody). Output: UniversalRelations, disposed after use; oracles open at once are disposed in reverse order.
// Invariants: a request changes no inference or obligation state (originStateVersion); the structural instances (I1-I4) answer first; a
// local region the body carries, in turn included (CarriedIn, the Closure's one walk per region-graph version; the owner's O-466 (b)), is
// read through its value (RegionValue, SPEC 15.3.6's candidate; 15.6.5's Closure sentence; R7-O2 A1): Open and Close add its value edges
// (below) to the rented environment alone (Equate), so it is read so at either end and at an inner node; a value naming a call region
// still forming is not read (Value, FormingCallRegion: J2's located limit stays, RegionValue's contract); any other
// region of an enclosing body, an enclosing body's local input included, is a node no premise names (PLAN G1756). A region is carried in
// some Semantics cases (CarriedIn): one the relation names is read so under B where every case above B carries it, one reached in turn
// through such a region's candidate where some case does (Carried). A carried region the closure did not reach reads as its candidate's
// entries (Table.Floor, behind Value), a region of the body itself and a call's open region (IsOpenStandIn) as their sources (BU-127's
// each-bound reading; at Final SolvedStatic asks it for a call's open region only, R7-O2 A1+A2, removed with PLAN G936's late solve): some
// entry present in the reading's condition, each outliving the target under that condition joined with its own (SPEC 15.6.5; t4d-j3 (s2));
// each condition a reading states is closed once per Close from the target, its reached set kept at its size. A carried region that reads its
// lower bounds outlives each of its entries alone (the owner's O-730 (A): its candidate, or without one each fixed or finite end), so one
// that outlives the target is enough. A5's split reads a failed carried source as its value in the Close's case (SplitValue; PLAN G1667). A
// Close stands for a case set (B, F) (RS-6b): the cases above B that agree with B on the binders F, none for a proof (every case above B),
// every binder for a refusal (B's case alone, MirOrigins.AtStatic; R7-M319), which reads a region carried in B's case as its value there,
// the entries present there alone (an entry with a binder of F outside B is absent); no value edge is formed for one case. A carried
// region's value edges read the region graph in the closed condition's case (t4d-j3 R5), in the direction of its candidate's reading (its floor's),
// and have one producer, ValueEdge, under each closed B above which every case carries it: a row reading its upper bounds (covariant) has `r
// outlives value(0)` (its reading's longer end) and `value(B) outlives r`; a row reading its lower bounds (contravariant) has `every_∅
// outlives r`, `r outlives` each entry of B's reading and `every_B outlives r` (the two ends of the request with no borrow and of B's,
// ChainCandidate). The gate (Reads) reads the case with every pair binder a borrow, where some case's value or end exists; each entry and
// edge reads its own case; which regions it reads is its callers' admission (Carried, OwnFixed; an enclosing region fixed at its call that
// an admitted value names, at its shorter end: its value outlives it, R7-M357).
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
    // outward (R1-R4; R5 for the nodes already in the graph), queried per target and Semantics case.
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
        // reading, and its meet or, for a lower reading, the request's Ceiling); null where the gate failed (Reads), so no edge.
        private readonly Dictionary<BoundOrigin, (OriginVariance Reading, BoundOrigin? Opposite)?> equated = new(ReferenceEqualityComparer.Instance);
        private readonly List<BoundOrigin> equating = new(); // Equate's work.

        // Per reading: the entries being proven, one range per reader (EntriesOutlive), read by index and removed, as readers nest.
        private readonly List<RegionEntry> entries = new();

        // Per Open: the conditions closed (each equated region's ValueEdge once per condition). Per Close: the conditions whose reached
        // sets are kept, each with its Size (the closure's NodeCount when it ran) and its bitset's Offset in keptReached.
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
        private BorrowPattern fixedBinders; // Per Close: F, the binders its cases take from its borrows (all: that case alone; none: a proof).
        private Koto? carrier; // Per Open: the Closure whose body carries regions (CarriedIn, the one walk); none while a body is being bound.
        private OriginPremiseEnvironment? environment;
        private BoundOrigin target = BoundOrigin.Static;
        private ExecutableBody body;
        private int version;

        internal bool Active => this.environment is not null;

        // Returns the environment; oracles open at once are disposed in the reverse order of opening, as premise environments nest.
        public void Dispose()
        {
            if (this.environment is { } rented)
            {
                this.environment = null;
                binding.ReturnPremises(rented);
            }
        }

        // The closure from `target` under `borrows` over the cases that agree with them on `fixedBinders` (that case alone where every binder
        // is fixed): the Close's readings start again,
        // and the closure is formed unless the live one is the same target's, condition's and case set's on the graph it was formed on
        // (closedAt: no closure, node or edge since), which a new one would equal. A5 asks each edge between two fixed Origins at its
        // head (MirOrigins.Direct), a meet's operands one after another, so a chain of n regions fixed at their calls closes once per
        // head, not once per edge (PLAN G2113: n(n + 5) / 2 closures before, 4.7x the time at n = 800).
        internal void Close(BoundOrigin target, BorrowPattern borrows, BorrowPattern fixedBinders = default)
        {
            var closure = this.Rented().Closure;
            var held = ReferenceEquals(target, this.target) && borrows == this.live && fixedBinders == this.fixedBinders &&
                this.closedAt == (closure.Stamp, closure.NodeCount, closure.EdgeCount);
            this.target = target;
            this.solved.Clear();
            (this.condition, this.keptWords, this.atStatic, this.fixedBinders) = (borrows, 0, null, fixedBinders);
            this.kept.Clear();
            if (held)
            {
                return;
            }

            var from = closure.NodeCount;
            this.targetNode = closure.Node(target, out _);
            this.Equate(from);
            this.CloseUnder(this.condition);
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

        // A5's split (MirOrigins.Split): the Origin a failed fixed source with a solved value is judged as in the Close's case, as Outlives
        // reads a carried region (Table.Floor; SPEC 15.3.6, 15.6.5). None for a source that some case above the Close's does not carry
        // (Carried; `inTurn` as Outlives takes it): there it is a fixed Origin with no premise. `inTurn` then says how the value's operands
        // are reached: in turn through a carried region, and as the source itself through a call's region of this body, whose value's regions
        // the relation names. A source the gate does not pass: its value (row 6's). A row reading its lower bounds: its value in the case. A
        // row reading its upper bounds: value(0) where some entry is present under the condition, each entry then judged under it. Null where
        // the case has no value: the source itself is unproven (PLAN G1667).
        internal BoundOrigin? SplitValue(BoundOrigin source, ref bool inTurn)
        {
            if (this.OwnFixed(source))
            {
                return binding.Table.At(source, this.condition); // R7-M256 (amended): its value in the Close's case.
            }

            if (!this.Carried(source, this.condition, inTurn))
            {
                return null;
            }

            inTurn = true;
            var table = binding.Table;
            if (!this.Reads(source))
            {
                return table.CaseFreeValue(source);
            }

            var floor = table.Floor(source, this.condition);
            return floor.Reading == OriginVariance.Contravariant ? table.At(source, this.condition)
                : Present(floor.Entries, this.condition) ? table.CaseFreeValue(source) : null;
        }

        // Whether some entry of a reading is present under `k` (SPEC 15.6.5; (s2)): a reading with none has no answer (EntriesOutlive) and
        // no value to split (SplitValue).
        private static bool Present(ReadOnlySpan<RegionEntry> entries, BorrowPattern k)
        {
            foreach (var entry in entries)
            {
                if (entry.Condition.PresentIn(k))
                {
                    return true;
                }
            }

            return false;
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

            if (!named && source.Exclusive && AnchorsTopIn(source, this.body))
            {
                return !this.AtStatic(); // SPEC 15.6.5: an exclusive raw anchor of the body that no premise names.
            }

            // A carried region the closure did not reach is its candidate's entries; a region of the body itself or a call's open region
            // (IsOpenStandIn) is its sources; a `let` region with no candidate has no answer in any body (SPEC 15.3.6, 15.2.3), nor has a
            // region of an enclosing body the body does not carry, an enclosing body's
            // local input included (SPEC 15.3.4, 15.6.5: a region variable read only as its value, PLAN G1756). Each region's answer once
            // per Close and condition. A Close whose cases are one pattern of the binders the body varies (F covers them) reads each region
            // carried in that pattern so.
            var isCarried = this.Carried(source, k, inTurn) ||
                ((binding.CarriedIn(source, this.carrier, out var varying) & PatternAt(varying, k)) != 0 && (varying & CaseSet(k, this.fixedBinders).Free).IsNone);
            if (IsLocalRegion(source) && (isCarried || source.IsOpenStandIn || !EnclosingAtom(source, this.body)) && !binding.FixedWithNoCandidate(source))
            {
                if (this.solved.TryGetValue((source, k, inTurn), out var known))
                {
                    return known;
                }

                var (start, lowers) = (this.entries.Count, false);
                if (!isCarried)
                {
                    this.entries.AddRange(binding.LocalRegionSources(source));
                }
                else if (this.Reads(source))
                {
                    // Its floor at `k` (SPEC 15.3.6, 15.6.5; t4d-j3 (s2)), copied: EntriesOutlive reads and removes the range.
                    var floor = binding.Table.Floor(source, k);
                    this.entries.AddRange(floor.Entries);
                    lowers = floor.Reading == OriginVariance.Contravariant;
                }

                var holds = this.EntriesOutlive(start, k, inTurn || isCarried, lowers);
                this.solved[(source, k, inTurn)] = holds;
                return holds;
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

        // A reading's entries, entries[start..]: some is present under `k`, and each outlives the target under `k` joined with its own
        // Condition ((s2); SPEC 15.6.5), or, for one case, each present there; none present no answer. With `any` (a region reading its lower
        // bounds, which outlives each entry) one that does is enough, one absent in the one case none. The range is removed on every exit.
        private bool EntriesOutlive(int start, BorrowPattern k, bool inTurn, bool any)
        {
            binding.OriginProofMetrics?.RegionRead();
            var (end, all) = (this.entries.Count, Present(CollectionsMarshal.AsSpan(this.entries)[start..], k));
            for (var i = start; all && i < end; i++)
            {
                var (origin, at) = this.entries[i];
                all = this.OutlivesWhere(origin, at, k, inTurn, !any);
                if (any && all)
                {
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
            => CaseSet(k, this.fixedBinders) is var (fixd, free) && !at.Less(fixd | free).IsNone ? absent : this.Outlives(origin, k | at, inTurn);

        // Whether the body reads `source` as its candidate (its floor) under the borrows `k` (SPEC 15.6.5, 8.15.2): carried (CarriedIn) in
        // every case above `k`, where the relation holds one proof for them all; reached in turn (`inTurn`), in some case: the region it is
        // an entry of is read in every case above `k`, and in each outlives that entry, whether that case's own candidate names it or a
        // stronger one ("each region that candidate reaches is read in turn").
        private bool Carried(BoundOrigin source, BorrowPattern k, bool inTurn)
            => binding.CarriedIn(source, this.carrier, out var varying) is not 0 and var cases && (inTurn || (PatternsAbove(varying, k) & ~cases) == 0);

        // R7-M256 (amended; SPEC 15.3.6, 15.4.4): whether `origin` is a call's region of this body fixed at its call (FixedAtCall), equated
        // with its value in each case as a carried region is (Equate, ValueEdge: its upper bounds are its call's); in a nested body such a
        // region is read in turn at its shorter end alone (Equate, ValueEdge; R7-M357), its sources at a longer end (R7-M225).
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

        // Closes the target under `k`, first adding each equated region's value edge under `k` where `k` is new in this Open (R5).
        private void CloseUnder(BorrowPattern k)
        {
            var closure = this.environment!.Closure;
            if (!this.closedConditions.Contains(k))
            {
                this.closedConditions.Add(k);
                foreach (var region in this.equated.Keys)
                {
                    this.ValueEdge(region, k);
                }
            }

            (this.live, this.liveSize) = (k, closure.NodeCount);
            closure.Close(this.targetNode, -1, CaseSet(k, this.fixedBinders));
            this.closedAt = (closure.Stamp, closure.NodeCount, closure.EdgeCount);
            binding.OriginProofMetrics?.OracleClosure();
        }

        // R5: an equated region's edges under the borrows `k`, the one producer of value edges: its reading's other end in every case
        // (equated's, with no borrow), and its two ends in that case's request, in that case's direction (Table.Request): a region
        // reading its lower bounds outlives each entry of its floor there (Table.Floor) and is outlived by the request's every-case end
        // (Ceiling) where it has one; any other one's value there outlives it, and it outlives the end with no borrow, or that case's floor
        // meet where that one is none or the variable is another one by case (VariesByCase). None for a region whose gate
        // failed, and none at a `k` where some case above it does not carry the region (Carried) unless it is fixed at its call (below).
        private void ValueEdge(BoundOrigin region, BorrowPattern k)
        {
            var own = this.Carried(region, k, false) || this.OwnFixed(region);
            if (this.equated[region] is not var (reading, opposite) || !(own || binding.FixedAtCall(region)))
            {
                return;
            }

            var node = this.environment!.Closure.Node(region, out _);
            if (!own)
            {
                // An enclosing region fixed at its call that an admitted value names (read in turn, SPEC 15.6.5): its value in `k` outlives
                // it; its longer end stays its sources' (Outlives' source arm; R7-M225 for that end).
                if (binding.Table.Request(region, k).At is { } sources)
                {
                    this.ValueEdge(node, sources, false, k);
                }

                return;
            }

            if (opposite is not null)
            {
                this.ValueEdge(node, opposite, reading != OriginVariance.Contravariant, k);
            }

            var table = binding.Table;
            var (value, every, lowers) = table.Request(region, k);
            if (value is null || lowers)
            {
                var floor = table.Floor(region, k);
                lowers = floor.Reading == OriginVariance.Contravariant;
                for (var i = 0; lowers && i < floor.Entries.Length; i++)
                {
                    this.ValueEdge(node, floor.Entries[i].Origin, true, k);
                }
            }
            else
            {
                this.ValueEdge(node, value, false, k);
            }

            var end = lowers ? every : value is not null && !k.IsNone && (opposite is null || binding.VariesByCase(region)) ? table.Floor(region, k).Meet : null;
            if (end is not null)
            {
                this.ValueEdge(node, end, !lowers, k);
            }

            // A region named that the body carries in this case alone has no edge (Carried): what it outlives here stands for it, as it is read
            // in turn. A call's region names its value's as the relation itself does (SplitValue), which are told nothing more.
            if (!lowers && !this.OwnFixed(region) && (end ?? opposite) is { } named && binding.LowerInTurn(named, k) is var read && !ReferenceEquals(read, named))
            {
                this.ValueEdge(node, read, true, k);
            }
        }

        // One value edge of a region, `node`, and its end `end`, which it outlives (`outlives`) or which outlives it, under `k`.
        private void ValueEdge(int node, BoundOrigin end, bool outlives, BorrowPattern k)
        {
            var other = this.environment!.Closure.Node(end, out _);
            AddPremiseEdge(this.environment, outlives ? node : other, outlives ? other : node, OriginPremiseRule.Value, CaseSet(k, BorrowPattern.None));
        }

        // The gate of a region its callers admit (Carried: a region variable the body carries, CarriedIn; OwnFixed: a call's region of this body
        // fixed at its call, read through its call's sources, SourcesValue; an enclosing region fixed at its call that an admitted value names,
        // at its shorter end, R7-M357), read by its candidate: in the case with every pair binder a borrow
        // it has a value (some case's value implies it) or lower bounds (HasLowerEnds); each entry and edge reads its own case. Not for a value
        // naming a call region still forming (FormingCallRegion), whose bounds the waiting part gives after selection: a nested body meets that
        // region as BU-127's located limit (MirOrigins.NestedLimit; PLAN G936's J2), so the value is not read here. The existence test is a
        // decision of its own, not each read's: it refuses regions whose reads are not empty (RS-1's corpus and the generated sets move without
        // it; R7-M352), every region with no answer yet among them (NoAnswerYet, asserted), whose floor CandidateEntries fills regardless. It
        // goes with the unit that makes it redundant, after RS-6a c3-3 reads the oracle's up-set through RS-6b c2's classes. Which ends of an
        // enclosing region fixed at its call are read (its shorter end, R7-M357; its sources at a longer end, R7-M225, with the source arm's
        // IsOpenStandIn in Outlives) is the admission's, not this gate's.
        private bool Reads(BoundOrigin origin)
        {
            if (binding.Table.At(origin, BorrowPattern.All) is { } value ? binding.FormingCallRegion(value) : !binding.HasLowerEnds(origin, BorrowPattern.All))
            {
                return false;
            }

            Debug.Assert(
                (RegionVariable(origin) || binding.FixedAtCall(origin)) && (binding.FixedAtCall(origin) || !CandidateRegion(origin, binding.Region(origin)) || !binding.NoAnswerYet(origin)),
                "The oracle's gate passed a region its callers do not admit, or one with no answer yet (InternalInvariant; R7-M352).");
            binding.OriginProofMetrics?.RegionRead();
            return true;
        }

        // Each node from `from` on that is a region the body carries with every binder a borrow (CarriedIn; one that case does not carry is
        // carried above no condition) gets its value edges (SPEC 15.3.6's candidate; the header's R5 reading: ValueEdge, at each closed
        // condition), and so does each such region, or region fixed at its call (R7-M357), that value names (O-466 (b)), whether the graph
        // named it before or not. Each region once per Open.
        private void Equate(int from)
        {
            var environment = this.environment!;
            var (closure, table) = (environment.Closure, binding.Table);
            var work = this.equating;
            work.Clear();
            for (var node = from; node < closure.NodeCount; node++)
            {
                if (closure.Origin(node) is { } origin && (this.Carried(origin, BorrowPattern.All, false) || this.OwnFixed(origin)))
                {
                    work.Add(origin);
                }
            }

            while (work.Count != 0)
            {
                var region = work[^1];
                work.RemoveAt(work.Count - 1);
                if (!this.equated.TryAdd(region, null) || !this.Reads(region))
                {
                    continue;
                }

                var floor = table.Floor(region, BorrowPattern.None);
                this.equated[region] = (floor.Reading, floor.Reading == OriginVariance.Contravariant ? table.Ceiling(region, BorrowPattern.None) : floor.Meet);
                for (var i = 0; i < this.closedConditions.Count; i++)
                {
                    this.ValueEdge(region, this.closedConditions[i]);
                }

                for (var i = 0; table.At(region, BorrowPattern.All) is { } value && i < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); i++)
                {
                    var atom = value.Kind == OriginKind.Intersection ? value.Operands[i] : value;
                    if ((this.Carried(atom, BorrowPattern.All, false) || binding.FixedAtCall(atom)) && !this.equated.ContainsKey(atom))
                    {
                        work.Add(atom);
                    }
                }
            }
        }

        private OriginPremiseEnvironment Rented()
            => this.environment is { } rented && this.version == binding.originStateVersion ? rented
                : throw new InvalidOperationException("A body's fixed-fixed oracle is used after its disposal or after a change of Origin state.");
    }
}
