// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.5.4, 15.6.1 (PLAN G2869): a use reads the whole contract of what it calls: the domain of its Types is owed there.
public partial class AssociatedOriginDomainTest
{
    private static readonly int[] Sizes = [16, 32, 64];

    // A constructor whose input names a slot of its receiver, where USE is what proves the clause or not (accepted either way on ea3d85eb7 and
    // 8397532ce).
    [Theory]
    [InlineData("struct Keep<X> {origin t}\n    X is KV\n    public let o: X\n    public let v: ref{t}/i32\n    public init(x: ref{origin q}/i32, o: X, m: Option<X.(KV).View{q, self.t}>)\n        self.o = o@move\n        self.v = x\nfunc k(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let w: Keep<S0>{b} = Keep<S0>.init(USE, S0.init(), .None)\n    return w.v\npublic func main() => ()\n", "a", "b")]
    public void AConstructorsUseOwesTheDomainAtItsReceiversSlot(string program, string bad, string good)
    {
        Assert.StartsWith("Unproven", MirBorrowsTest.Records(Viewed + program.Replace("USE", bad)));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(Viewed + program.Replace("USE", good)));
    }

    // The use stands before the statement of the function that it calls. Without `k`'s clause the call takes an r that a outlives, so w does not outlive b.
    [Fact]
    public void AUseBeforeItsCalleesStatementOwesTheDomain()
        => AssertOwed(Viewed + "func k(a: ref/i32, b: ref/i32) -> ref{b}/i32\nREL    let w = g(a, b, S0.init(), .None)\n    func g<X>(x: ref{origin q}/i32, y: ref{origin r}/i32, o: X, m: Option<X.(KV).View{q, r}>) -> ref{r}/i32\n        X is KV\n        return x\n    return w\n", "w");

    // SPEC 8.2.3: a local written at a Type that a premise identifies has that Type, also where its name stands for an Origin.
    [Theory]
    [InlineData("func k<T>(a: ref/i32, b: ref/i32, t: T) -> ref{b}/i32\nREL    T is (ref{b}/i32)\n    let w: T = t\n    let r: ref{w}/i32 = a\n    return r\n")]
    [InlineData("contract Src\n    associate Item\nfunc k<Z>(a: ref/i32, b: ref/i32, z: Z, t: Z.(Src).Item) -> ref{b}/i32\nREL    Z is Src\n    Z.(Src).Item is (ref{b}/i32)\n    let w: Z.(Src).Item = t\n    let r: ref{w}/i32 = a\n    return r\n")]
    public void AWrittenLocalHasTheTypeItsPremisesGive(string program) => AssertOwed(program, "a");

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

    // Reading the stated clauses of n functions, each called by the local after it, is linear work: the relations' steps and the signatures'
    // walks grow linearly in n, and a second Bind allocates nothing.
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

    // The program is refused at `place` alone without the clause at REL, and accepted with it.
    private static void AssertOwed(string program, string place)
    {
        Assert.Equal($"UnprovenOriginRelation_Kd {place}", MirBorrowsTest.Records($"{program.Replace("REL", string.Empty)}public func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{program.Replace("REL", "    origin a outlives b\n")}public func main() => ()\n"));
    }

    private static string Chain(int count)
        => $"{Viewed}func k(a: ref/i32, b: ref/i32) -> ref{{b}}/i32\n    origin a outlives b\n    let w0 = b\n" + string.Concat(Enumerable.Range(1, count).Select(static i =>
            $"    func g{i}<X>(x: ref{{origin q}}/i32, y: ref{{origin r}}/i32, o: X, m: Option<X.(KV).View{{q, r}}>) -> ref{{r}}/i32\n        X is KV\n        return x\n" +
            $"    let w{i} = g{i}(a, b, S0.init(), .None)\n")) + $"    return w{count}\npublic func main() => ()\n";
}
