// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 5.6: Kimi.Raw. allocate is safe and Aborts on a negative count or an unrepresentable size; a zero-byte request returns a
// nonnull substitute that release ignores. release and initialize are unsafe; initialize moves its value in and destroys
// nothing, and placed values leave the storage only through raw Place Take or relocation (SPEC 5.2).
public class RawStorageTest
{
    // SPEC 5.6's Buffer and BufferView (S1 h30): a `during self` Field written in an unsafe context in the constructor, with no claim, and
    // read through each borrow.
    internal const string Buffer = "public struct Buffer<T>\n    internal let data: raw/T during self\n    internal var length: isize\n    let capacity: isize\n" +
        "    public init(capacity: isize)\n        unsafe => self.data = Raw.allocate<T>(capacity)\n        self.length = 0\n        self.capacity = capacity\n" +
        "    public func push(self: uniq/Self, value: T)\n        require self.length < self.capacity else => $abort(\"Buffer is full\")\n" +
        "        unsafe => Raw.initialize(self.data + self.length, value@move)\n        self.length += 1\n" +
        "    public func get(self: ref/Self, index: isize) -> ref/T\n        require 0 <= index and index < self.length else => $abort(\"Index out of range\")\n" +
        "        unsafe => return self.data[index]@ref\n" +
        "    public func items(self: ref/Self) -> Slice<T>\n        unsafe => return Raw.slice(self.data, self.length)\n" +
        "    public func view(self: ref/Self) -> BufferView<T>\n        return BufferView<T>.init(self)\n" +
        "    drop\n        let data = self.data\n        while self.length > 0\n            self.length -= 1\n            unsafe => _ = data[self.length]@move\n" +
        "        unsafe => Raw.release(data)\n" +
        "public struct BufferView<T> {source}\n    let loan: Loan<ref/Buffer<T> during source>\n    let data: raw/T\n    let length: isize\n" +
        "    internal init(buffer: ref/Buffer<T> during source)\n        self.data = buffer.data\n        self.length = buffer.length\n        self.loan = Loan.init(buffer)\n" +
        "    public func get(self: ref/Self, index: isize) -> ref/T during self.source\n        require 0 <= index and index < self.length else => $abort(\"Index out of range\")\n" +
        "        unsafe => return self.data[index]@ref\n";

    // A struct holding `during self` layers alone and in a Tuple, and an enum with a `during self` payload (SPEC 5.7, DECISIONS R4-M105).
    internal const string Block = "struct Block\n    internal var data: raw/u8 during self\n    internal var pair: (raw/u8 during self, isize)\n" +
        "    internal var arr: [2 of raw/u8 during self]\n" +
        "    public init()\n        unsafe\n            self.data = Raw.allocate<u8>(1)\n            self.pair = (Raw.allocate<u8>(1), 1)\n" +
        "        self.arr = [null, null]\n    drop => unsafe => Raw.release(self.data)\n" +
        "enum Cell\n    Some(raw/u8 during self)\n    Two((raw/u8 during self, i32))\n    None\n" +
        "struct Outer\n    internal var inner: Block\n    public init(fresh: raw/u8)\n        self.inner = Block.init()\n        {0}\n" +
        "func reset(fresh: raw/u8, shared: raw/u8 during static)\n    var b = Block.init()\n    {1}\n";

    // Block's construction line ({0}) closed, then a struct holding Block inline beside its own `during self` layer, its constructor's
    // last lines or a drop following (SPEC 5.7: in its bodies the nested layer's holding value is `self.inner`, not the receiver).
    private const string Nested = "()\nstruct Nest\n    internal var own: raw/u8 during self\n    internal var inner: Block\n    public init(fresh: raw/u8)\n" +
        "        self.own = null\n        self.inner = Block.init()\n";

    // A view whose raw Field states the slot a shared Loan keeps (bu23 S1), and a remainder whose raw Field states the slot an exclusive
    // Loan keeps (S2, S3).
    private const string View = "struct View<T> {source}\n    internal let loan: Loan<ref/T during source>\n    internal let at: raw/T during source\n" +
        "    public init(target: ref/T during source)\n        self.at = target@follow@raw\n        self.loan = Loan.init(target)\n";

    private const string Remainder = "struct R<E> {source}\n    internal let at: raw/E during source\n    internal let loan: Loan<uniq/E during source>\n";

    // Remainder with a Loan-only slot, whose `at` states no Origin (raw-c C1b-1), for the rows whose subject is another rule; Remainder
    // keeps its stated Field for its own readers until C1b-2b removes it with the last of them.
    private const string LoanOnlyRemainder = "struct R<E> {source}\n    internal let at: raw/E\n    internal let loan: Loan<uniq/E during source>\n";

    // A `during self` raw Field beside a scalar, and SPEC 5.7's Lens with a writable raw Field stating its slot (the final review's B1).
    private const string SelfField = "struct B\n    internal var data: raw/u8 during self\n    internal var n: i32\n    public init()\n        self.data = null\n        self.n = 0\n";
    private const string SlotField = "struct Lens {source}\n    internal let loan: Loan<ref/i32 during source>\n    internal var at: raw/i32 during source\n" +
        "    public init(t: ref/i32 during source)\n        self.at = t@follow@raw\n        self.loan = Loan.init(t)\n";

    // The remainder's initializer from one exclusive element, and a pair taken from it by two raw Place borrows, written through.
    private const string PairInit = "    public init(target: uniq/E during source)\n        self.at = target@follow@raw\n        self.loan = Loan.init(target)\n";

    private const string PairUse = "    var state = source@move\n    unsafe\n        let lower = state.at[0]@uniq\n        let upper = state.at[1]@uniq\n" +
        "        return .Some((lower@move, upper@move))\npublic func main()\n    var xs: [2 of i32] = [1, 2]\n    match pair(R<i32>.init(xs[0]@uniq))\n" +
        "        .Some((let a, let b))\n            a@follow = 3\n            b@follow = 4\n        .None => ()\n" +
        "    require xs[0] == 3 and xs[1] == 4 else => $abort(\"pair\")\n    Console.writeLine(\"Pair\")";

    private const string Resource = "struct Resource\n    public var value: i32\n    public init(value: i32) => self.value = value\n    drop => Console.writeLine(\"drop\")\n";

    // A `during self` raw Field read through a shared receiver, and a Field whose exclusive receiver lends its slot, reached through a
    // pointer stating an exclusive borrow of its holder.
    private const string SelfStore = "struct Store\n    internal var data: raw/i32 during self\n    public init() => self.data = null\n";
    private const string Slots = "struct Counter\n    public var value: i32 = 0\n    public func slot(self: uniq/Self) -> uniq/i32 during self => self.value@uniq\n" +
        "struct Pair\n    public var n: i32 = 0\n    public var c: Counter = Counter.init()\nfunc f() -> i32\n    var b = Pair.init()\n    let u = b@uniq\n    let p = u@follow@raw\n";

    [Fact]
    public void StorageIsAllocatedInitializedTakenAndReleased()
    {
        var source = Resource + """
            struct Pair
                public var text: string
                public var number: i64
                public init(text: string, number: i64)
                    self.text = text@move
                    self.number = number
            public func main()
                let storage = Raw.allocate<Resource>(2)
                unsafe
                    Raw.initialize(storage, Resource.init(1))
                    Raw.initialize(storage + 1, Resource.init(2))
                    require (*storage).value == 1 and storage[1].value == 2 else => $abort("values")
                    let first = (*storage)@move
                    _ = storage[1]@move
                    Raw.release(storage)
                    Console.writeLine("released")
                let pairs = Raw.allocate<Pair>(1)
                let texts = Raw.allocate<string>(1)
                unsafe
                    Raw.initialize(pairs, Pair.init("pair", 7))
                    Raw.initialize(texts, "text")
                    let pair = (*pairs)@move
                    let text = (*texts)@move
                    require pair.text == "pair" and pair.number == 7 and text == "text" else => $abort("aggregate")
                    Raw.release(pairs)
                    Raw.release(texts)
                let units = Raw.allocate<()>(5)
                let none = Raw.allocate<i32>(0)
                require units != null and none != null else => $abort("substitute")
                unsafe
                    Raw.release(units)
                    Raw.release(none)
                    Raw.release(null@raw/i32)
                Console.writeLine("done")
            """;
        ScalarEmissionTest.EmitFixture("RawStorageLifecycle", source, "drop\nreleased\ndrop\ndone\n");
    }

    // SPEC 5.6: slice forms a shared Slice over initialized storage; its result-only Origin is fixed by the caller's expected Type,
    // here the receiver's, and a zero length may use any storage, including null.
    [Fact]
    public void SlicesViewInitializedStorage()
    {
        var source = """
            struct Holder
                let data: raw/i32
                let length: isize
                public init(length: isize)
                    self.data = Raw.allocate<i32>(length)
                    self.length = length
                    var i: isize = 0
                    while i < length
                        unsafe => Raw.initialize(self.data + i, (i * 10)@i32)
                        i += 1
                public func items(self: ref/Self) -> Slice<i32>
                    unsafe => return Raw.slice(self.data, self.length)
                drop
                    unsafe => Raw.release(self.data)
            func emptySlice() -> Slice<i32>
                unsafe => return Raw.slice(null@raw/i32, 0)
            public func main()
                let holder = Holder.init(4)
                var total: i32 = 0
                for item in holder.items()
                    total += item
                let view = holder.items()
                require total == 60 and view.length == 4 and view[3] == 30 else => $abort("view")
                require emptySlice().length == 0 else => $abort("empty")
                Console.writeLine("sliced")
            """;
        ScalarEmissionTest.EmitFixture("RawStorageSlice", source, "sliced\n");
    }

    // SPEC 3.4, 5.2: a value placed in raw storage occupies its own Place, so zero-sized values at one address are placed,
    // taken and destroyed one by one, also by an owning iterator that stops early, and a component of a placed value is
    // taken alone before release.
    [Fact]
    public void ZeroSizedValuesOccupyTheirOwnPlaces()
    {
        var source = """
            struct Token
                drop => Console.writeLine("drop")
            struct Buffer<T>
                let data: raw/T
                var length: isize
                let capacity: isize
                public init(capacity: isize)
                    self.data = Raw.allocate<T>(capacity)
                    self.length = 0
                    self.capacity = capacity
                public func push(self: uniq/Self, value: T)
                    require self.length < self.capacity else => $abort("full")
                    unsafe => Raw.initialize(self.data + self.length, value@move)
                    self.length += 1
                drop
                    let data = self.data
                    while self.length > 0
                        self.length -= 1
                        unsafe => _ = data[self.length]@move
                    unsafe => Raw.release(data)
            func buffer()
                var tokens = Buffer<Token>.init(capacity: 2)
                tokens.push(Token.init())
                tokens.push(Token.init())
                Console.writeLine("buffer")
            func owning()
                let values: Array<Token> = [Token.init(), Token.init(), Token.init()]
                for item in values@move
                    Console.writeLine("item")
                    exit
            func component()
                let p = Raw.allocate<(i64, Token)>(1)
                unsafe
                    Raw.initialize(p, (7, Token.init()))
                    _ = (*p).1@move
                    require (*p).0 == 7 else => $abort("component")
                    Raw.release(p)
                Console.writeLine("component")
            public func main()
                buffer()
                owning()
                component()
            """;
        ScalarEmissionTest.EmitFixture(
            "RawStorageZeroSizedPlaces", source, "buffer\ndrop\ndrop\nitem\ndrop\ndrop\ndrop\ndrop\ncomponent\n");
    }

    [Theory]
    [InlineData("Negative", "-1", "abort KIMI_E_ARG_RANGE: Argument out of range")]
    [InlineData("Oversized", "4611686018427387904", "abort KIMI_E_ALLOC_SIZE: Allocation size exceeds limit")]
    public void InvalidCountsAbort(string name, string count, string message)
        => ScalarEmissionTest.EmitFixture("RawStorageCount" + name, "let count: isize = " + count + "\nlet storage = Raw.allocate<i64>(count)\nConsole.writeLine(\"after\")", string.Empty, 1, "Hello.kimi:2:15: " + message + "\n");

    [Theory]
    [InlineData("let storage = Raw.allocate<i32>(1)", true)]
    [InlineData("Raw.release(null@raw/i32)", false)]
    [InlineData("Raw.initialize(null@raw/i32, 1)", false)]
    [InlineData("let view: Slice<i32> = Raw.slice(null@raw/i32, 0)", false)]
    [InlineData("let bits = Raw.readVolatile(null@raw/u32)", false)]
    [InlineData("Raw.writeVolatile(null@raw/u32, 1)", false)]
    public void EveryRawOperationButAllocateNeedsAnUnsafeContext(string statement, bool valid)
    {
        var diagnostics = DiagnosticCorpus.Check("public func main()\n    " + statement + "\n").Diagnostics;
        if (valid)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal(nameof(DiagnosticCode.UnsafeBlockRequired_Kd), Assert.Single(diagnostics).Code);
        }
    }

    // IMPL 21.6, SPEC 7.6, 10.1 (OSF's rows 2 and 3): a port member is an unsafe function of its declared Types: a call outside an
    // unsafe context needs one, and with a u16 value where its byte goes the call has no applicable candidate. A control register write
    // is unsafe and its read is not (OSF1b, design 4.3's safety rule).
    [Theory]
    [InlineData("    unsafe => X86.writePort8(0x3F8, value)", "")]
    [InlineData("    X86.writePort8(0x3F8, 65)", "UnsafeBlockRequired_Kd X86.writePort8(0x3F8, 65)")]
    [InlineData("    unsafe => X86.writePort8(0x3F8, value@u16)", "NoApplicableOverload_Kd X86.writePort8(0x3F8, value@u16)")]
    [InlineData("    X86.writeCr3(X86.readCr3())", "UnsafeBlockRequired_Kd X86.writeCr3(X86.readCr3())")]
    public void APortWriteIsUnsafeAndTyped(string body, string errors)
        => Assert.Equal(errors, TimeLibraryTest.Errors(MinimalEmissionTest.Check(TargetProfile.None, "public group Board\n    public func send(value: u8)\n    " + body + "\n", "Board.kimi", OutputKind.Library)));

    // SPEC 5.6, 8.7.4, 10.1: the volatile pair's `T is PrimitiveInteger` (the twelve integer Types), so at a float or bool Place the one
    // candidate's Constraint fails and the call has no applicable candidate.
    [Theory]
    [InlineData("func f(p: raw/f64) -> f64\n    unsafe => return Raw.readVolatile(p)", "NoApplicableOverload_Kd: Raw.readVolatile(p)")]
    [InlineData("func f(p: raw/bool)\n    unsafe => Raw.writeVolatile(p, true)", "NoApplicableOverload_Kd: Raw.writeVolatile(p, true)")]
    public void AVolatileAccessIsOfAPrimitiveInteger(string declarations, string record)
        => Assert.Equal([record], RawPointerSyntaxTest.Records(declarations));

    // SPEC 5.6, 8.11.2: allocate is an allocation and release, initialize and the volatile pair are raw accesses; none is an environment
    // effect, a volatile read through an input included (Probe, OSF2's row 25).
    [Fact]
    public void RawOperationsAreNoEnvironmentEffects()
    {
        const string Source = "contract Sink\n    func put(self: uniq/Self, value: i32)\n        effect confined\n" +
            "struct RawSink\n    Self is Sink\n    public func put(self: uniq/Self, value: i32)\n        let storage = Raw.allocate<i32>(1)\n" +
            "        unsafe\n            Raw.initialize(storage, value)\n            Raw.writeVolatile(storage, value)\n            Raw.release(storage)\n" +
            "contract Probe\n    func read(self: uniq/Self) -> u32\n        effect confined\n" +
            "struct Register\n    Self is Probe\n    internal let p: raw/u32\n    public init(p: raw/u32) => self.p = p\n" +
            "    public func read(self: uniq/Self) -> u32\n        unsafe => return Raw.readVolatile(self.p)\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 5.6, 5.7, E12 (S1 h30, h31; DECISIONS R7-M195): Buffer's storage is its own (`during self`): the constructor's write in an
    // unsafe context with no claim (class 1: an Origin relation error before C1a), drop's reads and Take, and the reads through a shared
    // or exclusive receiver; BufferView reads `buffer.data` through `source`, so its Field needs no claim.
    [Fact]
    public void ABufferOwnsItsStorageThroughSelf()
        => Assert.Empty(RawPointerSyntaxTest.Records(Buffer + "func use()\n    var b = Buffer<i32>.init(capacity: 4)\n    b.push(1)\n    let v = b.view()\n    require v.get(0) == 1 else => $abort(\"view\")"));

    // SPEC 5.6 (raw-c plan I12-I15, A1): the `during self` storage is part of the Buffer, so an inserted value keeps its Loans while the
    // Buffer, or the value it moved to, lives: a write of the lender before the last use is a Loan conflict, and after the Buffer's
    // destruction it is valid (I12, I13). A raw element borrows nothing of its target (I14). A result taken or borrowed from the Buffer
    // keeps its shared Loan, so `push` before its last use is a conflict and after it is valid (I15).
    [Theory]
    [InlineData("    var x: i32 = 1\n    var b = Buffer<ref/i32>.init(capacity: 1)\n    b.push(x@ref)\n    x = 2\n    inspect(b.get(index: 0))", "ComparisonLoanConflict_Kd: x = 2")]
    [InlineData("    var x: i32 = 1\n    var b = Buffer<ref/i32>.init(capacity: 1)\n    b.push(x@ref)\n    inspect(b.get(index: 0))\n    _ = b@move\n    x = 2", null)]
    [InlineData("    var x: i32 = 1\n    var b = Buffer<ref/i32>.init(capacity: 1)\n    b.push(x@ref)\n    let c = b@move\n    x = 2\n    inspect(c.get(index: 0))", "ComparisonLoanConflict_Kd: x = 2")]
    [InlineData("    var x: i32 = 1\n    var b = Buffer<ref/i32>.init(capacity: 1)\n    b.push(x@ref)\n    let c = b@move\n    inspect(c.get(index: 0))\n    _ = c@move\n    x = 2", null)]
    [InlineData("    var x: i32 = 1\n    var b = Buffer<raw/i32>.init(capacity: 1)\n    b.push(x@raw)\n    x = 2\n    require b.get(index: 0)@follow == x@raw else => $abort(\"moved\")", null)]
    [InlineData("    var b = Buffer<i32>.init(capacity: 2)\n    b.push(1)\n    let r = b.get(index: 0)\n    b.push(2)\n    inspect(r)", "CallActivationConflict_Kd: b.push(2)")]
    [InlineData("    var b = Buffer<i32>.init(capacity: 2)\n    b.push(1)\n    let r = b.get(index: 0)\n    inspect(r)\n    b.push(2)", null)]
    [InlineData("    var b = Buffer<i32>.init(capacity: 2)\n    b.push(1)\n    let s = b.items()\n    b.push(2)\n    inspect(s)", "CallActivationConflict_Kd: b.push(2)")]
    [InlineData("    var b = Buffer<i32>.init(capacity: 2)\n    b.push(1)\n    let s = b.items()\n    inspect(s)\n    b.push(2)", null)]
    [InlineData("    var b = Buffer<i32>.init(capacity: 2)\n    b.push(1)\n    let r = b.view().get(index: 0)\n    b.push(2)\n    inspect(r)", "CallActivationConflict_Kd: b.push(2)")]
    [InlineData("    var b = Buffer<i32>.init(capacity: 2)\n    b.push(1)\n    let r = b.view().get(index: 0)\n    inspect(r)\n    b.push(2)", null)]
    public void ABufferKeepsTheLoansOfWhatItHoldsAndLends(string body, string? record)
        => Assert.Equal(record is null ? [] : [record], RawPointerSyntaxTest.Records(Buffer + "func inspect<T>(value: T) => ()\nfunc f()\n" + body));

    // SPEC 5.7 Writing a Field, E14 (h31, h47; DECISIONS R7-M195): a constructor's write of a pointer to its owning layer needs an unsafe
    // context and no claim, its source fitting the layer's raw/T; outside one it is UnsafeBlockRequired_Kd at the write (class 4: the
    // Origin relation record at the source went with the rule that reported it). The write stays Resolved, so A1 records nothing.
    [Theory]
    [InlineData("struct B\n    internal let data: raw/i32 during self\n    public init() => self.data = Raw.allocate<i32>(1)", "UnsafeBlockRequired_Kd: self.data = Raw.allocate<i32>(1)")]
    [InlineData(
        "struct Allocation\n    let data: raw/u8 during self\n    init(pointer: raw/u8)\n        unsafe => self.data = pointer\n    drop\n        unsafe => Raw.release(self.data)\n" +
            "    public unsafe func adopt(pointer: raw/u8) -> Allocation\n        return Allocation.init(pointer: pointer)",
        "")]
    public void AConstructorFillsSelfStorageInAnUnsafeContext(string source, string records)
    {
        string[] expected = records.Length == 0 ? [] : [records];
        Assert.Equal(expected, RawPointerSyntaxTest.Records(source));
    }

    // SPEC 5.7 Writing a Field (h31; DECISIONS R7-M195; B's p1): a method's write through its `uniq/Self` receiver puts a pointer in the
    // layer in an unsafe context, its source a raw/u8 with no claim (class 3: the Origin relation record was false).
    [Fact]
    public void AMethodWritesItsLayerInAnUnsafeContext()
        => Assert.Empty(RawPointerSyntaxTest.Records(
            "struct Grow\n    var data: raw/u8 during self\n    public init() => self.data = null\n    drop\n        unsafe => Raw.release(self.data)\n" +
            "    public func grow(self: uniq/Self)\n        let memory = Raw.allocate<u8>(8)\n        unsafe\n            Raw.release(self.data)\n            self.data = memory\n" +
            "func use()\n    var g = Grow.init()\n    g.grow()"));

    // SPEC 5.7 Writing a Field (h31; DECISIONS R7-M195; RC-F5 item 3): a Field initializer writes the layer, and no unsafe context reaches
    // it, so a pointer there is UnsafeBlockRequired_Kd at the declaration; null needs none. Beside a failed part (RC-F22 N2), the
    // declaration, its Type written, stays Resolved, and the layer's part that did not fail puts a pointer there: an independent record
    // beside the part's (SPEC 23.1.2; added on a rejected program, counted: DECISIONS Q13), where an `=` or a Case construction rests on
    // its failed part (AnOwningLayerIsWrittenInAnUnsafeContextAndNeverBorrowedExclusively).
    [Theory]
    [InlineData("data: raw/u8 during self = Raw.allocate<u8>(1)", "UnsafeBlockRequired_Kd: var data: raw/u8 during self = Raw.allocate<u8>(1)")]
    [InlineData("data: raw/u8 during self = null", "")]
    [InlineData(
        "pair: (raw/u8 during self, i32) = (Raw.allocate<u8>(1), nope)",
        "UnsafeBlockRequired_Kd: var pair: (raw/u8 during self, i32) = (Raw.allocate<u8>(1), nope) | UnresolvedBinding_Kd: nope")]
    public void AFieldInitializerOfAnOwningLayerNeedsAnUnsafeContext(string field, string records)
    {
        string[] expected = records.Length == 0 ? [] : records.Split(" | ");
        Assert.Equal(expected, RawPointerSyntaxTest.Records($"struct D\n    internal var {field}\n    public init() => ()"));
    }

    // SPEC 5.7 Writing a Field (h31; DECISIONS R7-M195): a write putting a pointer (any source but the null literal) in an owning raw
    // layer, of the layer's Place or an enclosing Tuple or fixed-array Place element by element, on any path, or a Case construction with
    // such a payload, needs an unsafe context: outside one it is UnsafeBlockRequired_Kd at the write or construction (class 4: the
    // Origin relation record went with the rule that reported it). The source fits the layer's raw/T, so no relation forms. A Move of an
    // enclosing Place is a read; it Moves the whole Place, the layer's element included (SPEC 13.5.3, 15.1.2), so only a whole write
    // restores it. SPEC 5.7 (h31 J4): an exclusive borrow of a layer's Place or an enclosing one, also a receiver's implicit one (SPEC
    // 7.3) or a case of an adaptation (8.15.2), is OwningLayerBorrow_Kd on every path, through a dereference, through `self` in the
    // Type's own constructor or drop and in an unsafe context too (class 4 where it was an Origin relation error, class 1 where it was
    // accepted). Since the MIR decides acceptance (R6-check H5), its records on these Binding-rejected programs are published beside
    // Binding's (DECISIONS R5-M184, until A6's 2g-1; H3b T51, class 4). R7-O1 H (B4: the borrow stays Resolved, so A5 reaches it; Q13
    // rule 3): at an update, G1301 C removes PQ-10's read limit (DECISIONS R7-M129), and the rested Loan of the update's borrow, which
    // the update stores back into the layer, meets b's drop, so A5's located Unsupported_Kd stands at `var b`, the update in an unsafe
    // context needing no other; a Copy or Move of an enclosing Place carries its owner's own-step entry (Z5-R2) and a borrow of a
    // layer's Place or an enclosing one issues its Loan (Z5-R1's R-B), each with no mark, so the record of an exclusive borrow and the
    // record of a write of a Copy stand alone, as does the conflict of the Move beside a shared one; the restore `b.data = fresh` after
    // `b.data@move` reinitializes the Place (SPEC 15.1), so b1's two MovedPlace_Kd, read through the failed write's Opaque node, were
    // false records (removed, Q13).
    [Theory]
    [InlineData("()", "b.data = fresh", "UnsafeBlockRequired_Kd: b.data = fresh")]
    [InlineData("()", "b.data = shared", "UnsafeBlockRequired_Kd: b.data = shared")]
    [InlineData("()", "unsafe => b.data += 1", "")] // V from raw C A3a (S1-h18: the update writes a raw value, which carries no Loan, so none meets b's drop; the release of a displaced pointer is undefined behavior and unchecked); the located Unsupported_Kd at `var b` until then (its rested read's source, the own-step entry, went)
    [InlineData("()", "let w = b.data@uniq", "OwningLayerBorrow_Kd: b.data@uniq")]
    [InlineData("()", "b.pair = (fresh, 1)", "UnsafeBlockRequired_Kd: b.pair = (fresh, 1)")]
    [InlineData("()", "b.pair = (b.data, 1)", "UnsafeBlockRequired_Kd: b.pair = (b.data, 1)")]
    [InlineData("()", "b.arr = [null, fresh]", "UnsafeBlockRequired_Kd: b.arr = [null, fresh]")]
    [InlineData("()", "let q = b.pair\n    b.pair = q", "UnsafeBlockRequired_Kd: b.pair = q")]
    [InlineData("()", "b.pair.0 = fresh", "UnsafeBlockRequired_Kd: b.pair.0 = fresh")]
    [InlineData("()", "b.arr[1] = fresh", "UnsafeBlockRequired_Kd: b.arr[1] = fresh")]
    [InlineData("()", "let w = b.pair.0@uniq", "OwningLayerBorrow_Kd: b.pair.0@uniq")]
    [InlineData("()", "let c = Cell.Some(fresh)", "UnsafeBlockRequired_Kd: Cell.Some(fresh)")]
    [InlineData("()", "let c = Cell.Two((fresh, 1))", "UnsafeBlockRequired_Kd: Cell.Two((fresh, 1))")]
    [InlineData("self.inner.data = fresh", "()", "UnsafeBlockRequired_Kd: self.inner.data = fresh")]
    // On every path: through a dereference (a local reference, a parameter's `@follow`, a raw one's Place needing its own), the receiver
    // in drop, a Copy of a null pointer, inside a Closure in an unsafe block (SPEC 14.3: no permission crosses a Function Boundary), and a
    // Case construction nested in another, whose own payload holds no layer inline.
    [InlineData("()", "let r = b@uniq\n    r.data = fresh", "UnsafeBlockRequired_Kd: r.data = fresh")]
    [InlineData("()\nfunc put(h: uniq/Block, q: raw/u8)\n    h@follow.data = q", "()", "UnsafeBlockRequired_Kd: h@follow.data = q")]
    [InlineData("()\nfunc poke(p: raw/Block, q: raw/u8)\n    (*p).data = q", "()", "UnsafeBlockRequired_Kd: (*p).data = q | UnsafeBlockRequired_Kd: *p")]
    [InlineData("()\nstruct D\n    internal var data: raw/u8 during self\n    public init() => self.data = null\n    drop\n        unsafe => Raw.release(self.data)\n        self.data = Raw.allocate<u8>(1)", "()", "UnsafeBlockRequired_Kd: self.data = Raw.allocate<u8>(1)")]
    [InlineData("()", "let n: raw/u8 = null\n    b.data = n\n    b.data = null", "UnsafeBlockRequired_Kd: b.data = n")]
    [InlineData("()", "unsafe\n        let g = func (h: uniq/Block, r: raw/u8)\n            h@follow.data = r", "UnnecessaryUnsafeBlock_Kd: unsafe | UnsafeBlockRequired_Kd: h@follow.data = r")]
    [InlineData("()\nenum Shell\n    One(Cell)\n    Pair((Cell, i32))\nfunc wrap(q: raw/u8)\n    let a = Shell.One(Cell.Some(q))\n    let b = Shell.Pair((Cell.Some(q), 1))\n    let c = Shell.One(Cell.Some(null))", "()", "UnsafeBlockRequired_Kd: Cell.Some(q) | UnsafeBlockRequired_Kd: Cell.Some(q)")]
    // SPEC 5.7 (DECISIONS R4-M105, BU-24; PLAN G1119): a nested layer, at any depth, read in an outer Type's constructor or drop states
    // no Origin; the write of it to the outer Type's own layer needs an unsafe context. R7-O1 H (B4: the write stays Resolved, so A6
    // reaches the constructor).
    [InlineData(Nested + "        self.own = self.inner.data", "()", "UnsafeBlockRequired_Kd: self.own = self.inner.data")]
    [InlineData(Nested + "    drop\n        self.own = self.inner.data", "()", "UnsafeBlockRequired_Kd: self.own = self.inner.data")]
    [InlineData(Nested + "        ()\nstruct Top\n    internal var own: raw/u8 during self\n    internal var mid: Nest\n    public init()\n        self.own = null\n        self.mid = Nest.init(null)\n        self.own = self.mid.inner.data", "()", "UnsafeBlockRequired_Kd: self.own = self.mid.inner.data")]
    // In the holder's own constructor the read keeps the receiver's Origin, which an unstated pointer written to the local does not fit.
    [InlineData("()\nstruct Own\n    internal var data: raw/u8 during self\n    public init(fresh: raw/u8)\n        self.data = null\n        var p = self.data\n        p = fresh\n        _ = p", "()", "UnsatisfiedOriginRelation_Kd: fresh")]
    [InlineData("()", "let w = b.pair@uniq", "OwningLayerBorrow_Kd: b.pair@uniq")]
    [InlineData("()", "_ = Kimi.Intrinsics.exchange(b.pair@uniq, with: (fresh, 1))", "OwningLayerBorrow_Kd: b.pair@uniq")]
    [InlineData("()", "_ = Kimi.Intrinsics.exchange(b.pair@uniq, with: (null, 1))", "OwningLayerBorrow_Kd: b.pair@uniq")]
    [InlineData("()", "let w = b.arr@(uniq/[2 of raw/u8])", "OwningLayerBorrow_Kd: b.arr@(uniq/[2 of raw/u8])")]
    [InlineData("()", "_ = Kimi.Intrinsics.exchange(b.data@(uniq/raw/u8), with: null)", "OwningLayerBorrow_Kd: b.data@(uniq/raw/u8)")]
    [InlineData("()", "var s = b.arr.sliceUniq()\n    s[0] = fresh", "OwningLayerBorrow_Kd: b.arr")]
    // J4 on every path (class 1: each was accepted): through a dereference (a parameter's `@follow`, a raw one's Place, an implicit
    // receiver borrow), in an unsafe context too, beside its unnecessary block, through `self` in the Type's own drop, and in the case
    // `s = uniq` of an adaptation, once for the conversion; a dereferenced swap keeps its Unproven relation record beside (as on dev).
    [InlineData("()\nfunc put(h: uniq/Block)\n    _ = Kimi.Intrinsics.exchange(h@follow.data@uniq, with: null)", "()", "OwningLayerBorrow_Kd: h@follow.data@uniq")]
    [InlineData("()\nfunc put(h: uniq/Block)\n    unsafe => _ = Kimi.Intrinsics.exchange(h@follow.data@uniq, with: null)", "()", "UnnecessaryUnsafeBlock_Kd: unsafe | OwningLayerBorrow_Kd: h@follow.data@uniq")]
    [InlineData("()\nfunc put(h: uniq/Block, k: uniq/Block)\n    Kimi.Intrinsics.swap(h@follow.data@uniq, k@follow.data@uniq)\n    Kimi.Intrinsics.replace(h@follow.pair@uniq, with: (null, 1))", "()", "OwningLayerBorrow_Kd: h@follow.data@uniq | OwningLayerBorrow_Kd: k@follow.data@uniq | UnprovenOriginRelation_Kd: k@follow.data@uniq | OwningLayerBorrow_Kd: h@follow.pair@uniq")]
    [InlineData("()\nfunc put(p: raw/Block)\n    unsafe\n        _ = Kimi.Intrinsics.exchange((*p).data@uniq, with: null)", "()", "OwningLayerBorrow_Kd: (*p).data@uniq")]
    [InlineData("()\nfunc put(h: uniq/Block)\n    let s = h@follow.arr.sliceUniq()", "()", "OwningLayerBorrow_Kd: h@follow.arr")]
    [InlineData("()\nstruct M\n    internal var pair: (raw/u8 during self, isize)\n    public init() => self.pair = (null, 1)\n    drop\n        let w = self.pair@uniq", "()", "OwningLayerBorrow_Kd: self.pair@uniq")]
    [InlineData("()\nfunc pick<s/T>(w: s/T)\n    s is ref or uniq\n    var c = Block.init()\n    _ = c.data@s", "()", "OwningLayerBorrow_Kd: c.data@s")]
    [InlineData("()", "let r = b@uniq\n    let w = r.pair@uniq", "OwningLayerBorrow_Kd: r.pair@uniq")]
    // A `uniq` match binding of a layer's Place, or of a Tuple holding one, is an exclusive borrow of it (15.1.6 Bindings; class 1, each
    // was accepted): a Case payload's (a local's `c@uniq` and a parameter's `uniq/Cell`; an enum value holds no layer inline, so the
    // Subject has none) and a stored Field's beside the Subject's own (a record added on a rejected program, counted: DECISIONS Q13);
    // the Tuple's other element holds none.
    [InlineData("()", "var c = Cell.Some(null)\n    match c@uniq\n        Cell.Some(let p) => p@follow = null\n        Cell.Two((let p, _)) => p@follow = null\n        Cell.None => ()", "OwningLayerBorrow_Kd: let p | OwningLayerBorrow_Kd: let p")]
    [InlineData("()\nfunc f(c: uniq/Cell)\n    match c\n        Cell.Some(let p) => p@follow = null\n        Cell.Two((let p, _)) => p@follow = null\n        Cell.None => ()", "()", "OwningLayerBorrow_Kd: let p | OwningLayerBorrow_Kd: let p")]
    [InlineData("()", "var c = Cell.Two((null, 1))\n    match c@uniq\n        Cell.Two(let t) => t@follow.1 = 2\n        Cell.Some(_) => ()\n        Cell.None => ()", "OwningLayerBorrow_Kd: let t")]
    [InlineData("()", "match b.pair@uniq\n        (let p, _) => p@follow = null", "OwningLayerBorrow_Kd: b.pair@uniq | OwningLayerBorrow_Kd: let p")]
    [InlineData("()", "match b.pair@uniq\n        (_, let n) => n@follow = 1", "OwningLayerBorrow_Kd: b.pair@uniq")]
    // The borrow's own record (J4, as above). S2-h2/h3: the `raw/u8` element states no Origin, and a raw layer stating no Origin
    // retains nothing, so b's drop meets no live Loan; the former conflict at `var b` is a record removed on a program that stays
    // rejected (counted: DECISIONS Q13).
    [InlineData("()", "for _ in b.arr@uniq => _ = 0", "OwningLayerBorrow_Kd: b.arr@uniq")]
    [InlineData("()", "let w = b.data@move\n    b.data = fresh", "UnsafeBlockRequired_Kd: b.data = fresh")]
    // A Move of an enclosing Place (Z5; Z5-R2: it carries its owner's own-step entry, with no mark): each program's own A1 or A5
    // record, which Binding's former located Unsupported_Kd at the Move hid (SPEC 23.1.2): Block's drop needs the whole Place restored
    // (16.3), the Moved Place is read, Moved again, borrowed while Moved or restored in part (13.5.3, 15.1.2), or Moved under a shared
    // Loan (15.6); a non-null restore outside an unsafe context is its record, the write staying Resolved (R7-O1 B4).
    [InlineData("()", "let t = b.pair@move", "MovedPlace_Kd: var b = Block.init()")]
    [InlineData("()", "let m = b.pair@move\n    b.pair = (fresh, 2)", "UnsafeBlockRequired_Kd: b.pair = (fresh, 2)")]
    [InlineData("()", "let m = b.pair@move\n    b.pair = m", "UnsafeBlockRequired_Kd: b.pair = m")]
    [InlineData("()", "let m = b.pair@move\n    let t = b.pair\n    b.pair = (null, 2)", "MovedPlace_Kd: b.pair")]
    [InlineData("()", "let m = b.pair@move\n    let p = b.pair.0\n    b.pair = (null, 2)", "MovedPlace_Kd: b.pair.0")]
    [InlineData("()", "let m = b.pair@move\n    let n = b.pair.1\n    b.pair = (null, 2)", "MovedPlace_Kd: b.pair.1")]
    [InlineData("()", "let m = b.arr@move\n    let u = b.arr[1]\n    b.arr = [null, null]", "MovedPlace_Kd: b.arr[1]")]
    [InlineData("()", "let m = b.pair@move\n    let w = b.pair.1@ref\n    b.pair = (null, 2)", "MovedPlace_Kd: b.pair.1@ref")]
    [InlineData("()", "let m = b.pair@move\n    let n = b.pair@move\n    b.pair = (null, 2)", "MovedPlace_Kd: b.pair")]
    [InlineData("()", "let m = b.pair@move\n    b.pair.1 = 2", "MovedPlace_Kd: var b = Block.init() | MovedPlace_Kd: b.pair.1 = 2")]
    [InlineData("()", "let r = b.pair@ref\n    let m = b.pair@move\n    let q = r@follow.0\n    b.pair = (null, 2)", "ComparisonLoanConflict_Kd: b.pair")]
    // Rule W (DECISIONS Q13, BU-79; PLAN G789): a failed part at a layer's position is no evidence of what the write puts there, so only
    // its own record is reported.
    [InlineData("()", "b.data = nope", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "b.pair = (nope, 1)", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "b.pair = nope", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "b.data = 5", "TypeMismatch_Kd: 5")]
    // A write or Case construction resting on a failed part has no verdict, so whether it needs an unsafe context is unknown
    // (RequiresUnsafe's null, as for any unresolved operation): only the part's own record stands.
    [InlineData("()", "b.arr = [nope, shared]", "UnresolvedBinding_Kd: nope")]
    // Q13 rule W (DECISIONS R7-M190, U5): a resting update's computed value carries no Loan, so A5's limit at `var b` is not reached.
    [InlineData("()", "unsafe => b.data += nope", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "let c = Cell.Two((fresh, nope))", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "let c = Cell.Two((nope, 1))", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "let c = Cell.Some(nope)", "UnresolvedBinding_Kd: nope")]
    // Only the elements the stored Tuple has are read: a longer Tuple literal's misfit is its fit's record, which leaves the write and
    // the construction with no verdict, so their need of an unsafe context is unknown (as above). A longer fixed-array literal fails as
    // a whole (rule W).
    [InlineData("()", "b.pair = (nope, 1, 2)", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "b.pair = (fresh, 1, 2)", "TypeMismatch_Kd: (fresh, 1, 2)")]
    [InlineData("()", "let c = Cell.Two((nope, 1, 2))", "UnresolvedBinding_Kd: nope")]
    [InlineData("()", "let c = Cell.Two((fresh, 1, 2))", "TypeMismatch_Kd: Cell.Two((fresh, 1, 2))")]
    [InlineData("()", "let c = Cell.Two((null, 1, 2))", "UnresolvedBinding_Kd: null")]
    [InlineData("()", "b.arr = [fresh, null, null]", "TypeMismatch_Kd: [fresh, null, null]")]
    [InlineData("()", "b.pair = (null, 1, 2)", "UnresolvedBinding_Kd: null")]
    [InlineData("()", "b.arr = [nope, null, null]", "TypeMismatch_Kd: [nope, null, null] | UnresolvedBinding_Kd: nope")]
    public void AnOwningLayerIsWrittenInAnUnsafeContextAndNeverBorrowedExclusively(string construction, string use, string records)
        => Assert.Equal(records.Length == 0 ? [] : records.Split(" | "), RawPointerSyntaxTest.Records(Block.Replace("{0}", construction, StringComparison.Ordinal).Replace("{1}", use, StringComparison.Ordinal)));

    // SPEC 5.7 Writing a Field (h31; DECISIONS R7-M195): in an unsafe context a write puts any `raw/T` in an owning layer, with no claim,
    // on every path: a local holder's layer or an enclosing Tuple's element, a dereference (a local reference, a parameter's `@follow`,
    // a Closure's own block), the receiver in drop, a Case payload and an update (class 1: each was an Origin relation error).
    [Theory]
    [InlineData("()", "unsafe => b.data = fresh")]
    [InlineData("()", "let r = b@uniq\n    unsafe => r.data = fresh")]
    [InlineData("()\nfunc put(h: uniq/Block, q: raw/u8)\n    unsafe => h@follow.data = q", "()")]
    [InlineData("()", "unsafe\n        b.pair.0 = fresh\n        b.pair = (fresh, 1)")]
    [InlineData("()", "unsafe\n        let c = Cell.Some(fresh)\n        let d = Cell.Two((fresh, 1))")]
    [InlineData("()\nstruct D\n    internal var data: raw/u8 during self\n    public init() => self.data = null\n    drop\n        unsafe\n            Raw.release(self.data)\n            self.data = null\n            self.data = Raw.allocate<u8>(1)", "()")]
    [InlineData("()", "let g = func (h: uniq/Block, r: raw/u8)\n        unsafe => h@follow.data = r")]
    [InlineData("()\nstruct N\n    internal var data: raw/u8 during self\n    public init() => self.data = null\nfunc bump()\n    var n = N.init()\n    unsafe => n.data += 1", "()")]
    public void AnOwningLayerAdmitsAWriteInAnUnsafeContext(string construction, string use)
        => Assert.Empty(RawPointerSyntaxTest.Records(Block.Replace("{0}", construction, StringComparison.Ordinal).Replace("{1}", use, StringComparison.Ordinal)));

    [Theory]
    [InlineData("()", "b.data = null")]
    [InlineData("()", "let p: raw/u8 = b.data")]
    [InlineData("()", "let c = Cell.Some(null)")]
    [InlineData("()", "b.pair = (null, 2)")]
    [InlineData("()", "b.pair.0 = null")]
    [InlineData("()", "b.arr[1] = null")]
    [InlineData("()", "b.pair.1 = 3")]
    [InlineData("()", "b.arr = [null, null]")]
    [InlineData("()", "b.arr = [2 of null]")]
    [InlineData("()", "let c = Cell.Two((null, 1))")]
    [InlineData("()", "let r = b@uniq\n    unsafe => r.data = fresh@(raw/u8 during r)")]
    [InlineData("()", "let w = b.data@move\n    b.data = null")]
    [InlineData("()", "let t = b.pair.0@move\n    b.pair.0 = null")]
    [InlineData("()", "let t = b.arr[0]@move\n    b.arr[0] = null")]
    [InlineData("()", "let r = b@uniq\n    unsafe => r.pair = (fresh, 1)")]
    // Z5-R2 (SPEC 5.7 Writing a Field, 15.6.2): a Move of an enclosing Tuple or fixed-array Place restored whole for Block's drop reads
    // the layer's element and carries its owner's own-step entry, in the Type's own constructor too (R4-M110).
    [InlineData("()", "let t = b.pair@move\n    b.pair = (null, 2)")]
    [InlineData("()", "let t = b.arr@move\n    b.arr = [null, null]")]
    [InlineData("()", "match b.pair@move\n        (let p, let n) => _ = p\n    b.pair = (null, 2)")]
    [InlineData("()\nstruct M\n    internal var pair: (raw/u8 during self, isize)\n    public init()\n        self.pair = (null, 1)\n        let p = self.pair@move\n        self.pair = (null, 2)", "()")]
    // Z5-R1 (H5's (e) list): a non-raw borrow of a layer's or enclosing Place issues its Loan, and a read through it is placed by its exact
    // lent position (a Case payload bound through c@ref, read through the binding).
    [InlineData("()", "let c = Cell.Some(null)\n    let p: raw/u8 = match c@ref\n        Cell.Some(let q) => q@follow\n        Cell.Two((let q, _)) => q@follow\n        Cell.None => null")]
    [InlineData("()", "let w = b.pair@ref")]
    [InlineData("()", "let s = b.arr.slice()")]
    [InlineData("()", "let w = b.data@ref")]
    [InlineData("()", "match b.pair@ref\n        (let p, _) => ()")]
    [InlineData("()\nfunc pick<s/T>(w: s/T)\n    s is ref\n    var c = Block.init()\n    _ = c.data@s", "()")]
    // SPEC 5.7, 15.4.4 (PLAN G1119): a nested layer read in an outer Type's constructor or drop states no Origin, so the `var` it
    // initializes is a raw/u8 that any pointer is written to.
    [InlineData(Nested + "        let p = self.inner.data\n        _ = p", "()")]
    [InlineData(Nested + "        var p = self.inner.data\n        p = fresh\n        _ = p", "()")]
    [InlineData(Nested + "    drop\n        var p = self.inner.data\n        let f: raw/u8 = Raw.allocate<u8>(1)\n        p = f\n        unsafe => Raw.release(p)", "()")]
    public void ASelfLayerAdmitsReadsSharedBorrowsAndNull(string construction, string use)
        => Assert.Empty(RawPointerSyntaxTest.Records(Block.Replace("{0}", construction, StringComparison.Ordinal).Replace("{1}", use, StringComparison.Ordinal)));

    // SPEC 5.7 (D-972; h31, DECISIONS R7-M195): a layer k Tuple elements inside a stored Field is judged at every k (PathOrigin keeps
    // every inline selection): a non-null write outside an unsafe context is UnsafeBlockRequired_Kd, a null write is admitted; a
    // 16-entry buffer dropped the Field from the 17th on.
    [Theory]
    [InlineData(16, "fresh", "UnsafeBlockRequired_Kd")]
    [InlineData(17, "fresh", "UnsafeBlockRequired_Kd")]
    [InlineData(24, "fresh", "UnsafeBlockRequired_Kd")]
    [InlineData(16, "null", "")]
    [InlineData(17, "null", "")]
    [InlineData(24, "null", "")]
    public void ADeepInlineLayerIsWrittenInAnUnsafeContext(int k, string value, string records)
    {
        var place = "b.t" + string.Concat(Enumerable.Repeat(".0", k));
        var source = $"struct B\n    internal var t: {new string('(', k)}raw/u8 during self{string.Concat(Enumerable.Repeat(", isize)", k))}\n" +
            $"    public init()\n        self.t = {new string('(', k)}null{string.Concat(Enumerable.Repeat(", 1)", k))}\n" +
            $"func reset(fresh: raw/u8)\n    var b = B.init()\n    {place} = {value}";
        string[] expected = records.Length == 0 ? [] : [$"{records}: {place} = {value}"];
        Assert.Equal(expected, RawPointerSyntaxTest.Records(source));
    }

    // SPEC 5.7 J4, 15.1.6: a `uniq` match binding k Tuple positions inside a stored Field binds the layer's Place at every k (each position
    // selects its element of its parent's stored part), beside the Subject's own borrow.
    [Theory]
    [InlineData(17)]
    public void ADeepInlineLayerBoundExclusivelyIsBorrowedExclusively(int k)
    {
        var source = $"struct B\n    internal var t: {new string('(', k)}raw/u8 during self{string.Concat(Enumerable.Repeat(", isize)", k))}\n" +
            $"    public init()\n        self.t = {new string('(', k)}null{string.Concat(Enumerable.Repeat(", 1)", k))}\n" +
            $"func reset()\n    var b = B.init()\n    match b.t@uniq\n        {new string('(', k)}let p{string.Concat(Enumerable.Repeat(", _)", k))} => p@follow = null";
        Assert.Equal(["OwningLayerBorrow_Kd: b.t@uniq", "OwningLayerBorrow_Kd: let p"], RawPointerSyntaxTest.Records(source));
    }

    // SPEC 5.7 J4, 23.1: an owning-layer borrow's record names the Place and the stored Field holding the layer. It is alone: A5 reaches
    // the borrow, which stays Resolved, and issues its Loan with no PQ-10 mark (Z5-R1's R-B).
    [Theory]
    [InlineData("let w = b.data@uniq", "b.data is an owning raw layer's Place (data)")]
    [InlineData("let w = b.pair.0@uniq", "b.pair.0 is an owning raw layer's Place (pair)")]
    [InlineData("var s = b.arr.sliceUniq()", "b.arr is an owning raw layer's Place (arr)")]
    [InlineData("var c = Cell.Some(null)\n    match c@uniq\n        Cell.Some(let p) => p@follow = null\n        Cell.Two(_) => ()\n        Cell.None => ()", "let p is an owning raw layer's Place (Cell.Some)")]
    public void AnOwningLayerBorrowRecordNamesThePlaceAndItsLayer(string use, string label)
    {
        var source = Block.Replace("{0}", "()", StringComparison.Ordinal).Replace("{1}", use, StringComparison.Ordinal) + "public func main() => ()\n";
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.OwningLayerBorrow_Kd), label), (record.Code, record.Label));
    }

    // SPEC 5.7 (DECISIONS R4-M105, OQ-R2 (a); BU-24): a Field read through a borrow states the borrow's outer Origin, a meet included,
    // whatever the borrow's mode.
    [Theory]
    [InlineData("ref")]
    [InlineData("uniq")]
    public void AFieldReadThroughAMeetStatesTheMeet(string mode)
    {
        var source = Block.Replace("{0}", "()", StringComparison.Ordinal).Replace("{1}", "()", StringComparison.Ordinal) +
            $"func choose(c: bool, a: {mode}/Block, b: {mode}/Block) -> {mode}/Block => if c => a else => b\n" +
            $"func read(c: bool, x: {mode}/Block, y: {mode}/Block) -> raw/u8 => choose(c, x, y).data\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var read = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single(static x => x.ToString() == "choose(c, x, y).data").TypeOf()!.RawOrigin!;
        Assert.Equal(OriginKind.Intersection, read.Kind);
    }

    // SPEC 5.6, 5.7 (DECISIONS BU-24, the owner's Q-O3 D5 exception): MIR code generation generates and runs the programs Q-O3's
    // measurement found failing (q-o3-measure: `during self` holders, Case payloads built with null and matched, SPEC 5.6's Buffer and
    // BufferView, Lenses, typed paths and pointers stating different Origins), the forms B1 made valid and G212's Moves of a layer's
    // Place restored by null (DECISIONS R4-M110); each runs natively. A generic instance's raw Place borrows of a remainder's raw
    // Field beside its Loan, met with their anchors, generate as the closed twin does (the owner's second D5 exception, design-final §15 B).
    [Theory]
    [InlineData("RawOriginLegacyPairGeneric", LoanOnlyRemainder + PairInit + "func pair<E>(source: R<E> during a) -> Option<(uniq/E during a, uniq/E during a)>\n" + PairUse, "Pair\n")]
    [InlineData("RawOriginLegacyPairClosed", LoanOnlyRemainder + PairInit + "func pair(source: R<i32> during a) -> Option<(uniq/i32 during a, uniq/i32 during a)>\n" + PairUse, "Pair\n")]
    [InlineData("RawOriginLegacyHolderNull", "struct Buf\n    internal var data: raw/i32 during self\n    public init() => self.data = null\npublic func main()\n    let b = Buf.init()\n    require b.data == null else => $abort(\"data\")\n    Console.writeLine(\"HolderNull\")", "HolderNull\n")]
    [InlineData("RawOriginLegacyHolderClaim", "struct Buf\n    internal let data: raw/i32 during self\n    public init()\n        unsafe\n            self.data = Raw.allocate<i32>(1)\n            Raw.initialize(self.data, 7)\n    public func get(self: ref/Self) -> i32\n        unsafe => return self.data[0]\n    drop => unsafe => Raw.release(self.data)\npublic func main()\n    let b = Buf.init()\n    require b.get() == 7 else => $abort(\"get\")\n    Console.writeLine(\"HolderClaim\")", "HolderClaim\n")]
    [InlineData("RawOriginLegacyHolderDrop", "struct Holder\n    internal var data: raw/i32 during self\n    public init()\n        unsafe => self.data = Raw.allocate<i32>(1)\n    drop => unsafe => Raw.release(self.data)\npublic func main()\n    let h = Holder.init()\n    Console.writeLine(\"HolderDrop\")", "HolderDrop\n")]
    [InlineData("RawOriginLegacyCaseSome", "enum Cell\n    Some(raw/u8 during self)\n    None\npublic func main()\n    let c = Cell.Some(null)\n    match c@ref\n        Cell.Some(_) => Console.writeLine(\"CaseSome\")\n        Cell.None => Console.writeLine(\"none\")", "CaseSome\n")]
    [InlineData("RawOriginLegacyCaseTwo", "enum Cell\n    Two((raw/u8 during self, i32))\n    None\npublic func main()\n    let c = Cell.Two((null, 1))\n    let n: i32 = match c@ref\n        Cell.Two((_, let k)) => k@follow\n        Cell.None => 0\n    require n == 1 else => $abort(\"two\")\n    Console.writeLine(\"CaseTwo\")", "CaseTwo\n")]
    [InlineData("RawOriginLegacyBuffer", Buffer + "public func main()\n    var b = Buffer<i32>.init(capacity: 4)\n    b.push(1)\n    b.push(2)\n    var sum: i32 = 0\n    for x in b.items()\n        sum += x\n    let v = b.view()\n    require sum + b.get(1)@follow + v.get(0)@follow == 6 else => $abort(\"sum\")\n    Console.writeLine(\"Buffer\")", "Buffer\n")]
    [InlineData("RawOriginLegacyBufferPoke", Buffer + "func total(b: ref/Buffer<i32>) -> i32\n    var sum: i32 = 0\n    for x in b.items()\n        sum += x\n    return sum\nfunc poke(y: uniq/i32)\n    let p = y@follow@raw\n    unsafe => *p = 7\npublic func main()\n    var b = Buffer<i32>.init(capacity: 4)\n    b.push(1)\n    b.push(2)\n    var n: i32 = 1\n    poke(n@uniq)\n    require total(b@ref) + b.get(1)@follow + n == 12 else => $abort(\"poke\")\n    Console.writeLine(\"BufferPoke\")", "BufferPoke\n")]
    [InlineData("RawOriginLegacyBufferBorrow", Buffer + "func f(b: ref/Buffer<i32>) -> ref/i32 during b\n    unsafe => return b.data[0]@ref\nfunc g(b: ref/Buffer<i32>) -> Slice<i32> during b\n    unsafe => return Raw.slice(b.data, b.length)\npublic func main()\n    var b = Buffer<i32>.init(capacity: 2)\n    b.push(4)\n    require f(b@ref)@follow == 4 and g(b@ref)[0] == 4 else => $abort(\"borrow\")\n    Console.writeLine(\"BufferBorrow\")", "BufferBorrow\n")]
    [InlineData("RawOriginLegacyPointerEquality", "func f(a: ref/i32, b: ref/i32, p: raw/i32, q: raw/i32) -> bool => p == q\npublic func main()\n    let x: i32 = 1\n    let y: i32 = 2\n    let rx = x@ref\n    let ry = y@ref\n    require not f(rx, ry, rx@follow@raw, ry@follow@raw) and f(rx, rx, rx@follow@raw, rx@follow@raw) else => $abort(\"equality\")\n    Console.writeLine(\"PointerEquality\")", "PointerEquality\n")]
    [InlineData("RawOriginLegacyBlockRead", Block + "func use(fresh: raw/u8)\n    var b = Block.init()\n    let p: raw/u8 = b.data\npublic func main()\n    use(null)\n    Console.writeLine(\"BlockRead\")", "BlockRead\n")]
    [InlineData("RawOriginLegacyBlockNull", Block + "func use(fresh: raw/u8)\n    var b = Block.init()\n    b.data = null\npublic func main()\n    use(null)\n    Console.writeLine(\"BlockNull\")", "BlockNull\n")]
    [InlineData("RawOriginLegacyBlockCase", Block + "func use(fresh: raw/u8)\n    var b = Block.init()\n    let c = Cell.Some(null)\npublic func main()\n    use(null)\n    Console.writeLine(\"BlockCase\")", "BlockCase\n")]
    [InlineData("RawOriginLegacyBlockClaim", Block + "func use(fresh: raw/u8)\n    var b = Block.init()\n    let r = b@uniq\n    unsafe => r.data = fresh\npublic func main()\n    use(null)\n    Console.writeLine(\"BlockClaim\")", "BlockClaim\n")]
    [InlineData("RawOriginLegacyBlockAggregates", Block + "func use(fresh: raw/u8)\n    var b = Block.init()\n    b.pair = (null, 2)\n    b.arr = [null, null]\n    b.pair.0 = null\n    let c = Cell.Two((null, 1))\npublic func main()\n    use(null)\n    Console.writeLine(\"BlockAggregates\")", "BlockAggregates\n")]
    [InlineData("RawOriginLegacyBlockChoose", Block + "func chooseRef(c: bool, a: ref/Block, b: ref/Block) -> ref/Block => if c => a else => b\nfunc readRef(c: bool, x: ref/Block, y: ref/Block) -> raw/u8 => chooseRef(c, x, y).data\nfunc chooseUniq(c: bool, a: uniq/Block, b: uniq/Block) -> uniq/Block => if c => a else => b\nfunc readUniq(c: bool, x: uniq/Block, y: uniq/Block) -> raw/u8 => chooseUniq(c, x, y).data\npublic func main()\n    var a = Block.init()\n    var b = Block.init()\n    require readRef(true, a@ref, b@ref) != null and readUniq(false, a@uniq, b@uniq) != null else => $abort(\"choose\")\n    Console.writeLine(\"BlockChoose\")", "BlockChoose\n")]
    [InlineData("RawOriginLegacyLensRead", RawPlaceAccessTest.LoanOnlyLenses + "func f(lens: ref/Lens<i32>) -> i32\n    unsafe => return *lens.at\nfunc g(lens: uniq/Lens<P>) -> ref/P during lens\n    unsafe => return (*lens.at)@ref\npublic func main()\n    let n: i32 = 5\n    let r = n@ref\n    let lens = Lens<i32>.init(r, r@follow@raw)\n    require f(lens@ref) == 5 else => $abort(\"lens\")\n    Console.writeLine(\"LensRead\")", "LensRead\n")]
    [InlineData("RawOriginLegacyLensWrite", RawPlaceAccessTest.LoanOnlyLenses + "func f(lens: ref/ULens<i32>)\n    unsafe => *lens.at = 0\nfunc g(lens: uniq/ULens<P>)\n    unsafe => _ = (*lens.at)@move\nfunc h(y: uniq/B)\n    unsafe => *y.data = 1\nfunc choose(c: bool, a: uniq/B, b: uniq/B) -> uniq/B => if c => a else => b\nfunc k(c: bool, x: uniq/B, y: uniq/B)\n    unsafe => *choose(c, x, y).data = 1\npublic func main()\n    Console.writeLine(\"LensWrite\")", "LensWrite\n")]
    [InlineData("RawOriginLegacyOwned", "func keep<T>(value: T)\n    T is Owned\n    _ = value@move\nstruct B<T>\n    let data: raw/T during self\n    public init() => self.data = null\nfunc f() => keep(B<i32>.init())\npublic func main()\n    f()\n    Console.writeLine(\"Owned\")", "Owned\n")]
    [InlineData("RawOriginLegacyLocal", "struct Buffer\n    internal let data: raw/i32 during self\n    public init() => unsafe => self.data = Raw.allocate<i32>(1)\nfunc shared(b: ref/Buffer) -> raw/i32 => b.data\nfunc pass(r: ref/i32, p: raw/i32 during r) -> raw/i32 => p\nfunc local(n: i32)\n    let r = n@ref\n    let p: raw/i32 during r = null\n    let q: raw/i32 = p\npublic func main()\n    local(1)\n    let b = Buffer.init()\n    require shared(b@ref) != null else => $abort(\"local\")\n    Console.writeLine(\"Local\")", "Local\n")]
    [InlineData("RawOriginLegacyNullPayloads", "struct Block\n    internal var data: raw/u8 during self\n    internal var pair: (raw/u8 during self, isize)\n    public init()\n        self.data = null\n        self.pair = (null, 1)\n    drop => ()\nenum Cell\n    Some(raw/u8 during self)\n    Two((raw/u8 during self, i32))\n    None\nfunc a1()\n    var b = Block.init()\n    b.pair = (null, 2)\nfunc a10()\n    let c = Cell.Two((null, 1))\nfunc a11()\n    let c = Cell.Some(null)\npublic func main()\n    a1()\n    a10()\n    a11()\n    Console.writeLine(\"NullPayloads\")", "NullPayloads\n")]
    [InlineData("RawOriginLegacyHolderMove", "struct Block\n    internal var data: raw/u8 during self\n    internal var pair: (raw/u8 during self, isize)\n    internal var arr: [2 of raw/u8 during self]\n    public init()\n        self.data = null\n        self.pair = (null, 1)\n        self.arr = [null, null]\n    drop => ()\nfunc f() -> bool\n    var b = Block.init()\n    let w = b.data@move\n    b.data = null\n    let t = b.pair.0@move\n    b.pair.0 = null\n    let u = b.arr[1]@move\n    b.arr[1] = null\n    return w == null and t == null and u == null and b.pair.1 == 1\npublic func main()\n    require f() else => $abort(\"move\")\n    Console.writeLine(\"HolderMove\")", "HolderMove\n")]
    [InlineData("RawOriginLegacyPointerWrite", "struct Block\n    internal var data: raw/u8 during self\n    public init() => self.data = null\nfunc w1(fresh: raw/u8)\n    var b = Block.init()\n    let p = b.data@raw\n    unsafe => *p = fresh\nfunc w2(fresh: raw/u8)\n    var b = Block.init()\n    let r = b.data@ref\n    let s: ref/(raw/u8) = r\npublic func main()\n    w1(null)\n    w2(null)\n    Console.writeLine(\"PointerWrite\")", "PointerWrite\n")]
    [InlineData("RawOriginLegacyBlockShared", Block + "func use(fresh: raw/u8)\n    var b = Block.init()\n    let w = b.data@ref\npublic func main()\n    use(null)\n    Console.writeLine(\"BlockShared\")", "BlockShared\n")]
    [InlineData("RawOriginLegacyBlockCaseMatch", Block + "func use(fresh: raw/u8)\n    var b = Block.init()\n    let c = Cell.Some(null)\n    let p: raw/u8 = match c@ref\n        Cell.Some(let q) => q@follow\n        Cell.Two((let q, _)) => q@follow\n        Cell.None => null\npublic func main()\n    use(null)\n    Console.writeLine(\"BlockCaseMatch\")", "BlockCaseMatch\n")]
    [InlineData("RawOriginLegacyCaseFollow", "enum Cell\n    Some(raw/u8 during self)\n    None\npublic func main()\n    let c = Cell.Some(null)\n    let p: raw/u8 = match c@ref\n        Cell.Some(let q) => q@follow\n        Cell.None => null\n    require p == null else => $abort(\"follow\")\n    Console.writeLine(\"CaseFollow\")", "CaseFollow\n")]
    public void RawOriginsGenerate(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture(name, source.Replace("{0}", "()", StringComparison.Ordinal).Replace("{1}", "()", StringComparison.Ordinal), stdout);

    // SPEC 5.7 (design-final §4; bu23 S1, S2): a raw Field stating a slot has a step wherever its holder is held, inline in another
    // struct (its layout is validated after the slots' requirements exist) or behind a universal name an input binds only as a slot
    // argument (the slot's requirement is that name's step), through a `let` local and directly.
    [Theory]
    [InlineData(View + "struct Outer<T> {source}\n    internal let view: View<T> during source\n    public init(target: ref/T during source) => self.view = View<T>.init(target)\n" +
        "func use(x: ref/i32) -> i32\n    let o = Outer<i32>.init(x)\n    unsafe => return *o.view.at")]
    [InlineData(Remainder + "func take<E>(source: R<E> during a) -> uniq/E during a\n    unsafe => return source.at[0]@uniq")]
    [InlineData(Remainder + "func take<E>(source: R<E> during a) -> uniq/E during a\n    let state = source@move\n    unsafe => return state.at[0]@uniq")]
    public void ARawSlotHasAStepWhereverItsHolderIsHeld(string declarations)
        => Assert.Empty(RawPointerSyntaxTest.Records(declarations));

    // SPEC 5.7 Writing a Field, Typed paths (the final review's B1): a raw Field stating `self` or a slot, read or written through a
    // dereference of a raw pointer stating an Origin (a typed path, a parameter, `static`, an element), checks as through one stating
    // none: the old analysis compared the stored part's Type without raw Origins (the D5 exception, the owner's 「D5 例外を広げる
    // (推奨)」), so no InternalInvariant_Kd remained.
    [Theory]
    [InlineData(SelfField + "func f(x: ref/B) -> raw/u8 during x\n    let p = x@follow@raw\n    unsafe\n        let q = (*p).data\n        return q")]
    [InlineData(SelfField + "func f(x: ref/B, p: raw/B during x) -> raw/u8 during x\n    unsafe => return (*p).data")]
    [InlineData(SelfField + "func f(x: ref/B) -> raw/u8 during x\n    let p = x@follow@raw\n    unsafe => return p[0].data")]
    [InlineData(SelfField + "func f(x: uniq/B, p: raw/B during x)\n    unsafe => (*p).data = null")]
    [InlineData(SelfField + "func f(p: raw/B during static)\n    unsafe => (*p).data = null")]
    [InlineData(SelfField + "func f(x: uniq/B, p: raw/B during x, fresh: raw/u8)\n    unsafe => (*p).data = fresh@(raw/u8 during x)")]
    [InlineData(SlotField + "func f(x: ref/Lens) -> raw/i32 during x\n    let p = x@follow@raw\n    unsafe => return (*p).at")]
    [InlineData(SlotField + "func f(x: uniq/Lens, p: raw/Lens during x)\n    unsafe => (*p).at = null")]
    [InlineData(SlotField + "func f(x: ref/Lens, p: raw/Lens during x) -> i32\n    unsafe => return *(*p).at")]
    public void AStatedRawFieldThroughAStatedRawPointerChecks(string declarations)
        => Assert.Empty(RawPointerSyntaxTest.Records(declarations));

    // SPEC 5.2.2, 15.6.5 (bu23 S3): a raw Place borrow's Origin is its anchor, an inferred region, met with the pointer's Origin; the
    // meet outlives an Origin when each operand does, so a borrow kept in a local and then returned has the direct form's verdict: valid
    // through a `var` local whose region's source is the input, an error through a local's own borrow: one record at the returned
    // borrow (R7-O1 H: A5's record; the twin at the `return`, DECISIONS R4-M108's until R7, went with Binding's).
    [Theory]
    [InlineData(LoanOnlyRemainder + "func take<E>(source: R<E> during a) -> uniq/E during a\n    var state = source@move\n    unsafe\n        let item = state.at[0]@uniq\n        return item@move", null)]
    [InlineData(LoanOnlyRemainder + "func take<E>(source: R<E> during a) -> uniq/E during a\n    var state = source@move\n    unsafe => return state.at[0]@uniq", null)]
    [InlineData("func bad(x: uniq/i32) -> uniq/i32 during x\n    var n: i32 = 1\n    let r = n@uniq\n    let p = r@follow@raw\n    unsafe\n        let item = p[0]@uniq\n        return item@move", "UnsatisfiedOriginRelation_Kd: item@move")]
    public void AKeptRawPlaceBorrowHasTheDirectFormsVerdict(string declarations, string? records)
        => Assert.Equal(records is null ? [] : records.Split(" | "), RawPointerSyntaxTest.Records(declarations));

    // SPEC 5.2.2, 5.6, 5.7 (D14): a borrow of a raw Place, and Raw.slice's result, lie within the Origin the pointer states, so neither
    // reaches past the borrow the pointer was read through. From raw C A3a the borrow carries its new Loan alone and the pointer carries
    // none (SPEC 5, S1-h18; 5.2.2 as S1-h21 and h22 revise it: its accesses are the obligation of the code that forms it), so a write of
    // the pointer's source while the borrow is used meets no Loan: those rows are valid, with undefined behavior at the read (until A3a
    // the borrow's Loan stayed live while it was used, SPEC 15.6.2, and each erred at the write). An implicit
    // borrow (SPEC 10.2: a returned or stored value, a receiver, a Subject, an argument) is the same borrow (PLAN G688): the pointer's
    // Origin stated by a local typed path, a `during self` Field read through the receiver, or a slot Field.
    [Theory]
    [InlineData("func f(b: ref/Buffer<i32>) -> ref/i32 during static\n    unsafe => return b.data[0]@ref", "UnprovenOriginRelation_Kd: b.data[0]@ref")]
    [InlineData("func f(b: ref/Buffer<i32>) -> Slice<i32> during static\n    unsafe => return Raw.slice(b.data, b.length)", "UnprovenOriginRelation_Kd: b.data")]
    [InlineData("func f(b: ref/Buffer<i32>) -> ref/i32 during b\n    unsafe => return b.data[0]@ref", null)]
    [InlineData("func f(b: ref/Buffer<i32>) -> Slice<i32> during b\n    unsafe => return Raw.slice(b.data, b.length)", null)]
    [InlineData("func pick(anchor: ref/i32 during a, b: ref/i32 during c) -> ref/i32 during c\n    let p = anchor@follow@raw\n    unsafe => return *p", "UnprovenOriginRelation_Kd: *p")]
    [InlineData("func pick(anchor: ref/i32 during a) -> ref/i32 during a\n    let p = anchor@follow@raw\n    unsafe => return *p", null)]
    [InlineData("func put(anchor: ref/i32, b: ref/i32, h: uniq/(ref/i32 during b))\n    let p = anchor@follow@raw\n    unsafe => h@follow = *p", "UnprovenOriginRelation_Kd: *p")]
    [InlineData("func put(anchor: ref/i32, h: uniq/(ref/i32 during anchor))\n    let p = anchor@follow@raw\n    unsafe => h@follow = *p", null)]
    [InlineData(SelfStore + "    public func get(self: ref/Self, other: ref/i32) -> ref/i32 during other\n        unsafe => return *self.data", "UnprovenOriginRelation_Kd: *self.data")]
    [InlineData(SelfStore + "    public func get(self: ref/Self) -> ref/i32 during self\n        unsafe => return *self.data", null)]
    [InlineData(View + "func read(lens: ref/View<i32>, other: ref/i32) -> ref/i32 during other\n    unsafe => return *lens.at", "UnprovenOriginRelation_Kd: *lens.at")]
    [InlineData(View + "func read(lens: ref/View<i32>) -> ref/i32 during lens.source\n    unsafe => return *lens.at", null)]
    [InlineData(View + "func f() -> i32\n    var b: i32 = 1\n    let u = b@uniq\n    let p = u@follow@raw\n    unsafe\n        let lens = View<i32>.init(*p)\n        b = 2\n        return *lens.at", null)] // V with undefined behavior, FIRST raw C A3a: the raw Place borrow carries its new Loan alone (S1-h21, h22) and p carries no Loan (S1-h18), so `b = 2` meets none; I (CLC at `b = 2`) until then
    [InlineData(Slots + "    unsafe\n        let k = (*p).c.slot()\n        b.n = 9\n        k@follow += 1\n    return b.n", null)] // V with undefined behavior, FIRST raw C A3a: the raw Place borrow carries its new Loan alone (S1-h21, h22) and p carries no Loan (S1-h18), so `b.n = 9` meets none; I (CLC at `b.n = 9`) until then
    [InlineData(Slots + "    unsafe\n        let k = (*p).c.slot()\n        k@follow += 1\n        b.n = 9\n    return b.n", null)]
    [InlineData("func f() -> i32\n    var o: Option<i32> = .Some(1)\n    let m: i32 = 0\n    var keep: ref/i32 = m@ref\n    let u = o@uniq\n    let p = u@follow@raw\n    unsafe\n        match (*p)\n            .Some(let x) => keep = x\n            _ => ()\n    o = .None\n    return keep@follow", null)] // V with undefined behavior, FIRST raw C A3a: the raw Place borrow carries its new Loan alone (S1-h21, h22) and p carries no Loan (S1-h18), so `o = .None` meets none; I (CLC at `o = .None`) until then
    [InlineData("func f() -> i32\n    var o: Option<i32> = .Some(1)\n    let m: i32 = 0\n    var keep: ref/i32 = m@ref\n    let u = o@uniq\n    let p = u@follow@raw\n    unsafe\n        match (*p)\n            .Some(let x) => keep = x\n            _ => ()\n    let v = keep@follow\n    o = .None\n    return v", null)]
    [InlineData("func f() -> i32\n    var arr: Array<i32> = [1, 2]\n    let m: i32 = 0\n    var keep: ref/i32 = m@ref\n    let u = arr@uniq\n    let p = u@follow@raw\n    unsafe\n        for x in (*p)\n            keep = x\n    arr = []\n    return keep@follow", null)] // V with undefined behavior, FIRST raw C A3a: the raw Place borrow carries its new Loan alone (S1-h21, h22) and p carries no Loan (S1-h18), so `arr = []` meets none; I (CLC at `arr = []`) until then
    [InlineData("func f() -> i32\n    var arr: Array<i32> = [1, 2]\n    let m: i32 = 0\n    var keep: ref/i32 = m@ref\n    let u = arr@uniq\n    let p = u@follow@raw\n    unsafe\n        for x in (*p)\n            keep = x\n    let v = keep@follow\n    arr = []\n    return v", null)]
    public void ARawPlaceBorrowLiesWithinThePointersOrigin(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], RawPointerSyntaxTest.Records(Buffer + declarations));

    // SPEC 5.2.2, 15.6.5: a pointer stating a body-local borrow's Origin rejects the returned borrow, implicit or explicit; the verdict
    // only, as A5 records a Refuted returned borrow at the Return and at the borrow, in either form (PLAN G720).
    [Theory]
    [InlineData("*p")]
    [InlineData("(*p)@ref")]
    public void ABodyLocalPointerOriginRejectsAReturnedRawPlaceBorrow(string borrow)
        => Assert.Contains(
            RawPointerSyntaxTest.Records("func make(c: ref/i32) -> ref/i32 during c\n    let n: i32 = 1\n    let r = n@ref\n    let p = r@follow@raw\n    unsafe => return " + borrow),
            static x => x.StartsWith(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), StringComparison.Ordinal));
}
