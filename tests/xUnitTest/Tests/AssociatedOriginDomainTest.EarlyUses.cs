// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.5.4, 15.3.4, 15.6.1 (PLAN G2869): a use of a document-local function reads its whole contract, also in a body that a Constraint or a
// header names a local of, and so binds before the signatures after it: the domain of `g`'s Types is owed there as at any other use.
public partial class AssociatedOriginDomainTest
{
    private const string Late = "    func g<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n        X is KV\n        return x\n";
    private const string Other = "    func g<X>(x: ref/i64 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n        X is KV\n        return y\n";
    private const string Used = "    let w = g(a, b, S0.init(), .None)\n";
    private const string ByConstraint = "    func inner<U>(u: U) -> i32\n        U is (ref/i32 during w)\n        return 0\n";
    private const string ByInput = "    func inner(u: Option<ref/i32 during w>) -> i32 => 0\n";

    private const string Root = "func g<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n    X is KV\n    return x\n";
    private const string Top = "let n: i32 = 5\nlet w = pick(func [] (x: ref/i32, y: ref/i32) -> i32\n    let r: ref/i32 during y = g(USE, y, S0.init(), .None)\n    return r@follow\n, n@ref)\n" +
        "func pick<F>(f: F, r: ref/i32) -> ref/i32 during r\n    F is Owned\n    return r\nfunc inner<U>(u: U) -> i32\n    U is (ref/i32 during w)\n    return 0\n";

    private const string Arm = "func k(a: ref/i32, b: ref/i32, e: Option<ref/i32 during b>) -> ref/i32 during b\nREL    match e@move\n        .Some(let it)\n";
    private const string Else = "        .None => return b\n";
    private const string By = "            func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, it)>) -> ref/i32 during it\n                X is KV\n                return x\n";
    private const string Call = "            let w = g(a, S0.init(), .None)\n";
    private const string Back = "            return w\n";

    private static readonly int[] Sizes = [16, 32, 64];

    // What names the local: a Constraint, an input, a result, a written clause and a literal's nested function through its capture, `g` first or
    // last, one of an overload pair too; then what reads the contract: a call, its solve alone (the result's Origin has no other bound), a domain
    // that a `where` Type applies, a Function Item's call, its conversion to a Function Type at a local and at an argument, and a Closure's
    // body; last a callee whose own header names a local, and two that each name a local whose initializer calls the other. Fail-before on
    // 155c7149c: each was accepted without the clause, and natives read a dead local; the last was refused with it too, as a closed cycle.
    [Theory]
    [InlineData(Late + Used + ByConstraint)]
    [InlineData(Used + ByConstraint + Late)]
    [InlineData(Late + Used + ByInput)]
    [InlineData(Late + "    let v = g(a, b, S0.init(), .None)\n    let w: ref/i32 during v = v\n" + ByInput)]
    [InlineData(Late + Other + Used + ByConstraint)]
    [InlineData(Used + ByConstraint + Other + Late)]
    [InlineData(Used + ByInput + Late)]
    [InlineData(Late + Used + "    func inner() -> Option<ref/i32 during w> => .None\n")]
    [InlineData(Late + Used + "    func inner(u: ref/i32 during s) -> i32\n        origin w outlives s\n        return 0\n")]
    [InlineData(Late + Used + "    let c = func [w] (n: i32) -> i32\n        func inner<U>(u: U) -> i32\n            U is (ref/i32 during w)\n            return 0\n        return w@follow\n")]
    [InlineData("    func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n        X is KV\n        return x\n    let w = g(a, S0.init(), .None)\n" + ByConstraint)]
    [InlineData("    func g<X, T>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: T) -> ref/i32 during r\n        X is KV\n        T is Option<X.(KV).View(q, r)>\n        return x\n    let e: Option<i32> = .None\n    let w = g(a, b, S0.init(), e)\n" + ByConstraint)]
    [InlineData(Late + "    let f = g<S0>\n    let w = f(a, b, S0.init(), .None)\n" + ByConstraint)]
    [InlineData(Late + "    let f: (ref/i32 during a, ref/i32 during b, S0, Option<i32>) -> ref/i32 during b = g<S0>\n    let w = f(a, b, S0.init(), .None)\n" + ByConstraint)]
    [InlineData(Late + "    func ap(x: ref/i32, y: ref/i32, f: (ref/i32 during x, ref/i32 during y, S0, Option<i32>) -> ref/i32 during y) -> ref/i32 during y => f(x, y, S0.init(), .None)\n    let w = ap(a, b, g<S0>)\n" + ByConstraint)]
    [InlineData(Late + "    let c = func [] (x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during b => g(x, y, S0.init(), .None)\n    let w = c(a, b)\n" + ByConstraint)]
    [InlineData("    let v = b\n    func g<X>(x: ref/i32 during q, y: ref/i32 during r, z: Option<ref/i32 during v>, o: X, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n        X is KV\n        return x\n    let w = g(a, b, .None, S0.init(), .None)\n" + ByConstraint)]
    [InlineData("    let v: ref/i32 during b = gb(a, b, S0.init(), .None, .None)\n    let w: ref/i32 during b = ga(a, b, S0.init(), .None, .None)\n    func ga<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>, n: Option<ref/i32 during v>) -> ref/i32 during r\n        X is KV\n        return x\n    func gb<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>, n: Option<ref/i32 during w>) -> ref/i32 during r\n        X is KV\n        return x\n")]
    public void AnEarlyUseOwesTheWholeContract(string body)
    {
        var source = $"{Viewed}func k(a: ref/i32, b: ref/i32) -> ref/i32 during b\nREL{body}    return w\npublic func main() => ()\n";
        Assert.StartsWith("Unproven", MirBorrowsTest.Records(source.Replace("REL", string.Empty)));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source.Replace("REL", "    origin a outlives b\n")));
    }

    // SPEC 15.3.4, 7.7.1, 23.1.2 (PLAN G2869): a header that names what its evaluating construct has not bound yet, a Pattern or `for` binding, a
    // local whose Type comes from one, or a parameter whose Type its literal's position gives, has an input or a result without a Type until
    // then, and no clause list is stated over it: the domain that the late Type applies is owed by a call after and before the function's
    // statement, a Function Item's call, its conversion, the solve alone and a call in an early body, and the body assumes it. Fail-before on
    // 155c7149c and on the first form of this unit: accepted without the clause, or, used before the statement, refused with it too.
    [Theory]
    [InlineData(Arm + By + Call + Back + Else)]
    [InlineData(Arm + Call + By + Back + Else)]
    [InlineData(Arm + By + "            let f = g<S0>\n            let w = f(a, S0.init(), .None)\n" + Back + Else)]
    [InlineData(Arm + By + "            let f: (ref/i32 during a, S0, Option<i32>) -> ref/i32 during b = g<S0>\n            let w = f(a, S0.init(), .None)\n" + Back + Else)]
    [InlineData(Arm + "            func g<X>(x: ref/i32 during q, o: X) -> (ref/i32 during it, Option<X.(KV).View(q, it)>)\n                X is KV\n                return (x, .None)\n            return g(a, S0.init()).0\n" + Else)]
    [InlineData(Arm + "            func g<X>(x: ref/i32 during q, o: X, m: Option<(ref/i32 during it, X.(KV).View(q, r))>) -> ref/i32 during r\n                X is KV\n                return x\n            let w: ref/i32 during b = g(a, S0.init(), .None)\n" + Back + Else)]
    [InlineData(Arm + By + Call + "            func inner(u: Option<ref/i32 during w>) -> i32 => 0\n" + Back + Else)]
    [InlineData(Arm + "            let v = it\n            func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, v)>) -> ref/i32 during v\n                X is KV\n                return x\n" + Call + Back + Else)]
    [InlineData(Arm + "            func h() -> ref/i32 during it => $abort(\"none\")\n            let v = h()\n            func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, v)>) -> ref/i32 during v\n                X is KV\n                return x\n" + Call + Back + Else)]
    [InlineData(Arm + "            func h(c: ref/i32 during it, d: ref/i32 during a) -> ref/i32 during it\n                func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, c)>) -> ref/i32 during c\n                    X is KV\n                    return x\n                return g(d, S0.init(), .None)\n            return h(it, a)\n" + Else)]
    [InlineData("func k(a: ref/i32, b: ref/i32, e: Array<ref/i32 during b>) -> ref/i32 during b\nREL    for it in e@move\n        func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, it)>) -> ref/i32 during it\n            X is KV\n            return x\n        return g(a, S0.init(), .None)\n    return b\n")]
    [InlineData("func run(f: (ref/i32, ref/i32) -> i32) -> i32 => 0\nfunc k(a: ref/i32, b: ref/i32) -> i32\n    return run(func [] (x, y) -> i32\n        func g<X>(p: ref/i32 during q, o: X, m: Option<X.(KV).View(q, y)>) -> ref/i32 during y\n            X is KV\n            return p\n        let z: ref/i32 during y = g(x, S0.init(), .None)\n        return z@follow\n    )\n")]
    [InlineData("func run(f: (ref/i32, ref/i32) -> i32) -> i32 => 0\nfunc k(a: ref/i32, b: ref/i32) -> i32\n    return run(func [] (x, y) -> i32\n        let z: ref/i32 during y = g(x, S0.init(), .None)\n        func g<X>(p: ref/i32 during q, o: X, m: Option<X.(KV).View(q, y)>) -> ref/i32 during y\n            X is KV\n            return p\n        return z@follow\n    )\n")]
    public void AUseOwesTheDomainOfATypeThatItsConstructGivesLate(string program)
        => AssertOwed(program, program.Contains("run(func", StringComparison.Ordinal) ? program.Replace("g(x,", "g(y,") : program);

    // SPEC 8.2.3 (PLAN G2869): a local written at a Type that a premise identifies has that Type wherever it is read, also where a signature names
    // the local before its declaration binds. Fail-before on this unit's first form: each was accepted without the clause or refused with it.
    [Theory]
    [InlineData("func k<T>(a: ref/i32, b: ref/i32, t: T) -> ref/i32 during b\nREL    T is (ref/i32 during b)\n    let w: T = t\n    func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, w)>) -> ref/i32 during w\n        X is KV\n        return x\n    return g(a, S0.init(), .None)\n")]
    [InlineData("contract Src\n    associate Item\nfunc k<Z>(a: ref/i32, b: ref/i32, z: Z, t: Z.(Src).Item) -> ref/i32 during b\nREL    Z is Src\n    Z.(Src).Item is (ref/i32 during b)\n    let w: Z.(Src).Item = t\n    func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, w)>) -> ref/i32 during w\n        X is KV\n        return x\n    return g(a, S0.init(), .None)\n")]
    [InlineData("func k<T>(a: ref/i32, b: ref/i32, t: T) -> ref/i32 during b\nREL    T is (ref/i32 during b)\n    let w: T = t\n    let v = g(a, S0.init(), .None)\n    func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, w)>) -> ref/i32 during w\n        X is KV\n        return x\n    func inner(u: Option<ref/i32 during v>) -> i32 => 0\n    return v\n")]
    [InlineData("func k<T>(a: ref/i32, b: ref/i32, t: T) -> ref/i32 during b\nREL    T is (ref/i32 during b)\n    let w: T = t\n        origin w outlives b\n    func g<X>(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, w)>) -> ref/i32 during w\n        X is KV\n        return x\n    return g(a, S0.init(), .None)\n")]
    [InlineData("func k<T>(a: ref/i32, b: ref/i32, t: T) -> ref/i32 during b\nREL    T is (ref/i32 during b)\n    let w: T = t\n    func inner<U>(u: U) -> i32\n        U is (ref/i32 during w)\n        return 0\n    let r: ref/i32 during w = a\n    return r\n")]
    public void AWrittenLocalHasTheTypeItsPremisesGive(string program) => AssertOwed(program, program);

    // The same at the other levels, where USE is what proves the clause or not: a function nested in a nested one, a root function before and after
    // the top-level local, a function's call of itself, and a nested one under an enclosing signature's own domain, which its body assumes in
    // the direction it states. Fail-before on 155c7149c: each was accepted either way. Then an early constructor, requirement and override use, whose
    // clauses the Container ranks state, and a constructor whose input names a slot of its receiver (accepted either way on ea3d85eb7 and 8397532ce).
    [Theory]
    [InlineData("func k(a: ref/i32, b: ref/i32) -> i32\n    func h(c: ref/i32, d: ref/i32) -> ref/i32 during d\nUSE        func g<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n            X is KV\n            return x\n        let v = g(c, d, S0.init(), .None)\n        func inner(u: Option<ref/i32 during v>) -> i32 => 0\n        return v\n    return 0\npublic func main() => ()\n", "", "        origin c outlives d\n")]
    [InlineData(Root + Top, "x", "y")]
    [InlineData(Top + Root, "x", "y")]
    [InlineData("func k<X>(a: ref/i32 during q, b: ref/i32 during r, c: ref/i32, o: X, n: i32, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n    X is KV\n    if n == 0 => return a\n    let w = k(USE, b, c, S0.init(), 0, .None)\n" + ByConstraint + "    return w\npublic func main() => ()\n", "c", "a")]
    [InlineData("func k<X>(a: ref/i32, b: ref/i32, o: X, m: Option<X.(KV).View(USE)>) -> ref/i32 during b\n    X is KV\n" + Late + Used + ByConstraint + "    return w\npublic func main() => ()\n", "b, a", "a, b")]
    [InlineData("struct Bx {s}\n    public let v: ref/i32 during s\n    public init(x: ref/i32 during q, y: ref/i32 during s)\n        origin q outlives s\n        self.v = x\nfunc k(a: ref/i32, b: ref/i32) -> ref/i32 during b\n    let w = Bx.init(USE, b)\n    func inner(u: Option<ref/i32 during w.s>) -> i32 => 0\n    return w.v\npublic func main() => ()\n", "a", "b")]
    [InlineData("contract Rq\n    func rq(self: ref/Self, x: ref/i32 during q, y: ref/i32 during r) -> ref/i32 during r\n        origin q outlives r\nfunc k<T>(t: ref/T, a: ref/i32, b: ref/i32) -> ref/i32 during b\n    T is Rq\n    let w = t.rq(USE, b)\n    func inner(u: Option<ref/i32 during w>) -> i32 => 0\n    return w\npublic func main() => ()\n", "a", "b")]
    [InlineData("open struct K\n    public init() => ()\n    public virtual func pick(self: objref/Self, x: ref/i32 during q, y: ref/i32 during r) -> ref/i32 during r\n        origin q outlives r\n        return x\nstruct D : K\n    public init() : base() => ()\n    override func pick(self: objref/Self, x: ref/i32, y: ref/i32) -> ref/i32 => x\nfunc k(d: objref/D, a: ref/i32, b: ref/i32) -> ref/i32 during b\n    let w = d.pick(USE, b)\n    func inner(u: Option<ref/i32 during w>) -> i32 => 0\n    return w\npublic func main() => ()\n", "a", "b")]
    [InlineData("struct Keep<X> {t}\n    X is KV\n    public let o: X\n    public let v: ref/i32 during t\n    public init(x: ref/i32 during q, o: X, m: Option<X.(KV).View(q, self.t)>)\n        self.o = o@move\n        self.v = x\nfunc k(a: ref/i32, b: ref/i32) -> ref/i32 during b\n    let w: Keep<S0> during b = Keep<S0>.init(USE, S0.init(), .None)\n    return w.v\npublic func main() => ()\n", "a", "b")]
    public void AnEarlyUseOwesTheWholeContractAtEachLevel(string program, string bad, string good)
    {
        Assert.StartsWith("Unproven", MirBorrowsTest.Records(Viewed + program.Replace("USE", bad)));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(Viewed + program.Replace("USE", good)));
    }

    // SPEC 23.1.2 (PLAN G2869): an implementing member whose input or result names no Type has failed there, for good: the comparison reads that
    // failure and records no limit at the Contract's requirement; a failed input's match is an Error on which the clause rests. Fail-before on this unit's 5e284341a: one Unsupported_Kd there in the first two.
    [Theory]
    [InlineData("", "func a(self: ref/Self) -> Missing => $abort(\"none\")", "func a(self: ref/Self) -> i32", "UnprovenConstraint_Kd Self is Rq; UnresolvedBinding_Kd Missing")]
    [InlineData("    associate Z is i32\n", "func a(self: ref/Self) -> Missing => $abort(\"none\")", "associate Z\n    func a(self: ref/Self) -> Z", "UnprovenConstraint_Kd Self is Rq; UnresolvedBinding_Kd Missing")]
    [InlineData("", "func a(self: ref/Self, x: Missing) => ()", "func a(self: ref/Self, x: i32)", "UnresolvedBinding_Kd Missing")]
    public void AFailedHeaderIsNoLimitOfItsRequirement(string binding, string member, string requirement, string expected)
    {
        var records = MirBorrowsTest.Records($"contract Rq\n    {requirement}\nstruct S\n    Self is Rq\n{binding}    public {member}\npublic func main() => ()\n");
        Assert.Equal(expected, records);
    }

    // A signature's clauses are stated once and every later read takes them: over n functions, each naming the local before it, whose initializer
    // calls the function before it, the relations' steps and the signatures' walks grow linearly in n, and a second Bind allocates nothing.
    [Fact]
    public void ReadsOfStatedClausesTakeWorkLinearInTheUses()
    {
        long[] steps = [.. Sizes.Select(static n => CompilationTestHelper.BindSuccess(Chain(n)).Binding.RelationVisitWork)];
        long[] walks = [.. Sizes.Select(static n => (long)CompilationTestHelper.BindSuccess(Chain(n)).Binding.SignatureWalkWork)];
        Assert.True(steps[0] > 0 && MirBorrowsTest.Grows(steps, 2), $"relation {string.Join(", ", steps)}");
        Assert.True(walks[0] > 0 && MirBorrowsTest.Grows(walks, 2), $"signature {string.Join(", ", walks)}");
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void ReadsOfStatedClausesReuseTheirStorage()
    {
        var c = CompilationTestHelper.BindSuccess(Chain(16));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }

    // `invalid` is refused for its relation without `k`'s clause at REL, and `valid` is accepted with it.
    private static void AssertOwed(string invalid, string valid)
    {
        Assert.StartsWith("Unproven", MirBorrowsTest.Records($"{Viewed}{invalid.Replace("REL", string.Empty)}public func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Viewed}{valid.Replace("REL", "    origin a outlives b\n")}public func main() => ()\n"));
    }

    private static string Chain(int count)
        => $"{Viewed}func k(a: ref/i32, b: ref/i32) -> ref/i32 during b\n    origin a outlives b\n    let w0 = b\n" + string.Concat(Enumerable.Range(1, count).Select(static i =>
            $"    func g{i}<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>, z: Option<ref/i32 during w{i - 1}>) -> ref/i32 during r\n        X is KV\n        return x\n" +
            $"    let w{i} = g{i}(a, b, S0.init(), .None, .None)\n")) + $"    return w{count}\npublic func main() => ()\n";
}
