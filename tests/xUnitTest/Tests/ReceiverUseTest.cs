// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 12.7 (the owner's O-977 (A)): the <c>uniq/Self</c> receiver of an open struct may be a part of a larger object, so its body uses the
/// whole of <c>self</c> exclusively only to reach a part of it or as a receiver.</summary>
public sealed class ReceiverUseTest
{
    private const string Declarations = "struct Base\n    Self is Copy\n    public var count: i32 = 0\n    public init() => ()\n    public func one(self: uniq/Self) => self.count += 1\n" +
        "    public func add(self: uniq/Self, n: i32) => self.count += n\n    public func late(n: i32, self: uniq/Self) => self.count += n\n" +
        "    public func take(self: uniq/Self, other: uniq/Base) => other.count += 1\n    public func slot(self: uniq/Self) -> uniq{self}/i32 => self.count@uniq\n" +
        "    public func act(self: uniq/Self, o: uniq/Base, c: bool)\n        {0}\n" +
        "struct Guard {origin a}\n    let held: uniq{a}/Base\n    public init(held: uniq{a}/Base) => self.held = held\n" +
        "group Parts\n    public func bump(b: uniq/Base) => b.count += 1\n    public func raise(n: uniq/i32) => n@follow += 1\n    public func read(b: ref/Base) -> i32 => b.count\n    public func same<T>(x: T) -> T => x@move\n";

    // The receivers and bodies other than an ordinary method's: a fluent and a shared result, a setter, a specialization, a generic struct, the
    // witness of a requirement, an element selected by indexUniq, and the adapter of an Iterator.
    private const string Fluent = "struct Base\n    public var count: i32 = 0\n    public init() => ()\n    public func add(self: uniq/Self, n: i32) -> {0}\n";
    private const string Setter = "struct Base\n    public var count: i32 = 0\n    public var level: i32 = 0\n        set(value: i32)\n            storage = value\n            {0}\n    public init() => ()\n";
    private const string Special = "struct Base\n    public var count: i32 = 0\n    public init() => ()\n    public func put<T>(self: uniq/Self) => self.count += 1\n    specialize func put<i32>(self: uniq/Self) => {0}\n";
    private const string Generic = "struct Base<T>\n    T is Copy\n    public var item: T\n    public init(item: T) => self.item = item\n    public func reset(self: uniq/Self, item: T) => {0}\n";
    private const string Witness = "struct Base\n    Self is Resets\n    public var count: i32 = 0\n    public init() => ()\n    public func reset(self: uniq/Self) => {0}\ncontract Resets\n    func reset(self: uniq/Self)\n";
    private const string Element = "struct Base\n    Self is UniqIndexable<isize>\n    associate Element is {0}\n";
    private const string Counted = "\n    public var count: i32 = 0\n    public init() => ()\n";
    private const string Steps = "struct Base\n    Self is Iterator\n    associate Iterator.Item is i32{0}\n";
    private const string Next = Counted + "    public func next(self: uniq/Self) -> Option<i32> => .None\n";

    // Each form that would hold or write the whole, its record's place and a way out. A sealed struct is always complete, so it keeps them all.
    [Theory]
    [InlineData("self@follow = Base.init()", "self@follow", "self.count = 0")]
    [InlineData("_ = self@follow@exchange(Base.init())", "self@follow", "_ = self.count@exchange(0)")]
    [InlineData("self@follow@swap(o)", "self@follow", "self.count@swap(o.count@uniq)")]
    [InlineData("o@follow@swap(self)", "self", "o.count@swap(self.count@uniq)")]
    [InlineData("let me = self\n        me.count = 1", "self", "let me: ref/Self = self\n        self.count = me.count + 1")]
    [InlineData("let me = self@follow@uniq\n        me.count = 1", "self@follow", "let me = self@follow@ref\n        self.count = me.count + 1")]
    [InlineData("let me = self@move\n        me.count = 1", "self", "let me = self.count@uniq\n        me@follow = 1")]
    [InlineData("let me = (self)\n        me.count = 1", "(self)", "let me: ref/Self = (self)\n        self.count = me.count + 1")]
    [InlineData("var me = o\n        me = self\n        me.count = 1", "self", "var me: ref/Self = o\n        me = self\n        o.count = me.count")]
    [InlineData("match self\n            let me => me.count = 1", "self", "match self@follow@ref\n            let me => o.count = me.count")]
    [InlineData("let t = if c => self else => o\n        t.count = 1", "self", "let t = if c => self.count@uniq else => o.count@uniq\n        t@follow = 1")]
    [InlineData("(if c => self else => o).one()", "self", "if c => self.one() else => o.one()")]
    [InlineData("let t = match c\n            true => self\n            false => o\n        t.count = 1", "self", "let t: ref/Self = match c\n            true => self\n            false => o\n        self.count = t.count")]
    [InlineData("let t = do\n            exit self\n        t.count = 1", "self", "let t = do\n            exit self.count@uniq\n        t@follow = 1")]
    [InlineData("Parts.bump(self)", "self", "Parts.raise(self.count@uniq)")]
    [InlineData("Parts.bump(b: self@follow@uniq)", "self@follow", "self.one()")]
    [InlineData("defer => Parts.bump(self)\n        self.count = 1", "self", "defer => self.one()\n        self.count = 1")]
    [InlineData("o.take(self)", "self", "self.take(o)")]
    [InlineData("Base.take(o, self)", "self", "Base.take(self, o)")]
    [InlineData("Parts.same(self).one()", "self", "Parts.same(self.count@uniq)@follow += 1")]
    [InlineData("let f = Base.one\n        f(self)", "self", "let f = Base.one\n        f(o)")]
    [InlineData("let g = Guard.init(self)", "self", "let g = Guard.init(o)")]
    [InlineData("let p: Option<uniq/Base> = .Some(self)", "self", "let p: Option<ref/Base> = .Some(self)")]
    [InlineData("let t = (self, 1)\n        t.0.count = 1", "self", "let t = (self.count@uniq, 1)\n        t.0@follow = 1")]
    [InlineData("var a: Array<uniq/Base> = [self]\n        a[0].count = 1", "self", "var a: Array<uniq/i32> = [self.count@uniq]\n        a[0]@follow = 1")]
    [InlineData("var g = func [self] () => self.count = 1\n        g()", "self", "let g = func [self@ref] () -> i32 => self.count\n        o.count = g()")]
    [InlineData("var g = func [self@move] () => self.count = 1\n        g()", "self@move", "let g = func [self@ref] ()\n            let h = func [self@ref] () -> i32 => self.count\n            _ = h()\n        g()")]
    [InlineData("_ = self", "self", "_ = self.count")]
    public void TheWholeReceiverIsNeitherHeldNorWritten(string body, string use, string wayOut) => Judge(Declarations, body, use, wayOut);

    [Theory]
    [InlineData(Fluent, "uniq{self}/Self\n        self.count += n\n        return self", "self", "uniq{self}/i32\n        self.count += n\n        return self.count@uniq")]
    [InlineData(Fluent, "uniq{self}/Self => self", "self", "ref{self}/Self => self")]
    [InlineData(Setter, "self@follow = Base.init()", "self@follow", "self.count += 1")]
    [InlineData(Special, "self@follow = Base.init()", "self@follow", "self.count += 2")]
    [InlineData(Generic, "self@follow = Base<T>.init(item)", "self@follow", "self.item = item")]
    [InlineData(Witness, "self@follow = Base.init()", "self@follow", "self.count = 0")]
    [InlineData(Element, "Base" + Counted + "    public func index(self: ref/Self, key: ref/isize) -> ref{self}/Base => self\n    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/Base => self", "self", "i32" + Counted + "    public func index(self: ref/Self, key: ref/isize) -> ref{self}/i32 => self.count@ref\n    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/i32 => self.count@uniq")]
    [InlineData(Steps, "\n    Self is UniqIterable\n    associate UniqIterable.IteratorType{origin source} is Kimi.Iteration.BorrowingIterator<Self>{source}" + Next + "    public func iterateUniq(self: uniq/Self) -> Kimi.Iteration.BorrowingIterator<Self>{self} => Kimi.Iteration.borrowing(self)", "self", Next + "    public func run(it: uniq/Base)\n        for n in Kimi.Iteration.borrowing(it) => ()")]
    public void EveryBodyOfSuchAReceiverKeepsTheRule(string source, string body, string use, string wayOut) => Judge(source, body, use, wayOut);

    // A part and a receiver, in every spelling (SPEC 3.4.3, 7.3.3, 7.3.4), and the shared uses of the whole.
    [Theory]
    [InlineData("self@follow.count += 1\n        (self).count += 1\n        self@follow@uniq.count += 1\n        self.slot()@follow += 1")]
    [InlineData("self.one()\n        (self).one()\n        self@follow.one()\n        self@follow@uniq.one()\n        self@move.one()")]
    [InlineData("Base.one(self)\n        Base.one((self))\n        Base.one(self@follow@uniq)\n        Self.add(self: self, n: 1)\n        Base.late(1, self)")]
    [InlineData("o.count = Parts.read(self) + Parts.read(self@follow@ref)\n        let copy = self@follow\n        let view = self@ref\n        o.count += copy.count + view.count")]
    [InlineData("unsafe\n            let p = self@follow@raw\n            (*p).count = 1")]
    public void APartAReceiverAndASharedUseAreValid(string body)
        => Assert.Empty(RawPointerSyntaxTest.Records("open " + Declarations.Replace("{0}", body, StringComparison.Ordinal)));

    // Only the `uniq/Self` receiver of an open struct is limited: not a Type function's parameter, a group's `self`, an object receiver or a
    // struct declared inside one.
    [Theory]
    [InlineData("open struct Base\n    public init() => ()\n    public func renew(b: uniq/Base) -> uniq{b}/Base\n        let me = b\n        me@follow = Base.init()\n        return me")]
    [InlineData("open struct Base\n    public init() => ()\ngroup Bases\n    public func renew(self: uniq/Base) => self@follow = Base.init()")]
    [InlineData("open struct Base\n    public init() => ()\n    public func same(self: objuniq/Self) -> objuniq{self}/Self\n        let me = self\n        return me\n    public func view(self: objref/Self) -> objref{self}/Self => self")]
    [InlineData("open struct Base\n    public init() => ()\n    public struct Cell\n        public init() => ()\n        public func reset(self: uniq/Self) => self@follow = Cell.init()")]
    public void OtherReceiversAndParametersKeepTheWhole(string source) => Assert.Empty(RawPointerSyntaxTest.Records(source));

    // SPEC 23.1.2: the record stands beside every other failure of the body, and a use that its failed consumer never took has none.
    [Theory]
    [InlineData("let x: bool = 1\n        Parts.bump(self)", "TypeMismatch_Kd: 1 | WholeReceiverUse_Kd: self")]
    [InlineData("Parts.bump(self)\n        self@follow = Base.init()", "WholeReceiverUse_Kd: self | WholeReceiverUse_Kd: self@follow")]
    [InlineData("Parts.bump(self, 1)", "NoApplicableOverload_Kd: Parts.bump(self, 1)")]
    public void TheRecordStandsBesideTheOthers(string body, string records)
        => Assert.Equal(records.Split(" | "), RawPointerSyntaxTest.Records("open " + Declarations.Replace("{0}", body, StringComparison.Ordinal)));

    // SPEC 3.4.3, 12.7: a layer that may be exclusive reaches a part and is a receiver as `@uniq` does, and held it is the whole; a bare read of a Non-Copy
    // struct asks for a Copy and not for exclusive access, so its record is that one alone.
    [Theory]
    [InlineData("open struct Base\n    public var count: i32 = 0\n    public init() => ()\n    public func look(self: ref/Self) -> i32 => self.count\n    public func via<s/T>(self: uniq/Self, k: s/T, o: uniq/Base)\n        s is ref or uniq\n        o.count = (self@follow@s).count + (self@follow@s).look()", "")]
    [InlineData("open struct Base\n    public var count: i32 = 0\n    public init() => ()\n    public func look(self: ref/Self) -> i32 => self.count\n    public func via<s/T>(self: uniq/Self, k: s/T, o: uniq/Base)\n        s is ref or uniq\n        let me = self@follow@s", "WholeReceiverUse_Kd: self@follow")]
    [InlineData("open struct Base\n    public init() => ()\n    public func act(self: uniq/Self)\n        let x = self@follow", "TransferRequired_Kd: self@follow")]
    public void ALayerThatMayBeExclusiveAndABareRead(string source, string records)
        => Assert.Equal(records, string.Join(" | ", RawPointerSyntaxTest.Records(source)));

    // The Note is the form that may take the whole, by how the use takes it; the related location is the struct that is open.
    [Theory]
    [InlineData("self@follow = Base.init()", "Taken", "a function without self takes the whole object, as in func renew(target: uniq/Base): its argument is always a complete Base")]
    [InlineData("let me = self", "Named", "a name holds the whole only shared, as in let whole: ref/Base = self; what is written is reached through self")]
    [InlineData("let g = func [self] () => ()", "Captured", "a Closure captures the whole only shared, as self@ref")]
    public void TheNoteGivesTheWayOut(string body, string use, string note)
    {
        var c = MinimalEmissionTest.Analyze("open " + Declarations.Replace("{0}", body, StringComparison.Ordinal));
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(c.Diagnostics.Finalize().Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.WholeReceiverUse_Kd), DiagnosticSeverity.Error, DiagnosticCategory.Language, note), (record.Code, record.Severity, record.Category, record.Note));
        Assert.Equal([("use", use)], record.Reason!.Select(static x => (x.Name, x.Value)));
        Assert.Equal(("declaration", "open struct"), Assert.Single(record.Related!) is var related ? (related.Role, related.Label) : default);
    }

    private static void Judge(string source, string body, string use, string wayOut)
    {
        var written = source.Replace("{0}", body, StringComparison.Ordinal);
        Assert.Equal(["WholeReceiverUse_Kd: " + use], RawPointerSyntaxTest.Records("open " + written));
        Assert.Empty(RawPointerSyntaxTest.Records(written));
        Assert.Empty(RawPointerSyntaxTest.Records("open " + source.Replace("{0}", wayOut, StringComparison.Ordinal)));
    }
}
