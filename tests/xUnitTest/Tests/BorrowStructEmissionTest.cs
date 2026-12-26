// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class BorrowStructEmissionTest
{
    private const string Counter = "struct Counter\n    public var value: i32 = 0\n    drop => Console.writeLine(\"drop\")\nfunc add(counter: uniq/Counter, amount: i32)\n    counter.value = counter.value + amount\nfunc borrow(counter: ref/Counter) -> ref/Counter during counter => counter\n";

    [Fact]
    public void Milestone5()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Root, "tests", "milestones", "Milestone5.kimi"));
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join('\n', c.Binding.Issues));
        Assert.True(c.Analysis.IsVerified, "Obligations: " + string.Join('\n', c.Binding.Obligations) + "\n" + MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("BorrowStructMilestone5", source, "Borrowed sum is 55.\nView destroyed; counter is still 55.\nFinal value is 56.\nCounter destroyed.\nDone.\n");
    }

    [Theory]
    [InlineData("Default", "struct S\n    public var value: i32 = 7\n    drop => Console.writeLine(\"drop\")\nlet s = S.init()\nif s.value == 7 => Console.writeLine(\"ok\")", "ok\ndrop\n")]
    [InlineData("Empty", "struct S\n    drop => Console.writeLine(\"drop\")\nlet s = S.init()", "drop\n")]
    [InlineData("Order", "struct S\n    let a: () = ::Kimi.Console.writeLine(\"first\")\n    let b: () = ::Kimi.Console.writeLine(\"second\")\nlet s = S.init()", "first\nsecond\n")]
    public void SynthesizedConstruction(string name, string source, string stdout)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join('\n', c.Binding.Issues));
        ScalarEmissionTest.EmitFixture("BorrowStruct" + name, source, stdout);
    }

    [Theory]
    [InlineData("struct S\n    let n: i32\nlet s = S.init()")]
    [InlineData("struct S\n    let n: i32 = 1\n    init() => ()\nlet s = S.init()")]
    [InlineData("struct S\n    let n: i32 = 1\n    public init(n: i32) => ()\nlet s = S.init()")]
    [InlineData("struct S\n    let n: i32 = true\nlet s = S.init()")]
    public void RejectsInvalidConstruction(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified && !c.Diagnostics.HasSyntaxErrors(c.Kotonoha));
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 6.3.6, 22.1: a construction of a Type without constructors is one Language absence at T.init whose Note names the reason:
    // an own Field without an initializer (related), a Kimi Type whose representation the compiler manages, or a Type that is no
    // structure. Generic Wrapping<T> no longer receives a synthesized constructor that generation cannot lower. A
    // group is no Type: a plain miss without a Note (PLAN G3391: Unsupported_Kd before).
    [Theory]
    [InlineData("struct S\n    let n: i32\nlet s = S.init()", "S.init", "S has no constructor: its Field n has no initializer")]
    [InlineData("open struct Base\n    public var count: i32 = 1\nstruct Leaf: Base\n    public let extra: i32\nlet x = Leaf.init()", "Leaf.init", "Leaf has no constructor: its Field extra has no initializer")]
    [InlineData("enum E\n    A\n    B\nlet e = E.init()", "E.init", "E declares no constructor")]
    [InlineData("let x = Option<i32>.init()", "Option<i32>.init", "Option<i32> declares no constructor")]
    [InlineData("func make<T>() -> i32\n    let x = T.init()\n    return 1\nlet y = make<i32>()", "T.init", "The Type parameter T declares no constructor")]
    [InlineData("func make<T, V>(v: V) -> i32\n    V is i32\n    let x = T.init()\n    return 1\nlet y = make<i32, i32>(1)", "T.init", "The Type parameter T declares no constructor")] // SPEC 8.2.3 (PLAN G3389): V's identity gives T none.
    [InlineData("func make<T>() -> i32\n    T is i32\n    let x = T.init()\n    return 1\nlet y = make<i32>()", "T.init", "i32 declares no constructor")] // SPEC 8.2.3: T is i32 there.
    [InlineData("struct S\n    let n: i32\nfunc make<T>() -> i32\n    T is S\n    let x = T.init()\n    return 1\nlet y = make<S>()", "T.init", "S has no constructor: its Field n has no initializer")] // As S.init.
    [InlineData("let x = Wrapping<i32>.init()", "Wrapping<i32>.init", "Wrapping<i32> is a Kimi Type whose representation the compiler manages")]
    [InlineData("func make<T>() -> Wrapping<T>\n    T is PrimitiveInteger\n    return Wrapping<T>.init()\nlet w = make<i32>()", "Wrapping<T>.init", "Wrapping<T> is a Kimi Type whose representation the compiler manages")]
    [InlineData("let x = Slice<i32>.init()", "Slice<i32>.init", "Slice<i32> is a Kimi Type whose representation the compiler manages")]
    [InlineData("let x = Dictionary<i32, i32>.init()", "Dictionary<i32, i32>.init", "Dictionary<i32, i32> is a Kimi Type whose representation the compiler manages")]
    [InlineData("group G\n    public func k() => ()\nlet x = G.init()", "G.init", "")]
    public void AConstructionWithoutAConstructorIsOneLanguageAbsence(string source, string at, string note)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnresolvedBinding_Kd), DiagnosticCategory.Language, at), (record.Code, record.Category, source.Substring(record.Span!.Value.Start, record.Span.Value.Length)));
        Assert.StartsWith(note, record.Note ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(note.Length != 0, record.Note is not null);
        Assert.Equal(note.Contains("Field", StringComparison.Ordinal) ? "no initializer" : null, record.Related?.SingleOrDefault()?.Label);
    }

    [Theory]
    [InlineData("add(counter@uniq, 1)")]
    [InlineData("finish(counter@move)")]
    [InlineData("counter.value = 99")]
    [InlineData("counter = Counter.init()")]
    public void DestructorKeepsStoredLoanAlive(string statement)
    {
        var milestone = File.ReadAllText(Path.Combine(Repository.Root, "tests", "milestones", "Milestone5.kimi"));
        Assert.Contains("// Mutating or moving counter here", milestone);
        var source = milestone.Replace("// Mutating or moving counter here", statement + "\n        // Mutating or moving counter here");
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("var c = Counter.init()\nlet r = borrow(c@ref)\nadd(c@uniq, 1)\nlet n = r.value")]
    [InlineData("func take(c: Counter) => ()\nvar c = Counter.init()\nlet r = borrow(c@ref)\ntake(c@move)\nlet n = r.value")]
    [InlineData("func take(c: Counter) => ()\nvar c = Counter.init()\ntake(c)")]
    [InlineData("var c = Counter.init()\nadd(c, 1)")]
    [InlineData("func bad() -> ref/Counter during static\n    let c = Counter.init()\n    return c@ref")]
    [InlineData("func bad(c: ref/Counter)\n    c.value = 9")]
    [InlineData("let c = Counter.init()\nadd(c@uniq, 1)")]
    [InlineData("func both(a: uniq/Counter, b: uniq/Counter) => ()\nvar c = Counter.init()\nboth(c@uniq, c@uniq)")]
    [InlineData("func both(a: ref/Counter, b: uniq/Counter) => ()\nvar c = Counter.init()\nboth(c@ref, c@uniq)")]
    [InlineData("var c = Counter.init()\nlet r = c@ref\nadd(r@uniq, 1)")]
    [InlineData("let r = borrow(Counter.init())\nlet n = r.value")]
    [InlineData("func bad(c: uniq/Counter)\n    let r = borrow(c@ref)\n    c.value = 9\n    let n = r.value\nvar c = Counter.init()\nbad(c@uniq)")]
    [InlineData("var c = Counter.init()\nlet u = c@uniq\nlet r = borrow(u@follow@ref)\nu.value = 9\nlet n = r.value")]
    [InlineData("func bad(c: uniq/Counter)\n    $abort(\"stop\")\n    let r = c@ref\n    c.value = 9\n    let n = r.value")]
    public void RejectsInvalidBorrow(string body)
    {
        var c = MinimalEmissionTest.Analyze(Counter + body);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified && !c.Diagnostics.HasSyntaxErrors(c.Kotonoha), body);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("Returned", "var c = Counter.init()\nadd(c@uniq, 7)\nlet r = borrow(c@ref)\nif r.value == 7 => Console.writeLine(\"ok\")", "ok\ndrop\n")]
    [InlineData("LastUse", "var c = Counter.init()\nlet r = borrow(c@ref)\nlet n = r.value\nadd(c@uniq, 7)\nif c.value == 7 => Console.writeLine(\"ok\")", "ok\ndrop\n")]
    [InlineData("SharedCopies", "var c = Counter.init()\nlet r = borrow(c@ref)\nlet s = r\nif s.value == r.value => Console.writeLine(\"ok\")", "ok\ndrop\n")]
    [InlineData("Reborrow", "func forward(c: uniq/Counter)\n    add(c, 7)\n    add(c, 1)\nvar c = Counter.init()\nforward(c@uniq)\nif c.value == 8 => Console.writeLine(\"ok\")", "ok\ndrop\n")]
    [InlineData("OwnerArgument", "func inspect(c: Counter)\n    let r = borrow(c@ref)\n    if r.value == 0 => Console.writeLine(\"ok\")\ninspect(Counter.init())", "ok\ndrop\n")]
    [InlineData("ExclusiveLocal", "var c = Counter.init()\nlet u = c@uniq\nadd(u@follow@uniq, 7)\nadd(u@follow@uniq, 1)\nif u.value == 8 => Console.writeLine(\"ok\")", "ok\ndrop\n")]
    public void ExecutesBorrow(string name, string body, string stdout)
        => ScalarEmissionTest.EmitFixture("BorrowStruct" + name, Counter + body, stdout);

    [Fact]
    public void RebindingAndReloadRetainSynthesis()
    {
        var c = MinimalEmissionTest.Analyze("struct S\n    public var n: i32 = 3\nlet s = S.init()");
        c = CompilationTestHelper.Reload(c);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(c.Bind().IsComplete);
            Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
            Assert.True(c.Analyze().IsVerified);
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        }
    }
}
