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

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(DynamicScalar)]
    [InlineData("group Values\n    public var value: i64 = initialize()\n    public var count: i32 = 0\n    func initialize() -> i64 => 42\nValues.count += 1\nValues.value = 3")]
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
