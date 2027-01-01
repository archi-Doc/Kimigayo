// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class BorrowedTupleProjectionTest
{
    private const string Counter = "struct Counter\n    public var value: i32 = 1\n";

    [Theory]
    [InlineData("Struct", Counter + "func read(pair: ref/(Counter, bool)) -> i32\n    let item = pair.0@ref\n    return item.value\nlet pair = (Counter.init(), true)\nrequire read(pair@ref) == 1 else => $abort(\"value\")")]
    [InlineData("Tuple", "func read(pair: ref/((i32, bool), bool)) -> i32\n    let item = pair.0@ref\n    return item.0\nlet pair: ((i32, bool), bool) = ((42, true), false)\nrequire read(pair@ref) == 42 else => $abort(\"value\")")]
    [InlineData("Array", "func read(pair: ref/([2 of i32], bool)) -> i32\n    let item = pair.0@ref\n    return item[0] + item[1]\nlet pair: ([2 of i32], bool) = ([20, 22], true)\nrequire read(pair@ref) == 42 else => $abort(\"value\")")]
    [InlineData("Exclusive", Counter + "func change(pair: uniq/(Counter, bool))\n    let item = pair.0@uniq\n    item.value += 41\nvar pair = (Counter.init(), true)\nchange(pair@uniq)\nrequire pair.0.value == 42 else => $abort(\"value\")")]
    [InlineData("Returned", Counter + "func first(pair: ref/(Counter, bool)) -> ref{pair}/Counter => pair.0@ref\nlet pair = (Counter.init(), true)\nlet item = first(pair@ref)\nrequire item.value == 1 else => $abort(\"value\")")]
    [InlineData("Implicit", Counter + "func value(item: ref/Counter) -> i32 => item.value\nfunc read(pair: ref/(Counter, bool)) -> i32 => value(pair.0)\nrequire read((Counter.init(), true)) == 1 else => $abort(\"value\")")]
    [InlineData("Padding", "func read(pair: ref/(bool, (i64, i32), u8)) -> i64\n    let item = pair.1@ref\n    return item.0\nlet pair: (bool, (i64, i32), u8) = (true, (42, 7), 255)\nrequire read(pair@ref) == 42 else => $abort(\"offset\")")]
    [InlineData("LastUse", Counter + "func change(pair: uniq/(Counter, bool))\n    let item = pair.0@uniq\n    item.value += 41\n    pair.1 = false\nvar pair = (Counter.init(), true)\nchange(pair@uniq)\nrequire pair.0.value == 42 and not pair.1 else => $abort(\"value\")")]
    [InlineData("StoredReference", Counter + "let counter = Counter.init()\nlet pair = (counter@ref, true)\nlet view = pair@ref\nlet item = view.0@follow@ref\nrequire item.value == 1 else => $abort(\"value\")")]
    [InlineData("StoredReferenceOutlivesWrapper", Counter + "let counter = Counter.init()\nlet item = label work: do\n    let pair = (counter@ref, true)\n    let view = pair@ref\n    exit to work view.0@follow@ref\nrequire item.value == 1 else => $abort(\"value\")")]
    public void ExecutesStoredElementBorrows(string name, string source)
        => ScalarEmissionTest.EmitFixture("BorrowedTupleProjection" + name, source, string.Empty);

    [Theory]
    [InlineData(Counter + "func change(pair: ref/(Counter, bool))\n    let item = pair.0@uniq\n    item.value = 42")]
    [InlineData("func change(pair: ref/((i32, bool), bool))\n    let item = pair.0@uniq\n    item.0 = 42")]
    [InlineData(Counter + "var counter = Counter.init()\nlet pair = (counter@ref, true)\nlet view = pair@ref\nlet item = view.0@follow@uniq\nitem.value = 42")]
    [InlineData(Counter + "var counter = Counter.init()\nlet pair = (counter@uniq, true)\nlet view = pair@ref\nlet item = view.0@follow@uniq\nitem.value = 42")]
    [InlineData(Counter + "func bump(c: uniq/Counter)\n    c.value += 1\nvar counter = Counter.init()\nlet pair = (counter@uniq, true)\nlet view = pair@ref\nbump(view.0)")]
    public void RejectsExclusiveProjectionThroughSharedReceiver(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void RetainsOwnerLifetime()
    {
        var c = MinimalEmissionTest.Analyze(Counter + "var pair = (Counter.init(), true)\nlet view = pair@ref\nlet item = view.0@ref\npair = (Counter.init(), false)\nlet value = item.value");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData(Counter + "func first(pair: ref/(Counter, bool)) -> ref{pair}/Counter => pair.0@ref\nlet item = first((Counter.init(), true))\nlet value = item.value")]
    [InlineData(Counter + "func bad(pair: uniq/(Counter, bool))\n    let item = pair.0@ref\n    let other = pair.0@uniq\n    other.value = 9\n    let value = item.value")]
    [InlineData(Counter + "var counter = Counter.init()\nlet pair = (counter@ref, true)\nlet view = pair@ref\nlet item = view.0@follow@ref\ncounter = Counter.init()\nlet value = item.value")]
    public void RejectsEscapesConflictsAndImplicitMoves(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // The implicit move of a borrowed Tuple's element is SPEC 3.5's error, Binding's TransferRequired_Kd (R6-check H1, DECISIONS BU-84).
    [Fact]
    public void AnImplicitMoveOfABorrowedElementIsBindingsRecord()
    {
        var c = MinimalEmissionTest.Analyze(Counter + "func bad(pair: ref/(Counter, bool))\n    let moved = pair.0");
        Assert.Equal([(DiagnosticCode.TransferRequired_Kd, "pair.0")], c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void ProjectionDoesNotDestroyTheParent()
    {
        const string Source = "struct Counter\n    public var value: i32 = 42\n    drop => Console.writeLine(\"drop\")\nfunc read(pair: ref/(Counter, bool)) -> i32\n    let item = pair.0@ref\n    return item.value\nlet pair = (Counter.init(), true)\nrequire read(pair@ref) == 42 else => $abort(\"value\")\nConsole.writeLine(\"read\")";
        ScalarEmissionTest.EmitFixture("BorrowedTupleProjectionCleanup", Source, "read\ndrop\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ReloadAndWarmAnalysisPreserveLocalReborrowAncestry()
    {
        const string Source = "func change(pair: uniq/((i32, bool), bool))\n    let item = pair.0@uniq\n    item.0 += 41\n    pair.1 = false\nvar pair: ((i32, bool), bool) = ((1, true), true)\nchange(pair@uniq)\nrequire pair.0.0 == 42 and not pair.1 else => $abort(\"value\")";
        var original = ScalarEmissionTest.EmitFixture("BorrowedTupleProjectionNestedUpdate", Source, string.Empty);
        var c = MinimalEmissionTest.Analyze(Source);
        c = CompilationTestHelper.Reload(c);
        for (var i = 0; i < 2; i++)
        {
            Assert.True(c.Bind().IsComplete);
            Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
            Assert.True(c.Analyze().IsVerified);
            using var output = new StringWriter();
            Assert.True(c.Generate(output), MinimalEmissionTest.Describe(c));
            Assert.Equal(original, output.ToString());
        }

        var bytes = AllocationMeasurement.Measure(() =>
        {
            c.Analyze();
            c.Generate(TextWriter.Null);
        });
        Assert.Equal(0, bytes);
    }

    // SPEC 15.6, 16.3.2 (PLAN G3048, G4145): what a part had borrowed is changed once the part is used no more, was moved out, or is about to be replaced.
    [Theory]
    [InlineData("Other", "var x = 7\nlet t = (x@ref, 5)\nshow(t.0)\nx = 9\nConsole.writeLine(\"\\(t.1) \\(x)\")", "7\n5 9\n")]
    [InlineData("Back", "var x = 7\ndo\n    var t = (Guard.init(x@uniq), 5)\n    finish(t.0@move)\n    x += 10\n    t.0 = Guard.init(x@uniq)\nConsole.writeLine(\"\\(x)\")", "finish\ndrop 107\ndrop 217\n217\n")]
    [InlineData("Over", "let o = 1\nvar x = 7\nvar t = (x@ref, 5)\nshow(t.0)\nx = 9\nt.0 = o@ref\ntake(t)", "7\n1 5\n")]
    public void EmitsAPartUsedAlone(string name, string source, string output)
    {
        const string Shapes =
            "func show(r: ref/i32) => Console.writeLine(\"\\(r@follow)\")\nfunc take(t: (ref/i32, i32)) => Console.writeLine(\"\\(t.0@follow) \\(t.1)\")\n" +
            "struct Guard {origin q}\n    let n: uniq{q}/i32\n    public init(n: uniq{q}/i32) => self.n = n\n    drop\n        self.n@follow += 100\n" +
            "        Console.writeLine(\"drop \\(self.n@follow)\")\nfunc finish(g: Guard) => Console.writeLine(\"finish\")\n";
        ScalarEmissionTest.EmitFixture("BorrowedTupleProjectionPart" + name, Shapes + source + "\n", output);
    }
}
