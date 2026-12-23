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

    // `S<T>` whose Field `p` is a Closure returning the Item of its nested `pk`, and one whose Field is a captureless Closure.
    private const string ItemField = GroupNeed + "struct S<T>\n    public let p = func ()\n        func pk() -> i32 => 0\n        return pk\n    public init() => ()\n";
    private const string ClosureField = GroupNeed + "struct S<T>\n    public let p = func () -> i32 => 0\n    public init() => ()\n";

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

    // SPEC 15.3.4 (last bullet), 15.2.3, 8.15 (PLAN G826): an Item is Owned when its bound arguments and what its declared signature
    // inherits from an enclosing body are: an enclosing Origin (a parameter's, a meet's, a local's) or Type parameter that the signature
    // names anywhere (a parameter, the result, a Function Type parameter) and that is not proven static or Owned fails at the use, also
    // through a generic call, an Option or a forwarding function (o1blk was accepted). An erasure judges its bound and inherited
    // arguments (the owner's O-249 Q4 (a)), and the required Function Type states the signature (SPEC 7.7.4; o8era, e4hide and its
    // Closure twin e5hidec stay valid; o8eraT, whose inherited T is not Owned, is the record at the erased value). A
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
    [InlineData("o8eraT", "func h<T>(x: T) -> i32\n    if true\n        func pk(y: T) -> i32 => 0\n        let g: (T) -> i32 = pk\n        return g(x@move)\n    return 0\n", "pk\n        return g")]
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

    // SPEC 15.2.3, 15.3.4, 7.7.4, 6.1.3, 3.5 (PLAN G826, G811-o revisions 1-2): an Item's Owned parts are its bound arguments, a
    // requirement Contract's inherited Origins included, and the atoms its declared signature inherits from an enclosing body (an
    // enclosing struct's Type parameter or Origin for a function in a method's block: x8bstructT, x10bstructS), never a Type a projection
    // or a bound argument derives (p1projgen, r2reqok, p7selfreq, x1fnarg, x2fnoptarg, x4assocfn) or its own Constraint set's slot
    // (b8setk); Copy reads no Origin (a1copy). An erasure judges the environment's parts, the Contract's inherited Origin included
    // (w3era, w6unusedera, w9eraneed, w12setform), in their one numbering (q1era2: a requirement Item's second Contract-reference Type
    // argument). A member's Item holds its declaring Type's arguments, an unused one too (m1memberUnused); a root function's Item read
    // in a generic body holds none of the body's (k22btop).
    [Theory]
    [InlineData("a1copy", "func needc<T>(x: T) -> i32\n    T is Copy\n    return 0\nfunc h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return needc(pk)\n    return 0\n", null)]
    [InlineData("a2copyown", "func needco<T>(x: T) -> i32\n    T is Copy and Owned\n    return 0\nfunc h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return needco(pk)\n    return 0\n", "needco(pk)")]
    [InlineData("q1era2", "contract Pick<A, B>\n    func pick(self: ref/Self, a: ref/A, b: ref/B) -> i32\nfunc r<T, U>(x: ref/T, u: ref/U, n: ref/i32) -> i32\n    T is Pick<i32, U> and Owned\n    let op: (ref/T, ref/i32, ref/U) -> i32 = T.pick\n    return op(x, n, u)\n", "T.pick")]
    [InlineData("p1projgen", Need + "contract Source\n    associate Item\nfunc pk<T>(x: ref/T) -> Option<T.(Source).Item>\n    T is Source\n    return .None\nfunc h<T>(x: ref/T) -> i32\n    T is Source and Owned\n    return need(pk<T>)\n", null)]
    [InlineData("r2reqok", Need + "func r<T, U>(x: ref/T, y: ref/U) -> i32\n    T is Addable<U> and Owned\n    U is Owned\n    return need(T.added)\n", null)]
    [InlineData("p7selfreq", Need + "contract Maker\n    associate Out\n    func make(self: ref/Self) -> Option<Self.(Maker).Out>\nfunc r<T>(x: ref/T) -> i32\n    T is Maker and Owned\n    return need(T.make)\n", null)]
    [InlineData("b8setk", Need + "contract Source\n    associate Item\nstruct Cursor {at}\n    Self is Source\n    associate Item is i32\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\nstruct Src\n    Self is Source\n    associate Item is i32\nfunc f<T>(v: ref/T, x: ref/i32 during k.at) -> i32\n    T is Source\n    T.(Source).Item is (Cursor{k}).Item\n    return 0\nfunc h() -> i32 => need(f<Src>)\n", null)]
    [InlineData("x1fnarg", Need + "func pk<U>(y: U) -> i32 => 0\nfunc h() -> i32 => need(pk<(ref/u8) -> i32>)\n", null)]
    [InlineData("x4assocfn", Need + "contract Source\n    associate Item\nstruct Src\n    Self is Source\n    associate Item is (ref/u8) -> i32\nfunc pk<T>(x: ref/T) -> Option<T.(Source).Item>\n    T is Source\n    return .None\nfunc h() -> i32 => need(pk<Src>)\n", null)]
    [InlineData("w6unusedera", ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    T is (S during a).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return op(x)\n", "T.get")]
    [InlineData("w7unuseraok", ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    origin a outlives static\n    T is (S during a).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return op(x)\n", null)]
    [InlineData("x8bstructT", GroupNeed + "struct Box<T>\n    var v: T\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk(y: T) -> i32 => 0\n            return N.need(pk)\n        return 0\n", "N.need(pk)")]
    [InlineData("x10bstructS", GroupNeed + "struct View {s}\n    public let r: ref/u8 during s\n    public init(r: ref/u8 during s) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk(y: ref/u8 during s) -> i32 => 0\n            return N.need(pk)\n        return 0\n", "N.need(pk)")]
    [InlineData("x2fnoptarg", Need + "func pk<U>(y: Option<U>) -> i32 => 0\nfunc h() -> i32 => need(pk<(ref/u8) -> i32>)\n", null)]
    [InlineData("w3era", "struct S {source}\n    public let v: ref/u8 during source\n    public init(v: ref/u8 during source) => self.v = v\n    public contract C\n        func read(self: ref/Self, x: ref/u8 during source) -> i32\nfunc r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    T is (S during a).C and Owned\n    let op: (ref/T, ref/u8 during a) -> i32 = T.read\n    return op(x, anchor)\n", "T.read")]
    [InlineData("w9eraneed", Need + ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    T is (S during a).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return need(op@move)\n", "T.get")]
    [InlineData("w12setform", ViewC2 + "func r<T>(x: ref/T, anchor: ref/u8 during a) -> i32\n    origin k.source == a\n    T is (S{k}).C2 and Owned\n    let op: (ref/T) -> i32 = T.get\n    return op(x)\n", "T.get")]
    [InlineData("A13 k22btop", Need + "func top() -> i32 => 0\nfunc h<T>(t: T) -> i32\n    return need(top)\n", null)]
    [InlineData("A13 m1memberUnused", GroupNeed + "struct B2<T>\n    public func mk() -> i32 => 0\ngroup U\n    public func use<T>(t: T) -> i32\n        return N.need(B2<T>.mk)\n", "N.need(B2<T>.mk)")]
    public void AnItemsOwnedPartsAreItsBoundAndInheritedArguments(string id, string program, string? at)
        => AssertOwnedRecord(id, program + "public func main() -> () => ()\n", at);

    // SPEC 6.1.1, 15.3.4, 15.2.3 (PLAN G826, the review's N12): a root function lies in the execution scope with the top-level bindings, so
    // its Item inherits a top-level local's Origin that its signature names (z1toplocal was accepted); one with per-call Origins only is
    // Owned. The top-level code is the startup body, without a `main`.
    [Theory]
    [InlineData("z1toplocal", "func top(x: ref/u8 during r) -> i32 => 0\n", "need(top)")]
    [InlineData("z2toplocalok", "func top(x: ref/u8) -> i32 => 0\n", null)]
    public void ARootFunctionsItemInheritsTheExecutionScopesOrigins(string id, string function, string? at)
        => AssertOwnedRecord(id, Need + "var cell: u8 = 1\nlet r = cell@ref\n" + function + "let n = need(top)\n", at);

    // SPEC 6.1.3 ("even an unused one"), 15.2.3, 3.2.1, 7.7.4 (PLAN G826b; the owner's O-249 Q4 (a)): an Item of a function nested in a
    // body is Owned, and erased, only when every enclosing parameter is, used or not: each generic slot of the functions enclosing its body
    // and the nearest enclosing Container's generic and Origin slots, two levels and through a Closure body too. A function has no Origin
    // parameter list (SPEC 15.3), so an enclosing function's Origin counts only when named (k13fnorigin).
    [Theory]
    [InlineData("j09bunused", Need + "func h<T>(t: T) -> i32\n    if true\n        func pk() -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("j14bunused", "func h<T>(t: T) -> i32\n    if true\n        func pk(v: i32) -> i32 => v\n        let e: (i32) -> i32 = pk\n        return e(0)\n    return 0\n", "pk\n        return e")]
    [InlineData("j18callableowned", "func callOwned<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    F is Owned\n    return f()\nfunc h<T>(t: T) -> i32\n    if true\n        func pk() -> i32 => 0\n        return callOwned(pk)\n    return 0\n", "callOwned(pk)")]
    [InlineData("A3 j18own", "func callOwned<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    F is Owned\n    return f()\nfunc h<T>(t: T) -> i32\n    T is Owned\n    if true\n        func pk() -> i32 => 0\n        return callOwned(pk)\n    return 0\n", null)]
    [InlineData("j21genmethod", GroupNeed + "struct B2<T>\n    public func m() -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", "N.need(pk)")]
    [InlineData("A6 k10methodok", GroupNeed + "struct B2<T>\n    T is Owned\n    public func m() -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", null)]
    [InlineData("k01own", Need + "func h<T>(t: T) -> i32\n    T is Owned\n    if true\n        func pk() -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("k02eraseown", "func h<T>(t: T) -> i32\n    T is Owned\n    if true\n        func pk(v: i32) -> i32 => v\n        let e: (i32) -> i32 = pk\n        return e(0)\n    return 0\n", null)]
    [InlineData("k06twoq", Need + "func h() -> i32\n    if true\n        func q<U>(u: U) -> i32\n            if true\n                func pk() -> i32 => 0\n                return need(pk)\n            return 0\n        return q(1)\n    return 0\n", "need(pk)")]
    [InlineData("k09genfnok", Need + "func h<T, U>(t: T, u: U) -> i32\n    T is Owned\n    U is Owned\n    if true\n        func pk(x: T) -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("k08genfn", Need + "func h<T, U>(t: T, u: U) -> i32\n    T is Owned\n    if true\n        func pk(x: T) -> i32 => 0\n        return need(pk)\n    return 0\n", "need(pk)")]
    [InlineData("k11slot", GroupNeed + "struct C2 {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", "N.need(pk)")]
    [InlineData("A8 k12plainok", GroupNeed + "struct C2\n    public let r: i32\n    public init(r: i32) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk() -> i32 => 0\n            return N.need(pk)\n        return 0\n", null)]
    [InlineData("k13fnorigin", Need + "func h(anchor0: ref/u8 during a) -> i32\n    if true\n        func pk() -> i32 => 0\n        return need(pk)\n    return 0\n", null)]
    [InlineData("k16eraslot", "struct C2 {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk(x: ref/i32 during s) -> i32 => 0\n            let e: (ref/i32 during s) -> i32 = pk\n            return 0\n        return 0\n", "pk\n            return 0")]
    [InlineData("k20deep", GroupNeed + "struct Outer<T>\n    public struct Inner\n        public let n: i32\n        public init(n: i32) => self.n = n\n        public func m(self: ref/Self) -> i32\n            if true\n                func pk() -> i32 => 0\n                return N.need(pk)\n            return 0\n", "N.need(pk)")]
    [InlineData("A7 k20deepok", GroupNeed + "struct Outer<T>\n    T is Owned\n    public struct Inner\n        public let n: i32\n        public init(n: i32) => self.n = n\n        public func m(self: ref/Self) -> i32\n            if true\n                func pk() -> i32 => 0\n                return N.need(pk)\n            return 0\n", null)]
    [InlineData("k23clobody", Need + "func h<T>(t: T) -> i32\n    let c = func () -> i32\n        if true\n            func pk() -> i32 => 0\n            return need(pk)\n        return 0\n    return c()\n", "need(pk)")]
    [InlineData("A9 k23clobodyok", Need + "func h<T>(t: T) -> i32\n    T is Owned\n    let c = func () -> i32\n        if true\n            func pk() -> i32 => 0\n            return need(pk)\n        return 0\n    return c()\n", null)]
    [InlineData("v12cloarg", Need + "func apply<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    return f()\nfunc h() -> i32\n    let r = apply(func () -> i32\n        if true\n            func pk() -> i32 => 0\n            return need(pk)\n        return 0\n    )\n    return r\n", null)]
    [InlineData("v12g", "func apply<F>(f: F) -> i32\n    F is Callable<() -> i32>\n    return f()\nfunc h() -> i32\n    let r = apply(func () -> i32\n        if true\n            func pk(v: i32) -> i32 => v\n            let e: (i32) -> i32 = pk\n            return e(0)\n        return 0\n    )\n    return r\n", null)]
    [InlineData("v12i", "group N\n    public func need<T>(v: T) -> i32\n        T is Owned\n        return 0\n    public func apply<F>(f: F) -> i32\n        F is Callable<() -> i32>\n        return f()\nstruct P\n    public func m() -> i32\n        let r = N.apply(func () -> i32\n            if true\n                func pk() -> i32 => 0\n                return N.need(pk)\n            return 0\n        )\n        return r\n", null)]
    public void AnItemOfANestedFunctionInheritsEveryEnclosingParameter(string id, string program, string? at)
        => AssertOwnedRecord(id, program + "public func main() -> () => ()\n", at);

    // SPEC 15.2.3, 6.1.3 (PLAN G826b): an erasure's inherited argument is named in the record's Note: a Type argument as not proven
    // Owned, a Container's Origin slot as not static.
    [Theory]
    [InlineData("func h<T>(t: T) -> i32\n    if true\n        func pk(v: i32) -> i32 => v\n        let e: (i32) -> i32 = pk\n        return e(0)\n    return 0\n", "the inherited Type argument `T` is not proven Owned")]
    [InlineData("struct C2 {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n    public func m(self: ref/Self) -> i32\n        if true\n            func pk(x: ref/i32 during s) -> i32 => 0\n            let e: (ref/i32 during s) -> i32 = pk\n            return 0\n        return 0\n", "the inherited Origin `s` is not static")]
    public void AnErasuresInheritedParameterIsNamed(string program, string note)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(program + "public func main() -> () => ()\n").Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnprovenConstraint_Kd), error.Code);
        Assert.Contains(note, error.Note, StringComparison.Ordinal);
    }

    // SPEC 3.2.1, 6.1.3, 15.2.3, 7.7.4 (PLAN G846, G856; the owner's O-258 (a)): a nested definition's Type, a Closure Type or the Item
    // of a function declared in a body, carries the instance it was formed in, and its inherited arguments are read through it: a
    // Field Closure and the Item it returns, read through `S<A>`, are judged with A (dev judged nothing; w4fieldItemTok and
    // w8innerUowned are valid, w7innerTowned shared `self.p()`'s Type), in S's own body with S's T; a captureless Closure in `h<T>`
    // follows the same rule (k18clo, k19cloera, accepted on dev), and in non-generic code holds nothing (k24clonongen). o8eraT is
    // NestedItemsAreErasedUnderTheEnclosingFunctionsClauses' row without `T is Owned`, invalid by the owner's O-249 Q4 (a).
    [Theory]
    [InlineData("w2fieldItemT", ItemField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        let f = s.p()\n        return N.need(f)\n", "N.need(f)")]
    [InlineData("w4fieldItemTok", ItemField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        T is Owned\n        let f = s.p()\n        return N.need(f)\n", null)]
    [InlineData("w5fieldItemI32", ItemField + "group U\n    public func use(s: ref/S<i32>) -> i32\n        let f = s.p()\n        return N.need(f)\n", null)]
    [InlineData("w6fieldItemErase", ItemField + "group U\n    public func use(s: ref/S<i32>) -> i32\n        let e: () -> i32 = s.p()\n        return e()\n", null)]
    [InlineData("w6bfieldItemEraseT", ItemField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        let e: () -> i32 = s.p()\n        return e()\n", "s.p()\n        return e()")]
    [InlineData("w7innerTowned", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        T is Owned\n        return N.need(other.p())\n", "N.need(other.p())")]
    [InlineData("w8innerUowned", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        U is Owned\n        return N.need(other.p())\n", null)]
    [InlineData("w9innerself", ItemField + "    public func m(self: ref/Self) -> i32\n        T is Owned\n        return N.need(self.p())\n", null)]
    [InlineData("w9bselfT", ItemField + "    public func m(self: ref/Self) -> i32\n        return N.need(self.p())\n", "N.need(self.p())")]
    [InlineData("w10innererase", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        U is Owned\n        let e: () -> i32 = other.p()\n        return e()\n", null)]
    [InlineData("w10binnereraseU", ItemField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        T is Owned\n        let e: () -> i32 = other.p()\n        return e()\n", "other.p()\n        return e()")]
    [InlineData("o8eraT", "func h<T>(x: ref/T during a, o: ref/T during b) -> i32\n    origin b outlives a\n    if true\n        func pk(y: ref/T during a) -> i32 => 0\n        let f: (ref/T during b) -> i32 = pk\n        return f(o)\n    return 0\n", "pk\n        return f(o)")]
    [InlineData("w3localItem", GroupNeed + "func h<T>(t: T) -> i32\n    T is Owned\n    let f = func ()\n        func pk() -> i32 => 0\n        return pk\n    return N.need(f())\n", null)]
    [InlineData("w3blocalItemT", GroupNeed + "func h<T>(t: T) -> i32\n    let f = func ()\n        func pk() -> i32 => 0\n        return pk\n    return N.need(f())\n", "N.need(f())")]
    [InlineData("k18clo", GroupNeed + "func h<T>(t: T) -> i32\n    let c = func () -> i32 => 0\n    return N.need(c)\n", "N.need(c)")]
    [InlineData("k18clook", GroupNeed + "func h<T>(t: T) -> i32\n    T is Owned\n    let c = func () -> i32 => 0\n    return N.need(c)\n", null)]
    [InlineData("B3 k24clonongen", GroupNeed + "func h(t: i32) -> i32\n    let c = func () -> i32 => 0\n    return N.need(c)\n", null)]
    [InlineData("k19cloera", "func h<T>(t: T) -> i32\n    let c = func (v: i32) -> i32 => v\n    let e: (i32) -> i32 = c\n    return e(0)\n", "c\n    return e(0)")]
    [InlineData("k19cloeraok", "func h<T>(t: T) -> i32\n    T is Owned\n    let c = func (v: i32) -> i32 => v\n    let e: (i32) -> i32 = c\n    return e(0)\n", null)]
    [InlineData("c2fieldclo", ClosureField + "group U\n    public func use(s: ref/S<i32>) -> i32\n        return N.need(s.p)\n", null)]
    [InlineData("c3fieldcloT", ClosureField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        return N.need(s.p)\n", "N.need(s.p)")]
    [InlineData("C9 c3bfieldcloTok", ClosureField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        T is Owned\n        return N.need(s.p)\n", null)]
    [InlineData("c4innercloT", ClosureField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        T is Owned\n        return N.need(other.p)\n", "N.need(other.p)")]
    [InlineData("c4binnercloU", ClosureField + "    public func m<U>(self: ref/Self, other: ref/S<U>) -> i32\n        U is Owned\n        return N.need(other.p)\n", null)]
    [InlineData("c5selfclo", ClosureField + "    public func m(self: ref/Self) -> i32\n        return N.need(self.p)\n", "N.need(self.p)")]
    [InlineData("C11 c5bselfclook", ClosureField + "    public func m(self: ref/Self) -> i32\n        T is Owned\n        return N.need(self.p)\n", null)]
    [InlineData("c6fieldcloera", ClosureField + "group U\n    public func use<T>(s: ref/S<T>) -> i32\n        let e: () -> i32 = s.p\n        return e()\n", "s.p\n        return e()")]
    public void ANestedDefinitionsInheritedArgumentsAreReadThroughItsInstance(string id, string program, string? at)
        => AssertOwnedRecord(id, program + "public func main() -> () => ()\n", at);

    // SPEC 3.2.1 (PLAN G846): the Item of a function declared in a Field initializer's Closure is one Type per instantiation of its
    // Container, and its declared signature is read in that instance: through `S<i32>`, `pk(x: T)` takes an i32 (dev reported
    // TypeMismatch_Kd for the valid call), and `S<i64>`'s Item is another Type.
    [Theory]
    [InlineData("    public func use(s: ref/S<i32>) -> i32\n        let f = s.p()\n        return f(1)\n", null)]
    [InlineData("    public func use(s: ref/S<i32>) -> i32\n        let f = s.p()\n        return f(true)\n", nameof(DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData("    public func use(a: ref/S<i32>, b: ref/S<i64>) -> i32\n        var f = a.p()\n        f = b.p()\n        return 0\n", nameof(DiagnosticCode.TypeMismatch_Kd))]
    [InlineData("    public func use(a: ref/S<i32>, b: ref/S<i32>) -> i32\n        var f = a.p()\n        f = b.p()\n        return 0\n", null)]
    public void AnItemsSignatureAndIdentityFollowItsInstance(string use, string? code)
    {
        var source = "struct S<T>\n    public let p = func ()\n        func pk(x: T) -> i32 => 0\n        return pk\n    public init() => ()\ngroup U\n" + use + "public func main() -> () => ()\n";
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

    // The invalid twins: without the clause the parameter or the result needs, the record names that relation.
    [Theory]
    [InlineData("func h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    origin a outlives b\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        let f: (ref/u8 during b) -> i32 = pk\n        return f(other)\n    return 0", "UnprovenOriginContract_Kd pk: the 1st parameter requires b outlives a, which is not proven")]
    [InlineData("func h(anchor0: ref/u8 during a, mid: ref/u8 during c, other: ref/u8 during b) -> i32\n    origin b outlives a\n    if true\n        func pk(x: ref/u8 during a) -> ref/u8 during a => x\n        let f: (ref/u8 during b) -> ref/u8 during c = pk\n        let r = f(other)\n        return 0\n    return 0", "UnprovenOriginContract_Kd pk: the result requires a outlives c, which is not proven")]
    [InlineData("func h<T>(x: ref/T during a, o: ref/T during b) -> i32\n    if true\n        func pk(y: ref/T during a) -> i32 => 0\n        let f: (ref/T during b) -> i32 = pk\n        return f(o)\n    return 0", "UnprovenOriginContract_Kd pk: the 1st parameter requires b outlives a, which is not proven")]
    [InlineData("func apply(g: (ref/u8 during q) -> i32, r: ref/u8 during q) -> i32 => 0\nfunc h(anchor0: ref/u8 during a, other: ref/u8 during b) -> i32\n    if true\n        func pk(x: ref/u8 during a) -> i32 => 0\n        return apply(pk, other)\n    return 0", "UnprovenOriginContract_Kd pk: the 1st parameter requires b outlives a, which is not proven")]
    public void NestedItemsAreNotErasedWithoutTheEnclosingFunctionsClauses(string body, string record)
    {
        var source = "public func main() => ()\n" + body;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(record, $"{error.Code} {source.Substring(error.Span!.Value.Start, error.Span.Value.Length)}: {error.Label}");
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
