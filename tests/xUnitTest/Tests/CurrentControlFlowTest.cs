// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class CurrentControlFlowTest
{
    [Theory]
    [InlineData("let block = 1\nlet to = block\nlet result = do => to")]
    [InlineData("let result = label work: do\n    if ready => exit to work 1\n    exit to work 2")]
    [InlineData("label outer: loop => exit to outer\nfor item in items => use(item)\nwhile ready => tick()")]
    [InlineData("func f() => defer => unsafe => release()")]
    [InlineData("func f()\n    require ready else => return\n    defer\n        finish()")]
    [InlineData("let v = label selection: match flag\n    true\n        yield to selection 1\n    false => 2")]
    [InlineData("let v = label choice: if flag\n    for x in xs => yield to choice x\n    yield\nelse => ()")]
    [InlineData("let v = do => match flag\n    true\n        yield 1\n    false => 2")]
    [InlineData("if (do => true) => ()")]
    [InlineData("let v = ((do\n    1\n))")]
    [InlineData("let v = [do\n    1\n]")]
    [InlineData("func f() => consume(do\n    1\n)")]
    [InlineData("if table[do => 0] => ()")]
    [InlineData("let v = [unsafe => f(1), 1 + unsafe => f(2)]")]
    [InlineData("let v = (unsafe\n    f(1)\n)")]
    [InlineData("if (unsafe => ready) => ()")]
    [InlineData("let v = if (do\n    true\n) => 1 else => 2")]
    [InlineData("if table[do\n    0\n] => ()")]
    public void CommonBodiesAndTransfersRoundTrip(string source)
    {
        var c = Parse(source);
        var output = c.Kotonoha.RootKoto.ToString();
        Parse(output);
        var restored = TinyhandSerializer.Deserialize<Kotonoha>(TinyhandSerializer.Serialize(c.Kotonoha))!;
        restored.OnDeserialized(Compilation.CreateForTest());
        Assert.Empty(TestDiagnostics.Of(restored));
    }

    [Theory]
    [InlineData("let do = 1")]
    [InlineData("work:\n    ()")]
    [InlineData("defer: finish()")]
    [InlineData("unsafe:\n    release()")]
    [InlineData("loop\n    exit 1{outer}")]
    [InlineData("loop\n    continue outer")]
    [InlineData("if ready =>\n    work()")]
    [InlineData("func f() =>\n    work()")]
    [InlineData("match flag\n    _ =>\n        work()")]
    [InlineData("defer => unsafe\n    release()")]
    [InlineData("if a => if b => () else => ()")]
    [InlineData("if do => true => ()")]
    [InlineData("if (let flag = true) => ()")]
    [InlineData("let unsafe = 1")]
    [InlineData("if unsafe => true => ()")]
    [InlineData("let v = label work: unsafe => read()")]
    [InlineData("let result = require ready else => return")]
    [InlineData("loop => exit to target: label inner: do => 1")]
    public void RejectsObsoleteAndAmbiguousSyntax(string source)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        Assert.NotEmpty(TestDiagnostics.Of(c));
    }

    [Theory]
    [InlineData("func f() => 42")]
    [InlineData("func f(flag: bool)\n    if flag => 1 else => \"text\"")]
    [InlineData("func f(flag: bool)\n    match flag\n        true => 1\n        false => \"text\"")]
    [InlineData("let v = do => 1")]
    [InlineData("let v = label work: do\n    exit to work 1")]
    [InlineData("let v = loop => exit 1")]
    [InlineData("let v = loop\n    continue\n    exit 1")]
    [InlineData("func f(flag: bool) -> i32\n    return if flag\n        yield 1\n    else => 2")]
    [InlineData("func f(flag: bool) -> i64\n    let big: i64 = 10\n    return if flag => 1 else => big")]
    [InlineData("let v = label choice: if true\n    loop => yield to choice 1\nelse => 2")]
    [InlineData("let large: i64 = 10\nlet result = if true => 1 else => large + 1")]
    [InlineData("let large: i64 = 10\nlet result = if true => 1 + large else => 1")]
    public void BindsCurrentResultRules(string source)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
    }

    [Theory]
    [InlineData("loop => exit 1")]
    [InlineData("label work: do => exit to work 1")]
    [InlineData("let v = if true => 1")]
    [InlineData("let v = loop\n    continue\n    exit 1\n    exit \"x\"")]
    [InlineData("func f() => return 1")]
    [InlineData("func f() -> i32\n    while true => ()")]
    [InlineData("func f() -> i32\n    if true => return 1")]
    [InlineData("if true => yield")]
    [InlineData("match true\n    true => ()")]
    public void RejectsInvalidResultContracts(string source)
    {
        var c = Parse(source);
        c.Bind();
        c.Analyze();
        Assert.NotEmpty(CompilationTestHelper.PublishedErrors(c));
    }

    // SPEC 14.10, 16.1: `a` diverges by its loop. `b` cannot complete, its exit running its diverging defer; the HIR Completion column
    // holds completion without cleanup, so the MIR golden blockedExit (tests/mir/scopes) holds that fact: the exit enters the deferred
    // loop, and what follows the labeled do is reached only through an `unreachable check`.
    [Fact]
    public void UnreachableExitAndBlockedCleanupRetainTheirTypes()
    {
        var c = Parse("let a = loop\n    continue\n    exit 1\nlet b = label work: do\n    defer => loop => ()\n    exit to work 2");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        var results = c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<FieldKoto>().ToArray();
        Assert.All(results, field => Assert.Equal("i32", field.TypeOf()?.Name));
        Assert.Equal(HirCompletion.Diverges, HirTables.CompletionOf(results[0].InitializerKoto!));
    }

    [Theory]
    [InlineData("func f() -> i32 => unsafe => return 1")]
    [InlineData("func f() -> i32 => unsafe => loop => return 1")]
    [InlineData("func fail() -> Never => fail()\nlet result = while fail() => ()")]
    [InlineData("func f(flag: bool, large: i64) -> i64\n    return if flag\n        yield if flag => 1 else => 2\n    else => large")]
    public void StatementCompletionAndNestedResultsBind(string source)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c)); // The MIR decides acceptance (H5; the while row: R4-M175).
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
    }

    [Theory]
    [InlineData("func f()\n    defer => Console.writeLine(\"later\")", true)]
    [InlineData("func f() => defer => Console.writeLine(\"later\")", true)]
    [InlineData("func f()\n    var text = \"old\"\n    defer => Console.writeLine(text)\n    text = \"new\"", true)]
    [InlineData("func f()\n    let text: string\n    defer => Console.writeLine(text)\n    text = \"new\"", true)]
    [InlineData("func f()\n    let text = \"old\"\n    defer => Console.writeLine(text)\n    _ = text@move", false)]
    [InlineData("func f()\n    let text = \"old\"\n    if false => _ = text@move\n    Console.writeLine(text)", false)]
    [InlineData("func f()\n    let n: i32\n    while true\n        n = 1\n        exit\n    let value = n", false)]
    [InlineData("func f()\n    let n: i32\n    loop\n        n = 1\n        exit\n    let value = n", true)]
    [InlineData("func f() -> string\n    return (label work: do\n        let text = \"value\"\n        defer => Console.writeLine(\"cleanup\")\n        exit to work text@move\n    )", true)]
    [InlineData("func f()\n    require true else => defer => loop => ()", true)]
    [InlineData("func f()\n    require true else => defer => ()", false)]
    [InlineData("func f() -> i32 => unsafe => return 1", true)]
    [InlineData("func f()\n    defer => exit", true)]
    [InlineData("func f()\n    loop => exit ()", true)]
    [InlineData("func f()\n    label choice: if true => yield to choice ()", true)]
    public void CleanupAndConservativePathsPreserveOwnership(string source, bool valid)
    {
        var c = Parse(source);
        c.Bind();
        Assert.Equal(valid, c.Analyze().IsVerified);
    }

    [Theory]
    [InlineData("func f() => 42", Kimi.DiagnosticCode.DiscardedValue_Kd)]
    [InlineData("func isAdult(age: i32) => age >= 18", Kimi.DiagnosticCode.DiscardedValue_Kd)]
    [InlineData("func f() => while true => ()", Kimi.DiagnosticCode.StaticWhileTrue_Kd)]
    [InlineData("func compute() -> i32 => 1\nlet x = do\n    compute()", Kimi.DiagnosticCode.DiscardedTail_Kd)]
    [InlineData("func compute() -> i32 => 1\nlet x = do\n    if true => compute() else => compute()", Kimi.DiagnosticCode.DiscardedTail_Kd)]
    public void ReportsSpecifiedWarnings(string source, Kimi.DiagnosticCode code)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        var warnings = CompilationTestHelper.BindingWarnings(c);
        Assert.Contains(warnings, warning => warning.Code == code.ToString());
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(warnings, CompilationTestHelper.BindingWarnings(c));
    }

    [Theory]
    [InlineData("let f = func ()\n    compute()", 1)]
    [InlineData("let f = func ()\n    if true => compute() else => compute()", 2)]
    [InlineData("let f = func () -> ()\n    compute()", 0)]
    [InlineData("let f: () -> () = func ()\n    compute()", 0)]
    [InlineData("let f = func () => compute()", 0)]
    [InlineData("func run(f: () -> ()) => f()\nlet r = run(func ()\n    compute()\n)", 0)]
    [InlineData("func run(f: () -> ()) => f()\nfunc run(x: i32) => ()\nlet r = run(func ()\n    compute()\n)", 0)]
    [InlineData("func apply<R>(x: R, f: () -> R) -> R => f()\nlet r = apply((), func ()\n    compute()\n)", 0)]
    [InlineData("func apply<R>(f: () -> R, x: R) -> R => f()\nlet r = apply(func ()\n    compute()\n, ())", 0)]
    [InlineData("func run(f: () -> (), x: i32) => f()\nfunc run(f: () -> (), x: bool) => f()\nlet r = run(func ()\n    compute()\n, 1)", 0)]
    [InlineData("group G\n    public func compute() -> i32 => 1\nstruct S\n    public let cb: () -> () = func ()\n        G.compute()\n    public init() => ()", 0, "G.compute()")]
    public void OnlyAnInferredUnitClosureWarnsAtItsDiscardedTails(string declaration, int count, string tail = "compute()")
    {
        var c = Parse("func compute() -> i32 => 1\n" + declaration);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        var tails = CompilationTestHelper.BindingWarnings(c).Where(x => x.Code == nameof(Kimi.DiagnosticCode.DiscardedTail_Kd)).ToArray();
        Assert.Equal(count, tails.Length);
        Assert.All(tails, x => Assert.Equal(tail, x.Text));
    }

    [Theory]
    [InlineData("func close() -> bool => true\nfunc cleanup() => close()")]
    [InlineData("func f() => ()")]
    [InlineData("func f() => defer => ()")]
    [InlineData("func f()\n    defer => ()")]
    public void DoesNotWarnSolelyForCallsUnitOrFinalDefer(string source)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Empty(CompilationTestHelper.BindingWarnings(c));
    }

    // The HIR lints are judged by one walk at the end of each final pass, whose records a warm rebind replaces without allocating.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void LintWalkReusesItsStorage()
    {
        const string Source = "enum Direction\n    Self is Copy\n    North\nfunc compute() -> i32 => 1\nfunc source() -> Result<i32, i32> => .Ok(1)\n" +
            "func run() -> Result<(), i32>\n    source()\n    try source()\n    let x = do\n        compute()\n    (1, 2)\n    Direction.North\n" +
            "    while true => exit\n    return .Ok(())\nfunc touch(p: raw/i32)\n    unsafe => *p = 1\n    unsafe => ()\n    *p = 2\n" +
            "func leave()\n    defer => return\nfunc partial(flag: bool) -> i32\n    if flag => return 1";
        var c = Parse(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        string[] codes = ["DiscardedResult_Kd", "UnusedTrySuccess_Kd", "DiscardedTail_Kd", "DiscardedValue_Kd", "DiscardedValue_Kd", "StaticWhileTrue_Kd", "UnnecessaryUnsafeBlock_Kd"];
        string[] errors = ["FunctionFallthrough_Kd", "InvalidJumpTarget_Kd", "UnsafeBlockRequired_Kd"];
        Assert.Equal(codes.Order(), CompilationTestHelper.BindingWarnings(c).Select(static x => x.Code).Order());
        Assert.Equal(errors, CompilationTestHelper.BindingErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
        Assert.Equal(codes.Order(), CompilationTestHelper.BindingWarnings(c).Select(static x => x.Code).Order());
        Assert.Equal(errors, CompilationTestHelper.BindingErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    // SPEC 17.5.2: each nested `do` whose Unit Binding inferred is a descent root over its whole body. The walk shares one structural
    // completion, so it composes each node's completion once and its work grows with the nesting, not with its square.
    [Fact]
    public void LintWalkComposesEachCompletionOnce()
    {
        var shallow = Work(16);
        var deep = Work(64);
        Assert.True(deep <= 5 * shallow, $"{shallow} -> {deep}");

        static long Work(int depth)
        {
            var source = new System.Text.StringBuilder("func compute() -> i32 => 1\nfunc run()\n");
            for (var i = 1; i <= depth; i++)
            {
                source.Append(' ', 4 * i).Append("let x").Append(i).Append(" = do\n");
            }

            source.Append(' ', 4 * (depth + 1)).Append("compute()\n");
            var c = Parse(source.ToString());
            Assert.True(c.Bind().IsComplete, Describe(c));
            Assert.Single(CompilationTestHelper.BindingWarnings(c), static x => x.Code == "DiscardedTail_Kd");
            return c.Binding.LintCompletionWork;
        }
    }

    // R6-1: the MIR builder asks the guess rule at every require's failure body. In a pass that left the call of each of N sibling
    // failure bodies unresolved, each body rests on its call, and the guess walk's work grows with N, not with its square.
    [Fact]
    public void GuessWalkOverSiblingRequiresIsLinear()
    {
        long[] work = [Work(8), Work(16), Work(32)];
        Assert.True(work[2] - work[1] <= (2 * (work[1] - work[0])) + 8, $"guess walk {string.Join(", ", work)}");

        static long Work(int count)
        {
            var source = new System.Text.StringBuilder("func run(flag: bool)\n");
            for (var i = 0; i < count; i++)
            {
                source.Append("    require flag else => missing()\n");
            }

            var c = Parse(source.ToString());
            Assert.False(c.Bind().IsComplete);
            var before = c.Binding.GuessCompletionWork;
            foreach (var require in KotoTree.Walk(c.Kotonoha.RootKoto).OfType<RequireKoto>())
            {
                var nodes = c.Binding.GuessedCompletionNodes(require.ElseBody, require.ElseBody);
                Assert.True(nodes.Length == 1 && nodes[0] == require.ElseBody, require.ToString());
            }

            return c.Binding.GuessCompletionWork - before;
        }
    }

    // SPEC 14.9.3 (R7-N5 B6a): N nested labeled loops whose innermost body exits to each label, innermost first, close every target
    // at its Outward chain's tail, against the chain's order. Without re-adds only the cells above the target, so one composition of
    // the body does work quadratic in N (the merges' chain reads), not cubic: each doubling of N at most five times the work.
    [Fact]
    public void ClosingAgainstTheChainsOrderIsQuadratic()
    {
        long[] work = [Work(30), Work(60), Work(120)];
        Assert.True(work[1] <= 5 * work[0] && work[2] <= 5 * work[1], $"guess walk {string.Join(", ", work)}");

        static long Work(int depth)
        {
            var source = new System.Text.StringBuilder("func run(flag: bool) -> i32\n");
            for (var i = 1; i <= depth; i++)
            {
                source.Append(' ', 4 * i).Append("label l").Append(i).Append(": loop\n");
            }

            for (var i = depth; i >= 1; i--)
            {
                source.Append(' ', 4 * (depth + 1)).Append("if flag => exit to l").Append(i).Append('\n');
            }

            var c = Parse(source.Append("func other() => missing()\n").ToString());
            Assert.False(c.Bind().IsComplete);
            var body = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "run").Body!;
            var before = c.Binding.GuessCompletionWork;
            Assert.True(c.Binding.GuessedCompletionNodes(body, body).IsEmpty);
            return c.Binding.GuessCompletionWork - before;
        }
    }

    // R7-N5 B6b: a query memo's row holds only in the query that wrote it (Clear advances the instance's query; a row of another query
    // reads absent), so a guess query asked again, in the same pass and after an edit's rebind, walks again and records its guessed node
    // again; a row the earlier query left would answer without recording it.
    [Fact]
    public void AGuessQueryAskedAgainAnswersTheSameNodes()
    {
        var c = Parse("func run(flag: bool)\n    require flag else => missing()\n");
        Assert.False(c.Bind().IsComplete);
        for (var i = 0; i < 3; i++)
        {
            if (i == 2)
            {
                c.NoteSyntaxEdit(c.Kotonoha.RootKoto);
                Assert.False(c.Bind().IsComplete);
            }

            var body = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<RequireKoto>().Single().ElseBody;
            var nodes = c.Binding.GuessedCompletionNodes(body, body);
            Assert.True(nodes.Length == 1 && nodes[0] == body, $"query {i}: {nodes.Length} nodes");
        }
    }

    // R7-N5 B6b (the Front's C6): a query number skips 0, the number an absent row carries (Binding.NextQuery, TypeMemo.Begin's step
    // too), so the first query after the number's wrap reads a node no query of the pass wrote as absent and composes it, recording its
    // guess. The guess walk's number starts two values before the wrap; each query asks a failure body no earlier query asked.
    [Fact]
    public void AGuessQueryAfterTheNumbersWrapComposesItsNode()
    {
        var c = Parse("func run(flag: bool)\n    require flag else => missing()\n    require flag else => missing()\n    require flag else => missing()\n");
        Assert.False(c.Bind().IsComplete);
        var bodies = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<RequireKoto>().Select(static x => x.ElseBody).ToArray();
        Assert.Equal(1, c.Binding.GuessedCompletionNodes(bodies[0], bodies[0]).Length);
        var guessed = typeof(Binding).GetField("guessedCompletion", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        typeof(StructuralCompletion).GetField("query", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(guessed, uint.MaxValue - 1);
        for (var i = 1; i < bodies.Length; i++)
        {
            var nodes = c.Binding.GuessedCompletionNodes(bodies[i], bodies[i]);
            Assert.True(nodes.Length == 1 && nodes[0] == bodies[i], $"body {i}: {nodes.Length} nodes");
        }
    }

    private static Compilation Parse(string source)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        Assert.True(TestDiagnostics.Of(c).Length == 0, source + "\n" + string.Join("\n", TestDiagnostics.Of(c).Select(x => x.Message)));
        return c;
    }

    private static string Describe(Compilation c)
        => string.Join("\n", c.Binding.Issues.Select(x => x.Code + ": " + x.Node));
}
