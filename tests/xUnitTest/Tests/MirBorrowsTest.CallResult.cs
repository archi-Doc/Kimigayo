// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A call's result at its raw layers (SPEC 15.6.4 and 5.7 Calls as S2 h3 revises them, raw C plan unit A2): a call stores
/// nothing through a pointer of its own at a raw layer without an Origin of its result, so a result holds a value through a raw layer
/// only at an owning raw layer's pointee, and a raw layer the result's Type expression writes or its declaration states (a Tuple or
/// array element, an Option payload, a Type argument an instance's Field holds, a nominal Type's Field or Case payload) keeps nothing
/// of the call's inputs in storage the body does not own, whether the result is used, discarded or passed on. A safe layer of the
/// result (a `uniq` or `ref` layer) keeps what it carries while the result is used (kr2u). A layer behind a borrow in the result is
/// lent, not written. A record Binding's raw retention gives stays until S2 h2 removes it (B1a: prc2Bad's `o`). The rows are the
/// unit's coverage table, each labelled from SPEC (I invalid, V valid) before any run, with the records the head gives (SPEC
/// 23.1.2).</summary>
public sealed partial class MirBorrowsTest
{
    private const string ErasedPick = "contract K\n    func pick(self: ref/Self, e: uniq/i32 during b, o: ref/i32 during q) -> ref/i32 during q\n";
    private const string PickCall = "func g<V>(h: ref/V, o: ref/i32, y: uniq/i32) -> i32\n    V is K\n    let r = h.pick(y@follow@uniq, o)\n";

    private const string LookupByKey = "struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\n" +
        "struct Own\n    public let id: i32\n    public init(id: i32) => self.id = id\n" +
        "group Fn\n    public func at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n        F is Callable<(ref/T, U) -> ref/i32>\n        return f(t, u@move)\n    public func take(k: Own) -> i32 => k.id\n    public func idOwn(x: ref/(Row during s) during d, k: ref/Own) -> ref/i32 during d => x@follow.id@ref\n    public func idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\n";

    private const string VirtualPick = "open struct Base<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n" +
        "    public virtual func pick(self: objref/Self, e: uniq/i32 during b, o: ref/i32 during q) -> ref/i32 during q\n        origin b outlives q\n        return e@follow@ref\n";

    // SPEC 5.6's Buffer and BufferView in S1 E12's text (the raw C corpus's e12-buffer and e12-view).
    private const string E12Buffer = """
        public struct Buffer<T>
            internal let data: raw/T during self
            internal var length: isize
            let capacity: isize

            public init(capacity: isize)
                unsafe => self.data = Raw.allocate<T>(capacity)
                self.length = 0
                self.capacity = capacity

            public func push(self: uniq/Self, value: T)
                require self.length < self.capacity else => $abort("Buffer is full")
                unsafe => Raw.initialize(self.data + self.length, value@move)
                self.length += 1

            public func get(self: ref/Self, index: isize) -> ref/T
                require 0 <= index and index < self.length else => $abort("Index out of range")
                unsafe => return self.data[index]@ref

            public func items(self: ref/Self) -> Slice<T>
                unsafe => return Raw.slice(self.data, self.length)

            public func view(self: ref/Self) -> BufferView<T>
                return BufferView<T>.init(self)

            drop
                let data = self.data
                while self.length > 0
                    self.length -= 1
                    unsafe => _ = data[self.length]@move
                unsafe => Raw.release(data)

        public struct BufferView<T> {source}
            let loan: Loan<ref/Buffer<T> during source>
            let data: raw/T
            let length: isize

            internal init(buffer: ref/Buffer<T> during source)
                self.data = buffer.data
                self.length = buffer.length
                self.loan = Loan.init(buffer)

            public func get(self: ref/Self, index: isize) -> ref/T during self.source
                require 0 <= index and index < self.length else => $abort("Index out of range")
                unsafe => return self.data[index]@ref

        """;

    private static readonly Dictionary<string, string> CallResultForms = new()
    {
        ["resultTwoBad"] = """
            func mk2(value: raw/u8) -> raw/(raw/u8) => null
            func resultTwo(y: uniq/i32)
                let w = y@follow@ref
                let r = mk2(w@raw@raw/u8)
                y@follow = 5
            """,
        ["resultOneOk"] = """
            func mk1(value: raw/u8) -> raw/u8 => null
            func resultOne(y: uniq/i32)
                let w = y@follow@ref
                let r = mk1(w@raw@raw/u8)
                y@follow = 5
            """,
        ["resultStructBad"] = """
            struct Box2
                public var p: raw/(raw/u8)
                public init(p: raw/(raw/u8))
                    self.p = p
            func mkB(value: raw/u8) -> Box2 => Box2.init(p: null)
            func resultStruct(y: uniq/i32)
                let w = y@follow@ref
                let r = mkB(w@raw@raw/u8)
                y@follow = 5
            """,
        ["resultStructU8Bad"] = """
            struct Box4
                public var p: raw/u8
                public init(p: raw/u8)
                    self.p = p
            func mkB4(value: raw/u8) -> Box4 => Box4.init(p: null)
            func resultStructU8(y: uniq/i32)
                let w = y@follow@ref
                let r = mkB4(w@raw@raw/u8)
                y@follow = 5
            """,
        ["valueStructU8Bad"] = """
            struct Box4
                public var p: raw/u8
                public init(p: raw/u8)
                    self.p = p
            func valueStructU8(y: uniq/i32, g: (raw/u8) -> Box4)
                let w = y@follow@ref
                let r = g(w@raw@raw/u8)
                y@follow = 5
            """,
        ["resultHalfOk"] = """
            func mkT<T>(value: raw/u8) -> raw/T => null
            func resultHalf(y: uniq/i32)
                let w = y@follow@ref
                let r = mkT<raw/u8>(w@raw@raw/u8)
                y@follow = 5
            """,
        ["resultHalfTBad"] = """
            func mkTV<T>(value: T) -> raw/T => null
            func resultHalfT(y: uniq/i32)
                let w = y@follow@ref
                let r = mkTV<raw/u8>(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2OptResultBad"] = """
            func mkO(value: raw/u8) -> Option<raw/(raw/u8)> => .None
            func optResult(y: uniq/i32)
                let w = y@follow@ref
                let r = mkO(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2OptResultOk"] = """
            func mkO1(value: raw/u8) -> Option<raw/u8> => .None
            func optResultOne(y: uniq/i32)
                let w = y@follow@ref
                let r = mkO1(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2TupResultBad"] = """
            func mkTup(value: raw/u8) -> (raw/(raw/u8), i32) => (null, 0)
            func tupResult(y: uniq/i32)
                let w = y@follow@ref
                let r = mkTup(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2HolderResultBad"] = """
            struct Holder<T>
                public var value: T
                public init(value: T)
                    self.value = value@move
            func mkH(value: raw/u8) -> Holder<raw/(raw/u8)> => Holder<raw/(raw/u8)>.init(value: null)
            func holderResult(y: uniq/i32)
                let w = y@follow@ref
                let r = mkH(w@raw@raw/u8)
                y@follow = 5
            """,
        ["q1WrapU8Ok"] = """
            struct Wrap<T>
                public var value: T
                public init(value: T)
                    self.value = value@move
            func mkW(value: raw/u8) -> Wrap<raw/u8> => Wrap.init(value: null)
            func wrapU8(y: uniq/i32)
                let w = y@follow@ref
                let r = mkW(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2ShownResultBad"] = """
            func mkS<T>(value: raw/T) -> raw/(raw/T) => null
            func shownResult(y: uniq/i32)
                let w = y@follow@ref
                let r = mkS(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2ShownResultOk"] = """
            func mkS1<T>(value: raw/T) -> raw/T => null
            func shownResultOne(y: uniq/i32)
                let w = y@follow@ref
                let r = mkS1(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2ShownResultRawBad"] = """
            func mkS2<T>(value: raw/T) -> raw/T => null
            func shownResultRaw(y: uniq/i32)
                let w = y@follow@ref
                var c: raw/u8 = w@raw@raw/u8
                let r = mkS2(c@raw)
                y@follow = 5
            """,
        ["h2ClosureResultBad"] = """
            func closureResult(y: uniq/i32, g: (raw/u8) -> raw/(raw/u8))
                let w = y@follow@ref
                let r = g(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2ClosureResultOk"] = """
            func closureResultOne(y: uniq/i32, g: (raw/u8) -> raw/u8)
                let w = y@follow@ref
                let r = g(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2DiscardBad"] = """
            func mk2(value: raw/u8) -> raw/(raw/u8) => null
            func discard(y: uniq/i32)
                let w = y@follow@ref
                mk2(w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2LentOk"] = """
            func lend(s: ref/(raw/(raw/u8)), value: raw/u8) -> ref/(raw/(raw/u8)) during s => s
            func lent(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                let r = lend(hop@ref, w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2StoreThroughOk"] = """
            func mk0() -> raw/(raw/u8) => null
            func storeThroughOther(y: uniq/i32)
                let w = y@follow@ref
                var z: u8 = 0
                let r = mk0()
                unsafe => *r = z@raw
                y@follow = 5
            """,
        ["h2RefPointeeOk"] = """
            func mkR(x: ref/i32, value: raw/u8) -> raw/(ref/i32 during x) => null
            func refPointee(y: uniq/i32)
                let w = y@follow@ref
                var k: i32 = 0
                let r = mkR(k@ref, w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2RefPointeeParamOk"] = """
            func mkR(x: ref/i32, value: raw/u8) -> raw/(ref/i32 during x) => null
            func refPointeeParam(y: uniq/i32, kp: ref/i32)
                let w = y@follow@ref
                let r = mkR(kp, w@raw@raw/u8)
                y@follow = 5
            """,
        ["h2RefPointeeBad"] = """
            func mkR(x: ref/i32, value: raw/u8) -> raw/(ref/i32 during x) => null
            func refPointeeW(y: uniq/i32)
                let w = y@follow@ref
                var z: u8 = 0
                let r = mkR(w, z@raw)
                y@follow = 5
            """,
        ["prc2Bad"] = """
            func usep(p: raw/u8) => ()
            struct Packet
                internal var data: raw/u8 during self
                internal var pair: (raw/u8 during self, i32)
                public init()
                    self.data = null
                    self.pair = (null, 0)
            struct Outer
                internal var inner: Packet
                public init() => self.inner = Packet.init()
            func gp(r: ref/Outer) -> raw/(raw/u8, i32) => r@follow.inner.pair@raw
            func prc2()
                let o = Outer.init()
                let p = gp(o@ref)
                unsafe
                    let x = (*p).0
                    let m = o@move
                    usep(x)
            """,
        ["prc2vBad"] = """
            func usep(p: raw/u8) => ()
            struct Packet
                internal var data: raw/u8 during self
                internal var pair: (raw/u8 during self, i32)
                public init()
                    self.data = null
                    self.pair = (null, 0)
            struct Outer
                internal var inner: Packet
                public init() => self.inner = Packet.init()
            func gp(r: ref/Outer) -> raw/(raw/u8, i32) => r@follow.inner.pair@raw
            func prc2v()
                let o = Outer.init()
                let p = gp(o@ref)
                unsafe
                    let x = (*p).0
                    usep(x)
                    let m = o@move
            """,
        ["ctorMinBad"] = """
            struct Quiet
                public var p: raw/(raw/u8)
                public var q: raw/u8
                public init(q: raw/u8)
                    self.p = null
                    self.q = q
            func ctorMin(y: uniq/i32)
                let w = y@follow@ref
                var x = Quiet.init(q: w@raw@raw/u8)
                y@follow = 5
            """,
        ["a1MethodResultBad"] = """
            struct Maker
                public var n: i32
                public init(n: i32)
                    self.n = n
                public func mk(self: ref/Self, value: raw/u8) -> raw/(raw/u8) => null
            func methodResult(y: uniq/i32)
                let w = y@follow@ref
                let m = Maker.init(n: 0)
                let r = m.mk(w@raw@raw/u8)
                y@follow = 5
            """,
        ["methodOneOk"] = """
            struct Maker
                public var n: i32
                public init(n: i32)
                    self.n = n
                public func mk1(self: ref/Self, value: raw/u8) -> raw/u8 => null
            func methodOne(y: uniq/i32)
                let w = y@follow@ref
                let m = Maker.init(n: 0)
                let r = m.mk1(w@raw@raw/u8)
                y@follow = 5
            """,
        ["xResultDeclBad"] = """
            enum Slot
                Has(raw/u8)
                Empty

            func mkS(v: raw/u8) -> Slot => .Empty

            func xResultDeclBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s = mkS(spare)
                kk = 2
            """,
        ["xResultDeclOtherOk"] = """
            enum Slot
                Has(raw/u8)
                Empty

            func mkS(v: raw/u8) -> Slot => .Empty

            func xResultDeclOtherOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var other: u8 = 3
                let o: raw/u8 = other@raw
                var s = mkS(o)
                kk = 2
            """,
        ["loanFieldWindowBad"] = """
            struct Window<T> {source}
                let loan: Loan<ref/T during source>
                let data: raw/()
                let length: isize
                public init(values: ref/[3 of T] during source)
                    self.loan = Loan<ref/T during source>.init(values[0]@ref)
                    self.data = values[0]@raw@raw/()
                    self.length = 3
                public func get(self: ref/Self, index: isize) -> ref/T during source
                    require 0 <= index and index < self.length else => $abort("index")
                    unsafe => return (self.data@raw/T)[index]@ref
            func loanFieldWindow()
                var numbers: [3 of i32] = [10, 20, 30]
                let window = Window<i32>.init(numbers@ref)
                require window.get(2) == 30 else => $abort("element")
            """,
        ["kr1"] = """
            func split(t: uniq/(ref/i32 during b) during a, x: ref/i32 during b) -> (raw/u8, uniq/(ref/i32 during b) during a) => (null, t)
            func kr1()
                var y: i32 = 1
                var z: i32 = 0
                var s: ref/i32 = y@ref
                let r = split(s@uniq, z@ref)
                z = 5
            """,
        ["op1"] = """
            func put(t: uniq/((raw/u8, ref/i32 during b)) during a, x: ref/i32 during b) => ()
            func op1()
                var y: i32 = 1
                var z: i32 = 0
                var tt: (raw/u8, ref/i32) = (null, y@ref)
                put(tt@uniq, z@ref)
                z = 5
            """,
        ["kr2"] = """
            func split(t: uniq/(ref/i32 during b) during a, x: ref/i32 during b) -> (raw/(raw/u8), uniq/(ref/i32 during b) during a) => (null, t)
            func kr2()
                var y: i32 = 1
                var z: i32 = 0
                var s: ref/i32 = y@ref
                let r = split(s@uniq, z@ref)
                z = 5
            """,
        ["kr2u"] = """
            func split(t: uniq/(ref/i32 during b) during a, x: ref/i32 during b) -> (raw/(raw/u8), uniq/(ref/i32 during b) during a) => (null, t)
            func inspect<T>(value: T) => ()
            func kr2u()
                var y: i32 = 1
                var z: i32 = 0
                var s: ref/i32 = y@ref
                let r = split(s@uniq, z@ref)
                z = 5
                inspect(r@move)
            """,
        ["e12Buffer"] = E12Buffer + """
            func example()
                var x: i32 = 1
                var b = Buffer<ref/i32>.init(capacity: 1)
                b.push(x@ref)
                let v = b.view()
                _ = v.get(0)
            """,
        ["e12View"] = E12Buffer + """
            func example()
                var b = Buffer<i32>.init(capacity: 1)
                b.push(1)
                let v = b.view()
                _ = v.get(0)
            """,
    };

    [Theory]
    [InlineData("resultTwoBad", "")] // V by S2 h3 (was I by the composition at the result): mk2 stores nothing through its own pointer at the result's raw layer, FIRST A2.
    [InlineData("resultOneOk", "")] // V, its twin: the next layer is u8 (oneLayer); r unused below
    [InlineData("resultStructBad", "")] // V by S2 h3, the same at a nominal Type's result Field, FIRST A2.
    [InlineData("resultStructU8Bad", "")] // V by S2 h3, the Field a raw/u8 that Box4 states: no store through the call's own pointer (R4-M241's result rule gone), FIRST A2.
    [InlineData("valueStructU8Bad", "")] // V by S2 h3, the same through a Closure value: direct and indirect calls alike (SPEC 5.7 Calls), FIRST A2.
    [InlineData("resultHalfOk", "")] // V by the owner's O-353 (a): the shown layer's pointee T holds no argument of another declared Type
    [InlineData("resultHalfTBad", "")] // V by S2 h3: no value stored at T behind the call's own pointer (O-353 (a) read the composition), FIRST A2.
    [InlineData("h2OptResultBad", "")] // V by S2 h3, a Case payload of the result, FIRST A2.
    [InlineData("h2OptResultOk", "")] // V, Option<raw/u8>: the next layer is u8
    [InlineData("h2TupResultBad", "")] // V by S2 h3, a Tuple element of the result, FIRST A2.
    [InlineData("h2HolderResultBad", "")] // V by S2 h3, a generic struct's Field (a Type argument), FIRST A2.
    [InlineData("q1WrapU8Ok", "")] // V, its twin: the Field holds the Type argument raw/u8 the result's Type expression writes (SPEC 5.7 Calls)
    [InlineData("h2ShownResultBad", "")] // V by S2 h3, a generic callee's shown result layers (T = u8), FIRST A2.
    [InlineData("h2ShownResultOk", "")] // V, raw/T with T = u8: the next layer admits only a u8 (15.6.4 instantiated contract; the kept-Type record's bound, C-527)
    [InlineData("h2ShownResultRawBad", "")] // V by S2 h3, T = raw/u8: the call writes no pointer of its own at the result's raw layer, FIRST A2.
    [InlineData("h2ClosureResultBad", "")] // V by S2 h3, an indirect call, FIRST A2.
    [InlineData("h2ClosureResultOk", "")] // V, `-> raw/u8`
    [InlineData("h2DiscardBad", "")] // V by S2 h3, the result discarded: the call writes no E, FIRST A2.
    [InlineData("h2LentOk", "")] // V: a shared borrow in the result is lent and reaches no E (R-G841-4)
    [InlineData("h2StoreThroughOk", "")] // V: the body stores a Loan-free local's address through the result
    [InlineData("h2RefPointeeOk", "")] // V by S2 h3 (was I by the owner's O-524 (a), which read the composition): E holds no Copy of k@ref, FIRST A2.
    [InlineData("h2RefPointeeParamOk", "")] // V, its twin: a parameter's borrow has no access path in the body (15.6 Loans)
    [InlineData("h2RefPointeeBad", "")] // V by S2 h3, x = w: E holds no Copy of w, FIRST A2.
    [InlineData("prc2Bad", "")] // V at the window (S2-h2: a raw layer is no borrow; x's stated Origin is no use, 15.3.5 and 15.6.1; S1-h19's reach keeps nothing, since o holds no Loan), FIRST B1a.
    [InlineData("prc2vBad", "")] // V at the window (S2-h2: a raw layer is no borrow; x's stated Origin is no use, 15.3.5 and 15.6.1; S1-h19's reach keeps nothing, since o holds no Loan), FIRST B1a.
    [InlineData("ctorMinBad", "")] // V by S2 h3, a constructor's result Field (O-365 (a) read the composition), FIRST A2.
    [InlineData("a1MethodResultBad", "")] // V by S2 h3, a method's result: E holds neither w's address nor m's shared Loan (both records went with the composition), FIRST A2.
    [InlineData("methodOneOk", "")] // V, its twin, `-> raw/u8`: the next layer is u8 and keeps nothing
    [InlineData("xResultDeclBad", "")] // V by S2 h3, the result's Case payload, a layer Slot states: mkS stores nothing through its own pointer there, FIRST A2.
    [InlineData("xResultDeclOtherOk", "")] // V, its control: the argument addresses `other`
    [InlineData("loanFieldWindowBad", "")] // V by S2 h3 (was I by the owner's O-528 (a), which read the composition): Window's constructor stores no Loan through its own pointer at data: raw/() (LoanFieldTest's covariant view), FIRST A2.
    [InlineData("kr1", "")] // V, a guard: the result's raw/u8 element keeps nothing; z's Loan rests in r's uniq layer, unused below, FIRST Base.
    [InlineData("op1", "")] // V, a guard: the same through an argument's raw/u8 element, FIRST Base.
    [InlineData("kr2", "")] // V by S2 h3 (dev records var y, var s, z = 5 through the result's raw/(raw/u8) element): the call stores nothing through its own pointer there, FIRST A2.
    [InlineData("kr2u", "kr2u: z = 5")] // I, kr2's twin: r, used after z = 5, keeps through its uniq layer s@uniq's Loan and the Loans s and z@ref carry (15.6.2, 15.6.6); dev's record at var s went with the composition; `var y` went at raw C B1b (V, S2-h2, h4: r.0's raw/(raw/u8) holds nothing and reaches no storage the body does not own)
    public void ACallStoresNothingThroughItsOwnPointerAtItsResultsRawLayers(string form, string expected)
    {
        var c = MirBuildTest.Compile(CallResultForms[form] + "\npublic func main() => ()\n");
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), LoanCodes))}]");
    }

    // S1 E12's Buffer and BufferView (S2 h3; ruling 19 B-2): `b.view()` writes nothing, so BufferView's plain raw/T Field keeps none of
    // the Buffer's element Loans in storage the body does not own, and the end of x's and b's storage conflicts with no live Loan. The
    // Loan records only: the unclaimed unsafe write in init (UnnecessaryUnsafeBlock_Kd 7:9, UnsatisfiedOriginRelation_Kd 7:31) is C1a's.
    [Theory]
    [InlineData("e12Buffer", "")] // V (dev: var x, var b, through BufferView's constructor's own pointer at data), FIRST A2.
    [InlineData("e12View", "")] // V (dev: var b), FIRST A2.
    public void ABufferViewKeepsNoElementLoanThroughItsRawField(string form, string expected)
    {
        var c = MirBuildTest.Compile(CallResultForms[form] + "\npublic func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        new Stratum(c.Types).Run(program);
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, program, LoanCodes))}]");
    }

    // SPEC 15.6.4, 15.3.3 (PLAN G2278): a call on an abstract Self or declaring Type keeps in its result, or in the storage it writes, each
    // argument that the requirement's or virtual's own clauses let it hold: `write`, an access after the call that conflicts with the
    // argument's Loan, is invalid before `use`, the holder's last read, and valid after it. Fail-before on db06c1c12: each invalid twin was
    // accepted, a use after free. A Property requirement has no row: a getter's result Origin of its own is a located limit at the read.
    [Theory]
    [InlineData(ErasedPick + "        origin b outlives q\n" + PickCall, "y@follow = 5", "r@follow")]
    [InlineData("contract K<E>\n    func pick(e: ref/E during b, o: ref/i32 during q) -> ref/i32 during q\n        origin b outlives q\nfunc g<V>(o: ref/i32, y: uniq/i32) -> i32\n    V is K<i32>\n    let r = V.pick(y@follow@ref, o)\n", "y@follow = 5", "r@follow")]
    [InlineData("contract P<E>\n    func pick(self: ref/Self, e: uniq/E during b, o: ref/E during q) -> ref/E during q\n        origin b outlives q\ncontract K: P<i32>\n    func other(self: ref/Self) -> i32\n" + PickCall, "y@follow = 5", "r@follow")]
    [InlineData("contract K\n    func pick(e: uniq/i32 during b, o: ref/i32 during p, x: ref/i32 during q) -> ref/i32 during q\n        origin (b and p) outlives q\nfunc g<V>(o: ref/i32, x: ref/i32, y: uniq/i32) -> i32\n    V is K\n    let r = V.pick(y@follow@uniq, o, x)\n", "y@follow = 5", "r@follow")]
    [InlineData("contract K\n    func lend(self: uniq/Self during s, o: ref/i32 during q) -> ref/i32 during q\n        origin s outlives q\nfunc g<V>(h: uniq/V, w: V, o: ref/i32) -> i32\n    V is K\n    let r = h.lend(o)\n", "h@follow = w@move", "r@follow")]
    [InlineData("struct Cu {at}\n    public let v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\ncontract K\n    func pass(self: ref/Self, x: Cu{x1}) -> Cu{r}\n        origin x1.at outlives r.at\nfunc g<V>(h: ref/V, y: uniq/i32) -> i32\n    V is K\n    let r = h.pass(Cu.init(y@follow@ref))\n", "y@follow = 5", "r.v@follow")]
    [InlineData("contract K\n    func put(self: ref/Self, e: ref/i32 during b, o: uniq/(ref/i32 during q)) -> ()\n        origin b outlives q\nfunc g<V>(h: ref/V, a: ref/i32) -> i32\n    V is K\n    var n: i32 = 1\n    var s = a\n    h.put(n@ref, s@uniq)\n", "n = 2", "s@follow")]
    [InlineData(VirtualPick + "func g<V>(h: objref/Base<V>, o: ref/i32, y: uniq/i32) -> i32\n    let r = h.pick(y@follow@uniq, o)\n", "y@follow = 5", "r@follow")]
    [InlineData(VirtualPick + "open struct Der<T> : Base<T>\n    public init(t: T) : base(t@move) => ()\n    override func pick(self: objref/Self, e: uniq/i32 during b, o: ref/i32 during q) -> ref/i32 during q\n        return o\nfunc g<V>(h: objref/Der<V>, o: ref/i32, y: uniq/i32) -> i32\n    V is Owned\n    let r = h.pick(y@follow@uniq, o)\n", "y@follow = 5", "r@follow")]
    public void AnErasedCalleesClauseKeepsItsArgument(string head, string write, string use)
    {
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Records($"{head}    {write}\n    return {use}\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}    let z = {use}\n    {write}\n    return z\npublic func main() => ()\n"));
    }

    // The same rule's bound: an argument that no clause relates to the result or the written storage is not kept (SPEC 15.6.4: its absence
    // is proven by the contract), so it is written while the result lives.
    [Theory]
    [InlineData(ErasedPick + PickCall + "    y@follow = 5\n    return r@follow\n")] // no clause
    [InlineData(ErasedPick + "        origin q outlives b\n" + PickCall + "    y@follow = 5\n    return r@follow\n")]
    [InlineData("contract K\n    func pick(self: ref/Self, a: ref/i32 during a1, b: ref/i32 during q, c: ref/i32) -> ref/i32 during q\n        origin a1 outlives q\nfunc g<V>(h: ref/V, o: ref/i32, p: ref/i32) -> i32\n    V is K\n    var n: i32 = 1\n    let r = h.pick(o, p, n@ref)\n    n = 2\n    return r@follow\n")]
    [InlineData("contract K\n    func two(self: ref/Self, e: ref/i32 during b, o: uniq/(ref/i32 during q), p: ref/i32 during p1) -> ref/i32 during p1\n        origin b outlives q\nfunc g<V>(h: ref/V, a: ref/i32, p: ref/i32) -> i32\n    V is K\n    var n: i32 = 1\n    var s = a\n    let r = h.two(n@ref, s@uniq, p)\n    s = a\n    n = 2\n    return r@follow\n")]
    public void AnErasedCalleesClauseKeepsNoOtherArgument(string function)
        => Assert.Equal(string.Empty, Records(function + "public func main() => ()\n"));

    // SPEC 15.6 (the owner's O-1264 (A); PLAN G3576): the construction of a Case only makes a value, so its enum's clause passes no Loan
    // from one payload to the other; a struct's `init` with the same clause is a call and passes it.
    [Theory]
    [InlineData("enum En {a, b}\n    origin a outlives b\n    One(ref/i32 during a, ref/i32 during b)\n", "let w = En.One(n@ref, g@ref)\n    let t = match w\n        .One(let x, let y) => y", "")]
    [InlineData("enum En {a, b}\n    origin a outlives b\n    One(ref/i32 during a, ref/i32 during b)\n", "let w: En = .One(n@ref, g@ref)\n    let t = match w\n        .One(let x, let y) => y", "")]
    [InlineData("enum En {a, b}\n    origin a outlives b\n    One(ref/i32 during a, ref/i32 during b)\n", "let w = En.One(n@ref, g@ref)\n    let t = match w\n        .One(let x, let y) => x", "ComparisonLoanConflict_Kd n = 5")]
    [InlineData("struct Sq {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n", "let w = Sq.init(n@ref, g@ref)\n    let t = w.y", "ComparisonLoanConflict_Kd n = 5")]
    public void ACasesConstructionPassesNoLoanByItsEnumsClause(string declaration, string construction, string records)
        => Assert.Equal(records, Records(declaration + "func f() -> i32\n    var n: i32 = 1\n    let g: i32 = 3\n    " + construction + "\n    n = 5\n    return t@follow\npublic func main() => ()\n"));

    // SPEC 15.6.4, 8.2.3, 15.2.3 (o757 2c-R; PLAN G2278): a call's retention holds the relations that the callee's own Constraint scopes
    // give its body, instantiated by the call: under `T is ref/i32 during z` the body may return y's borrow during b (z outlives
    // OwnedOrigins(T) outlives b), so r may hold it and the write before r's last use conflicts; after it, it is valid. Fail-before on
    // 3bfde4fad: each invalid twin was accepted (n-ident-i, the Array form of the first row, a use after free).
    [Theory]
    [InlineData("func two(t: ref/(ref/i32 during z) during b, y: uniq/i32 during z) -> ref/i32 during b => y@follow@ref\nfunc need<T>(t: ref/T during b, y: uniq/i32 during z) -> ref/i32 during b\n    T is ref/i32 during z\n    return two(t, y@move)\nfunc g(h: ref/(ref/i32 during w) during d, y: uniq/i32 during w) -> i32\n    let r = need<ref/i32 during w>(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // the body passes t on as ref/(ref/i32 during z) (b-ident-i)
    [InlineData("func need<T>(t: ref/T during b, y: uniq/i32 during z) -> ref/i32 during b\n    T is ref/i32 during z\n    return y@follow@ref\nfunc g(h: ref/(ref/i32 during w) during d, y: uniq/i32 during w) -> i32\n    let r = need<ref/i32 during w>(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // over a concrete T: w is z
    [InlineData("func need<T>(t: ref/T during b, y: uniq/i32 during z) -> ref/i32 during b\n    T is ref/i32 during z\n    return y@follow@ref\nfunc g(h: ref/(ref/i32 during w) during d, y: uniq/i32 during w) -> i32\n    let r = need(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // T inferred
    [InlineData("func need<T>(t: ref/T during b, y: uniq/i32 during z) -> ref/i32 during b\n    T is ref/i32 during z\n    return y@follow@ref\nfunc g<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is ref/i32 during w\n    let r = need<V>(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // over an abstract V
    [InlineData("func need<T>(t: ref/T during b, y: uniq/i32 during z) -> ref/i32 during b\n    T is ref/i32 during z\n    return y@follow@ref\nfunc g<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is ref/i32 during w\n    let p = y@move\n    let r = need<V>(h, p@follow@uniq)\n", "p@follow = 5", "r@follow")] // through a local
    [InlineData("func need<T>(t: Option<ref/T during b>, a: ref/i32 during b, y: uniq/i32 during z) -> ref/i32 during b\n    T is ref/i32 during z\n    return y@follow@ref\nfunc g<V>(h: Option<ref/V during d>, a: ref/i32 during d, y: uniq/i32 during w) -> i32\n    V is ref/i32 during w\n    let r = need<V>(h, a, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // the layer in an Option
    [InlineData("func need<T>(t: ref/T during b, y: uniq/i32 during z) -> uniq/i32 during b\n    T is ref/i32 during z\n    return y@follow@uniq\nfunc g<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is ref/i32 during w\n    let r = need<V>(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // an exclusive result
    [InlineData("contract M\n    func need<T>(self: ref/Self, t: ref/T during b, y: uniq/i32 during z) -> ref/i32 during b\n        T is ref/i32 during z\nfunc g<V, P>(s: ref/P, h: ref/V during d, y: uniq/i32 during w) -> i32\n    P is M\n    V is ref/i32 during w\n    let r = s.need<V>(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // a requirement's own identity (RetainsErased)
    public void ACalleesOwnIdentityKeepsItsArgument(string head, string write, string use)
    {
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Records($"{head}    {write}\n    return {use}\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}    let k = {use}\n    {write}\n    return k\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4, 15.3.7 (DECISIONS R4-M52 as amended; PLAN G2278): where an erased callable's result or written storage lends, names a
    // per-call Origin, its implementation may relate any two fixed Origins of its inputs (as `Self is K<uniq/i32 during c>` on a Type over
    // c does), so it keeps each input: a requirement on an abstract Self, a Function value and a Callable bound, called and handed to a
    // body. Fail-before on db06c1c12: each invalid twin but the last two, guards, was accepted, a use after free.
    [Theory]
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nfunc g<V>(h: ref/V, y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w>\n    let r = h.pick(y@follow@uniq)\n", "y@follow = 5", "r@follow")] // a requirement: e beside Self
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nfunc g<V>(h: ref/V, y: uniq/i32 during w) -> i32\n    V is K<ref/i32 during w>\n    let r = h.pick(y@follow@ref)\n", "y@follow = 5", "r@follow")] // the same with a shared Borrow
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\ncontract Kid<E>: K<E>\n    func other(self: ref/Self) -> i32\nfunc g<V>(h: ref/V, y: uniq/i32 during w) -> i32\n    V is Kid<uniq/i32 during w>\n    let r = h.pick(y@follow@uniq)\n", "y@follow = 5", "r@follow")] // inherited
    [InlineData("contract K<E, F>\n    func pick(e: E, f: ref/F during q) -> ref/i32 during q\nfunc g<V>(f: ref/(ref/i32 during v), y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w, ref/i32 during v>\n    let r = V.pick(y@follow@uniq, f)\n", "y@follow = 5", "r@follow")] // e beside another input's layer
    [InlineData("contract K<E, F>\n    func pick(self: ref/Self during p, e: E, f: ref/F during q) -> ref/i32 during q\nfunc g<V>(h: ref/V, f: ref/(ref/i32 during v), y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w, ref/i32 during v>\n    let r = h.pick(y@follow@uniq, f)\n", "y@follow = 5", "r@follow")] // the same with a self input
    [InlineData("contract K<E>\n    func put(self: ref/Self during q, e: E, o: uniq/(ref/i32 during q))\nfunc g<V>(h: ref/V, m: ref/i32, y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w>\n    var r: ref/i32 = m\n    h.put(y@follow@uniq, r@uniq)\n", "y@follow = 5", "r@follow")] // a written storage lends
    [InlineData("contract Acc\n    associate Arg\n    func pick(self: ref/Self during q, e: Self.Arg) -> ref/i32 during q\nfunc g<V>(h: ref/V, y: uniq/i32 during w) -> i32\n    V is Acc\n    V.(Acc).Arg is uniq/i32 during w\n    let r = h.pick(y@follow@uniq)\n", "y@follow = 5", "r@follow")] // an associated Type that an identity binds
    [InlineData("contract K\n    func pick<Q, R>(self: ref/Self, f: ref/((ref/Q, Option<R>) -> ref/i32), a: ref/Q during q, b: R) -> ref/i32 during q\nfunc g<V>(h: ref/V, f: ref/((ref/(ref/i32 during c), Option<uniq/i32 during w>) -> ref/i32), t: ref/(ref/i32 during c), y: uniq/i32 during w) -> i32\n    V is K\n    let r = h.pick(f, t, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // the own Q and R are opaque, the Function value's bindings of them are not
    [InlineData("contract K<E, F>\n    func run(self: ref/Self, f: ref/((ref/E, Option<F>) -> ref/i32), a: ref/E during q, b: F) -> ref/i32 during q\nfunc g<V>(h: ref/V, f: ref/((ref/(ref/i32 during c), Option<uniq/i32 during w>) -> ref/i32), t: ref/(ref/i32 during c), y: uniq/i32 during w) -> i32\n    V is K<ref/i32 during c, uniq/i32 during w>\n    let r = h.run(f, t, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // an erased callee handed another
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> Option<(i32, ref/i32 during q)>\nfunc see(x: Option<(i32, ref/i32 during q)>) -> i32 => 1\nfunc g<V>(h: ref/V, y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w>\n    let r = h.pick(y@follow@uniq)\n", "y@follow = 5", "see(r)")] // the per-call Origin inside an aggregate
    [InlineData("contract K<E, F>\n    func pick(a: ref/F, o: ref/i32, e: E) -> ref/i32\nfunc out<V>(a: ref/(ref/i32 during v) during q, o: ref/i32 during q, e: uniq/i32 during z) -> ref/i32 during q\n    V is K<uniq/i32 during z, ref/i32 during v>\n    return V.pick(a, o, e@move)\nfunc g<V>(a: ref/(ref/i32 during v), o: ref/i32, y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w, ref/i32 during v>\n    let r = out<V>(a, o, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // an elided result, a meet
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nfunc out<V>(h: ref/V during q, e: uniq/i32 during z) -> ref/i32 during q\n    V is K<uniq/i32 during z>\n    return h.pick(e@move)\nfunc g<V>(h: ref/V, y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w>\n    let r = out<V>(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // the requirement handed to a visible body
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nstruct S {c}\n    Self is K<uniq/i32 during c>\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\n    public func pick(self: ref/Self during q, e: uniq/i32 during c) -> ref/i32 during q => e@follow@ref\nfunc out<V>(h: ref/V during q, e: uniq/i32 during z) -> ref/i32 during q\n    V is K<uniq/i32 during z>\n    return h.pick(e@move)\nfunc outer<V>(h: ref/V during q, e: uniq/i32 during z) -> ref/i32 during q\n    V is K<uniq/i32 during z>\n    return out<V>(h, e@move)\nfunc g(h: ref/(S during w), y: uniq/i32 during w) -> i32\n    let r = outer(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // through two bodies
    [InlineData("contract L<E>\n    func lend(self: ref/Self during p, f: ref/E during q) -> ref/i32 during q\nstruct S {c}\n    Self is L<ref/i32 during c>\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\n    public func lend(self: ref/Self during p, f: ref/(ref/i32 during c) during q) -> ref/i32 during q => self.v\nfunc g<V>(s: ref/V during p, f: ref/(ref/i32 during w) during q) -> ref/i32 during q\n    V is L<ref/i32 during w>\n    return s.lend(f)\nfunc k(y: uniq/i32 during w, m: ref/i32 during w) -> i32\n    let s: S during w = S.init(y@follow@ref)\n    let f = m\n    let r = g<S during w>(s@ref, f@ref)\n", "y@follow = 5", "r@follow")] // self beside an input's layer
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nstruct S {c}\n    Self is K<uniq/i32 during c>\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\n    public func pick(self: ref/Self during q, e: uniq/i32 during c) -> ref/i32 during q => e@follow@ref\nfunc put<V>(h: ref/V during q, e: uniq/i32 during z, o: uniq/(ref/i32 during q))\n    V is K<uniq/i32 during z>\n    o@follow = h.pick(e@move)\nfunc g(h: ref/(S during w), m: ref/i32, y: uniq/i32 during w) -> i32\n    var r: ref/i32 = m\n    put(h, y@follow@uniq, r@uniq)\n", "y@follow = 5", "r@follow")] // the body writes it
    [InlineData("contract K<E>\n    func pick(self: ref/Self, o: ref/i32, e: E) -> ref/i32\nstruct S {c}\n    Self is K<uniq/i32 during c>\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\n    public func pick(self: ref/Self, o: ref/i32, e: uniq/i32 during c) -> ref/i32 => e@follow@ref\nfunc out<V>(h: ref/V during q, o: ref/i32 during q, e: uniq/i32 during z) -> ref/i32 during q\n    V is K<uniq/i32 during z>\n    return h.pick(o, e@move)\nfunc g(h: ref/(S during w), o: ref/i32, y: uniq/i32 during w) -> i32\n    let r = out(h, o, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // a handed meet
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nfunc g<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w>\n    func n(a: ref/V during q, e: uniq/i32 during w) -> ref/i32 during q => a.pick(e@move)\n    let r = n(h, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // through a nested function
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nfunc g<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is K<uniq/i32 during w>\n    let f = func [h] (e: uniq/i32 during w) -> ref/i32 during d => h.pick(e@move)\n    let r = f(y@follow@uniq)\n", "y@follow = 5", "r@follow")] // through a Closure
    [InlineData("func k(f: ref/((ref/(ref/i32 during c), Option<uniq/i32 during w>) -> ref/i32), t: ref/(ref/i32 during c), y: uniq/i32 during w) -> i32\n    let r = f(t, .Some(y@follow@uniq))\n", "y@follow = 5", "r@follow")] // a Function value
    [InlineData("func g(f: ref/((ref/(ref/i32 during c), Option<uniq/i32 during w>) -> ref/i32), t: ref/(ref/i32 during c) during q, y: uniq/i32 during w) -> i32\n    let cl = func [f] (a: ref/(ref/i32 during c) during q, b: Option<uniq/i32 during w>) -> ref/i32 during q => f(a, b@move)\n    let r = cl(t, .Some(y@follow@uniq))\n", "y@follow = 5", "r@follow")] // a Closure over one
    [InlineData("func out(t: ref/(ref/i32 during c) during q, y: Option<uniq/i32 during z>) -> ref/i32 during q\n    origin z outlives c\n    match y@move\n        .Some(let p) => return p@follow@ref\n        .None => return t@follow\nfunc use<F, T, U>(f: ref/F, t: ref/T during q, u: U) -> ref/i32 during q\n    F is Callable<(ref/T, Option<U>) -> ref/i32>\n    return f(t, .Some(u@move))\nfunc g(t: ref/(ref/i32 during c) during d, y: uniq/i32 during w) -> i32\n    origin w outlives c\n    let f: (ref/(ref/i32 during c), Option<uniq/i32 during w>) -> ref/i32 = out\n    let r = use(f@ref, t, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // a Callable bound
    [InlineData("func out(t: ref/(ref/i32 during c), o: ref/i32, y: Option<uniq/i32 during z>) -> ref/i32\n    origin z outlives c\n    match y@move\n        .Some(let p) => return p@follow@ref\n        .None => return o\nfunc use<F, T, U>(f: ref/F, t: ref/T during q, o: ref/i32 during q, u: U) -> ref/i32 during q\n    F is Callable<(ref/T, ref/i32, Option<U>) -> ref/i32>\n    return f(t, o, .Some(u@move))\nfunc g(t: ref/(ref/i32 during c), o: ref/i32, y: uniq/i32 during w) -> i32\n    origin w outlives c\n    let f: (ref/(ref/i32 during c), ref/i32, Option<uniq/i32 during w>) -> ref/i32 = out\n    let r = use(f@ref, t, o, y@follow@uniq)\n", "y@follow = 5", "r@follow")] // a Callable bound's meet
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc keyOf(x: ref/(Row during s) during d, k: ref/i32 during s) -> ref/i32 during d => k\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: uniq/i32 during w) -> i32\n    origin w outlives s\n    let r = at(a, y@follow@ref, keyOf)\n", "y@follow = 5", "r@follow")] // a Borrow of a parameter's referent is no local's
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc keyU(x: ref/(Row during s) during d, k: uniq/i32 during s) -> ref/i32 during d => k@follow@ref\nfunc g(a: ref/(Row during s), y: uniq/i32 during w) -> i32\n    origin w outlives s\n    let r = at(a, y@follow@uniq, keyU)\n", "y@follow = 5", "r@follow")] // nor a Reborrow of one
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc keyOf(x: ref/(Row during s) during d, k: ref/i32 during s) -> ref/i32 during d => k\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: uniq/i32 during w) -> i32\n    origin w outlives s\n    let k: ref/i32 during s = y@follow@ref\n    let r = at(a, k, keyOf)\n", "y@follow = 5", "r@follow")] // nor a local whose annotation names a fixed Origin
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nstruct Key {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc keyK(x: ref/(Row during s) during d, k: Key during s) -> ref/i32 during d => k.v\nfunc g(a: ref/(Row during s), y: uniq/i32 during w) -> i32\n    origin w outlives s\n    let k: Key{h} = Key.init(y@follow@ref)\n        origin h.p == s\n    let r = at(a, k@move, keyK)\n", "y@follow = 5", "r@follow")] // nor a set that a clause relates to one
    public void ALendingErasedCallableKeepsEachFixedInput(string head, string write, string use)
    {
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Records($"{head}    {write}\n    return {use}\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}    let z = {use}\n    {write}\n    return z\npublic func main() => ()\n"));
    }

    // The same rule's bounds: what the callee's own Type parameter binds is opaque to every implementation (SPEC 8.15.1), and the Origin of
    // a local's Borrow is finite, so no implementation has it outlive an Origin whose declaration encloses the body (SPEC 15.6.5).
    [Theory]
    [InlineData("contract Store<E>\n    func slot<Q>(self: ref/Self during q, key: ref/Q, cmp: ref/((ref/E, ref/Q) -> bool)) -> ref/i32 during q\nfunc g<V>(h: ref/V, z: ref/i32 during w, cmp: ref/((ref/(ref/i32 during w), ref/(ref/i32 during v)) -> bool), y: uniq/i32 during v) -> i32\n    V is Store<ref/i32 during w>\n    let k = y@follow@ref\n    let r = h.slot(k@ref, cmp)\n    y@follow = 5\n    return r@follow\n")] // the own Q is opaque in each input
    [InlineData("contract Matches<K>\n    func matches(self: ref/Self, k: ref/K) -> bool\nstruct Probe<K> {p}\n    Self is Matches<K>\n    public let n: ref/i32 during p\n    public init(n: ref/i32 during p) => self.n = n\n    public func matches(self: ref/Self, k: ref/K) -> bool => true\ncontract Store<E>\n    func slot<Q>(self: ref/Self during q, probe: Q) -> ref/i32 during q\n        Q is Matches<E>\nfunc g<V>(h: ref/V, z: ref/i32 during w) -> i32\n    V is Store<ref/i32 during w>\n    var n: i32 = 1\n    let r = h.slot(Probe<ref/i32 during w>.init(n@ref))\n    n = 2\n    return r@follow\n")] // the own Q's Constraint states nothing of its Origins
    [InlineData("contract Map<V>\n    func get<Q>(self: ref/Self, key: ref/Q) -> Option<ref/V during self>\nfunc g<M, V>(m: ref/M, d: ref/V) -> i32\n    M is Map<V>\n    var k: i32 = 1\n    let r = m.get(k@ref)\n    k = 2\n    match r\n        .Some(let v) => return see(v)\n        .None => return k\nfunc see<T>(x: ref/T) -> i32 => 1\n")] // an own key beside a Contract argument
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s)) -> i32\n    var n: i32 = 1\n    let r = at(a, n@ref, idOf)\n    n = 2\n    return r@follow + n\n")] // a local key: n is finite, s is not
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s)) -> i32\n    var n: i32 = 1\n    let r = at(a, n@ref, func [] (x: ref/(Row during s), k: ref/i32) -> ref/i32 during s => x@follow.name)\n    n = 2\n    return r@follow + n\n")] // the same with a Closure
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s)) -> i32\n    var n: i32 = 1\n    var k = n@ref\n    let r = at(a, k, idOf)\n    n = 2\n    return r@follow + n\n")] // a region that n outlives
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var k = if c => n@ref else => y\n    let r = at(a, k, idOf)\n    n = 2\n    return r@follow + n\n")] // a region with n among its sources
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: uniq/i32 during w, c: bool) -> i32\n    var n: i32 = 1\n    let k = if c => n@ref else => y@follow@ref\n    let r = at(a, k, idOf)\n    y@follow = 5\n    return r@follow\n")] // a region below n and y: y too is written while r lives
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: uniq/i32 during w, c: bool) -> i32\n    var n: i32 = 1\n    var k = if c => n@ref else => y@follow@ref\n    let r = at(a, k, idOf)\n    y@follow = 5\n    return r@follow\n")] // the same in a var
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g<s/T>(a: ref/(Row during z), y: uniq/i32, marker: s/T) -> i32\n    s is ref\n    var n: i32 = 1\n    var r = y@follow@ref\n    let c = func [r] (p: s/i32 during r) -> i32 => 0\n    let t = n@s\n    let e = c(t@move)\n    let q = at(a, r, idOf)\n    y@follow = 5\n    return q@follow + e\n")] // the same where s is ref: in every case
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc keep<T>(p: ref/T during c, q: ref/i32 during c) -> ref/i32 during c => q\nfunc g<T>(a: ref/(Row during z), y: uniq/i32, item: T) -> i32\n    T is Copy\n    var x = item\n    var r = keep<T>(x@ref, y@follow@ref)\n    let q = at(a, r, idOf)\n    y@follow = 5\n    return q@follow\n")] // a region below an abstract local's Borrow
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nstruct Key {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc idK(x: ref/(Row during s) during d, k: Key{z}) -> ref/i32 during d => x@follow.id@ref\nfunc g(a: ref/(Row during s)) -> i32\n    var n: i32 = 1\n    let k = Key.init(n@ref)\n    let r = at(a, k@move, idK)\n    n = 2\n    return r@follow + n\n")] // a local that stores the Borrow of n
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc at2<F, T, U>(t: ref/T during q, u: U, w: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U, U) -> ref/i32>\n    return f(t, u@move, w@move)\nfunc id2(x: ref/(Row during s) during d, k: ref/i32, l: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc g(a: ref/(Row during s)) -> i32\n    var n: i32 = 1\n    var m: i32 = 3\n    let r = at2(a, n@ref, m@ref, id2)\n    m = 4\n    n = 2\n    return r@follow + n\n")] // two local keys
    [InlineData("func at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\ncontract Id\n    func id(self: ref/Self) -> ref/i32\nfunc idT<T>(x: ref/T during d, k: ref/i32) -> ref/i32 during d\n    T is Id\n    return x.id()\nfunc g<T>(a: ref/T) -> i32\n    T is Id\n    var n: i32 = 1\n    let r = at(a, n@ref, idT<T>)\n    n = 2\n    return r@follow + n\n")] // an abstract row
    public void ALendingErasedCallableKeepsNoOpaqueOrFiniteInput(string function)
        => Assert.Equal(string.Empty, Records(function + "public func main() => ()\n"));

    // SPEC 15.6.4: a requirement quantifies its own Type parameters itself, so what a call gives for one reaches Self only by what the
    // requirement's own Constraints state of it.
    [Theory]
    [InlineData("contract Into<E>\n    func into(self: ref/Self) -> E\nstruct Key {p}\n    Self is Into<ref/i32 during p>\n    public let r: ref/i32 during p\n    public init(r: ref/i32 during p) => self.r = r\n    public func into(self: ref/Self) -> ref/i32 during p => self.r\ncontract Sto<E>\n    func keep<Q>(self: uniq/Self, q: Q) -> ()\n        Q is Into<E>\nfunc g<V>(h: uniq/V, y: uniq/i32 during v)\n    V is Sto<ref/i32 during v>\n    h.keep(Key.init(y@follow@ref))\n    y@follow = 5\n")] // a Contract's requirement gives an E
    [InlineData("contract Sto<E>\n    func keep<Q>(self: uniq/Self, q: Q) -> ()\n        Q is Callable<() -> E>\nfunc g<V>(h: uniq/V, y: uniq/i32 during v)\n    V is Sto<ref/i32 during v>\n    let k: ref/i32 during v = y@follow@ref\n    let c = func [k] () -> ref/i32 during v => k\n    h.keep(c)\n    y@follow = 5\n")] // a Callable bound does, whose Closure's own graph the call does not read
    public void ARequirementsOwnConstraintBringsAnArgumentToSelf(string function)
        => Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records(function + "public func main() => ()\n"));

    // The kinds of key of such a lookup (SPEC 15.6.5): a Borrow rooted in a local, a parameter or a temporary of the calling body, or in an
    // environment binding in a Consuming call, ends with the body and is not kept; what a binding holds is, where the handed callable's
    // own signature keeps the key (O-840 (A): `Fn.idOf` keeps none, so the rows through it keep nothing; `keyOf` keeps it), and so is
    // every key beside an Origin that the callee itself declares, which the call chooses, whoever calls.
    [Theory]
    [InlineData("func g(a: ref/(Row during s), k: Own) -> i32\n    let r = Fn.at(a, k@ref, Fn.idOwn)\n    let t = Fn.take(k@move)\n    return r@follow + t\n", "")] // a by-value parameter
    [InlineData("func g(a: ref/(Row during s), k: Own) -> i32\n    var p = k@ref\n    let r = Fn.at(a, p, Fn.idOwn)\n    let t = Fn.take(k@move)\n    return r@follow + t\n", "")] // through a var: a region that it outlives
    [InlineData("func g(a: ref/(Row during s), k: Own) -> i32\n    let r = Fn.at(a, k.id@ref, Fn.idOf)\n    let t = Fn.take(k@move)\n    return r@follow + t\n", "")] // a Field of it
    [InlineData("struct M\n    public let z: i32\n    public init(z: i32) => self.z = z\n    public func m(self: ref/Self, a: ref/(Row during s), k: Own) -> i32\n        let r = Fn.at(a, k@ref, Fn.idOwn)\n        let t = Fn.take(k@move)\n        return r@follow + t\n", "")] // a method's parameter
    [InlineData("group Fm\n    public func end(m: M) -> i32 => m.z\n    public func idM(x: ref/(Row during s) during d, k: ref/M) -> ref/i32 during d => x@follow.id@ref\nstruct M\n    public let z: i32\n    public init(z: i32) => self.z = z\n    public func m(self: Self, a: ref/(Row during s)) -> i32\n        let r = Fn.at(a, self@ref, Fm.idM)\n        let t = Fm.end(self@move)\n        return r@follow + t\n", "")] // a receiver by value
    [InlineData("struct C {s}\n    public let v: ref/i32 during s\n    public init(a: ref/(Row during s) during s, k: Own)\n        let r = Fn.at(a, k@ref, Fn.idOwn)\n        let t = Fn.take(k@move)\n        self.v = r\n", "")] // a constructor's parameter
    [InlineData("func g(a: ref/(Row during s)) -> i32\n    let f = func [a] (k: Own) -> i32\n        let r = Fn.at(a, k@ref, Fn.idOwn)\n        let t = Fn.take(k@move)\n        return r@follow + t\n    return f(Own.init(1))\n", "")] // a Closure's own parameter
    [InlineData("func g(a: ref/(Row during s), k: Own) -> i32\n    let f = func [a, k@move] () -> i32\n        let r = Fn.at(a, k@ref, Fn.idOwn)\n        let t = Fn.take(k@move)\n        return r@follow + t\n    return (f@move)()\n", "")] // an environment binding in a Consuming call
    [InlineData("func g(a: ref/(Row during s) during h, e: ref/i32 during h, m: i32) -> i32\n    var r: ref/i32 during h = e\n    for k in 0..m\n        r = at2s(a, k@ref, Fn.idOf)\n    return r@follow\nfunc at2s<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\n", "")] // a for item
    [InlineData("func g(a: ref/(Row during s), o: Option<Own>) -> i32\n    match o@move\n        .Some(let k)\n            let r = Fn.at(a, k@ref, Fn.idOwn)\n            let t = Fn.take(k@move)\n            return r@follow + t\n        .None => return 0\n", "")] // a match binding
    [InlineData("func g(a: ref/(Row during s)) -> i32\n    let r = Fn.at(a, Own.init(1)@ref, Fn.idOwn)\n    return r@follow\n", "")] // a temporary
    [InlineData("func g(a: ref/(Row during (p and q)), x: ref/i32 during p, y: ref/i32 during q) -> i32\n    var n: i32 = 1\n    let r = Fn.at(a, n@ref, Fn.idOf)\n    n = 2\n    return r@follow + n\n", "")] // beside a meet of fixed Origins
    [InlineData("func g(a: ref/(Row during s), y: uniq/i32 during w, c: bool) -> i32\n    var n: i32 = 1\n    let k = if c => y@follow@ref else => n@ref\n    let r = Fn.at(a, k, Fn.idOf)\n    y@follow = 5\n    return r@follow\n", "")] // a region below n, as the join above with the branches exchanged
    [InlineData("func at2<F, T, U, W>(t: ref/T during q, u: U, w: W, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U, W) -> ref/i32>\n    return f(t, u@move, w@move)\nfunc id2(x: ref/(Row during s) during d, p: ref/i32, k: ref/Own) -> ref/i32 during d => x@follow.id@ref\nfunc g(a: ref/(Row during s)) -> i32\n    let n: i32 = 1\n    let b = n@ref\n    let f = func [a, b] (k: Own) -> i32\n        let r = at2(a, b, k@ref, id2)\n        let t = Fn.take(k@move)\n        return r@follow + t\n    return f(Own.init(1))\n", "")] // an enclosing body's local is fixed in the Closure
    [InlineData("contract Id\n    func id(self: ref/Self) -> ref/i32\nfunc idT<T>(x: ref/T during d, k: ref/i32) -> ref/i32 during d\n    T is Id\n    return x.id()\nfunc rec<F, T, U>(t: ref/T during q, u: U, f: ref/F, d: i32) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    T is Id\n    U is Copy\n    if d == 0 => return f(t, u)\n    var n: i32 = 1\n    let r = rec(t, n@ref, idT<T>, 0)\n    n = 2\n    return r\n", "")] // a recursive lookup
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc lendOf(x: ref/i32 during s, k: ref/(Box during s) during b) -> ref/i32 during b => x\nfunc rec<F, T>(t: T, k: ref/(Box during z) during q, f: ref/F, d: i32) -> ref/i32 during q\n    origin j.p == z\n    F is Callable<(T, ref/Box{j}) -> ref/i32>\n    T is Copy\n    if d == 0 => return f(t, k)\n    var n: i32 = 1\n    let m: i32 = 3\n    let t2 = n@ref\n    var k2 = Box.init(t2)\n    k2 = Box.init(m@ref)\n    let r = rec(t2, k2@ref, lendOf, 0)\n    let x = r@follow\n    n = 2\n    return k@follow.v\n", "")] // the callee's own Origin, read before the write
    [InlineData("struct M\n    public let z: i32\n    public init(z: i32) => self.z = z\n    public func m(self: ref/Self, a: ref/(Row during s), y: uniq/i32) -> i32\n        let r = Fn.at(a, y@follow@ref, Fn.idOf)\n        y@follow = 5\n        return r@follow\n", "")] // what a method's parameter holds (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("group Kg\n    public func keyOf(x: ref/(Row during s) during d, k: ref/i32 during s) -> ref/i32 during d => k\nstruct M\n    public let z: i32\n    public init(z: i32) => self.z = z\n    public func m(self: ref/Self, a: ref/(Row during s), y: uniq/i32 during w) -> i32\n        origin w outlives s\n        let r = Fn.at(a, y@follow@ref, Kg.keyOf)\n        y@follow = 5\n        return r@follow\n", "ComparisonLoanConflict_Kd y@follow = 5")] // what a method's parameter holds, through a callable whose own signature keeps the key (keyOf): kept
    [InlineData("struct M\n    public var z: i32\n    public init(z: i32) => self.z = z\n    public func m(self: uniq/Self, a: ref/(Row during s)) -> i32\n        let r = Fn.at(a, self.z@ref, Fn.idOf)\n        self.z = 5\n        return r@follow\n", "")] // what self holds (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("func g(a: ref/(Row during s), y: uniq/i32) -> i32\n    let f = func [a] (k: uniq/i32) -> i32\n        let r = Fn.at(a, k@follow@ref, Fn.idOf)\n        k@follow = 5\n        return r@follow\n    return f(y@follow@uniq)\n", "")] // what a Closure's parameter holds (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("func g(a: ref/(Row during s), o: Option<uniq/i32 during w>) -> i32\n    match o@move\n        .Some(let y)\n            let r = Fn.at(a, y@follow@ref, Fn.idOf)\n            y@follow = 5\n            return r@follow\n        .None => return 0\n", "")] // what a match binding holds (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("func g(a: ref/(Row during (p and q)), x: ref/i32 during p, z: ref/i32 during q, y: uniq/i32) -> i32\n    let r = Fn.at(a, y@follow@ref, Fn.idOf)\n    y@follow = 5\n    return r@follow\n", "")] // beside a meet (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("func at2<F, T, U, W>(t: ref/T during q, u: U, w: W, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U, W) -> ref/i32>\n    return f(t, u@move, w@move)\nfunc id2(x: ref/(Row during s) during d, p: ref/i32, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc g(a: ref/(Row during s), y: uniq/i32, n: i32) -> i32\n    let r = at2(a, n@ref, y@follow@ref, id2)\n    y@follow = 5\n    return r@follow\n", "")] // beside a local key (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("func at2<F, T, U, W>(t: ref/T during q, u: U, w: W, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U, W) -> ref/i32>\n    return f(t, u@move, w@move)\nfunc id2(x: ref/(Row during s) during d, p: uniq/i32, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc g(a: ref/(Row during s), y: uniq/i32, p: raw/i32) -> i32\n    unsafe\n        let r = at2(a, p[0]@uniq, y@follow@ref, id2)\n        y@follow = 5\n        return r@follow\n", "")] // beside a raw Place's exclusive Borrow, whose bound excludes only static (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("func g(a: ref/(Row during s)) -> i32\n    let n: i32 = 1\n    var f = func [a, var n] () -> i32\n        let r = Fn.at(a, n@ref, Fn.idOf)\n        n = 2\n        return r@follow\n    return f()\n", "")] // an environment binding in an Exclusive call: ρ is fixed (O-840 (A): the handed Function Item's own instantiated signature keeps x, never the key)
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc lendOf(x: ref/i32 during s, k: ref/(Box during s) during b) -> ref/i32 during b => x\nfunc rec<F, T>(t: T, k: ref/(Box during z) during q, f: ref/F, d: i32) -> ref/i32 during q\n    origin j.p == z\n    F is Callable<(T, ref/Box{j}) -> ref/i32>\n    T is Copy\n    if d == 0 => return f(t, k)\n    return k@follow.v\nfunc g() -> i32\n    var n: i32 = 1\n    let m: i32 = 3\n    let t2 = n@ref\n    var k2 = Box.init(t2)\n    k2 = Box.init(m@ref)\n    let r = rec(t2, k2@ref, lendOf, 0)\n    n = 2\n    let x = r@follow\n    return x\n", "ComparisonLoanConflict_Kd n = 2")] // the callee's own Origin, which the call chooses
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc lendOf(x: ref/i32 during s, k: ref/(Box during s) during b) -> ref/i32 during b => x\nfunc rec<F, T>(t: T, k: ref/(Box during z) during q, f: ref/F, d: i32) -> ref/i32 during q\n    origin j.p == z\n    F is Callable<(T, ref/Box{j}) -> ref/i32>\n    T is Copy\n    if d == 0 => return f(t, k)\n    var n: i32 = 1\n    let m: i32 = 3\n    let t2 = n@ref\n    var k2 = Box.init(t2)\n    k2 = Box.init(m@ref)\n    let r = rec(t2, k2@ref, lendOf, 0)\n    n = 2\n    let x = r@follow\n    return k@follow.v\n", "ComparisonLoanConflict_Kd n = 2")] // the same where the callee calls itself
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc lendOf(x: ref/i32 during s, k: ref/(Box during s) during b) -> ref/i32 during b => x\nfunc rec<F, T>(t: T, k: ref/(Box during z) during q, f: ref/F, d: i32) -> ref/i32 during q\n    origin j.p == z\n    F is Callable<(T, ref/Box{j}) -> ref/i32>\n    T is Copy\n    if d == 0 => return f(t, k)\n    let c = func [] () -> i32\n        var n: i32 = 1\n        let m: i32 = 3\n        let t2 = n@ref\n        var k2 = Box.init(t2)\n        k2 = Box.init(m@ref)\n        let r = rec(t2, k2@ref, lendOf, 0)\n        n = 2\n        let x = r@follow\n        return x\n    let e = c()\n    return k@follow.v\n", "ComparisonLoanConflict_Kd n = 2")] // from a Closure in the callee
    public void ALookupKeepsItsKeyUnlessItEndsWithTheBody(string function, string expected)
        => Assert.Equal(expected, Records(LookupByKey + function + "public func main() => ()\n"));

    // A region of the calling body in what such a lookup holds (SPEC 15.3.6, 15.6.5): where the body's complete rows give it no finite
    // Origin, in no Semantics case, it stands with the fixed ones, and a key that ends with the body is not kept.
    [Theory]
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row = Row.init(1, p)\n    let r = Fn.at(row@ref, n@ref, Fn.idOf)\n    n = 2\n    return r@follow\n", "")] // a row of the body over a parameter's Borrow
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var rows: Array<Row> = []\n    rows.append(Row.init(1, p))\n    let r = Fn.at(rows[0]@ref, n@ref, Fn.idOf)\n    n = 2\n    return r@follow\n", "")] // the same in an Array
    [InlineData("struct Table<T>\n    let row: T\n    public init(row: T) => self.row = row@move\n    public func find<F, U>(self: ref/Self during q, u: U, f: ref/F) -> ref/i32 during q\n        F is Callable<(ref/T, U) -> ref/i32>\n        return f(self.row@ref, u@move)\nfunc g(p: ref/i32, m: i32) -> i32\n    let t = Table.init(Row.init(1, p))\n    var last: ref/i32 = p\n    var i = 0\n    while i < m\n        let k = i + 1\n        last = t.find(k@ref, Fn.idOf)\n        i += 1\n    return last@follow\n", "")] // a key that ends with each turn of a loop
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var rows: Array<Row> = []\n    rows.append(Row.init(1, p))\n    var more: Array<Row> = []\n    more.append(Row.init(2, n@ref))\n    var k: i32 = 3\n    let r = Fn.at(rows[0]@ref, k@ref, Fn.idOf)\n    k = 4\n    return r@follow + more[0].id\n", "")] // another local table holds n's Borrow
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row = Row.init(1, p)\n    let r = Fn.at(row@ref, Fn.at(row@ref, n@ref, Fn.idOf), Fn.idOf)\n    n = 2\n    return r@follow\n", "")] // a call as the key of another
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var rows: Array<Row> = []\n    rows.append(Row.init(1, p))\n    let f = func [rows@ref] () -> i32\n        var k: i32 = 1\n        let r = Fn.at(rows@follow[0]@ref, k@ref, Fn.idOf)\n        k = 2\n        return r@follow\n    n = 2\n    return f()\n", "")] // a Closure's own key, the rows the enclosing body's
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var rows: Array<Row> = []\n    rows.append(Row.init(1, p))\n    let q = n@ref\n    rows.append(Row.init(2, q))\n    let r = Fn.at(rows[0]@ref, n@ref, Fn.idOf)\n    let z = r@follow\n    n = 2\n    return z\n", "")] // the rows hold q
    [InlineData("func pick(x: ref/i32 during p, y: ref/i32 during p, c: bool) -> ref/i32 during p => if c => x else => y\nfunc g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row = Row.init(1, pick(n@ref, p, c))\n    let r = Fn.at(row@ref, n@ref, Fn.idOf)\n    let z = r@follow\n    n = 2\n    return z\n", "")] // through a call's region
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc keyO(x: ref/(Row during s) during d, k: Option<ref/i32 during s>) -> ref/i32 during d\n    match k\n        .Some(let v) => return v\n        .None => return x@follow.name\nfunc g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row: Row{h} = Row.init(1, p)\n    var b: Box{j} = Box.init(n@ref)\n        origin j.p == h.s\n    let f: (ref/(Row during h.s), Option<ref/i32 during h.s>) -> ref/i32 = keyO\n    let r = Fn.at(row@ref, Option.Some(b.v), f)\n    let z = r@follow\n    n = 2\n    return z\n", "")] // a Function value made earlier
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc keyOf(x: ref/(Row during s) during d, k: ref/i32 during s) -> ref/i32 during d => k\nfunc g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row: Row{h} = Row.init(1, p)\n    var m: Box{i} = Box.init(p)\n        origin i.p outlives h.s\n    var b: Box{j} = Box.init(n@ref)\n        origin j.p outlives i.p\n    let r = Fn.at(row@ref, b.v, keyOf)\n    let z = r@follow\n    n = 2\n    return z\n", "")] // through a third region
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var rows: Array<Row> = []\n    rows.append(Row.init(1, p))\n    let q = n@ref\n    rows.append(Row.init(2, q))\n    let r = Fn.at(rows[0]@ref, n@ref, Fn.idOf)\n    n = 2\n    let z = r@follow\n    return z\n", "ComparisonLoanConflict_Kd n = 2")] // the rows hold q, n's Borrow
    [InlineData("func pick(x: ref/i32 during p, y: ref/i32 during p, c: bool) -> ref/i32 during p => if c => x else => y\nfunc g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row = Row.init(1, pick(n@ref, p, c))\n    let r = Fn.at(row@ref, n@ref, Fn.idOf)\n    n = 2\n    let z = r@follow\n    return z\n", "ComparisonLoanConflict_Kd n = 2")] // through a call's region
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc keyO(x: ref/(Row during s) during d, k: Option<ref/i32 during s>) -> ref/i32 during d\n    match k\n        .Some(let v) => return v\n        .None => return x@follow.name\nfunc g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row: Row{h} = Row.init(1, p)\n    var b: Box{j} = Box.init(n@ref)\n        origin j.p == h.s\n    let f: (ref/(Row during h.s), Option<ref/i32 during h.s>) -> ref/i32 = keyO\n    let r = Fn.at(row@ref, Option.Some(b.v), f)\n    n = 2\n    let z = r@follow\n    return z\n", "ComparisonLoanConflict_Kd n = 2")] // a Function value made earlier, over the row's and the key's one Origin
    [InlineData("struct Box {p}\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\nfunc keyOf(x: ref/(Row during s) during d, k: ref/i32 during s) -> ref/i32 during d => k\nfunc g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var row: Row{h} = Row.init(1, p)\n    var m: Box{i} = Box.init(p)\n        origin i.p outlives h.s\n    var b: Box{j} = Box.init(n@ref)\n        origin j.p outlives i.p\n    let r = Fn.at(row@ref, b.v, keyOf)\n    n = 2\n    let z = r@follow\n    return z\n", "ComparisonLoanConflict_Kd n = 2")] // a clause relates the key to the row's region through a third one
    [InlineData("func g<s/T>(p: ref/i32, y: uniq/i32, marker: s/T) -> i32\n    s is owner or ref\n    var m: i32 = 1\n    var n: i32 = 1\n    var b = p\n    let c = func [b] (x: s/i32 during b) -> i32 => 0\n    let t = n@s\n    let e = c(t@move)\n    var row = Row.init(1, b)\n    let r = Fn.at(row@ref, m@ref, Fn.idOf)\n    m = 2\n    return r@follow + e\n", "")] // a finite bound in the ref case alone: not known; `idOf` keeps no key (O-840 (A))
    [InlineData("func g(p: ref/i32, c: bool) -> i32\n    var n: i32 = 1\n    var rows: Array<Row> = []\n    rows.append(Row.init(1, p))\n    rows.append(Row.init(2, n@ref))\n    let f = func [rows@ref] () -> i32\n        var k: i32 = 1\n        let r = Fn.at(rows@follow[0]@ref, k@ref, Fn.idOf)\n        k = 2\n        return r@follow\n    n = 2\n    return f()\n", "ComparisonLoanConflict_Kd n = 2")] // the rows of a Closure's enclosing body hold n's Borrow
    public void ALookupOverARegionOfItsBodyKeepsItsKeyWhereAFiniteOriginOutlivesIt(string function, string expected)
        => Assert.Equal(expected, Records(LookupByKey + function + "public func main() => ()\n"));

    // SPEC 15.6.4: what a callable that no one sees gives at an Origin that each call chooses goes on only to what each Origin above that one outlives.
    [Theory]
    [InlineData("func pick<F, T, K>(t: ref/T, key: ref/K during p, f: ref/F) -> ref/K during p\n    F is Callable<(ref/T, Option<K>) -> ref/i32>\n    K is Copy\n    let v = f(t, .Some(key@follow))\n    return key\nfunc g(f: ref/((ref/(ref/i32 during c), Option<ref/i32 during d>) -> ref/i32), y: uniq/i32 during c, k: ref/(ref/i32 during d)) -> i32\n    let x = y@follow@ref\n    let r = pick(x@ref, k, f)\n", "y@follow = 5", "r@follow@follow")] // r holds no value that f gives
    public void AnErasedCallableKeepsNothingInAResultThatIsNotItsOwn(string head, string write, string use)
        => this.AHandedFunctionItemKeepsWhatItsOwnSignatureKeeps(head, write, use);

    // SPEC 15.6.4, O-840 (A) (PLAN G2301): a handed Function Item keeps what a direct call of it by its own instantiated signature keeps.
    // `idOf` keeps a read through x, never the key k, whose Origin is a per-call one unrelated to d, so a write of the key after the call
    // meets no Loan of the result in either order (rows moved from ALendingErasedCallableKeepsEachFixedInput and
    // AnErasedCallableKeepsNothingInAResultThatIsNotItsOwn, which R4-M52's relation of every fixed input to the result refused; labels
    // `ret-hold/t2cd/labels/labels.tsv`).
    [Theory]
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: uniq/i32) -> i32\n    let r = at(a, y@follow@ref, idOf)\n", "y@follow = 5", "r@follow")] // a Reborrow: its region may equal s
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: uniq/i32) -> i32\n    let k = y@follow@ref\n    let r = at(a, k, idOf)\n", "y@follow = 5", "r@follow")] // through a let
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g(a: ref/(Row during s), y: uniq/i32) -> i32\n    var k = y@follow@ref\n    let r = at(a, k, idOf)\n", "y@follow = 5", "r@follow")] // through a var, whose region has no local above it
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc same(x: ref/i32 during p) -> ref/i32 during p => x\nfunc g(a: ref/(Row during s), y: uniq/i32) -> i32\n    var k = same(y@follow@ref)\n    let r = at(a, k, idOf)\n", "y@follow = 5", "r@follow")] // through a call and a var
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g<s/T>(a: ref/(Row during z), y: uniq/i32, marker: s/T) -> i32\n    s is owner or ref\n    var n: i32 = 1\n    var r = y@follow@ref\n    let c = func [r] (p: s/i32 during r) -> i32 => 0\n    let t = n@s\n    let e = c(t@move)\n    let q = at(a, r, idOf)\n", "y@follow = 5", "q@follow + e")] // a region below n in the ref case alone, where s is owner or ref
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc at<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\nfunc g() -> i32\n    var n: i32 = 1\n    var m: i32 = 3\n    let row = Row.init(1, m@ref)\n    let r = at(row@ref, n@ref, idOf)\n", "n = 2", "r@follow + n")] // the row is a local over m, the key is n's
    [InlineData("struct Row {s}\n    public let id: i32\n    public let name: ref/i32 during s\n    public init(id: i32, name: ref/i32 during s)\n        self.id = id\n        self.name = name\nfunc idOf(x: ref/(Row during s) during d, k: ref/i32) -> ref/i32 during d => x@follow.id@ref\nfunc find<F, U>(a: ref/(Row during s) during q, u: U, f: ref/F) -> ref/i32 during q\n    origin j.s == s\n    F is Callable<(ref/Row{j}, U) -> ref/i32>\n    return f(a, u@move)\nfunc g(a: ref/(Row during s)) -> i32\n    var n: i32 = 1\n    let r = find(a, n@ref, idOf)\n", "n = 2", "r@follow + n")] // the helper's own Origin in its bound
    public void AHandedFunctionItemKeepsWhatItsOwnSignatureKeeps(string head, string write, string use)
    {
        Assert.Equal(string.Empty, Records($"{head}    {write}\n    return {use}\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}    let z = {use}\n    {write}\n    return z\npublic func main() => ()\n"));
    }

    // The scaling row of DECISIONS R4-M245's review (Revision 3, C4), kept after S2 h3: N calls, each with a by-value Tuple input of K
    // two-layer raw elements (each addressing a local holder) and a result with a raw Field. W reads each input once per own layer of its
    // key (clause (1)), so the work in N at K = 8 and in K at N = 8 stays within the class's bound.
    [Fact]
    public void AResultAndInputLayersWorkStaysLinearInCallsAndLayers()
    {
        const string Shape = "struct BoxK\n    public var p: raw/(raw/u8)\n    public init(p: raw/(raw/u8))\n        self.p = p\n" +
            "func mkK(slot: («K:raw/(raw/u8), »i32), value: raw/u8) -> BoxK => BoxK.init(p: null)\n" +
            "func shape(v: raw/u8)\n«K:    var c{0}: raw/u8 = null\n»    let t = («K:c{0}@raw, »0)\n«N:    mkK(t, v)\n»";
        long[] inN = [.. new[] { 8, 16, 32 }.Select(n => Measured(Prelude + Expand(Shape, n, 8)).Work)];
        long[] inK = [.. new[] { 8, 16, 32 }.Select(k => Measured(Prelude + Expand(Shape, 8, k)).Work)];
        output.WriteLine($"N 8, 16, 32 at K 8: work {string.Join(", ", inN)}; K 8, 16, 32 at N 8: work {string.Join(", ", inK)}");
        Assert.True(Grows(inN, 5), $"work in N {string.Join(", ", inN)}");
        Assert.True(Grows(inK, 5), $"work in K {string.Join(", ", inK)}");
    }
}
