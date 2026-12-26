// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class CopyPropertyEmissionTest
{
    internal const string Meter = "struct Meter\n    public var raw: i32 = 2\n    public var level: i32\n        get() -> i32\n            Console.writeLine(\"get\")\n            return storage\n        set(value: i32) -> ()\n            Console.writeLine(\"set\")\n            storage = value\n    public computed doubled: i32\n        get() -> i32 => self.raw * 2\n        set(value: i32) -> () => self.raw = value / 2\n    public init() => self.level = 3\n";

    [Theory]
    [InlineData("Owned", "var s = S.init()\nrequire s.point.x == 9 else => $abort(\"result\")")]
    [InlineData("Borrowed", "func inspect(s: ref/S)\n    require s.point.x == 9 else => $abort(\"result\")\nlet s = S.init()\ninspect(s@ref)")]
    [InlineData("Saved", "let s = S.init()\nvar saved = s.point\nsaved.x = 7\nrequire saved.x == 7 else => $abort(\"result\")")]
    public void GetterAggregateProjectionUsesTheReturnedCopy(string name, string body)
        => ScalarEmissionTest.EmitFixture("CopyPropertyProjection" + name, "struct Point\n    Self is Copy\n    public var x: i32 = 1\nstruct S\n    public var point: Point = Point.init()\n        get() -> Point\n            Console.writeLine(\"get\")\n            var result = storage\n            result.x = 9\n            return result\n" + body, "get\n");

    [Fact]
    public void CompoundRightSideCanInspectReceiverBeforeTheUpdate()
        => ScalarEmissionTest.EmitFixture("CopyPropertyCompoundInspect", Meter + "var m = Meter.init()\nm.level += m.level\nrequire m.level == 6 else => $abort(\"value\")", "get\nget\nset\nget\n");

    [Theory]
    [InlineData("Owned", "var m = Meter.init()\nm.level += input(m@uniq)")]
    [InlineData("Borrowed", "func update(m: uniq/Meter) => m.level += input(m)\nvar m = Meter.init()\nupdate(m@uniq)")]
    public void CompoundInputRunsBeforeTheGetterAndMayReplaceItsValue(string name, string update)
        => ScalarEmissionTest.EmitFixture("CopyPropertyCompoundInput" + name, Meter + "func input(m: uniq/Meter) -> i32\n    Console.writeLine(\"input\")\n    m.level = 10\n    return 2\n" + update + "\nrequire m.level == 12 else => $abort(\"updated value\")", "input\nset\nget\nset\nget\n");

    [Theory]
    [InlineData("Owned", "func test() -> i32\n    var m = Meter.init()\n    m.level += do\n        return 5\nrequire test() == 5 else => $abort(\"result\")", "")]
    [InlineData("Borrowed", "func test(m: uniq/Meter) -> i32\n    m.level += do\n        return 5\nvar m = Meter.init()\nrequire test(m@uniq) == 5 and m.level == 3 else => $abort(\"result\")", "get\n")]
    public void AbruptCompoundInputDoesNotCallTheGetterOrSetter(string name, string source, string output)
        => ScalarEmissionTest.EmitFixture("CopyPropertyCompoundAbrupt" + name, Meter + source, output);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmCopyAccessorPipelineAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Meter + "var m = Meter.init()\nm.level += 2\n_ = m.doubled");
        Assert.True(c.Bind().IsComplete);
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.True(c.Analyze().IsVerified);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Accessor Binding failed.");
            }

            c.Binding.CheckStartup(OutputKind.Application);
            if (!c.Analyze().IsVerified || !c.Generate(TextWriter.Null))
            {
                throw new InvalidOperationException("Accessor generation failed.");
            }
        }));
    }

    [Fact]
    public void CallsCopyAccessorsAfterDirectConstruction()
        => ScalarEmissionTest.EmitFixture("CopyPropertyBasic", Meter + "var m = Meter.init()\nm.level = 8\nrequire m.level == 8 else => $abort(\"level\")\nm.doubled = 12\nrequire m.doubled == 12 and m.raw == 6 else => $abort(\"computed\")", "set\nget\n");

    [Fact]
    public void SimpleAssignmentSecuresInputBeforeReceiver()
        => ScalarEmissionTest.EmitFixture("CopyPropertyOrder", Meter + "func receiver(m: uniq/Meter during source) -> uniq/Meter during source\n    Console.writeLine(\"receiver\")\n    return m\nfunc input() -> i32\n    Console.writeLine(\"input\")\n    return 8\nvar m = Meter.init()\nreceiver(m@uniq).level = input()\nrequire m.level == 8 else => $abort(\"level\")", "input\nreceiver\nset\nget\n");

    [Theory]
    [InlineData("Both", "get() -> i32\n            Console.writeLine(\"get\")\n            return storage\n        set(value: i32) -> ()\n            Console.writeLine(\"set\")\n            storage = value", "get\nset\nget\n")]
    [InlineData("Get", "get() -> i32\n            Console.writeLine(\"get\")\n            return storage", "get\nget\n")]
    [InlineData("Set", "set(value: i32) -> ()\n            Console.writeLine(\"set\")\n            storage = value", "set\n")]
    public void CompoundUpdateLocatesReceiverOnce(string name, string accessors, string output)
    {
        var source = "struct S\n    public var item: i32 = 3\n        " + accessors + "\nfunc receiver(s: uniq/S during source) -> uniq/S during source\n    Console.writeLine(\"receiver\")\n    return s\nfunc input() -> i32\n    Console.writeLine(\"input\")\n    return 4\nvar s = S.init()\nreceiver(s@uniq).item += input()\nrequire s.item == 7 else => $abort(\"result\")";
        // SPEC 13.7.2: the right-hand side runs before the receiver is located once.
        ScalarEmissionTest.EmitFixture("CopyPropertyCompound" + name, source, "input\nreceiver\n" + output);
    }

    [Fact]
    public void ComputedSetterHasItsOwnInputType()
        => ScalarEmissionTest.EmitFixture("CopyPropertySetterType", "struct S\n    var raw: i32 = 0\n    public computed item: i32\n        get() -> i32 => self.raw\n        set(value: bool) -> ()\n            if value => self.raw = 9\nvar s = S.init()\ns.item = true\nrequire s.item == 9 else => $abort(\"input\")", string.Empty);

    // SPEC 11.3: a getter reads through ref/Self; the operation that advances the state is a function whose receiver is acquired
    // exclusively by the call form (SPEC 7.3), and a shared getter beside it reads the same state.
    [Fact]
    public void ExclusiveReadingIsAFunctionBesideASharedGetter()
        => ScalarEmissionTest.EmitFixture("CopyPropertyNextReading", "struct S\n    var hits: i32 = 0\n    public computed hitCount: i32\n        get() -> i32 => self.hits\n    public func nextReading(self: uniq/Self) -> i32\n        self.hits += 1\n        return self.hits\nvar s = S.init()\nrequire s.nextReading() == 1 and s.nextReading() == 2 and s.hitCount == 2 else => $abort(\"hits\")\nlet fixed = S.init()\nrequire fixed.hitCount == 0 else => $abort(\"fixed\")", string.Empty);

    // SPEC 9.5, 9.7.1, 11.3, 18.2.2: a static accessor that a bare name calls runs in the container's instance that the name selects, as one
    // called through its qualifier does: from the group's own functions, a nested group's and Type's, a Closure and another accessor, and
    // through an opening alias, whose reference keeps its argument bindings (`last` and `none` have the alias's `i32`, not `T`).
    [Fact]
    public void AStaticAccessorsBareNameSelectsItsContainersInstance()
    {
        const string Source =
        """
        alias Box<i32>.Opened
        struct Box<T>
            public group G
                public computed n: i32
                    get() -> i32 => 11
                    set(value: i32) -> () => Console.writeLine("set \(value)")
                public computed next: i32
                    get() -> i32 => n + 1
                public computed none: Option<T>
                    get() -> Option<T> => Option<T>.None
                public func read() -> i32 => n + G.n
                public func write() => n = 2
                public func update() => n += 1
                public func inner<U>(value: U) -> i32
                    let f = func () -> i32 => n
                    return f()
                public func isEmpty() -> bool => Fn.empty(none@ref)
                public group H
                    public func up() -> i32 => n
                public struct S<U>
                    public init() => ()
                    public func up(self) -> i32 => n
            public group Opened
                public computed last: Option<T>
                    get() -> Option<T> => Option<T>.None
                    set(value: Option<T>) -> () => Console.writeLine("last")
        group Fn
            public func empty<T>(x: ref/Option<T>) -> bool
                match x
                    .Some(_) => return false
                    .None => return true
        public func main()
            let sum = Box<i32>.G.read() + Box<string>.G.next + Box<i32>.G.inner(true) + Box<i32>.G.H.up() + Box<i32>.G.S<bool>.init().up()
            Box<i32>.G.write()
            Box<i32>.G.update()
            last = Option<i32>.Some(3)
            let own: Option<i32> = last
            let empty = Box<string>.G.isEmpty() and Fn.empty(own@ref)
            Console.writeLine("\(sum) \(empty)")
        """;
        ScalarEmissionTest.EmitFixture("CopyPropertyBareStatic", Source, "set 2\nset 12\nlast\n67 true\n");
    }

    [Fact]
    public void SharedBorrowMaterializesGetterResultForTheCall()
        => ScalarEmissionTest.EmitFixture("CopyPropertyTemporaryBorrow", Meter + "func inspect(value: ref/i32)\n    require value == 3 else => $abort(\"value\")\nlet m = Meter.init()\ninspect(m.level@ref)", "get\n");

    [Fact]
    public void UnusedGetterBorrowDoesNotExtendTheTemporaryLifetime()
        => ScalarEmissionTest.EmitFixture("CopyPropertyUnusedBorrow", Meter + "let m = Meter.init()\nlet unused = m.level@ref", "get\n");

    // SPEC 11.2: one record at the transfer, InaccessibleBinding_Kd for a private setter and InvalidAssignment_Kd for a custom one
    // (Binding.Conversions CompleteTransfer).
    [Theory]
    [InlineData("private set", "@move", nameof(DiagnosticCode.InaccessibleBinding_Kd))]
    [InlineData("set(value: i32) -> () => storage = value", "@move", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    public void StorageTransferRequiresAnAccessibleStandardSetter(string setter, string transfer, string code)
    {
        var source = "struct S\n    public var item: i32 = 1\n        " + setter + "\nlet s = S.init()\nlet taken = s.item" + transfer;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, "s.item" + transfer), (record.Code, source.Substring(record.Span!.Value.Start, record.Span.Value.Length)));
    }

    [Fact]
    public void MovingGetterResultKeepsBackingStorageInitialized()
        => ScalarEmissionTest.EmitFixture("CopyPropertyMoveResult", Meter + "let m = Meter.init()\nlet result = m.level@move\nrequire result == 3 and m.level == 3 else => $abort(\"result\")", "get\nget\n");

    [Theory]
    [InlineData("let")]
    [InlineData("var")]
    public void StorageTransferDoesNotRequireAWritableRoot(string kind)
        => ScalarEmissionTest.EmitFixture("CopyPropertyMove" + kind, "struct S\n    public " + kind + " item: i32 = 1\nlet s = S.init()\nlet taken = s.item@move\nrequire taken == 1 else => $abort(\"value\")", string.Empty);

    // SPEC 11.2: the enclosing owned projection's setter, one record at the transfer.
    [Theory]
    [InlineData("private set", nameof(DiagnosticCode.InaccessibleBinding_Kd))]
    [InlineData("set(value: Point) -> () => storage = value", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    public void ChildTransferCannotBypassTheParentSetter(string setter, string code)
    {
        var source = "struct Point\n    Self is Copy\n    public var x: i32 = 1\nstruct S\n    public var point: Point = Point.init()\n        " + setter + "\nlet s = S.init()\nlet taken = s.point.x@move";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, "s.point.x@move"), (record.Code, source.Substring(record.Span!.Value.Start, record.Span.Value.Length)));
    }

    [Theory]
    [InlineData("let m = Meter.init()\nm.level = 2")]
    [InlineData("var m = Meter.init()\nlet edit = m.level@uniq")]
    [InlineData("let m = Meter.init()\nlet view = m.level@ref\n_ = view + 1")]
    [InlineData("var m = Meter.init()\nlet view = m@ref\nm.level = 1\n_ = view.raw")]
    public void RejectsInvalidReceiverAndResultLifetimes(string source)
    {
        var c = MinimalEmissionTest.Analyze(Meter + source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("s.point.x = 9")]
    [InlineData("s.point.x += 9")]
    [InlineData("let edit = s.point.x@uniq")]
    [InlineData("s.point.update()")]
    public void RejectsWritesIntoGetterOwnedDescendants(string operation)
    {
        var c = MinimalEmissionTest.Analyze("struct Point\n    Self is Copy\n    public var x: i32 = 1\n    public func update(self: uniq/Self) => self.x = 9\nstruct S\n    public var point: Point = Point.init()\n        get() -> Point => storage\nvar s = S.init()\n" + operation);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("self.level = 3\n        self.level = 4")]
    [InlineData("if flag => self.level = 3\n        self.level = 4")]
    [InlineData("self.level = 3\n        _ = self.level")]
    [InlineData("self.level = 3\n        _ = self.doubled")]
    public void ConstructionNeverCallsCustomAccessors(string body)
    {
        var source = Meter.Replace("public init() => self.level = 3", "public init(flag: bool)\n        " + body, StringComparison.Ordinal) + "let m = Meter.init(true)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }
}
