// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>At which positions of an operand or of a destroyed Place the graph of a call or a `drop` has its own (SPEC 15.6.4; PLAN G3008).</summary>
public sealed partial class MirBorrowsTest
{
    private const string ProjectionShapes = """
        contract Src
            associate Item
        struct Box<I>
            I is Src
            public let item: I.Item
            public init(item: I.Item) => self.item = item@move
        struct Two<A, B>
            public let a: A
            public let b: B
            public init(a: A, b: B)
                self.a = a@move
                self.b = b@move

        """;

    private const string RelatingDrops = """
        struct Both {x, y, o, p}
            origin y outlives x
            let a: uniq/(ref/i32 during x) during o
            let b: uniq/(ref/i32 during y) during p
            public init(a: uniq/(ref/i32 during x) during o, b: uniq/(ref/i32 during y) during p)
                self.a = a@move
                self.b = b@move
            drop => self.a@follow = self.b@follow

        """;

    // Per hidden part of `v`, the positions of `v` that it stands at: a projection, which the whole need not show, at those of its root.
    [Theory]
    [InlineData("T", "T: 0")]
    [InlineData("Two<T, Option<T>>", "T: 0")]
    [InlineData("Two<T, Box<I>>", "T: 0; I.Item: 1")]
    [InlineData("Two<I.Item, Box<I>>", "I.Item: 0 1")]
    [InlineData("Box<I.Item>", "I.Item.Item: 0")]
    public void AHiddenPartIsDestroyedWhereItsRootStands(string type, string expected)
        => Assert.Equal(expected, Standing(type, static (c, whole, other) =>
        {
            var parts = new List<BoundType>();
            var visitor = new ErasedParts(parts);
            _ = MirTypes.Destruction(c.Types, whole, [], ref visitor);
            return parts;
        }));

    // A part whose root the whole does not have either may stand anywhere in it.
    [Fact]
    public void APartThatNothingPlacesStandsEverywhere()
        => Assert.Equal("I.Item: 0 1", Standing("Two<T, ref/i32 during a>", static (_, _, other) => [other]));

    // SPEC 15.6.4, 16.3: a `drop` writes what stands at y to x, as its Type's premise allows; each call that gives such a value has that premise, so it has tied
    // the two at its result, and the graph of the `drop` ties nothing.
    [Theory]
    [InlineData("init", "Both.init(a@move, b@move)")]
    [InlineData("made", "made(a@move, b@move)")]
    public void WhatADropRelatesItsValuesGiverHasTied(string callee, string call)
    {
        const string made = """
            func made(a: uniq/(ref/i32 during k) during o, b: uniq/(ref/i32 during l) during p) -> Both{s}
                origin s.x == k
                origin s.y == l
                origin s.o == o
                origin s.p == p
                return Both.init(a@move, b@move)
            func f(a: uniq/(ref/i32 during k) during o, b: uniq/(ref/i32 during l) during p)
                origin l outlives k

            """;
        var graph = CallGraph($"{RelatingDrops}{made}    let d = {call}\n", x => x.Symbol?.Name == callee);
        Assert.Contains("-1.1>-1.0", graph.Ties.Split(' '));
    }

    // The positions of a call are its contract's: per input, then of the result, the node of each, the operand's positions that stand there, `+` for an exit
    // and `*` for one that stands at two places. Two names of the callee are two nodes where the call has one Origin; one name is one, whatever
    // the call has there. Where the caller proves a hidden part Owned no Loan stands, so nothing leaves there and no relation lasts. After `|` those that do.
    [Theory]
    [InlineData("func g<A, B>(x: uniq/(Array<A>, Array<B>), v: B) => ()\n", "(x: uniq/(Array<ref/i32 during k>, Array<ref/i32 during k>), v: ref/i32 during k)", "g(x, v)", "0:0 1:1+ 2:1+; 2:0;  | ")]
    [InlineData("func g<T>(t: (uniq/T during p, uniq/T during q)) => ()\n", "(v: uniq/(ref/i32 during a), w: uniq/(ref/i32 during a))", "g((v, w))", "0:0 1:1+* 2:2;  | 0.1>0.1")]
    [InlineData("func g(x: (ref/i32 during p, ref/i32 during p)) => ()\n", "(v: ref/i32 during a, w: ref/i32 during b)", "g((v, w))", "0:0,1;  | ")]
    [InlineData("func g<T>(x: T) -> (T, T)\n    T is Copy\n    return (x, x)\n", "(v: ref/i32 during a, w: ref/i32 during b)", "let r: (ref/i32 during a, ref/i32 during a) = g(v)", "0:0; 0:0+ | ")]
    [InlineData("func g<T>(x: uniq/Array<T>, v: T) => ()\n", "<U>(x: uniq/Array<U>, v: U)", "g(x, v@move)", "0:0 1:1+; 1:0+;  | 0.1>1.0 1.0>0.1")]
    [InlineData("func g<T>(start: T, end: T) => ()\n", "<U>(x: U, y: U)", "g(x@move, y@move)", "0:0+; 0:0+;  | 0.0>1.0 1.0>0.0")]
    [InlineData("func g<T>(start: T, end: T) => ()\n", "<U>(x: U, y: U)\n    U is Owned", "g(x@move, y@move)", "-1:0; -1:0;  | ")]
    [InlineData("func g<T>(x: uniq/Array<T>, v: T) => ()\n", "<U>(x: uniq/Array<U>, v: U)\n    U is Owned", "g(x, v@move)", "0:0 -1:1; -1:0;  | ")]
    public void ACallsPositionsAreItsContracts(string callee, string signature, string call, string positions)
    {
        var graph = CallGraph($"{callee}func f{signature}\n    {call}\n", static x => x.Symbol?.Name == "g");
        Assert.Equal(positions, $"{graph.Positions} | {graph.Ties}");
    }

    // SPEC 15.6, 7.7.4: a Function Type's environment is Owned, so its signature is no place of its own: what such a callable takes comes out again only by its
    // result or by what it may write. `child` is a Loan of `v`; the callable gets it beside a T, or beside a value that names its Origin too, by `uniq` or by `ref`.
    [Theory]
    [InlineData("uniq", "", "v@follow = 5")]
    [InlineData("ref", "", "")]
    [InlineData("uniq", "both<T, uniq/i32 during o>(s@uniq, child@move, set@move, see@move)", "v@follow = 5")]
    [InlineData("ref", "both<T, uniq/i32 during o>(s@uniq, child@move, set@move, see@move)", "")]
    public void AFunctionTypesSignatureIsNoPlaceOfItsOwn(string layer, string handed, string conflict)
        => Assert.Equal(conflict.Length == 0 ? conflict : $"ComparisonLoanConflict_Kd {conflict}", Records($$"""
            func both<T, E>(x: uniq/T, y: E, set: ({{layer}}/T, E) -> (), see: (ref/T) -> ()) -> ()
                set(x@follow@{{layer}}, y@move)
                see(x@follow@ref)
            func f<T>(value: uniq/i32 during o, other: T, set: ({{layer}}/T, uniq/i32 during o) -> (), see: (ref/T) -> ()) -> ()
                var v = value@move
                var s = other@move
                let child: uniq/i32 during o = v
                {{(handed.Length == 0 ? $"set(s@{layer}, child@move)" : handed)}}
                v@follow = 5
            public func main() => ()

            """));

    // What a callable inside such a signature gives goes to the function called: no value that the signature gives, at an Origin of the inner call or at none.
    [Theory]
    [InlineData("uniq", "(ref/T) -> ref/i32", "ComparisonLoanConflict_Kd v@follow = 5")]
    [InlineData("ref", "(ref/T) -> ref/i32", "")]
    [InlineData("ref", "(T) -> T", "")]
    public void ACallableInsideASignatureGivesNothingOutOfIt(string layer, string inner, string records)
        => Assert.Equal(records, Records($$"""
            func both<T, E>(x: uniq/T, y: E, key: {{inner}}, set: ({{layer}}/T, E, {{inner}}) -> ()) -> () => set(x@follow@{{layer}}, y@move, key@move)
            func f<T>(value: uniq/i32 during o, other: T, key: {{inner}}, set: ({{layer}}/T, uniq/i32 during o, {{inner}}) -> ()) -> ()
                var v = value@move
                var s = other@move
                let child: uniq/i32 during o = v
                both<T, uniq/i32 during o>(s@uniq, child@move, key@move, set@move)
                v@follow = 5
            public func main() => ()

            """));

    // SPEC 15.6.4, 15.3.6, 15.3.7: what a callable that no one sees leaves at an Origin that each call chooses comes from all that outlives the meet of what its
    // signature has above that Origin, and goes on to what all of these outlive: not into a list of the Type, nor by one that leaves nothing. What it leaves at a meet
    // that a Type stores a part at comes from all that outlives that meet.
    [Theory]
    [InlineData("func at<T, U>(t: ref/T during q, u: U, f: (ref/T, U) -> ref/i32) -> ref/i32 during q => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref/T during q, u: U, f: (ref/T, U) -> ref/i32) -> ref/i32 during q => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "tp.0@follow", "")]
    [InlineData("func at<T, U>(t: ref/T during q, u: U, f: (ref/T, U) -> ref/i32) -> ref/i32 during q => f(t, u@move)\n", "let u = if y > 5 => tp.0 else => x[0]@ref\n    let r = at(tp@ref, u, key)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func see<T, U>(t: ref/T during q, u: U, f: (ref/T, U) -> ()) -> ref/T during q\n    f(t, u@move)\n    return t\nfunc seen(p: ref/(ref/i32 during s, ref/i32 during t), k: ref/i32 during (s and t)) => ()\n", "let r = see(tp@ref, x[0]@ref, seen)", "r@follow.0@follow", "")]
    [InlineData("func has<T, U>(ts: uniq/T, p: ref/U, eq: (ref/T, ref/U) -> bool) -> bool => eq(ts@follow@ref, p)\nfunc eqv(a: ref/(ref/i32 during s, ref/i32 during t), b: ref/(ref/i32 during u)) -> bool => a@follow.0@follow == b@follow@follow\n", "let k = x[0]@ref\n    let r = has(tp@uniq, k@ref, eqv)", "tp.0@follow", "")]
    [InlineData("struct Two {a, b}\n    public var p: ref/i32 during a\n    public var q: ref/i32 during b\n    public var r: ref/i32 during (a and b)\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put(t: uniq/Two{q}, v: ref/i32 during (q.a and q.b)) => t@follow.r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var w = Two.init(y@ref, z@ref)\n    both(w@uniq, x[0]@ref, put)", "w.r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref/T during q, u: U, f: (ref/T, U) -> ref/i32) -> ref/i32 during q => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "y", "")]
    [InlineData("func at<T, U>(t: ref/T during q, u: U, f: (ref/T, U) -> ref/i32) -> ref/i32 during q => f(t, u@move)\nfunc keyT(p: ref/(ref/i32 during s, ref/i32 during t) during d, k: (ref/i32 during (s and t), i32)) -> ref/i32 during d => k.0\n", "let r = at(tp@ref, (x[0]@ref, 7), keyT)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref/T during q, u: U, f: (ref/T, U) -> ref/i32) -> ref/i32 during q => f(t, u@move)\nfunc keyT(p: ref/(ref/i32 during s, ref/i32 during t) during d, k: (ref/i32 during (s and t), i32)) -> ref/i32 during d => k.0\n", "let r = at(tp@ref, (x[0]@ref, 7), keyT)", "y", "")]
    [InlineData("struct Two {a, b}\n    public var p: ref/i32 during a\n    public var q: ref/i32 during b\n    public var r: ref/i32 during (a and b)\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put(t: uniq/Array<Two{q}>, v: ref/i32 during (q.a and q.b)) => t@follow[0].r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var o = [Two.init(y@ref, z@ref)]\n    both(o@uniq, x[0]@ref, put)", "o[0].r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("struct Two {a, b}\n    public var p: ref/i32 during a\n    public var q: ref/i32 during b\n    public var r: ref/i32 during (a and b)\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put(t: uniq/Array<Two{q}>, v: ref/i32 during (q.a and q.b)) => t@follow[0].r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var o = [Two.init(y@ref, z@ref)]\n    both(o@uniq, x[0]@ref, put)", "y", "")]
    public void AnUnseenCallableLeavesWhatLeadsToTheMeetAboveIt(string callee, string call, string use, string records)
        => Assert.Equal(records, Records($$"""
            {{callee}}func key(p: ref/(ref/i32 during s, ref/i32 during t) during d, k: ref/i32 during (s and t)) -> ref/i32 during d => k
            public func main()
                var x: Array<i32> = [41]
                let y = 2
                let z = 3
                var tp = (y@ref, z@ref)
                {{call}}
                x = []
                Console.writeLine("\({{use}})")

            """));

    // SPEC 15.2.3, 15.6.4: the Origins of a projection may be any that its subject and arguments name: a Loan at one of them comes to it in a body that no one sees,
    // one at an Origin of another projection does not.
    [Theory]
    [InlineData("read(f.give(y@ref))", "y = 5", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("read(f.give(y@ref))", "see(f@move)", "ComparisonLoanConflict_Kd f")]
    [InlineData("read(f.give(y@ref))", "z = 5", "")]
    [InlineData("deep(f.give(y@ref))", "y = 5", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("pair(f.give(y@ref), f.give(z@ref))", "y = 5", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("first(f.give(y@ref), f.give(z@ref))", "y = 5", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("first(f.give(y@ref), f.give(z@ref))", "z = 5", "")]
    [InlineData("read(f.give(y@ref))\n    put(f.give(z@ref), x@uniq)", "z = 5", "ComparisonLoanConflict_Kd z = 5")]
    public void AProjectionTakesWhatStandsAtTheOriginsThatItNames(string value, string write, string records)
        => Assert.Equal(records, Records($$"""
            contract E
                associate Item
                func item(self: ref/Self) -> Self.Item
            contract R
                associate Item is E
                func item(self: ref/Self) -> Self.Item
            contract G
                associate Pl(a, b) is R
                func give(self: ref/Self during a, y: ref/i32 during b) -> Self.Pl(a, b)
            func see<T>(x: T) => ()
            func read<V>(v: V) -> V.Item
                V is R
                return v.item()
            func deep<V>(v: V) -> V.Item.Item
                V is R
                let i = v.item()
                return i.item()
            func pair<V>(v: V, w: V) -> (V.Item, V.Item)
                V is R
                return (v.item(), w.item())
            func first<V, W>(v: V, w: W) -> V.Item
                V is R
                W is R
                see(w.item())
                return v.item()
            func put<V>(v: V, o: uniq/V.Item)
                V is R
                o@follow = v.item()
            func g<F>(f: F)
                F is G
                var y = 1
                var z = 2
                var x = {{value}}
                {{write}}
                see(x@move)
            public func main() => ()

            """));

    // SPEC 15.2.3, 15.6.4: what comes to a projection by an Origin that its Type names goes on by that one alone, not by those of its root, which are fixed
    // in the body: so a guard that is gone leaves nothing in what it was made from.
    [Theory]
    [InlineData("UniqIterable", "see(d.iterateUniq())\n    see(d.iterateUniq())", "")]
    [InlineData("UniqIterable", "var i = d.iterateUniq()\n    see(i.next())\n    see(i@move)\n    see(d@move)", "")]
    [InlineData("UniqIterable", "var i = d.iterateUniq()\n    see(d@move)\n    see(i@move)", "ComparisonLoanConflict_Kd d")]
    [InlineData("Lock", "see(d.lock())\n    see(d.lock())", "")]
    [InlineData("Lock", "var g = d.lock()\n    see(g.ev())\n    see(g@move)\n    see(d.lock())", "")]
    [InlineData("Lock", "var g = d.lock()\n    let x = g.ev()\n    see(g@move)\n    see(d@move)\n    see(x@move)", "ComparisonLoanConflict_Kd d")]
    [InlineData("Lock", "var g = d.lock()\n    var x = g.ev()\n    var y = g.ev()\n    trade(x@uniq, y@uniq)\n    see((x@move, y@move, g@move))\n    see(d@move)", "")]
    [InlineData("Lock", "var g = d.lock()\n    var x = g.ev()\n    var y = g.ev()\n    trade(x@uniq, y@uniq)\n    see((x@move, g@move))\n    see(d@move)\n    see(y@move)", "ComparisonLoanConflict_Kd d")]
    [InlineData("Lock", "var g = d.lock()\n    var xs = [g.ev()]\n    xs.append(g.ev())\n    see((xs@move, g@move))\n    see(d@move)", "")]
    public void AChainOverAProjectionKeepsTheOriginByWhichItCame(string contract, string body, string records)
        => Assert.Equal(records, Records($$"""
            contract Ev
                associate It
                func ev(self: uniq/Self) -> Self.It
            contract Lock
                associate Guard(a) is Ev
                func lock(self: uniq/Self during a) -> Self.Guard(a)
            func see<T>(x: T) => ()
            func trade<T>(x: uniq/T, y: uniq/T) => ()
            func f<C>(c: C)
                C is {{contract}}
                var d = c@move
                {{body}}
            public func main() => ()

            """));

    // SPEC 15.6.4 (PLAN G3193): the run that reads what projections name asks the body's relations which Loans may stand at a slot; one that comes over a call
    // without a relation of the body, as by a callable that is handed on, is held by the run before it.
    [Theory]
    [InlineData("x = 5\n    return r@follow", "ComparisonLoanConflict_Kd x = 5")]
    [InlineData("let n = r@follow\n    x = 5\n    return n", "")]
    public void ALoanWithoutARelationOfTheBodyIsHeldBesideAProjection(string end, string records)
        => Assert.Equal(records, Records($$"""
            func see<T>(x: T) => ()
            func give<F, T>(t: ref/T during q, f: ref/F) -> ref/i32 during q
                F is Callable<(ref/T) -> ref/i32>
                return f(t)
            func f<C>(c: C) -> i32
                C is UniqIterable
                var d = c@move
                see(d.iterateUniq())
                var x = 1
                let y = 2
                var p = y@ref
                let k: ref/i32 during p = x@ref
                let g = func [k] (a: ref/(ref/i32 during p)) -> ref/i32 => k
                let r = give(p@ref, g@ref)
                {{end}}
            public func main() => ()

            """));

    // SPEC 15.6: a relation holds from its operation on. k was made before the call that gave the reference; what the store puts in a stands in a from then on.
    [Theory]
    [InlineData("", "let u = id(a@uniq)\n    u@follow = k@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("", "let t = (id(a@uniq), 1)\n    t.0@follow = k@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("V is Copy\n    ", "let u = id(a@uniq)\n    u@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("V is Copy\n    ", "let t = (id(a@uniq), 1)\n    t.0@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("V is Copy\n    ", "let u = id(b@uniq)\n    u@follow = k", "")]
    [InlineData("V is Copy\n    ", "let u = id(a@uniq)\n    if c\n        u@follow = k\n        return", "")]
    [InlineData("", "let u = id(a@uniq)\n    if c\n        u@follow = k@move\n        see(a@ref)\n        return\n    do\n        let gone = k@move\n    u@follow = b@move", "")]
    [InlineData("", "let u = id(a@uniq)\n    if c\n        u@follow = b@move\n        see(a@ref)\n        return\n    u@follow = k@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AStoreGoesToAllThatItsStorageLeadsToByThen(string premise, string store, string records)
        => Assert.Equal(records, Records($$"""
            func id<T>(x: uniq/T during s) -> uniq/T during s => x
            func g<V>(h: (uniq/i32 during w) -> V, y: uniq/i32 during w, o: V, q: V, see: (ref/V) -> (), c: bool) -> ()
                {{premise}}var a = o@move
                var b = q@move
                let k = h(y@follow@uniq)
                {{store}}
                y@follow = 5
                see(a@ref)
            public func main() => ()

            """));

    // The same of `uniq/` layers that are written out, which end without a use: also where the storage that k leads to began after the call.
    [Theory]
    [InlineData("id(a@uniq)@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("let t = (id(a@uniq), 1)\n    t.0@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("let u = id(a@uniq)\n    var s = y@follow@ref\n    var r = s@uniq\n    let l = r@uniq\n    u@follow = l", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("id(b@uniq)@follow = k", "")]
    [InlineData("var s4 = one@ref\n    var s5 = one@ref\n    var r4 = s4@uniq\n    var u = id(r4@uniq)\n    if c\n        u = id(r2@uniq)\n    else\n        u@follow = r3@move\n    u@follow = s5@uniq\n    y@follow = 5\n    let d = r2@follow@follow", "")]
    [InlineData("let u = id(a@uniq)\n    if c\n        u@follow = k\n        return 0", "")]
    // On one path a has what is stored there, on another k: the two are one Origin on neither (PLAN G3342).
    [InlineData("let u = id(a@uniq)\n    if c\n        u@follow = k\n        return a@follow@follow@follow\n    u@follow = b@move", "")]
    [InlineData("let u = id(a@uniq)\n    if c\n        u@follow = b@move\n        return a@follow@follow@follow\n    u@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("let u = id(a@uniq)\n    var t = (b@move, 1)\n    if c\n        u@follow = t.0@move\n        return a@follow@follow@follow\n    t.0 = k", "")]
    [InlineData("let u = id(a@uniq)\n    var t = (b@move, 1)\n    t.0 = k\n    if c\n        u@follow = t.0@move\n        return a@follow@follow@follow\n    u@follow = t.0@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("let u = a@uniq\n    if c\n        u@follow = k\n        return a@follow@follow@follow\n    u@follow = b@move", "")]
    [InlineData("let u = a@uniq\n    if c\n        u@follow = b@move\n        return a@follow@follow@follow\n    u@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("let u = a@uniq\n    var t = (b@move, 1)\n    if c\n        u@follow = t.0@move\n        return a@follow@follow@follow\n    t.0 = k", "")]
    [InlineData("let u = a@uniq\n    var t = (b@move, 1)\n    t.0 = k\n    if c\n        u@follow = t.0@move\n        return a@follow@follow@follow\n    u@follow = t.0@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("var s4 = one@ref\n    var r4 = s4@uniq\n    var u = id(b@uniq)\n    if c\n        u = id(a@uniq)\n    else\n        u@follow = k\n    u@follow = r4@uniq", "")]
    [InlineData("var s4 = one@ref\n    var r4 = s4@uniq\n    var u = id(b@uniq)\n    if c\n        u = id(a@uniq)\n    u@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    // What the storage led to on another path, or a storage that the value's giver takes later, has nothing of k.
    [InlineData("var s4 = one@ref\n    var s5 = one@ref\n    var p = (s4@uniq, 1)\n    if c\n        p.0 = r3@move\n        if one == 1\n            y@follow = 5\n            return s5@follow\n    else\n        p = (s5@uniq, 2)\n    let d = p.0@follow@follow", "")]
    [InlineData("var s4 = one@ref\n    var s5 = one@ref\n    var p = (s4@uniq, 1)\n    if c\n        p.0 = r3@move\n        if one == 1\n            y@follow = 5\n            return s4@follow\n    else\n        p = (s5@uniq, 2)\n    let d = p.0@follow@follow", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("var s4 = one@ref\n    var s5 = one@ref\n    var s6 = one@ref\n    var q = r3@move\n    var t = s5@uniq\n    if c\n        t = q@move\n        q = s4@uniq\n        if one == 1\n            y@follow = 5\n            return s4@follow\n    var p = (s6@uniq, 1)\n    p.0 = q@move\n    let d = t@follow@follow + p.0@follow@follow", "")]
    [InlineData("var s4 = one@ref\n    var s5 = one@ref\n    var s6 = one@ref\n    var q = r3@move\n    var t = s5@uniq\n    if c\n        t = q@move\n        q = s4@uniq\n        if one == 1\n            y@follow = 5\n            return t@follow@follow\n    var p = (s6@uniq, 1)\n    p.0 = q@move\n    let d = t@follow@follow + p.0@follow@follow", "ComparisonLoanConflict_Kd y@follow = 5")]
    // So do the elements of one Array literal: they have one Type.
    [InlineData("var m = k\n    let l = [id(b@uniq), m@uniq]", "")]
    [InlineData("var m = k\n    let l = [id(a@uniq), m@uniq]", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AStoreGoesToAllThatItsStorageLeadsToThroughWrittenLayers(string store, string records)
        => Assert.Equal(records, Records($$"""
            func id<T>(x: uniq/T during s) -> uniq/T during s => x
            func g(y: uniq/i32 during w, c: bool) -> i32
                let one = 1
                var s1 = one@ref
                var s2 = one@ref
                var s3 = one@ref
                var r1 = s1@uniq
                var r2 = s2@uniq
                var r3 = s3@uniq
                var a = r1@uniq
                var b = r2@uniq
                let k = r3@uniq
                k@follow@follow = y@follow@ref
                {{store}}
                y@follow = 5
                return a@follow@follow@follow
            public func main() => ()

            """));

    // SPEC 15.6: each part of a value is equal to the part of the storage that it is put in, whichever comes first: the Loan at s1 comes to r.1, or to q.1, by both parts.
    [Theory]
    [InlineData("(s1@uniq, q.0@move)", "(p.0@move, p.1@move)", "q.1", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("(q.0@move, s1@uniq)", "(p.1@move, p.0@move)", "q.1", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("(s1@uniq, q.0@move)", "(p.0@move, p.1@move)", "r.1", "")]
    [InlineData("(p.0@move, p.1@move, r.0@move)", "(s1@uniq, q.0@move, q.1@move)", "r.1", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("(r.0@move, p.1@move, p.0@move)", "(q.1@move, q.0@move, s1@uniq)", "r.1", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("(p.1@move, r.0@move, p.0@move)", "(q.0@move, q.1@move, s1@uniq)", "r.1", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("(p.0@move, p.1@move, r.0@move)", "(s1@uniq, q.0@move, s2@uniq)", "r.1", "")]
    [InlineData("s3@uniq", "if c => p.0@move else => s1@uniq", "p.1", "")]
    public void ThePartsOfAStorePassOnInAnyOrder(string storage, string value, string end, string records)
        => Assert.Equal(records, Records($$"""
            func id<T>(x: uniq/T during s) -> uniq/T during s => x
            func halves<T>(x: uniq/(T, T) during s) -> (uniq/T during s, uniq/T during s) => (x@follow.0@uniq, x@follow.1@uniq)
            func g(y: uniq/i32 during w, c: bool) -> i32
                let one = 1
                var s1 = one@ref
                var s2 = one@ref
                var s3 = one@ref
                var ps = (one@ref, one@ref)
                var qs = (one@ref, one@ref)
                var rs = (one@ref, one@ref)
                let p = halves(ps@uniq)
                let q = halves(qs@uniq)
                let r = halves(rs@uniq)
                s1 = y@follow@ref
                var a = {{storage}}
                let u = id(a@uniq)
                let v = {{value}}
                u@follow = v@move
                y@follow = 5
                return {{end}}@follow@follow
            public func main() => ()

            """));

    // SPEC 15.6.4: a body that calls a Closure passes on what an unseen callable that the Closure holds may leave: what comes to it by the Closure's own relations.
    [Theory]
    [InlineData("b@follow[0]@ref", "ComparisonLoanConflict_Kd b@follow = []")]
    [InlineData("e", "")]
    public void AnUnseenCallableOfAHeldClosureLeavesByItsRelations(string value, string records)
        => Assert.Equal(records, Records($$"""
            func see<Q>(x: ref/Q) => ()
            func each<X, F>(x: X, f: uniq/F)
                F is Callable<uniq, (X) -> ()>
                f(x@move)
            func use<T>(b: uniq/Array<i32> during w, h: uniq/T during y, lend: (uniq/T during y) -> uniq/(ref/i32 during w) during y, e: ref/i32 during w)
                origin w outlives y
                var o: Option<uniq/(ref/i32 during w) during y> = .None
                let s = o@uniq
                var c = func [s@move, lend@move] (x: uniq/T during y) => s@follow = .Some(lend(x))
                each(h, c@uniq)
                see(1@ref)
                match o@move
                    .Some(let p) => p@follow = {{value}}
                    .None => ()
                b@follow = []
            public func main() => ()

            """));

    // SPEC 15.6.4 (PLAN G3332): a hidden part that names an Origin which the signature chooses (`Self.View(a)`, `F.Pl(e)`) stands above the chosen Origin at some
    // choice. Where the contract relates none like it to its result, nothing comes there: a view by a key keeps nothing of the key, nor has one that nobody made.
    // Where it does, the result has all that the callable was given. The last row hands `vw` over where its contract is known.
    [Theory]
    [InlineData("contract Store<K>\n    associate View(a)\n    func find(self: ref/Self during a, key: ref/K) -> Option<Self.View(a)>\nfunc has<S, K, U>(s: ref/S, key: ref/K, other: U) -> U\n    S is Store<K>\n    match s.find(key)\n        .Some(let v) => return other@move\n        .None => return other@move\nfunc run<S>(s: ref/S, y: uniq/Array<i32> during v) -> i32\n    S is Store<ref/i32 during v>\n    let z = 2\n    let k: ref/i32 during v = y@follow[0]@ref\n    let r = has(s, k@ref, z@ref)\n    y@follow = []\n    return r@follow\n", "")]
    [InlineData("contract Gp\n    associate Pl(a)\n    func give(self: ref/Self during a) -> Self.Pl(a)\ncontract Vw<F, U>\n    F is Gp\n    func vw(self: ref/Self, i: ref/i32 during e, p: ref/F.Pl(e) during d, u: U) -> ref/i32 during d\nfunc app<C, F, U>(c: ref/C, g: ref/F, t: ref/i32 during z, u: U) -> ref/i32 during z\n    F is Gp\n    C is Vw<F, U>\n    return t\nfunc run<C, F>(c: ref/C, g: ref/F, y: uniq/Array<i32> during v) -> i32\n    F is Gp\n    C is Vw<F, ref/i32 during v>\n    let z = 2\n    let k: ref/i32 during v = y@follow[0]@ref\n    let r = app(c, g, z@ref, k)\n    y@follow = []\n    return r@follow\n", "")]
    [InlineData("contract Gp\n    associate Pl(a)\n    func give(self: ref/Self during a) -> Self.Pl(a)\ncontract Vw<F, U>\n    F is Gp\n    func vw(self: ref/Self, i: ref/i32 during e, p: ref/F.Pl(e) during d, u: U) -> ref/i32 during d\nfunc app<C, F, U>(c: ref/C during q, f: ref/F, i: ref/i32 during e, p: ref/F.Pl(e) during q, u: U) -> ref/i32 during q\n    F is Gp\n    C is Vw<F, U>\n    return c.vw(i, p, u@move)\nfunc run<C, F>(c: ref/C during q, f: ref/F, i: ref/i32 during e, p: ref/F.Pl(e) during q, y: uniq/Array<i32> during v) -> i32\n    F is Gp\n    C is Vw<F, ref/i32 during v>\n    let k: ref/i32 during v = y@follow[0]@ref\n    let r = app(c, f, i, p, k)\n    y@follow = []\n    return r@follow\n", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("contract Gp\n    associate Pl(a)\n    func give(self: ref/Self during a) -> Self.Pl(a)\ncontract Vw<F, T>\n    F is Gp\n    func vw(self: ref/Self, i: ref/i32 during e, p: ref/F.Pl(e) during d, t: ref/T during f) -> ref/i32 during d\n        origin f outlives d\nstruct Cc<F> {b}\n    F is Gp\n    Self is Vw<F, ref/i32 during b>\n    let l: ref/i32 during b\n    public init(l: ref/i32 during b) => self.l = l\n    public func vw(self: ref/Self, i: ref/i32 during e, p: ref/F.Pl(e) during d, t: ref/(ref/i32 during b) during f) -> ref/i32 during d\n        origin f outlives d\n        return t@follow\nfunc app<C, F, T, W>(c: ref/C, f: ref/F, t: ref/T, w: W) -> W\n    F is Gp\n    C is Vw<F, T>\n    return w@move\nfunc run<F>(c: ref/(Cc<F> during v), f: ref/F, y: uniq/Array<i32> during v) -> i32\n    F is Gp\n    let z = 2\n    let k: ref/i32 during v = y@follow[0]@ref\n    let r = app(c, f, k@ref, z@ref)\n    y@follow = []\n    return r@follow\n", "")]
    public void AHiddenPartThatTheSignatureChoosesLetsItsGroupTake(string program, string records)
        => Assert.Equal(records, Records(program + "public func main() => ()\n"));

    // The same where the callable gives its result or may write at such a part or below one, beside each program the same one that reads what nothing came to. The
    // last three: a part that names one chosen Origin twice (`F.Pr(e, e)`) is no part that has two different ones there; one that names two may be each.
    [Theory]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, p: Option<ref/F.Pl(e) during d>, u: U) -> ref/i32 during d", "f: ref/F, i: ref/i32 during e, p: Option<ref/F.Pl(e) during q>, u: U", "ref/i32 during q", "return c.vw(i, p, u@move)", "let r = app(c, f, i, p, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, p: Option<ref/F.Pl(e) during d>, u: U) -> ref/i32 during d", "f: ref/F, i: ref/i32 during e, p: Option<ref/F.Pl(e) during q>, u: U", "ref/i32 during q", "return c.vw(i, p, u@move)", "let r = app(c, f, i, p, k)", "h@follow", "")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, p: Option<ref/F.Pl(e) during d>, u: U) -> ref/i32 during d", "f: ref/F during q, i: ref/i32 during q, u: U", "ref/i32 during q", "return c.vw(i, .None, u@move)", "let r = app(c, f, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, h: ref/i32 during d, u: U) -> (Option<ref/F.Pl(e) during d>, ref/i32 during d)", "f: ref/F, i: ref/i32 during e, h: ref/i32 during q, u: U", "(Option<ref/F.Pl(e) during q>, ref/i32 during q)", "return c.vw(i, h, u@move)", "let r = app(c, f, i, h, k).1", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, p: Option<ref/F.Pl(e) during d>, u: U, o: uniq/(ref/i32 during d)) -> ()", "f: ref/F, i: ref/i32 during e, p: Option<ref/F.Pl(e) during q>, u: U, o: uniq/(ref/i32 during q)", "()", "c.vw(i, p, u@move, o)", "var r = h\n    app(c, f, i, p, k, r@uniq)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, u: U) -> Option<F.Pl(e)>", "f: ref/F, i: ref/i32 during e, u: U", "Option<F.Pl(e)>", "return c.vw(i, u@move)", "let r = app(c, f, i, k)", "f.num(i, r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, u: U) -> Option<F.Pl(e)>", "f: ref/F, i: ref/i32 during e, u: U", "Option<F.Pl(e)>", "return c.vw(i, u@move)", "let n = f.num(i, app(c, f, i, k))", "n", "")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, o: uniq/Option<F.Pl(e)>, u: U) -> ()", "f: ref/F, i: ref/i32 during e, o: uniq/Option<F.Pl(e)>, u: U", "()", "c.vw(i, o, u@move)", "var r: Option<F.Pl(e)> = .None\n    app(c, f, i, r@uniq, k)", "f.num(i, r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, o: uniq/Option<F.Pl(e)>, u: U) -> ()", "f: ref/F, i: ref/i32 during e, o: uniq/Option<F.Pl(e)>, u: U", "()", "c.vw(i, o, u@move)", "var r: Option<F.Pl(e)> = .None\n    app(c, f, i, r@uniq, k)\n    let n = f.num(i, r@move)", "n", "")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, p: Option<ref/F.Pl(e) during d>, m: Option<ref/F.Ql(e) during d>, u: U) -> ref/i32 during d", "f: ref/F, i: ref/i32 during e, p: Option<ref/F.Pl(e) during q>, h: ref/i32 during q, u: U", "ref/i32 during q", "_ = c.vw(i, .None, .None, u@move)\n    return h", "let r = app(c, f, i, p, h, k)", "r@follow", "")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, p: Option<ref/F.Pr(e, e) during d>, u: U) -> ref/i32 during d", "f: ref/F, i: ref/i32 during e, p: Option<ref/F.Pr(e, q) during q>, h: ref/i32 during q, u: U", "ref/i32 during q", "_ = c.vw(i, .None, u@move)\n    return h", "let r = app(c, f, i, .None, h, k)", "r@follow", "")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, p: Option<ref/F.Pr(e, e) during d>, u: U) -> ref/i32 during d", "f: ref/F, i: ref/i32 during e, p: Option<ref/F.Pr(e, e) during q>, h: ref/i32 during q, u: U", "ref/i32 during q", "return c.vw(i, p, u@move)", "let r = app(c, f, i, .None, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32 during e, j: ref/i32 during g, p: Option<ref/F.Pr(e, g) during d>, u: U) -> ref/i32 during d", "f: ref/F, i: ref/i32 during e, p: Option<ref/F.Pr(e, q) during q>, h: ref/i32 during q, u: U", "ref/i32 during q", "return c.vw(i, h, p, u@move)", "let r = app(c, f, i, .None, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    public void AHiddenPartAtSomeChoiceLeadsToEachOneLikeIt(string requirement, string parameters, string result, string body, string call, string use, string records)
        => Assert.Equal(records, Records($$"""
            contract Gp
                associate Pl(a)
                associate Ql(a)
                associate Pr(a, c)
                func num(self: ref/Self, j: ref/i32 during a, x: Option<Self.Pl(a)>) -> i32
            contract Vw<F, U>
                F is Gp
                {{requirement}}
            func app<C, F, U>(c: ref/C, {{parameters}}) -> {{result}}
                F is Gp
                C is Vw<F, U>
                {{body}}
            func run<C, F>(c: ref/C, f: ref/F during q, i: ref/i32 during e, p: Option<ref/F.Pl(e) during q>, h: ref/i32 during q, y: uniq/Array<i32> during v) -> i32
                F is Gp
                C is Vw<F, ref/i32 during v>
                let k: ref/i32 during v = y@follow[0]@ref
                {{call}}
                y@follow = []
                return {{use}}
            public func main() => ()

            """));

    // SPEC 15.6.4: what the body gives a callable at one of the parts that a part of its signature may be, the callable may leave anywhere: beside the row of each
    // way the same program that reads it before the Loan ends. `Fw` hands it on, and its contract is one that the caller knows.
    [Theory]
    [InlineData("func pt(self: ref/Self, i: ref/i32 during e, p: Option<F.Pl(e)>) -> Option<F.It>", "f: ref/F, i: ref/i32 during e, p: Option<F.Pl(e)>", "Option<F.It>", "return c.pt(i, p@move)", "let r = app(c, f, i, p@move)", "f.num(r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func pt(self: ref/Self, i: ref/i32 during e, p: Option<F.Pl(e)>) -> Option<F.It>", "f: ref/F, i: ref/i32 during e, p: Option<F.Pl(e)>", "Option<F.It>", "return c.pt(i, p@move)", "let n = f.num(app(c, f, i, p@move))", "n", "")]
    [InlineData("func pt(self: ref/Self, i: ref/i32 during e, p: Option<F.Pl(e)>, o: uniq/Option<F.It>) -> ()", "f: ref/F, i: ref/i32 during e, p: Option<F.Pl(e)>, o: uniq/Option<F.It>", "()", "c.pt(i, p@move, o)", "var r: Option<F.It> = .None\n    app(c, f, i, p@move, r@uniq)", "f.num(r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func pt(self: ref/Self, i: ref/i32 during e, j: ref/i32 during g, p: Option<F.Pl(e)>) -> Option<F.Pl(g)>", "f: ref/F, i: ref/i32 during e, j: ref/i32 during g, p: Option<F.Pl(e)>", "Option<F.Pl(g)>", "return c.pt(i, j, p@move)", "let j = 8\n    let r = app(c, f, i, j@ref, p@move)", "f.own(j@ref, r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func pt(self: ref/Self, i: ref/i32 during e, p: Array<Option<F.Pl(e)>>) -> Option<F.It>", "f: ref/F, i: ref/i32 during e, p: Option<F.Pl(e)>", "Option<F.It>", "return c.pt(i, [p@move])", "let r = app(c, f, i, p@move)", "f.num(r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func pt(self: ref/Self, i: ref/i32 during e, p: Option<F.Pl(e)>) -> Option<F.It>", "f: ref/F, i: ref/i32 during e, p: Option<F.Pl(e)>", "Option<F.It>", "return c.pt(i, p@move)", "let w = Fw<C, F>.init(c)\n    let r = w.pt(i, p@move)", "f.num(r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func pt(self: ref/Self, i: ref/i32 during e, p: Option<F.Pl(e)>) -> Option<F.It>", "f: ref/F, i: ref/i32 during e, p: Option<F.Pl(e)>", "Option<F.It>", "return c.pt(i, p@move)", "let w = Fw<C, F>.init(c)\n    let n = f.num(w.pt(i, p@move))", "n", "")]
    public void AHiddenPartThatABodyGivesACallableLeadsToAllThatItLeaves(string requirement, string parameters, string result, string body, string call, string use, string records)
    {
        var forward = call.Contains("Fw<", StringComparison.Ordinal) ? "self.d.pt(i, p@move)" : ".None"; // `pt` has another signature in some rows.
        Assert.Equal(records, Records($$"""
            contract Gp
                associate Pl(a)
                associate It
                func num(self: ref/Self, x: Option<Self.It>) -> i32
                func own(self: ref/Self, j: ref/i32 during a, x: Option<Self.Pl(a)>) -> i32
            contract Pt<F>
                F is Gp
                {{requirement}}
            contract Mk<F, U>
                F is Gp
                func fin(self: ref/Self, i: ref/i32 during e, u: U) -> Option<F.Pl(e)>
            struct Fw<D, F> {s}
                D is Pt<F>
                let d: ref/D during s
                let n: Option<F>
                public init(d: ref/D during s)
                    self.d = d
                    self.n = .None
                public func pt(self: ref/Self, i: ref/i32 during e, p: Option<F.Pl(e)>) -> Option<F.It> => {{forward}}
            func app<C, F>(c: ref/C, {{parameters}}) -> {{result}}
                F is Gp
                C is Pt<F>
                {{body}}
            func run<C, F>(c: ref/C, f: ref/F, i: ref/i32 during e, y: uniq/Array<i32> during v) -> i32
                F is Gp
                C is Mk<F, ref/i32 during v>
                C is Pt<F>
                let k: ref/i32 during v = y@follow[0]@ref
                let p = c.fin(i, k)
                {{call}}
                y@follow = []
                return {{use}}
            public func main() => ()

            """));
    }

    // SPEC 15.6.4, 15.2.3 (PLAN G3383): `lock` gives out `M.G(some)` at an Origin that it chooses, and the guard that `go` has is `M.G(a)`, so what `go` gives the
    // guard may go where `lock` leaves it, into M: `go`'s caller has the Loan of `h` in `m`. The premise at `M.G(a)` is a Contract of the guard, or of a guard
    // of it, or an identity: what stands in the form that this gives leads there. Without the write to `h`, which alone meets the Loan, it is accepted.
    [Theory]
    [InlineData("is Put<ref/i32 during E>", "var g = m.lock()\n    g.put(y)")]
    [InlineData("is Guard<ref/i32 during E> during A", "var g = m.lock()\n    g.put(y)")]
    [InlineData("is uniq/(ref/i32 during E) during A", "m.lock()@follow = y")]
    [InlineData("is Gq<ref/i32 during E>", "var g = m.lock()\n    var s = g.sub()\n    s.put(y)")]
    [InlineData("is Gn<ref/i32 during E>", "var g = m.lock()\n    loop\n        match g.nx()\n            .Some(let i)\n                var x = i@move\n                x.put(y)\n            .None => exit")]
    public void WhatAHelperGivesAGuardStaysInWhatItGuards(string premise, string body)
    {
        Assert.Equal("ComparisonLoanConflict_Kd h@follow = []", Records(Source("\n    h@follow = []")));
        Assert.Empty(Records(Source(string.Empty)));

        string Source(string end) => $$"""
            contract Put<E>
                func put(self: uniq/Self, x: E) -> ()
            contract Gq<E>
                associate H(b) is Put<E> for uniq/Self during b
                func sub(self: uniq/Self during b) -> Self.H(b)
            contract Gn<E>
                associate I(b) is Put<E> for uniq/Self during b
                func nx(self: uniq/Self during b) -> Option<Self.I(b)>
            contract Gp
                associate G(a) for uniq/Self during a
                func lock(self: uniq/Self during a) -> Self.G(a)
            struct Guard<T> {a}
                Self is Put<T>
                let t: uniq/T during a
                public init(t: uniq/T during a) => self.t = t
                public func put(self: uniq/Self, x: T) -> () => self.t@follow = x@move
            func go<M>(m: uniq/M during a, y: ref/i32 during b) -> ()
                M is Gp
                M.G(a) {{premise.Replace("E>", "b>", StringComparison.Ordinal).Replace("E)", "b)", StringComparison.Ordinal).Replace("during A", "during a", StringComparison.Ordinal)}}
                {{body}}
            func run<M>(m: uniq/M during o, h: uniq/Array<i32> during q) -> ()
                M is Gp
                M.G(o) {{premise.Replace("E>", "q>", StringComparison.Ordinal).Replace("E)", "q)", StringComparison.Ordinal).Replace("during A", "during o", StringComparison.Ordinal)}}
                go(m, h@follow[0]@ref){{end}}
            public func main() => ()

            """;
    }

    // SPEC 15.6.4 (PLAN G3410): the premises of a callee's body are those of the declarations around it too, whoever runs: `lock` is the struct's or the Contract's
    // (`M is Gp`), and a virtual, on whichever handle, and a requirement hand it on as a function that is seen does. The same without the write is accepted.
    [Theory]
    [InlineData("virtual", "objref", "")]
    [InlineData("virtual", "rc", "")]
    [InlineData("virtual", "objref", "contract Gq: Gp\n    func nil(self: ref/Self) -> ()\n")]
    [InlineData("self: ref/Self, ", "ref", "")]
    [InlineData("self: ref/Self, ", "ref", "contract Hb<M>\n    M is Gp\n    func nix(self: ref/Self, m: ref/M) -> ()\n")]
    [InlineData("", "ref", "")]
    public void AnUnseenCalleeIsReadWithTheConstraintsAroundIt(string receiver, string handle, string parent)
    {
        var (bound, made) = (parent.StartsWith("contract Gq", StringComparison.Ordinal) ? "Gq" : "Gp", parent.StartsWith("contract Hb", StringComparison.Ordinal) ? ": Hb<M>" : string.Empty);
        var declared = receiver == "virtual"
            ? $"open struct Vb<M>\n    M is {bound}\n    public init() => ()\n    public virtual func go(self: objref/Self, m: uniq/M during a, y: ref/i32 during b) -> ()\n" +
                "        M.G(a) is Put<ref/i32 during b>\n        var g = m.lock()\n        g.put(y)\n"
            : $"contract Hd<M>{made}\n    M is {bound}\n    func go({receiver}m: uniq/M during a, y: ref/i32 during b) -> ()\n        M.G(a) is Put<ref/i32 during b>\n";
        var (given, stated, called) = receiver == "virtual" ? ("Vb<M>", string.Empty, "d.go") : ("X", "    X is Hd<M>\n", receiver.Length == 0 ? "X.go" : "d.go");
        Assert.Equal("ComparisonLoanConflict_Kd h@follow = []", Records(Source("    h@follow = []\n")));
        Assert.Empty(Records(Source(string.Empty)));

        string Source(string end)
            => "contract Put<E>\n    func put(self: uniq/Self, x: E) -> ()\n" +
                "contract Gp\n    associate G(a) for uniq/Self during a\n    func lock(self: uniq/Self during a) -> Self.G(a)\n" + parent + declared +
                $"func run<M{(given == "X" ? ", X" : string.Empty)}>(m: uniq/M during o, h: uniq/Array<i32> during q, d: {handle}/{given}) -> ()\n    M is {bound}\n    M.G(o) is Put<ref/i32 during q>\n{stated}" +
                $"    {called}(m, h@follow[0]@ref)\n{end}public func main() => ()\n";
    }

    // The same callables bring nothing together that no premise relates: `go` uses the guard, or gives it out, and `y` goes into none.
    [Theory]
    [InlineData("open struct Vb<M>\n    M is Gp\n    public init() => ()\n    public virtual func go(self: objref/Self, m: uniq/M during a, y: ref/i32 during b) -> ()\n        m.lock().ev()\n", "objref/Vb<M>", "")]
    [InlineData("contract Hd<M>\n    M is Gp\n    func go(self: ref/Self, m: uniq/M during a, y: ref/i32 during b) -> M.G(a)\n", "ref/X", "    X is Hd<M>\n")]
    public void AnUnseenCalleeRelatesNothingThatNoPremiseDoes(string declared, string receiver, string stated)
        => Assert.Empty(Records(
            "contract Ev\n    func ev(self: ref/Self) -> ()\ncontract Gp\n    associate G(a) is Ev for uniq/Self during a\n    func lock(self: uniq/Self during a) -> Self.G(a)\n" +
            $"{declared}func run<M, X>(m: uniq/M during o, h: uniq/Array<i32> during q, d: {receiver}) -> ()\n    M is Gp\n{stated}" +
            $"    let g = d.go(m, h@follow[0]@ref)\n{(stated.Length == 0 ? string.Empty : "    g.ev()\n")}    h@follow = []\npublic func main() => ()\n"));

    // SPEC 15.6.4: two parts that two callables choose may be one where one choice for each makes them one Type: `mk` gives what `tk` is given, whichever of the
    // Origins the one or the other has twice.
    [Theory]
    [InlineData("e, e, e", "e, g, e")]
    [InlineData("e, g, e", "e, e, g")]
    [InlineData("e, g, g", "e, e, g")]
    public void TwoPartsThatCallablesChooseMayBeOne(string made, string taken)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = []", Records(Source("y@follow = []\n    see(r@move)")));
        Assert.Empty(Records(Source("see(r@move)\n    y@follow = []")));

        string Source(string end) => $$"""
            contract Gp
                associate It
                associate Pt(a, c, d)
            contract Mk<F, U>
                F is Gp
                func mk(self: ref/Self, i: ref/i32 during e, j: ref/i32 during g, u: U) -> Option<F.Pt({{made}})>
            contract Tk<F>
                F is Gp
                func tk(self: ref/Self, i: ref/i32 during e, j: ref/i32 during g, p: Option<F.Pt({{taken}})>) -> Option<F.It>
            func see<T>(x: T) => ()
            func app<C, D, F, U>(c: ref/C, d: ref/D, f: ref/F, i: ref/i32 during e, u: U) -> Option<F.It>
                F is Gp
                C is Mk<F, U>
                D is Tk<F>
                return d.tk(i, i, c.mk(i, i, u@move))
            func run<C, D, F>(c: ref/C, d: ref/D, f: ref/F, i: ref/i32 during e, y: uniq/Array<i32> during v) -> ()
                F is Gp
                C is Mk<F, ref/i32 during v>
                D is Tk<F>
                let k: ref/i32 during v = y@follow[0]@ref
                let r = app(c, d, f, i, k)
                {{end}}
            public func main() => ()

            """;
    }

    // SPEC 15.6.4, 8.2.3 (PLAN G3349): where a premise makes what a requirement gives out a Type that names another Origin, however many Contracts deep, the
    // requirement gives there what it is given at the family's own, also where a helper calls it or the Contract itself names `static`.
    [Theory]
    [InlineData("Eb<ref/i32 during b>", "m.lock(x).ev()", "Ev", "b")]
    [InlineData("Hb<ref/i32 during b>", "m.lock(x).sub().ev()", "Gq", "b")]
    [InlineData("Hb<ref/i32 during b>", "pick(m.lock(x))", "Gq", "b")]
    [InlineData("Kb<ref/i32 during b>", "m.lock(x).sup().sub().ev()", "Gr", "b")]
    [InlineData("Es", "m.lock(x).ev()", "Ev", "static")] // `static` takes no Loan.
    [InlineData("Hk\n    M.K is ref/i32 during b", "m.lock(x).sub().ev()", "Gq and Gz<Self.K>", "b")] // The form is a projection, whose own form another premise gives.
    public void AnIdentityMakesWhatAFamilyStatesGive(string premise, string result, string family, string origin)
    {
        foreach (var (write, records) in new[] { ("h@follow = []\n    ", origin == "static" ? string.Empty : "ComparisonLoanConflict_Kd h@follow = []"), (string.Empty, string.Empty) })
        {
            Assert.Equal(records, Records($$"""
                contract Ev
                    associate It
                    func ev(self: ref/Self) -> Self.It
                contract Eb<E>: Ev
                    Self.(Ev).It is E
                contract Es: Ev
                    Self.(Ev).It is ref/i32 during static
                contract Gq
                    associate H is Ev
                    func sub(self: ref/Self) -> Self.H
                contract Hb<E>: Gq
                    Self.(Gq).H is Eb<E>
                contract Zz
                    associate W
                contract Zk<E>: Zz
                    Self.(Zz).W is E
                contract Lk: Ev, Zz
                    Self.(Ev).It is Self.(Zz).W
                contract Gz<E>: Gq
                    Self.(Gq).H is Zk<E>
                contract Hk: Gq
                    Self.(Gq).H is Lk
                contract Gr
                    associate K is Gq
                    func sup(self: ref/Self) -> Self.K
                contract Kb<E>: Gr
                    Self.(Gr).K is Hb<E>
                contract Gc
                    associate K
                    associate G(a) is {{family}}
                    func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
                func pick<T>(t: T) -> T.(Gq).H.(Ev).It
                    T is Gq
                    return t.sub().ev()
                func go<M>(m: ref/M, x: ref/i32 during a, w: Option<ref/i32 during b>) -> ref/i32 during {{origin}}
                    M is Gc
                    M.G(a) is {{premise}}
                    return {{result}}
                func run<M>(m: ref/M, h: uniq/Array<i32> during q) -> ()
                    M is Gc
                    M.G(q) is {{premise.Replace("during b", "during q")}}
                    let w: Option<ref/i32 during q> = .None
                    let r = go(m, h@follow[0]@ref, w)
                    {{write}}Console.writeLine("\(r@follow)")
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4: a function's own clause relates what it is given with its result, at `static` too. A Function Type shows no clause: a value of it may leave anywhere what
    // it is given, but `static` takes no Loan: what lies there is valid for `static`, and no exclusive borrow is (SPEC 15.2.3).
    [Theory]
    [InlineData("g(k, b@ref)", "ComparisonLoanConflict_Kd c@follow = []")]
    [InlineData("f(k, b@ref)", "")]
    public void AFunctionValueLeavesNoLoanAtStatic(string call, string records)
        => Assert.Equal(records, Records($$"""
            contract Mark<E>
            struct Mk<Y> {c}
                Self is Copy
                Self is Mark<ref/Y during c>
                public init() => ()
            contract Lend
                func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x
            struct Box {a}
                Self is Lend
                Self is Copy
                public let v: ref/i32 during a
                public init(v: ref/i32 during a) => self.v = v
                public func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x => self.v
            func g<T, K>(k: K, t: ref/T) -> ref/i32 during static
                T is Lend
                K is Mark<ref/T during static>
                return t.lend(.None)
            func run(c: uniq/Array<i32> during q) -> i32
                origin q outlives static
                let b: Box during q = Box.init(c@follow[0]@ref)
                let k: Mk<Box during q> during static = Mk<Box during q>.init()
                let f: (Mk<Box during q> during static, ref/(Box during q)) -> ref/i32 during static = g<Box during q, Mk<Box during q> during static>
                let r = {{call}}
                c@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6.4, 8.2.3 (PLAN G3349): the form that a premise gives what a requirement gives out may be an abstract part, or have one: it names no Origin, and
    // the Loan of the guard may stand in it, whatever its Type is there. One proven `Owned` holds none (SPEC 15.8.1).
    [Theory]
    [InlineData("Ev", "Eb", "T", "return m.lock(x).ev()")]
    [InlineData("Ev", "Eb", "Option<T>", "return m.lock(x).ev()")]
    [InlineData("Ev", "Eb", "M.K", "return m.lock(x).ev()")]
    [InlineData("Ev", "Eb", "N.P", "return m.lock(x).ev()")]
    [InlineData("Gq", "Hb", "T", "return m.lock(x).sub().ev()")]
    [InlineData("Nx", "Nb", "T", "var g = m.lock(x)\n    return g.nx()")]
    [InlineData("Pr", "Pb", "T", "return m.lock(x).it")]
    [InlineData("Ev", "Eb", "T", "return m.lock(x).ev()", "Owned")]
    public void AFormOfWhatARequirementGivesMayBeAnAbstractPart(string family, string premise, string form, string body, string known = "Copy")
    {
        foreach (var (write, records) in new[] { ("h@follow = []\n    ", known == "Owned" ? string.Empty : "ComparisonLoanConflict_Kd h@follow = []"), (string.Empty, string.Empty) })
        {
            Assert.Equal(records, Records($$"""
                contract Ev
                    associate It
                    func ev(self: ref/Self) -> Self.It
                contract Eb<E>: Ev
                    Self.(Ev).It is E
                contract Gq
                    associate H is Ev
                    func sub(self: ref/Self) -> Self.H
                contract Hb<E>: Gq
                    Self.(Gq).H is Eb<E>
                contract Nx
                    associate It
                    func nx(self: uniq/Self) -> Self.It
                contract Nb<E>: Nx
                    Self.(Nx).It is E
                contract Pr
                    associate It
                    property it: Self.It has get
                contract Pb<E>: Pr
                    Self.(Pr).It is E
                contract Pc
                    associate P
                contract Gc
                    associate K
                    associate G(a) is {{family}}
                    func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
                func see<X>(x: X) -> () => ()
                func go<M, N, T>(m: ref/M, n: ref/N, x: ref/i32 during a, w: Option<T>) -> {{form}}
                    M is Gc
                    N is Pc
                    T is {{known}}
                    M.G(a) is {{premise}}<{{form}}>
                    {{body}}
                func run<M, N, T>(m: ref/M, n: ref/N, h: uniq/Array<i32> during q, w: Option<T>) -> ()
                    M is Gc
                    N is Pc
                    T is {{known}}
                    M.G(q) is {{premise}}<{{form}}>
                    let r = go(m, n, h@follow[0]@ref, w@move)
                    {{write}}see(r@move)
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4, 8.2.3 (PLAN G3437): a layer around a part that a premise gives another form pairs as it is: the borrow of the guard ends with its use, and
    // what is read, written or exchanged through it has none of it. A Loan that such a layer does hold is still there.
    [Theory]
    [InlineData("return g.at()@follow", "")]
    [InlineData("let r = g.at()\n    g = m.lock(x)\n    return r@follow", "ComparisonLoanConflict_Kd g = m.lock(x)")]
    [InlineData("g.um()@follow = y\n    return g.at()@follow", "")]
    [InlineData("let r = g.um()\n    let s = g.at()\n    r@follow = y\n    return s@follow", "ComparisonLoanConflict_Kd g")]
    [InlineData("return Kimi.Intrinsics.exchange(g.um(), with: y)", "")]
    [InlineData("let r = g.um()\n    g = m.lock(x)\n    return Kimi.Intrinsics.exchange(r, with: y)", "ComparisonLoanConflict_Kd g = m.lock(x)")]
    [InlineData("var t = y\n    g.fill(t@uniq)\n    return t", "")]
    [InlineData("var t = y\n    let r = g.keep(t@uniq)\n    t = y\n    return r@follow", "ComparisonLoanConflict_Kd t = y")]
    [InlineData("let r = g.two()\n    let t = r.1\n    g = m.lock(x)\n    return t", "")]
    [InlineData("let r = g.two()\n    g = m.lock(x)\n    let n = r.0@follow\n    return r.1", "ComparisonLoanConflict_Kd g = m.lock(x)")]
    public void ALayerAroundWhatAPremiseGivesAnotherFormPairsAsItIs(string body, string records)
        => Assert.Equal(records, Records($$"""
            contract Rq
                associate It
                func at(self: ref/Self) -> ref/Self.It during self
                func um(self: uniq/Self) -> uniq/Self.It during self
                func fill(self: ref/Self, z: uniq/Self.It) -> ()
                func keep(self: ref/Self, z: uniq/Self.It during s) -> uniq/Self.It during s
                func two(self: ref/Self) -> (ref/i32 during self, Self.It)
            contract Rqh<E>: Rq
                Self.(Rq).It is E
            contract Gc
                associate G(a) is Rq
                func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
            func go<M, T>(m: ref/M, x: ref/i32 during a, y: T) -> T
                M is Gc
                T is Copy
                M.G(a) is Rqh<T>
                var g = m.lock(x)
                {{body}}
            public func main() => ()

            """));

    // SPEC 15.6.4, 8.5.4 (PLAN G3437): what the family states holds for each choice of `a`, so `a` relates to nothing by it. Where a premise makes an
    // associated Type that the requirement names, in its signature or its Constraints, another Type at one choice, the caller has a way that no
    // implementation has, and every Origin relates as before: to the item, and to the Origins of `M`. A premise on the Type that the family states is none.
    [Theory]
    [InlineData("Nk", "M.G(q) is Nkh<T>", "g.link<T>()", "ComparisonLoanConflict_Kd m; ComparisonLoanConflict_Kd m")]
    [InlineData("Nk", "M.G(q) is Nkh<T>\n    T is Nk", "match g.nx()\n            .Some(let r)\n                var c = r@move\n                c.end()\n            .None => ()", "ComparisonLoanConflict_Kd m; ComparisonLoanConflict_Kd m")]
    [InlineData("Nk", "T is Copy", "g.end()", "")]
    [InlineData("Nk", "M.G(q) is Nkh<T>", "hm(g@uniq, w@ref)", "ComparisonLoanConflict_Kd m; ComparisonLoanConflict_Kd m")]
    [InlineData("Nkh<E>", "T is Copy", "hm(g@uniq, w@ref)", "")] // What the premise of `hm` says, the family states.
    [InlineData("Nk", "M.G(q) is Nkh<T>", "let r = hr(g@uniq)", "ComparisonLoanConflict_Kd m; ComparisonLoanConflict_Kd m")] // Its caller sees what `It` is.
    [InlineData("Nkh<E>", "T is Copy", "let r = hr(g@uniq)", "")]
    [InlineData("Nkh<E>", "T is Copy", "let r = g.nx()", "")]
    [InlineData("Nkh<E>", "T is ref/i32 during b", "let r = g.nx()", "")]
    [InlineData("Nkh<E>", "T is ref/i32 during b", "g.link<T>()", "")]
    [InlineData("Nkh<E>", "T is ref/i32 during b", "hm(g@uniq, w@ref)", "")]
    public void APremiseAtOneChoiceEndsWhatTheFamilyStatesForEach(string family, string premise, string body, string records)
        => Assert.Equal(records, Records($$"""
            contract Nk
                associate It
                associate In
                func link<X>(self: uniq/Self) -> ()
                    X is Self.It
                    X is Self.In
                func nx(self: uniq/Self) -> Option<Self.It>
                func end(self: uniq/Self) -> ()
            contract Nkh<E>: Nk
                Self.(Nk).It is E
                Self.(Nk).In is E
            contract Lk<E>
                associate G(a) is {{family}} for uniq/Self during a
                func lock(self: uniq/Self during a) -> Self.G(a)
                func wipe(self: uniq/Self) -> ()
                func show(self: ref/Self) -> ()
            func hm<N, X>(n: uniq/N, w: ref/Option<X>) -> ()
                N is Nkh<X>
                n.link<X>()
            func hr<N>(n: uniq/N) -> Option<N.(Nk).It>
                N is Nk
                return n.nx()
            func run<M, T>(m: uniq/M during q, w: Option<T>, z: ref/i32 during b) -> ()
                M is Lk<T>
                {{premise}}
                do
                    var g = m.lock()
                    {{body}}
                m.wipe()
                m.show()
            public func main() => ()

            """));

    // SPEC 15.6.4, 8.2.3 (PLAN G3437, G3499): a requirement that a body is handed has the same identities as one that is called: its own Type parameter, which
    // each call of the body chooses, is there itself. So a premise at the guard's choice brings the Loan to what the parameter may be, wherever the call stands:
    // in a function, in one that locks too, in a method and in a `drop` by the Constraint of their Type. `hi`
    // calls what names no such part, and `nop` has no premise that says what its caller knows.
    [Theory]
    [InlineData("hm(g@uniq, w@ref)", true)]
    [InlineData("hd(g@uniq, w@ref)", true)]
    [InlineData("hs(g@uniq, w@ref)", true)]
    [InlineData("hn(m, w@ref)", true)]
    [InlineData("ho(j, w@ref)", true)]
    [InlineData("let h = j.lock()\n        hv(h@move, w@ref)", true)] // `N.H` shows no Origin in `hv`: a premise alone gives its parts a form.
    [InlineData("let o: Ops<M.G(q), T> = Ops.init(w@ref)\n        o.go(g@uniq)", true)]
    [InlineData("let d = Dr.init(g@uniq, w@ref)", true)]
    [InlineData("hi(g@uniq)", false)]
    [InlineData("nop(g@uniq)", false)]
    public void ARequirementThatABodyIsHandedKeepsItsOwnParameters(string body, bool tied)
    {
        foreach (var last in new[] { "wipe", "()" })
        {
            var lent = body.Contains('j') ? "j" : "m"; // `j`: a lock whose guard gives a guard.
            Assert.Equal(tied && last != "()" ? $"ComparisonLoanConflict_Kd {lent}; ComparisonLoanConflict_Kd {lent}" : string.Empty, Records($$"""
                contract Nk
                    associate It
                    associate In
                    func link<X>(self: uniq/Self) -> ()
                        X is Self.It
                        X is Self.In
                contract Nkh<E>: Nk
                    Self.(Nk).It is E
                    Self.(Nk).In is E
                contract Sm
                    func same<X>(self: uniq/Self) -> bool
                        X is Copy
                contract Lk
                    associate G(a) is Nk and Sm for uniq/Self during a
                    func lock(self: uniq/Self during a) -> Self.G(a)
                    func wipe(self: uniq/Self) -> ()
                    func show(self: ref/Self) -> ()
                contract Gq
                    associate H is Nk
                    func sub(self: Self) -> Self.H
                contract Gqh<E>: Gq
                    Self.(Gq).H is Nkh<E>
                contract Lq
                    associate G(a) is Gq for uniq/Self during a
                    func lock(self: uniq/Self during a) -> Self.G(a)
                    func wipe(self: uniq/Self) -> ()
                    func show(self: ref/Self) -> ()
                struct Ops<N, X>
                    N is Nkh<X>
                    let n: i32
                    public init(w: ref/Option<X>) => self.n = 1
                    public func go(self: ref/Self, n: uniq/N) -> () => n.link<X>()
                struct Dr<N, X> {u}
                    N is Nkh<X>
                    let n: uniq/N during u
                    let w: Option<X>
                    public init(n: uniq/N during u, w: ref/Option<X>)
                        self.n = n@move
                        self.w = .None
                    drop => self.n.link<X>()
                func hm<N, X>(n: uniq/N, w: ref/Option<X>) -> ()
                    N is Nkh<X>
                    n.link<X>()
                func hd<N, X>(n: uniq/N, w: ref/Option<X>) -> ()
                    N is Nkh<X>
                    hm(n, w)
                func hs<N, X>(n: uniq/N, w: ref/Option<X>) -> ()
                    N is Nk
                    X is N.(Nk).It
                    X is N.(Nk).In
                    n.link<X>()
                func hi<N>(n: uniq/N) -> ()
                    N is Sm
                    if n.same<i32>() => ()
                func nop<N>(n: uniq/N) -> ()
                    N is Nk
                    ()
                func hn<L, X>(l: uniq/L during e, w: ref/Option<X>) -> ()
                    L is Lk
                    L.G(e) is Nkh<X>
                    var g = l.lock()
                    g.link<X>()
                func ho<L, X>(l: uniq/L during e, w: ref/Option<X>) -> ()
                    L is Lq
                    L.G(e) is Gqh<X>
                    let g = l.lock()
                    var s = g@move.sub()
                    s.link<X>()
                func hv<N, X>(n: N, w: ref/Option<X>) -> ()
                    N is Gqh<X>
                    var s = n@move.sub()
                    s.link<X>()
                func run<M, J, T>(m: uniq/M during q, j: uniq/J during p, w: Option<T>) -> ()
                    M is Lk
                    M.G(q) is Nkh<T>
                    J is Lq
                    J.G(p) is Gqh<T>
                    do
                        {{(body.Contains("g@", System.StringComparison.Ordinal) ? "var g = m.lock()" : "()")}}
                        {{body}}
                    {{(last == "()" ? last : $"{lent}.wipe()\n    {lent}.show()")}}
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4, 15.6, 15.2.3 (PLAN G3437): a function whose own premises make a guard's part a form with an Origin may give the Loan there, by its result or by
    // what it writes, for its body may call the requirement that has the part. It comes to no Origin that is `static` at the call, by its name or by the caller's
    // premises, and still to one that is there in one Semantics case alone (`k`, the Origin of a pair layer).
    [Theory]
    [InlineData("b", "", true)]
    [InlineData("static", "", false)]
    [InlineData("b", "origin b outlives static", false)]
    [InlineData("b", "origin b outlives k", true)]
    public void ALoanComesToNoOriginThatIsStaticAtTheCall(string origin, string premise, bool held)
    {
        foreach (var (call, use) in new[] { ("let r = go(m, h@follow[0]@ref, w)", "see(r)"), ("put(m, h@follow[0]@ref, u@follow@uniq)", "see(u@follow)") })
        {
            foreach (var write in new[] { "h@follow = []", "()" })
            {
                Assert.Equal(held && write != "()" ? "ComparisonLoanConflict_Kd h@follow = []" : string.Empty, Records($$"""
                    contract Gc
                        associate G(a)
                        func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
                    struct Sl<T> {a}
                        let t: Option<ref/i32 during a>
                        public let v: T
                        public init(v: T)
                            self.t = .None
                            self.v = v@move
                        public func out(self: Self) -> T => self.v@move
                    func see<X>(x: X) -> () => ()
                    func go<M>(m: ref/M, x: ref/i32 during a, w: Option<ref/i32 during b>) -> Option<ref/i32 during b>
                        M is Gc
                        M.G(a) is Sl<Option<ref/i32 during b>> during a
                        return m.lock(x).out()
                    func put<M>(m: ref/M, x: ref/i32 during a, w: uniq/Option<ref/i32 during b>) -> ()
                        M is Gc
                        M.G(a) is Sl<Option<ref/i32 during b>> during a
                        w@follow = m.lock(x).out()
                    func run<M, s/T>(m: ref/M, h: uniq/Array<i32> during o, w: Option<ref/i32 during {{origin}}>, u: uniq/Option<ref/i32 during {{origin}}>, v: s/T during k) -> ()
                        M is Gc
                        s is owner or ref
                        M.G(o) is Sl<Option<ref/i32 during {{origin}}>> during o
                        {{premise}}
                        {{call}}
                        {{write}}
                        {{use}}
                    public func main() => ()

                    """));
            }
        }
    }

    // SPEC 15.6.4, 8.2.3 (PLAN G3499): a Function Type has no place of its own, but a call of it brings a Loan from its input to its result. So a premise that
    // makes a part one with a Type which holds a callable at any depth relates what the callable's signature names, for the caller of the requirement and for
    // a body that has it in its hands; one whose signature names no Origin relates nothing, nor does what the family states for each choice.
    [Theory]
    [InlineData("(E) -> E", "Nk", true)]
    [InlineData("((E) -> E, i32)", "Nk", true)]
    [InlineData("[1 of ((E) -> E)]", "Nk", true)]
    [InlineData("Option<(E) -> E>", "Nk", true)]
    [InlineData("(i32) -> ((E) -> E)", "Nk", true)]
    [InlineData("ref/((E) -> E) during static", "Nk", true)]
    [InlineData("raw/E", "Nk", true)] // No value of it holds a Loan of E, yet it is one Type with another `raw/` where E is one with the other's target.
    [InlineData("(raw/E, i32)", "Nk", true)]
    [InlineData("(i32) -> i32", "Nk", false)]
    [InlineData("raw/i32", "Nk", false)]
    [InlineData("(ref/i32) -> i32", "Nk", true)] // Coarse, as before the rule: a signature's own per-call Origin is a place too, though it is no Origin of the call.
    [InlineData("(E) -> E", "Nkh<E>", false)]
    [InlineData("((E) -> E, i32)", "Nkh<E>", false)]
    [InlineData("raw/E", "Nkh<E>", false)]
    public void ACallableThatAPremiseNamesRelatesWhatItsSignatureNames(string form, string family, bool tied)
    {
        foreach (var body in new[] { "g.link(y@move)", "hm(g@uniq, w@ref, y@move)" })
        {
            Assert.Equal(tied ? "ComparisonLoanConflict_Kd m; ComparisonLoanConflict_Kd m" : string.Empty, Records($$"""
                contract Nk
                    associate Fn
                    func link(self: uniq/Self, y: Self.Fn) -> ()
                contract Nkh<E>: Nk
                    Self.(Nk).Fn is {{form}}
                contract Lk<E>
                    associate G(a) is {{family}} for uniq/Self during a
                    func lock(self: uniq/Self during a) -> Self.G(a)
                    func wipe(self: uniq/Self) -> ()
                    func show(self: ref/Self) -> ()
                func hm<N, X>(n: uniq/N, w: ref/Option<X>, y: {{form.Replace("E", "X", System.StringComparison.Ordinal)}}) -> ()
                    N is Nkh<X>
                    n.link(y@move)
                func run<M, T>(m: uniq/M during q, w: Option<T>, y: {{form.Replace("E", "T", System.StringComparison.Ordinal)}}) -> ()
                    M is Lk<T>
                    {{(family == "Nk" ? "M.G(q) is Nkh<T>" : "T is Copy")}}
                    do
                        var g = m.lock()
                        {{body}}
                    m.wipe()
                    m.show()
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4, 8.2.3 (PLAN G3499): a premise gives a part of a requirement a form whichever Type it names the part by: another subject that is one with the
    // guard's family, a chain through a third Type, a Type constructed over the part, the subject of a projection that the requirement names. The form may relate
    // Origins by any of its parts: here none holds a Loan, for each is behind a raw layer.
    [Theory]
    [InlineData("N2 is Lk<T>\n    N2 is M\n    M.G(q) is Nkh<T>", "raw/T", ", N2", "N2")]
    [InlineData("N2 is Dkh<T>\n    M.G(q) is Nkf<N2.(Dk).Fd>", "raw/T", ", N2")]
    [InlineData("N2 is Wr<M.G(q)>.(Ev).Jt\n    N2 is raw/T", "raw/T", ", N2")]
    [InlineData("M.G(q) is Nkf<Ze<T>>", "raw/T", "", "M", "<X, F>", "X is Self.In\n        F is Self.Fn.(Ev).Jt\n        F is raw/X", " is Ev")]
    [InlineData("M.G(q) is Nkf<raw/(Ot<T>.Nn)>", "raw/(Ot<T>.Nn)", "", "M", "<X, F>", "X is Self.In\n        F is Self.Fn\n        F is raw/(Ot<X>.Nn)")]
    [InlineData("M.G(q) is Nkh<T>", "raw/T", "", "M", "<s/X, F>", "Self.In is s/X\n        F is Self.Fn\n        F is raw/(s/X)")]
    public void APartHasTheFormThatAPremiseGivesItByAnyName(string premises, string form, string more = "", string locked = "M", string own = "<X, F>", string ties = "X is Self.In\n        F is Self.Fn\n        F is raw/X", string bound = "")
    {
        foreach (var last in new[] { "m.wipe()\n    m.show()", "()" })
        {
            Assert.Equal(last == "()" ? string.Empty : "ComparisonLoanConflict_Kd m; ComparisonLoanConflict_Kd m", Records($$"""
                contract Ev
                    associate Jt
                struct Ze<A>
                    Self is Ev
                    associate Ev.Jt is raw/A
                    public init() => ()
                struct Ot<A>
                    public struct Nn
                        public init() => ()
                contract Nk
                    associate In
                    associate Fn{{bound}}
                    func link{{own}}(self: uniq/Self) -> ()
                        {{ties}}
                contract Nki<E>: Nk
                    Self.(Nk).In is E
                contract Nkf<E>: Nk
                    Self.(Nk).Fn is E
                contract Nkh<E>: Nk
                    Self.(Nk).Fn is raw/E
                contract Dk
                    associate Fd
                contract Dkh<E>: Dk
                    Self.(Dk).Fd is raw/E
                struct Wr<N>
                    N is Nk
                    Self is Ev
                    associate Ev.Jt is N.(Nk).Fn
                    public init() => ()
                contract Lk<E>
                    associate G(a) is Nki<E> for uniq/Self during a
                    func lock(self: uniq/Self during a) -> Self.G(a)
                    func wipe(self: uniq/Self) -> ()
                    func show(self: ref/Self) -> ()
                func run<M, T{{more}}>(m: uniq/{{locked}} during q, w: Option<T>) -> ()
                    M is Lk<T>
                    {{premises}}
                    do
                        var g = m.lock()
                        g.link<T, {{form}}>()
                    {{last}}
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4, 8.5.4 (PLAN G3437): what the family states holds for each choice of a requirement that names no part which a premise gives a form (`add`), also
    // where the callee names one (`go`) and another requirement does (`tag`): what that leaves at `static` is no Loan.
    [Theory]
    [InlineData("static", "")]
    [InlineData("b", "ComparisonLoanConflict_Kd m")]
    public void ARequirementThatNamesNoFormedPartHoldsForEachChoice(string origin, string records)
        => Assert.Equal(records, Records($$"""
            contract Tg
                associate N
                func tag(self: ref/Self) -> Self.N
                func add(self: uniq/Self, n: i32) -> i32
            contract Tgh<E>: Tg
                Self.(Tg).N is E
            contract Gc
                associate G(a) is Tg for uniq/Self during a
                func lock(self: uniq/Self during a) -> Self.G(a)
            func go<M>(m: uniq/M during a, z: ref/i32 during b) -> i32
                M is Gc
                M.G(a) is Tgh<ref/i32 during {{origin}}>
                var g = m.lock()
                let t = g.tag()
                return g.add(1)
            func run<M>(m: uniq/M during q, z: ref/i32 during b) -> ()
                M is Gc
                M.G(q) is Tgh<ref/i32 during {{origin}}>
                let r = go(m, z)
                let s = go(m, z)
            public func main() => ()

            """));

    // SPEC 15.6.4, 8.2.3 (PLAN G3437): a call chooses what its requirement's own Type parameter is, so nothing goes to it from the guard, unless a Constraint of the
    // requirement makes it one with a Type that has another Origin, on either side, in a part or through a further parameter: then it is that Type.
    [Theory]
    [InlineData("func sub<X>(self: ref/Self) -> X\n        X is Self.H", "T", "r = g.sub<T>()", true)]
    [InlineData("func sub<X>(self: ref/Self) -> X\n        Self.H is X", "T", "r = g.sub<T>()", true)]
    [InlineData("func sub<X>(self: ref/Self) -> X\n        Self.H is Option<X>", "Option<T>", "r = g.sub<T>()", true)]
    [InlineData("func sub<X>(self: ref/Self, z: uniq/X) -> ()\n        X is Self.H", "T", "g.sub(r@uniq)", true)]
    [InlineData("func sub<X, Y>(self: ref/Self) -> X\n        X is Y\n        Y is Self.H", "T", "r = g.sub<T, T>()", true)]
    [InlineData("func sub<X>(self: ref/Self) -> X.(Tk).K\n        X is Tk\n        X.(Tk).K is Self.H", "T", "r = g.sub<T>()", true)]
    [InlineData("func sub<X, Y>(self: ref/Self) -> X\n        Y is Self.H\n        Y is raw/X", "raw/T", "r = g.sub<T, raw/T>()", true)]
    [InlineData("func sub<X, Y>(self: ref/Self) -> X\n        Y is Self.H\n        Y is (raw/X, i32)", "(raw/T, i32)", "r = g.sub<T, (raw/T, i32)>()", true)]
    [InlineData("func sub<X, Y>(self: ref/Self) -> X\n        Y is Self.H\n        Y is (X) -> i32", "(T) -> i32", "r = g.sub<T, (T) -> i32>()", true)]
    [InlineData("func sub<X, Y>(self: ref/Self) -> X\n        Y is Self.H\n        Y is raw/X", "N", "r = g.sub<T, N>()", true)]
    [InlineData("func sub<X, Y>(self: ref/Self, z: X) -> X\n        Y is (Self.H, X)", "W", "r = g.sub<T, (W, T)>(y)", false)] // A tuple with the item: X is no part of the item.
    [InlineData("func sub<X, Y>(self: ref/Self, z: X, w: ref/Y) -> Y\n        Y is (Self.H, X)", "T", "let w = (y, y)\n        r = g.sub<T, (T, T)>(y, w@ref).0", true)]
    [InlineData("func sub<X>(self: ref/Self, z: X) -> X\n        X is Copy", "T", "r = g.sub<T>(y)", false)]
    [InlineData("func sub<X, Y>(self: ref/Self, z: Y) -> X\n        X is Y", "T", "r = g.sub<T, T>(y)", false)]
    [InlineData("func sub<X, Y>(self: ref/Self, z: X, o: ref/Option<Self.H>) -> X\n        Y is (ref/X) -> i32", "T", "let o: Option<T> = .None\n        r = g.sub<T, (ref/T) -> i32>(y, o@ref)", false)] // The signature's own Origin is no other's.
    public void AnIdentityOfARequirementTiesItsOwnParameterToAnotherType(string requirement, string item, string body, bool tied)
    {
        foreach (var (first, last) in new[] { ("h@follow = []", "see(r)"), ("see(r)", "h@follow = []") })
        {
            Assert.Equal(tied && last == "see(r)" ? "ComparisonLoanConflict_Kd h@follow = []" : string.Empty, Records($$"""
                contract Tk
                    associate K
                contract Gq
                    associate H
                    {{requirement}}
                contract Gqh<E>: Gq
                    Self.(Gq).H is E
                contract Gc
                    associate G(a) is Gq
                    func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
                func see<X>(x: X) -> () => ()
                func run<M, T, N, W>(m: ref/M, h: uniq/Array<i32> during q, y: T) -> ()
                    M is Gc
                    T is Copy and Tk
                    T.(Tk).K is T
                    N is raw/T
                    M.G(q) is Gqh<{{item}}>
                    var r = y
                    do
                        let g = m.lock(h@follow[0]@ref)
                        {{body}}
                    {{first}}
                    {{last}}
                public func main() => ()

                """));
        }
    }

    // The same of an argument of the Contract that declares the requirement, which a premise gives at the choice, whether a value of it holds a Loan or not (PLAN G3587:
    // with `raw/X` the result was read after its Array had gone).
    [Theory]
    [InlineData("E is X", "T", true)]
    [InlineData("E is raw/X", "raw/T", true)]
    [InlineData("E is (raw/X, i32)", "(raw/T, i32)", true)]
    [InlineData("E is (X) -> i32", "(T) -> i32", true)]
    [InlineData("X is Copy", "raw/T", false)]
    public void AnIdentityOfARequirementTiesItsOwnParameterToItsContractsArgument(string tie, string argument, bool tied)
    {
        foreach (var (first, last) in new[] { ("h@follow = []", "see(r)"), ("see(r)", "h@follow = []") })
        {
            Assert.Equal(tied && last == "see(r)" ? "ComparisonLoanConflict_Kd h@follow = []" : string.Empty, Records($$"""
                contract Gq<E>
                    func sub<X>(self: ref/Self, z: X) -> X
                        {{tie}}
                contract Gc
                    associate G(a)
                    func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
                func see<X>(x: X) -> () => ()
                func run<M, T>(m: ref/M, h: uniq/Array<i32> during q, y: T) -> ()
                    M is Gc
                    T is Copy
                    M.G(q) is Gq<{{argument}}>
                    var r = y
                    do
                        let g = m.lock(h@follow[0]@ref)
                        r = g.sub<T>(y)
                    {{first}}
                    {{last}}
                public func main() => ()

                """));
        }
    }

    // The identity ties the part that a Constraint names of another declaration, whichever side states it, in an inherited requirement, by a further identity or by
    // one that a named Contract supplies; not what stands beside that part, also where a further parameter is that whole Type or the call gives one another's part
    // there, nor what a known family has only at the Origin that the call chooses, nor what a parameter's own projection is.
    [Theory]
    [InlineData("W.(Src).Item is Option<S>", "S", true)]
    [InlineData("W.(Src).Item is (S) -> i32", "S", true)]
    [InlineData("W.(Src).Item is raw/S", "S", true)]
    [InlineData("W.(Src).Item is Option<i32>", "S", false)]
    [InlineData("D is Option<S>", "S", true)]
    [InlineData("W is Ks<S>", "S", true)]
    [InlineData("S is W.(Src).Item", "S", true, "ref/i32 during b, Q, Z", "F", "W.(Src).Item is ref/i32 during b")]
    [InlineData("S is W.(Src).Item", "S", true, "S, Q, Z", "F", null, "Gv")]
    [InlineData("S is W.(Src).Item\n        S is Option<Q>", "Q", true)]
    [InlineData("S is (W.(Src).Item, Q)", "S", true)]
    [InlineData("S is (W.(Src).Item, Q)", "Q", false)]
    [InlineData("S is (W.(Src).Item, Q)\n        Z is S", "Q", false)]
    [InlineData("Z is Option<Q>", "S", false, "S, (D, S), Option<(D, S)>")]
    [InlineData("Z is Src\n        S is Z.(Src).Item", "S", false)]
    [InlineData("Z is Src\n        Z is W\n        S is Z.(Src).Item", "S", true)]
    [InlineData("S is (F.(Grp).Place(u), Q)", "Q", false)]
    [InlineData("S is F.(Grp).Place(u)", "S", true)]
    [InlineData("S is F.(Grp).Place(u)", "S", false, "ref/i32 during b, Q, Z", "Fm")]
    public void AnIdentityOfARequirementTiesThePartOfAnotherDeclaration(string clause, string result, bool tied, string arguments = "S, Q, Z", string family = "F", string? premise = null, string contract = "Give")
    {
        foreach (var (first, last) in new[] { ("m@follow = []", "see(r@move)"), ("see(r@move)", "m@follow = []") })
        {
            Assert.Equal(tied && last == "see(r@move)" ? "ComparisonLoanConflict_Kd m@follow = []" : string.Empty, Records($$"""
                contract Src
                    associate Item
                contract Ks<V>: Src
                    Self.(Src).Item is Option<V>
                contract Grp
                    associate Place(o)
                struct Fm
                    Self is Grp
                    associate Place(o) is ref/i32 during o
                contract Give<E, W, D, F>
                    func mk<S, Q, Z>(self: ref/Self, e: E, k: ref/i32 during u) -> {{result}}
                        W is Src
                        F is Grp
                        {{clause}}
                contract Gv<E, W, D, F>: Give<E, W, D, F>
                func see<X>(x: X) -> () => ()
                func mid<X, W, D, F, S, Q, Z>(x: X, m: uniq/Array<i32> during a, k: ref/i32 during b) -> ()
                    X is {{contract}}<ref/Array<i32> during a, W, D, {{family}}>
                    W is Src
                    F is Grp
                    {{(premise ?? clause).Replace("(u)", "(b)").Replace("F.", family + ".").Replace("\n        ", "\n    ")}}
                    let e: ref/Array<i32> during a = m@follow@ref
                    let r = x.mk<{{arguments}}>(e, k)
                    {{first}}
                    {{last}}
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4: a requirement's own Type parameter that no Constraint relates with another Type is the call's, also where the Constraints in its scope hand its body
    // the requirement itself, or another one with Type parameters of its own, by a callable that names Self.
    [Theory]
    [InlineData("Nm", "", "", false)]
    [InlineData("Nm", "", "S is Of<E>", true)]
    [InlineData("Eqs<Self>", "", "", false)]
    [InlineData("Eqs<Self>", "", "S is Of<E>", true)]
    [InlineData("Nm", "func two<T>(self: ref/Self, e: E, t: T) -> T", "", false)]
    [InlineData("Nm", "func two<T>(self: ref/Self, e: E, t: T) -> T", "S is Of<E>", true)]
    [InlineData("Hd", "", "Self.(Hd).H is Eqs<i32>", false)]
    [InlineData("Hd", "", "Self.(Hd).H is Src<S>", true)]
    [InlineData("Hd", "", "S is Of<Self.(Hd).H>", true)]
    public void ARequirementThatItsOwnScopeHandsItKeepsItsParameters(string inherited, string other, string clause, bool tied)
    {
        foreach (var (first, last) in new[] { ("m@follow = []", "see(r@move)"), ("see(r@move)", "m@follow = []") })
        {
            Assert.Equal(tied && first[0] == 'm' ? "ComparisonLoanConflict_Kd m@follow = []" : string.Empty, Records($$"""
                contract Nm
                    func name(self: ref/Self) -> ()
                contract Eqs<T>
                    func eq(self: ref/Self, t: ref/T) -> bool
                contract Hd
                    associate H
                contract Src<T>
                    func get(self: ref/Self) -> T
                contract Of<T>
                    func of(t: T) -> Self
                contract Gv<E>: {{inherited}}
                    {{other}}
                    func sub<S>(self: ref/Self, e: E, d: ref/S) -> S
                        {{clause}}
                func see<V>(v: V) -> () => ()
                func mid<X, S>(x: X, m: uniq/Array<i32> during a, d: S) -> ()
                    X is Gv<ref/Array<i32> during a>
                    {{clause.Replace("Self", "X").Replace("<E>", "<ref/Array<i32> during a>")}}
                    let r = x.sub<S>(m@follow@ref, d@ref)
                    {{first}}
                    {{last}}
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4 (PLAN G3604, G3592): the body of a requirement may give what it has to the callables that the requirement's own Constraints state, for what they
    // name and no call chooses may be the Type of it, an argument of its Contract, its Self or a projection; what such a callable gives for it is lent as long.
    // Another parameter, which none of them names, is the call's; and what is Owned takes none.
    [Theory]
    [InlineData("Z is Kk<D>\n        S is Z.(Kk<D>).It", "S", true)]
    [InlineData("Z is Mk\n        Z.(Mk).It is D\n        S is Z.(Mk).Ot", "S", true)]
    [InlineData("Z is Mk\n        Z.(Mk).It is D", "Z", true)]
    [InlineData("Z is Kq<S>\n        Z.(Kq<S>).It is D", "S", true)]
    [InlineData("W is Kq<S>\n        W.(Kq<S>).It is D", "S", true)]
    [InlineData("D is Get<S>", "S", true)]
    [InlineData("D is Get<S>", "S", false, "D is Owned")]
    [InlineData("W is Mk\n        W.(Mk).It is Get<S>", "S", true)]
    [InlineData("W is Mk\n        W.(Mk).It is Get<S>", "S", false, "W.(Mk).It is Owned")]
    [InlineData("W is Mk\n        Z is W.(Mk).It\n        Z is Get<S>", "S", true)]
    [InlineData("Z is Kk<Self>\n        S is Z.(Kk<Self>).It", "S", true)]
    [InlineData("Z is Kk<D>", "S", false)]
    public void TheCallablesOfARequirementsConstraintsTakeWhatItsBodyHas(string clause, string result, bool tied, string premise = "")
    {
        foreach (var given in new[] { string.Empty, ", d: Option<ref/D during u>" })
        {
            foreach (var (first, last) in new[] { ("m@follow = []", "see(r@move)"), ("see(r@move)", "m@follow = []") })
            {
                Assert.Equal(tied && first[0] == 'm' ? "ComparisonLoanConflict_Kd m@follow = []" : string.Empty, Records($$"""
                    contract Get<T>
                        func get(self: ref/Self) -> T
                    contract Kk<T>
                        associate It
                        func conv(t: T) -> Self.It
                    contract Kq<T>
                        associate It
                        func conv(i: Self.It) -> T
                    contract Mk
                        associate It
                        associate Ot
                        func conv(i: Self.It) -> Self.Ot
                        func back(i: Self.It) -> Self
                    contract Give<E, W, D>
                        func mk<S, Z>(self: ref/Self, e: E{{given}}) -> {{result}}
                            {{clause.Replace("\n", "\n    ")}}
                    func see<X>(x: X) -> () => ()
                    func mid<X, W, D, S, Z>(x: X, m: uniq/Array<i32> during a) -> ()
                        X is Give<ref/Array<i32> during a, W, D>
                        {{clause.Replace("Self", "X")}}
                        {{premise}}
                        let r = x.mk<S, Z>(m@follow@ref{{(given.Length == 0 ? string.Empty : ", .None")}})
                        {{first}}
                        {{last}}
                    public func main() => ()

                    """));
            }
        }
    }

    // SPEC 15.6.4, 15.6, 8.2.3 (PLAN G3437): what a callable leaves at a part at some choice of it, it leaves at each place of the Type that a premise makes the
    // part, whoever supplies the identity, whichever Type is the other side, however deep the Origin stands in it, whether the value is a result, an input's or a
    // known callable's, and by a second identity. The identity alone, or one that the family fixes for each choice, brings nothing from `a` to `b`.
    [Theory]
    [InlineData("M.G(a) is Sl<ref/i32 during b> during a", "return m.lock(x).out()", "ComparisonLoanConflict_Kd h@follow = []")]
    [InlineData("N is Rel<M.G(a), Sl<ref/i32 during b> during a>", "return m.lock(x).out()", "ComparisonLoanConflict_Kd h@follow = []")]
    [InlineData("N is Hc\n    M.G(a) is N.H(b)", "return n.get(w, m.lock(x))", "ComparisonLoanConflict_Kd h@follow = []")]
    [InlineData("M.G(a) is Sl<Sl<ref/i32 during b> during a> during a", "return m.lock(x).out().out()", "ComparisonLoanConflict_Kd h@follow = []")]
    [InlineData("M.G(a) is Sl<ref/i32 during b> during a", "var o: Option<M.G(a)> = .None\n    m.fill(x, o@uniq)\n    match o@move\n        .Some(let g) => return g@move.out()\n        .None => return w", "ComparisonLoanConflict_Kd h@follow = []")]
    [InlineData("N is Mk<M>\n    M.G(a) is Sl<ref/i32 during b> during a", "return n.fin(x).out()", "ComparisonLoanConflict_Kd h@follow = []", "Kk<M, N>")]
    [InlineData("N is Hc\n    M.G(a) is Sl<N.H(b)> during a\n    N.H(b) is ref/i32 during b", "return m.lock(x).out()", "ComparisonLoanConflict_Kd h@follow = []")]
    [InlineData("N is Gn\n    N.J(a) is Sl<ref/i32 during b> during a", "return w", "")]
    [InlineData("N is Gf<ref/i32 during b>", "return n.lend(x).out()", "")]
    public void WhatACallableLeavesAtItsChoiceItLeavesInTheFormOfThePart(string premises, string body, string records, string guard = "N")
    {
        foreach (var write in new[] { "h@follow = []\n    ", string.Empty })
        {
            Assert.Equal(write.Length == 0 ? string.Empty : records, Records($$"""
                contract Gc
                    associate G(a)
                    func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
                    func fill(self: ref/Self, x: ref/i32 during a, o: uniq/Option<Self.G(a)>) -> ()
                contract Gn
                    associate J(a)
                contract Gf<E>
                    associate F(a) is Sl<E> during a
                    func lend(self: ref/Self, x: ref/i32 during a) -> Self.F(a)
                contract Hc
                    associate H(z)
                    func get(self: ref/Self, y: ref/i32 during z, g: Self.H(z)) -> ref/i32 during z
                contract Rel<P, L>
                    P is L
                contract Mk<F>
                    F is Gc
                    func fin(self: ref/Self, i: ref/i32 during e) -> F.G(e)
                struct Kk<F, K>
                    F is Gc
                    K is Mk<F>
                    Self is Mk<F>
                    let k: K
                    let f: Option<F>
                    public init(k: K)
                        self.k = k@move
                        self.f = .None
                    public func fin(self: ref/Self, i: ref/i32 during e) -> F.G(e) => self.k.fin(i)
                struct Sl<T> {a}
                    let t: Option<ref/i32 during a>
                    public let v: T
                    public init(v: T)
                        self.t = .None
                        self.v = v@move
                    public func out(self: Self) -> T => self.v@move
                func go<M, N>(m: ref/M, n: ref/{{guard}}, x: ref/i32 during a, w: ref/i32 during b) -> ref/i32 during b
                    M is Gc
                    {{premises}}
                    {{body}}
                func run<M, N>(m: ref/M, n: ref/{{guard}}, h: uniq/Array<i32> during q, w: ref/i32 during q) -> ()
                    M is Gc
                    {{premises.Replace("during b", "during q").Replace("during a", "during q").Replace("(a)", "(q)").Replace("(b)", "(q)")}}
                    let r = go(m, n, h@follow[0]@ref, w)
                    {{write}}Console.writeLine("\(r@follow)")
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4 (PLAN G3437): one call has one choice, so what it is given at one part it leaves in the form of this part alone, though the body calls it at
    // another part too. Where the declarations let the body give it at that one as well, it comes to the other's form: they alone say so, whatever the body does.
    [Theory]
    [InlineData("", "let k = m.lock(y)\n    return m.lock(x).out()", "h")]
    [InlineData("\n    origin c outlives a", "let g: M.G(a) = m.lock(y)\n    return g@move.out()", "h j")]
    public void ACallLeavesAtOneChoiceWhatItIsGivenThere(string outlives, string body, string held)
    {
        foreach (var write in new[] { "h", "j" })
        {
            Assert.Equal(held.Contains(write, StringComparison.Ordinal) ? $"ComparisonLoanConflict_Kd {write}@follow = []" : string.Empty, Records($$"""
                contract Gc
                    associate G(a)
                    func lock(self: ref/Self, x: ref/i32 during a) -> Self.G(a)
                struct Sl<T> {a}
                    let t: Option<ref/i32 during a>
                    public let v: T
                    public init(v: T)
                        self.t = .None
                        self.v = v@move
                    public func out(self: Self) -> T => self.v@move
                func go<M>(m: ref/M, x: ref/i32 during a, y: ref/i32 during c, w: Option<ref/i32 during b>, u: Option<ref/i32 during d>) -> ref/i32 during b
                    M is Gc
                    M.G(a) is Sl<ref/i32 during b> during a
                    M.G(c) is Sl<ref/i32 during d> during c{{outlives}}
                    {{body}}
                func run<M>(m: ref/M, h: uniq/Array<i32> during q, j: uniq/Array<i32> during q) -> ()
                    M is Gc
                    M.G(q) is Sl<ref/i32 during q> during q
                    let w: Option<ref/i32 during q> = .None
                    let r = go(m, h@follow[0]@ref, j@follow[0]@ref, w, w)
                    {{write}}@follow = []
                    Console.writeLine("\(r@follow)")
                public func main() => ()

                """));
        }
    }

    // SPEC 15.6.4, 8.5.4 (PLAN G3349): `associate G(a) is Ev` is proven by each implementation for every `a`, so a Loan at the `a` of a guard goes to nothing that `ev`
    // is given: a use of the guard ends the Loan of `m`. What `ev` gives out has it (`x`), and so does all where a Constraint of the body's own asks for `Put` at
    // its `o`, which the family states nowhere.
    [Theory]
    [InlineData("", "let g = lk(m)\n    see(g@move)\n    see(lk(m))", "")]
    [InlineData("", "let g = m.lock()\n    see(g@move)\n    see(m.lock())", "")]
    [InlineData("", "see(lk(m).ev())\n    m.wipe()", "")]
    [InlineData("", "see(lk(m).ev())\n    see(m.lock().ev())\n    m.wipe()", "")]
    [InlineData("", "see(gob(lk(m)))\n    see(gob(lk(m)))\n    m.wipe()", "")]
    [InlineData("", "do\n        var x = gob(lk(m))\n        upp(x@uniq)\n    m.wipe()", "")]
    [InlineData("", "let x = gob(lk(m))\n    m.wipe()\n    see(x@move)", "ComparisonLoanConflict_Kd m")]
    [InlineData("", "var x = gob(lk(m))\n    x.up()\n    m.wipe()\n    x.up()", "ComparisonLoanConflict_Kd m")]
    [InlineData("M.G(o) is Put<i32>", "do\n        var g = m.lock()\n        g.put(40)\n    do\n        var g = m.lock()\n        g.put(41)", "ComparisonLoanConflict_Kd m")]
    [InlineData("M.G(o) is Evi", "see(gob(lk(m)))\n    see(gob(lk(m)))\n    m.wipe()", "")] // The identity gives `It` a form that names no Origin.
    public void AnArgumentOfAProjectionGivesNothingToWhatItsFamilyStates(string constraint, string body, string records)
        => Assert.Equal(records, Records($$"""
            contract Put<E>
                func put(self: uniq/Self, x: E) -> ()
            contract Rd
                func rd(self: ref/Self) -> i32
                func up(self: uniq/Self) -> ()
            contract Ev
                associate It is Rd
                func ev(self: ref/Self) -> Self.It
            struct Num
                Self is Rd
                public init() => ()
                public func rd(self: ref/Self) -> i32 => 0
                public func up(self: uniq/Self) -> () => ()
            contract Evi: Ev
                Self.(Ev).It is Num
            contract Gc
                associate G(a) is Ev for uniq/Self during a
                func lock(self: uniq/Self during a) -> Self.G(a)
                func wipe(self: uniq/Self) -> ()
            func lk<X>(x: uniq/X during a) -> X.G(a)
                X is Gc
                return x.lock()
            func gob<T>(g: T) -> T.It
                T is Ev
                return g.ev()
            func see<X>(x: X) -> () => ()
            func upp<X>(x: uniq/X) -> ()
                X is Rd
                x.up()
            func f<M>(m: uniq/M during o) -> ()
                M is Gc
                {{(constraint.Length == 0 ? "()" : constraint)}}
                {{body}}
            public func main() => ()

            """));

    // SPEC 15.6, 15.6.4: a part that a Type stores at a meet takes only where a slot of the meet does: Two's stand past `ref` alone, whatever stands beside it. Out
    // stores Two at two meets, so those of Out's own slots are what the meet inside Two has for slots.
    [Theory]
    [InlineData("struct Two {a, b}\n    public var p: ref/i32 during a\n    public var q: ref/i32 during b\n    public var r: ref/i32 during (a and b)\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc app<T, V, U>(t: T, v: uniq/V during z, u: U, f: ((T, uniq/V during z), U) -> ()) -> T\n    T is Copy\n    let r = t\n    f((t, v), u@move)\n    return r\nfunc putt(o: (ref/Two{q} during c, uniq/(ref/i32 during k) during m), u: ref/i32 during (q.a and q.b)) => ()\nfunc g(two: ref/Two{o} during v, y: uniq/Array<i32> during w) -> i32\n    origin w outlives (o.a and o.b)\n    var h = two@follow.p\n    let k: ref/i32 during (o.a and o.b) = y@follow[0]@ref\n    let r = app(two, h@uniq, k, putt)\n    y@follow = []\n    return r@follow.p@follow\npublic func main() => ()\n", "")]
    [InlineData("struct Two {a, b}\n    public var p: ref/i32 during a\n    public var q: ref/i32 during b\n    public var r: ref/i32 during (a and b)\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n        self.r = p\nstruct Out {a, b, c, d}\n    public var t: Two{x}\n        origin x.a == (a and b)\n        origin x.b == (c and d)\n    public init(t: Two{x})\n        origin x.a == (a and b)\n        origin x.b == (c and d)\n        self.t = t@move\nfunc put(o: uniq/Out{q} during z, v: ref/i32 during (q.a and q.b and q.c and q.d)) => o@follow.t.r = v\nfunc on<T, E>(x: uniq/T, y: E, set: (uniq/T, E) -> ()) => set(x, y@move)\npublic func main()\n    var x: Array<i32> = [41, 42, 43]\n    let y = 2\n    let z = 3\n    var s = Out.init(Two.init(y@ref, z@ref))\n    on(s@uniq, x[0]@ref, put)\n    x = []\n    let r = s.t.r@follow\n", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("struct Two {a, b}\n    public var p: ref/i32 during a\n    public var q: ref/i32 during b\n    public var r: ref/i32 during (a and b)\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n        self.r = p\nstruct Out {a, b, c, d}\n    public var t: Two{x}\n        origin x.a == (a and b)\n        origin x.b == (c and d)\n    public init(t: Two{x})\n        origin x.a == (a and b)\n        origin x.b == (c and d)\n        self.t = t@move\nfunc app<T, V, U>(t: T, v: uniq/V during z, u: U, f: ((T, uniq/V during z), U) -> ()) -> T\n    T is Copy\n    let r = t\n    f((t, v), u@move)\n    return r\nfunc putt(o: (ref/Out{q} during c, uniq/(ref/i32 during k) during m), u: ref/i32 during (q.a and q.b and q.c and q.d)) => ()\nfunc g(two: ref/Out{o} during v, y: uniq/Array<i32> during w) -> i32\n    origin w outlives (o.a and o.b and o.c and o.d)\n    var h = two@follow.t.p\n    let k: ref/i32 during (o.a and o.b and o.c and o.d) = y@follow[0]@ref\n    let r = app(two, h@uniq, k, putt)\n    y@follow = []\n    return r@follow.t.p@follow\npublic func main() => ()\n", "")]
    public void AStoredMeetTakesWhereASlotOfItDoes(string program, string records)
        => Assert.Equal(records, Records(program));

    // SPEC 15.6.4: the signature that a requirement is asked at has the requirement's own clauses, so what they set above such an Origin leads there. What a
    // conformance's evidence owes is not among them (AHandedRequirementsOwnRecordHoldsWhatItsEvidenceOwes, the last row).
    [Theory]
    [InlineData("let n = 0", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let n = r@follow", "n", "")]
    public void ARequirementsClausesStandAboveWhatItChooses(string before, string after, string records)
        => Assert.Equal(records, Records($$"""
            contract Pm<T, U, K>
                func pm(self: ref/Self, p: ref/i32 during d, t: ref/T during f, u: ref/U during e, k: K) -> ref/i32 during d
                    origin e outlives d
                    origin f outlives d
            func at<T, U, K, C>(c: ref/C, p: ref/i32 during q, t: ref/T during f, u: ref/U during e, k: K) -> ref/i32 during q
                C is Pm<T, U, K>
                origin e outlives q
                origin f outlives q
                return c.pm(p, t, u, k@move)
            func g<C>(c: ref/C, p: ref/i32 during v, a: ref/(ref/i32 during s) during v, b: ref/(ref/i32 during t) during v, y: uniq/Array<i32> during w) -> i32
                C is Pm<ref/i32 during s, ref/i32 during t, ref/i32 during (s and t)>
                origin w outlives (s and t)
                let k: ref/i32 during (s and t) = y@follow[0]@ref
                let r = at(c, p, a, b, k)
                {{before}}
                y@follow = []
                return {{after}}
            public func main() => ()

            """));

    // The other side of it: what such a clause relates two Origins by that the signature chooses both says nothing of the caller's: `r` has no Loan of `k`.
    [Fact]
    public void AClauseBetweenTwoOriginsThatItChoosesGivesNothing()
        => Assert.Empty(Records("""
            contract Later
                func later(self: ref/Self, a: ref/i32 during g, b: ref/i32 during d) -> ref/i32 during d
                    origin g outlives d
            func pick<C>(c: ref/C, k: ref/i32, x: ref/i32 during q) -> ref/i32 during q
                C is Later
                return c.later(x, x)
            func g<C>(c: ref/C, y: uniq/Array<i32>, x: ref/i32) -> i32
                C is Later
                let k = y@follow[0]@ref
                let r = pick(c, k, x)
                y@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6.4, 15.2.3 (PLAN G3403): `vw` leaves `k` at an Origin below a row of F. `s` shows that the heads of the row outlive `q`, which says nothing of the row, so `r` has
    // no Loan of `k`; `p` shows it of the row itself. A part that its declaration stores in a second struct says no more.
    [Theory]
    [InlineData("Heads", "", "")]
    [InlineData("Deep", "", "")]
    [InlineData("Heads", "p: Option<ref/F.Row during q>, ", "ComparisonLoanConflict_Kd y@follow = []")]
    public void WhatAPartOutlivesTheWholeDoesNot(string type, string whole, string records)
        => Assert.Equal(records, Records($$"""
            contract Cells
                associate Head
            contract Lay
                associate Row is Cells
            struct Heads<V> {d}
                V is Cells
                public let at: Option<ref/V.Head during d>
                public init(at: Option<ref/V.Head during d>) => self.at = at
            struct Deep<V> {d}
                V is Cells
                public let at: Heads<V> during d
                public init(at: Heads<V> during d) => self.at = at@move
            contract Vw<F, U>
                F is Lay
                func vw(self: ref/Self, s: Option<ref/F.Row during d>, u: U) -> ref/i32 during d
            func app<C, F, U>(c: ref/C, f: ref/F, s: Option<{{type}}<F.Row> during q>, {{whole}}h: ref/i32 during q, u: U) -> ref/i32 during q
                F is Lay
                C is Vw<F, U>
                let n = c.vw(.None, u@move)
                return h
            func run<C, F>(c: ref/C, f: ref/F, s: Option<{{type}}<F.Row> during q>, {{whole}}h: ref/i32 during q, y: uniq/Array<i32> during v) -> i32
                F is Lay
                C is Vw<F, ref/i32 during v>
                let k: ref/i32 during v = y@follow[0]@ref
                let r = app(c, f, s@move, {{(whole.Length > 0 ? "p, " : string.Empty)}}h, k)
                y@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6.4, 15.3.5 (PLAN G3404): `vw` may leave `k` at `q` only where it may write there. The variance of a slot joins its places, so a part that names it,
    // a signature or `obj/` makes it exclusive, but `S` itself is given by value and lends no more than a shared layer there; a `uniq/` that stands beside or
    // above, of the same Origin, is a way to write, and so is a raw layer that owns nothing, of a nested declaration too.
    [Theory]
    [InlineData("let at: ref/V.Cell(d) during d", "Option<S<F.Row> during {0}>", "")]
    [InlineData("let at: ref/V.Cell(d) during d", "Option<uniq/(S<F.Row> during {0}) during {0}>", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref/V.Cell(d) during d\n    let up: Option<uniq/(ref/i32 during d) during d>", "Option<S<F.Row> during {0}>", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref/i32 during d\n    let fn: (ref/i32 during d) -> ()", "S<F.Row> during {0}", "")]
    [InlineData("let at: ref/i32 during d\n    let fn: (ref/i32 during d) -> ()\n    let up: Option<uniq/(ref/i32 during d) during d>", "S<F.Row> during {0}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref/i32 during d\n    let p: raw/(ref/i32 during d)", "S<F.Row> during {0}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref/i32 during d\n    let cur: Cur<ref/i32 during d>", "S<F.Row> during {0}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref/i32 during d\n    let cur: Cur<i32>", "S<F.Row> during {0}", "")]
    [InlineData("let at: ref/i32 during d", "obj/(S<F.Row> during {0})", "")]
    [InlineData("let at: ref/i32 during d", "uniq/(obj/(S<F.Row> during {0})) during {0}", "ComparisonLoanConflict_Kd y@follow = []")]
    public void ACallableWritesWhereOneWayIsWrittenThrough(string fields, string given, string records)
        => Assert.Equal(records, Records($$"""
            contract Cells
                associate Cell(a)
            contract Lay
                associate Row is Cells
            struct S<V> {d}
                V is Cells
                let row: Option<ref/V during d>
                {{fields}}
            struct Cur<T>
                let p: raw/T
            contract Vw<F, U>
                F is Lay
                func vw(self: ref/Self, s: {{string.Format(given, "d")}}, p: Option<ref/F.Row during d>, u: U) -> bool
            func app<C, F, U>(c: ref/C, f: ref/F, s: {{string.Format(given, "q")}}, p: Option<ref/F.Row during q>, h: ref/i32 during q, u: U) -> ref/i32 during q
                F is Lay
                C is Vw<F, U>
                let n = c.vw(s@move, p@move, u@move)
                return h
            func run<C, F>(c: ref/C, f: ref/F, s: {{string.Format(given, "q")}}, p: Option<ref/F.Row during q>, h: ref/i32 during q, y: uniq/Array<i32> during v) -> i32
                F is Lay
                C is Vw<F, ref/i32 during v>
                let k: ref/i32 during v = y@follow[0]@ref
                let r = app(c, f, s@move, p@move, h, k)
                y@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6, 15.6.4: a requirement of an abstract Type may keep what it is given, but nothing past a shared layer, unless a part that stands there is in its result too.
    [Theory]
    [InlineData("uniq", "()", "ComparisonLoanConflict_Kd v@follow = 5")]
    [InlineData("ref", "()", "")]
    [InlineData("ref", "Self", "ComparisonLoanConflict_Kd v@follow = 5")]
    public void ARequirementKeepsNothingPastASharedLayer(string layer, string result, string records)
        => Assert.Equal(records, Records($$"""
            contract Put<E>
                func put(self: {{layer}}/Self, x: E) -> {{result}}
            func both<T, E>(x: uniq/T, y: E) -> {{result.Replace("Self", "T")}}
                T is Put<E>
                return x@follow.put(y@move)
            func f<T>(value: uniq/i32 during o, other: T) -> T
                T is Put<uniq/i32 during o>
                var v = value@move
                var s = other@move
                let child: uniq/i32 during o = v
                let r = both<T, uniq/i32 during o>(s@uniq, child@move)
                v@follow = 5
                return {{(result == "()" ? "s" : "r")}}@move
            public func main() => ()

            """));

    // The same of an Origin that stands in a Field of another argument.
    [Theory]
    [InlineData("uniq", "keep", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("ref", "look", "")]
    public void AFunctionTypeStoresOnlyWhereItMayWrite(string layer, string given, string records)
        => Assert.Equal(records, Records($$"""
            struct Cell {a}
                public var r: ref/i32 during a
                public init(r: ref/i32 during a) => self.r = r
            func call<E>(x: {{layer}}/(Cell during c), y: E, set: ({{layer}}/(Cell during c), E) -> ()) -> ()
                set(x, y@move)
            func keep(x: uniq/(Cell during c), y: ref/i32 during c) => x@follow.r = y
            func look(x: ref/(Cell during c), y: ref/i32 during c) => ()
            func g(y: uniq/i32 during w, z: ref/i32 during c) -> i32
                origin w outlives c
                var cell: Cell during c = Cell.init(z)
                call<ref/i32 during c>(cell@{{layer}}, y@follow@ref, {{given}})
                y@follow = 5
                return cell.r@follow
            public func main() => ()

            """));

    // SPEC 15.6: the signature of a Function Type in a Field is a place where a call may put a Loan past a shared layer only if it gives a value at an Origin of
    // the call: by its result, in a nested declaration too; what a callable inside it gives goes to the function called. Past `uniq` the Field `r` makes it one.
    [Theory]
    [InlineData("ref", "(ref/i32 during w) -> i32", "g(p: ref/i32) -> i32 => p@follow", "g", "")]
    [InlineData("ref", "(ref/i32 during w) -> ()", "g(p: ref/i32) -> () => ()", "g", "")]
    [InlineData("ref", "(ref/i32 during w) -> ref/i32 during w", "g(p: ref/i32 during q) -> ref/i32 during q => p", "g", "")]
    [InlineData("ref", "((ref/(ref/i32 during w)) -> ref/(ref/i32 during w), ref/i32 during w) -> ()", "g(p: (ref/(ref/i32 during q)) -> ref/(ref/i32 during q), v: ref/i32 during q) -> () => ()", "g", "")]
    [InlineData("ref", "(ref/(ref/i32 during w)) -> ref/(ref/i32 during w)", "g() => ()", "same", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("ref", "Lend during w", "g() => ()", "Lend.init(same)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("uniq", "(ref/i32 during w) -> i32", "g(p: ref/i32) -> i32 => p@follow", "g", "ComparisonLoanConflict_Kd y = 5")]
    public void AFieldsSignatureIsAPlacePastASharedLayerOnlyIfItGives(string layer, string field, string function, string value, string records)
        => Assert.Equal(records, Records($$"""
            struct Lend {w}
                public let f: (ref/(ref/i32 during w)) -> ref/(ref/i32 during w)
                public init(f: (ref/(ref/i32 during w)) -> ref/(ref/i32 during w)) => self.f = f@move
            struct Hold {w}
                public let r: ref/i32 during w
                public let f: {{field}}
                public init(r: ref/i32 during w, f: {{field}})
                    self.r = r
                    self.f = f@move
            func same(p: ref/(ref/i32 during q) during o) -> ref/(ref/i32 during q) during o => p
            func {{function}}
            func ask(t: {{layer}}/(Hold during a) during b, x: ref/i32 during a) -> i32 => x@follow
            public func main()
                var y: i32 = 1
                let z: i32 = 2
                var h = Hold.init(z@ref, {{value}})
                let n = ask(h@{{layer}}, y@ref)
                y = 5
                let m = h.r@follow

            """));

    // The same of a Type argument, with a member that calls the Field; and below a pair layer, in each Semantics case as the layer that it is there.
    [Theory]
    [InlineData("(ref/T, ref/T) -> bool", "same(a: ref/(ref/i32 during p) during q, b: ref/(ref/i32 during p) during r) -> bool => a@follow@follow == b@follow@follow", "self.eq(self.item@ref, k)", "")]
    [InlineData("(ref/T) -> ref/T", "same(a: ref/(ref/i32 during p) during q) -> ref/(ref/i32 during p) during q => a", "true", "ComparisonLoanConflict_Kd y = 5")]
    public void AContainerIsAPlacePastASharedLayerOnlyIfItsFieldGives(string field, string function, string body, string records)
        => Assert.Equal(records, Records($$"""
            struct Bag<T>
                public let item: T
                public let eq: {{field}}
                public init(item: T, eq: {{field}})
                    self.item = item@move
                    self.eq = eq@move
                public func has(self: ref/Self, k: ref/T) -> bool => {{body}}
            func {{function}}
            public func main()
                var y: i32 = 1
                let z: i32 = 2
                let g = Bag<ref/i32>.init(z@ref, same)
                let k = y@ref
                let n = g@ref.has(k@ref)
                y = 5
                let m = g.item@follow

            """));

    [Theory]
    [InlineData("ref", "")]
    [InlineData("uniq", "ComparisonLoanConflict_Kd y = 5")]
    public void AFieldsSignatureBelowAPairLayerIsAPlaceByCase(string layer, string records)
        => Assert.Equal(records, Records($$"""
            struct Hold {w}
                public let r: ref/i32 during w
                public let f: (ref/i32 during w) -> i32
                public init(r: ref/i32 during w, f: (ref/i32 during w) -> i32)
                    self.r = r
                    self.f = f@move
            func g(p: ref/i32) -> i32 => p@follow
            func ask<s/T>(t: s/(Hold during a) during b, x: ref/i32 during a) -> i32
                s is ref or uniq
                return x@follow
            public func main()
                var y: i32 = 1
                let z: i32 = 2
                var h = Hold.init(z@ref, g)
                let n = ask<{{layer}}/i32>(h@{{layer}}, y@ref)
                y = 5
                let m = h.r@follow

            """));

    // SPEC 5.6 (DECISIONS R4-M40): the third operand of a range's RawSlice, which its declaration does not name, stands in the Slice that it forms: a Loan
    // at an element comes to the same place of the Slice's element, one at a layer above the elements to the Slice's own Origin alone, and each on from there.
    [Theory]
    [InlineData("i32", "; ; 1:0; 0:0+", "1>0")]
    [InlineData("ref/i32 during a", "; ; 2:0 3:1; 0:0+ 1:1+", "1>0 2>0 3>0 3>1")]
    public void WhatASliceRetainsStandsInIt(string element, string positions, string edges)
    {
        var graph = CallGraph($"func f(v: Slice<{element}> during k)\n    _ = v[0..1]\n", static x => x is { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.RawSlice });
        Assert.Equal((positions, edges), (graph.Positions, graph.Edges));
    }

    // The same of a shared borrow of an array, whose own Origin is the borrow's.
    [Theory]
    [InlineData("ref/Array<ref/i32 during a> during k")]
    [InlineData("ref/[2 of ref/i32 during a] during k")]
    public void WhatASliceRetainsOfAnArrayStandsInIt(string sequence)
    {
        var graph = CallGraph($"func f(v: {sequence})\n    _ = v[0..1]\n", static x => x is { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.RawSlice });
        Assert.Equal(("2:0 3:1", "1>0 2>0 3>0 3>1"), (graph.Positions.Split("; ")[2], graph.Edges));
    }

    // SPEC 5.6, 15.6: an element that is read through the Slice of a range lasts past a change of the sequence, and the Slice does not: of an Array, a fixed array,
    // a Slice, and in a Closure that captures the borrow.
    [Theory]
    [InlineData("    let s = xs[1..]\n", "s[0]", "", "xs = [e, e]")]
    [InlineData("    let t = xs[..]\n    let s = t[1..]\n", "s[0]", "", "xs = [e, e]")]
    [InlineData("    var zs: [2 of ref/i32 during w] = [e, e]\n    let s = zs[1..]\n", "s[0]", "", "zs = [e, e]")]
    [InlineData("    let r = xs@ref\n    let last = func [r] () -> ref/i32 during w => r[1..][0]\n", "last()", "", "xs = [e, e]")]
    [InlineData("    let s = xs[1..]\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    [InlineData("    let t = xs[..]\n    let s = t[1..]\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    [InlineData("    var zs: [2 of ref/i32 during w] = [e, e]\n    let s = zs[1..]\n", "s[0]", "show(s[0])", "zs = [e, e]")]
    [InlineData("    let r = xs@ref\n    let last = func [r] () => r[1..]\n    let s = last()\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    public void ASliceOfARangeKeepsItsSequenceAndItsElementsDoNot(string slice, string element, string later, string write)
        => Assert.Equal(
            later.Length > 0 ? $"ComparisonLoanConflict_Kd {write}" : string.Empty,
            Records($"func show(x: ref/i32) => ()\nfunc f(e: ref/i32 during w)\n    var xs: Array<ref/i32 during w> = [e, e]\n{slice}    let v = {element}\n    {write}\n    show(v)\n{(later.Length > 0 ? $"    {later}\n" : string.Empty)}public func main() => ()\n"));

    // A graph is formed again in each view and in each version of the program, in the storage that the first ones took: a call that ties, one of a callable
    // that this body does not see, one with a stored meet, a `drop`.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmGraphAllocatesNothing()
    {
        const string callees = """
            struct Met {a, b}
                let r: ref/i32 during (a and b)
                public init(r: ref/i32 during (a and b)) => self.r = r
            func g<T>(x: uniq/Array<T>, v: T) => ()
            func m(w: uniq/Met{r}, v: ref/i32) => ()
            func f(h: (ref/i32 during a) -> ref/i32 during a, x: uniq/Array<ref/i32 during a>, v: ref/i32 during a, d: Both{s}, w: uniq/Met{r})
                g(x, v)
                _ = h(v)
                m(w, v)
            public func main() => ()

            """;
        var c = MirBuildTest.Compile(RelatingDrops + callees);
        var program = c.BuildMir();
        Assert.Empty(c.Binding.Issues);
        var (body, stratum, graphs, bytes) = (Body(program, "f"), new Stratum(c.Types), 0, -1L);
        stratum.Run(program, body, () =>
        {
            var whole = c.Types.Numbered(stratum.TypeOf(body, 4)!);
            void Form()
            {
                program.Version++;
                stratum.Borrows.BeginGraphs();
                _ = stratum.Borrows.FormFlow(AdtDef.DestructorSymbol(whole), whole, whole, default);
                graphs = 1;
                foreach (ref readonly var block in body.Blocks)
                {
                    if (block.Terminator.Kind == MirTerminatorKind.Call)
                    {
                        _ = stratum.Borrows.FormFlow(block.Terminator, body.Subject(block.Terminator.Source));
                        graphs++;
                    }
                }
            }

            Form();
            bytes = AllocationMeasurement.Measure(Form);
        });
        Assert.Equal((4, 0L), (graphs, bytes));
    }

    // The graph of f's first call of a callee: per input, then of the result, its positions; its edges; what it ties.
    private static (string Positions, string Edges, string Ties) CallGraph(string source, Func<MirCallee, bool> callee)
    {
        var c = MirBuildTest.Compile($"{source}public func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(c.Binding.Issues);
        var (body, stratum, found, edges, ties) = (Body(program, "f"), new Stratum(c.Types), new List<string>(), string.Empty, string.Empty);
        stratum.Run(program, body, () =>
        {
            var at = body.Blocks.ToArray().First(x => x.Terminator.Kind == MirTerminatorKind.Call && callee(x.Terminator.Callee)).Terminator;
            var flow = stratum.Borrows.Flow(stratum.Borrows.FormFlow(at, body.Subject(at.Source)));
            for (var input = 0; input <= at.Count; input++)
            {
                var (run, places) = (input < at.Count ? input : ContractFlow.Result, new List<string>());
                for (var p = 0; p < flow.Nodes(run).Length; p++)
                {
                    places.Add($"{flow.Nodes(run)[p]}:{string.Join(',', flow.Stands(run, p).ToArray())}{(flow.Exit(run, p) ? "+" : string.Empty)}{(flow.Many(run, p) ? "*" : string.Empty)}");
                }

                found.Add(string.Join(' ', places));
            }

            edges = string.Join(' ', flow.Edges.ToArray().Order().Select(static x => $"{x.From}>{x.To}"));
            ties = string.Join(' ', flow.Tied.ToArray().Select(static x => $"{x.LeftInput}.{x.LeftPosition}>{x.RightInput}.{x.RightPosition}"));
        });
        return (string.Join("; ", found), edges, ties);
    }

    private static string Standing(string type, Func<Compilation, BoundType, BoundType, List<BoundType>> parts)
    {
        var c = MirBuildTest.Compile($"{ProjectionShapes}func f<T, I>(v: {type}, w: I.Item)\n    I is Src\n    I.Item is Src\n    ()\npublic func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(c.Binding.Issues);
        var (body, stratum, standing) = (Body(program, "f"), new Stratum(c.Types), new List<string>());
        stratum.Run(program, body, () =>
        {
            var whole = c.Types.Numbered(stratum.TypeOf(body, 1)!);
            foreach (var part in parts(c, whole, stratum.TypeOf(body, 2)!))
            {
                var flow = stratum.Borrows.Flow(stratum.Borrows.FormFlow(null, part, whole, default));
                standing.Add($"{part}: {string.Join(' ', flow.Stands(0, 0).ToArray())}");
            }
        });
        return string.Join("; ", standing);
    }

    private readonly struct ErasedParts(List<BoundType> parts) : IMirDestruction
    {
        public bool First(BoundType type, int depth) => !parts.Contains(type);

        public bool Visit(BoundType type, int depth)
        {
            parts.Add(type);
            return false;
        }

        public bool Deep(BoundType type) => throw new InvalidOperationException($"`{type}` is past the depth bound.");
    }
}
