// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class FunctionItemCallableTest
{
    [Theory]
    [InlineData("StoredShared", "func invoke<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(41)\nlet item = inc\nrequire invoke(item@ref) == 42 else => $abort(\"stored\")")]
    [InlineData("TemporaryShared", "func invoke<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(41)\nrequire invoke(inc) == 42 else => $abort(\"temporary\")")]
    [InlineData("Exclusive", "func invoke<F>(f: uniq/F) -> i32\n    F is Callable<uniq, (i32) -> i32>\n    let first = f(40)\n    return f(first)\nvar item = inc\nrequire invoke(item@uniq) == 42 else => $abort(\"exclusive\")")]
    [InlineData("Owner", "func invoke<F>(f: F) -> i32\n    F is Callable<owner, (i32) -> i32>\n    return f@move(41)\nlet item = inc\nrequire invoke(item) == 42 and invoke(inc) == 42 and item(0) == 1 else => $abort(\"owner\")")]
    [InlineData("Forward", "func invoke<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(41)\nfunc forward<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return invoke(f)\nlet item = inc\nrequire forward(item@ref) == 42 else => $abort(\"forward\")")]
    [InlineData("Distinct", "func dec(value: i32) -> i32 => value - 1\nfunc invoke<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(41)\nrequire invoke(inc) == 42 and invoke(dec) == 40 else => $abort(\"identity\")")]
    [InlineData("Qualified", "group G\n    public func answer(value: i32) -> i32 => value + 1\nfunc invoke<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(41)\nrequire invoke(G.answer) == 42 else => $abort(\"qualified\")")]
    [InlineData("OptionArgument", "let option = Option.Some(inc)\nmatch option\n    .Some(let f) => require f(41) == 42 else => $abort(\"option\")\n    .None => $abort(\"none\")")]

    // A local function's argument is a local function or a Closure of the caller, whose own context an instance of the callee keeps apart from its own.
    [InlineData("LocalArgument", "func run(p: i32) -> i32\n    func same<T>(x: T) -> T => x@move\n    func apply<F>(f: F, x: i32) -> i32\n        F is Callable<(i32) -> i32> and Copy\n        let both = (same<i32>, f)\n        let a = both.0\n        let b = both.1\n        return a(x) + b(x) * 10\n    return apply(same<i32>, p) + apply(func [p] (y: i32) -> i32 => y + p, p) * 100\nrequire run(2) == 4222 else => $abort(\"local\")")]
    [InlineData("LocalMethodArgument", "struct Box<T>\n    T is Copy\n    public let v: T\n    public init(v: T) => self.v = v\n    public func each<F>(self: ref/Self, f: F) -> i32\n        F is Callable<(T) -> i32>\n        return f(self.v)\n    public func run(self: ref/Self, n: i32) -> i32\n        func inner<G>(g: G, v: T) -> i32\n            G is Callable<(T) -> i32>\n            return g(v)\n        return self.each(func [n] (x: T) -> i32 => n) + inner(func [n] (x: T) -> i32 => n * 10, self.v)\nrequire Box.init(true).run(3) == 33 and Box.init(5).run(4) == 44 else => $abort(\"method\")")]
    public void GenericCallsKeepTheItemAndReceiverContract(string name, string body)
        => ScalarEmissionTest.EmitFixture("FunctionItemCallable" + name, "func inc(value: i32) -> i32 => value + 1\n" + body, string.Empty);

    // SPEC 7.7.5, 15.6: a function handed its own Closure is one instance for each Closure Type; what a local function gives back keeps the Loan of
    // what it was given.
    [Theory]
    [InlineData("func times<F>(n: i32, f: F) -> i32\n    F is Callable<() -> i32> and Copy\n    if n == 0 => return 0\n    return f() + times(n - 1, func [f] () -> i32 => f() + 1)\n", "")]
    [InlineData("func k(n: i32) -> i32\n    func pass<F, T>(f: F, x: T) -> T\n        F is Callable<(T) -> T>\n        return f(x@move)\n    func same<T>(x: T) -> T => x@move\n    let v = n\n    let r = pass(same<ref/i32>, v@ref)\n    return r@follow\n", "")]
    [InlineData("func k(n: i32) -> i32\n    func pass<F, T>(f: F, x: T) -> T\n        F is Callable<(T) -> T>\n        return f(x@move)\n    func same<T>(x: T) -> T => x@move\n    let r = do\n        let v = n\n        exit pass(same<ref/i32>, v@ref)\n    return r@follow\n", "ComparisonLoanConflict_Kd: let v = n")]
    public void ALocalFunctionArgumentKeepsItsOwnContext(string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(source, source + "public func main() => ()\n", records);

    [Theory]
    [InlineData("(bool) -> i32")]
    [InlineData("(i32) -> bool")]
    [InlineData("(i32, i32) -> i32")]
    [InlineData("(ref/i32) -> i32")]
    public void CallableEvidenceKeepsTheCompleteSignature(string signature)
    {
        var c = MinimalEmissionTest.Analyze("func inc(value: i32) -> i32 => value + 1\nfunc accept<F>(f: ref/F)\n    F is Callable<" + signature + ">\n    return\naccept(inc)");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, static x => x.Failure == BindingRequirement.NoApplicableCandidate);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("let item = inc\ninvoke(item)")]
    [InlineData("invoke(inc)")]
    public void AnExclusiveParameterStillNeedsExplicitAcquisition(string call)
    {
        var c = MinimalEmissionTest.Analyze("func inc(value: i32) -> i32 => value + 1\nfunc invoke<F>(f: uniq/F) -> i32\n    F is Callable<uniq, (i32) -> i32>\n    return f(41)\n" + call);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmItemConstraintAndInstancePlansAllocateNothing()
    {
        const string Source = "func inc(value: i32) -> i32 => value + 1\nfunc invoke<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(41)\nrequire invoke(inc) == 42 else => $abort(\"item\")";
        var c = MinimalEmissionTest.Analyze(Source);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
