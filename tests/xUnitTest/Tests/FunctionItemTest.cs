// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class FunctionItemTest
{
    // Two Types of `I` with unequal Items: a premise `T is B` makes `T.Item` i32 (SPEC 8.2.3), which the T of another scope need not be.
    internal const string TwoItems = "contract I\n    associate Item\nstruct A\n    Self is I\n    associate Item is string\n    public init() => ()\n" +
        "struct B\n    Self is I\n    associate Item is i32\n    public init() => ()\n";

    private const string Need = "func need<T>(x: T) -> i32\n    T is Owned\n    return 0\n";

    // A Container body never sees a document-local function (SPEC 6.1.1, 9.5), so a struct's members reach `need` through a group.
    private const string GroupNeed = "group N\n    public func need<T>(x: T) -> i32\n        T is Owned\n        return 0\n";

    // `S<T>` whose member `pk` is a function of S's own instance.
    private const string ItemField = GroupNeed + "struct S<T>\n    public func pk() -> i32 => 0\n    public init() => ()\n";

    // `S<T>` whose member `pk` names T in its signature.
    private const string ItemOfT = GroupNeed + "struct S<T>\n    public func pk(x: T) -> i32 => 0\n    public init() => ()\n";

    // `G`'s member `m` under its own premise `T is B`, and a member of `G` without it.
    private const string MemberUnderB = "struct G<T>\n    T is I\n    public func m<W>(x: W) -> W\n        T is B\n        return x@move\n";
    private const string Caller = "    public func go(x: Option<T.Item>, o: Option<i32>)\n";

    // A Contract nested in an Origin-bearing struct inherits its Origin (SPEC 6.1.3).
    private const string ViewC2 = "struct S {source}\n    public let v: ref/u8 during source\n    public init(v: ref/u8 during source) => self.v = v\n    public contract C2\n        func get(self: ref/Self) -> i32\n";

    [Theory]
    [InlineData("Local", "let f = inc\nlet g = f\nrequire f(40) + g(0) == 42 else => $abort(\"copy\")")]
    [InlineData("Tuple", "let pair = (inc, 40)\nrequire pair.0(pair.1) == 41 else => $abort(\"tuple\")")]
    [InlineData("Array", "let items = [inc, inc]\nrequire items[1](41) == 42 else => $abort(\"array\")")]
    [InlineData("Borrow", "let f = inc\nlet r = f@ref\nrequire r(41) == 42 else => $abort(\"borrow\")")]
    [InlineData("Erase", "let f = inc\nlet erased: (i32) -> i32 = f\nrequire erased(40) + f(0) == 42 else => $abort(\"erase\")")]
    [InlineData("EraseArgument", "func apply(f: (i32) -> i32) -> i32 => f(41)\nlet f = inc\nrequire apply(f) == 42 else => $abort(\"argument\")")]
    [InlineData("Capture", "let f = inc\nlet closure = func [f] (v: i32) -> i32 => f(v)\nlet erased: (i32) -> i32 = closure\nrequire erased(41) == 42 and closure(40) == 41 else => $abort(\"capture\")")]
    [InlineData("Option", "let item = inc\nlet option = Option.Some(item)\nmatch option\n    .Some(let f) => require f(41) == 42 else => $abort(\"option\")\n    .None => $abort(\"none\")")]
    [InlineData("Iteration", "let items = [inc, inc]\nvar total = 0\nfor f in items@move\n    total += f(20)\nrequire total == 42 else => $abort(\"iteration\")")]
    [InlineData("Default", "func answer(value: i32 = 41) -> i32 => value + 1\nlet f = answer\nrequire f(41) == 42 else => $abort(\"explicit input\")")]
    [InlineData("SharedInput", "func read(value: ref/i32) -> i32 => value + 1\nlet f = read\nlet value = 41\nrequire f(value@ref) == 42 else => $abort(\"input\")")]
    [InlineData("Aggregate", "func sum(value: (i32, i32)) -> (i32, i32) => (value.0 + 1, value.1)\nlet f = sum\nlet result = f((40, 2))\nrequire result.0 == 41 and result.1 == 2 else => $abort(\"aggregate\")")]
    [InlineData("Qualified", "group G\n    public func answer(value: i32) -> i32 => value + 1\nlet f = G.answer\nrequire f(41) == 42 else => $abort(\"qualified\")")]
    public void StoredItemsKeepTheirDeclarationAndCopySemantics(string name, string body)
    {
        var source = "func inc(value: i32) -> i32 => value + 1\n" + body;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("FunctionItem" + name, source, string.Empty);
    }

    [Fact]
    public void DifferentDeclarationsHaveDifferentItemTypes()
    {
        var c = MinimalEmissionTest.Analyze("func first() => ()\nfunc second() => ()\nlet a = first\nlet b = second\nlet c = first");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var variables = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().ToArray();
        Assert.NotSame(variables[0].SymbolOf()!.Type, variables[1].SymbolOf()!.Type);
        Assert.Same(variables[0].SymbolOf()!.Type, variables[2].SymbolOf()!.Type);
    }

    [Theory]
    [InlineData("let x: i32 = inc")]
    [InlineData("func g() -> i32 => inc")]
    [InlineData("let b = inc == inc")]
    [InlineData("let f = inc\nlet r = f(value: 1)")]
    [InlineData("let f = inc\nlet r = f()")]
    [InlineData("let f = inc\nlet r = f<i32>(1)")]
    [InlineData("let f = inc\nlet bad: (bool) -> i32 = f")]
    [InlineData("let f = inc\nlet bad: (i32) -> i32 = f@ref")]
    public void ItemsDoNotInventConversionsLabelsDefaultsOrTypeParameters(string body)
    {
        var c = MinimalEmissionTest.Analyze("func inc(value: i32 = 41) -> i32 => value + 1\n" + body);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 15.3.4 (last bullet), 15.2.3, 8.15 (PLAN G826): an Item is Owned when what its call signature names, as instantiated, is:
    // an enclosing Origin (a parameter's, a meet's, a local's) or Type parameter that the signature
    // names anywhere (a parameter, the result, a Function Type parameter) and that is not proven static or Owned fails at the use, also
    // through a generic call, an Option or a forwarding function (o1blk was accepted). An erasure asks nothing
    // of an Item, and the required Function Type states the signature (SPEC 7.7.4; DECISIONS R7-M595; o8era, o8eraT, e4hide and its
    // Closure twin e5hidec are valid). A
    // nested function's own Type parameter bound to a Function Type is never an inherited atom (x3fnnest). The function sits in an inner
    // block (G811's limit covers one written directly in the body).
    [Theory]
    [InlineData("o1blk", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("o1vblk", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        let f = pk\n        return need(f)\n    return 0\n", "need(f)")]
    [InlineData("o1tup", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return need((pk, 1))\n    return 0\n", "need((pk, 1))")]
    [InlineData("o1res", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk() -> Option<ref/u8 during a> => .None\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("o1deep", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func q() -> i32\n            if true\n                func pk(x: ref/u8 during a) -> i32 => 0\n                return need(pk)\n            return 0\n        return q()\n    return 0\n", "need(pk)")]
    [InlineData("o2genblk", "func h<T>(x: ref/T) -> i32\n    if true\n        func pk(y: T) -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("o3rel", "func h(anchor0: ref/u8 during a) -> i32\n    origin a outlives static\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("o4own", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during c) -> ref/u8 during c => x\n        return need(pk)\n    return 0\n", null)]
    [InlineData("o2genok", "func h<T>(x: ref/T) -> i32\n    T is Owned\n    if true\n        func pk(y: T) -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("o8era", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        let g: (ref/u8 during a) -> i32 = pk\n        return g(anchor0)\n    return 0\n", null)]
    [InlineData("a4idres", "func id<T>(x: T) -> T => x@move\nfunc h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return need(id(pk))\n    return 0\n", "need(id(pk))")]
    [InlineData("a6opt", "func wrap<T>(x: T) -> Option<T> => .Some(x@move)\nfunc h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return need(wrap(pk))\n    return 0\n", "need(wrap(pk))")]
    [InlineData("a7genpass", "func fwd<F>(f: F) -> i32\n    F is Owned\n    return need(f@move)\nfunc h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return fwd(pk)\n    return 0\n", "fwd(pk)")]
    [InlineData("a8Tcopy", "func h<T>(x: ref/T) -> i32\n    T is Copy\n    if true\n        func pk(y: T) -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("a10Tres", "func h<T>(x: ref/T) -> i32\n    if true\n        func pk() -> Option<T> => .None\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("x6meet", "func h(anchor0: ref/u8 during a, anchor1: ref/u8 during b) -> i32\n    if true\n        func pk(x: ref/u8 during (a and b)) -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("y1fnsig", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(f: (ref/u8 during a) -> i32) -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("y3fnsigT", "func h<T>(x: ref/T) -> i32\n    if true\n        func pk(f: (T) -> i32) -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("o8eraT", "func h<T>(x: T) -> i32\n    if true\n        func pk(y: T) -> i32 => 0\n        let g: (T) -> i32 = pk\n        return g(x@move)\n    return 0\n", null)]
    [InlineData("e4hide", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        let g: (ref/u8 during static) -> i32 = pk\n        return need(g@move)\n    return 0\n", null)]
    [InlineData("e5hidec", "func h(anchor0: ref/u8 during a) -> i32\n    let g: (ref/u8 during static) -> i32 = func (x: ref/u8 during a) -> i32 => 0\n    return need(g@move)\n", null)]
    [InlineData("x3fnnest", "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk<U>(y: U) -> i32 => 0\n        return need(pk<(ref/u8) -> i32>)\n    return 0\n", null)]
    public void AnItemIsOwnedOnlyWhenWhatItsSignatureNamesIs(string id, string body, string? at)
        => AssertOwnedRecord(id, Need + body + "public func main() -> () => ()\n", at);

    // SPEC 15.3.4 (PLAN G230 (A), R7-O3 O3-A; BU-56's and D-990's interims removed, Q13): a nested function's written Origin naming an
    // enclosing local (`during r`), for a `let` local as for a `var` one, names that local's region, a fixed Origin of the nested function
    // through its declaring body. y5local (invalid: pk is not Owned) keeps its Owned record alone, at the call as o1blk's, as its `var`
    // twin; y5ok2 (valid, 10.8: r read at the call is its value) is accepted. An unannotated local's Origin (D-990): a parameter and a
    // result bind alike (d990par, d990parv, d990let, d990var, d990nocall: valid, accepted; d990inv, p outlives r's region in pick: valid
    // too, r being a `let` local whose region is a fixed Origin equal to p there, SPEC 15.6.5; PLAN G2514: V by the blind label, refused
    // before); a non-borrow local keeps its InvalidOriginBinding_Kd in either slot (d990nbp, d990nbr: SPEC 15.2.1); an
    // Origin the header binds is accepted (d990ctl).
    [Theory]
    [InlineData("y5local", "func h(anchor0: ref/u8 during a) -> i32\n    let r: ref/u8 = anchor0\n    if true\n        func pk(x: ref/u8 during r) -> i32 => 0\n        return need(pk)\n    return 0\n", "UnprovenConstraint_Kd need(pk)")]
    [InlineData("y5localv", "func h(anchor0: ref/u8 during a) -> i32\n    var r: ref/u8 = anchor0\n    if true\n        func pk(x: ref/u8 during r) -> i32 => 0\n        return need(pk)\n    return 0\n", "UnprovenConstraint_Kd need(pk)")]
    [InlineData("y5ok2", "func h(anchor0: ref/u8 during a) -> i32\n    let r: ref/u8 = anchor0\n    func pk(x: ref/u8 during r) -> i32 => 0\n    return pk(r)\n", "")]
    [InlineData("d990let", "func f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during r) -> ref/i32 during r => v\n    let w = pick(r)\n    return w@follow\n", "")]
    [InlineData("d990var", "func f(p: ref/i32) -> i32\n    var r = p\n    func pick(v: ref/i32 during r) -> ref/i32 during r => v\n    let w = pick(r)\n    return w@follow\n", "")]
    [InlineData("d990nocall", "func f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during r) -> ref/i32 during r => v\n    return 0\n", "")]
    [InlineData("d990inv", "func f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during p) -> ref/i32 during r => v\n    return 0\n", "")] // PLAN G2514, V by the blind label
    [InlineData("d990par", "func f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during r) -> i32 => v@follow\n    let w = pick(r)\n    return w\n", "")]
    [InlineData("d990parv", "func f(p: ref/i32) -> i32\n    var r = p\n    func pick(v: ref/i32 during r) -> i32 => v@follow\n    let w = pick(r)\n    return w\n", "")]
    [InlineData("d990ctl", "func f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during p) -> ref/i32 during p => v\n    let w = pick(p)\n    return w@follow\n", "")]
    [InlineData("d990nbp", "func f(p: ref/i32) -> i32\n    let w = 1\n    func g(x: ref/i32 during w) -> i32 => 0\n    return 0\n", "InvalidOriginBinding_Kd w")]
    [InlineData("d990nbr", "func f(p: ref/i32) -> i32\n    let w = 1\n    func g(x: ref/i32) -> ref/i32 during w => x\n    return 0\n", "InvalidOriginBinding_Kd w")]
    public void ALocalsOriginInANestedSignatureIsTheInterimsLimit(string id, string body, string records)
        => Assert.Equal((id, records), (id, Records(Need + body + "public func main() -> () => ()\n")));

    // SPEC 15.2.3 ("for a callable ... OwnedOrigins of the input and result Types of its call signature as instantiated"), 15.3.4, 3.5
    // (PLAN G826, G2986; DECISIONS R7-M595): an Item's Owned parts are the Types and Origins its call signature names, an enclosing
    // body's included (an enclosing struct's Type parameter or Origin for a function in a method's block: x8bstructT, x10bstructS),
    // never an argument it does not name (m1memberUnused), never its own Constraint set's slot, which it quantifies (b8setk); a
    // projection there counts by its subject (p1projgen, r2reqok, p7selfreq); Copy reads no Origin (a1copy). SPEC 7.7.4 ("a Function
    // Item has none"): an Item's erasure asks nothing of its arguments or of its Contract's inherited Origins (q1era2, w3era, w6unusedera,
    // w9eraneed, w12setform). A root function's Item read in a generic body holds none of the body's (k22btop).
    [Theory]
    [InlineData("a1copy", "func needc<T>(x: T) -> i32\n    T is Copy\n    return 0\nfunc h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return needc(pk)\n    return 0\n", null)]
    [InlineData("a2copyown", "func needco<T>(x: T) -> i32\n    T is Copy and Owned\n    return 0\nfunc h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return needco(pk)\n    return 0\n", "needco(pk)")]
    [InlineData("q1era2", "contract Pick<A, B>\n    func pick(self: ref/Self, a: ref/A, b: ref/B) -> i32\nfunc r<T, U>(x: ref/T, u: ref/U, n: ref/i32) -> i32\n    T is Pick<i32, U> and Owned\n    let op: (ref/T, ref/i32, ref/U) -> i32 = T.pick\n    return op(x, n, u)\n", null)]
    [InlineData("p1projgen", Need + "contract Source\n    associate Item\nfunc pk<T>(x: ref/T) -> Option<T.(Source).Item>\n    T is Source\n    return .None\nfunc h<T>(x: ref/T) -> i32\n    T is Source and Owned\n    return need(pk<T>)\n", null)]
    [InlineData("r2reqok", Need + "func r<T, U>(x: ref/T, y: ref/U) -> i32\n    T is Addable<U> and Owned\n    U is Owned\n    return need(T.added)\n", null)]
    [InlineData("p7selfreq", Need + "contract Maker\n    associate Out\n    func make(self: ref/Self) -> Option<Self.(Maker).Out>\nfunc r<T>(x: ref/T) -> i32\n    T is Maker and Owned\n    return need(T.make)\n", null)]
    [InlineData("b8setk", Need + "contract Source\n    associate Item\nstruct Cursor {at}\n    Self is Source\n    associate Item is i32\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\nstruct Src\n    Self is Source\n    associate Item is i32\nfunc f<T>(v: ref/T, x: ref/i32 during k.at) -> i32\n    T is Source\n    T.(Source).Item is (Cursor{k}).Item\n    return 0\nfunc h() -> i32 => need(f<Src>)\n", null)]
    [InlineData("x1fnarg", Need + "func pk<U>(y: U) -> i32 => 0\nfunc h() -> i32 => need(pk<(ref/u8) -> i32>)\n", null)]
    [InlineData("x4assocfn", Need + "contract Source\n    associate Item\nstruct Src\n    Self is Source\n    associate Item is (ref/u8) -> i32\nfunc pk<T>(x: ref/T) -> Option<T.(Source).Item>\n    T is Source\n    return .None\nfunc h() -> i32 => need(pk<Src>)\n", null)]
    [InlineData("w6unusedera", ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    T is (S during a).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return op(x)\n", null)]
    [InlineData("w7unuseraok", ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    origin a outlives static\n    T is (S during a).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return op(x)\n", null)]
    [InlineData("x8bstructT", GroupNeed + "struct Box<T>\n    var v: T\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk(y: T) -> i32 => 0\n            return N.need(pk)\n        return 0\n", "N.need(pk)")]
    [InlineData("x10bstructS", GroupNeed + "struct View {s}\n    public let r: ref/u8 during s\n    public init(r: ref/u8 during s) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk(y: ref/u8 during s) -> i32 => 0\n            return N.need(pk)\n        return 0\n", "N.need(pk)")]
    [InlineData("x2fnoptarg", Need + "func pk<U>(y: Option<U>) -> i32 => 0\nfunc h() -> i32 => need(pk<(ref/u8) -> i32>)\n", null)]
    [InlineData("w3era", "struct S {source}\n    public let v: ref/u8 during source\n    public init(v: ref/u8 during source) => self.v = v\n    public contract C\n        func read(self: ref/Self, x: ref/u8 during source) -> i32\nfunc r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    T is (S during a).C and Owned\n    let op: (ref/T, ref/u8 during a) -> i32 = T.read\n    return op(x, anchor)\n", null)]
    [InlineData("w9eraneed", Need + ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    T is (S during a).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return need(op@move)\n", null)]
    [InlineData("w12setform", ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    origin k.source == a\n    T is (S{k}).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return op(x)\n", null)]
    [InlineData("A13 k22btop", Need + "func top() -> i32 => 0\nfunc h<T>(t: T) -> i32\n    return need(top)\n", null)]
    [InlineData("A13 m1memberUnused", GroupNeed + "struct B2<T>\n    public func mk() -> i32 => 0\ngroup U\n    public func use<T>(t: T) -> i32\n        return N.need(B2<T>.mk)\n", null)]
    public void AnItemsOwnedPartsAreWhatItsSignatureNames(string id, string program, string? at)
        => AssertOwnedRecord(id, program + "public func main() -> () => ()\n", at);

    // SPEC 6.1.1, 15.3.4, 15.2.3 (PLAN G826, the review's N12): a root function lies in the execution scope with the top-level bindings, so
    // its Item inherits a top-level local's Origin that its signature names (z1toplocal was accepted); one with per-call Origins only is
    // Owned. The top-level code is the startup body, without a `main`.
    [Theory]
    [InlineData("z1toplocal", "func top(x: ref/u8 during r) -> i32 => 0\n", "need(top)")]
    [InlineData("z2toplocalok", "func top(x: ref/u8) -> i32 => 0\n", null)]
    public void ARootFunctionsItemInheritsTheExecutionScopesOrigins(string id, string function, string? at)
        => AssertOwnedRecord(id, Need + "var cell: u8 = 1\nlet r = cell@ref\n" + function + "let n = need(top)\n", at);

    // SPEC 15.2.3, 7.7.4 ("no argument of the callable or of a declaration around it"), 6.1.3 (PLAN G826b, G2986; the owner's O-1112
    // question 1 (A), which supersedes O-249 Q4 (a); DECISIONS R7-M595): an Item of a function nested in a body is Owned, and erased,
    // whatever its enclosing parameters are, where its signature names none of them: a generic slot of the functions enclosing its
    // body, the nearest enclosing Container's generic and Origin slots, two levels and through a Closure body too, and an enclosing
    // function's Origin (k13fnorigin). A signature that names one: AnItemIsOwnedOnlyWhenWhatItsSignatureNamesIs.
    [Theory]
    [InlineData("j09bunused", Need + "func h<T>(t: T) -> i32\n    if true\n        func pk() -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("j14bunused", "func h<T>(t: T) -> i32\n    if true\n        func pk(v: i32) -> i32 => v\n        let e: (i32) -> i32 = pk\n        return e(0)\n    return 0\n", null)]
    [InlineData("j18callableowned", "func callOwned<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    F is Owned\n    return f()\nfunc h<T>(t: T) -> i32\n    if true\n        func pk() -> i32 => 0\n        return callOwned(pk)\n    return 0\n", null)]
    [InlineData("A3 j18own", "func callOwned<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    F is Owned\n    return f()\nfunc h<T>(t: T) -> i32\n    T is Owned\n    if true\n        func pk() -> i32 => 0\n        return callOwned(pk)\n    return 0\n", null)]
    [InlineData("j21genmethod", GroupNeed + "struct B2<T>\n    public func m() -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", null)]
    [InlineData("A6 k10methodok", GroupNeed + "struct B2<T>\n    T is Owned\n    public func m() -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", null)]
    [InlineData("k01own", Need + "func h<T>(t: T) -> i32\n    T is Owned\n    if true\n        func pk() -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("k02eraseown", "func h<T>(t: T) -> i32\n    T is Owned\n    if true\n        func pk(v: i32) -> i32 => v\n        let e: (i32) -> i32 = pk\n        return e(0)\n    return 0\n", null)]
    [InlineData("k06twoq", Need + "func h() -> i32\n    if true\n        func q<U>(u: U) -> i32\n            if true\n                func pk() -> i32 => 0\n                return need(pk)\n            return 0\n        return q(1)\n    return 0\n", null)]
    [InlineData("k09genfnok", Need + "func h<T, U>(t: T, u: U) -> i32\n    T is Owned\n    U is Owned\n    if true\n        func pk(x: T) -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("k08genfn", Need + "func h<T, U>(t: T, u: U) -> i32\n    T is Owned\n    if true\n        func pk(x: T) -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("k11slot", GroupNeed + "struct C2 {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", null)]
    [InlineData("A8 k12plainok", GroupNeed + "struct C2\n    public let r: i32\n    public init(r: i32) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", null)]
    [InlineData("k13fnorigin", Need + "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk() -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("k16eraslot", "struct C2 {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk(x: ref/i32 during s) -> i32 => 0\n            let e: (ref/i32 during s) -> i32 = pk\n            return 0\n        return 0\n", null)]
    [InlineData("k20deep", GroupNeed + "struct Outer<T>\n    public struct Inner\n        public let n: i32\n        public init(n: i32) => self.n = n\n        public func m(self: ref/Self) -> i32\n            if true\n                func pk() -> i32 => 0\n                return N.need(pk)\n            return 0\n", null)]
    [InlineData("A7 k20deepok", GroupNeed + "struct Outer<T>\n    T is Owned\n    public struct Inner\n        public let n: i32\n        public init(n: i32) => self.n = n\n        public func m(self: ref/Self) -> i32\n            if true\n                func pk() -> i32 => 0\n                return N.need(pk)\n            return 0\n", null)]
    [InlineData("k23clobody", Need + "func h<T>(t: T) -> i32\n    let c = func () -> i32\n        if true\n            func pk() -> i32 => 0\n            return need(pk)\n        return 0\n    return c()\n", null)]
    [InlineData("A9 k23clobodyok", Need + "func h<T>(t: T) -> i32\n    T is Owned\n    let c = func () -> i32\n        if true\n            func pk() -> i32 => 0\n            return need(pk)\n        return 0\n    return c()\n", null)]
    [InlineData("v12cloarg", Need + "func apply<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    return f()\nfunc h() -> i32\n    let r = apply(func () -> i32\n        if true\n            func pk() -> i32 => 0\n            return need(pk)\n        return 0\n    )\n    return r\n", null)]
    [InlineData("v12g", "func apply<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    return f()\nfunc h() -> i32\n    let r = apply(func () -> i32\n        if true\n            func pk(v: i32) -> i32 => v\n            let e: (i32) -> i32 = pk\n            return e(0)\n        return 0\n    )\n    return r\n", null)]
    [InlineData("v12i", "group N\n    public func need<T>(v: T) -> i32\n        T is Owned\n        return 0\n    public func apply<F>(f: F) -> i32\n        F is Callable<() -> i32>\n        return f()\nstruct P\n    public func m() -> i32\n        let r = N.apply(func () -> i32\n            if true\n                func pk() -> i32 => 0\n                return N.need(pk)\n            return 0\n        )\n        return r\n", null)]
    public void AnItemOfANestedFunctionCountsNoUnnamedEnclosingParameter(string id, string program, string? at)
        => AssertOwnedRecord(id, program + "public func main() -> () => ()\n", at);

    // SPEC 3.2.1, 6.1.3, 15.2.3, 7.7.4 (PLAN G846, G856, G2986; the owner's O-1112 question 1 (A); DECISIONS R7-M595): a nested
    // definition's Type, a Closure Type or the Item of a function declared in a body, carries the instance it was formed in, and its
    // signature is read through it: a member function's Item, read through `S<A>`, counts A only where the signature names
    // T (n1 to n8, its invalid ones with A not Owned); one that names nothing is Owned, and erased, for every A, in S's own body with
    // S's T and for a captureless Closure in `h<T>` too (k18clo, k19cloera).
    [Theory]
    [InlineData("w2fieldItemT", ItemField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        let f = S<T>.pk\n        return N.need(f)\n", null)]
    [InlineData("w4fieldItemTok", ItemField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        T is Owned\n        let f = S<T>.pk\n        return N.need(f)\n", null)]
    [InlineData("w5fieldItemI32", ItemField + "group U\n    public func use(s: ref/S<i32>) -> i32\n        let f = S<i32>.pk\n        return N.need(f)\n", null)]
    [InlineData("w6fieldItemErase", ItemField + "group U\n    public func use(s: ref/S<i32>) -> i32\n        let e: () -> i32 = S<i32>.pk\n        return e()\n", null)]
    [InlineData("w6bfieldItemEraseT", ItemField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        let e: () -> i32 = S<T>.pk\n        return e()\n", null)]
    [InlineData("w7innerTowned", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        T is Owned\n        return N.need(S<U>.pk)\n", null)]
    [InlineData("w8innerUowned", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        U is Owned\n        return N.need(S<U>.pk)\n", null)]
    [InlineData("w9innerself", ItemField + "    public func m(self: ref/Self) -> i32\n        T is Owned\n        return N.need(S<T>.pk)\n", null)]
    [InlineData("w9bselfT", ItemField + "    public func m(self: ref/Self) -> i32\n        return N.need(S<T>.pk)\n", null)]
    [InlineData("w10innererase", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        U is Owned\n        let e: () -> i32 = S<U>.pk\n        return e()\n", null)]
    [InlineData("w10binnereraseU", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        T is Owned\n        let e: () -> i32 = S<U>.pk\n        return e()\n", null)]
    [InlineData("o8eraT", "func h<T>(x: ref/T during a, o: ref/T during b) -> i32\n    origin b outlives a\n    if true\n        func pk(y: ref/T during a) -> i32 => 0\n        let f: (ref/T during b) -> i32 = pk\n        return f(o)\n    return 0\n", null)]
    [InlineData("w3localItem", GroupNeed + "func h<T>(t: T) -> i32\n    T is Owned\n    let f = func ()\n        func pk() -> i32 => 0\n        return pk\n    return N.need(f())\n", null)]
    [InlineData("w3blocalItemT", GroupNeed + "func h<T>(t: T) -> i32\n    let f = func ()\n        func pk() -> i32 => 0\n        return pk\n    return N.need(f())\n", null)]
    [InlineData("k18clo", GroupNeed + "func h<T>(t: T) -> i32\n    let c = func () -> i32 => 0\n    return N.need(c)\n", null)]
    [InlineData("k18clook", GroupNeed + "func h<T>(t: T) -> i32\n    T is Owned\n    let c = func () -> i32 => 0\n    return N.need(c)\n", null)]
    [InlineData("B3 k24clonongen", GroupNeed + "func h(t: i32) -> i32\n    let c = func () -> i32 => 0\n    return N.need(c)\n", null)]
    [InlineData("k19cloera", "func h<T>(t: T) -> i32\n    let c = func (v: i32) -> i32 => v\n    let e: (i32) -> i32 = c\n    return e(0)\n", null)]
    [InlineData("k19cloeraok", "func h<T>(t: T) -> i32\n    T is Owned\n    let c = func (v: i32) -> i32 => v\n    let e: (i32) -> i32 = c\n    return e(0)\n", null)]
    [InlineData("n1itemSigT", ItemOfT + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        let f = S<T>.pk\n        return N.need(f)\n", "N.need(f)")]
    [InlineData("n2itemSigTok", ItemOfT + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        T is Owned\n        let f = S<T>.pk\n        return N.need(f)\n", null)]
    [InlineData("n3itemSigI32", ItemOfT + "group U\n    public func use(s: ref/S<i32>) -> i32\n        return N.need(S<i32>.pk)\n", null)]
    [InlineData("n4itemSigRef", ItemOfT + "group U\n    public func use(r: ref/i32 during a) -> i32\n        return N.need(S<ref/i32 during a>.pk)\n", "N.need(S<ref/i32 during a>.pk)")]
    [InlineData("n5localItemSigT", GroupNeed + "func h<T>(t: T) -> i32\n    let f = func ()\n        func pk(x: T) -> i32 => 0\n        return pk\n    return N.need(f())\n", "N.need(f())")]
    [InlineData("n6localItemSigTok", GroupNeed + "func h<T>(t: T) -> i32\n    T is Owned\n    let f = func ()\n        func pk(x: T) -> i32 => 0\n        return pk\n    return N.need(f())\n", null)]
    [InlineData("n7cloSigT", GroupNeed + "func h<T>(t: T) -> i32\n    let c = func (x: T) -> i32 => 0\n    return N.need(c)\n", "N.need(c)")]
    [InlineData("n8innerSigT", ItemOfT + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        T is Owned\n        return N.need(S<U>.pk)\n", "N.need(S<U>.pk)")]
    public void ANestedDefinitionsSignatureIsReadThroughItsInstance(string id, string program, string? at)
        => AssertOwnedRecord(id, program + "public func main() -> () => ()\n", at);

    // SPEC 7.7.4 ("The environment of a Closure is its captures; a Function Item has none"; PLAN G2986; the owner's O-1112 question 1 (A);
    // DECISIONS R7-M595): an erased function value counts what it holds, no parameter around it: a comparison held by a generic struct
    // (q1, q2), a function made in a struct with an Origin (q3) or from a Constraint alone (q4). A capture that holds T counts (q5-keeps-i), a
    // captured Function value or Item holds nothing (rev-cap-v, u3-cap-item-v) and a captured Closure what it captures (u3-cap-closure). The one
    // form lost: `run(Table<ref/i32 during r>.label)` is ambiguous between `run` of a Function Type and `run<F>` (SPEC 10.4), as of a
    // `Table<i32>` (ovl-fin); a local of the Function Type chooses the first (ovl-way-v).
    [Theory]
    [InlineData("q1-sorted", "struct Sorted<T>\n    T is Comparable\n    public var items: Array<T>\n    public var order: (ref/T, ref/T) -> i32 = func [] (a: ref/T, b: ref/T) -> i32 => a.compare(b)\n    public init(items: Array<T>) => self.items = items@move\npublic func main() => ()\n", "")]
    [InlineData("q1-sorted-names", "struct Sorted<T>\n    T is Comparable\n    T is Owned\n    public var items: Array<T>\n    public init(items: Array<T>) => self.items = items@move\npublic func main()\n    let one: i32 = 1\n    let s = Sorted.init([one@ref])\n", "UnprovenConstraint_Kd Sorted.init([one@ref])")]
    [InlineData("q1-sorted-owned", "struct Sorted<T>\n    T is Comparable\n    T is Owned\n    public var items: Array<T>\n    public var order: (ref/T, ref/T) -> i32 = func [] (a: ref/T, b: ref/T) -> i32 => a.compare(b)\n    public init(items: Array<T>) => self.items = items@move\npublic func main() => ()\n", "")]
    [InlineData("q2-table-typed", "struct Memo<F>\n    let rank: F\n    public var last: i32 = 0\n    public init(rank: F) => self.rank = rank@move\n    public func of<T>(self: uniq/Self, value: ref/T) -> i32\n        F is Callable<(ref/T) -> i32>\n        self.last = self.rank(value)\n        return self.last\nstruct Table<T>\n    T is Comparable\n    public var pivot: T\n    public var ranks: Memo<(ref/T) -> i32> = Memo.init(func [] (a: ref/T) -> i32 => a.compare(a))\n    public init(pivot: T) => self.pivot = pivot@move\n    public func rank(self: uniq/Self) -> i32 => self.ranks.of(self.pivot@ref)\npublic func main()\n    var t = Table.init(7)\n    Console.writeLine(\"\\(t.rank())\")\n", "")]
    [InlineData("q3-func-rule", "func isShort(text: ref/string during q) -> (i32) -> bool => func [] (n) => n < 80\npublic func main() => ()\n", "")]
    [InlineData("q3-page-rule", "struct Page {q}\n    public let text: ref/string during q\n    public init(text: ref/string during q) => self.text = text\n    public func isShort(self: ref/Self) -> (i32) -> bool => func [] (n) => n < 80\npublic func main() => ()\n", "")]
    [InlineData("q4-named-clo", "contract Named\n    func label() -> i32\nfunc labeler<T>(x: ref/T) -> () -> i32\n    T is Named\n    return func [] () => T.label()\npublic func main() => ()\n", "")]
    [InlineData("q4-named-fn", "contract Named\n    func label() -> i32\nfunc labeler<T>(x: ref/T) -> () -> i32\n    T is Named\n    return T.label\npublic func main() => ()\n", "")]
    [InlineData("q5-keeps-i", "contract Reads\n    func read(self: ref/Self) -> i32\nfunc later<T>(x: T) -> () -> i32\n    T is Reads\n    return func [x@move] () => x.read()\npublic func main() => ()\n", "UnprovenConstraint_Kd func [x@move] () => x.read()")]
    [InlineData("rev-cap-v", "func reversed<T>(order: (ref/T, ref/T) -> i32) -> (ref/T, ref/T) -> i32\n    return func [order@move] (a: ref/T, b: ref/T) -> i32 => order(b, a)\nfunc byValue(a: ref/i32, b: ref/i32) -> i32 => a@follow - b@follow\npublic func main()\n    let x: i32 = 3\n    let y: i32 = 5\n    let f = reversed<i32>(byValue)\n    let r = f(x@ref, y@ref)\n    Console.writeLine(\"\\(r > 0)\")\n", "")]
    [InlineData("u3-cap-closure-v", "func twice<T>(mark: ref/T, n: i32) -> (i32) -> i32\n    let add = func [n] (v: i32) -> i32 => v + n\n    return func [add] (v: i32) -> i32 => add(v) * 2\npublic func main()\n    let k: i32 = 5\n    let f = twice(k@ref, 1)\n    Console.writeLine(\"\\(f(2))\")\n", "")]
    [InlineData("u3-cap-closure-i", "contract Reads\n    func read(self: ref/Self) -> i32\nfunc later<T>(x: ref/T) -> () -> i32\n    T is Reads\n    let read = func [x] () -> i32 => x.read()\n    return func [read] () -> i32 => read()\npublic func main() => ()\n", "UnprovenConstraint_Kd func [read] () -> i32 => read()")]
    [InlineData("u3-cap-item-v", "contract Named\n    func label() -> i32\nstruct Lens {q}\n    Self is Named\n    public let at: ref/i32 during q\n    public init(at: ref/i32 during q) => self.at = at\n    public func label() -> i32 => 4\nfunc labeler<T>(x: ref/T) -> () -> i32\n    T is Named\n    let name = T.label\n    return func [name] () -> i32 => name() + 1\npublic func main()\n    let n: i32 = 7\n    let lens = Lens.init(n@ref)\n    let f = labeler(lens@ref)\n    Console.writeLine(\"\\(f())\")\n", "")]
    [InlineData("ovl-fin", "group Runs\n    public func run(f: () -> i32) -> i32 => f()\n    public func run<F>(f: F) -> i32\n        F is Callable<() -> i32>\n        return f() + 100\nstruct Table<T>\n    public var pivot: T\n    public init(pivot: T) => self.pivot = pivot@move\n    public func label() -> i32 => 5\npublic func main()\n    let n: i32 = 7\n    let r = n@ref\n    let t = Table.init(r)\n    Console.writeLine(\"\\(Runs.run(Table<ref/i32 during r>.label))\")\n", "AmbiguousBinding_Kd Runs.run(Table<ref/i32 during r>.label)")]
    [InlineData("ovl-way-v", "group Runs\n    public func run(f: () -> i32) -> i32 => f()\n    public func run<F>(f: F) -> i32\n        F is Callable<() -> i32>\n        return f() + 100\nstruct Table<T>\n    public var pivot: T\n    public init(pivot: T) => self.pivot = pivot@move\n    public func label() -> i32 => 5\npublic func main()\n    let n: i32 = 7\n    let r = n@ref\n    let t = Table.init(r)\n    let f: () -> i32 = Table<ref/i32 during r>.label\n    Console.writeLine(\"\\(Runs.run(f@move))\")\n", "")]
    public void AnErasedFunctionValueCountsWhatItHolds(string id, string program, string records)
        => Assert.Equal((id, records), (id, Records(program)));

    // SPEC 15.2.3 (its item for a callable and "Unresolved projections"; PLAN G2986; DECISIONS R7-M595): `Owned` of a callable's own Type counts what
    // its call signature names, never what the signature itself quantifies (u8-item-own-v), its relation clauses' fixed Origins included
    // (u8-item-rel-i). A Function Item formed in its own body with that body's Origin as an argument names a fixed one (x01-ownbody). A projection
    // there is proven by its own proof (lost-prj) or by its subject's Origins and its own (clo-i; twice-v, a projection of a projection), also in a stored Function Type
    // (x08-field-prj-v), not where it is stored itself (x10-field-both-i), and gives no premise (prem-prj-i). A borrow layer over a Closure
    // asks the Origins its signature names, as over a Function Type (15.6.1; x12-wf-closig-i), as does one over an Item, local regions included (wf-none-i,
    // wf-item-i); passed by value it asks nothing of them (bound-clo-v, bound-item-v). An Item whose signature names nothing may be called
    // after an Origin of its argument has ended (7.7.4; late-v: through an object of a view).
    [Theory]
    [InlineData("u8-item-own-v", "func keep<F>(callback: F) -> i32\n    F is Owned\n    return 1\nfunc first(x: ref/i32 during q, y: ref/i32 during q) -> ref/i32 during q => x\npublic func main() => Console.writeLine(\"\\(keep(first))\")\n", "")]
    [InlineData("u8-item-rel-i", "func keep<F>(callback: F) -> i32\n    F is Owned\n    return 1\nfunc use(p: ref/i32 during a) -> i32\n    if true\n        func pick(y: ref/i32 during c) -> i32\n            origin c outlives a\n            return 0\n        return keep(pick)\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd keep(pick)")]
    [InlineData("clo-i", "func keep<F>(callback: F) -> i32\n    F is Owned\n    return 1\n\ncontract Items\n    associate View(a)\n    func items(self: ref/Self) -> Self.(Items).View(self)\n\nfunc use<T>(value: T) -> i32\n    T is Items\n    T is Owned\n    let f = func (x: ref/T) => x.items()\n    return keep(f)\n\npublic func main() => ()\n", "")]
    [InlineData("twice-v", "func keep<F>(callback: F) -> i32\n    F is Owned\n    return 1\n\ncontract Show\n    associate Out\n    func show(self: ref/Self) -> Self.(Show).Out\n\ncontract Items\n    associate View(a) is Show\n    func items(self: ref/Self) -> Self.(Items).View(self)\n\nfunc use<T>(value: T) -> i32\n    T is Items\n    T is Owned\n    let f = func (x: ref/T) => x.items().show()\n    return keep(f)\n\npublic func main() => ()\n", "")]
    [InlineData("late-v", "open struct Job\n    protected init() => ()\n    public virtual func run(self: objref/Self) -> i32 => 0\n\nstruct Held<F> : Job\n    F is Owned\n    F is Callable<() -> i32>\n    let f: F\n    public init(f: F) => self.f = f@move\n    override func run(self: objref/Self) -> i32 => self.f()\n\nfunc size<T>() -> i32 => 4\n\nfunc start() -> obj/Job\n    let n: i32 = 7\n    let p = n@ref\n    let held = Kimi.Intrinsics.makeObj(Held.init(size<ref/i32 during p>))\n    return held@move@obj/Job\n\nfunc startGiven(p: ref/i32) -> obj/Job\n    let held = Kimi.Intrinsics.makeObj(Held.init(size<ref/i32 during p>))\n    return held@move@obj/Job\n\npublic func main()\n    let job = start()\n    let r = job.run()\n", "")]
    [InlineData("lost-prj-v", "contract Has\n    associate Out\nstruct Lens {q}\n    Self is Has\n    associate Has.Out is i32\n    public let v: ref/i32 during q\n    public init(v: ref/i32 during q) => self.v = v\nfunc need<F>(f: F) -> i32\n    F is Owned\n    return 1\nfunc use<T>(value: ref/T) -> i32\n    T is Has\n    T.(Has).Out is Owned\n    let f: Option<(T.(Has).Out) -> i32> = .None\n    return need(f@move)\npublic func main()\n    let n: i32 = 7\n    let l = Lens.init(n@ref)\n    Console.writeLine(\"\\(use(l@ref))\")\n", "")]
    [InlineData("lost-prj-i", "contract Has\n    associate Out\nstruct Lens {q}\n    Self is Has\n    associate Has.Out is i32\n    public let v: ref/i32 during q\n    public init(v: ref/i32 during q) => self.v = v\nfunc need<F>(f: F) -> i32\n    F is Owned\n    return 1\nfunc use<T>(value: ref/T) -> i32\n    T is Has\n    let f: Option<(T.(Has).Out) -> i32> = .None\n    return need(f@move)\npublic func main()\n    let n: i32 = 7\n    let l = Lens.init(n@ref)\n    Console.writeLine(\"\\(use(l@ref))\")\n", "UnprovenConstraint_Kd need(f@move)")]
    [InlineData("prem-prj-i", "contract Gives<E>\n    associate Out\nstruct Desk {q}\n    Self is Gives<ref/i32 during q>\n    associate Out is i32\n    public let v: ref/i32 during q\n    public init(v: ref/i32 during q) => self.v = v\nfunc pass<T>(t: ref/T, g: Option<ref/((T.(Gives<ref/i32 during a>).Out) -> i32) during w>, y: ref/i32 during a, k: ref/i32 during w) -> ref/i32 during w\n    T is Gives<ref/i32 during a>\n    return y\npublic func main()\n    let k: i32 = 5\n    var r = k@ref\n    if true\n        let a: Array<i32> = [7, 8]\n        let d = Desk.init(a[0]@ref)\n        r = pass(d@ref, .None, a[0]@ref, k@ref)\n    let fill: Array<i32> = [91, 92]\n    Console.writeLine(\"\\(r@follow)\")\n", "UnprovenOriginRelation_Kd y; UnprovenConstraint_Kd pass(d@ref, .None, a[0]@ref, k@ref)")]
    [InlineData("x01-ownbody-i", "func keep<F>(f: F) -> i32\n    F is Owned\n    return 1\nfunc pk<T>(x: ref/i32 during a, y: T) -> i32\n    return keep(pk<ref/i32 during a>)\npublic func main() => ()\n", "UnprovenConstraint_Kd keep(pk<ref/i32 during a>)")]
    [InlineData("x02-ownbody-v", "func keep<F>(f: F) -> i32\n    F is Owned\n    return 1\nfunc pk<T>(x: ref/i32 during a, y: T) -> i32\n    return keep(pk<i32>)\npublic func main() => ()\n", "")]
    [InlineData("x12-wf-closig-i", "func hold<F>(f: F, b: uniq/(ref/i32 during o)) -> Option<ref/F during o> => .None\nfunc later(x: ref/i32 during a, b: uniq/(ref/i32 during s)) -> i32\n    let g = func [] (y: ref/i32 during a) -> i32 => 5\n    let w = hold(g, b)\n    return 5\npublic func main() => ()\n", "UnprovenOriginRelation_Kd hold(g, b)")]
    [InlineData("wf-none-i", "func id2(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc none<F>(f: F) -> Option<ref/F during static> => .None\nfunc k(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let t = id2(.Some(b))\n    let g = func [] (x: ref/i32 during t) -> i32 => 0\n    let w = none(g)\n    b = n@ref\n    return 0\npublic func main() => ()\n", "UnsatisfiedOriginRelation_Kd none(g)")]
    [InlineData("wf-item-i", "func id2(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc none<F>(f: F) -> Option<ref/F during static> => .None\nfunc k(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let t = id2(.Some(b))\n    func g(x: ref/i32 during t) -> i32 => 0\n    let w = none(g)\n    b = n@ref\n    return 0\npublic func main() => ()\n", "UnsatisfiedOriginRelation_Kd none(g)")]
    [InlineData("bound-clo-v", "func id2(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use2<T>(v: T, f: (T) -> i32) -> i32 => f(v@move)\nfunc any<T>(v: T) -> i32 => 0\nfunc k(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let t = id2(.Some(b))\n    let g = func [] (x: ref/i32 during t) -> i32 => 0\n    let r = use2(g, any)\n    b = n@ref\n    return r\npublic func main() => ()\n", "")]
    [InlineData("bound-item-v", "func id2(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use2<T>(v: T, f: (T) -> i32) -> i32 => f(v@move)\nfunc any<T>(v: T) -> i32 => 0\nfunc k(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let t = id2(.Some(b))\n    func g(x: ref/i32 during t) -> i32 => 0\n    let r = use2(g, any)\n    b = n@ref\n    return r\npublic func main() => ()\n", "")]
    [InlineData("x08-field-prj-v", "contract Has\n    associate Out\n    func out(self: ref/Self) -> Self.(Has).Out\nfunc keep<F>(f: F) -> i32\n    F is Owned\n    return 1\nstruct S<T>\n    T is Has\n    public let p: () -> T.(Has).Out\n    public init(p: () -> T.(Has).Out) => self.p = p@move\nfunc h<T>(s: S<T>) -> i32\n    T is Has\n    T is Owned\n    return keep(s@move)\npublic func main() => ()\n", "")]
    [InlineData("x10-field-both-i", "contract Has\n    associate Out\n    func out(self: ref/Self) -> Self.(Has).Out\nfunc keep<F>(f: F) -> i32\n    F is Owned\n    return 1\nstruct S<T>\n    T is Has\n    public let p: () -> T.(Has).Out\n    public let q: Option<T.(Has).Out>\n    public init(p: () -> T.(Has).Out, q: Option<T.(Has).Out>)\n        self.p = p@move\n        self.q = q@move\nfunc h<T>(s: S<T>) -> i32\n    T is Has\n    T is Owned\n    return keep(s@move)\npublic func main() => ()\n", "UnprovenConstraint_Kd keep(s@move)")]
    public void ACallablesOwnTypeCountsItsSignature(string id, string program, string records)
        => Assert.Equal((id, records), (id, Records(program)));

    // SPEC 3.2.1 (PLAN G846): the Item of a function declared in a Field initializer's Closure is one Type per instantiation of its
    // SPEC 3.2.1 (PLAN G846): the Item of a member function is one Type per instantiation of its
    // Container, and its declared signature is read in that instance: through `S<i32>`, `pk(x: T)` takes an i32 (dev reported
    // TypeMismatch_Kd for the valid call), and `S<i64>`'s Item is another Type.
    [Theory]
    [InlineData("    public func use(s: ref/S<i32>) -> i32\n        let f = S<i32>.pk\n        return f(1)\n", null)]
    [InlineData("    public func use(s: ref/S<i32>) -> i32\n        let f = S<i32>.pk\n        return f(true)\n", nameof(DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData("    public func use(a: ref/S<i32>, b: ref/S<i64>) -> i32\n        var f = S<i32>.pk\n        f = S<i64>.pk\n        return 0\n", nameof(DiagnosticCode.TypeMismatch_Kd))]
    [InlineData("    public func use(a: ref/S<i32>, b: ref/S<i32>) -> i32\n        var f = S<i32>.pk\n        f = S<i32>.pk\n        return 0\n", null)]
    public void AnItemsSignatureAndIdentityFollowItsInstance(string use, string? code)
    {
        var source = "struct S<T>\n    public func pk(x: T) -> i32 => 0\n    public init() => ()\ngroup U\n" + use + "public func main() -> () => ()\n";
        Assert.Equal(code is null ? [] : [code], DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code));
    }

    [Fact]
    public void CliAndLspExplainAnItemTypeMismatch()
    {
        const string Source = "func inc(value: i32) -> i32 => value + 1\nlet number: i32 = inc";
        var path = Path.GetFullPath("item-mismatch.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
        Assert.Equal("inc", Source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal(["actual", "expected"], error.Reason!.Select(static x => x.Name));
        Assert.Equal(["function item inc", "i32"], error.Reason!.Select(static x => x.Value));
        Assert.Equal("expected i32, found function item inc", error.Label);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("let number: i32 = inc\n  |                   ^^^", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Code, sent.Code);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains(error.Message, sent.Message, StringComparison.Ordinal);
        }
    }

    // SPEC 15.3.4, 15.6.5, 10.7, 7.7.4: the value of a function nested in a block, whose signature names the enclosing function's fixed
    // Origin, is compared with a required Function Type under the enclosing function's clauses: at a local, a result, an assignment and
    // an argument, after an open evidence region too (PLAN G827).
    [Theory]
    [InlineData("func h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        let f: (ref/u8 during b) -> i32 = pk\n        return f(other)\n    return 0")]
    [InlineData("func fallback(x: ref/u8 during q) -> i32 => 0\nfunc h(anchor0: ref/u8 during a, other: ref/u8 during b) -> (ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return pk\n    return fallback")]
    [InlineData("func h(anchor0: ref/u8 during a, mid: ref/u8 during c, other: ref/u8 during b) -> i32\n    origin b outlives c\n    origin c outlives a\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        let f: (ref/u8 during b) -> i32 = pk\n        return f(other)\n    return 0")]
    [InlineData("func h(anchor0: ref/u8 during a, mid: ref/u8 during c, other: ref/u8 during b) -> i32\n    origin b outlives a\n    origin a outlives c\n    if true\n        func pk(x: ref/u8 during a) -> ref/u8 during a => x\n        let f: (ref/u8 during b) -> ref/u8 during c = pk\n        let r = f(other)\n        return 0\n    return 0")]
    [InlineData("func apply(g: (ref/u8 during q) -> i32, r: ref/u8 during q) -> i32 => 0\nfunc h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return apply(pk, other)\n    return 0")]
    [InlineData("func h<T>(x: ref/T during a, o: ref/T during b) -> i32\n    T is Owned\n    origin b outlives a\n    if true\n        func pk(y: ref/T during a) -> i32 => 0\n        let f: (ref/T during b) -> i32 = pk\n        return f(o)\n    return 0")]
    [InlineData("func h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk<U>(y: ref/U during a) -> i32 => 0\n        let f: (ref/u8 during b) -> i32 = pk\n        return f(other)\n    return 0")]
    [InlineData("func fb(x: ref/u8 during q) -> i32 => 0\nfunc h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin b outlives a\n    var f: (ref/u8 during b) -> i32 = fb\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        f = pk\n    return f(other)")]
    [InlineData("func both<T>(g: (T) -> i32, k: (T) -> i32, v: T) -> i32 => 0\nfunc h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return both(func (x: ref/u8) => 0, pk, other)\n    return 0")]
    [InlineData("func both<T>(v: T, g: (T) -> i32, k: (T) -> i32) -> i32 => 0\nfunc h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return both(other, func (x: ref/u8) => 0, pk)\n    return 0")]
    public void NestedItemsAreErasedUnderTheEnclosingFunctionsClauses(string body)
        => Assert.Equal(string.Empty, Records("public func main() => ()\n" + body));

    // SPEC 8.2.3, 8.15.1, 8.6.4 (PLAN G2602; the rule at Binding.DeclaredImage): a member of G reads the Item of a member of another
    // instance, `G<B>.m`. The caller's `T.Item` in the Item's arguments stays the caller's: m's premise `T is B` is asked of m's own Types
    // only, never of the substituted signature, so `x` fits and `o: Option<i32>`, which that premise would make of it, does not. From the
    // caller's method, a nested struct's, under a container argument, a conditional member's premise, the caller's own `U is B`, a Tuple's
    // decomposition, a deeper projection; in a receiver, a result, a projection the substitution makes; an Item that a Field holds; and a
    // requirement's Item, whose Contract states the premise.
    [Theory]
    [InlineData("it-own", MemberUnderB + Caller + "        let f = G<B>.m<Option<T.Item>>\n        let r = f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("it-nest", MemberUnderB + "    public struct N\n        public func go(x: Option<T.Item>, o: Option<i32>)\n            let f = G<B>.m<Option<T.Item>>\n            let r = f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("it-cont", "struct G<T, U>\n    T is I\n    public func m(x: U) -> U\n        T is B\n        return x@move\n" + Caller + "        let f = G<B, Option<T.Item>>.m\n        let r = f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("it-when", "contract C\n    func c(self: ref/Self)\nstruct G<T>\n    T is I\n    Self is C when T is B\n        public func m<W>(x: W) -> W => x@move\n        public func c(self: ref/Self) => ()\n" + Caller + "        let f = G<B>.m<Option<T.Item>>\n        let r = f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("it-swap", "struct G<T, U>\n    T is I\n    U is I\n    public func m<W>(x: W) -> W\n        T is B\n        return x@move\n" + Caller + "        U is B\n        let f = G<U, T>.m<Option<T.Item>>\n        let r = f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("it-dec", "struct G<T, U>\n    U is I\n    public func m<W>(x: W) -> W\n        T is (U, i32)\n        T is (B, i32)\n        return x@move\n    public func go(x: Option<U.Item>, o: Option<i32>)\n        let f = G<(B, i32), B>.m<Option<U.Item>>\n        let r = f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("it-deep", "contract J\n    associate Sub is I\nstruct JB\n    Self is J\n    associate Sub is B\nstruct G<T>\n    T is J\n    public func m<W>(x: W) -> W\n        T.Sub is B\n        return x@move\n    public func go(x: Option<T.Sub.Item>, o: Option<i32>)\n        let f = G<JB>.m<Option<T.Sub.Item>>\n        let r = f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("it-self", "struct G<T, U>\n    T is I\n    public func n(self: ref/Self) -> i32\n        T is B\n        return 1\n    public func go(x: ref/G<B, Option<T.Item>>, o: ref/G<B, Option<i32>>)\n        let f = G<B, Option<T.Item>>.n\n        let r = f(@@)\n", "x", "o", "NoApplicableOverload")]
    [InlineData("it-res", "struct G<T>\n    T is I\n    public func mk<W>() -> Option<W>\n        T is B\n        return .None\n    public func go()\n        let f = G<B>.mk<T.Item>\n        let r: Option<@@> = f()\n", "T.Item", "i32", "TypeMismatch")]
    [InlineData("as-fnt", "struct G<T>\n    T is I\n    public func tk<X>(x: X.Item) -> X.Item\n        X is I\n        T is B\n        return x@move\n    public func go(x: T.Item, o: i32)\n        let f = G<B>.tk<T>\n        let r = f(@@)\n", "x@move", "o", "NoApplicableOverload")]
    [InlineData("hd", "struct H<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n" + MemberUnderB + Caller + "        let h = H.init(G<B>.m<Option<T.Item>>)\n        let r = h.f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("rq-it", "struct G<T>\n    T is I\n    public contract K<U>\n        T is B\n        func r(self: ref/Self, w: U) -> U\n    public func go<X>(k: ref/X, x: Option<T.Item>, o: Option<i32>)\n        X is G<B>.K<Option<T.Item>>\n        let f = X.r\n        let r = f(k, @@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("rq-res", "struct G<T>\n    T is I\n    public contract K<U>\n        T is B\n        func r(self: ref/Self) -> U\n    public func go<X>(k: ref/X)\n        X is G<B>.K<Option<T.Item>>\n        let f = X.r\n        let r: Option<@@> = f(k)\n", "T.Item", "i32", "TypeMismatch")]
    public void AnItemsSignatureReadsTheCallersTypesInNoPremiseOfItsFunction(string id, string program, string valid, string invalid, string record)
        => AssertTwins(id, program, valid, invalid, record);

    // SPEC 8.1.1, 8.2.3 (PLAN G2467): nor does m's own `t is owner` read a layer of the caller's t there: the caller's t may be ref.
    [Theory]
    [InlineData("it-fn-i", "struct G<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func m<W>(x: W) -> W\n        t is owner\n        return x@move\n    public func go(self: ref/Self, x: Option<t/i64 during b>, o: Option<i64>) -> i32\n        let f = G<i32>.m<Option<t/i64 during b>>\n        let r = f(o@move)\n        return 1\n", "1*NoApplicableOverload_Kd")] // I: f takes the caller's `Option<t/i64>`
    [InlineData("nr-m-fn-v", "struct G<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func m<W>(x: W) -> W\n        t is owner\n        return x@move\n    public func go(self: ref/Self, x: t/i64 during b, z: ref/i64 during d) -> t/i64 during b\n        let f = G<i32>.m<t/i64 during b>\n        return f(x@move)\n", "clean")] // V
    [InlineData("nr-m-fn-i", "struct G<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func m<W>(x: W) -> W\n        t is owner\n        return x@move\n    public func go(self: ref/Self, x: t/i64 during b, z: ref/i64 during d) -> t/i64 during d\n        let f = G<i32>.m<t/i64 during b>\n        return f(x@move)\n", "1*UnprovenOriginRelation_Kd")] // I: the layer keeps its Origin
    public void AnItemsSignatureKeepsTheCallersPairLayers(string id, string program, string records)
        => Assert.Equal((id, records), (id, DiagnosticCorpus.RecordProfile(program)));

    // The invalid twins: without the clause the parameter or the result needs, the record names that relation alone, for the
    // reference and for its Item by way of a local alike, with `T is Owned` or without it: an Item holds no T (SPEC 7.7.4; DECISIONS R7-M595).
    [Theory]
    [InlineData("func h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin a outlives b\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        let f: (ref/u8 during b) -> i32 = pk\n        return f(other)\n    return 0", "UnprovenOriginContract_Kd pk: the 1st parameter requires b outlives a, which is not proven")]
    [InlineData("func h(anchor0: ref/u8 during a, mid: ref/u8 during c, other: ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk(x: ref/u8 during a) -> ref/u8 during a => x\n        let f: (ref/u8 during b) -> ref/u8 during c = pk\n        let r = f(other)\n        return 0\n    return 0", "UnprovenOriginContract_Kd pk: the result requires a outlives c, which is not proven")]
    [InlineData("func h<T>(x: ref/T during a, o: ref/T during b) -> i32\n    if true\n        func pk(y: ref/T during a) -> i32 => 0\n        let f: (ref/T during b) -> i32 = pk\n        return f(o)\n    return 0", "UnprovenOriginContract_Kd pk: the 1st parameter requires b outlives a, which is not proven")]
    [InlineData("func h<T>(x: ref/T during a, o: ref/T during b) -> i32\n    if true\n        func pk(y: ref/T during a) -> i32 => 0\n        let k = pk\n        let f: (ref/T during b) -> i32 = k\n        return f(o)\n    return 0", "UnprovenOriginContract_Kd k: the 1st parameter requires b outlives a, which is not proven")]
    [InlineData("func h<T>(x: ref/T during a, o: ref/T during b) -> i32\n    T is Owned\n    if true\n        func pk(y: ref/T during a) -> i32 => 0\n        let f: (ref/T during b) -> i32 = pk\n        return f(o)\n    return 0", "UnprovenOriginContract_Kd pk: the 1st parameter requires b outlives a, which is not proven")]
    [InlineData("func apply(g: (ref/u8 during q) -> i32, r: ref/u8 during q) -> i32 => 0\nfunc h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return apply(pk, other)\n    return 0", "UnprovenOriginContract_Kd pk: the 1st parameter requires b outlives a, which is not proven")]
    public void NestedItemsAreNotErasedWithoutTheEnclosingFunctionsClauses(string body, string record)
    {
        var source = "public func main() => ()\n" + body;
        Assert.Equal(record, string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}: {x.Label}")));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmItemBindingAnalysisAndEmissionAllocateNothing()
    {
        const string Source = "func inc(value: i32) -> i32 => value + 1\nlet f = inc\nlet g: (i32) -> i32 = f\nrequire f(1) == g(1) else => $abort(\"item\")";
        var c = MinimalEmissionTest.Analyze(Source);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // `program` over TwoItems with each text at its `@@`: `valid` is accepted, `invalid` refused with one `record`.
    internal static void AssertTwins(string id, string program, string valid, string invalid, string record)
    {
        Assert.Equal((id, "clean", $"1*{record}_Kd"), (id, Profile(valid), Profile(invalid)));

        string Profile(string text) => DiagnosticCorpus.RecordProfile(TwoItems + program.Replace("@@", text, StringComparison.Ordinal));
    }

    // The check's records as (id, code, start), against one UnprovenConstraint_Kd at `at` or none. An id added from the coverage table
    // (PLAN G846, G856) starts with its table row.
    private static void AssertOwnedRecord(string id, string source, string? at)
    {
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        (string, string, int)[] expected = at is null ? [] : [(id, nameof(DiagnosticCode.UnprovenConstraint_Kd), source.IndexOf(at, StringComparison.Ordinal))];
        Assert.Equal(expected, errors.Select(x => (id, x.Code, x.Span!.Value.Start)));
    }

    private static string Records(string source)
        => string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}"));
}
