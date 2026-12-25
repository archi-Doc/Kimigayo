// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Tinyhand;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

public class SemicolonParseTest
{
    [Theory]
    [InlineData(";")]
    [InlineData(";;")]
    [InlineData("work();")]
    [InlineData("var first = 1;var second = 2")]
    [InlineData("func run() => 1;")]
    [InlineData("func run()\n    return 1;")]
    [InlineData("if ready => 1; else => 2;")]
    [InlineData("match value\n    A => 1;\n    B => 2")]
    [InlineData("defer => work();")]
    [InlineData("unsafe => work(); other()")]
    [InlineData("unsafe\n    ;")]
    [InlineData("struct Example\n    var value: i32;")]
    [InlineData("struct Example\n    var value: i32\n        get(self: ref/Self) -> i32 => 1;")]
    [InlineData("struct Example\n    var value: i32\n        get\n            ;")]
    [InlineData("#if false\n    public struct Empty\n        ;")]
    [InlineData("#if false\n    work();")]
    [InlineData("#if false\n    #switch\n        ;\n        #case true\n            ()")]
    [InlineData("call(1; 2)")]
    [InlineData("let values = [1; 2]")]
    [InlineData("let grouped = (task; 1)")] // SPEC 24.2.1: only a parameter list, an argument list and FunctionParameters take `task;`.
    [InlineData("call((task;))")]
    [InlineData("call(1, task;)")]
    [InlineData("func late(value: i32, task;) => ()")]
    [InlineData("struct S\n    public init(task;) => ()")]
    [InlineData("struct S\n    var value: i32\n        get(task; self: ref/Self) -> i32 => 1")]
    [InlineData("enum E\n    A(task; i32)")]
    [InlineData("let value: Option<i32> = .some(task; 1)")]
    [InlineData("match value\n    .A(task; x) => 1")]
    [InlineData("for (task; b) in pairs => ()")]
    [InlineData("let pair: (task; i32) = other")]
    [InlineData("let list: Array<(task;)> = other")]
    [InlineData("let text = value.(task;).name")]
    [InlineData("#Test(task;)\nfunc check() => ()")]
    [InlineData("$abort(task; \"stop\")")]
    [InlineData("$expect(task; true)")]
    public void ReportsDedicatedErrorAtEverySemicolon(string source)
    {
        var tree = Parse(source);
        var diagnostics = TestDiagnostics.Of(tree)
            .Where(x => x.Code == nameof(DiagnosticCode.SemicolonNotAllowed_Kd)).ToArray();
        var positions = Enumerable.Range(0, source.Length).Where(i => source[i] == ';').ToArray();
        Assert.Equal(positions.Length, diagnostics.Length);
        Assert.Equal(positions, diagnostics.Select(x => x.Span.Start));
        Assert.All(diagnostics, x =>
        {
            Assert.Equal(1, x.Span.Length);
            Assert.Equal(DiagnosticSeverity.Error, x.Severity);
        });
    }

    // SPEC F.3.2, F.5, F.6.3, F.9.1: every list that admits a task slot or a task argument keeps it as its first node and writes it back;
    // the second `task;` of a list is no slot.
    [Theory]
    [InlineData("func run(task;) => ()", "(task;)")]
    [InlineData("func run(\n    task;\n    value: i32,\n) => ()", "(task; value: i32)")]
    [InlineData("func run(task; ! count: i32) => ()", "(task; ! count: i32)")]
    [InlineData("func run<T>(task; value: T = func () -> i32\n        return 1\n    ) => ()", "task; value: T = ")]
    [InlineData("contract Reader\n    func read(task; self: uniq/Self, count: isize) -> isize", "(task; self: uniq/Self, count: isize)")]
    [InlineData("open struct Base\n    public virtual func read(task; self: objref/Self) => ()", "(task; self: objref/Self)")]
    [InlineData("struct Next : Base\n    override func read(task; self) => ()", "(task; self")]
    [InlineData("specialize func run<i32>(task; value: i32) => ()", "(task; value: i32)")]
    [InlineData("let run = func [] (task; value: i32) => value", "(task; value: i32)")]
    [InlineData("let run: (task;) -> () = other", "(task;) -> ()")]
    [InlineData("let run: (task; i32) -> (task; A<3>, i32) -> () = other", "(task; i32) -> (task; A<3>, i32) -> ()")]
    [InlineData("let runs: Array<(task; A<3>) -> ()> = other", "Array<(task; A<3>) -> ()>")]
    [InlineData("func all<F>(jobs: F)\n    F is Callable<uniq, (task; i32) -> ()>\n    ()", "(task; i32) -> ()")]
    [InlineData("let result = run(task;)", "run(task;)")]
    [InlineData("let result = run(task; 1, by: 2)", "run(task; 1, by: 2)")]
    [InlineData("let result = (run)<i32>(task; 1)", "(task; 1)")]
    [InlineData("let result = Job.init(task; 1)", "Job.init(task; 1)")]
    [InlineData("struct Next : Base\n    public init() : base(task; 1) => ()", "base(task; 1)")]
    [InlineData("struct Next : Base\n    func read(self: objref/Self) => base.read(task; 1)", "base.read(task; 1)")]
    public void KeepsATaskSlotInEveryListThatAdmitsOne(string source, string written)
    {
        var tree = ParseSuccess(source);
        var text = Unparse(tree);
        Assert.Contains(written, text, StringComparison.Ordinal);
        Assert.Equal(text, Unparse(ParseSuccess(text)));
        var slots = KotoTree.Walk(tree.RootKoto).Where(static x => x.Akind == KotoKind.TaskSlot).ToArray();
        Assert.Equal(source.Split("task;").Length - 1, slots.Length);
        Assert.All(slots, x =>
        {
            Assert.Equal("task;", source.Substring(x.Span.Start, x.Span.Length));
            Assert.True(x.Parent is FunctionKoto or InvocationKoto or TupleTypeKoto { Parent: FunctionTypeKoto }, x.Parent!.ToString());
            Assert.Throws<InvalidOperationException>(() => KotoHelper.Replace(x.Parent!, x, x)); // No edit puts anything else there.
        });
    }

    // SPEC 24.2.1: without its semicolon, `task` is an ordinary Name.
    [Theory]
    [InlineData("func run(task: i32) => task")]
    [InlineData("let result = run(task)")]
    [InlineData("let pair: (task) = other")]
    public void ReadsATaskWithoutItsSemicolonAsAName(string source)
        => Assert.DoesNotContain(KotoTree.Walk(ParseSuccess(source).RootKoto), static x => x.Akind == KotoKind.TaskSlot);

    // An edit of an item keeps the slot, which has no index among the items.
    [Fact]
    public void AnEditOfAnArgumentKeepsTheTaskArgument()
    {
        var call = KotoTree.Walk(ParseSuccess("let result = run(task; 1)").RootKoto).OfType<InvocationKoto>().Single();
        var donor = KotoTree.Walk(ParseSuccess("let result = run(2)").RootKoto).OfType<InvocationKoto>().Single().ArgumentNodes[0];
        call.ReplaceArgument(0, Detach(donor, new CodeBlockKoto(donor.CodeContext)));
        Assert.Equal("run(task; 2)", call.ToString());
    }

    [Theory]
    [InlineData("var first = 1;var second = 2\nnext()")]
    [InlineData("var first = 1;;var second = 2\nnext()")]
    [InlineData("var first = 1;\nvar second = 2\nnext()")]
    public void RecoversFollowingDeclarationsAndStatements(string source)
    {
        var tree = Parse(source);
        Assert.All(TestDiagnostics.Of(tree), x => Assert.Equal(nameof(DiagnosticCode.SemicolonNotAllowed_Kd), x.Code));
        AssertItems(tree.GeneratedFunction!.Body!.Items);

        var compilation = Compilation.CreateForTest();
        var restored = new Kotonoha(compilation);
        TinyhandSerializer.DeserializeObject(TinyhandSerializer.Serialize(tree), ref restored);
        restored!.OnDeserialized(compilation);
        AssertItems(restored.GeneratedFunction!.Body!.Items);
        var text = restored.GeneratedFunction.ToString();
        Assert.DoesNotContain(";", text);
        var reparsed = Parse(text);
        Assert.Empty(TestDiagnostics.Of(reparsed));
        AssertItems(reparsed.GeneratedFunction!.Body!.Items);
    }

    [Fact]
    public void RecoversInsideAnIndentedBlock()
    {
        var tree = Parse("loop\n    var first = 1;var second = 2\n    next()");
        Assert.Equal(nameof(DiagnosticCode.SemicolonNotAllowed_Kd), Assert.Single(TestDiagnostics.Of(tree)).Code);
        AssertItems(Assert.IsType<LoopKoto>(Assert.Single(tree.GeneratedFunction!.Body!.Items)).Body.Items);
    }

    [Theory]
    [InlineData("let text = \";\"")]
    [InlineData("let character = ';'")]
    [InlineData("let text = \"\"\";\"\"\"")]
    [InlineData("let text = \"prefix;{value};suffix\"")]
    [InlineData("// ;\nwork()")]
    [InlineData("/* ; */ work()")]
    public void AllowsSemicolonsInLiteralContentAndComments(string source)
        => Assert.Empty(TestDiagnostics.Of(Parse(source)));

    private static void AssertItems(IReadOnlyList<Koto> items)
    {
        Assert.Equal(3, items.Count);
        Assert.Equal("first", Assert.IsType<FieldKoto>(items[0]).NameKoto.IdentifierName);
        Assert.Equal("second", Assert.IsType<FieldKoto>(items[1]).NameKoto.IdentifierName);
        Assert.Equal("next()", Assert.IsType<InvocationKoto>(items[2]).ToString());
    }
}
