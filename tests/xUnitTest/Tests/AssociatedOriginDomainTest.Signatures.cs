// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.5.4, 15.6.1 (PLAN G2498): the domain of an associated Type that a signature's written Types apply is a relation of that signature's
// own contract: its body assumes it, its use owes it and its record keeps by it, whatever the binding that the use selects names.
public partial class AssociatedOriginDomainTest
{
    // `S0` binds the family to a Type that names neither Origin.
    private const string Viewed = "contract Mark<E>\nstruct Mk<E>\n    Self is Copy\n    Self is Mark<E>\n    public init() => ()\n" +
        "contract KV\n    associate View{origin a, origin b}\n        a outlives b\nstruct S0\n    Self is Copy\n    Self is KV\n    associate View{_, _} is i32\n    public init() => ()\n";

    private const string Inputs = "x: ref/i32, dw: ref/bool";
    private const string Family = "X.(KV).View{x, dw}";
    private const string Handed = $"(ref{{x}}/i32, Option<{Family}>) -> ref{{dw}}/i32";
    private const string Literal = $"func [] (y: ref{{x}}/i32, m: Option<{Family}>) -> ref{{dw}}/i32 => y";
    private const string Generic = $"func g<X is KV>({Inputs}, o: X, m: Option<{Family}>) -> ref{{dw}}/i32\n    return x\n";
    private const string Made = $"func mk<X is KV and Owned>(o: X, {Inputs}) -> {Handed}\n    return {Literal}\n";

    private const string Nested = "contract K1\n    associate Next is KV\nstruct N0\n    Self is Copy\n    Self is K1\n    associate Next is S0\n    public init() => ()\n" +
        $"func g<X is K1>({Inputs}, o: X, m: Option<X.(K1).Next.(KV).View{{x, dw}}>) -> ref{{dw}}/i32\n    return x\n";

    private const string Built = $"struct Bx<X is KV> {{origin w}}\n    public let r: ref{{w}}/i32\n    public let o: X\n    public init(x: ref/i32, dw: ref{{w}}/bool, o: X, m: Option<{Family}>)\n" +
        "        self.r = x\n        self.o = o@move\n";

    private const string Opened = $"open struct Ba<X is KV>\n    public var o: X\n    public init(o: X) => self.o = o@move\n" +
        $"    public virtual func la(self: objref/Self, {Inputs}, m: Option<{Family}>) -> ref{{dw}}/i32 => x\n";

    private const string Returned = $"func g<X is KV>({Inputs}, o: X) -> (ref{{dw}}/i32, Option<{Family}>)\n    return (x, .None)\n";
    private const string Aggregate = $"func g<X is KV>({Inputs}, o: X, m: (Option<{Family}>, i32)) -> ref{{dw}}/i32\n    return x\n";
    private const string Member = $"public func pt(self: ref/Self, {Inputs}, m: Option<{Family}>) -> ref{{dw}}/i32";

    private const string Implemented = $"contract Pq<X is KV>\n    func pt(self: ref/Self, {Inputs}, m: Option<{Family}>) -> ref{{dw}}/i32\n" +
        $"struct Zq<X is KV>\n    Self is Pq<X>\n    public init() => ()\n    {Member} => x\n";

    private const string Handler = $"struct Handler<X is KV> {{origin x, origin dw}}\n    public let run: (Option<{Family}>) -> i32\n    public let near: ref{{dw}}/bool\n" +
        $"    public init(run: (Option<{Family}>) -> i32, near: ref{{dw}}/bool)\n        self.run = run@move\n        self.near = near\n" +
        $"func make<X is KV>(o: X, {Inputs}) -> Handler<X>{{x: x, dw: dw}}\n    return $abort(\"none\")\n";

    // A callee that stores `x` where `s` is: by itself, or through a function that asks one Type of both.
    private const string Place = "s: uniq/ref{dw}/i32";
    private const string Storing = $"{Place}, f: (uniq/ref{{dw}}/i32, ref{{dw}}/i32) -> ()";
    private const string Stored = "func st {origin p} (h: uniq/ref{p}/i32, v: ref{p}/i32) -> () => h@follow = v\n";

    private const string Applied = $"{Generic}func ap<F is Callable<(A, B, S0, Option<i32>) -> C>, A, B, C>(f: F, x: A, d: B, o: S0) -> C\n    return f(x@move, d@move, o, .None)\n";

    // A use that proves nothing is refused, and one that proves the relation keeps the borrow that the result may hold (SPEC 15.6.4): `c` is
    // written while it is read, then before. Fail-before on edf248bef and 566f2013d: every use was accepted, and natives read freed storage. The
    // last thirteen are PLAN G2585 and G2586's routes: a method, a declaring Type's, a conformance's member, the application under an argument and
    // under a borrow, a default, an argument of Never, an aggregate input, then a Function Item's value call and its comparison.
    [Theory]
    [InlineData(Generic, "g(EX, dw, S0.init(), .None)")]
    [InlineData(Nested, "g(EX, dw, N0.init(), .None)")]
    [InlineData(Returned, "g(EX, dw, S0.init()).0")]
    [InlineData($"func g<X is KV, T is Mark<{Family}>>({Inputs}, o: X, m: T) -> ref{{dw}}/i32\n    return x\n", "g(EX, dw, S0.init(), Mk<i32>.init())")]
    [InlineData(Built, "Bx.init(EX, dw, S0.init(), .None).r")]
    [InlineData(Opened, "b.la(EX, dw, .None)", "    let b = Ba.init(S0.init())@obj\n")]
    [InlineData(Applied, "ap(g<S0>, EX, dw, S0.init())")]
    [InlineData($"struct Hm\n    public init() => ()\n    public func mm<X is KV>(self: ref/Self, {Inputs}, o: X, m: Option<{Family}>) -> ref{{dw}}/i32\n        return x\n", "h.mm(EX, dw, S0.init(), .None)", "    let h = Hm.init()\n")]
    [InlineData($"struct Hd<X is KV>\n    public init() => ()\n    {Member} => x\n", "h.pt(EX, dw, .None)", "    let h: Hd<S0> = Hd.init()\n")]
    [InlineData(Implemented, "z.pt(EX, dw, .None)", "    let z: Zq<S0> = Zq.init()\n")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<Mk<{Family}>>) -> ref{{dw}}/i32\n    return x\n", "g(EX, dw, S0.init(), .None)")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<ref{{x}}/{Family}>) -> ref{{dw}}/i32\n    return x\n", "g(EX, dw, S0.init(), .None)")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<{Family}> = .None) -> ref{{dw}}/i32\n    return x\n", "g(EX, dw, S0.init())")]
    [InlineData(Generic, "g(EX, dw, S0.init(), $abort(\"x\"))")]
    [InlineData(Aggregate, "g(EX, dw, S0.init(), (.None, 1))")]
    [InlineData(Generic, "h(EX, dw, S0.init(), .None)", "    let h = g<S0>\n")]
    [InlineData(Returned, "(h(EX, dw, S0.init())).0", "    let h = g<S0>\n")]
    [InlineData(Aggregate, "h(EX, dw, S0.init(), (.None, 1))", "    let h = g<S0>\n")]
    [InlineData($"{Generic}func hop(h: (ref{{x}}/i32, ref{{dw}}/bool, S0, Option<i32>) -> ref{{dw}}/i32, {Inputs}) -> ref{{dw}}/i32 => h(x, dw, S0.init(), .None)\n", "hop(g<S0>, EX, dw)")]
    [InlineData($"{Returned}func hop(h: (ref{{x}}/i32, ref{{dw}}/bool, S0) -> (ref{{dw}}/i32, Option<i32>), {Inputs}) -> ref{{dw}}/i32 => (h(x, dw, S0.init())).0\n", "hop(g<S0>, EX, dw)")]
    public void AWrittenTypesDomainIsItsSignaturesRelation(string declarations, string use, string before = "")
    {
        var bad = MirBorrowsTest.Records($"{Viewed}{declarations}func u({Inputs}) -> ref{{dw}}/i32\n{before}    return {use.Replace("EX", "x")}\npublic func main() => ()\n");
        Assert.StartsWith("Unproven", bad);
        foreach (var live in new[] { true, false })
        {
            const string Write = "    c@follow = [1, 2, 3, 4]\n";
            Assert.Equal(live ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, MirBorrowsTest.Records(
                $"{Viewed}{declarations}func u(c: uniq/Array<i32>, dw: ref/bool) -> i32\n    c outlives dw\n{before}{(live ? string.Empty : Write)}" +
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
        $"func mk<X is KV and Owned>(o: X, {Inputs}) -> () -> ({Handed})\n    return func [] () -> ({Handed}) => {Literal}\n",
        "    let f = mk(S0.init(), x, dw)\n    return (f())(x, .None)\n")]
    [InlineData(
        $"func take<X is KV>(o: X, {Inputs}, f: {Handed}) -> ref{{dw}}/i32\n    return $abort(\"x\")\n",
        "    return take(S0.init(), x, dw, func [] (y: ref{x}/i32, m: Option<i32>) -> ref{dw}/i32 => $abort(\"x\"))\n")]
    [InlineData(
        $"func hold<X is KV and Owned>(o: X, {Inputs}, f: ({Handed}, ref{{x}}/i32) -> ref{{dw}}/i32) -> ref{{dw}}/i32\n    return f({Literal}, x)\n",
        "    return hold(S0.init(), x, dw, func [] (g: (ref{x}/i32, Option<i32>) -> ref{dw}/i32, y: ref{x}/i32) -> ref{dw}/i32 => g(y, .None))\n")]
    [InlineData(
        $"func put<X is KV and Owned>(o: X, {Inputs}, s: uniq/({Handed}))\n    s@follow = {Literal}\n",
        "    var s: (ref{x}/i32, Option<i32>) -> ref{dw}/i32 = func [] (y: ref{x}/i32, m: Option<i32>) -> ref{dw}/i32 => $abort(\"x\")\n    put(S0.init(), x, dw, s@uniq)\n    return s(x, .None)\n")]
    [InlineData(
        $"func la<X is KV and Owned> {{origin dw}} (x: ref/i32, m: Option<{Family}>) -> ref{{dw}}/i32\n    return x\n" +
        $"struct Hf<X is KV and Owned> {{origin x, origin dw}}\n    public let f: {Handed}\n    public init(f: {Handed}) => self.f = f@move\n" +
        $"func mk<X is KV and Owned>(o: X, {Inputs}) -> Hf<X>{{x: x, dw: dw}}\n    return Hf.init(la<X>)\n",
        "    let h = mk(S0.init(), x, dw)\n    return (h.f)(x, .None)\n")]
    [InlineData(
        $"func la<X is KV and Owned>(o: Option<X>, {Inputs}) -> {Handed}\n    return {Literal}\n" +
        $"func mk<X is KV and Owned, T is {Handed}>(o: X, {Inputs}) -> T\n    return la(Option<X>.None, x, dw)\n",
        "    let f = mk<S0, (ref{x}/i32, Option<i32>) -> ref{dw}/i32>(S0.init(), x, dw)\n    return f(x, .None)\n")]
    [InlineData(
        $"func g<X is KV>({Inputs}, o: X, h: Option<ref/((Option<{Family}>) -> i32)>) -> ref{{dw}}/i32\n    return $abort(\"x\")\n",
        "    return g(x, dw, S0.init(), .None)\n")]
    public void ANestedSignaturesInputDomainIsTheDeclarationsRelation(string declarations, string body) => OwesTheClause(declarations, body);

    // The uses that stand inside another declaration's or a Closure's body (PLAN G2585, G2586): a requirement's call on an abstract Type, a
    // Closure's, a recursive call that exchanges the two Origins, and a family whose domain is over `static`. Fail-before on 566f2013d: accepted.
    [Theory]
    [InlineData($"{Implemented}func er<Y is Pq<S0>>(y: Y, {Inputs}) -> ref{{dw}}/i32\nREL    return y.pt(x, dw, .None)\n", "    return $abort(\"x\")\n")]
    [InlineData(Generic, "    let c = func [dw] (y: ref{x}/i32) -> ref{dw}/i32 => g(y, dw, S0.init(), .None)\n    return c(x)\n")]
    [InlineData(
        "func rc<X is KV> {origin x, origin dw} (a: uniq/ref{x}/i32, b: uniq/ref{dw}/i32, o: X, m: Option<X.(KV).View{dw, x}>) -> i32\nREL    return rc(b, a, S0.init(), .None)\n",
        "    return $abort(\"x\")\n")]
    [InlineData(
        "contract KT\n    associate Vs{origin a}\n        a outlives static\nstruct T0\n    Self is KT\n    associate Vs{_} is i32\n    public init() => ()\n" +
        "func g<X is KT>(x: ref/i32, o: X, m: Option<X.(KT).Vs{x}>) -> ref{static}/i32\n    return x\n",
        "    dw outlives static\n    return g(x, T0.init(), .None)\n")]
    [InlineData(
        "contract Has\n    associate Item\nstruct Tag {origin a, origin m}\n    a outlives m\n    Self is Has\n    associate Has.Item is i32\n    public let u: (ref{a}/i32, ref{m}/i32)\n" +
        "struct Hold<U is Has>\n    public let i: Option<U.(Has).Item>\n",
        "    let v: Option<Hold<Tag{a: x, m: dw}>> = .None\n    return $abort(\"x\")\n")]
    public void AUseInsideABodyOwesTheDomain(string declarations, string body) => OwesTheClause(declarations, body);

    // SPEC 15.6.4 (PLAN G2583): a callee may store `x` where `s` is, since its domain relates them, so the call's record keeps the borrow of `c` that `t`
    // then holds; `t0` in its place is no borrow of `c`. Fail-before on 566f2013d: every store was accepted, and natives read freed storage.
    [Theory]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<{Family}>, {Place}) -> ()\n    s@follow = x\n", "g(EX, dw, S0.init(), .None, t@uniq)")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<{Family}>, {Storing}) -> ()\n    f(s, x)\n", "g(EX, dw, S0.init(), .None, t@uniq, st)")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: (Option<{Family}>, i32), {Storing}) -> ()\n    f(s, x)\n", "g(EX, dw, S0.init(), (.None, 0), t@uniq, st)")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<Mk<{Family}>>, {Storing}) -> ()\n    f(s, x)\n", "g(EX, dw, S0.init(), .None, t@uniq, st)")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, {Storing}) -> Option<{Family}>\n    f(s, x)\n    return .None\n", "let r = g(EX, dw, S0.init(), t@uniq, st)")]
    [InlineData($"func g<X is KV, Y is Mark<{Family}>>({Inputs}, o: X, y: Y, {Storing}) -> ()\n    f(s, x)\n", "g(EX, dw, S0.init(), Mk<i32>.init(), t@uniq, st)")]
    [InlineData($"struct Hd<X is KV>\n    public init() => ()\n    public func g(self: ref/Self, {Inputs}, m: Option<{Family}>, {Storing}) -> () => f(s, x)\n", "(Hd<S0>.init()).g(EX, dw, .None, t@uniq, st)")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<{Family}>, {Storing}) -> ()\n    let c = func [f@move, x] (z: uniq/ref{{dw}}/i32) -> () => f(z, x)\n    c(s)\n", "g(EX, dw, S0.init(), .None, t@uniq, st)")]
    public void ACalleesStoreKeepsWhatTheDomainRelates(string callee, string call)
    {
        foreach (var live in new[] { true, false })
        {
            Assert.Equal(live ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, MirBorrowsTest.Records(
                $"{Viewed}{Stored}{callee}func u(c: uniq/Array<i32>, dw: ref/bool, t0: ref{{dw}}/i32) -> i32\n    c outlives dw\n    var t = t0\n" +
                $"    {call.Replace("EX", live ? "c@follow[0]@ref" : "t0")}\n    c@follow = [1, 2, 3, 4]\n    return t@follow\npublic func main() => ()\n"));
        }
    }

    // What the declaration itself may read from such an application: its body assumes the domain, a wrapper's signature states it in turn. One in a
    // nested signature's result is proven where it is written and is no premise (SPEC 15.3.4), as is a borrow layer among its inputs.
    [Theory]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<({Family}) -> i32>) -> ref{{dw}}/i32\n    return x\n", "")]
    [InlineData($"{Made}func u<X is KV and Owned>(o: X, {Inputs}) -> {Handed}\n    return mk(o@move, x, dw)\n", "")]
    [InlineData($"func g({Inputs}, m: Option<(ref{{dw}}/ref{{x}}/bool) -> i32>) -> ref{{dw}}/i32 => x\n", "UnprovenOriginRelation_Kd x")]
    [InlineData($"func g<X is KV>({Inputs}, o: X, m: Option<() -> Option<{Family}>>) -> i32\n    return 0\n", $"UnprovenOriginRelation_Kd Option<{Family}>; InvalidOriginBinding_Kd {Family}")]
    public void ADefinitionAssumesItsNestedSignaturesInputDomains(string declarations, string expected)
        => Assert.Equal(expected, MirBorrowsTest.Records($"{Viewed}{declarations}public func main() => ()\n"));

    // SPEC 15.6.1: what stands where a body writes such a callable's Type proves the domain: the body's premises for a local's Type and a
    // literal's input, and the literal's own inputs too for its result, which alone prove one on its per-call Origin `y`.
    [Theory]
    [InlineData($"let g: Option<(Option<{Family}>) -> i32> = .None", $"UnprovenOriginRelation_Kd Option<(Option<{Family}>) -> i32>")]
    [InlineData($"let g = func [] (m: Option<{Family}>) -> i32 => 1", $"UnprovenOriginRelation_Kd func [] (m: Option<{Family}>) -> i32 => 1")]
    [InlineData("let g = func [] (y: ref/i32) -> ((Option<X.(KV).View{y, dw}>) -> i32) => $abort(\"x\")", "UnprovenOriginRelation_Kd ((Option<X.(KV).View{y, dw}>) -> i32)")]
    [InlineData("let g = func [] (y: ref/ref{x}/i32) -> ((Option<X.(KV).View{x, y}>) -> i32) => $abort(\"x\")", "")]
    public void AWrittenCallablesInputDomainIsProvenWhereItStands(string line, string expected)
    {
        var source = $"{Viewed}func u<X is KV and Owned>({Inputs}, o: X) -> i32\nREL    {line}\n    return 0\npublic func main() => ()\n";
        Assert.Equal(expected, MirBorrowsTest.Records(source.Replace("REL", string.Empty)));
        Assert.Equal(line.Contains("{y, dw}") ? expected : string.Empty, MirBorrowsTest.Records(source.Replace("REL", "    x outlives dw\n")));
    }

    // SPEC 15.3.6, 15.6.4 step 3: the relation bounds a call's solution, so an ordinary call over local borrows proves what it owes, and a
    // Constraint's invariant argument keeps its own Origins.
    [Theory]
    [InlineData($"{Made}func u() -> i32\n    let a: i32 = 7\n    let b: bool = true\n    let f = mk(S0.init(), a@ref, b@ref)\n    return f(a@ref, .None)@follow\n")]
    [InlineData($"{Made}func u() -> i32\n    let b: bool = true\n    let a: i32 = 7\n    let f = mk(S0.init(), a@ref, b@ref)\n    return f(a@ref, .None)@follow\n")]
    [InlineData(
        $"func hold<X is KV>(o: X, {Inputs}, f: (Option<{Family}>) -> i32) -> i32\n    return f(.None)\n" +
        "func u(x: ref/i32, dw: ref/bool) -> i32 => hold(S0.init(), x, dw, func [] (m: Option<i32>) -> i32 => 1)\n")]
    [InlineData(
        "struct S2\n    Self is Copy\n    Self is KV\n    associate View{origin a, origin b} is ref{b}/ref{a}/bool\n    public init() => ()\n" +
        $"func g<X is KV, T is Mark<{Family}>>({Inputs}, o: X, m: T) -> ref{{dw}}/i32\n    return x\n" +
        $"func u({Inputs}) -> ref{{dw}}/i32\n    x outlives dw\n    return g(x, dw, S2.init(), Mk<ref{{dw}}/ref{{x}}/bool>.init())\n")]
    [InlineData($"{Handler}func u(x: ref/i32, dw: ref/bool) -> i32\n    let h = make(S0.init(), x, dw)\n    return 0\n")] // The domain of a result's declared Type: a row that the Type states (PLAN G2396).
    [InlineData($"{Handler}func u({Inputs}) -> ref{{x and dw}}/bool\n    let h = make(S0.init(), x, dw)\n    return h.near\n")]
    [InlineData(
        "contract Src\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nstruct R {origin a, origin b}\n    a outlives b\n    Self is Src\n    associate Src.Item is ref{b}/i32\n    public let x: ref{a}/i32\n" +
        "    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public func get(self: ref/Self) -> ref{a}/i32 => self.x\n" +
        "func none<T is Src>(t: ref/T) -> Option<T.(Src).Item>\n    return .None\nfunc read<T is Src>(t: ref/T) -> T.(Src).Item\n    return t.get()\n" +
        "func u(x: ref/i32, w: ref/i32) -> Option<ref{w}/i32>\n    x outlives w\n    let s = R.init(x, w)\n    let v = none(s@ref)\n    return v\n" +
        "func t(p: ref/i32, q: ref/i32, s: ref/R{a: p, b: q}) -> ref{q}/i32\n    p outlives q\n    return read(s)\n")]
    public void ACallsSolutionTakesTheDomainsItOwes(string declarations)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Viewed}{declarations}public func main() => ()\n"));

    // `REL` stands where the clause goes: without it the use proves nothing, with it the program is valid.
    private static void OwesTheClause(string declarations, string body)
    {
        var source = $"{Viewed}{declarations}func u({Inputs}) -> ref{{dw}}/i32\nREL{body}public func main() => ()\n";
        Assert.StartsWith("Unproven", MirBorrowsTest.Records(source.Replace("REL", string.Empty)));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source.Replace("REL", "    x outlives dw\n")));
    }
}
