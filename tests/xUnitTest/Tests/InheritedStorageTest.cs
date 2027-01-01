// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class InheritedStorageTest
{
    // A constructor of Tally whose body continues once its Fields are initialized; Buffer is Non-Copy.
    private const string Tally =
        "struct Buffer\n    public var n: i32 = 0\n    public init() => ()\ngroup Audit\n    public func change(value: uniq/Buffer) => value.n += 10\n" +
        "    public func read(value: ref/Buffer) -> i32 => value.n\n    public func pass(value: uniq/Buffer) -> uniq/Buffer => value\n" +
        "struct Tally\n    var total: i32\n    var buffer: Buffer\n    public init(start: i32)\n        self.total = 0\n        self.buffer = Buffer.init()\n";

    // A constructor of Holder, whose view Field stores a shared reference `{a}`, once its Fields are initialized.
    private const string Holder =
        "struct Buffer\n    public var n: i32 = 0\n    public init() => ()\nstruct Holder {origin a}\n    var buffer: Buffer\n    public var view: ref{a}/Buffer\n" +
        "    public init(other: ref{a}/Buffer)\n        self.buffer = Buffer.init()\n        self.view = other\n";

    // A constructor of Bag, none of whose Fields is placed, and a generic struct that keeps a value or a borrow of it.
    private const string Bag = "struct Bag\n    var items: Array<i32>\n    var rows: Array<Array<i32>>\n    let kept: Array<i32>\n    public init(wide: bool)\n";
    private const string Lamp = "contract Steps\n    func step(self: uniq/Self)\nstruct Lamp<s/T>\n    T is Steps\n";
    private const string LampBody = "    var meter: s/T\n    public init(meter: s/T)\n        self.meter = meter@move\n        self.meter.step()\n";

    // A constructor of S whose body continues once its Field is placed.
    private const string Placed = "struct S\n    var a: i32\n    public init()\n        self.a = 1\n";

    [Fact]
    public void InheritedStandardStorageKeepsItsDeclaringLayer()
    {
        const string Source = """
            open struct Base
                public var count: i32
                protected init() => self.count = 3
            struct Leaf: Base
                public let extra: i32 = 7
                public init(): base() => ()
            var item = Leaf.init()
            require item.count == 3 and item.extra == 7 else => $abort("read")
            item.count = 5
            require item.count + item.extra == 12 else => $abort("write")
            let moved = item@move
            require moved.count == 5 else => $abort("move")
            """;
        ScalarEmissionTest.EmitFixture("InheritedStorageProjection", Source, string.Empty);
    }

    [Fact]
    public void BaseArgumentsCannotAccessTheConstructionReceiver()
    {
        const string Source = """
            open struct Base
                protected init(value: i32) => ()
            struct Leaf: Base
                let value: i32 = 42
                public init(): base(self.value) => ()
            """;
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.Contains(c.Binding.Issues, issue => issue.Code == DiagnosticCode.InvalidAssignment_Kd);
    }

    // SPEC 6.3.4, 11.7: the construction receiver also forbids inherited Field and computed access, custom accessor calls and
    // a Non-Copy Move, each one Language record at the access. Since the MIR decides acceptance (R6-check H5), a rejected read
    // while a Field is uninitialized also has A1's `mir` record at the access (PLAN G1324): published directly until A6's 2g-1
    // (DECISIONS R5-M184; H3b T51, class 4).
    [Theory]
    [InlineData("open struct Base\n    public var x: i32 = 1\n    public init() => ()\nstruct Leaf: Base\n    var y: i32\n    public init()\n        self.y = self.x\n", "self.x", nameof(DiagnosticCode.UninitializedPlace_Kd))]
    [InlineData("open struct Base\n    public var x: i32 = 1\n    public init() => ()\nstruct Leaf: Base\n    var y: i32 = 0\n    public init()\n        self.x = 3\n", "self.x")]
    [InlineData("struct S\n    var a: i32\n    public computed b: i32\n        get() => 5\n    public init()\n        self.a = self.b\n", "self.b", nameof(DiagnosticCode.UninitializedPlace_Kd))]
    [InlineData("struct S\n    public computed b: i32\n        get() => 5\n        set(value: i32) => ()\n    public init()\n        self.b = 1\n", "self.b")]
    [InlineData("struct S\n    var a: i32\n    public var b: i32 = 0\n        get() => storage\n    public init()\n        self.a = self.b\n", "self.b", nameof(DiagnosticCode.UninitializedPlace_Kd))]
    [InlineData("struct S\n    public var b: i32 = 0\n        get() => storage\n        set(value: i32) => storage = value\n    public init()\n        self.b += 1\n", "self.b")]
    [InlineData("struct R\n    public var n: i32 = 0\n    drop => ()\nstruct S\n    var r: R\n    public init(r: R)\n        self.r = r@move\n        let moved = self.r@move\n", "self.r@move")]
    [InlineData("struct R\n    public var n: i32 = 0\n    drop => ()\nstruct H\n    public var r: R = R.init()\nstruct S\n    var h: H\n    public init(h: H)\n        self.h = h@move\n        let moved = self.h.r@move\n", "self.h.r@move")]
    public void TheConstructionReceiverForbidsInheritedComputedAndMovingAccess(string declarations, string at, params string[] mir)
    {
        var source = declarations + "public func main() => ()\n";
        var start = source.LastIndexOf(at, StringComparison.Ordinal);
        (string, int, int)[] expected = [(nameof(DiagnosticCode.InvalidAssignment_Kd), start, at.Length), .. mir.Select(code => (code, start, at.Length))];
        Assert.Equal(expected, DiagnosticCorpus.Check(source).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start, x.Span.Value.Length)));
    }

    // SPEC 6.3.4, 7.3.2-7.3.3: a call whose group has a receiver shape acquires the construction receiver, before or after placement and
    // whatever the receiver form: one InvalidAssignment_Kd at the call's own `self` (an empty snippet), the call resting on it. The call's
    // independent failures keep their records (SPEC 23.1.2): a failed argument, a mismatched one, a failed Type argument, a waiting
    // anonymous function, an object-borrow receiver's fit. Before placement A1's record stays (PLAN G1324). Each record is a code and the
    // snippet it spans, after the call. A Type function named through `self` takes no receiver: the value path fails at `self.seed`
    // (QualificationRequired_Kd, SPEC 9.6 ¶2, O-569 (a)), and the call rests on it.
    [Theory]
    [InlineData(Placed + "        let h = self.peek()\n    func peek(self: ref/Self) -> i32 => self.a\n", "self.peek()", "InvalidAssignment_Kd|")]
    [InlineData(Placed + "        self.bump()\n    func bump(self: uniq/Self) => self.a += 1\n", "self.bump()", "InvalidAssignment_Kd|")]
    [InlineData("struct S\n    Self is Copy\n    var a: i32\n    public init()\n        self.a = 1\n        let h = self.get()\n    func get(self: Self) -> i32 => self.a\n", "self.get()", "InvalidAssignment_Kd|")]
    [InlineData(Placed + "        self.consume()\n    func consume(self: Self) => ()\n    drop => ()\n", "self.consume()", "InvalidAssignment_Kd|")]
    [InlineData("struct S\n    var a: i32\n    public init()\n        _ = self.peek()\n        self.a = 1\n    func peek(self: ref/Self) -> i32 => 1\n", "self.peek()", "InvalidAssignment_Kd|", "UninitializedPlace_Kd|self.peek()")]
    [InlineData(Placed + "        let h = self.peek(missing)\n    func peek(self: ref/Self, x: i32) -> i32 => x\n", "self.peek(missing)", "InvalidAssignment_Kd|", "UnresolvedBinding_Kd|missing")]
    [InlineData(Placed + "        let h = self.peek(true)\n    func peek(self: ref/Self, x: i32) -> i32 => x\n", "self.peek(true)", "InvalidAssignment_Kd|", "NoApplicableOverload_Kd|self.peek(true)")]
    [InlineData(Placed + "        let h = self.pick<Missing>(1)\n    func pick<T>(self: ref/Self, x: i32) -> i32 => x\n", "self.pick<Missing>(1)", "InvalidAssignment_Kd|", "UnresolvedBinding_Kd|Missing")]
    [InlineData(Placed + "        let h = self.apply(func (x) => x + missing)\n    func apply(self: ref/Self, f: (i32) -> i32) -> i32 => f(self.a)\n", "self.apply(func (x) => x + missing)", "InvalidAssignment_Kd|", "UnresolvedBinding_Kd|missing")]
    [InlineData("open " + Placed + "        let h = self.g()\n    public virtual func g(self: objref/Self) -> i32 => self.a\n", "self.g()", "InvalidAssignment_Kd|", "NoApplicableOverload_Kd|self.g()")]
    [InlineData(Placed + "        let h = self.seed(1)\n    func seed(x: i32) -> i32 => x + 1\n", "self.seed(1)", "QualificationRequired_Kd|self.seed")]
    public void AMethodCallOnTheConstructionReceiverIsRecordedAtItsReceiver(string declarations, string call, params string[] records)
    {
        var source = declarations + "public func main() => ()\n";
        var at = source.IndexOf(call, StringComparison.Ordinal);
        var expected = records.Select(static record => record.Split('|')).Select(parts => parts[1].Length == 0 ? (parts[0], at, 4) :
            (parts[0], source.IndexOf(parts[1], at, StringComparison.Ordinal), parts[1].Length));
        Assert.Equal(expected.Order(), DiagnosticCorpus.Check(source).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start, x.Span.Value.Length)).Order());
    }

    // SPEC 6.3.4, 7.3.3: in a constructor, a method call on an initialized own Field (a shared Receiver Expression) and a Type function
    // call are no method calls on the construction receiver.
    [Fact]
    public void AConstructorCallsMethodsOfItsFieldsAndTypeFunctions()
    {
        const string Source = "struct Inner\n    var v: i32\n    public init(v: i32) => self.v = v\n    public func get(self: ref/Self) -> i32 => self.v\n" +
            "struct Tally\n    var inner: Inner\n    var count: i32\n    public init(start: i32)\n        self.inner = Inner.init(start)\n" +
            "        self.count = self.inner.get() + Tally.seed(start)\n    func seed(x: i32) -> i32 => x + 1\npublic func main() => ()\n";
        Assert.Empty(DiagnosticCorpus.Check(Source).Diagnostics);
    }

    // SPEC 6.3.4, IMPL A.4 (D-932): a constructor's own Field is found at every depth below `self` (OwnedPathRoot has no bound of its
    // own: SyntaxNesting's): a Take k steps below `self` is InvalidAssignment_Kd (no Non-Copy value is moved out of them) and an
    // exclusive borrow is valid; a 64-step bound let the Take through Binding at k = 65, refused only by MIR's MovedPlace_Kd at `init`
    // (class 4), and refused the borrow with a Language error (class 3). A generic struct (Layout's 64-level window).
    [Theory]
    [InlineData(63, "@move", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData(64, "@move", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData(65, "@move", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData(63, "@uniq")]
    [InlineData(64, "@uniq")]
    [InlineData(65, "@uniq")]
    public void AConstructorsDeepFieldIsItsOwnAtEveryDepth(int k, string acquisition, params string[] codes)
    {
        var type = new string('(', k - 1) + "Array<i32>" + string.Concat(Enumerable.Repeat(", i32)", k - 1));
        var source = $"struct C<T>\n    internal var t: {type}\n    public init(t: {type})\n        self.t = t@move\n" +
            $"        let a = self.t{string.Concat(Enumerable.Repeat(".0", k - 1))}{acquisition}\npublic func main() => ()\n";
        var at = source.IndexOf("let a = ", StringComparison.Ordinal) + 8;
        Assert.Equal(codes.Select(x => (x, at)), DiagnosticCorpus.Check(source).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start)));
    }

    // SPEC 6.3.4, 15.1.5, 15.6.2, 15.6.5 (DECISIONS R7-M939): a constructor's initialized Fields are lent exclusively, and their Loans are
    // judged as any: a write, a second borrow, a read and an `exchange` while a borrow lives conflict, an early exit and a read of
    // `start` do not, and a stored reference Field takes no borrow of an own Field or of a local. Each row: its records, each at the last
    // place of its text.
    [Theory]
    [InlineData(Tally + "        _ = self.total@exchange(5)\n")]
    [InlineData(Tally + "        let r = self.total@uniq/i32\n")]
    [InlineData(Tally + "        let old = self.buffer@exchange(Buffer.init())\n")]
    [InlineData(Tally + "        Audit.change(self.buffer@uniq)\n")]
    [InlineData(Tally + "        let r = self.buffer@uniq\n        self.buffer = Buffer.init()\n        Audit.change(r)\n", "ComparisonLoanConflict_Kd|self.buffer = Buffer.init()")]
    [InlineData(Tally + "        let r = self.buffer@uniq\n        let s = self.buffer@uniq\n        Audit.change(r)\n        Audit.change(s)\n", "ComparisonLoanConflict_Kd|self.buffer@uniq")]
    [InlineData(Tally + "        let r = Audit.pass(self.buffer@uniq)\n        let n = Audit.read(self.buffer@ref)\n        Audit.change(r)\n", "ComparisonLoanConflict_Kd|self.buffer@ref")]
    [InlineData(Tally + "        let r = self.buffer@uniq\n        let old = self.buffer@exchange(Buffer.init())\n        Audit.change(r)\n", "ComparisonLoanConflict_Kd|self.buffer@exchange")]
    [InlineData(Tally + "        let r = self.buffer@uniq\n        if start > 0\n            return\n        Audit.change(r)\n")]
    [InlineData(Tally + "        let r = self.buffer@uniq\n        let k = start + 1\n        Audit.change(r)\n")]
    [InlineData(Holder + "        let old = self.view@exchange(self.buffer@ref)\n", "UnsatisfiedOriginRelation_Kd|self.buffer@ref")]
    [InlineData(Holder + "        var local = Buffer.init()\n        let old = self.view@exchange(local@ref)\n", "UnsatisfiedOriginRelation_Kd|local@ref")]
    [InlineData(Holder + "        let old = self.view@exchange(other)\n")]
    public void AConstructorsFieldsAreLentExclusively(string declarations, params string[] records)
        => AssertRecords(declarations, records);

    // SPEC 6.3.4, 7.3, 4.7.1, 11.2 (DECISIONS R7-M939): a method with an exclusive receiver called on an initialized own Field of a constructor:
    // on the Field, on an element of it (an Array's was a false InvalidAssignment_Kd) and on a pair layer (a false NoApplicableOverload_Kd),
    // placed on each way; not on a Field that one way leaves unset, a `let` Field, or through a custom `set`.
    [Theory]
    [InlineData(Bag + "        self.items = []\n        self.items.append(1)\n        self.rows = [[], []]\n        self.rows[1].append(self.items.length@i32)\n        self.kept = []\n")]
    [InlineData(Bag + "        self.rows = []\n        self.kept = []\n        if wide => self.items = [1]\n        else => self.items = []\n        self.items.append(2)\n")]
    [InlineData(Bag + "        self.rows = []\n        self.kept = []\n        if wide => self.items = [1]\n        self.items.append(2)\n        self.items = []\n", "UninitializedPlace_Kd|self.items.append(2)")]
    [InlineData(Bag + "        self.items = []\n        self.rows = []\n        self.kept = []\n        self.kept.append(1)\n", "InvalidAssignment_Kd|self.kept")]
    [InlineData("struct Dial\n    var level: Array<i32>\n        get\n        set(value: Array<i32>) => storage = value@move\n    public init()\n        self.level = []\n        self.level.append(1)\n", "InvalidAssignment_Kd|self.level")]
    [InlineData(Lamp + "    s is owner or uniq\n" + LampBody)]
    [InlineData(Lamp + "    s is owner or ref\n" + LampBody, "SharedPathAccess_Kd|self.meter")]
    public void AConstructorCallsAMethodWithAnExclusiveReceiverOnItsFields(string declarations, params string[] records)
        => AssertRecords(declarations, records);

    // SPEC 6.3.4, 6.3.5, 16.2, 16.3.2 (DECISIONS R7-M939): what a constructor writes through a lent Field, in its body, in a `defer` and in the
    // `drop` of a local that holds the Field, on an early end and at its own, stands in the finished object, and each value is destroyed once.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AConstructorsLentFieldIsWrittenInItsObject()
    {
        const string Source = """
            struct Meter
                var steps: i32
                public init(steps: i32) => self.steps = steps
                public func step(self: uniq/Self) => self.steps += 1
                public func shown(self) -> i32 => self.steps
                drop => Console.writeLine("meter")
            struct Closer {origin s}
                public let meter: uniq{s}/Meter
                public init(meter: uniq{s}/Meter) => self.meter = meter
                drop
                    self.meter.step()
                    Console.writeLine("closer")
            struct Log
                public var lines: Array<i32>
                public var meter: Meter
                public init(short: bool)
                    self.lines = []
                    self.meter = Meter.init(1)
                    self.lines.append(1)
                    let closer = Closer.init(self.meter@uniq)
                    defer => self.lines.append(2)
                    if short => return
                    closer.meter.step()
                    _ = self.lines@exchange([7, 8, 9])
            do
                let log = Log.init(true)
                Console.writeLine("short")
                require log.lines.length == 2 and log.meter.shown() == 2 else => $abort("short")
            let log = Log.init(false)
            Console.writeLine("long")
            require log.lines.length == 4 and log.lines[3] == 2 and log.meter.shown() == 3 else => $abort("long")
            """;
        NativeAllocationAudit.WriteFixture("InheritedStorageLent", Source, 3, 3, 48, "closer\nshort\nmeter\ncloser\nlong\nmeter\n");
    }

    // SPEC 6.3.4, 16.3.1, 15.6.5: the construction and the destruction receiver are Places of their own, never a parameter: a borrow of
    // a receiver Field and a borrow of the first parameter have distinct Origins, and both receivers take one reserved receiver slot.
    [Fact]
    public void TheSpecialReceiversArePlacesOfTheirOwn()
    {
        var c = MinimalEmissionTest.Analyze("struct S\n    var n: i32\n    public init(x: i32)\n        self.n = x\n        let a = self.n@ref\n" +
            "        let b = x@ref\n        _ = a\n        _ = b\n    drop\n        let c = self.n@ref\n        _ = c\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var borrows = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>()
            .Select(static x => (Text: x.ToString(), Origin: x.TypeOf()!.Origin!)).ToArray();
        var receiver = borrows.Where(static x => x.Text == "self.n@ref").Select(static x => x.Origin).ToArray();
        var parameter = Assert.Single(borrows, static x => x.Text == "x@ref").Origin;
        Assert.Equal(2, receiver.Length);
        Assert.NotSame(receiver[0], parameter);
        Assert.All(receiver, static x => Assert.Equal(Binding.ReceiverSlot, x.Slot));
    }

    // SPEC 6.3.4, 15.6.5: a borrow of a construction receiver's Field is no borrow of a parameter, so moving a parameter while the
    // borrow lives is valid, whatever the parameter's position.
    [Theory]
    [InlineData("start: string, other: i32")]
    [InlineData("other: i32, start: string")]
    public void AReceiverFieldBorrowIsNoBorrowOfAParameter(string parameters)
    {
        var source = "group Audit\n    public func see<T>(value: ref/T) => ()\n    public func consume(s: string) => ()\nstruct Tally\n    var count: i32\n" +
            "    var total: i32\n    public init(" + parameters + ")\n        self.count = other\n        self.total = 0\n        let b = self.count@ref\n" +
            "        Audit.consume(start@move)\n        Audit.see(b)\npublic func main() => ()\n";
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    // SPEC 7.2.3, 6.3.4: a default sees only the parameters before its own; the construction receiver is no parameter, in any position.
    [Theory]
    [InlineData("public init(a: i32 = self.n)")]
    [InlineData("public init(a: i32, b: i32 = self.n)")]
    public void ADefaultDoesNotSeeTheConstructionReceiver(string header)
    {
        var source = "struct S\n    var n: i32\n    " + header + "\n        self.n = 1\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnresolvedBinding_Kd), source.IndexOf("self.n)", StringComparison.Ordinal)), (error.Code, error.Span!.Value.Start));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void BaseConstructionPrecedesOwnInitializersAndDestructionFollowsOwnFields()
    {
        const string Source = """
            struct Resource
                drop => Console.writeLine("resource")
            group Helpers
                public func initialValue() -> i32
                    Console.writeLine("field")
                    return 42
            open struct Base
                let id: i32
                protected init(value: i32)
                    self.id = value
                    Console.writeLine("base init")
                drop
                    require self.id == 12 else => $abort("base storage")
                    Console.writeLine("base")
            struct Leaf: Base
                public let extra: i32 = Helpers.initialValue()
                let resource: Resource = Resource.init()
                public init(value: i32): base(value) => Console.writeLine("leaf init")
                drop => Console.writeLine("leaf")
            let item = Leaf.init(12)
            require item.extra == 42 else => $abort("own storage")
            """;
        NativeAllocationAudit.WriteFixture("InheritedStorageOrder", Source, 0, 0, 0, "base init\nfield\nleaf init\nleaf\nresource\nbase\n");
    }

    [Fact]
    public void NestedBasePrefixesKeepTheirPaddingAndDestructors()
    {
        const string Source = """
            open struct Base
                let small: i8
                let large: i64
                protected init()
                    self.small = 7
                    self.large = 123456
                drop
                    require self.small == 7 and self.large == 123456 else => $abort("prefix")
                    Console.writeLine("base")
            open struct Middle: Base
                let extra: i8
                protected init(): base() => self.extra = 11
                drop
                    require self.extra == 11 else => $abort("middle")
                    Console.writeLine("middle")
            struct Leaf: Middle
                public let extraLeaf: i32
                public init(): base() => self.extraLeaf = 23
                drop => Console.writeLine("leaf")
            let item = Leaf.init()
            require item.extraLeaf == 23 else => $abort("leaf")
            """;
        ScalarEmissionTest.EmitFixture("InheritedStoragePadding", Source, "leaf\nmiddle\nbase\n");
    }

    [Fact]
    public void ZeroSizedBaseStillRunsItsDestructor()
    {
        const string Source = """
            open struct Base
                protected init() => ()
                drop => Console.writeLine("base")
            struct Leaf: Base
                public let extra: i64
                public init(): base() => self.extra = 42
            let item = Leaf.init()
            require item.extra == 42 else => $abort("own storage")
            """;
        ScalarEmissionTest.EmitFixture("InheritedStorageZero", Source, "base\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void MovingEveryOwnFieldStillDestroysTheCompleteBaseRemainder()
    {
        const string Source = """
            open struct Base
                let name: string
                protected init() => self.name = "base"
                drop => Console.writeLine(self.name)
            struct Leaf: Base
                public let text: string
                public init(): base() => self.text = "own"
            func run(move: bool)
                let item = Leaf.init()
                if move
                    let taken = item.text@move
                    Console.writeLine(taken)
            run(true)
            run(false)
            """;
        NativeAllocationAudit.WriteFixture("InheritedStoragePartial", Source, 0, 0, 0, "own\nbase\nbase\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void DynamicTypeTestsUseTheVerifiedBaseMapAndDestroyTheCompletePayload()
    {
        const string Source = """
            open struct Base
                let value: i32
                protected init() => self.value = 10
                drop
                    require self.value == 10 else => $abort("base contents")
                    Console.writeLine("base")
            struct Leaf: Base
                let extra: i32
                public init(): base() => self.extra = 20
                drop
                    require self.extra == 20 else => $abort("leaf contents")
                    Console.writeLine("leaf")
            struct Other
            let owner = Leaf.init()@obj
            require owner is Leaf and owner is Base and owner is not Other else => $abort("dynamic identity")
            """;
        NativeAllocationAudit.WriteFixture("InheritedStorageObject", Source, 1, 1, 24, "leaf\nbase\n");
    }

    // The records a program publishes, each its code and, after `|`, the text at whose last place it stands.
    private static void AssertRecords(string declarations, string[] records)
    {
        var source = declarations + "public func main() => ()\n";
        Assert.Equal(
            records.Select(static x => x.Split('|')).Select(x => (x[0], source.LastIndexOf(x[1], StringComparison.Ordinal))),
            DiagnosticCorpus.Check(source).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start)));
    }
}
