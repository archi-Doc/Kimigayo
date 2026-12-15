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
