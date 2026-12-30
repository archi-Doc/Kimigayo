// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class InferenceSlotScalingTest
{
    // A function's, a constructor's and a method's slots (selfcall F1: the method's own slot, then its container's 64 or 129, crossing
    // a SlotSet word, SPEC 9.7.1).
    [Theory]
    [InlineData("function", 65)]
    [InlineData("constructor", 65)]
    [InlineData("method", 65)]
    [InlineData("function", 130)]
    [InlineData("constructor", 130)]
    [InlineData("method", 130)]
    public void StructuralSlotsHaveNoWordSizeLimit(string form, int count)
    {
        var c = MinimalEmissionTest.Analyze(Wide(count, form));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("function", 65)]
    [InlineData("constructor", 65)]
    [InlineData("method", 65)]
    [InlineData("function", 130)]
    [InlineData("constructor", 130)]
    [InlineData("method", 130)]
    public void AnUnboundHighSlotRemainsRankableAndNamesItsActualSlot(string form, int count)
    {
        var c = MinimalEmissionTest.Analyze(Wide(count, form, true));
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("UnboundTypeArgument_Kd", record.Code);
        Assert.Contains($"T{count - 1}", record.Label, StringComparison.Ordinal);
    }

    [Fact]
    public void AHighWaitingArgumentRetainsItsUnboundSignature()
    {
        var parameters = string.Join(", ", Enumerable.Range(0, 65).Select(i => $"p{i}: i32"));
        var values = string.Join(", ", Enumerable.Repeat("0", 65));
        var c = MinimalEmissionTest.Analyze($"func accept<T>({parameters}, action: (T) -> i32) => ()\naccept({values}, func (x) => 0)");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.UnboundTypeArgument);
    }

    // PLAN G647 (SPEC 10.2): a Type parameter is inferred from an argument of n ref layers, composed in the body so that no Origin is
    // named, past the 64 components the slot walks (MentionsSlots, Unnameable) once counted. Those two walks have no counter of their
    // own: the row is the acceptance, and the inference's mappings and comparisons, which grow with the layers.
    [Fact]
    public void ASlotIsInferredFromALayeredArgument()
    {
        var work = new[] { 36, 72, 144 }.Select(Work).ToArray();
        Assert.True(MirBorrowsTest.Grows(work, 2), $"work {string.Join(", ", work)}");

        static long Work(int layers)
        {
            var source = "func id<T>(v: T) -> T => v@move\nfunc f() -> i32\n    let n: i32 = 1\n    let r1 = n@ref\n" +
                string.Concat(Enumerable.Range(1, layers - 1).Select(static i => $"    let r{i + 1} = r{i}@ref\n")) + $"    let z = id(r{layers})\n    return z\n";
            var c = Compilation.CreateForTest();
            Assert.True(c.Prepare(TargetProfile.Windows.Target));
            c.Kotonoha.AddSource(new SourceDocument("Hello.kimi", source));
            c.Binding.MeasureCallInference = true;
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.InferenceMetrics.Mappings + c.Binding.InferenceMetrics.Comparisons;
        }
    }

    // DECISIONS BU-240 (C-359 C1, E2, E3; G812 rulings 97, 99, 104; SPEC 8.15.2): a check over n bindings that form no Type, its misfit (a
    // Tag at the last `s/Box`) failing in every combination of their cases, is judged in the 9 cases of the one binding its failing
    // part reads, at every n: a failing run blames only that part's bindings, and the bindings earlier, passing parts read keep
    // their case. So for a reference `put<U0, ...>` at S and for the value call of the same Item (32f0cde25: 8n + 1 and
    // 8(2^n - 1) + 1 combinations, resting on the split at the bound from 8 and 4 bindings).
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    [InlineData(false, 8)]
    [InlineData(false, 16)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(true, 8)]
    public void ASplitCaseSearchJudgesOnlyTheCasesOfItsFailingPart(bool call, int bindings)
    {
        var all = Enumerable.Range(0, bindings).ToArray();
        var reference = $"    let f: ({List(i => $"U{i}")}, {string.Join(", ", Enumerable.Repeat("Box", bindings - 1).Append("Tag"))}) -> i32 = put<{List(i => $"U{i}")}>\n    return 0\n";
        var valueCall = $"    let f = put<{List(i => $"U{i}")}>\n    let g = Tag.init(1)\n" + string.Concat(all.Skip(1).Select(i => $"    let b{i} = Box.init({i})\n")) +
            $"    return f({List(i => $"u{i}@move")}, {string.Join(", ", all.Skip(1).Select(i => $"b{i}@move").Append("g@move"))})\n";
        var source = "struct Box\n    public let v: i32\n    public init(v: i32)\n        self.v = v@move\n" +
            "struct Tag\n    public let v: i32\n    public init(v: i32)\n        self.v = v@move\n" +
            $"func put<{List(i => $"s{i}/W{i}")}>({List(i => $"m{i}: s{i}/W{i}")}, {List(i => $"b{i}: s{i}/Box")}) -> i32\n    return 0\n" +
            $"func call<{List(i => $"t{i}/U{i}")}>({List(i => $"k{i}: t{i}/U{i}, u{i}: U{i}")}) -> i32\n" +
            string.Concat(all.Select(i => $"    t{i} is owner or ref\n    U{i} is Owned\n")) + (call ? valueCall : reference);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(9, c.Binding.SplitCaseRuns);
        Assert.Contains(c.Binding.Issues, x => x.Failure == (call ? BindingRequirement.NoApplicableCandidate : BindingRequirement.TypeMismatch));

        string List(Func<int, string> item) => string.Join(", ", all.Select(item));
    }

    // DECISIONS BU-240 (G812 rulings 136, 143, 156): a resting part is completed at its open formed parameter (OpenForm, one one-run search
    // per part), so a tree chain of n Tuple elements each holding a contextual Case whose payload is an anonymous function
    // (`(.Some(func (x) => true), (...))` at `(Option<(s0/Box) -> i32>, (...))`) takes split runs and formations of the open formed Type
    // (OpenMarkedWork: each declared component formed again below its mark; SN2) at most linear in n, and each body keeps its record
    // (7c04029eb completed none: one run and Unsupported_Kd alone at every n). The call itself rests on the unformed split: its one located
    // Unsupported_Kd (FailUnformedCall, PLAN G886), which each Closure's false Owned record hid before (SPEC 7.7.4; DECISIONS R7-M595).
    [Fact]
    public void ASplitPartsTreeCompletesItsAnonymousFunctionsInRunsLinearInItsDepth()
    {
        var work = new[] { 10, 20, 40 }.Select(Work).ToArray();
        var (runs, formations) = (work.Select(static x => x.Runs).ToArray(), work.Select(static x => x.Formations).ToArray());
        Assert.True(
            MirBorrowsTest.Grows(runs, 2) && formations[0] < formations[1] && MirBorrowsTest.Grows(formations, 2),
            $"runs {string.Join(", ", runs)}; formations {string.Join(", ", formations)}");

        static (long Runs, long Formations) Work(int depth)
        {
            var (type, argument) = ("i32", "1");
            for (var i = 0; i < depth; i++)
            {
                (type, argument) = ($"(Option<(s0/Box) -> i32>, {type})", $"(.Some(func (x) => true), {argument})");
            }

            var source =
                "struct Box\n    public let v: i32\n    public init(v: i32)\n        self.v = v@move\nfunc stop() -> Never => $abort(\"stop\")\n" +
                $"func putN<s0/W0>(m0: s0/W0, n: {type}, k: s0{{origin c}}/Box) -> i32\n    return 0\n" +
                "func call<t0/U0>(k0: t0/U0, u0: U0) -> i32\n    t0 is owner or ref\n    U0 is Owned\n" +
                $"    let f = putN<U0>\n    return f(u0@move, {argument}, stop())\n";
            Assert.Equal($"{depth}*TypeMismatch_Kd 1*Unsupported_Kd", DiagnosticCorpus.RecordProfile(source));
            var binding = MinimalEmissionTest.Analyze(source).Binding;
            return (binding.SplitCaseRuns, binding.OpenMarkedWork);
        }
    }

    // DECISIONS BU-240 (G812 ruling 139): a named call's selection on the split is judged in each combination of split cases, each run one
    // query over the group (SelectionOnSplit): with n split parameters (`b: s0{c}/Box`) and a candidate `k: Tag` beside one at
    // `k: s0{c}/Box`, the canonical run selects and the search ends there, so the split runs grow linearly in n (n = 10, 20, 40),
    // and the Closure is completed at the selected candidate's `(s0/Box) -> i32` with its body's record; with the second candidate at
    // `n: (s0/Box) -> i64` the call is ambiguous wherever a candidate applies and keeps its AmbiguousBinding_Kd (e5ed671be:
    // Unsupported_Kd alone in both). The selected call rests on the unformed split, its Unsupported_Kd (as above).
    [Theory]
    [InlineData(false, "1*TypeMismatch_Kd 1*Unsupported_Kd")]
    [InlineData(true, "1*AmbiguousBinding_Kd")]
    public void ANamedCallsSelectionOnTheSplitTakesRunsLinearInItsSplitParameters(bool ambiguous, string records)
    {
        var runs = new[] { 10, 20, 40 }.Select(Runs).ToArray();
        Assert.True(MirBorrowsTest.Grows(runs, 2), $"runs {string.Join(", ", runs)}");

        long Runs(int count)
        {
            var all = Enumerable.Range(0, count).ToArray();
            var parameters = string.Join(", ", all.Select(i => $"b{i}: s0{{{(i == 0 ? "origin " : string.Empty)}c}}/Box"));
            var second = ambiguous ? "n: (s0/Box) -> i64, k: s0{c}/Box" : "n: (s0/Box) -> i32, k: Tag";
            var source = "struct Box\n    public let v: i32\n    public init(v: i32)\n        self.v = v@move\n" +
                "struct Tag\n    public let v: i32\n    public init(v: i32)\n        self.v = v@move\nfunc stop() -> Never => $abort(\"stop\")\n" +
                $"func put<s0/W0>(m0: s0/W0, {parameters}, n: (s0/Box) -> i32, k: s0{{c}}/Box) -> i32\n    return 0\n" +
                $"func put<s0/W0>(m0: s0/W0, {parameters}, {second}) -> i32\n    return 0\n" +
                "func call<t0/U0>(k0: t0/U0, u0: U0) -> i32\n    t0 is owner or ref\n    U0 is Owned\n    let g = Tag.init(2)\n" +
                string.Concat(all.Select(i => $"    let b{i} = Box.init({i})\n")) +
                $"    return put<U0>(u0@move, {string.Join(", ", all.Select(i => $"b{i}@move"))}, func (x) => true, {(ambiguous ? "stop()" : "g@move")})\n";
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));
            return MinimalEmissionTest.Analyze(source).Binding.SplitCaseRuns;
        }
    }

    // DECISIONS BU-240 (G812 rulings 141, 142; the Middle's C-359 re-check of 8b5807535): SelectionOnSplit's second search (every combination
    // asked whether it selects the canonical run's candidate, which reads no split) over a tree chain of n rL4-shaped named calls
    // (`h(w_i@move, 6, <level i + 1>)`: `h<s/W>`, refused only through the split, beside the applicable `h<X>`): every level accepted, as
    // h<X> is selected in every case, in split runs linear in n (n = 30, 60, 120; the Middle's rq30 and rq60).
    // Under `s is owner` alone nothing is split: `n` is a `ref/i64` there (SPEC 10.8, 13.5.5), which 6 does not reach.
    [Fact]
    public void ANamedCallsSecondSelectionSearchTakesRunsLinearInItsChain()
    {
        var runs = new[] { 30, 60, 120 }.Select(Runs).ToArray();
        Assert.True(runs[0] < runs[1] && MirBorrowsTest.Grows(runs, 2), $"runs {string.Join(", ", runs)}");

        static long Runs(int count)
        {
            var call = "0";
            for (var i = count - 1; i >= 0; i--)
            {
                call = $"h(w{i}@move, 6, {call})";
            }

            var source = "func h<s/W>(m: s/W, n: s/ref{origin b}/i64, j: i32) -> i32\n    s is owner or ref\n    return 0\n" +
                "func h<X>(m: X, n: i32, j: i32) -> i32\n    return 1\n" +
                $"func call<t/U>(m: t/U, {string.Join(", ", Enumerable.Range(0, count).Select(i => $"w{i}: U"))}) -> i32\n    t is owner or ref\n    return {call}\n";
            Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source));
            return MinimalEmissionTest.Analyze(source).Binding.SplitCaseRuns;
        }
    }

    // SPEC 10.8 (G812 ruling 147): the arguments and the wholes that slots take settle each other (SettleSources): a Tuple literal at
    // `y: s/T` fixes `s` through its whole's meet, and the n arguments at `x: s/ref{b}/X`, open until then, are read once more
    // whatever n is, so the settle's walks (TermWalkWork: each Type HasOpenApplication and FormedApplication enter) grow linearly in n
    // (n = 30, 60, 120) and the call binds.
    [Fact]
    public void WaitingInputsAWholeSettlesTakeWorkLinearInTheirCount()
    {
        long[] work = [.. new[] { 30, 60, 120 }.Select(count => (long)Bound(WaitingThroughAWhole(count)).Binding.TermWalkWork)];
        Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work, 2), $"work {string.Join(", ", work)}");
    }

    // SPEC 10.8 (PLAN G886): a chain of n binders, each fixed by the argument whose layer the next binder forms (SettleSources), n = 8, 16, 32.
    // Written after its binder's source, every argument is read once (forward); before it, or where each link needs the expected result
    // read again, n rounds read the sources still open, so the walks (TermWalkWork) grow quadratically (backward, result). n arguments
    // whose layer inside a Tuple one binder forms are read twice, however many they are (inner).
    [Theory]
    [InlineData("forward")]
    [InlineData("backward")]
    [InlineData("result")]
    [InlineData("inner")]
    public void AChainOfLayersTakesWorkQuadraticInItsLength(string form)
    {
        long[] work = [.. new[] { 8, 16, 32 }.Select(count => (long)Bound(LayerChain(form, count)).Binding.TermWalkWork)];
        Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work, form is "forward" or "inner" ? 2 : 4.5), $"{form} work {string.Join(", ", work)}");
    }

    // O-639 (e) A1b (SPEC 8.6.1 (11), 8.9.1): the row below's Type, whose relation reads find each pair's Type head by a scan of its heads
    // (TypeHeadScope, one head per ordered pair read): at most n(n - 1) heads, scanned by each of the pass's O(n(n - 1)) relation reads (the
    // n(n - 1)/2 pairs of its Qv identities, the clause's and its entries'), so O(n^4) steps: n(n - 1) heads scanned by O(n(n - 1)) reads,
    // growing at most 4.5^2 = 20.25 times per doubling of n (the row below's 4.5 for n(n - 1), squared).
    [Fact]
    public void ATypesReferencePairsFindTheirHeadsInWorkQuarticInThem()
    {
        long[] work = [.. new[] { 8, 16, 32 }.Select(static n => MinimalEmissionTest.Analyze(HeldClauseOverReferences(n)).Binding.TypeHeadWork)];
        Assert.True(work[0] > 0 && MirBorrowsTest.Grows(work, 20.25), $"work {string.Join(", ", work)}");
    }

    // O-639 (e) A1b (SPEC 8.5.1, 8.5.5, 8.9.2): one Type conformed to Qv through n refinements Pk<Vk.(HasItem).Item>,
    // each Vk's Item inferred `i32`, and one unqualified held clause over the n references: its pairs are n(n - 1)/2 reference entries, each
    // reading its two Vk's closure nodes and so its own component at the empty hold, one state each (O-639 (e) Reach r2.0: R is no row, since
    // a conformance clause is no head premise), and the Vk's n; since O-639 (e) A3, the n Qv identities' references may meet as written,
    // so each ordered pair of their paths is an agreement entry (n(n - 1), each read with its overlap, which names the two Vk), one state
    // each. So the inference states (never zero: the clause is held) are exactly n + 3n(n - 1)/2, growing at most 4.5 times per doubling of
    // n (8, 16, 32), and the program is accepted (one Qv<i32> through n merging paths, its X `bool`).
    [Fact]
    public void AHeldClauseOverManyReferencesHoldsStatesQuadraticInThem()
    {
        long[] states = [.. new[] { 8, 16, 32 }.Select(States)];
        Assert.True(states[0] > 0 && MirBorrowsTest.Grows(states, 4.5), $"states {string.Join(", ", states)}");

        static long States(int n)
        {
            var c = MinimalEmissionTest.Analyze(HeldClauseOverReferences(n));
            Assert.Equal((n, 0), (n, CompilationTestHelper.BindingErrors(c).Length));
            Assert.Equal((n, n + (3 * n * (n - 1) / 2)), (n, c.Binding.InferenceStates));
            return c.Binding.InferenceStates;
        }
    }

    // O-639 (e) A1b (SPEC 8.5.1, 8.5.2, 8.5.5; DECISIONS R7-M271): the row above with R's Y of K inferred from `y`'s declared result
    // `Self.(Qv<i32>).X` (a direct P0<i32> is the reference the qualifier names). R's batch reads its closure node, which reads R's batch,
    // its reference entries and each Vk's closure node; the references read only the Vk's (O-639 (e) Reach r2.0), so they are components
    // before the batch's, read published: Y's one state, the n(n + 1)/2 entries' and the Vk's n; since O-639 (e) A3, the agreement entries
    // of the n + 1 Qv identities' ordered path pairs (their references may meet as written), (n + 1)n, one state each. Exactly
    // 1 + n + 3n(n + 1)/2, growing at most 4.5 times per doubling of n (8, 16, 32); the program is accepted (X and Y `bool`).
    [Fact]
    public void AHeldClauseReadByItsTypesBatchHoldsOneStatePerEntryPerHold()
    {
        long[] states = [.. new[] { 8, 16, 32 }.Select(States)];
        Assert.True(states[0] > 0 && MirBorrowsTest.Grows(states, 4.5), $"states {string.Join(", ", states)}");

        static long States(int n)
        {
            var c = MinimalEmissionTest.Analyze(HeldClauseReadByItsTypesBatch(n));
            Assert.Equal((n, 0), (n, CompilationTestHelper.BindingErrors(c).Length));
            Assert.Equal((n, 1 + n + (3 * n * (n + 1) / 2)), (n, c.Binding.InferenceStates));
            return c.Binding.InferenceStates;
        }
    }

    // O-639 (e) Reach r2.0 (design-reach §4.3; OE-284 item 2): discovery's reads of the row above's program take one check each (the walks'
    // visit stamp, InferenceReadWork): R's sink reads its n Vk by name; each Vk's closure node reads one node, and R's reads R's batch, its
    // n(n + 1)/2 reference entries and the n Vk's; the reference entries' table rows are n² reads; the held clause's n pairs; and the
    // requests' value-graph edges, 2 per Vk and 3 in R's (its `y` header reads every binding of R, since discovery cannot tell the n + 1 Qv
    // identities apart: a conservative edge Y -> Y): (3n² + 13n + 8)/2. Since O-639 (e) A3, the (n + 1)n agreement entries across the Qv
    // references add 3n² + 3n + 1: their pairs' walks, each key read through its held binding's node (one per Qv reference's X, reading
    // the one clause), and their request edges. That is (9n² + 19n + 10)/2, growing at most 4.5 times per doubling of n
    // (8, 16, 32).
    [Fact]
    public void DiscoveryReadsOfAHeldClauseReadByItsTypesBatchTakeWorkQuadraticInThem()
    {
        long[] work = [.. new[] { 8, 16, 32 }.Select(Work)];
        Assert.True(work[0] > 0 && MirBorrowsTest.Grows(work, 4.5), $"work {string.Join(", ", work)}");

        static long Work(int n)
        {
            var checks = MinimalEmissionTest.Analyze(HeldClauseReadByItsTypesBatch(n)).Binding.InferenceReadWork;
            Assert.Equal((long)(((9 * n * n) + (19 * n) + 10) / 2), checks);
            return checks;
        }
    }

    // O-639 (e) A3 (SPEC 8.9.1 steps 2-4, 8.9.2): a Type S<A1..An> with n identities of It<T> through
    // Jk<Ak> (contract Jk<T>: It<T>), each binding X to Ak: every two references It<Ak> may meet as written, so discovery makes an agreement
    // entry per ordered pair of their paths (X is each path's own key: n(n - 1) entries), each read with the pair's overlap, growing at most
    // 4.5 times per doubling of n (8, 16, 32), the verdict's quadratic order. Their keys are written over S's parameters, which name no
    // inferring definition, so no entry reads a row or a binding: discovery takes no read for them (InferenceReadWork 0), and each is
    // evaluated once, at the empty hold (n(n - 1) states, one per entry). The program is accepted (where Ak is Aj, X is one Type on both
    // paths).
    [Fact]
    public void CrossReferenceAgreementEntriesStayQuadraticInTheIdentities()
    {
        long[] entries = [.. new[] { 8, 16, 32 }.Select(Entries)];
        Assert.True(MirBorrowsTest.Grows(entries, 4.5), $"entries {string.Join(", ", entries)}");

        static long Entries(int n)
        {
            var c = MinimalEmissionTest.Analyze(CrossReferences(n));
            Assert.Equal((n, 0), (n, CompilationTestHelper.BindingErrors(c).Length));
            Assert.Equal((n, n * (n - 1), 0L, n * (n - 1)), (n, c.Binding.HeldEntryCount, c.Binding.InferenceReadWork, c.Binding.InferenceStates));
            return c.Binding.HeldEntryCount;
        }
    }

    // R7-I1's cost rows (the plan's I2 row and exit item 3): BindingBenchmark's `Calls` workload and the argument forms I2 rewrites, each a valid
    // program (SPEC 10.5.1, 14.9.2). A warm rebind allocates nothing at 32 and at 512 calls: revision B's review B5 found 104 B per rebind on a
    // reference join at a call argument, which no regression saw. wholes (G378): a typed binding and a whole at one slot, differing in an Origin.
    // expected (G3966): a result fitted to a Type with an omitted Origin.
    [Theory]
    [InlineData("calls", 32)]
    [InlineData("calls", 512)]
    [InlineData("waiting", 32)]
    [InlineData("waiting", 512)]
    [InlineData("joins", 32)]
    [InlineData("joins", 512)]
    [InlineData("references", 32)]
    [InlineData("references", 512)]
    [InlineData("parts", 32)]
    [InlineData("parts", 512)]
    [InlineData("slots", 32)]
    [InlineData("slots", 512)]
    [InlineData("wholes", 32)]
    [InlineData("wholes", 512)]
    [InlineData("expected", 32)]
    [InlineData("expected", 512)]
    [Trait("Purpose", "Allocation")]
    public void AWarmRebindOfCallsAllocatesNothing(string workload, int calls)
    {
        var c = MinimalEmissionTest.Analyze(CallWorkload(workload, calls));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete, MinimalEmissionTest.Describe(c));
    }

    // The n = 40 rows (SPEC 10.5.1: inner calls are never resolved once per outer candidate; 10.3): a nested call that waits is checked at the
    // Type its position gives, once, so the count of candidate evaluations at depth 10, 20 and 40 is linear: nested generic calls, an overloaded
    // call at every level, and a join in every nested call. jn pins the calls around its joins; the join walks' own count is
    // AJoinTreesAwaitedSourcesAreReadAtMostQuadraticallyInItsDepth's (AwaitSourceWork). A marker other than guard names the unit or PLAN row that the row came
    // with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker. PrepareArgument reads a Call part's per-pass record before it probes (DECISIONS R7-M132), so each level is probed
    // once and bound again only by its completion at its Type.
    // G1128 (Q20; design R1.7, F's ruling 38): a slot's skeleton, its bindings' collection and the values' substitution decide each
    // distinct (bindings' sub-Types, polarity) query once (SlotWalkWork), so their work grows linearly in the depth of a DAG-shaped
    // binding, and its slot variables do not grow: two distinct bindings `x = (d, p)` and `y = (d, q)` share the dup chain's DAG `d` of 2^n
    // leaves (n distinct parts). The count is exact at any depth; the depths stay small because Binding's other walks over two
    // distinct bindings of a DAG still take time exponential in it (PLAN G1152, outside G1128). Two identical bindings `pick2(d, d)`
    // take no variables: one Type solves to itself (R1.3 (e)'s shortcut theorem). The rows bind only (the 2^n-leaf local is the
    // layout's limit). The relation's walks (RelationVisitWork) take the same steps at each level too. G378 (SPEC 4.3.1, 10.8): a whole `(d, q)`
    // as `y` is one of the slot's bindings, so it takes the same skeleton, walked once per distinct part; the argument's fit over the literal's
    // DAG part stays PLAN G1152's (exponential before G378 too), so its relation walks are not counted here.
    [Fact]
    public void ASlotsDagBindingIsWalkedOncePerDistinctPart()
    {
        var (w4, v4, r4) = Work(4, "pick2(x, y)");
        var (w8, v8, r8) = Work(8, "pick2(x, y)");
        var (w12, v12, r12) = Work(12, "pick2(x, y)");
        Assert.True(w4 > 0 && v4 > 0, $"{w4} {v4}");
        Assert.Equal(w8 - w4, w12 - w8);
        Assert.True(r4 < r8 && r8 - r4 == r12 - r8, $"{r4} {r8} {r12}");
        Assert.Equal((v4, v4), (v8, v12));
        var (s4, t4, _) = Work(4, "pick2(x, (d, q))");
        var (s8, t8, _) = Work(8, "pick2(x, (d, q))");
        var (s12, t12, _) = Work(12, "pick2(x, (d, q))");
        Assert.True(s4 > 0 && t4 > 0, $"{s4} {t4}");
        Assert.Equal(s8 - s4, s12 - s8);
        Assert.Equal((t4, t4), (t8, t12));
        var (w32, v32, _) = Work(32, "pick2(d, d)");
        Assert.Equal((0, 0), (w32, v32));

        static (int Walks, int Variables, long Relation) Work(int depth, string call)
        {
            var chain = "p";
            for (var i = 0; i < depth; i++)
            {
                chain = $"dup({chain})";
            }

            var c = CompilationTestHelper.BindSuccess("func dup<T>(x: T) -> (T, T) => $abort(\"no\")\nfunc pick2<T>(x: T, y: T) -> T => $abort(\"no\")\n" +
                $"func u(p: ref{{origin a}}/i32, q: ref{{origin b}}/i32) -> i32\n    let d = {chain}\n    let x = (d, p)\n    let y = (d, q)\n    let r = {call}\n    return 0\n");
            return (c.Binding.SlotWalkWork, c.Binding.SlotVariableWork, c.Binding.RelationVisitWork);
        }
    }

    // SPEC 10.8, 15.3.6 (PLAN G3966): the expected result, a function value's input, is a Tuple doubled n times over an Origin that the argument's outlives:
    // the skeleton of the slot that this Type alone gives, one variable at any depth, and its fit to the Type are walked once per distinct part.
    [Fact]
    public void AnExpectedResultsSharedPartsAreFittedOnce()
    {
        var (w4, v4) = Work(4);
        var (w8, v8) = Work(8);
        var (w12, v12) = Work(12);
        Assert.True(w4 > 0 && w8 - w4 == w12 - w8, $"{w4} {w8} {w12}");
        Assert.Equal((1, 1, 1), (v4, v8, v12));

        static (int Walks, int Variables) Work(int depth)
        {
            string Doubled(string leaf) => string.Concat(Enumerable.Repeat("dup(", depth)) + leaf + new string(')', depth);
            var c = CompilationTestHelper.BindSuccess("func dup<T>(x: T) -> (T, T) => $abort(\"no\")\nfunc twin<T>(x: Option<T>) -> (T, T) => $abort(\"no\")\nfunc taker<T>(x: T) -> (T) -> i32 => $abort(\"no\")\n" +
                $"func u(p: ref{{origin a}}/i32, q: ref{{origin b}}/i32) -> i32\n    b outlives a\n    let e = {Doubled("q")}\n    let take = taker(dup({Doubled("p")}))\n    return take(twin(.Some(e)))\n");
            return (c.Binding.SlotWalkWork, c.Binding.SlotVariableWork);
        }
    }

    // SPEC 10.8, 15.3.6 (PLAN G4065): a Tuple doubled n times (2^n places, n distinct parts) at a slot that another argument waits for: each place has a variable of its own up to a
    // bound, past which equal parts share theirs, so neither the variables nor the walks over them grow with n.
    [Fact]
    public void AWaitingSlotsEqualPartsShareTheirVariablesPastABound()
    {
        var (w12, v12) = Work(12);
        var (w14, v14) = Work(14);
        var (w16, v16) = Work(16);
        Assert.True(v12 >= v14 && v14 >= v16 && v16 > 1, $"{v12} {v14} {v16}");
        Assert.Equal((w12, w12, true), (w14, w16, w12 > 0));

        static (int Walks, int Variables) Work(int depth)
        {
            var c = CompilationTestHelper.BindSuccess("func dup<T>(x: T) -> (T, T) => $abort(\"no\")\nfunc first<T>(value: T, other: Option<T>) -> T => value@move\n" +
                $"func u(p: ref/i32) -> i32\n    let d = {string.Concat(Enumerable.Repeat("dup(", depth))}p{new string(')', depth)}\n    let r = first(d, .None)\n    return 0\n");
            return (c.Binding.SlotWalkWork, c.Binding.SlotVariableWork);
        }
    }

    // SPEC 4.3.1 Places, 10.8 (PLAN G1421): two parts of a place in an argument, each a Tuple doubled n times (2^n leaves, n distinct parts), whose Origins
    // differ at a covariant, a contravariant and an invariant position: a call's place has one position per distinct pair of parts, so its variables,
    // which it takes at a contravariant position alone, do not grow with n, and the walks over them grow linearly. The argument's fit over the
    // literal's DAG part stays PLAN G1152's, so its relation walks are not counted here.
    [Theory]
    [InlineData("covariant", "    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n")]
    [InlineData("contravariant", "    public let f: Option<(ref{s}/i32) -> i32>\n    public init(f: Option<(ref{s}/i32) -> i32>) => self.f = f@move\n")]
    [InlineData("invariant", "    public let v: ref{s}/i32\n    public let f: Option<(ref{s}/i32) -> i32>\n    public init(v: ref{s}/i32, f: Option<(ref{s}/i32) -> i32>)\n        self.v = v\n        self.f = f@move\n")]
    public void APlacesDagPartsHaveOnePositionPerDistinctPair(string position, string members)
    {
        var (w4, v4) = Work(4);
        var (w8, v8) = Work(8);
        var (w12, v12) = Work(12);
        Assert.Equal((v4, v4, position == "contravariant"), (v8, v12, v4 > 0));
        Assert.True(w8 - w4 == w12 - w8, $"{position}: walks {w4} {w8} {w12}");

        (int Walks, int Variables) Work(int depth)
        {
            string Doubled(string leaf) => string.Concat(Enumerable.Repeat("dup(", depth)) + leaf + "@move" + new string(')', depth);
            var c = CompilationTestHelper.BindSuccess($"struct E {{origin s}}\n{members}func dup<T>(x: T) -> (T, T) => $abort(\"no\")\nfunc whole<T>(t: T) -> T => t@move\n" +
                "func f(a: E{origin p}, b: E{p}, x: ref/i32) -> i32\n    x outlives p\n    x outlives p\n" +
                $"    let t = {Doubled("a")}\n    let u = {Doubled("b")}\n    let r = whole([t@move, u@move])\n    return 0\n");
            return (c.Binding.SlotWalkWork, c.Binding.SlotVariableWork);
        }
    }

    // PLAN G2000 (SPEC 10.8, 15.3.6): n covariant bindings `(p and r and q_i)` that hold one region r another call opened give one slot
    // variable, whatever n is, and the slot's walks and the relations' steps grow linearly in n, as over the fixed `(p and q_i)`. A candidate that
    // stands alone is judged once, at the Origins of its use (SPEC 10.1).
    [Fact]
    public void ASlotsBindingsOverAnotherCallsRegionTakeOneVariable()
    {
        foreach (var t in new[] { "j1(p, .None)", "p" })
        {
            var (w8, v8, r8) = Work(8, t);
            var (w16, v16, r16) = Work(16, t);
            var (w32, v32, r32) = Work(32, t);
            Assert.Equal((1, 1, 1), (v8, v16, v32));
            Assert.True(w8 > 0 && w32 - w16 == 2 * (w16 - w8), $"{t}: walks {w8} {w16} {w32}");
            Assert.True(r8 > 0 && r32 - r16 == 2 * (r16 - r8), $"{t}: relation {r8} {r16} {r32}");
        }

        static (int Walks, int Variables, long Relation) Work(int n, string t)
        {
            string List(Func<int, string> item) => string.Join(", ", Enumerable.Range(0, n).Select(item));
            var c = CompilationTestHelper.BindSuccess("func j1(x: ref{origin q}/i32, y: Option<ref{q}/i32>) -> ref{q}/i32 => x\nfunc both(a: ref/i32, b: ref/i32) -> ref/i32 => b\n" +
                $"func pick<T>({List(static i => $"x{i}: T")}) -> T => $abort(\"no\")\n" +
                $"func f(p: ref/i32, {List(static i => $"q{i}: ref/i32")}) -> i32\n    let t = {t}\n    let k = pick({List(static i => $"both(t, q{i})")})\n    return 0\n");
            return (c.Binding.SlotWalkWork, c.Binding.SlotVariableWork, c.Binding.RelationVisitWork);
        }
    }

    // SPEC 4.3.1 Places, 10.8 (PLAN G1421): the n parts of a place in an argument that differ in an Origin at a contravariant position meet
    // at one variable of the call, as n arguments of one slot do, and the slot's walks and the relations' steps grow linearly in n.
    [Theory]
    [InlineData("place")]
    [InlineData("arguments")]
    public void APlacesContravariantPartsTakeOneVariableOfTheirCall(string form)
    {
        var (w8, v8, r8) = Work(8, form);
        var (w16, v16, r16) = Work(16, form);
        var (w32, v32, r32) = Work(32, form);
        Assert.Equal((1, 1, 1), (v8, v16, v32));
        Assert.True(w8 > 0 && w32 - w16 == 2 * (w16 - w8), $"{form}: walks {w8} {w16} {w32}");
        Assert.True(r8 > 0 && r32 - r16 == 2 * (r16 - r8), $"{form}: relation {r8} {r16} {r32}");

        static (int Walks, int Variables, long Relation) Work(int n, string form)
        {
            string List(Func<int, string> item, string by = ", ") => string.Join(by, Enumerable.Range(0, n).Select(item));
            var parts = List(static i => $"a{i}@move");
            var c = CompilationTestHelper.BindSuccess("struct E {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
                $"func whole<T>(t: T) -> T => t@move\nfunc many<T>({List(static i => $"t{i}: T")}) -> T => t0@move\n" +
                $"func f({List(static i => $"a{i}: E{{origin p{i}}}")}, x: ref/i32) -> i32\n{List(static i => $"    x outlives p{i}\n", string.Empty)}" +
                $"    let r = {(form == "place" ? $"whole([{parts}])" : $"many({parts})")}\n    return 0\n");
            return (c.Binding.SlotWalkWork, c.Binding.SlotVariableWork, c.Binding.RelationVisitWork);
        }
    }

    [Theory]
    [InlineData("guard", "id")]
    [InlineData("guard", "ov")]
    [InlineData("guard", "jn")]
    public void NestedArgumentsTakeWorkLinearInTheirDepth(string unit, string form)
    {
        long[] work = [.. new[] { 10, 20, 40 }.Select(depth => Work(Bound(NestedArgument(form, depth))))];
        Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work, 2), $"{form} [{unit}]: work {string.Join(", ", work)}");
    }

    // R7-I2 i-2 (SPEC 14.9.2 steps 2-3, 10.5.1): a join tree n deep, each join `if c => (J, 1) else => stop()` holding the one below in a
    // Tuple beside an unbound literal, at a `let` (l) and at a generic call's argument (k). What its Waiting joins await is read from their
    // sources (SourcesAwait, AwaitSourceWork) at most quadratically in n, the order of the tree's own formation (JudgeOwn flattens the held
    // subtree at each level): at n = 40, 80 and 160 a quadratic count with lower terms gives a ratio of steps of at most about 4, a cubic one 8.
    [Theory]
    [InlineData("l")]
    [InlineData("k")]
    public void AJoinTreesAwaitedSourcesAreReadAtMostQuadraticallyInItsDepth(string form)
    {
        long[] work = [.. new[] { 40, 80, 160 }.Select(n => Work(n, form))];
        Assert.True(work[0] > 0 && 2 * (work[2] - work[1]) <= 9 * (work[1] - work[0]) && work[2] <= 3 * 160 * 160, $"{form}: work {string.Join(", ", work)}");

        static long Work(int n, string form)
        {
            var join = "1";
            for (var i = 0; i < n; i++)
            {
                join = $"if c => ({join}, 1) else => stop()";
            }

            var body = form == "l" ? $"    let x = {join}\n    return 0\n" : $"    return kp({join})\n";
            var c = CompilationTestHelper.BindSuccess($"func stop() -> Never => $abort(\"x\")\nfunc kp<T>(p: (T, i64)) -> i32 => 0\nfunc probe(c: bool) -> i32\n{body}");
            return c.Binding.AwaitSourceWork;
        }
    }

    // SPEC 10.8 (PLAN G1569, DECISIONS BU-294 (b), t7-deep): a self-call whose parameter nests its slot d levels deep meets the caller's
    // identical Type at every level, so Infer walks each level once more (MentionsSlots) and binds T' := T at the leaf, about d²/2
    // visits bounded by the source's Type depth (V; UnboundTypeArgument_Kd before). The call's selection work is one candidate's at
    // every depth.
    [Fact]
    public void ASelfCallsDeepIdenticalPatternBindsItsSlotAtEachDepth()
    {
        long[] work = [.. new[] { 10, 20, 40 }.Select(static d => Work(Bound(
            $"func f<T>(x: ref/{string.Concat(Enumerable.Repeat("Option<", d))}T{new string('>', d)}) -> i32\n    return f(x)\n")))];
        Assert.True(work[0] > 0 && work[0] == work[1] && work[1] == work[2], $"t7-deep [G1569]: work {string.Join(", ", work)}");
    }

    // R7-P1's cost rows for the own paths P3 merges into the one call pipeline (R7-P0's census §1): a chain of depth 10, 20 and 40, each
    // level one call of the form, valid (SPEC 10.1, 10.4, 10.5.1): a Function-typed value (vc), an overloaded Function Item selected at a
    // parameter's Function Type (fi), an implicit constructor whose omitted base clause selects its base's (ic, a chain of derived structs,
    // SPEC 6.3.6) and an enum Case whose payload is a direct call's result (ec). The work is the shared pipeline's count, as in the rows above;
    // R7-P3 a3 (DECISIONS R7-M132) counts each value call's rows, their mappings and trials, which the count did not see before (vc's work was
    // 0 at every depth), so every form grows linearly. No existing row pins vc's form.
    [Theory]
    [InlineData("guard", "vc")]
    [InlineData("guard", "fi")]
    [InlineData("guard", "ic")]
    [InlineData("guard", "ec")]
    public void EachOwnPathCallFormTakesWorkLinearInItsDepth(string unit, string form)
    {
        long[] work = [.. new[] { 10, 20, 40 }.Select(depth => Work(Bound(OwnPathChain(form, depth))))];
        Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work, 2), $"{form} [{unit}]: work {string.Join(", ", work)}");
    }

    // SPEC 10.5.1 (PLAN G924 AF-3b, design-af3 R1.6): a part checked against its expected Type is queried once per distinct Type it
    // receives. Under k outer candidates (sc-k-d) an `idf` chain of depth d, one candidate per level, starts k * d queries, the selected
    // candidate's completion reading the memo, and d - 1 more: each `idf` call that is another's argument is asked once at the Type it has
    // alone, which no candidate gives it, since a call takes a Type alone, and so before one that takes none, only where it checks there
    // (SPEC 10.5.1, 14.9.2 step 3; the owner's O-1112 question 4 (A); LiteralDefaultsBindBeforeANestedCallTakesItsOwnType). Two wrapping
    // overloads per level (sg2v: `g(x: Box<T>)`, `g(x: Opt<T>)` over `mkb` levels) give their part 2^(j-1) distinct Types at depth j, so
    // the queries grow as 2^d: 3 * 2^d - 3 (the g levels 2^d - 1, the mkb levels, checked only below a Box, 2^(d+1) - 2), plus d(d-1)/2
    // checks at open positions (one per level for each outer level: the check SPEC 10.5.1 asks at each remaining candidate's expected
    // Type; the owner's O-510 (a)), plus d - 1 at the Type each `mkb` call that is another's argument has alone; past 4,096, at d = 11,
    // the resolution is refused (ResolutionWorkLimit_Kd, the owner's O-351 (a)). The relation's walks (RelationVisitWork) grow linearly
    // in d.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void CheckedPartsAreQueriedOncePerDistinctType(int k)
    {
        string[] others = ["bool", "string", "f64", "i32", "i64", "u8", "i16"];
        var overloads = "func fok(x: ref/[2 of i64]) -> i32 => 0\n" + string.Concat(others.Take(k - 1).Select(t => $"func fok(x: {t}) -> i32 => 1\n"));
        var bindings = new[] { 10, 20, 40 }.Select(d => Bound("func idf<T>(value: T) -> T => value@move\n" + overloads +
            $"func k() -> i32\n    return fok({string.Concat(Enumerable.Repeat("idf(", d))}[2 of 1]{new string(')', d)})\n()").Binding).ToArray();
        Assert.Equal(new[] { 10L, 20L, 40L }.Select(d => (k * d) + d - 1), bindings.Select(static x => x.InferenceMetrics.Queries));
        long[] relation = [.. bindings.Select(static x => x.RelationVisitWork)];
        Assert.True(relation[0] < relation[1] && relation[2] - relation[1] == 2 * (relation[1] - relation[0]), string.Join(' ', relation));
    }

    // SPEC 10.5.1, 14.9.2 step 3: the same of places with two parts of one Type: each of the 2d + 1 nested calls is asked at the Type its
    // outer call gives it, and each but the outermost `pick2` once at the Type it has alone, which its whole place is asked for: 4d + 1. In Debug the
    // row also holds that no part is asked while its call's snapshot is open (InferCtxt; SlotSolution.AloneType).
    [Fact]
    public void PartsOfOneTypeAreQueriedOnceMoreAtTheTypeTheyHaveAlone()
    {
        var queries = new[] { 10, 20, 40 }.Select(d => Bound("func idf<T>(value: T) -> T => value@move\nfunc pick2<T>(x: [2 of T]) -> T => $abort(\"no\")\n" +
            $"func take(x: i64) -> () => ()\nfunc k() -> i32\n    take({string.Concat(Enumerable.Repeat("pick2([", d))}idf(1){string.Concat(Enumerable.Repeat(", idf(1)])", d))})\n    return 0\n()").Binding.InferenceMetrics.Queries);
        Assert.Equal(new[] { 10L, 20L, 40L }.Select(static d => (4 * d) + 1), queries);
    }

    [Fact]
    public void WrappingOverloadsGiveTheirPartsDistinctTypesUpToTheLimit()
    {
        long[] queries = [.. Enumerable.Range(1, 10).Select(d => Bound(WrappedChain(d)).Binding.InferenceMetrics.Queries)];
        Assert.Equal(Enumerable.Range(1, 10).Select(d => (3L << d) - 3 + (d * (d - 1) / 2) + d - 1), queries);
        var refused = MinimalEmissionTest.Analyze(WrappedChain(11));
        Assert.Contains(refused.Binding.Issues, x => x.Failure == BindingRequirement.ResolutionWorkLimit);
    }

    // G379 (a)'s C3 (SPEC 10.5.1, 10.1 step 5): a chain of nested Tuple literals with an erasure at its innermost element, which step 5 reads
    // among the element positions (tl). The Closure holds a borrow; that its environment is not Owned leaves the first run Unknown and chooses
    // nothing (the owner's O-1228 (A)), so at depth 10, 20 and 40 the two runs tie, as with a Closure that holds none, and the one call's
    // selection work does not grow with the depth (each element position is fitted and read once per candidate). From depth 80 the Type's
    // nesting passes the implementation's bounds (OwnershipDepthLimit_Kd, GenerationResourceLimit_Kd, SPEC 23.1.1), as with run<T> alone.
    [Fact]
    public void AnElementsErasureInANestedLiteralChainTakesSelectionWorkIndependentOfItsDepth()
    {
        long[] work = [.. new[] { 10, 20, 40 }.Select(static depth =>
        {
            var c = CompilationTestHelper.Parse(NestedArgument("tl", depth));
            c.Binding.MeasureCallInference = true;
            c.Bind();
            Assert.Equal(BindingRequirement.Ambiguous, Assert.Single(c.Binding.Issues).Failure);
            return Work(c);
        })];
        Assert.True(work.Distinct().Count() == 1, $"work {string.Join(", ", work)}");
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void WarmLargeSlotSetsReuseTheirTailStorage()
    {
        var c = MinimalEmissionTest.Analyze(Wide(130, "constructor"));
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete, MinimalEmissionTest.Describe(c));
    }

    // sg2v at depth d (the coverage rows sg2v-*, tv10-tv12): two wrapping overloads per level over d `mkb` levels.
    private static string WrappedChain(int d)
        => "struct Box<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nstruct Opt<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n" +
            "func g<T>(x: Box<T>) -> T => $abort(\"g\")\nfunc g<T>(x: Opt<T>) -> T => $abort(\"g\")\nfunc mkb<T>(x: T) -> Box<T> => Box.init(x@move)\n" +
            $"func take(x: i64) -> () => ()\nfunc k() -> i32\n    take({string.Concat(Enumerable.Repeat("g(", d))}{string.Concat(Enumerable.Repeat("mkb(", d))}1{new string(')', 2 * d)})\n    return 0\n()";

    private static string CallWorkload(string workload, int calls)
    {
        var source = new System.Text.StringBuilder("func identity<T>(value: T) -> T => value@move\nfunc take(value: i64) -> i32 => 0\n" +
            "func see(target: ref/i32, by: i32) -> i32 => by\nlet c = true\nlet x: i64 = 2\nlet a: i32 = 1\nlet b: i32 = 2\n" +
            (workload is "slots" or "wholes" ? "func pick2<T>(x: T, y: T) -> T => x@move\n" : string.Empty) +
            (workload == "expected" ? "func some<T>(value: T) -> Option<T> => .Some(value@move)\n" : string.Empty) +
            (workload == "wholes" ? "let t = (a@ref, 1)\n" : string.Empty));
        for (var i = 0; i < calls; i++)
        {
            source.Append($"let r{i}{(workload == "expected" ? ": Option<ref/i32>" : string.Empty)} = ").Append(workload switch
            {
                "calls" => $"identity({i})",
                "waiting" => $"take(identity({i}))",
                "joins" => $"identity(if c => x else => {i})",
                "references" => $"see(if c => a@ref else => b@ref, {i})",
                "slots" => "pick2(a@ref, b@ref)",
                "expected" => "some(a@ref)",
                "wholes" => $"pick2(t, (b@ref, {i}))",
                _ => $"identity(if c => (x, {i}) else => ({i}, x))",
            }).Append('\n');
        }

        return source.ToString();
    }

    private static string WaitingThroughAWhole(int count)
    {
        var all = Enumerable.Range(0, count).ToArray();
        return "func stop() -> Never => $abort(\"stop\")\n" +
            $"func w<s/T, {string.Join(", ", all.Select(i => $"X{i}"))}>({string.Join(", ", all.Select(i => $"x{i}: {(i == 0 ? "s{origin a}/ref{origin b}" : "s{a}/ref{b}")}/X{i}"))}, y: s/T) -> i32\n" +
            "    s is owner or ref\n    return stop()\n" +
            "func use(p: ref/i32, rr: ref/ref{p}/i32) -> i32\n" +
            $"    let q = w({string.Join(", ", all.Select(_ => "rr"))}, (1, 2))\n    return 0\n";
    }

    // `ak: s(k+1)/Option<sk/Tk>` for n binders before `z: sn/Tn`, or after it in the reverse order (forward); with the expected result,
    // `ak: qk/Option<sk/Tk>` and the result's part k `s(k+1)/Option<qk/Vk>`; or n arguments `(s/Option<Xk>, i32)` before `z: s/T`. Each
    // binder `is owner`, one case of its pair, so the pairs stay inside the case limit.
    private static string LayerChain(string form, int count)
    {
        int[] all = [.. Enumerable.Range(0, count)];
        string List(IEnumerable<string> parts) => string.Join(", ", parts);
        var (slots, parameters, arguments, result, expected, pairs) = form switch
        {
            "inner" => (List(["s0/T0", .. all.Select(k => $"X{k}")]), List([.. all.Select(k => $"a{k}: (s0{{{(k == 0 ? "origin " : string.Empty)}c}}/Option<X{k}>, i32)"), "z: s0/T0"]), List([.. all.Select(_ => "q"), "7@i64"]), "i32", "i32", 1),
            "result" => (
                List([.. all.Append(count).Select(k => $"s{k}/T{k}"), .. all.Select(k => $"q{k}/V{k}")]),
                List([.. all.Select(k => $"a{k}: q{k}/Option<s{k}{{{(k == 0 ? "origin " : string.Empty)}c}}/T{k}>"), $"z: s{count}/T{count}"]),
                List([.. all.Select(_ => "o"), "7@i64"]),
                $"({List(all.Select(k => $"s{k + 1}/Option<q{k}/V{k}>"))})",
                $"({List(all.Select(_ => "Option<i64>"))})",
                count + 1),
            _ => (
                List(all.Append(count).Select(k => $"s{k}/T{k}")),
                List(Ordered([.. all.Select(k => $"a{k}: s{k + 1}/Option<s{k}{{{(k == 0 ? "origin " : string.Empty)}c}}/T{k}>"), $"z: s{count}/T{count}"])),
                List(Ordered([.. all.Select(_ => "o"), "7@i64"])),
                "i32",
                "i32",
                count + 1),
        };
        return "func stop() -> Never => $abort(\"stop\")\n" +
            $"func f<{slots}>({parameters}) -> {result}\n" +
            string.Concat(Enumerable.Range(0, pairs).Select(k => $"    s{k} is owner\n")) +
            (form == "result" ? string.Concat(all.Select(k => $"    q{k} is owner\n")) : string.Empty) +
            $"    return stop()\nfunc use(o: Option<i64>, q: (Option<i64>, i32))\n    let r: {expected} = f({arguments})\n()";

        string[] Ordered(string[] parts) => form == "backward" ? parts : [.. parts.Reverse()];
    }

    // One Type conformed to Qv through n refinements Pk<Vk.(HasItem).Item> (each Vk's Item inferred `i32`) with one unqualified clause.
    private static string HeldClauseOverReferences(int n)
        => "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\n" +
            string.Concat(Enumerable.Range(1, n).Select(static k => $"contract P{k}<T>: Qv<T>\nstruct V{k}\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n")) +
            "struct R\n" + string.Concat(Enumerable.Range(1, n).Select(static k => $"    Self is P{k}<V{k}.(HasItem).Item>\n")) + "    associate X is bool\n()";

    // The program above with R's Y of K inferred from `y`'s declared result `Self.(Qv<i32>).X`, a direct P0<i32> the reference it names.
    private static string HeldClauseReadByItsTypesBatch(int n)
        => "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\n" +
            "contract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract P0<T>: Qv<T>\n" +
            string.Concat(Enumerable.Range(1, n).Select(static k => $"contract P{k}<T>: Qv<T>\nstruct V{k}\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n")) +
            "struct R\n    Self is P0<i32>\n" + string.Concat(Enumerable.Range(1, n).Select(static k => $"    Self is P{k}<V{k}.(HasItem).Item>\n")) +
            "    Self is K\n    associate X is bool\n    public func y(self: ref/Self) -> Self.(Qv<i32>).X => $abort(\"unused\")\n()";

    // S<A1..An> conformed to It through J1<A1> .. Jn<An>, each binding X to its own Ak (the cross-reference entries' scaling row).
    private static string CrossReferences(int n)
        => "contract It<T>\n    associate X\n" + string.Concat(Enumerable.Range(1, n).Select(static k => $"contract J{k}<T>: It<T>\n")) +
            "struct S<" + string.Join(", ", Enumerable.Range(1, n).Select(static k => $"A{k}")) + ">\n" +
            string.Concat(Enumerable.Range(1, n).Select(static k => $"    Self is J{k}<A{k}>\n    associate It<A{k}>.X is A{k}\n")) + "()";

    private static string NestedArgument(string form, int depth)
    {
        var argument = form == "tl" ? "c@move" : "1";
        var element = "(ref{q}/i32) -> i32"; // tl: the first run's Type at the literal's position.
        for (var i = 0; i < depth; i++)
        {
            argument = form switch
            {
                "id" => $"identity({argument})",
                "ov" => $"pick({argument})",
                "tl" => $"({argument}, q)",
                _ => $"identity(if c => {argument} else => 2)",
            };
            element = $"({element}, ref{{q}}/i32)";
        }

        return form == "tl"
            ? $"func run(q: ref/i32, t: {element}) -> i32 => 0\nfunc run<T>(q: ref/i32, t: T) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n" +
                $"    var a: i32 = 1\n    let r = a@ref\n    let c = func [r] (x: ref{{q}}/i32) -> i32 => 0\n    return run(q, {argument})\n()"
            : "func identity<T>(v: T) -> T => v@move\nfunc take(value: i64) -> i32 => 0\nfunc pick(v: i32) -> i32 => v\nfunc pick(v: i64) -> i64 => v\n" +
                $"func k(c: bool) -> i32\n    return take({argument})\n()";
    }

    private static string OwnPathChain(string form, int depth)
    {
        if (form == "ic")
        {
            return "open struct C0\n    public init() => ()\n" + string.Concat(Enumerable.Range(1, depth).Select(static i => $"open struct C{i}: C{i - 1}\n")) + "()";
        }

        var argument = "1";
        for (var i = 0; i < depth; i++)
        {
            argument = form switch
            {
                "vc" => $"g({argument})",
                "fi" => $"run(pick, {argument})",
                _ => $"tag(E.A({argument}))",
            };
        }

        var head = form switch
        {
            "vc" => "func k(g: (i32) -> i32) -> i32\n",
            "fi" => "func pick(v: i32) -> i32 => v\nfunc pick(v: i64) -> i64 => v\nfunc run(f: (i32) -> i32, v: i32) -> i32 => f(v)\nfunc k() -> i32\n",
            _ => "enum E\n    A(i32)\nfunc tag(e: E) -> i32 => 0\nfunc k() -> i32\n",
        };
        return $"{head}    return {argument}\n()";
    }

    private static long[] ColdBytes(string workload, int[] calls)
    {
        var compilations = new Compilation[calls.Length];
        var bytes = AllocationMeasurement.MeasureSeries(calls.Length, i =>
        {
            var c = compilations[i] = CompilationTestHelper.Parse(CallWorkload(workload, calls[i]));
            return () => c.Bind();
        });
        Assert.All(compilations, static c => Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c)));
        return bytes;
    }

    private static Compilation Bound(string source)
    {
        var c = CompilationTestHelper.Parse(source);
        c.Binding.MeasureCallInference = true;
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        return c;
    }

    private static long Work(Compilation c)
    {
        var metrics = c.Binding.InferenceMetrics;
        return metrics.Mappings + metrics.Comparisons + metrics.CandidateChecks;
    }

    // `count` slots T0.. of a function, a constructor's structure or a method: the method's own slot is the last, T(count - 1), after
    // its container's T0..T(count - 2) in its call slots, fixed by the receiver; `unbound` leaves the last slot without a parameter.
    private static string Wide(int count, string form, bool unbound = false)
    {
        var slots = string.Join(", ", Enumerable.Range(0, count).Select(i => $"T{i}"));
        var parameters = string.Join(", ", Enumerable.Range(0, count - (unbound ? 1 : 0)).Select(i => $"p{i}: T{i}"));
        var values = string.Join(", ", Enumerable.Repeat("n", count - (unbound ? 1 : 0)));
        if (form == "method")
        {
            var outer = string.Join(", ", Enumerable.Range(0, count - 1).Select(i => $"T{i}"));
            var closed = string.Join(", ", Enumerable.Repeat("i32", count - 1));
            return $"struct Wide<{outer}>\n    public var n: i32 = 0\n    public func wide<T{count - 1}>(self: ref/Self, {parameters}) => ()\n" +
                $"func call(w: ref/Wide<{closed}>, n: i32)\n    w.wide({values})\n";
        }

        var constructor = form == "constructor";
        return (constructor ? $"struct Wide<{slots}>\n    public init({parameters}) => ()\n" : $"func wide<{slots}>({parameters}) => ()\n") +
            "let n: i32 = 42\n" + (constructor ? "let result = Wide.init" : "wide") + $"({values})";
    }

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests
    {
        // The cold rows: from 32 to 512 calls a first Bind's inference work grows by one amount per call (272 lies halfway, so the two steps compare),
        // and its allocation is linear as CallableRegionScalingTest's V16 rows define it: three sizes, each double the one before, within factor 3. That
        // passes a mixed term, an added 4n^2 bytes on all five workloads, so a second series spans the plan's 32 to 512: its sizes each quadruple, so
        // linear gives 4, and factor 6 keeps V16's headroom. An added bn^2 bytes then fails one series or the other from about b = 2.1 on `parts`, 2.7 on
        // `waiting`, 2.9 on `calls`, 4.5 on `joins` and 5.1 on `references`, by arithmetic on dev's bytes; a term below its workload's limit passes both.
        [Theory]
        [InlineData("calls")]
        [InlineData("waiting")]
        [InlineData("joins")]
        [InlineData("references")]
        [InlineData("parts")]
        public void AColdBindOfCallsIsLinear(string workload)
        {
            long[] work = [.. new[] { 32, 272, 512 }.Select(calls => Work(Bound(CallWorkload(workload, calls))))];
            Assert.True(work[0] < work[1], $"work {string.Join(", ", work)}");
            Assert.Equal(work[2] - work[1], work[1] - work[0]);
            var doubling = ColdBytes(workload, [128, 256, 512]);
            Assert.True(doubling[0] < doubling[1] && MirBorrowsTest.Grows(doubling, 3), $"bytes {string.Join(", ", doubling)}");
            var span = ColdBytes(workload, [32, 128, 512]);
            Assert.True(span[0] < span[1] && MirBorrowsTest.Grows(span, 6), $"bytes {string.Join(", ", span)}");
        }
    }
}
