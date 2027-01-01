// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>PLAN G307's Binding part (DECISIONS BU-58): the views A5 and MirValidator read and the Binding walks over a
/// written Type decide each distinct part once per call. Each row's DAG is 40 deep, so a walk that re-visits shared parts meets 2^40
/// paths, a hang the runner's timeout reports, while the DAG walk takes milliseconds; the rows build their Types through TyCtxt.</summary>
public partial class TypeDagScalingTest
{
    // G416 R1: a recursion that branches behind a collection has 2^(depth/2) paths to the fit's bound, and the fit (Binding.Borrows) enters each
    // part once per query. At Binding's bound 32 these two-child rows also finish without that guard, so they pin the fit's answer on a branching
    // recursion, not its cost; the guard's gain shows from three children on (review 3: 19.7 s to 1.1 s), which no row times.
    [Theory]
    [InlineData("Array<Tree{s}>")]
    [InlineData("Option<obj/Tree{s}>")]
    public void AFitEntersEachPartOfABranchingRecursionOnce(string child)
    {
        var c = MinimalEmissionTest.Analyze(
            $"struct Tree {{origin s}}\n    public var tag: ref{{s}}/u8\n    public var left: {child}\n    public var right: {child}\n" +
            "func f {origin q} (dst: uniq/Tree{q}, v: ref{q}/i64) => ()\npublic func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal("store 0: own {0 Content, 1 Content}, reached {}", RetentionTest.Declared(c, "f"));
    }

    // PLAN G492-a (ii): MirTypes.Agree, the validator's Type agreement, over T_{k+1} = (T_k, T_k) and U_{k+1} = (U_k, U_k), whose leaves
    // differ only in their Origin (a `let` local's opened Type against its value's): each distinct pair is decided once per call, and a
    // warm call allocates nothing (the pair set keeps its capacity). CarrierOf over T_40, which carries no Unbound Origin, visits each distinct
    // part once.
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void TypeAgreementAndCarrierWalksAreLinearInDistinctParts()
    {
        var c = MirBuildTest.Compile("public func main() => ()\n");
        var types = c.Types;
        var t = types.Reference(SemanticsKind.Ref, BoundType.I32, BoundOrigin.Static);
        var u = types.Reference(SemanticsKind.Ref, BoundType.I32);
        var w = types.Tuple([BoundType.I32, BoundType.Boolean]);
        for (var k = 0; k < 40; k++)
        {
            (t, u, w) = (types.Tuple([t, t]), types.Tuple([u, u]), types.Tuple([w, w]));
        }

        Assert.True(Kimi.Compiler.Mir.MirTypes.Agree(types, t, u));
        Assert.False(Kimi.Compiler.Mir.MirTypes.Agree(types, t, w));
        Assert.Equal(0, AllocationMeasurement.Measure(() => Kimi.Compiler.Mir.MirTypes.Agree(types, t, u)));
        Assert.Null(c.Binding.CarrierOf(t, new BoundOrigin(OriginKind.Unbound), c.Kotonoha.RootKoto));
    }

    // A closed projection writes a Tuple DAG of 2^n positions from O(n) text (ProjectionChain): Bind (TypeAccessCovers,
    // CollectSlotEdges) and the stored part are linear in n
    // (PLAN G309).
    [Theory]
    [InlineData("i32", 40)]
    [InlineData("raw/i32", 40)]
    public void AWrittenProjectionDagIsWalkedOncePerPart(string leaf, int size)
    {
        var c = MirBuildTest.Compile(ProjectionChain(leaf, size));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var holder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pv").Parameters[1].Type.TypeOf()!;
        var kept = AdtDef.FieldType(c.Types, holder, 1)!;
        for (var k = 0; k < size; k++)
        {
            Assert.Equal(BoundTypeKind.Tuple, kept.Kind);
            Assert.Same(kept.Components[0], kept.Components[1]);
            kept = kept.Components[0];
        }

        Assert.Equal(leaf, Binding.DiagnosticTypeName(kept));
    }

    // The same DAG as the argument of a declaration that stores its parameter nowhere, Marker<T> (SPEC 15.3.5; PLAN G1466): the
    // requirement walk meets it Unstored at sign 0, one state (StoragePosition.Unstored), so each distinct part once. Marker is Copy by its
    // own `Self is Copy` (SPEC 8), so rd's `let v = h.x` copies.
    [Fact]
    public void AnUnstoredProjectionDagIsWalkedOncePerPart()
    {
        var source = "struct Marker<T>\n    Self is Copy\n    let count: i32\n" + ProjectionChain("raw/i32", 40)
            .Replace("\n    internal var x: ", "\n    internal var x: Marker<", StringComparison.Ordinal)
            .Replace(">.Item\nfunc pv", ">.Item>\nfunc pv", StringComparison.Ordinal);
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var holder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pv").Parameters[1].Type.TypeOf()!;
        var kept = AdtDef.FieldType(c.Types, holder, 1)!;
        Assert.Equal((BoundTypeKind.Constructed, BoundTypeKind.Tuple), (kept.Kind, kept.Components[0].Kind));
    }

    // The same DAG as the argument of a formation row, `One<T>{s}` over a held Function Type (SPEC 15.2.3, 15.6.1; DECISIONS
    // R7-M561): the owned image is a fold of the one stored walk, which meets each distinct part once, and per-call Origins form no row.
    // The row was formed and failed before, which did not end, so the check has a deadline.
    [Fact]
    public async Task AFormationRowsProjectionDagIsWalkedOncePerPart()
    {
        var source = "struct One<T> {origin a}\n    Self is Copy\n    public let item: ref{a}/T\n" + ProjectionChain("(ref/i32) -> i32", 40)
            .Replace("\n    internal var x: ", "\n    internal var x: Option<One<", StringComparison.Ordinal)
            .Replace(">.Item\nfunc pv", ">.Item>{s}>\nfunc pv", StringComparison.Ordinal);
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MinimalEmissionTest.Analyze(source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var c = await run;
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // The same DAG over an annotated-only pair argument's leaf, `Holder<ref{s}/i32>{s}` (SPEC 8.1.1, 8.1.2; G1466b): Holder
    // stores its original only as `p{a}/T`, so each edge into the leaf meets the argument's outer Origin at OuterPosition
    // (Unstored) and its target at Position (Stored), walking its own layer once (SlotLayer), so each distinct part once. No
    // written Origin layer stands over the DAG: there RetainInnerOutlives takes 2^n (PLAN G309-R). Holder is Copy by its own
    // `Self is Copy`, so rd's `let v = h.x` copies.
    [Fact]
    public void APairArgumentBelowAProjectionDagIsWalkedOncePerPart()
    {
        var source = "struct Holder<p/T> {origin a}\n    p is ref\n    Self is Copy\n    let item: p{a}/T\n" +
            ProjectionChain("Holder<ref{s}/i32>{s}", 40);
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var slot = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(static x => x.Name == "Holder").SymbolOf()!.Schema!.GenericSlots[0];
        Assert.Equal((StoragePosition.Stored, StoragePosition.Unstored), (slot.Position, slot.OuterPosition));
    }

    // BU's projection chain (G307's design): `H {origin s} { x: Dup<…Dup<L>.Item…>.Item }`, n projections deep, with `associate
    // HasItem.Item is (T, T)`, read by `rd` and passed by value to `pv`; s is a `ref` slot.
    internal static string ProjectionChain(string leaf, int n)
    {
        var type = leaf;
        for (var i = 0; i < n; i++)
        {
            type = $"Dup<{type}>.Item";
        }

        return "contract HasItem\n    associate Item\nstruct Dup<T>\n    Self is HasItem\n    associate HasItem.Item is (T, T)\n" +
            $"struct H {{origin s}}\n    internal let loan: Loan<ref{{s}}/i32>\n    internal var x: {type}\n" +
            "func pv(q: ref/i32, hv: H{q}) => ()\nfunc rd(q: ref/i32, h: ref{q}/H) -> ()\n    let v = h.x\n    return\npublic func main() => ()\n";
    }
}
