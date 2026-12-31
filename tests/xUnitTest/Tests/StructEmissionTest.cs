// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class StructEmissionTest
{
    internal const string Resource = "struct Resource\n    public var value: i32\n    public init()\n        self.value = 7\n        Console.writeLine(\"created\")\n    drop => Console.writeLine(\"destroyed\")\n";

    [Theory]
    [InlineData("Local", "let value = Resource.init()\nif value.value == 7 => Console.writeLine(\"ok\")", "created\nok\ndestroyed\n")]
    [InlineData("Move", "func take(value: Resource)\n    defer => Console.writeLine(\"defer\")\n    if value.value == 7 => Console.writeLine(\"ok\")\nlet value = Resource.init()\ntake(value@move)\nConsole.writeLine(\"done\")", "created\nok\ndefer\ndestroyed\ndone\n")]
    [InlineData("Update", "var value = Resource.init()\nvalue.value = value.value + 2\nif value.value == 9 => Console.writeLine(\"ok\")", "created\nok\ndestroyed\n")]
    [InlineData("Return", "func make() -> Resource\n    let value = Resource.init()\n    return value@move\nlet value = make()\nConsole.writeLine(\"done\")", "created\ndone\ndestroyed\n")]
    [InlineData("Replacement", "var value = Resource.init()\nvalue = Resource.init()\nConsole.writeLine(\"done\")", "created\ncreated\ndestroyed\ndone\ndestroyed\n")]
    [InlineData("ConditionalMove", "func take(value: Resource) => ()\nfunc f(flag: bool)\n    let value = Resource.init()\n    if flag => take(value@move)\n    Console.writeLine(\"done\")\nf(true)\nf(false)", "created\ndestroyed\ndone\ncreated\ndone\ndestroyed\n")]
    public void ExecutesOwnedStruct(string name, string body, string stdout)
        => ScalarEmissionTest.EmitFixture("Struct" + name, Resource + body, stdout);

    [Theory]
    [InlineData("Arguments", "struct S\n    public var value: i32\n    public init(value: i32) => self.value = value\n    drop\n        if self.value == 9 => Console.writeLine(\"nine\")\nlet s = S.init(9)", "nine\n")]
    [InlineData("LetField", "struct S\n    public let value: i32\n    public init() => self.value = 8\nlet s = S.init()\nif s.value == 8 => Console.writeLine(\"eight\")", "eight\n")]
    [InlineData("EarlyReturn", "struct S\n    public var value: i32\n    public init(flag: bool)\n        self.value = 8\n        defer => self.value = 9\n        if flag => return\n    drop\n        if self.value == 9 => Console.writeLine(\"nine\")\nlet a = S.init(true)\nlet b = S.init(false)", "nine\nnine\n")]
    [InlineData("Empty", "struct S\n    public init() => Console.writeLine(\"create\")\n    drop => Console.writeLine(\"drop\")\nlet s = S.init()", "create\ndrop\n")]
    [InlineData("Nested", "struct Inner\n    public var value: i32\n    public init() => self.value = 1\n    drop => Console.writeLine(\"inner\")\nstruct Outer\n    public var child: Inner\n    public init() => self.child = Inner.init()\n    drop => Console.writeLine(\"outer\")\nlet s = Outer.init()", "outer\ninner\n")]
    [InlineData("DistinctDestructors", "struct A\n    public var value: i32\n    public init() => self.value = 0\n    drop => Console.writeLine(\"A\")\nstruct B\n    public var value: i32\n    public init() => self.value = 0\n    drop => Console.writeLine(\"B\")\nlet a = A.init()\nlet b = B.init()", "B\nA\n")]
    [InlineData("DestructorReturn", "struct Inner\n    public init() => ()\n    drop => Console.writeLine(\"inner\")\nstruct S\n    var child: Inner\n    public init() => self.child = Inner.init()\n    drop\n        defer => Console.writeLine(\"defer\")\n        return\nlet s = S.init()", "defer\ninner\n")]
    [InlineData("StringField", "struct S\n    public var text: string\n    public init(text: string) => self.text = text@move\n    drop => Console.writeLine(\"drop\")\nlet s = S.init(\"held\")", "drop\n")]
    public void ExecutesConstructionAndDestruction(string name, string source, string stdout)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(!c.Diagnostics.HasErrors, string.Join("\n", TestDiagnostics.Of(c)));
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        Assert.True(
            !c.Diagnostics.HasSyntaxErrors(c.Kotonoha) && c.Analysis.IsVerified &&
                !c.Binding.Obligations.Any(x => !ReferenceEquals(x.Use.CodeContext.Kotonoha, c.Library.Kotonoha)),
            $"SourceErrors={c.Diagnostics.HasSyntaxErrors(c.Kotonoha)}; ownership={c.Analysis}; obligations={string.Join(';', c.Binding.Obligations)}");
        ScalarEmissionTest.EmitFixture("Struct" + name, source, stdout);
    }

    [Theory]
    [InlineData("struct S\n    var value: i32\n    public init() => ()\nlet s = S.init()")]
    [InlineData("struct S\n    var value: i32\n    public init(flag: bool)\n        if flag => self.value = 1\nlet s = S.init(true)")]
    [InlineData("struct S\n    var value: i32\n    public init()\n        defer => self.value = 1\nlet s = S.init()")]
    [InlineData("struct S\n    var value: i32\n    public init() => self.value = self.value + 1\nlet s = S.init()")]
    [InlineData("struct S\n    let value: i32\n    public init()\n        self.value = 1\n        self.value = 2\nlet s = S.init()")]
    [InlineData(Resource + "func take(value: Resource) => ()\nlet value = Resource.init()\ntake(value@move)\nlet x = value.value")]
    [InlineData(Resource + "func take(value: Resource) => ()\nlet value = Resource.init()\ntake(value@move)\ntake(value@move)")]
    [InlineData(Resource + "func take(value: Resource) => ()\nlet value = Resource.init()\ntake(value)")]
    [InlineData(Resource + "let value = Resource.init()\nvalue.value = 1")]
    [InlineData("struct S\n    public let value: i32 = 1\n    public init() => ()\nvar s = S.init()\ns.value = 2")]
    [InlineData("struct S\n    var value: i32\n    init() => self.value = 1\nlet s = S.init()")]
    [InlineData(Resource + "let value = Resource.init()\nvalue.drop()")]
    [InlineData(Resource + "let value = Resource.init()\nvalue.init()")]
    [InlineData(Resource + "let ctor = Resource.init")]
    [InlineData("struct S\n    Self is Copy\n    public init() => ()\n    drop => ()\nlet s = S.init()")]
    [InlineData("struct S\n    public init() => ()\n    drop => ()\n    drop => ()\nlet s = S.init()")]
    [InlineData("struct S\n    public var text: string\n    public init() => self.text = \"held\"\n    drop => ()\nlet s = S.init()\nlet taken = s.text@move")]
    [InlineData("struct S\n    var value: i32\n    public init()\n        let escaped = self\n        self.value = 1\nlet s = S.init()")]
    public void RejectsInvalidStructOperations(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified && !c.Diagnostics.HasErrors);
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    [Theory]
    [InlineData("self.value = self.value + 1")]
    [InlineData("if false => self.value = 1")]
    [InlineData("defer => self.value = 1")]
    public void ConstructionMustBeCompleteBeforeCleanup(string body)
    {
        var c = MinimalEmissionTest.Analyze("struct S\n    var value: i32\n    public init()\n        " + body + "\nlet s = S.init()");
        Assert.True(c.Binding.Result.IsComplete);
        Assert.False(c.Diagnostics.HasSyntaxErrors(c.Kotonoha));
        Assert.Contains(c.Problems, x => x.Code == DiagnosticCode.UninitializedPlace_Kd);
    }

    // A missing field is one record per exit that completes construction: at the constructor's declaration for the normal end (the
    // MIR's span, H5), checked before and after the body's cleanup, and at an early return.
    [Theory]
    [InlineData("if false => self.value = 1")]
    [InlineData("defer => self.value = 1")]
    public void IncompleteConstructionIsReportedOncePerExit(string body)
    {
        var constructor = "init(flag: bool)\n        " + body + "\n        if flag => return";
        var source = "struct S\n    var value: i32\n    public " + constructor + "\nlet s = S.init(true)\n";
        var records = DiagnosticCorpus.Check(source).Diagnostics.OrderBy(static x => x.Span!.Value.Start).ToArray();
        Assert.Equal(["UninitializedPlace_Kd", "UninitializedPlace_Kd"], records.Select(static x => x.Code));
        Assert.Equal(constructor, source.Substring(records[0].Span!.Value.Start, records[0].Span!.Value.Length));
        Assert.Equal("return", source.Substring(records[1].Span!.Value.Start, records[1].Span!.Value.Length));
    }

    [Fact]
    public void MovedFieldReadUsesTheOwnershipDiagnostic()
    {
        var c = MinimalEmissionTest.Analyze(Resource + "func take(value: Resource) => ()\nlet value = Resource.init()\ntake(value@move)\nlet n = value.value");
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Contains(c.Problems, x => x.Code == DiagnosticCode.MovedPlace_Kd);
    }

    [Fact]
    public void FieldCleanupReleasesItsOwnedStringExactlyOnce()
    {
        const string Source = "struct S\n    var text: string\n    public init(text: string) => self.text = text@move\n    drop => Console.writeLine(\"drop\")\nlet s = S.init(\"held\")";
        var ir = ScalarEmissionTest.EmitFixture("StructStringRelease", Source, "drop\n");
        StringEmissionTest.WriteAuditedFixture("StructStringRelease", ir, "drop\n", "held=1;drop=1");
    }

    [Fact]
    public void ConstructorAbortSkipsPartialStorageAndDrop()
    {
        const string Source = "struct S\n    var text: string\n    public init()\n        self.text = \"held\"\n        $abort(\"stop\")\n    drop => Console.writeLine(\"drop\")\nlet s = S.init()";
        const string Stderr = "Hello.kimi:5:9: abort KIMI_E_ABORT: stop\n";
        var ir = ScalarEmissionTest.EmitFixture("StructConstructorAbort", Source, string.Empty, 1, Stderr);
        StringEmissionTest.WriteAuditedFixture("StructConstructorAbort", ir, string.Empty, "held=0;stop=0;drop=0", 1, Stderr);
    }

    [Fact]
    public void ExplicitCLayoutUsesItsSelectedRepresentation()
    {
        var c = MinimalEmissionTest.Analyze("#Layout(\"C\")\nstruct S\n    var value: i32\n    public init() => self.value = 0\nlet s = S.init()");
        var ir = CompilationTestHelper.WriteIr(c);
        Assert.Contains("{ i32 }", ir);
    }

    // IMPL 21.1.2, 21.1.3: C-layout records of a kind and a handle (an object handle, a function value) have their whole storage as locals,
    // statics, elements, parts, payloads and captures (fail-before: a slot of 9 bytes for 16, so one record wrote into the next: a false
    // KIMI_E_STATIC_CYCLE, an access violation or a program that did not end).
    [Fact]
    public void ACLayoutRecordOfAHandleHasItsWholeStorage()
    {
        const string Source = """
            #Layout("C")
            struct Step
                public var kind: u8
                public var run: (i32) -> i32
                public init(kind: u8, run: (i32) -> i32)
                    self.kind = kind
                    self.run = run@move
            #Layout("C")
            struct Holder
                public var kind: u8
                public var name: rc/string
                public init(kind: u8, name: rc/string)
                    self.kind = kind
                    self.name = name@move
            #Layout("C")
            struct Pair
                public var id: u8
                public var left: Holder
                public var right: Holder
                public init(left: Holder, right: Holder)
                    self.id = 1
                    self.left = left@move
                    self.right = right@move
            group State
                public var one: Holder = Holder.init(1, "one \(1)"@rc)
                public var two: Holder = Holder.init(2, "two \(2)"@rc)
                public var three: Holder = Holder.init(3, "three \(3)"@rc)
            func twice(x: i32) -> i32 => x * 2
            func next(x: i32) -> i32 => x + 1
            func run(s: Option<Step>, x: i32) -> i32
                match s@move
                    .Some(let step) => return step.run(x) + step.kind@i32
                    .None => return 0
            public func main()
                var a = Step.init(1, twice)
                var b = Step.init(2, next)
                a.kind += 10
                b.kind += 10
                Console.writeLine("steps \(a.kind) \(a.run(4)) \(b.kind) \(b.run(4))")
                State.two.name = "again \(4)"@rc
                State.one.kind += 1
                State.three.kind += 1
                Console.writeLine("static \(State.one.kind) \(State.two.kind) \(State.three.kind) \(State.one.name@follow) \(State.two.name@follow) \(State.three.name@follow)")
                var p = Pair.init(Holder.init(2, "left \(1)"@rc), Holder.init(3, "right \(2)"@rc))
                p.id += 10
                let q = p@move
                Console.writeLine("pair \(q.id) \(q.left.kind) \(q.left.name@follow) \(q.right.kind) \(q.right.name@follow)")
                var table: [3 of Step] = [Step.init(1, next), Step.init(2, twice), Step.init(3, next)]
                table[1].kind = 9
                Console.writeLine("table \(table[0].kind) \(table[1].kind) \(table[2].kind) \(table[0].run(5)) \(table[1].run(5)) \(table[2].run(5))")
                Console.writeLine("option \(run(.Some(b@move), 6)) \(run(.None, 6))")
                let f = func [a@move] (x: i32) -> i32 => a.run(x) + a.kind@i32
                Console.writeLine("closure \(f(7))")
            """;
        const string Expected = "steps 11 8 12 5\nstatic 2 2 4 one 1 again 4 three 3\npair 11 2 left 1 3 right 2\ntable 1 9 3 6 10 6\noption 19 0\nclosure 25\n";
        var ir = ScalarEmissionTest.EmitFixture("StructCLayoutHandles", Source, Expected);
        Assert.Contains(" = internal global { i8, { [0 x i64], [8 x i8] } } zeroinitializer, align 8\n", ir, StringComparison.Ordinal);
        Assert.Contains(" = alloca { i8, { [0 x i64], [16 x i8] } }, align 8\n", ir, StringComparison.Ordinal);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RebindReloadAndWarmPassesPreserveStructPlans()
    {
        var c = MinimalEmissionTest.Analyze(Resource + "let value = Resource.init()\nif value.value == 7 => Console.writeLine(\"ok\")");
        c = CompilationTestHelper.Reload(c);
        Assert.True(c.Bind().IsComplete);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var success = true;
        var allocated = AllocationMeasurement.Measure(() =>
        {
            success &= c.Analyze().IsVerified;
            success &= c.Generate(TextWriter.Null);
        });
        Assert.True(success);
        Assert.Equal(0, allocated);
    }
}
