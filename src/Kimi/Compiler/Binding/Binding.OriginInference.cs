// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Origin inference of a call's or a contract comparison's per-call Origins (SPEC 15.3.6, 10.5; DECISIONS BU-221).
// - Responsibility: the solve's bounds and variables (OriginInference: CollectOriginInference, CollectDeclaredRelations), their
//   candidates in a fixpoint by the solve's reading of SPEC 15.3.6's table (RowCandidate, with its two departures until PLAN G1208)
//   with the strongest lower bound (StrongestLowerBound, which a local region's candidate shares), the representatives of variables
//   without a principal solution, J2's waited variables, a call's case-limited variables (CollectCaseLimits, R7-M256), the variables
//   that the callee's relations and its declared Types' clauses make `static` (SPEC 15.3.6, the owner's O-835 (A): CloseStatics, which a
//   construction and a local declaration share), and, outside a selection, the judgment of each bound. Hold reads a bound that is
//   another variable at its candidate, in turn (Edges, Reads, Takes; PLAN G2342), solves an every-case outlives cycle as one (WalkClass), and
//   holds a skeleton slot variable that reaches no candidate at a local region of its own, one per class (OwnRegion).
// - Inputs: the callee's or the required signature, the actual Types, the use's premises (ProvesOriginOutlives at the use).
// - Outputs: the solution (`origins`, `inputs`, a call's slot values, where one held at its own region is the slot variable itself:
//   SlotValue's fallback), the solve's failure (OriginInference.Failure), at a call's opening its
//   case-limited variables (OriginInference.CaseLimited, which CollectCaseLimits adds to the opening's waiting set), and the
//   variables whose value is no Semantics case's own, the fold's or the departure's (OriginInference.Folded, which step five's
//   per-case read reads), the variables made `static` with the clause that fixed each (OriginInference.Statics, which
//   RecordOpenings publishes as LocalRegion.StaticClause), and the failed equalities (OriginInference.Marked, BU-241), written before any
//   value is read, with a call's value for each class whose partners are apart (OriginInference.Fixed) and what a check over one reads in its
//   place (Ends: the fixed partners of its class), which the selected call's checks read (OweOverMarks; R7-M617).
// - Invariants: a candidate depends neither on the order of the bounds nor on that of the variables, except through RowCandidate's
//   departure (PLAN G1208), which a reading takes before a variable read later has a value, and so Folded's departure entries, whose
//   readings G944's mark records (tw-g944-dep-order-i and -dep-order2-i, tw-g944-fold-order-v and -fold-order2-v); a selection
//   judges no bound; a solve state is never shared (PLAN G1078): one per solve, or one per candidate of one call evaluation
//   (CallEvaluation.Inferences, SlotSolution.Kept), kept across that candidate's runs; it is rented clean (RentInference) and returned
//   clean (ReturnInference) when its solve or its evaluation ends, so no opening or mark of another solve, evaluation or pass is read.
// - Prohibitions: no record; no state beyond the solve's own.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // PLAN G1078: the clean solve states not in use (RentInference, ReturnInference) and the slots that keep a call's states
    // (CallEvaluation.Inferences, a Case construction's or a value call's one slot; ReturnInferences).
    private readonly Stack<OriginInference> inferencePool = new();
    private readonly ScratchBuffers<OriginInference?> inferenceScratch = new();

    // CloseStatics' clauses of a construction (JoinOwnerBounds) or a local declaration (SubstituteOriginEqualities), a nested one's above
    // them, and the ends they make `static` (as OriginInference.StaticClauses and Statics are a call's), read at once.
    private readonly List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> staticClauses = new();
    private readonly Dictionary<BoundOrigin, Koto?> statics = new(ReferenceEqualityComparer.Instance);

    // CollectCaseLimits' taking cases of the bounds between a call's own variables (CallTakingCases), by bound: each bound's Conditions,
    // from its first index (`Taken`), kept across runs.
    private readonly List<BorrowPattern> takingCases = new();
    private readonly List<(int Bound, int First, int Upper, int End)> takingBounds = new(); // TakeCallBounds: each asked relation, its upper side's least cases (First..Upper) and its lower side's (Upper..End) in takingCases.

    // CloseEqualities' scratch, kept with its capacity: the ends of one local declaration's clauses by number (equalityNumbers, equalityEnds),
    // their arcs (`From outlives To`), their lists (equalityLists: n + 1 starts, then the targets), six numbers per end (equalityState: the
    // answer, then Tarjan's index, low, stack, call stack and next arc, reused by a meet's walks) and each end's value under the declaration's
    // own relations alone (equalityOwn).
    private readonly Dictionary<BoundOrigin, int> equalityNumbers = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundOrigin> equalityEnds = new();
    private readonly List<(int From, int To)> equalityArcs = new();
    private readonly List<int> equalityOwn = new();
    private int[] equalityLists = [];
    private int[] equalityState = [];

    // SPEC 15.3.6 ("Equalities of a local declaration or call"), 15.2.3 (the owner's O-835 (A)): `statics` becomes `static` and the ends
    // that `clauses` (`Longer outlives Shorter`: the relations of one local declaration, call or construction and the clauses that its
    // declared Types publish, from `start` on) put above it, directly or through one another, a meet once each operand is: each is equal to
    // `static`, as by a written equality. Never a borrow layer's relation nor an argument's bound; the clauses stay obligations. Each end
    // keeps the clause that put it there, which a fit to it relates (LocalRegion.StaticClause; SPEC 23.1).
    private static void CloseStatics(Dictionary<BoundOrigin, Koto?> statics, List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> clauses, int start)
    {
        statics.Clear();
        for (var grown = statics.TryAdd(BoundOrigin.Static, null) && clauses.Count > start; grown;)
        {
            grown = false;
            for (var i = start; i < clauses.Count; i++)
            {
                grown |= Holds(clauses[i].Shorter) && statics.TryAdd(clauses[i].Longer, clauses[i].Clause);
            }
        }

        bool Holds(BoundOrigin end)
        {
            for (var i = 0; end.Kind == OriginKind.Intersection && i < end.Operands.Count; i++)
            {
                if (!statics.ContainsKey(end.Operands[i]))
                {
                    return false;
                }
            }

            return end.Kind == OriginKind.Intersection || statics.ContainsKey(end);
        }
    }

    // A relation for CloseStatics, `longer outlives shorter` stated by `clause`, both ways for an equality; a meet at the longer end is
    // its operands, each of which outlives the shorter end exactly when the meet does (SPEC 15.3.6).
    private static void AddStaticClause(List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> clauses, BoundOrigin longer, BoundOrigin shorter, bool equality, Koto? clause)
    {
        Add(clauses, longer, shorter, clause);
        if (equality)
        {
            Add(clauses, shorter, longer, clause);
        }

        static void Add(List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> clauses, BoundOrigin longer, BoundOrigin shorter, Koto? clause)
        {
            for (var i = 0; i < (longer.Kind == OriginKind.Intersection ? longer.Operands.Count : 1); i++)
            {
                clauses.Add((longer.Kind == OriginKind.Intersection ? longer.Operands[i] : longer, shorter, clause));
            }
        }
    }

    // SPEC 15.3.6 (the owner's O-835 (A)): the clause of a premise that a declared Type publishes at a call, `bound` (CallBound), in every
    // case, for the solve's CloseStatics (OriginInference.StaticClauses); an own end is none but `static` or a slot variable.
    private static void AddPremiseClause(OriginInference inference, in WellFormedPremise premise, (BoundOrigin Longer, bool LongerOwn, BoundOrigin Shorter, bool ShorterOwn) bound)
    {
        if (premise.Clause is not null && premise.Condition.IsNone && (!bound.LongerOwn || inference.NamesSlotVariable(bound.Longer)) && (!bound.ShorterOwn || bound.Shorter.Kind == OriginKind.Static))
        {
            AddStaticClause(inference.StaticClauses, bound.Longer, bound.Shorter, premise.Equality, premise.Clause);
        }
    }

    // The failure of a solve's bound under its source (OriginInference.Bounds): a declared clause, else a member's position, else a result
    // premise, which states no equality.
    private static ComparisonFailure BoundFailure(
        OriginInference inference, byte member, Koto? clause, BoundOrigin longer, BoundOrigin shorter, bool equality)
    {
        var kind = ComparisonFailureKind.ResultPremise;
        if (inference.IsResultPremise(clause))
        {
            (clause, equality) = (null, false);
        }
        else if (clause is not null)
        {
            kind = ComparisonFailureKind.Clause;
        }
        else if (member != 0)
        {
            kind = ComparisonFailureKind.Origin;
        }

        return new(kind, longer, shorter, equality, inference.Comparison) { Clause = clause, Path = member, Depth = (byte)(member == 0 ? 0 : 1) };
    }

    // A solve variable's row (SPEC 15.3.6): its polarity's bits (OriginInference.Variables: 1 a position giving an upper bound, 2 one giving
    // a lower bound) are OriginVariance's values, both Invariant, neither Unused.
    private static OriginVariance SolveRow(int polarity) => (OriginVariance)polarity;

    // SPEC 10.8, 15.6.4 step 3 (the owner's O-831 (B)): whether a conformance's Origin condition, `longer outlives shorter`, bounds none of a
    // solve's Origins: one over a Type argument's Origins is checked against the solution that ordinary inference determines and never
    // shortens it. Its readers: the bounds of a solve (CollectDeclaredRelations, BoundingEvidence, a struct's and an enum's construction:
    // JoinOwnerBounds, Enums).
    private static bool BoundsNone(BoundOrigin longer, BoundOrigin shorter) => HoldsOwnedAtom(longer) || HoldsOwnedAtom(shorter);

    // Whether an Origin is or holds an abstract Type's owned atom (SPEC 15.2.3; OwnedOrigin), itself or a meet's operand: a fixed Origin of
    // the use (BoundOrigins, the solve's Conditional, CallBound).
    private static bool HoldsOwnedAtom(BoundOrigin origin)
    {
        if (origin.IsOwned)
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (HoldsOwnedAtom(origin.Operands[i]))
            {
                return true;
            }
        }

        return false;
    }

    // SolveOriginInferenceInSession's value of a variable: a call's slot variable is the solve's third kind of variable, valued in the
    // per-solve span (R1.3 (e) 4: one index space).
    private static BoundOrigin? SolvedValue(BoundOrigin origin, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
    {
        if (IsSlotVariable(origin))
        {
            return slotValues[SlotVariableIndex(origin, slotValues)];
        }

        var values = origin.Kind == OriginKind.Parameter ? origins : inputs;
        return values[VariableIndex(origin, values)];
    }

    // SPEC 15.3.6, 15.6.4 step 1: whether `origin` is one that a solve of `binder` values in the binder's own spans: its Origin parameter or
    // per-call input with a slot of 0 and up (VariableIndex, OriginNameIndex). The one test of a binder's own variable, for the solve, its
    // evidence and its openings; the clause that made an end `static` is published for a pair's `o` too (RecordOpenings). A rigid atom of the binder is a fixed Origin of the solve (a required side opened with the
    // binder's own syntax, RR-1 c2 design 3.2), and so is a pair's outer Origin (PairOuterOrigin, a negative slot): one Origin of the
    // callee's body per pair binder, which a call reads through the pair's Type argument (SPEC 8.1.1, PairOuterImage; PLAN G2758).
    private static bool IsOwnVariable(BoundOrigin origin, Koto binder)
        => origin is { Kind: OriginKind.Parameter or OriginKind.Input, IsRigid: false, Slot: >= 0 } && ReferenceEquals(origin.Binder, binder);

    // An own variable's index in its solve's span (IsOwnVariable admits a slot of 0 and up), which the caller makes as wide as the binder's
    // Origins (CallOriginCount) or per-call inputs (InputOriginCount), so a slot past either end is a broken contract (PLAN G2758), as a
    // slot variable's is (SlotVariableIndex).
    private static int VariableIndex(BoundOrigin origin, ReadOnlySpan<BoundOrigin> values)
        => (uint)origin.Slot < (uint)values.Length ? origin.Slot
            : throw new InvalidOperationException("A variable of the call solve is read and written only within its span (InternalInvariant; OriginInference.IsVariable).");

    // SPEC 15.3.6 ("an equality that follows from its attached Origin relations and the Origin conditions that the declared Types ... publish ..., taken
    // together"), 15.3.x ("Published conditions": proven at each use; the owner's O-757 (A), O-819 (B)), 15.6.5 (the owner's O-1042 (A)): a local
    // declaration's clauses closed over each other (CloseEqualitySets), first its own relations alone (`clauses` from `start` to `written`), then with
    // the conditions its declared Types publish (to the end). Answers, for each end, the value that fixes it: a set's value with the published
    // conditions where that value is another declaration's inferred region ("a region that the declaration makes equal to another inferred region
    // remains that region") or the own relations alone fix none; otherwise their value; -1 in a set of open slots alone, where two that one clause
    // relates are equal, appended to the declaration's Equal (FixDeclaredRegions records them as written ones). The record's site is decided apart
    // from that value: where only a published condition makes the set inconsistent, that condition fails at its use, the condition related, and a
    // written clause fails alone only where the written relations alone conflict, in any clause order. So a written clause of an own set with ONE
    // fixed Origin, which holds under that own value (an own set with two may conflict alone: its clauses record at the clause), while its slots
    // take another value, is appended to ProvenAtUse with the first published clause that joins that set to another and the use of the Type that
    // publishes it (LocalClauseRow). A call and a construction need none: their solve joins such slots as one variable. Not reentrant: the answer
    // is read before the next declaration's.
    private ReadOnlySpan<int> CloseEqualities(List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> clauses, int start, int written, OriginDeclaration declaration)
    {
        var any = false;
        for (var i = start; !any && i < clauses.Count; i++)
        {
            any = clauses[i].Longer.Kind == OriginKind.Unbound || clauses[i].Shorter.Kind == OriginKind.Unbound;
        }

        this.equalityNumbers.Clear();
        this.equalityEnds.Clear();
        this.equalityArcs.Clear();
        this.equalityOwn.Clear();
        for (var i = start; any && i < clauses.Count; i++)
        {
            if (i == written)
            {
                var own = this.CloseEqualitySets();
                for (var e = 0; e < own; e++)
                {
                    this.equalityOwn.Add(this.equalityState[own + this.equalityState[e]]);
                }
            }

            this.equalityArcs.Add((this.EqualityEnd(clauses[i].Longer), this.EqualityEnd(clauses[i].Shorter)));
        }

        var n = this.CloseEqualitySets();
        var answer = this.equalityState.AsSpan(0, n);
        var index = this.equalityState.AsSpan(n, n);
        for (var i = start; i < clauses.Count && n != 0; i++)
        {
            var (longer, shorter) = (this.equalityNumbers[clauses[i].Longer], this.equalityNumbers[clauses[i].Shorter]);
            if (longer != shorter && answer[longer] == answer[shorter] && index[answer[longer]] < 0 &&
                clauses[i].Longer.Kind == OriginKind.Unbound && clauses[i].Shorter.Kind == OriginKind.Unbound)
            {
                declaration.Equal.Add((clauses[i].Longer, clauses[i].Shorter));
            }
        }

        for (var i = 0; i < n; i++)
        {
            var value = index[answer[i]];
            answer[i] = value >= 0 && this.equalityEnds[value].Kind != OriginKind.Inference && this.Own(i) >= 0 ? this.Own(i) : value;
        }

        // The record's site, from the scratch past the answers: each own value's count of fixed Origins, ends proven equal in every case
        // being one (SPEC 15.2.2, 15.6.1; more than one: the written relations alone may conflict, so every clause of that set records at
        // the clause) and the first published clause with a use that joins its own set to another of the same set (one pass). A written
        // clause of an own set with one fixed Origin holds under the own value; where its slot takes another value, its site is published
        // once (ProveAtUse keeps the first of a clause's arcs).
        var fixedEnds = this.equalityState.AsSpan(n, n);
        var bridge = this.equalityState.AsSpan(2 * n, n);
        fixedEnds.Clear();
        bridge.Fill(-1);
        for (var e = 0; e < this.equalityOwn.Count; e++)
        {
            if (this.Own(e) >= 0 && this.equalityEnds[e].Kind != OriginKind.Unbound && (this.Own(e) == e || !(Proves(this.Own(e), e) && Proves(e, this.Own(e)))))
            {
                fixedEnds[this.Own(e)]++;
            }
        }

        for (var k = written; k < clauses.Count && n != 0; k++)
        {
            var (a, b) = (this.Own(this.equalityNumbers[clauses[k].Longer]), this.Own(this.equalityNumbers[clauses[k].Shorter]));
            if (clauses[k].Clause is not null && a != b && answer[this.equalityNumbers[clauses[k].Longer]] == answer[this.equalityNumbers[clauses[k].Shorter]] &&
                (Unjoined(bridge, a) || Unjoined(bridge, b)) && (UseOf(clauses[k].Longer) ?? UseOf(clauses[k].Shorter)) is not null)
            {
                if (Unjoined(bridge, a))
                {
                    bridge[a] = k;
                }

                if (Unjoined(bridge, b))
                {
                    bridge[b] = k;
                }
            }
        }

        for (var i = start; i < written && n != 0; i++)
        {
            var (longer, own) = (this.equalityNumbers[clauses[i].Longer], this.Own(this.equalityNumbers[clauses[i].Longer]));
            if (clauses[i].Clause is { } clause && (clauses[i].Longer.Kind == OriginKind.Unbound || clauses[i].Shorter.Kind == OriginKind.Unbound) &&
                own >= 0 && fixedEnds[own] == 1 && this.Own(this.equalityNumbers[clauses[i].Shorter]) == own && answer[longer] != own &&
                bridge[own] is var k and >= 0)
            {
                declaration.ProveAtUse(clause, (UseOf(clauses[k].Longer) ?? UseOf(clauses[k].Shorter))!, clauses[k].Clause!);
            }
        }

        return answer;

        bool Proves(int longer, int shorter) => this.ProvesOriginOutlives(this.equalityEnds[longer], this.equalityEnds[shorter], declaration.Owner, this.formingBody);

        // Whether `own`, an own value, has no joining published clause yet.
        static bool Unjoined(Span<int> bridge, int own) => own >= 0 && bridge[own] < 0;

        // The use of the local's own Type in which `slot` stands (SubstituteOriginEqualities' Own): its annotation where the slot stands in it,
        // the occurrence whose clauses, a nested Type's among them, are proven there (BindVariable's AddTypeClauseObligations).
        Koto? UseOf(BoundOrigin slot)
        {
            var use = declaration.PendingUse(slot);
            for (var at = use; at is not null; at = at.Parent)
            {
                if (ReferenceEquals(at, (declaration.Owner as VariableKoto)?.TypeKoto))
                {
                    return at;
                }
            }

            return use;
        }
    }

    // An end's value under its declaration's own relations alone (CloseEqualities' first pass), -1 where they fix none or it is no end of them.
    private int Own(int end) => end < this.equalityOwn.Count ? this.equalityOwn[end] : -1;

    // A fixed end of a clause that CloseEqualities moved to the use (ProvenAtUse), as the one fixed Origin of its own set (its count, fixedEnds, still in
    // the scratch), so that the set's equal ends give one record (SPEC 23.1.2); any other end as it is.
    private BoundOrigin OneOrigin(BoundOrigin end)
        => end.Kind != OriginKind.Unbound && this.equalityNumbers.TryGetValue(end, out var e) && this.Own(e) is >= 0 and var own &&
            this.equalityState[this.equalityEnds.Count + own] == 1 ? this.equalityEnds[own] : end;

    // CloseEqualities' sets over the arcs so far (equalityArcs), each arc read counted: ends that lead to each other are equal, one set (Tarjan's
    // strongly connected sets, as VisitChains forms a region's). A meet end is outlived by each operand (`a outlives (a and b)`) and outlives each end
    // that every operand outlives (`(a and b) outlives c`; a meet at a clause's longer end is its operands already, AddStaticClause): the sets are
    // formed again after a meet's new arcs, a round only where a meet is an end. Answers the number of ends n; equalityState then holds each end's set
    // (the first n) and each set's value (the next n): of its ends that are no open slot (Unbound), another declaration's inferred region first,
    // within a kind the first by CompareOrigins, never by clause order; -1 where there is none.
    private int CloseEqualitySets()
    {
        var n = this.equalityEnds.Count;
        if (this.equalityState.Length < 6 * n)
        {
            this.equalityState = new int[Math.Max(6 * n, 2 * this.equalityState.Length)];
        }

        var state = this.equalityState.AsSpan(0, 6 * n);
        var answer = state[..n];
        var index = state[n..(2 * n)];
        var low = state[(2 * n)..(3 * n)];
        var stack = state[(3 * n)..(4 * n)];
        for (var added = n != 0; added;)
        {
            var lists = this.EqualityLists(n);
            var arcs = Components(lists, n, answer, index, low, stack, state[(4 * n)..(5 * n)], state[(5 * n)..]);
            this.OriginProofMetrics?.EqualityClause(arcs);
            added = false;
            for (var m = 0; m < n; m++)
            {
                // `(a and b) outlives c` where each operand outlives c: index counts the operands that reach c, low marks a walk's ends
                if (this.equalityEnds[m].Kind != OriginKind.Intersection)
                {
                    continue;
                }

                var operands = this.equalityEnds[m].Operands;
                index.Clear();
                low.Clear();
                for (var k = 0; k < operands.Count; k++)
                {
                    arcs = Walk(lists, n, this.equalityNumbers[operands[k]], k, index, low, stack);
                    this.OriginProofMetrics?.EqualityClause(arcs);
                }

                for (var c = 0; c < n; c++)
                {
                    if (index[c] == operands.Count && answer[c] != answer[m] && lists[(n + 1 + lists[m])..(n + 1 + lists[m + 1])].IndexOf(c) < 0)
                    {
                        this.equalityArcs.Add((m, c));
                        added = true;
                    }
                }
            }
        }

        index.Fill(-1);
        for (var i = 0; i < n; i++)
        {
            var at = index[answer[i]];
            if (this.equalityEnds[i].Kind != OriginKind.Unbound && (at < 0 || Before(this.equalityEnds[i], this.equalityEnds[at])))
            {
                index[answer[i]] = i;
            }
        }

        return n;

        static bool Before(BoundOrigin a, BoundOrigin b)
            => (a.Kind == OriginKind.Inference) != (b.Kind == OriginKind.Inference) ? a.Kind == OriginKind.Inference : CompareOrigins(a, b) < 0;

        // Tarjan's strongly connected sets of the lists: `component` per end; the arcs read.
        static int Components(ReadOnlySpan<int> lists, int n, Span<int> component, Span<int> index, Span<int> low, Span<int> stack, Span<int> call, Span<int> next)
        {
            component.Fill(-1);
            index.Fill(-1);
            var (counter, count, top, work) = (0, 0, 0, 0);
            for (var s = 0; s < n; s++)
            {
                var depth = index[s] < 0 ? Enter(s, 0, index, low, stack, call, next, lists, ref counter, ref top) : 0;
                while (depth > 0)
                {
                    var v = call[depth - 1];
                    if (next[v] < lists[v + 1])
                    {
                        var w = lists[n + 1 + next[v]++];
                        work++;
                        if (index[w] < 0)
                        {
                            depth = Enter(w, depth, index, low, stack, call, next, lists, ref counter, ref top);
                        }
                        else if (component[w] < 0)
                        {
                            low[v] = Math.Min(low[v], index[w]);
                        }

                        continue;
                    }

                    if (--depth > 0)
                    {
                        low[call[depth - 1]] = Math.Min(low[call[depth - 1]], low[v]);
                    }

                    for (var w = -1; low[v] == index[v] && w != v; component[w] = count)
                    {
                        w = stack[--top];
                    }

                    count += low[v] == index[v] ? 1 : 0;
                }
            }

            return work;
        }

        static int Enter(int v, int depth, Span<int> index, Span<int> low, Span<int> stack, Span<int> call, Span<int> next, ReadOnlySpan<int> lists, ref int counter, ref int top)
        {
            index[v] = low[v] = counter++;
            stack[top++] = v;
            next[v] = lists[v];
            call[depth] = v;
            return depth + 1;
        }

        // The ends `from` reaches (itself included), each counted in `reached` where every earlier operand reached it; the arcs read.
        static int Walk(ReadOnlySpan<int> lists, int n, int from, int operand, Span<int> reached, Span<int> seen, Span<int> queue)
        {
            var (head, tail, work) = (0, 1, 0);
            queue[0] = from;
            seen[from] = operand + 1;
            while (head < tail)
            {
                var v = queue[head++];
                reached[v] += reached[v] == operand ? 1 : 0;
                for (var a = lists[v]; a < lists[v + 1]; a++, work++)
                {
                    var w = lists[n + 1 + a];
                    if (seen[w] != operand + 1)
                    {
                        seen[w] = operand + 1;
                        queue[tail++] = w;
                    }
                }
            }

            return work;
        }
    }

    // `end`'s number among CloseEqualities' ends, a meet's operands numbered with it, each with its arc `operand outlives (a and b)`.
    private int EqualityEnd(BoundOrigin end)
    {
        if (!this.equalityNumbers.TryGetValue(end, out var number))
        {
            this.equalityNumbers.Add(end, number = this.equalityEnds.Count);
            this.equalityEnds.Add(end);
            for (var i = 0; end.Kind == OriginKind.Intersection && i < end.Operands.Count; i++)
            {
                this.equalityArcs.Add((this.EqualityEnd(end.Operands[i]), number));
            }
        }

        return number;
    }

    // CloseEqualities' arcs as lists: n + 1 starts into the targets that follow them.
    private ReadOnlySpan<int> EqualityLists(int n)
    {
        var size = n + 1 + this.equalityArcs.Count;
        if (this.equalityLists.Length < size)
        {
            this.equalityLists = new int[Math.Max(size, 2 * this.equalityLists.Length)];
        }

        var lists = this.equalityLists.AsSpan(0, size);
        lists[..(n + 1)].Clear();
        foreach (var (from, _) in this.equalityArcs)
        {
            lists[from + 1]++;
        }

        for (var v = 0; v < n; v++)
        {
            lists[v + 1] += lists[v];
        }

        foreach (var (from, to) in this.equalityArcs)
        {
            lists[n + 1 + --lists[from + 1]] = to; // each list filled from its end, so its start moves to the next end's place
        }

        for (var v = 0; v < n; v++)
        {
            lists[v] = lists[v + 1];
        }

        lists[n] = this.equalityArcs.Count;
        return lists;
    }

    // SPEC 15.3.6: `value` is a covariant input bound of the callee's Origin `parameter` (CollectOriginInference's covariant row), in
    // the cases `condition` names (OriginInference.Bounds).
    // A value that is one of the call's slot variables (an evidence Function Type's per-call Origin, PLAN G2342) is bounded as a variable.
    private void AddInputBound(OriginInference inference, BoundOrigin parameter, BoundOrigin value, BorrowPattern condition = default)
    {
        inference.Discover(parameter, this.GivesNoPolarity(inference, parameter, value) ? 0 : 1);
        var variable = inference.SolvesSlotVariable(value);
        if (variable)
        {
            inference.Discover(value, 0); // SPEC 15.3.6: a lower bound that a per-call signature's result gives makes no variable contravariant.
        }

        inference.Add(value, parameter, variable, true, condition);
    }

    // PLAN G2342 (SPEC 10.8 sentence 2, 15.3.6; PLAN G942's per-case reading): whether a bound of `parameter` whose other end is `value`
    // gives `parameter` no polarity: `value` is an evidence variable (a known signature's per-call Origin as the call instantiates it) and
    // `parameter` no slot variable, so the bound relates two variables, as a clause does, and its direction is read through the evidence
    // variable's own bounds in the solve; the opening's shape test (Openable, CollectCaseLimits) then reads `parameter` as before the
    // instantiation. The one test of both bound sites: CollectOriginInference's Add and AddInputBound.
    private bool GivesNoPolarity(OriginInference inference, BoundOrigin parameter, BoundOrigin value)
        => inference.SolvesSlotVariable(value) && !inference.SolvesSlotVariable(parameter) && this.EvidenceOf(value) is not null;

    // A clean solve state for `binder`'s solve at `use` (OriginInference.Use, Binder), from the pool or new.
    private OriginInference RentInference(Koto use, Koto binder)
    {
        var inference = this.inferencePool.TryPop(out var pooled) ? pooled : new();
        inference.Use = use;
        inference.Binder = binder;
        return inference;
    }

    // Returns a solve state clean: Begin's reset, its openings and its failure, and no node.
    private void ReturnInference(OriginInference inference)
    {
        this.BeginOriginInference(inference);
        inference.Opened.Clear();
        inference.Failure = default;
        inference.Use = null!;
        inference.Binder = null!;
        this.inferencePool.Push(inference);
    }

    // Returns the states the first `count` slots of `kept` hold, and the slots.
    private void ReturnInferences(OriginInference?[] kept, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (kept[i] is { } inference)
            {
                this.ReturnInference(inference);
            }
        }

        this.inferenceScratch.Return(kept, clearArray: true);
    }

    // Begins a solve over `inference`: every member is reset but the candidate's openings (Opened, kept across its runs; cleared at its
    // first solve) and the failure (reset at the solve's start).
    private OriginInference BeginOriginInference(OriginInference inference)
    {
        inference.Bounds.Clear();
        inference.Variables.Clear();
        inference.WellFormed.Clear();
        inference.PremiseSolved.Clear();
        inference.OpensRegion.Clear();
        inference.CaseLimited.Clear();
        inference.Quantifiers.Leave(0);
        inference.Comparison = default;
        inference.Conditional = false;
        inference.Source = default;
        inference.Marked.Clear();
        inference.Folded.Clear();
        inference.Owed.Clear();
        inference.Apart.Clear();
        inference.Fixed.Clear();
        inference.ClassPartners.Clear();
        inference.ClassMembers.Clear();
        inference.ClassShorter.Clear();
        inference.SlotVariableCount = 0;
        inference.StaticClauses.Clear();
        inference.Positions.Clear();
        return inference;
    }

    // SPEC 15.3.5: the polarity (1, -1 or 0) of part `index` of `type` (PartsOf's numbering) at `polarity`, the one composition of the
    // walks over an Origin solve's positions (CollectOriginInference, Infer, SlotComponentPolarity): 0 below a layer the comparison
    // judges invariant (IsInvariantLayer; an Open mark's layer included, until BU-240 removes Open), else the part's PartVariance read in
    // the same comparison (B's rulings (z14), (z15) 3). A formed layer's target is not a part: its caller asks IsInvariantLayer (Infer).
    private int ComponentPolarity(BoundType type, int index, int polarity, in CallableInstance comparison)
        => IsInvariantLayer(type, this, null, comparison) ? 0 : ComposePolarity(polarity, this.PartVariance(type, index, this, null, comparison));

    private void CollectOriginInference(BoundType pattern, BoundType actual, OriginInference inference, QuerySite site, int polarity = 1, bool result = false, Koto? known = null)
    {
        // SPEC 8.1.2 (PLAN G758): the evidence's pair layer's slot is its OuterOrigin, the original's implicit `o` included, an Origin
        // fixed in the evidence's body (G147 ruling 43: a slot's bound like any other); the pattern's own `o` is bound by its Type
        // argument (SPEC 8.1.1), so the pattern's Origins are read as written.
        if (!pattern.CarriesOrigin || !(actual.CarriesOrigin || actual.ContainsPairLayer))
        {
            return;
        }

        // SPEC 15.3.6, 8.6.3 (R7-C2e2 e2-5b): in a comparison, a side the evidence determines (HeldPair's images; the pattern is the
        // implementation's side) gives its image's bounds; a held pair (HeldPair: a side no evidence decides) gives none and is counted in
        // the held sink (heldPairs), whose reader reads a failed solve as Unknown.
        this.HeldPair(pattern, actual, inference.Comparison, site, out var patternImage, out var actualImage, out var held);
        if (held)
        {
            return;
        }

        if (patternImage is not null || actualImage is not null)
        {
            this.CollectOriginInference(patternImage ?? pattern, actualImage ?? actual, inference, site, polarity, result, known);
            return;
        }

        // G1128 (B2): BU-55's per-query table while a slot's bindings are collected: a repeated (pattern, actual, polarity) adds the
        // same bounds again. Scoped to that collection, whose queries share `result`, `known`, the comparison and the quantifiers.
        if (this.slotCollectMemo is { } memo)
        {
            if (!memo.Add((pattern, actual, polarity)))
            {
                return;
            }

            this.slotWalks++;
        }

        if (pattern.Origin is { } p && this.OuterOrigin(actual) is { } a && !this.InactiveOuterOrigin(pattern, this, null, site, inference.Comparison))
        {
            // SPEC 15.6.5: a pair layer's slot exists only in its binder's borrow cases, as the walk's (SlotCondition); null: in none.
            Add(p, a, polarity, SlotCondition(actual, this, inference.Use, inference.Comparison));
        }

        var (patternParts, actualParts) = (this.PartsOf(pattern), this.PartsOf(actual));
        for (var i = 0; i < Math.Min(patternParts.Origins.Count, actualParts.Origins.Count); i++)
        {
            var variance = this.OriginArgumentVariance(pattern, i, this);
            Add(patternParts.Origins[i], actualParts.Origins[i], ComposePolarity(polarity, variance), BorrowPattern.None);
        }

        var enclosing = inference.Quantifiers.Enter(pattern, actual);
        for (var i = 0; i < Math.Min(patternParts.Types.Count, actualParts.Types.Count); i++)
        {
            this.CollectOriginInference(patternParts.Types[i], actualParts.Types[i], inference, site, this.ComponentPolarity(pattern, i, polarity, inference.Comparison), result, known);
        }

        inference.Quantifiers.Leave(enclosing);

        void Add(BoundOrigin parameter, BoundOrigin value, int sign, BorrowPattern? condition)
        {
            if (known is not null && QuantifiedBy(value, known))
            {
                return; // SPEC 10.8: a known call signature's own Origin is no bound for the callee's Origins.
            }

            if (inference.Quantifiers.Quantifies(parameter) || inference.Quantifiers.Quantifies(value))
            {
                return;
            }

            if (condition is not { } cases)
            {
                // SPEC 8.1.2 (PLAN G2454): a slot that no admitted case has is no operand and gives no bound; the variable is named at the
                // polarity its bound would give.
                inference.Discover(parameter, this.GivesNoPolarity(inference, parameter, value) ? 0 : sign == 0 ? 3 : !result ? (sign > 0 ? 1 : 2) : sign < 0 ? 1 : 0);
                return;
            }

            if (sign > 0 && !result)
            {
                this.AddInputBound(inference, parameter, value, cases); // The covariant input row, one copy (a borrowed temporary's too).
                return;
            }

            // SPEC 15.3.6 (PLAN G1862): a position's polarity is the direction of the bound it gives; a result reverses the bound, so its
            // contravariant positions are covariant (1), and the lower bound its covariant positions give makes no variable contravariant (0).
            // A binding's Origin that the solve values (PLAN G2342: an evidence Function Type's per-call Origin) is a variable at the
            // reverse of each bound; a callee variable bounded by an evidence variable takes no polarity from that bound (GivesNoPolarity).
            var variable = inference.SolvesSlotVariable(value);
            inference.Discover(parameter, this.GivesNoPolarity(inference, parameter, value) ? 0 : sign == 0 ? 3 : !result ? 2 : sign < 0 ? 1 : 0);
            if ((sign >= 0) != result || sign == 0)
            {
                inference.Add(value, parameter, variable, true, cases);
                if (variable)
                {
                    inference.Discover(value, 2);
                }
            }

            if ((sign <= 0) != result || sign == 0)
            {
                inference.Add(parameter, value, true, variable, cases);
                if (variable)
                {
                    inference.Discover(value, 1);
                }
            }
        }
    }

    // SPEC 15.3.6, 8.1.2, 15.6.4 (PLAN G2456 K1, G2842): a named call's or a Case construction's column of position cases
    // (OriginInference.Positions) from its instantiated signature: each input's Type (a parameter's, a payload's) and the result's
    // (ResultPattern: a constructor's owner Type, whose slots are no variable of the solve; a Case's enum over its slots, which are), the
    // frame's Type slots substituted (FrameType); a Type with a slot the frame has not bound is read as declared, its callee binders'
    // layers in every case (PairSlotCondition names no binder of the call's scope: All, every case). A value call places its own
    // signature's (SolveValueCallOrigins).
    private void CollectPositions(OriginInference inference, in SlotSolution solution)
    {
        inference.NamePositions();
        if (inference.Positions.Count == 0)
        {
            return;
        }

        for (var i = 0; i < solution.Signature.InputCount; i++)
        {
            if (this.ParameterOf(solution.Signature, i) is { } parameter && solution.Pattern(parameter) is { } pattern)
            {
                this.PlacePositions(inference, solution.FrameType(pattern) ?? pattern, result: false);
            }
        }

        if ((solution.Binder is FunctionKoto function ? this.ResultPattern(function) : this.SelfType(HirTables.Symbol(solution.Binder)!)) is { } result)
        {
            this.PlacePositions(inference, solution.FrameType(result) ?? result, result: true);
        }
    }

    // The positions in `type`, one Type of a call's instantiated signature (its result where `result`), of each variable that the call's
    // relations name (OriginInference.NamePositions), joined into its row: a declared Type's one walk of its rows (RowsOf), numbered at the
    // call's use, its pair layers' outer slots' cases as its bounds' Conditions are (SlotScope.At). SPEC 15.3.6's polarity of a
    // per-call Origin, the direction of the bound the position gives: at an input, a covariant place is covariant and a contravariant one
    // contravariant; a result reverses the bound, so its contravariant places are covariant, and the lower bound its covariant places
    // give makes no variable contravariant. The column's one writer of a position.
    private void PlacePositions(OriginInference inference, BoundType type, bool result)
    {
        if (!type.CarriesOrigin || inference.Positions.Count == 0)
        {
            return;
        }

        var rows = this.RowsOf(type, SlotScope.At(inference.Use, inference.Comparison));
        for (var i = 0; i < inference.Positions.Count; i++)
        {
            var (variable, row, later) = inference.Positions[i];
            var at = rows.GetValueOrDefault(variable);
            inference.Positions[i] = result ? (variable, row.Join(new(at.Contravariant, default)), later.Join(at.Covariant)) : (variable, row.Join(at), later);
        }
    }

    // SPEC 15.3.6, 15.6.4 step 3: the declared relations of the solve's binder (a callee's clauses, an enum's, an implementation's) as
    // bounds of its solve (OriginInference.Bounds), each with its clause as its source, a constructor's owner Type's stored Origins
    // projected onto `declaringType`. The one reader of the declarations for a solve; each producer collects them after its other bounds
    // but a call's result premises (AddResultBounds) and before its solve, a call before its opening too, which reads them
    // (SlotSolution.OpenWaited: CollectCaseLimits). A run's bounds are cleared at its begin (BeginOriginInference), so a run collects them
    // once; a second collection in a run adds no bound (Add), and its clauses close the same (StaticClauses, CloseStatics).
    private void CollectDeclaredRelations(OriginInference inference, BoundType? declaringType, in CallSubstitution pairs)
    {
        if (this.StatedClauses(inference.Binder) is not { } declaration)
        {
            return;
        }

        foreach (var relation in declaration.Relations)
        {
            if (relation.Rule == OriginPremiseRule.Evidence)
            {
                continue; // It bounds with the well-formedness of the part that uses the conformance (BoundingEvidence).
            }

            inference.Source = (0, relation.Syntax, relation.Equality);
            var longer = Project(relation.Longer);
            var shorter = Project(relation.Shorter);
            inference.Discover(longer, 0);
            inference.Discover(shorter, 0);
            AddStaticClause(inference.StaticClauses, longer, shorter, relation.Equality, relation.Syntax);
            if (relation.Rule == OriginPremiseRule.Domain)
            {
                // SPEC 15.6.4 step 3, 8.5.4 (PLAN G2498): a written Type's own condition shortens the solution as an input's well-formedness does.
                this.BoundOrigins(inference, (longer, false, shorter, false), result: false);
                if (relation.Equality)
                {
                    this.BoundOrigins(inference, (shorter, false, longer, false), result: false);
                }

                continue;
            }

            inference.Add(longer, shorter);
            if (relation.Equality)
            {
                inference.Add(shorter, longer);
            }
        }

        // SPEC 15.6.4 step 3, 10.8 (O-831 (B); PLAN G2242): a conformance's condition that a written projection uses (StateProjections), which no part
        // of the resolved signature shows, shortens the callee's own Origins and never fails the solve, in the cases that the call's binding
        // `pairs` selects (BoundingCase); one on a Type argument's bounds none.
        foreach (var relation in declaration.FormationEvidence)
        {
            var (longer, shorter) = (Project(relation.Longer), Project(relation.Shorter));
            if (!BoundsNone(longer, shorter) && this.BoundingCase(relation, pairs, inference.Use, inference.Comparison) is { } cases)
            {
                inference.Source = (0, relation.Syntax, relation.Equality);
                this.BoundOrigins(inference, (longer, false, shorter, false), result: false, cases);
            }
        }

        inference.Source = default;

        BoundOrigin Project(BoundOrigin origin) => declaringType?.Symbol is { } owner ?
            this.SubstituteStoredOrigin(origin, owner.Declaration, OccurrenceOrigins(declaringType, [BoundOrigin.Static])) : origin;
    }

    // With `select`, candidate applicability: the bounds are not judged, since the Origin relations of a fit never change a selection
    // (SPEC 15.6.1, 10.4); the selected call judges them after selection. A call's inputs' well-formedness (SPEC 15.6.4 step 3) also
    // shortens the solution (OriginInference.WellFormed), and the selected call judges it at each input (RequireInputPremises), so it
    // is never verified here. The trials' requests share a premise session (PLAN G778).
    // G1128 R1.3 (e): `slotValues`, the values of the call's slot variables, a span of their count its caller rents for this solve (empty
    // when the solve has none).
    private bool SolveOriginInference(
        OriginInference inference, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues, bool select = false)
    {
        var session = this.OpenPremiseSession();
        try
        {
            return this.SolveOriginInferenceInSession(inference, origins, inputs, slotValues, select);
        }
        finally
        {
            inference.Proofs.Clear();
            session?.Close();
        }
    }

    // The local functions that read or write the solution take its spans as parameters: a local function cannot capture a span. The
    // bounds are those its producer collected (CollectOriginInference, CollectDeclaredRelations, the premises and the result premises).
    private bool SolveOriginInferenceInSession(
        OriginInference inference, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues, bool select)
    {
        // `former`: the node that forms the solve's variables for SPEC 15.3.6's exclusion (CandidateMeet), a call's use; none for a contract
        // comparison's (15.3.7), whose variables are no variable of a declaration, so their candidates take every bound as recorded.
        var (use, former) = (inference.Use, InComparison(inference.Comparison) ? null : inference.Use);
        inference.Failure = default;
        CloseStatics(inference.Statics, inference.StaticClauses, InComparison(inference.Comparison) ? inference.StaticClauses.Count : 0); // A call's alone (SPEC 15.3.6).

        // Preliminary Type inference may have proposed values. Recompute every mentioned
        // Origin from its bounds, keeping contextual inputs that have no Origin equation.
        foreach (var variable in inference.Variables)
        {
            Set(variable.Origin, null, origins, inputs, slotValues);
        }

        // A variable without a principal solution takes a representative, so that its relations are judged at their own sources: an
        // invariant one its fixed equality partner, else the meet of its upper bounds, else its lower bound proven to outlive every
        // other (SPEC 15.3.6's covariant and contravariant candidates; the owner's O-350 (a)), each read from the solution reached, so
        // neither the order of the bounds nor that of the variables decides it. The solve holds each representative it takes and runs
        // the fixed point again over the other variables until a round takes no new one (PLAN G960's fixed point, widened to every
        // bound; G1128 R1.3 (i)), so a variable bounded through a held one, such as a per-call Origin under an input's premise (G1115),
        // reads its value. For one open variable the meet satisfies every bound whenever any Origin does; a bound between two open
        // variables is not read, since each is read where the other is still open (PLAN: two variables without a principal solution
        // related by a clause). A variable with neither stays open, in a call a region of the body (SPEC 15.3.6). A call's selection
        // judges no Origin relation (SPEC 15.6.1); a comparison judges every bound against the representative, and its walk every
        // member, so a variable at both covariant and contravariant positions whose bounds admit a choice is accepted (SPEC 15.3.7:
        // compatibility admits every call the requirement allows; the owner's O-348 (a)).
        var count = inference.Variables.Count;
        inference.Marked.Clear();
        inference.Folded.Clear();
        inference.Owed.Clear();
        inference.Apart.Clear();
        inference.Fixed.Clear();
        foreach (var (variable, polarity) in inference.Variables)
        {
            if (polarity == 3 && !inference.Statics.ContainsKey(variable))
            {
                ReadEquality(variable);
            }
        }

        // A call's checks over a marked variable read its class's partners (OweOverMarks), so its value is one of them; a comparison's read the
        // value (ContractFits, CompareCallableContracts), so nothing is fixed there and a marked variable bounds no other (Bounding).
        if (!InComparison(inference.Comparison) && inference.Apart.Count != 0)
        {
            Grow(inference.Marked);
            Grow(inference.Apart);
            FixClasses();
        }

        var held = this.flagScratch.Rent(count);
        var departed = this.originScratch.Rent(count); // The lower bound each variable's latest departure took (Candidate), or null.
        try
        {
            Array.Clear(held, 0, count);
            Array.Clear(departed, 0, count);
            if (!Rounds(held, origins, inputs, slotValues) || !Openings(held, origins, inputs, slotValues))
            {
                return false;
            }

            Owe(origins, inputs, slotValues);

            // G944 (the owner's O-712 (a), O-713 (a')): Folded's second writer, the departure. Only a solve with a case limit opens a case
            // region, whose candidate's trial reads Folded. An opened variable without E, whose value is its region alone, is marked as if it
            // held the lower bound: an every-case upper bound through a variable this solve left without a value is missing from its region's
            // bounds too (f4-dep-cmp-v).
            for (var v = 0; inference.Conditional && v < count; v++)
            {
                var variable = inference.Variables[v].Origin;
                if (departed[v] is { } lower && SolvedValue(variable, origins, inputs, slotValues) is { } value && !inference.Folded.Contains(variable) &&
                    Holds(inference.OpensRegion.Contains(variable) && IsCallRegion(value) ? lower : value, lower))
                {
                    inference.Folded.Add(variable);
                }
            }
        }
        finally
        {
            this.originScratch.Return(departed, clearArray: true);
            this.flagScratch.Return(held);
        }

        Grow(inference.Folded);

        // R7-M256 (amended): each case limit of a variable opened for its case limits (CaseOpened), an argument's or an input premise's
        // (CaseLimit), is its region's under its Condition, published beside E (WriteOpenings), so the region is fixed at its call
        // (RecordOpening, FixCallRegions) and is the variable's value in each case (SPEC 8.15.2; PLAN G1801 (13)).
        foreach (var variable in inference.Variables)
        {
            for (var i = 0; CaseOpened(variable.Origin) && i < inference.LimitCount; i++)
            {
                if (inference.CaseLimit(i, variable.Origin) is (var longer, var substitute, var condition) && this.SolvedOrigin(inference, longer, substitute, origins, inputs, slotValues) is { } limit)
                {
                    inference.Limit(this, this.CallRegion(use, variable.Origin), limit, condition);
                }
            }
        }

        if (select)
        {
            return true;
        }

        foreach (var bound in inference.Bounds)
        {
            if (OriginInference.UpperBounded(bound) is null)
            {
                continue; // X's lower side alone forms X's candidate; the relation's obligation is A5's (FormCallClauses), as for a side left out.
            }

            var longer = this.SolvedOrigin(inference, bound.Longer, bound.LongerVariable, origins, inputs, slotValues);
            var shorter = this.SolvedOrigin(inference, bound.Shorter, bound.ShorterVariable, origins, inputs, slotValues);
            if (!bound.Condition.IsNone && bound.ShorterVariable && inference.OpensRegion.Contains(bound.Shorter))
            {
                continue; // A case limit of an opened variable: the call's fit row there, which A5 judges per case (DECISIONS BU-104).
            }

            // Outside a comparison only the attempt with the result's premises comes here (SolveCallOriginInference; SPEC 15.6.4 step 3, "where a solution does"), and it judges the relations
            // whose two ends have a value that gives something. One with an end that has none (an Origin of the call left open, a region without a candidate; 15.3.6) is a chain, which A5
            // alone judges by the call's row: it says nothing of the premises, so they are not dropped for it.
            if (!InComparison(inference.Comparison) && (longer is null || shorter is null || this.Giving(longer, this.formingBody, null) is null || this.Giving(shorter, this.formingBody, null) is null))
            {
                continue;
            }

            // In a comparison the solve judges no bound, only that it is solved: each bound is a member position, a clause or a
            // well-formedness premise that the comparison's owning check judges after the solve, once (ContractFits,
            // CompareCallableContracts). Outside a comparison (a call) the solve's check is the judge.
            if (longer is null || shorter is null || (!InComparison(inference.Comparison) && this.AnswerRequired(longer, shorter, use, this.formingBody, inference.Comparison, bound.Condition) != OriginEntailment.Proven &&
                !this.HoldsResting(longer, shorter, bound.Condition, new ProofLeaf(this, use, this.formingBody, inference.Comparison))))
            {
                // An end left open holds a variable without a representative, itself or as an operand of a meet: no upper bound, and
                // lower bounds none of which outlives the others, whose first such pair fails here; or no bound that reached a fixed
                // Origin, even through a held representative, the located limit (SPEC 15.3.6: "If none is reached, the variable has no
                // candidate").
                var failure = longer is not null && shorter is not null
                    ? BoundFailure(inference, bound.Member, bound.Clause, longer, shorter, bound.Equality)
                    : Limits(Open(longer is null ? bound.Longer : bound.Shorter, origins, inputs, slotValues), false, origins, inputs, slotValues).Conflict;
                inference.Failure = failure.Kind == ComparisonFailureKind.None ? new(ComparisonFailureKind.Limit, null, null, false, inference.Comparison) : failure;
                return false;
            }
        }

        return true;

        // SPEC 15.3.6, from the solution reached so far: the meet of a variable's upper bounds, its lower bound proven to outlive every
        // other (StrongestLowerBound; none when no lower bound does), and the failure of its first pair of lower bounds of which neither
        // outlives the other. `shortens`: an input's well-formedness may shorten the meet (not for an invariant variable).
        (BoundOrigin? Upper, BoundOrigin? Lower, ComparisonFailure Conflict) Limits(BoundOrigin variable, bool shortens, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            if (inference.FixedAt(variable) is { } value)
            {
                return (value, value, default); // SPEC 15.3.6: fixed as by a written equality; every bound is judged at it.
            }

            var (upper, whole) = ((BoundOrigin?)null, false);
            var floors = this.originScratch.Rent(inference.Bounds.Count);
            try
            {
                var count = 0;
                for (var i = 0; i < inference.Bounds.Count; i++)
                {
                    var bound = inference.Bounds[i];
                    if (bound.Condition.IsNone && bound.ShorterVariable && ReferenceEquals(OriginInference.UpperBounded(bound), variable) && Bounding(bound.Longer, bound.LongerVariable, origins, inputs, slotValues) is { } limit)
                    {
                        whole = whole || OriginInference.Reads(inference.Folded, bound.Longer);
                        upper = Joined(upper, limit, whole);
                    }

                    if (Floor(i, variable, origins, inputs, slotValues) is { } floor)
                    {
                        floors[count++] = floor;
                    }
                }

                var lower = this.StrongestLowerBound(floors.AsSpan(0, count), use, inference.Comparison, BorrowPattern.None, out var pair);
                ComparisonFailure conflict = default;
                for (var (i, k) = (0, 0); pair.Floor >= 0 && i < inference.Bounds.Count; i++)
                {
                    if (Floor(i, variable, origins, inputs, slotValues) is not null && k++ == pair.Floor)
                    {
                        var bound = inference.Bounds[i];
                        conflict = BoundFailure(inference, bound.Member, bound.Clause, floors[pair.Lower], floors[pair.Floor], false);
                        break;
                    }
                }

                return (Conditional(variable, upper, whole, shortens, origins, inputs, slotValues), lower, conflict);
            }
            finally
            {
                this.originScratch.Return(floors, clearArray: true);
            }
        }

        // Bound `index`'s lower bound of `variable`, its shorter end read from the solution reached (Bounding), when its longer end is
        // the variable.
        BoundOrigin? Floor(int index, BoundOrigin variable, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
            => inference.Bounds[index] is { LongerVariable: true } bound && ReferenceEquals(OriginInference.LowerBounded(bound), variable) ? Bounding(bound.Shorter, bound.ShorterVariable, origins, inputs, slotValues) : null;

        // `upper`, a variable's bounds so far, with one more: its candidate, which leaves out one that gives nothing (CandidateMeet). A meet that is `whole` keeps
        // each, as what they give differs by case (SPEC 8.15.2): one is read from a folded variable, or gives nothing and is the value of each case where no
        // limit of some cases stands.
        BoundOrigin Joined(BoundOrigin? upper, BoundOrigin limit, bool whole) => upper is null ? limit : whole ? this.Meet(upper, limit) : this.CandidateMeet(upper, limit, former);

        // The meet of a variable's unconditional upper bounds (`upper`) with the limits only some Semantics cases require and, where it
        // `shortens`, its inputs' well-formedness.
        BoundOrigin? Conditional(BoundOrigin variable, BoundOrigin? upper, bool whole, bool shortens, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            // SPEC 15.6.5 (PLAN G809): a limit required only in some Semantics cases joins the meet unless, in those cases, it
            // outlives the meet of the limits every case requires, and every such limit joins when no limit is required in every
            // case; each is judged against that meet alone, so the candidate does not depend on the order of the bounds. For a
            // contract comparison (SPEC 15.3.7) this is SPEC 15.3.6's rule, the owner's O-233 (C). For a call in a generic body,
            // where SPEC 8.15.2 judges each case, this one solve for every case accepts only what that accepts, not all of it: the
            // open issue "a call in a generic body is solved once for all Semantics cases", whose reading of this variable is published as
            // Folded (Fold). A variable the call opens (OpensRegion) joins none that is fixed in the body: its case limits are its region's,
            // which the call's fits bound under their Conditions (WriteOpenings), so E is read from its every-case bounds alone. One that is
            // not fixed (a `var`'s region) keeps the fold, as it opens no variable (CollectCaseLimits; PLAN G1948). Its value is still no
            // case's own and is published so, except one opened for its case limits (CaseOpened), whose region's value step five reads per case.
            var (unconditional, folds) = (upper, false);
            for (var i = 0; inference.Conditional && !CaseOpened(variable) && i < inference.Bounds.Count; i++)
            {
                var bound = inference.Bounds[i];
                if (!bound.Condition.IsNone && bound.ShorterVariable && ReferenceEquals(OriginInference.UpperBounded(bound), variable) && Bounding(bound.Longer, bound.LongerVariable, origins, inputs, slotValues) is { } limit &&
                    (unconditional is null || !Outlives(limit, unconditional, bound.Condition)))
                {
                    whole = whole || (unconditional is not null && this.Giving(unconditional, this.formingBody, null) is null);
                    (upper, folds) = (inference.OpensRegion.Contains(variable) && this.FixedLimit(limit) ? upper : Joined(upper, limit, whole), true);
                }
            }

            // An input's well-formedness only shortens the meet of a covariant variable that other bounds already limit, where they do
            // not prove it: an Origin that no argument bounds, such as a receiver Borrow formed later, stays open, and a redundant
            // operand would make the solution name an Origin it does not depend on. An anchor, also a `let` region's value, joins
            // whatever they prove, as in Meet: they bound nothing of what is put above it; and any joins beside limits without a candidate,
            // which may take no part (SPEC 15.3.6's exclusion, CandidateMeet), so the proof over them decides nothing (PLAN G2267). An Origin that only positions without evidence
            // name (PremiseSolved; SPEC 15.3.6, DECISIONS BU-99) takes the meet of its premises' longer ends as its upper bound, which
            // its other bounds are then checked against. A premise only some cases require is a case limit, as a bound's above; one of
            // cases where a binder is `owner` (FixedBinders) opens no variable, so it is folded alone. An owned
            // atom (SPEC 15.2.3, 15.6.4 step 3; DECISIONS R7-M422) is a fixed Origin of the use, an input end: its premise only shortens an
            // existing bound and is never the variable's value (its premise in some cases is never written: BoundOrigins).
            for (var i = 0; (upper is not null || inference.PremiseSolved.Contains(variable)) && shortens && i < inference.WellFormed.Count; i++)
            {
                var (longer, shorter, substitute, (condition, fixedBinders)) = inference.WellFormed[i];
                if (ReferenceEquals(shorter, variable) && Bounding(longer, substitute, origins, inputs, slotValues) is { } stored && (!HoldsOwnedAtom(stored) || upper is not null) &&
                    (upper is null || this.Giving(upper, this.formingBody, null) is null || !Outlives(stored, upper, condition, fixedBinders)))
                {
                    folds |= !(condition | fixedBinders).IsNone && !CaseOpened(variable);
                    upper = !(condition | fixedBinders).IsNone && inference.OpensRegion.Contains(variable) ? upper : Joined(upper, stored, whole);
                }
            }

            inference.Fold(variable, folds || whole);
            return upper;
        }

        // SPEC 15.3.6 ("Every bound of a variable, a meet as a whole, is checked against its candidate"), 8.15.2 (the owner's O-1126 (A)): where the bounds of
        // every case give a variable nothing, what the limits that some cases require give together is its candidate there, which each bound owes to
        // outlive; the value names all of them for the other cases (Joined), so the solve's own check of them says nothing (OriginInference.Owed). A variable that
        // an equality fixes (FixedAt) has no such candidate: every bound of it is judged at its value.
        void Owe(Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            for (var v = 0; inference.Conditional && v < inference.Variables.Count; v++)
            {
                var (variable, polarity, first) = (inference.Variables[v].Origin, inference.Variables[v].Polarity, inference.Owed.Count);
                if (inference.FixedAt(variable) is not null || CaseOpened(variable) || There(variable, BorrowPattern.None, origins, inputs, slotValues) is not ({ }, null) ||
                    !ReferenceEquals(SolvedValue(variable, origins, inputs, slotValues), Limits(variable, polarity != 3, origins, inputs, slotValues).Upper))
                {
                    continue;
                }

                foreach (var bound in inference.Bounds)
                {
                    var written = first;
                    while (written < inference.Owed.Count && inference.Owed[written].Condition != bound.Condition)
                    {
                        written++;
                    }

                    if (!bound.Condition.IsNone && written == inference.Owed.Count && bound.ShorterVariable && ReferenceEquals(OriginInference.UpperBounded(bound), variable))
                    {
                        var (every, given) = There(variable, bound.Condition, origins, inputs, slotValues);
                        inference.Owed.Add((every!, given ?? every!, bound.Condition)); // With no candidate nothing is owed.
                    }
                }
            }
        }

        // The upper bounds of `variable` in the case whose numbers are `condition`, read from the solution reached, as their meet, and what they give there.
        (BoundOrigin? Every, BoundOrigin? Given) There(BoundOrigin variable, BorrowPattern condition, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            var (every, given) = ((BoundOrigin?)null, (BoundOrigin?)null);
            foreach (var bound in inference.Bounds)
            {
                if (bound.ShorterVariable && bound.Condition.PresentIn(condition) && ReferenceEquals(OriginInference.UpperBounded(bound), variable) && Bounding(bound.Longer, bound.LongerVariable, origins, inputs, slotValues) is { } limit)
                {
                    (every, given) = (every is null ? limit : this.Meet(every, limit), Joined(given, limit, false));
                }
            }

            return (every, given is null ? null : this.Giving(given, this.formingBody, null));
        }

        // Conditional's question, whether `value`, read from the solution reached, outlives `meet`, the meet so far, in the cases
        // `condition` names: ProvesOriginOutlives' answer, a meet at the use by its operands alone (SPEC 15.2.2: it outlives `meet`
        // where each operand does, ProvesByOperands), each request asked once in the solve (OriginInference.Proofs). A value's operands
        // recur across the variables and the stages of a solve while the meets that hold them are new at each reading; asked whole, each
        // such meet is one more node of the session's graph that every later closure reaching an operand walks (PLAN G2485, s-call).
        bool Outlives(BoundOrigin value, BoundOrigin meet, BorrowPattern condition, BorrowPattern fixedBinders = default)
        {
            var read = this.OriginAtUse(value, use, inference.Comparison, condition);
            if (read.Kind != OriginKind.Intersection)
            {
                return Proves(value, meet, condition, fixedBinders);
            }

            var shorter = this.OriginAtUse(meet, use, inference.Comparison, condition);
            for (var i = 0; i < read.Operands.Count; i++)
            {
                if (!Proves(read.Operands[i], shorter, condition, fixedBinders))
                {
                    return false;
                }
            }

            return true;
        }

        // One request of that question, `longer outlives shorter` in the cases `condition` and `fixedBinders` name, asked once in the solve.
        bool Proves(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition, BorrowPattern fixedBinders)
        {
            if (!inference.Proofs.TryGetValue((longer, shorter, condition, fixedBinders), out var proven))
            {
                proven = this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, inference.Comparison, condition, fixedBinders: fixedBinders);
                inference.Proofs.Add((longer, shorter, condition, fixedBinders), proven);
            }

            return proven;
        }

        // The fixed point over the variables not held: each takes its candidate from the solution reached (Limits) until a pass changes
        // none; false when it does not converge.
        bool Converge(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            for (var pass = 0; pass <= count * count; pass++)
            {
                var changed = false;
                for (var v = 0; v < count; v++)
                {
                    var variable = inference.Variables[v];
                    if (isHeld[v])
                    {
                        continue;
                    }

                    var candidate = Candidate(v, origins, inputs, slotValues);
                    if (!ReferenceEquals(SolvedValue(variable.Origin, origins, inputs, slotValues), candidate))
                    {
                        Set(variable.Origin, candidate, origins, inputs, slotValues);
                        changed = true;
                    }
                }

                if (!changed)
                {
                    return true;
                }
            }

            return false;
        }

        // Variable `v`'s candidate from the solution reached (Limits, RowCandidate): the one reading of the fixed point (Converge); an
        // opened variable's E is its upper meet alone (WriteOpenings, which marks as this does). Where its covariant row takes a lower
        // bound with no upper bound (RowCandidate's departure, PLAN G1208), the reading marks it with that lower bound (`departed`; G944),
        // which an outlives cycle may keep after a later reading has an upper bound (tw-g944-dep-order-i). The mark's scope is a covariant
        // row; an Unused row (a result-only variable, PLAN G1862) that takes its lower bound before its upper bound is valued is not
        // marked (G1208). Representative (Hold) reads the covariant row too, but only for a variable a fixed point left without a value,
        // where a covariant one has neither bound; only a selection's unconverged fixed point (Rounds goes on in a selection) can give it
        // a lower bound there, unmarked.
        BoundOrigin? Candidate(int v, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            var variable = inference.Variables[v];
            var row = SolveRow(variable.Polarity);
            var (upper, lower, _) = Limits(variable.Origin, variable.Polarity != 3, origins, inputs, slotValues);
            if (row == OriginVariance.Covariant && upper is null && lower is not null)
            {
                departed[v] = lower;
            }

            return this.RowCandidate(row, upper, lower, use, inference.Comparison);
        }

        // The rounds of the fixed point (Converge) and the representatives (Hold) until a round takes none; false when a fixed point does
        // not converge outside a selection.
        bool Rounds(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            for (var round = 0; round <= count; round++)
            {
                if (!Converge(isHeld, origins, inputs, slotValues) && !select)
                {
                    return false;
                }

                if (!Hold(isHeld, origins, inputs, slotValues))
                {
                    break;
                }
            }

            return true;
        }

        // The openings in stages after the first rounds: each stage writes every waited variable's solution from the state reached
        // (WriteOpenings) and runs the rounds over the other variables, until a stage writes no new value. They settle within count + 1
        // stages (DECISIONS R7-M266): where every variable read between opened ones takes a meet, the fold, the well-formedness
        // shortening, an invariant's equality or a representative that is no strongest lower bound, each value keeps every call region it
        // read, as no premise bounds those regions from below during the solve; so an Origin reaches an opened variable's E along a
        // simple chain of opened variables, one stage for each, and a chain back to the variable's own region joins E there (Open). So at
        // most K stages, K the opened variables, write a new value, and an invariant one's switch to its fixed equality partner, proven
        // equal to its meet, adds one, that variable being counted. A strongest lower bound can drop a region it read and is outside that
        // proof. A stage past them is a broken contract, in a selection too.
        bool Openings(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            for (var stage = 0; stage <= count; stage++)
            {
                if (!WriteOpenings(isHeld, origins, inputs, slotValues))
                {
                    return true;
                }

                if (!Rounds(isHeld, origins, inputs, slotValues))
                {
                    return false;
                }
            }

            throw new InvalidOperationException("The call solve's openings wrote a new value past count + 1 stages (InternalInvariant; DECISIONS R7-M266).");
        }

        // J2 (SPEC 15.3.6, 10.5.1; the owner's O-362 (a)): a waited variable's solution is the covariant candidate written out, the meet
        // of its evidence candidate E and the call's region (CallRegion), which stands for the bounds the waiting part gives after
        // selection and for its case limits (SPEC 8.15.2); without an evidence candidate the region alone. E is the meet of the
        // variable's every-case upper bounds without its own waiting part (SPEC 15.3.6: a lower bound gives no covariant candidate): read
        // from the state reached (Limits), where every other variable is read in turn at its solution, an opened one at its
        // `(E and region)` (SPEC 15.3.6: a bound that is another variable stays that variable, whose candidate is read in turn; PLAN
        // G1801 (13)); in the first stage E alone, as the first rounds solve every variable without the waiting parts. E is kept beside
        // the region (OriginInference.Open): where the first solve's candidate holds the variable's own region, reading in turn came back
        // to the variable (a reading cycle, one variable by SPEC 15.3.6), and the region is read there at the kept E, so an Origin that
        // reached the variable in the same stage as its region joins E. A later run writes the first solve's spelling again (SPEC
        // 10.5.4): what its completed waiting part gives bounds the region, recorded on that spelling, never E (PLAN G2043; DECISIONS
        // R7-M327). Every solution is read from the one state before any is written, so no order
        // of the variables decides one (as Hold's representatives). Each waited variable is held at its solution and every other
        // variable released, so the rounds that follow read the solutions in turn (a clause, an input's premise, a result premise). True
        // when a written value changed; false when the solve opens none.
        bool WriteOpenings(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            var changed = false;
            var solutions = this.originScratch.Rent(count);
            try
            {
                for (var v = 0; v < count; v++)
                {
                    var variable = inference.Variables[v].Origin;
                    if (!inference.OpensRegion.Contains(variable))
                    {
                        solutions[v] = null!;
                        continue;
                    }

                    var region = this.CallRegion(use, variable);
                    var (upper, lower, _) = Limits(variable, true, origins, inputs, slotValues);
                    departed[v] = upper is null && lower is not null ? lower : departed[v];
                    solutions[v] = inference.FixedAt(variable) ?? (upper is not null ? this.Meet(inference.Open(this, region, upper), region) : region);
                }

                for (var v = 0; v < count; v++)
                {
                    isHeld[v] = solutions[v] is not null;
                    if (isHeld[v] && !ReferenceEquals(SolvedValue(inference.Variables[v].Origin, origins, inputs, slotValues), solutions[v]))
                    {
                        Set(inference.Variables[v].Origin, solutions[v], origins, inputs, slotValues);
                        changed = true;
                    }
                }
            }
            finally
            {
                this.originScratch.Return(solutions, clearArray: true);
            }

            return changed;
        }

        // The representatives of the variables still without a solution, taken from the solution reached and held. False when none is
        // taken. SPEC 15.3.6 reads a bound that is another variable at its candidate, in turn (Reads): a variable whose representative reads one of the call's
        // slot variables without a value, itself or through a variable not held (whose value the fixed point formed from part of its
        // row is no candidate yet), waits while some variable reads none. Where every one reads one, a reading cycle is taken at once:
        // each variable that every slot variable it reads reads back (PLAN G2342: an evidence variable between two slot variables,
        // rc2-wv-v). A variable outside that cycle waits for the cycle's candidates, so a partial value never feeds a held one (rev3:
        // t2 reads EVq only once EVq's premise p is held).
        bool Hold(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            var taken = false;
            var representatives = this.originScratch.Rent(count);
            var edges = this.flagScratch.Rent(count * count);
            var reads = this.flagScratch.Rent(count * count);
            try
            {
                Array.Clear(edges, 0, count * count);
                Array.Clear(reads, 0, count * count);
                for (var i = 0; i < count; i++)
                {
                    if (!isHeld[i])
                    {
                        Edges(i, isHeld, edges);
                    }
                }

                var ready = false;
                for (var i = 0; i < count; i++)
                {
                    if (SolvedValue(inference.Variables[i].Origin, origins, inputs, slotValues) is null)
                    {
                        Reads(i, i, edges, reads);
                        for (var j = 0; j < count; j++)
                        {
                            var slot = inference.Variables[j].Origin;
                            reads[(i * count) + j] &= inference.SolvesSlotVariable(slot) && SolvedValue(slot, origins, inputs, slotValues) is null;
                        }

                        ready |= Array.IndexOf(reads, true, i * count, count) < 0;
                    }
                }

                for (var i = 0; i < count; i++)
                {
                    representatives[i] = (SolvedValue(inference.Variables[i].Origin, origins, inputs, slotValues) is null && Takes(i, ready, reads)
                        ? Representative(i, origins, inputs, slotValues) : null)!;
                }

                for (var i = 0; i < count; i++)
                {
                    if (representatives[i] is { } representative)
                    {
                        Set(inference.Variables[i].Origin, representative, origins, inputs, slotValues);
                        isHeld[i] = taken = true;
                    }
                }

                // PLAN G2342 (SPEC 15.3.6, 10.8, 10.7): once no representative is taken, a skeleton's slot variable that reached no
                // candidate is a local region, its own, and is held at it; every variable bounded through it (an occurrence's evidence
                // variable, instantiated at the slot) reads that one region in the rounds that follow. So the occurrences that bind a
                // slot share one value, and no binding's order decides which. A local region is an executable body's alone (15.3.6:
                // elsewhere an annotation is needed); a call is an expression, formed in one (FormationFrame.Body: a body's or an
                // initializer's), and only a call's solve has slot variables (SolvesSlotVariable: the variable's Binder is its Use).
                // Variables on a cycle of every-case outlives bounds are equal and solved as one (15.3.6, as Representative reads them),
                // so the skeleton's slot variables on one cycle are held at one region: the first one's (cyc-val-v).
                var own = !taken;
                for (var i = 0; own && i < count; i++)
                {
                    var slot = inference.Variables[i].Origin;
                    if (SolvedValue(slot, origins, inputs, slotValues) is null && inference.SolvesSlotVariable(slot) && this.EvidenceOf(slot) is null)
                    {
                        Set(slot, OwnRegion(i, slot, origins, inputs, slotValues), origins, inputs, slotValues);
                        isHeld[i] = taken = true;
                    }
                }
            }
            finally
            {
                this.flagScratch.Return(reads);
                this.flagScratch.Return(edges);
                this.originScratch.Return(representatives, clearArray: true);
            }

            return taken;
        }

        // The local region Hold's own-region step holds skeleton slot variable `i` at: that of an earlier one of its class (WalkClass) that
        // the step already held, else its own.
        BoundOrigin OwnRegion(int i, BoundOrigin slot, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            inference.WalkClass(inference.Variables[i].Origin);
            for (var u = 0; u < i; u++)
            {
                var member = inference.Variables[u].Origin;
                if (inference.ClassMembers.Contains(member) && inference.SolvesSlotVariable(member) && this.EvidenceOf(member) is null &&
                    SolvedValue(member, origins, inputs, slotValues) is { } held && IsSlotVariable(held))
                {
                    return held;
                }
            }

            return slot;
        }

        // Whether Hold takes variable `i`'s representative in this round: it reads no slot variable without a value (Reads), or, where
        // every variable reads one (not `ready`), every one it reads reads it back: a reading cycle, whose members read each other as
        // skipped (SPEC 15.3.6: "a bound that is another of them stays that variable, its candidate not read in turn").
        bool Takes(int i, bool ready, bool[] reads)
        {
            for (var j = 0; j < count; j++)
            {
                if (reads[(i * count) + j] && (ready || !reads[(j * count) + i]))
                {
                    return false;
                }
            }

            return true;
        }

        // The variables that variable `v`'s representative reads (Representative, Limits), each not held: an invariant one's fixed
        // equality partner reads none; else the ends of its upper bounds, those Limits reads (a limit only some Semantics cases require
        // where the solve folds it, Conditional), else of its lower bounds; and, outside an invariant row, its inputs' premises. A slot
        // variable that takes such a limit never waits on its lower bound (PLAN G2342; SPEC 10.8, 15.3.6 per case).
        void Edges(int v, bool[] isHeld, bool[] edges)
        {
            var (variable, polarity) = inference.Variables[v];
            var (upper, folds) = (false, inference.Conditional && !CaseOpened(variable));
            foreach (var bound in inference.Bounds)
            {
                if (polarity == 3 && bound.LongerVariable && !bound.ShorterVariable && ReferenceEquals(OriginInference.LowerBounded(bound), variable) &&
                    inference.IndexOf((Longer: bound.Shorter, Shorter: variable, LongerVariable: false, ShorterVariable: true)) >= 0)
                {
                    return;
                }

                upper |= bound.ShorterVariable && ReferenceEquals(OriginInference.UpperBounded(bound), variable) && (bound.Condition.IsNone || folds);
            }

            foreach (var bound in inference.Bounds)
            {
                if (upper ? bound.ShorterVariable && ReferenceEquals(OriginInference.UpperBounded(bound), variable) && (bound.Condition.IsNone || folds) && bound.LongerVariable
                    : bound.LongerVariable && ReferenceEquals(OriginInference.LowerBounded(bound), variable) && bound.ShorterVariable)
                {
                    Edge(v, upper ? bound.Longer : bound.Shorter, isHeld, edges);
                }
            }

            foreach (var premise in inference.WellFormed)
            {
                if (polarity != 3 && premise.LongerVariable && ReferenceEquals(premise.Shorter, variable))
                {
                    Edge(v, premise.Longer, isHeld, edges);
                }
            }
        }

        void Edge(int v, BoundOrigin end, bool[] isHeld, bool[] edges)
        {
            for (var j = 0; j < count; j++)
            {
                edges[(v * count) + j] |= !isHeld[j] && Names(end, inference.Variables[j].Origin);
            }
        }

        // The variables that variable `from`'s representative reads in turn (SPEC 15.3.6): every variable not held that it reaches
        // (Edges), a value the fixed point formed from part of a row being no candidate. Hold keeps, of those, the slot variables
        // without a value, once the walk is done (a walk that comes back to `from` marks it and goes on).
        void Reads(int from, int v, bool[] edges, bool[] reads)
        {
            for (var j = 0; j < count; j++)
            {
                if (edges[(v * count) + j] && !reads[(from * count) + j])
                {
                    reads[(from * count) + j] = true;
                    Reads(from, j, edges, reads);
                }
            }
        }

        static bool Names(BoundOrigin origin, BoundOrigin variable)
        {
            if (ReferenceEquals(origin, variable))
            {
                return true;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (Names(origin.Operands[i], variable))
                {
                    return true;
                }
            }

            return false;
        }

        // Writes an invariant variable whose fixed equality partners are apart, two not proven equal in every case (Apart), and whether its own equality
        // fails (Marked): the premises decide the relation of two partners, which the partners' fits form and record, and do not prove it in the cases
        // that have both places (their Conditions, SPEC 8.15.2). So a mark has a record, on which a check left out over it may rest: were both fits
        // proven, each at the class's one value (Fixed), the two would be equal. A body chain is no failure (IsBodyChain): A5 may accept its row. Every two
        // are asked, whatever the order of the arguments (PLAN G3104, B10), but none beside a region of the body once the variable is apart. The
        // variable's other bounds (a clause, a covariant binding, a premise) are checks of their own.
        void ReadEquality(BoundOrigin variable)
        {
            var apart = false;
            for (var i = inference.NextPartner(variable, 0, out var one); i >= 0; i = inference.NextPartner(variable, i + 1, out one))
            {
                if (apart && this.IsBodyChain(one, one, use, inference.Bounds[i].Condition))
                {
                    continue;
                }

                for (var j = inference.NextPartner(variable, i + 1, out var other); j >= 0; j = inference.NextPartner(variable, j + 1, out other))
                {
                    if (Equal(one, other, BorrowPattern.None))
                    {
                        continue;
                    }

                    if (!apart)
                    {
                        apart = true;
                        inference.Apart.Add(variable);
                    }

                    var condition = inference.Bounds[i].Condition | inference.Bounds[j].Condition;
                    if (!this.IsBodyChain(one, other, use, condition) && (condition.IsNone || !Equal(one, other, condition)))
                    {
                        inference.Marked.Add(variable);
                        return;
                    }
                }

                if (!apart)
                {
                    return; // Each equals the first.
                }
            }
        }

        bool Equal(BoundOrigin one, BoundOrigin other, BorrowPattern condition)
            => this.ProvesOriginOutlives(one, other, use, this.formingBody, inference.Comparison, condition) && this.ProvesOriginOutlives(other, one, use, this.formingBody, inference.Comparison, condition);

        // G1128 R1.3 (i) (G147 rulings 23, 26) and G944 (the owner's O-710 (a), O-712 (a)): each of the solve's published facts over its
        // variables (OriginInference.Marked, Apart, Folded) grows from the variables the solve wrote it for (an own equality failed; the fold, the
        // departure) to every variable whose bounds or premises read one, as an upper or a lower bound, a direct read inside the solve.
        void Grow(List<BoundOrigin> facts)
        {
            for (var grown = facts.Count != 0; grown;)
            {
                grown = false;
                foreach (var variable in inference.Variables)
                {
                    if (!OriginInference.Reads(facts, variable.Origin) && ReadsBound(facts, variable.Origin))
                    {
                        facts.Add(variable.Origin);
                        grown = true;
                    }
                }
            }
        }

        // Whether a bound or an input's premise of `variable` names a variable of `facts` (Marked, Folded) at its other end, itself or as
        // an operand of a meet.
        bool ReadsBound(List<BoundOrigin> facts, BoundOrigin variable)
        {
            foreach (var bound in inference.Bounds)
            {
                if ((ReferenceEquals(OriginInference.UpperBounded(bound), variable) && OriginInference.Reads(facts, bound.Longer)) || (ReferenceEquals(OriginInference.LowerBounded(bound), variable) && OriginInference.Reads(facts, bound.Shorter)))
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

        // G944 (SPEC 15.3.6; the owner's O-713 (a')): whether `value` still holds an operand of `lower`, the lower bound a departure took
        // (Candidate), other than the call's own regions (CallRegion, a Type slot's region), itself or as an operand of a meet.
        bool Holds(BoundOrigin value, BoundOrigin lower)
        {
            if (value.Kind != OriginKind.Intersection)
            {
                return (!IsCallRegion(value) || !ReferenceEquals(value.Binder, use)) && HoldsOrigin(lower, value);
            }

            for (var i = 0; i < value.Operands.Count; i++)
            {
                if (Holds(value.Operands[i], lower))
                {
                    return true;
                }
            }

            return false;
        }

        // The representative of a variable without a principal solution (above): an invariant one's fixed equality partner, an Origin
        // that bounds it from both sides; else the meet of its upper bounds, else its strongest lower bound.
        BoundOrigin? Representative(int v, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            var variable = inference.Variables[v];
            if (Partner(variable) is { } partner)
            {
                return partner;
            }

            // SPEC 15.3.6: variables connected by a cycle of outlives relations are equal and solved as one, so the representative of
            // one reads, for every other variable of its class (WalkClass) still without a value, that one's fixed equality partner or upper
            // bounds too (one with a value is read through the bound itself); one of it without a value stays that variable.
            var (upper, lower, _) = Limits(variable.Origin, variable.Polarity != 3, origins, inputs, slotValues);
            inference.WalkClass(variable.Origin);
            foreach (var other in inference.Variables)
            {
                if (!ReferenceEquals(other.Origin, variable.Origin) && inference.ClassMembers.Contains(other.Origin) && SolvedValue(other.Origin, origins, inputs, slotValues) is null &&
                    (Partner(other) ?? Limits(other.Origin, other.Polarity != 3, origins, inputs, slotValues).Upper) is { } more)
                {
                    upper = upper is null ? more : this.CandidateMeet(upper, more, former);
                }
            }

            return this.RowCandidate(OriginVariance.Covariant, upper, lower, use, inference.Comparison);
        }

        // An invariant variable's own fixed equality partner (Value): an Origin that bounds it from both sides.
        BoundOrigin? Partner((BoundOrigin Origin, int Polarity) variable)
        {
            inference.ClassPartners.Clear();
            for (var at = inference.NextPartner(variable.Origin, 0, out var partner); variable.Polarity == 3 && at >= 0; at = inference.NextPartner(variable.Origin, at + 1, out partner))
            {
                inference.ClassPartners.Add(partner);
            }

            return Value();
        }

        // The value that the fixed partners of one equality (OriginInference.ClassPartners) give, null for none. SPEC 15.3.6, 15.6.1: they are
        // equal, so which of them is the value never depends on which input states it first. An Origin that holds no region of the body is the
        // value and a region alone is checked against it, and that region is the value before a meet that holds one, whose other operands'
        // relations to it are rows of their own. Where no region stands alone, such a meet is the value before one that holds none: it alone
        // says what its region is equal to. The fits and the checks owe that they are equal.
        BoundOrigin? Value()
        {
            var (exact, region, meet) = ((BoundOrigin?)null, (BoundOrigin?)null, (BoundOrigin?)null);
            foreach (var partner in inference.ClassPartners)
            {
                ref var first = ref RegionIn(partner, this.formingBody) ? ref region : ref NamesBodyRegion(partner, this.formingBody) ? ref meet : ref exact;
                first ??= partner;
            }

            return region is null ? meet ?? exact : exact ?? region;
        }

        // Writes OriginInference.Fixed from the variables whose partners are apart, each class once.
        void FixClasses()
        {
            foreach (var variable in inference.Apart)
            {
                if (!inference.Fixed.ContainsKey(variable))
                {
                    inference.WalkClass(variable);
                    var value = Value();
                    foreach (var member in inference.ClassMembers)
                    {
                        inference.Fixed.TryAdd(member, value);
                    }
                }
            }
        }

        // G1801 (13): a variable the call opens (OpensRegion) for limits only some cases require (CaseLimited): the solve publishes those
        // limits beside E (OriginInference.Limit) and Folded leaves it out. Both facts are written before the solve, so no pass decides it.
        bool CaseOpened(BoundOrigin variable)
            => inference.CaseLimited.Contains(variable) && inference.OpensRegion.Contains(variable);

        // The first variable without a solution that leaves `expression` unresolved: the expression itself or an operand of its meet.
        BoundOrigin Open(BoundOrigin expression, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            for (var i = 0; i < expression.Operands.Count; i++)
            {
                if (this.SolvedOrigin(inference, expression.Operands[i], substitute: true, origins, inputs, slotValues) is null)
                {
                    return Open(expression.Operands[i], origins, inputs, slotValues);
                }
            }

            return expression;
        }

        void Set(BoundOrigin origin, BoundOrigin? value, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
        {
            if (IsSlotVariable(origin))
            {
                slotValues[SlotVariableIndex(origin, slotValues)] = value!;
                return;
            }

            var values = origin.Kind == OriginKind.Parameter ? origins : inputs;
            values[VariableIndex(origin, values)] = value!;
        }

        // A bound's other end as a bound of a variable: none when it reads a marked variable in a comparison (G1128 R1.3 (i), G147 ruling 43
        // (4)), whose held value is a stand-in that no check there reads, so it bounds no other variable either (rule W inside the solve), and a
        // variable bounded through it takes its candidate from its other bounds. In a call it bounds as any other: its checks are owed at each
        // partner that the value may stand for (OweOverMarks), and the arguments' own fits tie the partners.
        BoundOrigin? Bounding(BoundOrigin end, bool substitute, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
            => InComparison(inference.Comparison) && inference.ReadsMarked(end) ? null : this.SolvedOrigin(inference, end, substitute, origins, inputs, slotValues);
    }

    // SolveOriginInferenceInSession's reading of an end: a variable as its value, a projection's atom with the variables it names so read, a
    // meet operand by operand (none where an operand has none), any other Origin itself; unread where `substitute` is false. Each atom of a
    // projection is then read at the call (AtomsAtUse).
    private BoundOrigin? SolvedOrigin(
        OriginInference inference, BoundOrigin expression, bool substitute, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
    {
        if (!substitute)
        {
            return this.AtomsAtUse(expression, inference.Use);
        }

        if (inference.IsVariable(expression))
        {
            return SolvedValue(expression, origins, inputs, slotValues);
        }

        if (expression.Projection is { } projection && this.AtomNamesVariable(inference, expression))
        {
            // SPEC 8.2.3 (PLAN G2414): the atom of the projection with each variable it names read as its value; open while one is.
            foreach (var node in this.SummaryOf(projection).Nodes)
            {
                if (inference.NamesVariable(node) && this.SolvedOrigin(inference, node, substitute: true, origins, inputs, slotValues) is null)
                {
                    return null;
                }
            }

            return this.SubstituteType(this.SlotValuesOf(projection, inference, slotValues), inference.Binder, [], default, origins, inputs) is { Kind: BoundTypeKind.AssociatedProjection } read
                ? this.AtomsAtUse(this.ProjectionAtom(read), inference.Use) : expression;
        }

        if (expression.Kind != OriginKind.Intersection)
        {
            return this.AtomsAtUse(expression, inference.Use);
        }

        var image = new SolvedImage(this, inference, origins, inputs, slotValues);
        var meet = this.MeetImage(expression, ref image, out var none);
        return none ? null : meet;
    }

    private readonly ref struct SolvedImage(
        Binding binding, OriginInference inference, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues) : IOriginImage
    {
        private readonly Span<BoundOrigin> origins = origins;
        private readonly Span<BoundOrigin> inputs = inputs;
        private readonly Span<BoundOrigin> slotValues = slotValues;

        public BoundOrigin? Of(BoundOrigin atom) => binding.SolvedOrigin(inference, atom, substitute: true, this.origins, this.inputs, this.slotValues);
    }

    // OriginInference.Limit's image of an operand: the variable's region read as `static` (Meet drops it), any other atom itself.
    private readonly struct StaticRegionImage(BoundOrigin region) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => ReferenceEquals(atom, region) ? BoundOrigin.Static : atom;
    }

    // The call solve's reading of SPEC 15.3.6's table (DECISIONS BU-221; R7-O2 A1), read by the solve's fixpoint and the representative:
    // a variable's candidate by its row from the meet of its upper bounds (`upper`) and its strongest lower bound (`lower`,
    // StrongestLowerBound); contravariant the lower bound and a variable at no position the meet, else the lower bound, as SPEC states
    // them. It departs from the table twice: a covariant variable without an upper bound takes the lower bound (the
    // table: none), and an invariant one gives none unless its meet and its lower bound are proven equal (the table: otherwise the
    // covariant, else the contravariant candidate), which the representative then takes. Removed when the solve reads the table itself
    // (PLAN G1208: one owner moves the solve's records); the call solve's Candidate marks each covariant departure where it is taken,
    // keeping the latest (G944; OriginInference.Folded), and the mark goes with it; a local region's candidate is the table's
    // (Binding.LocalRegions' VarCandidate). Proofs at `use` in `comparison`.
    private BoundOrigin? RowCandidate(OriginVariance row, BoundOrigin? upper, BoundOrigin? lower, Koto use, in CallableInstance comparison)
        => row switch
        {
            OriginVariance.Contravariant => lower,
            OriginVariance.Invariant => upper is not null && lower is not null && this.ProvesOriginOutlives(upper, lower, use, this.formingBody, comparison) &&
                this.ProvesOriginOutlives(lower, upper, use, this.formingBody, comparison) ? upper : null,
            _ => upper ?? lower,
        };

    // SPEC 15.3.6 (DECISIONS BU-221): of `lowers` in their order, the lower bound proven to outlive every other: each one proven to outlive
    // the one held so far replaces it; once a pair is incomparable (`conflict`: the one held and the first lower bound that neither outlives
    // nor is outlived by it, as indices; (-1, -1) with none), the first one proven to outlive every lower bound, whatever the order, none
    // when none is. Proofs at `use` in `comparison`, in the case `condition` (SPEC 15.6.5; None: every case).
    private BoundOrigin? StrongestLowerBound(ReadOnlySpan<BoundOrigin> lowers, Koto use, in CallableInstance comparison, BorrowPattern condition, out (int Lower, int Floor) conflict)
    {
        conflict = (-1, -1);
        var held = -1;
        for (var i = 0; i < lowers.Length; i++)
        {
            if (held < 0 || this.ProvesOriginOutlives(lowers[i], lowers[held], use, this.formingBody, comparison, condition))
            {
                held = i;
            }
            else if (conflict.Floor < 0 && !this.ProvesOriginOutlives(lowers[held], lowers[i], use, this.formingBody, comparison, condition))
            {
                conflict = (held, i);
            }
        }

        if (conflict.Floor < 0)
        {
            return held < 0 ? null : lowers[held];
        }

        for (var i = 0; i < lowers.Length; i++)
        {
            var every = true;
            for (var k = 0; every && k < lowers.Length; k++)
            {
                every = this.ProvesOriginOutlives(lowers[i], lowers[k], use, this.formingBody, comparison, condition);
            }

            if (every)
            {
                return lowers[i];
            }
        }

        return null;
    }

    // G1801 (13) (SPEC 8.15.2, 15.6.5; PLAN G834): at a call's opening (SlotSolution.OpenWaited), from the bounds its run collected
    // so far (the arguments', the inputs' premises, the callee's declared relations and its result premises: CollectDeclaredRelations,
    // AddResultBounds), each variable the call may open (OriginInference.Openable) whose fold (Conditional) would make one value of limits
    // that differ by case: a limit only some cases require (CaseLimit) that is not proven there to outlive the meet of its every-case
    // limits, if it has any (SPEC 15.3.6: a case without an upper bound reads the bounds it has, the opened region's row; PLAN G1957 C2),
    // that name no variable (a case limit's longer end is the argument's Origin as collected, CollectOriginInference, or, an input
    // premise's, a variable, read through its own limits: Outlives; an every-case limit whose
    // end is a variable expression (LongerVariable; an argument's Origin never is, the callee's own in a recursive call included) and
    // names a variable is read in the fixpoint, outside this meet, so the test may only open more, where the region's value is that
    // limit's meet in every case). A variable another variable of the solve is bounded through (a clause, an input's premise, a result
    // premise) opens too: that variable reads its solution `(E and region)` in turn (the solve's Openings), a reader that is itself
    // opened and J2's waited variables' included (PLAN G1801 (13)). A bound added after the opening in the run is not read: a fitted
    // literal's is an input bound, whose longer end is no variable. Written each run, as the bounds it reads are the run's
    // (BeginOriginInference clears both); an opened variable keeps one spelling across runs through its kept E (OriginInference.Open).
    // The opening rule reads it (`waited`).
    // A variable a Constraint of the candidate reads is tested as any other (G944; the owner's O-670 (a)): step five proves the
    // Constraint in each Semantics case at the region's value there (CheckCaseConstraints), never at the spelling `(E and region)`, so
    // O-368 (a)'s reason (a premise names no call region) does not hold for it. The region of an opened
    // variable is fixed at its call (RecordOpening; R7-M256 as amended), a fixed Origin equal to its value in each case, so a variable
    // opens only where each limit it reads here is fixed in the body: a fixed Origin, or a region fixed at its call (FixedAtCall). A case
    // limit's longer end is tested as collected: a callee Origin (a result premise's, AddResultBounds; a declared relation's, TakeCallBounds)
    // is fixed by its Kind, so the limit opens whatever that Origin's value and whoever states it (DECISIONS R7-M358; its obligation reads
    // that value, one for every case: PLAN G834-b), while an argument's or an own end's finite Origin, or a free region, keeps the fold
    // (tw-m-fin-v; PLAN G834's oe-fin-call-i). An every-case limit that names a variable is read in the fixpoint, so
    // E may be that variable's value, which this test does not see (tw-m-fin2-i: one more record, counted under Q13; closing it here
    // would fold tw-r5-r13z, valid). A variable that a position without evidence names (`waited`, J2's waiting set) is tested only where a
    // bound holds it in every case: R7-M256's gate (b) stays for it alone (WaitsWithoutE, which states why and when it goes); one with such a
    // bound is tested as any other. Each case-limited variable is added to `waited` (rented where no position waits), which the opening rule
    // reads.
    private void CollectCaseLimits(in SlotSolution solution, ref WaitedNames? waited)
    {
        // Invariant: Comparison is unset here (only OpenWaited calls this; only CallableContracts and FunctionTypes set it, on their own states).
        if (solution.OriginInference is not { } inference || InComparison(inference.Comparison))
        {
            return; // SPEC 15.3.6, 15.3.7: a comparison's candidate is one Origin for every case (O-233 (C)).
        }

        this.TakeCallBounds(inference, waited); // A case-free call too: its one case (G2842).
        if (!inference.Conditional)
        {
            return;
        }

        var (positions, binder) = (waited, solution.Binder);
        foreach (var variable in inference.Variables)
        {
            if (variable.Polarity != 1 || !inference.Openable(variable) || WaitsWithoutE(variable.Origin))
            {
                continue;
            }

            BoundOrigin? every = null;
            foreach (var bound in inference.Bounds)
            {
                if (bound is { Condition.IsNone: true, ShorterVariable: true } && ReferenceEquals(OriginInference.UpperBounded(bound), variable.Origin))
                {
                    every = bound.LongerVariable && inference.NamesVariable(bound.Longer) ? every : every is null ? bound.Longer : this.Meet(every, bound.Longer);
                }
            }

            for (var i = 0; i < inference.LimitCount; i++)
            {
                if (inference.CaseLimit(i, variable.Origin) is (var longer, var substitute, var condition) && (every is null || !Outlives(longer, substitute, every, condition)))
                {
                    if ((every is null || this.FixedLimit(every)) && FixedLimits(variable.Origin))
                    {
                        inference.CaseLimited.Add(variable.Origin);
                    }

                    break;
                }
            }
        }

        // K2 (PLAN G2456; SPEC 8.15.2, 15.3.6): a variable a case limit of which names a variable opened for its case limits is case-limited
        // too, as that limit's value is a region fixed at its call (FixedAtCall), different by case, which the fold would make one value
        // for every case: a pass over the variables, again until none is added (a0, then q through a clause `a0 outlives q` that takes part
        // only where a0 reaches, TakeCallBounds).
        for (var grown = inference.CaseLimited.Count > 0; grown;)
        {
            grown = false;
            foreach (var variable in inference.Variables)
            {
                if (!inference.Openable(variable) || inference.CaseLimited.Contains(variable.Origin) || WaitsWithoutE(variable.Origin) || !FixedLimits(variable.Origin))
                {
                    continue;
                }

                for (var i = 0; i < inference.LimitCount; i++)
                {
                    if (inference.CaseLimit(i, variable.Origin) is (var longer, _, _) && OriginInference.Reads(inference.CaseLimited, longer))
                    {
                        inference.CaseLimited.Add(variable.Origin);
                        grown = true;
                        break;
                    }
                }
            }
        }

        if (inference.CaseLimited.Count > 0)
        {
            var names = waited ?? solution.RentNames();
            var waiting = names.Waiting;
            foreach (var limited in inference.CaseLimited)
            {
                this.AddOriginNames(limited, solution, ref waiting);
            }

            waited = names with { Waiting = waiting };
        }

        // Whether a case limit's longer end as collected (OriginInference.CaseLimit) is proven to outlive `every` in the cases `condition`: a
        // premise's that is a variable through each limit that variable has here, since its value is their meet (none without one).
        bool Outlives(BoundOrigin longer, bool substitute, BoundOrigin every, BorrowPattern condition)
        {
            if (!substitute || !inference.IsVariable(longer))
            {
                return this.ProvesOriginOutlives(longer, every, inference.Use, this.formingBody, inference.Comparison, condition);
            }

            foreach (var bound in inference.Bounds)
            {
                if (bound.ShorterVariable && ReferenceEquals(OriginInference.UpperBounded(bound), longer) &&
                    !this.ProvesOriginOutlives(bound.Longer, every, inference.Use, this.formingBody, inference.Comparison, condition))
                {
                    return false;
                }
            }

            return true;
        }

        // Whether `variable` opens by J2's rule alone: a position without evidence names it (`positions`, J2's waiting set) and no bound of
        // the run holds it in every case (an every-case `Bounds` entry, dev's `bounded`: R7-M328's E for a variable an evidence row names; a
        // premise-solved variable's every-case premise is not one, and the first loop's polarity gate skips such a variable before this).
        // Its region is then R7-M328's Unevidenced one, whose fixing R7-M328's guard decides after its call's last relation (FixCallRegions),
        // its waiting part's bounds among those it reads (r-vars-v, r-free-v); case-limiting it would fix it at the opening
        // (RegionFixing.CaseLimits), past that guard. A waited variable with such a bound is tested as any other: that bound bounds its region
        // in every case, so its call fixes it either way, and its case limits are its value's in their cases (SPEC 8.15.2), which no fit of
        // the call records where an input premise gives one (PLAN G2456; DECISIONS, c1b-3 commit 2's entry: its with-E half was a class-1
        // leak). Temporary: it goes at the first of (i) RS-6b removing R7-M328's guard and LocalRegion.Unevidenced (R7-M350), (ii) the owner's
        // G2154-b answer labelling r-vars-v I, (iii) G834-b's per-case solve removing this opening test. Check for (i) and (ii): without it,
        // r-vars-v, r-free-v, rvars-own-v, r-thr-i, cor-row621 and cor-row624 (V) keep their verdicts.
        bool WaitsWithoutE(BoundOrigin variable)
        {
            if (positions?.Waiting.Contains(OriginNameIndex(binder, variable)) != true)
            {
                return false;
            }

            foreach (var bound in inference.Bounds)
            {
                if (bound is { Condition.IsNone: true, ShorterVariable: true } && ReferenceEquals(OriginInference.UpperBounded(bound), variable))
                {
                    return false;
                }
            }

            return true;
        }

        // Whether each case limit of `variable` is fixed in the body (FixedLimit).
        bool FixedLimits(BoundOrigin variable)
        {
            foreach (var bound in inference.Bounds)
            {
                if (bound is { Condition.IsNone: false, ShorterVariable: true } && ReferenceEquals(OriginInference.UpperBounded(bound), variable) && !this.FixedLimit(bound.Longer))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // SPEC 15.3.6, 8.15.2 (the owner's O-1048 (D′); M's rulings 12-21 points 1-3, 4r and 13:4x; PLAN G2456 K1, G2842, G2090): each every-case
    // relation `X outlives Y` that the call states between two of its own variables, by a written clause or a premise that its result publishes
    // (the bounds with a Clause, an equality aside), enters two sides, each in
    // the least cases where it takes part (CallTakingCases, the one answer, asked twice): Y's upper side where X takes part in Y's
    // candidate, X's lower side where Y takes part in X's. One entry per least case (OriginInference.Bounds' Sides), both sides in one
    // entry where their cases agree, none for a side that takes part in no case. An upper side present in some cases only is a case limit,
    // which the opening reads (CollectCaseLimits; K2) and step five reads per case; the solve reads a lower side wherever it is collected
    // (Floor: one solution for every case, PLAN G2880). Every answer is asked before any bound changes, as each walk reads the bounds as
    // collected. Written at the opening, the one writer, after the run's last bound but the waiting part's, whose variables (`waited`)
    // give something in every case (IndexCallRows).
    private void TakeCallBounds(OriginInference inference, WaitedNames? waited)
    {
        var (cases, bounds) = (this.takingCases, this.takingBounds);
        cases.Clear();
        bounds.Clear();
        for (var i = 0; i < inference.Bounds.Count; i++)
        {
            if (inference.Bounds[i] is { Condition.IsNone: true, LongerVariable: true, ShorterVariable: true, Clause: not null, Equality: false } bound &&
                inference.IsVariable(bound.Longer) && inference.IsVariable(bound.Shorter))
            {
                bounds.Add((i, 0, 0, 0));
            }
        }

        try
        {
            if (bounds.Count == 0)
            {
                return;
            }

            this.IndexCallRows(inference, waited);

            var asked = 0;
            for (var b = 0; b < bounds.Count; b++)
            {
                var (bound, first) = (inference.Bounds[bounds[b].Bound], cases.Count);
                this.CallTakingCases(bound.Longer, cases);
                var upper = cases.Count;
                this.CallTakingCases(bound.Shorter, cases);
                if (upper - first != 1 || !cases[first].IsNone || cases.Count - upper != 1 || !cases[upper].IsNone)
                {
                    bounds[asked++] = (bounds[b].Bound, first, upper, cases.Count);
                }
            }

            bounds.RemoveRange(asked, bounds.Count - asked);
        }
        finally
        {
            this.EndCallRows();
        }

        for (var b = bounds.Count - 1; b >= 0; b--)
        {
            var (index, first, upper, end) = bounds[b];
            var same = upper - first == end - upper;
            for (var k = 0; same && k < upper - first; k++)
            {
                same = cases[first + k] == cases[upper + k];
            }

            for (var i = first; i < upper; i++)
            {
                inference.AddSides(index, cases[i], same ? OriginInference.BothSides : OriginInference.UpperSide);
            }

            for (var i = upper; !same && i < end; i++)
            {
                inference.AddSides(index, cases[i], OriginInference.LowerSide);
            }

            inference.Bounds.RemoveAt(index);
        }
    }

    // Whether a limit is fixed in the forming body, its meet's every operand: a fixed Origin there (FixedIn), or a call's region fixed at
    // its call (FixedAtCall), whose value is a fixed Origin in each case.
    private bool FixedLimit(BoundOrigin limit)
    {
        if (limit.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < limit.Operands.Count; i++)
            {
                if (!this.FixedLimit(limit.Operands[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return FixedIn(limit, this.formingBody) || this.FixedAtCall(limit);
    }

    // SPEC 15.3.4, 10.7, 10.8 (DECISIONS BU-221): the Function Type pairs that a walk over a callee's Type and an actual one is inside, as the
    // per-call binders (BoundType.Binder) of both sides. Each side's own per-call Origins there (an Input Origin of its binder) are that
    // Type's quantification, which the Type relation corresponds position by position: at any slot or depth they are no bound of the
    // call's Origins (CollectOriginInference) and no proposal for one (MatchInputOrigins, MatchResultOrigins). A rigid Origin
    // (BoundOrigin.IsRigid) is none of them, whatever syntax it names: the pair's comparison quantifies it, around the pairs of its parts.
    // Enter before a pair's parts and Leave with what it returned after them.
    private readonly struct PairQuantifiers(List<Koto> binders)
    {
        internal int Enter(BoundType pattern, BoundType actual)
        {
            var enclosing = binders.Count;
            if (pattern.Kind == BoundTypeKind.Function && actual.Kind == BoundTypeKind.Function)
            {
                if (pattern.Binder is { } own)
                {
                    binders.Add(own);
                }

                if (actual.Binder is { } other)
                {
                    binders.Add(other);
                }
            }

            return enclosing;
        }

        internal void Leave(int enclosing) => binders.RemoveRange(enclosing, binders.Count - enclosing);

        // An Origin that, or an operand of which, one of the pairs quantifies per call.
        internal bool Quantifies(BoundOrigin origin)
        {
            for (var i = 0; origin.Kind == OriginKind.Input && !origin.IsRigid && i < binders.Count; i++)
            {
                if (ReferenceEquals(origin.Binder, binders[i]))
                {
                    return true;
                }
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (this.Quantifies(origin.Operands[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class OriginInference
    {
        // The use whose premises and pair binders the solve's proofs read, its one source of the use, and the function or enum whose
        // Origins it binds: set when the state is rented (RentInference), cleared when it is returned.
        internal Koto Use { get; set; } = null!;

        internal Koto Binder { get; set; } = null!;

        // Each bound with its source (SPEC 15.6.1): the comparison's member whose position collected it (a parameter n + 1, the result
        // ComparisonFailure.ResultStep), else its Clause, the declared clause or, for a premise that the binder's result publishes, the
        // binder itself (IsResultPremise); neither, an argument's or an expected result's bound of a call. Its Condition is the pair
        // binders' numbers that every case of the entry has (SPEC 15.6.5: PairSlotCondition, a side's TakeCallBounds), None for every case. A bound's cases are
        // the union of its entries' (Add), so it exists in every case exactly when one entry has Condition None.
        internal List<(BoundOrigin Longer, BoundOrigin Shorter, bool LongerVariable, bool ShorterVariable,
            byte Member, Koto? Clause, bool Equality, BorrowPattern Condition, byte Sides)> Bounds { get; } = new();

        // A bound's sides (Bounds' Sides): its shorter end's upper bound, its longer end's lower bound. Every producer writes both (Add);
        // the one writer of one side alone is TakeCallBounds (SPEC 15.3.6's exclusion asked per side, O-1048 (D′); M's ruling 12-21 13:4x).
        // Written only by Add (both) and AddSides, read only through UpperBounded and LowerBounded: every reader of an entry as an upper or
        // a lower bound goes through them (a tuple element cannot be private; no other member names it).
        internal const byte UpperSide = 1;
        internal const byte LowerSide = 2;
        internal const byte BothSides = UpperSide | LowerSide;

        // The end `bound` gives an upper bound, its shorter end, where the entry carries that side; else none.
        internal static BoundOrigin? UpperBounded(in (BoundOrigin Longer, BoundOrigin Shorter, bool LongerVariable, bool ShorterVariable, byte Member, Koto? Clause, bool Equality, BorrowPattern Condition, byte Sides) bound)
            => (bound.Sides & UpperSide) != 0 ? bound.Shorter : null;

        // The end `bound` gives a lower bound, its longer end, where the entry carries that side; else none.
        internal static BoundOrigin? LowerBounded(in (BoundOrigin Longer, BoundOrigin Shorter, bool LongerVariable, bool ShorterVariable, byte Member, Koto? Clause, bool Equality, BorrowPattern Condition, byte Sides) bound)
            => (bound.Sides & LowerSide) != 0 ? bound.Longer : null;

        internal List<(BoundOrigin Origin, int Polarity)> Variables { get; } = new();

        // SPEC 15.3.6, 8.1.2 (the Middle's ruling 12-21 4r (a); O-1048 (D′)): the row of each of the call's per-call Origins that its
        // relations name, written or published by its result (the bounds with a Clause, which TakeCallBounds asks), per Semantics case, as the call's instantiated signature places them: RegionRow, the region table's form,
        // its covariant and contravariant positions each in the cases that have them (a position outside every pair layer's outer slot in
        // every case; a pair layer's outer slot in its binder's borrow cases, SlotCondition at the call's scope), with SPEC's polarity of a
        // per-call Origin (PlacePositions). The one walk of 15.3.6's reach reads a reached call variable's row in a case from it, as it reads
        // a body region's from the region table (row.Row.At).
        // - Key: a variable end of such a bound, and each variable operand of one, by reference (NamePositions).
        // - No entry: no position in any case, or no such bound names it (an input premise's end alone, WellFormed; PLAN G2090): either way
        //   read as RegionRow's default, the covariant candidate, else the contravariant one.
        // - Writer: Binding.PlacePositions alone, after the run's relations and before its opening (CollectPositions in SolveCallOrigins: a
        //   named call's, a Case construction's; SolveValueCallOrigins: a value call's), each write joining; cleared at the run's begin
        //   (BeginOriginInference). Readers: the reach walk's row of a call variable (RowOf).
        // - Later: the cases in which the call's result names the variable at a covariant place, so that a use of the result bounds it from below: no position
        //   (above), but lower ends that the call does not know (IndexCallRows).
        // - Prohibited: another writer, or position cases derived elsewhere (Discover's Polarity is the union, no case's row); a body
        //   variable's row, which stays the region table's.
        // - Solves that write none: a comparison's (one Origin for every case, SPEC 15.3.7).
        internal List<(BoundOrigin Variable, RegionRow Row, PositionCases Later)> Positions { get; } = new();

        // SPEC 15.6.4 step 3: the relations of the call's inputs' well-formedness, each an upper limit of its shorter end only, in its
        // Cases (a bound's Condition, above, and a conformance's FixedBinders, OriginRelation), its longer end read at its value where LongerVariable (a bound's flag: an own end of
        // Binding.CallBound only where it names a slot variable, R7-M354, PLAN G2105). Its readers: the limits (Bounding), CaseLimit,
        // ReadsBound (a marked fact, which an own fixed end never is) and CarriesInput.
        internal List<(BoundOrigin Longer, BoundOrigin Shorter, bool LongerVariable, (BorrowPattern Condition, BorrowPattern FixedBinders) Cases)> WellFormed { get; } = new();

        // Whether an input premise `longer outlives shorter` is carried in exactly `cases`, its flag aside (SettleSlotVariables
        // resolves a value to itself and keeps the flag). Binding.BoundOrigins adds it once and no result bound for it.
        internal bool CarriesInput(BoundOrigin longer, BoundOrigin shorter, (BorrowPattern Condition, BorrowPattern FixedBinders) cases)
            => this.WellFormed.Contains((longer, shorter, true, cases)) || this.WellFormed.Contains((longer, shorter, false, cases));

        // The indices CaseLimit reads: each bound's, then each input premise's.
        internal int LimitCount => this.Bounds.Count + this.WellFormed.Count;

        // SPEC 15.3.6 (R2', DECISIONS BU-99): the callee's own Origins that a position without evidence (a Signature leaf row, a used
        // default) names and that no evidence position's pattern names, an Evidence root row's or the receiver's (EvidenceNames; an
        // Evidence child row's is not read, which is inert: an evidence-named covariant variable has an upper bound), which their
        // premises solve (DiscoverPremiseOrigins, the one writer); empty for a solve without such positions. The first published "which
        // position fixes this Origin" fact: U4's Decided column takes it over (its removal condition).
        internal List<BoundOrigin> PremiseSolved { get; } = new();

        // What WalkClass wrote last: a class's fixed partners, its variables, and (its scratch) the ends that its first one outlives, each with
        // whether it is a variable (at a recursive call one Origin can be both, the caller's and the callee's).
        internal List<BoundOrigin> ClassPartners { get; } = new();

        internal List<BoundOrigin> ClassMembers { get; } = new();

        internal List<(BoundOrigin Origin, bool Variable)> ClassShorter { get; } = new();

        // SPEC 15.3.6 (the owner's O-835 (A)): the callee's declared relations (CollectDeclaredRelations) and the clauses that the declared
        // Types in its instantiated inputs and result publish (Binding.AddPremiseClause), `Longer outlives Shorter` (AddStaticClause), and the variables they make
        // `static`, closed once at each solve's start (CloseStatics): each has that value (FixedAt), every bound judged at it, and keeps the
        // clause that fixed it, which RecordOpenings publishes for a fit to it to relate (LocalRegion.StaticClause).
        internal List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> StaticClauses { get; } = new();

        internal Dictionary<BoundOrigin, Koto?> Statics { get; } = new(ReferenceEqualityComparer.Instance);

        // The invariant variables of which two fixed equality partners are not proven equal in every case, each Marked one among them, and in a call
        // every variable that reads one: a region of the body or a case's place may make them equal, and no bound tells which is the value (Fixed). It
        // is no mark: such an equality may hold without a record, so no check and no supply is left out for it (Marked alone: OweOverMarks).
        internal List<BoundOrigin> Apart { get; } = new();

        // SPEC 15.3.6 ("variables connected by a cycle of `outlives` relations are equal and solved as one"): the value of each variable of a call
        // that is Apart, where its equality class has a fixed partner (WalkClass): one of them, whatever the order of the arguments (Value). The
        // checks over a Marked class are owed at every partner in place of the value (Ends), so none would owe what an argument put into a value of the
        // variable's own; at a partner the argument's own fit owes it. Null for a class without a partner. Written once at each solve's start.
        internal Dictionary<BoundOrigin, BoundOrigin?> Fixed { get; } = new(ReferenceEqualityComparer.Instance);

        // G1128 R1.3 (i) (G147 rulings 23, 26, 29): the solve's published fact, written by each solve: the invariant variables whose own
        // equality failed (two fixed equality partners not proven equal by the premises that decide it; its record is the partners' `==`, formed by the fits) and every
        // variable whose bounds or premises read a marked one. Each check of the selected call, a value call's too, or construction that reads one, its clauses'
        // (FormCallClauses) and its inputs' premises' (RequireInputPremises), is owed at its class's partners (OweOverMarks). The result's fit at its destination and a construction Type's clause proof read the substituted
        // value instead (PLAN: a dependent record of a failed equality outside the solve's readers).
        internal List<BoundOrigin> Marked { get; } = new();

        // G944 (SPEC 15.3.6, 8.15.2, 15.6.5; the owner's O-710 (a), O-712 (a), O-713 (a')): the solve's published fact, written by each
        // solve (cleared at its start; a failed solve's is read by none): each variable to which the one solve for every Semantics case
        // gave a value that is no case's own, and every variable whose bounds or premises read one, as Marked grows. Its two writers:
        // Fold (called by Conditional), each variable whose candidate, at the solve's last reading of it (Converge's last pass,
        // WriteOpenings' last stage, or Hold), the fold joined a limit only some cases require, the value of the case where every limit
        // is present, or left one to the region of a variable opened for a waiting part, the value of no case; and the solve, where it
        // decides the departure, each variable whose covariant row took a lower bound with no upper bound at a reading of the solve
        // (Candidate, WriteOpenings; RowCandidate's departure, PLAN G1208) and whose final value still holds an operand of the lower bound
        // its latest such reading took, or is its region alone, where that lower bound holds one (an opened variable without E); other than
        // the call's own regions (a solve with a case limit only). Step five's per-case read (CheckCaseConstraints, the reader, through
        // Folds) leaves a column of a folded variable spelled. An upper
        // bound a contravariant row does not take, a lower bound the closure follows, keeps the variable in it: a per-case verdict
        // becomes the limit (tw-g944-fold-low-v), a narrowing. "Still holds" also keeps an operand the variable's upper bounds give as
        // well (tw-g944-dep-same-v), a narrowing. Removed with the fold (PLAN G834's per-case call solve) and the departure (PLAN G1208),
        // each writer with its own.
        internal List<BoundOrigin> Folded { get; } = new();

        // J2 (SPEC 15.3.6, 15.3.4; the owner's O-362 (a); PLAN G936, G1801 (13)): the variables (Openable) the call opens as its region,
        // each a variable some bound of which the solve does not hold in every case: the opening rule's output (WaitedNames.Opens,
        // written by SlotSolution.OpenWaited, the one writer, a candidate's late solve, a Case construction's and a value call's only). The solve writes each one as
        // its evidence candidate met with the call's region (CallRegion), which the waiting part's check and each case limit's fit bound
        // as the evidence's fit does, each judged after selection at its source; empty for any other solve.
        internal HashSet<BoundOrigin> OpensRegion { get; } = new();

        // G1801 (13) (SPEC 8.15.2, 15.6.5): the callee's variables whose limits only some Semantics cases require the fold would make one
        // value for every case (Binding.CollectCaseLimits, the one writer, once per run at the opening, before the opening rule reads it;
        // cleared with the run's bounds); empty for any other solve. A case-limited variable that opens (OpensRegion) leaves those limits
        // to its region (the solve's CaseOpened).
        internal List<BoundOrigin> CaseLimited { get; } = new();

        // J2 (SPEC 15.3.6; PLAN G936): the candidate's openings: each region its late solve opened (a Type slot's SlotRegion,
        // OpenSlotOrigins; a waited Origin's CallRegion, the solve) with the evidence candidate E it stands beside, so the variable's
        // solution is `(E and region)`. Written at the opening (Open; each stage of the solve's Openings), cleared at the first solve of
        // a candidate that opens anything (OpenWaited) and kept for its later runs in the same evaluation (SlotSolution.Kept); any other
        // candidate's stays empty, as its state is rented clean (ReturnInference). The selected candidate's are the region graph's
        // records (RecordOpenings). E is never read back from a meet. An entry with a Condition is a case limit of a variable opened for its case limits (the solve's
        // CaseOpened; Limit): such a region's value is known at its call in each case, E with the limits present there (R7-M256).
        internal List<(BoundOrigin Region, BoundOrigin Bound, BorrowPattern Condition)> Opened { get; } = new();

        // SPEC 15.3.6, 8.15.2: what the solve's values leave to a row of the body (RecordOpenings): bounds of every case, as a meet, that give a variable
        // nothing owe to outlive the limit that some cases, `Condition`, give it. Written once its values are found (Owe).
        internal List<(BoundOrigin Longer, BoundOrigin Shorter, BorrowPattern Condition)> Owed { get; } = new();

        // Whether this run follows the candidate's first solve in its evaluation, so Opened holds each region's E (Open); written with
        // the openings' reset (OpenWaited, the one writer).
        internal bool Reopens { get; set; }

        // The Function Type pairs the collection is inside (CollectOriginInference, the one writer); empty between collections.
        internal PairQuantifiers Quantifiers { get; } = new(new());

        // The Callable comparison whose implementation the solve instantiates (ContractFits), whose premises its proofs assume; default
        // for a call's solve.
        internal CallableInstance Comparison { get; set; }

        // The source of the bounds being added, set by their producer around its collection (ContractFits, CollectDeclaredRelations).
        internal (byte Member, Koto? Clause, bool Equality) Source { get; set; }

        // The first bound a failed solve could not satisfy, as the comparison's failure (ContractFits), or the located limit when a
        // variable left open had no bound that reached a fixed Origin, even through a held representative (SolveOriginInference); None
        // when no bound failed.
        internal ComparisonFailure Failure { get; set; }

        // Whether a bound or an input's premise was added with a condition, so a solve folds conditional limits (SolveOriginInference).
        internal bool Conditional { get; set; }

        // The answers of the solve's request `Longer outlives Shorter` in the cases `Condition` and `FixedBinders` name that Conditional's question asks
        // (the solve's Outlives): each asked once in a solve, cleared at its end (SolveOriginInference). A solve records nothing, so every
        // request of one solve reads one Origin state, as its premise session does.
        internal Dictionary<(BoundOrigin Longer, BoundOrigin Shorter, BorrowPattern Condition, BorrowPattern FixedBinders), bool> Proofs { get; } = new();

        // Whether `origin` is the variable `fact`: itself, or an Origin parameter or per-call input of the same binder and slot.
        internal static bool SameVariable(BoundOrigin fact, BoundOrigin origin)
            => ReferenceEquals(fact, origin) || (origin.Kind is OriginKind.Parameter or OriginKind.Input && fact.Kind == origin.Kind &&
                ReferenceEquals(fact.Binder, origin.Binder) && fact.Slot == origin.Slot);

        // Whether `origin` or an operand of its meet is a variable of `facts` (Marked, Folded): the variable itself or a pattern's
        // spelling of it, the same kind, binder and slot.
        internal static bool Reads(List<BoundOrigin> facts, BoundOrigin origin)
        {
            if (facts.Count == 0)
            {
                return false;
            }

            foreach (var fact in facts)
            {
                if (SameVariable(fact, origin))
                {
                    return true;
                }
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (Reads(facts, origin.Operands[i]))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether the callee's Origin parameter (`kind` Parameter) or per-call input (Input) at `slot` is Folded: step five's column test
        // (CheckCaseConstraints). Folded holds only the binder's own of those kinds (IsVariable); a slot variable is no column.
        internal static bool Folds(List<BoundOrigin>? folded, OriginKind kind, int slot)
        {
            for (var i = 0; folded is not null && i < folded.Count; i++)
            {
                if (folded[i].Kind == kind && folded[i].Slot == slot)
                {
                    return true;
                }
            }

            return false;
        }

        // The evidence candidate E of `region`'s variable from `solved`, its candidate, kept beside the region; the region itself where the
        // variable has none. The solution `(E and region)` has one spelling in the candidate's evaluation, its first solve's (SPEC 10.5.4):
        // a later run (Reopens) writes it again. What its candidate holds beyond that E is what the completed waiting part gave (its fit,
        // the well-formedness of an inner slot), which is the region's (SPEC 15.3.6): each is recorded on that spelling's row, which
        // RecordOpening reads; an E that took one would name another row and lose the bounds recorded on the first (PLAN G2043). A later
        // run may open a variable the first solve did not: no E is kept, so the region alone is written, and the call's fits and clauses
        // bound it directly.
        // Within the first solve, where `solved` holds the region, reading in turn came back to the variable (a reading cycle, one
        // variable by SPEC 15.3.6: the solve's Openings); there the region is read at the kept candidate, so E is the kept one met with the
        // other operands of `solved` (a meet, which Meet keeps flat; `binding` forms it). An Origin that reached the variable in the same
        // stage as its region thus joins E (PLAN G1801 (13): through a variable not opened, nothing else reads it). Without a kept one the
        // solution is the region alone, as in a later run (DECISIONS R7-M327 Rule 1, one spelling), in every first solve: a value call's
        // one solve, and a direct call's opening run, at whose spelling its waiting part completes (PLAN G2059). The other operands are
        // read through the call's relations (a clause, a fit, a premise), which bound the region where they are formed; a meet spelling
        // would hold no opening, so nothing recorded on its row would reach the region.
        // E never holds the region and is never read back from the variable's solution.
        internal BoundOrigin Open(Binding binding, BoundOrigin region, BoundOrigin solved)
        {
            var kept = this.Opened.Count - 1;
            while (kept >= 0 && !(ReferenceEquals(this.Opened[kept].Region, region) && this.Opened[kept].Condition.IsNone))
            {
                kept--;
            }

            if (this.Reopens)
            {
                return kept < 0 ? region : this.Opened[kept].Bound;
            }

            if (HoldsOrigin(solved, region))
            {
                if (kept < 0)
                {
                    return region;
                }

                var read = this.Opened[kept].Bound;
                for (var i = 0; i < solved.Operands.Count; i++)
                {
                    read = ReferenceEquals(solved.Operands[i], region) ? read : binding.Meet(read, solved.Operands[i]);
                }

                solved = read;
            }

            if (kept < 0)
            {
                this.Opened.Add((region, solved, BorrowPattern.None));
            }
            else
            {
                this.Opened[kept] = (region, solved, BorrowPattern.None);
            }

            return solved;
        }

        // Writes whether the fold's reading of `variable` joined a case limit (`folds`; the solve's Conditional, at each reading), so
        // Folded holds the last reading's answer before the solve grows it.
        internal void Fold(BoundOrigin variable, bool folds)
        {
            var at = this.Folded.IndexOf(variable);
            if (folds && at < 0)
            {
                this.Folded.Add(variable);
            }
            else if (!folds && at >= 0)
            {
                this.Folded.RemoveAt(at);
            }
        }

        // The limit of `variable` that only some Semantics cases (`Condition`) require at `index` (LimitCount), a bound's or an input
        // premise's, its longer end as collected, read at its value where `Substitute`; null where the index holds none.
        internal (BoundOrigin Longer, bool Substitute, BorrowPattern Condition)? CaseLimit(int index, BoundOrigin variable)
        {
            if (index < this.Bounds.Count)
            {
                return this.Bounds[index] is { Condition.IsNone: false, ShorterVariable: true } bound && ReferenceEquals(UpperBounded(bound), variable)
                    ? (bound.Longer, bound.LongerVariable, bound.Condition) : null;
            }

            var (longer, shorter, substitute, (condition, _)) = this.WellFormed[index - this.Bounds.Count];
            return !condition.IsNone && ReferenceEquals(shorter, variable) ? (longer, substitute, condition) : null;
        }

        // A case limit `limit` of the variable `region` stands for, in the cases `condition` names (the solve's CaseOpened), once. One that
        // holds the region itself (a premise's longer end that reads the variable in turn: one variable there, SPEC 15.3.6) limits it by
        // its other operands, `static` without one.
        internal void Limit(Binding binding, BoundOrigin region, BoundOrigin limit, BorrowPattern condition)
        {
            if (HoldsOrigin(limit, region))
            {
                var image = new StaticRegionImage(region);
                limit = binding.MeetImage(limit, ref image, out _);
            }

            if (!this.Opened.Contains((region, limit, condition)))
            {
                this.Opened.Add((region, limit, condition));
            }
        }

        internal void Add(BoundOrigin longer, BoundOrigin shorter, bool longerVariable = true, bool shorterVariable = true, BorrowPattern condition = default)
        {
            if (ReferenceEquals(longer, shorter) && longerVariable == shorterVariable)
            {
                return;
            }

            // SPEC 15.6.5: the same bound required again exists in the union of the two case sets. An entry whose binders are among the
            // new ones already covers its cases; one whose binders include them widens to them; any other pair stays two entries, as no
            // condition names the union of two binders' cases.
            for (var i = 0; i < this.Bounds.Count; i++)
            {
                var known = this.Bounds[i];
                if (!ReferenceEquals(known.Longer, longer) || !ReferenceEquals(known.Shorter, shorter) ||
                    known.LongerVariable != longerVariable || known.ShorterVariable != shorterVariable || UpperBounded(known) is null || LowerBounded(known) is null)
                {
                    continue;
                }

                if (known.Condition.PresentIn(condition))
                {
                    return;
                }

                if (condition.PresentIn(known.Condition))
                {
                    known.Condition = condition;
                    this.Bounds[i] = known;
                    return;
                }
            }

            this.Bounds.Add((longer, shorter, longerVariable, shorterVariable, this.Source.Member, this.Source.Clause, this.Source.Equality, condition, BothSides));
            this.Conditional |= !condition.IsNone;
        }

        // The one writer of a bound's sides other than Add's both (Bounds' Sides; TakeCallBounds): a copy of the entry at `index` for the
        // cases `condition`, carrying `sides`. Add never merges into an entry carrying one side alone.
        internal void AddSides(int index, BorrowPattern condition, byte sides)
        {
            this.Bounds.Add(this.Bounds[index] with { Condition = condition, Sides = sides });
            this.Conditional |= !condition.IsNone;
        }

        // SPEC 15.3.6: the next fixed partner of an invariant variable's equality from the bound `start` on (a bound each way between the
        // variable and an Origin that no variable is), and that bound's index, or -1. An own equality fails where two partners are not
        // proven equal (Marked); each solution of a valid call equals every partner.
        internal int NextPartner(BoundOrigin variable, int start, out BoundOrigin partner)
        {
            for (var i = start; i < this.Bounds.Count; i++)
            {
                if (!this.Bounds[i].ShorterVariable && this.Reverse(i, variable) >= 0)
                {
                    partner = this.Bounds[i].Shorter;
                    return i;
                }
            }

            partner = null!;
            return -1;
        }

        // BU-241 as R7-M617 amends it: what a check over `end`, the callee's (`image` at the call), reads in `ends`, so that none reads a
        // stand-in: for a marked variable the fixed partners of its equality class (WalkClass), each of which a valid call's solution of every
        // variable of the class equals; else the image, which holds at each marked variable its class's value, one of those partners (Fixed),
        // or, where the class has none, what its bounds give (a variable marked through a bound that reads a marked one). So a meet, never
        // split at a shorter end nor in an equality (SPEC 15.3.6), is read whole at the partners' value, and the fits owe that they are equal.
        internal void Ends(BoundOrigin? end, BoundOrigin image, List<BoundOrigin> ends)
        {
            ends.Clear();
            if (end is null || this.MarkedVariable(end) is not { } variable || !this.AddPartners(variable, ends))
            {
                ends.Add(image);
            }
        }

        // Ends for the longer end of `end outlives s`, which a meet states of each of its operands (SPEC 15.3.6: `(a and b) outlives c` exactly
        // when `a outlives c` and `b outlives c`): a meet that reads a marked variable gives its image, which holds every operand's value,
        // and each marked operand's partners, one of which is that value (Fixed, Representative), or none (Ends).
        internal void LongerEnds(BoundOrigin? end, BoundOrigin image, List<BoundOrigin> ends)
        {
            this.Ends(end, image, ends);
            for (var i = 0; end is { Kind: OriginKind.Intersection } && i < end.Operands.Count; i++)
            {
                if (this.MarkedVariable(end.Operands[i]) is { } variable)
                {
                    this.AddPartners(variable, ends);
                }
            }
        }

        // The Origin at which an equality fixes `variable`, its value whatever its other bounds are, each of which is then judged at it (SPEC
        // 15.3.6): `static` by a clause (Statics), or its class's partner (Fixed); null for none.
        internal BoundOrigin? FixedAt(BoundOrigin variable) => this.Statics.ContainsKey(variable) ? BoundOrigin.Static : this.Fixed.GetValueOrDefault(variable);

        // Adds to `ends` the fixed partners of `variable`'s equality class (Ends) that it does not hold yet; whether the class has one.
        internal bool AddPartners(BoundOrigin variable, List<BoundOrigin> ends)
        {
            Debug.Assert(this.Fixed.ContainsKey(variable), "The class of a call's marked variable was fixed before its checks (FixClasses; InternalInvariant).");
            this.WalkClass(variable);
            foreach (var partner in this.ClassPartners)
            {
                if (!ends.Contains(partner))
                {
                    ends.Add(partner);
                }
            }

            return this.ClassPartners.Count != 0;
        }

        // SPEC 15.3.6 ("variables connected by a cycle of `outlives` relations are equal and solved as one"): the equality class of `variable`,
        // the variables on a cycle with it (ClassMembers, itself first) and the ends fixed at the call that are on one with them
        // (ClassPartners); a fixed end ends the walk. A relation that only some Semantics cases require makes no equality of every case (SPEC
        // 15.6.5), nor does one that bounds one of its two ends alone (Bounds' Sides).
        internal void WalkClass(BoundOrigin variable)
        {
            var (shorter, members, partners) = (this.ClassShorter, this.ClassMembers, this.ClassPartners);
            shorter.Clear();
            shorter.Add((variable, true));
            for (var s = 0; s < shorter.Count; s++)
            {
                foreach (var bound in this.Bounds)
                {
                    if (bound is { Condition.IsNone: true, LongerVariable: true } && shorter[s].Variable && ReferenceEquals(LowerBounded(bound), shorter[s].Origin) &&
                        UpperBounded(bound) is { } end && !shorter.Contains((end, bound.ShorterVariable)))
                    {
                        shorter.Add((end, bound.ShorterVariable));
                    }
                }
            }

            partners.Clear();
            members.Clear();
            members.Add(variable);
            for (var m = 0; m < members.Count; m++)
            {
                foreach (var bound in this.Bounds)
                {
                    var list = bound.LongerVariable ? members : partners;
                    if (bound is { Condition.IsNone: true, ShorterVariable: true } && ReferenceEquals(UpperBounded(bound), members[m]) &&
                        LowerBounded(bound) is { } end && shorter.Contains((end, bound.LongerVariable)) && !list.Contains(end))
                    {
                        list.Add(end);
                    }
                }
            }
        }

        // Where bound `i` ties `variable` from above, the index of the one that ties it from below to the same end, the other side of an
        // equality (one of every case first: Add), or -1.
        internal int Reverse(int i, BoundOrigin variable)
            => this.Bounds[i] is { LongerVariable: true } bound && ReferenceEquals(LowerBounded(bound), variable)
                ? this.IndexOf((Longer: bound.Shorter, Shorter: variable, LongerVariable: bound.ShorterVariable, ShorterVariable: true)) : -1;

        // The marked variable (Marked) that `origin` itself is, not a meet that reads one, or null.
        internal BoundOrigin? MarkedVariable(BoundOrigin origin)
        {
            foreach (var fact in this.Marked)
            {
                if (SameVariable(fact, origin))
                {
                    return fact;
                }
            }

            return null;
        }

        // The index of the first bound with these ends (its source and Condition aside), or -1.
        internal int IndexOf((BoundOrigin Longer, BoundOrigin Shorter, bool LongerVariable, bool ShorterVariable) ends)
        {
            for (var i = 0; i < this.Bounds.Count; i++)
            {
                var bound = this.Bounds[i];
                if (ReferenceEquals(bound.Longer, ends.Longer) && ReferenceEquals(bound.Shorter, ends.Shorter) &&
                    bound.LongerVariable == ends.LongerVariable && bound.ShorterVariable == ends.ShorterVariable)
                {
                    return i;
                }
            }

            return -1;
        }

        // Whether a bound whose Clause is `clause` is a premise that the binder's result publishes (Binding.AddResultBounds).
        internal bool IsResultPremise(Koto? clause) => ReferenceEquals(clause, this.Binder);

        // The index of the first bound from `start` that is such a premise, or -1.
        internal int ResultPremiseFrom(int start)
        {
            while (start < this.Bounds.Count && !this.IsResultPremise(this.Bounds[start].Clause))
            {
                start++;
            }

            return start < this.Bounds.Count ? start : -1;
        }

        // Whether `origin` or an operand of its meet is a marked variable (Marked).
        internal bool ReadsMarked(BoundOrigin origin) => Reads(this.Marked, origin);

        // G1128 (R1.3 (b), (e)): the count of the call's slot variables, measured once at the slot step (OpenSlotVariables), the width
        // of the span their solve's values take; reset by BeginOriginInference and when the solve's values settle them
        // (SettleSlotVariables), after which a slot variable left without a value is the call's region, no variable.
        internal int SlotVariableCount { get; set; }

        // Whether `origin` is one of the call's slot variables this solve values (SlotVariableCount): the one test of the solve's third
        // kind of variable (Discover, the solver's Resolve, SlotValue).
        internal bool SolvesSlotVariable(BoundOrigin origin)
            => IsSlotVariable(origin) && ReferenceEquals(origin.Binder, this.Use) && SlotVariableIndex(origin) < this.SlotVariableCount;

        // Whether `origin` or an operand of its meet is one of the call's slot variables (SolvesSlotVariable): the one variable an own end
        // of a call's bound may name (Binding.CallBound, R7-M354).
        internal bool NamesSlotVariable(BoundOrigin origin)
        {
            if (this.SolvesSlotVariable(origin))
            {
                return true;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (this.NamesSlotVariable(origin.Operands[i]))
                {
                    return true;
                }
            }

            return false;
        }

        // J2 (SPEC 15.3.6; PLAN G936, G1801 (13), G441): whether `variable` is one the call may open as its region: an own variable of the
        // binder that no argument's evidence fixes or bounds from below (polarity 0, named by a premise, a clause or
        // the expected result alone, or 1; SlotSolution.OpenWaited, CollectCaseLimits): the one shape test of an opening.
        internal bool Openable((BoundOrigin Origin, int Polarity) variable) => variable.Polarity is 0 or 1 && IsOwnVariable(variable.Origin, this.Binder);

        // Whether `origin` is a variable of this solve: the binder's own (IsOwnVariable), or a call's slot variable it values
        // (SolvesSlotVariable): the one test of Discover, the solver's Resolve and NamesVariable.
        internal bool IsVariable(BoundOrigin origin) => IsOwnVariable(origin, this.Binder) || this.SolvesSlotVariable(origin);

        // Whether `origin` or an operand of its meet is a variable of this solve (IsVariable; CollectCaseLimits).
        internal bool NamesVariable(BoundOrigin origin)
        {
            if (this.IsVariable(origin))
            {
                return true;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (this.NamesVariable(origin.Operands[i]))
                {
                    return true;
                }
            }

            return false;
        }

        internal void Discover(BoundOrigin expression, int polarity)
        {
            if (this.IsVariable(expression))
            {
                for (var i = 0; i < this.Variables.Count; i++)
                {
                    if (ReferenceEquals(this.Variables[i].Origin, expression))
                    {
                        this.Variables[i] = (expression, this.Variables[i].Polarity | polarity);
                        return;
                    }
                }

                this.Variables.Add((expression, polarity));
            }

            for (var i = 0; i < expression.Operands.Count; i++)
            {
                this.Discover(expression.Operands[i], polarity);
            }
        }

        // Opens an entry, at no position yet, for each variable that the run's relations name (Positions' Key).
        internal void NamePositions()
        {
            foreach (var bound in this.Bounds)
            {
                if (bound.Clause is not null)
                {
                    Name(bound.Longer, bound.LongerVariable);
                    Name(bound.Shorter, bound.ShorterVariable);
                }
            }

            void Name(BoundOrigin end, bool variable)
            {
                if (variable && this.IsVariable(end) && !Named(end))
                {
                    this.Positions.Add((end, default, default));
                }

                for (var i = 0; variable && i < end.Operands.Count; i++)
                {
                    Name(end.Operands[i], variable);
                }
            }

            bool Named(BoundOrigin origin)
            {
                foreach (var (named, _, _) in this.Positions)
                {
                    if (ReferenceEquals(named, origin))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        // `variable`'s row (Positions): its entry's, none (no position in any case) where it has none.
        internal RegionRow RowOf(BoundOrigin variable)
        {
            foreach (var (placed, row, _) in this.Positions)
            {
                if (ReferenceEquals(placed, variable))
                {
                    return row;
                }
            }

            return default;
        }
    }
}
