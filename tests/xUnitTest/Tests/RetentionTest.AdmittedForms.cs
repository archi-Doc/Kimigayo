// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A caller's abstract Types stand for every binding its premises admit (SPEC 15.6.4, 8.7.5; the owner's O-968 Q1 (a) and O-981 (1);
/// PLAN G2615): the code behind a call may be written for K = i32 (an explicit specialization, an override, a callable that either makes), so a
/// `ref/K` keeps a `ref/i32` of its Origin, whatever callee gives it. Each row is labelled from SPEC before any run and read in both orders: the
/// write before the last use is the error, after it none.</summary>
public sealed partial class RetentionTest
{
    private const string PickT = "func pick<T>(x: ref/i32 during q, y: ref/T during q) -> ref/T during q => y\n";

    private const string ForK = "func g<K>(values: uniq/Array<i32>, k: K)\n    K is Owned\n";

    private const string OfValues = "(values@follow[0]@ref, k@ref)\n";

    // Base's pick gives o, D's override at T = i32 gives e.
    private const string OverriddenPick = "open struct Base<T>\n    public init() => ()\n    public virtual func pick(self: objref/Self, e: ref/i32 during q, o: ref/T during q) -> ref/T during q => o\n" +
        "struct D : Base<i32>\n    public init() : base() => ()\n    override func pick(self: objref/Self, e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => e\n";

    // The same over a cell, T being an `Option<ref/i32 during static>`: an Owned Type that states an Origin.
    private const string OverriddenCell = "open struct Base<T>\n    public init() => ()\n    public virtual func pick(self: objref/Self, e: ref/Option<ref/i32 during b> during q, o: ref/T during q) -> ref/T during q\n" +
        "        origin b outlives static\n        return o\nstruct D : Base<Option<ref/i32 during static>>\n    public init() : base() => ()\n" +
        "    override func pick(self: objref/Self, e: ref/Option<ref/i32 during b> during q, o: ref/Option<ref/i32 during static> during q) -> ref/Option<ref/i32 during static> during q\n" +
        "        origin b outlives static\n        return e\nfunc mid<W>(h: objref/Base<W>, e: ref/Option<ref/i32 during b> during q, o: ref/W during q) -> ref/W during q\n    origin b outlives static\n    return h.pick(e, o)\n";

    private const string ReadEntries = CallOriginRelationTest.WaitsCaseUse + CallOriginRelationTest.WaitsCapture;

    // Where the borrow stands: the result, as itself or a part; a storage the call writes.
    [Theory]
    [InlineData(PickT + ForK + "    let r = pick" + OfValues)]
    [InlineData("func pick<T>(x: uniq/i32 during q, y: uniq/T during q) -> uniq/T during q => y\n" + ForK + "    var n = k@move\n    let r = pick(values@follow[0]@uniq, n@uniq)\n")]
    [InlineData("func pick<T>(x: ref/i32 during q, y: ref/T during q) -> Option<ref/T during q> => .Some(y)\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("func pick<T>(x: ref/i32 during q, y: ref/T during q) -> (ref/T during q, i32) => (y, 1)\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("func pick<T>(x: ref/i32 during q, y: ref/T during q) -> Array<ref/T during q> => [y]\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("struct View<T> {s}\n    public let v: ref/T during s\n    public init(v: ref/T during s) => self.v = v\nfunc pick<T>(x: ref/i32 during q, y: ref/T during q) -> View<T> during q => View.init(y)\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("func put<T>(s: uniq/(ref/T during a), x: ref/i32 during a) => ()\n" + ForK + "    var r = k@ref\n    put(r@uniq, values@follow[0]@ref)\n")]
    [InlineData("func put<T>(s: uniq/Option<ref/T during a>, x: ref/i32 during a) => ()\n" + ForK + "    var r: Option<ref/K> = .Some(k@ref)\n    put(r@uniq, values@follow[0]@ref)\n")]
    [InlineData("struct Slot<T> {a}\n    public var v: ref/T during a\n    public init(v: ref/T during a) => self.v = v\n    public func put(self: uniq/Self, x: ref/i32 during a) => ()\n" + ForK + "    var r = Slot.init(k@ref)\n    r.put(values@follow[0]@ref)\n")]
    public void AnAbstractReferentKeepsWhatABindingMakesIt(string program) => InBothOrders(program);

    // How the argument is passed: an array, a struct, an rc payload that holds an i32, by value in an Option or a Slice.
    [Theory]
    [InlineData("func pick<T>(x: ref/Array<i32> during q, y: ref/T during q) -> ref/T during q => y\n" + ForK + "    let r = pick(values@follow@ref, k@ref)\n")]
    [InlineData("struct Two\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc pick<T>(x: ref/Two during q, y: ref/T during q) -> ref/T during q => y\nfunc g<K>(values: uniq/Two, k: K)\n    K is Owned\n    let r = pick(values@follow@ref, k@ref)\n", "values@follow = Two.init(2)")]
    [InlineData("func pick<T>(x: ref/(rc/string) during q, y: ref/T during q) -> ref/T during q => y\nfunc g<K>(values: uniq/(rc/string), k: K)\n    K is Owned\n    let r = pick(values@follow@ref, k@ref)\n", "values@follow = \"b\"@rc")]
    [InlineData("func pick<T>(x: Option<ref/i32 during q>, y: ref/T during q) -> ref/T during q => y\n" + ForK + "    let r = pick(.Some(values@follow[0]@ref), k@ref)\n")]
    [InlineData("func pick<T>(x: Slice<i32> during q, y: ref/T during q) -> ref/T during q => y\n" + ForK + "    let r = pick(values@follow.slice(0..1), k@ref)\n")]
    public void AnAbstractReferentKeepsAPartOfAnArgument(string program, string write = "values@follow = [1]") => InBothOrders(program, write);

    // What the callee is: a Closure, a local function, a Function Item, two functions deep, a requirement on a known Self, a constructor, a
    // method whose receiver is kept; its abstract Type an enclosing Type's, a length, a projection.
    [Theory]
    [InlineData(ForK + "    let c = func (x: ref/i32, y: ref/K) -> ref/K => y\n    let r = c" + OfValues)]
    [InlineData(ForK + "    func pk(x: ref/i32 during q, y: ref/K during q) -> ref/K during q => y\n    let r = pk" + OfValues)]
    [InlineData(PickT + ForK + "    let f = pick<K>\n    let r = f" + OfValues)]
    [InlineData(PickT + "func keyOf<K>(values: ref/Array<i32> during q, k: ref/K during q) -> ref/K during q => pick(values@follow[0]@ref, k)\n" + ForK + "    let r = keyOf(values@follow@ref, k@ref)\n")]
    [InlineData("contract Picks\n    func pick<T>(self: ref/Self, x: ref/i32 during q, y: ref/T during q) -> ref/T during q\nstruct P1\n    Self is Picks\n    public init() => ()\n    public " +
        "func pick<T>(self: ref/Self, x: ref/i32 during q, y: ref/T during q) -> ref/T during q => y\n" + ForK + "    let p = P1.init()\n    let r = p.pick" + OfValues)]
    [InlineData("struct View<T> {s}\n    public let v: ref/T during s\n    public init(x: ref/i32 during s, v: ref/T during s) => self.v = v\n" + ForK + "    let r = View.init" + OfValues)]
    [InlineData("struct Reg\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func pick<T>(self: ref/Self, y: ref/T during self) -> ref/T during self => y\nfunc g<K>(values: uniq/Reg, k: K)\n    K is Owned\n    let r = values@follow.pick(k@ref)\n", "values@follow = Reg.init(2)")]
    [InlineData("group P\n    public func pick<T>(x: ref/i32 during q, y: ref/T during q) -> ref/T during q => y\nstruct W<K>\n    K is Owned\n    public var k: K\n    public init(k: K) => self.k = k@move\n    public func g(self: ref/Self, values: uniq/Array<i32>)\n        func see<T>(t: ref/T) => ()\n        let r = P.pick(values@follow[0]@ref, self.k@ref)\n", "values@follow = [1]", "        ")]
    [InlineData("func pick<length N>(x: ref/[2 of i32] during q, y: ref/[N of i32] during q) -> ref/[N of i32] during q => y\nfunc g<length M>(values: uniq/Array<[2 of i32]>, k: [M of i32])\n    let r = pick" + OfValues, "values@follow = [[3, 3]]")]
    [InlineData("contract Shape\n    associate Item\n    func item(self: ref/Self) -> ref/Self.Item during self\nfunc pick<S>(s: ref/S, x: ref/i32 during q, y: ref/S.Item during q) -> ref/S.Item during q\n    S is Shape\n    return y\n" +
        "func g<K>(values: uniq/Array<i32>, k: K)\n    K is Shape\n    K is Owned\n    let r = pick(k@ref, values@follow[0]@ref, k.item())\n")]
    public void EveryCalleesContractIsReadForEveryBinding(string program, string write = "values@follow = [1]", string indent = "    ") => InBothOrders(program, write, indent);

    // The code that a forwarder hides gives e at K = i32, natively freed storage on 5c6d58142: an override, read as the result or through a
    // written storage, a Function value and an object that a specialization makes; and an override whose K is Owned and states an Origin that is
    // `static` as written, by a premise or as a local's element.
    [Theory]
    [InlineData(OverriddenPick + "func mid<W>(h: objref/Base<W>, e: ref/i32 during q, o: ref/W during q) -> ref/W during q => h.pick(e, o)\nfunc g<K>(h: objref/Base<K>, values: uniq/Array<i32>, o: ref/K)\n    let r = mid(h, values@follow[0]@ref, o)\n")]
    [InlineData(OverriddenPick + "func mid<W>(h: objref/Base<W>, s: uniq/(ref/W during q), e: ref/i32 during q, o: ref/W during q) => s@follow = h.pick(e, o)\nfunc g<K>(h: objref/Base<K>, values: uniq/Array<i32>, o: ref/K)\n    var r = o\n    mid(h, r@uniq, values@follow[0]@ref, o)\n")]
    [InlineData("func keep<W>(y: ref/i32 during a, w: ref/W during a) -> ref/W during a => w\nfunc first(y: ref/i32 during a, w: ref/i32 during a) -> ref/i32 during a => y\n" +
        "func mk<T>(o: ref/T during q) -> (ref/i32 during q, ref/T during q) -> ref/T during q\n    T is Owned\n    return keep<T>\nspecialize func mk<i32>(o: ref/i32 during q) -> (ref/i32 during q, ref/i32 during q) -> ref/i32 during q => first\n" +
        "func mid<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q\n    T is Owned\n    let f = mk(o)\n    return f(e, o)\nfunc g<K>(values: uniq/Array<i32>, o: ref/K)\n    K is Owned\n    let r = mid(values@follow[0]@ref, o)\n")]
    [InlineData(OverriddenPick + "func mk<T>(o: ref/T during q) -> obj/Base<T> => Base<T>.init()@obj\nspecialize func mk<i32>(o: ref/i32 during q) -> obj/Base<i32>\n    let h = D.init()@obj\n    return h@move@obj/Base<i32>\n" +
        "func mid<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q\n    let h = mk(o)\n    return h.pick(e, o)\nfunc g<K>(values: uniq/Array<i32>, o: ref/K)\n    let r = mid(values@follow[0]@ref, o)\n")]
    [InlineData(OverriddenCell + "func g<K>(h: objref/Base<K>, values: uniq/Array<Option<ref/i32 during static>>, o: ref/K)\n    K is Owned\n    let r = mid(h, values@follow[0]@ref, o)\n", "values@follow = []")]
    [InlineData(OverriddenCell + "func g<K>(h: objref/Base<K>, values: uniq/Array<Option<ref/i32 during v>>, o: ref/K)\n    K is Owned\n    origin v outlives static\n    let r = mid(h, values@follow[0]@ref, o)\n", "values@follow = []")]
    [InlineData(OverriddenCell + "func g<K>(h: objref/Base<K>, values: uniq/Array<Option<ref/i32 during static>>, o: ref/K)\n    K is Owned\n    let c = values@follow[1]\n    var d = [c, c]\n    let r = mid(h, d[0]@ref, o)\n", "d = []")]
    public void ACallerSeesWhatAForwarderHides(string program, string write = "values@follow = [1]") => InBothOrders(program, write);

    // Which bindings a premise admits, beside a borrow of X: every Type under an open Contract; under a closed one its conforming Types alone (SPEC
    // 8.7.5), at any depth, also where the callable's implementation is unseen (the owner's O-913 (a)); a pair layer's admitted cases (8.1.1; a Function Type cannot
    // state that the pair's Origin outlives its result's, so by name alone).
    // Rule R (SPEC 15.6.4; DECISIONS Q34) asks no binding: pick gives x and its result one Origin, so every row keeps the borrow.
    [Theory]
    [InlineData("K is Copy", "i32", "K")]
    [InlineData("K is Equatable", "i32", "K")]
    [InlineData("K is PrimitiveInteger", "i32", "K")]
    [InlineData("K is PositionRange", "i32", "K")]
    [InlineData("K is PositionRange", "Option<i32>", "Option<K>")]
    [InlineData("K is PositionRange", "Range<i32, i32>", "K")]
    [InlineData("K is PositionRange", "string", "K")]
    [InlineData("K is PositionRange or Copy", "i32", "K")]
    [InlineData("J is PrimitiveInteger\n    K is Position", "J", "K")]
    [InlineData("s is ref or owner", "i32", "s/K during b")]
    [InlineData("s is ref", "i32", "s/K during b")]
    [InlineData("s is ref or owner", "i32", "s/Array<i32> during b")]
    [InlineData("s is ref or owner", "Array<i32>", "s/Array<i32> during b")]
    [InlineData("s is ref or owner", "Option<i32>", "Option<s/Array<i32> during b>")]
    public void APremiseAdmitsItsBindings(string premise, string kept, string held)
    {
        var named = (string.Empty, "pick(values@follow[0]@ref, k)");
        var unseen = ($"locate: (ref/{kept}) -> ref/({held}), ", "locate(values@follow[0]@ref)");
        foreach (var (callee, call) in premise.StartsWith('s') ? [named] : new[] { named, unseen })
        {
            var program = $"func pick<T, X>(x: ref/X during q, y: ref/T during q) -> ref/T during q => y\nfunc g<J, K, s/S>({callee}values: uniq/Array<{kept}>, k: ref/({held}) during v)\n" +
                $"    J is Owned\n    K is Owned\n    S is Owned\n    {premise}\n    let r = {call}\n";
            InBothOrders(program, "values@follow = []");
        }
    }

    // A closed Contract that the calling member or its conformance block states of its Type's parameter excludes the binding there too (SPEC 8.3, 8.7.5).
    // Rule R (SPEC 15.6.4; DECISIONS Q34): pick's x and its result stand at one Origin, whatever K is, so the borrow is kept.
    [Theory]
    [InlineData("    public func g(self: ref/Self, values: uniq/Array<i32>)\n        K is PositionRange\n", "        ")]
    [InlineData("    Self is Gs when K is PositionRange\n        public func g(self: ref/Self, values: uniq/Array<i32>)\n", "            ")]
    public void APremiseOfTheCallingMemberIsRead(string member, string indent)
        => Assert.Equal("ComparisonLoanConflict_Kd values@follow = [1]", MirBorrowsTest.Records("group P\n    public func pick<T>(x: ref/i32 during q, y: ref/T during q) -> ref/T during q => y\n    public func see<T>(t: ref/T) => ()\n" +
            "contract Gs\n    func g(self: ref/Self, values: uniq/Array<i32>)\nstruct W<K>\n    public var k: K\n    public init(k: K) => self.k = k@move\n" +
            $"{member}{indent}let r = P.pick(values@follow[0]@ref, self.k@ref)\n{indent}values@follow = [1]\n{indent}P.see(r)\npublic func main() => ()\n"));

    // SPEC 5.2.2, 15.6.4 (the owner's O-972 (A1)): a `ref/u8` may view the bytes of any storage, and a `u8` conforms to Position and PrimitiveInteger,
    // so what an unseen implementation gives as a `ref/K` or a `Slice<K>` may be one formed in a bool (0 for 1 at run time, without it). No
    // PositionRange is a byte, but rule R (SPEC 15.6.4; DECISIONS Q34) does not ask: a stands at first's Origin.
    [Theory]
    [InlineData("PrimitiveInteger", "ref/K", "bool", "false")]
    [InlineData("Position", "ref/K", "bool", "false")]
    [InlineData("PrimitiveInteger", "Option<ref/K>", "Option<bool>", ".None")]
    [InlineData("PrimitiveInteger", "Slice<K>", "bool", "false")]
    [InlineData("PositionRange", "ref/K", "bool", "false")]
    public void AnUnseenImplementationMayGiveAViewOfBytes(string contract, string result, string storage, string value)
    {
        string Of(string order) => MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\n" +
            $"func keep<K>(row: ref/i64, at: (ref/i64, ref/{storage}) -> {result})\n    K is {contract}\n    var first: {storage} = {value}\n    let a = at(row, first@ref)\n{order}public func main() => ()\n");
        Assert.Equal(($"ComparisonLoanConflict_Kd first = {value}", string.Empty), (Of($"    first = {value}\n    see(a@ref)\n"), Of($"    see(a@ref)\n    first = {value}\n")));
    }

    // The ways out: an argument of its own Origin, written or elided, is not kept.
    [Theory]
    [InlineData("func pick<T>(x: ref/i32 during p, y: ref/T during q) -> ref/T during q => y\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("struct Table<V>\n    public let v: V\n    public init(v: V) => self.v = v@move\n    public func get(self: ref/Self, x: ref/i32) -> ref/V during self => self.v@ref\nfunc g<K>(values: uniq/Array<i32>, t: ref/Table<K>)\n    let r = t.get(values@follow[0]@ref)\n")]
    public void AnArgumentOfAnotherOriginIsNotKept(string program) => Assert.Equal(string.Empty, Ordered(program, "values@follow = [1]", "see(r)", "    "));

    // SPEC 15.6.4 (PLAN G2641, class 1, native): a value that a call stores in a slot carries its whole Type, past a shared layer too, as a result
    // does: the body may store a borrow of a place of its own making that holds x. One contract, one verdict: each Type as a written slot and as a
    // result, with the write of x's place before the last use and after it.
    [Theory]
    [InlineData("ref/(ref/i32 during a) during a")]
    [InlineData("ref/(Slice<i32> during a) during a")]
    [InlineData("Slice<Slice<i32> during a> during a")]
    [InlineData("Option<ref/(Tok during a) during a>")]
    public void ASlotKeepsWhatAResultOfItsTypeKeeps(string type)
    {
        string Of(string call, string order) => MirBorrowsTest.Records("struct Tok {t}\n    public let n: ref/i32 during t\n    public init(n: ref/i32 during t) => self.n = n\nfunc see<T>(t: ref/T) => ()\n" +
            $"func get(x: ref/i32 during a) -> {type} => $abort(\"x\")\nfunc put(slot: uniq/({type}), x: ref/i32 during a) => ()\npublic func main()\n    let z: i32 = 0\n    var y: i32 = 1\n    var s = {call}\n{order}");
        foreach (var call in (string[])["get(y@ref)", "get(z@ref)\n    put(s@uniq, y@ref)"])
        {
            Assert.Equal(("ComparisonLoanConflict_Kd y = 2", string.Empty), (Of(call, "    y = 2\n    see(s@ref)\n"), Of(call, "    see(s@ref)\n    y = 2\n")));
        }
    }

    // SPEC 15.6.4's `lentPlace` at an open K (PLAN G2641): a handed callable that lends a slot leaves the slot usable, whatever an abstract part
    // behind the slot's shared layer may hold.
    [Theory]
    [InlineData("func slot<T>(s: uniq/(ref/T during q) during u) -> uniq/(ref/T during q) during u => s@move\n", "ref/K", "a", "s")]
    [InlineData("struct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc slot<T>(s: uniq/Cell<ref/T during q> during u) -> uniq/(ref/T during q) during u => s@follow.v@uniq\n", "Cell<ref/K>", "Cell<ref/K>.init(a)", "s.v")]
    public void AHandedLenderLeavesAnOpenSlotUsable(string slot, string type, string value, string read)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records($"{slot}func writeAt<T, S>(at: (uniq/S during u) -> uniq/(ref/T during a) during u, v: ref/T during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s@move)\n    p@follow = v\n" +
            $"func run<K>(a: ref/K, b: ref/K, show: (ref/K) -> ())\n    K is Owned\n    var s: {type} = {value}\n    writeAt(slot<K>, b, s@uniq)\n    show({read})\npublic func main() => ()\n"));

    // SPEC 15.6.4 (PLAN G2641, class 1, native): what the output's own value gives past a shared layer of its slot: a borrow of the slot at the
    // slot's own Origin, and a part x beside the borrow that lends the slot, one verdict with the slot that holds it by value.
    [Theory]
    [InlineData("ref/(Nd during a) during a", "d@ref")]
    [InlineData("Nd during a", "d@move")]
    public void ASlotKeepsItsOwnBorrowPastASharedLayer(string type, string value)
        => Assert.Contains("ComparisonLoanConflict_Kd c.n = 2", MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\nstruct Nd {b}\n    public let r: ref/i32 during b\n    public init(r: ref/i32 during b) => self.r = r\n" +
            $"struct Cn {{a}}\n    public var s: {type}\n    public var n: i32\n    public init(s: {type})\n        self.s = s@move\n        self.n = 1\nfunc own(c: uniq/(Cn during a) during a) => ()\n" +
            $"public func main()\n    let w: i32 = 0\n    let d = Nd.init(w@ref)\n    var c = Cn.init({value})\n    own(c@uniq)\n    c.n = 2\n    see(c@ref)\n"));

    [Theory]
    [InlineData("ref/(ref/i32 during a) during a", "z@ref")]
    [InlineData("ref/i32 during a", "z")]
    public void ASlotKeepsAPartBesideTheBorrowThatLendsIt(string type, string value)
        => Assert.Contains("ComparisonLoanConflict_Kd y = 2", MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\nfunc consume<T>(value: T) => ()\n" +
            $"struct Dr {{a, u}}\n    public let out: uniq/({type}) during u\n    public var x: ref/i32 during a\n    public init(out: uniq/({type}) during u, x: ref/i32 during a)\n        self.out = out@move\n        self.x = x\n    drop\n        ()\n" +
            $"public func main()\n    let w: i32 = 0\n    let z = w@ref\n    var y: i32 = 1\n    var s = {value}\n    var d = Dr.init(s@uniq, w@ref)\n    d.x = y@ref\n    consume(d@move)\n    y = 2\n    see(s@ref)\n"));

    // SPEC 15.6.4 (PLAN G2641, class 1, native): a requirement's and a Function value's record too keep what an input holds by value beside the
    // borrow of the slot it writes, shared or exclusive, whatever holds the two; a part that fits nothing in the slot leaves it usable.
    [Theory]
    [InlineData("(uniq/({0}) during u, {1})", "", "(s@uniq, {0})")]
    [InlineData("Option<(uniq/({0}) during u, {1})>", "", ".Some((s@uniq, {0}))")]
    [InlineData("Dr{{c}}", "    var h = Dr.init(s@uniq, {1})\n    h.x = {0}\n", "h@move")]
    public void AnErasedCalleeKeepsWhatLiesBesideTheSlot(string type, string before, string argument)
    {
        const string Slot = "ref/(ref/i32 during a) during a";
        string Of(string x, string value, string first) => MirBorrowsTest.Records($"func see<T>(t: ref/T) => ()\nstruct Dr {{a, u}}\n    public let out: uniq/({Slot}) during u\n    public var x: {x}\n" +
            $"    public init(out: uniq/({Slot}) during u, x: {x})\n        self.out = out@move\n        self.x = x@move\ncontract Sink\n    func take(self: ref/Self, d: {string.Format(type, Slot, x)})\n" +
            $"func use<K>(k: ref/K)\n    K is Sink\n    let w: i32 = 0\n    let z = w@ref\n    var o: i32 = 0\n    var y: i32 = 1\n    var s = z@ref\n{string.Format(before, value, first)}    k@follow.take({string.Format(argument, value)})\n    y = 2\n    see(s@ref)\npublic func main() => ()\n");
        Assert.Contains("ComparisonLoanConflict_Kd y = 2", Of("ref/i32 during a", "y@ref", "w@ref"));
        Assert.Contains("ComparisonLoanConflict_Kd y = 2", Of("uniq/i32 during a", "y@uniq", "o@uniq"));
        Assert.Equal(string.Empty, Of("isize", "0", "1"));
    }

    [Fact]
    public void AFunctionValueKeepsWhatLiesBesideTheSlot()
    {
        const string Slot = "ref/(ref/i32 during a) during a";
        string Of(string x, string value) => MirBorrowsTest.Records($"func see<T>(t: ref/T) => ()\nfunc use(f: ((uniq/({Slot}) during u, {x})) -> (), s: uniq/({Slot}) during u, y: uniq/i32 during a)\n" +
            $"    f((s@follow@uniq, {value}))\n    y@follow = 2\n    see(s@follow@ref)\npublic func main() => ()\n");
        Assert.Contains("ComparisonLoanConflict_Kd y@follow = 2", Of("ref/i32 during a", "y@follow@ref"));
        Assert.Equal("ComparisonLoanConflict_Kd s@follow@ref", Of("isize", "0")); // Rule R (SPEC 15.6.4; DECISIONS Q34): f's own u leads to a, which s, a parameter, holds.
    }

    // Two slots of one Type in one value (PLAN G2641, class 1, native): the first may keep a borrow of the second's Place.
    [Fact]
    public void AnErasedCalleeKeepsASecondSlotOfTheSameType()
        => Assert.Contains("ComparisonLoanConflict_Kd d.n = 2", MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\nstruct Nd {b}\n    public let r: ref/i32 during b\n    public init(r: ref/i32 during b) => self.r = r\n" +
            "struct Cn {a}\n    public var s: ref/(Nd during a) during a\n    public var n: i32\n    public init(s: ref/(Nd during a) during a)\n        self.s = s\n        self.n = 1\n" +
            "contract Sink\n    func take(self: ref/Self, d: (uniq/(Cn during a) during a, uniq/(Cn during a) during a))\n" +
            "func use<K>(k: ref/K)\n    K is Sink\n    let w: i32 = 0\n    let e = Nd.init(w@ref)\n    var c = Cn.init(e@ref)\n    var d = Cn.init(e@ref)\n    k@follow.take((c@uniq, d@uniq))\n    d.n = 2\n    see(c@ref)\npublic func main() => ()\n"));

    // SPEC 15.6.4 (PLAN G2692, class 1, native): an erased callee gives what it writes with all that the written value carries, so what stands
    // behind a shared layer of the slot keeps the slot's own borrow (at one Origin) and another argument's, also where a body hands it on.
    [Theory]
    [InlineData("func use(f: (uniq/(Cn during a) during a) -> (), c: uniq/(Cn during a) during a)\n    f(c@follow@uniq)\n    let t = c@follow.s\n", "c@follow.n = 2")]
    [InlineData("func use(f: (uniq/(ref/(Nd during b) during a) during c, ref/i32 during c) -> (), s: uniq/(ref/(Nd during b) during a) during c, x: uniq/i32 during c)\n    f(s@follow@uniq, x@follow@ref)\n    let t = s@follow\n", "x@follow = 2")]
    [InlineData(
        "func app(f: (uniq/(ref/(Nd during b) during a) during c, ref/i32 during c) -> (), s: uniq/(ref/(Nd during b) during a) during c, x: ref/i32 during c) => f(s@move, x)\n" +
            "func use(f: (uniq/(ref/(Nd during b) during a) during c, ref/i32 during c) -> (), s: uniq/(ref/(Nd during b) during a) during c, x: uniq/i32 during c)\n    app(f@move, s@follow@uniq, x@follow@ref)\n    let t = s@follow\n",
        "x@follow = 2")]
    public void AnErasedCalleeGivesWhatItsWrittenValueCarries(string use, string write)
    {
        const string Holders = "struct Nd {b}\n    public let r: ref/i32 during b\n    public init(r: ref/i32 during b) => self.r = r\n" +
            "struct Cn {a}\n    public var s: ref/(Nd during a) during a\n    public var n: i32\n    public init(s: ref/(Nd during a) during a)\n        self.s = s\n        self.n = 1\n";
        Assert.Contains($"ComparisonLoanConflict_Kd {write}", Ordered(Holders + use, write, "see(t)", "    "));
    }

    // SPEC 15.6.4, 15.6.5 (PLAN G2692): no implementation makes a borrow of the calling body outlive an Origin fixed around it, so a handed `at`
    // leaves the slot of an open K usable.
    [Fact]
    public void ARetentionEntersNoFiniteOriginFromAFixedOne()
        => Assert.Equal(string.Empty, MirBorrowsTest.Records("func slotT<T>(s: uniq/T during u) -> uniq/T during u => s@move\nfunc writeAt<T>(at: (uniq/T during u) -> uniq/T during u, v: T, s: uniq/T during u)\n" +
            "    let p = at(s@move)\n    p@follow = v@move\nfunc run<K>(a: K, b: K, show: (ref/K) -> ())\n    K is Owned\n    var s = a@move\n    writeAt(slotT<K>, b@move, s@uniq)\n    show(s@ref)\npublic func main() => ()\n"));

    // SPEC 15.2.2 (PLAN G2692, class 1, native): a meet of a fixed and a finite Origin outlives what both outlive, so a value at it, or one above
    // it, is kept by the slot: the bar holds a chain through the fixed operand, not the meet that it completes. Last: the fixed operand reached
    // through another fixed Origin.
    [Theory]
    [InlineData("e, g", "x: ref/i32 during (e and g)", "origin e outlives c\n        origin g outlives c", "w, loc@ref", "v@ref")]
    [InlineData("e, g", "x: ref/i32 during h", "origin h outlives (e and g)\n        origin e outlives c\n        origin g outlives c", "w, loc@ref", "v@ref")]
    [InlineData("e, g", "x: ref/i32 during (e and b), y: ref/i32 during b, f: (i32) -> ()", "origin e outlives c\n        origin b outlives c", "w, w", "v@ref, loc@ref, nop")]
    [InlineData("e, k", "x: ref/i32 during (e and b), y: ref/i32 during b, f: (i32) -> ()", "origin e outlives k\n        origin k outlives c\n        origin b outlives c", "w, z", "v@ref, loc@ref, nop")]
    public void AMeetWithAFixedOperandIsKept(string origins, string inputs, string clauses, string holder, string arguments)
    {
        var second = origins.Split(", ")[1];
        var program = $"func nop(n: i32) => ()\nstruct Sh {{{origins}}}\n    public let p: ref/i32 during e\n    public let q: ref/i32 during {second}\n" +
            $"    public init(p: ref/i32 during e, q: ref/i32 during {second})\n        self.p = p\n        self.q = q\n" +
            $"    public func put(self: ref/Self, s: uniq/(ref/i32 during c), {inputs})\n        {clauses}\n        s@follow = x\n" +
            $"func use(w: ref/i32 during a, z: ref/i32 during d)\n    origin a outlives d\n    let loc: i32 = 5\n    var v: i32 = 1\n    var s: ref/i32 = loc@ref\n    Sh.init({holder}).put(s@uniq, {arguments})\n";
        Assert.Equal("ComparisonLoanConflict_Kd v = 2", Ordered(program, "v = 2", "see(s)", "    "));
        Assert.Equal(string.Empty, Ordered(program, "see(s)", "v = 2", "    "));
    }

    // SPEC 15.6.4 step 3 (PLAN G2692, class 1, native): where the callee encloses the calling body, a Type argument that names the body's fixed
    // `a` names the Origin that the call fixes anew at a local: neither value is read for it, and the borrow at K stays kept. In the function's own
    // body, in a function and in a Closure nested in it.
    [Theory]
    [InlineData("", "", "        ")]
    [InlineData("        func inner(s: uniq/(ref/i32 during e), hk: (uniq/(ref/i32 during e), ref/i32 during a) -> (), p: uniq/i32 during a)\n", "        inner(s@follow@uniq, hk@move, p@follow@uniq)\n", "            ")]
    [InlineData("        let inner = func (s: uniq/(ref/i32 during e), hk: (uniq/(ref/i32 during e), ref/i32 during a) -> (), p: uniq/i32 during a) -> ()\n", "        inner(s@follow@uniq, hk@move, p@follow@uniq)\n", "            ")]
    public void ARecursiveCallReadsNoSolvedOriginOfItsOwnBody(string header, string last, string indent)
        => Assert.Contains("ComparisonLoanConflict_Kd p@follow = 2", MirBorrowsTest.Records("func nop(s: uniq/(ref/i32 during c), x: ref/i32) => ()\nfunc outer(w: ref/i32 during e)\n" +
            "    func rec<K>(n: i32, s: uniq/(ref/i32 during e), k: K, h: (uniq/(ref/i32 during e), K) -> (), hk: (uniq/(ref/i32 during e), ref/i32 during a) -> (), p: uniq/i32 during a)\n" +
            $"        if n == 0\n            h(s@follow@uniq, k@move)\n            return ()\n{header}{indent}var loc: i32 = 3\n{indent}rec(0, s@follow@uniq, p@follow@ref, hk@move, nop, loc@uniq)\n{indent}p@follow = 2\n{last}    ()\npublic func main() => ()\n"));

    // SPEC 15.2.3, 15.6.5 (PLAN G2692, class 1, native): OwnedOrigins of a projection whose Origin argument is a region of the calling body
    // stands for that region, so it is no Origin fixed around the body: keep's result keeps n through it (k outlives z by the premise), in
    // the body, for a `var` region, through a projection chain, and in a Closure and a function nested in the body.
    [Theory]
    [InlineData("", "let d", "P.(K).X(r.p)", "    ")]
    [InlineData("", "var d", "P.(K).X(r.p)", "    ")]
    [InlineData("", "let d", "P.(J).Y.(K).X(r.p)", "    ")]
    [InlineData("    let g = func () -> ()\n", "let d", "P.(K).X(r.p)", "        ")]
    [InlineData("    func g()\n", "let d", "P.(K).X(r.p)", "        ")]
    public void AnOwnedAtomNamingARegionOfTheBodyIsNotFixedAroundIt(string header, string holder, string projection, string indent)
    {
        var program = "contract Has<E>\n    associate Z\ncontract K\n    associate X(step) is Has<ref/i32 during step>\ncontract J\n    associate Y is K\n" +
            "struct D {p}\n    Self is Copy\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\n" +
            "func keep<T>(x: Option<ref/T during z>, n: ref/i32 during k) -> ref/i32 during z\n    T is Has<ref/i32 during k>\n    return n\n" +
            $"func f<P>()\n    P is K\n    P is J\n{header}{indent}var m: i32 = 1\n{indent}{holder}: D{{r}} = D.init(m@ref)\n" +
            $"{indent}let w: Option<ref/{projection}> = .None\n{indent}let q = keep(w, d.v)\n";
        Assert.Equal("ComparisonLoanConflict_Kd m = 2", Ordered(program, "m = 2", "see(q)", indent));
        Assert.Equal(string.Empty, Ordered(program, "see(q)", "m = 2", indent));
    }

    // SPEC 8.15.2 ("Cases are never merged"), 15.6.4 step 3: a call's result at a region that names, in the case where `s` is owner alone, only what the body
    // borrowed, and in the other a fixed Origin too: it is no Origin that the body bound alone, so what the call may keep is kept, in the case that keeps it. A
    // comparison's result (ow), the same through a generic callee (oh), a row whose other case has the body's borrow (bo).
    [Theory]
    [InlineData("    let xr: ref/i32 during c = x@follow@ref\n    let t: (Option<C{r}>, s/i32 during r.s) = (mc(y@ref), mkO<s/i32>(v@move, xr))\n    let f: (s/i32 during r.s) -> s/i32 during c = g@move\n    let d = eatC(t.0@move)\n    let w = f(t.1@move)\n", "x@follow = 2")]
    [InlineData("    let xr: ref/i32 during c = x@follow@ref\n    let t: (Option<C{r}>, s/i32 during r.s) = (mc(y@ref), mkO<s/i32>(v@move, xr))\n    let f: (s/i32 during r.s) -> s/i32 during c = g@move\n    let d = eatC(t.0@move)\n    let w = app(f@move, t.1@move)\n", "x@follow = 2")]
    [InlineData("    let t: (S{r}, s/i32 during r.s) = (S.init(.Some(p)), mkO<s/i32>(v@move, y@ref))\n    let f: (s/i32 during r.s) -> s/i32 during r.s = e1@move\n    let w = f(t.1@move)\n", "y = 2")]
    public void AnOriginBoundByTheBodyInOneCaseAloneIsNotBoundInTheOthers(string body, string write)
    {
        var program = "struct S {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>) => self.v = v\n" +
            "struct C {s}\n    public let call: Option<(ref/i32 during s) -> i32>\n    public init(call: Option<(ref/i32 during s) -> i32>) => self.call = call@move\n" +
            "func eatC(c: Option<C during a>) -> i32 => 0\nfunc mc(y: ref/i32 during a) -> Option<C during a> => .None\n" +
            "func mkO<s2/U>(v: s2/U during a, x: ref/i32 during a) -> s2/U during a\n    s2 is owner or ref\n    return v@move\n" +
            "func eat<s2/U>(v: s2/U during a) -> i32\n    s2 is owner or ref\n    return 0\nfunc app<K, L>(f: (K) -> L, v: K) -> L => f(v@move)\n" +
            "func k<s/T>(v: s/i32 during c, p: ref/i32 during c, x: uniq/i32 during c, g: (s/i32 during c) -> s/i32 during c, e1: (s/i32) -> s/i32)\n" +
            "    s is owner or ref\n    var y: i32 = 5\n" + body;
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Ordered(program, write, "let e = eat<s/i32>(w@move)", "    "));
        Assert.Equal(string.Empty, Ordered(program, "let e = eat<s/i32>(w@move)", write, "    "));
    }

    // SPEC 15.6.4 ("a region that call fixed is read as the value the call fixed"), 15.3.6 ("a region without a candidate gives the candidate nothing"), 8.15.2: q.s is a, o or their meet in the cases where s or t is a
    // borrow, and has no candidate where neither is (two), or e0's region, without one, where s is an owner (form); there wy leaves at z by h.s and needs `y outlives z`. Labels, blind: .86 / .92 (1225-m-ru).
    [Theory]
    [InlineData("two-v", CallOriginRelationTest.WaitsPick + "func mk<s/T, t/U>(v: s/T during a0, vo: t/U during a0) -> Option<D during q0>\n    s is owner or ref\n    t is owner or ref\n    origin a0 outlives q0\n    return .None\nfunc f<s/T, t/U>(wv: s/i32 during a, wo: t/i32 during o, wy: ref/i32 during y, wz: ref/i32 during z, wk: Option<ref/(s/i32 during a) during z>, wl: Option<ref/(t/i32 during o) during z>) -> Option<ref/i32 during z>\n    s is owner or ref\n    t is owner or ref\n    origin y outlives a\n    origin y outlives o\n#    let b: Option<D{q}> = mk(wv@move, wo@move)\n" + ReadEntries, "    origin y outlives z\n", "")]
    [InlineData("two-i", CallOriginRelationTest.WaitsPick + "func mk<s/T, t/U>(v: s/T during a0, vo: t/U during a0) -> Option<D during q0>\n    s is owner or ref\n    t is owner or ref\n    origin a0 outlives q0\n    return .None\nfunc f<s/T, t/U>(wv: s/i32 during a, wo: t/i32 during o, wy: ref/i32 during y, wz: ref/i32 during z, wk: Option<ref/(s/i32 during a) during z>, wl: Option<ref/(t/i32 during o) during z>) -> Option<ref/i32 during z>\n    s is owner or ref\n    t is owner or ref\n    origin y outlives a\n    origin y outlives o\n#    let b: Option<D{q}> = mk(wv@move, wo@move)\n" + ReadEntries, "", "UnprovenOriginRelation_Kd: return d()")]
    [InlineData("form-v", CallOriginRelationTest.WaitsPick + "func mk<s/T>(v: s/T during a0, vo: Option<ref/i32 during a0>) -> Option<D during q0>\n    s is owner or ref\n    origin a0 outlives q0\n    return .None\nfunc f<s/T>(wv: s/i32 during a, wy: ref/i32 during y, wz: ref/i32 during z, wk: Option<ref/(s/i32 during a) during z>) -> Option<ref/i32 during z>\n    s is owner or ref\n    origin y outlives a\n#    let e0: Option<ref/i32> = .None\n    let b: Option<D{q}> = mk(wv@move, e0)\n" + ReadEntries, "    origin y outlives z\n", "")]
    [InlineData("form-i", CallOriginRelationTest.WaitsPick + "func mk<s/T>(v: s/T during a0, vo: Option<ref/i32 during a0>) -> Option<D during q0>\n    s is owner or ref\n    origin a0 outlives q0\n    return .None\nfunc f<s/T>(wv: s/i32 during a, wy: ref/i32 during y, wz: ref/i32 during z, wk: Option<ref/(s/i32 during a) during z>) -> Option<ref/i32 during z>\n    s is owner or ref\n    origin y outlives a\n#    let e0: Option<ref/i32> = .None\n    let b: Option<D{q}> = mk(wv@move, e0)\n" + ReadEntries, "", "UnprovenOriginRelation_Kd: return d()")]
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
