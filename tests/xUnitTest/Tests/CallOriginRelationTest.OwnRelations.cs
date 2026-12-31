// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 15.3.6 ("The own relations below are those of every Type that has inference variables of its own, such as a local's Type, a common Type or a Type argument of a call,
// inferred or explicit; what the callee itself writes .. gives none"; DECISIONS Q154, Q157, Q164; PLAN G4163, G4183).
public partial class CallOriginRelationTest
{
    private const string OwnTypes = """
        func needOwned<T>(value: T) -> ()
            T is Owned
        struct Row {origin s}
            public let name: ref{s}/i32
            public let score: i32
            public init(name: ref{s}/i32, score: i32)
                self.name = name
                self.score = score
        struct Chooser<T>
            public let f: (T, T) -> T
            public init(f: (T, T) -> T) => self.f = f@move
        func chooser<T>(f: (T, T) -> T) -> Chooser<T> => Chooser<T>.init(f@move)
        struct Hold<T, U>
            public let f: (T) -> U
            public init(f: (T) -> U) => self.f = f@move
        func hold<T, U>(f: (T) -> U) -> Hold<T, U> => Hold<T, U>.init(f@move)
        struct Take<T>
            public let f: (T) -> i32
            public init(f: (T) -> i32) => self.f = f@move
        func taking<T>(f: (T) -> i32) -> Take<T> => Take<T>.init(f@move)
        func both<T>(x: (T) -> i32, y: (T) -> i32) -> Take<T> => Take<T>.init(x@move)
        struct Kin {origin o, origin i}
            i outlives o
            public let p: Option<ref{o}/i32>
            public let q: Option<ref{i}/i32>
        group Names
            public let first: i32 = 7
            public let slot: ref{static}/i32 = Names.first@ref
        group Rows
            public let a: Row{static} = Row.init(Names.first@ref, 3)
            public let b: Row{static} = Row.init(Names.first@ref, 4)
        group Queue
            public var jobs: Array<() -> i32> = []

        """;

    private const string Better = "chooser(func [] (p: ref/Row{s}, q: ref/Row{s}) -> ref/Row{s} => if p.score > q.score => p else => q)\n";

    private const string BetterStatic = "chooser(func [] (p: %/Row{static}, q: %/Row{static}) -> %/Row{static} => if p.score > q.score => p else => q)\n";

    private const string Win = "func win(a: ref{origin s}/Row{s}, b: ref{s}/Row{s}, spare: ref{origin v}/Row{v}, open: bool) -> i32\n    let better = " + Better;

    // The layer alone gives no candidate, so the use decides, and the same Type written out is judged alike (`written-`); beside a candidate it joins (a join's `ref{s and v}`), beside an
    // open region it gives nothing (`number`), where it leaves none the strongest the others stay (`clause-`), and what a callee writes gives a bound (`callee`).
    [Theory]
    [InlineData("argument", "func go(w: ref/i32) -> i32\n    let v = w\n    let h = hold(func [] (x: ref/ref{w}/i32) -> ref/ref{w}/i32 => x)\n    return h.f(v@ref)@follow@follow\n", "")]
    [InlineData("argument-lent", "func go(b: ref{origin b0}/i32, c: ref{b0}/i32) -> i32\n    var v = b\n    let h = hold(func [] (p: ref/ref{b0}/i32) -> ref/ref{b0}/i32 => p)\n    let z = h.f(v@ref)\n    v = c\n    return z@follow@follow\n", "ComparisonLoanConflict_Kd: v = c")]
    [InlineData("argument-owned", "func go() -> ()\n    let o = hold(func [] (x: ref/ref{static}/i32) -> ref/ref{static}/i32 => x)\n    needOwned(o@move)\n", "UnprovenConstraint_Kd: needOwned(o@move)")]
    [InlineData("written-argument", "func go(w: ref/i32) -> i32\n    let v = w\n    let h = hold<ref/ref{w}/i32, ref/ref{w}/i32>(func [] (x: ref/ref{w}/i32) -> ref/ref{w}/i32 => x)\n    return h.f(v@ref)@follow@follow\n", "")]
    [InlineData("written-rows", "func go(a: ref{origin s}/i32, b: ref{s}/i32) -> i32\n    let rows: Array<Row{s}> = [Row.init(a, 3), Row.init(b, 9)]\n    let better = chooser<ref/Row{s}>(func [] (p: ref/Row{s}, q: ref/Row{s}) -> ref/Row{s} => if p.score > q.score => p else => q)\n    return better.f(rows[0]@ref, rows[1]@ref).name@follow\n", "")]
    [InlineData("written-local", "func go(a: ref{origin s}/i32, b: ref{s}/i32) -> i32\n    let rows: Array<Row{s}> = [Row.init(a, 3), Row.init(b, 9)]\n    let better: Chooser<ref/Row{s}> = " + Better + "    return better.f(rows[0]@ref, rows[1]@ref).name@follow\n", "")]
    [InlineData("written-queue", "func go() -> ()\n    let better = chooser<ref/Row{static}>(func [] (p: ref/Row{static}, q: ref/Row{static}) -> ref/Row{static} => if p.score > q.score => p else => q)\n    Queue.jobs.append(func [better@move] () -> i32 => better.f(Rows.a@ref, Rows.b@ref).score)\n", "UnprovenConstraint_Kd: Queue.jobs.append(func [better@move] () -> i32 => better.f(Rows.a@ref, Rows.b@ref).score)")]
    [InlineData("callee", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc written<T>(f: (ref{origin q}/T) -> i32) -> Inv<ref{q}/T> => Inv<ref{q}/T>.init()\nfunc take(w: ref/Inv<ref{origin z}/ref{origin c}/i32>, y: uniq/ref{z}/i32) -> i32 => 0\nfunc go(x: ref{origin b}/i32, y: uniq/ref{origin e}/i32) -> i32\n    b outlives e\n    let w = written(func [] (p: ref/ref{b}/i32) -> i32 => 0)\n    return take(w@ref, y)\n", "UnprovenOriginRelation_Kd: return take(w@ref, y)")]
    [InlineData("published", "struct D<V> {origin a}\n    public let v: Option<ref{a}/V>\nfunc gd<V>(u: Option<D<V>{q}>) -> Option<ref{origin q}/i32> => .None\nfunc ap<A, B>(f: (A) -> B, a: A) -> B => f(a@move)\nfunc go() -> ()\n    let t = ap(gd<ref{static}/i32>, .None)\n    needOwned(t@move)\n", "UnprovenConstraint_Kd: needOwned(t@move)")]
    [InlineData("join-if", Win + "    let row = if open => better.f(a, b) else => spare\n    return row.name@follow\n", "")]
    [InlineData("join-list", Win + "    let shown = [better.f(a, b), spare]\n    return shown[0].name@follow\n", "")]
    [InlineData("join-match", "func win(a: ref{origin s}/Row{s}, found: Option<ref{s}/Row{s}>, spare: ref{origin v}/Row{v}) -> i32\n    let better = " + Better + "    let row = match found\n        .Some(let r) => better.f(r, a)\n        .None => spare\n    return row.name@follow\n", "")]
    [InlineData("join-returned", "func win(a: ref{origin s}/Row{s}, b: ref{s}/Row{s}, spare: ref{origin v}/Row{v}, open: bool) -> ref{s and v}/Row{s and v}\n    let better = " + Better + "    let row = if open => better.f(a, b) else => spare\n    return row\n", "")]
    [InlineData("join-captured", Win + "    let row = if open => better.f(a, b) else => spare\n    let get = func [row] () -> ref{s and v}/Row{s and v} => row\n    return get().name@follow\n", "")]
    [InlineData("join-local", "func go(open: bool) -> ()\n    let rows: Array<Row{static}> = [Row.init(Names.first@ref, 3), Row.init(Names.first@ref, 4)]\n    let better = chooser(func [] (p: ref/Row{static}, q: ref/Row{static}) -> ref/Row{static} => if p.score > q.score => p else => q)\n    let row = if open => better.f(rows[0]@ref, rows[1]@ref) else => Rows.a@ref\n    Queue.jobs.append(func [row] () -> i32 => row.score)\n", "UnsatisfiedOriginRelation_Kd: let row = if open => better.f(rows[0]@ref, rows[1]@ref) else => Rows.a@ref")]
    [InlineData("number", "func win(a: ref{origin s}/i32, b: ref{s}/i32, open: bool) -> i32\n    let better = chooser(func [] (p: ref/i32, q: ref/i32) -> ref/i32 => if p@follow > q@follow => p else => q)\n    let row = if open => better.f(a, b) else => Names.first@ref\n    return row@follow\n", "UnprovenOriginRelation_Kd: let row = if open => better.f(a, b) else => Names.first@ref")]
    [InlineData("clause-i", "func go(a: ref/i32, b: ref/i32) -> i32\n    let t = both(func [] (p: ref{a}/ref/i32) -> i32 => 1, func [] (p: ref/ref{b}/i32) -> i32 => 2)\n    return 0\n", "UnprovenOriginRelation_Kd: let t = both(func [] (p: ref{a}/ref/i32) -> i32 => 1, func [] (p: ref/ref{b}/i32) -> i32 => 2)")]
    [InlineData("clause-published-i", "func go(a: ref/i32, b: ref/i32) -> i32\n    let t = both(func [] (p: Kin{o: a}) -> i32 => 1, func [] (p: Kin{i: b}) -> i32 => 2)\n    return 0\n", "UnprovenConstraint_Kd: let t = both(func [] (p: Kin{o: a}) -> i32 => 1, func [] (p: Kin{i: b}) -> i32 => 2)")]
    [InlineData("clause-join-v", "func go(a: ref/i32, b: ref/i32, n: bool) -> i32\n    a outlives b\n    let t = if n => taking(func [] (p: ref{a}/ref/i32) -> i32 => 1) else => taking(func [] (p: ref/ref{b}/i32) -> i32 => 2)\n    return 0\n", "")]
    public void AnOwnRelationGivesItsTypeNoOrigin(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, OwnTypes + body + Main, records);

    // What such a Type loses, each with its way out (`%`): the header names the Origin that it leaves out.
    [Theory]
    [InlineData("choose-queue", "static", "func go() -> ()\n    let better = " + BetterStatic + "    Queue.jobs.append(func [better@move] () -> i32 => better.f(Rows.a@ref, Rows.b@ref).score)\n", "UnprovenConstraint_Kd: Queue.jobs.append(func [better@move] () -> i32 => better.f(Rows.a@ref, Rows.b@ref).score)")]
    [InlineData("job-best", "static", "func go() -> ()\n    let better = " + BetterStatic + "    let best = better.f(Rows.a@ref, Rows.b@ref)\n    Queue.jobs.append(func [best] () -> i32 => best.score)\n", "UnprovenConstraint_Kd: Queue.jobs.append(func [best] () -> i32 => best.score)")]
    [InlineData("registry", "static", "func registry<T>(rule: Chooser<T>) -> i32\n    T is Owned\n    return 1\nfunc go() -> i32\n    let better = " + BetterStatic + "    return registry(better@move)\n", "UnprovenConstraint_Kd: return registry(better@move)")]
    [InlineData("help-row", "s", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let better = chooser(func [] (p: %/Row{s}, q: %/Row{s}) -> %/Row{s} => if p.score > q.score => p else => q)\n    let at = func [better@move, rows] (i: isize, j: isize) -> ref{s}/Row{s} => better.f(rows[i]@ref, rows[j]@ref)\n    return at(0, 1).name@follow\n", "UnprovenOriginRelation_Kd: let at = func [better@move, rows] (i: isize, j: isize) -> ref{s}/Row{s} => better.f(rows[i]@ref, rows[j]@ref)")]
    [InlineData("tick-inner", "static", "func go() -> ()\n    let h = hold(func [] (n: %/ref{static}/i32) -> i32 => n@follow@follow + 1)\n    Queue.jobs.append(func [h@move] () -> i32 => h.f(Names.slot@ref))\n", "UnprovenConstraint_Kd: Queue.jobs.append(func [h@move] () -> i32 => h.f(Names.slot@ref))")]
    [InlineData("tick-named", "static", "func scoreOf(r: %/Row{static}) -> i32 => r.score + r.name@follow\nfunc go() -> ()\n    let h = hold(scoreOf)\n    Queue.jobs.append(func [h@move] () -> i32 => h.f(Rows.a@ref))\n", "UnprovenConstraint_Kd: Queue.jobs.append(func [h@move] () -> i32 => h.f(Rows.a@ref))")]
    [InlineData("event-owned", "static", "func handler<T>(f: (T) -> i32) -> Take<T>\n    T is Owned\n    return Take<T>.init(f@move)\ngroup Events\n    public var list: Array<Take<ref{static}/ref{static}/i32>> = []\nfunc go() -> ()\n    let h = handler(func [] (e: %/ref{static}/i32) -> i32 => e@follow@follow)\n    Events.list.append(h@move)\n", "UnprovenConstraint_Kd: let h = handler(func [] (e: ref/ref{static}/i32) -> i32 => e@follow@follow)")]
    [InlineData("cache-queue", "static", "struct Cache<K, V>\n    public let load: (K) -> V\n    public var last: Option<V>\n    public init(load: (K) -> V)\n        self.load = load@move\n        self.last = .None\nfunc cache<K, V>(load: (K) -> V) -> Cache<K, V> => Cache<K, V>.init(load@move)\nfunc go() -> ()\n    let c = cache(func [] (k: %/Row{static}) -> i32 => k.score)\n    Queue.jobs.append(func [c@move] () -> i32 => c.load(Rows.a@ref))\n", "UnprovenConstraint_Kd: Queue.jobs.append(func [c@move] () -> i32 => c.load(Rows.a@ref))")]
    public void AnOriginThatAHeaderLeavesOutIsNotTheLayersOwn(string form, string named, string body, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, OwnTypes + body.Replace("%", "ref") + Main, records);
        CompilationTestHelper.AssertRecordsAtLines(form + "-way", OwnTypes + body.Replace("%", $"ref{{{named}}}") + Main, string.Empty);
    }

    // SPEC 15.8.2 ("a relation that a Type .. only states bounds the region; it supplies a source only as part of the contract of a callable"): a helper that makes a chooser and
    // leaves its result Type out gives each call a fresh Origin, which the call's use decides; the layer's own relation is no source of it, however the result comes to it. A value
    // supplied there is one, also at a meet that names it (`made-meet-i`).
    // Fail-before: every caller read the helper's result at one fixed Origin, so that each valid row but `made-local` and `made-meet` was refused.
    [Theory]
    [InlineData("made", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] () => " + Better + "    let better = make()\n    return better.f(rows[0]@ref, rows[1]@ref).score\n", "")]
    [InlineData("made-if", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] (last: bool) => if last => chooser(func [] (p: ref/Row{s}, q: ref/Row{s}) -> ref/Row{s} => q) else => " + Better + "    let better = make(true)\n    return better.f(rows[0]@ref, rows[1]@ref).score\n", "")]
    [InlineData("made-pair", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] ()\n        let better = " + Better + "        return (better@move, 5)\n    let made = make()\n    return made.0.f(rows[0]@ref, rows[1]@ref).score + made.1\n", "")]
    [InlineData("made-deep", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] () => " + Better + "    let again = func [make] () => make()\n    let better = again()\n    return better.f(rows[0]@ref, rows[1]@ref).score\n", "")]
    [InlineData("made-twice", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] () => " + Better + "    let first = make()\n    let best = first.f(rows[0]@ref, rows[1]@ref)\n    if rows.length > 1\n        let pack: Array<Row{s}> = [Row.init(rows[0].name, 3), Row.init(rows[1].name, 9)]\n        let second = make()\n        return second.f(pack[0]@ref, pack[1]@ref).score\n    return best.score\n", "")]
    [InlineData("made-again", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] () => " + Better + "    var better = make()\n    let one = better.f(rows[0]@ref, rows[1]@ref).score\n    better = make()\n    let pack: Array<Row{s}> = [Row.init(rows[0].name, 3), Row.init(rows[1].name, 9)]\n    return one + better.f(pack[0]@ref, pack[1]@ref).score\n", "")]
    [InlineData("made-local", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] ()\n        let better: Chooser<ref/Row{s}> = " + Better + "        return better@move\n    let better = make()\n    return better.f(rows[0]@ref, rows[1]@ref).score\n", "")]
    [InlineData("made-meet", "struct Duo {origin o, origin i}\n    i outlives o\n    public let p: Option<ref{o}/i32>\n    public let q: Option<ref{i}/i32>\n    public init(p: Option<ref{o}/i32>, q: Option<ref{i}/i32>)\n        self.p = p\n        self.q = q\nfunc pick(a: ref/i32, k: ref/i32, n: ref/i32) -> Duo{o: a, i: k}\n    k outlives a\n    let make = func [a, k, n] ()\n        var t = Duo.init(.None, .Some(k))\n        let u: ref{t.o and a}/i32 = a\n        return t@move\n    return make()\n", "")]
    [InlineData("made-meet-i", "struct Duo {origin o, origin i}\n    i outlives o\n    public let p: Option<ref{o}/i32>\n    public let q: Option<ref{i}/i32>\n    public init(p: Option<ref{o}/i32>, q: Option<ref{i}/i32>)\n        self.p = p\n        self.q = q\nfunc pick(a: ref/i32, k: ref/i32, n: ref/i32) -> Duo{o: a, i: k}\n    k outlives a\n    let make = func [a, k, n] ()\n        var t = Duo.init(.None, .Some(k))\n        let u: ref{t.o and a}/i32 = n\n        return t@move\n    return make()\n", "UnprovenOriginRelation_Kd: let u: ref{t.o and a}/i32 = n")]
    [InlineData("made-owned-i", "func go() -> ()\n    let make = func [] () => chooser(func [] (p: ref/Row{static}, q: ref/Row{static}) -> ref/Row{static} => if p.score > q.score => p else => q)\n    needOwned(make())\n", "UnprovenConstraint_Kd: needOwned(make())")]
    [InlineData("made-kept-i", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [] () => " + Better + "    var best = rows[0]@ref\n    if rows.length > 1\n        let pack: Array<Row{s}> = [Row.init(rows[0].name, 3), Row.init(rows[1].name, 9)]\n        let better = make()\n        best = better.f(pack[0]@ref, pack[1]@ref)\n    return best.score\n", "ComparisonLoanConflict_Kd: let pack: Array<Row{s}> = [Row.init(rows[0].name, 3), Row.init(rows[1].name, 9)]")]
    [InlineData("made-out-i", "func pick(rows: ref{origin s}/Array<Row{s}>) -> ref{s}/Row{s}\n    let make = func [] () => " + Better + "    let better = make()\n    let pack: Array<Row{s}> = [Row.init(rows[0].name, 3), Row.init(rows[1].name, 9)]\n    return better.f(pack[0]@ref, pack[1]@ref)\n", "UnsatisfiedOriginRelation_Kd: return better.f(pack[0]@ref, pack[1]@ref)")]
    [InlineData("made-inner-i", "func go(rows: ref{origin s}/Array<Row{s}>) -> i32\n    let make = func [rows] ()\n        let pack: Array<Row{s}> = [Row.init(rows[0].name, 3), Row.init(rows[1].name, 9)]\n        let better = " + Better + "        return better.f(pack[0]@ref, pack[1]@ref)\n    return make().score\n", "UnsatisfiedOriginRelation_Kd: return better.f(pack[0]@ref, pack[1]@ref)")]
    public void AHelpersInferredResultIsFreshAtEachCall(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, OwnTypes + body + Main, records);

    // SPEC 10.8, 15.6.4 step 3 (the owner's O-831 (B)): what a conformance needs as evidence for a Type argument bounds none of its Origins and shortens none, so it is no own relation and
    // only checks: `a outlives b`, which `Pair is Keeper` needs, is asked of c and d as they are, while a Type that publishes it itself has b shortened to (c and d).
    // Fail-before: `evidence` was accepted.
    [Theory]
    [InlineData("evidence", "contract Keeper\n    associate Kept\nstruct Pair {origin a, origin b}\n    Self is Keeper\n    associate Kept is ref{b}/ref{a}/i32\n    public let first: ref{a}/i32\n    public let second: ref{b}/i32\nstruct Shelf<T>\n    T is Keeper\n    public let item: Option<T>\nfunc g(u: (Option<Shelf<Pair{a: x, b: y}>>) -> (), xx: Option<ref{origin x}/i32>, yy: Option<ref{origin y}/i32>) -> Option<ref{y}/i32>\n    return .None\nfunc ae<A>(f: ((A) -> (), Option<ref{m}/i32>, Option<ref{n}/i32>) -> Option<ref{r}/i32>, xx: Option<ref{origin m}/i32>, yy: Option<ref{origin n}/i32>, zz: Option<ref{origin r}/i32>) -> Option<A> => .None\nfunc k(p: ref{origin c}/i32, q: ref{origin d}/i32) -> ()\n    let t = ae(g, .Some(p), .Some(q), .None)\n", "UnprovenOriginRelation_Kd: let t = ae(g, .Some(p), .Some(q), .None)")]
    [InlineData("evidence-proven", "contract Keeper\n    associate Kept\nstruct Pair {origin a, origin b}\n    Self is Keeper\n    associate Kept is ref{b}/ref{a}/i32\n    public let first: ref{a}/i32\n    public let second: ref{b}/i32\nstruct Shelf<T>\n    T is Keeper\n    public let item: Option<T>\nfunc g(u: (Option<Shelf<Pair{a: x, b: y}>>) -> (), xx: Option<ref{origin x}/i32>, yy: Option<ref{origin y}/i32>) -> Option<ref{y}/i32>\n    return .None\nfunc ae<A>(f: ((A) -> (), Option<ref{m}/i32>, Option<ref{n}/i32>) -> Option<ref{r}/i32>, xx: Option<ref{origin m}/i32>, yy: Option<ref{origin n}/i32>, zz: Option<ref{origin r}/i32>) -> Option<A> => .None\nfunc k(p: ref{origin c}/i32, q: ref{origin d}/i32) -> ()\n    c outlives d\n    let t = ae(g, .Some(p), .Some(q), .None)\n", "")]
    [InlineData("published", "struct Pair {origin a, origin b}\n    a outlives b\n    public let first: ref{a}/i32\n    public let second: ref{b}/i32\nstruct Shelf<T>\n    public let item: Option<T>\nfunc g(u: (Option<Shelf<Pair{a: x, b: y}>>) -> (), xx: Option<ref{origin x}/i32>, yy: Option<ref{origin y}/i32>) -> Option<ref{y}/i32>\n    return .None\nfunc ae<A>(f: ((A) -> (), Option<ref{m}/i32>, Option<ref{n}/i32>) -> Option<ref{r}/i32>, xx: Option<ref{origin m}/i32>, yy: Option<ref{origin n}/i32>, zz: Option<ref{origin r}/i32>) -> Option<A> => .None\nfunc k(p: ref{origin c}/i32, q: ref{origin d}/i32) -> ()\n    let t = ae(g, .Some(p), .Some(q), .None)\n", "")]
    public void WhatAConformanceNeedsIsNoOwnRelation(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, body + Main, records);

    // SPEC 15.3.6, 10.8: an empty shelf for views, made with a function that reads one, has no value of its layer's own yet: its declared Type gives it one, and by itself the shelf is not Owned, whichever function
    // makes it, and beside a part (`.None`) that gives nothing too: what that part's own place is bound by goes on to the shelf's Origin as the relation that it is there.
    // Fail-before: each call with a written Closure beside `.None` refused the declared Type, and all were Owned.
    [Theory]
    [InlineData("plain(any)")]
    [InlineData("plain(func [] (x: ref/%) -> bool => true)")]
    [InlineData("beside(.None, any)")]
    [InlineData("beside(.None, func [] (x: ref/%) -> bool => true)")]
    [InlineData("before(any, .None)")]
    [InlineData("before(func [] (x: ref/%) -> bool => true, .None)")]
    public void AnOwnRelationThatIsHandedOnStaysOne(string call)
    {
        const string Shelf = """
        func needOwned<T>(value: T) -> ()
            T is Owned
        struct View {origin a}
            public let name: ref{a}/string
        struct Shelf<T>
            public var last: Option<T>
            let fits: (T) -> bool
            public init(fits: (T) -> bool)
                self.last = .None
                self.fits = fits@move
        func plain<T>(fits: (T) -> bool) -> Shelf<T> => Shelf.init(fits@move)
        func beside<T>(w: Option<ref/T>, fits: (T) -> bool) -> Shelf<T> => Shelf.init(fits@move)
        func before<T>(fits: (T) -> bool, w: Option<ref/T>) -> Shelf<T> => Shelf.init(fits@move)

        """;
        var made = Shelf + "func any(x: ref/View) -> bool => true\nfunc make(k: ref{origin e}/View{origin b}) -> Shelf<ref{e}/View{b}>\n    b outlives e\n    let s = " + call.Replace("%", "View{b}", StringComparison.Ordinal) + "\n    return s@move\n";
        CompilationTestHelper.AssertRecordsAtLines($"{call}: declared", made + Main, string.Empty);
        var owned = Shelf + "func any(x: ref/View{static}) -> bool => true\nfunc make() -> ()\n    let s = " + call.Replace("%", "View{static}", StringComparison.Ordinal) + "\n    needOwned(s@move)\n";
        CompilationTestHelper.AssertRecordsAtLines($"{call}: owned", owned + Main, "UnprovenConstraint_Kd: needOwned(s@move)");
    }

    // The programs that the rule opens, run: a borrow of a local through the function held, and a join of the better row with a spare one.
    [Fact]
    public void AHeldFunctionTakesABorrowOfALocal()
    {
        const string Source = OwnTypes + """
            func held(a: ref{origin s}/i32, b: ref{s}/i32) -> i32
                var v = a
                let h = hold(func [] (p: ref/ref{s}/i32) -> ref/ref{s}/i32 => p)
                let r = h.f(v@ref)@follow@follow
                v = b
                return r + v@follow
            func written(w: ref/i32) -> i32
                let v = w
                let h = hold<ref/ref{w}/i32, ref/ref{w}/i32>(func [] (x: ref/ref{w}/i32) -> ref/ref{w}/i32 => x)
                return h.f(v@ref)@follow@follow
            func best(a: ref{origin s}/i32, b: ref{s}/i32) -> i32
                let rows: Array<Row{s}> = [Row.init(a, 3), Row.init(b, 9)]
                let better = chooser(func [] (p: ref/Row{s}, q: ref/Row{s}) -> ref/Row{s} => if p.score > q.score => p else => q)
                return better.f(rows[0]@ref, rows[1]@ref).name@follow
            func joined(a: ref{origin s}/Row{s}, b: ref{s}/Row{s}, spare: ref{origin v}/Row{v}, open: bool) -> i32
                let better = chooser(func [] (p: ref/Row{s}, q: ref/Row{s}) -> ref/Row{s} => if p.score > q.score => p else => q)
                let row = if open => better.f(a, b) else => spare
                return row.name@follow
            func made(rows: ref{origin s}/Array<Row{s}>) -> i32
                let make = func [] () => chooser(func [] (p: ref/Row{s}, q: ref/Row{s}) -> ref/Row{s} => if p.score > q.score => p else => q)
                let first = make()
                let best = first.f(rows[0]@ref, rows[1]@ref)
                let pack: Array<Row{s}> = [Row.init(rows[0].name, 9), Row.init(rows[1].name, 3)]
                let second = make()
                return best.name@follow * 100 + second.f(pack[0]@ref, pack[1]@ref).name@follow
            public func main()
                let x: i32 = 7
                let y: i32 = 35
                let z: i32 = 1
                let a = Row.init(x@ref, 3)
                let b = Row.init(y@ref, 9)
                let c = Row.init(z@ref, 1)
                Console.writeLine("\(held(x@ref, y@ref)) \(written(y@ref)) \(best(x@ref, y@ref)) \(joined(a@ref, b@ref, c@ref, true)) \(joined(a@ref, b@ref, c@ref, false))")
                let rows: Array<Row> = [Row.init(x@ref, 3), Row.init(y@ref, 9)]
                Console.writeLine("\(made(rows@ref))")
            """;
        ScalarEmissionTest.EmitFixture("CallOriginOwnRelation", Source, "42 35 35 35 1\n3507\n");
    }
}
