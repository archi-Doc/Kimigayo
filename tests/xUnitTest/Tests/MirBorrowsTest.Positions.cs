// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>Where a Loan can stand in a body (SPEC 15.6.4, 15.6 rule R; PLAN G3008): the slots that each position of its locals reaches, one row per
/// way that a value joins two positions, and what each position's Loans do.</summary>
public sealed partial class MirBorrowsTest
{
    private const string PositionShapes = """
        struct Ed {e}
            public var p: uniq/(ref/i32 during e) during e
            public init(p: uniq/(ref/i32 during e) during e) => self.p = p
        struct Cup<T>
            public var item: T
            public init(item: T) => self.item = item@move
        open struct Root<T>
            public var item: T
            public init(item: T) => self.item = item@move
        struct Leaf<T>: Root<T>
            public init(item: T): base(item@move) => ()
        struct Duo {a, b}
            public var x: ref/i32 during a
            public var y: ref/i32 during b
            public var r: ref/i32 during (a and b)
            public init(x: ref/i32 during a, y: ref/i32 during b)
                self.x = x
                self.y = y
                self.r = x
        struct Link {s, c}
            origin c outlives s
            public var p: uniq/(ref/i32 during c) during s
            public init(p: uniq/(ref/i32 during c) during s) => self.p = p
        struct Fin {e, g}
            origin g outlives e
            public var p: uniq/(ref/i32 during e) during e
            public var q: ref/i32 during g
            public init(p: uniq/(ref/i32 during e) during e, q: ref/i32 during g)
                self.p = p
                self.q = q
            drop => self.p@follow = self.q
        struct Late {x, y, l}
            origin y outlives x
            public var p: uniq/(ref/i32 during x) during l
            public var r: ref/i32 during y
            public init(p: uniq/(ref/i32 during x) during l, r: ref/i32 during y)
                self.p = p
                self.r = r
            drop => self.p@follow = self.r
        open struct Both {e, f}
            origin e outlives f
            origin f outlives e
            public var p: uniq/(ref/i32 during e) during e
            public var q: uniq/(ref/i32 during f) during f
            public init(p: uniq/(ref/i32 during e) during e, q: uniq/(ref/i32 during f) during f)
                self.p = p
                self.q = q
            drop => Kimi.Intrinsics.swap(self.p@follow@uniq, self.q@follow@uniq)
        struct Over {e, f}: Both{s}
            origin e outlives f
            origin f outlives e
            origin s.e == e
            origin s.f == f
            public init(p: uniq/(ref/i32 during e) during e, q: uniq/(ref/i32 during f) during f): base(p, q) => ()
        struct Deep {x, m, l}
            public var a: uniq/(uniq/(ref/i32 during x) during m) during l
            public var b: uniq/(uniq/(ref/i32 during x) during m) during l
            public init(a: uniq/(uniq/(ref/i32 during x) during m) during l, b: uniq/(uniq/(ref/i32 during x) during m) during l)
                self.a = a
                self.b = b
            drop => Kimi.Intrinsics.swap(self.a@follow@uniq, self.b@follow@uniq)
        func make(p: uniq/(ref/i32 during e) during e, q: uniq/(ref/i32 during f) during f) -> Option<Both{s}>
            origin s.e == e
            origin s.f == f
            return .Some(Both.init(p, q))
        enum Pointers {e}
            Two(uniq/(ref/i32 during e) during e, uniq/(ref/i32 during e) during e)
            None
        func lend(slot: uniq/(ref/i32 during a) during s) -> uniq/(ref/i32 during a) during s => slot
        func two<T>(h: uniq/T during m, i: uniq/T during m) -> (uniq/T during m, uniq/T during m) => (h@move, i@move)
        func same(slot: ref/(ref/i32 during a) during a) -> ref/i32 during a => slot@follow
        func give<T>(x: T) -> T => x@move
        func use<T>(value: T) => ()

        """;

    // SPEC 15.6.3 (rule R): a read through a shared reference meets no Loan that the reference itself carries, unless a value or a part that is used
    // after it, and that is or may hold a reference that writes, carries the Loan too. Row's `s` and `n` have one Origin, so `knot` gives the Loan on
    // `x.s` to both: `s` alone is used later (the first row); `n`, in the loop's next turn alone (the second).
    [Theory]
    [InlineData("    Console.writeLine(\"\\(x.s@follow)\")\n    Console.writeLine(\"\\(x.s@follow)\")\n", "")]
    [InlineData("    for i in 0..2\n        if i == 1\n            let k = see(x.n@ref)\n        Console.writeLine(\"\\(x.s@follow)\")\n", "ComparisonLoanConflict_Kd x.s@follow")]
    public void AReadPastASharedReferenceMeetsTheLoanThatAPartWhichWritesCarriesOn(string uses, string expected)
        => Assert.Equal(
            expected,
            Records(
                "struct Row {w, v}\n    origin w outlives v\n    public var s: ref/i32 during w\n    public var n: Option<uniq/(ref/i32 during w) during v>\n" +
                "    public init(s: ref/i32 during w)\n        self.s = s\n        self.n = .None\n" +
                "func knot(r: uniq/(ref/i32 during w) during w, t: ref/i32 during w) => r@follow = t\nfunc see<T>(t: ref/T) -> i32 => 1\n" +
                "public func main()\n    let one: i32 = 1\n    let two: i32 = 2\n    var x = Row.init(one@ref)\n    knot(x.s@uniq, two@ref)\n" + uses));

    // Per row of the groups' table: what each position of f's locals reaches. a and b are `ref/i32` locals of f.
    [Theory]
    // A Borrow: K's slot into the list of what leads to it.
    [InlineData("", "", "let p = a@uniq", "p: p.0 | a.0")]
    [InlineData("", "", "let p = if flag => a@uniq else => b@uniq", "p: p.0 | a.0 b.0")]
    [InlineData("", "", "var p = a@uniq\n    let q = p@uniq", "p: p.0 | a.0; q: q.0 | p.0 | a.0")]

    // A value with an exclusive position: one group.
    [InlineData("", "", "let p = a@uniq\n    let q = p@follow@uniq", "p: p.0 | a.0; q: q.0 | a.0")]
    [InlineData("", "", "let p = a@uniq\n    let q = p@move", "p: p.0 | a.0; q: q.0 | a.0")]
    [InlineData("", "", "let t = (a@uniq, b@uniq)", "t: t.0 | a.0 | t.2 | b.0")]
    [InlineData("", "", "let o: Option<uniq/(ref/i32)> = .Some(a@uniq)", "o: o.0 | #1 a.0")]

    // A part, a Place past a Deref, two values at one exclusive position: the group keeps its Origins, so what comes there is joined by a relation from
    // the location on and is in no list (rows for each in ALocationCarriesTheLoansOfEachPosition, for the Array literal in ARelationLasts).
    [InlineData("", "", "var t = (a@uniq, 0)\n    t.0 = b@uniq", "t: t.0 | #1 a.0")]
    [InlineData("", "", "var p = a@uniq\n    let q = p@uniq\n    q@follow = b@uniq", "p: p.0 | #1* a.0; q: q.0 | p.0 | #1* a.0")]
    [InlineData("", "", "let xs: Array<uniq/(ref/i32)> = [a@uniq, b@uniq]", "xs: xs.0 | #1 a.0")]
    [InlineData("", "", "let o = Pointers.Two(a@uniq, b@uniq)", "o: #1")]

    // An upcast's payload is read at its base.
    [InlineData("", "x: obj/Leaf<ref/i32 during static>", "let p = x@move@obj/Root<ref/i32 during static>\n    let q = a@ref", "x: #1*; p: #1*; q: q.0 | q.1")]

    // Below one exclusive layer the taker leads to what its givers lead to, and they to their own alone: a choice, three in a row, two round a loop.
    [InlineData("", "", "let p = a@uniq\n    let q = b@uniq\n    let r = if flag => p@follow@uniq else => q@follow@uniq", "p: p.0 | a.0; q: q.0 | b.0; r: r.0 | a.0 b.0")]
    [InlineData("", "", "let p = lend(a@uniq)\n    let q = lend(b@uniq)\n    let r = if flag => p@follow@uniq else => q@follow@uniq", "p: p.0 | #1*; q: q.0 | #2*; r: r.0 | #1* #2*")]
    [InlineData("", "", "var c = one@ref\n    var d = one@ref\n    let p = if flag => a@uniq else => b@uniq\n    let q = if flag => p@follow@uniq else => c@uniq\n    let r = if flag => q@follow@uniq else => d@uniq", "c: c.0; d: d.0; p: p.0 | a.0 b.0; q: q.0 | a.0 b.0 c.0; r: r.0 | a.0 b.0 c.0 d.0")]
    [InlineData("", "", "var p = a@uniq\n    var q = b@uniq\n    while flag\n        let t = if flag => p@follow@uniq else => q@follow@uniq\n        q = if flag => p@follow@uniq else => q@follow@uniq\n        p = t@move", "p: p.0 | a.0 b.0; q: q.0 | a.0 b.0; t: t.0 | a.0 b.0")]

    // Below two they are one: what a value moved on leads to is what the local that was borrowed leads to.
    [InlineData("", "", "var p = a@uniq\n    let q = p@uniq\n    let r = q@move\n    r@follow = b@uniq", "p: p.0 | #1* a.0; q: q.0 | p.0 | #1* a.0; r: r.0 | p.0 | #1* a.0")]
    [InlineData("", "", "var p = Ed.init(a@uniq)\n    var q = Ed.init(b@uniq)\n    let r = if flag => p@uniq else => q@uniq", "p: #1*; q: #1*; r: r.0 | #1*")]

    // A parameter: E, but at a storage of its own.
    [InlineData("", "x: uniq/(ref/i32 during k)", "let p = a@uniq\n    let q = x@follow@uniq", "x: x.0 | E; p: p.0 | a.0; q: q.0 | E")]
    [InlineData("", "x: uniq/(ref/i32 during k)", "let p = if flag => a@uniq else => x@follow@uniq", "x: x.0 | E; p: p.0 | E a.0")]
    [InlineData("", "x: ref/(ref/i32 during k)", "let p = x@follow\n    let q = a@ref", "x: x.0 | x.1; p: p.0; q: q.0 | q.1")]
    [InlineData("", "x: Ed{k}", "let p = x@move\n    let q = a@ref", "x: E; p: E; q: q.0 | q.1")]
    [InlineData("", "x: obj/Cup<ref/i32 during k>", "let p = x@move\n    let q = a@ref", "x: #1*; p: #1*; q: q.0 | q.1")]

    // A hidden position: none where the part is proven Owned.
    [InlineData("<T>", "x: T, y: uniq/Array<T>", "let p = x@move\n    let q = y@follow@uniq", "x: E; y: y.0 | E; p: E; q: q.0 | E")]
    [InlineData("<T>", "x: T\n    T is Copy\n    T is Owned", "let p = x\n    let q = a@ref", "x: ; p: ; q: q.0 | q.1")]

    // Inside a declared, abstract or Closure part, behind a raw layer, a call's result: a slot of the group's own.
    [InlineData("", "", "let e = Ed.init(a@uniq)", "e: #1")]
    [InlineData("", "", "let e = Cup.init(a@uniq)", "e: e.0 | #1")]
    [InlineData("", "", "let e = Cup.init(a@ref)", "e: e.0 | e.1")]
    [InlineData("", "", "let t = (a, b, a)\n    var w = (a, b, a, a)\n    let u = w@uniq", "t: t.0 | t.0; w: w.0 | w.1 | w.2 | w.3; u: u.0 | w.0 | w.1 | w.2 | w.3")]
    [InlineData("", "", "let r = lend(a@uniq)", "r: r.0 | #1")]
    [InlineData("", "", "let r = lend(a@uniq)\n    let q = r@follow@uniq", "r: r.0 | #1*; q: q.0 | #1*")]
    [InlineData("", "", "let h = func [a@uniq] () -> () => ()", "h: h.0 | #1 a.0")]
    [InlineData("", "x: raw/(ref/i32 during k)", "unsafe\n        let p = (*x)@uniq\n        use(p@follow)", "p: p.0 | #1")]

    // A holder that is neither written through nor read past a reference has one slot for all; one exclusive position, one behind a reference or an
    // exclusive borrow of it tells all of them apart.
    [InlineData("", "", "let t = (a@ref, b@ref)", "t: t.0 | t.1 | t.2 | t.3")]
    [InlineData("", "", "let t = (a, b@uniq)", "t: t.0 | t.1 | b.0")]
    [InlineData("", "", "var t = (a, b)\n    let u = t@uniq", "t: t.0 | t.1; u: u.0 | t.0 | t.1")]

    // A part at a meet stands for each of its slots.
    [InlineData("", "", "var e = Duo.init(a, b)\n    let u = e.r@uniq", "e: e.0 | e.1; u: u.0 | e.0 e.1")]
    [InlineData("", "", "var t = (Duo.init(a, b), b@uniq)\n    let u = t.0.r@uniq", "t: t.0 | t.1 | t.2 | b.0; u: u.0 | t.0 t.1")]

    // A pair layer's position, by view: none in the owner case.
    [InlineData("<s/T>", "x: s/T\n    s is owner or ref", "let p = a@uniq\n    let q = x@move", "x: E; p: p.0 | a.0; q: E // x: x.0 | E; p: p.0 | a.0; q: q.0 | E")]
    [InlineData("<s/T>", "x: s/T\n    s is ref or uniq", "let p = a@uniq\n    let q = x", "x: x.0 | E; p: p.0 | a.0; q: q.0 | E // x: x.0 | E; p: p.0 | a.0; q: q.0 | E")]

    // Webs: a whole store begins the local's anew; two that reach one location are one.
    [InlineData("", "", "var p = a@uniq\n    let q = p@follow@uniq\n    p = b@uniq\n    let r = p@follow@uniq", "p: p.0 | b.0; q: q.0 | a.0; r: r.0 | b.0")]
    [InlineData("", "", "var p = a@uniq\n    if flag\n        p = b@uniq\n    let q = p@follow@uniq", "p: p.0 | a.0 b.0; q: q.0 | a.0 b.0")]
    [InlineData("", "", "var p = a@uniq\n    while flag\n        let q = p@follow@uniq\n        p = b@uniq\n    let r = p@follow@uniq", "p: p.0 | a.0 b.0; q: q.0 | a.0 b.0; r: r.0 | a.0 b.0")]
    public void AnExclusivePositionReachesWhatItsValuesBring(string generic, string parameters, string body, string expected)
    {
        var (inputs, premises) = parameters.Split('\n', 2) is [var x, var y] ? (x, y + "\n") : (parameters, string.Empty);
        var views = Reached(
            $"func f{generic}(flag: bool{(inputs.Length > 0 ? ", " + inputs : string.Empty)})\n{premises}    let one: i32 = 1\n    var a = one@ref\n" +
            $"    var b = one@ref\n    {body}\n    use(a)\n    use(b)\n");
        output.WriteLine(views);
        Assert.Equal(expected, views.Replace("a: a.0; b: b.0; ", string.Empty));
    }

    // A choice between two pointers takes nothing that went through one of them to the other's storage, where the pointer chosen is only read.
    [Theory]
    [InlineData("pl@follow@uniq", "pr@follow@uniq", "_ = p@follow.length", "left", "right[0]", "")]
    [InlineData("pl@follow@ref", "pr@follow@ref", "_ = p@follow.length", "left", "right[0]", "")]
    [InlineData("pl@follow@uniq", "pr@follow@uniq", "p@follow.append(one@ref)", "right", "left[1]", "main: k = 5")]
    public void AChoiceOfPointersMixesNoStorage(string first, string second, string use, string stored, string read, string expected)
        => Assert.Equal(expected, string.Join(" | ", Problems($"""
            public func main()
                let one: i32 = 1
                var k: i32 = 2
                var left: Array<ref/i32> = [one@ref]
                var right: Array<ref/i32> = [one@ref]
                do
                    let pl = left@uniq
                    let pr = right@uniq
                    pl@follow.append(k@ref)
                    let p = if one == 1 => {first} else => {second}
                    {use}
                {stored} = []
                k = 5
                let z = {read}@follow

            """)));

    // Nor does a choice of what is read through two pointers of a call.
    [Fact]
    public void AChoiceOfWhatPointersReadMixesNoStorage()
        => Assert.Empty(Problems("""
            func pick(a: uniq/Array<ref/i32 during x> during p, b: uniq/Array<ref/i32 during y> during q, c: bool) -> i32
                let p = if c => a@follow.length else => b@follow.length
                return 1
            public func main()
                let one: i32 = 1
                var k: i32 = 2
                var left: Array<ref/i32> = [one@ref]
                var right: Array<ref/i32> = [one@ref]
                left.append(k@ref)
                let n = pick(left@uniq, right@uniq, true)
                left = []
                k = 5
                let z = right[0]@follow

            """));

    // SPEC 15.6: "A part of a value carries by the part's own Type, and an argument by its own" (PLAN G3195): a holder whose parts are all shared
    // references keeps y's Loan at the part that has it, in what a call reads of it, through one more `let`, a loop's next turn, a constructor, a
    // reference, a generic call and a payload. Each with the twin that uses y's part, or whose callee declares `a outlives b`; then a
    // `drop`, and three ways by which y's Loan comes out at the other part: a call that makes the two Origins equal, a loop, a relation of the result.
    [Theory]
    [InlineData("var d = q@ref\n    put(d@uniq, (y@ref, q@ref), q@ref)", "d@follow", false)]
    [InlineData("var d = q@ref\n    tie(d@uniq, (y@ref, q@ref), q@ref)", "d@follow", true)]
    [InlineData("var d = q@ref\n    let t = (y@ref, q@ref)\n    let u = t\n    put(d@uniq, u, q@ref)", "d@follow", false)]
    [InlineData("var d = q@ref\n    let t = (y@ref, q@ref)\n    let u = t\n    tie(d@uniq, u, q@ref)", "d@follow", true)]
    [InlineData("var d = q@ref\n    var t = (q@ref, q@ref)\n    for i in 0..2\n        put(d@uniq, t, q@ref)\n        t = (y@ref, q@ref)", "d@follow", false)]
    [InlineData("var d = q@ref\n    var t = (q@ref, q@ref)\n    for i in 0..2\n        tie(d@uniq, t, q@ref)\n        t = (y@ref, q@ref)", "d@follow", true)]
    [InlineData("let t = (y@ref, q@ref)\n    let u = t\n    let v = (u, 1)\n    let e = v.0.1", "e@follow", false)]
    [InlineData("let t = (y@ref, q@ref)\n    let u = t\n    let v = (u, 1)\n    let e = v.0.0", "e@follow", true)]
    [InlineData("let t = Pair.init(y@ref, q@ref)\n    let e = t.q", "e@follow", false)]
    [InlineData("let t = Pair.init(y@ref, q@ref)\n    let e = t.p", "e@follow", true)]
    [InlineData("let t = (y@ref, q@ref)\n    let p = t@ref\n    let e = p@follow.1", "e@follow", false)]
    [InlineData("let t = (y@ref, q@ref)\n    let p = t@ref\n    let e = p@follow.0", "e@follow", true)]
    [InlineData("var t = (q@ref, q@ref)\n    if flag\n        t = (y@ref, q@ref)\n    let e = t.1", "e@follow", false)]
    [InlineData("var t = (q@ref, q@ref)\n    if flag\n        t = (y@ref, q@ref)\n    let e = t.0", "e@follow", true)]
    [InlineData("var t = (y@ref, q@ref)\n    t = (t.1, t.0)\n    let e = t.0", "e@follow", false)]
    [InlineData("var t = (y@ref, q@ref)\n    t = (t.1, t.0)\n    let e = t.1", "e@follow", true)]
    [InlineData("let t = same((y@ref, q@ref))\n    let e = t.1", "e@follow", false)]
    [InlineData("let t = same((y@ref, q@ref))\n    let e = t.0", "e@follow", true)]
    [InlineData("var e = q@ref\n    match pick(y@ref, q@ref)\n        .Ok(let w) => ()\n        .Err(let w) => e = w", "e@follow", false)]
    [InlineData("var e = q@ref\n    match pick(y@ref, q@ref)\n        .Ok(let w) => e = w\n        .Err(let w) => ()", "e@follow", true)]
    [InlineData("let t = (q@ref, Guard.init(y@ref))", "q", true)]
    [InlineData("var t = (q@ref, y@ref)\n    Kimi.Intrinsics.swap(t.0@uniq, t.1@uniq)\n    let e = t.0", "e@follow", true)]
    [InlineData("var t = (q@ref, y@ref)\n    for i in 0..1\n        t = (t.1, t.0)\n    let e = t.0", "e@follow", true)]
    [InlineData("let t = both(y@ref, q@ref)\n    let e = t.1", "e@follow", true)]
    public void APartCarriesByItsOwnType(string body, string read, bool conflicts)
        => Assert.Equal(
            conflicts ? "ComparisonLoanConflict_Kd y = 5" : string.Empty,
            Records(
                "struct Pair {a, b}\n    public let p: ref/i32 during a\n    public let q: ref/i32 during b\n" +
                "    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n" +
                "struct Guard {s}\n    let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n    drop\n        Console.writeLine(\"\\(self.r@follow)\")\n" +
                "func put(h: uniq/(ref/i32 during b), x: (ref/i32 during a, ref/i32 during b), z: ref/i32 during b) => h@follow = z\n" +
                "func tie(h: uniq/(ref/i32 during b), x: (ref/i32 during a, ref/i32 during b), z: ref/i32 during b)\n    origin a outlives b\n    h@follow = z\n" +
                "func pick(x: ref/i32 during s, y: ref/i32 during t) -> Result<ref/i32 during s, ref/i32 during t> => .Err(y)\nfunc same<T>(x: T) -> T => x@move\n" +
                "func both(x: ref/i32 during a, y: ref/i32 during b) -> (ref/i32 during a, ref/i32 during b)\n    origin a outlives b\n    return (x, x)\n" +
                "func f(flag: bool) -> i32\n    let q: i32 = 3\n    var y: i32 = 7\n    " + body + "\n    y = 5\n    return " + read + "\npublic func main() => ()\n"));

    // SPEC 15.6: a projection gives its Loans to each Origin of its subject and arguments, but to none where it is proven Owned: by its family's own statement
    // (`associate G(a) is Owned`), or by its Contract's, whose subject shows `a`, for what a function or the member itself returns.
    [Theory]
    [InlineData("is Owned", "", "let x = m.lock()", "")]
    [InlineData("is Rd", "", "let x = m.lock()", "ComparisonLoanConflict_Kd m")]
    [InlineData("is Ev", "Self.Nu is Owned", "let x = gnu(lk(m))", "")]
    [InlineData("is Ev", "Self.Nu is Owned", "let x = lk(m).nu()", "")]
    [InlineData("is Ev", "Self.Nu is Owned", "let x = gnu(m.lock())", "")]
    [InlineData("is Ev", "Self.Nu is Owned", "let x = m.lock().nu()", "")]
    [InlineData("is Ev", "", "let x = gnu(lk(m))", "ComparisonLoanConflict_Kd m")]
    public void AProjectionThatIsOwnedHoldsNoLoanAtWhatItShows(string family, string owned, string made, string records)
        => Assert.Equal(records, Records($$"""
            contract Rd
            contract Ev
                associate Nu
                {{(owned.Length == 0 ? "associate It" : owned)}}
                func nu(self: ref/Self) -> Self.Nu
            contract Gc
                associate G(a) {{family}} for uniq/Self during a
                func lock(self: uniq/Self during a) -> Self.G(a)
                func wipe(self: uniq/Self) -> ()
            func lk<X>(x: uniq/X during a) -> X.G(a)
                X is Gc
                return x.lock()
            func gnu<T>(g: T) -> T.Nu
                T is Ev
                return g.nu()
            func see<X>(x: X) -> () => ()
            func f<M>(m: uniq/M) -> ()
                M is Gc
                {{made}}
                m.wipe()
                see(x@move)
            public func main() => ()

            """));

    // The storage behind a call's result ends with the last holder that leads to it, not with the temporary of a later call: k's Loan is in it while
    // the holder that has it is used later, the first one or the one that it moved to. A local's own storage ends with the local, not with the last
    // pointer that leads to it (SPEC 15.6).
    [Theory]
    [InlineData("let r = lend(a@uniq)\n    put(r@follow@uniq, k@ref)", "r@follow@follow")]
    [InlineData("let r = lend(a@uniq)\n    let q = r@move\n    put(q@follow@uniq, k@ref)", "q@follow@follow")]
    [InlineData("a = k@ref\n    do\n        let p = a@uniq\n        let q = p@follow@uniq", "a@follow")]
    public void AStorageEndsWithTheLastHolderThatHasIt(string body, string used)
        => Assert.Equal(
            "ComparisonLoanConflict_Kd k = 5",
            Records(
                "func lend(slot: uniq/(ref/i32 during a) during s) -> uniq/(ref/i32 during a) during s => slot\n" +
                "func put(slot: uniq/(ref/i32 during a), t: ref/i32 during a) => slot@follow = t\n" +
                "public func main()\n    let one: i32 = 1\n    var k: i32 = 2\n    var a = one@ref\n    " + body +
                "\n    k = 5\n    Console.writeLine(\"\\(" + used + ")\")\n"));

    // The pre-pass is linear in a body's whole stores of one pointer, in the holders that lead to one storage, one from the other, in a Type's
    // exclusive positions (whose holder has no Loan here: N live Loans cost A5's checks N × N) and in a chain of calls. The webs carry each local
    // that several stores fill over each block, as the dataflow carries its slots, so N such locals in N branches cost N × N (`dense`), and so
    // do an Array literal's N Loans.
    [Theory]
    [InlineData("", "    var p = a@uniq\n«N:    p = a@uniq\n»    p@follow = x@ref\n", false)]
    [InlineData("", "    let q0 = a@uniq\n«N:    let q{1} = q{0}@move\n»    use(x)\n", false)]
    [InlineData(", t: («N:uniq/(ref/i32 during k) during k, »i32)", "    let u = t@move\n    let v = u@move\n    use(v.0@follow)\n", false)]
    [InlineData("", "    let r0 = a@uniq\n«N:    let r{1} = lend(r{0}@move)\n»    use(x)\n", false)]
    [InlineData("", "«N:    var a{0} = x@ref\n    var p{0} = a{0}@uniq\n    if flag\n        p{0} = a{0}@uniq\n»    use(p0@follow)\n", true)]
    [InlineData("", "«N:    var a{0} = x@ref\n»    let t: Array<ref/(ref/i32)> = [«N:a{0}@ref, »a@ref]\n    use(x)\n", true)]
    [InlineData("", "«N:    var a{0} = x@ref\n»    let t: Array<uniq/(ref/i32)> = [«N:a{0}@uniq, »a@uniq]\n    use(x)\n", true)]
    public void ThePositionsOfABodyAreFoundInBoundedWork(string parameters, string body, bool dense)
    {
        var source = $"{PositionShapes}func f(flag: bool{parameters})\n    let x: i32 = 1\n    var a = x@ref\n{body}public func main() => ()\n";
        var work = new[] { 32, 64, 128 }.Select(n => Measured(Expand(source, n, n)).Work).ToArray();
        output.WriteLine($"N 32, 64, 128: work {string.Join(", ", work)}");
        Assert.True(Grows(work, dense ? 5 : 2.5), $"work {string.Join(", ", work)}");
    }

    // What each location does with the Loans of the positions: those that stand at each of f's named locals before the line marked `//!`.
    [Theory]
    // A value takes the Loans of the position that it is read at, a Borrow its own; a whole store and a Move begin the local anew. Behind a borrow
    // stands what the storage that it leads to has, whichever holder has moved.
    [InlineData("", "let r = a@ref\n    use(r) //!", "a.0: one; b.0: one; r.0: a; r.1: one")]
    [InlineData("", "let t = (a, k@ref)\n    use(t) //!", "a.0: one; b.0: one; t.0: one; t.1: k")]
    [InlineData("", "let t = (a, k@ref)\n    let u = t\n    use(a) //!", "a.0: one; b.0: one; t.0: k one; t.1: k one; u.0: k one; u.1: k one")]
    [InlineData("", "a = k@ref\n    use(a) //!", "a.0: k; b.0: one")]
    [InlineData("", "let r = a@move\n    a = k@ref\n    use(r) //!", "a.0: k; b.0: one; r.0: one")]
    [InlineData("", "var p = a@uniq\n    let q = p@move\n    use(q) //!", "a.0: one; b.0: one; p.1: one; q.0: a; q.1: one")]
    [InlineData("", "a = if flag => k@ref else => b\n    use(a) //!", "a.0: k one; b.0: one")]
    [InlineData("", "while flag\n        a = b\n        b = k@ref\n    use(a) //!", "a.0: k one; b.0: k one")]

    // A store through an exclusive layer comes to each storage that it may lead to, one into a part or a choice ends none of what was there.
    [InlineData("", "let p = a@uniq\n    p@follow = k@ref\n    use(a) //!", "a.0: k one; b.0: one; p.0: a; p.1: k one")]
    [InlineData("", "let p = if flag => a@uniq else => b@uniq\n    p@follow = k@ref\n    use(a) //!", "a.0: k one; b.0: k one; p.0: a b; p.1: k one")]
    [InlineData("", "a = k@ref\n    let p = if flag => a@uniq else => b@uniq\n    use(p@follow) //!", "a.0: k; b.0: one; p.0: a b; p.1: k one")]
    // Of a holder that is lent exclusively or that a call takes, each position has its own; of one that is only copied, all have one.
    [InlineData("", "var t = (a, b)\n    let p = t.0@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: one; b.0: one; t.0: k one; t.1: one; p.0: t*; p.1: k one")]
    [InlineData("", "var t = (a@uniq, 0)\n    t.0 = b@uniq\n    use(t.1) //!", "a.0: one; b.0: one; t.0: a b; t.1: one")]

    // What goes through a holder after a store into it, or into what it leads to, comes to the storage of the value that was stored.
    [InlineData("", "var t = (a@uniq, 0)\n    t.0 = b@uniq\n    t.0@follow = k@ref\n    use(a) //!", "a.0: k one; b.0: k one; t.0: a b; t.1: k one")]
    [InlineData("", "var p = a@uniq\n    let q = p@uniq\n    q@follow = b@uniq\n    p@follow = k@ref\n    use(a) //!", "a.0: k one; b.0: k one; p.0: a b; p.1: k one; q.0: p; q.1: a b; q.2: k one")]
    [InlineData("", "var p = a@uniq\n    let q = p@uniq\n    let r = q@move\n    r@follow = b@uniq\n    r@follow@follow = k@ref\n    use(a) //!", "a.0: k one; b.0: k one; p.0: a b; p.1: k one; q.1: a b; q.2: k one; r.0: p; r.1: a b; r.2: k one")]
    [InlineData("", "match Pointers.Two(a@uniq, b@uniq)\n        .Two(let p, let q) => p@follow = k@ref\n        .None => ()\n    use(a) //!", "a.0: a b k one; b.0: a b k one")]

    // A choice relates neither storage to the other: what was in the one is in neither once it has a new value.
    [InlineData("", "b = k@ref\n    do\n        let p = if flag => a@uniq else => b@uniq\n        use(p@follow)\n    b = one@ref\n    use(a) //!", "a.0: one; b.0: one; p.1: one")]

    // A parameter's storage is the caller's: what enters it stays, at a Field's meet too, and a local that a name bounds keeps its own Loans alone.
    [InlineData("t: uniq/Duo{q} during z, y: uniq/i32 during (q.a and q.b)", "do\n        let u = t@follow.r@uniq\n        u@follow = y@follow@ref\n    use(a) //!", "t.1: y*; t.2: y*; a.0: one; b.0: one; u.1: y*")]
    [InlineData("x: uniq/(ref/i32 during j), y: uniq/i32 during j", "let r: ref/i32 during j = y@follow@ref\n    use(r) //!", "a.0: one; b.0: one; r.0: y*")]
    [InlineData("x: uniq/(ref/i32 during j), y: uniq/i32 during j", "x@follow = y@follow@ref\n    use(a) //!", "x.1: y*; a.0: one; b.0: one")]
    [InlineData("x: ref/i32 during j, y: uniq/i32 during j", "var r: ref/i32 during j = y@follow@ref\n    use(r)\n    r = x\n    use(r) //!", "a.0: one; b.0: one")]

    // A call: what comes to an exit from another place, by the callee's names; a Loan of `a` to a itself, where one name stands at both places.
    [InlineData("", "let e = Ed.init(a@uniq)\n    use(b) //!", "a.0: a one; b.0: one; e.0: a one")]
    [InlineData("", "let r = same(a@ref)\n    use(b) //!", "a.0: one; b.0: one; r.0: a one")]
    [InlineData("", "let r = lend(a@uniq)\n    use(b) //!", "a.0: one; b.0: one; r.0: a one; r.1: one")]
    [InlineData("", "var left: Array<ref/i32> = [one@ref]\n    var right: Array<ref/i32> = [k@ref]\n    let p = if flag => left@uniq else => right@uniq\n    p@follow.append(b)\n    use(p@follow.length) //!", "a.0: one; b.0: one; left.0: one; right.0: k one; p.0: left right; p.1: k one")]
    [InlineData("", "var t = Duo.init(one@ref, one@ref)\n    do\n        let u = t.r@uniq\n        u@follow = k@ref\n    use(a) //!", "a.0: one; b.0: one; t.0: k one; t.1: k one; u.1: k one")]

    // What a call ties lasts: what enters one storage later enters the other, through a value that has moved on and between two places of one result
    // too. A `drop` is a call of its body: what stands at self's one name comes to the storage that the other leads to.
    [InlineData("", "let e = Ed.init(a@uniq)\n    e.p@follow = k@ref\n    use(b) //!", "a.0: a k one; b.0: one; e.0: a k one")]
    [InlineData("", "let r = two(a@uniq, b@uniq)\n    r.0@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: k one; r.0: a b one; r.1: k one")]
    [InlineData("", "let r = lend(a@uniq)\n    let q = lend(r@move)\n    q@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: one; q.0: a one; q.1: k one")]
    [InlineData("", "let q = lend(lend(a@uniq))\n    q@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: one; q.0: a one; q.1: k one")]
    [InlineData("", "var r = lend(a@uniq)\n    while flag\n        r = lend(r@move)\n    r@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: one; r.0: a one; r.1: k one")]
    [InlineData("", "do\n        var x = Fin.init(a@uniq, one@ref)\n        x.q = k@ref\n    use(a) //!", "a.0: a k one; b.0: one")]
    [InlineData("", "do\n        var e = Late.init(b@uniq, one@ref)\n        e.p = a@uniq\n        e.r = k@ref\n    use(a) //!", "a.0: k one; b.0: k one")]

    // What a `drop` relates its value's giver has tied, and it lasts after the value: a payload out of a call's result, a Field moved out, a base part
    // (an erased part is Owned, SPEC 15.2.3); what `d.b` is given after the `init` reaches what `d.a` was given through `d` alone, which is dead
    // (`uniq/(ref/i32 during x) during m` is formed with `x outlives m`, so what is in x is in m too).
    [InlineData("", "do\n        let x = Both.init(a@uniq, b@uniq)\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "match make(a@uniq, b@uniq)\n        .Some(let y) => ()\n        .None => ()\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "do\n        let x = Cup.init(Both.init(a@uniq, b@uniq))\n        let y = x.item@move\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "do\n        let x = Over.init(a@uniq, b@uniq)\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "var c = one@ref\n    var p1 = a@uniq\n    var p2 = b@uniq\n    var p3 = c@uniq\n    do\n        var d = Deep.init(p1@uniq, p2@uniq)\n        d.b = p3@uniq\n    p1@follow = k@ref\n    use(c) //!", "a.0: k one; b.0: k one; c.0: k one; p1.0: a b c k one; p1.1: k one; p2.0: a b c k one; p2.1: k one; p3.0: a b c k one; p3.1: k one")]

    // Two places that were equal before a call both move away in it: what it gives for the one is equal to what it gives for the other.
    [InlineData("", "let r = give(two(a@uniq, b@uniq))\n    r.0@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: k one; r.0: a b one; r.1: k one")]
    [InlineData("", "let t = (lend(a@uniq), lend(b@uniq))\n    Kimi.Intrinsics.swap(t.0@follow@uniq, t.1@follow@uniq)\n    let y = give(give(t@move))\n    y.0@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: k one; y.0: a one; y.1: k one; y.2: b one; y.3: k one")]

    // A reference taken out of raw memory has no place where a Loan stands: a call ties nothing with it.
    [InlineData("", "var c = one@ref\n    var d = one@ref\n    Kimi.Intrinsics.swap(c@uniq, d@uniq)\n    var q = b@uniq\n    let p = q@raw\n    unsafe => Kimi.Intrinsics.swap(a@uniq, (*p)@move)\n    use(a) //!", "a.0: one; b.0: one; c.0: one; d.0: one; q.0: b; q.1: one")]

    // A Tuple that is lent in part has two slots, and so has a copy of it that a call takes.
    [InlineData("", "var t = (a, b)\n    do\n        let p = t.1@uniq\n        p@follow = k@ref\n    let u = t\n    use(u) //!", "a.0: one; b.0: one; t.0: one; t.1: k one; p.1: k one; u.0: one; u.1: k one")]
    public void ALocationCarriesTheLoansOfEachPosition(string parameters, string body, string expected)
    {
        var found = LentBefore($"func f(flag: bool{(parameters.Length > 0 ? ", " + parameters : string.Empty)})\n    let one: i32 = 1\n    var k: i32 = 2\n    var a = one@ref\n    var b = one@ref\n    {body}\n    use(b)\n");
        output.WriteLine(found);
        Assert.Equal(expected, found);
    }

    // A Field whose Type names an Origin that is not declared is Binding's error: the Loans of a body that reads it have no record of their own.
    [Fact]
    public void AFieldAtAnUndeclaredOriginIsReadLikeAnother()
    {
        var fielded = RetentionTest.Fielded.Replace("MISSING", "C{x}\n        origin x.s == zz", StringComparison.Ordinal);
        const string Probe = "func probe(d: ref/D)\n    var v = 1\n    let r = v@ref\n    let c = d@follow.h@ref\n    let e = r\n";
        Assert.Equal(string.Empty, CallRecords(fielded + Probe, complete: false));
    }

    // Where k's Loan is after it entered a: a relation holds from its operation on, along each path that comes there and along no two that differ,
    // until the whole local receives a value.
    [Theory]
    [InlineData("Kimi.Intrinsics.swap(a@uniq, b@uniq)", "a.0: k one; b.0: k one; c.0: one")]
    [InlineData("Kimi.Intrinsics.swap(a@uniq, b@uniq)\n    a = one@ref", "a.0: k one; b.0: one; c.0: one")]
    [InlineData("Kimi.Intrinsics.swap(a@uniq, b@uniq)\n    Kimi.Intrinsics.swap(b@uniq, c@uniq)\n    b = one@ref", "a.0: k one; b.0: one; c.0: k one")]
    [InlineData("if flag => Kimi.Intrinsics.swap(a@uniq, b@uniq)\n    else => Kimi.Intrinsics.swap(b@uniq, c@uniq)", "a.0: k one; b.0: k one; c.0: one")]
    [InlineData("while flag\n        if flag => Kimi.Intrinsics.swap(a@uniq, b@uniq)\n        else => Kimi.Intrinsics.swap(b@uniq, c@uniq)", "a.0: k one; b.0: k one; c.0: k one")]
    [InlineData("do\n        let q = if flag => a@uniq else => b@uniq\n        Kimi.Intrinsics.swap(q@move, c@uniq)", "a.0: k one; b.0: one; c.0: k one; q.1: k one")]

    // A value that goes into a place which keeps its Origins: a part, an element. A Tuple has Origins for each.
    [InlineData("do\n        var e = Link.init(a@uniq)\n        e.p = b@uniq", "a.0: k one; b.0: k one; c.0: one")]
    [InlineData("do\n        let xs = [a@uniq, b@uniq]\n        use(xs.length)", "a.0: k one; b.0: k one; c.0: one; xs.1: k one")]
    [InlineData("do\n        let t = (a@uniq, b@uniq)\n        use(t.0@follow)", "a.0: k one; b.0: one; c.0: one; t.1: k one; t.3: one")]
    public void ARelationLasts(string body, string expected)
    {
        var found = LentBefore($"func f(flag: bool)\n    let one: i32 = 1\n    var k: i32 = 2\n    var a = one@ref\n    var b = one@ref\n    var c = one@ref\n    {body}\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!\n    use(b)\n    use(c)\n");
        output.WriteLine(found);
        Assert.Equal(expected + "; p.0: a; p.1: k one", found);
    }

    // A body whose calls and values have one exclusive place each has no entry for a relation; one call with two has.
    [Theory]
    [InlineData("xs.append(k@ref)\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow)", false)]
    [InlineData("xs.append(k@ref)\n    Kimi.Intrinsics.swap(a@uniq, b@uniq)", true)]
    public void ABodyWithoutARelationHasNoEntryForOne(string body, bool relating)
    {
        var c = MirBuildTest.Compile($"{PositionShapes}func f(flag: bool)\n    let one: i32 = 1\n    let k: i32 = 2\n    var a = one@ref\n    var b = one@ref\n    var xs = [one@ref]\n    {body}\n    use(b)\npublic func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(c.Binding.Issues);
        var stratum = new Stratum(c.Types);
        stratum.Run(program, Body(program, "f"), () => Assert.Equal(relating, stratum.Borrows.Relating));
    }

    // What relations cost, in the steps of the carrying at N and 2N: separate pairs are linear; a chain of N locals is N relations of up to N each.
    // The slots that an ending of a Loan walks are not among them (Work counts them): N endings over N live holders are N x N, with a relation or
    // without one (PLAN, an open issue).
    [Theory]
    [InlineData("pairs", 2.2, "«N:    var p{0} = one@ref\n    var q{0} = one@ref\n»«N:    Kimi.Intrinsics.swap(p{0}@uniq, q{0}@uniq)\n    let s{0} = p{0}@uniq\n    s{0}@follow = k@ref\n»")]
    [InlineData("chain", 4.4, "«N:    var p{0} = one@ref\n»    var p@N = one@ref\n«N:    Kimi.Intrinsics.swap(p{0}@uniq, p{1}@uniq)\n»")]
    public void RelationsCostWhatTheyJoin(string shape, double factor, string body)
    {
        long[] work = [.. new[] { 16, 32 }.Select(Carried)];
        output.WriteLine($"{shape}, N 16, 32: {string.Join(", ", work)}, {(double)work[1] / work[0]:F2} times");
        Assert.True(work[1] <= factor * work[0], $"{shape}: {string.Join(", ", work)}");

        long Carried(int n)
        {
            var c = MirBuildTest.Compile($"func f(flag: bool)\n    let one: i32 = 1\n    let k: i32 = 2\n{Expand(body, n, 0).Replace("@N", n.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)}\npublic func main() => ()\n");
            var program = c.BuildMir();
            Assert.Empty(program.Findings);
            Assert.Empty(c.Binding.Issues);
            var stratum = new Stratum(c.Types);
            stratum.Run(program, Body(program, "f"), () => Assert.True(stratum.Borrows.Relating));
            return stratum.Borrows.CarryingWork;
        }
    }

    // The Places of the Loans at each position of f's named locals, `*` for a part of one or what it leads to, before the line of `source` that is marked `//!`.
    private static string LentBefore(string source)
    {
        var text = PositionShapes + source + "public func main() => ()\n";
        var end = text.IndexOf("//!", StringComparison.Ordinal);
        var start = text.LastIndexOf('\n', end);
        var c = MirBuildTest.Compile(text);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(c.Binding.Issues);
        var body = Body(program, "f");
        var stratum = new Stratum(c.Types);
        var found = new List<string>();
        stratum.Run(program, body, () => stratum.Borrows.CarrySlots(location =>
        {
            if (found.Count == 0 && c.SyntaxOf(body.Subject(SourceAt(location))).Span.Start is var at && at > start && at < end)
            {
                found.Add(string.Join("; ", Enumerable.Range(0, body.Locals.Length).Where(x => body.Locals[x].Name is not null)
                    .SelectMany(x => Enumerable.Range(0, c.Types.Positions(stratum.TypeOf(body, x)).Length).Select(i => (x, i, Lent: Names(stratum.Borrows.LentAt(x, i)))))
                    .Where(static x => x.Lent.Length > 0).Select(x => $"{body.Locals[x.x].Name}.{x.i}: {x.Lent}")));
            }
        }));
        return Assert.Single(found);

        SourceInfo SourceAt(int location) => location < body.Statements.Length ? body.Statements[location].Source : body.Blocks[location - body.Statements.Length].Terminator.Source;

        string Names(MirPlace[] places) => string.Join(' ', places.Select(x => (body.Locals[x.Root].Name ?? $"_{x.Root}") + (x.Projection != 0 ? "*" : string.Empty)).Distinct().Order(StringComparer.Ordinal));
    }

    // The slots of each position of the named locals of `f`, in order, for each view: a local's position by its name and number, E, and the slots
    // that groups have of their own by number, `*` where another holder, a temp among them, has the group too.
    private static string Reached(string source)
    {
        var c = MirBuildTest.Compile(PositionShapes + source + "public func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(c.Binding.Issues);
        var body = Body(program, "f");
        var stratum = new Stratum(c.Types);
        var views = new List<string>();
        stratum.Run(program, body, () =>
        {
            var (names, own) = (new Dictionary<int, string> { [0] = "E" }, 0);
            var locals = Enumerable.Range(0, body.Locals.Length).Where(x => Count(x) > 0).ToArray();
            foreach (var (local, i) in locals.SelectMany(x => Enumerable.Range(0, Count(x)).Select(i => (x, i))))
            {
                if (!c.Types.Positions(stratum.TypeOf(body, local))[i].Exclusive && stratum.Borrows.Reaching(local, i) is [var slot])
                {
                    names.TryAdd(slot, $"{body.Locals[local].Name ?? $"_{local}"}.{i}"); // One slot for several has the first one's name.
                }
            }

            views.Add(string.Join("; ", locals.Where(x => body.Locals[x].Name is not null).Select(x => $"{body.Locals[x].Name}: " + string.Join(
                " | ", Enumerable.Range(0, Count(x)).Select(i => string.Join(' ', stratum.Borrows.Reaching(x, i).ToArray().Select(Name).Order(StringComparer.Ordinal)))))));

            string Name(int slot)
            {
                if (!names.TryGetValue(slot, out var name))
                {
                    names.Add(slot, name = $"#{++own}" + (stratum.Borrows.HasOthers(slot) ? "*" : string.Empty));
                }

                return name;
            }
        });
        return string.Join(" // ", views);

        int Count(int local) => c.Types.Positions(stratum.TypeOf(body, local)).Length;
    }
}
