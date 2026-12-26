// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class StaticInitializationTest
{
    private const string DynamicScalar = "group Values\n    public let value: i64 = initialize()\n    func initialize() -> i64 => 42\nrequire Values.value == 42 else => $abort(\"Value\")";

    // Aggregate statics without destruction, and what may write each.
    private const string Aggregates = """
        struct Point
            public var x: i32 = 0
            public init() => ()
        struct Cell
            Self is Copy
            public var x: i32 = 0
            public init() => ()
        group G
            public var e: Option<i32> = .Some(1)
            public var other: Option<i32> = .None
            public let l: Option<i32> = .Some(1)
            public var list: [2 of i32] = [1, 2]
            public let first: (i32, i32) = start()
            public let point: Point = Point.init()
            public let pair: (Point, i32) = (Point.init(), 0)
            public let points: [1 of Point] = [Point.init()]
            public let cell: (Cell, i32) = (Cell.init(), 0)
            func start() -> (i32, i32)
                e = .None
                return (1, 2)
            public func clear() => e = .None
            public func clearOther() => other = .None
        func use<T>(value: ref/T) => ()
        func take<T>(value: T) => ()

        """;

    // Statics of a generic container's groups at three arguments: initializers with an effect, one that reads another static of its instance
    // from a nested group, an update through a Type parameter, and a `let` whose Type has the argument and a `drop`.
    private const string Instances = """
        struct Res<T>
            public let id: i32
            public init(id: i32) => self.id = id
            drop => Console.writeLine("res \(self.id)")
        group Fn
            public func start() -> i32
                Console.writeLine("start")
                return 10
        struct Cache<T>
            T is Owned
            public group S
                public var count: i32 = Fn.start()
                public let first: Res<T> = Res<T>.init(count)
                public func next() -> i32
                    count += 1
                    return count
                public group Deep
                    public var inner: i32 = count * 2
        func use<T>(by: i32) -> i32
            T is Owned
            Cache<T>.S.count += by
            return Cache<T>.S.next()
        let a = use<i32>(1)
        let b = use<bool>(5)
        let c = use<i32>(1)
        let d = Cache<bool>.S.Deep.inner
        let e = Cache<string>.S.first.id
        let f = Cache<i32>.S.first.id
        Console.writeLine("\(a) \(b) \(c) \(d) \(e) \(f)")
        """;

    // SPEC 15.1.6, 15.6.2, 15.6.4: a match or a for of a static lends its storage, so what may write it while the binding lives is a conflict:
    // a write, a call, the initializer that a first access may run, an unknown function value; not after the last use, nor of another static
    // or an immutable one. A Borrow of a `var` static's storage does not leave the body (15.6.5), and a bare Non-Copy value of a static, its
    // part or element is no Move (3.5, 15.1.5). Each record stands alone: the declarations are supported (22.4.3).
    [Theory]
    [InlineData("func f()\n    match G.e\n        .Some(let r)\n            G.e = .None\n            use(r)\n        .None => ()\n", "ComparisonLoanConflict_Kd G.e = .None")]
    [InlineData("func f()\n    match G.e\n        .Some(let r)\n            use(r)\n            G.e = .None\n        .None => ()\n", "")]
    [InlineData("func f()\n    match G.e\n        .Some(let r)\n            G.clear()\n            use(r)\n        .None => ()\n", "ComparisonLoanConflict_Kd G.clear()")]
    [InlineData("func f()\n    match G.e\n        .Some(let r)\n            G.clearOther()\n            use(r)\n        .None => ()\n", "")]
    [InlineData("func f()\n    match G.e\n        .Some(let r)\n            let x = G.first.0\n            use(r)\n        .None => ()\n", "ComparisonLoanConflict_Kd G.first")]
    [InlineData("func f()\n    match G.other\n        .Some(let r)\n            let x = G.first.0\n            use(r)\n        .None => ()\n", "")]
    [InlineData("func f()\n    for v in G.list\n        G.list = [3, 4]\n        use(v)\n", "ComparisonLoanConflict_Kd G.list = [3, 4]")]
    [InlineData("func f()\n    for v in G.list\n        use(v)\n    G.list = [3, 4]\n", "")]
    [InlineData("func f(g: () -> ())\n    match G.e\n        .Some(let r)\n            g()\n            use(r)\n        .None => ()\n", "ComparisonLoanConflict_Kd g()")]
    [InlineData("func f(g: () -> ())\n    match G.l\n        .Some(let r)\n            g()\n            use(r)\n        .None => ()\n", "")]
    [InlineData("func f(d: ref/i32 during static) -> ref/i32 during static\n    match G.e\n        .Some(let r) => return r\n        .None => return d\n", "UnsatisfiedOriginRelation_Kd r")]
    [InlineData("func f(d: ref/i32) -> ref/i32 during d\n    match G.e\n        .Some(let r) => return r\n        .None => return d\n", "UnsatisfiedOriginRelation_Kd r")]
    [InlineData("func f(d: i32) -> i32\n    match G.e\n        .Some(let r) => return r@follow\n        .None => return d\n", "")]
    [InlineData("func f()\n    let p = G.point\n", "TransferRequired_Kd G.point")]
    [InlineData("func f()\n    let p = G.pair.0\n", "TransferRequired_Kd G.pair.0")]
    [InlineData("func f()\n    let p = G.points[0]\n", "TransferRequired_Kd G.points[0]")]
    [InlineData("func f() => take(G.point)\n", "TransferRequired_Kd G.point")]
    [InlineData("func f() -> Point => G.point\n", "TransferRequired_Kd G.point")]
    [InlineData("func f() -> Cell\n    let p = G.cell\n    let q = G.cell.0\n    take(G.cell)\n    return G.cell.0\n", "")]
    public void AnAggregateStaticKeepsItsLoansAndItsValue(string use, string records)
    {
        var source = Aggregates + use + "public func main() => ()\n";
        var found = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}");
        Assert.Equal(records, string.Join(" | ", found));
    }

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

    // SPEC 22.4.4, 22.4.3: each instance of a generic container has its own slots, whichever body names them: each is initialized once at its
    // first access and destroyed at shutdown, the `let` ones in the reverse of the order they became Initialized.
    [Fact]
    public void EachInstanceOfAContainerHasItsOwnSlots()
        => ScalarEmissionTest.EmitFixture("StaticInstances", Instances, "start\nstart\nstart\n12 16 14 32 10 14\nres 14\nres 10\n");

    // SPEC 7.7.2 (its first example), 22.4.3: a Closure in a static Property's accessor reads the Property's storage at each call, a static
    // access and no capture.
    [Fact]
    public void AnAccessorsClosureReadsTheStaticAtEachCall()
    {
        const string Source = """
            group Totals
                public var count: i32 = 0
                    get() -> i32
                        let read = func () -> i32 => storage
                        return read()
            let before = Totals.count
            Totals.count = 7
            Console.writeLine("\(before) \(Totals.count)")
            """;
        ScalarEmissionTest.EmitFixture("StaticAccessorClosure", Source, "0 7\n");
    }

    // SPEC 9.5, 11.3, 18.2.2, 22.4.4: a bare name reaches the slot of its container's instance: from the group's own functions, through its
    // accessor, and through an opening alias, whose argument the slot's Type has.
    [Fact]
    public void ABareNameReachesItsInstancesSlot()
    {
        const string Source = """
            alias Box<i32>.Opened
            struct Box<T>
                T is Owned
                public group G
                    public var n: i32 = 1
                        get
                        set(value: i32) -> ()
                            storage = value + 10
                    public func up() => n += 1
                    public func down() => n = 2
                public group Opened
                    public var last: Option<T> = Option<T>.None
            func show(x: ref/Option<i32>)
                match x
                    .Some(_) => Console.writeLine("some")
                    .None => Console.writeLine("none")
            let before: Option<i32> = last
            show(before@ref)
            last = Option<i32>.Some(3)
            let own: Option<i32> = last
            show(own@ref)
            Box<i32>.G.up()
            Box<bool>.G.down()
            let a = Box<i32>.G.n
            let b = Box<bool>.G.n
            let c = Box<string>.G.n
            Console.writeLine("\(a) \(b) \(c)")
            """;
        ScalarEmissionTest.EmitFixture("StaticInstanceNames", Source, "none\nsome\n12 12 1\n");
    }

    // SPEC 22.4.3: shutdown destroys a value of a Type past the destruction walk's bound of 32 (MirTypes.Bound), part by part.
    [Fact]
    public void ShutdownDestroysAValuePastTheWalksBound()
    {
        var (type, value) = ("Res", "Res.init()");
        for (var i = 0; i < 40; i++)
        {
            (type, value) = ($"(i32, {type})", $"({i}, {value})");
        }

        var source = $"struct Res\n    public init() => ()\n    drop => Console.writeLine(\"res\")\ngroup G\n    public let deep: {type} = {value}\n" +
            "require G.deep.0 == 39 else => $abort(\"deep\")\n";
        ScalarEmissionTest.EmitFixture("StaticDeepType", source, "res\n");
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
    [InlineData(Instances)]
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
