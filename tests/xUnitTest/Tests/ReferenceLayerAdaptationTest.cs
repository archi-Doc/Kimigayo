// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 10.2: at a fixed expected ref/U, safe reference layers ending in U yield one shared reference; the
/// innermost ref layer is Copied with its own Origin and uniq layers below it are shared-Reborrowed. The row's exclusive mode (SPEC
/// 7.3.3): a Receiver Expression below several layers whose path and layers grant it is one exclusive reference through them.</summary>
public class ReferenceLayerAdaptationTest
{
    // SPEC 7.3.3, 9.6.1: a struct with a receiver of each object-kind row (ref/Self, uniq/Self, objuniq/Self, objref/Self, results within
    // them), a Base whose objref/Self member a Leaf projects, and a struct storing a reference (OriginRelationDiagnosticTest and
    // SharedObjectOwnershipTest read them).
    internal const string ObjectNode = "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func get(self: ref/Self) -> i32 => self.n\n    public func bump(self: uniq/Self) => self.n += 1\n    public func poke(self: objuniq/Self) => ()\n    public func view(self: objref/Self) -> ref/i32 => self.n@ref\n    public func cell(self: ref/Self) -> ref/i32 => self.n@ref\n    public func slot(self: objuniq/Self) -> uniq/i32 => self.n@uniq\n";
    internal const string ObjectBase = "open struct Base\n    public var value: i32 = 7\n    public init() => ()\n    public func view(self: objref/Self) -> ref/i32 => self.value@ref\nstruct Leaf : Base\n    public init() : base() => ()\n";
    internal const string KeptView = "struct Keep {a}\n    public var v: ref/i32 during a\n";
    private const string Node = "struct Node\n    public var id: i32\n    public init(id: i32) => self.id = id\nfunc validate(node: ref/Node) -> i32 => node.id\n";
    private const string Meter = "struct Meter\n    public var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\n";
    private const string Two = "struct Two<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    var first: T\n    public var uniqCalls: i32 = 0\n    public init(first: T) => self.first = first@move\n    public func index(self, key: ref/isize) -> ref/T during self => self.first@ref\n    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self\n        self.uniqCalls += 1\n        return self.first@uniq\n";
    private const string One = "struct One<T>\n    Self is Indexable<isize>\n    associate Element is T\n    var first: T\n    public init(first: T) => self.first = first@move\n    public func index(self, key: ref/isize) -> ref/T during self => self.first@ref\n";
    private const string Gauge = "struct Gauge\n    public var hits: i32 = 0\n    public computed level: i32\n        get() -> i32 => self.hits\n        set(value: i32) -> () => self.hits = value\n    public init() => ()\n";
    private const string Pot = "struct Pot\n    public var n: i32 = 0\n    public init() => ()\n    public func absorb(self: uniq/Self, other: ref/Pot) => self.n += other.n\n";
    private const string Lent = "struct Lent\n    public var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\n    public func peek(self) -> i32 => self.n\n    public func me(self: uniq/Self) -> uniq/Lent during self => self\n";
    private const string Viewed = "struct Viewed\n    public var n: i32 = 0\n    public init() => ()\n    public func peek(self: ref/Self) -> i32 => self.n\n    public func poke(self: objuniq/Self) => ()\n    public func look(self: objref/Self) -> i32 => self.n\n";
    private const string Bump = "contract Bump\n    func bump(self: uniq/Self)\n";
    private const string Bumped = Bump + "struct Meter\n    Self is Bump\n    public var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\n";
    private const string PairBump = Bumped + "func f<s/T, U>(g: uniq/(s/U during b), m: s/T) -> ()\n    s is owner or uniq\n    U is Bump\n    g.bump()\n";
    private const string Bound = "func f(values: uniq/Array<uniq/(uniq/Meter during a) during b>)";
    private const string LentBound = Lent + "func f(values: uniq/Array<uniq/(uniq/Lent during a) during b>)";
    private const string LentOne = Lent + "func f(values: uniq/Array<uniq/Lent during a>)";

    // The declarations of the transferred references' rows, ending in the body of `f`.
    private const string Transferred = "struct Node\n    public var id: i64\n    public init(id: i64) => self.id = id\n" +
        "func pass<T>(v: T) -> T => v@move\nfunc use(v: i64) -> () => ()\nfunc read(v: ref/i64) -> () => ()\nfunc write(v: uniq/i64) -> () => ()\nfunc own(v: Node) -> () => ()\n" +
        "func refer<T>(v: ref/T) -> i32 => 1\nfunc twice<T>(v: T) -> T\n    T is PrimitiveInteger\n    return v + v\n" +
        "func over(v: uniq/(uniq/i64 during a)) -> bool => true\nfunc over(v: ref/i64) -> i64 => 1\n" +
        "func f(c: bool, d: i32, n: ref/i64, u: uniq/i64, u2: uniq/i64, uu: uniq/(uniq/i64 during a) during b, o: objuniq/Node, no: uniq/Node, nv: (Never, i32)) -> ()\n    ";

    private const string SequenceBelow =
        "func bump(uu: uniq/(uniq/Array<i32> during a) during b)\n    uu[0] = uu[1] + 40\n" +
        "func last(rr: ref/(ref/[3 of i32] during a) during b) -> i32 => rr[2]\n" +
        "func count(rr: ref/(ref/[3 of i32] during a) during b) -> isize => rr.length\n" +
        "func first<s/T>(x: s/Array<i32>, m: s/T) -> i32\n    s is owner or uniq\n    return x[0]\n" +
        "func size<s/T>(x: s/Array<i32>, m: s/T) -> isize\n    s is owner or uniq\n    return x.length\n" +
        "var values: Array<i32> = [1, 2]\nvar r = values@uniq\nbump(r@uniq)\nrequire values[0] == 42 and values[1] == 2 else => $abort(\"write\")\n" +
        "Console.writeLine(\"written\")\n" +
        "let fixed: [3 of i32] = [5, 6, 7]\nlet f = fixed@ref\nrequire last(f@ref) == 7 and count(f@ref) == 3 else => $abort(\"read\")\n" +
        "Console.writeLine(\"read\")\n" +
        "var n: i32 = 0\nrequire first(values@uniq, n@uniq) == 42 and size(values@uniq, n@uniq) == 2 else => $abort(\"uniq\")\n" +
        "let owned: Array<i32> = [9, 8, 7]\nrequire first<i32>(owned@move, 1) == 9 else => $abort(\"owner\")\nlet more: Array<i32> = [1]\n" +
        "require size<i32>(more@move, 1) == 1 else => $abort(\"size\")\nConsole.writeLine(\"pair\")";

    [Theory]
    [InlineData("SharedThroughExclusive", Node + "var first = Node.init(1)\nvar second = Node.init(2)\nlet nodes: [2 of uniq/Node] = [first@uniq, second@uniq]\nvar total: i32 = 0\nfor node in nodes\n    total += validate(node)\nrequire total == 3 else => $abort(\"total\")\nConsole.writeLine(\"ok\")", "ok\n")]
    [InlineData("InnerSharedCopied", "let x = \"a\"\nlet y = \"b\"\nlet names: [2 of ref/string] = [x@ref, y@ref]\nfor name in names\n    let view: ref/string = name\n    Console.writeLine(view)", "a\nb\n")]
    [InlineData("SharedBelowExclusive", "var n = 7\nlet r = n@ref\nvar holder: [1 of ref/i32] = [r]\nfor h in holder@uniq\n    let inner: ref/i32 = h\n    require inner == 7 else => $abort(\"inner\")\nConsole.writeLine(\"ok\")", "ok\n")]
    [InlineData("OptionPayload", Node + "func report(found: ref/Node? during a) -> i32\n    return match found\n        .Some(let hit) => validate(hit)\n        .None => 0\nvar total: i32 = 0\nlet third = Node.init(3)\nrequire validate(third@ref) == 3 else => $abort(\"direct\")\nConsole.writeLine(\"ok\")", "ok\n")]
    [InlineData("UniqTemporary", Node + "func pass(n: uniq/Node) -> uniq/Node => n\nvar a = Node.init(4)\nrequire validate(pass(a@uniq)) == 4 else => $abort(\"temporary\")\nConsole.writeLine(\"ok\")", "ok\n")]
    [InlineData("DictionaryIndex", "func get(m: ref/Dictionary<i32, i32>) -> i32 => m[1]\nlet m = [1: 42]\nrequire get(m) == 42 else => $abort(\"value\")", "")]
    [InlineData("DictionaryNestedIndex", "func get(m: ref/(ref/Dictionary<i32, i32> during b)) -> i32 => m[1]\nlet m = [1: 42]\nlet inner = m@ref\nlet outer = inner@ref\nrequire get(outer) == 42 else => $abort(\"value\")", "")]
    public void OneSharedReferenceThroughLayers(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("ReferenceLayer" + name, source, stdout);

    // SPEC 7.3.3, 3.4.3, 15.6.2 (PLAN G147 (2) (c)): a uniq/Self receiver below several safe value-reference layers is one exclusive
    // reference through them, the exclusive mode of 10.2's row, where its path and layers grant it: an Array's, a user index's and a
    // Dictionary's element through indexUniq, a var root's element, a Type parameter's terminal; the bump reaches the referent. Two
    // calls in sequence each end their reservation (15.6.7); a setter and a compound update through the layers locate their receiver
    // once (11.3.1, 13.7.2); a generic body's `uniq/(s/U)` under `s is owner or uniq` runs in its owner and its uniq instance (8.1.3);
    // a call result is followed from its temporary (3.4.1); an Exclusive `for` Subject is its entry's receiver through them, and the
    // loop writes every element (14.6.2, 15.1.6).
    [Theory]
    [InlineData("Array", Meter + "func f(values: uniq/Array<uniq/(uniq/Meter during a) during b>) => values[0].bump()\nvar m = Meter.init()\nvar r = m@uniq\nvar rr = r@uniq\nvar vals = [rr@move]\nf(vals@uniq)\nrequire m.n == 1 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("UserIndex", Meter + Two + "func f(values: uniq/Two<uniq/(uniq/Meter during a) during b>) => values[0].bump()\nvar m = Meter.init()\nvar r = m@uniq\nvar rr = r@uniq\nvar two = Two.init(rr@move)\nf(two@uniq)\nrequire two.uniqCalls == 1 else => $abort(\"no indexUniq\")\nrequire m.n == 1 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("Dictionary", Meter + "func f(values: uniq/Dictionary<i32, uniq/(uniq/Meter during a) during b>) => values[1].bump()\nvar m = Meter.init()\nvar r = m@uniq\nvar rr = r@uniq\nvar d = [1: rr@move]\nf(d@uniq)\nrequire m.n == 1 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("VarRoot", Meter + "var m = Meter.init()\nvar r = m@uniq\nvar rr = r@uniq\nvar vals = [rr@move]\nvals[0].bump()\nrequire m.n == 1 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("TypeParameter", Bumped + "func f<U>(g: uniq/(uniq/U during b)) -> ()\n    U is Bump\n    g.bump()\nvar m = Meter.init()\nvar r = m@uniq\nf(r@uniq)\nrequire m.n == 1 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("TwoCalls", Meter + Bound + "\n    values[0].bump()\n    values[0].bump()\nvar m = Meter.init()\nvar r = m@uniq\nvar rr = r@uniq\nvar vals = [rr@move]\nf(vals@uniq)\nrequire m.n == 2 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("SetterCompound", Gauge + "func f(values: uniq/Array<uniq/(uniq/Gauge during a) during b>)\n    values[0].level = 5\n    values[0].level += 1\nvar g = Gauge.init()\nvar r = g@uniq\nvar rr = r@uniq\nvar vals = [rr@move]\nf(vals@uniq)\nrequire g.hits == 6 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("PairOwnerInstance", PairBump + "var m1 = Meter.init()\nlet one: i32 = 1\nf<i32, Meter>(m1@uniq, one)\nrequire m1.n == 1 else => $abort(\"owner\")\nConsole.writeLine(\"ok\")")]
    [InlineData("PairUniqInstance", PairBump + "func run(x: uniq/i32 during q) -> i32\n    var m2 = Meter.init()\n    var r2 = m2@uniq\n    f<uniq/i32 during q, Meter>(r2@uniq, x)\n    return m2.n\nvar n: i32 = 5\nrequire run(n@uniq) == 1 else => $abort(\"uniq\")\nConsole.writeLine(\"ok\")")]
    [InlineData("CallResult", Bumped + "func pass<U>(r: uniq/(uniq/U during a) during b) -> uniq/(uniq/U during a) during b => r\nfunc f<U>(r: uniq/(uniq/U during a) during b) -> ()\n    U is Bump\n    pass(r).bump()\nvar m = Meter.init()\nvar r1 = m@uniq\nf(r1@uniq)\nrequire m.n == 1 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    [InlineData("ForArray", "func f(values: uniq/(uniq/Array<i32> during a) during b)\n    for v in values\n        v@follow += 1\nvar arr: Array<i32> = [1, 2]\nvar r = arr@uniq\nf(r@uniq)\nrequire arr[0] == 2 and arr[1] == 3 else => $abort(\"lost\")\nConsole.writeLine(\"ok\")")]
    public void AnExclusiveReceiverIsOneReferenceThroughLayers(string name, string source)
        => ScalarEmissionTest.EmitFixture("ReferenceLayerExclusiveReceiver" + name, source, "ok\n");

    // The exclusive mode reaches every terminal and layer count below a concrete top layer (three layers, a generic struct, an enum;
    // SPEC 3.4.3) and every Receiver Expression (a `let`-held reference, a Tuple element, an Exclusive `for` Subject: the entry call's
    // receiver, 14.6.2, 15.1.6), and stays a Receiver Expression's: an argument
    // and an unbound method's `self` are ordinary inputs (10.2, 7.3.4). The invalid twins keep the record their one-layer forms have: a
    // shared layer or path (SPEC 15.6.2), a let root (15.1.5), a live shared Loan of the receiver's root or an argument reading it
    // (15.6.2, 15.6.7), an index without indexUniq (4.7.1 step 3). The reference carries 10.2's dependency and its Loan (15.6.3): a result
    // reached through it is contained in `values`, not in `a` alone, and access through the parent waits for the child's last use.
    [Theory]
    [InlineData("func f(values: uniq/Array<uniq/(uniq/(uniq/Meter during a) during b) during c>) => values[0].bump()", null)]
    [InlineData("func f(values: uniq/Array<uniq/(uniq/Array<i32> during a) during b>) => values[0].append(1)", null)]
    [InlineData("enum Mode\n    A\n    B\n    public func flip(self: uniq/Self) => self@follow = Mode.B\nfunc f(values: uniq/Array<uniq/(uniq/Mode during a) during b>) => values[0].flip()", null)]
    [InlineData("func take(m: uniq/Meter) => m.bump()\n" + Bound + " => take(values[0])", nameof(Kimi.DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData(Bound + " => Meter.bump(values[0])", nameof(Kimi.DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData("func f(values: uniq/Array<ref/(uniq/Meter during a) during b>) => values[0].bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("func f(values: ref/Array<uniq/(uniq/Meter during a) during b>) => values[0].bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("func f(values: uniq/Array<uniq/(ref/(uniq/Meter during a) during b) during c>) => values[0].bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("func f(values: ref/Dictionary<i32, uniq/(uniq/Meter during a) during b>) => values[1].bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData(Gauge + "func f(values: ref/Array<uniq/(uniq/Gauge during a) during b>) => values[0].level = 5", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))] // R7-M171, Q13 (recode): was InvalidAssignment_Kd
    [InlineData("func g(rr: uniq/(uniq/Meter during a) during b)\n    let vals = [rr@move]\n    vals[0].bump()", nameof(Kimi.DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData("func g(r: uniq/Meter during a)\n    let vals = [r@move]\n    vals[0].bump()", nameof(Kimi.DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData(Bound + "\n    let view: ref/(Array<uniq/(uniq/Meter during a) during b>) = values\n    values[0].bump()\n    _ = view", nameof(Kimi.DiagnosticCode.CallActivationConflict_Kd))]
    [InlineData(Pot + "func f(values: uniq/Array<uniq/(uniq/Pot during a) during b>) => values[0].absorb(values[1])", nameof(Kimi.DiagnosticCode.CallActivationConflict_Kd))]
    [InlineData(Pot + "func f(values: uniq/Array<uniq/Pot during a>) => values[0].absorb(values[1])", nameof(Kimi.DiagnosticCode.CallActivationConflict_Kd))]
    [InlineData(One + "func f(values: uniq/One<uniq/(uniq/Meter during a) during b>) => values[0].bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData(One + "func f(values: uniq/One<uniq/Meter during a>) => values[0].bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData(Bump + "func f<U>(g: uniq/(uniq/U during a) during b) -> ()\n    U is Bump\n    let h = g\n    h.bump()", null)]
    [InlineData(Bump + "func f<U>(t: uniq/(uniq/(uniq/U during a) during b, i32) during c) -> ()\n    U is Bump\n    t.0.bump()", null)]
    [InlineData(Bump + "func f<U>(t: ref/(uniq/(uniq/U during a) during b, i32) during c) -> ()\n    U is Bump\n    t.0.bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData(LentBound + " -> uniq/Lent during values\n    return values[0].me()", null)]
    [InlineData(LentBound + " -> uniq/Lent during a\n    return values[0].me()", nameof(Kimi.DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(LentOne + " -> uniq/Lent during a\n    return values[0].me()", nameof(Kimi.DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(LentBound + " -> i32\n    let k = values[0].me()\n    let n = values[1].peek()\n    k.bump()\n    return n", nameof(Kimi.DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(LentOne + " -> i32\n    let k = values[0].me()\n    let n = values[1].peek()\n    k.bump()\n    return n", nameof(Kimi.DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(LentBound + " -> i32\n    let k = values[0].me()\n    k.bump()\n    return values[1].peek()", null)]
    [InlineData("func f(values: uniq/(uniq/Array<i32> during a) during b)\n    for v in values\n        v@follow += 1", null)]
    [InlineData("func f(values: uniq/(uniq/Dictionary<i32, i32> during a) during b)\n    for (k, v) in values\n        v@follow += k@follow", null)]
    [InlineData("func f(values: uniq/(uniq/(uniq/Array<i32> during a) during b) during c)\n    for _ in values\n        values.append(1)", nameof(Kimi.DiagnosticCode.ComparisonLoanConflict_Kd))]
    // SPEC 7.3.3, 3.4.3, 13.5.5 (PLAN G1137, G179 (5)): a receiver whose terminal below the layers is an object kind takes the
    // object-kind row there: an objuniq view or an owning obj handle grants uniq/Self and objuniq/Self, an rc handle ref/Self, and a
    // shared layer the shared receivers; a shared layer on the path or an rc or arc payload denies exclusive access (15.6.2); a
    // computed property's getter reads through them, its setter and update are a located limit, as at obj/Gauge (11.3.1, 13.7.2).
    [InlineData("func f(values: uniq/Array<uniq/(uniq/(objuniq/Meter during a) during b) during c>) => values[0].bump()", null)]
    [InlineData("func f(r: uniq/(uniq/(objuniq/Meter during a) during b)) => r.bump()", null)]
    [InlineData("func f(r: uniq/(objuniq/Meter during a)) => r.bump()", null)]
    [InlineData(Viewed + "func f(values: uniq/Array<uniq/(uniq/(objuniq/Viewed during a) during b) during c>) -> i32 => values[0].peek()", null)]
    [InlineData(Viewed + "func f(slot: uniq/(rc/Viewed))\n    let n = slot.peek()", null)]
    [InlineData(Viewed + "func f(slot: ref/(uniq/(rc/Viewed) during a)) -> i32 => slot.peek()", null)]
    [InlineData(Viewed + "func f(slot: uniq/(uniq/(obj/Viewed) during a)) -> i32 => slot.peek()", null)]
    [InlineData("func f(slot: uniq/(obj/Meter)) => slot.bump()", null)]
    [InlineData(Viewed + "func f(slot: uniq/(uniq/(obj/Viewed) during a)) => slot.poke()", null)]
    [InlineData(Viewed + "func f(r: uniq/(objuniq/Viewed during a)) => r.poke()", null)]
    [InlineData(Viewed + "func f(r: ref/(objuniq/Viewed during a)) -> i32 => r.peek()", null)]
    [InlineData("func f(values: uniq/Array<uniq/(ref/(objuniq/Meter during a) during b) during c>) => values[0].bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("func f(r: ref/(objuniq/Meter during a)) => r.bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("func f(slot: ref/(uniq/(obj/Meter) during a)) => slot.bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("func f(slot: uniq/(arc/Meter)) => slot.bump()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData(Viewed + "func f(slot: uniq/(rc/Viewed)) => slot.poke()", nameof(Kimi.DiagnosticCode.SharedPathAccess_Kd))] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd
    [InlineData(Gauge + "func f(slot: uniq/(rc/Gauge))\n    let n = slot.level", null)]
    [InlineData(Gauge + "func f(slot: uniq/(obj/Gauge))\n    let n = slot.level", null)]
    [InlineData(Gauge + "func f(slot: uniq/(obj/Gauge))\n    slot.level = 9", nameof(Kimi.DiagnosticCode.Unsupported_Kd))]
    [InlineData(Gauge + "func f(slot: uniq/(obj/Gauge))\n    slot.level += 1", nameof(Kimi.DiagnosticCode.Unsupported_Kd))]
    // SPEC 7.3.3, 15.6.3: the valid twins of OriginRelationDiagnosticTest's object-kind receivers through layers, each result used within
    // b, which the met Origin satisfies; and an objref terminal, whose meet stops at the objref (its Origin a alone).
    [InlineData(ObjectNode + "func f(r: ref/(objuniq/Node during a) during b) -> ref/i32 during b => r.view()", null)]
    [InlineData(ObjectNode + KeptView + "func f(r: ref/(objuniq/Node during a) during b, dst: uniq/(Keep during b) during c) => dst.v = r.view()", null)]
    [InlineData(ObjectBase + "func f(r: ref/(objuniq/Leaf during a) during b) -> ref/i32 during b => r.view()", null)]
    [InlineData(ObjectNode + "func f(r: uniq/(objuniq/Node during a) during b) -> uniq/i32 during b => r.slot()", null)]
    [InlineData(ObjectNode + "func f(r: uniq/(uniq/(obj/Node) during a) during b) -> ref/i32 during b => r.view()", null)]
    [InlineData(ObjectNode + "func f(r: uniq/(ref/(objuniq/Node during a) during b) during c) -> ref/i32 during b => r.view()", null)]
    [InlineData(ObjectNode + "func f(r: ref/(objref/Node during a) during b) -> ref/i32 during a => r.view()", null)]
    public void AnExclusiveReceiverThroughLayersHasItsOneLayerVerdict(string body, string? code)
        => Assert.Equal(code is null ? Array.Empty<string>() : [code], DiagnosticCorpus.Check(Meter + body + "\npublic func main() => ()\n").Diagnostics.Select(static x => x.Code).Distinct());

    // SPEC 10.2, 15.6.4: a bare exclusive reference at an identical fixed expected uniq Type is Reborrowed, never moved out
    // of its Place, so the original reference stays usable afterwards, for a local as for a stored field.
    [Theory]
    [InlineData("Local", "var n = 1\ndo\n    let r = n@uniq\n    let s: uniq/i32 = r\n    s@follow += 1\n    r@follow += 1\nrequire n == 3 else => $abort(\"local\")\nConsole.writeLine(\"ok\")")]
    [InlineData("Field", "struct Holder {a}\n    let value: uniq/i32 during a\n    public init(value: uniq/i32 during a) => self.value = value@move\n    public func bump(self: uniq/Self)\n        let alias: uniq/i32 = self.value\n        alias@follow += 1\n        self.value@follow += 1\nvar n = 1\ndo\n    var h = Holder.init(n@uniq)\n    h.bump()\nrequire n == 3 else => $abort(\"field\")\nConsole.writeLine(\"ok\")")]
    public void AnExactExclusiveReferenceIsReborrowed(string name, string source)
    {
        ScalarEmissionTest.EmitFixture("ReferenceLayerExactUniq" + name, source, "ok\n");
        var c = MinimalEmissionTest.Analyze(source);
        var initializer = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.FieldKoto>().First(x => x.NameKoto.IdentifierName is "s" or "alias").InitializerKoto!;
        Assert.True(c.Binding.TryGetAdaptation(initializer, out var adaptation) && adaptation.Kind == ExpectedAdaptationKind.Reborrow);
    }

    [Fact]
    public void TheInnerSharedReferenceKeepsOnlyItsOwnOrigin()
    {
        // The Copied inner reference no longer depends on the array slot; replacing the whole array afterwards is valid.
        var c = MinimalEmissionTest.Analyze("let x = \"a\"\nvar names: [1 of ref/string] = [x@ref]\nlet view: ref/string = names[0]\nnames = [x@ref]\nConsole.writeLine(view)");
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void AnExclusiveLayerKeepsItsLoan()
    {
        // Reborrowing through a uniq layer keeps that layer's Loan: the owner cannot be replaced while the view lives.
        var c = MinimalEmissionTest.Analyze(Node + "var first = Node.init(1)\nlet nodes: [1 of uniq/Node] = [first@uniq]\nlet view: ref/Node = nodes[0]\nfirst = Node.init(5)\nlet id = validate(view)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
    }

    // SPEC 10.2, 3.5.3: `@move` runs first; a transferred reference that does not directly fit then takes the one row of its complete Type.
    // (These rows pinned a rejection by a text of 10.2 older than SPEC commit 46b55e3b4.)
    [Theory]
    [InlineData("func f(x: ref/i32) => ()\nvar a: i32 = 1\nlet r = a@uniq\nf(r@move)")]
    [InlineData("var a: i32 = 1\nlet r = a@uniq\nlet v: ref/i32 = r@move")]
    [InlineData("func f(x: i32) => ()\nvar a: i32 = 1\nlet r = a@uniq\nf(r@move)")]
    public void ATransferredReferenceIsAdaptedAfterwards(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.2, 10.2.2, 14.9.2 steps 1-3, 15.1.4: `$x` is the transfer `x@move` and, in the control, a call result of the same Type, `pass(x)`.
    // Both take the same row wherever the Type is fixed or their join decides it (before or after it binds, or through a nested join), and the
    // transferred source is Moved afterwards.
    [Theory]
    [InlineData("use($u)")]
    [InlineData("read($u)")]
    [InlineData("let v: ref/i64 = $u")]
    [InlineData("let w: i64 = $u")]
    [InlineData("var w: i64 = 0\n    w = $u")]
    [InlineData("let p: (i64, ref/i64) = ($u, n)")]
    [InlineData("let p = Option<i64>.Some($u)")]
    [InlineData("let w: i64 = $n")]
    [InlineData("let w = refer($u)")]
    [InlineData("let w = twice($u)")]
    [InlineData("read($uu)")]
    [InlineData("use($uu)")]
    [InlineData("let v: objref/Node = $o")]
    [InlineData("let w: i64 = if c => $u else => 1")]
    [InlineData("let j = if c => $u else => 1\n    let w: i64 = j")]
    [InlineData("let j = match d\n        0 => $u\n        1 => 1\n        _ => nv.0\n    let w: i64 = j")]
    [InlineData("let j = match d\n        0 => (if c => $u else => u2)\n        1 => 1\n        _ => nv.0\n    let w: i64 = j")]
    [InlineData("let j = match d\n        0 => (if c => $n else => n)\n        1 => 1\n        _ => nv.0\n    let w: i64 = j")]
    public void ATransferredReferenceTakesTheRowACallResultTakes(string form)
    {
        var source = Regex.Match(form, @"\$(\w+)").Groups[1].Value;
        var (moved, control) = (Program(source + "@move"), Program($"pass({source})"));
        Assert.Equal(Rows(control, $"pass({source})"), Rows(moved, source + "@move"));
        CompilationTestHelper.AssertRecordsAtLines(form, control, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form, moved, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form, Program(source + "@move", $"\n    _ = {source}"), $"MovedPlace_Kd: _ = {source}");

        string Program(string value, string after = "") => Transferred + Regex.Replace(form, @"\$\w+", value) + after + "\npublic func main() => ()";

        // At the value, or at the block that delivers it alone (the same text) where the join decides its Type after it binds.
        static HirAdjust[] Rows(string program, string value)
            => [.. KotoTree.Walk(MinimalEmissionTest.Analyze(program).Kotonoha.RootKoto).Where(x => x.ToString() == value).Select(HirTables.AdjustOf).OrderBy(static x => x.Adaptation)];
    }

    // SPEC 10.2, 10.2.2 item 3, 10.4: the transfer changes no Type, so a row its Type does not have stays missing (an exclusive reference from a
    // shared one or through two layers, a referent of no read Type); and one that directly fits is Exact, preferred to an adaptation.
    [Theory]
    [InlineData("write($n)", "NoApplicableOverload_Kd: write($n)")]
    [InlineData("write($uu)", "NoApplicableOverload_Kd: write($uu)")]
    [InlineData("own($no)", "NoApplicableOverload_Kd: own($no)")]
    [InlineData("let w = over($uu)\n    let q: bool = w", "")]
    public void ATransferredReferenceHasNoOtherRow(string form, string records)
    {
        foreach (var value in new[] { "$1@move", "pass($1)" })
        {
            CompilationTestHelper.AssertRecordsAtLines(
                form, Transferred + Regex.Replace(form, @"\$(\w+)", value) + "\npublic func main() => ()", Regex.Replace(records, @"\$(\w+)", value));
        }
    }

    [Fact]
    public void ATransferredReferenceFitsItsOwnType()
    {
        var c = MinimalEmissionTest.Analyze("func f(x: uniq/i32) => ()\nvar a: i32 = 1\nlet r = a@uniq\nf(r@move)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void DictionaryIndexingCannotRecoverWriteThroughASharedLayer()
    {
        // SPEC 3.4.3, 4.7.1: Indexable follows reference layers but never recovers exclusive access through ref.
        var c = MinimalEmissionTest.Analyze("func set(m: ref/(uniq/Dictionary<i32, i32> during b)) => m[1] = 42\npublic func main() => ()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, static x => x.Code == Kimi.DiagnosticCode.SharedPathAccess_Kd);
        Assert.DoesNotContain(c.Binding.Issues, static x => x.Code == Kimi.DiagnosticCode.Unsupported_Kd);
        Assert.Equal(["SharedPathAccess_Kd m[1]"], CompilationTestHelper.PublishedErrors(c).Select(static x => $"{x.Code} {x.Text}"));
    }

    // SPEC 3.4.3, 4.7, 4.7.1, 4.8.2, 13.5.5 (PLAN G179 (1), (2)): sequence indexing and metadata follow every safe reference layer and
    // qualifying pair layer of the receiver's own Type, in any order: an element of a fixed array, Array, Slice or Dictionary is read,
    // written where every layer offers Write, borrowed and measured through them, a range and a resolved key too (each was one located
    // Unsupported_Kd before R7-P9 U6, or a missing Name for metadata through a pair layer: class 3). An element below a stored
    // reference is written through it (unchanged).
    [Theory]
    [InlineData("func at(a: ref/(ref/[2 of i32] during b)) -> i32 => a[1]")]
    [InlineData("func count(a: ref/(ref/Array<i32> during b)) -> isize => a.length")]
    [InlineData("func at<s/T>(xs: s/Array<i32>) -> i32\n    s is owner or ref\n    return xs[0]")]
    [InlineData("func at<s/T>(xs: s/[2 of i32]) -> i32\n    s is owner or ref\n    return xs[0]")]
    [InlineData("func g<s/T>(value: s/T, x: s/Array<i32>)\n    s is owner or uniq\n    let a = x[0]")]
    [InlineData("func g<s/T>(value: s/T, x: s/Array<i32>)\n    s is owner or uniq\n    let n = x.length")]
    [InlineData("func g<s/T>(value: s/T, x: s/Array<i32>)\n    s is uniq\n    x[0] = 5")]
    [InlineData("func g<s/T>(value: s/T, x: s/Array<i32>)\n    s is owner or uniq\n    var y = x@move\n    y[0] = 5")]
    [InlineData("func len(rr: ref/(ref/[3 of i32] during c)) -> isize\n    return rr.length")]
    [InlineData("func f(uu: uniq/(uniq/[3 of i32] during c))\n    uu[0] = 5")]
    [InlineData("func f(uu: uniq/(uniq/Array<i32> during c))\n    let e = uu[0]@uniq\n    e@follow = 1")]
    [InlineData("func f(ru: ref/(uniq/[3 of i32] during c)) -> isize\n    return ru.length")]
    [InlineData("func f(rr: ref/(ref/Array<i32> during c))\n    let s = rr[0..1]\n    let t = rr[^1]")]
    [InlineData("func f(r3: ref/(ref/(ref/Array<i32> during c) during d)) -> i32\n    let x: i32 = r3[0]\n    return x")]
    [InlineData("func f(rr: ref/(ref/Array<i32> during c)) -> bool\n    return rr[0] == 1")]
    [InlineData("func f(s1: ref/Slice<i32>, ss: ref/(ref/Slice<i32> during c)) -> isize\n    let x = s1[0]\n    let y = ss[0]\n    return ss.length")]
    [InlineData("func f(s1: ref/Slice<i32>, k: FromEnd<i32>) -> i32\n    let p = s1[k]@ref\n    let q: i32 = p\n    return q")]
    [InlineData("func f(dd: ref/(ref/Dictionary<isize, i32> during c)) -> isize\n    return dd.length")]
    [InlineData("func f(m: uniq/Dictionary<isize, uniq/Array<i32> during c>)\n    m[1][0] = 5")]

    // M's m3w (MV1 with U6): the view's last use precedes the exclusive element borrow, and the copied i32 keeps no Loan.
    [InlineData("func run() -> i32\n    var values: Array<i32> = [1, 2, 3]\n    var r = values@uniq\n    let rr = r@uniq\n    let s = rr[0..2]\n    let x = s[0]\n    let e = rr[2]@uniq\n    e@follow = 1\n    return x")]

    // The review's N-f: Utf8Slice metadata through two layers.
    [InlineData("func f(rr: ref/(ref/Text.Utf8Slice during c)) -> isize\n    return rr.length")]
    public void SequenceAccessFollowsEveryLayer(string body)
        => Assert.Empty(DiagnosticCorpus.Check(body + "\npublic func main() => ()\n").Diagnostics.Select(static x => $"{x.Code} {x.Label}"));

    // The invalid counterparts keep their one-layer verdicts, one record each (class 3 from the located Unsupported_Kd): a let root's
    // element (SPEC 15.1.5), a shared layer or case on the path (13.5.5, 15.6.2: never exclusive access), a Slice's shared element
    // (4.8.2, also below exclusive layers), a dynamic collection's element taken (15.1.5) or read bare (4.7.2: a bare Place is never
    // moved), the element's or length's Type (4.7.1, 3.4.3), a raw pointer, no safe layer (3.4.3), and a Slice element read by value
    // through one layer at a resolved position (4.8.2, 3.5: InternalInvariant_Kd before, class 2).
    [Theory]
    [InlineData("func g<s/T>(value: s/T, x: s/Array<i32>)\n    s is owner or uniq\n    x[0] = 5", "InvalidAssignment_Kd", "x[0]")]
    [InlineData("func len(rr: ref/(ref/[3 of i32] during c))\n    let n: bool = rr.length", "TypeMismatch_Kd", "rr.length")]
    [InlineData("func f(ru: ref/(uniq/Array<i32> during c))\n    ru[0] = 5", "SharedPathAccess_Kd", "ru[0]")]
    [InlineData("func f(ur: uniq/(ref/Array<i32> during c))\n    ur[0] = 5", "SharedPathAccess_Kd", "ur[0]")]
    [InlineData("func f(ur: uniq/(ref/Array<i32> during c))\n    let p = ur[0]@uniq", "SharedPathAccess_Kd", "ur[0]")]
    [InlineData("func g<s/T>(value: s/T, x: s/Array<i32>)\n    s is ref\n    x[0] = 5", "SharedPathAccess_Kd", "x[0]")]
    [InlineData("func g<s/T>(value: s/T, x: ref/(s/Array<i32> during c))\n    s is owner or uniq\n    x[0] = 5", "SharedPathAccess_Kd", "x[0]")]
    [InlineData("func f(uu: uniq/(uniq/Slice<i32> during c))\n    uu[0] = 5", "SharedPathAccess_Kd", "uu[0]")]
    [InlineData("func f(uu: uniq/(uniq/Array<string> during c))\n    let t = uu[0]@move", "ExclusivePathTake_Kd", "uu[0]@move")]
    [InlineData("func g<s/T>(value: s/T, x: s/Array<string>)\n    s is owner or uniq\n    let t = x[0]", "TransferRequired_Kd", "x[0]")]
    [InlineData("func f(rr: ref/(ref/Array<i32> during c))\n    let x: bool = rr[0]", "TypeMismatch_Kd", "rr[0]")]
    [InlineData("func f(p: ref/(raw/[2 of i32]))\n    unsafe\n        let x = p[0]", "NotIndexable_Kd", "p[0]")]
    [InlineData("func f(s1: ref/Slice<string>, k: FromEnd<i32>)\n    let v = s1[k]", "TransferRequired_Kd", "s1[k]")]

    // M's m3i (MV1 with U6): only the exclusive element borrow conflicts with the view's Loan, which s keeps until its use after it.
    [InlineData("func run() -> i32\n    var values: Array<i32> = [1, 2, 3]\n    var r = values@uniq\n    let rr = r@uniq\n    let s = rr[0..2]\n    let e = rr[2]@uniq\n    let x = s[0]\n    e@follow = 1\n    return x", "ComparisonLoanConflict_Kd", "rr[2]@uniq")]
    public void SequenceAccessThroughLayersHasItsOneLayerVerdict(string body, string code, string at)
    {
        var source = body + "\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, source.IndexOf(at, StringComparison.Ordinal), at.Length), (error.Code, error.Span!.Value.Start, error.Span.Value.Length));
    }

    // SPEC 3.4.3, 4.7.1, 13.5.5 (PLAN G179 (1), (2)): an element is written and read, and a length measured, through two reference
    // layers and through a qualifying pair layer in both of its instances, reaching the sequence's own storage.
    [Fact]
    public void ASequenceBelowLayersIsIndexedAndMeasured()
        => ScalarEmissionTest.EmitFixture("ReferenceLayerSequenceBelow", SequenceBelow, "written\nread\npair\n");
}
