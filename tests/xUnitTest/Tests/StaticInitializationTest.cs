// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class StaticInitializationTest
{
    private const string DynamicScalar = "group Values\n    public let value: i64 = initialize()\n    func initialize() -> i64 => 42\nrequire Values.value == 42 else => $abort(\"Value\")";

    [Fact]
    public void GenericCallersShareOneNongenericStaticSlot()
    {
        const string Source = """
            group Values
                public let value: i32 = initialize()
                func initialize() -> i32
                    Console.writeLine("initialize")
                    return 42
            func read<T>(value: T) -> i32 => Values.value
            Console.writeLine("before")
            require read(1) == 42 and read(true) == 42 else => $abort("Value")
            """;
        ScalarEmissionTest.EmitFixture("StaticInitializationGenericCaller", Source, "before\ninitialize\n");
    }

    [Fact]
    public void InitializationOrderFollowsDependencies()
    {
        const string Source = """
            group Values
                public let outer: i32 = initializeOuter()
                let inner: i32 = initializeInner()
                func initializeOuter() -> i32
                    Console.writeLine("outer begins")
                    let value = inner
                    Console.writeLine("outer completes")
                    return value + 1
                func initializeInner() -> i32
                    Console.writeLine("inner")
                    return 41
            require Values.outer == 42 else => $abort("Value")
            """;
        ScalarEmissionTest.EmitFixture("StaticInitializationOrder", Source, "outer begins\ninner\nouter completes\n");
    }

    [Theory]
    [InlineData("bool", "true", "Boolean")]
    [InlineData("f64", "1.25", "Float")]
    [InlineData("u64", "18446744073709551615", "Unsigned")]
    [InlineData("i128", "170141183460469231731687303715884105727", "Wide")]
    public void InitializesScalarRepresentations(string type, string value, string name)
    {
        var source = "group Values\n    public let value: " + type + " = initialize()\n    func initialize() -> " + type + " => " + value + "\nrequire Values.value == " + value + " else => $abort(\"Value\")";
        ScalarEmissionTest.EmitFixture("StaticInitialization" + name, source, string.Empty);
    }

    [Fact]
    public void RebindingAndReloadKeepInitializerViewsCurrent()
    {
        var c = MinimalEmissionTest.Analyze(DynamicScalar);
        var original = CompilationTestHelper.WriteIr(c);
        var restored = CompilationTestHelper.Reload(c);
        foreach (var compilation in new[] { c, restored })
        {
            compilation.Bind();
            compilation.Binding.CheckStartup(OutputKind.Application);
            Assert.True(compilation.Analyze().IsVerified);
            Assert.Equal(original, CompilationTestHelper.WriteIr(compilation));
        }
    }

    // SPEC 22.4.3, 16.3.2: after main, shutdown destroys the initialized `var` slots, then the `let` slots, each group in the reverse of the
    // order they became Initialized (inner before outer, whose initializer reads it), a slot never accessed not at all. A replaced value is
    // destroyed at the replacement, during shutdown too (younger's drop replaces older's), the last of an rc value's owners destroys it, a
    // base view the whole object, a Function value its captures. A `var`'s drop reads a `let` still Initialized; a Scalar slot, which
    // shutdown passes over, starts then as at any time (limit). The parts of each static's value are read at their places in its slot.
    [Fact]
    public void ShutdownDestroysTheInitializedSlots()
    {
        const string Source = """
            struct Res
                public let id: i32
                let name: string
                public init(name: string, id: i32 = 1)
                    self.id = id
                    self.name = name@move
                drop => Console.writeLine(self.name)
            struct Swap
                public let id: i32 = 1
                public init() => ()
                drop => G.older = Res.init("swapped")
            struct Peek
                public let id: i32 = 1
                public init() => ()
                drop
                    if G.one.id == 1 => Console.writeLine("peek")
            struct Late
                public let id: i32 = 1
                public init() => ()
                drop
                    if G.limit == 8 => Console.writeLine("late")
            struct Hook
                public let id: i32 = 1
                let call: () -> i32
                public init(call: () -> i32) => self.call = call@move
            struct Empty
                public init() => ()
                drop => Console.writeLine("empty")
            open struct Shape
                public var size: i32 = 1
                public init() => ()
            struct Circle: Shape
                let res: Res
                public init() => self.res = Res.init("circle")
            group G
                public let one: Res = Res.init("one")
                public var slot: Res = Res.init("old")
                public let outer: Res = G.make()
                public let inner: Res = Res.init("inner", 7)
                public var older: Res = Res.init("older")
                public var younger: Swap = Swap.init()
                public var peek: Peek = Peek.init()
                public var left: Option<rc/Res> = .None
                public var right: Option<rc/Res> = .None
                public let view: obj/Shape = Circle.init()@obj@obj/Shape
                public let hook: Hook = Hook.init(G.keep())
                public let values: Array<Res> = [Res.init("first"), Res.init("second")]
                public let pair: (i32, Option<Res>) = (1, .Some(Res.init("pair")))
                public var empty: Empty = Empty.init()
                public let limit: i32 = G.read()
                public let late: Late = Late.init()
                public let unused: Res = Res.init("unused")
                func make() -> Res
                    let id = G.inner.id
                    return Res.init("outer", id)
                func keep() -> (() -> i32)
                    let res = Res.init("captured")
                    return func [res@move] () -> i32 => res.id
                func read() -> i32
                    Console.writeLine("limit")
                    return G.one.id + 7
            public func main()
                Console.writeLine("main")
                var n = G.one.id
                G.slot = Res.init("new")
                n += G.outer.id + G.older.id + G.younger.id + G.peek.id
                let shared = Res.init("shared", 3)@rc
                G.left = .Some(Kimi.Intrinsics.clone(shared@ref))
                G.right = .Some(Kimi.Intrinsics.clone(shared@ref))
                n += shared.id + G.view.size + G.hook.id + G.values[0].id + G.pair.0
                G.empty = Empty.init()
                n += G.late.id
                require n == 19 else => $abort("sum")
                Console.writeLine("end")
            """;
        ScalarEmissionTest.EmitFixture(
            "StaticShutdownOrder",
            Source,
            "main\nold\nempty\nend\nempty\nshared\npeek\nolder\nswapped\nnew\nlimit\nlate\npair\nsecond\nfirst\ncaptured\ncircle\nouter\ninner\none\n");
    }

    // SPEC 5.2, 11.8: every part of a static's value is read and written at its place in the slot: a base's and a nested Field, a Tuple's and a
    // fixed array's element, an Array's by its buffer, an enum's payload and tag, an object's Field and a raw pointer's target
    // (fail-before: each at the slot's start, while every static was a Scalar).
    [Fact]
    public void PartsOfAStaticAreReadAndWrittenInPlace()
    {
        const string Source = """
            struct Res
                let pad: i64 = 0
                public var id: i32
                public init(id: i32) => self.id = id
                drop => ()
            open struct Shape
                let pad: i64 = 0
                public var size: i32 = 1
                public init() => ()
            struct Circle: Shape
                public var res: Res
                public init() => self.res = Res.init(2)
            struct Cell
                let name: string = "cell"
                public var pointer: raw/Res
                public init(pointer: raw/Res) => self.pointer = pointer
            group G
                public var circle: Circle = Circle.init()
                public var pair: (string, (i32, i32)) = ("a", (3, 4))
                public var fixed: [3 of Res] = [Res.init(5), Res.init(6), Res.init(7)]
                public var values: Array<Res> = [Res.init(8), Res.init(9)]
                public var kept: Option<Res> = .Some(Res.init(10))
                public var handle: obj/Res = Res.init(11)@obj
                public var cell: Cell = Cell.init(null)
            func some(at: isize) -> i32
                match G.kept
                    .Some(let r) => return r.id + G.fixed[at].id
                    .None => return 0
            func check(ok: bool, name: string)
                if ok => () else => Console.writeLine(name)
            public func main()
                G.circle.size += 1
                G.circle.res.id = 20
                check(G.circle.size == 2 and G.circle.res.id == 20, "base and Field")
                G.pair.1.1 = 40
                check(G.pair.1.0 == 3 and G.pair.1.1 == 40, "Tuple")
                var i: isize = 1
                G.fixed[i].id = 60
                G.fixed[2] = Res.init(70)
                check(G.fixed[0].id == 5 and G.fixed[1].id == 60 and G.fixed[2].id == 70, "fixed array")
                G.values[i].id = 90
                G.values[0] = Res.init(80)
                check(G.values[0].id == 80 and G.values[i].id == 90 and G.values.length == 2, "Array")
                check(some(1) == 70, "payload")
                G.kept = .None
                check(some(1) == 0, "tag")
                G.handle.id = 110
                check(G.handle.id == 110, "handle")
                var res = Res.init(12)
                G.cell.pointer = res@raw
                unsafe
                    (*G.cell.pointer).id = 120
                    check((*G.cell.pointer).id == 120, "raw")
                check(res.id == 120, "raw target")
                Console.writeLine("done")
            """;
        ScalarEmissionTest.EmitFixture("StaticParts", Source, "done\n");
    }

    // SPEC 22.4.3, 22.5.1: once shutdown began, an access of a slot it concerns that is Finished, a write too, or that has not started Aborts
    // with KIMI_E_STATIC_SHUTDOWN at the access, in a drop or in the initializer of a Scalar that starts then; an Abort of the body or of an
    // initializer ends the process and runs no shutdown (SPEC 22.5.1).
    [Theory]
    [InlineData("Finished", "    public let late: Late = Late.init()\n    public let name: string = \"ab\"\n", "if G.name == \"ab\" => ()", "_ = G.late.id\n    if G.name == \"ab\" => ()", "", "G.name")]
    [InlineData("Var", "    public let late: Late = Late.init()\n    public var last: Res = Res.init()\n", "if G.last.id == 1 => ()", "_ = G.late.id + G.last.id", "res\n", "G.last")]
    [InlineData("Write", "    public let late: Late = Late.init()\n    public var last: Res = Res.init()\n", "G.last = Res.init()", "_ = G.late.id + G.last.id", "res\n", "G.last")]
    [InlineData("NotStarted", "    public let late: Late = Late.init()\n    public let other: Res = Res.init()\n", "if G.other.id == 1 => ()", "_ = G.late.id", "", "G.other")]
    [InlineData("Own", "    public let late: Late = Late.init()\n", "if G.late.id == 1 => ()", "_ = G.late.id", "", "G.late")]
    [InlineData(
        "Initializer",
        "    public let late: Late = Late.init()\n    public let name: string = \"ab\"\n    public let limit: bool = G.name == \"ab\"\n",
        "if G.limit => ()",
        "_ = G.late.id\n    if G.name == \"ab\" => ()",
        "",
        "G.name")]
    [InlineData("Body", "    public let late: Late = Late.init()\n", "Console.writeLine(\"late\")", "_ = G.late.id\n    $abort(\"stop\")", "", null)]
    [InlineData(
        "Nested",
        "    public let late: Late = Late.init()\n    public let other: Res = G.make()\n    func make() -> Res\n        _ = G.late.id\n        $abort(\"stop\")\n",
        "Console.writeLine(\"late\")",
        "_ = G.other.id",
        "",
        null)]
    public void AnAccessOfASlotShutdownClosedAborts(string name, string statics, string drop, string body, string stdout, string? at)
    {
        var source = $"struct Late\n    public let id: i32 = 1\n    public init() => ()\n    drop\n        {drop}\n" +
            "struct Res\n    public let id: i32 = 1\n    public init() => ()\n    drop => Console.writeLine(\"res\")\n" +
            $"group G\n{statics}public func main()\n    {body}\n";
        var start = source.IndexOf(at ?? "$abort", StringComparison.Ordinal);
        if (name == "Initializer")
        {
            start = source.IndexOf("bool = G.name", StringComparison.Ordinal) + "bool = ".Length;
        }

        var location = $"Hello.kimi:{source[..start].Count(static x => x == '\n') + 1}:{start - source.LastIndexOf('\n', start)}";
        ScalarEmissionTest.EmitFixture(
            "StaticShutdown" + name,
            source,
            stdout,
            1,
            $"{location}: abort {(at is null ? "KIMI_E_ABORT: stop" : "KIMI_E_STATIC_SHUTDOWN: Static storage unavailable during shutdown")}\n");
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(DynamicScalar)]
    [InlineData("group Values\n    public var value: i64 = initialize()\n    public var count: i32 = 0\n    func initialize() -> i64 => 42\nValues.count += 1\nValues.value = 3")]
    [InlineData("group Values\n    public var text: string = initialize()\n    func initialize() -> string => \"a\"\nValues.text = \"b\"")]
    public void WarmAnalysisAndEmissionReuseStorage(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var valid = true;
        var bytes = AllocationMeasurement.Measure(() =>
        {
            valid &= c.Analyze().IsVerified;
            valid &= c.Generate(TextWriter.Null);
        });
        Assert.True(valid);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void InitializesOnceAtFirstRead()
    {
        const string Source = """
            group Values
                public let value: i64 = initialize()
                func initialize() -> i64
                    Console.writeLine("initialize")
                    return 42
            Console.writeLine("before")
            require Values.value == 42 else => $abort("Value")
            require Values.value == 42 else => $abort("Value")
            """;
        ScalarEmissionTest.EmitFixture("StaticInitializationOnce", Source, "before\ninitialize\n");
    }

    [Fact]
    public void DoesNotExecuteUnusedInitializer()
    {
        const string Source = """
            group Values
                public let value: i64 = initialize()
                func initialize() -> i64
                    $abort("Unused initializer")
            Console.writeLine("done")
            """;
        ScalarEmissionTest.EmitFixture("StaticInitializationUnused", Source, "done\n");
    }

    // SPEC 22.4.3, 22.5.1, 22.5.2: reading first initializes it, whose initializer reads second, whose initializer reads first while it is
    // Initializing: KIMI_E_STATIC_CYCLE at that access (DECISIONS R5-M106).
    [Fact]
    public void DetectsIndirectCycle()
    {
        const string Source = """
            group Values
                public let first: i64 = second + 1
                public let second: i64 = first + 1
            let value = Values.first
            """;
        ScalarEmissionTest.EmitFixture(
            "StaticInitializationCycle", Source, string.Empty, 1, "Hello.kimi:3:30: abort KIMI_E_STATIC_CYCLE: Static initialization cycle\n");
    }

    // SPEC 22.4.3, 22.5.1: a first write initializes before it replaces, so the initializer's own write of the static is the cycle.
    [Fact]
    public void AnInitializersWriteOfItsStaticIsACycle()
    {
        const string Source = """
            group Values
                public var value: i64 = initialize()
                func initialize() -> i64
                    value = 1
                    return 2
            Values.value = 3
            """;
        ScalarEmissionTest.EmitFixture(
            "StaticInitializationWriteCycle", Source, string.Empty, 1, "Hello.kimi:4:9: abort KIMI_E_STATIC_CYCLE: Static initialization cycle\n");
    }
}
