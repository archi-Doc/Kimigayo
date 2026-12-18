// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.5.4, 15.6.1 (PLAN G2498): the domain of an associated Type that a signature's written Types apply is a relation of that signature's
// own contract: its body assumes it, its use owes it and its record keeps by it, whatever the binding that the use selects names.
public partial class AssociatedOriginDomainTest
{
    // `S0` binds the family to a Type that names neither Origin.
    private const string Viewed = "contract Mark<E>\nstruct Mk<E>\n    Self is Copy\n    Self is Mark<E>\n    public init() => ()\n" +
        "contract KV\n    associate View(a, b)\n        origin a outlives b\nstruct S0\n    Self is Copy\n    Self is KV\n    associate View(a, b) is i32\n    public init() => ()\n";

    private const string Inputs = "x: ref/i32 during q, dw: ref/bool during w";
    private const string Family = "X.(KV).View(q, w)";
    private const string Handed = $"(ref/i32 during q, Option<{Family}>) -> ref/i32 during w";
    private const string Literal = $"func [] (y: ref/i32 during q, m: Option<{Family}>) -> ref/i32 during w => y";
    private const string Generic = $"func g<X>({Inputs}, o: X, m: Option<{Family}>) -> ref/i32 during w\n    X is KV\n    return x\n";
    private const string Made = $"func mk<X>(o: X, {Inputs}) -> {Handed}\n    X is KV\n    X is Owned\n    return {Literal}\n";

    private const string Nested = "contract K1\n    associate Next is KV\nstruct N0\n    Self is Copy\n    Self is K1\n    associate Next is S0\n    public init() => ()\n" +
        $"func g<X>({Inputs}, o: X, m: Option<X.(K1).Next.(KV).View(q, w)>) -> ref/i32 during w\n    X is K1\n    return x\n";

    private const string Built = $"struct Bx<X> {{w}}\n    X is KV\n    public let r: ref/i32 during w\n    public let o: X\n    public init({Inputs}, o: X, m: Option<{Family}>)\n" +
        "        self.r = x\n        self.o = o@move\n";

    private const string Opened = $"open struct Ba<X>\n    X is KV\n    public var o: X\n    public init(o: X) => self.o = o@move\n" +
        $"    public virtual func la(self: objref/Self, {Inputs}, m: Option<{Family}>) -> ref/i32 during w => x\n";

    private const string Applied = $"{Generic}func ap<F, A, B, C>(f: F, x: A, d: B, o: S0) -> C\n    F is Callable<(A, B, S0, Option<i32>) -> C>\n    return f(x@move, d@move, o, .None)\n";

    // A use that proves nothing is refused, and one that proves the relation keeps the borrow that the result may hold (SPEC 15.6.4): `c` is
    // written while it is read, then before. Fail-before on edf248bef: every use was accepted, and natives read freed storage.
    [Theory]
    [InlineData(Generic, "g(EX, dw, S0.init(), .None)")]
    [InlineData(Nested, "g(EX, dw, N0.init(), .None)")]
    [InlineData($"func g<X>({Inputs}, o: X) -> (ref/i32 during w, Option<{Family}>)\n    X is KV\n    return (x, .None)\n", "g(EX, dw, S0.init()).0")]
    [InlineData($"func g<X, T>({Inputs}, o: X, m: T) -> ref/i32 during w\n    X is KV\n    T is Mark<{Family}>\n    return x\n", "g(EX, dw, S0.init(), Mk<i32>.init())")]
    [InlineData(Built, "Bx.init(EX, dw, S0.init(), .None).r")]
    [InlineData(Opened, "b.la(EX, dw, .None)", "    let b = Ba.init(S0.init())@obj\n")]
    [InlineData(Applied, "ap(g<S0>, EX, dw, S0.init())")]
    public void AWrittenTypesDomainIsItsSignaturesRelation(string declarations, string use, string before = "")
    {
        var bad = MirBorrowsTest.Records($"{Viewed}{declarations}func u({Inputs}) -> ref/i32 during w\n{before}    return {use.Replace("EX", "x")}\npublic func main() => ()\n");
        Assert.StartsWith("Unproven", bad);
        foreach (var live in new[] { true, false })
        {
            const string Write = "    c@follow = [1, 2, 3, 4]\n";
            Assert.Equal(live ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, MirBorrowsTest.Records(
                $"{Viewed}{declarations}func u(c: uniq/Array<i32> during q, dw: ref/bool during w) -> i32\n    origin q outlives w\n{before}{(live ? string.Empty : Write)}" +
                $"    let r = {use.Replace("EX", "c@follow[0]@ref")}\n{(live ? Write : string.Empty)}    return r@follow\npublic func main() => ()\n"));
        }
    }

    // SPEC 15.6.1, 15.3.2: an application among a nested signature's inputs counts as one outside it, wherever the callable stands: the result, a
    // result's result, an input, an input of an input, storage behind an exclusive borrow, a Field and a Constraint. The use's binding no longer shows
    // the Origins, so no call of the callable could prove the domain; each use owes it, also for a callable that is taken and never called
    // (the owner's O-951 (A)). Fail-before on edf248bef: each use without the clause was accepted.
    [Theory]
    [InlineData(Made, "    let f = mk(S0.init(), x, dw)\n    return f(x, .None)\n")]
    [InlineData(
        $"func mk<X>(o: X, {Inputs}) -> () -> ({Handed})\n    X is KV\n    X is Owned\n    return func [] () -> ({Handed}) => {Literal}\n",
        "    let f = mk(S0.init(), x, dw)\n    return (f())(x, .None)\n")]
    [InlineData(
        $"func take<X>(o: X, {Inputs}, f: {Handed}) -> ref/i32 during w\n    X is KV\n    return $abort(\"x\")\n",
        "    return take(S0.init(), x, dw, func [] (y: ref/i32 during q, m: Option<i32>) -> ref/i32 during w => $abort(\"x\"))\n")]
    [InlineData(
        $"func hold<X>(o: X, {Inputs}, f: ({Handed}, ref/i32 during q) -> ref/i32 during w) -> ref/i32 during w\n    X is KV\n    X is Owned\n    return f({Literal}, x)\n",
        "    return hold(S0.init(), x, dw, func [] (g: (ref/i32 during q, Option<i32>) -> ref/i32 during w, y: ref/i32 during q) -> ref/i32 during w => g(y, .None))\n")]
    [InlineData(
        $"func put<X>(o: X, {Inputs}, s: uniq/({Handed}))\n    X is KV\n    X is Owned\n    s@follow = {Literal}\n",
        "    var s: (ref/i32 during q, Option<i32>) -> ref/i32 during w = func [] (y: ref/i32 during q, m: Option<i32>) -> ref/i32 during w => $abort(\"x\")\n    put(S0.init(), x, dw, s@uniq)\n    return s(x, .None)\n")]
    [InlineData(
        $"func la<X>(x: ref/i32 during q, m: Option<{Family}>) -> ref/i32 during w\n    X is KV\n    X is Owned\n    return x\n" +
        $"struct Hf<X> {{q, w}}\n    X is KV\n    X is Owned\n    public let f: {Handed}\n    public init(f: {Handed}) => self.f = f@move\n" +
        $"func mk<X>(o: X, {Inputs}) -> Hf<X>{{z}}\n    X is KV\n    X is Owned\n    origin z.q == q\n    origin z.w == w\n    return Hf.init(la<X>)\n",
        "    let h = mk(S0.init(), x, dw)\n    return (h.f)(x, .None)\n")]
    [InlineData(
        $"func la<X>(o: Option<X>, {Inputs}) -> {Handed}\n    X is KV\n    X is Owned\n    return {Literal}\n" +
        $"func mk<X, T>(o: X, {Inputs}) -> T\n    X is KV\n    X is Owned\n    T is {Handed}\n    return la(Option<X>.None, x, dw)\n",
        "    let f = mk<S0, (ref/i32 during q, Option<i32>) -> ref/i32 during w>(S0.init(), x, dw)\n    return f(x, .None)\n")]
    public void ANestedSignaturesInputDomainIsTheDeclarationsRelation(string declarations, string body)
    {
        var source = $"{Viewed}{declarations}func u({Inputs}) -> ref/i32 during w\nREL{body}public func main() => ()\n";
        Assert.StartsWith("Unproven", MirBorrowsTest.Records(source.Replace("REL", string.Empty)));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source.Replace("REL", "    origin q outlives w\n")));
    }

    // What the declaration itself may read from such an application: its body assumes the domain, a wrapper's signature states it in turn. One in a
    // nested signature's result is proven where it is written and is no premise (SPEC 15.3.4), as is a borrow layer among its inputs.
    [Theory]
    [InlineData($"func g<X>({Inputs}, o: X, m: Option<({Family}) -> i32>) -> ref/i32 during w\n    X is KV\n    return x\n", "")]
    [InlineData($"{Made}func u<X>(o: X, {Inputs}) -> {Handed}\n    X is KV\n    X is Owned\n    return mk(o@move, x, dw)\n", "")]
    [InlineData($"func g({Inputs}, m: Option<(ref/(ref/bool during q) during w) -> i32>) -> ref/i32 during w => x\n", "UnprovenOriginRelation_Kd x")]
    [InlineData($"func g<X>({Inputs}, o: X, m: Option<() -> Option<{Family}>>) -> i32\n    X is KV\n    return 0\n", $"UnprovenOriginRelation_Kd Option<{Family}>; InvalidOriginBinding_Kd {Family}")]
    public void ADefinitionAssumesItsNestedSignaturesInputDomains(string declarations, string expected)
        => Assert.Equal(expected, MirBorrowsTest.Records($"{Viewed}{declarations}public func main() => ()\n"));

    // SPEC 15.6.1: what stands where a body writes such a callable's Type proves the domain: the body's premises for a local's Type and a
    // literal's input, and the literal's own inputs too for its result, which alone prove one on its per-call Origin `y`.
    [Theory]
    [InlineData($"let g: Option<(Option<{Family}>) -> i32> = .None", $"UnprovenOriginRelation_Kd Option<(Option<{Family}>) -> i32>")]
    [InlineData($"let g = func [] (m: Option<{Family}>) -> i32 => 1", $"UnprovenOriginRelation_Kd func [] (m: Option<{Family}>) -> i32 => 1")]
    [InlineData("let g = func [] (y: ref/i32) -> ((Option<X.(KV).View(y, w)>) -> i32) => $abort(\"x\")", "UnprovenOriginRelation_Kd ((Option<X.(KV).View(y, w)>) -> i32)")]
    [InlineData("let g = func [] (y: ref/(ref/i32 during q)) -> ((Option<X.(KV).View(q, y)>) -> i32) => $abort(\"x\")", "")]
    public void AWrittenCallablesInputDomainIsProvenWhereItStands(string line, string expected)
    {
        var source = $"{Viewed}func u<X>({Inputs}, o: X) -> i32\n    X is KV\n    X is Owned\nREL    {line}\n    return 0\npublic func main() => ()\n";
        Assert.Equal(expected, MirBorrowsTest.Records(source.Replace("REL", string.Empty)));
        Assert.Equal(line.Contains("(y, w)") ? expected : string.Empty, MirBorrowsTest.Records(source.Replace("REL", "    origin q outlives w\n")));
    }

    // SPEC 15.3.6, 15.6.4 step 3: the relation bounds a call's solution, so an ordinary call over local borrows proves what it owes, and a
    // Constraint's invariant argument keeps its own Origins.
    [Theory]
    [InlineData($"{Made}func u() -> i32\n    let a: i32 = 7\n    let b: bool = true\n    let f = mk(S0.init(), a@ref, b@ref)\n    return f(a@ref, .None)@follow\n")]
    [InlineData($"{Made}func u() -> i32\n    let b: bool = true\n    let a: i32 = 7\n    let f = mk(S0.init(), a@ref, b@ref)\n    return f(a@ref, .None)@follow\n")]
    [InlineData(
        $"func hold<X>(o: X, {Inputs}, f: (Option<{Family}>) -> i32) -> i32\n    X is KV\n    return f(.None)\n" +
        "func u(x: ref/i32 during q, dw: ref/bool during w) -> i32 => hold(S0.init(), x, dw, func [] (m: Option<i32>) -> i32 => 1)\n")]
    [InlineData(
        "struct S2\n    Self is Copy\n    Self is KV\n    associate View(a, b) is ref/(ref/bool during a) during b\n    public init() => ()\n" +
        $"func g<X, T>({Inputs}, o: X, m: T) -> ref/i32 during w\n    X is KV\n    T is Mark<{Family}>\n    return x\n" +
        $"func u({Inputs}) -> ref/i32 during w\n    origin q outlives w\n    return g(x, dw, S2.init(), Mk<ref/(ref/bool during q) during w>.init())\n")]
    public void ACallsSolutionTakesTheDomainsItOwes(string declarations)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Viewed}{declarations}public func main() => ()\n"));
}
