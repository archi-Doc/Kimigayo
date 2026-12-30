// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class GenericStorageEmissionTest
{
    internal const string Box = "struct Box<T>\n    let value: T\n    public init(value: T) => self.value = value@move\n    public func take(self: Self) -> T => self.value@move\n";
    private const string Choose = "func choose<T>(a: T, b: T, first: bool) -> T => if first => a@move else => b@move\n";
    private const string Holder = "struct Holder<s/T>\n    public let value: s/T\n    public init(value: s/T) => self.value = value@move\n";
    private const string Item = "struct Item\n    public let id: i32 = 7\n";

    // A pair struct whose own `drop` prints (APairSlotInstanceDropsItsFieldInEachCase).
    private const string Loud = "struct Loud<h/V>\n    h is owner or uniq\n    public var b: V\n    public init(b: V) => self.b = b@move\n    drop => Console.writeLine(\"Loud dropped\")\n";

    private const string Anchored = "struct Pair<s/T, U> {origin a}\n    s is value or valueborrow\n    public let anchor: ref{a}/i32\n    public let value: s/T\n    public let other: s{a}/U\n" +
        "    public init(anchor: ref{a}/i32, value: s/T, other: s{a}/U)\n        self.anchor = anchor\n        self.value = value@move\n        self.other = other@move\n";

    // Two pair binders, a clause between the header slots and a Field nesting both binders' layers.
    private const string NestedPair = "struct Pair<s/T, t/U> {origin a, origin b}\n    s is value or valueborrow\n    t is value or valueborrow\n    b outlives a\n    public let anchor: ref{a}/i32\n    public let anchor2: ref{b}/i32\n    public let value: s/T\n    public let other: t/U\n    public let both: s{a}/t{b}/i64\n" +
        "    public init(anchor: ref{a}/i32, anchor2: ref{b}/i32, value: s/T, other: t/U, both: s{a}/t{b}/i64)\n        self.anchor = anchor\n        self.anchor2 = anchor2\n        self.value = value@move\n        self.other = other@move\n        self.both = both@move\n";

    private const string Token = "struct Token\n    let id: i32\n    public init(id: i32) => self.id = id\n    drop\n        if self.id == 1 => Console.writeLine(\"one\")\n        if self.id == 2 => Console.writeLine(\"two\")\n        if self.id == 3 => Console.writeLine(\"three\")\n        if self.id == 4 => Console.writeLine(\"four\")\n";

    public static TheoryData<string, string, string> Fixtures => new()
    {
        { "String", Box + "let b = Box<string>.init(\"text\")\nConsole.writeLine(b@move.take())", "text\n" },
        { "Array", Box + "let b = Box<[3 of i32]>.init([2, 4, 6])\nvar total = 0\nfor x in b@move.take() => total += x\nrequire total == 12 else => $abort(\"array\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "Scalars", Box + "let a = Box<i32>.init(42)\nlet b = Box<bool>.init(true)\nrequire a@move.take() == 42 and b@move.take() else => $abort(\"scalar\")", string.Empty },
        { "Unit", Box + "let b = Box<()>.init(())\nb@move.take()\nConsole.writeLine(\"ok\")", "ok\n" },
        { "EmptyArray", Box + "let b = Box<[0 of i32]>.init([])\nfor x in b@move.take() => $abort(\"empty\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "ChooseBoth", Choose + "Console.writeLine(choose(\"first\", \"other\", true))\nConsole.writeLine(choose(\"other\", \"second\", false))", "first\nsecond\n" },
        { "ChooseCopy", Choose + "let a: i32 = 12\nlet b: i32 = 30\nrequire choose(a, b, true) + choose(a, b, false) == a + b else => $abort(\"copy\")", string.Empty },
        { "ChoiceDestruction", Token + Choose + "do\n    let selected = choose(Token.init(1), Token.init(2), true)\n    Console.writeLine(\"returned\")\ndo\n    let selected = choose(Token.init(3), Token.init(4), false)\n    Console.writeLine(\"returned second\")", "two\nreturned\none\nthree\nreturned second\nfour\n" },
        { "BoxDestruction", Token + Box + "do\n    let box = Box<Token>.init(Token.init(1))\n    let value = box@move.take()\n    Console.writeLine(\"taken\")\nConsole.writeLine(\"done\")", "taken\none\ndone\n" },
        { "UnusedBox", Token + Box + Choose + "do\n    let box = choose(Box<Token>.init(Token.init(1)), Box<Token>.init(Token.init(2)), true)\n    let value = box@move.take()\n    Console.writeLine(\"taken\")", "two\ntaken\none\n" },
        { "CopyPremise", "func again<T>(value: T) -> T\n    T is Copy\n    let first = value\n    return value\nrequire again<i32>(42) == 42 else => $abort(\"copy\")", string.Empty },
        { "CopyBox", Box.Replace("    let value: T", "    Self is Copy when T is Copy\n    let value: T") + "let b = Box<i32>.init(42)\nrequire b.take() + b.take() == 84 else => $abort(\"copy box\")", string.Empty },
        { "MultiField", Token + "struct Pair<T>\n    let first: T\n    let second: T\n    let third: T\n    public init(a: T, b: T, c: T)\n        self.first = a@move\n        self.second = b@move\n        self.third = c@move\n    public func take(self: Self) -> T => self.first@move\ndo\n    let pair = Pair<Token>.init(Token.init(1), Token.init(2), Token.init(3))\n    let first = pair@move.take()\n    Console.writeLine(\"returned\")", "three\ntwo\nreturned\none\n" },
    };

    // SPEC 8.1.1, 8.1.2, 8.15: a struct Field of pair Type stores the instance's Type in every admitted Semantics, the original
    // `s/T`, an application `s/U` and its conditional slot `s{a}/U` alike; each header slot is anchored by a stored Origin.
    // NestedField forms its instances over a function's input Origin and over Borrows of script locals, each its own finite Origin, under
    // Pair's clause (PLAN G966).
    public static TheoryData<string, string, string> PairFixtures => new()
    {
        { "Ref", Holder + "let n: i32 = 3\nlet h = Holder<ref/i32>.init(n@ref)\nConsole.writeLine(\"\\(h.value)\")", "3\n" },
        { "Uniq", Holder + "var n: i32 = 3\nlet h = Holder<uniq/i32>.init(n@uniq)\nConsole.writeLine(\"\\(h.value)\")", "3\n" },
        { "Owner", Holder + "let h = Holder<i32>.init(4)\nConsole.writeLine(\"\\(h.value)\")", "4\n" },
        { "Inferred", Holder + "let n: i32 = 3\nlet h = Holder.init(n@ref)\nConsole.writeLine(\"\\(h.value)\")", "3\n" },
        { "Obj", Item + Holder + "let owner = Item.init()@obj\nlet h = Holder<obj/Item>.init(owner@move)\nConsole.writeLine(\"\\(h.value.id)\")", "7\n" },
        { "ObjRef", Item + Holder + "let owner = Item.init()@obj\nlet h = Holder<objref/Item>.init(owner@objref)\nConsole.writeLine(\"\\(h.value.id)\")", "7\n" },
        { "Raw", Holder + "var n: i32 = 3\nlet h = Holder<raw/i32>.init(n@raw)\nConsole.writeLine(\"ok\")", "ok\n" },
        { "Destructor", Holder + "    drop\n        Console.writeLine(\"drop\")\ndo\n    let n: i32 = 3\n    let h = Holder<ref/i32>.init(n@ref)\n    Console.writeLine(\"\\(h.value)\")", "3\ndrop\n" },
        { "UniqWrite", Holder.Replace("    public let value", "    public var value") + "var n: i32 = 3\nvar h = Holder<uniq/i32>.init(n@uniq)\nh.value@follow = 9\nConsole.writeLine(\"\\(h.value)\")\nConsole.writeLine(\"\\(n)\")", "9\n9\n" },
        { "NestedCapture", Holder.Replace("    public let value", "    s is value or valueborrow\n    public let value") + "let n: i32 = 3\nlet inner = Holder<ref/i32>.init(n@ref)\nlet outer = Holder.init(inner@ref)\nConsole.writeLine(\"\\(outer.value@follow.value)\")\nlet f = func [outer@move] () -> i32 => outer.value@follow.value@follow\nConsole.writeLine(\"\\(f())\")", "3\n3\n" },
        { "ArrayLiteral", Holder + "let n: i32 = 3\nlet m: i32 = 4\nlet a = Holder<ref/i32>.init(n@ref)\nlet b = Holder<ref/i32>.init(m@ref)\nvar xs = [a@move, b@move]\nConsole.writeLine(\"\\(xs[1].value)\")\nlet c = Holder<ref/i32>.init(n@ref)\nxs.append(c@move)\nConsole.writeLine(\"\\(xs.length)\")", "4\n3\n" },
        { "Application", Anchored + "let k: i32 = 9\nlet y: i64 = 7\nlet h = Pair<ref/i32, i64>.init(k@ref, k@ref, y@ref)\nlet g = Pair<i32, i64>.init(k@ref, 5, 6)\nvar w: i32 = 1\nvar z: i64 = 8\nlet u = Pair<uniq/i32, i64>.init(k@ref, w@uniq, z@uniq)\nConsole.writeLine(\"\\(h.other) \\(g.other) \\(u.value)\")", "7 6 1\n" },
        { "OwnerLayerArgument", "struct D<t/X> {origin r}\n    t is owner or ref\n    public var y: Option<t{r}/X>\n    public init() => self.y = .None\nfunc f<s/T>(z: s/T, d: Option<D<s/ref{origin o}/ref{origin a}/i32>>) -> i32\n    s is owner\n    return 7\nfunc k(x: ref{origin o}/ref{origin a}/i32) -> i32 => f(0, .None)\nlet i: i32 = 1\nlet r = i@ref\nConsole.writeLine(\"\\(k(r@ref))\")", "7\n" }, // PLAN G2904: w-run2-v (V, blind 0.85): owner/V splits as V does at a call; CheckFaulted_Kd before
        { "BaseLayerSupplied", "contract Only<w/Z>\n    w is owner\nstruct Tag\n    Self is Only<bool>\n    public init() => ()\nopen struct E<Q>\n    public let q: Q\n    public init(q: Q) => self.q = q@move\nopen struct F<s2/T2>: E<T2>\n    s2 is owner or ref\n    public init(q: T2) : base(q@move) => ()\nstruct H<t/Y, X> {origin c}: F<t{static}/ref{c}/i32>\n    X is Only<t/Y>\n    public init(w: ref{c}/i32) : base(w) => ()\n    public func take(self: ref/Self) -> i32 => self.q\npublic func main()\n    let k: i32 = 41\n    let h = H<bool, Tag>.init(k@ref)\n    Console.writeLine(\"\\(h.take() + 1)\")\n", "42\n" }, // PLAN G4046: H stores an i32, once a premise that another clause supplies makes `t/U` its target; the build was broken before
        // PLAN G2904: what each `s{e}/U` states, `prem` proves; without it these read a freed value (AnAnnotatedOriginalPairIsALayerOverItsTarget).
        { "OwnLayerLocal", "contract Lend\n    func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\nstruct Vv {origin a}\n    Self is Lend\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\nfunc carry<s/U>(o: U, p: ref{origin e}/i32, d0: s/U, prem: Option<ref{e}/U>) -> ref{e}/i32\n    s is ref\n    U is Lend\n    let g = func [] (w: Option<s{e}/U>, v: U) -> ref{e}/i32 => v.lend(.None)\n    let w: Option<s{e}/U> = .None\n    return g(w@move, o@move)\nfunc run() -> i32\n    let one: i32 = 1\n    var d = one@ref\n    var own: Array<i32> = [7, 7]\n    let d5 = Vv.init(own[0]@ref)\n    d = carry(Vv.init(own[0]@ref), one@ref, d5@ref, .None)\n    let read = d@follow\n    own = [9, 9, 9]\n    return read\nConsole.writeLine(\"read \\(run())\")", "read 7\n" },
        { "OwnLayerTypeArgument", "contract Lend\n    func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\nstruct Vv {origin a}\n    Self is Lend\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\nfunc none<T>() -> Option<T> => .None\nfunc carry<s/U>(o: U, p: ref{origin e}/i32, d0: s/U, prem: Option<ref{e}/U>) -> ref{e}/i32\n    s is ref\n    U is Lend\n    let g = func [] (w: Option<s{e}/U>, v: U) -> ref{e}/i32 => v.lend(.None)\n    return g(none<s{e}/U>(), o@move)\nfunc run() -> i32\n    let one: i32 = 1\n    var d = one@ref\n    var own: Array<i32> = [7, 7]\n    let d5 = Vv.init(own[0]@ref)\n    d = carry(Vv.init(own[0]@ref), one@ref, d5@ref, .None)\n    let read = d@follow\n    own = [9, 9, 9]\n    return read\nConsole.writeLine(\"read \\(run())\")", "read 7\n" },
        { "OwnLayerFunctionResult", "group P5041o\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    struct Kp {origin at}\n        Self is Copy\n        public let r: ref{at}/i32\n        public init(r: ref{at}/i32) => self.r = r\n    func pick(v: Vv{origin a}, p: ref{origin z}/i32) -> (Kp{z}, (Option<ref{z}/Vv{a}>, i32))\n        return (Kp.init(v.lend(.None)), (.None, 0))\n    func carry<s/U>(o: U, p: ref{origin e}/i32, d0: s/U, g: (U, ref{e}/i32) -> (Kp{e}, (Option<s{e}/U>, i32)), prem: Option<ref{e}/U>) -> Kp{e}\n        s is ref\n        U is Lend\n        return g(o@move, p).0\n    func step(o: ref{origin b}/i32, p: ref{origin e}/i32) -> Kp{e}\n        b outlives e\n        let d5 = Vv.init(o)\n        return carry(Vv.init(o), p, d5@ref, pick, .None)\n    public func run() -> i32\n        let one: i32 = 1\n        var d = Kp.init(one@ref)\n        var own: Array<i32> = [7, 7]\n        let d5 = Vv.init(own[0]@ref)\n        d = step(own[0]@ref, one@ref)\n        let read = d.r@follow\n        own = [9, 9, 9]\n        return read\nConsole.writeLine(\"read \\(P5041o.run())\")", "read 7\n" },
        { "OptionField", "struct Holder<s/T>\n    s is value or valueborrow\n    public let value: Option<s/T>\n    public init(value: Option<s/T>) => self.value = value@move\nlet n: i32 = 3\nlet h = Holder<ref/i32>.init(.Some(n@ref))\nlet g = Holder<i32>.init(.None)\nmatch h.value\n    .Some(let v) => Console.writeLine(\"\\(v@follow)\")\n    .None => Console.writeLine(\"none\")\nmatch g.value\n    .Some(let v) => Console.writeLine(\"\\(v)\")\n    .None => Console.writeLine(\"none\")", "3\nnone\n" },
        { "PairOptionField", "struct Pair<s/T, U> {origin a}\n    s is value or valueborrow\n    public let anchor: ref{a}/i32\n    public let value: s/T\n    public let other: s{a}/Option<U>\n    public init(anchor: ref{a}/i32, value: s/T, other: s{a}/Option<U>)\n        self.anchor = anchor\n        self.value = value@move\n        self.other = other@move\nlet k: i32 = 9\nlet y: Option<i64> = .Some(7)\nlet h = Pair<ref/i32, i64>.init(k@ref, k@ref, y@ref)\nlet g = Pair<i32, i64>.init(k@ref, 5, .Some(6))\nConsole.writeLine(\"ok\")", "ok\n" },
        { "ArrayField", "struct Pair<s/T, U> {origin a}\n    s is value or valueborrow\n    public let anchor: ref{a}/i32\n    public let value: s/T\n    public let other: Array<s{a}/U>\n    public init(anchor: ref{a}/i32, value: s/T, other: Array<s{a}/U>)\n        self.anchor = anchor\n        self.value = value@move\n        self.other = other@move\nlet k: i32 = 9\nlet g = Pair<i32, i64>.init(k@ref, 5, [6, 7])\nConsole.writeLine(\"\\(g.other.length)\")", "2\n" },
        { "NestedField", NestedPair + "func build(x: ref/i32, w: ref{x}/ref{x}/i64)\n    let h = Pair<ref/i32, ref/i32>.init(x, x, x, x, w)\n    let g = Pair<i32, i32>.init(x, x, 5, 6, 8)\nlet k: i32 = 9\nlet y: i64 = 7\nlet r = y@ref\nbuild(k@ref, r@ref)\nlet h = Pair<ref/i32, ref/i32>.init(k@ref, k@ref, k@ref, k@ref, r@ref)\nlet g = Pair<i32, i32>.init(k@ref, k@ref, 5, 6, 8)\nConsole.writeLine(\"\\(h.other) \\(g.other)\")", "9 6\n" },
        { "EnumPayload", "enum Choice<s/T, U> {origin a}\n    s is owner or ref\n    First(s/T)\n    Second(s{a}/U)\nlet y: i64 = 7\nlet c: Choice<ref/i32, i64> = .Second(y@ref)\nlet d: Choice<i32, i64> = .Second(8)\nConsole.writeLine(\"ok\")", "ok\n" },
        { "ObjectFamily", "struct Node\n    public let n: i32\n    public init(n: i32) => self.n = n\nstruct Pair<s/T, U>\n    s is object\n    U is ObjectPayload\n    public let value: s/T\n    public let other: s/U\n    public init(value: s/T, other: s/U)\n        self.value = value@move\n        self.other = other@move\nlet a = Node.init(1)@obj\nlet b = Node.init(2)@obj\nlet h = Pair<obj/Node, Node>.init(a@move, b@move)\nConsole.writeLine(\"ok\")", "ok\n" },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Executes(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("GenericStorage" + name, source, stdout);

    [Theory]
    [MemberData(nameof(PairFixtures))]
    public void PairFieldsExecute(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("GenericStoragePair" + name, source, stdout);

    // SPEC 8.15.2, 16.3.1, 16.3.2 (G1514's B5, wrong code before): a local instance formed over a pair slot, `Plain<s/T>` or `Loud<s/T>` with
    // `T = Res`, is destroyed with its Field `b: T` in each case, after Loud's own `drop`: the owner call drops Res 1 (then its unused `w`,
    // Res 2) before it returns, the uniq call Res 3, and `main` Res 4.
    [Theory]
    [InlineData("Plain", "func caller<s/T>(z: T, w: s/T)\n    s is owner or uniq\n    let plain = Plain<s/T>.init(z@move)\n", "Res 1 dropped\nRes 2 dropped\nowner call done\nRes 3 dropped\nuniq call done\nRes 4 dropped\n")]
    [InlineData("Loud", Loud + "func caller<s/T>(z: T, w: s/T)\n    s is owner or uniq\n    let loud = Loud<s/T>.init(z@move)\n", "Loud dropped\nRes 1 dropped\nRes 2 dropped\nowner call done\nLoud dropped\nRes 3 dropped\nuniq call done\nRes 4 dropped\n")]
    public void APairSlotInstanceDropsItsFieldInEachCase(string name, string program, string stdout)
        => ScalarEmissionTest.EmitFixture(
            "GenericStoragePairSlot" + name, GenericCaseDiagnosticTest.Res + GenericCaseDiagnosticTest.Plain + program + GenericCaseDiagnosticTest.BothCasesMain, stdout);

    // R7-T1 (IMPL 21.3.1, A.4; the Middle's RP17): a program per form of a finite Type past Binding's storage bound that no called signature
    // carries (InstanceCollectorTest.AFiniteTypePastBindingsBoundIsAnInstance) is generated and runs: a local behind raw over Box^62 and
    // over the deepest accepted Box^450 (no host-stack exhaustion at code generation), behind ref over Box^64, behind raw and ref over a
    // 65-ring, a handle in a generic struct's Field, a by-value local over the ring, a chain of 19 distinct functions forming 8,101 layers
    // and its last function's local forming 8,153, pick<T>(value: T) over Option^32<ref/i32> in a body holding no Loan, which prints
    // nothing (labelled V, c3\labels.tsv W1a; A5 checks only a body holding a Loan), a Closure's result past the bound (B1), and a
    // generic struct's Field and enum's Case payload within IMPL A.4's height and an instance past it named only as a Type argument.
    // R7-T1 c4: a requirement call's witness and a comparison's over a Self past Binding's bound (req80 at Wrap^80<i32>; cmpGen79 a Tuple's
    // Requirement leaf, cmpNest79 a nested Tuple's Composite part, at T = Wrap^79<i32>, whose `not (w == w)` holds only where Wrap's
    // equals, false, runs), U.tag() at a Self of height 8,192 after the chain (dispatch91) and U.get() at S<Box^80<T>> in both clause
    // orders, whose selection judges both conformances within the height (names80, namesSwap80; at Box^90 both orders record the limit).
    [Theory]
    [InlineData("raw62")]
    [InlineData("raw450")]
    [InlineData("ref64")]
    [InlineData("rawRing65")]
    [InlineData("refRing65")]
    [InlineData("field64")]
    [InlineData("valRing65")]
    [InlineData("chain19")]
    [InlineData("local50")]
    [InlineData("pick32", "")]
    [InlineData("closure65")]
    [InlineData("wfield50")]
    [InlineData("wcase50")]
    [InlineData("warg150")]
    [InlineData("req80")]
    [InlineData("cmpGen79")]
    [InlineData("cmpNest79")]
    [InlineData("dispatch91")]
    [InlineData("names80")]
    [InlineData("namesSwap80")]
    public void DeepTypesExecute(string shape, string stdout = "ok\n")
        => ScalarEmissionTest.EmitFixture("GenericStorageDeep" + char.ToUpperInvariant(shape[0]) + shape[1..], InstanceCollectorTest.DeepSource(shape), stdout);

    // The same instances keep the ordinary checks: a Loan the stored reference holds, an escape beyond its Borrow, a bare transfer
    // and a pair application without an Object Target (SPEC 8.1.2: the slot is present, so its formation needs the target). The escape
    // is A5's one record at `h@move` (R7-O1 H; its twin at `return h@move`, H0b §5.4, R4-M108, H3b T50, went with Binding's record).
    [Theory]
    [InlineData(Holder + "var n: i32 = 3\nlet h = Holder<ref/i32>.init(n@ref)\nn = 4\nConsole.writeLine(\"\\(h.value)\")", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(Holder + "func leak() -> Holder<ref{static}/i32>\n    let n: i32 = 3\n    let h = Holder<ref/i32>.init(n@ref)\n    return h@move\nlet h = leak()\nConsole.writeLine(\"\\(h.value)\")", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("struct Holder<s/T>\n    public let value: s/T\n    public init(value: s/T) => self.value = value\nlet n: i32 = 3\nlet h = Holder<ref/i32>.init(n@ref)\nConsole.writeLine(\"\\(h.value)\")", nameof(DiagnosticCode.TransferRequired_Kd))]
    [InlineData("struct Holder<s/T, U> {origin a}\n    let value: s/T\n    let other: s{a}/U\nConsole.writeLine(\"unused\")", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    public void PairFieldsKeepTheirChecks(string source, params string[] codes)
        => Assert.Equal(codes, DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));

    [Theory]
    [InlineData(Box + "let value = Box<string>.init(\"value\")\nConsole.writeLine(value@move.take())")]
    [InlineData("group Outer\n    public group Inner\n        public func choose<T>(a: T, b: T, first: bool) -> T => if first => a@move else => b@move\nConsole.writeLine(Outer.Inner.choose(\"a\", \"b\", true))")]
    public void GenericCallsBind(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData(Box + "let value = Box<string>.init(\"value\")\nConsole.writeLine(value@move.take())", true)]
    [InlineData(Box + "let value = Box<string>.init(\"value\")\nConsole.writeLine(value@move.take())\nConsole.writeLine(value@move.take())", false)]
    [InlineData("struct Box<T>\n    let value: T\n    public init(value: T) => self.value = value@move\n    public func take(self: Self) -> T => self.value@move\n    drop => ()\nConsole.writeLine(\"unused\")", false)]
    [InlineData("struct Box<T>\n    let value: T\n    public init(value: T) => self.value = value@move\n    public func twice(self: Self) -> T\n        let first = self.value@move\n        return self.value@move\nConsole.writeLine(\"unused\")", false)]
    public void ChecksGenericOwnershipAtDefinition(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(valid, c.Analysis.IsVerified);
    }

    [Theory]
    [InlineData(Box + "let value = Box<i32>.init(\"wrong\")")]
    [InlineData(Box + "let value = Box<i32>.init()")]
    [InlineData(Box + "let value = Box<i32>.init(1)\nvalue.value")]
    [InlineData(Choose + "choose(\"text\", true, true)")]
    [InlineData("func twice<T>(value: T) -> T\n    let first = value@move\n    return value@move\nlet actual = twice<i32>(42)")]
    [InlineData("func twice<T>(value: T) -> T\n    let first = value@move\n    return value@move\nConsole.writeLine(\"unused\")")]
    [InlineData("func copied<T>(value: T) -> T\n    T is Copy\n    return value\nConsole.writeLine(copied<string>(\"text\"))")]
    public void RejectsInvalidInputsBeforeEmission(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }

    // SPEC 21.3.1, IMPL 21.3: a function Item and a direct call of the same instance call its one generated function.
    [Fact]
    public void AFunctionItemSharesTheInstanceOfADirectCall()
    {
        var c = MinimalEmissionTest.Analyze(Choose + "let pick = choose<i32>\nlet n = pick(1, 2, false)\nlet m = choose<i32>(3, 4, true)");
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var startup = GeneratedIr.Parse(CompilationTestHelper.WriteIr(c)).Startup;
        var calls = startup.Instructions.Where(static x => x.Callee?.Signature == "internal i32 (i32, i32, i1)").ToArray();
        Assert.Equal(2, calls.Length);
        Assert.Same(calls[0].Callee, calls[1].Callee);
    }

    [Theory]
    [InlineData("i32", "4")]
    [InlineData("bool", "true")]
    public void MonomorphizesNestedGenericCalls(string type, string value)
    {
        // SPEC 21.3.1: the forwarded call inside outer<T> binds to inner's own instance under outer's substitution.
        const string Nested = "func inner<T>(value: T, n: i32) -> i32 => n + 1\nfunc outer<T>(value: T, n: i32) -> i32 => inner<T>(value@move, n)\n";
        ScalarEmissionTest.EmitFixture("GenericStorageNestedCall" + type, Nested + $"require outer<{type}>({value}, 1) == 2 else => $abort(\"nested\")", string.Empty);
    }

    // SPEC 8.15.3: T -> Box<T> re-enters grow with ever new keys; generation stops with a resource failure, distinguished from semantic and
    // representation errors.
    [Fact]
    public void GrowingSubstitutionKeysAreResourceDiagnosed()
        => MinimalEmissionTest.AssertGenerationResourceLimit(Box + "func grow<T>(value: T, n: i32) -> i32 => if n == 0 => 0 else => grow<Box<T>>(Box<T>.init(value@move), n - 1)\nlet r = grow<i32>(1, 3)", "grow<Box<T>>(Box<T>.init(value@move), n - 1)");

    [Fact]
    public void SelectedSpecializationIsNeverReplacedByTheGenericBody()
    {
        const string Source = "func count<T>(value: T) -> i32 => 77\nspecialize func count<i32>(value: i32) -> i32 => 5\nrequire count<i32>(1) == 5 and count<i64>(1) == 77 else => $abort(\"selection\")";
        // The selected body is called directly (SPEC 21.3); no transitional entry or shared body remains.
        ScalarEmissionTest.EmitFixture("GenericStorageSelectedSpecialization", Source, string.Empty);
    }

    [Fact]
    public void RebindingInvalidatesEntriesAndRestoresOnlyCurrentTypes()
    {
        var c = MinimalEmissionTest.Analyze(Box + "let b = Box<i32>.init(42)\nrequire b@move.take() == 42 else => $abort(\"value\")");
        for (var i = 0; i < 3; i++)
        {
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
            c.Bind();
            Assert.False(c.Generate(TextWriter.Null));
            c.Binding.CheckStartup(OutputKind.Application);
            Assert.True(c.Analyze().IsVerified);
        }

        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }
}
