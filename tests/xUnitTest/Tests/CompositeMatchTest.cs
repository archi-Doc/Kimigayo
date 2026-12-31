// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class CompositeMatchTest
{
    private const string NestedCasesMoved = """
        struct Token
            public let id: i32
            public init(id: i32) => self.id = id
            drop => Console.writeLine("drop \(self.id)")
        func make(n: i32) -> Result<Option<Token>, Token>
            if n < 0 => return .Err(Token.init(n))
            return if n == 0 => .Ok(.None) else => .Ok(.Some(Token.init(n)))
        func use(n: i32) => match make(n)
            .Ok(.Some(let t)) => Console.writeLine("\(t.id)")
            .Ok(.None) => Console.writeLine("none")
            .Err(_) => Console.writeLine("err")
        use(1)
        use(0)
        use(-1)
        """;

    [Theory]
    [InlineData("Tuple", "let x: (i32, bool) = (7, true)\nlet y = match x\n    (let n, true) if n > 0 => n\n    (_, _) => 0\nrequire y == 7 else => $abort(\"bad\")")]
    [InlineData("Enum", "enum E<T>\n    A(T)\n    B\nlet x: E<(i32, bool)> = .A((7, true))\nlet y = match x@move\n    .A((let n, true)) if n > 0 => n\n    .A(_) => 0\n    .B => -1\nrequire y == 7 else => $abort(\"bad\")")]
    [InlineData("InactivePayload", "enum E<T>\n    A(T)\n    B\nlet x: E<(i64, bool)> = .B\nlet y = match x@move\n    .A((let n, true)) if n > 0 => 1\n    .A(_) => 2\n    .B => 3\nrequire y == 3 else => $abort(\"bad\")")]
    [InlineData("GuardFalse", "let x: (i32, bool) = (-1, true)\nlet y = match x\n    (let n, true) if n > 0 => 0\n    (let n, _) => n\nrequire y == -1 else => $abort(\"bad\")")]
    [InlineData("BoolBinding", "let x = (true, 3)\nlet y = match x\n    (let b, let n) if b => b\n    (_, _) => false\nrequire y else => $abort(\"bad\")")]
    [InlineData("TwoCandidates", "let x: (i32, i64) = (7, 5)\nlet y = match x\n    (let a, let b) if a == 7 and b == 5 => a\n    (_, _) => 0\nrequire y == 7 else => $abort(\"bad\")")]
    [InlineData("NestedEnum", "enum E<T>\n    A(T)\n    B\nlet x: E<E<(u8, i64)>> = .A(.A((3, 9)))\nlet y = match x@move\n    .A(.A((let n, 9))) if n == 3 => n\n    .A(_) => 0\n    .B => 0\nrequire y == 3 else => $abort(\"bad\")")]
    [InlineData("NestedCases", "func text(x: Result<Option<bool>, i32>) -> i32 => match x\n    .Ok(.Some(true)) => 1\n    .Err(_) => 4\n    .Ok(.None) => 3\n    .Ok(.Some(false)) => 2\nrequire text(.Ok(.Some(true))) == 1 and text(.Ok(.Some(false))) == 2 and text(.Ok(.None)) == 3 and text(.Err(9)) == 4 else => $abort(\"bad\")")]
    [InlineData("Wide", "let x: (u8, u128) = (3, 340282366920938463463374607431768211455)\nlet y = match x\n    (3, let n) => n\n    (_, _) => 0\nrequire y == 340282366920938463463374607431768211455 else => $abort(\"bad\")")]
    [InlineData("GuardEffects", "func check(n: i32) -> bool\n    Console.writeLine(\"guard\")\n    return n > 0\nlet x = (-1, true)\nlet y = match x\n    (let n, false) if check(n) => 1\n    (let n, true) if check(n) => 2\n    (_, _) => 3\nrequire y == 3 else => $abort(\"bad\")")]
    [InlineData("ArrayTuple", "let a: [2 of (i32, bool)] = [(2, true), (3, false)]\nvar total = 0\nfor item in a@move\n    match item\n        (let n, _) => total += n\nrequire total == 5 else => $abort(\"bad\")")]
    [InlineData("ArrayUnit", "let a: [3 of ()] = [(), (), ()]\nvar total = 0\nfor item in a@move\n    total += 1\nrequire total == 3 else => $abort(\"bad\")")]
    [InlineData("EmptyArray", "let a: [0 of (i32, bool)] = []\nfor item in a\n    $abort(\"bad\")")]
    [InlineData("GuardTransfer", "func f() -> i32\n    match (7, true)\n        (let n, _) if (return n) => ()\n        (_, _) => ()\n    return 0\nrequire f() == 7 else => $abort(\"bad\")")]
    [InlineData("Snapshot", "var values: [2 of (i32, bool)] = [(2, true), (3, false)]\nvar sum = 0\nfor item in values@move\n    values = [(9, false), (9, false)]\n    match item\n        (let n, _) => sum += n\nrequire sum == 5 else => $abort(\"bad\")")]
    [InlineData("WholeBinding", "let x = (7, true)\nlet y = match x\n    let whole => whole\nmatch y\n    (7, true) => ()\n    (_, _) => $abort(\"bad\")")]
    [InlineData("AlignedEnum", "enum E\n    A(u8, u128, u16)\n    B\nlet value: E = .A(3, 340282366920938463463374607431768211455, 9)\nmatch value@move\n    .A(let a, let b, let c)\n        require a == 3 and b == 340282366920938463463374607431768211455 and c == 9 else => $abort(\"bad\")\n    .B => $abort(\"bad\")")]
    public void NativePatterns(string name, string source)
    {
        ScalarEmissionTest.EmitFixture("CompositePattern" + name, source + "\nConsole.writeLine(\"ok\")", name == "GuardEffects" ? "guard\nok\n" : "ok\n");
    }

    // SPEC 14.8.4, 15.1.6: what a match takes apart is destroyed once, whichever of its nested Cases holds it.
    [Fact]
    public void WhatNestedCasesMoveIsDestroyedOnce()
        => ScalarEmissionTest.EmitFixture("CompositePatternNestedMoved", NestedCasesMoved, "1\ndrop 1\nnone\nerr\ndrop -1\n");

    [Theory]
    [InlineData("func f(x: (i32, bool)) -> i32 => match x\n    (let n, true) if n > 0 => n\n    (_, _) => 0")]
    [InlineData("func f(x: Option<(i32, bool)>) -> i32 => match x\n    .Some((let n, true)) if n > 0 => n\n    .Some(_) => 0\n    .None => -1")]
    [InlineData("func f(x: (i32, i32)) -> i32 => match x\n    (let a, let b) if a > b => a\n    (_, let b) => b")]
    [InlineData("func f(x: ((i32, bool), i32)) -> i32 => match x\n    ((let a, true), let b) if a > b => a\n    (_, _) => 0")]
    [InlineData("func f(x: (string, i32)) -> string => match x@move\n    (let s, _) => s@move")]
    public void OwnedNestedPatternsVerify(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        Assert.True(c.Analyze().IsVerified, string.Join("; ", c.Problems));
    }

    [Theory]
    [InlineData("func f(x: (i32, bool)) => match x\n    (var n, _) if (n = 1) => ()\n    (_, _) => ()")]
    [InlineData("func f(x: (i32, bool)) -> i32 => match x\n    (let n, true) if n > 0 => n")]
    [InlineData("func f(x: Option<(i32, bool)>) => match x\n    .Some((let n, let n)) => ()\n    .None => ()")]
    public void InvalidNestedPatternsAreRejected(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analyze().IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ReloadAndWarmAnalysisPreserveNestedCandidates()
    {
        const string Source = "enum E<T>\n    A(T)\n    B\nlet x: E<(i32, bool)> = .A((7, true))\nmatch x@move\n    .A((let n, true)) if n == 7 => Console.writeLine(\"ok\")\n    .A(_) => ()\n    .B => ()";
        var c = MinimalEmissionTest.Analyze(Source);
        using var original = new StringWriter();
        Assert.True(c.Generate(original), MinimalEmissionTest.Describe(c));
        var restored = Compilation.CreateForTest();
        Assert.True(restored.Prepare(TargetProfile.Windows.Target));
        var tree = restored.Kotonoha;
        Tinyhand.TinyhandSerializer.DeserializeObject(Tinyhand.TinyhandSerializer.Serialize(c.Kotonoha), ref tree);
        Assert.NotNull(tree);
        tree.OnDeserialized(restored);
        Assert.True(restored.Bind().IsComplete);
        restored.Binding.CheckStartup(OutputKind.Application);
        Assert.True(restored.Analyze().IsVerified);
        using var writer = new StringWriter();
        Assert.True(restored.Generate(writer), MinimalEmissionTest.Describe(restored));
        Assert.Equal(original.ToString(), writer.ToString());
        ScalarEmissionTest.WriteFixture("CompositePatternReload", writer.ToString(), "ok\n");
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Analyze()));
        var written = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => written &= c.Generate(TextWriter.Null)));
        Assert.True(written);
    }
}
