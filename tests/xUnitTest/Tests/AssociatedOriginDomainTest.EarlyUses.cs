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

    // The same at the other levels, where USE is what proves the clause or not: a function nested in a nested one, a root function before and after
    // the top-level local, a function's call of itself, and a nested one under an enclosing signature's own domain, which its body assumes in
    // the direction it states. Fail-before on 155c7149c: each was accepted either way.
    [Theory]
    [InlineData("func k(a: ref/i32, b: ref/i32) -> i32\n    func h(c: ref/i32, d: ref/i32) -> ref/i32 during d\nUSE        func g<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n            X is KV\n            return x\n        let v = g(c, d, S0.init(), .None)\n        func inner(u: Option<ref/i32 during v>) -> i32 => 0\n        return v\n    return 0\npublic func main() => ()\n", "", "        origin c outlives d\n")]
    [InlineData(Root + Top, "x", "y")]
    [InlineData(Top + Root, "x", "y")]
    [InlineData("func k<X>(a: ref/i32 during q, b: ref/i32 during r, c: ref/i32, o: X, n: i32, m: Option<X.(KV).View(q, r)>) -> ref/i32 during r\n    X is KV\n    if n == 0 => return a\n    let w = k(USE, b, c, S0.init(), 0, .None)\n" + ByConstraint + "    return w\npublic func main() => ()\n", "c", "a")]
    [InlineData("func k<X>(a: ref/i32, b: ref/i32, o: X, m: Option<X.(KV).View(USE)>) -> ref/i32 during b\n    X is KV\n" + Late + Used + ByConstraint + "    return w\npublic func main() => ()\n", "b, a", "a, b")]
    public void AnEarlyUseOwesTheWholeContractAtEachLevel(string program, string bad, string good)
    {
        Assert.StartsWith("Unproven", MirBorrowsTest.Records(Viewed + program.Replace("USE", bad)));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(Viewed + program.Replace("USE", good)));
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

    private static string Chain(int count)
        => $"{Viewed}func k(a: ref/i32, b: ref/i32) -> ref/i32 during b\n    origin a outlives b\n    let w0 = b\n" + string.Concat(Enumerable.Range(1, count).Select(static i =>
            $"    func g{i}<X>(x: ref/i32 during q, y: ref/i32 during r, o: X, m: Option<X.(KV).View(q, r)>, z: Option<ref/i32 during w{i - 1}>) -> ref/i32 during r\n        X is KV\n        return x\n" +
            $"    let w{i} = g{i}(a, b, S0.init(), .None, .None)\n")) + $"    return w{count}\npublic func main() => ()\n";
}
