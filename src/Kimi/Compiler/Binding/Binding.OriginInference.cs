// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Origin inference of a call's or a contract comparison's per-call Origins (SPEC 15.3.6, 10.5; DECISIONS BU-221).
// - Responsibility: what a solve reads and gives (OriginInference), the collection of its bounds, variables and positions
//   (CollectOriginInference, CollectDeclaredRelations, CollectPositions), the variables that the callee's relations and its declared Types'
//   clauses make `static` (SPEC 15.3.6, the owner's O-835 (A): CloseStatics, which a construction and a local declaration share), and the
//   strongest lower bound, which a comparison's solve reads until PLAN G2962 (StrongestLowerBound; a call's reads StrongestOf). The solve of a call is
//   Binding.OriginInference.Calls.cs' (SolveCall), a contract comparison's Binding.OriginInference.Comparisons.cs' (SolveComparison).
// - Inputs: the callee's or the required signature, the actual Types, the use's premises (ProvesOriginOutlives at the use).
// - Outputs: the bounds, premises and positions, each in its Semantics cases; the variables made `static` with the clause that fixed each
//   (OriginInference.Statics, which RecordOpenings publishes as LocalRegion.StaticClause), and the failed equalities (OriginInference.Marked,
//   BU-241) with a call's value for each class whose partners are apart (OriginInference.Fixed) and what a check over one reads in its
//   place (Ends: the fixed partners of its class), which the selected call's checks read (OweOverMarks; R7-M617).
// - Invariants: a solve state is never shared (PLAN G1078): one per solve, or one per candidate of one call evaluation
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

    // CloseStatics' clauses of a local declaration (SubstituteOriginEqualities), a nested one's above
    // them, and the ends they make `static` (as OriginInference.StaticClauses and Statics are a call's), read at once.
    private readonly List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> staticClauses = new();
    private readonly Dictionary<BoundOrigin, Koto?> statics = new(ReferenceEqualityComparer.Instance);

    // CloseEqualities' scratch, kept with its capacity: the ends of one local declaration's clauses by number (equalityNumbers, equalityEnds),
    // their arcs (`From outlives To`), their lists (equalityLists: n + 1 starts, then the targets), six numbers per end (equalityState: the
    // answer, then Tarjan's index, low, stack, call stack and next arc, reused by a meet's walks).
    private readonly Dictionary<BoundOrigin, int> equalityNumbers = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundOrigin> equalityEnds = new();
    private readonly List<(int From, int To)> equalityArcs = new();
    private int[] equalityLists = [];
    private int[] equalityState = [];

    // SPEC 15.3.6 ("Equalities of a local declaration or call"), 15.2.3 (the owner's O-835 (A)): `statics` becomes `static` and the ends
    // that `clauses` (`Longer outlives Shorter`, from `start` on: the relations of one call or construction and the clauses that its declared
    // Types publish, or those alone for a local declaration) put above it, directly or through one another, a meet once each operand is: each is equal to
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
    // A pair's `o` stands by the callee's name of it too, beside the call's other end, by which a fit to it relates the clause (CallFitRow).
    private static void AddPremiseClause(OriginInference inference, in WellFormedPremise premise, (BoundOrigin Longer, bool LongerOwn, BoundOrigin Shorter, bool ShorterOwn) bound)
    {
        if (premise.Clause is not null && premise.Cases.IsEvery && (!bound.LongerOwn || inference.NamesSlotVariable(bound.Longer)) && (!bound.ShorterOwn || bound.Shorter.Kind == OriginKind.Static || inference.NamesSlotVariable(bound.Shorter)))
        {
            AddStaticClause(inference.StaticClauses, bound.Longer, bound.Shorter, premise.Equality, premise.Clause);
        }

        if (premise is { Clause: not null, Cases.IsEvery: true, Given: ({ IsOwned: false }, null or { IsOwned: false }) or (null, { IsOwned: false }) })
        {
            AddStaticClause(inference.StaticClauses, premise.Given.Longer ?? bound.Longer, premise.Given.Outer ?? bound.Shorter, premise.Equality, premise.Clause);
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

    // SPEC 10.8, 15.6.4 step 3 (the owner's O-831 (B)): whether a conformance's Origin condition, `longer outlives shorter`, bounds none of a
    // solve's Origins: one over a Type argument's Origins is checked against the solution that ordinary inference determines and never
    // shortens it. Its readers: the bounds of a solve (CollectDeclaredRelations, BoundingEvidence, an enum's construction).
    private static bool BoundsNone(BoundOrigin longer, BoundOrigin shorter) => HoldsOwnedAtom(longer) || HoldsOwnedAtom(shorter);

    // SPEC 15.3.6 ("What a bound gives"; the owner's O-948 (2); PLAN G2513): whether a relation of a callee's contract, over its ends as declared (null for an
    // end that the call's own Type gives), holds for every value of its Origins, such as `static outlives a`: it gives a solve no bound. Never
    // asked of an end as the call reads it: `x outlives a` where the call makes x `static` is a's upper bound (HeldAlone, PLAN G1944). Its
    // readers: a binder's clauses (CollectDeclaredRelations), the relations of a signature's Types (WellFormedSubject.Bounds) and the selected
    // call's checks of both, whose rows bound the body's regions (OweOverMarks).
    private static bool HoldsAsDeclared(BoundOrigin? longer, BoundOrigin? shorter, bool equality)
        => longer is not null && shorter is not null && OriginOutlives(longer, shorter) && (!equality || OriginOutlives(shorter, longer));

    // Whether an Origin is or holds an abstract Type's owned atom (SPEC 15.2.3; OwnedOrigin), itself or a meet's operand: a fixed Origin of
    // the use (BoundOrigins, the solves).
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

    // A solve's value of a variable: a call's slot variable is its third kind of variable, valued in the
    // per-solve span (R1.3 (e) 4: one index space).
    private static BoundOrigin? SolvedValue(BoundOrigin origin, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
    {
        if (IsSlotVariable(origin) || IsDeclaringSlot(origin))
        {
            return slotValues[SlotVariableIndex(origin, slotValues)];
        }

        var values = origin.Kind == OriginKind.Parameter ? origins : inputs;
        return values[VariableIndex(origin, values)];
    }

    // The one writer of a variable's value in a solve's spans, which SolvedValue reads.
    private static void SetSolved(BoundOrigin origin, BoundOrigin? value, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Span<BoundOrigin> slotValues)
    {
        if (IsSlotVariable(origin) || IsDeclaringSlot(origin))
        {
            slotValues[SlotVariableIndex(origin, slotValues)] = value!;
            return;
        }

        var values = origin.Kind == OriginKind.Parameter ? origins : inputs;
        values[VariableIndex(origin, values)] = value!;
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

    // How far an Origin is the declaration's own to fix: 0, not; 1, one that the signature declares, by a Name or as an input's; 2, an open slot.
    private static int OwnRank(BoundOrigin origin, OriginDeclaration declaration)
        => origin.Kind == OriginKind.Unbound ? 2 : origin.Kind is OriginKind.Parameter or OriginKind.Input && declaration.Owner is FunctionKoto or PropertyAccessorKoto && ReferenceEquals(origin.Binder, declaration.Owner) ? 1 : 0;

    // SPEC 15.3.3, 15.3.6 ("an equality that follows from the Origin conditions that the declared Types ... publish ..., taken together"), 15.6.5 (the
    // owner's O-1042 (A)): what a declaration states, a signature's or a Type's relations, a local's the conditions that its Types publish (`clauses` from
    // `start` on), closed over each other (CloseEqualitySets). Answers, for each end, the end that is the value of its set (Precedes); -1 in a local's set of
    // open slots alone, where two that one clause relates are equal, appended to the declaration's Equal (FixDeclaredRegions records them). `a outlives
    // static` alone closes nothing (PLAN G3841). A call and a construction need none: their solve joins such slots as one variable. Not reentrant: the
    // answer is read before the next declaration's.
    private ReadOnlySpan<int> CloseEqualities(List<(BoundOrigin Longer, BoundOrigin Shorter, Koto? Clause)> clauses, int start, OriginDeclaration declaration)
    {
        var any = false;
        for (var i = start; !any && i < clauses.Count; i++)
        {
            any = OwnRank(clauses[i].Longer, declaration) != 0 || OwnRank(clauses[i].Shorter, declaration) != 0;
        }

        this.equalityNumbers.Clear();
        this.equalityEnds.Clear();
        this.equalityArcs.Clear();
        for (var i = start; any && i < clauses.Count; i++)
        {
            this.equalityArcs.Add((this.EqualityEnd(clauses[i].Longer), this.EqualityEnd(clauses[i].Shorter)));
        }

        var n = this.CloseEqualitySets(declaration);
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
            answer[i] = index[answer[i]];
        }

        return answer;
    }

    // CloseEqualities' sets over the arcs so far (equalityArcs), each arc read counted: ends that lead to each other are equal, one set (Tarjan's
    // strongly connected sets, as VisitChains forms a region's). A meet end is outlived by each operand (`a outlives (a and b)`) and outlives each end
    // that every operand outlives (`(a and b) outlives c`; a meet at a clause's longer end is its operands already, AddStaticClause): the sets are
    // formed again after a meet's new arcs, a round only where a meet is an end. Answers the number of ends n; equalityState then holds each end's set
    // (the first n) and each set's value (the next n): the first of its ends by Precedes that no other of them is part of (a meet with an operand in its
    // own set gives no value), a local's open slot and a meet of one aside; -1 where there is none.
    private int CloseEqualitySets(OriginDeclaration declaration)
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
            if (!(declaration.IsLocal && Dependent(this.equalityEnds[i])) && !this.HoldsMember(this.equalityEnds[i], answer, answer[i]) &&
                (at < 0 || Precedes(this.equalityEnds[i], this.equalityEnds[at], declaration)))
            {
                index[answer[i]] = i;
            }
        }

        return n;

        // The end least the declaration's own first; another declaration's inferred region next ("a region that the declaration makes equal to another
        // inferred region remains that region"); then the first by CompareOrigins, never by the order of the lines.
        static bool Precedes(BoundOrigin a, BoundOrigin b, OriginDeclaration declaration)
            => OwnRank(a, declaration).CompareTo(OwnRank(b, declaration)) is var own and not 0 ? own < 0
                : (a.Kind == OriginKind.Inference) != (b.Kind == OriginKind.Inference) ? a.Kind == OriginKind.Inference : CompareOrigins(a, b) < 0;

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

    // Whether a meet has an operand, at any depth, in `set` of the ends' `sets`.
    private bool HoldsMember(BoundOrigin meet, ReadOnlySpan<int> sets, int set)
    {
        for (var i = 0; meet.Kind == OriginKind.Intersection && i < meet.Operands.Count; i++)
        {
            if (sets[this.equalityNumbers[meet.Operands[i]]] == set || this.HoldsMember(meet.Operands[i], sets, set))
            {
                return true;
            }
        }

        return false;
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
    // `cases` (OriginInference.Bounds).
    // A value that is one of the call's slot variables (an evidence Function Type's per-call Origin, PLAN G2342) is bounded as a variable.
    private void AddInputBound(OriginInference inference, BoundOrigin parameter, BoundOrigin value, RegionCases cases = default)
    {
        inference.Discover(parameter, this.GivesNoPolarity(inference, parameter, value) ? 0 : 1);
        var variable = inference.SolvesSlotVariable(value);
        if (variable)
        {
            inference.Discover(value, 0); // SPEC 15.3.6: a lower bound that a per-call signature's result gives makes no variable contravariant.
        }

        inference.Add(value, parameter, variable, true, cases);
    }

    // PLAN G2342 (SPEC 10.8 sentence 2, 15.3.6; PLAN G942's per-case reading): whether a bound of `parameter` whose other end is `value`
    // gives `parameter` no polarity: `value` is an evidence variable (a known signature's per-call Origin as the call instantiates it) and
    // `parameter` no slot variable, so the bound relates two variables, as a clause does, and its direction is read through the evidence
    // variable's own bounds in the solve; the opening's shape test (Openable) then reads `parameter` as before the
    // instantiation. The one test of both bound sites: CollectOriginInference's Add and AddInputBound.
    private bool GivesNoPolarity(OriginInference inference, BoundOrigin parameter, BoundOrigin value)
        => inference.SolvesSlotVariable(value) && !inference.SolvesSlotVariable(parameter) && this.EvidenceOf(value) is not null;

    // SPEC 15.3.6, 15.4.4: whether `end` is an Origin that the annotation of the local that `use` initializes omits, which its initializer, or the assignments that
    // count as it (Initializes), give a value.
    private bool OmittedByDestination(BoundOrigin end, Koto use)
        => (this.Region(end) is { FixedBy: RegionFixing.Pending } && Initializes(use, end.Binder!)) ||
            (end is { Kind: OriginKind.Inference, Open: false } && this.OpenInitializer(end, use) is not null && !this.InitializerForms(end));

    // A clean solve state for `binder`'s solve at `use` (OriginInference.Use, Binder), from the pool or new.
    private OriginInference RentInference(Koto use, Koto binder)
    {
        var inference = this.inferencePool.TryPop(out var pooled) ? pooled : new();
        inference.Use = use;
        inference.Binder = binder;
        return inference;
    }

    // Returns a solve state clean: Begin's reset, its openings, its failure and no node.
    private void ReturnInference(OriginInference inference)
    {
        this.BeginOriginInference(inference);
        inference.Opened.Clear();
        inference.OpensRegion.Clear();
        inference.Reopens = false;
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

    // Begins a solve over `inference`: every member is reset but the evidence candidates of its regions that wait (Opened, kept across the
    // candidate's runs; cleared at its first solve) and the failure (reset at a comparison's solve).
    private OriginInference BeginOriginInference(OriginInference inference)
    {
        inference.AsksPlace = false;
        inference.Bounds.Clear();
        inference.Variables.Clear();
        inference.WellFormed.Clear();
        inference.Opened.RemoveAll(static opened => !opened.Waits || !opened.Entry.Cases.IsEvery);
        inference.Quantifiers.Leave(0);
        inference.Comparison = default;
        inference.Conditional = false;
        inference.Source = default;
        inference.Marked.Clear();
        inference.Apart.Clear();
        inference.Fixed.Clear();
        inference.Partners.Clear();
        inference.ClassPartners.Clear();
        inference.ClassMembers.Clear();
        inference.ClassShorter.Clear();
        inference.SlotVariableCount = 0;
        inference.StaticClauses.Clear();
        inference.Statics.Clear();
        inference.Given.Clear();
        inference.Positions.Clear();
        return inference;
    }

    // SPEC 15.3.5: the polarity (1, -1 or 0) of part `index` of `type` (PartsOf's numbering) at `polarity`, the one composition of the
    // walks over an Origin solve's positions (CollectOriginInference, Infer, SkeletonOf): 0 below a layer the comparison
    // judges invariant (IsInvariantLayer), else the part's PartVariance read in
    // the same comparison (B's rulings (z14), (z15) 3). A formed layer's target is not a part: its caller asks IsInvariantLayer (Infer).
    private int ComponentPolarity(BoundType type, int index, int polarity, in CallableInstance comparison)
        => IsInvariantLayer(type, this, null, comparison) ? 0 : ComposePolarity(polarity, this.PartVariance(type, index, this, null, comparison));

    // One collection of a call with each (pattern, actual, polarity) in it read once.
    private void CollectOnce(BoundType pattern, BoundType actual, OriginInference inference, QuerySite site, int polarity = 1, bool result = false, Koto? known = null)
    {
        Debug.Assert(this.slotCollectMemo is null, "A collection of a call stands inside no other (InternalInvariant).");
        this.slotCollectMemo = this.slotCollectTable;
        try
        {
            this.CollectOriginInference(pattern, actual, inference, site, polarity, result, known);
        }
        finally
        {
            this.slotCollectMemo = null;
            this.slotCollectTable.Clear();
        }
    }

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

        // SPEC 15.3.5 Projections, 8.2.3: the arguments of an application of an associated Type stand opposite those of an application of the same associated Type alone, of whatever
        // subject. Opposite any other Type it is what Type identity makes it, whose positions the instantiated Type tells (CollectProjections), so it gives no bound by its own.
        if ((pattern.Kind == BoundTypeKind.AssociatedProjection || actual.Kind == BoundTypeKind.AssociatedProjection) && !ReferenceEquals(pattern.Symbol, actual.Symbol))
        {
            return;
        }

        // G1128 (B2): BU-55's per-query table while a slot's bindings, or an argument or the expected result (CollectOnce), are collected: a repeated (pattern, actual,
        // polarity) adds the same bounds again. Scoped to that collection, whose queries share `result`, `known`, the comparison and the quantifiers.
        if (this.slotCollectMemo?.Add((pattern, actual, polarity)) == false)
        {
            return;
        }

        this.slotWalks++;
        if (pattern.Origin is { } p && this.OuterOrigin(actual) is { } a && !this.InactiveOuterOrigin(pattern, this, null, site, inference.Comparison))
        {
            // SPEC 15.6.5: a pair layer's slot exists only in its binder's borrow cases, as the walk's (SlotCondition); null: in none.
            this.AddOriginBound(inference, p, a, polarity, SlotCondition(actual, this, inference.Use, inference.Comparison) is { } condition ? new RegionCases(condition) : null, result, known);
        }

        var (patternParts, actualParts) = (this.PartsOf(pattern), this.PartsOf(actual));
        for (var i = result && this.OriginsRest(pattern, actual, site) ? patternParts.Origins.Count : 0; i < Math.Min(patternParts.Origins.Count, actualParts.Origins.Count); i++)
        {
            var variance = this.OriginArgumentVariance(pattern, i);
            this.AddOriginBound(inference, patternParts.Origins[i], actualParts.Origins[i], ComposePolarity(polarity, variance), RegionCases.Every, result, known);
        }

        var enclosing = inference.Quantifiers.Enter(pattern, actual);
        for (var i = 0; i < Math.Min(patternParts.Types.Count, actualParts.Types.Count); i++)
        {
            this.CollectOriginInference(patternParts.Types[i], actualParts.Types[i], inference, site, this.ComponentPolarity(pattern, i, polarity, inference.Comparison), result, known);
        }

        inference.Quantifiers.Leave(enclosing);
    }

    // SPEC 15.3.6: the bound that `value`, an evidence's Origin, gives the callee's `parameter` at a position of polarity `sign`, in the cases `present` (null: in none).
    private void AddOriginBound(OriginInference inference, BoundOrigin parameter, BoundOrigin value, int sign, RegionCases? present, bool result, Koto? known)
    {
        if (known is not null && (QuantifiedBy(value, known) || (inference.AtClause && !inference.NamesSlotVariable(value))))
        {
            return; // SPEC 10.8: a known call signature's own Origin is no bound for the callee's Origins; at a clause, no other Origin that it names is one (AtClause).
        }

        if (inference.Quantifiers.Quantifies(parameter) || inference.Quantifiers.Quantifies(value))
        {
            return;
        }

        if (result && this.OmittedByDestination(value, inference.Use))
        {
            inference.Discover(parameter, 0); // SPEC 15.3.6: "a relation of its result's destination ... giving them none".
            return;
        }

        // SPEC 15.3.6 (PLAN G1862): a position's polarity is the direction of the bound it gives; a result reverses the bound, so its
        // contravariant positions are covariant (1), and the lower bound its covariant positions give makes no variable contravariant (0).
        // An Origin inside a slot takes no polarity from the result (10.8), but for an equality (3). A callee variable bounded by an evidence
        // variable takes none from that bound (GivesNoPolarity).
        var given = this.GivesNoPolarity(inference, parameter, value) ? 0 : sign == 0 ? 3 : !result ? (sign > 0 ? 1 : 2) : sign < 0 && !inference.SolvesSlotVariable(parameter) ? 1 : 0;
        if (present is not { } cases)
        {
            // SPEC 8.1.2 (PLAN G2454): a slot that no admitted case has is no operand and gives no bound; the variable is named at the
            // polarity its bound would give.
            inference.Discover(parameter, given);
            return;
        }

        // SPEC 7.7.1, 10.8: an Origin that a written header's input omits is the one that stands there, where the call solves that one, and so is the header's own,
        // which its result may name. So the bound that its position gives holds the other way too, which is no second position (PlaceSlotVariables).
        if (sign != 0 && inference.SolvesSlotVariable(value) && this.HeaderPlace(value) is { Header: var header, Key: var key })
        {
            var (source, below, own) = (inference.Source, (sign > 0) != result, this.EvidenceVariable(inference.Use, header, key));
            inference.SlotVariableCount = Math.Max(inference.SlotVariableCount, this.EvidenceVariableCount(inference.Use));
            inference.Source = (0, header, false);
            inference.Add(below ? parameter : value, below ? value : parameter, cases: cases);
            inference.Source = source;
            this.AddOriginBound(inference, own, value, 0, cases, false, null);
        }

        if (sign > 0 && !result)
        {
            this.AddInputBound(inference, parameter, value, cases); // The covariant input row, one copy (a borrowed temporary's too).
            return;
        }

        // A binding's Origin that the solve values (PLAN G2342: an evidence Function Type's per-call Origin) is a variable at the
        // reverse of each bound.
        var variable = inference.SolvesSlotVariable(value);
        inference.Discover(parameter, given);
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

    // SPEC 15.3.6, 8.1.2, 15.6.4 (PLAN G2456 K1, G2842): a named call's or a Case construction's column of position cases
    // (OriginInference.Positions) from its instantiated signature: each input's Type (a parameter's, a payload's) and the result's
    // (ResultPattern: a constructor's owner Type, a Case's enum), the
    // frame's Type slots substituted (FrameType); a Type with a slot the frame has not bound is read as declared, its callee binders'
    // layers in every case (PairSlotCondition names no binder of the call's scope: All, every case); the Origins inside the slots from
    // their bindings (PlaceSlotVariables). A value call places its own signature's (SolveValueCallOrigins).
    private void CollectPositions(OriginInference inference, in SlotSolution solution)
    {
        inference.NamePositions();
        for (var i = 0; inference.Positions.Count != 0 && i < solution.Signature.InputCount; i++)
        {
            // An argument's row holds its parameter's Type as written and over the frame of this solve (Contribute); a receiver and a default have none.
            var row = solution.Mapping.IndexOf(i) is >= 0 and var argument ? solution.Rows[argument] : default;
            if ((row.Pattern ?? this.ParameterOf(solution.Signature, i)) is { } pattern)
            {
                this.PlacePositions(inference, row.Type ?? solution.FrameType(pattern) ?? pattern, result: false);
            }
        }

        if (inference.Positions.Count != 0 && (solution.Binder is FunctionKoto function ? this.ResultPattern(function) : this.SelfType(HirTables.Symbol(solution.Binder)!)) is { } result)
        {
            this.PlacePositions(inference, solution.FrameType(result) ?? result, result: true);
        }

        this.PlaceSlotVariables(inference);
    }

    // Whether `variable` is an Origin inside a Type slot (SlotSkeleton), which the slot's bindings introduce: a slot variable, no evidence variable.
    private bool OfSkeleton(OriginInference inference, BoundOrigin variable) => inference.SolvesSlotVariable(variable) && this.EvidenceOf(variable) is null;

    // SPEC 10.8 ("each binding places it at the polarity of its position"; "That the slot also appears in the result Type gives these Origins no
    // further position or polarity"), 15.3.6 ("a position's polarity is the direction of the bound it gives"): the positions of the Origins inside
    // the slots, each read from the bound that a binding gave it there (OriginInference.Bounds, no clause's), in the bound's cases: an upper bound is
    // covariant, a lower one contravariant. The result, which only names the slot, places none. Nor does a part that waits (OriginInference.OpensRegion): only
    // its fit, which is still to come, shows whether it gives a bound, so its covariant place is the region's (RecordOpenings), and the variable has here what the call without that part gives it, for a part that
    // gives nothing leaves the call so. Two wait no more: one that is tied to an Origin (OriginInference.Tied), and one that the expected result alone bounds, which is what that asks of it.
    private void PlaceSlotVariables(OriginInference inference)
    {
        for (var i = 0; inference.SlotVariableCount != 0 && i < inference.Positions.Count; i++)
        {
            var (variable, row) = inference.Positions[i];
            if (!this.OfSkeleton(inference, variable))
            {
                continue;
            }

            foreach (var bound in inference.Bounds)
            {
                var cases = default(PositionCases).With(bound.Clause is null ? bound.Cases.Fixed : null);
                row = row.Join(new(ReferenceEquals(bound.Shorter, variable) ? cases : default, ReferenceEquals(bound.Longer, variable) ? cases : default));
            }

            if (inference.OpensRegion.Contains(variable))
            {
                if (row == default && inference.Asked(variable) is { } asked)
                {
                    inference.Add(asked, variable, false, true);
                    inference.OpensRegion.Remove(variable);
                }
                else if (inference.Tied(variable))
                {
                    inference.OpensRegion.Remove(variable);
                }
            }

            inference.Positions[i] = (variable, row);
        }
    }

    // The positions in `type`, one Type of a call's instantiated signature (its result where `result`), of each variable of its
    // solve (OriginInference.NamePositions) that is no Origin inside a slot (PlaceSlotVariables), joined into its row: a declared Type's one
    // walk of its rows (RowsOf), numbered at the call's use, its pair layers' outer slots' cases as its bounds' Conditions are (SlotScope.At).
    // SPEC 15.3.6's polarity of a per-call Origin, the direction of the bound the position gives: at an input, a covariant place is covariant
    // and a contravariant one contravariant; a result reverses the bound, so its contravariant places are covariant, and the lower bound its
    // covariant places give makes no variable contravariant.
    private void PlacePositions(OriginInference inference, BoundType type, bool result)
    {
        if (!type.CarriesOrigin || inference.Positions.Count == 0)
        {
            return;
        }

        var rows = this.RowsOf(type, SlotScope.At(inference.Use, inference.Comparison));
        for (var i = 0; i < inference.Positions.Count; i++)
        {
            var (variable, row) = inference.Positions[i];
            var at = this.OfSkeleton(inference, variable) ? default : rows.GetValueOrDefault(variable);
            inference.Positions[i] = (variable, row.Join(result ? new(at.Contravariant, default) : at));
        }

        rows.Clear(); // A call's scratch ends with it: the rows may name a library function's Origins.
    }

    // SPEC 15.3.6, 15.6.4 step 3: the declared relations of the solve's binder (a callee's clauses, an enum's, an implementation's) as
    // bounds of its solve (OriginInference.Bounds), each with its clause as its source, a constructor's owner Type's stored Origins
    // projected onto `declaringType`. The one reader of the declarations for a solve; each producer collects them after its other bounds
    // but a call's result premises (AddResultBounds) and before its solve. A run's bounds are cleared at its begin (BeginOriginInference), so a run collects them
    // once; a second collection in a run adds no bound (Add), and its clauses close the same (StaticClauses, CloseStatics).
    private void CollectDeclaredRelations(OriginInference inference, BoundType? declaringType, in CallSubstitution pairs)
    {
        if (this.StatedClauses(inference.Binder) is not { } declaration)
        {
            return;
        }

        foreach (var relation in declaration.Relations)
        {
            if (relation.Rule == OriginPremiseRule.Evidence || HoldsAsDeclared(relation.Longer, relation.Shorter, relation.Equality))
            {
                continue; // A conformance's condition bounds with the well-formedness of the part that uses the conformance (BoundingEvidence).
            }

            inference.Source = (0, relation.Syntax, relation.Equality);
            if (relation.Rule == OriginPremiseRule.Domain && (!relation.Cases.IsEvery || NamesArgument(relation.Longer) || NamesArgument(relation.Shorter)))
            {
                // One over a Type parameter or a pair bounds as an input's premise does (NextOperand, CallBound; DECISIONS R7-M839): in the cases
                // that the call's binding `pairs` selects, each operand of the longer end by itself, one that a Type argument gives by its image.
                for (var i = 0; pairs.Binder is not null && i < (relation.Equality ? 1 : AtomCount(relation.Longer)); i++)
                {
                    var stated = relation.Equality ? relation : relation with { Longer = AtomAt(relation.Longer, i) };
                    foreach (var row in new RelationImages(this, pairs, new(in stated), inference.Use, inference.Comparison))
                    {
                        this.BoundOrigins(inference, this.CallBound((Callee(stated.Longer), Callee(stated.Shorter)), (row.Longer, row.Shorter), declaringType), relation.Equality, result: false, row.Cases);
                    }
                }

                continue;
            }

            var longer = this.AtCall(relation.Longer, declaringType);
            var shorter = this.AtCall(relation.Shorter, declaringType, shorter: true);
            inference.Discover(longer, 0);
            inference.Discover(shorter, 0);
            AddStaticClause(inference.StaticClauses, longer, shorter, relation.Equality, relation.Syntax);
            if (relation.Rule == OriginPremiseRule.Domain)
            {
                // SPEC 15.6.4 step 3, 8.5.4 (PLAN G2498): a written Type's own condition shortens the solution as an input's well-formedness does.
                this.BoundOrigins(inference, (longer, false, shorter, false), relation.Equality, result: false);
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
            var (longer, shorter) = (this.AtCall(relation.Longer, declaringType), this.AtCall(relation.Shorter, declaringType, shorter: true));
            if (!BoundsNone(longer, shorter) && this.BoundingCase(relation, pairs, inference.Use, inference.Comparison) is { } cases)
            {
                inference.Source = (0, relation.Syntax, relation.Equality);
                this.BoundOrigins(inference, (longer, false, shorter, false), relation.Equality, result: false, cases);
            }
        }

        inference.Source = default;

        static BoundOrigin? Callee(BoundOrigin end) => end.GivenByArgument ? null : end;

        static bool NamesArgument(BoundOrigin end)
        {
            var names = false;
            for (var i = 0; i < AtomCount(end) && !names; i++)
            {
                names = AtomAt(end, i).GivenByArgument;
            }

            return names;
        }
    }

    // SPEC 15.3.6 (DECISIONS BU-221): of `lowers` in their order, the lower bound proven to outlive every other: each one proven to outlive
    // the one held so far replaces it; once a pair is incomparable (`conflict`: the one held and the first lower bound that neither outlives
    // nor is outlived by it, as indices; (-1, -1) with none), the first one proven to outlive every lower bound, whatever the order, none
    // when none is. Proofs at `use` in `comparison`, whose cases are folded into one (SPEC 15.6.5; a call's: StrongestOf); an end that rests is
    // comparable with every other (SPEC 23.1.2, rule W; HoldsResting).
    private BoundOrigin? StrongestLowerBound(ReadOnlySpan<BoundOrigin> lowers, Koto use, in CallableInstance comparison, out (int Lower, int Floor) conflict)
    {
        conflict = (-1, -1);
        var held = -1;
        for (var i = 0; i < lowers.Length; i++)
        {
            if (held < 0 || Outlives(lowers[i], lowers[held], comparison))
            {
                held = i;
            }
            else if (conflict.Floor < 0 && !Outlives(lowers[held], lowers[i], comparison))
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
                every = Outlives(lowers[i], lowers[k], comparison);
            }

            if (every)
            {
                return lowers[i];
            }
        }

        return null;

        bool Outlives(BoundOrigin longer, BoundOrigin shorter, in CallableInstance comparison)
            => this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, comparison, RegionCases.Every) ||
                this.HoldsResting(longer, shorter, RegionCases.Every.Fixed, new ProofLeaf(this, use, this.formingBody, comparison));
    }

    // SPEC 15.3.4, 10.7, 10.8 (DECISIONS BU-221): the Function Type pairs that a walk over a callee's Type and an actual one is inside, as the
    // per-call binders (BoundType.Binder) of both sides. Each side's own per-call Origins there (an Input Origin of its binder) are that
    // Type's quantification, which the Type relation corresponds position by position: at any slot or depth they are no bound of the
    // call's Origins (CollectOriginInference) and no proposal for one (MatchInputOrigins, MatchResultOrigins). A rigid Origin
    // (BoundOrigin.IsRigid) is none of them, whatever syntax it names: the pair's comparison quantifies it, around the pairs of its parts.
    // Enter before a pair's parts and Leave with what it returned after them.
    internal readonly struct PairQuantifiers(List<Koto> binders)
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

    internal sealed class OriginInference
    {
        // The use whose premises and pair binders the solve's proofs read, its one source of the use, and the function or enum whose
        // Origins it binds: set when the state is rented (RentInference), cleared when it is returned.
        internal Koto Use { get; set; } = null!;

        internal Koto Binder { get; set; } = null!;

        // Each bound with its source (SPEC 15.6.1): the comparison's member whose position collected it (a parameter n + 1, the result
        // ComparisonFailure.ResultStep), else its Clause, the declared clause or, for a premise that the binder's result publishes, the
        // binder itself (IsResultPremise), or, for a bound that the expected result gives, the call, for a place that a header omits, the header (InferHeaderInput); neither, an argument's bound of a call. Its Cases are those of the pair
        // binders that it holds in (SPEC 15.6.5, 8.15.2: PairSlotCondition), a comparison's the Condition alone (Add). A bound's cases are
        // the union of its entries' (Add), so it exists in every case exactly when one entry does. It bounds both of its ends: the shorter from
        // above, the longer from below.
        internal List<(BoundOrigin Longer, BoundOrigin Shorter, bool LongerVariable, bool ShorterVariable,
            byte Member, Koto? Clause, bool Equality, RegionCases Cases)> Bounds { get; } = new();

        internal List<(BoundOrigin Origin, int Polarity)> Variables { get; } = new();

        // SPEC 15.3.6, 8.1.2 (the Middle's ruling 12-21 4r (a)): the row of each of a call's variables per Semantics case, as the call's instantiated
        // signature places it (PlacePositions) and, for an Origin inside a slot, as the slot's bindings bound it (PlaceSlotVariables): RegionRow, the region
        // table's form, its covariant and contravariant positions each in the cases that have them (a position outside every pair layer's outer slot in
        // every case; a pair layer's outer slot in its binder's borrow cases, SlotCondition at the call's scope), with SPEC's polarity of a per-call
        // Origin. The solve reads a variable's row in a case from it, as it reads a body region's from the region table (RegionRow.At).
        // - Key: a variable of the solve, by reference (NamePositions); one that no Type of the signature names and no binding bounds has a row without a position.
        // - Writers: Binding.PlacePositions and PlaceSlotVariables alone, after the run's relations and before its solve (CollectPositions in SolveCallOrigins:
        //   a named call's, a Case construction's; SolveValueCallOrigins: a value call's), each write joining; cleared at the run's begin
        //   (BeginOriginInference). The solve takes the entry of a variable away whose value does not name its region (WriteCallValues), as nothing
        //   reads that region. Readers: the solve (RowOf) and the selected call, which gives each region its row (RecordOpenings).
        // - Prohibited: another writer, or position cases derived elsewhere (Discover's Polarity is the union, no case's row); a body
        //   variable's row, which stays the region table's.
        // - Solves that write none: a comparison's (one Origin for every case, SPEC 15.3.7).
        internal List<(BoundOrigin Variable, RegionRow Row)> Positions { get; } = new();

        // SPEC 15.6.4 step 3: the relations of the call's inputs' well-formedness, each an upper limit of its shorter end only, in its
        // Cases (OriginRelation.Cases), its longer end read at its value where LongerVariable (a bound's flag: an own end of
        // Binding.CallBound only where it names a slot variable, R7-M354, PLAN G2105). Its readers: the solves, ReadsFact (a marked fact,
        // which an own fixed end never is) and CarriesInput.
        internal List<(BoundOrigin Longer, BoundOrigin Shorter, bool LongerVariable, RegionCases Cases)> WellFormed { get; } = new();

        // Whether an input premise `longer outlives shorter` is carried in exactly `cases`, its flag aside (SettleSlotVariables
        // resolves a value to itself and keeps the flag). Binding.BoundOrigins adds it once and no result bound for it.
        internal bool CarriesInput(BoundOrigin longer, BoundOrigin shorter, RegionCases cases)
            => this.WellFormed.Contains((longer, shorter, true, cases)) || this.WellFormed.Contains((longer, shorter, false, cases));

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

        // SPEC 6.5.2: the variables that are fixed before the solve, each with its Origin (SlotSolution.Given): a construction's alone.
        internal Dictionary<BoundOrigin, BoundOrigin> Given { get; } = new(ReferenceEqualityComparer.Instance);

        // The invariant variables of which two fixed equality partners are not proven equal in every case, each Marked one among them, and in a call
        // every variable that reads one: a region of the body or a case's place may make them equal, and no bound tells which is the value (Fixed). It
        // is no mark: such an equality may hold without a record, so no check and no supply is left out for it (Marked alone: OweOverMarks).
        internal List<BoundOrigin> Apart { get; } = new();

        // SPEC 15.3.6 ("variables connected by a cycle of `outlives` relations are equal and solved as one"): the value of each variable of a call
        // that is Apart, where its equality class has a fixed partner (WalkClass): one of them, whatever the order of the arguments (Value). The
        // checks over a Marked class are owed at every partner in place of the value (Ends), so none would owe what an argument put into a value of the
        // variable's own; at a partner the argument's own fit owes it. Null for a class without a partner. Written once at each solve's start.
        internal Dictionary<BoundOrigin, BoundOrigin?> Fixed { get; } = new(ReferenceEqualityComparer.Instance);

        // The fixed partners of each class of Fixed, a row for each of its variables and partners: what a check over a marked variable reads (AddPartners).
        // Written with Fixed, before a slot's Origin has its value, so two classes whose slots take one value stay two; a partner that names a slot's
        // Origin is that value once the slots settle (Binding.SettleSlotVariables).
        internal List<(BoundOrigin Variable, BoundOrigin Partner)> Partners { get; } = new();

        // G1128 R1.3 (i) (G147 rulings 23, 26, 29): the solve's published fact, written by each solve: the invariant variables whose own
        // equality failed (two fixed equality partners not proven equal by the premises that decide it; its record is the partners' `==`, formed by the fits) and every
        // variable whose bounds or premises read a marked one. Each check of the selected call, a value call's too, or construction that reads one, its clauses'
        // (FormCallClauses) and its inputs' premises' (RequireInputPremises), is owed at its class's partners (OweOverMarks). The result's fit at its destination and a construction Type's clause proof read the substituted
        // value instead (PLAN: a dependent record of a failed equality outside the solve's readers).
        internal List<BoundOrigin> Marked { get; } = new();

        // J2 (SPEC 15.3.6, 15.3.4; the owner's O-362 (a); PLAN G936, G4065): the variables that wait: a part of the call that is judged after
        // selection bounds them too, so what the solve gives them is only the evidence so far (WaitedNames.Opens): the binder's own (Openable; SlotSolution.OpenWaited)
        // and each covariant place of a Type slot (SkeletonOrigin) but one that stays (PlaceSlotVariables). They stand from the candidate's first solve on, for a
        // later one opens the same slots (KeepsSlot). Empty for any other solve.
        internal HashSet<BoundOrigin> OpensRegion { get; } = new();

        // SPEC 15.3.6, 8.15.2: the regions of the call that its solution names, each with what it is in the cases of an entry (RegionEntry; a case without one has
        // no candidate), a region's entries together. Waits: its value is known only after the call's last relation, so an entry is what bounds it so far: a
        // variable's whose part waits, or that a `var`'s region decides, and one that names such a region (WriteCallValues); one of every case is J2's evidence
        // candidate E, which the solution spells beside the region, `(E and region)` (Open; a Type slot's too). Written by the solve,
        // each region's anew by each solve that values it, but E, which stays as the candidate's first solve gave it (Reopens). Owed: several Origins fix the
        // variable, whose equality the call's fits still owe (FixedBySeveral; SPEC 10.8, the owner's O-1183 (B)). The selected candidate's are the region graph's records
        // (RecordOpenings); a trial's are read by EntryIn alone.
        internal List<(BoundOrigin Region, RegionEntry Entry, bool Waits, bool Owed)> Opened { get; } = new();

        // Whether the run formed a candidate with an Origin of the place that its call is a part of (PlaceEnd).
        internal bool AsksPlace { get; set; }

        // Whether this run follows the candidate's first solve in its evaluation, so Opened holds each region's E (Open); written with
        // the openings' reset (SlotSolution.OpenSlotVariables, the one writer; false in a state just rented).
        internal bool Reopens { get; set; }

        // The Function Type pairs the collection is inside (CollectOriginInference, the one writer); empty between collections.
        internal PairQuantifiers Quantifiers { get; } = new(new());

        // The Callable comparison whose implementation the solve instantiates (ContractFits), whose premises its proofs assume; default
        // for a call's solve. Its bounds and premises, collected alike, are read by a solve of its own (SolveComparison).
        internal CallableInstance Comparison { get; set; }

        // SPEC 10.8: whether the bounds being added come from a known call signature compared at a Callable clause, which is no argument, set by their
        // producer around its collection (InferCallableSignature).
        internal bool AtClause { get; set; }

        // The source of the bounds being added, set by their producer around its collection (ContractFits, CollectDeclaredRelations, AddResultBounds,
        // CollectExpectedResult).
        internal (byte Member, Koto? Clause, bool Equality) Source { get; set; }

        // The first bound a comparison's failed solve could not satisfy (ContractFits), or the located limit when a
        // variable left open had no bound that reached a fixed Origin, even through a held representative (SolveComparison); None
        // when no bound failed.
        internal ComparisonFailure Failure { get; set; }

        // Whether a bound or an input's premise was added with a Condition, so a comparison's solve folds conditional limits (SolveComparison).
        internal bool Conditional { get; set; }

        // The answers of the request `Longer outlives Shorter` in `Cases` that a comparison's solve asks of its conditional limits (its
        // Outlives): each asked once in a solve, cleared at its end. A solve records nothing, so every request of one solve reads one
        // Origin state, as its premise session does.
        internal Dictionary<(BoundOrigin Longer, BoundOrigin Shorter, RegionCases Cases), bool> Proofs { get; } = new();

        // Whether `origin` is the variable `fact`: itself, or an Origin parameter or per-call input of the same binder and slot.
        internal static bool SameVariable(BoundOrigin fact, BoundOrigin origin)
            => ReferenceEquals(fact, origin) || (origin.Kind is OriginKind.Parameter or OriginKind.Input && fact.Kind == origin.Kind &&
                ReferenceEquals(fact.Binder, origin.Binder) && fact.Slot == origin.Slot);

        // Whether `origin` or an operand of its meet is a variable of `facts` (Marked, Apart): the variable itself or a pattern's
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

        // The evidence candidate E of `region`'s variable from `solved`, its candidate, kept beside the region; the region itself where the
        // variable has none. The solution `(E and region)` has one spelling in the candidate's evaluation, its first solve's (SPEC 10.5.4):
        // a later run (Reopens) writes it again. What its candidate holds beyond that E is what the completed waiting part gave (its fit,
        // the well-formedness of an inner slot), which is the region's (SPEC 15.3.6): each is recorded on that spelling's row, which
        // RecordOpening reads; an E that took one would name another row and lose the bounds recorded on the first (PLAN G2043). A later
        // run may open a variable the first solve did not: no E is kept, so the region alone is written, and the call's fits and clauses
        // bound it directly. E never holds the region and is never read back from the variable's solution.
        internal BoundOrigin Open(BoundOrigin region, BoundOrigin solved)
        {
            var kept = this.Kept(region);
            if (this.Reopens)
            {
                return kept < 0 ? region : this.Opened[kept].Entry.Origin;
            }

            Debug.Assert(!HoldsOrigin(solved, region), "The evidence candidate of a region that waits never holds the region (InternalInvariant; SPEC 15.3.6).");
            if (kept >= 0)
            {
                this.Opened[kept] = (region, new(solved), true, false);
            }
            else
            {
                this.Opened.Add((region, new(solved), true, false));
            }

            return solved;
        }

        // SPEC 15.3.6, 8.15.2: what the solve gave `region` in the case `borrows`, or for null in some case; null for nothing: the one read of a value that no record
        // holds yet, as its candidate is not selected (step five's IsCaseRegion and CaseValue; a Type formed in the trial, SlotSolution.Form). J2's evidence
        // candidate E is no value, and neither is one that is owed.
        internal RegionEntry? EntryIn(BoundOrigin region, BorrowPattern? borrows)
        {
            foreach (var (at, entry, waits, owed) in this.Opened)
            {
                if (ReferenceEquals(at, region) && !owed && (borrows is not { } there || entry.Cases.In(there)) && !(waits && entry.Cases.IsEvery))
                {
                    return entry;
                }
            }

            return null;
        }

        // The index of `region`'s E (Opened), or -1.
        internal int Kept(BoundOrigin region)
        {
            for (var i = 0; i < this.Opened.Count; i++)
            {
                if (this.Opened[i] is { Waits: true, Entry.Cases.IsEvery: true } && ReferenceEquals(this.Opened[i].Region, region))
                {
                    return i;
                }
            }

            return -1;
        }

        internal void Add(BoundOrigin longer, BoundOrigin shorter, bool longerVariable = true, bool shorterVariable = true, RegionCases cases = default)
        {
            if (ReferenceEquals(longer, shorter) && longerVariable == shorterVariable)
            {
                return;
            }

            cases = InComparison(this.Comparison) ? new(cases.Fixed) : cases; // A comparison folds its cases into one solution and asks the Condition alone (SolveComparison; PLAN G2962).

            // SPEC 15.6.5: the same bound required again exists in the union of the two case sets. An entry whose cases hold the new
            // ones already covers them; one whose cases they hold widens to them; any other pair stays two entries, as no set names the
            // union of two binders' cases.
            for (var i = 0; i < this.Bounds.Count; i++)
            {
                var known = this.Bounds[i];
                if (!ReferenceEquals(known.Longer, longer) || !ReferenceEquals(known.Shorter, shorter) || known.LongerVariable != longerVariable || known.ShorterVariable != shorterVariable)
                {
                    continue;
                }

                if (cases.Within(known.Cases))
                {
                    return;
                }

                if (known.Cases.Within(cases))
                {
                    known.Cases = cases;
                    this.Bounds[i] = known;
                    return;
                }
            }

            this.Bounds.Add((longer, shorter, longerVariable, shorterVariable, this.Source.Member, this.Source.Clause, this.Source.Equality, cases));
            this.Conditional |= !cases.Fixed.IsNone;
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

        // SPEC 15.3.6: whether the evidence, or the expected result, gives `variable` a bound each way with one Origin (NextPartner), which is an equality. An argument above it and the
        // expected result below it are two relations, of which the one that fails is recorded where it is asked (DECISIONS R7-M635).
        internal bool Tied(BoundOrigin variable)
        {
            for (var i = this.NextPartner(variable, 0, out _); i >= 0; i = this.NextPartner(variable, i + 1, out _))
            {
                if ((this.Bounds[i].Clause is null) == (this.Bounds[this.Reverse(i, variable)].Clause is null))
                {
                    return true;
                }
            }

            return false;
        }

        // BU-241 as R7-M617 amends it: what a check over `end`, the callee's (`image` at the call), reads in `ends`, so that none reads a
        // stand-in: for a marked variable the fixed partners of its equality class (Partners), each of which a valid call's solution of every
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

        // The Origin that `variable` has whatever its bounds are, each of which is then judged at it (SPEC 15.3.6): the one it was given (Given),
        // `static` by a clause (Statics), or its equality class's partner (Fixed); null for none.
        internal BoundOrigin? FixedAt(BoundOrigin variable) => this.StatedAt(variable) ?? this.Fixed.GetValueOrDefault(variable);

        // FixedAt, before any bound is read.
        internal BoundOrigin? StatedAt(BoundOrigin variable) => this.Given.GetValueOrDefault(variable) ?? (this.Statics.ContainsKey(variable) ? BoundOrigin.Static : null);

        // Adds to `ends` the fixed partners of `variable`'s equality class (Ends) that it does not hold yet; whether the class has one.
        internal bool AddPartners(BoundOrigin variable, List<BoundOrigin> ends)
        {
            Debug.Assert(this.Fixed.ContainsKey(variable), "The class of a call's marked variable was fixed before its checks (FixClasses; InternalInvariant).");
            var any = false;
            foreach (var (member, partner) in this.Partners)
            {
                if (ReferenceEquals(member, variable))
                {
                    any = true;
                    if (!ends.Contains(partner))
                    {
                        ends.Add(partner);
                    }
                }
            }

            return any;
        }

        // SPEC 15.3.6 ("variables connected by a cycle of `outlives` relations are equal and solved as one"): the equality class of `variable`,
        // the variables on a cycle with it (ClassMembers, itself first) and the ends fixed at the call that are on one with them
        // (ClassPartners); a fixed end ends the walk. A relation that only some Semantics cases require makes no equality of every case (SPEC
        // 15.6.5).
        internal void WalkClass(BoundOrigin variable)
        {
            var (shorter, members, partners) = (this.ClassShorter, this.ClassMembers, this.ClassPartners);
            shorter.Clear();
            shorter.Add((variable, true));
            for (var s = 0; s < shorter.Count; s++)
            {
                foreach (var bound in this.Bounds)
                {
                    if (bound is { Cases.IsEvery: true, LongerVariable: true } && shorter[s].Variable && ReferenceEquals(bound.Longer, shorter[s].Origin) && !shorter.Contains((bound.Shorter, bound.ShorterVariable)))
                    {
                        shorter.Add((bound.Shorter, bound.ShorterVariable));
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
                    if (bound is { Cases.IsEvery: true, ShorterVariable: true } && ReferenceEquals(bound.Shorter, members[m]) && shorter.Contains((bound.Longer, bound.LongerVariable)) && !list.Contains(bound.Longer))
                    {
                        list.Add(bound.Longer);
                    }
                }
            }
        }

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

        // Whether a bound whose Clause is `clause` is a premise that the binder's result publishes (Binding.AddResultBounds).
        internal bool IsResultPremise(Koto? clause) => ReferenceEquals(clause, this.Binder);

        // Takes those bounds away; whether there was one.
        internal bool DropResultPremises() => this.Bounds.RemoveAll(bound => this.IsResultPremise(bound.Clause)) != 0;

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

        // J2 (SPEC 15.3.6; PLAN G936, G441): whether `variable` is one the call may open as its region: an own variable of the
        // binder, not given, that no argument's evidence fixes or bounds from below (polarity 0, named by a premise, a clause or
        // the expected result alone, or 1; SlotSolution.OpenWaited): the one shape test of an opening.
        internal bool Openable((BoundOrigin Origin, int Polarity) variable) => variable.Polarity is 0 or 1 && (IsOwnVariable(variable.Origin, this.Binder) || this.SolvesDeclaringSlot(variable.Origin));

        // SPEC 15.3.6 ("No candidate": "read as what the row forms from them as recorded"): the one fixed Origin that `variable` has to outlive, where nothing bounds it from above;
        // null for none or several. A variable below it takes its own value from this one.
        internal BoundOrigin? Asked(BoundOrigin variable)
        {
            BoundOrigin? asked = null;
            foreach (var bound in this.Bounds)
            {
                var below = ReferenceEquals(bound.Longer, variable) && !bound.ShorterVariable;
                if (ReferenceEquals(bound.Shorter, variable) || (below && !ReferenceEquals(asked ?? bound.Shorter, bound.Shorter)))
                {
                    return null;
                }

                asked = below ? bound.Shorter : asked;
            }

            return asked;
        }

        // SPEC 15.6.4 step 1, 10.8.1: whether `origin` is an open Origin of the Type that a constructor's call constructs (Binding.OpenConstruction), a variable of its solve as the
        // constructor's own Origins are, named by its region.
        internal bool SolvesDeclaringSlot(BoundOrigin origin)
            => IsDeclaringSlot(origin) && ReferenceEquals(origin.Binder, this.Use) && this.Binder is FunctionKoto { IsConstructor: true };

        // The width of the span that the solve's values of its slot variables take (SlotVariableIndex), those of the constructed Type's Origins last.
        internal int SlotValueCount => this.SlotVariableCount + DeclaringSlotCount(this.Binder);

        // Whether `origin` is a variable of this solve: the binder's own (IsOwnVariable), a call's slot variable it values
        // (SolvesSlotVariable), or an Origin of the constructed Type (SolvesDeclaringSlot): the one test of Discover, the solver's Resolve and NamesVariable.
        internal bool IsVariable(BoundOrigin origin) => IsOwnVariable(origin, this.Binder) || this.SolvesSlotVariable(origin) || this.SolvesDeclaringSlot(origin);

        // Whether `origin` or an operand of its meet is a variable of this solve (IsVariable).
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

        // Opens an entry, at no position yet, for each variable of the solve that has none (Positions' Key).
        internal void NamePositions()
        {
            foreach (var (variable, _) in this.Variables)
            {
                if (this.PositionOf(variable) < 0)
                {
                    this.Positions.Add((variable, default));
                }
            }
        }

        // `variable`'s row (Positions).
        internal RegionRow RowOf(BoundOrigin variable)
            => this.PositionOf(variable) is >= 0 and var at ? this.Positions[at].Row
                : throw new InvalidOperationException("Each variable of a call's solve has its row of positions (InternalInvariant; NamePositions).");

        // The index of `variable`'s entry in Positions, or -1.
        internal int PositionOf(BoundOrigin variable)
        {
            for (var i = 0; i < this.Positions.Count; i++)
            {
                if (ReferenceEquals(this.Positions[i].Variable, variable))
                {
                    return i;
                }
            }

            return -1;
        }

        // Where bound `i` states that `variable` outlives an end, the index of the first that states the reverse in a case of both, the other side of an equality, or -1.
        private int Reverse(int i, BoundOrigin variable)
        {
            var bound = this.Bounds[i];
            for (var j = 0; bound.LongerVariable && ReferenceEquals(bound.Longer, variable) && j < this.Bounds.Count; j++)
            {
                if (this.Bounds[j] is { ShorterVariable: true } other && ReferenceEquals(other.Shorter, variable) && ReferenceEquals(other.Longer, bound.Shorter) &&
                    other.LongerVariable == bound.ShorterVariable && !other.Cases.And(bound.Cases).IsEmpty)
                {
                    return j;
                }
            }

            return -1;
        }
    }
}
