// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 13.6.2, 13.6.3, 15.7: <c>h@clone</c>, <c>h@downgrade</c>, <c>h@upgrade</c>, <c>P@exchange(v)</c> and <c>P@swap(q)</c>. Each is
/// a call of its Library function with the operand borrowed by the word, so a program with a form and the one with the call it stands for
/// have one verdict, the same records and the same MIR.</summary>
public class AtOperationTest
{
    private const string Main = "\npublic func main() => ()";
    private const string R = "struct R\n    public let n: i32\n    public init(n: i32) => self.n = n\n";
    private const string Shapes = "open struct Shape\n    public init() => ()\nstruct Dot: Shape\n    public init() : base() => ()\n";
    private const string Properties =
        "struct H\n    var n: i32\n    public computed c: i32\n        get() -> i32 => self.n\n        set(value: i32) -> () => self.n = value\n" +
        "    public var stored: i32\n        get\n        set(value: i32) -> () => storage = value\n    public init()\n        self.n = 1\n        self.stored = 1\n";

    // The form is read to the end where it stands: a postfix chain and a division after it, a prefix operation before it.
    [Theory]
    [InlineData(R + "var x = R.init(1)\nlet a = §x@exchange(R.init(2))§exchange(x@uniq, R.init(2))§.n")]
    [InlineData("var x: i32 = 6\nlet a = §x@exchange(1)§exchange(x@uniq, 1)§ / 2")]
    [InlineData("var done: bool = false\nlet a = not (§done@exchange(true)§exchange(done@uniq, true)§)")]
    [InlineData("func f(p: uniq/Option<i32>) -> Option<i32>\n    let n = try §p@follow@exchange(.None)§exchange(p@follow@uniq, .None)§\n    return .Some(n)" + Main)]
    [InlineData("func f()\n    var a: raw/i32 = null\n    let p: raw/(raw/i32) = a@raw\n    unsafe\n        let o = §*p@exchange(null)§exchange((*p)@uniq, null)§" + Main)]

    // SPEC 13.6.2: a handle in a Place, a Temporary Value, a Field, a getter's result and below its ref and uniq layers. Below one
    // ref layer the operand is a value, as `h@copy` is.
    [InlineData("let h = 7@rc\nlet a = §h@clone§clone(h@ref)§\nlet b = h@move")]
    [InlineData("let h = 7@arc\nlet a: arc/i32 = §h@clone§clone(h@ref)§")]
    [InlineData("func make() -> rc/i32 => 7@rc\nlet a = §make()@clone§clone(make()@ref)§")]
    [InlineData("struct Tree\n    let root: rc/i32\n    public init() => self.root = 1@rc\n    public func share(self: ref/Self) -> rc/i32 => §self.root@clone§clone(self.root@ref)§" + Main)]
    [InlineData("struct H\n    let h: rc/i32\n    public computed handle: ref/(rc/i32)\n        get() -> ref/(rc/i32) => self.h@ref\n    public init() => self.h = 1@rc\nlet x = H.init()\nlet a = §x.handle@clone§clone(x.handle)§")]
    [InlineData("func share(nodes: ref/Array<rc/i32>) -> Array<rc/i32>\n    var out: Array<rc/i32> = []\n    for node in nodes => out.append(§node@clone§clone(node@copy)§)\n    return out@move" + Main)]
    [InlineData("func share(nodes: ref/Array<ref{origin a}/(rc/i32)>) -> Array<rc/i32>\n    var out: Array<rc/i32> = []\n    for node in nodes => out.append(§node@clone§clone<rc/i32>(node)§)\n    return out@move" + Main)]
    [InlineData("func f(h: uniq/(rc/i32)) -> rc/i32\n    let a = §h@clone§clone<rc/i32>(h)§\n    h@follow = 2@rc\n    return a@move" + Main)]
    [InlineData("func twice<s/T>(h: ref/(s/T)) -> s/T\n    s is rc or arc\n    return §h@clone§clone(h@copy)§\nlet h = 7@rc\nlet a = twice(h@ref)")]
    [InlineData("func f<s/T>(node: s/(rc/T)) -> rc/T\n    s is ref or uniq\n    T is ObjectPayload\n    return §node@follow@clone§clone(node@follow@ref)§" + Main)]
    [InlineData("func apply(f: (ref/(rc/i32)) -> rc/i32, h: ref/(rc/i32)) -> rc/i32 => f(h)\nlet h = 7@rc\nlet a = apply(func [] (x) => §x@clone§clone(x@copy)§, h@ref)")]
    [InlineData(Shapes + "let d: rc/Dot = Dot.init()@rc\nlet s = §d@clone§clone(d@ref)§@rc/Shape")]

    // SPEC 15.7: the Places of `=`; the value is fitted to the Place's Type, and the call it stands in infers from its result.
    [InlineData(R + "var a = [R.init(1), R.init(2)]\nlet o = §a[1]@exchange(R.init(4))§exchange(a[1]@uniq, R.init(4))§")]
    [InlineData("group G\n    public var s: i32 = 1\nlet o = §G.s@exchange(2)§exchange(G.s@uniq, 2)§")]
    [InlineData("struct H\n    public var n: i32\n    public init() => self.n = 1\nfunc make() -> H => H.init()\nlet a = §make().n@exchange(2)§exchange(make().n@uniq, 2)§")]
    [InlineData(R + "var h = R.init(1)@obj\nlet o = §h@follow@exchange(R.init(2))§exchange(h@follow@uniq, R.init(2))§")]
    [InlineData("var p: i32 = 1\nlet o = §p@exchange(p + 1)§exchange(p@uniq, p + 1)§")]
    [InlineData("var x: i64 = 1\nvar y: Option<i32> = .Some(1)\nlet a = §x@exchange(5)§exchange(x@uniq, 5)§\nlet b = §y@exchange(.None)§exchange(y@uniq, .None)§")]
    [InlineData("func f()\n    var g: (i32) -> i32 = func [] (x: i32) => x\n    let o = §g@exchange(func [] (x: i32) => x + 1)§exchange(g@uniq, func [] (x: i32) => x + 1)§" + Main)]
    [InlineData("func put<T>(p: uniq/T, v: T) -> T => §p@follow@exchange(v@move)§exchange(p@follow@uniq, v@move)§\nvar x: i32 = 1\nlet o = put(x@uniq, 2)")]
    [InlineData("func f()\n    var x: i32 = 1\n    var g = func [x@uniq] () -> i32 => §x@follow@exchange(2)§exchange(x@follow@uniq, 2)§\n    let o = g()" + Main)]
    [InlineData("func f()\n    var a: i32 = 1\n    var b: i32 = 2\n    var r = a@uniq\n    let o = §r@exchange(b@uniq)§exchange(r@uniq, b@uniq)§\n    r@follow = 5\n    o@follow = 6" + Main)]
    [InlineData("struct Queue\n    var pending: Array<i32>\n    var done: Array<Array<i32>>\n    public init()\n        self.pending = []\n        self.done = []\n    public func flush(self: uniq/Self) -> ()\n        self.done.append(§self.pending@exchange([])§exchange(self.pending@uniq, [])§)" + Main)]
    [InlineData("func parse(n: i32) -> Option<i32> => .Some(n)\nfunc advance(current: uniq/i32) -> Option<i32> => .Some(§current@follow@exchange(try parse(2))§exchange(current@follow@uniq, try parse(2))§)" + Main)]

    // SPEC 15.7: the two targets of a swap.
    [InlineData("struct Two\n    public var x: i32\n    public var y: i32\n    public init()\n        self.x = 1\n        self.y = 2\n    public func flip(self: uniq/Self) -> () => §self.x@swap(self.y@uniq)§swap(self.x@uniq, self.y@uniq)§" + Main)]
    [InlineData("var a = [2 of 0]\n§a[0]@swap(a[1]@uniq)§swap(a[0]@uniq, a[1]@uniq)§")]
    [InlineData("func flip<T>(a: uniq/T, b: uniq/T) -> () => §a@follow@swap(b)§swap(a@follow@uniq, b)§" + Main)]

    // SPEC 15.6.4: the Place's Type stands with its Origins, so a cursor takes a second input's borrow.
    [InlineData("func f(p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32\n    var cursor = p\n    let old = §cursor@exchange(q)§exchange(cursor@uniq, q)§\n    return old@follow + cursor@follow" + Main)]

    // A form is an argument, an operand, a branch or a part of a literal as its call is, and its argument takes the Type of the Place.
    [InlineData("func keep<T>(v: T) -> T => v@move\nlet h = 7@rc\nlet a = keep(§h@clone§clone(h@ref)§)\nlet b = [a@move, §h@clone@clone§clone(Kimi.Intrinsics.clone(h@ref)@ref)§]")]
    [InlineData("var a: i32 = 1\nvar b: i32 = 2\nlet o = §a@exchange(b@exchange(3))§exchange(a@uniq, Kimi.Intrinsics.exchange(b@uniq, 3))§\nConsole.writeLine(\"\\(§a@exchange(4)§exchange(a@uniq, 4)§)\")")]
    [InlineData("func pick(h: rc/i32, other: rc/i32, first: bool) -> rc/i32 => if first => §h@clone§clone(h@ref)§ else => other@move" + Main)]
    [InlineData("var next: Option<i32> = .Some(1)\nlet o = §next@exchange(.None)§exchange(next@uniq, .None)§\nvar lines: Array<string> = [\"a\"]\nmatch §lines@exchange([])§exchange(lines@uniq, [])§.length\n    0 => ()\n    let n => ()")]
    public void AFormHasTheMirOfItsCall(string pair)
    {
        var (form, call) = (Analyze(pair, 1), Analyze(pair, 2));
        Assert.True(form.Analysis.IsVerified, MinimalEmissionTest.Describe(form));
        Assert.True(call.Analysis.IsVerified, MinimalEmissionTest.Describe(call));
        Assert.Equal(Mir(call), Mir(form));
        var restored = CompilationTestHelper.Reload(form);
        Assert.True(restored.Bind().IsComplete);
        Assert.True(restored.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(restored.Analyze().IsVerified);
        Assert.Equal(Mir(form), Mir(restored));
    }

    // The records of a form are its call's, at the same syntax: the operand, the argument or the whole.
    [Theory]
    [InlineData("let x: i32 = 1\nlet a = §x@exchange(2)§exchange(x@uniq, 2)§", "InvalidAssignment_Kd: x")]
    [InlineData("func f()\n    var x: i32\n    let a = §x@exchange(2)§exchange(x@uniq, 2)§" + Main, "UninitializedPlace_Kd: x@exchange")]
    [InlineData(R + "func f()\n    var x = (R.init(1), R.init(2))\n    let p = x.0@move\n    let a = §x@exchange((R.init(3), R.init(4)))§exchange(x@uniq, (R.init(3), R.init(4)))§" + Main, "MovedPlace_Kd: x@exchange")]
    [InlineData("func f(r: ref/i32) -> i32 => §r@follow@exchange(5)§exchange(r@follow@uniq, 5)§" + Main, "SharedPathAccess_Kd: r@follow")]
    [InlineData(R + "var h = R.init(1)@rc\nlet o = §h@follow@exchange(R.init(2))§exchange(h@follow@uniq, R.init(2))§", "SharedPathAccess_Kd: h@follow")]
    [InlineData(Shapes + "var h = Shape.init()@obj\nlet o = §h@follow@exchange(Shape.init())§exchange(h@follow@uniq, Shape.init())§", "TypeMismatch_Kd: h@follow")]
    [InlineData(Properties + "var h = H.init()\nlet a = §h.c@exchange(2)§exchange(h.c@uniq, 2)§", "InvalidAssignment_Kd: h.c")]
    [InlineData(Properties + "var h = H.init()\nlet a = §h.stored@exchange(2)§exchange(h.stored@uniq, 2)§", "InvalidAssignment_Kd: h.stored")]
    [InlineData("contract Counted\n    property item: i32 has get, set\nfunc reset<T>(x: uniq/T) -> i32\n    T is Counted\n    return §x.item@exchange(0)§exchange(x.item@uniq, 0)§" + Main, "InvalidAssignment_Kd: x.item")]
    [InlineData("struct B\n    var p: raw{own}/i32\n    public init() => self.p = null\n    public func f(self: uniq/Self) -> raw/i32 => §self.p@exchange(null)§exchange(self.p@uniq, null)§" + Main, "OwningLayerBorrow_Kd: self.p@exchange")]
    [InlineData("func f()\n    var a: raw/i32 = null\n    let p: raw/(raw/i32) = a@raw\n    let o = §*p@exchange(null)§exchange((*p)@uniq, null)§" + Main, "UnsafeBlockRequired_Kd: *p")]
    [InlineData("var x: i32 = 1\nlet o = §x@exchange(\"a\")§exchange(x@uniq, \"a\")§", "NoApplicableOverload_Kd: x@exchange(\"a\")")]
    [InlineData(R + "func f()\n    var x = R.init(1)\n    let o = §x@exchange(x@move)§exchange(x@uniq, x@move)§" + Main, "CallReservationConflict_Kd: x")]
    [InlineData("struct C\n    var n: i32\n    public init() => self.n = 0\n    func bump(self: uniq/Self) -> i32\n        self.n = self.n + 1\n        return self.n\n    public func f(self: uniq/Self) -> i32 => §self.n@exchange(self.bump())§exchange(self.n@uniq, self.bump())§" + Main, "CallReservationConflict_Kd: self.bump()")]
    [InlineData("var x: i32 = 1\n§x@swap(x@uniq)§swap(x@uniq, x@uniq)§", "CallReservationConflict_Kd: x@swap(x@uniq)")]
    [InlineData("var a: i32 = 1\nvar b: i32 = 2\n§a@swap(b)§swap(a@uniq, b)§", "ExclusiveBorrowRequired_Kd: b")]
    [InlineData("var a: i32 = 1\nvar b: i64 = 2\n§a@swap(b@uniq)§swap(a@uniq, b@uniq)§", "NoApplicableOverload_Kd: a@swap(b@uniq)")]
    [InlineData(Properties + "var h = H.init()\nvar a: i32 = 5\n§a@swap(h.c@uniq)§swap(a@uniq, h.c@uniq)§", "InvalidAssignment_Kd: h.c")]
    [InlineData("func f()\n    let h = 7@rc\n    let a = h@move\n    let b = §h@clone§clone(h@ref)§" + Main, "MovedPlace_Kd: h@clone")]
    [InlineData("func f()\n    var n: i32 = 1\n    let h = (n@ref, 1)@rc\n    let a = §h@clone§clone(h@ref)§\n    n = 2\n    let b = a@objref" + Main, "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("func f()\n    var h = 7@rc\n    let u = h@uniq\n    let a = §h@clone§clone(h@ref)§\n    u@follow = 8@rc" + Main, "ComparisonLoanConflict_Kd: h@clone")]
    [InlineData("func twice<s/T>(h: ref/(s/T)) -> s/T\n    s is obj or rc\n    return §h@clone§clone(h)§" + Main, "UnprovenConstraint_Kd: h@clone")]
    [InlineData("func f()\n    var a: i32 = 1\n    var b: i32 = 2\n    var s = a@ref\n    let o = §s@exchange(b@ref)§exchange(s@uniq, b@ref)§\n    b = 3\n    let n = o@follow" + Main, "ComparisonLoanConflict_Kd: b = 3")]
    [InlineData("func f(p: ref{origin a}/i32, q: ref{origin b}/i32) -> ref{a}/i32\n    var cursor = p\n    let old = §cursor@exchange(q)§exchange(cursor@uniq, q)§\n    return cursor" + Main, "UnprovenOriginRelation_Kd: cursor")]
    [InlineData("func f(p: ref{origin a}/i32) -> i32\n    var cursor = p\n    do\n        var x: i32 = 1\n        let old = §cursor@exchange(x@ref)§exchange(cursor@uniq, x@ref)§\n    return cursor@follow" + Main, "ComparisonLoanConflict_Kd: var x: i32 = 1")]
    [InlineData("func f(slot: uniq/(ref{origin a}/i32), q: ref{origin b}/i32) -> i32\n    let old = §slot@follow@exchange(q)§exchange(slot@follow@uniq, q)§\n    return old@follow" + Main, "UnprovenOriginRelation_Kd: q")]
    public void AFormHasTheRecordsOfItsCall(string pair, string expected)
    {
        var form = Records(pair, 1);
        Assert.Equal(expected, form);
        Assert.Equal(form.Split(": ")[0], Records(pair, 2).Split(": ")[0]);
    }

    // SPEC 15.7: the target is a destination, as that of `=` is, so the forms refuse a Temporary Value, which `@uniq` may borrow. SPEC
    // 13.6.2: a handle operation takes a counted handle alone, and passes no pair layer. SPEC F.9.1: a Capture holds no operation.
    [Theory]
    [InlineData("func make() -> i32 => 1\nlet a = make()@exchange(2)", "InvalidAssignment_Kd: make()")]
    [InlineData("func make() -> i32 => 1\nlet a = (make())@exchange(2)", "InvalidAssignment_Kd: (make())")]
    [InlineData("var x: i32 = 1\nlet a = x@move@exchange(2)", "InvalidAssignment_Kd: x@move")]
    [InlineData("func make() -> i32 => 1\nvar x: i32 = 1\nmake()@swap(x@uniq)", "InvalidAssignment_Kd: make()")]
    [InlineData("func slot(counts: uniq/Array<i32>) -> uniq{counts}/i32 => counts[0]@uniq\nfunc reset(counts: uniq/Array<i32>) -> i32 => slot(counts)@exchange(0)" + Main, "InvalidAssignment_Kd: slot(counts)")]
    [InlineData("let h = 7@obj\nlet a = h@clone", "TypeMismatch_Kd: h@clone")]
    [InlineData("let n: i32 = 1\nlet a = n@clone", "TypeMismatch_Kd: n@clone")]
    [InlineData("let boxes: Array<rc/i32> = [1@rc]\nlet a = boxes@clone", "TypeMismatch_Kd: boxes@clone")]
    [InlineData("let h = 7@rc\nlet v = h@objref\nlet a = v@clone", "TypeMismatch_Kd: v@clone")]
    [InlineData("let h = 7@obj\nlet w = h@downgrade", "TypeMismatch_Kd: h@downgrade")]
    [InlineData("let h = 7@rc\nlet a = h@upgrade", "TypeMismatch_Kd: h@upgrade")]
    [InlineData("func f<s/T>(node: s/(rc/T)) -> rc/T\n    s is ref or uniq\n    T is ObjectPayload\n    return node@clone" + Main, "NoApplicableOverload_Kd: node@clone")]
    [InlineData("struct clone\n    public init() => ()\nlet a = clone.init()@clone", "TypeMismatch_Kd: clone.init()@clone")]
    [InlineData("let h = 1@rc\nlet a = h@clone(2)", "NotCallable_Kd: h@clone(2)")]
    [InlineData("let h = 1@rc\nlet f = func [h@clone] () => ()", "TransferRequired_Kd: h@clone | ExpectedSyntax_Kd: clone")]
    [InlineData("func f(r: uniq/i32, v: i32) -> i32 => r@exchange(v)" + Main, "InvalidAssignment_Kd: r")]
    [InlineData("func f(slot: uniq/(ref{origin a}/i32)) -> ()\n    var x: i32 = 1\n    var cursor = x@ref\n    cursor@swap(slot)" + Main, "UnsatisfiedOriginRelation_Kd: slot")]
    public void AnOperationRefusesAnotherOperand(string source, string expected) => Assert.Equal(expected, Records(source, 1));

    // SPEC F.9.2: a prefix operation before an update is its operand; the Note names the group that applies it to the old value.
    [Fact]
    public void APrefixOperationIsTheOperandOfAnUpdate()
    {
        var error = Assert.Single(CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze("var done: bool = false\nlet a = not done@exchange(true)")));
        Assert.Equal(("InvalidAssignment_Kd", "not done"), (error.Code, error.Text));
        Assert.Contains("not (x@exchange(v))", error.Note, StringComparison.Ordinal);
    }

    // SPEC 15.7, 10.2: `v` is fitted to the Type of the Place, so a reference to a read Type is read there, as at `=`.
    [Fact]
    public void AnUpdateReadsAReferenceAtTheTypeOfItsPlace()
    {
        const string Source =
            "func store(newest: ref/i32) -> i32\n    var count: i32 = 1\n    let old = count@exchange(newest)\n    return old * 10 + count\nlet n: i32 = 2\n" +
            "require store(n@ref) == 12 else => $abort(\"read\")\nConsole.writeLine(\"ok\")";
        ScalarEmissionTest.EmitFixture("AtOperationValueRead", Source, "ok\n");
    }

    // SPEC 15.7: `P` is located before the argument is evaluated, and an assignment evaluates its value first. An old value that went into a
    // Temporary Value is destroyed with it.
    [Fact]
    public void AnUpdateLocatesItsPlaceFirstAndDestroysNothing()
    {
        const string Source =
            "func say(t: string, n: isize) -> isize\n    Console.writeLine(t)\n    return n\nstruct D\n    public let n: i32\n    public init(n: i32) => self.n = n\n" +
            "    drop => Console.writeLine(\"drop \\(self.n)\")\nfunc make() -> D => D.init(2)\nfunc see(u: (), n: i32) -> () => Console.writeLine(\"swapped \\(n)\")\n" +
            "func f()\n    var a: Array<isize> = [1, 2]\n    let o = a[say(\"p\", 0)]@exchange(say(\"v\", 5))\n    a[say(\"p\", 1)] = say(\"v\", 6)\n    require o == 1 and a[0] == 5 and a[1] == 6 else => $abort(\"order\")\n" +
            "    var d = D.init(1)\n    see(d@swap(make()@uniq), 2)\n    Console.writeLine(\"after\")\nf()";
        ScalarEmissionTest.EmitFixture("AtOperationOrder", Source, "p\nv\nv\np\nswapped 2\ndrop 1\nafter\ndrop 2\n");
    }

    // SPEC 15.7: an update destroys nothing, so a Loan on what the destructor writes stands over it; `=` destroys the old value.
    [Theory]
    [InlineData("-> D\n    let r = G.n@ref\n    let o = x@follow@exchange(D.init())\n    let n = r@follow\n    return o@move", "")]
    [InlineData("-> ()\n    let r = G.n@ref\n    x@follow = D.init()\n    let n = r@follow", "ComparisonLoanConflict_Kd: x@follow = D.init()")]
    public void AnUpdateRunsNoDestructor(string body, string expected)
        => Assert.Equal(expected, Records("group G\n    public var n: i32 = 0\nstruct D\n    public init() => ()\n    drop => G.n = 1\nfunc f(x: uniq/D) " + body + Main, 1));

    // SPEC 13.6.3: `@downgrade` is a Library function without a body yet.
    [Theory]
    [InlineData("let h = 7@rc\nlet w = h@downgrade", "Unsupported_Kd: h@downgrade")]
    public void AWeakOperationIsUnsupported(string source, string expected) => Assert.Equal(expected, Records(source, 1));

    // SPEC F.3.2: the words are keywords directly after `@` alone, and a grouped target is a Type.
    [Theory]
    [InlineData("func swap(exchange: i32) -> i32 => exchange\nstruct Shelf\n    public let clone: i32\n    public init() => self.clone = 2\n    public func upgrade(self: ref/Self) -> i32 => self.clone\nlet downgrade = swap(3)\nlet s = Shelf.init()\nlet n = s.clone + s.upgrade() + downgrade")]
    [InlineData("struct clone\n    public init() => ()\nlet a = clone.init()@(clone)")]
    public void TheWordsAreNamesElsewhere(string source) => Assert.Equal(string.Empty, Records(source, 1));

    // A form is printed as it is written.
    [Theory]
    [InlineData("let a = h@clone")]
    [InlineData("let a = x@exchange(R.init(2)).n")]
    [InlineData("a[0]@swap(a[1]@uniq)")]
    public void AFormIsPrintedAsWritten(string source) => Assert.Contains(source, ParseTestHelper.Unparse(ParseTestHelper.Parse(source)), StringComparison.Ordinal);

    private static string Write(string pair, int part)
        => Regex.Replace(pair, "§([^§]*)§([^§]*)§", x => (part == 2 ? "Kimi.Intrinsics." : string.Empty) + x.Groups[part].Value);

    private static Compilation Analyze(string pair, int part) => MinimalEmissionTest.Analyze(Write(pair, part));

    // The published Errors, each as its code and the text it is at.
    private static string Records(string pair, int part)
        => string.Join(" | ", CompilationTestHelper.PublishedErrors(Analyze(pair, part)).Select(static x => $"{x.Code}: {x.Text}"));

    private static string Mir(Compilation c)
    {
        var text = new StringBuilder();
        var program = c.BuildMir();
        foreach (var body in program.Bodies.ToArray().Where(static x => x.Source.Module == 0))
        {
            text.Append(MirDumpTest.Unsited(program, body));
        }

        return text.ToString();
    }

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests
    {
        [Fact]
        public void RepeatedBindingAndAnalysisAllocateNothing()
        {
            var c = MinimalEmissionTest.Analyze(
                "func put<T>(p: uniq/T, v: T) -> T => p@follow@exchange(v@move)\nfunc share<s/T>(h: ref/(s/T)) -> s/T\n    s is rc or arc\n    return h@clone\n" +
                "var x: i32 = 1\nvar y: i32 = 2\nx@swap(y@uniq)\nlet o = put(x@uniq, 3)\nlet h = 7@rc\nlet a = share(h@ref)@clone");
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
            var valid = true;
            Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
            Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
            Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
            Assert.True(valid, MinimalEmissionTest.Describe(c));
        }
    }
}
