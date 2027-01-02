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
    // A leaf of AChainOfAdaptersFormsEachBindingOnce whose Type a premise gives, by its source's argument (PLAN G4461).
    private const string MutualLeaf = "contract Src\n    associate Item\nstruct Pack<A, B>\n    Self is Src\n    associate Src.Item is A\n" +
        "struct Of<T is Src>\n    Self is Two\n    associate Two.A is T.(Src).Item\n    associate Two.B is T.(Src).Item\n    let t: T\n";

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

    // SPEC 15.6.4 (PLAN G3471; Q-1672): a call's contract reads the Types that it takes with their places apart (Binding.PlacesApart), alone (`g`) or through a Contract (`f`). `Two` names its part
    // twice and stores none of it, so level 28 has 2^28 places: past TyCtxt.FlowBound the call is one limit, and nothing further is read of the Type (read once per path, a row ends at the time limit).
    // The construction `Z.init(a28@ref)` is past it too since Q-1982 (DECISIONS Q197): the Type around a callee is numbered by name as every other (`inner`).
    // No position stands at `static`, at an Origin that a call of a callable chooses, or in a callable's signature, and these calls keep no Loan, so they are accepted.
    [Theory(Timeout = 120000)]
    [InlineData("one", "g(a28@ref)", true)]
    [InlineData("one", "f(Z.init(a28@ref)@ref, a28@ref)", true, "; Unsupported_Kd Z.init(a28@ref)")]
    [InlineData("still", "g(a28@ref)", false)]
    [InlineData("still", "f(Z.init(a28@ref)@ref, a28@ref)", false)]
    [InlineData("callee", "g(a28@ref)", false)]
    [InlineData("callee", "f(Z.init(a28@ref)@ref, a28@ref)", false)]
    [InlineData("named", "g(a28@ref)", false)]
    [InlineData("named", "f(Z.init(a28@ref)@ref, a28@ref)", false)]
    public async Task ATypeWithManyPlacesIsReadOncePerPart(string leaf, string call, bool past, string inner = "")
    {
        var records = await Task.Run(
            () => MirBorrowsTest.Records(
                "contract Kk<F>\nstruct Two<X, Y>\n    public init() => ()\nstruct Z<X>\n    Self is Kk<X>\n    public init(x: ref/X) => ()\nfunc two<X>(x: ref/X) -> Two<X, X> => Two<X, X>.init()\n" +
                "func f<T is Kk<X>, X>(t: ref/T, x: ref/X)\n    return\nfunc g<X>(x: ref/X)\n    return\n" +
                "func go {origin a} (one: ref{a}/i32, still: Option<ref{static}/i32>, callee: Option<ref{static}/((ref/i32) -> ref/i32)>, named: Option<() -> ref{a}/i32>)\n" +
                $"    let a0 = two({leaf}@ref)\n{string.Concat(Enumerable.Range(1, 28).Select(static i => $"    let a{i} = two(a{i - 1}@ref)\n"))}    {call}\npublic func main() => ()\n"),
            TestContext.Current.CancellationToken);
        Assert.Equal(past ? string.Concat(Enumerable.Range(10, 19).Select(static i => $"Unsupported_Kd two(a{i - 1}@ref); ")) + $"Unsupported_Kd {call}{inner}" : string.Empty, records);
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
            text.Append($"{indent}func level{i}<T{i} is Copy>(x{i}: T{i}) -> T{i}\n");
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
    [InlineData("uniq{u}/N0", 30)]
    [InlineData("uniq{u}/(rc/N0)", 30)]
    public void AHandedWritersParameterIsWalkedOncePerPartAndReach(string slot, int size)
    {
        var chain = string.Concat(Enumerable.Range(0, size).Select(static i => $"struct N{i}\n    public var a: N{i + 1}\n    public var b: N{i + 1}\n"));
        var c = MirBuildTest.Compile(chain + $"struct N{size}\n    public var v: i32\npublic func main() => ()\n" +
            $"func fw<T, E> {{origin u}} (x: uniq/T, y: E, ku: ref{{u}}/i32, set: ({slot}, E) -> ()) -> ()\n    return\n" +
            $"func gw<T> {{origin o, origin u}} (x: uniq/T, y: uniq{{o}}/i32, ku: ref{{u}}/i32, set: ({slot}, uniq{{o}}/i32) -> ()) => fw<T, uniq{{o}}/i32>(x, y, ku, set@move)\n");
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
            $"struct H<T>\n    internal var x: {type}\nfunc rd<T is Copy>(h: ref/H<T>) -> ()\n    let v = h.x\n    return\nfunc pass<T>(h: H<T>) -> H<T> => h@move\n" +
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

    // SPEC 8.2.3, 8.5.1 (PLAN G4422): a chain of n adapters, each of whose two bindings names both of its source's: 2n + 2 bindings on 2^n paths. Each is formed once for the outermost
    // reading of a parameter's Type (contractParts' base), and for the completion of a Field's (completedParts, continued through the bindings on the way), which an operand's
    // capability asks for; and where a specification writes the chain over a leaf that is not decided while it is formed, so that each binding on the way rests on a pending projection (there
    // the proofs of `X is Two`, one at each level over all below it, each form X anew: n^2 of them, of n parts). The chain of 64 is checked too; the sizes rise by steps, so that a walk of
    // the paths fails at 16 and never meets 64.
    // PLAN G4461: so it is over a leaf that two premises give by each other (`T.(Src).Item` is i32, `U.(Src).Item` is (i32, bool)), each read while the other is formed: that cycle lies within
    // each image of the chain, so the outermost call's base keeps them (premises), and a requirement's evidence does (evidence). No verdict tells an image that a cycle runs through, which its
    // query alone keeps, from the whole one: the two are one Type in the scope (ContractTypes' guardReach). The work has a term in n^2
    // (1.5 n^2 + 32.5 n for the premises, as the parameter's 0.5 n^2 + 25.5 n), a factor of 2.8 at 64.
    [Theory]
    [InlineData("parameter", 2.5, "func f(x: ref/{0}Leaf<i32>{1}.(Two).A) => ()\n")]
    [InlineData("Field", 2.5, "struct Hold<S is Two>\n    let a: S.(Two).A\nfunc need<T is Owned>(x: ref/T) => ()\nfunc f(b: ref/Hold<{0}Leaf<i32>{1}>) => need(b)\n")]
    [InlineData("specification", 8, "struct Deep<S is Two>\n    Self is Two\n    associate Two.A is {0}S{1}.(Two).A\n    associate Two.B is i32\n")]
    [InlineData("premises", 3, MutualLeaf + "func f<T is Pack<i32, U.(Src).Item>, U is Pack<(T.(Src).Item, bool), i32>>(x: ref/{0}Of<U>{1}.(Two).A) => ()\n")]
    [InlineData("evidence", 3, MutualLeaf + "contract Take<X>\n    func take(self: ref/Self, x: ref/X) -> i32\nstruct S<T is Pack<i32, U.(Src).Item>, U is Pack<(T.(Src).Item, bool), i32>>\n    Self is Take<{0}Of<U>{1}.(Two).A>\n    public func take(self: ref/Self, x: ref/{0}Of<U>{1}.(Two).A) -> i32 => 1\n")]
    public void AChainOfAdaptersFormsEachBindingOnce(string form, double growth, string use)
    {
        int[] sizes = [8, 16, 32, 64];
        var work = new long[sizes.Length];
        for (var i = 0; i < sizes.Length; i++)
        {
            work[i] = Work(sizes[i]);
            var text = $"{form}: {string.Join(' ', work)} at {string.Join(' ', sizes)}";
            TestContext.Current.TestOutputHelper?.WriteLine(text);
            Assert.True(i == 0 || (work[i - 1] < work[i] && work[i] <= growth * work[i - 1]), text);
        }

        long Work(int n)
        {
            var c = MirBuildTest.Compile("contract Two\n    associate A\n    associate B\nstruct Leaf<T>\n    Self is Two\n    associate Two.A is T\n    associate Two.B is i32\n    let v: T\n" +
                "struct Twice<S is Two>\n    Self is Two\n    associate Two.A is (S.(Two).A, S.(Two).B)\n    associate Two.B is (S.(Two).B, S.(Two).A)\n    let s: S\n" +
                string.Format(System.Globalization.CultureInfo.InvariantCulture, use, string.Concat(Enumerable.Repeat("Twice<", n)), new string('>', n)) + "public func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            c.Analyze();
            Assert.Empty(c.Problems);
            return c.Binding.ContractPartWork + c.Binding.SubstitutedPartWork;
        }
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

    // SPEC 15.3.5 Fixed points, 8.6.3, 15.2.3 (DECISIONS R7-M233): the component summary graph reads each binding as its node, visited at its
    // first read, so a chain of n bindings, each storing the next one's projection under PH (A_i binds Q<PH<A_{i+1}<Y>>>, A_n Q<i32>), is
    // walked once per node in one solve. V, no record: S<Y>'s p is H<PH<...>> down to H<i32> and Y is Owned, so the call is proven.
    [Fact]
    public void AnOwnedBindingChainIsWalkedLinearly()
    {
        var w = new[] { 40, 80, 160 }.Select(static n => Walks(n, "Owned")).ToArray();
        Assert.True(w[0] > 0 && w[2] - w[1] <= (2 * (w[1] - w[0])) + 64, string.Join(' ', w));
        Assert.Equal(w, new[] { 40, 80, 160 }.Select(static n => Walks(n, "Transferable"))); // SPEC 15.2.4: the same nodes, once each.

        static int Walks(int n, string intrinsic)
        {
            var text = new System.Text.StringBuilder("contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n" +
                "    associate K.B is H<X>\nstruct PH<T is Has2>\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\n");
            for (var i = 1; i <= n; i++)
            {
                text.Append($"struct A{i}<Y>\n    Self is Has2\n    associate Has2.Out is {(i < n ? $"Q<PH<A{i + 1}<Y>>>" : "Q<i32>")}\n    let y: Y\n");
            }

            text.Append($"func need<T is {intrinsic}>(x: T)\n    ()\nstruct S<Y is {intrinsic}>\n    let p: PH<A1<Y>>\nfunc inspect<Y is {intrinsic}>(a: S<Y>)\n    need(a@move)\n");
            var c = CompilationTestHelper.ParseSuccess(text.Append("public func main() -> ()\n    return\n").ToString());
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.SummaryWalks;
        }
    }

    // SPEC 15.3.5 Fixed points, 8.6.3, 15.2.3 (DECISIONS R7-M233): a fan of bindings each reading the one below (X_k<Z> binds
    // X_{k-1}<Z>.(C).T, X2 binds D<Z>), all read by R, is walked once per node in one solve, never a round per cross edge. V, no record:
    // every a_k is D<W>, whose v is W.(C).T, i32 (SPEC 8.6.3), so R is Owned and the call is proven.
    [Fact]
    public void AnOwnedBindingFanIsWalkedLinearly()
    {
        var w = new[] { 40, 80, 160 }.Select(static n => Walks(n, "Owned")).ToArray();
        Assert.True(w[0] > 0 && w[2] - w[1] <= (2 * (w[1] - w[0])) + 64, string.Join(' ', w));
        Assert.Equal(w, new[] { 40, 80, 160 }.Select(static n => Walks(n, "Transferable"))); // SPEC 15.2.4: the same nodes, once each.

        static int Walks(int n, string intrinsic)
        {
            var text = new System.Text.StringBuilder("contract C\n    associate T\nstruct W\n    Self is C\n    associate C.T is i32\nstruct D<Z is C>\n    let v: Z.(C).T\n" +
                "struct X2<Z is C>\n    Self is C\n    associate C.T is D<Z>\n");
            for (var k = 3; k <= n; k++)
            {
                text.Append($"struct X{k}<Z is C>\n    Self is C\n    associate C.T is X{k - 1}<Z>.(C).T\n");
            }

            text.Append("struct R\n");
            for (var k = 2; k <= n; k++)
            {
                text.Append($"    let a{k}: X{k}<W>.(C).T\n");
            }

            text.Append($"func need<T is {intrinsic}>(x: T)\n    ()\nfunc inspect(a: R) => need(a@move)\n");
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

    // D1 to Dn (structs, or enums whose Case A holds the part), each storing the next at its Type argument doubled (a Tuple, or a Tuple of
    // two fixed arrays), the last storing the argument; D1 at i32, at `raw/i32` for `raw`, or at `ref{a}/i32` for `ref`, whose
    // Closure with two captures also takes a second chain `{b}`. A struct chain's functions read the path to Dn's argument.
    private static string InstanceChain(string form, int n)
    {
        var argument = form == "array" ? "([2 of T], [2 of T])" : "(T, T)";
        var text = new System.Text.StringBuilder();
        for (var i = 1; i <= n; i++)
        {
            var part = i < n ? $"D{i + 1}<{argument}>" : "T";
            text.Append(form == "enum" ? $"enum D{i}<T>\n    A({part})\n    B\n" : $"struct D{i}<T>\n    public var x: {part}\n");
        }

        var root = form switch { "raw" => "D1<raw/i32>", "ref" => "D1<ref/i32>", _ => "D1<i32>" };
        text.Append($"func f(d: uniq/{root}, p: raw/i32) => ()\nfunc g(d: uniq/{root}) => f(d, null)\npublic func main() => ()\n");
        if (form == "enum")
        {
            return text.ToString();
        }

        var path = string.Concat(Enumerable.Repeat(".x", n));
        text.Append($"func h<T>(d: uniq/T, p: raw/i32) => ()\nfunc k(d: uniq/{root}) => h(d{path[..^2]}@uniq, null)\n")
            .Append($"func cp<T is Copy>(x: T) -> (T, T)\n    return (x, x)\nfunc copies(d: ref/{root}) -> ()\n    let p = cp(d{path})\n    return\n")
            .Append($"func captures(d: ref/{root}) -> ()\n    let v = d{path}\n    let f = func [v] () => v\n    let w = f()\n    return\n");
        return form switch
        {
            "tuple" => text.Append($"func equal(a: ref/{root}, b: ref/{root}) -> bool => a{path} == b{path}\n").ToString(),
            "ref" => text.Append($"func both(d: ref/{root}, e: ref/D1<ref/i32>) -> ()\n    let v = d{path}\n    let u = e{path}\n")
                .Append("    let f = func [v, u] () => v\n    let w = f()\n    return\n")
                .Append($"func patterns(d: ref/{root}) -> ()\n    match d{path}\n        (let a, let b)\n            let f = func [a, b] () => a\n")
                .Append($"            let w = f()\n            return\n    return\nfunc loops {{origin a}} (d: ref/Array<(D1<ref{{a}}/i32>, D1<ref{{a}}/i32>)>) -> ()\n    for (u, v) in d\n")
                .Append($"        let g = func [u, v] () => u{path}\n        let z = g()\n    return\n").ToString(),
            _ => text.ToString(),
        };
    }

    public partial class AllocationTests
    {
        // O-639 (e) S1-R (DECISIONS R7-M255; SPEC 15.6.4, 8.2.3): the callables `b.get()`'s premises hand get's body (HandedSignatures) under k
        // user Contracts `A{i}<Rhs>` whose Output P makes Self: get's walk reaches `T.(A{i}<T>).Output` through each requirement
        // signature, each identical to T in get's view, so it walks T once and hands each signature once. At k = 2 and 4, the cold call's
        // allocation, and the identity work it adds (IdentityClassWork + ClosureIndexWork) with the Types it interns, each at most 3 times
        // its k = 2 value: 112,560 and 185,024 bytes, work 25 and 41, Types 24 and 46. Before S1-R the walk walked every chain of distinct
        // Outputs (5 at k = 2, 65 at k = 4), each with its premise request: 28,645,624 bytes at k = 4.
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
                    var (before, interned) = (c.Binding.IdentityClassWork + c.Binding.ClosureIndexWork, c.Types.TypeCount);
                    retentions[i] = c.Types.Retains(call.Target, c.Types.SubstOf(call), g.SymbolOf(), []);
                    (work[i], types[i]) = (c.Binding.IdentityClassWork + c.Binding.ClosureIndexWork - before, c.Types.TypeCount - interned);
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
                "struct Box<T is P>\n    public let value: T\n    public init(value: T)\n        self.value = value\n" +
                "    public func get(self: ref/Self) -> T\n        return self.value\nfunc g<U is P>(b: Box<U>) -> U\n    return b.get()\npublic func main() => ()\n";
    }
}
