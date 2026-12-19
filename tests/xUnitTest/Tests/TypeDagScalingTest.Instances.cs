// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Backend;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>PLAN G243's O1 to O3 (DECISIONS BU-55): R4's V16 chain on instances, <c>D_i&lt;T&gt; { x: D_{i+1}&lt;(T, T)&gt; }</c>, has
/// 2n distinct instance Types whose last Type argument is a Tuple tree of 2^(n-1) leaves. Each row's chain is 40 long, so a walk that
/// re-visits shared parts meets 2^40 paths; Binding and every call's retention (TyCtxt.Retains, which A5 requests) stay linear in the
/// distinct parts. The MIR builder is not run: its own walks over these shapes are open (PLAN).</summary>
public partial class TypeDagScalingTest
{
    // The chain through Tuples, fixed arrays and enum payloads, and with raw leaves: the declarations' inline layouts (their summaries,
    // DECISIONS BU-65, and CompleteProjections); a member path to the last instance and a generic callee at it (CheckTypeConstraints, ProveTypeLengths, the
    // callee's atom walk); a comparison of the Tuple tree (ComparisonProof), a Copy requirement on it (DependentType), a called closure
    // capturing it (LacksImage). With Origin-carrying leaves (`ref`, PLAN G309) the calls' Contract rewrites (ContractType), the
    // candidates' and results' Origin tests (the Origin summary), the published result and a Closure with two captures, one of which names
    // the result's Origin; and a `match` and a `for` decomposition reached through a reference, whose `let` bindings each own the region of
    // the layer the reach adds (PLAN G922), carried by a Closure.
    [Theory]
    [InlineData("tuple", 40)]
    [InlineData("array", 40)]
    [InlineData("enum", 40)]
    [InlineData("raw", 40)]
    [InlineData("ref", 40)]
    public void InstanceChainWalksAreLinearInDistinctParts(string form, int size)
    {
        var c = MirBuildTest.Compile(InstanceChain(form, size));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var calls = new List<string>();
        foreach (var node in KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>())
        {
            if (node.CallOf() is { Kind: not CalleeKind.Value, Target.LibraryDeclaration: null } call)
            {
                var definition = node.Parent;
                while (definition is not FunctionKoto)
                {
                    definition = definition!.Parent;
                }

                var function = (FunctionKoto)definition;
                Assert.NotNull(c.Types.Retains(call.Target, c.Types.SubstOf(call), function.SymbolOf(), []));
                calls.Add($"{function.Name} {call.Target.Name}");
            }
        }

        Assert.Equal(form == "enum" ? "g f" : "g f, k h, copies cp", string.Join(", ", calls));
    }

    // DECISIONS R7-M153: n generic functions, each declared in the previous one's body and called there, so level k's instance holds k
    // columns (its own, then its chain's, TyCtxt.Chain): the collector admits one item per level, each without a record, with O(n²)
    // columns in all (Compose's and HolderInstance's suffixes).
    [Theory]
    [InlineData(8)]
    [InlineData(64)]
    public void NestedGenericChainsAreQuadraticInTheirColumns(int size)
    {
        var text = new System.Text.StringBuilder();
        for (var i = 1; i <= size; i++)
        {
            var indent = new string(' ', 4 * (i - 1));
            text.Append($"{indent}func level{i}<T{i}>(x{i}: T{i}) -> T{i}\n{indent}    T{i} is Copy\n");
        }

        text.Append(new string(' ', 4 * size)).Append($"return x{size}\n");
        for (var i = size - 1; i >= 1; i--)
        {
            text.Append(new string(' ', 4 * i)).Append($"return level{i + 1}(x{i})\n");
        }

        var c = MirBuildTest.Compile(text + "require level1(1) == 1 else => $abort(\"chain\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var levels = set.Items.ToArray().Select(static x => x.Key.Body.Def.Decl?.Name).Where(static x => x?.StartsWith("level", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(size, levels.Length);
        Assert.Equal(size, levels.Distinct().Count());
    }

    // PLAN G922 U2 (DECISIONS R8-M56 as amended): the `ref` chain's last instance read into a `let` local, whose opening merges each
    // Tuple level met on its two paths (MarkMerged, each distinct part walked once), and a `match` of its copy whose bindings at the
    // leftmost and rightmost leaf a nested signature names: each name reads its own path region of v, one path of 39 steps over the
    // Pattern's 39 positions (never the DAG's paths), two atoms with no premise in inner's body (SPEC 15.6.5; A5 judges the relation,
    // which the catalog rows check on small programs: this row runs no MIR).
    [Theory]
    [InlineData(40)]
    public void AMergedLeafNamedInANestedSignatureReadsItsPathRegion(int size)
    {
        var c = MirBuildTest.Compile(MergedLeaves(size, "(x: ref/i32 during l) -> ref/i32 during r => x"));
        Assert.Empty(c.Binding.Issues);
        var inner = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "inner");
        var (l, r) = (HirTables.TypeOf(inner.Parameters[0].Type)?.Origin, HirTables.TypeOf(inner.ReturnType!)?.Origin);
        Assert.True(l is { Kind: OriginKind.Inference, Binder: VariableKoto } && r is { Kind: OriginKind.Inference } && l != r && l.Binder == r.Binder, $"{l} {r}");
    }

    // PLAN G922 U2: a warm rebind of the chain whose nested signature names both leaves' path regions allocates nothing: the path trie
    // is cleared in place per pass (ResetLocalRegions) and keeps its capacity, and a path is walked with no buffer.
    [Theory]
    [InlineData(40)]
    [Trait("Purpose", "Allocation")]
    public void AWarmPassOverMergedLeafPathsAllocatesNothing(int size)
    {
        var c = MirBuildTest.Compile(MergedLeaves(size, "(x: ref/i32 during l, y: ref/i32 during r) -> i32 => 0"));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
        Assert.Empty(c.Binding.Issues);
    }

    // DECISIONS BU-113: a generic callee's declared input is the chain over its own Type parameter, `fg<T>(d: uniq/D1<T>, …)`, so the
    // retention walks pair every instantiated part of D1<i32> with its declared part of D1<T>, a Tuple DAG of 2^39 leaves on each side;
    // each (part, declared part) pair is walked once, and the contract finishes.
    [Theory]
    [InlineData("tuple", 40)]
    [InlineData("raw", 40)]
    public void ADeclaredDagIsPairedOncePerPart(string form, int size)
    {
        var root = form == "raw" ? "raw/i32" : "i32";
        var c = MirBuildTest.Compile(InstanceChain(form, size) + $"func fg<T>(d: uniq/D1<T>, p: raw/i32) => ()\nfunc gg(d: uniq/D1<{root}>) => fg(d, null)\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var gg = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "gg");
        var call = KotoTree.Walk(gg).OfType<InvocationKoto>().Single().CallOf()!;
        Assert.NotNull(c.Types.Retains(call.Target, c.Types.SubstOf(call), gg.SymbolOf(), []));
    }

    // PLAN G935 (blocker 1; DECISIONS Q20 B1): Writes' walk (WriteWalk, its reach set by WriteReach) over a handed writer's parameter,
    // a diamond chain `N_i { a: N_(i+1), b: N_(i+1) }` of 2^30 paths within StorageBound, past an exclusive layer (reach Exclusive) and
    // past an owning handle (reach Own, FreshBelow); the kept Type T (abstract in both functions, so y's Loan may reach its storage and
    // Filled asks whether `set` writes T) lies nowhere in it, so the walk reads every part, each (part, reach) once at its shallowest depth
    // (retentionReaches). Without the memo the row does not finish (a probe with Enters' test disabled ran past 150 s).
    [Theory]
    [InlineData("uniq/N0", 30)]
    [InlineData("uniq/(rc/N0)", 30)]
    public void AHandedWritersParameterIsWalkedOncePerPartAndReach(string slot, int size)
    {
        var chain = string.Concat(Enumerable.Range(0, size).Select(static i => $"struct N{i}\n    public var a: N{i + 1}\n    public var b: N{i + 1}\n"));
        var c = MirBuildTest.Compile(chain + $"struct N{size}\n    public var v: i32\npublic func main() => ()\n" +
            $"func fw<T, E>(x: uniq/T, y: E, ku: ref/i32 during u, set: ({slot} during u, E) -> ()) -> ()\n    return\n" +
            $"func gw<T>(x: uniq/T, y: uniq/i32 during o, ku: ref/i32 during u, set: ({slot} during u, uniq/i32 during o) -> ()) => fw<T, uniq/i32 during o>(x, y, ku, set@move)\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var gw = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "gw");
        var call = KotoTree.Walk(gw).OfType<InvocationKoto>().Single().CallOf()!;
        Assert.NotNull(c.Types.Retains(call.Target, c.Types.SubstOf(call), gw.SymbolOf(), []));
    }

    // D-933 (DECISIONS Q20 B1): the raw-source walk of a struct's stored parts (Binding.StoredLayers) over a diamond chain `N_i { a:
    // N_(i+1), b: N_(i+1) }` of 2^30 paths within StorageBound, whose leaf holds a raw Field, reached past the input's exclusive layer:
    // each part once per position (retentionStored), so the contract finishes. Without the memo the walk reads every path.
    [Fact]
    public void AStoredDagIsWalkedOncePerPartForItsRawSources()
    {
        const int Size = 30;
        var chain = string.Concat(Enumerable.Range(0, Size).Select(static i => $"struct N{i}\n    public var a: N{i + 1}\n    public var b: N{i + 1}\n"));
        var c = MirBuildTest.Compile(chain + $"struct N{Size}\n    public var q: raw/u8\npublic func main() => ()\n" +
            "func keepN(s: raw/u8, v: uniq/N0) => ()\nfunc gn(v: uniq/N0) => keepN(null, v)\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var gn = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "gn");
        var call = KotoTree.Walk(gn).OfType<InvocationKoto>().Single().CallOf()!;
        Assert.NotNull(c.Types.Retains(call.Target, c.Types.SubstOf(call), gn.SymbolOf(), []));
    }

    // SPEC 8.2: a projection chain over a Type parameter, `Dup<…Dup<T>.Item…>.Item`, normalizes to a Tuple DAG of T in a generic body: each
    // level's specification is rewritten in a nested query (ContractType's guard), each distinct part once (DECISIONS BU-64). `rd` reads
    // `h.x` through `ref/` as a Copy (`T is Copy`): a bare non-Copy read is SPEC 3.5's error, and a borrowed referent offers no Take (15.1.5).
    [Fact]
    public void AnAbstractProjectionDagIsNormalizedOncePerPart()
    {
        var type = "T";
        for (var i = 0; i < 40; i++)
        {
            type = $"Dup<{type}>.Item";
        }

        var c = MirBuildTest.Compile("contract HasItem\n    associate Item\nstruct Dup<T>\n    Self is HasItem\n    associate HasItem.Item is (T, T)\n" +
            $"struct H<T>\n    internal var x: {type}\nfunc rd<T>(h: ref/H<T>) -> ()\n    T is Copy\n    let v = h.x\n    return\nfunc pass<T>(h: H<T>) -> H<T> => h@move\n" +
            "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var read = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "v").NameKoto.TypeOf()!;
        for (var k = 0; k < 40; k++)
        {
            Assert.Same(read.Components[0], read.Components[1]);
            read = read.Components[0];
        }

        Assert.Equal(BoundTypeKind.Parameter, read.Kind);
    }

    // SPEC 8.4: a Contract's requirement over a projection chain of its Type parameter, conformed by `struct X<U>` with `Self is Get<U>`,
    // reaches the shared parts through the conformance path. ContractType's outer entry substitutes its scope's reference and requirement
    // in one frame each, which every nested query of its tower continues (DECISIONS BU-64), so the substitution core rewrites each
    // distinct part once per frame: SubstitutedPartWork grows by the same count a level (G309-R C2b).
    [Fact]
    public void AConformanceOverAProjectionDagFinishes()
    {
        var work = new[] { 10, 20, 40 }.Select(Work).ToArray();
        var text = string.Join(' ', work);
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(work[0] < work[1] && work[2] - work[1] <= 2.3 * (work[1] - work[0]), text);

        static int Work(int n)
        {
            var (required, written) = ("T", "U");
            for (var i = 0; i < n; i++)
            {
                (required, written) = ($"Dup<{required}>.Item", $"Dup<{written}>.Item");
            }

            var c = MirBuildTest.Compile("contract HasItem\n    associate Item\nstruct Dup<T>\n    Self is HasItem\n    associate HasItem.Item is (T, T)\n" +
                $"contract Get<T>\n    func get(self: ref/Self, x: ref/{required}) -> ()\nstruct X<U>\n    Self is Get<U>\n    var n: i32\n" +
                $"    public func get(self: ref/Self, x: ref/{written}) -> () => ()\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.SubstitutedPartWork;
        }
    }

    // SPEC 8.6.1 (PLAN G2535; Binding.StorageInstance): the declared chain `Pn.(K<..P1.(K<ref/i32 during b>).Item..>).Item` at
    // `Pi := Gr<Xi-1>`, whose i-th projection is the Tuple tree Xi of 2^i leaves, each naming the caller's Origin where the reference names
    // b: each projection is read at its Self's conformance once, its inner one first, so the parts substituted grow by the same count a
    // level and the parts normalized by the size of each level's value; a chain without an Origin, which asks no conformance, the same.
    [Theory]
    [InlineData("ref/i32 during b")]
    [InlineData("i32")]
    public void AnInstanceOfAProjectionChainFinishes(string element)
    {
        var work = new[] { 8, 16, 32 }.Select(Work).ToArray();
        var text = string.Join(' ', work);
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(work[2].Substituted - work[1].Substituted <= 2.3 * (work[1].Substituted - work[0].Substituted), text);
        Assert.True(work[2].Normalized <= 4.6 * work[1].Normalized, text);

        (int Substituted, int Normalized) Work(int n)
        {
            var (written, premises) = (element, string.Empty);
            for (var i = 1; i <= n; i++)
            {
                premises += $"    P{i} is K<{written}>\n";
                written = $"P{i}.(K<{written}>).Item";
            }

            var c = MirBuildTest.Compile("contract K<T>\n    associate Item\nstruct Gr<T>\n    Self is K<T>\n    associate Item is (T, T)\n" +
                $"func f<{string.Join(", ", Enumerable.Range(1, n).Select(static i => $"P{i}"))}>(v: {element}, x: {written})\n{premises}    return ()\nfunc g(v: {element}, w: Gr<i32>) => ()\n");
            var functions = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().ToDictionary(static x => x.Name!);
            var declared = functions["f"].Parameters[1].Type.TypeOf()!;
            var (value, gr) = (functions["g"].Parameters[0].Type.TypeOf()!, functions["g"].Parameters[1].Type.TypeOf()!);
            var arguments = new BoundType?[n];
            for (var i = 0; i < n; i++)
            {
                arguments[i] = c.Types.Rebuild(gr, [value], null, []);
                value = c.Types.Tuple([value, value]);
            }

            var (substituted, normalized) = (c.Binding.SubstitutedPartWork, c.Binding.ContractPartWork);
            Assert.Same(value, c.Types.Apply(declared, c.Types.Synthesized(functions["f"].SymbolOf()!, null, arguments, [])).Type);
            return (c.Binding.SubstitutedPartWork - substituted, c.Binding.ContractPartWork - normalized);
        }
    }

    // PLAN G309's bu90 N1 (G309-R F-7, design r3.1-5): a nested variance query on a DAG of Closure Types whose signatures share parts.
    // Q's Field Closure `k` is the shared Closure Type K; n Field Closures of P each return `q.k`, so each signature names K; two Field
    // Closures of R each return every one of them (the two outer Closures), and one Field Closure of T returns each of those (nested once
    // more). Label V, 0 records: a Field Closure is a definition nested in its structure, so its signature names the structure's Origin
    // parameter (SPEC 6.1.3); a Closure without captures is Copy (3.2.1), so `q.k` reads a copy, and the result comes from the body once
    // the parameters are fixed (7.7.1); a declared Type's and a Closure Type's variance come from their storage and from their occurrences
    // in the call signature (15.3.5), so no Origin relation is required. With no local declaration and no call, and no Closure Type with
    // Origin arguments (no Closure is nested in an anonymous function), OccurrenceVariance runs only under the held slots' asks
    // (HeldSlotOccurrence), each a fresh query, nested where a signature names another Field Closure's Type: OccurrenceWork must grow by
    // the same count a sharer (G309-R C2d).
    [Fact]
    public void AClosureTypeSharedByNestedClosureSignaturesIsWalkedLinearly()
    {
        var work = new[] { 10, 20, 40 }.Select(Work).ToArray();
        var text = string.Join(' ', work);
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(work[0] < work[1] && work[2] - work[1] <= 2.3 * (work[1] - work[0]), text);

        static int Work(int n)
        {
            var sharers = string.Join(", ", Enumerable.Range(0, n).Select(static i => $"p.s{i}"));
            var c = MirBuildTest.Compile("struct Q {a}\n    public var k = func [] (y: ref/i32 during a) -> isize => 4\n    public init() => ()\nstruct P {a}\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    public var s{i} = func [] (q: Q during a) => q.k\n")) +
                $"    public init() => ()\nstruct R {{a}}\n    public var o0 = func [] (p: P during a) => ({sharers})\n" +
                $"    public var o1 = func [] (p: P during a) => ({sharers})\n    public init() => ()\nstruct T {{a}}\n" +
                "    public var t0 = func [] (r: R during a) => r.o0\n    public var t1 = func [] (r: R during a) => r.o1\n    public init() => ()\n" +
                "public func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete && c.Binding.Issues.Count == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.OccurrenceWork;
        }
    }

    // PLAN G310 (DECISIONS BU-65): the chain closed by Dn storing D1<T> puts every declaration on one inline cycle, each reported once;
    // each declaration's walk visits its own written storage and the summaries it reads, and the component settles in a bounded number
    // of rounds, so 40 declarations whose instances hold 2^39-leaf Tuple trees stay linear.
    [Theory]
    [InlineData("tuple", 40)]
    [InlineData("array", 40)]
    public void AnInlineCycleThroughAChainIsLinearInDistinctParts(string form, int size)
    {
        var argument = form == "array" ? "([2 of T], [2 of T])" : "(T, T)";
        var text = new System.Text.StringBuilder();
        for (var i = 1; i < size; i++)
        {
            text.Append($"struct D{i}<T>\n    public var x: D{i + 1}<{argument}>\n");
        }

        text.Append($"struct D{size}<T>\n    public var x: T\n    public var back: D1<T>\npublic func main() => ()\n");
        var c = MirBuildTest.Compile(text.ToString());
        var diagnosed = c.Binding.Issues.Where(static x => x.Code == Kimi.DiagnosticCode.InvalidInlineLayout_Kd).Select(static x => ((DeclarationContainerKoto)x.Node).Name);
        Assert.Equal(Enumerable.Range(1, size).Select(static i => $"D{i}").Order(StringComparer.Ordinal), diagnosed.Order(StringComparer.Ordinal));
    }

    // SPEC 15.3.5 Fixed points, 8.6.3, 15.2.3 (DECISIONS R7-M233): the Owned summary graph reads each binding as its node, visited at its
    // first read, so a chain of n bindings, each storing the next one's projection under PH (A_i binds Q<PH<A_{i+1}<Y>>>, A_n Q<i32>), is
    // walked once per node in one solve. V, no record: S<Y>'s p is H<PH<...>> down to H<i32> and Y is Owned, so the capture converts.
    [Fact]
    public void AnOwnedBindingChainIsWalkedLinearly()
    {
        var w = new[] { 40, 80, 160 }.Select(static n => Walks(n)).ToArray();
        Assert.True(w[0] > 0 && w[2] - w[1] <= (2 * (w[1] - w[0])) + 64, string.Join(' ', w));

        static int Walks(int n)
        {
            var text = new System.Text.StringBuilder("contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n" +
                "    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\n");
            for (var i = 1; i <= n; i++)
            {
                text.Append($"struct A{i}<Y>\n    Self is Has2\n    associate Has2.Out is {(i < n ? $"Q<PH<A{i + 1}<Y>>>" : "Q<i32>")}\n    let y: Y\n");
            }

            text.Append("struct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n");
            var c = CompilationTestHelper.ParseSuccess(text.Append("public func main() -> ()\n    return\n").ToString());
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.SummaryWalks;
        }
    }

    // SPEC 15.3.5 Fixed points, 8.6.3, 15.2.3 (DECISIONS R7-M233): a fan of bindings each reading the one below (X_k<Z> binds
    // X_{k-1}<Z>.(C).T, X2 binds D<Z>), all read by R, is walked once per node in one solve, never a round per cross edge. V, no record:
    // every a_k is D<W>, whose v is W.(C).T, i32 (SPEC 8.6.3), so R is Owned and the capture converts.
    [Fact]
    public void AnOwnedBindingFanIsWalkedLinearly()
    {
        var w = new[] { 40, 80, 160 }.Select(static n => Walks(n)).ToArray();
        Assert.True(w[0] > 0 && w[2] - w[1] <= (2 * (w[1] - w[0])) + 64, string.Join(' ', w));

        static int Walks(int n)
        {
            var text = new System.Text.StringBuilder("contract C\n    associate T\nstruct W\n    Self is C\n    associate C.T is i32\nstruct D<Z>\n    Z is C\n    let v: Z.(C).T\n" +
                "struct X2<Z>\n    Z is C\n    Self is C\n    associate C.T is D<Z>\n");
            for (var k = 3; k <= n; k++)
            {
                text.Append($"struct X{k}<Z>\n    Z is C\n    Self is C\n    associate C.T is X{k - 1}<Z>.(C).T\n");
            }

            text.Append("struct R\n");
            for (var k = 2; k <= n; k++)
            {
                text.Append($"    let a{k}: X{k}<W>.(C).T\n");
            }

            text.Append("func inspect(a: R) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n");
            var c = CompilationTestHelper.ParseSuccess(text.Append("public func main() -> ()\n    return\n").ToString());
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.SummaryWalks;
        }
    }

    // DECISIONS BU-12 (R7-T1, C-406's C2): the storage verdict (Binding.PrepareTypeStorage, the one storage query) decides each distinct Type of a
    // storage once per pass, so an inline Box and a fixed array nested N deep cost linear in N: Prepared within the height bound (64),
    // Limit past it, and the pass's memo gives the same verdict again; a walk that stalls fails at the deadline, never hangs.
    [Theory]
    [InlineData(30, "Prepared")]
    [InlineData(60, "Prepared")]
    [InlineData(120, "Limit")]
    public async Task AStorageVerdictIsLinearInItsNesting(int depth, string expected)
    {
        var boxes = string.Concat(Enumerable.Repeat("Box<", depth)) + "i32" + new string('>', depth);
        var arrays = string.Concat(Enumerable.Repeat("[1 of ", depth)) + "i32" + new string(']', depth);
        var source = $"struct Box<T>\n    public var value: T\nfunc f(b: {boxes}, a: {arrays}) -> ()\n    return\npublic func main() => ()\n";
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(
            () =>
            {
                var c = MirBuildTest.Compile(source);
                var types = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters
                    .Select(static x => x.Type.TypeOf()!).ToArray();
                return types.Select(c.Binding.PrepareTypeStorage).Concat(types.Select(c.Binding.PrepareTypeStorage)).ToArray();
            },
            cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        Assert.Equal(Enumerable.Repeat(expected, 4), (await run).Select(static x => x.ToString()));
    }

    // The `ref` chain with `merged`: its last instance read into `let v`, a `match` of its copy binding the leftmost leaf `l` and the
    // rightmost `r`, and a nested function `inner` of the signature given, which names them.
    private static string MergedLeaves(int size, string signature)
    {
        var (left, right) = ("let l", "let r");
        for (var i = 0; i < size - 2; i++)
        {
            (left, right) = ($"({left}, _)", $"(_, {right})");
        }

        return InstanceChain("ref", size) + $"func merged(d: ref/D1<ref/i32 during a>) -> ()\n    let v = d{string.Concat(Enumerable.Repeat(".x", size))}\n" +
            $"    match v@copy\n        ({left}, {right})\n            func inner{signature}\n            return\n    return\n";
    }

    // D1 to Dn (structs, or enums whose Case A holds the part), each storing the next at its Type argument doubled (a Tuple, or a Tuple of
    // two fixed arrays), the last storing the argument; D1 at i32, at `raw/i32` for `raw`, or at `ref/i32 during a` for `ref`, whose
    // Closure with two captures also takes a second chain `during b`. A struct chain's functions read the path to Dn's argument.
    private static string InstanceChain(string form, int n)
    {
        var argument = form == "array" ? "([2 of T], [2 of T])" : "(T, T)";
        var text = new System.Text.StringBuilder();
        for (var i = 1; i <= n; i++)
        {
            var part = i < n ? $"D{i + 1}<{argument}>" : "T";
            text.Append(form == "enum" ? $"enum D{i}<T>\n    A({part})\n    B\n" : $"struct D{i}<T>\n    public var x: {part}\n");
        }

        var root = form switch { "raw" => "D1<raw/i32>", "ref" => "D1<ref/i32 during a>", _ => "D1<i32>" };
        text.Append($"func f(d: uniq/{root}, p: raw/i32) => ()\nfunc g(d: uniq/{root}) => f(d, null)\npublic func main() => ()\n");
        if (form == "enum")
        {
            return text.ToString();
        }

        var path = string.Concat(Enumerable.Repeat(".x", n));
        text.Append($"func h<T>(d: uniq/T, p: raw/i32) => ()\nfunc k(d: uniq/{root}) => h(d{path[..^2]}@uniq, null)\n")
            .Append($"func cp<T>(x: T) -> (T, T)\n    T is Copy\n    return (x, x)\nfunc copies(d: ref/{root}) -> ()\n    let p = cp(d{path})\n    return\n")
            .Append($"func captures(d: ref/{root}) -> ()\n    let v = d{path}\n    let f = func [v] () => v\n    let w = f()\n    return\n");
        return form switch
        {
            "tuple" => text.Append($"func equal(a: ref/{root}, b: ref/{root}) -> bool => a{path} == b{path}\n").ToString(),
            "ref" => text.Append($"func both(d: ref/{root}, e: ref/D1<ref/i32 during b>) -> ()\n    let v = d{path}\n    let u = e{path}\n")
                .Append("    let f = func [v, u] () => v\n    let w = f()\n    return\n")
                .Append($"func patterns(d: ref/{root}) -> ()\n    match d{path}\n        (let a, let b)\n            let f = func [a, b] () => a\n")
                .Append($"            let w = f()\n            return\n    return\nfunc loops(d: ref/Array<({root}, {root})>) -> ()\n    for (u, v) in d\n")
                .Append($"        let g = func [u, v] () => u{path}\n        let z = g()\n    return\n").ToString(),
            _ => text.ToString(),
        };
    }

    public partial class AllocationTests
    {
        // O-639 (e) S1-R (DECISIONS R7-M255; SPEC 15.6.4, 8.2.3): the callables `b.get()`'s premises hand get's body (HandedSignatures) under k
        // user Contracts `A{i}<Rhs>` whose Output P makes Self: get's walk reaches `T.(A{i}<T>).Output` through each requirement
        // signature, each identical to T in get's view, so it walks T once and hands each signature once. At k = 2 and 4, the cold call's
        // allocation, and the identity work it adds (IdentityMateWork + ClosureIndexWork) with the Types it interns, each at most 3 times
        // its k = 2 value: after S1-R 47,128 and 82,224 bytes, work 7 and 11, Types 26 and 52. Before, the walk walked every chain of
        // distinct Outputs (5 at k = 2, 65 at k = 4), each with its premise request: 295,128 and 28,645,624 bytes, work 89 and 16,063,
        // Types 242 and 22,804.
        [Fact]
        public void AHandedWalkReachesIdenticalTypesOnce()
        {
            int[] sizes = [2, 4];
            var (work, types) = (new long[sizes.Length], new long[sizes.Length]);
            var retentions = new CallRetention?[sizes.Length];
            var bytes = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                var c = MirBuildTest.Compile(HandedIdentities(sizes[i]));
                Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
                var g = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "g");
                var call = KotoTree.Walk(g).OfType<InvocationKoto>().Single().CallOf()!;
                return () =>
                {
                    var (before, interned) = (c.Binding.IdentityMateWork + c.Binding.ClosureIndexWork, c.Types.TypeCount);
                    retentions[i] = c.Types.Retains(call.Target, c.Types.SubstOf(call), g.SymbolOf(), []);
                    (work[i], types[i]) = (c.Binding.IdentityMateWork + c.Binding.ClosureIndexWork - before, c.Types.TypeCount - interned);
                };
            });
            var measured = $"bytes {string.Join(", ", bytes)}; work {string.Join(", ", work)}; Types {string.Join(", ", types)} at k = 2, 4";
            TestContext.Current.TestOutputHelper?.WriteLine(measured);
            Assert.All(retentions, static x => Assert.NotNull(x));
            Assert.True(bytes[1] <= 3 * bytes[0] && work[1] + types[1] <= 3 * (work[0] + types[0]), measured);
        }

        // k Contracts A{i}<Rhs>, each with an Output and one requirement, P refining Copy, Owned and every A{i}<Self> with its Output
        // Self (valid: SPEC 8.3.2, 8.4.3), and s1-retb's Box and g.
        private static string HandedIdentities(int k)
            => string.Concat(Enumerable.Range(0, k).Select(static i => $"contract A{i}<Rhs>\n    associate Output\n    func op{i}(self: ref/Self, right: ref/Rhs) -> Self.Output\n")) +
                $"contract P: Copy, Owned, {string.Join(", ", Enumerable.Range(0, k).Select(static i => $"A{i}<Self>"))}\n" +
                string.Concat(Enumerable.Range(0, k).Select(static i => $"    Self.(A{i}<Self>).Output is Self\n")) +
                "struct Box<T>\n    T is P\n    public let value: T\n    public init(value: T)\n        self.value = value\n" +
                "    public func get(self: ref/Self) -> T\n        return self.value\nfunc g<U>(b: Box<U>) -> U\n    U is P\n    return b.get()\npublic func main() => ()\n";
    }
}
