// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>The drop matrix (R5 C4s; SPEC 16.2-16.4, DECISIONS R4-M6a, R4-M6b; package C 3.6): programs whose values are each destroyed
/// exactly once, run natively with exact allocation counts (<c>NativeAllocationAudit</c>), each fixing the
/// verdict its body's MIR holds. A row's name begins with its class, the latest verdict it exercises: Keep (with Elide, written by C4a), Flag
/// (C4b) or Open (C4c); so under MIR code generation a row runs once its class's unit lands. They add the forms the other classes' native
/// destruction rows (static-string audits, destructor prints) lack.</summary>
public sealed partial class MirDropTest
{
    // A value whose destruction is seen twice: its destructor prints its name and releases the one byte its constructor allocated, so
    // the audit counts one allocation, one release and one byte per value. It follows each program, so a body the program names comes
    // first among the bodies of that name.
    private const string Counted = "struct Counted\n    let name: string\n    let data: raw/u8\n    public init(name: string)\n" +
        "        self.name = name@move\n        unsafe => self.data = Raw.allocate<u8>(1)\n    drop\n        Console.writeLine(self.name)\n" +
        "        unsafe => Raw.release(self.data)\nfunc consume(c: Counted) => ()\n";

    // The verdicts in class order; Elide, which writes nothing, belongs to every class.
    private static readonly MirDropVerdict[] Classes = [MirDropVerdict.Keep, MirDropVerdict.Flag, MirDropVerdict.Open];

    // Name, the body whose verdict the row fixes, a pattern of that verdict and its number of matches in the body's annotated lines (Lines),
    // the program before Counted, its output and its number of values.
    public static TheoryData<string, string, string, int, string, string, int> Matrix => new()
    {
        // SPEC 16.3.2: a struct's Fields last to first, a Tuple's and a fixed array's elements by decreasing index, the active Case's payload.
        {
            "KeepNested", "f", @"^drop _1 -> bb\d+ \[keep\]$", 1,
            "struct Bag\n    let one: Counted\n    let pair: (Counted, Counted)\n    let some: Option<Counted>\n    let none: Option<Counted>\n" +
            "    let row: [2 of Counted]\n    public init(one: Counted, pair: (Counted, Counted), some: Option<Counted>, row: [2 of Counted])\n" +
            "        self.one = one@move\n        self.pair = pair@move\n        self.some = some@move\n        self.none = .None\n" +
            "        self.row = row@move\nfunc f()\n    let bag = Bag.init(Counted.init(\"one\"), (Counted.init(\"pair0\"), Counted.init(\"pair1\")), " +
            ".Some(Counted.init(\"some\")), [Counted.init(\"row0\"), Counted.init(\"row1\")])\n    consume(Counted.init(\"moved\"))\n" +
            "    Console.writeLine(\"end\")\nf()\n",
            "moved\nend\nrow1\nrow0\nsome\npair1\npair0\none\n", 7
        },

        // R4-M6b, PD18: a destructor's body destroys its own Fields, last to first, then its base, on each of its two returns, through one
        // chain both share since G427 (DECISIONS R4-M176: the completion leaves through the return's drop tree); nothing else does. Leaf
        // precedes Base, so its destructor is the first body named drop.
        {
            "KeepLayers", "drop", @"^drop _1\.base1 -> bb\d+ \[keep\]$", 1,
            "struct Leaf : Base\n    let early: bool\n    let x: Counted\n    let y: Counted\n" +
            "    public init(early: bool, x: Counted, y: Counted, b: Counted) : base(b@move)\n        self.early = early\n" +
            "        self.x = x@move\n        self.y = y@move\n    drop\n        Console.writeLine(\"leaf\")\n        if self.early => return\n" +
            "        Console.writeLine(\"late\")\nopen struct Base\n    let b: Counted\n    protected init(b: Counted) => self.b = b@move\n" +
            "    drop => Console.writeLine(\"base\")\nfunc f()\n" +
            "    let late = Leaf.init(false, Counted.init(\"x1\"), Counted.init(\"y1\"), Counted.init(\"b1\"))\n" +
            "    let early = Leaf.init(true, Counted.init(\"x2\"), Counted.init(\"y2\"), Counted.init(\"b2\"))\nf()\n",
            "leaf\ny2\nx2\nbase\nb2\nleaf\nlate\ny1\nx1\nbase\nb1\n", 6
        },

        // Plan 5.6.1: a pair-generic body destroys its value in its owner case and nothing in its reference case.
        {
            "KeepViews", "f", @"\[keep in v0; elide in v1\]", 1,
            "func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    Console.writeLine(\"hold\")\nfunc run()\n    let kept = Counted.init(\"kept\")\n" +
            "    f(Counted.init(\"owned\"))\n    f(kept@ref)\n    Console.writeLine(\"end\")\nrun()\n",
            "hold\nowned\nhold\nend\nkept\n", 2
        },

        // SPEC 16.2.1: a value moved on some paths is destroyed where its flag is set: an argument (set at the entry), one node two exits
        // share past a defer, and a constructor's Field placed on some paths before its replacement (a local's is StructEmissionTest's
        // ConditionalMove).
        {
            "FlagArgument", "f", @"^flags 1 \[set f0\]$", 1,
            "func f(c: bool, r: Counted)\n    if c => consume(r@move)\n    Console.writeLine(\"end\")\nf(true, Counted.init(\"first\"))\n" +
            "f(false, Counted.init(\"second\"))\n",
            "first\nend\nend\nsecond\n", 2
        },
        {
            "FlagExits", "f", @"^drop _2 -> bb\d+ \[flag f0\]", 1,
            "func f(c: bool) -> i32\n    let r = Counted.init(\"exits\")\n    defer => Console.writeLine(\"defer\")\n    if c\n        consume(r@move)\n" +
            "        return 1\n    return 2\n_ = f(true)\n_ = f(false)\n",
            "exits\ndefer\ndefer\nexits\n", 2
        },
        {
            "FlagField", "init", @"^drop _0\.0 -> bb\d+ \[flag f0\]", 1,
            "struct Slot\n    var item: Counted\n    public init(c: bool)\n        if c => self.item = Counted.init(\"first\")\n" +
            "        self.item = Counted.init(\"second\")\nfunc f(c: bool)\n    let slot = Slot.init(c)\n    Console.writeLine(\"end\")\nf(true)\nf(false)\n",
            "first\nend\nsecond\nend\nsecond\n", 3
        },

        // SPEC 3.6, 16.2.1, 16.2.2: a temporary that a local keeps is destroyed once, where a local declared right before this one is: between the
        // named ones, behind the other temporary of its statement, in each round that goes on or leaves, in a defer body of its own, and on an
        // early return, a `try` behind it and a `try` within its own expression, where the half that is made is destroyed alone.
        {
            "FlagKept", "leave", @"^drop _\d+ -> bb\d+ \[flag f0\]", 1,
            "func second(first: ref/Counted) -> Counted => Counted.init(\"second\")\nfunc order()\n    let a = Counted.init(\"a\")\n" +
            "    let r = Counted.init(\"r\")@ref\n    let s = (second(Counted.init(\"first\")), 1).0@ref\n    let b = Counted.init(\"b\")\n" +
            "    Console.writeLine(\"end\")\nfunc rounds()\n    var i = 0\n    loop\n        i += 1\n" +
            "        let r = (1, Counted.init(if i == 1 => \"one\" else => \"two\")).1@ref\n        if i == 1 => continue\n        if i == 2 => exit\n" +
            "func leave(v: Option<i32>, early: bool) -> Option<i32>\n    let k: ref/Counted = Counted.init(\"kept\")\n    defer\n" +
            "        let d = Counted.init(\"deferred\")@ref\n        Console.writeLine(\"defer\")\n    if early => return .None\n" +
            "    let t = (Counted.init(\"half\"), try v).0@ref\n    Console.writeLine(\"through\")\n    return .Some(1)\n" +
            "order()\nrounds()\n_ = leave(.Some(1), true)\n_ = leave(.None, false)\n_ = leave(.Some(1), false)\n",
            "first\nend\nb\nsecond\nr\na\none\ntwo\ndefer\ndeferred\nkept\nhalf\ndefer\ndeferred\nkept\nthrough\nhalf\ndefer\ndeferred\nkept\n", 15
        },

        // SPEC 16.2.2: after a Partial Move the remaining parts are destroyed, each child path by its verdict and the other components by
        // the own bit: through a Field, a constant index, a Case of a decomposed Subject, and in a pair-generic body's owner case (its
        // return's Drop and the one after it, which only the checks reach, PLAN G641 kind 4).
        {
            "OpenField", "f", @"\[open \(\.0 flag f0\)\]", 1,
            "struct Pair\n    public var first: Counted\n    public var second: Counted\n    public init(first: Counted, second: Counted)\n" +
            "        self.first = first@move\n        self.second = second@move\nfunc f(c: bool)\n" +
            "    var p = Pair.init(Counted.init(\"first\"), Counted.init(\"second\"))\n    if c => consume(p.first@move)\n" +
            "    Console.writeLine(\"end\")\nf(true)\nf(false)\n",
            "first\nend\nsecond\nend\nsecond\nfirst\n", 4
        },
        {
            "OpenElement", "f", @"\[open \(\[1\] flag f0\)\]", 1,
            "func f(c: bool)\n    var a: [3 of Counted] = [Counted.init(\"a0\"), Counted.init(\"a1\"), Counted.init(\"a2\")]\n" +
            "    if c => consume(a[1]@move)\n    Console.writeLine(\"end\")\nf(true)\nf(false)\n",
            "a1\nend\na2\na0\nend\na2\na1\na0\n", 6
        },
        {
            "OpenCase", "f", @"\[open \(\(_ as case 0\) open \(\.0 elide\)\)\]", 1,
            "enum Packet\n    Data(Counted, Counted)\n    Empty\nfunc f(c: bool, packet: Packet)\n    match packet@move\n        .Data(let r, _)\n" +
            "            if c => consume(r@move)\n            Console.writeLine(\"arm\")\n        _ => ()\n    Console.writeLine(\"end\")\n" +
            "f(true, .Data(Counted.init(\"p0\"), Counted.init(\"p1\")))\nf(false, .Data(Counted.init(\"q0\"), Counted.init(\"q1\")))\nf(true, .Empty)\n",
            "p0\narm\np1\nend\narm\nq0\nq1\nend\nend\n", 4
        },
        {
            "OpenViews", "f", @"\[open \(\.0 elide\) in v0; elide in v1\]", 2,
            "func f<s/T>(pair: (s/T, s/T)) -> s/T\n    s is owner or ref\n    return pair.0@move\nfunc run()\n    let kept = Counted.init(\"kept\")\n" +
            "    let one = f((Counted.init(\"first\"), Counted.init(\"second\")))\n    Console.writeLine(\"after\")\n    let two = f((kept@ref, kept@ref))\n" +
            "    Console.writeLine(\"end\")\nrun()\n",
            "second\nafter\nend\nfirst\nkept\n", 3
        },

        // SPEC 15.1.6, 16.3.2, 14.6.2, 17.3 (PLAN G220): a case-tested Subject destroys only its active Case's remaining payload: nothing in
        // a `.None` arm, at a Flag join, after a guard rejection's join (a last arm takes the whole Subject), at a `for` exit on None, and
        // on either path of a `try`, where the inactive Case holds a Counted. In f, the `for` exit elides the whole Case.
        {
            "OpenCaseTests", "f", @"\[open \(\(_ as case 0\) elide\)\]", 1,
            "func some(c: bool, name: string) -> Option<Counted>\n    if c => return .Some(Counted.init(name@move))\n    return .None\n" +
            "func res(c: bool) -> Result<Counted, Counted>\n    if c => return .Ok(Counted.init(\"ok\"))\n    return .Err(Counted.init(\"err\"))\n" +
            "func t(c: bool) -> Result<i32, Counted>\n    let v = try res(c)\n    consume(v@move)\n    return .Ok(1)\n" +
            "struct Gen\n    Self is Iterator\n    associate Iterator.Item is Counted\n    Self is IntoIterable\n    associate IntoIterable.IteratorType is Self\n" +
            "    public var left: i32 = 2\n    public init() => ()\n    public func intoIterator(self: Self) -> Self => self@move\n" +
            "    public func next(self: uniq/Self) -> Option<Counted>\n        if self.left == 0 => return .None\n        self.left -= 1\n" +
            "        return .Some(Counted.init(\"item\"))\nfunc f(c: bool)\n    match some(c, \"a\")\n        .Some(let x) => consume(x@move)\n" +
            "        .None => Console.writeLine(\"none\")\n    var out: i32 = 0\n    match some(c, \"b\")\n        .Some(let x) => consume(x@move)\n" +
            "        .None => out += 1\n    match some(c, \"g\")\n        .Some(let x) if out > 5 => consume(x@move)\n" +
            "        let other => Console.writeLine(\"other\")\n    for item in Gen.init()\n        consume(item@move)\n    _ = t(c)\nf(true)\nf(false)\n",
            "a\nb\nother\ng\nitem\nitem\nok\nnone\nother\nitem\nitem\nerr\n", 9
        },

        // SPEC 14.10.2, 16.3.2: a term tests P of `P@move` in place and moves it whole, so where the term fails P is as whole as before: what the
        // program puts into it there, through a borrow, a member or `@exchange`, or behind a `while` that ends so, is destroyed with P, and a
        // struct with a destructor that gets its Field back where the term holds is whole on both ways. In f, P is destroyed under its flag.
        {
            "OpenMovedPlaces", "f", @"^drop _\d+ -> bb\d+ \[flag f\d+\]", 1,
            "func some(c: bool, name: string) -> Option<Counted>\n    if c => return .Some(Counted.init(name@move))\n    return .None\n" +
            "func fill(slot: uniq/Option<Counted>, name: string) => slot@follow = .Some(Counted.init(name@move))\n" +
            "struct Desk\n    public var last: Option<Counted>\n    public init(last: Option<Counted>) => self.last = last@move\n" +
            "    public func refill(self: uniq/Self) => self.last = .Some(Counted.init(\"desk\"))\n" +
            "struct Kept\n    public var last: Option<Counted>\n    public init(last: Option<Counted>) => self.last = last@move\n" +
            "    drop => Console.writeLine(\"kept\")\nfunc f(c: bool)\n    var slot = some(c, \"a\")\n    if slot@move as x => consume(x@move)\n" +
            "    else => fill(slot@uniq, \"b\")\n    Console.writeLine(\"end\")\nfunc field(c: bool)\n    var desk = Desk.init(some(c, \"c\"))\n" +
            "    if desk.last@move as x => consume(x@move)\n    else => desk.refill()\nfunc turns(c: bool)\n    var slot = some(c, \"d\")\n" +
            "    while slot@move as x\n        Console.writeLine(\"turn\")\n        slot = .None\n    fill(slot@uniq, \"e\")\n" +
            "func swap(c: bool)\n    var slot = some(c, \"m\")\n    require slot@move as x else\n" +
            "        let old = slot@exchange(.Some(Counted.init(\"n\")))\n        return\n" +
            "func back(c: bool)\n    var kept = Kept.init(some(c, \"g\"))\n    if kept.last@move as x => kept.last = some(true, \"h\")\n" +
            "f(true)\nf(false)\nfield(true)\nfield(false)\nturns(true)\nturns(false)\nswap(true)\nswap(false)\nback(true)\nback(false)\n",
            "a\nend\nend\nb\nc\ndesk\nturn\nd\ne\ne\nm\nn\ng\nkept\nh\nkept\n", 11
        },

        // SPEC 15.1.6, 16.3.2 (PLAN G4133): an arm whose name is exclusive (a pair layer that admits owner and uniq) may put a value into the
        // Case that an earlier arm's test found absent: by an assignment, a call, an exchange or another value's destruction, at any depth. The
        // Subject destroys it, also where the arm that found the Case left before the join (f) or the loop (leave); a lent Option keeps it.
        {
            "OpenRefilledSubject", "f", @"\[open \(\(_ as case 0\) open \(\.0 open \(\(_ as case 0\) keep\)\)\) in v0; elide in v1\]", 1,
            "struct Last {origin q}\n    let slot: uniq{q}/Option<Counted>\n" +
            "    public init(slot: uniq{q}/Option<Counted>) => self.slot = slot\n" +
            "    drop => self.slot@follow = .Some(Counted.init(\"dropped\"))\n" +
            "func fill(slot: uniq/Option<Counted>) => slot@follow = .Some(Counted.init(\"called\"))\n" +
            "func f<s/T>(o: s/Option<Option<Counted>>, way: i32, like: s/T)\n    s is owner or uniq\n    match o@move\n" +
            "        .Some(.Some(let a)) => return\n        .Some(let n)\n            if way == 0\n" +
            "                n@follow = .Some(Counted.init(\"assigned\"))\n            else if way == 1\n                fill(n)\n" +
            "            else if way == 2\n                _ = n@follow@exchange(.Some(Counted.init(\"exchanged\")))\n" +
            "            else if way == 3\n                let last = Last.init(n)\n        .None => Console.writeLine(\"none\")\n" +
            "    Console.writeLine(\"after\")\nfunc leave<s/T>(o: s/Option<Option<Counted>>, like: s/T)\n    s is owner or uniq\n" +
            "    loop\n        match o@move\n            .Some(.Some(let a)) => ()\n" +
            "            .Some(let n) => n@follow = .Some(Counted.init(\"left\"))\n            .None => ()\n        exit\n" +
            "func deep<s/T>(o: s/Option<Option<Option<Counted>>>, like: s/T)\n    s is owner or uniq\n    match o@move\n" +
            "        .Some(.Some(.Some(let a))) => return\n" +
            "        .Some(let m) => m@follow = .Some(.Some(Counted.init(\"deep\")))\n        .None => ()\nfunc run()\n" +
            "    var n = 0\n    f(.Some(.Some(Counted.init(\"held\"))), 0, 0)\n    f(.Some(.None), 0, 0)\n" +
            "    f(.Some(.None), 1, 0)\n    f(.Some(.None), 2, 0)\n    f(.Some(.None), 3, 0)\n    f(.Some(.None), 4, 0)\n" +
            "    f(.None, 0, 0)\n    leave(.Some(.None), 0)\n    deep(.Some(.Some(.None)), 0)\n" +
            "    var lent: Option<Option<Counted>> = .Some(.None)\n    f(lent@uniq, 0, n@uniq)\n    Console.writeLine(\"end\")\n" +
            "run()\n",
            "held\nassigned\nafter\ncalled\nafter\nexchanged\nafter\ndropped\nafter\nafter\nnone\nafter\nleft\ndeep\nafter\nend\nassigned\n", 8
        },

        // SPEC 15.1.6, 15.6.6, 16.3.2 (PLAN G4138): the arms share one destruction, and one whose way holds no Lock may use the count that a
        // Lock borrows: a Case without one (.Free, .None), a Lock moved out, a part of a `var` too. Each Lock's drop adds to its count once.
        {
            "OpenLockedSubject", "f", @"\[open \(\(_ as case 0\) keep, \(_ as case 1\) open \(\.0 elide\)\)\]", 1,
            "struct Lock {origin q}\n    let count: uniq{q}/i32\n    let held: Counted\n" +
            "    public init(count: uniq{q}/i32, name: string)\n        self.count = count\n" +
            "        self.held = Counted.init(name@move)\n    drop => self.count@follow += 1\nenum Slot {origin q}\n" +
            "    Full(Lock{q})\n    Spare(Lock{q})\n    Free\nfunc slot(way: i32, count: uniq/i32) -> Slot\n" +
            "    if way == 0 => return .Full(Lock.init(count, \"full\"))\n" +
            "    if way == 1 => return .Spare(Lock.init(count, \"spare\"))\n    return .Free\n" +
            "func finish(lock: Lock) => Console.writeLine(\"finish\")\nfunc f(way: i32)\n    var count = 0\n" +
            "    match slot(way, count@uniq)\n        .Full(_) => Console.writeLine(\"arm\")\n        .Spare(let lock)\n" +
            "            finish(lock@move)\n            count += 10\n        .Free => count += 100\n" +
            "    Console.writeLine(\"\\(count)\")\nfunc part(c: bool)\n    var count = 0\n" +
            "    var pair = (Lock.init(count@uniq, \"pair\"), 1)\n    if c\n        finish(pair.0@move)\n        count += 10\n" +
            "        Console.writeLine(\"\\(count)\")\n    Console.writeLine(\"part\")\n" +
            "func locked(count: uniq/i32) -> Option<Option<Lock>> => .Some(.Some(Lock.init(count, \"locked\")))\n" +
            "func open(count: uniq/i32) -> Option<Option<Lock>> => .Some(.None)\n" +
            "func closed(count: uniq/i32) -> Option<Option<Lock>> => .None\n" +
            "func serve<s/T>(like: s/T, take: (uniq/i32) -> s/Option<Option<Lock>>)\n    s is owner or uniq\n    var count = 0\n" +
            "    match take(count@uniq)\n        .Some(.Some(let lock)) => return\n        .Some(let slot) => ()\n" +
            "        .None => count += 100\n    Console.writeLine(\"\\(count)\")\nfunc run()\n    f(0)\n    f(1)\n    f(2)\n" +
            "    part(true)\n    part(false)\n    serve(0, locked)\n    serve(0, open)\n    serve(0, closed)\nrun()\n",
            "arm\nfull\n1\nfinish\nspare\n11\n100\nfinish\npair\n11\npart\npart\npair\nlocked\n0\n100\n", 5
        },

        // SPEC 16.3.2 (DECISIONS R5-M100): each layer's remaining parts by its own state: a derived struct whose nested Field's Field and
        // base's Field are moved on one path and the whole on the other, so the own bits of the value, its Field and its base are flags;
        // its own Fields last to first (z, then inner's remaining second), then its base's remaining d.
        {
            "OpenLayers", "f", @"\[open f0 \(\.0 open f1 \(\.0 elide\), \.base1 open f2 \(\.0 elide\)\)\]", 1,
            "struct Pair\n    public var first: Counted\n    public var second: Counted\n    public init(first: Counted, second: Counted)\n" +
            "        self.first = first@move\n        self.second = second@move\nopen struct Base\n    public var b: Counted\n" +
            "    public var d: Counted\n    protected init(b: Counted, d: Counted)\n        self.b = b@move\n        self.d = d@move\n" +
            "struct Outer : Base\n    public var inner: Pair\n    public var z: Counted\n" +
            "    public init(inner: Pair, z: Counted, b: Counted, d: Counted) : base(b@move, d@move)\n        self.inner = inner@move\n" +
            "        self.z = z@move\nfunc whole(o: Outer) => ()\nfunc f(c: bool)\n" +
            "    var o = Outer.init(Pair.init(Counted.init(\"first\"), Counted.init(\"second\")), Counted.init(\"z\"), Counted.init(\"b\"), " +
            "Counted.init(\"d\"))\n    if c\n        whole(o@move)\n    else\n        consume(o.inner.first@move)\n        consume(o.b@move)\n" +
            "    Console.writeLine(\"end\")\nf(true)\nf(false)\n",
            "z\nsecond\nfirst\nd\nb\nend\nfirst\nb\nend\nz\nsecond\nd\n", 10
        },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void EachValueIsDestroyedExactlyOnce(string name, string body, string verdict, int count, string scenario, string stdout, int values)
    {
        var source = scenario + Counted;
        Assert.Equal(count, Lines(source, body).Count(x => Regex.IsMatch(x, verdict)));
        var kinds = Kinds(source);
        var rank = Array.FindIndex(Classes, x => name.StartsWith(x.ToString(), StringComparison.Ordinal));
        Assert.Contains(Classes[rank], kinds);
        Assert.DoesNotContain(kinds, x => Array.IndexOf(Classes, x) > rank);
        NativeAllocationAudit.WriteFixture("MirDrop" + name, source, values, values, values, stdout);
    }

    // The verdicts A2 judged in the document's bodies, each Drop group's rows and their child rows (R4-M6a); Lines gives one body's.
    private static HashSet<MirDropVerdict> Kinds(string source)
    {
        var program = MirBuildTest.Compile(source).BuildMir();
        var (kinds, bodies) = (new HashSet<MirDropVerdict>(), program.Bodies.ToArray());
        for (var i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].Source.Module == 0)
            {
                foreach (var row in program.Drops.RowsOf(bodies[i].Ordinal))
                {
                    kinds.Add(row.Verdict);
                }
            }
        }

        return kinds;
    }
}
