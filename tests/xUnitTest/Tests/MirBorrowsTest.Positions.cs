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
        struct Ed {origin e}
            public var p: uniq{e}/ref{e}/i32
            public init(p: uniq{e}/ref{e}/i32) => self.p = p
        struct Cup<T>
            public var item: T
            public init(item: T) => self.item = item@move
        open struct Root<T>
            public var item: T
            public init(item: T) => self.item = item@move
        struct Leaf<T>: Root<T>
            public init(item: T): base(item@move) => ()
        struct Duo {origin a, origin b}
            public var x: ref{a}/i32
            public var y: ref{b}/i32
            public var r: ref{a and b}/i32
            public init(x: ref{a}/i32, y: ref{b}/i32)
                self.x = x
                self.y = y
                self.r = x
        struct Link {origin s, origin c}
            c outlives s
            public var p: uniq{s}/ref{c}/i32
            public init(p: uniq{s}/ref{c}/i32) => self.p = p
        struct Fin {origin e, origin g}
            g outlives e
            public var p: uniq{e}/ref{e}/i32
            public var q: ref{g}/i32
            public init(p: uniq{e}/ref{e}/i32, q: ref{g}/i32)
                self.p = p
                self.q = q
            drop => self.p@follow = self.q
        struct Late {origin x, origin y, origin l}
            y outlives x
            public var p: uniq{l}/ref{x}/i32
            public var r: ref{y}/i32
            public init(p: uniq{l}/ref{x}/i32, r: ref{y}/i32)
                self.p = p
                self.r = r
            drop => self.p@follow = self.r
        open struct Both {origin e, origin f}
            e outlives f
            f outlives e
            public var p: uniq{e}/ref{e}/i32
            public var q: uniq{f}/ref{f}/i32
            public init(p: uniq{e}/ref{e}/i32, q: uniq{f}/ref{f}/i32)
                self.p = p
                self.q = q
            drop => self.p@follow@swap(self.q@follow@uniq)
        struct Over {origin e, origin f}: Both{e: e, f: f}
            e outlives f
            f outlives e
            public init(p: uniq{e}/ref{e}/i32, q: uniq{f}/ref{f}/i32): base(p, q) => ()
        struct Deep {origin x, origin m, origin l}
            public var a: uniq{l}/uniq{m}/ref{x}/i32
            public var b: uniq{l}/uniq{m}/ref{x}/i32
            public init(a: uniq{l}/uniq{m}/ref{x}/i32, b: uniq{l}/uniq{m}/ref{x}/i32)
                self.a = a
                self.b = b
            drop => self.a@follow@swap(self.b@follow@uniq)
        func make(p: uniq{origin e}/ref{e}/i32, q: uniq{origin f}/ref{f}/i32) -> Option<Both{e: e, f: f}>
            return .Some(Both.init(p, q))
        enum Pointers {origin e}
            Two(uniq{e}/ref{e}/i32, uniq{e}/ref{e}/i32)
            None
        func lend(slot: uniq{origin s}/ref{origin a}/i32) -> uniq{s}/ref{a}/i32 => slot
        func two<T>(h: uniq{origin m}/T, i: uniq{m}/T) -> (uniq{m}/T, uniq{m}/T) => (h@move, i@move)
        func same(slot: ref{origin a}/ref{a}/i32) -> ref{a}/i32 => slot@follow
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
                "struct Row {origin w, origin v}\n    w outlives v\n    public var s: ref{w}/i32\n    public var n: Option<uniq{v}/ref{w}/i32>\n" +
                "    public init(s: ref{w}/i32)\n        self.s = s\n        self.n = .None\n" +
                "func knot(r: uniq{origin w}/ref{w}/i32, t: ref{w}/i32) => r@follow = t\nfunc see<T>(t: ref/T) -> i32 => 1\n" +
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
    [InlineData("", "x: obj/Leaf<ref{static}/i32>", "let p = x@move@obj/Root<ref{static}/i32>\n    let q = a@ref", "x: #1*; p: #1*; q: q.0 | q.1")]

    // Below one exclusive layer the taker leads to what its givers lead to, and they to their own alone: a choice, three in a row, two round a loop.
    [InlineData("", "", "let p = a@uniq\n    let q = b@uniq\n    let r = if flag => p@follow@uniq else => q@follow@uniq", "p: p.0 | a.0; q: q.0 | b.0; r: r.0 | a.0 b.0")]
    [InlineData("", "", "let p = lend(a@uniq)\n    let q = lend(b@uniq)\n    let r = if flag => p@follow@uniq else => q@follow@uniq", "p: p.0 | #1*; q: q.0 | #2*; r: r.0 | #1* #2*")]
    [InlineData("", "", "var c = one@ref\n    var d = one@ref\n    let p = if flag => a@uniq else => b@uniq\n    let q = if flag => p@follow@uniq else => c@uniq\n    let r = if flag => q@follow@uniq else => d@uniq", "c: c.0; d: d.0; p: p.0 | a.0 b.0; q: q.0 | a.0 b.0 c.0; r: r.0 | a.0 b.0 c.0 d.0")]
    [InlineData("", "", "var p = a@uniq\n    var q = b@uniq\n    while flag\n        let t = if flag => p@follow@uniq else => q@follow@uniq\n        q = if flag => p@follow@uniq else => q@follow@uniq\n        p = t@move", "p: p.0 | a.0 b.0; q: q.0 | a.0 b.0; t: t.0 | a.0 b.0")]

    // Below two they are one: what a value moved on leads to is what the local that was borrowed leads to.
    [InlineData("", "", "var p = a@uniq\n    let q = p@uniq\n    let r = q@move\n    r@follow = b@uniq", "p: p.0 | #1* a.0; q: q.0 | p.0 | #1* a.0; r: r.0 | p.0 | #1* a.0")]
    [InlineData("", "", "var p = Ed.init(a@uniq)\n    var q = Ed.init(b@uniq)\n    let r = if flag => p@uniq else => q@uniq", "p: #1*; q: #1*; r: r.0 | #1*")]

    // A parameter: E, but at a storage of its own.
    [InlineData("", "x: uniq/ref{origin k}/i32", "let p = a@uniq\n    let q = x@follow@uniq", "x: x.0 | E; p: p.0 | a.0; q: q.0 | E")]
    [InlineData("", "x: uniq/ref{origin k}/i32", "let p = if flag => a@uniq else => x@follow@uniq", "x: x.0 | E; p: p.0 | E a.0")]
    [InlineData("", "x: ref/ref{origin k}/i32", "let p = x@follow\n    let q = a@ref", "x: x.0 | x.1; p: p.0; q: q.0 | q.1")]
    [InlineData("", "x: Ed", "let p = x@move\n    let q = a@ref", "x: E; p: E; q: q.0 | q.1")]
    [InlineData("", "x: obj/Cup<ref{origin k}/i32>", "let p = x@move\n    let q = a@ref", "x: #1*; p: #1*; q: q.0 | q.1")]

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
    [InlineData("", "x: raw/ref{origin k}/i32", "unsafe\n        let p = (*x)@uniq\n        use(p@follow)", "p: p.0 | #1")]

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
            func pick(a: uniq{origin p}/Array<ref{origin x}/i32>, b: uniq{origin q}/Array<ref{origin y}/i32>, c: bool) -> i32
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
    [InlineData("var t = (q@ref, y@ref)\n    t.0@swap(t.1@uniq)\n    let e = t.0", "e@follow", true)]
    [InlineData("var t = (q@ref, y@ref)\n    for i in 0..1\n        t = (t.1, t.0)\n    let e = t.0", "e@follow", true)]
    [InlineData("let t = both(y@ref, q@ref)\n    let e = t.1", "e@follow", true)]
    public void APartCarriesByItsOwnType(string body, string read, bool conflicts)
        => Assert.Equal(
            conflicts ? "ComparisonLoanConflict_Kd y = 5" : string.Empty,
            Records(
                "struct Pair {origin a, origin b}\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n" +
                "    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n" +
                "struct Guard {origin s}\n    let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n    drop\n        Console.writeLine(\"\\(self.r@follow)\")\n" +
                "func put(h: uniq/ref{origin b}/i32, x: (ref{origin a}/i32, ref{b}/i32), z: ref{b}/i32) => h@follow = z\n" +
                "func tie(h: uniq/ref{origin b}/i32, x: (ref{origin a}/i32, ref{b}/i32), z: ref{b}/i32)\n    a outlives b\n    h@follow = z\n" +
                "func pick(x: ref{origin s}/i32, y: ref{origin t}/i32) -> Result<ref{s}/i32, ref{t}/i32> => .Err(y)\nfunc same<T>(x: T) -> T => x@move\n" +
                "func both(x: ref{origin a}/i32, y: ref{origin b}/i32) -> (ref{a}/i32, ref{b}/i32)\n    a outlives b\n    return (x, x)\n" +
                "func f(flag: bool) -> i32\n    let q: i32 = 3\n    var y: i32 = 7\n    " + body + "\n    y = 5\n    return " + read + "\npublic func main() => ()\n"));

    // SPEC 15.1.3, 15.6 (PLAN G3048): a component, a Field or an element at a constant index is used alone, so a Loan that only another part has is not
    // live by that use; a Tuple or a fixed array is used as its parts, and a struct carries its slots and Type arguments itself. Each form that is
    // accepted stands beside one that reads what was written. The first five are refused before the parts were told apart too, and must stay so.
    [Theory]
    [InlineData("var k = Keep<ref/i32>.init(o@ref)\nk.push(x@ref)\nx = 9\nk.tag = 1\nshow(k.get())", "x = 9")] // Its slot is read through the raw Field, which shows no Loan: a struct carries its Type arguments itself.
    [InlineData("var k = Keep<ref/i32>.init(o@ref)\ndo\n    let z = 7\n    k.push(z@ref)\nk.tag = 1\nshow(k.get())", "let z = 7")]
    [InlineData("var k = Keep<ref/i32>.init(o@ref)\nk.push(x@ref)\nx = 9\nk.last = o@ref\nshow(k.get())", "x = 9")] // The one Field of the Type argument is replaced, and the slot is not.
    [InlineData("var t = ([x@uniq], 5)\ndo\n    let r = t.0@uniq\n    r@follow[0]@follow += 1\nx = 9\nput(t.0[0]@follow)", "x = 9")] // The storage that r wrote through lasts as long as a part of t.
    [InlineData("let t = (o@ref, x@ref)\npair(t)\nx = 9\nshow(t.1)", "x = 9")]
    [InlineData("var t = ([x@uniq], 5)\ndo\n    let r = t.0@uniq\n    r@follow[0]@follow += 1\nx = 9\nput(t.1)", "")]
    [InlineData("let t = (o@ref, x@ref)\npair(t)\nx = 9\nshow(t.0)", "")]
    [InlineData("let t = (x@ref, 5)\nx = 9\nput(t.1)", "")]
    [InlineData("let t = (x@ref, 5)\nx = 9\nshow(t.0)", "x = 9")]
    [InlineData("let t = ((x@ref, o@ref), 5)\nx = 9\nshow(t.0.1)", "")]
    [InlineData("let t = ((x@ref, o@ref), 5)\nx = 9\nlet u = t.0", "x = 9")]
    [InlineData("let h = Hold.init(x@ref, 5)\nx = 9\nput(h.n)", "")]
    [InlineData("let h = Hold.init(x@ref, 5)\nx = 9\nshow(h.l)", "x = 9")]
    [InlineData("let h = Hold.init(x@ref, 5)\nx = 9\nlet u = h@move", "x = 9")] // A whole struct.
    [InlineData("let h = Hold.init(x@ref, 5)@obj\nx = 9\nput(h.n)", "")] // SPEC 3.4.1: an object is its handle's own.
    [InlineData("let h = Hold.init(x@ref, 5)@obj\nx = 9\nshow(h.l)", "x = 9")]
    [InlineData("let t = [2 of (x@ref, 5)]\nx = 9\nput(t[1].1)", "")]
    [InlineData("let t: [2 of ref/i32] = [x@ref, o@ref]\nx = 9\nshow(t[1])", "x = 9")] // The elements have one Origin, which has both Loans.
    [InlineData("let t: [2 of ref/i32] = [x@ref, o@ref]\nx = 9\nshow(t[i])", "x = 9")] // Any other index uses the whole value.
    [InlineData("var t: [2 of ref/i32] = [x@ref, o@ref]\nx = 9\nt[i] = o@ref", "x = 9")] // Written, too: its length is read.
    [InlineData("let t = (x@ref, 5)\nlet r = t@ref\nx = 9\nput(r@follow.1)", "x = 9")] // A borrow uses the value that it borrows.
    [InlineData("var t = (x@ref, 5)\nx = 9\nt.0 = o@ref\nlet u = t", "")] // The value that the write ends is used no more.
    [InlineData("var t = (x@ref, 5)\nx = 9\nt.1 = 6\nlet u = t", "x = 9")]
    [InlineData("var t = (x@ref, 5)\nwhile flag\n    x = 9\n    t.0 = x@ref\n    show(t.0)", "")]
    [InlineData("var t = (x@ref, 5)\nwhile flag\n    x = 9\n    show(t.0)\n    t.0 = x@ref", "x = 9")]
    public void APartIsUsedAlone(string body, string expected)
        => Assert.Equal(
            expected.Length == 0 ? [] : [$"parts: {expected}"],
            Problems(
                "struct Hold {origin a}\n    public let l: ref{a}/i32\n    public let n: i32\n    public init(l: ref{a}/i32, n: i32)\n        self.l = l\n        self.n = n\n" +
                "struct Keep<T>\n    let data: raw/T\n    public var tag: i32 = 0\n    public var last: T\n    public init(last: T)\n        unsafe => self.data = Raw.allocate<T>(1)\n        self.last = last@move\n" +
                "    public func push(self: uniq/Self, value: T)\n        unsafe => Raw.initialize(self.data, value@move)\n    public func get(self: ref/Self) -> ref/T\n        unsafe => return self.data[0]@ref\n" +
                "func show(r: ref/i32) => ()\nfunc put(n: i32) => ()\nfunc pair(t: (ref/i32, ref/i32)) => ()\n" +
                "func parts(flag: bool, i: isize)\n    let o = 1\n    var x = 7\n" + string.Concat(body.Split('\n').Select(static line => $"    {line}\n"))));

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
                "func lend(slot: uniq{origin s}/ref{origin a}/i32) -> uniq{s}/ref{a}/i32 => slot\n" +
                "func put(slot: uniq/ref{origin a}/i32, t: ref{a}/i32) => slot@follow = t\n" +
                "public func main()\n    let one: i32 = 1\n    var k: i32 = 2\n    var a = one@ref\n    " + body +
                "\n    k = 5\n    Console.writeLine(\"\\(" + used + ")\")\n"));

    // The pre-pass is linear in a body's whole stores of one pointer, in the holders that lead to one storage, one from the other, in a Type's
    // exclusive positions (whose holder has no Loan here: N live Loans cost A5's checks N × N) and in a chain of calls. The webs carry each local
    // that several stores fill over each block, as the dataflow carries its slots, so N such locals in N branches cost N × N (`dense`), and so
    // do an Array literal's N Loans.
    [Theory]
    [InlineData("", "    var p = a@uniq\n«N:    p = a@uniq\n»    p@follow = x@ref\n", false)]
    [InlineData("", "    let q0 = a@uniq\n«N:    let q{1} = q{0}@move\n»    use(x)\n", false)]
    [InlineData(", t: (uniq{origin k}/ref{k}/i32, «N:uniq{{k}}/ref{{k}}/i32, »i32)", "    let u = t@move\n    let v = u@move\n    use(v.0@follow)\n", false)]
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
    [InlineData("t: uniq{origin z}/Duo{a: origin qA, b: origin qB}, y: uniq{qA and qB}/i32", "do\n        let u = t@follow.r@uniq\n        u@follow = y@follow@ref\n    use(a) //!", "t.1: y*; t.2: y*; a.0: one; b.0: one; u.1: y*")]
    [InlineData("x: uniq/ref{origin j}/i32, y: uniq{j}/i32", "let r: ref{j}/i32 = y@follow@ref\n    use(r) //!", "a.0: one; b.0: one; r.0: y*")]
    [InlineData("x: uniq/ref{origin j}/i32, y: uniq{j}/i32", "x@follow = y@follow@ref\n    use(a) //!", "x.1: y*; a.0: one; b.0: one")]
    [InlineData("x: ref{origin j}/i32, y: uniq{j}/i32", "var r: ref{j}/i32 = y@follow@ref\n    use(r)\n    r = x\n    use(r) //!", "a.0: one; b.0: one")]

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
    // (`uniq{m}/ref{x}/i32` is formed with `x outlives m`, so what is in x is in m too).
    [InlineData("", "do\n        let x = Both.init(a@uniq, b@uniq)\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "match make(a@uniq, b@uniq)\n        .Some(let y) => ()\n        .None => ()\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "do\n        let x = Cup.init(Both.init(a@uniq, b@uniq))\n        let y = x.item@move\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "do\n        let x = Over.init(a@uniq, b@uniq)\n    let p = a@uniq\n    p@follow = k@ref\n    use(p@follow) //!", "a.0: a b k one; b.0: a b k one; p.0: a; p.1: a b k one")]
    [InlineData("", "var c = one@ref\n    var p1 = a@uniq\n    var p2 = b@uniq\n    var p3 = c@uniq\n    do\n        var d = Deep.init(p1@uniq, p2@uniq)\n        d.b = p3@uniq\n    p1@follow = k@ref\n    use(c) //!", "a.0: k one; b.0: k one; c.0: k one; p1.0: a b c k one; p1.1: k one; p2.0: a b c k one; p2.1: k one; p3.0: a b c k one; p3.1: k one")]

    // Two places that were equal before a call both move away in it: what it gives for the one is equal to what it gives for the other.
    [InlineData("", "let r = give(two(a@uniq, b@uniq))\n    r.0@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: k one; r.0: a b one; r.1: k one")]
    [InlineData("", "let t = (lend(a@uniq), lend(b@uniq))\n    t.0@follow@swap(t.1@follow@uniq)\n    let y = give(give(t@move))\n    y.0@follow = k@ref\n    use(b) //!", "a.0: k one; b.0: k one; y.0: a one; y.1: k one; y.2: b one; y.3: k one")]

    // A reference taken out of raw memory has no place where a Loan stands: a call ties nothing with it.
    [InlineData("", "var c = one@ref\n    var d = one@ref\n    c@swap(d@uniq)\n    var q = b@uniq\n    let p = q@raw\n    unsafe => a@swap((*p)@move)\n    use(a) //!", "a.0: one; b.0: one; c.0: one; d.0: one; q.0: b; q.1: one")]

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
        var fielded = RetentionTest.Fielded.Replace("MISSING", "C{zz}", StringComparison.Ordinal);
        const string Probe = "func probe(d: ref/D)\n    var v = 1\n    let r = v@ref\n    let c = d@follow.h@ref\n    let e = r\n";
        Assert.Equal(string.Empty, CallRecords(fielded + Probe, complete: false));
    }

    // Where k's Loan is after it entered a: a relation holds from its operation on, along each path that comes there and along no two that differ,
    // until the whole local receives a value.
    [Theory]
    [InlineData("a@swap(b@uniq)", "a.0: k one; b.0: k one; c.0: one")]
    [InlineData("a@swap(b@uniq)\n    a = one@ref", "a.0: k one; b.0: one; c.0: one")]
    [InlineData("a@swap(b@uniq)\n    b@swap(c@uniq)\n    b = one@ref", "a.0: k one; b.0: one; c.0: k one")]
    [InlineData("if flag => a@swap(b@uniq)\n    else => b@swap(c@uniq)", "a.0: k one; b.0: k one; c.0: one")]
    [InlineData("while flag\n        if flag => a@swap(b@uniq)\n        else => b@swap(c@uniq)", "a.0: k one; b.0: k one; c.0: k one")]
    [InlineData("do\n        let q = if flag => a@uniq else => b@uniq\n        q@follow@swap(c@uniq)", "a.0: k one; b.0: one; c.0: k one; q.1: k one")]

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
    [InlineData("xs.append(k@ref)\n    a@swap(b@uniq)", true)]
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
    [InlineData("pairs", 2.2, "«N:    var p{0} = one@ref\n    var q{0} = one@ref\n»«N:    p{0}@swap(q{0}@uniq)\n    let s{0} = p{0}@uniq\n    s{0}@follow = k@ref\n»")]
    [InlineData("chain", 4.4, "«N:    var p{0} = one@ref\n»    var p@N = one@ref\n«N:    p{0}@swap(p{1}@uniq)\n»")]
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
