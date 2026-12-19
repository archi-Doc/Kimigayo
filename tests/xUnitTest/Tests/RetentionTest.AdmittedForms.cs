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
    [Theory]
    [InlineData("K is Copy", "i32", "K", true)]
    [InlineData("K is Equatable", "i32", "K", true)]
    [InlineData("K is PrimitiveInteger", "i32", "K", true)]
    [InlineData("K is PositionRange", "i32", "K", false)]
    [InlineData("K is PositionRange", "Option<i32>", "Option<K>", false)]
    [InlineData("K is PositionRange", "Range<i32, i32>", "K", true)]
    [InlineData("K is PositionRange", "string", "K", false)]
    [InlineData("K is PositionRange or Copy", "i32", "K", true)]
    [InlineData("J is PrimitiveInteger\n    K is Position", "J", "K", true)]
    [InlineData("s is ref or owner", "i32", "s/K during b", true)]
    [InlineData("s is ref", "i32", "s/K during b", false)]
    [InlineData("s is ref or owner", "i32", "s/Array<i32> during b", false)]
    [InlineData("s is ref or owner", "Array<i32>", "s/Array<i32> during b", true)]
    [InlineData("s is ref or owner", "Option<i32>", "Option<s/Array<i32> during b>", false)]
    public void APremiseAdmitsItsBindings(string premise, string kept, string held, bool keeps)
    {
        var named = (string.Empty, "pick(values@follow[0]@ref, k)");
        var unseen = ($"locate: (ref/{kept}) -> ref/({held}), ", "locate(values@follow[0]@ref)");
        foreach (var (callee, call) in premise.StartsWith('s') ? [named] : new[] { named, unseen })
        {
            var program = $"func pick<T, X>(x: ref/X during q, y: ref/T during q) -> ref/T during q => y\nfunc g<J, K, s/S>({callee}values: uniq/Array<{kept}>, k: ref/({held}) during v)\n" +
                $"    J is Owned\n    K is Owned\n    S is Owned\n    {premise}\n    let r = {call}\n";
            if (keeps)
            {
                InBothOrders(program, "values@follow = []");
            }
            else
            {
                Assert.Equal(string.Empty, Ordered(program, "values@follow = []", "see(r)", "    "));
            }
        }
    }

    // A closed Contract that the calling member or its conformance block states of its Type's parameter excludes the binding there too (SPEC 8.3, 8.7.5).
    [Theory]
    [InlineData("    public func g(self: ref/Self, values: uniq/Array<i32>)\n        K is PositionRange\n", "        ")]
    [InlineData("    Self is Gs when K is PositionRange\n        public func g(self: ref/Self, values: uniq/Array<i32>)\n", "            ")]
    public void APremiseOfTheCallingMemberIsRead(string member, string indent)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records("group P\n    public func pick<T>(x: ref/i32 during q, y: ref/T during q) -> ref/T during q => y\n    public func see<T>(t: ref/T) => ()\n" +
            "contract Gs\n    func g(self: ref/Self, values: uniq/Array<i32>)\nstruct W<K>\n    public var k: K\n    public init(k: K) => self.k = k@move\n" +
            $"{member}{indent}let r = P.pick(values@follow[0]@ref, self.k@ref)\n{indent}values@follow = [1]\n{indent}P.see(r)\npublic func main() => ()\n"));

    // The ways out: an argument of its own Origin, written or elided, is not kept.
    [Theory]
    [InlineData("func pick<T>(x: ref/i32 during p, y: ref/T during q) -> ref/T during q => y\n" + ForK + "    let r = pick" + OfValues)]
    [InlineData("struct Table<V>\n    public let v: V\n    public init(v: V) => self.v = v@move\n    public func get(self: ref/Self, x: ref/i32) -> ref/V during self => self.v@ref\nfunc g<K>(values: uniq/Array<i32>, t: ref/Table<K>)\n    let r = t.get(values@follow[0]@ref)\n")]
    public void AnArgumentOfAnotherOriginIsNotKept(string program) => Assert.Equal(string.Empty, Ordered(program, "values@follow = [1]", "see(r)", "    "));

    private static string Ordered(string program, string first, string last, string indent)
        => MirBorrowsTest.Records($"func see<T>(t: ref/T) => ()\n{program}{indent}{first}\n{indent}{last}\npublic func main() => ()\n");

    private static void InBothOrders(string program, string write = "values@follow = [1]", string indent = "    ")
    {
        var use = program.Contains("    var r", StringComparison.Ordinal) ? "see(r@ref)" : "see(r)";
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Ordered(program, write, use, indent));
        Assert.Equal(string.Empty, Ordered(program, use, write, indent));
    }
}
