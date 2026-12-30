// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class ObjectCreationContractTest
{
    private const string Payload = "struct Payload\n    public let number: i32\n    public init(number: i32)\n        Console.writeLine(\"init\")\n        self.number = number\n    drop => Console.writeLine(\"drop\")\n";

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void GetterAcquisitionSurvivesReturnStorageAndCapture(string mode)
    {
        var source = Payload + "struct Source\n    public computed value: Payload\n        get(self: ref/Self)\n            Console.writeLine(\"get\")\n            return Payload.init(7)\n" +
            $"func make() -> {mode}/Payload\n    let source = Source.init()\n    return source.value@{mode}\n" +
            "let result = make()\nlet stored = (result@move, 9)\nlet read = func [stored@move] () -> i32 => stored.0.number + stored.1\n" +
            "require read() == 16 and read() == 16 else => $abort(\"payload\")\nConsole.writeLine(\"done\")";
        NativeAllocationAudit.WriteFixture($"ObjectCreationGetter{mode}", source, 1, 1, 20, "get\ninit\ndone\ndrop\n");
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void IndexOperandIsEvaluatedOnce(string mode)
    {
        var source = "func index() -> i32\n    Console.writeLine(\"index\")\n    return 1\nlet items: [2 of i32] = [3, 7]\n" +
            $"let value = items[index()]@{mode}\nrequire value@follow == 7 else => $abort(\"index\")";
        NativeAllocationAudit.WriteFixture($"ObjectCreationIndex{mode}", source, 1, 1, 20, "index\n");
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void LaterArgumentExitDestroysTheAcquiredObject(string mode)
    {
        var source = Payload + $"func take(value: {mode}/Payload, rest: ()) => $abort(\"unreachable\")\n" +
            $"func run()\n    take(Payload.init(7)@{mode}, (return))\nrun()\nConsole.writeLine(\"done\")";
        NativeAllocationAudit.WriteFixture($"ObjectCreationAbandoned{mode}", source, 1, 1, 20, "init\ndrop\ndone\n");
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void AllocationFailureNamesTheWrittenConversion(string mode)
    {
        var source = $"let first = 7@{mode}\nlet second = 7@{mode}";
        // The second allocation fails after the first object is initialized. Abort promises no unwinding.
        NativeAllocationAudit.WriteFixture($"ObjectCreationAllocationFailure{mode}", source, 2, 0, 40, failAllocation: 2, exit: 1, stderr: "Hello.kimi:2:14: abort KIMI_E_ALLOC: Failed to allocate memory\n");
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void NestedDefaultsKeepTheCreationAbortLocation(string mode)
    {
        var source = $"func inner(value: {mode}/i32 = 7@{mode}) -> {mode}/i32 => value@move\nfunc outer(value: {mode}/i32 = inner()) -> {mode}/i32 => value@move\nlet value = outer()";
        var column = source.IndexOf("7@", StringComparison.Ordinal) + 1;
        NativeAllocationAudit.WriteFixture($"ObjectCreationDefaultFailure{mode}", source, 1, 0, 20, failAllocation: 1, exit: 1, stderr: $"Hello.kimi:1:{column}: abort KIMI_E_ALLOC: Failed to allocate memory\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void CreationsReuseTheirPlans()
    {
        const string Source = "let a = 1@arc\nlet c = 3@obj\nlet d = 4@rc";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }

    // SPEC 13.6.2, 22.1 (DECISIONS R7-M210): an object creation calls its factory with the source's Type as its explicit Type argument,
    // the call's pin's, never a generic name's.
    [Fact]
    public void AnObjectCreationPinsItsSourceType()
    {
        var c = CompilationTestHelper.BindSuccess("func make() -> obj/i32\n    return 7@obj\n");
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>().Select(c.Binding.CreationOf).OfType<InvocationKoto>().Single();
        Assert.Null(call.Method); // A pinned call has no callee (DECISIONS R7-M210).
        Assert.Equal("i32", CompilationTestHelper.PinnedTypes(call));
    }
}
