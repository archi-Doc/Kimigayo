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
        struct Box<I is Src>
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
        struct Both {origin x, origin y, origin o, origin p}
            y outlives x
            let a: uniq{o}/ref{x}/i32
            let b: uniq{p}/ref{y}/i32
            public init(a: uniq{o}/ref{x}/i32, b: uniq{p}/ref{y}/i32)
                self.a = a@move
                self.b = b@move
            drop => self.a@follow = self.b@follow

        """;

    // Per hidden part of `v`, the positions of `v` that it stands at: a projection that a declared Type stores has one of its own, beside its subject's.
    [Theory]
    [InlineData("T", "T: 0")]
    [InlineData("Two<T, Option<T>>", "T: 0")]
    [InlineData("Two<T, Box<I>>", "T: 0; I.Item: 2")]
    [InlineData("Two<I.Item, Box<I>>", "I.Item: 0")]
    [InlineData("Box<I.Item>", "I.Item.Item: 1")]
    public void AHiddenPartIsDestroyedWhereTheWholeShowsIt(string type, string expected)
        => Assert.Equal(expected, Standing(type, static (c, whole, other) =>
        {
            var parts = new List<BoundType>();
            var visitor = new ErasedParts(parts);
            _ = MirTypes.Destruction(c.Types, whole, [], ref visitor);
            return parts;
        }));

    // A part that the whole does not show may stand anywhere in it.
    [Fact]
    public void APartThatNothingPlacesStandsEverywhere()
        => Assert.Equal("I.Item: 0 1", Standing("Two<T, ref/i32>", static (_, _, other) => [other]));

    // SPEC 15.6.4, 16.3: a `drop` writes what stands at y to x, as its Type's premise allows; each call that gives such a value has that premise, so it has tied
    // the two at its result, and the graph of the `drop` ties nothing.
    [Theory]
    [InlineData("init", "Both.init(a@move, b@move)")]
    [InlineData("made", "made(a@move, b@move)")]
    public void WhatADropRelatesItsValuesGiverHasTied(string callee, string call)
    {
        const string made = """
            func made {origin k, origin l} (a: uniq/ref{k}/i32, b: uniq/ref{l}/i32) -> Both{x: k, y: l, o: a, p: b}
                return Both.init(a@move, b@move)
            func f {origin k, origin l} (a: uniq/ref{k}/i32, b: uniq/ref{l}/i32)
                l outlives k

            """;
        var graph = CallGraph($"{RelatingDrops}{made}    let d = {call}\n", x => x.Symbol?.Name == callee);
        Assert.Contains("-1.1>-1.0", graph.Ties.Split(' '));
    }

    // The positions of a call are its contract's: per input, then of the result, the node of each, the operand's positions that stand there, `+` for an exit
    // and `*` for one that stands at two places. Two names of the callee are two nodes where the call has one Origin; one name is one, whatever
    // the call has there. Where the caller proves a hidden part Owned no Loan stands, so nothing leaves there and no relation lasts. After `|` those that do.
    [Theory]
    [InlineData("func g<A, B>(x: uniq/(Array<A>, Array<B>), v: B) => ()\n", " {origin k} (x: uniq/(Array<ref{k}/i32>, Array<ref{k}/i32>), v: ref{k}/i32)", "g(x, v)", "0:0 1:1+ 2:1+; 2:0;  | ")]
    [InlineData("func g<T>(t: (uniq/T, uniq/T)) => ()\n", " {origin a} (v: uniq/ref{a}/i32, w: uniq/ref{a}/i32)", "g((v, w))", "0:0 1:1+* 2:2;  | 0.1>0.1")]
    [InlineData("func g {origin p} (x: (ref{p}/i32, ref{p}/i32)) => ()\n", "(v: ref/i32, w: ref/i32)", "g((v, w))", "0:0,1;  | ")]
    [InlineData("func g<T is Copy>(x: T) -> (T, T)\n    return (x, x)\n", "(v: ref/i32, w: ref/i32)", "let r: (ref{v}/i32, ref{v}/i32) = g(v)", "0:0; 0:0+ | ")]
    [InlineData("func g<T>(x: uniq/Array<T>, v: T) => ()\n", "<U>(x: uniq/Array<U>, v: U)", "g(x, v@move)", "0:0 1:1+; 1:0+;  | 0.1>1.0 1.0>0.1")]
    [InlineData("func g<T>(start: T, end: T) => ()\n", "<U>(x: U, y: U)", "g(x@move, y@move)", "0:0+; 0:0+;  | 0.0>1.0 1.0>0.0")]
    [InlineData("func g<T>(start: T, end: T) => ()\n", "<U is Owned>(x: U, y: U)", "g(x@move, y@move)", "-1:0; -1:0;  | ")]
    [InlineData("func g<T>(x: uniq/Array<T>, v: T) => ()\n", "<U is Owned>(x: uniq/Array<U>, v: U)", "g(x, v@move)", "0:0 -1:1; -1:0;  | ")]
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
    [InlineData("uniq", "both<T, uniq{o}/i32>(s@uniq, child@move, set@move, see@move)", "v@follow = 5")]
    [InlineData("ref", "both<T, uniq{o}/i32>(s@uniq, child@move, set@move, see@move)", "")]
    public void AFunctionTypesSignatureIsNoPlaceOfItsOwn(string layer, string handed, string conflict)
        => Assert.Equal(conflict.Length == 0 ? conflict : $"ComparisonLoanConflict_Kd {conflict}", Records($$"""
            func both<T, E>(x: uniq/T, y: E, set: ({{layer}}/T, E) -> (), see: (ref/T) -> ()) -> ()
                set(x@follow@{{layer}}, y@move)
                see(x@follow@ref)
            func f<T> {origin o} (value: uniq{o}/i32, other: T, set: ({{layer}}/T, uniq{o}/i32) -> (), see: (ref/T) -> ()) -> ()
                var v = value@move
                var s = other@move
                let child: uniq{o}/i32 = v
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
            func f<T> {origin o} (value: uniq{o}/i32, other: T, key: {{inner}}, set: ({{layer}}/T, uniq{o}/i32, {{inner}}) -> ()) -> ()
                var v = value@move
                var s = other@move
                let child: uniq{o}/i32 = v
                both<T, uniq{o}/i32>(s@uniq, child@move, key@move, set@move)
                v@follow = 5
            public func main() => ()

            """));

    // SPEC 15.6.4, 15.3.6, 15.3.7: what a callable that no one sees leaves at an Origin that each call chooses comes from all that outlives the meet of what its
    // signature has above that Origin, and goes on to what all of these outlive: not into a list of the Type, nor by one that leaves nothing. What it leaves at a meet
    // that a Type stores a part at comes from all that outlives that meet.
    [Theory]
    [InlineData("func at<T, U>(t: ref/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{t}/i32 => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{t}/i32 => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "tp.0@follow", "")]
    [InlineData("func at<T, U>(t: ref/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{t}/i32 => f(t, u@move)\n", "let u = if y > 5 => tp.0 else => x[0]@ref\n    let r = at(tp@ref, u, key)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func see<T, U>(t: ref/T, u: U, f: (ref/T, U) -> ()) -> ref{t}/T\n    f(t, u@move)\n    return t\nfunc seen {origin s, origin t} (p: ref/(ref{s}/i32, ref{t}/i32), k: ref{s and t}/i32) => ()\n", "let r = see(tp@ref, x[0]@ref, seen)", "r@follow.0@follow", "")]
    [InlineData("func has<T, U>(ts: uniq/T, p: ref/U, eq: (ref/T, ref/U) -> bool) -> bool => eq(ts@follow@ref, p)\nfunc eqv(a: ref/(ref/i32, ref/i32), b: ref/ref/i32) -> bool => a@follow.0@follow == b@follow@follow\n", "let k = x[0]@ref\n    let r = has(tp@uniq, k@ref, eqv)", "tp.0@follow", "")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put {origin qA, origin qB} (t: uniq/Two{a: qA, b: qB}, v: ref{qA and qB}/i32) => t@follow.r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var w = Two.init(y@ref, z@ref)\n    both(w@uniq, x[0]@ref, put)", "w.r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{t}/i32 => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "y", "")]
    [InlineData("func at<T, U>(t: ref/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{t}/i32 => f(t, u@move)\nfunc keyT {origin s, origin t} (p: ref/(ref{s}/i32, ref{t}/i32), k: (ref{s and t}/i32, i32)) -> ref{p}/i32 => k.0\n", "let r = at(tp@ref, (x[0]@ref, 7), keyT)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{t}/i32 => f(t, u@move)\nfunc keyT {origin s, origin t} (p: ref/(ref{s}/i32, ref{t}/i32), k: (ref{s and t}/i32, i32)) -> ref{p}/i32 => k.0\n", "let r = at(tp@ref, (x[0]@ref, 7), keyT)", "y", "")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put {origin qA, origin qB} (t: uniq/Array<Two{a: qA, b: qB}>, v: ref{qA and qB}/i32) => t@follow[0].r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var o = [Two.init(y@ref, z@ref)]\n    both(o@uniq, x[0]@ref, put)", "o[0].r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put {origin qA, origin qB} (t: uniq/Array<Two{a: qA, b: qB}>, v: ref{qA and qB}/i32) => t@follow[0].r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var o = [Two.init(y@ref, z@ref)]\n    both(o@uniq, x[0]@ref, put)", "y", "")]
    public void AnUnseenCallableLeavesWhatLeadsToTheMeetAboveIt(string callee, string call, string use, string records)
        => Assert.Equal(records, Records($$"""
            {{callee}}func key {origin s, origin t} (p: ref/(ref{s}/i32, ref{t}/i32), k: ref{s and t}/i32) -> ref{p}/i32 => k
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
                associate Pl{origin a, origin b} is R
                func give(self: ref/Self, y: ref/i32) -> Self.Pl{self, y}
            func see<T>(x: T) => ()
            func read<V is R>(v: V) -> V.Item
                return v.item()
            func deep<V is R>(v: V) -> V.Item.Item
                let i = v.item()
                return i.item()
            func pair<V is R>(v: V, w: V) -> (V.Item, V.Item)
                return (v.item(), w.item())
            func first<V is R, W is R>(v: V, w: W) -> V.Item
                see(w.item())
                return v.item()
            func put<V is R>(v: V, o: uniq/V.Item)
                o@follow = v.item()
            func g<F is G>(f: F)
                var y = 1
                var z = 2
                var x = {{value}}
                {{write}}
                see(x@move)
            public func main() => ()

            """));

    // SPEC 15.2.3, 15.6.4 (PLAN G4178): the implementation of a requirement and a specialization know what a projection is, `ref{i}/i32` here, so where a contract
    // places one above an Origin, as `Cursor<L>{at}` does, a Loan that its subject holds may come there. Not where the contract places none above it (`near`); one that is another projection of the
    // subject says nothing less (`Twin`). Where a premise makes the projection Owned, by its Type (`Plain`) or by its word (`Kept`, `Whole`), the program is valid, and refused since Q-1982: what the
    // list holds and `at` are given together in `Cursor<L>{at}`, whose `current` borrows an item at `at` and whose own Constraints do not make that Owned (SPEC 15.6.4; a known price).
    // Fail-before on dev bfb6af037: no row had a record.
    [Theory]
    [InlineData("Listing", "mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Listing", "both(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Listing", "d.mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Twin", "mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Twin", "both(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Listing", "c.label = near(t@ref, page@ref)", "")]
    [InlineData("Plain", "mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Plain", "d.mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Kept", "mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Whole", "mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    public void WhatAProjectionOutlivesTakesWhatItsSubjectHolds(string family, string call, string records)
        => Assert.Equal(records, Records($$"""
            contract Listing
                associate Item
            contract Plain: Listing
                Self.Item is i32
            contract Twin: Listing
                associate Other
                Self.Item is Self.Other
            contract Kept: Listing
                Self.Item is Owned
            contract Whole: Listing
                Self.Item is PrimitiveInteger
            struct Names {origin b}
                Self is Listing
                associate Listing.Item is ref{b}/i32
                public let first: ref{b}/i32
            struct Cursor<L is Listing> {origin at}
                public var label: ref{at}/i32
                public var current: Option<ref{at}/L.(Listing).Item>
                public init(label: ref{at}/i32)
                    self.label = label
                    self.current = .None
            contract Maker
                associate E{origin i} is {{family}}
                func make(self: ref/Self, x: ref/i32) -> Self.E{x}
                func mark {origin i} (self: ref/Self, list: ref/Self.E{i}, c: uniq/Cursor<Self.E{i}>) -> ()
            func mark<L is Listing>(list: ref/L, c: uniq/Cursor<L>) -> ()
                ()
            specialize func mark<Names>(list: ref/Names, c: uniq/Cursor<Names>) -> () => c.label = list.first
            func both<L is Listing>(list: ref/L, c: uniq/Cursor<L>) -> ()
                mark(list, c)
            func near<L is Listing>(list: ref/L, page: ref/i32) -> ref{page}/i32
                return page
            func job<D is Maker>(d: ref/D) -> i32
                let page = 1
                var y = 2
                var h = page@ref
                do
                    let r = y@ref
                    let t = d.make(r)
                    var c = Cursor<D.E{r}>.init(page@ref)
                    {{call}}
                    h = c.label
                y = 5
                return h@follow
            public func main() => ()

            """));

    // SPEC 15.6.4, 15.6.5 (PLAN G4178, G4160): what such a call may bring to the label it brings there wherever the callable of the body that makes it is: through a callback in a callback, by a function or a requirement, and where one
    // callback marks the cursor and another beside it reads the label. Where the item is Owned (`Kept`) the program is valid, and refused since Q-1982: what the list holds and `at` are given together in
    // `Cursor<L>{at}` (WhatAProjectionOutlivesTakesWhatItsSubjectHolds; SPEC 15.6.4; a known price). `@S` is the signature of a callback that is given the list and the cursor.
    [Theory]
    [InlineData("let fill = func [d] @S|            let step = func [d] @S => mark(list, c)|            step(list, c)|        fill(t@ref, c@uniq)|        h = c.label")]
    [InlineData("let fill = func [d] @S|            let step = func [d] @S => d.mark(list, c)|            step(list, c)|        fill(t@ref, c@uniq)|        h = c.label")]
    [InlineData("let set = func [] @S => mark(list, c)|        let take = func [] (c: ref/Cursor<D.E{w}>{at}) -> ref{at}/i32 => c.label|        set(t@ref, c@uniq)|        h = take(c@ref)")]
    public void WhatAProjectionHoldsGoesThroughTheCallablesOfANest(string use)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y = 5", Of("Listing"));
        Assert.Equal("ComparisonLoanConflict_Kd y = 5", Of("Kept"));

        string Of(string family)
            => Records(("contract Listing|    associate Item|contract Kept: Listing|    Self.Item is Owned|struct Cursor<L is Listing> {origin at}|    public var label: ref{at}/i32|    public var current: Option<ref{at}/L.(Listing).Item>|" +
                $"    public init(label: ref{{at}}/i32)|        self.label = label|        self.current = .None|contract Maker|    associate E{{origin i}} is {family}|    func make(self: ref/Self, x: ref/i32) -> Self.E{{x}}|" +
                "    func mark {origin i} (self: ref/Self, list: ref/Self.E{i}, c: uniq/Cursor<Self.E{i}>) -> ()|func mark<L is Listing>(list: ref/L, c: uniq/Cursor<L>) -> ()|    ()|" +
                "func job<D is Maker>(d: ref/D) -> i32|    let page = 1|    var y = 2|    var h = page@ref|    do|        let w = y@ref|        let t = d.make(w)|        var c: Cursor<D.E{w}>{origin at} = Cursor<D.E{w}>.init(page@ref)|        " +
                use.Replace("@S", "(list: ref/D.E{w}, c: uniq/Cursor<D.E{w}>{at})", StringComparison.Ordinal) + "|    y = 5|    return h@follow|public func main() => ()|").Replace('|', '\n'));
    }

    // SPEC 15.6.4 (a) (2) (PLAN G4343): the same where a premise of the callee says what an item is one Contract deeper, so that no Type of the contract names the projection: `L is TextPair<V>`, that
    // supplies `L.(Pair).Half is Texts<V>`, that supplies `L.(Pair).Half.(Listing).Item is V`. Of two projections that are one Type each brings what its own subject holds, whichever is said
    // first; a clause of one list at `static` is no clause of its family. Where the item has no Origin (`Counts`) the program is valid, and refused since Q-1982: the list's Origin and the page's are given
    // together in the premise `D.(Maker).E{w} is Counts<ref{w}/i32>` (SPEC 15.6.4; a known price). Fail-before on dev 3adf72c486: no row had a record.
    [Theory]
    [InlineData("TextPair", "<L is TextPair<ref{page}/i32>>(list: ref/L", "", "label(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Sorted", "<L is Sorted<ref{page}/i32>>(list: ref/L", "", "label(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Numbered", "<L is Numbered<ref{page}/i32>>(list: ref/L", "", "label(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Counts", "<L is Counts<ref{page}/i32>>(list: ref/L", "", "label(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("TextPair", "<D is Maker> {origin i} (d: ref/D, list: ref/D.(Maker).E{i}", "D.(Maker).Front is TextPair<ref{page}/i32>\n    D.(Maker).E{i} is TextPair<ref{page}/i32>", "label(d, t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("TextPair", "<D is Maker> {origin i} (d: ref/D, list: ref/D.(Maker).E{i}", "D.(Maker).E{i} is TextPair<ref{page}/i32>\n    D.(Maker).Front is TextPair<ref{page}/i32>", "label(d, t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("TextPair", "<D is Maker> {origin i} (d: ref/D, list: ref/D.(Maker).E{i}", "D.(Maker).E{static} is TextPair<ref{page}/i32>\n    D.(Maker).E{i} is TextPair<ref{page}/i32>", "label(d, t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void WhatAPremiseSuppliesDeeperTakesWhatItsSubjectHolds(string pair, string list, string premises, string call, string records)
        => Assert.Equal(records, Records($$"""
            contract Listing
                associate Item
            contract Texts<V>: Listing
                Self.Item is V
            contract Pair
                associate Half is Listing
            contract TextPair<V>: Pair
                Self.Half is Texts<V>
            contract Sorted<V>: TextPair<V>
            contract Numbered<V>: Pair
                Self.Half is Texts<(V, i32)>
            contract Counts<V>: Pair
                Self.Half is Texts<i32>
            contract Maker
                associate Front is Pair
                associate E{origin i} is Pair
                func make(self: ref/Self, x: ref/i32) -> Self.E{x}
            func label{{list}}, page: ref/i32) -> ref{page}/i32
                {{premises}}
                return page
            func see<T>(x: T) => ()
            func job<D is Maker> {origin w} (d: ref/D, page: ref{w}/i32, y: uniq{w}/i32)
                D.(Maker).Front is TextPair<ref{w}/i32>
                D.(Maker).E{static} is TextPair<ref{w}/i32>
                D.(Maker).E{w} is {{pair}}<ref{w}/i32>
                var h = page
                do
                    let t: D.(Maker).E{w} = d.make(y@follow@ref)
                    h = {{call}}
                y@follow = 5
                see(h)
            public func main() => ()

            """));

    // SPEC 15.6.4 (PLAN G4343): a clause that a Contract states for its whole family says nothing of another one: where the table of one Origin alone has cells at `w`, or that of `static` beside it, the
    // clause of its walks (`Way{_}`) says nothing of the tables. In the first row the cell of every table that `make` gives is `D.Label`, so what the table is made over is in none, though what a walk lends
    // at each step is its item under another name (`LentItem{_} is Item`, as an Iterator of the library says). It is valid, and refused since Q-1982: the table's Origin and what `D` holds are given together
    // in `D.(Maker).Made{..}`, and this and the title's Origin in the premise `D.(Maker).Label is ref{w}/i32` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("Table<Self.(Maker).Label>", "D.(Maker).Label is ref{w}/i32", "t", "<L is Table<ref{title}/i32>>(table: ref/L", "", "widest(t@ref, title)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Walks", "D.(Maker).Made{w} is Table<ref{w}/i32>", "t: D.(Maker).Made{w}", "<L is Table<ref{title}/i32>>(table: ref/L", "", "widest(t@ref, title)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Walks", "D.(Maker).Made{w} is Table<ref{w}/i32>\n    D.(Maker).Made{static} is Table<ref{w}/i32>", "t: D.(Maker).Made{w}", "<D is Maker> {origin i} (d: ref/D, table: ref/D.(Maker).Made{i}", "D.(Maker).Made{static} is Table<ref{title}/i32>\n    D.(Maker).Made{i} is Table<ref{title}/i32>", "widest(d, t@ref, title)", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AFamilysClauseFreesAnOriginOfThatFamilyAlone(string made, string stated, string given, string table, string premises, string call, string records)
        => Assert.Equal(records, Records($$"""
            contract Listing
                associate Item
            contract Texts<V>: Listing
                Self.(Listing).Item is V
            contract Lending
                associate LentItem{origin step}
            contract Walk: Lending
                associate Item
                associate Lending.LentItem{_} is Item
            contract Walks
                associate Way{origin source} is Walk
            contract RowsOf<V>: Walk
                Self.(Walk).Item is Texts<V>
            contract Table<V>: Walks
                associate Walks.Way{_} is RowsOf<V>
            contract Maker
                associate Label
                associate Made{origin i} is {{made}}
                func make(self: ref/Self, x: ref/i32) -> Self.(Maker).Made{x}
            func widest{{table}}, title: ref/i32) -> ref{title}/i32
                {{premises}}
                return title
            func see<T>(x: T) => ()
            func job<D is Maker> {origin w} (d: ref/D, title: ref{w}/i32, y: uniq{w}/i32)
                {{stated}}
                var h = title
                do
                    let {{given}} = d.make(y@follow@ref)
                    h = {{call}}
                y@follow = 5
                see(h)
            public func main() => ()

            """));

    // Who states what the item of a list is, and what (PLAN G4178): each cell of the table `artifacts/units/repairs/g4178/table`. `job` keeps the label of a cursor after what its list borrows at `y` has
    // a new value. The Loan is in the label whatever is stated, by a callee's own Constraint too: `ref{z}/i32` may be `ref{y}/i32`, since the two Origins may be one. Harmless always, and refused, is Copy,
    // which a borrow is too, and since Q-1982 an item that `job` proves Owned, by its own Constraint or a Contract's, or that a `Fixed<T>` states for the lists at every Origin: what the list holds and `at`
    // are given together in `Cursor<L>{at}`, whose own Constraints do not make the item Owned (SPEC 15.6.4; a known price). None comes by a `Slot<i32>`, whose Type has no name of the list.
    public static TheoryData<string, string, string, bool> ItemStatements
    {
        get
        {
            const string List = "D.(Maker<T>).E{y}", Item = $"{List}.(Listing).Item";
            var (rows, doors) = (new TheoryData<string, string, string, bool>(), new[] { "d.mark(t@ref, c@uniq)", "mark(t@ref, c@uniq)", $"via(mark<{List}>, t@ref, c@uniq)", "helper<D, T>(d, t@ref, c@uniq)" });
            foreach (var what in new[] { string.Empty, "i32", "Owned", "T; T is Owned", "Copy", "D.(Maker<T>).K{y}", "T", "ref{z}/i32" })
            {
                var caller = what.Length == 0 ? string.Empty : $"{Item} is {what}";
                var one = what.Split(';')[0];
                var both = what switch
                {
                    { Length: 0 } => $"both<{List}, {Item}>(t@ref, c@uniq)",
                    "Owned" or "Copy" => $"both{what}(t@ref, c@uniq)",
                    _ => $"both<{List}, {one}>(t@ref, c@uniq)",
                };

                Array.ForEach(doors, door => rows.Add("Listing", caller, door, true)); // The caller's statement alone.
                rows.Add("Listing", caller, both, true); // The callee's own beside it, or alone.
                if (what.Length > 0 && what is not ("Owned" or "Copy"))
                {
                    // The callee's Types name the item by what is one with it alone.
                    rows.Add("Listing", caller, $"var s = Slot<{one}>.init(page); bothSlots<{List}, {one}>(t@ref, s@uniq); c.label = s.label", one != "i32");
                }
            }

            foreach (var (family, more) in new[] { ("Plain", string.Empty), ("Kept", string.Empty), ("Fixed<T>", "T is Owned"), ("Copied", string.Empty), ("Twin", string.Empty), ("Fixed<T>", string.Empty) })
            {
                Array.ForEach(doors, door => rows.Add(family, more, door, true)); // The Contract's.
            }

            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(ItemStatements))]
    public void OnlyWhatACallerProvesOwnedTakesNothingOfItsSubject(string family, string stated, string call, bool keeps)
    {
        Assert.Equal(keeps ? "ComparisonLoanConflict_Kd y@follow = 5" : string.Empty, Records(Text("y@follow = 5", "use(h)")));
        Assert.Equal(string.Empty, Records(Text("use(h)", "y@follow = 5")));

        string Text(string first, string second) => $$"""
            contract Listing
                associate Item
            contract Plain: Listing
                Self.Item is i32
            contract Kept: Listing
                Self.Item is Owned
            contract Copied: Listing
                Self.Item is Copy
            contract Fixed<T>: Listing
                Self.Item is T
            contract Twin: Listing
                associate Other
                Self.Item is Self.Other
            struct Names {origin b}
                Self is Listing
                associate Listing.Item is ref{b}/i32
                public let first: ref{b}/i32
            struct Cursor<L is Listing> {origin at}
                public var label: ref{at}/i32
                public var current: Option<ref{at}/L.(Listing).Item>
                public init(label: ref{at}/i32)
                    self.label = label
                    self.current = .None
            struct Slot<X> {origin at}
                public var label: ref{at}/i32
                public var current: Option<ref{at}/X>
                public init(label: ref{at}/i32)
                    self.label = label
                    self.current = .None
            contract Maker<T>
                associate E{origin i} is {{family}}
                associate K{origin i}
                func make(self: ref/Self, x: ref/i32) -> Self.E{x}
                func mark {origin i} (self: ref/Self, list: ref/Self.E{i}, c: uniq/Cursor<Self.E{i}>) -> ()
            func mark<L is Listing>(list: ref/L, c: uniq/Cursor<L>) -> ()
                ()
            specialize func mark<Names>(list: ref/Names, c: uniq/Cursor<Names>) -> () => c.label = list.first
            func both<L is Listing, T>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L.(Listing).Item is T
                mark(list, c)
            func bothOwned<L is Listing>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L.(Listing).Item is Owned
                mark(list, c)
            func bothCopy<L is Listing>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L.(Listing).Item is Copy
                mark(list, c)
            func markSlot<L is Listing>(list: ref/L, s: uniq/Slot<L.(Listing).Item>) -> ()
                var c = Cursor<L>.init(s.label)
                mark(list, c@uniq)
                s.label = c.label
            func bothSlots<L is Listing, T>(list: ref/L, s: uniq/Slot<T>) -> ()
                L.(Listing).Item is T
                markSlot(list, s)
            func via<F is Callable<(ref/L, uniq/Cursor<L>) -> ()>, L is Listing>(f: F, list: ref/L, c: uniq/Cursor<L>) -> ()
                f(list, c)
            func helper<D is Maker<T>, T> {origin i} (d: ref/D, list: ref/D.(Maker<T>).E{i}, c: uniq/Cursor<D.(Maker<T>).E{i}>) -> ()
                d.mark(list, c)
            func use(h: ref/i32) -> () => ()
            func job<D is Maker<T>, {{(stated.EndsWith("T is Owned", StringComparison.Ordinal) ? "T is Owned" : "T")}}>(d: ref/D, page: ref/i32, z: ref/i32, y: uniq/i32) -> ()
                {{(stated == "T is Owned" ? string.Empty : stated.Replace("; T is Owned", string.Empty, StringComparison.Ordinal))}}
                var h = page
                do
                    let t: D.(Maker<T>).E{y} = d.make(y@follow@ref)
                    var c = Cursor<D.(Maker<T>).E{y}>.init(page)
                    {{call.Replace("; ", "\n        ")}}
                    h = c.label
                {{first}}
                {{second}}
            public func main() => ()

            """;
    }

    // SPEC 15.6.4 (PLAN G4259): a callee that states what the item of a list is may put one where that Type is, for it may call a function whose specialization knows the list. The caller is told of it as
    // it is of a callee that writes the item itself, whatever stands for the Type in the signature; by one that states nothing of the item, none comes there. On dev fd02acf8b a function of the first two rows left no record.
    [Theory]
    [InlineData("ref/i32", "ref{page}/i32", "L.(Listing).Item is ref{page}/i32", true)]
    [InlineData("ref/i32", "L.(Listing).Item", "L.(Listing).Item is ref{page}/i32", true)]
    [InlineData("T", "T", "L.(Listing).Item is T", true)]
    [InlineData("ref/i32", "ref{page}/i32", "", false)]
    public void WhatACalleeStatesOfAnItemPlacesItThere(string page, string result, string stated, bool keeps)
    {
        foreach (var call in new[] { "given", "q.given" })
        {
            Assert.Equal(keeps ? "ComparisonLoanConflict_Kd y@follow = 5" : string.Empty, Records(Text(call, "y@follow = 5", "use(h)")));
            Assert.Equal(string.Empty, Records(Text(call, "use(h)", "y@follow = 5")));
        }

        string Text(string call, string first, string second) => $$"""
            contract Listing
                associate Item
            contract Maker
                associate E{origin i} is Listing
                func make(self: ref/Self, x: ref/i32) -> Self.E{x}
            func given<L is Listing, T is Copy>(list: ref/L, page: {{page}}) -> {{result}}
                {{stated}}
                return page
            contract Giver
                func given<L is Listing, T is Copy>(self: ref/Self, list: ref/L, page: {{page}}) -> {{result}}
                    {{stated}}
            func use(h: ref/i32) -> () => ()
            func job<D is Maker, Q is Giver> {origin w} (d: ref/D, q: ref/Q, page: ref{w}/i32, y: uniq{w}/i32) -> ()
                D.(Maker).E{w}.(Listing).Item is ref{w}/i32
                var h = page
                do
                    let t: D.(Maker).E{w} = d.make(y@follow@ref)
                    h = {{call}}<D.(Maker).E{w}, ref{w}/i32>(t@ref, page)
                {{first}}
                {{second}}
            public func main() => ()

            """;
    }

    // SPEC 15.6.4 (PLAN G4178): an Origin argument of a list comes to its items where the family's Type names it, and where the body states the item of one list alone. `fill` may hand its list to a body that
    // no one sees, which may store there what the argument lends. Where `Texts<V>` for a whole family says that no item names the argument, the program is valid, and refused since Q-1982: the list's Origin and
    // the page's are given together in `D.(Maker<ref{w}/i32>).E{w}`, of which `L is Texts<V>` is proven (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("Texts<V>", "", "h = best(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Texts<V>", "", "fill(t@uniq, hs@uniq)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Texts<ref{i}/i32>", "", "h = best(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Texts<ref{i}/i32>", "", "fill(t@uniq, hs@uniq)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Listing", "D.(Maker<ref{w}/i32>).E{w} is Texts<ref{w}/i32>", "h = best(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Listing", "D.(Maker<ref{w}/i32>).E{w} is Texts<ref{w}/i32>", "fill(t@uniq, hs@uniq)", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AnArgumentThatNoItemOfAFamilyNamesBringsNothing(string family, string stated, string call, string records)
        => Assert.Equal(records, Records($$"""
            contract Listing
                associate Item
            contract Texts<V>: Listing
                Self.Item is V
            contract Maker<V>
                associate E{origin i} is {{family}}
                func make(self: ref/Self, x: ref/i32) -> Self.E{x}
            func best<L is Texts<V>, V>(list: ref/L, page: V) -> V
                return page@move
            func fill<L is Texts<V>, V>(list: uniq/L, into: uniq/Array<V>) -> ()
                ()
            func use<X>(x: X) -> () => ()
            func job<D is Maker<ref{w}/i32>> {origin w} (d: ref/D, page: ref{w}/i32, y: uniq{w}/i32) -> ()
                {{stated}}
                var h = page
                var hs: Array<ref{w}/i32> = []
                do
                    var t: D.(Maker<ref{w}/i32>).E{w} = d.make(y@follow@ref)
                    {{call}}
                y@follow = 5
                use(h)
                use(hs@move)
            public func main() => ()

            """));

    // The same where the list comes from a list of another family: its items name the first one's argument, `i`, and none names `j`. The first row, with `y` at `j`, is valid, and refused since Q-1982: the two
    // arguments are given together in the list's Type, `D.(Maker).E{i}.(Inner<ref{i}/i32>).F{j}`, of which `L is Texts<V>` is proven (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("(d: ref/D, page: ref/i32, y: uniq/i32)", "page", "y@follow@ref", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData(" {origin w} (d: ref/D, page: ref{w}/i32, y: uniq{w}/i32)", "y@follow@ref", "page", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AnItemNamesTheFamilyThatItsListComesFrom(string inputs, string first, string second, string records)
        => Assert.Equal(records, Records($$"""
            contract Listing
                associate Item
            contract Texts<V>: Listing
                Self.Item is V
            contract Inner<V>
                associate F{origin j} is Texts<V>
                func open(self: ref/Self, n: ref/i32) -> Self.F{n}
            contract Maker
                associate E{origin i} is Inner<ref{i}/i32>
                func make(self: ref/Self, x: ref/i32) -> Self.E{x}
            func best<L is Texts<V>, V>(list: ref/L, page: V) -> V
                return page@move
            func use<X>(x: X) -> () => ()
            func job<D is Maker>{{inputs}} -> ()
                var h = page
                do
                    let s = d.make({{first}})
                    let t = s.open({{second}})
                    h = best(t@ref, page)
                y@follow = 5
                use(h)
            public func main() => ()

            """));

    // The same paragraph, what a caller keeps: a title that a helper chose by a number, which changes, or before a page is added; an answer about a list of (fixed kind, text); the label of a cursor over a list
    // that is stated Owned, and over a known one, whose items are numbers.
    [Theory]
    [InlineData("", "h = titleOr(c@follow@ref, y@follow@ref, page)", "y@follow = 5")]
    [InlineData("", "h = titleOr(c@follow@ref, page, page)", "c@follow.add(page)")]
    [InlineData("C.(Catalogue<ref{w}/i32>).E{w}.(Listing).Item is (ref{static}/i32, ref{w}/i32)", "let t: C.(Catalogue<ref{w}/i32>).E{w} = c@follow.make(y@follow@ref); n = width(t@ref, page)", "y@follow = 5")]
    [InlineData("C.(Catalogue<ref{w}/i32>).E{w} is Owned", "let t: C.(Catalogue<ref{w}/i32>).E{w} = c@follow.make(y@follow@ref); h = start(t@ref, page).label", "y@follow = 5")]
    [InlineData("", "let t = Widths.init(y@follow@ref); h = start(t@ref, page).label", "y@follow = 5")]
    public void WhatNoItemHoldsIsKept(string stated, string keeps, string then)
        => Assert.Equal(string.Empty, Records($$"""
            contract Listing
                associate Item
            contract Titles<V>: Listing
                Self.Item is V
            contract Catalogue<V>
                associate View{origin i} is Titles<V>
                associate E{origin i} is Listing
                func view(self: ref/Self, mark: ref/i32) -> Self.View{mark}
                func make(self: ref/Self, x: ref/i32) -> Self.E{x}
                func add(self: uniq/Self, page: V) -> ()
            struct Widths {origin b}
                Self is Listing
                associate Listing.Item is i32
                public let text: ref{b}/i32
                public init(text: ref{b}/i32) => self.text = text
            struct Cursor<L is Listing> {origin at}
                public var label: ref{at}/i32
                public var current: Option<ref{at}/L.(Listing).Item>
                public init(label: ref{at}/i32)
                    self.label = label
                    self.current = .None
            func start<L is Listing>(list: ref/L, page: ref/i32) -> Cursor<L>{page}
                return Cursor<L>.init(page)
            func titleOr<C is Catalogue<ref{page}/i32>>(c: ref/C, mark: ref/i32, page: ref/i32) -> ref{page}/i32
                return page
            func width<L is Listing>(list: ref/L, page: ref/i32) -> bool
                L.(Listing).Item is (ref{static}/i32, ref{page}/i32)
                return page@follow == 1
            func use<X>(x: X) -> () => ()
            func job<C is Catalogue<ref{w}/i32>> {origin w} (c: uniq/C, page: ref{w}/i32, y: uniq{w}/i32) -> ()
                {{stated}}
                var h = page
                var n = false
                do
                    {{keeps.Replace("; ", "\n        ")}}
                {{then}}
                use(h)
                use(n)
            public func main() => ()

            """));

    // SPEC 8.2.3, 15.6.4 (PLAN G4178): an item whose subject an identity makes a declared Type is what that Type states, and no body knows it better: Kv's is its first Type argument. The
    // first row, whose item is `Q`, is valid, and refused since Q-1982: `m` and what `Q` holds are given together in the premise `Z is Kv<Q, X.(Give<ref{m}/Array<i32>>).H>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("Q, @H", "ComparisonLoanConflict_Kd m@follow = []")]
    [InlineData("@H, Q", "ComparisonLoanConflict_Kd m@follow = []")]
    public void AnItemWhoseSubjectIsAKnownTypeIsWhatThatStates(string arguments, string records)
    {
        string Kv(string self) => $"Kv<{arguments.Replace("@H", $"{self}.H", StringComparison.Ordinal)}>";
        Assert.Equal(records, Records($$"""
            contract Src
                associate Item
            struct Kv<A, B>
                Self is Src
                associate Src.Item is A
                public init() => ()
            contract Give<E>
                associate H
                func mk<S is Z.(Src).Item, Q, Z is {{Kv("Self")}}>(self: ref/Self, e: E) -> S
            func see<V>(v: V) -> () => ()
            func mid<X is Give<ref{m}/Array<i32>>, S is Z.(Src).Item, Q, Z is {{Kv("X.(Give<ref{m}/Array<i32>>)")}}>(x: X, m: uniq/Array<i32>) -> ()
                let e: ref{m}/Array<i32> = m@follow@ref
                let r = x.mk<S, Q, Z>(e)
                m@follow = []
                see(r@move)
            public func main() => ()

            """));
    }

    // A requirement is asked for a key of a bag that the caller knows: the item is no projection there, but the key's Type. An implementation may give back one of the bag's all the same (PLAN G4341), and the
    // caller is told of it, as with the result written as the item: what the bag holds and `K` are given together in One's `Self is Bag<W>`. The first row is valid, and refused since Q-1982 (SPEC 15.6.4;
    // DECISIONS Q175; a known price).
    [Theory]
    [InlineData("Option<K>", "ComparisonLoanConflict_Kd m@follow = 5")]
    [InlineData("Option<S.(Bag<K>).All.(Items<K>).Item>", "ComparisonLoanConflict_Kd m@follow = 5")]
    public void AKeyThatAKnownBagGivesBackIsTheCallers(string result, string records)
        => Assert.Equal(records, Records($$"""
            contract Items<X>
                associate Item
                Self.Item is X
            struct Run<W>
                Self is Items<W>
                associate Item is W
            contract Bag<X>
                associate All is Items<X>
                func has(self: ref/Self, x: ref/Self.All.Item) -> bool
            struct One<W is Copy>
                Self is Bag<W>
                associate All is Run<W>
                public var v: W
                public init(v: W) => self.v = v
                public func has(self: ref/Self, x: ref/W) -> bool => true
            contract Ask<K>
                func count<S is Bag<K>>(self: ref/Self, s: ref/S, key: K, old: Option<K>) -> {{result}}
            func mid<Q is Ask<ref{a}/i32>> {origin a} (q: Q, m: uniq{a}/i32, k: ref{a}/i32) -> ()
                let s = One<ref{a}/i32>.init(m@follow@ref)
                let r = q.count<One<ref{a}/i32>>(s@ref, k, .None)
                m@follow = 5
                let n = r@move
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
                associate Guard{origin a} is Ev
                func lock(self: uniq/Self) -> Self.Guard{self}
            func see<T>(x: T) => ()
            func trade<T>(x: uniq/T, y: uniq/T) => ()
            func f<C is {{contract}}>(c: C)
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
            func give<F is Callable<(ref/T) -> ref/i32>, T>(t: ref/T, f: ref/F) -> ref{t}/i32
                return f(t)
            func f<C is UniqIterable>(c: C) -> i32
                var d = c@move
                see(d.iterateUniq())
                var x = 1
                let y = 2
                var p = y@ref
                let k: ref{p}/i32 = x@ref
                let g = func [k] (a: ref/ref{p}/i32) -> ref/i32 => k
                let r = give(p@ref, g@ref)
                {{end}}
            public func main() => ()

            """));

    // SPEC 15.6: a relation holds from its operation on. k was made before the call that gave the reference; what the store puts in a stands in a from then on.
    [Theory]
    [InlineData("", "let u = id(a@uniq)\n    u@follow = k@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("", "let t = (id(a@uniq), 1)\n    t.0@follow = k@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData(" is Copy", "let u = id(a@uniq)\n    u@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData(" is Copy", "let t = (id(a@uniq), 1)\n    t.0@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData(" is Copy", "let u = id(b@uniq)\n    u@follow = k", "")]
    [InlineData(" is Copy", "let u = id(a@uniq)\n    if c\n        u@follow = k\n        return", "")]
    [InlineData("", "let u = id(a@uniq)\n    if c\n        u@follow = k@move\n        see(a@ref)\n        return\n    do\n        let gone = k@move\n    u@follow = b@move", "")]
    [InlineData("", "let u = id(a@uniq)\n    if c\n        u@follow = b@move\n        see(a@ref)\n        return\n    u@follow = k@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AStoreGoesToAllThatItsStorageLeadsToByThen(string premise, string store, string records)
        => Assert.Equal(records, Records($$"""
            func id<T>(x: uniq/T) -> uniq{x}/T => x
            func g<V{{premise}}> {origin w} (h: (uniq{w}/i32) -> V, y: uniq{w}/i32, o: V, q: V, see: (ref/V) -> (), c: bool) -> ()
                var a = o@move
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
            func id<T>(x: uniq/T) -> uniq{x}/T => x
            func g(y: uniq/i32, c: bool) -> i32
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
            func id<T>(x: uniq/T) -> uniq{x}/T => x
            func halves<T>(x: uniq/(T, T)) -> (uniq{x}/T, uniq{x}/T) => (x@follow.0@uniq, x@follow.1@uniq)
            func g(y: uniq/i32, c: bool) -> i32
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
            func each<X, F is Callable<uniq, (X) -> ()>>(x: X, f: uniq/F)
                f(x@move)
            func use<T> {origin w, origin y} (b: uniq{w}/Array<i32>, h: uniq{y}/T, lend: (uniq{y}/T) -> uniq{y}/ref{w}/i32, e: ref{w}/i32)
                w outlives y
                var o: Option<uniq{y}/ref{w}/i32> = .None
                let s = o@uniq
                var c = func [s@move, lend@move] (x: uniq{y}/T) => s@follow = .Some(lend(x))
                each(h, c@uniq)
                see(1@ref)
                match o@move
                    .Some(let p) => p@follow = {{value}}
                    .None => ()
                b@follow = []
            public func main() => ()

            """));

    // SPEC 15.6.4 (PLAN G3332): a hidden part that names an Origin which the signature chooses (`Self.View{a}`, `F.Pl{e}`) stands above the chosen Origin at some
    // choice. Where the contract relates none like it to its result, nothing comes there: a view by a key keeps nothing of the key, nor has one that nobody made.
    // Where it does, the result has all that the callable was given. The last row hands `vw` over where its contract is known.
    [Theory]
    [InlineData("contract Store<K>\n    associate View{origin a}\n    func find(self: ref/Self, key: ref/K) -> Option<Self.View{self}>\nfunc has<S is Store<K>, K, U>(s: ref/S, key: ref/K, other: U) -> U\n    match s.find(key)\n        .Some(let v) => return other@move\n        .None => return other@move\nfunc run<S is Store<ref{y}/i32>>(s: ref/S, y: uniq/Array<i32>) -> i32\n    let z = 2\n    let k: ref{y}/i32 = y@follow[0]@ref\n    let r = has(s, k@ref, z@ref)\n    y@follow = []\n    return r@follow\n", "")]
    [InlineData("contract Gp\n    associate Pl{origin a}\n    func give(self: ref/Self) -> Self.Pl{self}\ncontract Vw<F is Gp, U>\n    func vw {origin e} (self: ref/Self, i: ref{e}/i32, p: ref/F.Pl{e}, u: U) -> ref{p}/i32\nfunc app<C is Vw<F, U>, F is Gp, U>(c: ref/C, g: ref/F, t: ref/i32, u: U) -> ref{t}/i32\n    return t\nfunc run<C is Vw<F, ref{y}/i32>, F is Gp>(c: ref/C, g: ref/F, y: uniq/Array<i32>) -> i32\n    let z = 2\n    let k: ref{y}/i32 = y@follow[0]@ref\n    let r = app(c, g, z@ref, k)\n    y@follow = []\n    return r@follow\n", "")]
    [InlineData("contract Gp\n    associate Pl{origin a}\n    func give(self: ref/Self) -> Self.Pl{self}\ncontract Vw<F is Gp, U>\n    func vw {origin e} (self: ref/Self, i: ref{e}/i32, p: ref/F.Pl{e}, u: U) -> ref{p}/i32\nfunc app<C is Vw<F, U>, F is Gp, U> {origin q, origin e} (c: ref{q}/C, f: ref/F, i: ref{e}/i32, p: ref{q}/F.Pl{e}, u: U) -> ref{q}/i32\n    return c.vw(i, p, u@move)\nfunc run<C is Vw<F, ref{y}/i32>, F is Gp> {origin q, origin e} (c: ref{q}/C, f: ref/F, i: ref{e}/i32, p: ref{q}/F.Pl{e}, y: uniq/Array<i32>) -> i32\n    let k: ref{y}/i32 = y@follow[0]@ref\n    let r = app(c, f, i, p, k)\n    y@follow = []\n    return r@follow\n", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("contract Gp\n    associate Pl{origin a}\n    func give(self: ref/Self) -> Self.Pl{self}\ncontract Vw<F is Gp, T>\n    func vw {origin e} (self: ref/Self, i: ref{e}/i32, p: ref/F.Pl{e}, t: ref/T) -> ref{p}/i32\n        t outlives p\nstruct Cc<F is Gp> {origin b}\n    Self is Vw<F, ref{b}/i32>\n    let l: ref{b}/i32\n    public init(l: ref{b}/i32) => self.l = l\n    public func vw {origin e} (self: ref/Self, i: ref{e}/i32, p: ref/F.Pl{e}, t: ref/ref{b}/i32) -> ref{p}/i32\n        t outlives p\n        return t@follow\nfunc app<C is Vw<F, T>, F is Gp, T, W>(c: ref/C, f: ref/F, t: ref/T, w: W) -> W\n    return w@move\nfunc run<F is Gp> {origin v} (c: ref/Cc<F>{v}, f: ref/F, y: uniq{v}/Array<i32>) -> i32\n    let z = 2\n    let k: ref{v}/i32 = y@follow[0]@ref\n    let r = app(c, f, k@ref, z@ref)\n    y@follow = []\n    return r@follow\n", "")]
    public void AHiddenPartThatTheSignatureChoosesLetsItsGroupTake(string program, string records)
        => Assert.Equal(records, Records(program + "public func main() => ()\n"));

    // The same where the callable gives its result or may write at such a part or below one, beside each program the same one that reads what nothing came to. In the last one a part that names two chosen
    // Origins may be each. The two whose `app` gives `.None` for each part and returns `h` are valid, and refused since Q-1982: `y` and what `F` holds are given together in the premise
    // `C is Vw<F, ref{y}/i32>`, and a part of `F` that is borrowed at `q` stands above it (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func vw {origin e, origin d} (self: ref/Self, i: ref{e}/i32, p: Option<ref{d}/F.Pl{e}>, u: U) -> ref{d}/i32", " {origin e, origin q} (c: ref/C, f: ref/F, i: ref{e}/i32, p: Option<ref{q}/F.Pl{e}>, u: U)", "ref{q}/i32", "return c.vw(i, p, u@move)", "let r = app(c, f, i, p, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw {origin e, origin d} (self: ref/Self, i: ref{e}/i32, p: Option<ref{d}/F.Pl{e}>, u: U) -> ref{d}/i32", " {origin e, origin q} (c: ref/C, f: ref/F, i: ref{e}/i32, p: Option<ref{q}/F.Pl{e}>, u: U)", "ref{q}/i32", "return c.vw(i, p, u@move)", "let r = app(c, f, i, p, k)", "h@follow", "")]
    [InlineData("func vw {origin e, origin d} (self: ref/Self, i: ref{e}/i32, p: Option<ref{d}/F.Pl{e}>, u: U) -> ref{d}/i32", " {origin q} (c: ref/C, f: ref{q}/F, i: ref{q}/i32, u: U)", "ref{q}/i32", "return c.vw(i, .None, u@move)", "let r = app(c, f, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32, h: ref/i32, u: U) -> (Option<ref{h}/F.Pl{i}>, ref{h}/i32)", "(c: ref/C, f: ref/F, i: ref/i32, h: ref/i32, u: U)", "(Option<ref{h}/F.Pl{i}>, ref{h}/i32)", "return c.vw(i, h, u@move)", "let r = app(c, f, i, h, k).1", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw {origin e, origin d} (self: ref/Self, i: ref{e}/i32, p: Option<ref{d}/F.Pl{e}>, u: U, o: uniq/ref{d}/i32) -> ()", " {origin e, origin q} (c: ref/C, f: ref/F, i: ref{e}/i32, p: Option<ref{q}/F.Pl{e}>, u: U, o: uniq/ref{q}/i32)", "()", "c.vw(i, p, u@move, o)", "var r = h\n    app(c, f, i, p, k, r@uniq)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32, u: U) -> Option<F.Pl{i}>", "(c: ref/C, f: ref/F, i: ref/i32, u: U)", "Option<F.Pl{i}>", "return c.vw(i, u@move)", "let r = app(c, f, i, k)", "f.num(i, r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref/i32, u: U) -> Option<F.Pl{i}>", "(c: ref/C, f: ref/F, i: ref/i32, u: U)", "Option<F.Pl{i}>", "return c.vw(i, u@move)", "let n = f.num(i, app(c, f, i, k))", "n", "")]
    [InlineData("func vw {origin e} (self: ref/Self, i: ref{e}/i32, o: uniq/Option<F.Pl{e}>, u: U) -> ()", " {origin e} (c: ref/C, f: ref/F, i: ref{e}/i32, o: uniq/Option<F.Pl{e}>, u: U)", "()", "c.vw(i, o, u@move)", "var r: Option<F.Pl{e}> = .None\n    app(c, f, i, r@uniq, k)", "f.num(i, r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw {origin e} (self: ref/Self, i: ref{e}/i32, o: uniq/Option<F.Pl{e}>, u: U) -> ()", " {origin e} (c: ref/C, f: ref/F, i: ref{e}/i32, o: uniq/Option<F.Pl{e}>, u: U)", "()", "c.vw(i, o, u@move)", "var r: Option<F.Pl{e}> = .None\n    app(c, f, i, r@uniq, k)\n    let n = f.num(i, r@move)", "n", "")]
    [InlineData("func vw {origin e, origin d} (self: ref/Self, i: ref{e}/i32, p: Option<ref{d}/F.Pl{e}>, m: Option<ref{d}/F.Ql{e}>, u: U) -> ref{d}/i32", " {origin e, origin q} (c: ref/C, f: ref/F, i: ref{e}/i32, p: Option<ref{q}/F.Pl{e}>, h: ref{q}/i32, u: U)", "ref{q}/i32", "_ = c.vw(i, .None, .None, u@move)\n    return h", "let r = app(c, f, i, p, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw {origin e, origin d} (self: ref/Self, i: ref{e}/i32, p: Option<ref{d}/F.Pr{e, e}>, u: U) -> ref{d}/i32", " {origin e, origin q} (c: ref/C, f: ref/F, i: ref{e}/i32, p: Option<ref{q}/F.Pr{e, q}>, h: ref{q}/i32, u: U)", "ref{q}/i32", "_ = c.vw(i, .None, u@move)\n    return h", "let r = app(c, f, i, .None, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw {origin e, origin d} (self: ref/Self, i: ref{e}/i32, p: Option<ref{d}/F.Pr{e, e}>, u: U) -> ref{d}/i32", " {origin e, origin q} (c: ref/C, f: ref/F, i: ref{e}/i32, p: Option<ref{q}/F.Pr{e, e}>, h: ref{q}/i32, u: U)", "ref{q}/i32", "return c.vw(i, p, u@move)", "let r = app(c, f, i, .None, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw {origin e, origin g, origin d} (self: ref/Self, i: ref{e}/i32, j: ref{g}/i32, p: Option<ref{d}/F.Pr{e, g}>, u: U) -> ref{d}/i32", " {origin e, origin q} (c: ref/C, f: ref/F, i: ref{e}/i32, p: Option<ref{q}/F.Pr{e, q}>, h: ref{q}/i32, u: U)", "ref{q}/i32", "return c.vw(i, h, p, u@move)", "let r = app(c, f, i, .None, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    public void AHiddenPartAtSomeChoiceLeadsToEachOneLikeIt(string requirement, string parameters, string result, string body, string call, string use, string records)
        => Assert.Equal(records, Records($$"""
            contract Gp
                associate Pl{origin a}
                associate Ql{origin a}
                associate Pr{origin a, origin c}
                func num {origin a} (self: ref/Self, j: ref{a}/i32, x: Option<Self.Pl{a}>) -> i32
            contract Vw<F is Gp, U>
                {{requirement}}
            func app<C is Vw<F, U>, F is Gp, U>{{parameters}} -> {{result}}
                {{body}}
            func run<C is Vw<F, ref{y}/i32>, F is Gp> {origin q, origin e} (c: ref/C, f: ref{q}/F, i: ref{e}/i32, p: Option<ref{q}/F.Pl{e}>, h: ref{q}/i32, y: uniq/Array<i32>) -> i32
                let k: ref{y}/i32 = y@follow[0]@ref
                {{call}}
                y@follow = []
                return {{use}}
            public func main() => ()

            """));

    // SPEC 15.6, 15.6.4: a part that a Type stores at a meet takes only where a slot of the meet does: Two's stand past `ref` alone, whatever stands beside it. Out
    // stores Two at two meets, so those of Out's own slots are what the meet inside Two has for slots.
    [Theory]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc app<T is Copy, V, U> {origin z} (t: T, v: uniq{z}/V, u: U, f: ((T, uniq{z}/V), U) -> ()) -> T\n    let r = t\n    f((t, v), u@move)\n    return r\nfunc putt {origin qA, origin qB} (o: (ref/Two{a: qA, b: qB}, uniq/ref/i32), u: ref{qA and qB}/i32) => ()\nfunc g(two: ref/Two, y: uniq/Array<i32>) -> i32\n    y outlives (two.a and two.b)\n    var h = two@follow.p\n    let k: ref{two.a and two.b}/i32 = y@follow[0]@ref\n    let r = app(two, h@uniq, k, putt)\n    y@follow = []\n    return r@follow.p@follow\npublic func main() => ()\n", "")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nstruct Out {origin a, origin b, origin c, origin d}\n    public var t: Two{a: a and b, b: c and d}\n    public init(t: Two{a: a and b, b: c and d})\n        self.t = t@move\nfunc put {origin qA, origin qB, origin qC, origin qD} (o: uniq/Out{a: qA, b: qB, c: qC, d: qD}, v: ref{qA and qB and qC and qD}/i32) => o@follow.t.r = v\nfunc on<T, E>(x: uniq/T, y: E, set: (uniq/T, E) -> ()) => set(x, y@move)\npublic func main()\n    var x: Array<i32> = [41, 42, 43]\n    let y = 2\n    let z = 3\n    var s = Out.init(Two.init(y@ref, z@ref))\n    on(s@uniq, x[0]@ref, put)\n    x = []\n    let r = s.t.r@follow\n", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nstruct Out {origin a, origin b, origin c, origin d}\n    public var t: Two{a: a and b, b: c and d}\n    public init(t: Two{a: a and b, b: c and d})\n        self.t = t@move\nfunc app<T is Copy, V, U> {origin z} (t: T, v: uniq{z}/V, u: U, f: ((T, uniq{z}/V), U) -> ()) -> T\n    let r = t\n    f((t, v), u@move)\n    return r\nfunc putt {origin qA, origin qB, origin qC, origin qD} (o: (ref/Out{a: qA, b: qB, c: qC, d: qD}, uniq/ref/i32), u: ref{qA and qB and qC and qD}/i32) => ()\nfunc g(two: ref/Out, y: uniq/Array<i32>) -> i32\n    y outlives (two.a and two.b and two.c and two.d)\n    var h = two@follow.t.p\n    let k: ref{two.a and two.b and two.c and two.d}/i32 = y@follow[0]@ref\n    let r = app(two, h@uniq, k, putt)\n    y@follow = []\n    return r@follow.t.p@follow\npublic func main() => ()\n", "")]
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
                func pm(self: ref/Self, p: ref/i32, t: ref/T, u: ref/U, k: K) -> ref{p}/i32
                    u outlives p
                    t outlives p
            func at<T, U, K, C is Pm<T, U, K>>(c: ref/C, p: ref/i32, t: ref/T, u: ref/U, k: K) -> ref{p}/i32
                u outlives p
                t outlives p
                return c.pm(p, t, u, k@move)
            func g<C is Pm<ref{s}/i32, ref{t}/i32, ref{s and t}/i32>> {origin v, origin s, origin t} (c: ref/C, p: ref{v}/i32, a: ref{v}/ref{s}/i32, b: ref{v}/ref{t}/i32, y: uniq/Array<i32>) -> i32
                y outlives (s and t)
                let k: ref{s and t}/i32 = y@follow[0]@ref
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
                func later(self: ref/Self, a: ref/i32, b: ref/i32) -> ref{b}/i32
                    a outlives b
            func pick<C is Later>(c: ref/C, k: ref/i32, x: ref/i32) -> ref{x}/i32
                return c.later(x, x)
            func g<C is Later>(c: ref/C, y: uniq/Array<i32>, x: ref/i32) -> i32
                let k = y@follow[0]@ref
                let r = pick(c, k, x)
                y@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6.4, 15.2.3 (PLAN G3403): `vw` leaves `k` at an Origin below a row of F. `p` shows that the row outlives `q`; `s` shows it of the heads of the row alone, also where its declaration stores them
    // in a second struct. The two rows without `p` are valid, and refused since Q-1982: `y` and what `F` holds are given together in the premise `C is Vw<F, ref{y}/i32>`, and a head has what `F` holds,
    // the root of its projection (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("Heads", "", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("Deep", "", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("Heads", "p: Option<ref{q}/F.Row>, ", "ComparisonLoanConflict_Kd y@follow = []")]
    public void WhatAPartOutlivesTheWholeDoesNot(string type, string whole, string records)
        => Assert.Equal(records, Records($$"""
            contract Cells
                associate Head
            contract Lay
                associate Row is Cells
            struct Heads<V is Cells> {origin d}
                public let at: Option<ref{d}/V.Head>
                public init(at: Option<ref{d}/V.Head>) => self.at = at
            struct Deep<V is Cells> {origin d}
                public let at: Heads<V>{d}
                public init(at: Heads<V>{d}) => self.at = at@move
            contract Vw<F is Lay, U>
                func vw {origin d} (self: ref/Self, s: Option<ref{d}/F.Row>, u: U) -> ref{d}/i32
            func app<C is Vw<F, U>, F is Lay, U> {origin q} (c: ref/C, f: ref/F, s: Option<{{type}}<F.Row>{q}>, {{whole}}h: ref{q}/i32, u: U) -> ref{q}/i32
                let n = c.vw(.None, u@move)
                return h
            func run<C is Vw<F, ref{y}/i32>, F is Lay> {origin q} (c: ref/C, f: ref/F, s: Option<{{type}}<F.Row>{q}>, {{whole}}h: ref{q}/i32, y: uniq/Array<i32>) -> i32
                let k: ref{y}/i32 = y@follow[0]@ref
                let r = app(c, f, s@move, {{(whole.Length > 0 ? "p, " : string.Empty)}}h, k)
                y@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6.4, 7.7.4 (DECISIONS Q130; PLAN G4099): a callable that the call gives, whose own contract is known, leaves nothing where one of the same signature that no one sees could leave
    // nothing: a Function value among its inputs, or in its result, keeps nothing and only hands on, and nothing stays past a shared layer. What its result names, what it may write and what a
    // closure keeps in its captures come out as before. A `title` that states that the note of a shelf with keys at `a` is a `ref{b}/i32` may give a key back
    // (DECISIONS Q174, Q175), one that does not state it gives none. The row whose `g` gives back `b` and never asks the table `k` is valid, and refused since Q-1982: what the table holds and `T` are given
    // together in Tab's `Self is C0<ref{c}/i32>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func app<T, S, F is Callable<((T) -> (), S) -> ()>>(t: T, s: S, f: F, k: (T) -> ()) -> T\n    f(k@move, s@move)\n    return t@move\nfunc nf {origin c} (k: (ref{c}/i32) -> (), y: ref{c}/i32) -> () => k(y)\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(a@ref, b@ref, nf, show)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func timed<T, S, F is Callable<((T) -> (), S) -> ()>>(t: T, s: S, work: F, done: (T) -> ()) -> T\n    work(done@move, s@move)\n    return t@move\nfunc count {origin c} (done: (ref{c}/i32) -> (), list: ref{c}/Array<i32>) -> () => done(list@follow[0]@ref)\nfunc note(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let name = 1\n    var list: Array<i32> = [2, 3]\n    let r = timed(name@ref, list@ref, count, note)", "list = [4]", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func timed<T, S, F is Callable<((T) -> T, S) -> T>>(t: T, s: S, work: F, done: (T) -> T) -> T\n    return work(done@move, s@move)\nfunc count {origin c} (done: (ref{c}/i32) -> ref{c}/i32, list: ref{c}/Array<i32>) -> ref{c}/i32 => done(list@follow[0]@ref)\nfunc line(x: ref/i32) -> ref{x}/i32\n    Console.writeLine(\"\\(x@follow)\")\n    return x\npublic func main()\n    let name = 1\n    var list: Array<i32> = [2, 3]\n    let r = timed(name@ref, list@ref, count, line)", "list = [4]", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, S, F is Callable<ref, ((T) -> (), S) -> ()>>(t: T, k: (T) -> (), s: S, f: ref/F) -> T\n    f(k@move, s@move)\n    return t@move\nfunc nf {origin c} (k: (ref{c}/i32) -> (), y: ref{c}/i32) -> () => k(y)\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    let h = nf\n    let r = app(a@ref, show, b@ref, h@ref)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData(LocalOriginClauseTest.InkType + "func app<T, S, F is Callable<(uniq/((T) -> ()), S) -> ()>>(t: T, k: uniq/((T) -> ()), s: S, f: F) -> T\n    f(k, s@move)\n    return t@move\nfunc nf {origin c} (k: uniq/((ref{c}/i32) -> ()), y: ref{c}/i32) -> ()\n    k@follow(y)\n    k@follow = func (x: ref{c}/i32) -> () => ()\nfunc see(x: ref/i32) -> () => ()\npublic func main()\n    let a = 1\n    var b = 2\n    var zSlot: Option<Ink{origin z}> = .None\n    var k: (ref{z}/i32) -> () = see\n    let r = app(a@ref, k@uniq, b@ref, nf)\n", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func app<T, S, F is Callable<(uniq/T, S) -> ()>>(t: T, k: uniq/T, s: S, f: F) -> T\n    f(k, s@move)\n    return t@move\nfunc step {origin c} (k: uniq/ref{c}/i32, y: ref{c}/i32) -> ()\n    k@follow = y\nfunc see(x: ref/i32) -> () => ()\npublic func main()\n    let a = 1\n    var b = 2\n    var k: ref{origin z}/i32 = a@ref\n    let r = app(a@ref, k@uniq, b@ref, step)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, S, F is Callable<(S) -> (() -> T)>>(t: T, s: S, u: S, f: F) -> T\n    let g = f(s@move)\n    return g()\ngroup G\n    public let one: i32 = 1\nfunc make(y: ref/i32) -> (() -> ref{y}/i32) => func () -> ref{static}/i32 => G.one@ref\npublic func main()\n    let a = 1\n    let c = 7\n    var b = 2\n    let r = app(a@ref, c@ref, b@ref, make)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func app<T, S, F is Callable<(S) -> ((S) -> T)>>(t: T, s: S, u: S, f: F) -> T\n    let g = f(s@move)\n    return g(u@move)\ngroup G\n    public let one: i32 = 1\nfunc make(y: ref/i32) -> ((ref{y}/i32) -> ref{y}/i32) => func (x: ref{y}/i32) -> ref{y}/i32 => x\npublic func main()\n    let a = 1\n    let c = 7\n    var b = 2\n    let r = app(a@ref, c@ref, b@ref, make)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<V, S, F is Callable<(S) -> ((uniq/V) -> ())>>(v: uniq/V, s: S, f: F) -> ()\n    f(s@move)(v)\nfunc mk(y: ref/i32) -> ((uniq/ref{y}/i32) -> ()) => func (o: uniq/ref{y}/i32) -> () => ()\npublic func main()\n    let a = 1\n    var b = 2\n    var r = a@ref\n    app(r@uniq, b@ref, mk)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func app<V, S, F is Callable<(S) -> ((S, uniq/V) -> ())>>(v: uniq/V, s: S, t: S, f: F) -> ()\n    let g = f(s@move)\n    g(t@move, v)\nfunc mk(y: ref/i32) -> ((ref{y}/i32, uniq/ref{y}/i32) -> ()) => func (x: ref{y}/i32, o: uniq/ref{y}/i32) -> () => o@follow = x\npublic func main()\n    let a = 1\n    var b = 2\n    var r = a@ref\n    app(r@uniq, a@ref, b@ref, mk)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, S, F is Callable<uniq, ((T) -> (), S) -> ()>>(t: T, s: S, f: uniq/F, k: (T) -> ()) -> T\n    f(k@move, s@move)\n    return t@move\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    var r: ref{origin z}/i32 = a@ref\n    var note = func [r@uniq] (k: (ref{z}/i32) -> (), x: ref{z}/i32) -> () => r@follow = x\n    let t = app(a@ref, b@ref, note@uniq, show)", "b = 3", "Console.writeLine(\"\\(t@follow)\")", false)]
    [InlineData("func app<T, S, F is Callable<uniq, ((T) -> (), S) -> ()>>(t: T, s: S, f: uniq/F, k: (T) -> ()) -> T\n    f(k@move, s@move)\n    return t@move\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    var r: ref{origin z}/i32 = a@ref\n    var note = func [r@uniq] (k: (ref{z}/i32) -> (), x: ref{z}/i32) -> () => r@follow = x\n    let t = app(a@ref, b@ref, note@uniq, show)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<V, S, F is Callable<uniq, ((S, uniq/V) -> (), S) -> ()>>(s: S, f: uniq/F, k: (S, uniq/V) -> ()) -> ()\n    f(k@move, s@move)\nfunc put {origin e} (x: ref{e}/i32, o: uniq/ref{e}/i32) -> () => o@follow = x\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    var r: ref{origin z}/i32 = a@ref\n    var note = func [r@uniq] (k: (ref{z}/i32, uniq/ref{z}/i32) -> (), x: ref{z}/i32) -> () => k(x, r)\n    app(b@ref, note@uniq, put)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, U, S, F is Callable<((T) -> U, S) -> U>>(s: S, k: (T) -> U, f: F) -> U\n    return f(k@move, s@move)\nfunc nf {origin c, origin d} (k: (ref{c}/i32) -> ref{d}/i32, y: ref{c}/i32) -> ref{d}/i32 => k(y)\nfunc id(x: ref/i32) -> ref{x}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(b@ref, id, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, V, S, F is Callable<uniq, ((T, uniq/V) -> (), S, uniq/V) -> ()>>(s: S, v: uniq/V, k: (T, uniq/V) -> (), f: uniq/F) -> ()\n    f(k@move, s@move, v)\nfunc nf {origin c, origin d} (k: (ref{c}/i32, uniq/ref{d}/i32) -> (), y: ref{c}/i32, o: uniq/ref{d}/i32) -> () => k(y, o)\nfunc put {origin e} (x: ref{e}/i32, o: uniq/ref{e}/i32) -> () => o@follow = x\npublic func main()\n    let a = 1\n    var b = 2\n    var r = a@ref\n    var h = nf\n    app(b@ref, r@uniq, put, h@uniq)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, U, S, F is Callable<((T, (T) -> U) -> U, S, (T) -> U) -> U>>(s: S, g: (T) -> U, k: (T, (T) -> U) -> U, f: F) -> U\n    return f(k@move, s@move, g@move)\nfunc nf {origin c, origin d} (k: (ref{c}/i32, (ref{c}/i32) -> ref{d}/i32) -> ref{d}/i32, y: ref{c}/i32, g: (ref{c}/i32) -> ref{d}/i32) -> ref{d}/i32 => k(y, g@move)\nfunc call {origin c, origin d} (x: ref{c}/i32, g: (ref{c}/i32) -> ref{d}/i32) -> ref{d}/i32 => g(x)\nfunc id(x: ref/i32) -> ref{x}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(b@ref, id, call, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("struct Box {origin a}\n    public var at: ref{a}/i32\n    public init(at: ref{a}/i32) => self.at = at\n    public func slot(self: uniq/Self) -> uniq{self}/ref{a}/i32 => self.at@uniq\nfunc app<X, T, S, F is Callable<((X) -> T, X, S) -> ()>>(x: X, s: S, k: (X) -> T, f: F) -> ()\n    f(k@move, x@move, s@move)\nfunc nf {origin u, origin c} (k: (uniq{u}/Box{c}) -> uniq{u}/ref{c}/i32, x: uniq{u}/Box{c}, y: ref{c}/i32) -> () => k(x)@follow = y\nfunc proj(x: uniq/Box) -> uniq{x}/ref{x.a}/i32 => x.slot()\npublic func main()\n    let a = 1\n    var b = 2\n    var box = Box.init(a@ref)\n    app(box@uniq, b@ref, proj, nf)", "b = 3", "Console.writeLine(\"\\(box.at@follow)\")", true)]
    [InlineData("contract Turn<U>\n    func turn(self: Self) -> U\nstruct Cell {origin c}\n    Self is Turn<ref{c}/i32>\n    public let at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func turn(self: Self) -> ref{c}/i32 => self.at\nfunc app<T is Turn<U>, U, S, F is Callable<((T) -> U, S) -> U>>(s: S, f: F) -> U\n    return f(func (x: T) -> U => x@move.turn(), s@move)\nfunc nf {origin c, origin d} (k: (Cell{c}) -> ref{d}/i32, y: ref{c}/i32) -> ref{d}/i32 => k(Cell.init(y))\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(b@ref, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, U, S, F is Callable<((T) -> U, S) -> U>>(s: S, k: (T) -> U, f: F) -> U\n    return f(k@move, s@move)\nfunc mid<T, U, S, F is Callable<((T) -> U, S) -> U>>(s: S, k: (T) -> U, f: F) -> U\n    return app<T, U, S, F>(s@move, k@move, f@move)\nfunc nf {origin c, origin d} (k: (ref{c}/i32) -> ref{d}/i32, y: ref{c}/i32) -> ref{d}/i32 => k(y)\nfunc id(x: ref/i32) -> ref{x}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = mid(b@ref, id, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<U, S is Copy, F is Callable<(S) -> ((S) -> U)>>(like: ref/U, s: S, f: F) -> U\n    return f(s)(s)\nfunc mk(y: ref/i32) -> ((ref{y}/i32) -> ref{y}/i32) => func (x: ref{y}/i32) -> ref{y}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(a@ref@ref, b@ref, mk)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func go(key: uniq/i32, name: ref/i32) -> ()\n    key outlives name\n    let row: Row{a: key, b: name} = Row.init()\n    show(row@ref, key, name)\npublic func main()\n    var key = 2\n    let name = 1\n    go(key@uniq, name@ref)\ncontract Shelf<K>\n    associate Note\n    func find(self: ref/Self, key: K, name: ref/i32, last: ref/Option<Self.(Shelf<K>).Note>) -> ref{name}/i32\n        K is Copy\ncontract NoteShelf<K, T>: Shelf<K>\n    Self.(Shelf<K>).Note is T\nstruct Row {origin a, origin b}\n    a outlives b\n    Self is Shelf<ref{a}/i32>\n    Self is NoteShelf<ref{a}/i32, ref{b}/i32>\n    associate Shelf<ref{a}/i32>.Note is ref{b}/i32\n    let one: Option<(ref{a}/i32, ref{b}/i32)> = .None\n    public init() => ()\n    public func find(self: ref/Self, key: ref{a}/i32, name: ref/i32, last: ref/Option<ref{b}/i32>) -> ref{name}/i32 => name\nfunc title<S is NoteShelf<ref{key}/i32, ref{name}/i32>>(s: ref/S, key: ref/i32, name: ref/i32) -> ref{name}/i32\n    let last: Option<ref{name}/i32> = .None\n    return s.find(key, name, last@ref)\nfunc show<S is NoteShelf<ref{key}/i32, ref{name}/i32>>(s: ref/S, key: uniq/i32, name: ref/i32) -> ()\n    let r = title(s, key@follow@ref, name)", "key@follow = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func go(key: uniq/i32, name: ref/i32) -> ()\n    key outlives name\n    let row: Row{a: key, b: name} = Row.init()\n    show(row@ref, key, name)\npublic func main()\n    var key = 2\n    let name = 1\n    go(key@uniq, name@ref)\ncontract Shelf<K>\n    associate Note\n    func find(self: ref/Self, key: K, name: ref/i32, last: ref/Option<Self.(Shelf<K>).Note>) -> ref{name}/i32\n        K is Copy\ncontract NoteShelf<K, T>: Shelf<K>\n    Self.(Shelf<K>).Note is T\nstruct Row {origin a, origin b}\n    a outlives b\n    Self is Shelf<ref{a}/i32>\n    Self is NoteShelf<ref{a}/i32, ref{b}/i32>\n    associate Shelf<ref{a}/i32>.Note is ref{b}/i32\n    let one: Option<(ref{a}/i32, ref{b}/i32)> = .None\n    public init() => ()\n    public func find(self: ref/Self, key: ref{a}/i32, name: ref/i32, last: ref/Option<ref{b}/i32>) -> ref{name}/i32 => name\nfunc title<S is Shelf<ref{key}/i32>>(s: ref/S, key: ref/i32, name: ref/i32) -> ref{name}/i32\n    let last: Option<S.(Shelf<ref{key}/i32>).Note> = .None\n    return s.find(key, name, last@ref)\nfunc show<S is NoteShelf<ref{key}/i32, ref{name}/i32>>(s: ref/S, key: uniq/i32, name: ref/i32) -> ()\n    let r = title(s, key@follow@ref, name)", "key@follow = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func go(key: uniq/i32, name: ref/i32) -> ()\n    key outlives name\n    let row: Row{a: key, b: name} = Row.init()\n    show(row@ref, key, name)\npublic func main()\n    var key = 2\n    let name = 1\n    go(key@uniq, name@ref)\ncontract Shelf<K>\n    associate Note\n    func find(self: ref/Self, key: K, name: ref/i32, last: ref/Option<Self.(Shelf<K>).Note>) -> Self.(Shelf<K>).Note\n        K is Copy\ncontract NoteShelf<K, T>: Shelf<K>\n    Self.(Shelf<K>).Note is T\nstruct Row {origin a, origin b}\n    a outlives b\n    Self is Shelf<ref{a}/i32>\n    Self is NoteShelf<ref{a}/i32, ref{b}/i32>\n    associate Shelf<ref{a}/i32>.Note is ref{b}/i32\n    let one: Option<(ref{a}/i32, ref{b}/i32)> = .None\n    public init() => ()\n    public func find(self: ref/Self, key: ref{a}/i32, name: ref/i32, last: ref/Option<ref{b}/i32>) -> ref{b}/i32 => key\nfunc title<S is NoteShelf<ref{key}/i32, ref{name}/i32>>(s: ref/S, key: ref/i32, name: ref/i32) -> ref{name}/i32\n    let last: Option<ref{name}/i32> = .None\n    return s.find(key, name, last@ref)\nfunc show<S is NoteShelf<ref{key}/i32, ref{name}/i32>>(s: ref/S, key: uniq/i32, name: ref/i32) -> ()\n    let r = title(s, key@follow@ref, name)", "key@follow = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("public func main() => ()\ncontract H\n    associate N\n    associate I\ncontract C<V>: H\n    Self.(H).N is V\ncontract D<V>: H\n    Self.(H).N is V\ncontract P<A, B>: H\n    Self.(H).I is C<A>\n    Self.(H).I.(H).I is C<A>\n    Self.(H).I.(H).I is D<B>\nstruct Inner<V>\n    Self is C<V>\n    Self is D<V>\n    associate N is V\n    associate I is i32\nstruct Middle<V>\n    Self is C<V>\n    associate N is V\n    associate I is Inner<V>\nstruct Outer<V>\n    Self is P<V, V>\n    associate N is V\n    associate I is Middle<V>\nstruct Slot<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc look<T is P<A, B>, A, B>(x: ref/Slot<A>, y: B) -> ()\n    return\nfunc call<F is Callable<(ref/Slot<A>, B) -> ()>, A, B>(x: uniq/Slot<A>, y: B, see: F) -> ()\n    see(x@follow@ref, y@move)\nfunc use<T is P<A, ref{y}/i32>, A>(s: uniq/Slot<A>, y: uniq/i32)\n    call(s, y@follow@ref, look<T, A, ref{y}/i32>)", "y@follow = 5", "", false)]
    [InlineData("public func main() => ()\ncontract H\n    associate N\n    associate I\ncontract C<V>: H\n    Self.(H).N is V\ncontract D<V>: H\n    Self.(H).N is V\ncontract P<A, B>: H\n    Self.(H).I is C<A>\n    Self.(H).I.(H).I is C<A>\n    Self.(H).I.(H).I is D<B>\nstruct Inner<V>\n    Self is C<V>\n    Self is D<V>\n    associate N is V\n    associate I is i32\nstruct Middle<V>\n    Self is C<V>\n    associate N is V\n    associate I is Inner<V>\nstruct Outer<V>\n    Self is P<V, V>\n    associate N is V\n    associate I is Middle<V>\nstruct Slot<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc look<T is P<A, B>, A, B>(x: uniq/Slot<A>, y: B) -> ()\n    return\nfunc call<F is Callable<(uniq/Slot<A>, B) -> ()>, A, B>(x: uniq/Slot<A>, y: B, see: F) -> ()\n    see(x@follow@uniq, y@move)\nfunc use<T is P<A, ref{y}/i32>, A>(s: uniq/Slot<A>, y: uniq/i32)\n    call(s, y@follow@ref, look<T, A, ref{y}/i32>)", "y@follow = 5", "", true)]
    [InlineData("contract C0<E>\n    func r0(self: uniq/Self, e: E) -> ()\n    func r1(self: uniq/Self, h: (E) -> ref{static}/i32) -> ()\nstruct Tab {origin c}\n    Self is C0<ref{c}/i32>\n    public var at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func r0(self: uniq/Self, e: ref{c}/i32) -> () => self.at = e\n    public func r1(self: uniq/Self, h: (ref{c}/i32) -> ref{static}/i32) -> () => _ = h(self.at)\nfunc g<T, K is C0<T>>(k: uniq/K, b: T) -> T\n    return b@move\npublic func main()\n    let a = 1\n    var b = 2\n    var t = Tab.init(b@ref)\n    let r = g(t@uniq, a@ref)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("contract C0<E>\n    func r0(self: uniq/Self, e: E) -> ()\n    func r1(self: uniq/Self, h: (E) -> ref{static}/i32) -> ()\nstruct Tab {origin c}\n    Self is C0<ref{c}/i32>\n    public var at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func r0(self: uniq/Self, e: ref{c}/i32) -> () => self.at = e\n    public func r1(self: uniq/Self, h: (ref{c}/i32) -> ref{static}/i32) -> () => _ = h(self.at)\nfunc g<T, K is C0<T>>(k: uniq/K, b: T) -> ()\n    k.r0(b@move)\npublic func main()\n    let a = 1\n    var b = 2\n    var t = Tab.init(a@ref)\n    g(t@uniq, b@ref)", "b = 3", "Console.writeLine(\"\\(t.at@follow)\")", true)]
    [InlineData("contract Mid<X, R>\n    func mid(self: ref/Self) -> X\n    func end(self: ref/Self, x: X) -> R\nstruct Hold {origin c}\n    Self is Mid<ref{c}/i32, ref{c}/i32>\n    let at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func mid(self: ref/Self) -> ref{c}/i32 => self.at\n    public func end(self: ref/Self, x: ref{c}/i32) -> ref{c}/i32 => x\nfunc g<S is Mid<X, R>, X, R>(s: ref/S, n: ref/Option<X>, m: ref/Option<R>) -> R\n    return s.end(s.mid())\npublic func main()\n    let a = 1\n    var b = 2\n    let n: Option<ref/i32> = .None\n    let h = Hold.init(b@ref)\n    let r = g(h@ref, n@ref, n@ref)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func g<S, X, R, F is Callable<(S) -> X>, G is Callable<(X) -> R>>(s: S, n: ref/Option<X>, f: F, e: G) -> R\n    return e(f(s@move))\nfunc id(x: ref/i32) -> ref{x}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let n: Option<ref/i32> = .None\n    let r = g(b@ref, n@ref, id, id)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("public func main()\n    var b = 2\n    f(b@uniq, .None)\ncontract Src<R>\n    func get(self: ref/Self) -> R\nstruct V<F, R>\n    Self is Src<R> when F is Callable<ref, () -> R>\n    public var f: F\n    public var n: Option<R>\n    public init(f: F, n: Option<R>)\n        self.f = f@move\n        self.n = n@move\n    public func get(self: ref/Self) -> R \n        $abort(\"x\")\nstruct W<F, R>\n    Self is Src<R> when F is Src<R>\n    public var f: F\n    public var n: Option<R>\n    public init(f: F, n: Option<R>)\n        self.f = f@move\n        self.n = n@move\n    public func get(self: ref/Self) -> R \n        $abort(\"x\")\nfunc g<S is Src<R>, R>(s: ref/S, n: Option<R>) -> R\n    return s.get()\nfunc f {origin a} (y: uniq/i32, n: Option<ref{a}/i32>) -> ()\n    y outlives a\n    let y0: ref{y}/i32 = y@follow@ref\n    let h = func [y0] () -> ref{a}/i32 => y0\n    let w = W.init(V.init(h@move, n), n)\n    let r = g(w@ref, n)", "y@follow = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    public void AKnownCallableLeavesNoMoreThanItsSignatureLetsAny(string program, string write, string read, bool lent)
        => Assert.Equal(lent ? $"ComparisonLoanConflict_Kd {write}" : string.Empty, Records($"{program}\n    {write}\n    {read}\n"));

    // SPEC 15.6.4, 15.3.5 (PLAN G3404): `vw` may leave `k` at `q` where it may write there: by a `uniq/` that stands beside or above, of the same Origin, and by a raw layer that owns nothing, of a nested
    // declaration too. The variance of a slot joins its places, so a part that names it, a signature or `obj/` makes it exclusive, but `S` itself is given by value and lends no more than a shared layer there.
    // The four rows that have no such way are valid, and refused since Q-1982: `y` and what `F` holds are given together in the premise `C is Vw<F, ref{y}/i32>`, and a row that is
    // borrowed at `q`, in `p` and in `S`, stands above it (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("let at: ref{d}/V.Cell{d}", "Option<S<F.Row>{{{0}}}>", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/V.Cell{d}", "Option<uniq{{{0}}}/S<F.Row>{{{0}}}>", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/V.Cell{d}\n    let up: Option<uniq{d}/ref{d}/i32>", "Option<S<F.Row>{{{0}}}>", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let fn: (ref{d}/i32) -> ()", "S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let fn: (ref{d}/i32) -> ()\n    let up: Option<uniq{d}/ref{d}/i32>", "S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let p: raw/ref{d}/i32", "S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let cur: Cur<ref{d}/i32>", "S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let cur: Cur<i32>", "S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32", "obj/S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32", "uniq{{{0}}}/obj/S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    public void ACallableWritesWhereOneWayIsWrittenThrough(string fields, string given, string records)
        => Assert.Equal(records, Records($$"""
            contract Cells
                associate Cell{origin a}
            contract Lay
                associate Row is Cells
            struct S<V is Cells> {origin d}
                let row: Option<ref{d}/V>
                {{fields}}
            struct Cur<T>
                let p: raw/T
            contract Vw<F is Lay, U>
                func vw {origin d} (self: ref/Self, s: {{string.Format(given, "d")}}, p: Option<ref{d}/F.Row>, u: U) -> bool
            func app<C is Vw<F, U>, F is Lay, U> {origin q} (c: ref/C, f: ref/F, s: {{string.Format(given, "q")}}, p: Option<ref{q}/F.Row>, h: ref{q}/i32, u: U) -> ref{q}/i32
                let n = c.vw(s@move, p@move, u@move)
                return h
            func run<C is Vw<F, ref{y}/i32>, F is Lay> {origin q} (c: ref/C, f: ref/F, s: {{string.Format(given, "q")}}, p: Option<ref{q}/F.Row>, h: ref{q}/i32, y: uniq/Array<i32>) -> i32
                let k: ref{y}/i32 = y@follow[0]@ref
                let r = app(c, f, s@move, p@move, h, k)
                y@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6, 15.6.4: a requirement of an abstract Type may keep what it is given, but nothing past a shared layer, unless a part that stands there is in its result too.
    // The second row, whose requirement has such a layer, is valid, and refused since Q-1982: what `T` holds and `E` are given together in `T is Put<E>`, and `both` has the table by `uniq/` (SPEC 15.6.4; a known
    // price).
    [Theory]
    [InlineData("uniq", "()", "ComparisonLoanConflict_Kd v@follow = 5")]
    [InlineData("ref", "()", "ComparisonLoanConflict_Kd v@follow = 5")]
    [InlineData("ref", "Self", "ComparisonLoanConflict_Kd v@follow = 5")]
    public void ARequirementKeepsNothingPastASharedLayer(string layer, string result, string records)
        => Assert.Equal(records, Records($$"""
            contract Put<E>
                func put(self: {{layer}}/Self, x: E) -> {{result}}
            func both<T is Put<E>, E>(x: uniq/T, y: E) -> {{result.Replace("Self", "T")}}
                return x@follow.put(y@move)
            func f<T is Put<uniq{value}/i32>>(value: uniq/i32, other: T) -> T
                var v = value@move
                var s = other@move
                let child: uniq{value}/i32 = v
                let r = both<T, uniq{value}/i32>(s@uniq, child@move)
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
            struct Cell {origin a}
                public var r: ref{a}/i32
                public init(r: ref{a}/i32) => self.r = r
            func call<E> {origin c} (x: {{layer}}/Cell{c}, y: E, set: ({{layer}}/Cell{c}, E) -> ()) -> ()
                set(x, y@move)
            func keep {origin c} (x: uniq/Cell{c}, y: ref{c}/i32) => x@follow.r = y
            func look {origin c} (x: ref/Cell{c}, y: ref{c}/i32) => ()
            func g(y: uniq/i32, z: ref/i32) -> i32
                y outlives z
                var cell: Cell{z} = Cell.init(z)
                call<ref{z}/i32>(cell@{{layer}}, y@follow@ref, {{given}})
                y@follow = 5
                return cell.r@follow
            public func main() => ()

            """));

    // SPEC 15.6: the signature of a Function Type in a Field is a place where a call may put a Loan past a shared layer only if it gives a value at an Origin of
    // the call: by its result, in a nested declaration too; what a callable inside it gives goes to the function called. Past `uniq` the Field `r` makes it one.
    [Theory]
    [InlineData("ref", "(ref{w}/i32) -> i32", "g(p: ref/i32) -> i32 => p@follow", "g", "")]
    [InlineData("ref", "(ref{w}/i32) -> ()", "g(p: ref/i32) -> () => ()", "g", "")]
    [InlineData("ref", "(ref{w}/i32) -> ref{w}/i32", "g(p: ref/i32) -> ref{p}/i32 => p", "g", "")]
    [InlineData("ref", "((ref/ref{w}/i32) -> ref/ref{w}/i32, ref{w}/i32) -> ()", "g {origin q} (p: (ref/ref{q}/i32) -> ref/ref{q}/i32, v: ref{q}/i32) -> () => ()", "g", "")]
    [InlineData("ref", "(ref/ref{w}/i32) -> ref/ref{w}/i32", "g() => ()", "same", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("ref", "Lend{w}", "g() => ()", "Lend.init(same)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("uniq", "(ref{w}/i32) -> i32", "g(p: ref/i32) -> i32 => p@follow", "g", "ComparisonLoanConflict_Kd y = 5")]
    public void AFieldsSignatureIsAPlacePastASharedLayerOnlyIfItGives(string layer, string field, string function, string value, string records)
        => Assert.Equal(records, Records($$"""
            struct Lend {origin w}
                public let f: (ref/ref{w}/i32) -> ref/ref{w}/i32
                public init(f: (ref/ref{w}/i32) -> ref/ref{w}/i32) => self.f = f@move
            struct Hold {origin w}
                public let r: ref{w}/i32
                public let f: {{field}}
                public init(r: ref{w}/i32, f: {{field}})
                    self.r = r
                    self.f = f@move
            func same {origin q} (p: ref/ref{q}/i32) -> ref{p}/ref{q}/i32 => p
            func {{function}}
            func ask {origin a} (t: {{layer}}/Hold{a}, x: ref{a}/i32) -> i32 => x@follow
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
    [InlineData("(ref/T, ref/T) -> bool", "same {origin p} (a: ref/ref{p}/i32, b: ref/ref{p}/i32) -> bool => a@follow@follow == b@follow@follow", "self.eq(self.item@ref, k)", "")]
    [InlineData("(ref/T) -> ref/T", "same {origin p} (a: ref/ref{p}/i32) -> ref{a}/ref{p}/i32 => a", "true", "ComparisonLoanConflict_Kd y = 5")]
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
            struct Hold {origin w}
                public let r: ref{w}/i32
                public let f: (ref{w}/i32) -> i32
                public init(r: ref{w}/i32, f: (ref{w}/i32) -> i32)
                    self.r = r
                    self.f = f@move
            func g(p: ref/i32) -> i32 => p@follow
            func ask<s/T> {origin a} (t: s/Hold{a}, x: ref{a}/i32) -> i32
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
    [InlineData("ref/i32", "; ; 2:0 3:1; 0:0+ 1:1+", "1>0 2>0 3>0 3>1")]
    public void WhatASliceRetainsStandsInIt(string element, string positions, string edges)
    {
        var graph = CallGraph($"func f(v: Slice<{element}>)\n    _ = v[0..1]\n", static x => x is { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.RawSlice });
        Assert.Equal((positions, edges), (graph.Positions, graph.Edges));
    }

    // The same of a shared borrow of an array, whose own Origin is the borrow's.
    [Theory]
    [InlineData("ref/Array<ref/i32>")]
    [InlineData("ref/[2 of ref/i32]")]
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
    [InlineData("    var zs: [2 of ref{e}/i32] = [e, e]\n    let s = zs[1..]\n", "s[0]", "", "zs = [e, e]")]
    [InlineData("    let r = xs@ref\n    let last = func [r] () -> ref{e}/i32 => r[1..][0]\n", "last()", "", "xs = [e, e]")]
    [InlineData("    let s = xs[1..]\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    [InlineData("    let t = xs[..]\n    let s = t[1..]\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    [InlineData("    var zs: [2 of ref{e}/i32] = [e, e]\n    let s = zs[1..]\n", "s[0]", "show(s[0])", "zs = [e, e]")]
    [InlineData("    let r = xs@ref\n    let last = func [r] () => r[1..]\n    let s = last()\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    public void ASliceOfARangeKeepsItsSequenceAndItsElementsDoNot(string slice, string element, string later, string write)
        => Assert.Equal(
            later.Length > 0 ? $"ComparisonLoanConflict_Kd {write}" : string.Empty,
            Records($"func show(x: ref/i32) => ()\nfunc f(e: ref/i32)\n    var xs: Array<ref{{e}}/i32> = [e, e]\n{slice}    let v = {element}\n    {write}\n    show(v)\n{(later.Length > 0 ? $"    {later}\n" : string.Empty)}public func main() => ()\n"));

    // A graph is formed again in each view and in each version of the program, in the storage that the first ones took: a call that ties, one of a callable
    // that this body does not see, one with a stored meet, a `drop`.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmGraphAllocatesNothing()
    {
        const string callees = """
            struct Met {origin a, origin b}
                let r: ref{a and b}/i32
                public init(r: ref{a and b}/i32) => self.r = r
            func g<T>(x: uniq/Array<T>, v: T) => ()
            func m(w: uniq/Met, v: ref/i32) => ()
            func f {origin a} (h: (ref{a}/i32) -> ref{a}/i32, x: uniq/Array<ref{a}/i32>, v: ref{a}/i32, d: Both, w: uniq/Met)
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
        var c = MirBuildTest.Compile($"{ProjectionShapes}func f<T, I is Src>(v: {type}, w: I.Item)\n    I.Item is Src\n    ()\npublic func main() => ()\n");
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
