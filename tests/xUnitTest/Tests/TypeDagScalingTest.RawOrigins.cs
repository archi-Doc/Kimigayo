// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>PLAN G307's Binding part (DECISIONS BU-58): the raw-Origin views A5 and MirValidator read and the Binding walks over a
/// written Type decide each distinct part once per call. Each row's DAG is 40 deep, so a walk that re-visits shared parts meets 2^40
/// paths, a hang the runner's timeout reports, while the DAG walk takes milliseconds; the rows build their Types through TyCtxt.</summary>
public partial class TypeDagScalingTest
{
    // G416 R1: a recursion that branches behind a collection has 2^(depth/2) paths to the fit's bound, and the fit (Binding.Borrows) enters each
    // part once per query. At Binding's bound 32 these two-child rows also finish without that guard, so they pin the fit's answer on a branching
    // recursion, not its cost; the guard's gain shows from three children on (review 3: 19.7 s to 1.1 s), which no row times.
    [Theory]
    [InlineData("Array<Tree during s>")]
    [InlineData("Option<obj/(Tree during s)>")]
    public void AFitEntersEachPartOfABranchingRecursionOnce(string child)
    {
        var c = MinimalEmissionTest.Analyze(
            $"struct Tree {{s}}\n    public var tag: ref/u8 during s\n    public var left: {child}\n    public var right: {child}\n" +
            "func f(dst: uniq/(Tree during q), v: ref/i64 during q) => ()\npublic func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal("store 0: own {0 Content, 1 Content}, reached {}", RetentionTest.Declared(c, "f"));
    }

    // StatesUnstated (MirValidator's Local row) over T_{k+1} = (T_k, T_k), T_0 = `raw/i32 during static`, and U_{k+1} = (T_k, U_k), U_0 a
    // layer stating Unstated: each raw-Origin part is entered once, so its seen keys are exactly the distinct parts below the root.
    [Fact]
    public void StatesUnstatedEntersEachRawPartOnce()
    {
        var types = MirBuildTest.Compile("public func main() => ()\n").Types;
        var t = new BoundType[41];
        var u = new BoundType[41];
        t[0] = types.Pointer(BoundType.I32, BoundOrigin.Static);
        u[0] = types.Pointer(BoundType.I32, BoundOrigin.Unstated);
        for (var k = 0; k < 40; k++)
        {
            t[k + 1] = types.Tuple([t[k], t[k]]);
            u[k + 1] = types.Tuple([t[k], u[k]]);
        }

        var seen = new HashSet<BoundType>(ReferenceEqualityComparer.Instance);
        Assert.False(TyCtxt.StatesUnstated(t[40], seen));
        Assert.True(seen.SetEquals(t[..40]));
        Assert.True(TyCtxt.StatesUnstated(u[40], seen));
        Assert.True(seen.SetEquals(t[..40].Concat(u[..40])));
    }

    // PLAN G492-a (ii): MirTypes.Agree, the validator's Type agreement, over T_{k+1} = (T_k, T_k) and U_{k+1} = (U_k, U_k), whose leaves
    // differ only in their Origin (a `let` local's opened Type against its value's): each distinct pair is decided once per call, and a
    // warm call allocates nothing (the pair set keeps its capacity). CarrierOf over T_40, which carries no Unstated, visits each distinct
    // part once.
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void TypeAgreementAndCarrierWalksAreLinearInDistinctParts()
    {
        var c = MirBuildTest.Compile("public func main() => ()\n");
        var types = c.Types;
        var t = types.Pointer(BoundType.I32, BoundOrigin.Static);
        var u = types.Pointer(BoundType.I32, BoundOrigin.Unstated);
        var w = types.Tuple([BoundType.I32, BoundType.Boolean]);
        for (var k = 0; k < 40; k++)
        {
            (t, u, w) = (types.Tuple([t, t]), types.Tuple([u, u]), types.Tuple([w, w]));
        }

        Assert.True(Kimi.Compiler.Mir.MirTypes.Agree(types, t, u));
        Assert.False(Kimi.Compiler.Mir.MirTypes.Agree(types, t, w));
        Assert.Equal(0, AllocationMeasurement.Measure(() => Kimi.Compiler.Mir.MirTypes.Agree(types, t, u)));
        Assert.Null(c.Binding.CarrierOf(t, BoundOrigin.Unstated, c.Kotonoha.RootKoto));
    }

    // WithoutRawOrigins, AdtDef's view of an instance's kept parts, over D<T_40> with `struct D<T> { x: T }`: the kept Field is T_40
    // itself and AdtDef's is its erased twin E_{k+1} = (E_k, E_k), E_0 = `raw/i32`.
    [Fact]
    public void AnInstancesKeptPartIsErasedOncePerPart()
    {
        var c = MirBuildTest.Compile("struct D<T>\n    public var x: T\npublic func main() => ()\n");
        var types = c.Types;
        var t = types.Pointer(BoundType.I32, BoundOrigin.Static);
        var e = types.Pointer(BoundType.I32);
        for (var k = 0; k < 40; k++)
        {
            t = types.Tuple([t, t]);
            e = types.Tuple([e, e]);
        }

        var symbol = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(static x => x.Name == "D").SymbolOf()!;
        var d = types.Intern(BoundTypeKind.Constructed, symbol, SemanticsKind.Owner, [t]);
        Assert.Same(t, types.StoredParts(d, out _)[0]);
        Assert.Same(e, AdtDef.FieldType(c.Types, d, 0));
        Assert.Same(e, c.Binding.WithoutRawOrigins(t));
    }

    // A closed projection writes a Tuple DAG of 2^n positions from O(n) text (ProjectionChain): Bind (TypeAccessCovers,
    // CollectRequirementEdges, WithUnstatedOrigins), the kept part and WrittenAt down the written DAG are linear in n, and the leaf steps
    // by its declared layer. The raw leaves reach Binding's raw-Origin walks (AccumulateRequirements, SubstituteStoredOrigins,
    // WithoutUnstated, HoldsHolder), each distinct part once per call too (PLAN G309).
    [Theory]
    [InlineData("i32", 40, "")]
    [InlineData("raw/i32 during static", 40, "Static")]
    [InlineData("raw/i32 during s", 40, "Shared")]
    public void AWrittenProjectionDagIsWalkedOncePerPart(string leaf, int size, string step)
    {
        var c = MirBuildTest.Compile(ProjectionChain(leaf, size));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var holder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pv").Parameters[1].Type.TypeOf()!;
        var kept = c.Types.StoredParts(holder, out _)[1]!;
        var path = new int[size];
        for (var k = 0; k < size; k++)
        {
            var written = TyCtxt.WrittenAt(holder, 1, path.AsSpan(0, k))!;
            Assert.Equal((BoundTypeKind.Tuple, BoundTypeKind.Tuple), (written.Kind, kept.Kind));
            Assert.Same(written.Components[0], written.Components[1]);
            Assert.Same(kept.Components[0], kept.Components[1]);
            kept = kept.Components[0];
        }

        Assert.Equal(step, TyCtxt.WrittenAt(holder, 1, path) is null ? string.Empty : c.Types.StoredStep(holder, 1, path, []).ToString());
    }

    // The same DAG as the argument of a declaration that stores its parameter nowhere, Marker<T> (SPEC 15.3.5; PLAN G1466): the
    // requirement walk meets it Unstored at sign 0, one state (StoragePosition.Unstored), so each distinct part once. Marker is Copy by its
    // own `Self is Copy` (SPEC 8), so rd's `let v = h.x` copies.
    [Fact]
    public void AnUnstoredProjectionDagIsWalkedOncePerPart()
    {
        var source = "struct Marker<T>\n    Self is Copy\n    let count: i32\n" + ProjectionChain("raw/i32 during s", 40)
            .Replace("\n    internal var x: ", "\n    internal var x: Marker<", StringComparison.Ordinal)
            .Replace(">.Item\nfunc pv", ">.Item>\nfunc pv", StringComparison.Ordinal);
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var holder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pv").Parameters[1].Type.TypeOf()!;
        var kept = c.Types.StoredParts(holder, out _)[1]!;
        Assert.Equal((BoundTypeKind.Constructed, BoundTypeKind.Tuple), (kept.Kind, kept.Components[0].Kind));
    }

    // The same DAG over an annotated-only pair argument's leaf, `Holder<ref/i32 during s> during s` (SPEC 8.1.1, 8.1.2; G1466b): Holder
    // stores its original only as `p/T during a`, so each edge into the leaf meets the argument's outer Origin at OuterPosition
    // (Unstored) and its target at Position (Stored), walking its own layer once (RequirementLayer), so each distinct part once. No
    // written Origin layer stands over the DAG: there RetainInnerOutlives takes 2^n (PLAN G309-R). Holder is Copy by its own
    // `Self is Copy`, so rd's `let v = h.x` copies.
    [Fact]
    public void APairArgumentBelowAProjectionDagIsWalkedOncePerPart()
    {
        var source = "struct Holder<p/T> {a}\n    p is ref\n    Self is Copy\n    let item: p/T during a\n" +
            ProjectionChain("Holder<ref/i32 during s> during s", 40);
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var slot = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(static x => x.Name == "Holder").SymbolOf()!.Schema!.GenericSlots[0];
        Assert.Equal((StoragePosition.Stored, StoragePosition.Unstored), (slot.Position, slot.OuterPosition));
    }

    // ReplaceHolder (SPEC 5.7, Reading a Field): a read through a dereference rebuilds only the parts holding a `during self` layer; the
    // shared raw part beside the layer holds none and is its own image (PLAN G309). The layer's Tuple sits beside a DAG 40 deep: an
    // instance's Field `S<T>.h: (raw/i32 during self, T)` at the end of the chain D_i, or a projection chain beside the layer in H.
    [Theory]
    [InlineData("instance", 40)]
    [InlineData("projection", 40)]
    public void AHolderReadRebuildsOnlyThePartsHoldingTheLayer(string form, int size)
    {
        var c = MirBuildTest.Compile(HolderBeside(form, size));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var read = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "v").NameKoto.TypeOf()!;
        Assert.Equal(BoundTypeKind.Tuple, read.Kind);
        Assert.NotEqual(OriginKind.Holder, read.Components[0].RawOrigin?.Kind);
        var part = read.Components[1];
        for (var k = form == "instance" ? 1 : 0; k < size; k++)
        {
            Assert.Same(part.Components[0], part.Components[1]);
            part = part.Components[0];
        }

        Assert.Equal(OriginKind.Static, part.RawOrigin?.Kind);
    }

    // Z6 Revision 8 (C-462's C1; SPEC 5.7 Authority, 5.2.1 condition 3, the owner's O-507 (B)): FittedExclusive's least fixed point marks
    // one more holder per round on HolderChain (a holder's region takes the mark from its source in the round of its fit), and MayWrite's
    // recursion moves outward only, so a chain of n holders binds in n + 1 rounds over the fits and the region graph's rows and the mark
    // reaches its end: h_n.p fitted into HU's `uniq`-kept layer kept the located Unsupported_Kd at the last put alone (valid, x-fu's form,
    // the whitelist's cost, O-498 Q2 (b)) until raw C A3b, where a raw layer carries no Loan (SPEC 15.6, S2-h13), so the program is
    // accepted (V, FIRST A3b; R4-M147's row). AllocationTests.AColdBindOfAHolderChainIsLinear bounds its allocation.
    [Theory]
    [InlineData(64)]
    [InlineData(256)]
    public void TheFitMarkCrossesAChainOfHoldersOneRoundPerHolder(int n)
    {
        var c = Checked(HolderChain(n));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Empty(Problems(c));
    }

    // BU's projection chain (G307's design): `H {s} { x: Dup<…Dup<L>.Item…>.Item }`, n projections deep, with `associate HasItem.Item is
    // (T, T)`, read by `rd` and passed by value to `pv`; s is a `ref` slot.
    internal static string ProjectionChain(string leaf, int n)
    {
        var type = leaf;
        for (var i = 0; i < n; i++)
        {
            type = $"Dup<{type}>.Item";
        }

        return "contract HasItem\n    associate Item\nstruct Dup<T>\n    Self is HasItem\n    associate HasItem.Item is (T, T)\n" +
            $"struct H {{s}}\n    internal let loan: Loan<ref/i32 during s>\n    internal var x: {type}\n" +
            "func pv(q: ref/i32, hv: H during q) => ()\nfunc rd(q: ref/i32, h: ref/H during q) -> ()\n    let v = h.x\n    return\npublic func main() => ()\n";
    }

    // The forms of AHolderReadRebuildsOnlyThePartsHoldingTheLayer, each read through `ref/`.
    private static string HolderBeside(string form, int n)
    {
        if (form == "projection")
        {
            var type = "raw/i32 during static";
            for (var i = 0; i < n; i++)
            {
                type = $"Dup<{type}>.Item";
            }

            return "contract HasItem\n    associate Item\nstruct Dup<T>\n    Self is HasItem\n    associate HasItem.Item is (T, T)\n" +
                $"struct H\n    internal var x: (raw/i32 during self, {type})\nfunc rd(h: ref/H) -> ()\n    let v = h.x\n    return\npublic func main() => ()\n";
        }

        var text = new System.Text.StringBuilder("struct S<T>\n    public var h: (raw/i32 during self, T)\n");
        for (var i = 1; i < n; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct D{i}<T>\n    public var x: D{i + 1}<(T, T)>\n");
        }

        return text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct D{n}<T>\n    public var x: S<T>\n")
            .Append(System.Globalization.CultureInfo.InvariantCulture, $"func rd(d: ref/D1<raw/i32 during static>) -> ()\n    let v = d{string.Concat(Enumerable.Repeat(".x", n))}.h\n    return\n")
            .Append("public func main() => ()\n").ToString();
    }

    // C-462's chain: n `ref`-kept holders HP, h1 holding r's exclusive address of v and each next one initialized from the one before's
    // p, then a `uniq`-kept HU from h_n.p, its put, and a write while v is live.
    private static string HolderChain(int n)
        => "func inspect<T>(value: ref/T) => ()\nstruct HP {s}\n    public var p: raw/u8 during s\n    var k: ref/i32 during s\n" +
            "    public init(k: ref/i32 during s, q: raw/u8 during s)\n        self.p = q\n        self.k = k\n" +
            "struct HU {s}\n    public var p: raw/u8 during s\n    var k: uniq/i32 during s\n    public init(k: uniq/i32 during s, q: raw/u8 during s)\n" +
            "        self.p = q\n        self.k = k\n    public func put<U>(self: uniq/Self, v: U) => ()\n" +
            "func p()\n    var y = 2\n    var z = 3\n    var m = 4\n    var v: ref/i32 = y@ref\n    var r = v@uniq\n" +
            string.Concat(Enumerable.Range(1, n).Select(static i => $"    var x{i} = 1\n")) + "    var h1 = HP.init(x1@ref, r@follow@raw@raw/u8)\n" +
            string.Concat(Enumerable.Range(2, n - 1).Select(static i => $"    var h{i} = HP.init(x{i}@ref, h{i - 1}.p)\n")) +
            $"    var hu = HU.init(m@uniq, h{n}.p)\n    hu.put(z@ref)\n    z = 5\n    inspect(v)\npublic func main() => ()\n";
}
