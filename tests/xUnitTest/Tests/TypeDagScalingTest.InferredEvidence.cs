// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Backend;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // R7-C2e2 G1001 (C-407 N1; SPEC 8.5.5): the walks of an inferred binding take one step per distinct part past their memos, linear in
    // diamond chains of N whose paths are 2^N as a tree. The requirement writes `P<GN<Item>.(D).Y, GN<Item>.(D).Y>`, 2^N hole positions
    // in each half; S writes each half as a projection over a diamond with a held bottom (LN over `Box<S>.(K).X`, NN over
    // `Box2<S>.(K).X`): the extraction follows the written `P` and pairs each half's diamond below its written projection, the requirement's
    // part its anchor (ExtractAssociatedEvidence); each source's evidence pairs the anchor's diamond with its formed part
    // (InferredEvidence); the two positions' images, distinct diamonds, join (JoinEvidence). Invalid by SPEC 8.6.3's example (the result
    // compatibility normalizes `Box<S>.(K).X` through `T is C`, which rests on `S is C`) and accepted as dev, G629's: the row reads only the
    // work, never the verdict. The relation's walks (RelationVisitWork) relate each distinct pair once (DECISIONS BU-19, fittingParts).
    // O-639 (e) A4-2 (DECISIONS R7-M275; design-a4-2 §2.2): the route reaches no relation walk in that program (its walks came through
    // PathConditions' InstanceFormation and HeldPair's held arm, which A4-2 deletes), so the relation's witness is a result fit through
    // inferred bindings (Inferred: each G(k)'s `D.Y` inferred from its `y`, a diamond of 2^N paths; valid, every leaf i32): 6N + 8 steps.
    [Fact]
    public void AnInferredBindingsWalksTakeEachDistinctPartOnce()
    {
        var (w30, w60, w120) = (Work(30), Work(60), Work(120));
        Assert.True(w30.Evidence < w60.Evidence && w120.Evidence - w60.Evidence <= 2 * (w60.Evidence - w30.Evidence), $"{w30} at 30, {w60} at 60, {w120} at 120");
        Assert.True(w30.Relation < w60.Relation && w120.Relation - w60.Relation <= 2 * (w60.Relation - w30.Relation), $"{w30} at 30, {w60} at 60, {w120} at 120");

        static (int Evidence, long Relation) Work(int n)
        {
            var evidence = MinimalEmissionTest.Analyze(HeldHalves(n) + "public func main() -> ()\n    return\n").Binding.InferredEvidenceWork;
            var c = MinimalEmissionTest.Analyze(Inferred(n));
            Assert.Empty(CompilationTestHelper.BindingErrors(c));
            return (evidence, c.Binding.RelationVisitWork);
        }

        static string Inferred(int n)
            => "contract D\n    associate Y\n    func y(self: ref/Self) -> Self.Y\nstruct P<A, B>\n    var a: A\n    var b: B\n" +
                "struct G0<T>\n    Self is D\n    public func y(self: ref/Self) -> T => $abort(\"y\")\n" +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"struct G{k}<T>\n    Self is D\n    public func y(self: ref/Self) -> P<G{k - 1}<T>.(D).Y, G{k - 1}<T>.(D).Y> => $abort(\"y\")\n")) +
                $"func u(p: G{n}<i32>.(D).Y) -> G{n}<i32>.(D).Y => p@move\npublic func main() => ()\n";

        static string HeldHalves(int n)
            => "contract M\ncontract K\n    associate X\ncontract D\n    associate Y\ncontract C\n    associate Item is M\n" +
                $"    func get(self: ref/Self) -> P<G{n}<Item>.(D).Y, G{n}<Item>.(D).Y>\nstruct R\n    Self is M\nstruct P<A, B>\n    Self is M\n" +
                "struct Box<T>\n    T is C\n    Self is K\n    associate K.X is R\nstruct Box2<T>\n    T is C\n    Self is K\n    associate K.X is R\n" +
                "struct G0<T>\n    Self is D\n    associate D.Y is T\n" + Chain("L", n, "Box") + Chain("N", n, "Box2") +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"struct G{k}<T>\n    Self is D\n    associate D.Y is P<G{k - 1}<T>.(D).Y, G{k - 1}<T>.(D).Y>\n")) +
                $"struct S\n    Self is C\n    public func get(self: ref/Self) -> P<G{n}<L{n}.(D).Y>.(D).Y, G{n}<N{n}.(D).Y>.(D).Y> => $abort(\"x\")\n";

        static string Chain(string name, int n, string box)
            => $"struct {name}0\n    Self is D\n    associate D.Y is P<{box}<S>.(K).X, {box}<S>.(K).X>\n" +
                string.Concat(Enumerable.Range(1, n).Select(k => $"struct {name}{k}\n    Self is D\n    associate D.Y is P<{name}{k - 1}.(D).Y, {name}{k - 1}.(D).Y>\n"));
    }

    // O-639 (e) A4-2 (DECISIONS R7-M275; the head review's C2, VERIFICATION Q20): a written `GN<S.(K).Y>.(DD).Y` forms a diamond of 2^N
    // paths whose every leaf is the rested `S.(K).Y` (S's two candidates, one past the analysis limit: AL x2 as dev, the row reads only
    // the work). Unrested rebuilds each distinct part once (TyCtxt.UnrestedWork), and BindType's PendingOutsideRest walks each once, where
    // either without its memo walks the diamond as a tree (2^N: 177 s at N 30 on the head e0d4ff033).
    [Fact]
    public void ARestedLeafUnderADiamondIsUnrestedOncePerPart()
    {
        var (w30, w60, w120) = (Work(30), Work(60), Work(120));
        Assert.True(w30 < w60 && w120 - w60 <= 2 * (w60 - w30), $"{w30} at 30, {w60} at 60, {w120} at 120");

        static int Work(int n)
            => MinimalEmissionTest.Analyze("contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\nstruct B<A>\n    A is C\n" +
                "    Self is C\n    associate C.X is A.(C).X\ncontract K\n    associate Y\ncontract D1: K\n    Self.(K).Y is " +
                string.Concat(Enumerable.Repeat("B<", 34)) + "L" + new string('>', 34) + ".(C).X\ncontract D2: K\n    Self.(K).Y is i32\n" +
                "struct S\n    Self is D1\n    Self is D2\ncontract DD\n    associate Y\nstruct Q<U, V>\n    var u: U\n    var v: V\n" +
                "struct G0<T>\n    Self is DD\n    associate DD.Y is T\n" +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"struct G{k}<T>\n    Self is DD\n    associate DD.Y is Q<G{k - 1}<T>.(DD).Y, G{k - 1}<T>.(DD).Y>\n")) +
                $"func h(p: G{n}<S.(K).Y>.(DD).Y) -> ()\n    let z: G{n}<S.(K).Y>.(DD).Y = p@move\n    return\npublic func main() => ()\n").Types.UnrestedWork;
    }

    // SPEC 8.2.3, IMPL A.4 (DECISIONS R7-M659): a body's Type at its instance is a diamond of 2^N paths whose every leaf is `U.(C).It` with U a
    // Type whose Item passes the height limit, so no part of it settles: each distinct part is settled once in a query (TyCtxt.Settled), where
    // without the query's memo the walk is a tree (N 16 did not end in 12 s).
    [Fact]
    public void AnUnsettledLeafUnderADiamondIsSettledOncePerPart()
    {
        var (w30, w60, w120) = (CompilerThread.Run(30, Work), CompilerThread.Run(60, Work), CompilerThread.Run(120, Work));
        Assert.True(w30 < w60 && w120 - w60 <= 2 * (w60 - w30), $"{w30} at 30, {w60} at 60, {w120} at 120");

        static int Work(int n)
        {
            var c = MirBuildTest.Compile(TypeHeightLimitTest.Doubling(12) + "contract DD\n    associate Y\nstruct Q<U, V>\nstruct G0<T>\n    Self is DD\n    associate DD.Y is T\n" +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"struct G{k}<T>\n    Self is DD\n    associate DD.Y is Q<G{k - 1}<T>.(DD).Y, G{k - 1}<T>.(DD).Y>\n")) +
                "contract C\n    associate It\nstruct H<T>\n    Self is C\n    associate C.It is D12<T>.Item\nstruct K<T>\n    public init() => ()\n" +
                $"func u<U>()\n    U is C\n    let k = K<G{n}<U.(C).It>.(DD).Y>.init()\nfunc f() => u<H<(D12<i32>.Item, i32)>>()\n()");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            var program = c.BuildMir();
            _ = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
            Assert.Contains(program.Records(MirRecordClass.Collection).ToArray(), static x => x.Code == DiagnosticCode.TypeHeightLimit_Kd);
            return c.Types.SettledWork;
        }
    }

    // SPEC 3.3.1, 8.10: a diamond of 2^N paths of Function Types, each with a per-call Origin of its own: each distinct one is settled once
    // (TyCtxt.Settled), where the walk is a tree if a part that keeps a per-call Origin has no memo.
    [Fact]
    public void ADiamondOfSignaturesIsSettledOncePerPart()
    {
        var (w30, w60, w120) = (Work(30), Work(60), Work(120));
        Assert.True(w30 < w60 && w120 - w60 <= 2 * (w60 - w30), $"{w30} at 30, {w60} at 60, {w120} at 120");

        static int Work(int n)
        {
            var c = MinimalEmissionTest.Analyze("func f(x: (ref/i32, i32, i32) -> ()) => ()\n()");
            var type = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
            var (input, result) = (type.Components[0].Components[0], type.Components[1]);
            for (var i = 0; i < n; i++)
            {
                type = c.Types.Rebuild(type, [c.Types.Tuple([input, type, type]), result], null, []);
            }

            Assert.True(c.Types.Settled(type).HoldsPerCall);
            return c.Types.SettledWork;
        }
    }

    // R7-C2e2 e2-5b 3a (design-e25b-p0.md R3.1.1's cyclic row; DECISIONS BU-64): a diamond of depth N over c1-g's cycle, `C.Item` the
    // diamond's top and its bottom `S.(C).Y`, whose image reaches `S.(C).Item` again (the guard's hit, ContractTypes' normalizingAssociated):
    // every level's formation contains the hit, so each keeps its call's query and is formed once per call: dev's order, which BU-64's
    // open limit N2 bounds (the guard path runs one nested query per normalized level, O(sum of subtree sizes)), a doubling ratio
    // w(2n) <= 4.5 w(n), where a memo that kept none would walk the diamond as a tree (2^N; CC-50 C1's rejected form). The batch twin
    // reads the same parts through a hole Z the result binds. Both keep dev's records (cyc2's shape); the row reads only the work.
    [Fact]
    public void AContractTypeOverACycleFormsEachLevelOncePerCall()
    {
        foreach (var hole in new[] { false, true })
        {
            var (w30, w60, w120) = (Work(30, hole), Work(60, hole), Work(120, hole));
            Assert.True(w30 < w60 && w60 <= 4.5 * w30 && w120 <= 4.5 * w60, $"hole {hole}: {w30} at 30, {w60} at 60, {w120} at 120");
        }

        static int Work(int n, bool hole)
            => MinimalEmissionTest.Analyze(Cycle(n, hole) + "public func main() -> ()\n    return\n").Binding.ContractPartWork;

        static string Cycle(int n, bool hole)
            => "contract M\ncontract D\n    associate Y\ncontract C\n    associate Item is M\n    associate Y is M\n" + (hole ? "    associate Z\n" : string.Empty) +
                $"    func get(self: ref/Self) -> Pair<Self.Item, Self.{(hole ? "Z" : "Y")}>\nstruct Pair<A, B>\n    Self is M\n" +
                "struct L0\n    Self is D\n    associate D.Y is S.(C).Y\n" +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"struct L{k}\n    Self is D\n    associate D.Y is Pair<L{k - 1}.(D).Y, L{k - 1}.(D).Y>\n")) +
                $"struct S\n    Self is C\n    associate C.Item is Pair<L{n}.(D).Y, i32>\n    associate C.Y is Pair<S.(C).Item, i32>\n" +
                "    public func get(self: ref/Self) -> Pair<S.(C).Item, S.(C).Y> => $abort(\"x\")\n";
    }

    // R7-C2e2 e2-5b 3b3a-2 (CC-77 P1, CC-78; PLAN G1497; SPEC 8.5.5, 8.6.3): a ladder whose requirement reads each rung's inferred X (valid:
    // every X is R, and R is M). Each binding's evidence answer reads no obligation, so it is kept for every evidence and formed once
    // (linear), where none kept walks the ladder as a tree (2^n).
    [Fact]
    public void ARequirementLadderFormsEachInferredEvidenceOnce()
    {
        var (w4, w6, w8) = (Work(4), Work(6), Work(8));
        Assert.True(w4 < w6 && w8 - w6 <= 2 * (w6 - w4), $"{w4} at 4, {w6} at 6, {w8} at 8");

        static int Work(int n)
        {
            var c = MinimalEmissionTest.Analyze(Verification.AssociatedInferenceWorkloads.RequirementLadder(n, "R"));
            Assert.Empty(CompilationTestHelper.BindingErrors(c));
            return c.Binding.InferredEvidenceWork;
        }
    }

    // The same ladder over `Box<G>.(K).X` (valid: Box's `T is C` holds at G): each answer opens (G, C) fresh, so it is kept for its
    // evidence alone and each binding is formed once per evidence, 3n + 1 evidences (n^2), where none kept is 2^n.
    [Fact]
    public void AGenericConstrainedLadderFormsEachInferredEvidenceOncePerEvidence()
    {
        var (w4, w6, w8) = (Work(4), Work(6), Work(8));
        Assert.True(w4 < w6 && w8 - w6 <= 2 * (w6 - w4), $"{w4} at 4, {w6} at 6, {w8} at 8");

        static int Work(int n)
        {
            var c = MinimalEmissionTest.Analyze("contract C\nstruct G\n    Self is C\ncontract K\n    associate X\nstruct Box<T>\n    T is C\n    Self is K\n" +
                "    associate K.X is R\n" + Verification.AssociatedInferenceWorkloads.RequirementLadder(n, "Box<G>.(K).X"));
            Assert.Empty(CompilationTestHelper.BindingErrors(c));
            return c.Binding.InferredEvidenceWork;
        }
    }

    // PLAN G3780 (SPEC 8.5.5: valid; IMPL A.4): whether a source of D's X gives it a Type (GivesType), which the selection in S asks, is read
    // through `[A]`, N projections that double A: a diamond of 2^N paths, none of which answers, since each ends at a premise's projection,
    // which only the image reads, or at another value.
    [Theory]
    [InlineData("X", "[Option<Self.X>]", "[T.(Q).Y]", 32)]
    [InlineData("X\n    associate Z", "([Self.Z], Self.X)", "([bool], i32)", 20)]
    public void AWrittenSourceOverADiamondIsReadOncePerPart(string values, string required, string written, int depth)
    {
        var (first, second, third) = (Work(depth / 4), Work(depth / 2), Work(depth));
        Assert.True(first < second && third - second <= 2 * (second - first), $"{first}, {second}, {third} at {depth}");

        int Work(int n)
            => CompilationTestHelper.BindSuccess("contract Q\n    associate Y\nstruct Db<T>\n    Self is Q\n    associate Q.Y is (T, T)\n" +
                $"contract CC\n    associate {values}\n    func a(self: ref/Self) -> {Doubled(required, n)}\n" +
                $"struct Wr<T>\n    T is Q\n    Self is Q\n    associate Q.Y is {Doubled(written, n)}\n" +
                "struct D<T>\n    T is Q\n    T.(Q).Y is Option<i32>\n    Self is CC\n    public func a(self: ref/Self) -> Wr<T>.(Q).Y => $abort(\"a\")\n" +
                "struct Ns\n    Self is Q\n    associate Q.Y is Option<i32>\ncontract E\n    func e(self: ref/Self) -> i32\nstruct S\n    Self is E\n" +
                "    public func e(self: ref/Self) -> D<Ns>.(CC).X => $abort(\"e\")\n()").Binding.InferredEvidenceWork;

        static string Doubled(string type, int n) => type.Replace("[", string.Concat(Enumerable.Repeat("Db<", n))).Replace("]", string.Concat(Enumerable.Repeat(">.(Q).Y", n)));
    }

    // A class, so a collection, of its own, which runs beside the others (LongestCollectionsFirst).
    public sealed class PremiseChainTests
    {
        // PLAN G3546, G3780 (SPEC 8.5.5, 8.3.2: valid; IMPL A.4): in a chain of values as long as the program, each reading the next one under a
        // premise, no value's evidence is formed inside another's (Binding.HasImage). Formed so, each shape passes the compile stack at this length.
        [Theory]
        [InlineData("chain")]
        [InlineData("turns")]
        [InlineData("ring")]
        [InlineData("specified")]
        [InlineData("specified-arguments")]
        public void ALongChainOfPremisesEntersNoEvidenceInAnother(string shape)
            => Assert.Empty(CompilationTestHelper.BindingErrors(MinimalEmissionTest.Analyze(shape switch
            {
                "chain" => Verification.AssociatedInferenceWorkloads.ValueAndPremiseChain(30_000),
                "turns" => Verification.AssociatedInferenceWorkloads.ValueAndPremiseChainInTurns(30_000),
                "ring" => Verification.AssociatedInferenceWorkloads.ValueAndPremiseChainAboveRing(30_000),
                "specified" => Verification.AssociatedInferenceWorkloads.SpecifiedValueChain(30_000),
                "specified-arguments" => Verification.AssociatedInferenceWorkloads.SpecifiedValueChainInArguments(30_000),
                _ => throw new ArgumentOutOfRangeException(nameof(shape)),
            })));
    }
}
