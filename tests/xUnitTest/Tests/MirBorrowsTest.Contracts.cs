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
        => Assert.Equal("I.Item: 0 1", Standing("Two<T, ref{origin a}/i32>", static (_, _, other) => [other]));

    // SPEC 15.6.4, 16.3: a `drop` writes what stands at y to x, as its Type's premise allows; each call that gives such a value has that premise, so it has tied
    // the two at its result, and the graph of the `drop` ties nothing.
    [Theory]
    [InlineData("init", "Both.init(a@move, b@move)")]
    [InlineData("made", "made(a@move, b@move)")]
    public void WhatADropRelatesItsValuesGiverHasTied(string callee, string call)
    {
        const string made = """
            func made(a: uniq{origin o}/ref{origin k}/i32, b: uniq{origin p}/ref{origin l}/i32) -> Both{x: k, y: l, o: o, p: p}
                return Both.init(a@move, b@move)
            func f(a: uniq{origin o}/ref{origin k}/i32, b: uniq{origin p}/ref{origin l}/i32)
                l outlives k

            """;
        var graph = CallGraph($"{RelatingDrops}{made}    let d = {call}\n", x => x.Symbol?.Name == callee);
        Assert.Contains("-1.1>-1.0", graph.Ties.Split(' '));
    }

    // The positions of a call are its contract's: per input, then of the result, the node of each, the operand's positions that stand there, `+` for an exit
    // and `*` for one that stands at two places. Two names of the callee are two nodes where the call has one Origin; one name is one, whatever
    // the call has there. Where the caller proves a hidden part Owned no Loan stands, so nothing leaves there and no relation lasts. After `|` those that do.
    [Theory]
    [InlineData("func g<A, B>(x: uniq/(Array<A>, Array<B>), v: B) => ()\n", "(x: uniq/(Array<ref{origin k}/i32>, Array<ref{k}/i32>), v: ref{k}/i32)", "g(x, v)", "0:0 1:1+ 2:1+; 2:0;  | ")]
    [InlineData("func g<T>(t: (uniq{origin p}/T, uniq{origin q}/T)) => ()\n", "(v: uniq/ref{origin a}/i32, w: uniq/ref{a}/i32)", "g((v, w))", "0:0 1:1+* 2:2;  | 0.1>0.1")]
    [InlineData("func g(x: (ref{origin p}/i32, ref{p}/i32)) => ()\n", "(v: ref{origin a}/i32, w: ref{origin b}/i32)", "g((v, w))", "0:0,1;  | ")]
    [InlineData("func g<T>(x: T) -> (T, T)\n    T is Copy\n    return (x, x)\n", "(v: ref{origin a}/i32, w: ref{origin b}/i32)", "let r: (ref{a}/i32, ref{a}/i32) = g(v)", "0:0; 0:0+ | ")]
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
    [InlineData("uniq", "both<T, uniq{o}/i32>(s@uniq, child@move, set@move, see@move)", "v@follow = 5")]
    [InlineData("ref", "both<T, uniq{o}/i32>(s@uniq, child@move, set@move, see@move)", "")]
    public void AFunctionTypesSignatureIsNoPlaceOfItsOwn(string layer, string handed, string conflict)
        => Assert.Equal(conflict.Length == 0 ? conflict : $"ComparisonLoanConflict_Kd {conflict}", Records($$"""
            func both<T, E>(x: uniq/T, y: E, set: ({{layer}}/T, E) -> (), see: (ref/T) -> ()) -> ()
                set(x@follow@{{layer}}, y@move)
                see(x@follow@ref)
            func f<T>(value: uniq{origin o}/i32, other: T, set: ({{layer}}/T, uniq{o}/i32) -> (), see: (ref/T) -> ()) -> ()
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
            func f<T>(value: uniq{origin o}/i32, other: T, key: {{inner}}, set: ({{layer}}/T, uniq{o}/i32, {{inner}}) -> ()) -> ()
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
    [InlineData("func at<T, U>(t: ref{origin q}/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{q}/i32 => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref{origin q}/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{q}/i32 => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "tp.0@follow", "")]
    [InlineData("func at<T, U>(t: ref{origin q}/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{q}/i32 => f(t, u@move)\n", "let u = if y > 5 => tp.0 else => x[0]@ref\n    let r = at(tp@ref, u, key)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func see<T, U>(t: ref{origin q}/T, u: U, f: (ref/T, U) -> ()) -> ref{q}/T\n    f(t, u@move)\n    return t\nfunc seen(p: ref/(ref{origin s}/i32, ref{origin t}/i32), k: ref{s and t}/i32) => ()\n", "let r = see(tp@ref, x[0]@ref, seen)", "r@follow.0@follow", "")]
    [InlineData("func has<T, U>(ts: uniq/T, p: ref/U, eq: (ref/T, ref/U) -> bool) -> bool => eq(ts@follow@ref, p)\nfunc eqv(a: ref/(ref{origin s}/i32, ref{origin t}/i32), b: ref/ref{origin u}/i32) -> bool => a@follow.0@follow == b@follow@follow\n", "let k = x[0]@ref\n    let r = has(tp@uniq, k@ref, eqv)", "tp.0@follow", "")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put(t: uniq/Two{a: origin qA, b: origin qB}, v: ref{qA and qB}/i32) => t@follow.r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var w = Two.init(y@ref, z@ref)\n    both(w@uniq, x[0]@ref, put)", "w.r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref{origin q}/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{q}/i32 => f(t, u@move)\n", "let r = at(tp@ref, x[0]@ref, key)", "y", "")]
    [InlineData("func at<T, U>(t: ref{origin q}/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{q}/i32 => f(t, u@move)\nfunc keyT(p: ref{origin d}/(ref{origin s}/i32, ref{origin t}/i32), k: (ref{s and t}/i32, i32)) -> ref{d}/i32 => k.0\n", "let r = at(tp@ref, (x[0]@ref, 7), keyT)", "r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("func at<T, U>(t: ref{origin q}/T, u: U, f: (ref/T, U) -> ref/i32) -> ref{q}/i32 => f(t, u@move)\nfunc keyT(p: ref{origin d}/(ref{origin s}/i32, ref{origin t}/i32), k: (ref{s and t}/i32, i32)) -> ref{d}/i32 => k.0\n", "let r = at(tp@ref, (x[0]@ref, 7), keyT)", "y", "")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put(t: uniq/Array<Two{a: origin qA, b: origin qB}>, v: ref{qA and qB}/i32) => t@follow[0].r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var o = [Two.init(y@ref, z@ref)]\n    both(o@uniq, x[0]@ref, put)", "o[0].r@follow", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc put(t: uniq/Array<Two{a: origin qA, b: origin qB}>, v: ref{qA and qB}/i32) => t@follow[0].r = v\nfunc both<T, E>(t: uniq/T, v: E, set: (uniq/T, E) -> ()) => set(t, v@move)\n", "var o = [Two.init(y@ref, z@ref)]\n    both(o@uniq, x[0]@ref, put)", "y", "")]
    public void AnUnseenCallableLeavesWhatLeadsToTheMeetAboveIt(string callee, string call, string use, string records)
        => Assert.Equal(records, Records($$"""
            {{callee}}func key(p: ref{origin d}/(ref{origin s}/i32, ref{origin t}/i32), k: ref{s and t}/i32) -> ref{d}/i32 => k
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
                func give(self: ref{origin a}/Self, y: ref{origin b}/i32) -> Self.Pl{a, b}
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

    // SPEC 15.2.3, 15.6.4 (PLAN G4178): the implementation of a requirement and a specialization know what a projection is, `ref{i}/i32` here, so where a contract
    // places one above an Origin, as `Cursor<L>{at}` does, a Loan that its subject holds may come there. Not where the contract places none above it, nor where a
    // premise makes the projection Owned, by its Type (`Plain`) or by its word (`Kept`, `Whole`); one that is another projection of the
    // subject says nothing less (`Twin`). Fail-before on dev bfb6af037: no row had a record.
    [Theory]
    [InlineData("Listing", "mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Listing", "both(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Listing", "d.mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Twin", "mark(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Twin", "both(t@ref, c@uniq)", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("Listing", "c.label = near(t@ref, page@ref)", "")]
    [InlineData("Plain", "mark(t@ref, c@uniq)", "")]
    [InlineData("Plain", "d.mark(t@ref, c@uniq)", "")]
    [InlineData("Kept", "mark(t@ref, c@uniq)", "")]
    [InlineData("Whole", "mark(t@ref, c@uniq)", "")]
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
            struct Cursor<L> {origin at}
                L is Listing
                public var label: ref{at}/i32
                public var current: Option<ref{at}/L.(Listing).Item>
                public init(label: ref{at}/i32)
                    self.label = label
                    self.current = .None
            contract Maker
                associate E{origin i} is {{family}}
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.E{i}
                func mark(self: ref/Self, list: ref/Self.E{origin i}, c: uniq/Cursor<Self.E{i}>{origin at}) -> ()
            func mark<L>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L is Listing
                ()
            specialize func mark<Names>(list: ref/Names, c: uniq/Cursor<Names>) -> () => c.label = list.first
            func both<L>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L is Listing
                mark(list, c)
            func near<L>(list: ref/L, page: ref{origin p}/i32) -> ref{p}/i32
                L is Listing
                return page
            func job<D>(d: ref/D) -> i32
                D is Maker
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
    // callback marks the cursor and another beside it reads the label. Nothing comes there where the item is Owned (`Kept`). `@S` is the signature of a callback that is given the list and the cursor.
    [Theory]
    [InlineData("let fill = func [d] @S|            let step = func [d] @S => mark(list, c)|            step(list, c)|        fill(t@ref, c@uniq)|        h = c.label")]
    [InlineData("let fill = func [d] @S|            let step = func [d] @S => d.mark(list, c)|            step(list, c)|        fill(t@ref, c@uniq)|        h = c.label")]
    [InlineData("let set = func [] @S => mark(list, c)|        let take = func [] (c: ref/Cursor<D.E{w}>{at}) -> ref{at}/i32 => c.label|        set(t@ref, c@uniq)|        h = take(c@ref)")]
    public void WhatAProjectionHoldsGoesThroughTheCallablesOfANest(string use)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y = 5", Of("Listing"));
        Assert.Equal(string.Empty, Of("Kept"));

        string Of(string family)
            => Records(("contract Listing|    associate Item|contract Kept: Listing|    Self.Item is Owned|struct Cursor<L> {origin at}|    L is Listing|    public var label: ref{at}/i32|    public var current: Option<ref{at}/L.(Listing).Item>|" +
                $"    public init(label: ref{{at}}/i32)|        self.label = label|        self.current = .None|contract Maker|    associate E{{origin i}} is {family}|    func make(self: ref/Self, x: ref{{origin i}}/i32) -> Self.E{{i}}|" +
                "    func mark(self: ref/Self, list: ref/Self.E{origin i}, c: uniq/Cursor<Self.E{i}>{origin at}) -> ()|func mark<L>(list: ref/L, c: uniq/Cursor<L>) -> ()|    L is Listing|    ()|" +
                "func job<D>(d: ref/D) -> i32|    D is Maker|    let page = 1|    var y = 2|    var h = page@ref|    do|        let w = y@ref|        let t = d.make(w)|        var c: Cursor<D.E{w}>{origin at} = Cursor<D.E{w}>.init(page@ref)|        " +
                use.Replace("@S", "(list: ref/D.E{w}, c: uniq/Cursor<D.E{w}>{at})", StringComparison.Ordinal) + "|    y = 5|    return h@follow|public func main() => ()|").Replace('|', '\n'));
    }

    // SPEC 15.6.4 (a) (2) (PLAN G4343): the same where a premise of the callee says what an item is one Contract deeper, so that no Type of the contract names the projection: `L is TextPair<V>`, that
    // supplies `L.(Pair).Half is Texts<V>`, that supplies `L.(Pair).Half.(Listing).Item is V`. Of two projections that are one Type each brings what its own subject holds, whichever is said
    // first; a clause of one list at `static` is no clause of its family. Nothing comes where the item has no Origin (`Counts`). Fail-before on dev 3adf72c486: no row had a record.
    [Theory]
    [InlineData("TextPair", "<L>(list: ref/L", "L is TextPair<ref{v}/i32>", "label(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Sorted", "<L>(list: ref/L", "L is Sorted<ref{v}/i32>", "label(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Numbered", "<L>(list: ref/L", "L is Numbered<ref{v}/i32>", "label(t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Counts", "<L>(list: ref/L", "L is Counts<ref{v}/i32>", "label(t@ref, page)", "")]
    [InlineData("TextPair", "<D>(d: ref/D, list: ref/D.(Maker).E{origin i}", "D is Maker\n    D.(Maker).Front is TextPair<ref{v}/i32>\n    D.(Maker).E{i} is TextPair<ref{v}/i32>", "label(d, t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("TextPair", "<D>(d: ref/D, list: ref/D.(Maker).E{origin i}", "D is Maker\n    D.(Maker).E{i} is TextPair<ref{v}/i32>\n    D.(Maker).Front is TextPair<ref{v}/i32>", "label(d, t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("TextPair", "<D>(d: ref/D, list: ref/D.(Maker).E{origin i}", "D is Maker\n    D.(Maker).E{static} is TextPair<ref{v}/i32>\n    D.(Maker).E{i} is TextPair<ref{v}/i32>", "label(d, t@ref, page)", "ComparisonLoanConflict_Kd y@follow = 5")]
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
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.E{i}
            func label{{list}}, page: ref{origin v}/i32) -> ref{v}/i32
                {{premises}}
                return page
            func see<T>(x: T) => ()
            func job<D>(d: ref/D, page: ref{w}/i32, y: uniq{origin w}/i32)
                D is Maker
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

    // SPEC 15.6.4 (PLAN G4343): a clause that a Contract states for its whole family frees an Origin of that family alone. The cell of every table that `make` gives is `D.Label`, so what the table is made
    // over brings nothing, though what a walk lends at each step is its item under another name (`LentItem{_} is Item`, as an Iterator of the library says); where the table of one Origin alone has such
    // cells, or that of `static` beside it, the clause of its walks (`Way{_}`) says nothing of the tables. Each stood the other way on dev 3adf72c486 or in the first form of this rule.
    [Theory]
    [InlineData("Table<Self.(Maker).Label>", "D.(Maker).Label is ref{w}/i32", "t", "<L>(table: ref/L", "L is Table<ref{v}/i32>", "widest(t@ref, title)", "")]
    [InlineData("Walks", "D.(Maker).Made{w} is Table<ref{w}/i32>", "t: D.(Maker).Made{w}", "<L>(table: ref/L", "L is Table<ref{v}/i32>", "widest(t@ref, title)", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("Walks", "D.(Maker).Made{w} is Table<ref{w}/i32>\n    D.(Maker).Made{static} is Table<ref{w}/i32>", "t: D.(Maker).Made{w}", "<D>(d: ref/D, table: ref/D.(Maker).Made{origin i}", "D is Maker\n    D.(Maker).Made{static} is Table<ref{v}/i32>\n    D.(Maker).Made{i} is Table<ref{v}/i32>", "widest(d, t@ref, title)", "ComparisonLoanConflict_Kd y@follow = 5")]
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
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.(Maker).Made{i}
            func widest{{table}}, title: ref{origin v}/i32) -> ref{v}/i32
                {{premises}}
                return title
            func see<T>(x: T) => ()
            func job<D>(d: ref/D, title: ref{w}/i32, y: uniq{origin w}/i32)
                D is Maker
                {{stated}}
                var h = title
                do
                    let {{given}} = d.make(y@follow@ref)
                    h = {{call}}
                y@follow = 5
                see(h)
            public func main() => ()

            """));

    // Who states what the item of a list is, and what (PLAN G4178): each cell of the table `artifacts/units/repairs/g4178/table`. `job` keeps the label of a cursor after what its list borrows at `w` has
    // a new value. The Loan is in the label unless `job` proves the item Owned, by its own Constraint or a Contract's; whatever else is stated, a callee's own Constraint too, takes none away: `ref{v}/i32`
    // may be `ref{w}/i32`, since `v` and `w` may be one. One of these is harmless always, and refused: Copy, which a borrow is too.
    public static TheoryData<string, string, string, bool> ItemStatements
    {
        get
        {
            const string List = "D.(Maker<T>).E{w}", Item = $"{List}.(Listing).Item";
            var (rows, doors) = (new TheoryData<string, string, string, bool>(), new[] { "d.mark(t@ref, c@uniq)", "mark(t@ref, c@uniq)", $"via(mark<{List}>, t@ref, c@uniq)", "helper<D, T>(d, t@ref, c@uniq)" });
            (string What, bool Owned)[] stated = [(string.Empty, false), ("i32", true), ("Owned", true), ("T; T is Owned", true), ("Copy", false), ("D.(Maker<T>).K{w}", false), ("T", false), ("ref{v}/i32", false)];
            foreach (var (what, owned) in stated)
            {
                var caller = what.Length == 0 ? string.Empty : $"{Item} is {what}";
                var one = what.Split(';')[0];
                var both = what switch
                {
                    { Length: 0 } => $"both<{List}, {Item}>(t@ref, c@uniq)",
                    "Owned" or "Copy" => $"both{what}(t@ref, c@uniq)",
                    _ => $"both<{List}, {one}>(t@ref, c@uniq)",
                };

                Array.ForEach(doors, door => rows.Add("Listing", caller, door, !owned)); // The caller's statement alone.
                rows.Add("Listing", caller, both, !owned); // The callee's own beside it, or alone.
                if (what.Length > 0 && what is not ("Owned" or "Copy"))
                {
                    // The callee's Types name the item by what is one with it alone.
                    rows.Add("Listing", caller, $"var s = Slot<{one}>.init(page); bothSlots<{List}, {one}>(t@ref, s@uniq); c.label = s.label", !owned);
                }
            }

            foreach (var (family, more, owned) in new[] { ("Plain", string.Empty, true), ("Kept", string.Empty, true), ("Fixed<T>", "T is Owned", true), ("Copied", string.Empty, false), ("Twin", string.Empty, false) })
            {
                Array.ForEach(doors, door => rows.Add(family, more, door, !owned)); // The Contract's.
            }

            // One item for the lists at every Origin: none of it is `w`'s (AnArgumentThatNoItemOfAFamilyNamesBringsNothing). A requirement tells its caller of it all the same.
            Array.ForEach(doors, door => rows.Add("Fixed<T>", string.Empty, door, door == doors[0] || door == doors[3]));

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
            struct Cursor<L> {origin at}
                L is Listing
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
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.E{i}
                func mark(self: ref/Self, list: ref/Self.E{origin i}, c: uniq/Cursor<Self.E{i}>{origin at}) -> ()
            func mark<L>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L is Listing
                ()
            specialize func mark<Names>(list: ref/Names, c: uniq/Cursor<Names>) -> () => c.label = list.first
            func both<L, T>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L is Listing
                L.(Listing).Item is T
                mark(list, c)
            func bothOwned<L>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L is Listing
                L.(Listing).Item is Owned
                mark(list, c)
            func bothCopy<L>(list: ref/L, c: uniq/Cursor<L>) -> ()
                L is Listing
                L.(Listing).Item is Copy
                mark(list, c)
            func markSlot<L>(list: ref/L, s: uniq/Slot<L.(Listing).Item>) -> ()
                L is Listing
                var c = Cursor<L>.init(s.label)
                mark(list, c@uniq)
                s.label = c.label
            func bothSlots<L, T>(list: ref/L, s: uniq/Slot<T>) -> ()
                L is Listing
                L.(Listing).Item is T
                markSlot(list, s)
            func via<F, L>(f: F, list: ref/L, c: uniq/Cursor<L>) -> ()
                F is Callable<(ref/L, uniq/Cursor<L>) -> ()>
                L is Listing
                f(list, c)
            func helper<D, T>(d: ref/D, list: ref/D.(Maker<T>).E{origin i}, c: uniq/Cursor<D.(Maker<T>).E{i}>) -> ()
                D is Maker<T>
                d.mark(list, c)
            func use(h: ref/i32) -> () => ()
            func job<D, T>(d: ref/D, page: ref/i32, z: ref{origin v}/i32, y: uniq{origin w}/i32) -> ()
                D is Maker<T>
                {{(stated.Length == 0 ? "D is Maker<T>" : stated.Replace("; ", "\n    "))}}
                var h = page
                do
                    let t: D.(Maker<T>).E{w} = d.make(y@follow@ref)
                    var c = Cursor<D.(Maker<T>).E{w}>.init(page)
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
    [InlineData("ref{origin v}/i32", "ref{v}/i32", "L.(Listing).Item is ref{v}/i32", true)]
    [InlineData("ref{origin v}/i32", "L.(Listing).Item", "L.(Listing).Item is ref{v}/i32", true)]
    [InlineData("T", "T", "L.(Listing).Item is T", true)]
    [InlineData("ref{origin v}/i32", "ref{v}/i32", "T is Copy", false)]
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
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.E{i}
            func given<L, T>(list: ref/L, page: {{page}}) -> {{result}}
                L is Listing
                T is Copy
                {{stated}}
                return page
            contract Giver
                func given<L, T>(self: ref/Self, list: ref/L, page: {{page}}) -> {{result}}
                    L is Listing
                    T is Copy
                    {{stated}}
            func use(h: ref/i32) -> () => ()
            func job<D, Q>(d: ref/D, q: ref/Q, page: ref{w}/i32, y: uniq{origin w}/i32) -> ()
                D is Maker
                Q is Giver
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

    // SPEC 15.6.4 (PLAN G4178): an Origin argument brings nothing where the callee's premises or those of the asking body prove the projection one Type whatever Origin stands in its place: `Texts<V>` for a
    // whole family says so. Not where the family's Type names the argument, nor where the body states it of one list. `fill` may hand its list to a body that no one sees, which may
    // store there what the argument lends: that is none of the items either.
    [Theory]
    [InlineData("Texts<V>", "", "h = best(t@ref, page)", "")]
    [InlineData("Texts<V>", "", "fill(t@uniq, hs@uniq)", "")]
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
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.E{i}
            func best<L, V>(list: ref/L, page: V) -> V
                L is Texts<V>
                return page@move
            func fill<L, V>(list: uniq/L, into: uniq/Array<V>) -> ()
                L is Texts<V>
                ()
            func use<X>(x: X) -> () => ()
            func job<D>(d: ref/D, page: ref{w}/i32, y: uniq{origin w}/i32) -> ()
                D is Maker<ref{w}/i32>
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

    // The same where the list comes from a list of another family: its items name the first one's argument, `i`, and none names `j`. Each argument of the two has a position of its own in the list.
    [Theory]
    [InlineData("", "page", "y@follow@ref", "")]
    [InlineData("{w}", "y@follow@ref", "page", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AnItemNamesTheFamilyThatItsListComesFrom(string page, string first, string second, string records)
        => Assert.Equal(records, Records($$"""
            contract Listing
                associate Item
            contract Texts<V>: Listing
                Self.Item is V
            contract Inner<V>
                associate F{origin j} is Texts<V>
                func open(self: ref/Self, n: ref{origin j}/i32) -> Self.F{j}
            contract Maker
                associate E{origin i} is Inner<ref{i}/i32>
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.E{i}
            func best<L, V>(list: ref/L, page: V) -> V
                L is Texts<V>
                return page@move
            func use<X>(x: X) -> () => ()
            func job<D>(d: ref/D, page: ref{{page}}/i32, y: uniq{origin w}/i32) -> ()
                D is Maker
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
                func view(self: ref/Self, mark: ref{origin i}/i32) -> Self.View{i}
                func make(self: ref/Self, x: ref{origin i}/i32) -> Self.E{i}
                func add(self: uniq/Self, page: V) -> ()
            struct Widths {origin b}
                Self is Listing
                associate Listing.Item is i32
                public let text: ref{b}/i32
                public init(text: ref{b}/i32) => self.text = text
            struct Cursor<L> {origin at}
                L is Listing
                public var label: ref{at}/i32
                public var current: Option<ref{at}/L.(Listing).Item>
                public init(label: ref{at}/i32)
                    self.label = label
                    self.current = .None
            func start<L>(list: ref/L, page: ref{origin p}/i32) -> Cursor<L>{p}
                L is Listing
                return Cursor<L>.init(page)
            func titleOr<C>(c: ref/C, mark: ref/i32, page: ref{origin t}/i32) -> ref{t}/i32
                C is Catalogue<ref{t}/i32>
                return page
            func width<L>(list: ref/L, page: ref{origin v}/i32) -> bool
                L is Listing
                L.(Listing).Item is (ref{static}/i32, ref{v}/i32)
                return page@follow == 1
            func use<X>(x: X) -> () => ()
            func job<C>(c: uniq/C, page: ref{w}/i32, y: uniq{origin w}/i32) -> ()
                C is Catalogue<ref{w}/i32>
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

    // SPEC 8.2.3, 15.6.4 (PLAN G4178): an item whose subject an identity makes a declared Type is what that Type states, and no body knows it better: Kv's is its first Type argument. Before the
    // rule read the subject so, the first row had a record.
    [Theory]
    [InlineData("Q, @H", "")]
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
                func mk<S, Q, Z>(self: ref/Self, e: E) -> S
                    Z is {{Kv("Self")}}
                    S is Z.(Src).Item
            func see<V>(v: V) -> () => ()
            func mid<X, S, Q, Z>(x: X, m: uniq{origin a}/Array<i32>) -> ()
                X is Give<ref{a}/Array<i32>>
                Z is {{Kv("X.(Give<ref{a}/Array<i32>>)")}}
                S is Z.(Src).Item
                let e: ref{a}/Array<i32> = m@follow@ref
                let r = x.mk<S, Q, Z>(e)
                m@follow = []
                see(r@move)
            public func main() => ()

            """));
    }

    // A requirement is asked for a key of a bag that the caller knows: the item is no projection there, but the key's Type, so this rule tells nothing (PLAN G4341: an implementation may give back one of the
    // bag's all the same). With the result written as the item the caller is told.
    [Theory]
    [InlineData("Option<K>", "")]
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
            struct One<W>
                W is Copy
                Self is Bag<W>
                associate All is Run<W>
                public var v: W
                public init(v: W) => self.v = v
                public func has(self: ref/Self, x: ref/W) -> bool => true
            contract Ask<K>
                func count<S>(self: ref/Self, s: ref/S, key: K, old: Option<K>) -> {{result}}
                    S is Bag<K>
            func mid<Q>(q: Q, m: uniq{origin a}/i32, k: ref{a}/i32) -> ()
                Q is Ask<ref{a}/i32>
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
                func lock(self: uniq{origin a}/Self) -> Self.Guard{a}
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
            func give<F, T>(t: ref{origin q}/T, f: ref/F) -> ref{q}/i32
                F is Callable<(ref/T) -> ref/i32>
                return f(t)
            func f<C>(c: C) -> i32
                C is UniqIterable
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
    [InlineData("V is Copy\n    ", "let u = id(a@uniq)\n    u@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("V is Copy\n    ", "let t = (id(a@uniq), 1)\n    t.0@follow = k", "ComparisonLoanConflict_Kd y@follow = 5")]
    [InlineData("V is Copy\n    ", "let u = id(b@uniq)\n    u@follow = k", "")]
    [InlineData("V is Copy\n    ", "let u = id(a@uniq)\n    if c\n        u@follow = k\n        return", "")]
    [InlineData("", "let u = id(a@uniq)\n    if c\n        u@follow = k@move\n        see(a@ref)\n        return\n    do\n        let gone = k@move\n    u@follow = b@move", "")]
    [InlineData("", "let u = id(a@uniq)\n    if c\n        u@follow = b@move\n        see(a@ref)\n        return\n    u@follow = k@move", "ComparisonLoanConflict_Kd y@follow = 5")]
    public void AStoreGoesToAllThatItsStorageLeadsToByThen(string premise, string store, string records)
        => Assert.Equal(records, Records($$"""
            func id<T>(x: uniq{origin s}/T) -> uniq{s}/T => x
            func g<V>(h: (uniq{w}/i32) -> V, y: uniq{origin w}/i32, o: V, q: V, see: (ref/V) -> (), c: bool) -> ()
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
            func id<T>(x: uniq{origin s}/T) -> uniq{s}/T => x
            func g(y: uniq{origin w}/i32, c: bool) -> i32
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
            func id<T>(x: uniq{origin s}/T) -> uniq{s}/T => x
            func halves<T>(x: uniq{origin s}/(T, T)) -> (uniq{s}/T, uniq{s}/T) => (x@follow.0@uniq, x@follow.1@uniq)
            func g(y: uniq{origin w}/i32, c: bool) -> i32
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
            func use<T>(b: uniq{origin w}/Array<i32>, h: uniq{origin y}/T, lend: (uniq{y}/T) -> uniq{y}/ref{w}/i32, e: ref{w}/i32)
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
    [InlineData("contract Store<K>\n    associate View{origin a}\n    func find(self: ref{origin a}/Self, key: ref/K) -> Option<Self.View{a}>\nfunc has<S, K, U>(s: ref/S, key: ref/K, other: U) -> U\n    S is Store<K>\n    match s.find(key)\n        .Some(let v) => return other@move\n        .None => return other@move\nfunc run<S>(s: ref/S, y: uniq{origin v}/Array<i32>) -> i32\n    S is Store<ref{v}/i32>\n    let z = 2\n    let k: ref{v}/i32 = y@follow[0]@ref\n    let r = has(s, k@ref, z@ref)\n    y@follow = []\n    return r@follow\n", "")]
    [InlineData("contract Gp\n    associate Pl{origin a}\n    func give(self: ref{origin a}/Self) -> Self.Pl{a}\ncontract Vw<F, U>\n    F is Gp\n    func vw(self: ref/Self, i: ref{origin e}/i32, p: ref{origin d}/F.Pl{e}, u: U) -> ref{d}/i32\nfunc app<C, F, U>(c: ref/C, g: ref/F, t: ref{origin z}/i32, u: U) -> ref{z}/i32\n    F is Gp\n    C is Vw<F, U>\n    return t\nfunc run<C, F>(c: ref/C, g: ref/F, y: uniq{origin v}/Array<i32>) -> i32\n    F is Gp\n    C is Vw<F, ref{v}/i32>\n    let z = 2\n    let k: ref{v}/i32 = y@follow[0]@ref\n    let r = app(c, g, z@ref, k)\n    y@follow = []\n    return r@follow\n", "")]
    [InlineData("contract Gp\n    associate Pl{origin a}\n    func give(self: ref{origin a}/Self) -> Self.Pl{a}\ncontract Vw<F, U>\n    F is Gp\n    func vw(self: ref/Self, i: ref{origin e}/i32, p: ref{origin d}/F.Pl{e}, u: U) -> ref{d}/i32\nfunc app<C, F, U>(c: ref{origin q}/C, f: ref/F, i: ref{origin e}/i32, p: ref{q}/F.Pl{e}, u: U) -> ref{q}/i32\n    F is Gp\n    C is Vw<F, U>\n    return c.vw(i, p, u@move)\nfunc run<C, F>(c: ref{origin q}/C, f: ref/F, i: ref{origin e}/i32, p: ref{q}/F.Pl{e}, y: uniq{origin v}/Array<i32>) -> i32\n    F is Gp\n    C is Vw<F, ref{v}/i32>\n    let k: ref{v}/i32 = y@follow[0]@ref\n    let r = app(c, f, i, p, k)\n    y@follow = []\n    return r@follow\n", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("contract Gp\n    associate Pl{origin a}\n    func give(self: ref{origin a}/Self) -> Self.Pl{a}\ncontract Vw<F, T>\n    F is Gp\n    func vw(self: ref/Self, i: ref{origin e}/i32, p: ref{origin d}/F.Pl{e}, t: ref{origin f}/T) -> ref{d}/i32\n        f outlives d\nstruct Cc<F> {origin b}\n    F is Gp\n    Self is Vw<F, ref{b}/i32>\n    let l: ref{b}/i32\n    public init(l: ref{b}/i32) => self.l = l\n    public func vw(self: ref/Self, i: ref{origin e}/i32, p: ref{origin d}/F.Pl{e}, t: ref{origin f}/ref{b}/i32) -> ref{d}/i32\n        f outlives d\n        return t@follow\nfunc app<C, F, T, W>(c: ref/C, f: ref/F, t: ref/T, w: W) -> W\n    F is Gp\n    C is Vw<F, T>\n    return w@move\nfunc run<F>(c: ref/Cc<F>{origin v}, f: ref/F, y: uniq{v}/Array<i32>) -> i32\n    F is Gp\n    let z = 2\n    let k: ref{v}/i32 = y@follow[0]@ref\n    let r = app(c, f, k@ref, z@ref)\n    y@follow = []\n    return r@follow\n", "")]
    public void AHiddenPartThatTheSignatureChoosesLetsItsGroupTake(string program, string records)
        => Assert.Equal(records, Records(program + "public func main() => ()\n"));

    // The same where the callable gives its result or may write at such a part or below one, beside each program the same one that reads what nothing came to. The
    // last three: a part that names one chosen Origin twice (`F.Pr{e, e}`) is no part that has two different ones there; one that names two may be each.
    [Theory]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, p: Option<ref{origin d}/F.Pl{e}>, u: U) -> ref{d}/i32", "f: ref/F, i: ref{origin e}/i32, p: Option<ref{origin q}/F.Pl{e}>, u: U", "ref{q}/i32", "return c.vw(i, p, u@move)", "let r = app(c, f, i, p, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, p: Option<ref{origin d}/F.Pl{e}>, u: U) -> ref{d}/i32", "f: ref/F, i: ref{origin e}/i32, p: Option<ref{origin q}/F.Pl{e}>, u: U", "ref{q}/i32", "return c.vw(i, p, u@move)", "let r = app(c, f, i, p, k)", "h@follow", "")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, p: Option<ref{origin d}/F.Pl{e}>, u: U) -> ref{d}/i32", "f: ref{origin q}/F, i: ref{q}/i32, u: U", "ref{q}/i32", "return c.vw(i, .None, u@move)", "let r = app(c, f, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, h: ref{origin d}/i32, u: U) -> (Option<ref{d}/F.Pl{e}>, ref{d}/i32)", "f: ref/F, i: ref{origin e}/i32, h: ref{origin q}/i32, u: U", "(Option<ref{q}/F.Pl{e}>, ref{q}/i32)", "return c.vw(i, h, u@move)", "let r = app(c, f, i, h, k).1", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, p: Option<ref{origin d}/F.Pl{e}>, u: U, o: uniq/ref{d}/i32) -> ()", "f: ref/F, i: ref{origin e}/i32, p: Option<ref{origin q}/F.Pl{e}>, u: U, o: uniq/ref{q}/i32", "()", "c.vw(i, p, u@move, o)", "var r = h\n    app(c, f, i, p, k, r@uniq)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, u: U) -> Option<F.Pl{e}>", "f: ref/F, i: ref{origin e}/i32, u: U", "Option<F.Pl{e}>", "return c.vw(i, u@move)", "let r = app(c, f, i, k)", "f.num(i, r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, u: U) -> Option<F.Pl{e}>", "f: ref/F, i: ref{origin e}/i32, u: U", "Option<F.Pl{e}>", "return c.vw(i, u@move)", "let n = f.num(i, app(c, f, i, k))", "n", "")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, o: uniq/Option<F.Pl{e}>, u: U) -> ()", "f: ref/F, i: ref{origin e}/i32, o: uniq/Option<F.Pl{e}>, u: U", "()", "c.vw(i, o, u@move)", "var r: Option<F.Pl{e}> = .None\n    app(c, f, i, r@uniq, k)", "f.num(i, r@move)", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, o: uniq/Option<F.Pl{e}>, u: U) -> ()", "f: ref/F, i: ref{origin e}/i32, o: uniq/Option<F.Pl{e}>, u: U", "()", "c.vw(i, o, u@move)", "var r: Option<F.Pl{e}> = .None\n    app(c, f, i, r@uniq, k)\n    let n = f.num(i, r@move)", "n", "")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, p: Option<ref{origin d}/F.Pl{e}>, m: Option<ref{d}/F.Ql{e}>, u: U) -> ref{d}/i32", "f: ref/F, i: ref{origin e}/i32, p: Option<ref{origin q}/F.Pl{e}>, h: ref{q}/i32, u: U", "ref{q}/i32", "_ = c.vw(i, .None, .None, u@move)\n    return h", "let r = app(c, f, i, p, h, k)", "r@follow", "")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, p: Option<ref{origin d}/F.Pr{e, e}>, u: U) -> ref{d}/i32", "f: ref/F, i: ref{origin e}/i32, p: Option<ref{origin q}/F.Pr{e, q}>, h: ref{q}/i32, u: U", "ref{q}/i32", "_ = c.vw(i, .None, u@move)\n    return h", "let r = app(c, f, i, .None, h, k)", "r@follow", "")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, p: Option<ref{origin d}/F.Pr{e, e}>, u: U) -> ref{d}/i32", "f: ref/F, i: ref{origin e}/i32, p: Option<ref{origin q}/F.Pr{e, e}>, h: ref{q}/i32, u: U", "ref{q}/i32", "return c.vw(i, p, u@move)", "let r = app(c, f, i, .None, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("func vw(self: ref/Self, i: ref{origin e}/i32, j: ref{origin g}/i32, p: Option<ref{origin d}/F.Pr{e, g}>, u: U) -> ref{d}/i32", "f: ref/F, i: ref{origin e}/i32, p: Option<ref{origin q}/F.Pr{e, q}>, h: ref{q}/i32, u: U", "ref{q}/i32", "return c.vw(i, h, p, u@move)", "let r = app(c, f, i, .None, h, k)", "r@follow", "ComparisonLoanConflict_Kd y@follow = []")]
    public void AHiddenPartAtSomeChoiceLeadsToEachOneLikeIt(string requirement, string parameters, string result, string body, string call, string use, string records)
        => Assert.Equal(records, Records($$"""
            contract Gp
                associate Pl{origin a}
                associate Ql{origin a}
                associate Pr{origin a, origin c}
                func num(self: ref/Self, j: ref{origin a}/i32, x: Option<Self.Pl{a}>) -> i32
            contract Vw<F, U>
                F is Gp
                {{requirement}}
            func app<C, F, U>(c: ref/C, {{parameters}}) -> {{result}}
                F is Gp
                C is Vw<F, U>
                {{body}}
            func run<C, F>(c: ref/C, f: ref{origin q}/F, i: ref{origin e}/i32, p: Option<ref{q}/F.Pl{e}>, h: ref{q}/i32, y: uniq{origin v}/Array<i32>) -> i32
                F is Gp
                C is Vw<F, ref{v}/i32>
                let k: ref{v}/i32 = y@follow[0]@ref
                {{call}}
                y@follow = []
                return {{use}}
            public func main() => ()

            """));

    // SPEC 15.6, 15.6.4: a part that a Type stores at a meet takes only where a slot of the meet does: Two's stand past `ref` alone, whatever stands beside it. Out
    // stores Two at two meets, so those of Out's own slots are what the meet inside Two has for slots.
    [Theory]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nfunc app<T, V, U>(t: T, v: uniq{origin z}/V, u: U, f: ((T, uniq{z}/V), U) -> ()) -> T\n    T is Copy\n    let r = t\n    f((t, v), u@move)\n    return r\nfunc putt(o: (ref{origin c}/Two{a: origin qA, b: origin qB}, uniq{origin m}/ref{origin k}/i32), u: ref{qA and qB}/i32) => ()\nfunc g(two: ref{origin v}/Two{a: origin oA, b: origin oB}, y: uniq{origin w}/Array<i32>) -> i32\n    w outlives (oA and oB)\n    var h = two@follow.p\n    let k: ref{oA and oB}/i32 = y@follow[0]@ref\n    let r = app(two, h@uniq, k, putt)\n    y@follow = []\n    return r@follow.p@follow\npublic func main() => ()\n", "")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nstruct Out {origin a, origin b, origin c, origin d}\n    public var t: Two{a: a and b, b: c and d}\n    public init(t: Two{a: a and b, b: c and d})\n        self.t = t@move\nfunc put(o: uniq{origin z}/Out{a: origin qA, b: origin qB, c: origin qC, d: origin qD}, v: ref{qA and qB and qC and qD}/i32) => o@follow.t.r = v\nfunc on<T, E>(x: uniq/T, y: E, set: (uniq/T, E) -> ()) => set(x, y@move)\npublic func main()\n    var x: Array<i32> = [41, 42, 43]\n    let y = 2\n    let z = 3\n    var s = Out.init(Two.init(y@ref, z@ref))\n    on(s@uniq, x[0]@ref, put)\n    x = []\n    let r = s.t.r@follow\n", "ComparisonLoanConflict_Kd x = []")]
    [InlineData("struct Two {origin a, origin b}\n    public var p: ref{a}/i32\n    public var q: ref{b}/i32\n    public var r: ref{a and b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n        self.r = p\nstruct Out {origin a, origin b, origin c, origin d}\n    public var t: Two{a: a and b, b: c and d}\n    public init(t: Two{a: a and b, b: c and d})\n        self.t = t@move\nfunc app<T, V, U>(t: T, v: uniq{origin z}/V, u: U, f: ((T, uniq{z}/V), U) -> ()) -> T\n    T is Copy\n    let r = t\n    f((t, v), u@move)\n    return r\nfunc putt(o: (ref{origin c}/Out{a: origin qA, b: origin qB, c: origin qC, d: origin qD}, uniq{origin m}/ref{origin k}/i32), u: ref{qA and qB and qC and qD}/i32) => ()\nfunc g(two: ref{origin v}/Out{a: origin oA, b: origin oB, c: origin oC, d: origin oD}, y: uniq{origin w}/Array<i32>) -> i32\n    w outlives (oA and oB and oC and oD)\n    var h = two@follow.t.p\n    let k: ref{oA and oB and oC and oD}/i32 = y@follow[0]@ref\n    let r = app(two, h@uniq, k, putt)\n    y@follow = []\n    return r@follow.t.p@follow\npublic func main() => ()\n", "")]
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
                func pm(self: ref/Self, p: ref{origin d}/i32, t: ref{origin f}/T, u: ref{origin e}/U, k: K) -> ref{d}/i32
                    e outlives d
                    f outlives d
            func at<T, U, K, C>(c: ref/C, p: ref{origin q}/i32, t: ref{origin f}/T, u: ref{origin e}/U, k: K) -> ref{q}/i32
                C is Pm<T, U, K>
                e outlives q
                f outlives q
                return c.pm(p, t, u, k@move)
            func g<C>(c: ref/C, p: ref{origin v}/i32, a: ref{v}/ref{origin s}/i32, b: ref{v}/ref{origin t}/i32, y: uniq{origin w}/Array<i32>) -> i32
                C is Pm<ref{s}/i32, ref{t}/i32, ref{s and t}/i32>
                w outlives (s and t)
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
                func later(self: ref/Self, a: ref{origin g}/i32, b: ref{origin d}/i32) -> ref{d}/i32
                    g outlives d
            func pick<C>(c: ref/C, k: ref/i32, x: ref{origin q}/i32) -> ref{q}/i32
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
    [InlineData("Heads", "p: Option<ref{q}/F.Row>, ", "ComparisonLoanConflict_Kd y@follow = []")]
    public void WhatAPartOutlivesTheWholeDoesNot(string type, string whole, string records)
        => Assert.Equal(records, Records($$"""
            contract Cells
                associate Head
            contract Lay
                associate Row is Cells
            struct Heads<V> {origin d}
                V is Cells
                public let at: Option<ref{d}/V.Head>
                public init(at: Option<ref{d}/V.Head>) => self.at = at
            struct Deep<V> {origin d}
                V is Cells
                public let at: Heads<V>{d}
                public init(at: Heads<V>{d}) => self.at = at@move
            contract Vw<F, U>
                F is Lay
                func vw(self: ref/Self, s: Option<ref{origin d}/F.Row>, u: U) -> ref{d}/i32
            func app<C, F, U>(c: ref/C, f: ref/F, s: Option<{{type}}<F.Row>{origin q}>, {{whole}}h: ref{q}/i32, u: U) -> ref{q}/i32
                F is Lay
                C is Vw<F, U>
                let n = c.vw(.None, u@move)
                return h
            func run<C, F>(c: ref/C, f: ref/F, s: Option<{{type}}<F.Row>{origin q}>, {{whole}}h: ref{q}/i32, y: uniq{origin v}/Array<i32>) -> i32
                F is Lay
                C is Vw<F, ref{v}/i32>
                let k: ref{v}/i32 = y@follow[0]@ref
                let r = app(c, f, s@move, {{(whole.Length > 0 ? "p, " : string.Empty)}}h, k)
                y@follow = []
                return r@follow
            public func main() => ()

            """));

    // SPEC 15.6.4, 7.7.4 (DECISIONS Q130; PLAN G4099): a callable that the call gives, whose own contract is known, leaves nothing where one of the same signature that no one sees could leave
    // nothing: a Function value among its inputs, or in its result, keeps nothing and only hands on, and nothing stays past a shared layer. What its result names, what it may write and what a
    // closure keeps in its captures come out as before. A `title` that states that the note of a shelf with keys at `a` is a `ref{b}/i32` may give a key back
    // (DECISIONS Q174, Q175), one that does not state it gives none.
    [Theory]
    [InlineData("func app<T, S, F>(t: T, s: S, f: F, k: (T) -> ()) -> T\n    F is Callable<((T) -> (), S) -> ()>\n    f(k@move, s@move)\n    return t@move\nfunc nf(k: (ref{origin c}/i32) -> (), y: ref{c}/i32) -> () => k(y)\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(a@ref, b@ref, nf, show)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func timed<T, S, F>(t: T, s: S, work: F, done: (T) -> ()) -> T\n    F is Callable<((T) -> (), S) -> ()>\n    work(done@move, s@move)\n    return t@move\nfunc count(done: (ref{origin c}/i32) -> (), list: ref{c}/Array<i32>) -> () => done(list@follow[0]@ref)\nfunc note(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let name = 1\n    var list: Array<i32> = [2, 3]\n    let r = timed(name@ref, list@ref, count, note)", "list = [4]", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func timed<T, S, F>(t: T, s: S, work: F, done: (T) -> T) -> T\n    F is Callable<((T) -> T, S) -> T>\n    return work(done@move, s@move)\nfunc count(done: (ref{origin c}/i32) -> ref{c}/i32, list: ref{c}/Array<i32>) -> ref{c}/i32 => done(list@follow[0]@ref)\nfunc line(x: ref{origin c}/i32) -> ref{c}/i32\n    Console.writeLine(\"\\(x@follow)\")\n    return x\npublic func main()\n    let name = 1\n    var list: Array<i32> = [2, 3]\n    let r = timed(name@ref, list@ref, count, line)", "list = [4]", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, S, F>(t: T, k: (T) -> (), s: S, f: ref/F) -> T\n    F is Callable<ref, ((T) -> (), S) -> ()>\n    f(k@move, s@move)\n    return t@move\nfunc nf(k: (ref{origin c}/i32) -> (), y: ref{c}/i32) -> () => k(y)\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    let h = nf\n    let r = app(a@ref, show, b@ref, h@ref)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func app<T, S, F>(t: T, k: uniq/((T) -> ()), s: S, f: F) -> T\n    F is Callable<(uniq/((T) -> ()), S) -> ()>\n    f(k, s@move)\n    return t@move\nfunc nf(k: uniq/((ref{origin c}/i32) -> ()), y: ref{c}/i32) -> ()\n    k@follow(y)\n    k@follow = func (x: ref{c}/i32) -> () => ()\nfunc see(x: ref/i32) -> () => ()\npublic func main()\n    let a = 1\n    var b = 2\n    var k: (ref{origin z}/i32) -> () = see\n    let r = app(a@ref, k@uniq, b@ref, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func app<T, S, F>(t: T, k: uniq/T, s: S, f: F) -> T\n    F is Callable<(uniq/T, S) -> ()>\n    f(k, s@move)\n    return t@move\nfunc step(k: uniq/ref{origin c}/i32, y: ref{c}/i32) -> ()\n    k@follow = y\nfunc see(x: ref/i32) -> () => ()\npublic func main()\n    let a = 1\n    var b = 2\n    var k: ref{origin z}/i32 = a@ref\n    let r = app(a@ref, k@uniq, b@ref, step)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, S, F>(t: T, s: S, u: S, f: F) -> T\n    F is Callable<(S) -> (() -> T)>\n    let g = f(s@move)\n    return g()\ngroup G\n    public let one: i32 = 1\nfunc make(y: ref{origin c}/i32) -> (() -> ref{c}/i32) => func () -> ref{static}/i32 => G.one@ref\npublic func main()\n    let a = 1\n    let c = 7\n    var b = 2\n    let r = app(a@ref, c@ref, b@ref, make)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func app<T, S, F>(t: T, s: S, u: S, f: F) -> T\n    F is Callable<(S) -> ((S) -> T)>\n    let g = f(s@move)\n    return g(u@move)\ngroup G\n    public let one: i32 = 1\nfunc make(y: ref{origin c}/i32) -> ((ref{c}/i32) -> ref{c}/i32) => func (x: ref{c}/i32) -> ref{c}/i32 => x\npublic func main()\n    let a = 1\n    let c = 7\n    var b = 2\n    let r = app(a@ref, c@ref, b@ref, make)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<V, S, F>(v: uniq/V, s: S, f: F) -> ()\n    F is Callable<(S) -> ((uniq/V) -> ())>\n    f(s@move)(v)\nfunc mk(y: ref{origin c}/i32) -> ((uniq/ref{c}/i32) -> ()) => func (o: uniq/ref{c}/i32) -> () => ()\npublic func main()\n    let a = 1\n    var b = 2\n    var r = a@ref\n    app(r@uniq, b@ref, mk)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func app<V, S, F>(v: uniq/V, s: S, t: S, f: F) -> ()\n    F is Callable<(S) -> ((S, uniq/V) -> ())>\n    let g = f(s@move)\n    g(t@move, v)\nfunc mk(y: ref{origin c}/i32) -> ((ref{c}/i32, uniq/ref{c}/i32) -> ()) => func (x: ref{c}/i32, o: uniq/ref{c}/i32) -> () => o@follow = x\npublic func main()\n    let a = 1\n    var b = 2\n    var r = a@ref\n    app(r@uniq, a@ref, b@ref, mk)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, S, F>(t: T, s: S, f: uniq/F, k: (T) -> ()) -> T\n    F is Callable<uniq, ((T) -> (), S) -> ()>\n    f(k@move, s@move)\n    return t@move\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    var r: ref{origin z}/i32 = a@ref\n    var note = func [r@uniq] (k: (ref{z}/i32) -> (), x: ref{z}/i32) -> () => r@follow = x\n    let t = app(a@ref, b@ref, note@uniq, show)", "b = 3", "Console.writeLine(\"\\(t@follow)\")", false)]
    [InlineData("func app<T, S, F>(t: T, s: S, f: uniq/F, k: (T) -> ()) -> T\n    F is Callable<uniq, ((T) -> (), S) -> ()>\n    f(k@move, s@move)\n    return t@move\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    var r: ref{origin z}/i32 = a@ref\n    var note = func [r@uniq] (k: (ref{z}/i32) -> (), x: ref{z}/i32) -> () => r@follow = x\n    let t = app(a@ref, b@ref, note@uniq, show)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<V, S, F>(s: S, f: uniq/F, k: (S, uniq/V) -> ()) -> ()\n    F is Callable<uniq, ((S, uniq/V) -> (), S) -> ()>\n    f(k@move, s@move)\nfunc put(x: ref{origin e}/i32, o: uniq/ref{e}/i32) -> () => o@follow = x\nfunc show(x: ref/i32) -> () => Console.writeLine(\"\\(x@follow)\")\npublic func main()\n    let a = 1\n    var b = 2\n    var r: ref{origin z}/i32 = a@ref\n    var note = func [r@uniq] (k: (ref{z}/i32, uniq/ref{z}/i32) -> (), x: ref{z}/i32) -> () => k(x, r)\n    app(b@ref, note@uniq, put)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, U, S, F>(s: S, k: (T) -> U, f: F) -> U\n    F is Callable<((T) -> U, S) -> U>\n    return f(k@move, s@move)\nfunc nf(k: (ref{origin c}/i32) -> ref{origin d}/i32, y: ref{c}/i32) -> ref{d}/i32 => k(y)\nfunc id(x: ref{origin e}/i32) -> ref{e}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(b@ref, id, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, V, S, F>(s: S, v: uniq/V, k: (T, uniq/V) -> (), f: uniq/F) -> ()\n    F is Callable<uniq, ((T, uniq/V) -> (), S, uniq/V) -> ()>\n    f(k@move, s@move, v)\nfunc nf(k: (ref{origin c}/i32, uniq/ref{origin d}/i32) -> (), y: ref{c}/i32, o: uniq/ref{d}/i32) -> () => k(y, o)\nfunc put(x: ref{origin e}/i32, o: uniq/ref{e}/i32) -> () => o@follow = x\npublic func main()\n    let a = 1\n    var b = 2\n    var r = a@ref\n    var h = nf\n    app(b@ref, r@uniq, put, h@uniq)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, U, S, F>(s: S, g: (T) -> U, k: (T, (T) -> U) -> U, f: F) -> U\n    F is Callable<((T, (T) -> U) -> U, S, (T) -> U) -> U>\n    return f(k@move, s@move, g@move)\nfunc nf(k: (ref{origin c}/i32, (ref{c}/i32) -> ref{origin d}/i32) -> ref{d}/i32, y: ref{c}/i32, g: (ref{c}/i32) -> ref{d}/i32) -> ref{d}/i32 => k(y, g@move)\nfunc call(x: ref{origin c}/i32, g: (ref{c}/i32) -> ref{origin d}/i32) -> ref{d}/i32 => g(x)\nfunc id(x: ref{origin e}/i32) -> ref{e}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(b@ref, id, call, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("struct Box {origin a}\n    public var at: ref{a}/i32\n    public init(at: ref{a}/i32) => self.at = at\n    public func slot(self: uniq/Self) -> uniq{self}/ref{a}/i32 => self.at@uniq\nfunc app<X, T, S, F>(x: X, s: S, k: (X) -> T, f: F) -> ()\n    F is Callable<((X) -> T, X, S) -> ()>\n    f(k@move, x@move, s@move)\nfunc nf(k: (uniq{origin u}/Box{origin c}) -> uniq{u}/ref{c}/i32, x: uniq{u}/Box{c}, y: ref{c}/i32) -> () => k(x)@follow = y\nfunc proj(x: uniq{origin u}/Box{origin c}) -> uniq{u}/ref{c}/i32 => x.slot()\npublic func main()\n    let a = 1\n    var b = 2\n    var box = Box.init(a@ref)\n    app(box@uniq, b@ref, proj, nf)", "b = 3", "Console.writeLine(\"\\(box.at@follow)\")", true)]
    [InlineData("contract Turn<U>\n    func turn(self: Self) -> U\nstruct Cell {origin c}\n    Self is Turn<ref{c}/i32>\n    public let at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func turn(self: Self) -> ref{c}/i32 => self.at\nfunc app<T, U, S, F>(s: S, f: F) -> U\n    F is Callable<((T) -> U, S) -> U>\n    T is Turn<U>\n    return f(func (x: T) -> U => x@move.turn(), s@move)\nfunc nf(k: (Cell{origin c}) -> ref{origin d}/i32, y: ref{c}/i32) -> ref{d}/i32 => k(Cell.init(y))\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(b@ref, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<T, U, S, F>(s: S, k: (T) -> U, f: F) -> U\n    F is Callable<((T) -> U, S) -> U>\n    return f(k@move, s@move)\nfunc mid<T, U, S, F>(s: S, k: (T) -> U, f: F) -> U\n    F is Callable<((T) -> U, S) -> U>\n    return app<T, U, S, F>(s@move, k@move, f@move)\nfunc nf(k: (ref{origin c}/i32) -> ref{origin d}/i32, y: ref{c}/i32) -> ref{d}/i32 => k(y)\nfunc id(x: ref{origin e}/i32) -> ref{e}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = mid(b@ref, id, nf)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func app<U, S, F>(like: ref/U, s: S, f: F) -> U\n    F is Callable<(S) -> ((S) -> U)>\n    S is Copy\n    return f(s)(s)\nfunc mk(y: ref{origin c}/i32) -> ((ref{c}/i32) -> ref{c}/i32) => func (x: ref{c}/i32) -> ref{c}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let r = app(a@ref@ref, b@ref, mk)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func go(key: uniq{origin a}/i32, name: ref{origin b}/i32) -> ()\n    a outlives b\n    let row: Row{a: a, b: b} = Row.init()\n    show(row@ref, key, name)\npublic func main()\n    var key = 2\n    let name = 1\n    go(key@uniq, name@ref)\ncontract Shelf<K>\n    associate Note\n    func find(self: ref/Self, key: K, name: ref{origin u}/i32, last: ref/Option<Self.(Shelf<K>).Note>) -> ref{u}/i32\n        K is Copy\ncontract NoteShelf<K, T>: Shelf<K>\n    Self.(Shelf<K>).Note is T\nstruct Row {origin a, origin b}\n    a outlives b\n    Self is Shelf<ref{a}/i32>\n    Self is NoteShelf<ref{a}/i32, ref{b}/i32>\n    associate Shelf<ref{a}/i32>.Note is ref{b}/i32\n    let one: Option<(ref{a}/i32, ref{b}/i32)> = .None\n    public init() => ()\n    public func find(self: ref/Self, key: ref{a}/i32, name: ref{origin u}/i32, last: ref/Option<ref{b}/i32>) -> ref{u}/i32 => name\nfunc title<S>(s: ref/S, key: ref{origin a}/i32, name: ref{origin b}/i32) -> ref{b}/i32\n    S is NoteShelf<ref{a}/i32, ref{b}/i32>\n    let last: Option<ref{b}/i32> = .None\n    return s.find(key, name, last@ref)\nfunc show<S>(s: ref/S, key: uniq{origin a}/i32, name: ref{origin b}/i32) -> ()\n    S is NoteShelf<ref{a}/i32, ref{b}/i32>\n    let r = title(s, key@follow@ref, name)", "key@follow = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func go(key: uniq{origin a}/i32, name: ref{origin b}/i32) -> ()\n    a outlives b\n    let row: Row{a: a, b: b} = Row.init()\n    show(row@ref, key, name)\npublic func main()\n    var key = 2\n    let name = 1\n    go(key@uniq, name@ref)\ncontract Shelf<K>\n    associate Note\n    func find(self: ref/Self, key: K, name: ref{origin u}/i32, last: ref/Option<Self.(Shelf<K>).Note>) -> ref{u}/i32\n        K is Copy\ncontract NoteShelf<K, T>: Shelf<K>\n    Self.(Shelf<K>).Note is T\nstruct Row {origin a, origin b}\n    a outlives b\n    Self is Shelf<ref{a}/i32>\n    Self is NoteShelf<ref{a}/i32, ref{b}/i32>\n    associate Shelf<ref{a}/i32>.Note is ref{b}/i32\n    let one: Option<(ref{a}/i32, ref{b}/i32)> = .None\n    public init() => ()\n    public func find(self: ref/Self, key: ref{a}/i32, name: ref{origin u}/i32, last: ref/Option<ref{b}/i32>) -> ref{u}/i32 => name\nfunc title<S>(s: ref/S, key: ref{origin a}/i32, name: ref{origin b}/i32) -> ref{b}/i32\n    S is Shelf<ref{a}/i32>\n    let last: Option<S.(Shelf<ref{a}/i32>).Note> = .None\n    return s.find(key, name, last@ref)\nfunc show<S>(s: ref/S, key: uniq{origin a}/i32, name: ref{origin b}/i32) -> ()\n    S is NoteShelf<ref{a}/i32, ref{b}/i32>\n    let r = title(s, key@follow@ref, name)", "key@follow = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("func go(key: uniq{origin a}/i32, name: ref{origin b}/i32) -> ()\n    a outlives b\n    let row: Row{a: a, b: b} = Row.init()\n    show(row@ref, key, name)\npublic func main()\n    var key = 2\n    let name = 1\n    go(key@uniq, name@ref)\ncontract Shelf<K>\n    associate Note\n    func find(self: ref/Self, key: K, name: ref{origin u}/i32, last: ref/Option<Self.(Shelf<K>).Note>) -> Self.(Shelf<K>).Note\n        K is Copy\ncontract NoteShelf<K, T>: Shelf<K>\n    Self.(Shelf<K>).Note is T\nstruct Row {origin a, origin b}\n    a outlives b\n    Self is Shelf<ref{a}/i32>\n    Self is NoteShelf<ref{a}/i32, ref{b}/i32>\n    associate Shelf<ref{a}/i32>.Note is ref{b}/i32\n    let one: Option<(ref{a}/i32, ref{b}/i32)> = .None\n    public init() => ()\n    public func find(self: ref/Self, key: ref{a}/i32, name: ref{origin u}/i32, last: ref/Option<ref{b}/i32>) -> ref{b}/i32 => key\nfunc title<S>(s: ref/S, key: ref{origin a}/i32, name: ref{origin b}/i32) -> ref{b}/i32\n    S is NoteShelf<ref{a}/i32, ref{b}/i32>\n    let last: Option<ref{b}/i32> = .None\n    return s.find(key, name, last@ref)\nfunc show<S>(s: ref/S, key: uniq{origin a}/i32, name: ref{origin b}/i32) -> ()\n    S is NoteShelf<ref{a}/i32, ref{b}/i32>\n    let r = title(s, key@follow@ref, name)", "key@follow = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("public func main() => ()\ncontract H\n    associate N\n    associate I\ncontract C<V>: H\n    Self.(H).N is V\ncontract D<V>: H\n    Self.(H).N is V\ncontract P<A, B>: H\n    Self.(H).I is C<A>\n    Self.(H).I.(H).I is C<A>\n    Self.(H).I.(H).I is D<B>\nstruct Inner<V>\n    Self is C<V>\n    Self is D<V>\n    associate N is V\n    associate I is i32\nstruct Middle<V>\n    Self is C<V>\n    associate N is V\n    associate I is Inner<V>\nstruct Outer<V>\n    Self is P<V, V>\n    associate N is V\n    associate I is Middle<V>\nstruct Slot<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc look<T, A, B>(x: ref/Slot<A>, y: B) -> ()\n    T is P<A, B>\n    return\nfunc call<F, A, B>(x: uniq/Slot<A>, y: B, see: F) -> ()\n    F is Callable<(ref/Slot<A>, B) -> ()>\n    see(x@follow@ref, y@move)\nfunc use<T, A>(s: uniq/Slot<A>, y: uniq{origin c}/i32)\n    T is P<A, ref{c}/i32>\n    call(s, y@follow@ref, look<T, A, ref{c}/i32>)", "y@follow = 5", "", false)]
    [InlineData("public func main() => ()\ncontract H\n    associate N\n    associate I\ncontract C<V>: H\n    Self.(H).N is V\ncontract D<V>: H\n    Self.(H).N is V\ncontract P<A, B>: H\n    Self.(H).I is C<A>\n    Self.(H).I.(H).I is C<A>\n    Self.(H).I.(H).I is D<B>\nstruct Inner<V>\n    Self is C<V>\n    Self is D<V>\n    associate N is V\n    associate I is i32\nstruct Middle<V>\n    Self is C<V>\n    associate N is V\n    associate I is Inner<V>\nstruct Outer<V>\n    Self is P<V, V>\n    associate N is V\n    associate I is Middle<V>\nstruct Slot<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc look<T, A, B>(x: uniq/Slot<A>, y: B) -> ()\n    T is P<A, B>\n    return\nfunc call<F, A, B>(x: uniq/Slot<A>, y: B, see: F) -> ()\n    F is Callable<(uniq/Slot<A>, B) -> ()>\n    see(x@follow@uniq, y@move)\nfunc use<T, A>(s: uniq/Slot<A>, y: uniq{origin c}/i32)\n    T is P<A, ref{c}/i32>\n    call(s, y@follow@ref, look<T, A, ref{c}/i32>)", "y@follow = 5", "", true)]
    [InlineData("contract C0<E>\n    func r0(self: uniq/Self, e: E) -> ()\n    func r1(self: uniq/Self, h: (E) -> ref{static}/i32) -> ()\nstruct Tab {origin c}\n    Self is C0<ref{c}/i32>\n    public var at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func r0(self: uniq/Self, e: ref{c}/i32) -> () => self.at = e\n    public func r1(self: uniq/Self, h: (ref{c}/i32) -> ref{static}/i32) -> () => _ = h(self.at)\nfunc g<T, K>(k: uniq/K, b: T) -> T\n    K is C0<T>\n    return b@move\npublic func main()\n    let a = 1\n    var b = 2\n    var t = Tab.init(b@ref)\n    let r = g(t@uniq, a@ref)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", false)]
    [InlineData("contract C0<E>\n    func r0(self: uniq/Self, e: E) -> ()\n    func r1(self: uniq/Self, h: (E) -> ref{static}/i32) -> ()\nstruct Tab {origin c}\n    Self is C0<ref{c}/i32>\n    public var at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func r0(self: uniq/Self, e: ref{c}/i32) -> () => self.at = e\n    public func r1(self: uniq/Self, h: (ref{c}/i32) -> ref{static}/i32) -> () => _ = h(self.at)\nfunc g<T, K>(k: uniq/K, b: T) -> ()\n    K is C0<T>\n    k.r0(b@move)\npublic func main()\n    let a = 1\n    var b = 2\n    var t = Tab.init(a@ref)\n    g(t@uniq, b@ref)", "b = 3", "Console.writeLine(\"\\(t.at@follow)\")", true)]
    [InlineData("contract Mid<X, R>\n    func mid(self: ref/Self) -> X\n    func end(self: ref/Self, x: X) -> R\nstruct Hold {origin c}\n    Self is Mid<ref{c}/i32, ref{c}/i32>\n    let at: ref{c}/i32\n    public init(at: ref{c}/i32) => self.at = at\n    public func mid(self: ref/Self) -> ref{c}/i32 => self.at\n    public func end(self: ref/Self, x: ref{c}/i32) -> ref{c}/i32 => x\nfunc g<S, X, R>(s: ref/S, n: ref/Option<X>, m: ref/Option<R>) -> R\n    S is Mid<X, R>\n    return s.end(s.mid())\npublic func main()\n    let a = 1\n    var b = 2\n    let n: Option<ref/i32> = .None\n    let h = Hold.init(b@ref)\n    let r = g(h@ref, n@ref, n@ref)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("func g<S, X, R, F, G>(s: S, n: ref/Option<X>, f: F, e: G) -> R\n    F is Callable<(S) -> X>\n    G is Callable<(X) -> R>\n    return e(f(s@move))\nfunc id(x: ref{origin e}/i32) -> ref{e}/i32 => x\npublic func main()\n    let a = 1\n    var b = 2\n    let n: Option<ref/i32> = .None\n    let r = g(b@ref, n@ref, id, id)", "b = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    [InlineData("public func main()\n    var b = 2\n    f(b@uniq, .None)\ncontract Src<R>\n    func get(self: ref/Self) -> R\nstruct V<F, R>\n    Self is Src<R> when F is Callable<ref, () -> R>\n    public var f: F\n    public var n: Option<R>\n    public init(f: F, n: Option<R>)\n        self.f = f@move\n        self.n = n@move\n    public func get(self: ref/Self) -> R \n        $abort(\"x\")\nstruct W<F, R>\n    Self is Src<R> when F is Src<R>\n    public var f: F\n    public var n: Option<R>\n    public init(f: F, n: Option<R>)\n        self.f = f@move\n        self.n = n@move\n    public func get(self: ref/Self) -> R \n        $abort(\"x\")\nfunc g<S, R>(s: ref/S, n: Option<R>) -> R\n    S is Src<R>\n    return s.get()\nfunc f(y: uniq{origin b}/i32, n: Option<ref{origin a}/i32>) -> ()\n    b outlives a\n    let y0: ref{b}/i32 = y@follow@ref\n    let h = func [y0] () -> ref{a}/i32 => y0\n    let w = W.init(V.init(h@move, n), n)\n    let r = g(w@ref, n)", "y@follow = 3", "Console.writeLine(\"\\(r@follow)\")", true)]
    public void AKnownCallableLeavesNoMoreThanItsSignatureLetsAny(string program, string write, string read, bool lent)
        => Assert.Equal(lent ? $"ComparisonLoanConflict_Kd {write}" : string.Empty, Records($"{program}\n    {write}\n    {read}\n"));

    // SPEC 15.6.4, 15.3.5 (PLAN G3404): `vw` may leave `k` at `q` only where it may write there. The variance of a slot joins its places, so a part that names it,
    // a signature or `obj/` makes it exclusive, but `S` itself is given by value and lends no more than a shared layer there; a `uniq/` that stands beside or
    // above, of the same Origin, is a way to write, and so is a raw layer that owns nothing, of a nested declaration too.
    [Theory]
    [InlineData("let at: ref{d}/V.Cell{d}", "Option<S<F.Row>{{origin {0}}}>", "")]
    [InlineData("let at: ref{d}/V.Cell{d}", "Option<uniq{{origin {0}}}/S<F.Row>{{{0}}}>", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/V.Cell{d}\n    let up: Option<uniq{d}/ref{d}/i32>", "Option<S<F.Row>{{origin {0}}}>", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let fn: (ref{d}/i32) -> ()", "S<F.Row>{{origin {0}}}", "")]
    [InlineData("let at: ref{d}/i32\n    let fn: (ref{d}/i32) -> ()\n    let up: Option<uniq{d}/ref{d}/i32>", "S<F.Row>{{origin {0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let p: raw/ref{d}/i32", "S<F.Row>{{origin {0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let cur: Cur<ref{d}/i32>", "S<F.Row>{{origin {0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    [InlineData("let at: ref{d}/i32\n    let cur: Cur<i32>", "S<F.Row>{{origin {0}}}", "")]
    [InlineData("let at: ref{d}/i32", "obj/S<F.Row>{{origin {0}}}", "")]
    [InlineData("let at: ref{d}/i32", "uniq{{origin {0}}}/obj/S<F.Row>{{{0}}}", "ComparisonLoanConflict_Kd y@follow = []")]
    public void ACallableWritesWhereOneWayIsWrittenThrough(string fields, string given, string records)
        => Assert.Equal(records, Records($$"""
            contract Cells
                associate Cell{origin a}
            contract Lay
                associate Row is Cells
            struct S<V> {origin d}
                V is Cells
                let row: Option<ref{d}/V>
                {{fields}}
            struct Cur<T>
                let p: raw/T
            contract Vw<F, U>
                F is Lay
                func vw(self: ref/Self, s: {{string.Format(given, "d")}}, p: Option<ref{d}/F.Row>, u: U) -> bool
            func app<C, F, U>(c: ref/C, f: ref/F, s: {{string.Format(given, "q")}}, p: Option<ref{q}/F.Row>, h: ref{q}/i32, u: U) -> ref{q}/i32
                F is Lay
                C is Vw<F, U>
                let n = c.vw(s@move, p@move, u@move)
                return h
            func run<C, F>(c: ref/C, f: ref/F, s: {{string.Format(given, "q")}}, p: Option<ref{q}/F.Row>, h: ref{q}/i32, y: uniq{origin v}/Array<i32>) -> i32
                F is Lay
                C is Vw<F, ref{v}/i32>
                let k: ref{v}/i32 = y@follow[0]@ref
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
            func f<T>(value: uniq{origin o}/i32, other: T) -> T
                T is Put<uniq{o}/i32>
                var v = value@move
                var s = other@move
                let child: uniq{o}/i32 = v
                let r = both<T, uniq{o}/i32>(s@uniq, child@move)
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
            func call<E>(x: {{layer}}/Cell{origin c}, y: E, set: ({{layer}}/Cell{c}, E) -> ()) -> ()
                set(x, y@move)
            func keep(x: uniq/Cell{origin c}, y: ref{c}/i32) => x@follow.r = y
            func look(x: ref/Cell{origin c}, y: ref{c}/i32) => ()
            func g(y: uniq{origin w}/i32, z: ref{origin c}/i32) -> i32
                w outlives c
                var cell: Cell{c} = Cell.init(z)
                call<ref{c}/i32>(cell@{{layer}}, y@follow@ref, {{given}})
                y@follow = 5
                return cell.r@follow
            public func main() => ()

            """));

    // SPEC 15.6: the signature of a Function Type in a Field is a place where a call may put a Loan past a shared layer only if it gives a value at an Origin of
    // the call: by its result, in a nested declaration too; what a callable inside it gives goes to the function called. Past `uniq` the Field `r` makes it one.
    [Theory]
    [InlineData("ref", "(ref{w}/i32) -> i32", "g(p: ref/i32) -> i32 => p@follow", "g", "")]
    [InlineData("ref", "(ref{w}/i32) -> ()", "g(p: ref/i32) -> () => ()", "g", "")]
    [InlineData("ref", "(ref{w}/i32) -> ref{w}/i32", "g(p: ref{origin q}/i32) -> ref{q}/i32 => p", "g", "")]
    [InlineData("ref", "((ref/ref{w}/i32) -> ref/ref{w}/i32, ref{w}/i32) -> ()", "g(p: (ref/ref{q}/i32) -> ref/ref{q}/i32, v: ref{origin q}/i32) -> () => ()", "g", "")]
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
            func same(p: ref{origin o}/ref{origin q}/i32) -> ref{o}/ref{q}/i32 => p
            func {{function}}
            func ask(t: {{layer}}{origin b}/Hold{origin a}, x: ref{a}/i32) -> i32 => x@follow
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
    [InlineData("(ref/T, ref/T) -> bool", "same(a: ref{origin q}/ref{origin p}/i32, b: ref{origin r}/ref{p}/i32) -> bool => a@follow@follow == b@follow@follow", "self.eq(self.item@ref, k)", "")]
    [InlineData("(ref/T) -> ref/T", "same(a: ref{origin q}/ref{origin p}/i32) -> ref{q}/ref{p}/i32 => a", "true", "ComparisonLoanConflict_Kd y = 5")]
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
            func ask<s/T>(t: s{origin b}/Hold{origin a}, x: ref{a}/i32) -> i32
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
    [InlineData("ref{origin a}/i32", "; ; 2:0 3:1; 0:0+ 1:1+", "1>0 2>0 3>0 3>1")]
    public void WhatASliceRetainsStandsInIt(string element, string positions, string edges)
    {
        var graph = CallGraph($"func f(v: Slice<{element}>{{origin k}})\n    _ = v[0..1]\n", static x => x is { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.RawSlice });
        Assert.Equal((positions, edges), (graph.Positions, graph.Edges));
    }

    // The same of a shared borrow of an array, whose own Origin is the borrow's.
    [Theory]
    [InlineData("ref{origin k}/Array<ref{origin a}/i32>")]
    [InlineData("ref{origin k}/[2 of ref{origin a}/i32]")]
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
    [InlineData("    var zs: [2 of ref{w}/i32] = [e, e]\n    let s = zs[1..]\n", "s[0]", "", "zs = [e, e]")]
    [InlineData("    let r = xs@ref\n    let last = func [r] () -> ref{w}/i32 => r[1..][0]\n", "last()", "", "xs = [e, e]")]
    [InlineData("    let s = xs[1..]\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    [InlineData("    let t = xs[..]\n    let s = t[1..]\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    [InlineData("    var zs: [2 of ref{w}/i32] = [e, e]\n    let s = zs[1..]\n", "s[0]", "show(s[0])", "zs = [e, e]")]
    [InlineData("    let r = xs@ref\n    let last = func [r] () => r[1..]\n    let s = last()\n", "s[0]", "show(s[0])", "xs = [e, e]")]
    public void ASliceOfARangeKeepsItsSequenceAndItsElementsDoNot(string slice, string element, string later, string write)
        => Assert.Equal(
            later.Length > 0 ? $"ComparisonLoanConflict_Kd {write}" : string.Empty,
            Records($"func show(x: ref/i32) => ()\nfunc f(e: ref{{origin w}}/i32)\n    var xs: Array<ref{{w}}/i32> = [e, e]\n{slice}    let v = {element}\n    {write}\n    show(v)\n{(later.Length > 0 ? $"    {later}\n" : string.Empty)}public func main() => ()\n"));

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
            func f(h: (ref{a}/i32) -> ref{a}/i32, x: uniq/Array<ref{origin a}/i32>, v: ref{a}/i32, d: Both, w: uniq/Met)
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
