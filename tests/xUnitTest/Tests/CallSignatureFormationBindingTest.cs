// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class CallSignatureFormationBindingTest
{
    [Theory]
    [InlineData("Box<string>")]
    [InlineData("raw/Box<string>")]
    [InlineData("(Box<string>, i32)")]
    [InlineData("[2 of Box<string>]")]
    [InlineData("() -> Box<string>")]
    public void InvalidSignatureCannotPublishCall(string type)
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take(value: " + type + ") -> " + type + " => value\n    func call(value: " + type + ") => take(value)");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Null(Call(c).CallOf());
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Call(c).CallOf());
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Null(Call(restored).CallOf());
    }

    [Fact]
    public void InvalidEnclosingDeclarationCannotSupplyCallTarget()
    {
        var c = MinimalEmissionTest.Analyze("#Unknown\ngroup Invalid\n    public func take() => ()\ngroup Consumer\n    func call() => Invalid.take()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Null(Call(c).CallOf());
    }

    [Theory]
    [InlineData("Box<i32>")]
    [InlineData("raw/Box<i32>")]
    [InlineData("(Box<i32>, i32)")]
    public void ValidSignaturesRemainCallable(string type)
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take(value: " + type + ") -> " + type + " => value@move\n    func call(value: " + type + ") => take(value@move)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Call(c).CallOf());
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Fact]
    public void GenericSignatureUsesItsDefinitionConstraints()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<U>(value: Box<U>)\n        U is i32\n        ()\n    func call(value: Box<i32>) => take(value@move)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Call(c).CallOf());
    }

    [Fact]
    public void InvalidUnrelatedGroupDoesNotDiscardValidCall()
    {
        var c = MinimalEmissionTest.Analyze("#Unknown\ngroup Invalid\ngroup Consumer\n    func take() => ()\n    func call() => take()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.NotNull(Call(c).CallOf());
    }

    [Fact]
    public void RemovingInvalidContextRestoresSameCallPlan()
    {
        var c = MinimalEmissionTest.Analyze("group Target\n    public func take() => ()\ngroup Consumer\n    func call() => Target.take()");
        Assert.True(c.Binding.Result.IsComplete);
        var call = Call(c);
        var plan = call.CallOf();
        Assert.NotNull(plan);
        c.Kotonoha.AddSource(new SourceDocument("marker.kimi", "#Unknown\ngroup Target"));
        Assert.False(c.Bind().IsComplete);
        Assert.Null(call.CallOf());
        var target = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Target");
        Assert.True(target.RemoveAttribute(Assert.IsType<AttributeKoto>(target.AttributeChain)));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(plan, call.CallOf());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmSignatureChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take(value: raw/Box<i32>) => ()\n    func call(value: raw/Box<i32>) => take(value)");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Call signature formation failed.");
            }
        }));
    }

    // G949 S1-r2's rule (b) (DECISIONS BU-120; SPEC 4.2, 4.4): a SignatureVerdict demand before the proof gate (contractHeadersReady) forms the
    // signature outside the query and counts its walk. A length in a header binds the static it names, with its initializer, before that gate, so
    // the initializer's calls demand their callees' verdicts there: one walk for each demand and none kept. Behind the literal length the same
    // initializer binds with the bodies: one walk for the callee. `G.n` is no constant, so the length alone is refused.
    [Theory]
    [InlineData("Q.one(Q.one(3))", 2)]
    [InlineData("Q.some((1..4).tryResolve(10))", 3)]
    public void APreGateVerdictDemandFormsTheSignatureOutsideTheQuery(string initializer, int demands)
    {
        Assert.Equal((demands, 1), (Walks("G.n", initializer, complete: false), Walks("3", initializer, complete: true)));

        static int Walks(string length, string initializer, bool complete)
        {
            var c = MinimalEmissionTest.Analyze($"group Q\n    public func one(x: i32) -> i32 => x\n    public func some<T>(o: Option<T>) -> i32 => 1\ngroup G\n    public let n: i32 = {initializer}\nstruct S\n    public var a: [{length} of i32]\npublic func main() => ()\n");
            Assert.Equal(complete, c.Bind().IsComplete);
            return c.Binding.SignatureWalkWork;
        }
    }

    // SPEC 5.7, 23.1.2 (PLAN G375): a signature's Type fails with S's inline layout, before the bodies, so neither a call of `mk` nor its Function
    // Item in a body reads an answer kept from before that failure: each rests on the failed declaration, whose record is the one record.
    [Theory]
    [InlineData("let b = mk(2)\n        let c: string = b")]
    [InlineData("let g: (i32) -> S = mk")]
    public void NoSignatureAnswerIsKeptBeforeTheInlineLayoutsFailure(string use)
        => Assert.Equal("1*InvalidInlineLayout_Kd", DiagnosticCorpus.RecordProfile("public struct S\n    public var next: S\npublic group Api\n    public func mk(x: i32) -> S => $abort(\"no\")\n    public func other() -> i32\n        " + use + "\n        return 1\n"));

    private static InvocationKoto Call(Compilation c)
        => Assert.IsType<InvocationKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Consumer").Members.OfType<FunctionKoto>().Single(x => x.Name == "call").ExpressionBody);
}
