// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A getter's result premise (PLAN G214): assumed by the getter, proven by each read.</summary>
public partial class PropertyBindingTest
{
    private const string TwoHead = "struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n";
    private const string TwoW = "struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n    public computed w: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get() => (self.q, Option.None)\n";
    private const string GenW = "struct Gen<E> {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public let e: E\n    public init(p: ref{a}/i32, q: ref{b}/i32, e: E)\n        self.p = p\n        self.q = q\n        self.e = e@move\n    public computed w: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get() => (self.q, Option.None)\n";
    private const string RelatedS = "struct Related {origin first, origin second}\n    first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\n    public init(left: ref{first}/i32, right: ref{second}/i32)\n        self.left = left\n        self.right = right\ncontract C\n    associate Item{origin a, origin b} is Related{first: a, second: b}\nstruct S\n    Self is C\n";
    private const string ReceiverW = "struct S2\n    public init() => ()\nstruct W<K>\n    K is Equatable\n    public var v: i32 = 0\n    public var q: i32 = 0\n        get() => storage\n    public var qs: i32 = 0\n        set(value: i32) => storage = value\n    public init() => ()\n    public func touch(self: ref/Self) -> i32 => 0\n    public func put(self: uniq/Self, k: i32) => ()\n";
    private const string KeptHeader = "struct Keep<U>\n    U is Owned\n    public let value: U\n    public init(value: U) => self.value = value@move\nstruct Tag {origin s}\n    let name: ref{s}/string\n    public init(name: ref{s}/string) => self.name = name\n    public computed kept: Keep<ref{s}/string>\n        get()\n";
    private const string KeptBody = "            s outlives static\n            return Keep<ref{s}/string>.init(self.name)\n";
    private const string PartHeader = "contract Has\n    associate Item\nstruct Cur {origin a, origin b}\n    a outlives b\n    Self is Has\n    associate Item is i32\nstruct S {origin x, origin y}\n    let v: ref{x}/i32\n    let w: ref{y}/i32\n    public init(v: ref{x}/i32, w: ref{y}/i32)\n        self.v = v\n        self.w = w\n    public computed p: Cur{a: x, b: y}.(Has).Item\n        get()\n";
    private const string CellHeader = "group Names\n    public let first: i32 = 1\n    public let second: i32 = 2\nstruct Cell<T> {origin s}\n    T is Owned\n    var item: ref{s}/T\n    public init(item: ref{s}/T) => self.item = item\n    public computed slot: uniq/ref{s}/T\n        get()\n            s outlives static\n            unsafe\n                return (*(self.item@raw))@uniq\n";
    private const string OutputW = UnformedPart + "struct V\n    Self is Addable<i32>\n    associate Output is W<NC>\n    public init() => ()\n    public func added(self: ref/Self, right: ref/i32) -> W<NC>\n        $abort(\"x\")\nfunc f() -> i32\n    let v = V.init()\n";

    // SPEC 11.3, 11.4, 11.5, 15.6.1, 15.6.4 (PLAN G214): a getter is a definition with a result, so its body and a computed Property's
    // header, which is that result, assume it well formed, its Types' own clauses included (R3), and each read, the getter's call,
    // proves it for the instantiated result as a named call does, its constraint verdict recorded at the read as an invocation's is at
    // the invocation (SPEC 23.1.2: a failed read is a failed node with its Type, so `t.rel.right` reads it with no internal error). Each
    // row: the program's records, a code and the text at its span. I: reads whose value a use needs at an Origin that the premise does not
    // reach (SPEC 15.6.4 step 1, PLAN G1003: the read's call shortens the slots of its receiver's Type, so the record stands at the use; asi,
    // asd2i: over Related{first: .., second: s}), and a read, an update and a write over the ill-formed W<S2>, each a use of W<S2> that
    // reports its constraint as its method twin's call does (rcg, rcu, rcs: dev had no record there). V: getters and reads that prove it
    // (dev rejected each but stg and scv at the getter's records), a header applying a Contract's associated Type (asv, asv0), the
    // receiver's valid twin, and reads whose relation the slots of the call alone prove (use, usem, gen, gread, nbr, gcl, usea; PLAN
    // G1003). The verdict rule is every synthesized call's: an operator whose Output is the ill-formed W<NC>
    // (rfo, I) reports its use once at `v + 1`, as its method twin (I) reports once at `v.added(1)`, where its selection fails; dev
    // had a second UnsatisfiedConstraint_Kd at `v + 1`, the requirement call's over the Type the binary's record reports (a dependent
    // record, SPEC 23.1.2). PLAN G1278 (G1278-A, Q13): a declaration, a name, a read and a Function at its written result carry their
    // written Type, which is judged where it is written, so the records of `var w ...`, `w` (rcg, rcu, rcs), `added`, `let s` and `s`
    // (rfo and its twin), which restated W<S2>'s or W<NC>'s, go.
    [Theory]
    [InlineData(TwoW + "func leakf(t: ref/Two{a: origin s}) -> ref{s}/i32\n    return t.w.0\n", "UnprovenOriginRelation_Kd t.w.0")] // leakf
    [InlineData(TwoW + "    public func first(self: ref/Self) -> ref{a}/i32\n        return self.w.0\n", "UnprovenOriginRelation_Kd self.w.0")] // mm
    [InlineData(TwoW + "    public computed z: ref{a}/i32\n        get() => self.w.0\n", "UnprovenOriginRelation_Kd self.w.0")] // chain
    [InlineData(TwoHead + "    public computed w: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get()\n            let m = 5\n            return (m@ref, Option.None)\n", "UnsatisfiedOriginRelation_Kd (m@ref, Option.None)")] // lw
    [InlineData(TwoW + "func leak(p: ref/i32) -> ref{p}/i32\n    let m = 5\n    let t = Two.init(p, m@ref)\n    return t.w.0\n", "UnsatisfiedOriginRelation_Kd t.w.0")] // leak
    [InlineData(GenW + "func pick(g: ref/Gen<bool>{a: origin s}) -> ref{s}/i32\n    return g.w.0\n", "UnprovenOriginRelation_Kd g.w.0")] // gci
    [InlineData(TwoW + "struct Outer {origin a, origin b}\n    public let two: Two{a: a, b: b}\nfunc pick(o: ref/Outer{a: origin s}) -> ref{s}/i32\n    return o.two.w.0\n", "UnprovenOriginRelation_Kd o.two.w.0")] // chi
    [InlineData(TwoW + "func viaClosure(t: ref/Two{a: origin s}) -> ref{s}/i32\n    let f = func () => t.w.0\n    return f()\n", "UnprovenOriginRelation_Kd f()")] // cli
    [InlineData("struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public var n: i32 = 0\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n    public computed w: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get() => (self.q, Option.None)\n        set(value: i32)\n            self.n = value\nfunc put(t: uniq/Two{a: origin s}) -> ref{s}/i32\n    t.w = 3\n    return t.w.0\n", "UnprovenOriginRelation_Kd t.w.0")] // sei
    [InlineData(TwoW + "struct Holder {origin h}\n    public var r: ref{h}/i32\nfunc keep(t: ref/Two{a: origin s}, out: uniq/Holder{origin o}) -> i32\n    s outlives o\n    out.r = t.w.0\n    return 0\n", "UnprovenOriginRelation_Kd t.w.0")] // kpi
    [InlineData(TwoW + "func okRead(t: ref/Two{a: origin sA, b: origin sB}) -> ref{sA}/i32\n    sB outlives sA\n    return t.w.0\nfunc badRead(t: ref/Two{a: origin s}) -> ref{s}/i32\n    return t.w.0\n", "UnprovenOriginRelation_Kd t.w.0")] // mix
    [InlineData(RelatedS + TwoHead + "    public computed rel: S.Item{a, b}\n        get() => Related.init(self.p, self.q)\nfunc rd(t: ref/Two{b: origin s}) -> ref{s}/i32\n    return t.rel.right\n", "UnprovenOriginRelation_Kd t.rel.right")] // asi
    [InlineData("struct Related {origin first, origin second}\n    first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\n    public init(left: ref{first}/i32, right: ref{second}/i32)\n        self.left = left\n        self.right = right\nstruct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n    public computed rel: Related{first: a, second: b}\n        get()\n            return Related.init(self.p, self.q)\nfunc rd(t: ref/Two{b: origin s}) -> ref{s}/i32\n    return t.rel.right\n", "UnprovenOriginRelation_Kd t.rel.right")] // asd2i
    [InlineData(ReceiverW + "func f() -> i32\n    var w: W<S2> = W<S2>.init()\n    return w.q\n", "UnsatisfiedConstraint_Kd W<S2>; UnsatisfiedConstraint_Kd W<S2>; NoApplicableOverload_Kd W<S2>.init(); UnsatisfiedConstraint_Kd w.q")] // rcg
    [InlineData(ReceiverW + "func f() -> i32\n    var w: W<S2> = W<S2>.init()\n    w.q += 1\n    return 0\n", "UnsatisfiedConstraint_Kd W<S2>; UnsatisfiedConstraint_Kd W<S2>; NoApplicableOverload_Kd W<S2>.init(); UnsatisfiedConstraint_Kd w.q")] // rcu
    [InlineData(ReceiverW + "func f() -> i32\n    var w: W<S2> = W<S2>.init()\n    w.qs = 3\n    return 0\n", "UnsatisfiedConstraint_Kd W<S2>; UnsatisfiedConstraint_Kd W<S2>; NoApplicableOverload_Kd W<S2>.init(); UnsatisfiedConstraint_Kd w.qs")] // rcs
    [InlineData(OutputW + "    let s = v + 1\n    return 0\n", "UnsatisfiedConstraint_Kd W<NC>; UnsatisfiedConstraint_Kd W<NC>; UnsatisfiedConstraint_Kd v + 1")] // rfo // R7-C3 C3-1b (F's C2 rulings 284 (3), 294; DECISIONS Q13, code): valid facts refute `added`'s requirement (ruling 278), an independent record
    [InlineData(OutputW + "    let s = v.added(1)\n    return 0\n", "UnsatisfiedConstraint_Kd W<NC>; UnsatisfiedConstraint_Kd W<NC>; NoApplicableOverload_Kd v.added(1)")] // rfo's method twin // R7-C3 C3-1b (F's C2 rulings 284 (3), 294; DECISIONS Q13, code): valid facts refute `added`'s requirement (ruling 278), an independent record
    [InlineData(TwoW, "")] // f1c
    [InlineData("struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) => self.p = p\n    public computed y: Option<ref{a}/ref{b}/i32>\n        get() => Option.None\n", "")] // g214
    [InlineData(TwoW + "func rfv(t: ref/Two{a: origin sA, b: origin sB}) -> i32\n    sB outlives sA\n    let v = t.w\n    return 0\n", "")] // rfv
    [InlineData(TwoW + "    public func first(self: ref/Self) -> ref{a}/i32\n        b outlives a\n        return self.w.0\n", "")] // mmv
    [InlineData(TwoW + "    public computed z: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get() => self.w\n", "")] // chainv
    [InlineData("struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) => self.p = p\n    public computed n: ref{a}/ref{b}/i32\n        get()\n            $abort(\"n\")\n", "")] // nb
    [InlineData(GenW + "func greadv<T>(g: ref/Gen<T>{a: origin sA, b: origin sB}) -> i32\n    sB outlives sA\n    let v = g.w\n    return 0\n", "")] // greadv
    [InlineData("struct Two {origin a, origin b}\n    b outlives a\n    public let p: ref{a}/i32\n    public var r: Option<ref{a}/ref{b}/i32>\n        get() => storage\n    public init(p: ref{a}/i32)\n        self.p = p\n        self.r = Option.None\nfunc rs(t: ref/Two) -> i32\n    let v = t.r\n    return 0\n", "")] // stg
    [InlineData(TwoW + "func leakf(t: ref/Two{a: origin sA, b: origin sB}) -> ref{sA}/i32\n    sB outlives sA\n    return t.w.0\n", "")] // leakfv
    [InlineData(GenW + "func pick(g: ref/Gen<bool>{a: origin sA, b: origin sB}) -> ref{sA}/i32\n    sB outlives sA\n    return g.w.0\n", "")] // gcv
    [InlineData(TwoW + "struct Outer {origin a, origin b}\n    public let two: Two{a: a, b: b}\nfunc pick(o: ref/Outer{a: origin sA, b: origin sB}) -> ref{sA}/i32\n    sB outlives sA\n    return o.two.w.0\n", "")] // chv
    [InlineData(TwoW + "func viaClosure(t: ref/Two{a: origin sA, b: origin sB}) -> ref{sA}/i32\n    sB outlives sA\n    let f = func () => t.w.0\n    return f()\n", "")] // clv
    [InlineData("struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public var n: i32 = 0\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n    public computed w: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get() => (self.q, Option.None)\n        set(value: i32)\n            self.n = value\nfunc put(t: uniq/Two) -> i32\n    t.w = 3\n    return 0\n", "")] // sev
    [InlineData(TwoW + "struct Holder {origin h}\n    public var r: ref{h}/i32\nfunc keep(t: ref/Two{a: origin sA, b: origin sB}, out: uniq/Holder{origin o}) -> i32\n    sB outlives sA\n    sA outlives o\n    out.r = t.w.0\n    return 0\n", "")] // kpv
    [InlineData(TwoHead + "    public computed w: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get()\n            var r: ref{a}/i32 = self.p\n            r = self.q\n            return (r, Option.None)\n", "")] // bsv
    [InlineData("struct Two {origin a, origin b}\n    b outlives a\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n    public computed w: (ref{a}/i32, Option<ref{a}/ref{b}/i32>)\n        get() => (self.q, Option.None)\nfunc rd(t: ref/Two{a: origin s}) -> ref{s}/i32\n    return t.w.0\n", "")] // scv
    [InlineData(RelatedS + TwoHead + "    public computed rel: S.Item{a, b}\n        get() => Related.init(self.p, self.q)\nfunc rd(t: ref/Two{a: origin sA, b: origin sB}) -> ref{sB}/i32\n    sA outlives sB\n    return t.rel.right\n", "")] // asv
    [InlineData("struct Related {origin first, origin second}\n    first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\ncontract C\n    associate Item{origin a, origin b} is Related{first: a, second: b}\nstruct S\n    Self is C\nstruct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n    public computed rel: S.Item{a, b}\n        get()\n            $abort(\"rel\")\n", "")] // asv0
    [InlineData(ReceiverW + "func f() -> i32\n    var w: W<i32> = W<i32>.init()\n    let a = w.touch()\n    let b = w.q\n    w.q += 1\n    w.qs = 3\n    w.put(3)\n    return a + b\n", "")] // rcv
    [InlineData(TwoW + "func use(t: ref/Two) -> i32\n    let v = t.w\n    return v.0@follow\n", "")] // use
    [InlineData(TwoW + "    public func wm(self: ref/Self) -> (ref{a}/i32, Option<ref{a}/ref{b}/i32>) => (self.q, Option.None)\nfunc use(t: ref/Two) -> i32\n    let v = t.wm()\n    return v.0@follow\n", "")] // usem
    [InlineData(GenW + "func use(g: ref/Gen<bool>) -> i32\n    let v = g.w\n    return v.0@follow\n", "")] // gen
    [InlineData(GenW + "func use<T>(g: ref/Gen<T>) -> i32\n    let v = g.w\n    return 0\n", "")] // gread
    [InlineData("struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) => self.p = p\n    public computed n: ref{a}/ref{b}/i32\n        get()\n            $abort(\"n\")\nfunc use(t: ref/Two) -> i32\n    let v = t.n\n    return 0\n", "")] // nbr
    [InlineData(GenW + "func use(g: ref/Gen<bool>) -> i32\n    let f = func () -> i32 => g.w.0@follow\n    return f()\n", "")] // gcl
    [InlineData(TwoW + "func use(x: ref/i32, y: ref/i32) -> i32\n    let t: Two = Two.init(x, y)\n    let v = t.w\n    return v.0@follow\n", "")] // usea
    public void AGetterAssumesItsResultAndEachReadProvesIt(string program, string records)
    {
        var source = "public func main() => ()\n" + program;
        Assert.Equal(
            records.Length == 0 ? [] : records.Split("; "),
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + " " + source.Substring(x.Span!.Value.Start, x.Span.Value.Length).Split('\n')[0]));
    }

    // SPEC 11.4, 15.3.3, 15.6.1 (PLAN G3897): a computed Property's header is its getter's result, so a condition in it is judged with the getter's
    // clauses, as the getter's body is. Another accessor's clause is no premise of it, and each read proves the getter's.
    [Theory]
    [InlineData(KeptHeader + KeptBody, "")]
    [InlineData(KeptHeader + "            $abort(\"kept\")\n", "UnprovenConstraint_Kd computed kept: Keep<ref{s}/string>; UnprovenConstraint_Kd Keep<ref{s}/string>")] // without the clause
    [InlineData(KeptHeader + "            $abort(\"kept\")\n        set(value: i32)\n            s outlives static\n            ()\n", "UnprovenConstraint_Kd computed kept: Keep<ref{s}/string>; UnprovenConstraint_Kd Keep<ref{s}/string>")] // the clause is the setter's
    [InlineData(KeptHeader + KeptBody + "func read()\n    let text = \"local\"\n    let tag = Tag.init(text@ref)\n    let kept = tag.kept\n", "UnsatisfiedOriginRelation_Kd tag; UnprovenConstraint_Kd tag.kept")]
    [InlineData(PartHeader + "            x outlives y\n            return 1\n", "")]
    [InlineData(PartHeader + "            return 1\n", "")] // the relation that the projection needs: each read owes it
    [InlineData(PartHeader + "            return 1\nfunc read(s: ref/S{x: origin e, y: origin f}) -> i32\n    e outlives f\n    let z = s.p\n    return 0\n", "")]
    [InlineData(CellHeader + "func write()\n    let cell = Cell<i32>.init(Names.first@ref)\n    cell.slot@follow = Names.second@ref\n", "")]
    [InlineData(CellHeader + "func write()\n    var n: i32 = 1\n    let cell = Cell<i32>.init(n@ref)\n    cell.slot@follow = Names.second@ref\n", "UnsatisfiedOriginRelation_Kd cell")]
    public void AHeadersConditionHasItsGettersClauses(string program, string records) => this.AGetterAssumesItsResultAndEachReadProvesIt(program, records);
}
