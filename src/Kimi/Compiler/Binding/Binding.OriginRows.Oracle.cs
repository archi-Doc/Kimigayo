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
// entries (CandidateEntries, behind Value), a region of the body itself and a call's open region (IsOpenStandIn) as their sources (BU-127's
// each-bound reading; at Final SolvedStatic asks it for a call's open region only, R7-O2 A1+A2, removed with PLAN G936's late solve): some
// entry present in the reading's condition, each outliving the target under that condition joined with its own (SPEC 15.6.5; t4d-j3 (s2));
// each condition a reading states is closed once per Close from the target, its reached set kept at its size. A5's split reads a failed
// carried source as that reading in the Close's case (SplitValue; PLAN G1667). A Close of one case (a refusal, MirOrigins.AtStatic;
// R7-M319) reads a region carried in B's case as its value there, the entries present there alone, where a proof asks every case above
// B; no value edge is formed for one case. A carried region's value edges read the region graph in the
// closed condition's case (t4d-j3 R5), in the direction of its candidate's reading (CandidateEntries), and have one producer, ValueEdge,
// under each closed B above which every case carries it: a row reading its upper bounds (covariant) has `r outlives value(0)` (its
// reading's longer end) and `value(~B) outlives r`; a row reading its lower bounds (contravariant) has `every_∅ outlives r`, `r outlives
// L_B` and `every_B outlives r` (LowerEnds' two ends of the request with no borrow and of B's, an `every` end only where it is proven to
// outlive what r must outlive, CheckedEnd). The gate reads the case with every pair binder a borrow (Value), where some case's value
// exists; each entry and edge reads its own case.
// RS-F1b (PLAN G1904; design-p1 §3.4, design-c2rec §1): a carried region whose request has a limited case (LimitedCases) has its value
// edges and carried entry under the condition bit λ, outside the pair binders (a body with 64 has none: each answer reading a limited case
// then names it), and a Close reads B|λ, dev's premises. An answer that holds under B|λ and not under B names in Limits the limited regions
// whose λ edge reached a node the B closure did not, or whose λ entry held in the Close (each once, as the Open's λ edges; a memoized
// answer adds none), less those whose binder holds a recorded Binding failure
// (that record stands for the region, UnboundCause's binder arm); it records nothing: each reader records them (MirOrigins.Derives,
// SolvedStatic). Output: Outlives' bool and Limits.
// Must not: be used after its disposal or after a change of Origin state (an InvalidOperationException).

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
        private readonly Dictionary<(BoundOrigin Region, ulong Condition, bool InTurn), bool> solved = new(); // Per Close: a region's answer per condition and reading.
        private readonly List<(BoundOrigin Region, int Longer, ulong Condition)> lambdaEdges = new(); // Per Open: each λ edge's region and longer end.
        private readonly List<BoundOrigin> lambdaReads = new(); // Per Close: the carried regions whose λ entry held, each once.
        private readonly List<BoundOrigin> limits = new(); // The last Outlives answer's Limits.

        // Per Open: the regions read as values, with their reading and its other end in every case (CandidateEntries); null where the gate
        // failed (Value), so no edge.
        private readonly Dictionary<BoundOrigin, (OriginVariance Reading, BoundOrigin? Opposite, LimitedCases Limited)?> equated = new(ReferenceEqualityComparer.Instance);
        private readonly List<BoundOrigin> equating = new(); // Equate's work.

        // Per reading: the entries being proven, one range per reader (EntriesOutlive), read by index and removed, as readers nest.
        private readonly List<RegionEntry> entries = new();

        // Per Open: the conditions closed (each equated region's ValueEdge once per condition). Per Close: the conditions whose reached
        // sets are kept, each with its Size (the closure's NodeCount when it ran) and its bitset's Offset in keptReached.
        private readonly List<ulong> closedConditions = new();
        private readonly List<(ulong Condition, int Size, int Offset)> kept = new();
        private ulong[] keptReached = [];
        private int keptWords;
        private ulong condition; // The Close's borrows B.
        private ulong live; // The condition the closure's stamp holds, of size liveSize.
        private int liveSize;
        private ulong mask; // The body's pair binders (R5: ~B masked to them).
        private ulong lambda; // λ, the bit above them (none with 64).
        private int targetNode;
        private (int Stamp, int Nodes, int Edges) closedAt = (-1, 0, 0); // The graph and closure the live condition's closure left (CloseUnder).
        private bool? atStatic; // Per Close: whether the target is at `static` (AtStatic).
        private bool oneCase; // Per Close: it asks of its borrows' case alone (a refusal), not of every case above them (a proof).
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

        // The closure from `target` under the borrows `caseBits` (of that case alone where `oneCase`): the Close's readings start again,
        // and the closure is formed unless the live one is the same target's, condition's and case's on the graph it was formed on
        // (closedAt: no closure, node or edge since), which a new one would equal. A5 asks each edge between two fixed Origins at its
        // head (MirOrigins.Direct), a meet's operands one after another, so a chain of n regions fixed at their calls closes once per
        // head, not once per edge (PLAN G2113: n(n + 5) / 2 closures before, 4.7x the time at n = 800).
        internal void Close(BoundOrigin target, ulong caseBits, bool oneCase = false)
        {
            var closure = this.Rented().Closure;
            var held = ReferenceEquals(target, this.target) && (caseBits | this.lambda) == this.live && oneCase == this.oneCase &&
                this.closedAt == (closure.Stamp, closure.NodeCount, closure.EdgeCount);
            this.target = target;
            this.solved.Clear();
            this.lambdaReads.Clear();
            (this.condition, this.keptWords, this.atStatic, this.oneCase) = (caseBits | this.lambda, 0, null, oneCase);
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
            this.lambdaEdges.Clear();
            this.closedAt = (-1, 0, 0);
            this.mask = binding.PairBinderMask(root);
            this.lambda = this.mask == ulong.MaxValue ? 0 : 1UL << 63;
            this.carrier = binding.formingBody.IsBody ? null : body.Definition?.Declaration;
            binding.CollectOriginResolvers(this.environment);
            binding.ExtractOriginPremises(this.environment, root);
            this.Equate(0);
            this.version = binding.originStateVersion;
            return this;
        }

        // The limited regions the last Outlives answer held only by (the header's RS-F1b), each to be recorded by its reader at its binder.
        internal ReadOnlySpan<BoundOrigin> Limits => CollectionsMarshal.AsSpan(this.limits);

        // Whether `source` outlives the target under B|λ, dev's answer; one that holds only by a limited case sets Limits (the header): with
        // no λ edge in the Open and no λ entry held in the Close, B|λ's answer is B's. `inTurn`: A5's split reached `source` as an operand of
        // a carried region's value (Carried).
        internal bool Outlives(BoundOrigin source, bool inTurn = false)
        {
            this.limits.Clear();
            if (!this.Outlives(source, this.condition, inTurn))
            {
                return false;
            }

            var b = this.condition & ~this.lambda;
            if (this.lambdaEdges.Count == 0 && this.lambdaReads.Count == 0)
            {
                return true;
            }

            if (this.lambda != 0 && this.Outlives(source, b, inTurn))
            {
                return true;
            }

            _ = this.Closed(b);
            foreach (var (region, longer, edge) in this.lambdaEdges)
            {
                if ((this.lambda == 0 || !this.ReachedIn(longer, b)) && this.ReachedUnderLambda(longer, edge))
                {
                    this.AddLimit(region);
                }
            }

            foreach (var read in this.lambdaReads)
            {
                this.AddLimit(read);
            }

            return true;
        }

        // A5's split (MirOrigins.Split): the Origin a failed fixed source with a solved value is judged as in the Close's case, as Outlives
        // reads a carried region (CarriedReading; SPEC 15.3.6, 15.6.5). None for a source that some case above the Close's does not carry
        // (Carried; `inTurn` as Outlives takes it): there it is a fixed Origin with no premise. `inTurn` then says how the value's operands
        // are reached: in turn through a carried region, and as the source itself through a call's region of this body, whose value's regions
        // the relation names. A source the gate does not pass: its value (row 6's). A row reading its lower bound: its value in the case. A
        // row reading its upper bounds: value(0) where some entry is present under the condition, each entry then judged under it. Null where
        // the case has no value: the source itself is unproven (PLAN G1667).
        internal BoundOrigin? SplitValue(BoundOrigin source, ref bool inTurn)
        {
            if (this.OwnFixed(source))
            {
                return binding.RegionValue(source, ~this.condition & this.mask).Value; // R7-M256 (amended): its value in the Close's case.
            }

            if (!this.Carried(source, this.condition, inTurn))
            {
                return null;
            }

            inTurn = true;
            var start = this.entries.Count;
            var value = this.CarriedReading(source, this.condition, out _) switch
            {
                null => binding.RegionValue(source),
                OriginVariance.Contravariant => this.entries.Count > start ? this.entries[start].Origin : null,
                _ => this.Present(start, this.condition) ? binding.RegionValue(source) : null,
            };
            this.entries.RemoveRange(start, this.entries.Count - start);
            return value;
        }

        // Outlives under the condition `k`, the Close's borrows joined with the Conditions of the entries read on the way ((s2)); `inTurn`:
        // `source` is reached as an entry of a carried region's reading, not named by the relation (Carried).
        private bool Outlives(BoundOrigin source, ulong k, bool inTurn)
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
            // per Close and condition. A Close of one case reads each region carried there so.
            var isCarried = this.Carried(source, k, inTurn) ||
                (this.oneCase && (binding.CarriedIn(source, this.carrier, out var varying) & PatternAt(varying, k)) != 0);
            if (IsLocalRegion(source) && (isCarried || source.IsOpenStandIn || !EnclosingAtom(source, this.body)) && !binding.FixedWithNoCandidate(source))
            {
                if (this.solved.TryGetValue((source, k, inTurn), out var known))
                {
                    return known; // its λ read, if any, is the Close's (lambdaReads)
                }

                var (start, limited) = (this.entries.Count, false);
                if (!isCarried)
                {
                    this.entries.AddRange(binding.LocalRegionSources(source));
                }
                else
                {
                    _ = this.CarriedReading(source, k, out limited);
                }

                var holds = this.EntriesOutlive(start, k, inTurn || isCarried);
                if (holds && limited && !this.lambdaReads.Contains(source))
                {
                    this.lambdaReads.Add(source);
                }

                this.solved[(source, k, inTurn)] = holds;
                return holds;
            }

            if (source.Kind != OriginKind.Intersection)
            {
                return false; // No premise names it.
            }

            // A meet outlives the target exactly where each operand does, one the graph names too: an operand carried in some cases alone has
            // no edge in the others (ValueEdge), so a closure that does not reach the meet does not decide it (lo3-long-v).
            for (var i = 0; i < source.Operands.Count; i++)
            {
                if (!this.Outlives(source.Operands[i], k, inTurn))
                {
                    return false;
                }
            }

            return true;
        }

        // A reading's entries, entries[start..]: some is present under `k`, and each outlives the target under `k` joined with its own
        // Condition ((s2); SPEC 15.6.5), or, for one case, each present there; none present no answer. The range is removed on every exit.
        private bool EntriesOutlive(int start, ulong k, bool inTurn)
        {
            binding.OriginProofMetrics?.RegionRead();
            var (end, all) = (this.entries.Count, this.Present(start, k));
            for (var i = start; all && i < end; i++)
            {
                var (origin, at) = this.entries[i];
                all = (this.oneCase && !RegionEntry.PresentIn(at, k)) || this.Outlives(origin, k | at, inTurn);
            }

            this.entries.RemoveRange(start, end - start);
            return all;
        }

        // Whether some entry of a reading's range, entries[start..], is present under `k` (SPEC 15.6.5; (s2)): a reading with none has no
        // answer (EntriesOutlive) and no value to split (SplitValue).
        private bool Present(int start, ulong k)
        {
            for (var i = start; i < this.entries.Count; i++)
            {
                if (RegionEntry.PresentIn(this.entries[i].Condition, k))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether the body reads `source` as its candidate (CarriedReading) under the borrows `k` (SPEC 15.6.5, 8.15.2): carried (CarriedIn) in
        // every case above `k`, where the relation holds one proof for them all; reached in turn (`inTurn`), in some case: the region it is
        // an entry of is read in every case above `k`, and in each outlives that entry, whether that case's own candidate names it or a
        // stronger one ("each region that candidate reaches is read in turn").
        private bool Carried(BoundOrigin source, ulong k, bool inTurn)
            => binding.CarriedIn(source, this.carrier, out var varying) is not 0 and var cases && (inTurn || (PatternsAbove(varying, k) & ~cases) == 0);

        // R7-M256 (amended; SPEC 15.3.6, 15.4.4): whether `origin` is a call's region of this body fixed at its call (FixedAtCall), equated
        // with its value in each case as a carried region is (Equate, ValueEdge: its upper bounds are its call's); in a nested body it keeps
        // R7-M225's reading (its sources at a longer end, no premise at a shorter one).
        private bool OwnFixed(BoundOrigin origin) => binding.FixedAtCall(origin) && !EnclosingAtom(origin, this.body);

        // A carried region's candidate in the case of the borrows `k` (SPEC 15.3.6, 15.6.5; t4d-j3 (s2)): its entries appended to `entries`
        // (CandidateEntries at `~k & mask`; the caller removes its range) and its reading, or null, appending none, where the gate fails
        // (Value). The oracle's one reading of a carried region: Outlives' carried arm and A5's split (SplitValue) read it, each over the
        // request's cases; a request with a limited case (`limited`) has its entries under λ (the header's RS-F1b).
        private OriginVariance? CarriedReading(BoundOrigin source, ulong k, out bool limited)
        {
            limited = false;
            if (this.Value(source) is null)
            {
                return null;
            }

            var start = this.entries.Count;
            var (reading, _, cases) = binding.CandidateEntries(source, ~k & this.mask, this.entries);
            limited = cases != LimitedCases.None;
            for (var i = start; limited && i < this.entries.Count; i++)
            {
                this.entries[i] = this.entries[i] with { Condition = this.entries[i].Condition | this.lambda };
            }

            return reading;
        }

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

        // Whether `node` is below `k`'s closure's size and reached there (Closed, Reached).
        private bool ReachedIn(int node, ulong k) => node < this.Closed(k) && this.Reached(node, k);

        // Whether a closure of this Close whose condition holds a λ edge's `edge` (so λ) reached its longer end `node` (kept or live).
        private bool ReachedUnderLambda(int node, ulong edge)
        {
            foreach (var (k, _, _) in this.kept)
            {
                if (RegionEntry.PresentIn(edge, k) && this.ReachedIn(node, k))
                {
                    return true;
                }
            }

            return RegionEntry.PresentIn(edge, this.live) && this.ReachedIn(node, this.live);
        }

        // Adds a limited region to Limits once, unless its binder holds a recorded Binding failure, which stands for it (design-c2rec D6).
        private void AddLimit(BoundOrigin region)
        {
            if (!this.limits.Contains(region) && binding.RecordedFailure(region.Binder!) == BindingFailure.None)
            {
                this.limits.Add(region);
            }
        }

        // The size of `k`'s closure from the target in this Close, closing it first where no reading stated it yet: the live condition's
        // reached set is kept before the closure's stamp moves (the oracle's closures never stop early, so its reached nodes are the
        // last closure's insertions).
        private int Closed(ulong k)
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
        private bool Reached(int node, ulong k)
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
        private void CloseUnder(ulong k)
        {
            var closure = this.environment!.Closure;
            if (!this.closedConditions.Contains(k & ~this.lambda))
            {
                this.closedConditions.Add(k & ~this.lambda);
                foreach (var region in this.equated.Keys)
                {
                    this.ValueEdge(region, k & ~this.lambda);
                }
            }

            (this.live, this.liveSize) = (k, closure.NodeCount);
            closure.Close(this.targetNode, -1, k, owners: this.oneCase ? ~k : 0);
            this.closedAt = (closure.Stamp, closure.NodeCount, closure.EdgeCount);
            binding.OriginProofMetrics?.OracleClosure();
        }

        // R5: an equated region's edges under the borrows `k`, the one producer of value edges: its reading's other end in every case
        // (CandidateEntries' `Opposite`), which a row reading its lower bounds is outlived by and any other row outlives, and its ends in that
        // case's request (RegionValue(region, ~k)): a row reading its lower bounds outlives its value there and is outlived by the request's
        // every-case end where it has one (LowerEnds' `every`); any other row's value there outlives it. None for a region whose gate
        // failed, and none at a `k` where some case above it does not carry the region (Carried). `k` holds no λ; a request with a limited
        // case has its edges under k|λ (the header's RS-F1b).
        private void ValueEdge(BoundOrigin region, ulong k)
        {
            if (this.equated[region] is not var (reading, opposite, limitedOpposite) || !(this.Carried(region, k, false) || this.OwnFixed(region)))
            {
                return;
            }

            var lower = reading == OriginVariance.Contravariant;
            var node = this.environment!.Closure.Node(region, out _);
            if (opposite is not null)
            {
                this.ValueEdge(region, node, opposite, !lower, k, limitedOpposite);
            }

            if (binding.RegionValue(region, ~k & this.mask) is ({ } value, var every, var limited))
            {
                this.ValueEdge(region, node, value, lower, k, limited);
                if (lower && every is not null)
                {
                    this.ValueEdge(region, node, every, false, k, limited);
                }
            }
        }

        // One value edge of `region`, `node`, and its end `end`, which it outlives (`outlives`) or which outlives it, under `k`, or under
        // k|λ, kept in lambdaEdges, where the end's request has a limited case.
        private void ValueEdge(BoundOrigin region, int node, BoundOrigin end, bool outlives, ulong k, LimitedCases limited)
        {
            var other = this.environment!.Closure.Node(end, out _);
            var (longer, shorter) = outlives ? (node, other) : (other, node);
            if (limited != LimitedCases.None)
            {
                k |= this.lambda;
                this.lambdaEdges.Add((region, longer, k));
            }

            AddPremiseEdge(this.environment, longer, shorter, OriginPremiseRule.Value, k);
        }

        // A region slot's value in the case with every pair binder a borrow (RegionValue(origin, 0)), read where the body carries it or a
        // carried value names it: some case's value exists (LowerEnds: any L_k implies the case with every binder a borrow); each entry and
        // edge reads its own case; its `Limited` is not read: the all-borrows request has no limited case while `Bounded` is case-free
        // (design-p1 §1; RS-5 re-checks). Null without one, and for a value naming a call region still forming (FormingCallRegion), whose bounds
        // the waiting part gives after selection: a nested body meets that region as BU-127's located limit (MirOrigins.NestedLimit; PLAN
        // G936's J2), so the value is not read here.
        private BoundOrigin? Value(BoundOrigin origin)
        {
            if ((!RegionVariable(origin) && !this.OwnFixed(origin)) || binding.RegionValue(origin, 0).Value is not { } value || binding.FormingCallRegion(value))
            {
                return null;
            }

            binding.OriginProofMetrics?.RegionRead();
            return value;
        }

        // Each node from `from` on that is a region the body carries with every binder a borrow (CarriedIn; one that case does not carry is
        // carried above no condition) gets its value edges (SPEC 15.3.6's candidate; the header's R5 reading: ValueEdge, at each closed
        // condition), and so does each such region that value names (O-466 (b)), whether the graph named it before or not. Each region once
        // per Open.
        private void Equate(int from)
        {
            var environment = this.environment!;
            var closure = environment.Closure;
            var work = this.equating;
            work.Clear();
            for (var node = from; node < closure.NodeCount; node++)
            {
                if (closure.Origin(node) is { } origin && (this.Carried(origin, ulong.MaxValue, false) || this.OwnFixed(origin)))
                {
                    work.Add(origin);
                }
            }

            while (work.Count != 0)
            {
                var region = work[^1];
                work.RemoveAt(work.Count - 1);
                if (!this.equated.TryAdd(region, null) || this.Value(region) is not { } value)
                {
                    continue;
                }

                var start = this.entries.Count;
                this.equated[region] = binding.CandidateEntries(region, this.mask, this.entries);
                this.entries.RemoveRange(start, this.entries.Count - start);
                for (var i = 0; i < this.closedConditions.Count; i++)
                {
                    this.ValueEdge(region, this.closedConditions[i]);
                }

                for (var i = 0; i < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); i++)
                {
                    var atom = value.Kind == OriginKind.Intersection ? value.Operands[i] : value;
                    if (this.Carried(atom, ulong.MaxValue, false) && !this.equated.ContainsKey(atom))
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
