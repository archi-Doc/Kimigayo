// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A caller's abstract Types stand for every binding its premises admit (SPEC 15.6.4, 8.7.5; the owner's O-968 Q1 (a) and O-981 (1);
/// PLAN G2615): the code behind a call may be written for K = i32 (an explicit specialization, an override, a callable that either makes), so a
/// `ref/K` keeps a `ref/i32` of its Origin, whatever callee gives it. Each row is labelled from SPEC before any run and read in both orders: the
/// write before the last use is the error, after it none.</summary>
public sealed partial class RetentionTest
{
    private const string PickT = "func pick<T> {origin q} (x: ref{q}/i32, y: ref{q}/T) -> ref{q}/T => y\n";

    private const string ForK = "func g<K is Owned>(values: uniq/Array<i32>, k: K)\n";

    private const string OfValues = "(values@follow[0]@ref, k@ref)\n";

    // Base's pick gives o, D's override at T = i32 gives e.
    private const string OverriddenPick = "open struct Base<T>\n    public init() => ()\n    public virtual func pick {origin q} (self: objref/Self, e: ref{q}/i32, o: ref{q}/T) -> ref{q}/T => o\n" +
        "struct D : Base<i32>\n    public init() : base() => ()\n    override func pick(self: objref/Self, e: ref{q}/i32, o: ref{q}/i32) -> ref{q}/i32 => e\n";

    // The same over a cell, T being an `Option<ref{static}/i32>`: an Owned Type that states an Origin.
    private const string OverriddenCell = "open struct Base<T>\n    public init() => ()\n    public virtual func pick {origin q, origin b} (self: objref/Self, e: ref{q}/Option<ref{b}/i32>, o: ref{q}/T) -> ref{q}/T\n" +
        "        b outlives static\n        return o\nstruct D : Base<Option<ref{static}/i32>>\n    public init() : base() => ()\n" +
        "    override func pick(self: objref/Self, e: ref{q}/Option<ref{b}/i32>, o: ref{q}/Option<ref{static}/i32>) -> ref{q}/Option<ref{static}/i32>\n" +
        "        b outlives static\n        return e\nfunc mid<W> {origin q, origin b} (h: objref/Base<W>, e: ref{q}/Option<ref{b}/i32>, o: ref{q}/W) -> ref{q}/W\n    b outlives static\n    return h.pick(e, o)\n";

    private const string ReadEntries = CallOriginRelationTest.WaitsCaseUse + CallOriginRelationTest.WaitsCapture;

    // Where the borrow stands: the result, as itself or a part; a storage the call writes.
    [Theory]
    [InlineData(PickT + ForK + "    let r = pick" + OfValues)]
    [InlineData("func pick<T> {origin q} (x: uniq{q}/i32, y: uniq{q}/T) -> uniq{q}/T => y\n" + ForK + "    var n = k@move\n    let r = pick(values@follow[0]@uniq, n@uniq)\n")]
    [InlineData("func pick<T> {origin q} (x: ref{q}/i32, y: ref{q}/T) -> Option<ref{q}/T> => .Some(y)\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("func pick<T> {origin q} (x: ref{q}/i32, y: ref{q}/T) -> (ref{q}/T, i32) => (y, 1)\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("func pick<T> {origin q} (x: ref{q}/i32, y: ref{q}/T) -> Array<ref{q}/T> => [y]\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("struct View<T> {origin s}\n    public let v: ref{s}/T\n    public init(v: ref{s}/T) => self.v = v\nfunc pick<T> {origin q} (x: ref{q}/i32, y: ref{q}/T) -> View<T>{q} => View.init(y)\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("func put<T> {origin a} (s: uniq/ref{a}/T, x: ref{a}/i32) => ()\n" + ForK + "    var r = k@ref\n    put(r@uniq, values@follow[0]@ref)\n")]
    [InlineData("func put<T> {origin a} (s: uniq/Option<ref{a}/T>, x: ref{a}/i32) => ()\n" + ForK + "    var r: Option<ref/K> = .Some(k@ref)\n    put(r@uniq, values@follow[0]@ref)\n")]
    [InlineData("struct Slot<T> {origin a}\n    public var v: ref{a}/T\n    public init(v: ref{a}/T) => self.v = v\n    public func put(self: uniq/Self, x: ref{a}/i32) => ()\n" + ForK + "    var r = Slot.init(k@ref)\n    r.put(values@follow[0]@ref)\n")]
    public void AnAbstractReferentKeepsWhatABindingMakesIt(string program) => InBothOrders(program);

    // How the argument is passed: an array, a struct, an rc payload that holds an i32, by value in an Option or a Slice.
    [Theory]
    [InlineData("func pick<T> {origin q} (x: ref{q}/Array<i32>, y: ref{q}/T) -> ref{q}/T => y\n" + ForK + "    let r = pick(values@follow@ref, k@ref)\n")]
    [InlineData("struct Two\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc pick<T> {origin q} (x: ref{q}/Two, y: ref{q}/T) -> ref{q}/T => y\nfunc g<K is Owned>(values: uniq/Two, k: K)\n    let r = pick(values@follow@ref, k@ref)\n", "values@follow = Two.init(2)")]
    [InlineData("func pick<T> {origin q} (x: ref{q}/(rc/string), y: ref{q}/T) -> ref{q}/T => y\nfunc g<K is Owned>(values: uniq/(rc/string), k: K)\n    let r = pick(values@follow@ref, k@ref)\n", "values@follow = \"b\"@rc")]
    [InlineData("func pick<T> {origin q} (x: Option<ref{q}/i32>, y: ref{q}/T) -> ref{q}/T => y\n" + ForK + "    let r = pick(.Some(values@follow[0]@ref), k@ref)\n")]
    [InlineData("func pick<T> {origin q} (x: Slice<i32>{q}, y: ref{q}/T) -> ref{q}/T => y\n" + ForK + "    let r = pick(values@follow.slice(0..1), k@ref)\n")]
    public void AnAbstractReferentKeepsAPartOfAnArgument(string program, string write = "values@follow = [1]") => InBothOrders(program, write);

    // What the callee is: a Closure, a local function, a Function Item, two functions deep, a requirement on a known Self, a constructor, a
    // method whose receiver is kept; its abstract Type an enclosing Type's, a length, a projection.
    [Theory]
    [InlineData(ForK + "    let c = func (x: ref/i32, y: ref/K) -> ref{x and y}/K => y\n    let r = c" + OfValues)]
    [InlineData(ForK + "    func pk {origin q} (x: ref{q}/i32, y: ref{q}/K) -> ref{q}/K => y\n    let r = pk" + OfValues)]
    [InlineData(PickT + ForK + "    let f = pick<K>\n    let r = f" + OfValues)]
    [InlineData(PickT + "func keyOf<K> {origin q} (values: ref{q}/Array<i32>, k: ref{q}/K) -> ref{q}/K => pick(values@follow[0]@ref, k)\n" + ForK + "    let r = keyOf(values@follow@ref, k@ref)\n")]
    [InlineData("contract Picks\n    func pick<T> {origin q} (self: ref/Self, x: ref{q}/i32, y: ref{q}/T) -> ref{q}/T\nstruct P1\n    Self is Picks\n    public init() => ()\n    public " +
        "func pick<T> {origin q} (self: ref/Self, x: ref{q}/i32, y: ref{q}/T) -> ref{q}/T => y\n" + ForK + "    let p = P1.init()\n    let r = p.pick" + OfValues)]
    [InlineData("struct View<T> {origin s}\n    public let v: ref{s}/T\n    public init(x: ref{s}/i32, v: ref{s}/T) => self.v = v\n" + ForK + "    let r = View.init" + OfValues)]
    [InlineData("struct Reg\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func pick<T>(self: ref/Self, y: ref{self}/T) -> ref{self}/T => y\nfunc g<K is Owned>(values: uniq/Reg, k: K)\n    let r = values@follow.pick(k@ref)\n", "values@follow = Reg.init(2)")]
    [InlineData("group P\n    public func pick<T> {origin q} (x: ref{q}/i32, y: ref{q}/T) -> ref{q}/T => y\nstruct W<K is Owned>\n    public var k: K\n    public init(k: K) => self.k = k@move\n    public func g(self: ref/Self, values: uniq/Array<i32>)\n        func see<T>(t: ref/T) => ()\n        let r = P.pick(values@follow[0]@ref, self.k@ref)\n", "values@follow = [1]", "        ")]
    [InlineData("func pick<length N> {origin q} (x: ref{q}/[2 of i32], y: ref{q}/[N of i32]) -> ref{q}/[N of i32] => y\nfunc g<length M>(values: uniq/Array<[2 of i32]>, k: [M of i32])\n    let r = pick" + OfValues, "values@follow = [[3, 3]]")]
    [InlineData("contract Shape\n    associate Item\n    func item(self: ref/Self) -> ref{self}/Self.Item\nfunc pick<S is Shape> {origin q} (s: ref/S, x: ref{q}/i32, y: ref{q}/S.Item) -> ref{q}/S.Item\n    return y\n" +
        "func g<K is Shape and Owned>(values: uniq/Array<i32>, k: K)\n    let r = pick(k@ref, values@follow[0]@ref, k.item())\n")]
    public void EveryCalleesContractIsReadForEveryBinding(string program, string write = "values@follow = [1]", string indent = "    ") => InBothOrders(program, write, indent);

    // The code that a forwarder hides gives e at K = i32, natively freed storage on 5c6d58142: an override, read as the result or through a
    // written storage, a Function value and an object that a specialization makes; and an override whose K is Owned and states an Origin that is
    // `static` as written, by a premise or as a local's element.
    [Theory]
    [InlineData(OverriddenPick + "func mid<W> {origin q} (h: objref/Base<W>, e: ref{q}/i32, o: ref{q}/W) -> ref{q}/W => h.pick(e, o)\nfunc g<K>(h: objref/Base<K>, values: uniq/Array<i32>, o: ref/K)\n    let r = mid(h, values@follow[0]@ref, o)\n")]
    [InlineData(OverriddenPick + "func mid<W> {origin q} (h: objref/Base<W>, s: uniq/ref{q}/W, e: ref{q}/i32, o: ref{q}/W) => s@follow = h.pick(e, o)\nfunc g<K>(h: objref/Base<K>, values: uniq/Array<i32>, o: ref/K)\n    var r = o\n    mid(h, r@uniq, values@follow[0]@ref, o)\n")]
    [InlineData("func keep<W> {origin a} (y: ref{a}/i32, w: ref{a}/W) -> ref{a}/W => w\nfunc first {origin a} (y: ref{a}/i32, w: ref{a}/i32) -> ref{a}/i32 => y\n" +
        "func mk<T is Owned>(o: ref/T) -> (ref{o}/i32, ref{o}/T) -> ref{o}/T\n    return keep<T>\nspecialize func mk<i32>(o: ref/i32) -> (ref{o}/i32, ref{o}/i32) -> ref{o}/i32 => first\n" +
        "func mid<T is Owned> {origin q} (e: ref{q}/i32, o: ref{q}/T) -> ref{q}/T\n    let f = mk(o)\n    return f(e, o)\nfunc g<K is Owned>(values: uniq/Array<i32>, o: ref/K)\n    let r = mid(values@follow[0]@ref, o)\n")]
    [InlineData(OverriddenPick + "func mk<T>(o: ref/T) -> obj/Base<T> => Base<T>.init()@obj\nspecialize func mk<i32>(o: ref/i32) -> obj/Base<i32>\n    let h = D.init()@obj\n    return h@move@obj/Base<i32>\n" +
        "func mid<T> {origin q} (e: ref{q}/i32, o: ref{q}/T) -> ref{q}/T\n    let h = mk(o)\n    return h.pick(e, o)\nfunc g<K>(values: uniq/Array<i32>, o: ref/K)\n    let r = mid(values@follow[0]@ref, o)\n")]
    [InlineData(OverriddenCell + "func g<K is Owned>(h: objref/Base<K>, values: uniq/Array<Option<ref{static}/i32>>, o: ref/K)\n    let r = mid(h, values@follow[0]@ref, o)\n", "values@follow = []")]
    [InlineData(OverriddenCell + "func g<K is Owned> {origin v} (h: objref/Base<K>, values: uniq/Array<Option<ref{v}/i32>>, o: ref/K)\n    v outlives static\n    let r = mid(h, values@follow[0]@ref, o)\n", "values@follow = []")]
    [InlineData(OverriddenCell + "func g<K is Owned>(h: objref/Base<K>, values: uniq/Array<Option<ref{static}/i32>>, o: ref/K)\n    let c = values@follow[1]\n    var d = [c, c]\n    let r = mid(h, d[0]@ref, o)\n", "d = []")]
    public void ACallerSeesWhatAForwarderHides(string program, string write = "values@follow = [1]") => InBothOrders(program, write);

    // Which bindings a premise admits, beside a borrow of X: every Type under an open Contract; under a closed one its conforming Types alone (SPEC
    // 8.7.5), at any depth, also where the callable's implementation is unseen (the owner's O-913 (a)); a pair layer's admitted cases (8.1.1; a Function Type cannot
    // state that the pair's Origin outlives its result's, so by name alone).
    // Rule R (SPEC 15.6.4; DECISIONS Q34) asks no binding: pick gives x and its result one Origin, so every row keeps the borrow.
    [Theory]
    [InlineData("J is Owned, K is Owned and Copy", "", "i32", "K")]
    [InlineData("J is Owned, K is Owned and Equatable", "", "i32", "K")]
    [InlineData("J is Owned, K is Owned and PrimitiveInteger", "", "i32", "K")]
    [InlineData("J is Owned, K is Owned and PositionRange", "", "i32", "K")]
    [InlineData("J is Owned, K is Owned and PositionRange", "", "Option<i32>", "Option<K>")]
    [InlineData("J is Owned, K is Owned and PositionRange", "", "Range<i32, i32>", "K")]
    [InlineData("J is Owned, K is Owned and PositionRange", "", "string", "K")]
    [InlineData("J is Owned, K is Owned and (PositionRange or Copy)", "", "i32", "K")]
    [InlineData("J is Owned and PrimitiveInteger, K is Owned and Position", "", "J", "K")]
    [InlineData("J is Owned, K is Owned", "    s is ref or owner\n", "i32", "s/K")]
    [InlineData("J is Owned, K is Owned", "    s is ref\n", "i32", "s/K")]
    [InlineData("J is Owned, K is Owned", "    s is ref or owner\n", "i32", "s/Array<i32>")]
    [InlineData("J is Owned, K is Owned", "    s is ref or owner\n", "Array<i32>", "s/Array<i32>")]
    [InlineData("J is Owned, K is Owned", "    s is ref or owner\n", "Option<i32>", "Option<s/Array<i32>>")]
    public void APremiseAdmitsItsBindings(string slots, string layer, string kept, string held)
    {
        var named = (string.Empty, "pick(values@follow[0]@ref, k)");
        var unseen = ($"locate: (ref/{kept}) -> ref/{held}, ", "locate(values@follow[0]@ref)");
        foreach (var (callee, call) in layer.Length != 0 ? [named] : new[] { named, unseen })
        {
            var program = $"func pick<T, X> {{origin q}} (x: ref{{q}}/X, y: ref{{q}}/T) -> ref{{q}}/T => y\nfunc g<{slots}, s/S>({callee}values: uniq/Array<{kept}>, k: ref/{held})\n" +
                $"    S is Owned\n{layer}    let r = {call}\n";
            InBothOrders(program, "values@follow = []");
        }
    }

    // A closed Contract that the calling member or its conformance block states of its Type's parameter excludes the binding there too (SPEC 8.3, 8.7.5).
    // Rule R (SPEC 15.6.4; DECISIONS Q34): pick's x and its result stand at one Origin, whatever K is, so the borrow is kept.
    [Theory]
    [InlineData("    public func g(self: ref/Self, values: uniq/Array<i32>)\n        K is PositionRange\n", "        ")]
    [InlineData("    Self is Gs when K is PositionRange\n        public func g(self: ref/Self, values: uniq/Array<i32>)\n", "            ")]
    public void APremiseOfTheCallingMemberIsRead(string member, string indent)
        => Assert.Equal("ComparisonLoanConflict_Kd values@follow = [1]", MirBorrowsTest.Records("group P\n    public func pick<T> {origin q} (x: ref{q}/i32, y: ref{q}/T) -> ref{q}/T => y\n    public func see<T>(t: ref/T) => ()\n" +
            "contract Gs\n    func g(self: ref/Self, values: uniq/Array<i32>)\nstruct W<K>\n    public var k: K\n    public init(k: K) => self.k = k@move\n" +
            $"{member}{indent}let r = P.pick(values@follow[0]@ref, self.k@ref)\n{indent}values@follow = [1]\n{indent}P.see(r)\npublic func main() => ()\n"));

    // SPEC 5.2.2, 15.6.4 (the owner's O-972 (A1)): a `ref/u8` may view the bytes of any storage, and a `u8` conforms to Position and PrimitiveInteger,
    // so what an unseen implementation gives as a `ref/K` or a `Slice<K>` may be one formed in a bool (0 for 1 at run time, without it). No
    // PositionRange is a byte, but rule R (SPEC 15.6.4; DECISIONS Q34) does not ask: a stands at first's Origin.
    [Theory]
    [InlineData("PrimitiveInteger", "ref{r and c}/K", "bool", "false")]
    [InlineData("Position", "ref{r and c}/K", "bool", "false")]
    [InlineData("PrimitiveInteger", "Option<ref{r and c}/K>", "Option<bool>", ".None")]
    [InlineData("PrimitiveInteger", "Slice<K>{r and c}", "bool", "false")]
    [InlineData("PositionRange", "ref{r and c}/K", "bool", "false")]
    public void AnUnseenImplementationMayGiveAViewOfBytes(string contract, string result, string storage, string value)
    {
        string Of(string order) => MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\n" +
            $"func keep<K is {contract}>(row: ref/i64, at: (r: ref/i64, c: ref/{storage}) -> {result})\n    var first: {storage} = {value}\n    let a = at(row, first@ref)\n{order}public func main() => ()\n");
        Assert.Equal(($"ComparisonLoanConflict_Kd first = {value}", string.Empty), (Of($"    first = {value}\n    see(a@ref)\n"), Of($"    see(a@ref)\n    first = {value}\n")));
    }

    // The ways out: an argument of its own Origin, written or elided, is not kept.
    [Theory]
    [InlineData("func pick<T>(x: ref/i32, y: ref/T) -> ref{y}/T => y\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("struct Table<V>\n    public let v: V\n    public init(v: V) => self.v = v@move\n    public func get(self: ref/Self, x: ref/i32) -> ref{self}/V => self.v@ref\nfunc g<K>(values: uniq/Array<i32>, t: ref/Table<K>)\n    let r = t.get(values@follow[0]@ref)\n")]
    public void AnArgumentOfAnotherOriginIsNotKept(string program) => Assert.Equal(string.Empty, Ordered(program, "values@follow = [1]", "see(r)", "    "));

    // SPEC 15.6.4 (PLAN G2641, class 1, native): a value that a call stores in a slot carries its whole Type, past a shared layer too, as a result
    // does: the body may store a borrow of a place of its own making that holds x. One contract, one verdict: each Type as a written slot and as a
    // result, with the write of x's place before the last use and after it.
    [Theory]
    [InlineData("ref{x}/ref{x}/i32")]
    [InlineData("ref{x}/Slice<i32>{x}")]
    [InlineData("Slice<Slice<i32>{x}>{x}")]
    [InlineData("Option<ref{x}/Tok{x}>")]
    public void ASlotKeepsWhatAResultOfItsTypeKeeps(string type)
    {
        string Of(string call, string order) => MirBorrowsTest.Records("struct Tok {origin t}\n    public let n: ref{t}/i32\n    public init(n: ref{t}/i32) => self.n = n\nfunc see<T>(t: ref/T) => ()\n" +
            $"func get(x: ref/i32) -> {type} => $abort(\"x\")\nfunc put(slot: uniq/{type}, x: ref/i32) => ()\npublic func main()\n    let z: i32 = 0\n    var y: i32 = 1\n    var s = {call}\n{order}");
        foreach (var call in (string[])["get(y@ref)", "get(z@ref)\n    put(s@uniq, y@ref)"])
        {
            Assert.Equal(("ComparisonLoanConflict_Kd y = 2", string.Empty), (Of(call, "    y = 2\n    see(s@ref)\n"), Of(call, "    see(s@ref)\n    y = 2\n")));
        }
    }

    // SPEC 15.6.4's `lentPlace` at an open K (PLAN G2641): a handed callable that lends a slot leaves the slot usable, whatever an abstract part
    // behind the slot's shared layer may hold.
    [Theory]
    [InlineData("func slot<T> {origin q} (s: uniq/ref{q}/T) -> uniq{s}/ref{q}/T => s@move\n", "ref/K", "a", "s")]
    [InlineData("struct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc slot<T> {origin q} (s: uniq/Cell<ref{q}/T>) -> uniq{s}/ref{q}/T => s@follow.v@uniq\n", "Cell<ref/K>", "Cell<ref/K>.init(a)", "s.v")]
    public void AHandedLenderLeavesAnOpenSlotUsable(string slot, string type, string value, string read)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records($"{slot}func writeAt<T, S> {{origin a, origin u}} (at: (uniq{{u}}/S) -> uniq{{u}}/ref{{a}}/T, v: ref{{a}}/T, s: uniq{{u}}/S)\n    a outlives u\n    let p = at(s@move)\n    p@follow = v\n" +
            $"func run<K is Owned>(a: ref/K, b: ref/K, show: (ref/K) -> ())\n    var s: {type} = {value}\n    writeAt(slot<K>, b, s@uniq)\n    show({read})\npublic func main() => ()\n"));

    // SPEC 15.6.4 (PLAN G2641, class 1, native): what the output's own value gives past a shared layer of its slot: a borrow of the slot at the
    // slot's own Origin, and a part x beside the borrow that lends the slot, one verdict with the slot that holds it by value.
    [Theory]
    [InlineData("ref{a}/Nd{a}", "d@ref")]
    [InlineData("Nd{a}", "d@move")]
    public void ASlotKeepsItsOwnBorrowPastASharedLayer(string type, string value)
        => Assert.Contains("ComparisonLoanConflict_Kd c.n = 2", MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\nstruct Nd {origin b}\n    public let r: ref{b}/i32\n    public init(r: ref{b}/i32) => self.r = r\n" +
            $"struct Cn {{origin a}}\n    public var s: {type}\n    public var n: i32\n    public init(s: {type})\n        self.s = s@move\n        self.n = 1\nfunc own {{origin a}} (c: uniq{{a}}/Cn{{a}}) => ()\n" +
            $"public func main()\n    let w: i32 = 0\n    let d = Nd.init(w@ref)\n    var c = Cn.init({value})\n    own(c@uniq)\n    c.n = 2\n    see(c@ref)\n"));

    [Theory]
    [InlineData("ref{a}/ref{a}/i32", "z@ref")]
    [InlineData("ref{a}/i32", "z")]
    public void ASlotKeepsAPartBesideTheBorrowThatLendsIt(string type, string value)
        => Assert.Contains("ComparisonLoanConflict_Kd y = 2", MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\nfunc consume<T>(value: T) => ()\n" +
            $"struct Dr {{origin a, origin u}}\n    public let out: uniq{{u}}/{type}\n    public var x: ref{{a}}/i32\n    public init(out: uniq{{u}}/{type}, x: ref{{a}}/i32)\n        self.out = out@move\n        self.x = x\n    drop\n        ()\n" +
            $"public func main()\n    let w: i32 = 0\n    let z = w@ref\n    var y: i32 = 1\n    var s = {value}\n    var d = Dr.init(s@uniq, w@ref)\n    d.x = y@ref\n    consume(d@move)\n    y = 2\n    see(s@ref)\n"));

    // SPEC 15.6.4 (PLAN G2641, class 1, native): a requirement's and a Function value's record too keep what an input holds by value beside the
    // borrow of the slot it writes, shared or exclusive, whatever holds the two; a part that fits nothing in the slot leaves it usable.
    [Theory]
    [InlineData("(uniq/{0}, {1})", "", "(s@uniq, {0})")]
    [InlineData("Option<(uniq/{0}, {1})>", "", ".Some((s@uniq, {0}))")]
    [InlineData("Dr", "    var h = Dr.init(s@uniq, {1})\n    h.x = {0}\n", "h@move")]
    public void AnErasedCalleeKeepsWhatLiesBesideTheSlot(string type, string before, string argument)
    {
        const string Slot = "ref{a}/ref{a}/i32";
        string Of(string x, string value, string first) => MirBorrowsTest.Records($"func see<T>(t: ref/T) => ()\nstruct Dr {{origin a, origin u}}\n    public let out: uniq{{u}}/{Slot}\n    public var x: {x}\n" +
            $"    public init(out: uniq{{u}}/{Slot}, x: {x})\n        self.out = out@move\n        self.x = x@move\ncontract Sink\n    func take{(type == "Dr" ? string.Empty : " {origin a} ")}(self: ref/Self, d: {string.Format(type, Slot, x)})\n" +
            $"func use<K is Sink>(k: ref/K)\n    let w: i32 = 0\n    let z = w@ref\n    var o: i32 = 0\n    var y: i32 = 1\n    var s = z@ref\n{string.Format(before, value, first)}    k@follow.take({string.Format(argument, value)})\n    y = 2\n    see(s@ref)\npublic func main() => ()\n");
        Assert.Contains("ComparisonLoanConflict_Kd y = 2", Of("ref{a}/i32", "y@ref", "w@ref"));
        Assert.Contains("ComparisonLoanConflict_Kd y = 2", Of("uniq{a}/i32", "y@uniq", "o@uniq"));
        Assert.Equal(string.Empty, Of("isize", "0", "1"));
    }

    [Fact]
    public void AFunctionValueKeepsWhatLiesBesideTheSlot()
    {
        const string Slot = "ref{a}/ref{a}/i32";
        string Of(string x, string value) => MirBorrowsTest.Records($"func see<T>(t: ref/T) => ()\nfunc use {{origin u, origin a}} (f: ((uniq{{u}}/{Slot}, {x})) -> (), s: uniq{{u}}/ref{{a}}/ref{{a}}/i32, y: uniq{{a}}/i32)\n" +
            $"    f((s@follow@uniq, {value}))\n    y@follow = 2\n    see(s@follow@ref)\npublic func main() => ()\n");
        Assert.Contains("ComparisonLoanConflict_Kd y@follow = 2", Of("ref{a}/i32", "y@follow@ref"));
        Assert.Equal("ComparisonLoanConflict_Kd s@follow@ref", Of("isize", "0")); // Rule R (SPEC 15.6.4; DECISIONS Q34): f's own u leads to a, which s, a parameter, holds.
    }

    // Two slots of one Type in one value (PLAN G2641, class 1, native): the first may keep a borrow of the second's Place.
    [Fact]
    public void AnErasedCalleeKeepsASecondSlotOfTheSameType()
        => Assert.Contains("ComparisonLoanConflict_Kd d.n = 2", MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\nstruct Nd {origin b}\n    public let r: ref{b}/i32\n    public init(r: ref{b}/i32) => self.r = r\n" +
            "struct Cn {origin a}\n    public var s: ref{a}/Nd{a}\n    public var n: i32\n    public init(s: ref{a}/Nd{a})\n        self.s = s\n        self.n = 1\n" +
            "contract Sink\n    func take {origin a} (self: ref/Self, d: (uniq{a}/Cn{a}, uniq{a}/Cn{a}))\n" +
            "func use<K is Sink>(k: ref/K)\n    let w: i32 = 0\n    let e = Nd.init(w@ref)\n    var c = Cn.init(e@ref)\n    var d = Cn.init(e@ref)\n    k@follow.take((c@uniq, d@uniq))\n    d.n = 2\n    see(c@ref)\npublic func main() => ()\n"));

    // SPEC 15.6.4 (PLAN G2692, class 1, native): an erased callee gives what it writes with all that the written value carries, so what stands
    // behind a shared layer of the slot keeps the slot's own borrow (at one Origin) and another argument's, also where a body hands it on.
    [Theory]
    [InlineData("func use {origin a} (f: (uniq{a}/Cn{a}) -> (), c: uniq{a}/Cn{a})\n    f(c@follow@uniq)\n    let t = c@follow.s\n", "c@follow.n = 2")]
    [InlineData("func use {origin c, origin a, origin b} (f: (uniq{c}/ref{a}/Nd{b}, ref{c}/i32) -> (), s: uniq{c}/ref{a}/Nd{b}, x: uniq{c}/i32)\n    f(s@follow@uniq, x@follow@ref)\n    let t = s@follow\n", "x@follow = 2")]
    [InlineData(
        "func app {origin c, origin a, origin b} (f: (uniq{c}/ref{a}/Nd{b}, ref{c}/i32) -> (), s: uniq{c}/ref{a}/Nd{b}, x: ref{c}/i32) => f(s@move, x)\n" +
            "func use {origin c, origin a, origin b} (f: (uniq{c}/ref{a}/Nd{b}, ref{c}/i32) -> (), s: uniq{c}/ref{a}/Nd{b}, x: uniq{c}/i32)\n    app(f@move, s@follow@uniq, x@follow@ref)\n    let t = s@follow\n",
        "x@follow = 2")]
    public void AnErasedCalleeGivesWhatItsWrittenValueCarries(string use, string write)
    {
        const string Holders = "struct Nd {origin b}\n    public let r: ref{b}/i32\n    public init(r: ref{b}/i32) => self.r = r\n" +
            "struct Cn {origin a}\n    public var s: ref{a}/Nd{a}\n    public var n: i32\n    public init(s: ref{a}/Nd{a})\n        self.s = s\n        self.n = 1\n";
        Assert.Contains($"ComparisonLoanConflict_Kd {write}", Ordered(Holders + use, write, "see(t)", "    "));
    }

    // SPEC 15.6.4, 15.6.5 (PLAN G2692): no implementation makes a borrow of the calling body outlive an Origin fixed around it, so a handed `at`
    // leaves the slot of an open K usable.
    [Fact]
    public void ARetentionEntersNoFiniteOriginFromAFixedOne()
        => Assert.Equal(string.Empty, MirBorrowsTest.Records("func slotT<T>(s: uniq/T) -> uniq{s}/T => s@move\nfunc writeAt<T> {origin u} (at: (uniq{u}/T) -> uniq{u}/T, v: T, s: uniq{u}/T)\n" +
            "    let p = at(s@move)\n    p@follow = v@move\nfunc run<K is Owned>(a: K, b: K, show: (ref/K) -> ())\n    var s = a@move\n    writeAt(slotT<K>, b@move, s@uniq)\n    show(s@ref)\npublic func main() => ()\n"));

    // SPEC 15.2.2 (PLAN G2692, class 1, native): a meet of a fixed and a finite Origin outlives what both outlive, so a value at it, or one above
    // it, is kept by the slot: the bar holds a chain through the fixed operand, not the meet that it completes. Last: the fixed operand reached
    // through another fixed Origin.
    [Theory]
    [InlineData("e, origin g", "x: ref{e and g}/i32", "e outlives c\n        g outlives c", "w, loc@ref", "v@ref")]
    [InlineData("e, origin g", "x: ref/i32", "x outlives (e and g)\n        e outlives c\n        g outlives c", "w, loc@ref", "v@ref")]
    [InlineData("e, origin g", "x: ref{e and y}/i32, y: ref/i32, f: (i32) -> ()", "e outlives c\n        y outlives c", "w, w", "v@ref, loc@ref, nop")]
    [InlineData("e, origin k", "x: ref{e and y}/i32, y: ref/i32, f: (i32) -> ()", "e outlives k\n        k outlives c\n        y outlives c", "w, z", "v@ref, loc@ref, nop")]
    public void AMeetWithAFixedOperandIsKept(string origins, string inputs, string clauses, string holder, string arguments)
    {
        var layer = $"ref{{{origins.Split("origin ")[1]}}}/i32";
        var program = $"func nop(n: i32) => ()\nstruct Sh {{origin {origins}}}\n    public let p: ref{{e}}/i32\n    public let q: {layer}\n" +
            $"    public init(p: ref{{e}}/i32, q: {layer})\n        self.p = p\n        unsafe => self.q = q\n" +
            $"    public func put {{origin c}} (self: ref/Self, s: uniq/ref{{c}}/i32, {inputs})\n        {clauses}\n        s@follow = x\n" +
            $"func use(w: ref/i32, z: ref/i32)\n    w outlives z\n    let loc: i32 = 5\n    var v: i32 = 1\n    var s: ref/i32 = loc@ref\n    Sh.init({holder}).put(s@uniq, {arguments})\n";
        Assert.Equal("ComparisonLoanConflict_Kd v = 2", Ordered(program, "v = 2", "see(s)", "    "));
        Assert.Equal(string.Empty, Ordered(program, "see(s)", "v = 2", "    "));
    }

    // SPEC 15.6.4 step 3 (PLAN G2692, class 1, native): where the callee encloses the calling body, a Type argument that names the body's fixed
    // `a` names the Origin that the call fixes anew at a local: neither value is read for it, and the borrow at K stays kept. In the function's own
    // body, in a function and in a Closure nested in it.
    [Theory]
    [InlineData("", "", "        ")]
    [InlineData("        func inner(s: uniq/ref{w}/i32, hk: (uniq/ref{w}/i32, ref{a}/i32) -> (), p: uniq{a}/i32)\n", "        inner(s@follow@uniq, hk@move, p@follow@uniq)\n", "            ")]
    [InlineData("        let inner = func (s: uniq/ref{w}/i32, hk: (uniq/ref{w}/i32, ref{a}/i32) -> (), p: uniq{a}/i32) -> ()\n", "        inner(s@follow@uniq, hk@move, p@follow@uniq)\n", "            ")]
    public void ARecursiveCallReadsNoSolvedOriginOfItsOwnBody(string header, string last, string indent)
        => Assert.Contains("ComparisonLoanConflict_Kd p@follow = 2", MirBorrowsTest.Records("func nop(s: uniq/ref/i32, x: ref/i32) => ()\nfunc outer(w: ref/i32)\n" +
            "    func rec<K> {origin a} (n: i32, s: uniq/ref{w}/i32, k: K, h: (uniq/ref{w}/i32, K) -> (), hk: (uniq/ref{w}/i32, ref{a}/i32) -> (), p: uniq{a}/i32)\n" +
            $"        if n == 0\n            h(s@follow@uniq, k@move)\n            return ()\n{header}{indent}var loc: i32 = 3\n{indent}rec(0, s@follow@uniq, p@follow@ref, hk@move, nop, loc@uniq)\n{indent}p@follow = 2\n{last}    ()\npublic func main() => ()\n"));

    // SPEC 15.2.3, 15.6.5 (PLAN G2692, class 1, native): OwnedOrigins of a projection whose Origin argument is a region of the calling body
    // stands for that region, so it is no Origin fixed around the body: keep's result keeps n through it (k outlives z by the premise), in
    // the body, for a `var` region, through a projection chain, and in a Closure and a function nested in the body.
    [Theory]
    [InlineData("", "let d", "P.(K).X{r}", "    ")]
    [InlineData("", "var d", "P.(K).X{r}", "    ")]
    [InlineData("", "let d", "P.(J).Y.(K).X{r}", "    ")]
    [InlineData("    let g = func () -> ()\n", "let d", "P.(K).X{r}", "        ")]
    [InlineData("    func g()\n", "let d", "P.(K).X{r}", "        ")]
    public void AnOwnedAtomNamingARegionOfTheBodyIsNotFixedAroundIt(string header, string holder, string projection, string indent)
    {
        var program = "contract Has<E>\n    associate Z\ncontract K\n    associate X{origin step} is Has<ref{step}/i32>\ncontract J\n    associate Y is K\n" +
            "struct D {origin p}\n    Self is Copy\n    public let v: ref{p}/i32\n    public init(v: ref{p}/i32) => self.v = v\n" +
            "func keep<T is Has<ref{n}/i32>> {origin z} (x: Option<ref{z}/T>, n: ref/i32) -> ref{z}/i32\n    return n\n" +
            $"func f<P is K and J>()\n{header}{indent}var m: i32 = 1\n{indent}{holder}: D{{origin r}} = D.init(m@ref)\n" +
            $"{indent}let w: Option<ref/{projection}> = .None\n{indent}let q = keep(w, d.v)\n";
        Assert.Equal("ComparisonLoanConflict_Kd m = 2", Ordered(program, "m = 2", "see(q)", indent));
        Assert.Equal(string.Empty, Ordered(program, "see(q)", "m = 2", indent));
    }

    // SPEC 8.15.2 ("Cases are never merged"), 15.6.4 step 3: a call's result at a region that names, in the case where `s` is owner alone, only what the body
    // borrowed, and in the other a fixed Origin too: it is no Origin that the body bound alone, so what the call may keep is kept, in the case that keeps it. A
    // comparison's result (ow), the same through a generic callee (oh), a row whose other case has the body's borrow (bo).
    [Theory]
    [InlineData("    let xr: ref{c}/i32 = x@follow@ref\n    let t: (Option<C{origin r}>, s{r}/i32) = (mc(y@ref), mkO<s/i32>(v@move, xr))\n    let f: (s{r}/i32) -> s{c}/i32 = g@move\n    let d = eatC(t.0@move)\n    let w = f(t.1@move)\n", "x@follow = 2")]
    [InlineData("    let xr: ref{c}/i32 = x@follow@ref\n    let t: (Option<C{origin r}>, s{r}/i32) = (mc(y@ref), mkO<s/i32>(v@move, xr))\n    let f: (s{r}/i32) -> s{c}/i32 = g@move\n    let d = eatC(t.0@move)\n    let w = app(f@move, t.1@move)\n", "x@follow = 2")]
    [InlineData("    let t: (S{origin r}, s{r}/i32) = (S.init(.Some(p)), mkO<s/i32>(v@move, y@ref))\n    let f: (s{r}/i32) -> s{r}/i32 = e1@move\n    let w = f(t.1@move)\n", "y = 2")]
    public void AnOriginBoundByTheBodyInOneCaseAloneIsNotBoundInTheOthers(string body, string write)
    {
        var program = "struct S {origin s}\n    Self is Copy\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\n" +
            "struct C {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
            "func eatC(c: Option<C>) -> i32 => 0\nfunc mc(y: ref/i32) -> Option<C{y}> => .None\n" +
            "func mkO<s2/U> {origin a} (v: s2{a}/U, x: ref{a}/i32) -> s2{a}/U\n    s2 is owner or ref\n    return v@move\n" +
            "func eat<s2/U> {origin a} (v: s2{a}/U) -> i32\n    s2 is owner or ref\n    return 0\nfunc app<K, L>(f: (K) -> L, v: K) -> L => f(v@move)\n" +
            "func k<s/T> {origin c} (v: s{c}/i32, p: ref{c}/i32, x: uniq{c}/i32, g: (s{c}/i32) -> s{c}/i32, e1: (s/i32) -> s/i32)\n" +
            "    s is owner or ref\n    var y: i32 = 5\n" + body;
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Ordered(program, write, "let e = eat<s/i32>(w@move)", "    "));
        Assert.Equal(string.Empty, Ordered(program, "let e = eat<s/i32>(w@move)", write, "    "));
    }

    // SPEC 15.6.4 ("a region that call fixed is read as the value the call fixed"), 15.3.6 ("a region without a candidate gives the candidate nothing"), 8.15.2: q is a, o or their meet in the cases where s or t is a
    // borrow, and has no candidate where neither is (two), or e0's region, without one, where s is an owner (form); there wy leaves at z by h and needs `y outlives z`. Labels, blind: .86 / .92 (1225-m-ru).
    [Theory]
    [InlineData("two-v", CallOriginRelationTest.WaitsPick + "func mk<s/T, t/U> {origin a0, origin q0} (v: s{a0}/T, vo: t{a0}/U) -> Option<D{q0}>\n    s is owner or ref\n    t is owner or ref\n    a0 outlives q0\n    return .None\nfunc f<s/T, t/U> {origin a, origin o, origin z} (wv: s{a}/i32, wo: t{o}/i32, wy: ref/i32, wz: ref{z}/i32, wk: Option<ref{z}/s{a}/i32>, wl: Option<ref{z}/t{o}/i32>) -> Option<ref{z}/i32>\n    s is owner or ref\n    t is owner or ref\n    wy outlives a\n    wy outlives o\n#    let b: Option<D{origin q}> = mk(wv@move, wo@move)\n" + ReadEntries, "    wy outlives z\n", "")]
    [InlineData("two-i", CallOriginRelationTest.WaitsPick + "func mk<s/T, t/U> {origin a0, origin q0} (v: s{a0}/T, vo: t{a0}/U) -> Option<D{q0}>\n    s is owner or ref\n    t is owner or ref\n    a0 outlives q0\n    return .None\nfunc f<s/T, t/U> {origin a, origin o, origin z} (wv: s{a}/i32, wo: t{o}/i32, wy: ref/i32, wz: ref{z}/i32, wk: Option<ref{z}/s{a}/i32>, wl: Option<ref{z}/t{o}/i32>) -> Option<ref{z}/i32>\n    s is owner or ref\n    t is owner or ref\n    wy outlives a\n    wy outlives o\n#    let b: Option<D{origin q}> = mk(wv@move, wo@move)\n" + ReadEntries, "", "UnprovenOriginRelation_Kd: return d()")]
    [InlineData("form-v", CallOriginRelationTest.WaitsPick + "func mk<s/T> {origin a0, origin q0} (v: s{a0}/T, vo: Option<ref{a0}/i32>) -> Option<D{q0}>\n    s is owner or ref\n    a0 outlives q0\n    return .None\nfunc f<s/T> {origin a, origin z} (wv: s{a}/i32, wy: ref/i32, wz: ref{z}/i32, wk: Option<ref{z}/s{a}/i32>) -> Option<ref{z}/i32>\n    s is owner or ref\n    wy outlives a\n#    let e0: Option<ref/i32> = .None\n    let b: Option<D{origin q}> = mk(wv@move, e0)\n" + ReadEntries, "    wy outlives z\n", "")]
    [InlineData("form-i", CallOriginRelationTest.WaitsPick + "func mk<s/T> {origin a0, origin q0} (v: s{a0}/T, vo: Option<ref{a0}/i32>) -> Option<D{q0}>\n    s is owner or ref\n    a0 outlives q0\n    return .None\nfunc f<s/T> {origin a, origin z} (wv: s{a}/i32, wy: ref/i32, wz: ref{z}/i32, wk: Option<ref{z}/s{a}/i32>) -> Option<ref{z}/i32>\n    s is owner or ref\n    wy outlives a\n#    let e0: Option<ref/i32> = .None\n    let b: Option<D{origin q}> = mk(wv@move, e0)\n" + ReadEntries, "", "UnprovenOriginRelation_Kd: return d()")]
    public void ACallReadsTheEntriesOfAnEarlierOne(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal) + "public func main() => ()\n", records);

    private static string Ordered(string program, string first, string last, string indent)
        => MirBorrowsTest.Records($"func see<T>(t: ref/T) => ()\n{program}{indent}{first}\n{indent}{last}\npublic func main() => ()\n");

    private static void InBothOrders(string program, string write = "values@follow = [1]", string indent = "    ")
    {
        var use = program.Contains("    var r", StringComparison.Ordinal) ? "see(r@ref)" : "see(r)";
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Ordered(program, write, use, indent));
        Assert.Equal(string.Empty, Ordered(program, use, write, indent));
    }
}
