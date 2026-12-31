// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>A4's first-access initializations (SPEC 15.6.4, 22.4.4; PLAN Q-1616): the slot of a static of a generic container is one per key, so
/// its initializer's effects are those at the key that the access or the call makes.</summary>
public sealed partial class MirEffectsTest
{
    private const string Ask = "contract Quiet\n    func ask(self: ref/Self) -> i32\n        effect confined\n" +
        "struct Loud\n    public init() => ()\n    drop => Console.writeLine(\"loud\")\n" +
        "struct Asker\n    Self is Quiet\n    public init() => ()\n    public func ask(self: ref/Self) -> i32 => ";

    // The slot's initializer destroys an Option of the key, a None.
    private const string Counted = "struct Cache<T>\n    public group S\n        public let n: i32 = one(.None)\n        func one(v: Option<T>) -> i32 => 1\n";

    private const string Run = "group W\n    public func run<F>(f: F) -> i32\n        F is Callable<() -> i32>\n        return f()\n";

    // Each initializer reads the slot of a larger key (SPEC 8.15.3), and Grow's destructor does so through its own.
    private const string Chained = "struct Cache<T>\n    public group S\n        public let n: i32 = Cache<Option<T>>.S.n + 1\n";
    private const string Grow = "struct Grow<T>\n    public init() => ()\n    drop\n        let n = Cache<Grow<Grow<T>>>.S.n\n";

    private const string AskFails = "IncompatibleContractImplementation_Kd Self is Quiet 18446744073709551615";
    private const string AskLimited = "OwnershipDepthLimit_Kd Self is Quiet 18446744073709551615";
    private const string AskLocated = "Unsupported_Kd Self is Quiet 18446744073709551615";

    // The Transferable proof of Fwd's part ends at its limit: a binder's layer under an unknown outer Semantics.
    private const string Forwarded = "open struct Base\n    public init() => ()\nstruct Any<s/T>\n    let b: Option<s{static}/Base> = .None\n    public init() => ()\n" +
        "struct Fwd<T>\n    public var value: i32 = 7\n    let x: Any<T> = Any<T>.init()\n    public init() => ()\n";

    // SPEC 8.11.2, 15.6.4: at i32 the initializer destroys nothing, at Loud the key's destructor prints; also below a static of no
    // container, whose initializer reads the slot (fail-before: the i32 rows a false record, and the last two a fault, "keeps an atom").
    [Theory]
    [InlineData(Counted, "Cache<i32>.S.n", "")]
    [InlineData(Counted, "Cache<Loud>.S.n", AskFails)]
    [InlineData(Counted + "group Other\n    public let m: i32 = Cache<i32>.S.n\n", "Other.m", "")]
    [InlineData(Counted + "group Other\n    public let m: i32 = Cache<Loud>.S.n\n", "Other.m", AskFails)]
    [InlineData(Counted + "group W\n    public func read<T>() -> i32 => Cache<T>.S.n\n    public func twice<T>() -> i32 => read<(T, i32)>()\n", "W.twice<i32>()", "")]
    [InlineData(Counted + "group W\n    public func read<T>() -> i32 => Cache<T>.S.n\n    public func twice<T>() -> i32 => read<(T, i32)>()\n", "W.twice<Loud>()", AskFails)]
    public void AnInitializationHasItsKeysEffects(string declarations, string read, string expected)
        => Assert.Equal(Expected(expected), Problems(declarations + Ask + read + "\n"));

    // SPEC 15.6.4, 8.11.2, 8.4: each form that runs a body reaches the slot of the key it makes: an initializer that prints fails the promise,
    // one that returns does not; a call of a requirement on an abstract Self has no bound, so it fails with either.
    [Theory]
    [InlineData("group W\n    public func f<T>() -> i32 => Cache<T>.S.n\n    public func g<T>() -> i32 => f<Option<T>>()\n", "W.g<i32>()", "")]
    [InlineData(Run + "    public func g<T>() -> i32 => run(func [] () -> i32 => Cache<T>.S.n)\n", "W.g<i32>()", "")]
    [InlineData(Run + "    public func g<T>() -> i32 => Cache<T>.S.n\n", "W.run(W.g<i32>)", "")]
    [InlineData("group W\n    public func f<T>(v: i32 = Cache<T>.S.n) -> i32 => v\n", "W.f<i32>()", "")]
    [InlineData("group W\n    public func f<T>() -> i32 => 1\n    specialize func f<string>() -> i32 => Cache<string>.S.n\n", "W.f<i32>()", "")]
    [InlineData("struct Next<T>\n    public group S\n        public let m: i32 = Cache<Option<T>>.S.n\n", "Next<i32>.S.m", "")]
    [InlineData("struct V<T>\n    public init() => ()\n    public computed n: i32\n        get() => Cache<T>.S.n\n", "V<i32>.init().n", "")]
    [InlineData("struct D<T>\n    public init() => ()\n    drop\n        let n = Cache<T>.S.n\ngroup W\n    public func f() -> i32\n        let d = D<i32>.init()\n        return 1\n", "W.f()", "")]
    [InlineData("group W\n    public func f() -> i32\n        defer\n            let n = Cache<i32>.S.n\n        return 1\n", "W.f()", "")]
    [InlineData("struct V<T>\n    Self is Equatable\n    public init() => ()\n    public func equals(self: ref/Self, other: ref/Self) -> bool => Cache<T>.S.n == 1\ngroup W\n    public func f() -> i32\n        if (V<i32>.init(), 1) == (V<i32>.init(), 1) => return 1\n        return 2\n", "W.f()", "")]
    [InlineData("struct V<T>\n    Self is Addable<V<T>>\n    associate Addable<V<T>>.Output is i32\n    public init() => ()\n    public func added(self: ref/Self, right: ref/V<T>) -> i32 => Cache<T>.S.n\n", "V<i32>.init() + V<i32>.init()", "")]
    [InlineData("contract Has\n    func n() -> i32\nstruct V<T>\n    Self is Has\n    public func n() -> i32 => Cache<T>.S.n\ngroup W\n    public func f<H>() -> i32\n        H is Has\n        return H.n()\n", "W.f<V<i32>>()", AskFails)]
    public void EachCallFormReachesTheSlotOfItsKey(string declarations, string read, string silent)
    {
        const string Cache = "struct Cache<T>\n    public group S\n        public let n: i32 = one()\n        func one() -> i32\n";
        Assert.Equal(Expected(silent), Problems(Cache + "            return 1\n" + declarations + Ask + read + "\n"));
        Assert.Equal([AskFails], Problems(Cache + "            Console.writeLine(\"one\")\n            return 1\n" + declarations + Ask + read + "\n"));
    }

    // SPEC 8.15.3, 23.1.1: a chain of larger keys is valid and ends at the bound, a limit and no Language record; one that no body asks for
    // limits no other key of the Field; and 256 keys of one Field, none higher than nine, are within it.
    [Theory]
    [InlineData(Chained, "Cache<i32>.S.n", AskLimited)]
    [InlineData(Counted + Grow + "group W\n    public func loud() -> i32 => Cache<Grow<i32>>.S.n\n", "Cache<i32>.S.n", "")]
    [InlineData(Counted + Grow, "Cache<Grow<i32>>.S.n", AskLimited)]
    [InlineData("wide", "W.d0<i32>()", "")]
    public void AGrowingKeyEndsAtItsBound(string declarations, string read, string expected)
    {
        if (declarations == "wide")
        {
            declarations = Counted + "group W\n" + string.Concat(Enumerable.Range(0, 7).Select(static i =>
                string.Create(CultureInfo.InvariantCulture, $"    public func d{i}<T>() -> i32 => d{i + 1}<Option<T>>() + d{i + 1}<(T, i32)>()\n"))) +
                "    public func d7<T>() -> i32 => Cache<Option<T>>.S.n + Cache<(T, i32)>.S.n\n";
        }

        Assert.Equal(Expected(expected), Problems(declarations + Ask + read + "\n"));
    }

    // SPEC 8.11.2, 8.15: a generic body that reads an immutable static owes the proof of its Type's Transferable under its own premises, for
    // every key: unproven it is an environment effect, whatever the caller's key (fail-before: Derived, so the promise was accepted). A proof
    // that ends at its limit is the located limit in the view the promise meets it, no failure.
    [Theory]
    [InlineData("T is Owned and Copy", "Option<T> = .None", AskFails)]
    [InlineData("T is Owned and Copy and Transferable", "Option<T> = .None", "")]
    [InlineData("T is Owned and Copy and Transferable", "Fwd<T> = Fwd<T>.init()", AskLocated)]
    public void AStaticsTypeIsTransferableUnderTheReadersPremises(string premises, string item, string expected)
        => Assert.Equal(Expected(expected), Problems(Forwarded + $"struct Cache<T>\n    T is Owned and Copy\n    public group S\n        public let item: {item}\n" +
            $"group W\n    public func peek<T>() -> i32\n        {premises}\n        let r = Cache<T>.S.item@ref\n        return 1\n" + Ask + "W.peek<i32>()\n"));

    // SPEC 15.6.4, 8.15.2 (PLAN G4202): a function over a pair that keeps itself, or the one that names it, in a value and calls that value: its
    // summary is finite, one destruction of the target and no other, and has the key's effects (fail-before: the solve did not end).
    [Theory]
    [InlineData("let g = walk<s/U>\n        return g(a@move, d - 1)\n")]
    [InlineData("return Call.run(walk<s/U>, a@move, d - 1)\n")]
    [InlineData("return Call.back<s/U>(a@move, d - 1)\n")]
    [InlineData("let g = Step.init(walk<s/U>)\n        return g.run(a@move, d - 1)\n")]
    [InlineData("let g = Option.Some(walk<s/U>)\n        match g\n            .Some(let f) => return f(a@move, d - 1)\n            .None => return 2\n")]
    [InlineData("let g = func (x: s/U, n: i32) -> i32\n            let f = walk<s/U>\n            return f(x@move, n)\n        return g(a@move, d - 1)\n")]
    public void AFunctionThatKeepsItselfHasAFiniteSummary(string body)
    {
        var declarations = "group W\n    public func walk<s/U>(a: s/U, d: i32) -> i32\n        s is owner or ref\n        if d == 0 => return 1\n        " + body +
            "group Call\n    public func run<F, s/U>(f: F, a: s/U, d: i32) -> i32\n        s is owner or ref\n        F is Callable<(s/U, i32) -> i32>\n        return f(a@move, d)\n" +
            "    public func back<s/U>(a: s/U, d: i32) -> i32\n        s is owner or ref\n        let g = W.walk<s/U>\n        return g(a@move, d)\n" +
            "struct Step<F>\n    public let run: F\n    public init(run: F) => self.run = run@move\n" + Ask;
        Assert.Equal(Expected(string.Empty), Problems(declarations + "W.walk<owner/i32>(5, 3)\n"));
        Assert.Equal([AskFails], Problems(declarations + "W.walk<owner/Loud>(Loud.init(), 3)\n"));
    }

    // The same (V16): a ring of N functions that each keep the next in a value has one atom a function, and its evaluations stay linear in N.
    [Fact]
    public void ARingOfKeptFunctionsIsLinear()
    {
        var rings = new[] { 16, 32, 64 }.Select(static n => Measured(
            string.Concat(Enumerable.Range(0, n).Select(i => string.Create(CultureInfo.InvariantCulture, $"func r{i}<s/U>(a: s/U, d: i32) -> i32\n    s is owner or ref\n    if d == 0 => return 1\n    let g = r{(i + 1) % n}<s/U>\n    return g(a@move, d - 1)\n"))),
            MirEffects.Drop)).ToArray();
        Assert.Equal((16, 32), (rings[1].Atoms - rings[0].Atoms, rings[2].Atoms - rings[1].Atoms));
        Assert.True(rings[2].Evaluations - rings[1].Evaluations <= 2 * (rings[1].Evaluations - rings[0].Evaluations), string.Join(", ", rings));
    }

    // SPEC 15.6.4 (V16): what the solve costs. One node per closed key, whoever reads it; an open slot is an atom of each summary on its way
    // to the caller that closes it, so a chain of N calls below K statics keeps N × K atoms, and its evaluations stay linear in N. R keys
    // whose initializers each reach ever larger ones cost R times the bound of one chain, each slot evaluated once.
    [Fact]
    public void ASlotIsOneNodePerKey()
    {
        var keys = new[] { 16, 32, 64 }.Select(static n => Measured(
            Counted + "group W\n    public func read<T>() -> i32 => Cache<T>.S.n\nfunc user() -> i32\n    var n = 0\n" +
            string.Concat(Enumerable.Range(1, n).Select(static i => string.Create(CultureInfo.InvariantCulture, $"    n += W.read<[{i} of i32]>()\n"))) + "    return n\n")).ToArray();
        Assert.Equal((16, 32), (keys[1].Evaluations - keys[0].Evaluations, keys[2].Evaluations - keys[1].Evaluations));
        var chains = new[] { 16, 32, 64 }.Select(static n => Measured(
            "struct Cache<T>\n    public group S\n" + string.Concat(Enumerable.Range(0, 10).Select(static i => string.Create(CultureInfo.InvariantCulture, $"        public let n{i}: i32 = {i}\n"))) +
            "group W\n    public func c0<T>() -> i32 => " + string.Join(" + ", Enumerable.Range(0, 10).Select(static i => string.Create(CultureInfo.InvariantCulture, $"Cache<T>.S.n{i}"))) + "\n" +
            string.Concat(Enumerable.Range(1, n).Select(static i => string.Create(CultureInfo.InvariantCulture, $"    public func c{i}<T>() -> i32 => c{i - 1}<T>()\n"))))).ToArray();
        Assert.Equal((160, 320), (chains[1].Atoms - chains[0].Atoms, chains[2].Atoms - chains[1].Atoms));
        Assert.True(chains[2].Evaluations - chains[1].Evaluations <= 2 * (chains[1].Evaluations - chains[0].Evaluations), string.Join(", ", chains));
        var roots = new[] { 4, 8, 16 }.Select(static n => Measured(
            "struct Cache<A, B>\n    public group S\n        public let n: i32 = Cache<Option<A>, B>.S.n + Cache<A, Option<B>>.S.n\nfunc user() -> i32\n    var n = 0\n" +
            string.Concat(Enumerable.Range(1, n).Select(static i => string.Create(CultureInfo.InvariantCulture, $"    n += Cache<[{i} of i32], i32>.S.n\n"))) + "    return n\n").Evaluations).ToArray();
        Assert.Equal((4 * (TyCtxt.KeyCountLimit + 1), 8 * (TyCtxt.KeyCountLimit + 1)), (roots[1] - roots[0], roots[2] - roots[1]));
    }

    // SPEC 8.15.3: a recursion that enlarges its key ends at the bound of a key's height, one that also branches at the count of one Field's
    // slots in a summary. A key open in lengths alone is an atom as well (SPEC 4.4): two that a recursion swaps are two; one that a length
    // enlarges grows with its Type.
    [Theory]
    [InlineData("<T>() -> i32 => Cache<T>.S.n + down<Option<T>>()", 1, 128)]
    [InlineData("<T>() -> i32 => Cache<T>.S.n + down<Option<T>>() + down<(T, i32)>()", 1000, 1024)]
    [InlineData("<T>() -> i32 => Cache<T>.S.n + down<(T, T)>()", 1, 128)]
    [InlineData("<length N, length M>() -> i32 => Cache<([N of i32], [M of i32])>.S.n + down<M, N>()", 2, 2)]
    [InlineData("<length N, T>() -> i32 => Cache<([N of i32], T)>.S.n + down<N, [N of T]>()", 100, 128)]
    public void ARecursionsSlotsAreBounded(string down, int least, int most)
    {
        var (_, atoms) = Measured(Chained.Replace("Cache<Option<T>>.S.n + 1", "1", StringComparison.Ordinal) + $"func down{down}\n");
        Assert.InRange(atoms, least, most);
    }

    // SPEC 8.15.3 (PLAN G4202): the parts a summary destroys have a bound too: a function over a pair that calls itself at its target makes the
    // target of the target, without end (fail-before: the solve did not end). `U`, a target of any Semantics, is no Type of an Option's.
    [Theory]
    [InlineData("return peel<U>(.None, d - 1)\n")]
    [InlineData("let g = peel<U>\n    return g(.None, d - 1)\n")]
    public void ARecursionsTargetsAreBounded(string body)
    {
        var c = MirBuildTest.Compile("func peel<s/U>(a: Option<U>, d: i32) -> i32\n    if d == 0 => return 1\n    " + body);
        Assert.All(c.Binding.Issues, static x => Assert.Equal(DiagnosticCode.UnprovenConstraint_Kd, x.Code));
        var (effects, _, program) = Analyzed(c);
        Assert.InRange(effects.Items(program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "peel"), 0, out var classes).Length, 2, MirTypes.Bound + 1);
        Assert.NotEqual(0, classes & MirEffects.Deep);
    }

    // A program's evaluations, its slots' included, and the atoms of a kind, a slot's if none is named, of its first views' summaries.
    private static (int Evaluations, int Atoms) Measured(string source, byte kind = MirEffects.Initializes)
    {
        var c = MirBuildTest.Compile(source);
        Assert.Empty(c.Binding.Issues);
        var (effects, _, program) = Analyzed(c);
        var atoms = 0;
        foreach (var body in program.Bodies)
        {
            atoms += effects.Items(body, 0, out _).ToArray().Count(x => x.Kind == kind);
        }

        return (effects.Evaluations, atoms);
    }
}
