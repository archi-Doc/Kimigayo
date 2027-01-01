// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A projection that a declaration stores counts for Loans as one more Type argument of it, the Type that it is at the value's Type (SPEC 15.3.5,
/// 15.6; PLAN G4072). The invalid programs have no `unsafe` in what they show and read a dead string before that; all are labelled from SPEC before any run.</summary>
public sealed partial class MirBorrowsTest
{
    private const string Opened = "    public func open(self: Self) -> C.Item\n        let me = self@move\n        return me.";

    private const string Made = "Desk<Fill{a: a, w: w, d: d}>.init(Fill{a: a, w: w, d: d}.init(lines), item)";

    private const string Columns = "contract Column<T>\n    associate Cursor\ncontract Left<T>: Column<T>\ncontract Right<T>: Column<T>\n" +
        "struct Table<L, R>\n    Self is Left<L>\n    associate Column<L>.Cursor is Option<L>\n    Self is Right<R>\n    associate Column<R>.Cursor is Option<R>\n";

    private const string Kinds = "    self.kind = kind@move\n        ";

    private const string PartTaken = "public func main()\n    let fallback = \"none \\(1)\"\n    var shown = fallback@ref\n    var lines = [fallback@ref]\n    let part = start(lines.slice(), shown@uniq).item.part@move\n" +
        "    lines = [fallback@ref]\n    take(part@move)\n    Console.writeLine(shown)\n";

    private const string PartStart = "func start {origin w} (lines: Slice<ref{w}/string>, item: uniq/ref{w}/string) -> ";

    private const string PartDesk = "struct Desk<T~ is Sub~, S is Sub>\n    let other: Option<S.(Sub).Part> = .None\n    public let item: Wrap<T>\n    public init(item: Wrap<T>) => self.item = item@move\n";

    private const string PartMade = PartStart + "Desk<MARK, Note> => Desk<MARK, Note>.init(Wrap<MARK>.init(item))\n";

    private const string RunHandler = "Console.writeLine(\"\\(handler.run(more@ref))\")";

    // `Fill` shows `w` behind a Slice alone, and `Desk` stores an exclusive reference to a `ref{w}`, in a Field of its own, in a nested declaration, in an Option or
    // in a payload: `given` ends while `shown`, which is read later, may hold it (6:9). The twin reads `shown` before that.
    [Theory]
    [InlineData("struct Desk<C>\n    C is Work\n    let kind: C\n    let item: C.Item\n    public init(kind: C, item: C.Item)\n    " + Kinds + "self.item = item@move\n" + Opened + "item@move\n", Made)]
    [InlineData("struct Desk<C>\n    C is Work\n    let item: C.Item\n    public init(kind: C, item: C.Item) => self.item = item@move\n" + Opened + "item@move\n", Made)]
    [InlineData("struct Desk<C>\n    C is Work\n    let kind: C\n    let item: Option<C.Item>\n    public init(kind: C, item: C.Item)\n    " + Kinds + "self.item = .Some(item@move)\n    public func open(self: Self) -> C.Item\n        let me = self@move\n        match me.item@move\n            .Some(let item) => return item@move\n            .None => $abort(\"no item\")\n", Made)]
    [InlineData("enum Desk<C>\n    C is Work\n    Open(C, C.Item)\n    Done(C)\n    public func open(self: Self) -> C.Item\n        match self@move\n            .Open(_, let item) => return item@move\n            .Done(_) => $abort(\"no item\")\n", "Desk<Fill{a: a, w: w, d: d}>.Open(Fill{a: a, w: w, d: d}.init(lines), item)")]
    [InlineData("struct Tray<T>\n    T is Work\n    public let item: T.Item\n    public init(item: T.Item) => self.item = item@move\nstruct Desk<C>\n    C is Work\n    let kind: C\n    let tray: Tray<C>\n    public init(kind: C, item: C.Item)\n    " + Kinds + "self.tray = Tray<C>.init(item@move)\n" + Opened + "tray.item@move\n", Made)]
    [InlineData("struct Shelf<T>\n    T is Work\n    let kind: T\n    public let item: T.Item\n    public init(kind: T, item: T.Item)\n    " + Kinds + "self.item = item@move\nstruct Desk<C>\n    C is Work\n    let shelf: Shelf<C>\n    public init(kind: C, item: C.Item) => self.shelf = Shelf<C>.init(kind@move, item@move)\n" + Opened + "shelf.item@move\n", Made)]
    [InlineData("struct Desk<C>\n    C is Work\n    let kind: C\n    public var item: Option<C.Item> = .None\n    public init(kind: C) => self.kind = kind@move\n    public func open(self: Self) -> C.Item\n        let me = self@move\n        match me.item@move\n            .Some(let item) => return item@move\n            .None => $abort(\"no item\")\nfunc put<C>(desk: Desk<C>, item: C.Item) -> Desk<C>\n    C is Work\n    var next = desk@move\n    next.item = .Some(item@move)\n    return next@move\n", "put(Desk<Fill{a: a, w: w, d: d}>.init(Fill{a: a, w: w, d: d}.init(lines)), item)")]
    public void AStoredProjectionMayBeWrittenWhateverItsSubjectShows(string holder, string made)
    {
        var declarations = $$"""
            contract Work
                associate Item
            struct Fill {origin a, origin w, origin d}
                Self is Work
                associate Work.Item is uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            {{holder}}func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> Desk<Fill{a: a, w: w, d: d}>
                return {{made}}
            """;
        Assert.Equal("6:9", Cells(WrittenLate("()", "Console.writeLine(shown)") + declarations));
        Assert.Equal(string.Empty, Cells(WrittenLate("Console.writeLine(shown)", "()") + declarations));
    }

    // SPEC 8.2.3, 23.1.2 (PLAN G2421): what `Tray` stores is `U.Label`, whose evidence is the identity of `C.Load` alone. `Desk` keeps it, also beside a method, a Field or
    // another part of the same Field that fails, which has its own record.
    [Theory]
    [InlineData("i32", "", "6:9", "")]
    [InlineData("Need<C>", "", "6:9; 46:5 UnprovenConstraint_Kd; 46:32 UnprovenConstraint_Kd; 47:77 UnprovenConstraint_Kd", "46:5 UnprovenConstraint_Kd; 46:32 UnprovenConstraint_Kd; 47:77 UnprovenConstraint_Kd")]
    [InlineData("C.(Named).Label", "", "6:9; 46:32 UnprovenConstraint_Kd; 47:60 UnprovenConstraint_Kd; 47:77 UnprovenConstraint_Kd", "46:32 UnprovenConstraint_Kd; 47:60 UnprovenConstraint_Kd; 47:77 UnprovenConstraint_Kd")]
    [InlineData("i32", "    public func odd<X>(self: ref/Self, x: ref/X.(Named).Label) -> i32\n        X is Named\n        return 0\n", "6:9", "")]
    [InlineData("i32", "    public func odd<X>(self: ref/Self, x: ref/X.(Named).Label) -> i32 => 0\n", "6:9; 51:47 UnprovenConstraint_Kd", "51:47 UnprovenConstraint_Kd")]
    [InlineData("i32", "    let other: Option<C.(Named).Label> = .None\n", "6:9; 51:5 DeclarationOrderWarning_Kd; 51:23 UnprovenConstraint_Kd", "51:5 DeclarationOrderWarning_Kd; 51:23 UnprovenConstraint_Kd")]
    public void AStoredProjectionIsKeptByAnIdentityAlone(string beside, string member, string late, string early)
    {
        var declarations = $$"""
            contract Named
                associate Label
            contract Carrier
                associate Load
            struct Box<T>
                public let one: T
                Self is Named when T is Named
                    associate Named.Label is T.(Named).Label
            struct Fill {origin a, origin w, origin d}
                Self is Named
                associate Named.Label is uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            struct Cart {origin a, origin w, origin d}
                Self is Carrier
                associate Carrier.Load is Box<Fill{a: a, w: w, d: d}>
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            struct Tray<T, U>
                T is Carrier
                T.(Carrier).Load is Named
                T.(Carrier).Load is Box<U>
                public let item: Box<U>.(Named).Label
                public init(item: Box<U>.(Named).Label) => self.item = item@move
            struct Need<X>
                X is Named
                public let held: Option<X>
            struct Pair<A, B>
                public let one: A
                public let two: Option<B> = .None
                public init(one: A) => self.one = one@move
            struct Desk<C, U>
                C is Carrier
                C.(Carrier).Load is Named
                C.(Carrier).Load is Box<U>
                let tray: Pair<Tray<C, U>, {{beside}}>
                public init(item: Box<U>.(Named).Label) => self.tray = Pair<Tray<C, U>, {{beside}}>.init(Tray<C, U>.init(item@move))
                public func open(self: Self) -> Box<U>.(Named).Label
                    let me = self@move
                    return me.tray.one.item@move
            {{member}}func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> Desk<Cart{a: a, w: w, d: d}, Fill{a: a, w: w, d: d}>
                return Desk<Cart{a: a, w: w, d: d}, Fill{a: a, w: w, d: d}>.init(item)

            """;
        Assert.Equal(late, Cells(WrittenLate("()", "Console.writeLine(shown)") + declarations));
        Assert.Equal(early, Cells(WrittenLate("Console.writeLine(shown)", "()") + declarations));
    }

    // Where no line says that `T` and `C` are `Work`, `C.Item` is no Type in `Desk`, which keeps none of it: the Fields have their records, and the use has none that rests on them (DECISIONS Q13). Where both say it, the use has its own.
    [Theory]
    [InlineData("", "", "", "21:22 UnprovenConstraint_Kd; 22:23 UnprovenConstraint_Kd", "21:22 UnprovenConstraint_Kd; 22:23 UnprovenConstraint_Kd")]
    [InlineData("", "", "    var other: Option<C.(Work).Other> = .None\n", "21:22 UnprovenConstraint_Kd; 22:23 UnprovenConstraint_Kd; 24:23 UnprovenConstraint_Kd", "21:22 UnprovenConstraint_Kd; 22:23 UnprovenConstraint_Kd; 24:23 UnprovenConstraint_Kd")]
    [InlineData("    T is Work\n", "    C is Work\n", "", "6:9", "")]
    [InlineData("    T is Work\n", "    C is Work\n", "    var other: Option<C.(Work).Other> = .None\n", "6:9", "")]
    public void AStoredProjectionIsKeptWhereItIsAType(string tray, string desk, string field, string late, string early)
    {
        var declarations = $$"""
            contract Work
                associate Item
                associate Other
            struct Fill {origin a, origin w, origin d}
                Self is Work
                associate Work.Item is uniq{a}/ref{w}/string
                associate Work.Other is i32
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            struct Tray<T>
            {{tray}}    public let item: T.(Work).Item
                public init(item: T.(Work).Item) => self.item = item@move
            struct Desk<C>
            {{desk}}{{field}}    let tray: Tray<C>
                public init(tray: Tray<C>) => self.tray = tray@move
                public func close(self: Self) -> Tray<C>
                    let me = self@move
                    return me.tray@move
            func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> Desk<Fill{a: a, w: w, d: d}>
                return Desk<Fill{a: a, w: w, d: d}>.init(Tray<Fill{a: a, w: w, d: d}>.init(item))

            """;
        string Written(string inside, string outside) => WrittenLate(inside, outside).Replace(".open()", ".close().item@move", StringComparison.Ordinal) + declarations;
        Assert.Equal(late, Cells(Written("()", "Console.writeLine(shown)")));
        Assert.Equal(early, Cells(Written("Console.writeLine(shown)", "()")));
    }

    // SPEC 8.2.3, 8.6.1 (PLAN G4270): the same where the label of the box is a projection of another Contract, or holds one: no line of `Desk` names `U.Tag`, but what `C.Load is Named` gives stores it.
    [Theory]
    [InlineData("T.(Tagged).Tag", "variable", "item")]
    [InlineData("(T.(Tagged).Tag, i32)", "variable.0", "(item, 1)")]
    public void AStoredProjectionOfAnotherContractIsKept(string label, string place, string made)
    {
        var program = WrittenLate("()", "Console.writeLine(shown)").Replace("variable@follow", place + "@follow", StringComparison.Ordinal) + $$"""
            contract Tagged
                associate Tag
            contract Named
                associate Label
            contract Carrier
                associate Load
            struct Box<T>
                public let one: T
                Self is Named when T is Tagged
                    associate Named.Label is {{label}}
            struct Fill {origin a, origin w, origin d}
                Self is Tagged
                associate Tagged.Tag is uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            struct Cart {origin a, origin w, origin d}
                Self is Carrier
                associate Carrier.Load is Box<Fill{a: a, w: w, d: d}>
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            struct Tray<T, U>
                T is Carrier
                T.(Carrier).Load is Named
                T.(Carrier).Load is Box<U>
                public let item: Box<U>.(Named).Label
                public init(item: Box<U>.(Named).Label) => self.item = item@move
            struct Desk<C, U>
                C is Carrier
                C.(Carrier).Load is Named
                C.(Carrier).Load is Box<U>
                let tray: Tray<C, U>
                public init(item: Box<U>.(Named).Label) => self.tray = Tray<C, U>.init(item@move)
                public func open(self: Self) -> Box<U>.(Named).Label
                    let me = self@move
                    return me.tray.item@move
            func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> Desk<Cart{a: a, w: w, d: d}, Fill{a: a, w: w, d: d}>
                return Desk<Cart{a: a, w: w, d: d}, Fill{a: a, w: w, d: d}>.init({{made}})

            """;
        Assert.Equal("6:9", Cells(program));
        Assert.Equal(string.Empty, Cells(program.Replace("= given@ref", "= fallback@ref", StringComparison.Ordinal)));
    }

    // SPEC 8.3.3, 8.5.2 (PLAN G4338): the same where the label is a wrapper over the tag. No line of a holder names `U.Tag.Part`, which the wrapper keeps, so none that it forgets has a record
    // for it: each keeps it, by a Field or a base clause, where the premises of the one below are proven. Where no holder says that the load is Named, each Type that asks it has its record.
    [Theory]
    [InlineData("Wrap<T.(Tagged).Tag>", "Wrap<MARK>.init(item)", "part", "Desk", "62:5; 62:16; 63:24; 64:37")]
    [InlineData("Wrap<Crate<T.(Tagged).Tag>>", "Wrap<Crate<MARK>>.init((item, 1))", "part.0", "Desk", "62:5; 62:16; 63:24; 64:37")]
    [InlineData("Peek<Numbered<T.(Tagged).Tag>>", "Peek<Numbered<MARK>>.init((1, item))", "first.1", "Desk", "62:5; 62:16; 63:24; 64:37")]
    [InlineData("Wrap<T.(Tagged).Tag>", "Wrap<MARK>.init(item)", "part", "Desk Hall", "62:5; 62:16; 63:24; 64:37; 72:37; 74:16")]
    [InlineData("Wrap<T.(Tagged).Tag>", "Wrap<MARK>.init(item)", "part", "Desk Hall House", "62:5; 62:16; 63:24; 64:37; 72:37; 74:16; 80:37; 82:16")]
    [InlineData("Wrap<T.(Tagged).Tag>", "Wrap<MARK>.init(item)", "part", "", "59:20; 62:49")]
    public void WhatAWrapperKeepsOfAStoredProjectionIsKept(string label, string made, string place, string holders, string forgotten)
    {
        const string Said = "    C.(Carrier).Load is Named\n";
        const string Tray = "Tray<C.(Carrier).Load>";
        var (declared, inner, value) = (string.Empty, Tray, $"Tray<Box<FILL>>.init({made})");
        foreach (var name in holders.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            declared += $"struct {name}<C, U>\n    C is Carrier\n{Said}    C.(Carrier).Load is Box<U>\n    let inner: {inner}\n    public init(inner: {inner}) => self.inner = inner@move\n" +
                $"    public func open(self: Self) -> {Tray}\n        let me = self@move\n        return me.inner@move{(inner == Tray ? string.Empty : ".open()")}\n";
            (inner, value) = ($"{name}<C, U>", $"{name}<CART, FILL>.init({value})");
        }

        if (holders.Length == 0)
        {
            declared = $"struct Desk<C, U>: {Tray}\n    C is Carrier\n{Said}    C.(Carrier).Load is Box<U>\n    public init(inner: {Tray}): base(inner.item@move) => ()\n";
            (inner, value) = ("Desk<C, U>", $"Desk<CART, FILL>.init({value})");
        }

        var program = (WrittenLate("()", "Console.writeLine(shown)").Replace(".open()", (holders.Length == 0 ? string.Empty : ".open()") + ".item@move", StringComparison.Ordinal)
            .Replace("variable@follow", $"variable.{place}@follow", StringComparison.Ordinal) + $$"""
            contract Sub
                associate Part
            contract Tagged
                associate Tag
            contract Named
                associate Label
            contract Carrier
                associate Load
            struct Wrap<X>
                X is Sub
                public let part: X.(Sub).Part
                public init(part: X.(Sub).Part) => self.part = part@move
            struct Crate<E>
                public let one: Option<E>
                Self is Sub when E is Sub
                    associate Sub.Part is (E.(Sub).Part, i32)
            struct Peek<X>
                X is Iterator
                public let first: X.(Iterator).Item
                public init(first: X.(Iterator).Item) => self.first = first@move
            struct Numbered<X>
                X is Iterator
                Self is Iterator
                associate Iterator.Item is (i32, X.(Iterator).Item)
                public func next(self: uniq/Self) -> Option<(i32, X.(Iterator).Item)> => .None
            struct Box<T>
                public let one: T
                Self is Named when T is Tagged, T.(Tagged).Tag is Sub, T.(Tagged).Tag is Iterator
                    associate Named.Label is {{label}}
            struct Mark {origin a, origin w, origin d}
                Self is Sub
                associate Sub.Part is uniq{a}/ref{w}/string
                Self is Iterator
                associate Iterator.Item is uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
                public func next(self: uniq/Self) -> Option<uniq{a}/ref{w}/string> => .None
            struct Fill {origin a, origin w, origin d}
                Self is Tagged
                associate Tagged.Tag is MARK
                let earlier: Slice<ref{w}/string>{d}
            struct Cart {origin a, origin w, origin d}
                Self is Carrier
                associate Carrier.Load is Box<FILL>
                let earlier: Slice<ref{w}/string>{d}
            open struct Tray<Q>
                Q is Named
                public let item: Q.(Named).Label
                public init(item: Q.(Named).Label) => self.item = item@move
            {{declared}}func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> {{inner.Replace("C, U", "CART, FILL", StringComparison.Ordinal)}}
                return {{value}}

            """).Replace("MARK", "Mark{a: a, w: w, d: d}", StringComparison.Ordinal).Replace("FILL", "Fill{a: a, w: w, d: d}", StringComparison.Ordinal).Replace("CART", "Cart{a: a, w: w, d: d}", StringComparison.Ordinal);
        var ended = program.Replace("= given@ref", "= fallback@ref", StringComparison.Ordinal);
        Assert.Equal("6:9", Cells(program));
        Assert.Equal(string.Empty, Cells(ended));
        Assert.Equal(forgotten, Cells(ended.Replace(Said, string.Empty, StringComparison.Ordinal)).Replace(" UnprovenConstraint_Kd", string.Empty, StringComparison.Ordinal));
    }

    // SPEC 8.2.3, 8.5.2 (DECISIONS R7-M923): `Box<E, F>` is `Answers<E>` and gives F, so what `Last<Box<T, U>>` keeps is U where the holder says `T is i32`. The holder reads it by its own premise and keeps what it is, also
    // what a base keeps or a base of a base: nobody forgot a line, and what is written there is seen. Fail-before (Q-1929): left out as no Type, for which both programs ended in an exception; by an identity at a borrow
    // (the last two rows) the first was accepted and read freed memory. The base of a base in the row before them (PLAN G4383) is older than that.
    [Theory]
    [InlineData("struct Hold<T, U>\n    T is i32\n    public let log: Last<Box<T, U>>\n    public init(log: Last<Box<T, U>>) => self.log = log@move\n", "Hold<i32, LENT>", "LOG", ".log.last")]
    [InlineData("struct Hold<T, U, S>\n    T is i32\n    S is Sub\n    let other: Option<S.(Sub).Part> = .None\n    public let log: Last<Box<T, U>>\n    public init(log: Last<Box<T, U>>) => self.log = log@move\n", "Hold<i32, LENT, Note>", "LOG", ".log.last")]
    [InlineData("struct Hold<T, U, V, S>\n    T is i32\n    S is Sub\n    let other: Option<S.(Sub).Part> = .None\n    let first: Option<V> = .None\n    public let log: Last<Box<T, U>>\n    public init(log: Last<Box<T, U>>) => self.log = log@move\n", "Hold<i32, LENT, uniq{a}/i32, Note>", "LOG", ".log.last")]
    [InlineData("struct Hold<U, S>\n    S is Sub\n    let other: Option<S.(Sub).Part> = .None\n    public let log: Last<Box<i32, U>>\n    public init(log: Last<Box<i32, U>>) => self.log = log@move\n", "Hold<LENT, Note>", "LOG", ".log.last")]
    [InlineData("struct Hold<T, U, S>\n    T is i32\n    S is Sub\n    let other: Option<S.(Sub).Part> = .None\n    public let log: Last<Box<T, U>>\n    public init(log: Last<Box<T, U>>) => self.log = log@move\nstruct Hall<T, U, S>\n    T is i32\n    S is Sub\n    public let hold: Hold<T, U, S>\n    public init(hold: Hold<T, U, S>) => self.hold = hold@move\n", "Hall<i32, LENT, Note>", "Hold<i32, LENT, Note>.init(LOG)", ".hold.log.last")]
    [InlineData("struct Hold<T, U>\n    T is i32\n    alias Log = Last<Box<T, U>>\n    public let log: Log\n    public init(log: Log) => self.log = log@move\n", "Hold<i32, LENT>", "LOG", ".log.last")]
    [InlineData("struct Hold<T, U>: Last<Box<T, U>>\n    T is i32\n    public init(last: U): base(last@move) => ()\n", "Hold<i32, LENT>", "item", ".last")]
    [InlineData("struct Hold<T, U>\n    T is i32\n    public let log: Last<Crate<T, U>>\n    public init(log: Last<Crate<T, U>>) => self.log = log@move\n", "Hold<i32, LENT>", "Last<Crate<i32, LENT>>.init(item)", ".log.last")]
    [InlineData("struct Hold<T, U>\n    T is i32\n    public let log: Deep<Box<T, Box<T, U>>>\n    public init(log: Deep<Box<T, Box<T, U>>>) => self.log = log@move\n", "Hold<i32, LENT>", "Deep<Box<i32, Box<i32, LENT>>>.init(item)", ".log.last")]
    [InlineData("open struct Keep<K>\n    public let last: K\n    public init(last: K) => self.last = last@move\nopen struct Mid<Q>: Keep<Q.(Answers<i32>).Reply>\n    Q is Answers<i32>\n    public init(last: Q.(Answers<i32>).Reply): base(last@move) => ()\nstruct Hold<T, U>: Mid<Box<T, U>>\n    T is i32\n    public init(last: U): base(last@move) => ()\n", "Hold<i32, LENT>", "item", ".last")]
    [InlineData("open struct Mid<T, U>: Last<Box<T, U>>\n    T is i32\n    public init(last: U): base(last@move) => ()\nstruct Hold<T, U>: Mid<T, U>\n    T is i32\n    public init(last: U): base(last@move) => ()\n", "Hold<i32, LENT>", "item", ".last")]
    [InlineData("struct Near<Q> {origin y}\n    Q is Answers<ref{y}/i32>\n    public let last: Q.(Answers<ref{y}/i32>).Reply\n    public init(last: Q.(Answers<ref{y}/i32>).Reply) => self.last = last@move\nstruct Hold<T, U> {origin x}\n    T is ref{x}/i32\n    public let log: Near<Box<T, U>>{x}\n    public init(log: Near<Box<T, U>>{x}) => self.log = log@move\n", "Hold<ref{d}/i32, LENT>{d}", "Near<Box<ref{d}/i32, LENT>>{d}.init(item)", ".log.last")]
    [InlineData("open struct Keep<K>\n    public let last: K\n    public init(last: K) => self.last = last@move\nopen struct Mid<Q> {origin y}: Keep<Q.(Answers<ref{y}/i32>).Reply>\n    Q is Answers<ref{y}/i32>\n    public init(last: Q.(Answers<ref{y}/i32>).Reply): base(last@move) => ()\nstruct Hold<T, U> {origin x}: Mid<Box<T, U>>{x}\n    T is ref{x}/i32\n    public init(last: U): base(last@move) => ()\n", "Hold<ref{d}/i32, LENT>{d}", "item", ".last")]
    public void APartThatADeclaredSubjectGivesIsKept(string holder, string whole, string made, string read)
    {
        var program = (WrittenLate("()", "Console.writeLine(shown)").Replace(".open()", read + "@move", StringComparison.Ordinal) + $$"""
            contract Sub
                associate Part
            contract Answers<A>
                associate Reply
            struct Note
                Self is Sub
                associate Sub.Part is i32
            open struct Last<Q>
                Q is Answers<i32>
                public let last: Q.(Answers<i32>).Reply
                public init(last: Q.(Answers<i32>).Reply) => self.last = last@move
            struct Deep<Q>
                Q is Answers<i32>
                Q.(Answers<i32>).Reply is Answers<i32>
                public let last: Q.(Answers<i32>).Reply.(Answers<i32>).Reply
                public init(last: Q.(Answers<i32>).Reply.(Answers<i32>).Reply) => self.last = last@move
            open struct Box<E, F>
                Self is Answers<E>
                associate Answers<E>.Reply is F
                public init() => ()
            struct Crate<E, F>: Box<E, F>
                public init(): base() => ()
            {{holder}}func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> {{whole}}
                return {{whole}}.init({{made}})

            """).Replace("LOG", "Last<Box<i32, LENT>>.init(item)", StringComparison.Ordinal).Replace("LENT", "uniq{a}/ref{w}/string", StringComparison.Ordinal);
        Assert.Equal("6:9", Cells(program));
        Assert.Equal(string.Empty, Cells(program.Replace("= given@ref", "= fallback@ref", StringComparison.Ordinal)));
    }

    // The same with the item behind a raw pointer that the desk keeps: what a stored projection has behind a raw layer counts as what a Field writes there.
    [Fact]
    public void AStoredProjectionMayBeWrittenBehindARawLayer()
    {
        const string declarations = """
            contract Work
                associate Item
                associate Store
                func keep(self: ref/Self, item: Item) -> Store
                /// - safety: `store` is one that `keep` gave, taken once.
                func take(self: ref/Self, store: Store) -> Item
            struct Fill {origin a, origin w, origin d}
                Self is Work
                associate Work.Item is uniq{a}/ref{w}/string
                associate Work.Store is raw/uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
                public func keep(self: ref/Self, item: uniq{self.a}/ref{self.w}/string) -> raw/uniq{self.a}/ref{self.w}/string
                    unsafe
                        let p = Raw.allocate<uniq{self.a}/ref{self.w}/string>(1)
                        Raw.initialize(p, item)
                        return p
                public func take(self: ref/Self, store: raw/uniq{self.a}/ref{self.w}/string) -> uniq{self.a}/ref{self.w}/string
                    unsafe
                        let item = (*store)@move
                        Raw.release(store)
                        return item
            struct Desk<C>
                C is Work
                let kind: C
                let item: C.Store
                public init(kind: C, item: C.Item)
                    self.item = kind.keep(item@move)
                    self.kind = kind@move
                public func open(self: Self) -> C.Item
                    let me = self@move
                    return me.kind.take(me.item@move)
            func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> Desk<Fill{a: a, w: w, d: d}>
                return Desk<Fill{a: a, w: w, d: d}>.init(Fill{a: a, w: w, d: d}.init(lines), item)
            """;
        Assert.Equal("6:9", Cells(WrittenLate("()", "Console.writeLine(shown)") + declarations));
        Assert.Equal(string.Empty, Cells(WrittenLate("Console.writeLine(shown)", "()") + declarations));
    }

    // `ByLine` names `w` only in the signature of a function that it keeps, and `Task` stores a `ref{w}`: the task carries the Loan of `given`, which ends
    // before the task is read (5:9). The twin has `given` live as long as the task.
    [Theory]
    [InlineData("    let check: C\n", "self.check = check@move")]
    [InlineData("", "()")]
    public void AStoredProjectionCarriesWhatItsSubjectNamesInASignature(string field, string set)
    {
        string Main(string scope, string indent) => $$"""
            public func main()
                let first = "first \(1)"
                var task = checkLine(first@ref)
                {{scope}}
                {{indent}}let given = "given \(2)"
                {{indent}}task = checkLine(given@ref)
                Console.writeLine(task.item@follow)
            contract Check
                associate Item
            struct ByLine {origin w}
                Self is Check
                associate Check.Item is ref{w}/string
                let isGood: (ref{w}/string) -> bool
                public init(isGood: (ref{w}/string) -> bool) => self.isGood = isGood@move
            struct Task<C>
                C is Check
            {{field}}    public let item: C.Item
                public init(check: C, item: C.Item)
                    {{set}}
                    self.item = item@move
            func isEmpty(line: ref/string) -> bool => line@follow == ""
            func checkLine(line: ref{origin w}/string) -> Task<ByLine{w}> => Task<ByLine{w}>.init(ByLine{w}.init(isEmpty), line)
            """;
        Assert.Equal("5:9", Cells(Main("do", "    ")));
        Assert.Equal(string.Empty, Cells(Main("()", string.Empty)));
    }

    // SPEC 23.1.2 (PLAN G4357; DECISIONS BU-102): what stands between two `~` is forgotten, in the declaration that stores the part, in one that it stores, around it or in none of them (`Box`). The part that it then has nothing for is in
    // no Loan: the record stands, with the one that is independent of it (11:13), and no other. Fail-before: an exception beside the record, or in its place where a Closure's body reads the part, and at the second row a false conflict (6:5).
    [Theory]
    [InlineData(PartTaken, PartDesk + PartMade, "31:12 UC; 31:22 UC; 32:23 UC", "")]
    [InlineData(PartTaken, "struct Desk<T~ is Sub~>\n    public let item: Wrap<T>\n    public init(item: Wrap<T>) => self.item = item@move\n" + PartStart + "Desk<MARK> => Desk<MARK>.init(Wrap<MARK>.init(item))\n", "30:12 UC; 30:22 UC; 31:23 UC", "")]
    [InlineData(PartTaken, "open struct Tray<Q is Sub>\n    public let item: Wrap<Q>\n    public init(item: Wrap<Q>) => self.item = item@move\nstruct Desk<T~ is Sub~, S is Sub>: Tray<T>\n    let other: Option<S.(Sub).Part> = .None\n    public init(item: Wrap<T>): base(item@move) => ()\n" + PartMade, "32:27 UC; 34:33 UC", "")]
    [InlineData(PartTaken, "struct Pack<X~ is Sub~>\n    public let part: X.(Sub).Part\n    public init(part: X.(Sub).Part) => self.part = part@move\nstruct Desk<T~ is Sub~, S is Sub>\n    let other: Option<S.(Sub).Part> = .None\n    public let item: Pack<T>\n    public init(item: Pack<T>) => self.item = item@move\n" + PartStart + "Desk<MARK, Note> => Desk<MARK, Note>.init(Pack<MARK>.init(item))\n", "30:22 UC; 31:23 UC", "")]
    [InlineData(PartTaken, "struct Hall<T~ is Sub~, S is Sub>\n    public struct Desk\n        let other: Option<S.(Sub).Part> = .None\n        public let item: Wrap<T>\n        public init(item: Wrap<T>) => self.item = item@move\n" + PartStart + "Hall<MARK, Note>.Desk => Hall<MARK, Note>.Desk.init(Wrap<MARK>.init(item))\n", "32:16 UC; 32:26 UC; 33:27 UC", "")]
    [InlineData(PartTaken, "contract Answers<A>\n    associate Reply\nstruct Last<Q is Answers<i32>>\n    public let part: Q.(Answers<i32>).Reply\nstruct Box<E, F>\n    Self is Answers<E>\n~    associate Answers<E>.Reply is F\n~struct Desk<T is i32, U, S is Sub>\n    let other: Option<S.(Sub).Part> = .None\n    public let item: Last<Box<T, U>>\n" + PartStart + "Desk<i32, uniq{item}/ref{w}/string, Note> => $abort(\"none\")\n", "34:5 AssociatedTypeInferenceFailed_Kd", "")]
    [InlineData(PartTaken + "    var n = 1\n    let r = n@uniq\n    let q = n\n    r@follow = q\n", PartDesk + PartMade, "11:13; 35:12 UC; 35:22 UC; 36:23 UC", "11:13")]
    [InlineData("public func main()\n    let desk = Desk<Stamp>.init(Wrap<Stamp>.init(.None))\n    match desk.item.part\n        .Some(let one) => Console.writeLine(one)\n        .None => ()\n", "struct Desk<T~ is Sub~>\n    public let item: Wrap<T>\n    public init(item: Wrap<T>) => self.item = item@move\n", "27:12 UC; 27:22 UC; 28:23 UC", "")]
    [InlineData("public func main()\n    let one = \"one \\(1)\"\n    let desk = run(one@ref, one@ref)\n    Console.writeLine(desk.item.part)\n", PartDesk + "func run(p: ref/string, q: ref/string) -> Desk<PIN, Note>\n    let count = 3\n    let build: (p: ref/string, q: ref/string) -> Desk<PIN, Note> = func [count] (p: ref/string, q: ref/string) -> Desk<PIN, Note> => Desk<PIN, Note>.init(Wrap<PIN>.init(q))\n    return build(p, q)\n", "27:12 UC; 27:22 UC; 28:23 UC", "")]
    public void APartThatAFailedDeclarationHasNothingForIsInNoLoan(string main, string declarations, string forgotten, string whole)
    {
        var parts = (main + $$"""
            func take<T>(value: T) => ()
            contract Sub
                associate Part
            struct Wrap<X is Sub>
                public let part: X.(Sub).Part
                public init(part: X.(Sub).Part) => self.part = part@move
            struct Note
                Self is Sub
                associate Sub.Part is i32
            struct Mark {origin a, origin w, origin d}
                Self is Sub
                associate Sub.Part is uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
            struct Pin {origin a, origin b}
                Self is Sub
                associate Sub.Part is ref{a}/string
                let lines: (ref{a}/string, ref{b}/string)
            struct Stamp
                Self is Sub
                associate Sub.Part is Option<ref{static}/string>
            {{declarations}}
            """).Replace("MARK", "Mark{a: item, w: w, d: lines.source}", StringComparison.Ordinal).Replace("PIN", "Pin{a: p and q, b: p}", StringComparison.Ordinal).Split('~');
        Assert.Equal(forgotten, Cells(string.Concat(parts.Where(static (_, i) => i % 2 == 0))).Replace("UnprovenConstraint_Kd", "UC", StringComparison.Ordinal));
        Assert.Equal(whole, Cells(string.Concat(parts)));
    }

    // SPEC 15.6 (PLAN G4406): a `Handler<X>` names X in the signature of its callable alone, so a button that stores one of its source's events carries no Loan by it: `word` is written while the
    // handler is used. What the button stores beside it, an event of another source or the source, is lent (6:5); in the twin it is read before. Fail-before: an exception where the button keeps another projection.
    [Theory]
    [InlineData(false, "<S is Source>", "HANDLER", "", "Button<KEYS>", "GIVEN", "let handler = button.handler@move", RunHandler, "")]
    [InlineData(false, "<S is Source, N is Source>", "HANDLER", "N.(Source).Event", "Button<KEYS, Mouse>", "GIVEN, 1", "let handler = button.handler@move", RunHandler, "")]
    [InlineData(false, "<S is Source>", "Array<HANDLER>", "", "Button<KEYS>", "[GIVEN]", "var handlers = button.handler@move", "match handlers.pop()\n        .Some(let handler) => " + RunHandler + "\n        .None => ()", "")]
    [InlineData(true, "<S is Source>", "HANDLER", "", "Button<KEYS>", "GIVEN", "let handler = button.handler@move", RunHandler, "")]
    [InlineData(true, "<S is Source, N is Source>", "HANDLER", "N.(Source).Event", "Button<KEYS, Mouse>", "GIVEN, 1", "let handler = button.handler@move", RunHandler, "")]
    [InlineData(false, "<S is Source, N is Source>", "HANDLER", "N.(Source).Event", "Button<KEYS, KEYS>", "GIVEN, w", "let handler = button.handler@move\n    let beside = button.beside", RunHandler + "\n    Console.writeLine(beside)", "6:5")]
    [InlineData(false, "<S is Source, N is Source>", "HANDLER", "N.(Source).Event", "Button<KEYS, KEYS>", "GIVEN, w", "let handler = button.handler@move\n    Console.writeLine(button.beside)", RunHandler, "")]
    [InlineData(false, "<S is Source>", "HANDLER", "S", "Button<KEYS>", "GIVEN, KEYS.init(w, w)", "let handler = button.handler@move\n    let beside = button.beside@move", RunHandler + "\n    Console.writeLine(beside.name)", "6:5")]
    [InlineData(false, "<S is Source>", "HANDLER", "S", "Button<KEYS>", "GIVEN, KEYS.init(w, w)", "let handler = button.handler@move\n    let beside = button.beside@move\n    Console.writeLine(beside.name)", RunHandler, "")]
    public void AValueCarriesNoLoanWhereOnlyASignatureNamesAPart(bool met, string slots, string handler, string beside, string whole, string made, string taken, string used, string conflict)
    {
        string Made(string given, string keys) => $"{whole}.init({made})".Replace("GIVEN", $"Handler<ref{{{given}}}/string>.init(func [] (x: ref{{{given}}}/string) -> i32 => 1)", StringComparison.Ordinal).Replace("KEYS", keys, StringComparison.Ordinal);
        const string Met = "Keys{k: p and q, m: p}";
        var built = $"(p: ref/string, q: ref/string) -> {whole.Replace("KEYS", Met, StringComparison.Ordinal)}";
        var (field, input, set) = beside.Length == 0 ? (string.Empty, string.Empty, string.Empty) : ($"    public let beside: {beside}\n", $", beside: {beside}", "\n        self.beside = beside@move");
        Assert.Equal(conflict, Cells($$"""
            public func main()
                var word = "key \(1)"
                let button = make(word@ref)
                {{taken}}
                word = "other \(2)"
                let more = "more \(3)"
                {{used}}
            contract Source
                associate Event
            struct Mouse
                Self is Source
                associate Source.Event is i32
            struct Keys {origin k, origin m}
                Self is Source
                associate Source.Event is ref{k}/string
                public let name: ref{k}/string
                let more: ref{m}/string
                public init(name: ref{k}/string, more: ref{m}/string)
                    self.name = name
                    self.more = more
            struct Handler<X>
                public let run: (X) -> i32
                public init(run: (X) -> i32) => self.run = run@move
            struct Button{{slots}}
                public let handler: {{handler}}
            {{field}}    public init(handler: {{handler}}{{input}})
                    self.handler = handler@move{{set}}
            func make(w: ref/string) -> {{whole}}
                let count = 3
                {{(met ? $"let build: {built} = func [count] {built} => {Made("p and q", Met)}\n    return build(w, w)" : $"return {Made("w", "KEYS")}")}}

            """.Replace("HANDLER", "Handler<S.(Source).Event>", StringComparison.Ordinal).Replace("KEYS", "Keys{k: w, m: w}", StringComparison.Ordinal)));
    }

    // SPEC 15.6, 15.6.1 (PLAN G4406; DECISIONS R7-M634): but a call that is given a `Filter<X>` passes Loans on at X: what `last` gives back of a button's filter is lent what the button's event is (6:5), where the button names the event by its
    // source, or by what a lender lends at the button's own Origin, as where it has a parameter for it (the first row). None where the word that is written stands at another Origin of the source, or where the event is not read again (the twin of
    // each row). Fail-before: an exception where the button keeps another projection or asks a lender, and a false conflict at the fourth row.
    [Theory]
    [InlineData("<E>", "E", "", "Button<Option<ref{w}/string>>", "w", "6:5")]
    [InlineData("<S is Source>", "S.(Source).Event", "", "Button<Keys{k: w, m: w}>", "w", "6:5")]
    [InlineData("<S is Source, N is Source>", "S.(Source).Event", "N.(Source).Event", "Button<Keys{k: w, m: w}, Mouse>", "w", "6:5")]
    [InlineData("<S is Source>", "S.(Source).Event", "", "Button<Keys{k: f, m: w}>", "f", "")]
    [InlineData("<S is Source, N is Source>", "S.(Source).Event", "N.(Source).Event", "Button<Keys{k: f, m: w}, Mouse>", "f", "")]
    [InlineData("<L is Lender> {origin b}", "L.(Lender).Lent{b}", "", "Button<Shelf>{w}", "w", "6:5")]
    [InlineData("<L is Lender, N is Source> {origin b}", "L.(Lender).Lent{b}", "N.(Source).Event", "Button<Shelf, Mouse>{w}", "w", "6:5")]
    public void ACallPassesLoansOnWhereOnlyASignatureNamesAPart(string slots, string named, string beside, string whole, string lent, string conflict)
    {
        string Program(string shown) => $$"""
            public func main()
                let first = "first \(0)"
                var word = "key \(1)"
                var button = build(word@ref, first@ref)
                let event = last(button.part@uniq, .None)
                word = "other \(2)"
                show({{shown}}, first@ref)
            func last<X>(filter: uniq/Filter<X>, old: X) -> X
                let label = "seen \(1)"
                var both = filter@follow.pick(label@ref, old@move)
                return both.1@move
            func show(event: Option<ref/string>, word: ref/string)
                match event
                    .Some(let text) => Console.writeLine(text)
                    .None => Console.writeLine(word)
            contract Source
                associate Event
            contract Lender
                associate Lent{origin e}
            struct Mouse
                Self is Source
                associate Source.Event is i32
            struct Shelf
                Self is Lender
                associate Lender.Lent{origin e} is Option<ref{e}/string>
            struct Keys {origin k, origin m}
                Self is Source
                associate Source.Event is Option<ref{k}/string>
                let name: ref{k}/string
                let more: ref{m}/string
            struct Filter<X>
                public let pick: (x: ref/string, y: X) -> (ref{x}/string, X)
                public init(pick: (x: ref/string, y: X) -> (ref{x}/string, X)) => self.pick = pick@move
            struct Button{{slots}}
                public var part: Filter<{{named}}>
            {{(beside.Length == 0 ? string.Empty : $"    public let beside: Option<{beside}> = .None\n")}}    public init(part: Filter<{{named}}>) => self.part = part@move
            func build(w: ref/string, f: ref/string) -> {{whole}}
                return {{whole}}.init(Filter<Option<ref{{{lent}}}/string>>.init(func [] (x: ref/string, y: Option<ref{{{lent}}}/string>) -> (ref{x}/string, Option<ref{{{lent}}}/string>) => (x, y)))

            """;
        Assert.Equal(conflict, Cells(Program("event")));
        Assert.Equal(string.Empty, Cells(Program(".None")));
    }

    // What a stored projection is at the value's Type, not what its subject names, is stored: a number, a string that is owned. The Origins that `ByLine`, `Checks`
    // and `Report` name in a signature or behind a reference are no more the holder's for it.
    [Theory]
    [InlineData("""
        public func main()
            var line = "first \(1)"
            let task = taskFor(line@ref, 7)
            line = "second \(2)"
            if task.check.isGood(line@ref) => Console.writeLine("empty")
            Console.writeLine("\(task.key) \(line)")
        contract Check
            associate Key
        struct ByLine {origin w}
            Self is Check
            associate Check.Key is i32
            public let isGood: (ref{w}/string) -> bool
            public init(isGood: (ref{w}/string) -> bool) => self.isGood = isGood@move
        struct Task<C>
            C is Check
            public let check: C
            public let key: C.Key
            public init(check: C, key: C.Key)
                self.check = check@move
                self.key = key@move
        func isEmpty(line: ref/string) -> bool => line@follow == ""
        func taskFor(line: ref{origin w}/string, key: i32) -> Task<ByLine{w}> => Task<ByLine{w}>.init(ByLine{w}.init(isEmpty), key)
        """)]
    [InlineData("""
        contract Job
            associate Item
        struct Check<T>
            public let isGood: (T) -> bool
        struct Checks<T> {origin m}
            Self is Job
            associate Job.Item is string
            public let all: uniq{m}/Array<T>
            public init(all: uniq{m}/Array<T>) => self.all = all
        struct Desk<J> {origin a}
            J is Job
            public let job: J
            public let item: ref{a}/J.Item
            public init(job: J, item: ref{a}/J.Item)
                self.job = job@move
                self.item = item
        func start(all: uniq{origin m}/Array<Check<ref{origin w}/string>>, item: ref{origin a}/string) -> Desk<Checks<Check<ref{w}/string>>{m}>{a}
            return Desk<Checks<Check<ref{w}/string>>{m}>{a}.init(Checks<Check<ref{w}/string>>{m}.init(all), item)
        public func main()
            let next = "next \(1)"
            var all = Array<Check<ref{static}/string>>.init(capacity: 2)
            let desk = start(all@uniq, next@ref)
            Console.writeLine(desk.item@follow)
        """)]
    [InlineData("""
        contract Job
            associate Item
        struct Chooser<T>
            public let choose: (ref/T) -> ref/T
            public init(choose: (ref/T) -> ref/T) => self.choose = choose@move
        struct Report<T>
            Self is Job
            associate Job.Item is string
            public let tell: (ref/T) -> ()
            public init(tell: (ref/T) -> ()) => self.tell = tell@move
        struct Desk<J>
            J is Job
            public let job: J
            public let item: J.Item
            public init(job: J, item: J.Item)
                self.job = job@move
                self.item = item@move
        func same(line: ref/ref{static}/string) -> ref/ref{static}/string => line
        func tellOf(c: ref/Chooser<ref{static}/string>) -> () => Console.writeLine("a chooser")
        func count(d: ref/Desk<Report<Chooser<ref{static}/string>>>) -> isize => 1
        public func main()
            let chooser = Chooser<ref{static}/string>.init(same)
            let desk = Desk<Report<Chooser<ref{static}/string>>>.init(Report<Chooser<ref{static}/string>>.init(tellOf), "next")
            desk.job.tell(chooser@ref)
            Console.writeLine(desk.item)
        """)]
    public void AStoredProjectionIsNoMoreThanWhatItIs(string source) => Assert.Equal(string.Empty, Cells(source));

    // Whatever the conditions of a conformance name, an Origin that its contract names or one that a premise relates, the declaration's own Constraint says that it holds:
    // the item is what the associated Type says (6:9, as in the first).
    [Theory]
    [InlineData("Work<X>", "Work<ref{w}/string>", "C, X", "C.(Work<X>).Item", "Desk<Fill{a: a, w: w, d: d}, ref{w}/string>", "")]
    [InlineData("Work", "Work", "C", "C.Item", "Desk<Fill{a: a, w: w, d: d}>", "    d outlives a\n")]
    public void AStoredProjectionIsReadWhateverItsConformanceNames(string contract, string given, string parameters, string item, string desk, string premise)
    {
        var declarations = $$"""
            contract {{contract}}
                associate Item
            struct Fill {origin a, origin w, origin d}
            {{premise}}    Self is {{given}}
                associate {{given}}.Item is uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            struct Desk<{{parameters}}>
                C is {{contract}}
                let kind: C
                let item: {{item}}
                public init(kind: C, item: {{item}})
                    self.kind = kind@move
                    self.item = item@move
                public func open(self: Self) -> {{item}}
                    let me = self@move
                    return me.item@move
            func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> {{desk}}
            {{premise}}    return {{desk}}.init(Fill{a: a, w: w, d: d}.init(lines), item)
            """;
        Assert.Equal("6:9", Cells(WrittenLate("()", "Console.writeLine(shown)") + declarations));
        Assert.Equal(string.Empty, Cells(WrittenLate("Console.writeLine(shown)", "()") + declarations));
    }

    // A read-only view of the rows of somebody's table: what a stored projection names stands where the projection stands, past the shared layer, so a call that is given the
    // view and one more row puts nothing there, whether a function that the view keeps names the row, the table or neither. By Type arguments (`R`) the row is as free; but
    // where no Field names the table, it stands where the view stands, and the view may keep what comes at its Origin (8:9).
    [Theory]
    [InlineData("<C>", "rows: Slice<C.Row>{o}", "", "<Self>", "all.slice()", "<C>(w: Good<C>, like: ref/C.Row)", "")]
    [InlineData("<C>", "rows: Slice<C.Row>{o}", "((ref/C.Row) -> bool)", "<Self>", "all.slice()", "<C>(w: Good<C>, like: ref/C.Row)", "")]
    [InlineData("<C>", "rows: Slice<C.Row>{o}", "((ref/C) -> bool)", "<Self>", "all.slice()", "<C>(w: Good<C>, like: ref/C.Row)", "")]
    [InlineData("<C>", "rows: Loan<ref{o}/C.Row>", "", "<Self>", "Loan.init(self@follow.all[0]@ref)", "<C>(w: Good<C>, like: ref/C.Row)", "")]
    [InlineData("<C, R>", "rows: Loan<ref{o}/R>", "", "<Self, ref{n}/string>", "Loan.init(self@follow.all[0]@ref)", "<C, R>(w: Good<C, R>, like: ref/R)", "")]
    [InlineData("<C, R>", "rows: Loan<ref{o}/R>", "", "<Self, ref{n}/string>", "Loan.init(self@follow.all[0]@ref)", "<C>(w: Good<C, C.Row>, like: ref/C.Row)", "8:9")]
    public void AViewOfStoredProjectionsKeepsNothing(string parameters, string rows, string function, string arguments, string made, string many, string conflict)
    {
        var (field, input, set, asked, passed) = function.Length == 0 ? (string.Empty, string.Empty, string.Empty, string.Empty, string.Empty)
            : ($"    public let test: ref{{o}}/{function}\n", $", test: ref{{o}}/{function}", "        self.test = test\n",
                $", test: ref{{q}}/{function.Replace("C.Row", "ref{n}/string", StringComparison.Ordinal).Replace("ref/C)", "ref/Self)", StringComparison.Ordinal)}", ", test");
        var row = function.Contains("Row", StringComparison.Ordinal);
        var source = $$"""
            public func main()
                let a = "ann \(1)"
                var names = Names.init()
                names.all.append(a@ref)
                {{(function.Length == 0 ? "()" : row ? "let test: (ref/ref{origin p}/string) -> bool = isLong" : "let test: (ref/Names{origin p}) -> bool = isFull")}}
                let w = names.good({{(function.Length == 0 ? string.Empty : "test@ref")}})
                do
                    let c = "ann \(1)"
                    let mine = c@ref
                    Console.writeLine("\(many(w, mine@ref))")
                look(w@ref)
            contract Table
                associate Row
            struct Names {origin n}
                Self is Table
                associate Table.Row is ref{n}/string
                public var all: Array<ref{n}/string>
                public init() => self.all = []
                public func good(self: ref{origin q}/Self{{asked}}) -> Good{{arguments}}{q} => Good{{arguments}}.init({{(made == "all.slice()" ? "self@follow." + made : made)}}{{passed}})
            struct Good{{parameters}} {origin o}
                C is Table
                Self is Copy
                public let {{rows}}
            {{field}}    public init({{rows}}{{input}})
                    self.rows = rows
            {{set}}func isLong(line: ref/ref{origin p}/string) -> bool => line@follow@follow != ""
            func isFull(names: ref/Names) -> bool => names.all.length > 0
            func look<T>(value: ref/T) => ()
            func many{{many}} -> i32
                C is Table
                return 1
            """;
        Assert.Equal(conflict, Cells(source));
    }

    // The owner's place, past the shared layer, says nothing of the item beside it: `fill` puts the item of `bob` on the desk, whose name ends before the desk is read (6:9).
    [Theory]
    [InlineData("do", "    ", "6:9")]
    [InlineData("()", "", "")]
    public void AStoredProjectionStandsBesideItsSubject(string scope, string indent, string conflict)
        => Assert.Equal(conflict, Cells($$"""
            public func main()
                let ann = "ann \(1)"
                let first = Person.init(ann@ref)
                var desk = Desk<Person>.init(first@ref, ann@ref)
                {{scope}}
                {{indent}}let bob = "bob \(2)"
                {{indent}}let second = Person.init(bob@ref)
                {{indent}}fill(desk@uniq, second@ref)
                Console.writeLine(desk.item)
            contract Source
                associate Item
                func take(self: ref/Self) -> Self.Item
            struct Person {origin n}
                Self is Source
                associate Source.Item is ref{n}/string
                let name: ref{n}/string
                public init(name: ref{n}/string) => self.name = name
                public func take(self: ref/Self) -> ref{self.n}/string => self.name
            struct Desk<C> {origin o}
                C is Source
                public let owner: ref{o}/C
                public var item: C.Item
                public init(owner: ref{o}/C, item: C.Item)
                    self.owner = owner
                    self.item = item@move
            func fill<C>(desk: uniq/Desk<C>, other: ref/C)
                C is Source
                desk.item = other.take()
            """));

    // What a call may leave at a stored projection by its contract alone: the example that a check keeps beside itself, the line at either of two Origins that the item names,
    // and one in the open slot of an abstract style, at an Origin that the page shows past a Slice as well. The line ends before the holder is read.
    [Theory]
    [InlineData(
        """
        public func main()
            let good = "good \(0)"
            var counted = Counted<ByLine>.init(ByLine.init(isEmpty), good@ref)
            do
                let line = "first \(1)"
                if ask(counted@uniq, line@ref) => Console.writeLine("empty")
            Console.writeLine(counted.sample)
        contract Check
            associate Sample
        struct ByLine {origin w}
            Self is Check
            associate Check.Sample is ref{w}/string
            public let isGood: (ref{w}/string) -> bool
            public init(isGood: (ref{w}/string) -> bool) => self.isGood = isGood@move
        struct Counted<C>
            C is Check
            public let check: C
            public var sample: C.Sample
            public init(check: C, sample: C.Sample)
                self.check = check@move
                self.sample = sample@move
        func isEmpty(line: ref/string) -> bool => line@follow == ""
        func ask(counted: uniq/Counted<ByLine{origin w}>, line: ref{w}/string) -> bool
            counted.sample = line
            return counted.check.isGood(line)
        """,
        "5:9")]
    [InlineData(
        """
        public func main()
            let one = "one \(1)"
            let two = "two \(2)"
            var desk = Desk<Either>.init(Either.init(one@ref, two@ref), one@ref)
            do
                let given = "given \(2)"
                lay(desk@uniq, given@ref)
            Console.writeLine(desk.item)
        contract Source
            associate Item
        struct Either {origin a, origin b}
            Self is Source
            associate Source.Item is ref{a and b}/string
            public let left: ref{a}/string
            public let right: ref{b}/string
            public init(left: ref{a}/string, right: ref{b}/string)
                self.left = left
                self.right = right
        struct Desk<C>
            C is Source
            public let owner: C
            public var item: C.Item
            public init(owner: C, item: C.Item)
                self.owner = owner@move
                self.item = item@move
        func lay(desk: uniq/Desk<Either{a: origin a, b: origin b}>, line: ref{a and b}/string) -> () => desk.item = line
        """,
        "6:9")]
    [InlineData(
        """
        func run<S>(style: ref/S) -> ()
            S is Style
            let first = "first \(1)"
            var shown = first@ref
            let lines = [first@ref]
            do
                let given = "given \(2)"
                let page = Page<S>.init(lines.slice(), style.open(shown@uniq))
                write(page@move, style, given@ref)
            Console.writeLine(shown)
        contract Style
            associate Slot{origin a, origin o}
                o outlives a
            func open(self: ref/Self, slot: uniq{origin a}/ref{origin o}/string) -> Self.Slot{a, o}
            func write(self: ref/Self, slot: Self.Slot{origin a, origin o}, line: ref{o}/string) -> ()
        struct Page<S> {origin a, origin o, origin k}
            S is Style
            public let lines: Slice<ref{o}/string>{k}
            public let slot: S.Slot{a, o}
            public init(lines: Slice<ref{o}/string>{k}, slot: S.Slot{a, o})
                self.lines = lines
                self.slot = slot@move
        func write<S>(page: Page<S>{a: origin a, o: origin o, k: origin k}, style: ref/S, line: ref{o}/string) -> ()
            S is Style
            let me = page@move
            style.write(me.slot@move, line)
        public func main() => ()
        """,
        "7:9")]
    public void ACallMayLeaveALoanAtAStoredProjection(string source, string conflict) => Assert.Equal(conflict, Cells(source));

    // What only a destruction reads is read: an item whose `drop` shows its line, and a holder whose own `drop` shows its item. The line is written anew, or has ended, before the
    // holder is destroyed (4:5); in the twin it is not.
    [Theory]
    [InlineData("Loud{w}", "Loud{w}.init(line)", "", "line = \"other \\(2)\"", "4:5")]
    [InlineData("Loud{w}", "Loud{w}.init(line)", "", "()", "")]
    [InlineData("ref{w}/string", "line", "    drop => C.show(self.sample@ref)\n", "line = \"other \\(2)\"", "4:5")]
    [InlineData("ref{w}/string", "line", "    drop => C.show(self.sample@ref)\n", "()", "")]
    public void AStoredProjectionIsReadByADestruction(string sample, string made, string drop, string then, string conflict)
        => Assert.Equal(conflict, Cells($$"""
            public func main()
                var line = "line \(1)"
                let kept = sampledBy(line@ref)
                {{then}}
            contract Check
                associate Sample
                func show(sample: ref/Sample) -> ()
            struct ByLine {origin w}
                Self is Check
                associate Check.Sample is {{sample}}
                let isGood: (ref{w}/string) -> bool
                public init(isGood: (ref{w}/string) -> bool) => self.isGood = isGood@move
                public func show(sample: ref/{{sample}}) -> () => ()
            struct Sampled<C>
                C is Check
                let check: C
                let sample: C.Sample
                public init(check: C, sample: C.Sample)
                    self.check = check@move
                    self.sample = sample@move
            {{drop}}struct Loud {origin w}
                let line: ref{w}/string
                public init(line: ref{w}/string) => self.line = line
                drop => Console.writeLine(self.line)
            func isEmpty(line: ref/string) -> bool => line@follow == ""
            func sampledBy(line: ref{origin w}/string) -> Sampled<ByLine{w}> => Sampled<ByLine{w}>.init(ByLine{w}.init(isEmpty), {{made}})
            """));

    // SPEC 8.15.3: a chain of 70 works, each a borrow of the next, has an end, and whether a Type leads to one is a fact of the Type: asked first at the top of the chain (`look`) or in
    // its middle, each link has the text at the end, which is read through all of them. In the twin `line` is written anew before (74:5).
    [Theory]
    [InlineData(0, false)]
    [InlineData(35, false)]
    [InlineData(0, true)]
    [InlineData(35, true)]
    public void AChainOfStoredProjectionsIsReadToItsEnd(int first, bool late)
    {
        const int last = 70;
        string Lines(int count, Func<int, string> line) => string.Concat(Enumerable.Range(0, count).Select(line));
        var source = "public func main()\n    var line = \"first \\(1)\"\n" + Lines(last + 1, static i => $"    let l{last - i} = Link<Step{last - i}>.Of({(i == 0 ? "line" : $"l{last - i + 1}")}@ref)\n") +
            $"    {(late ? "line = \"second \\(2)\"" : "()")}\n    look(l{first}@ref)\n    let x0 = l0@ref\n" + Lines(last, static i => $"    let x{i + 1} = match x{i}\n        .Of(let next) => next@follow\n") +
            $"    match x{last}\n        .Of(let shown) => Console.writeLine(shown@follow)\nfunc look(value: ref/Link<Step{first}>) => ()\ncontract Work\n    associate Item\nenum Link<C>\n    C is Work\n    Of(C.Item)\n" +
            Lines(last + 1, static i => $"struct Step{i} {{origin w, origin d}}\n    Self is Work\n    associate Work.Item is {(i == last ? "ref{w}/string" : $"ref{{d}}/Link<Step{i + 1}{{w: w, d: d}}>")}\n    let isGood: (ref{{w}}/string) -> bool\n");
        Assert.Equal(late ? "74:5" : string.Empty, Cells(source));
    }

    // A Type whose storage leads to ever new projections keeps none of them (Binding.Grows): one that is higher at each step, and one of 1,260 that are no higher, past the count of
    // keys. The limits that say so of its value stand alone.
    [Theory]
    [InlineData("i32", "Two<X>", "struct Fill<X>")]
    [InlineData("i32, bool, bool, bool, i32, bool, bool, bool, bool, i32, bool, bool, bool, bool, bool, bool, i32, bool, bool, bool, bool, bool, bool, bool, bool", "B, C, D, A, F, G, H, I, E, K, L, M, N, O, P, J, R, S, T, U, V, W, X, Y, Q", "struct Fill<A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y>")]
    public void ATypeThatStoresEverNewProjectionsReachesItsLimits(string given, string next, string fill)
        => Assert.Equal("2:5 GenerationResourceLimit_Kd; 2:5 OwnershipDepthLimit_Kd; 2:15 OwnershipDepthLimit_Kd; 3:26 OwnershipDepthLimit_Kd", Cells($$"""
            public func main()
                let top = Grow<Fill<{{given}}>>.init(.None)
                Console.writeLine(if top.isEmpty() => "empty" else => "full")
            contract Work
                associate Item
            struct Two<X>
                public let one: X
            {{fill}}
                Self is Work
                associate Work.Item is Option<rc/Grow<Fill<{{next}}>>>
            struct Grow<C>
                C is Work
                let item: C.Item
                public init(item: C.Item) => self.item = item@move
                public func isEmpty(self: ref/Self) -> bool => true
            """));

    // One Type but for its Origins may be many: what a node has beside it and below it changes their places. Three of them make six Types, and `last` is read at the third step, where
    // it stands at the first place (8:5); in the twin it is written anew after that.
    [Theory]
    [InlineData("last = \"new \\(4)\"", "()", "8:5")]
    [InlineData("()", "last = \"new \\(4)\"", "")]
    public void AStoredProjectionMayChangeThePlacesOfOrigins(string before, string after, string conflict)
        => Assert.Equal(conflict, Cells($$"""
            public func main()
                let one = "one \(1)"
                let two = "two \(2)"
                var last = "last \(3)"
                let n3 = Node<Turn>.init(last@ref, .None, .None)
                let n2 = Node<Turn>.init(two@ref, .Some(n3@ref), .None)
                let n1 = Node<Turn>.init(one@ref, .Some(n2@ref), .None)
                {{before}}
                let x2 = match n1.next
                    .Some(let next) => next
                    .None => $abort("none")
                let x3 = match x2.next
                    .Some(let next) => next
                    .None => $abort("none")
                Console.writeLine(x3.line)
                {{after}}
            contract Kind
                associate Line
                associate Next
                associate Other
            struct Turn {origin a, origin b, origin c, origin d}
                Self is Kind
                associate Kind.Line is ref{a}/string
                associate Kind.Next is ref{d}/Node<Turn{a: b, b: c, c: a, d: d}>
                associate Kind.Other is ref{d}/Node<Turn{a: b, b: a, c: c, d: d}>
                let isGood: (ref{a}/string, ref{b}/string, ref{c}/string) -> bool
            struct Node<K>
                K is Kind
                public let line: K.Line
                public let next: Option<K.Next>
                public let other: Option<K.Other>
                public init(line: K.Line, next: Option<K.Next>, other: Option<K.Other>)
                    self.line = line@move
                    self.next = next@move
                    self.other = other@move
            """));

    // Eight Origins of which one side changes two and the other turns all are 40,320 Types, and 41 that turn in circles of 2, 3, 5, 7, 11 and 13 are 30,030: past the limit such a Type
    // grows (Binding.GeneralForm), whatever stands at a place, so one with `static` at the last flows as any other. The programs are valid.
    [Theory]
    [InlineData(8)]
    [InlineData(2, 3, 5, 7, 11, 13)]
    public void OriginsThatChangePlacesWithoutEndGrow(params int[] circles)
    {
        var count = circles.Sum();
        var starts = circles.Select((_, i) => circles[..i].Sum()).ToArray();
        string Places(Func<int, string> origin) => string.Join(", ", Enumerable.Range(0, count).Select(i => $"a{i}: {origin(i)}"));
        var turned = Places(i => Array.FindLastIndex(starts, x => x <= i) is var c ? $"a{starts[c] + ((i - starts[c] + 1) % circles[c])}" : string.Empty);
        var held = $"Node<Fill{{{Places(i => i < count - 1 ? $"a{i}" : "static")}}}>";
        var given = $"Node<Fill{{{Places(i => i < count - 1 ? $"origin a{i}" : "static")}}}>";
        Assert.Equal(string.Empty, Cells($$"""
            public func main() => ()
            contract Kind
                associate Left
                associate Right
            struct Fill {{{string.Join(", ", Enumerable.Range(0, count).Select(static i => $"origin a{i}"))}}}
                Self is Kind
                associate Kind.Left is Option<rc/Node<Fill{{{Places(static i => $"a{(i < 2 ? 1 - i : i)}")}}}>>
                associate Kind.Right is Option<rc/Node<Fill{{{turned}}}>>
                let lines: ({{string.Join(", ", Enumerable.Range(0, count).Select(static i => $"ref{{a{i}}}/string"))}})
            struct Node<K>
                K is Kind
                public let kind: K
                public let left: K.Left
                public let right: K.Right
            func pass(node: Node<Fill{{{Places(static i => $"origin a{i}")}}}>, line: ref{a0}/string) -> Node<Fill{{{Places(static i => $"a{i}")}}}> => node@move
            func again(node: {{given}}, line: ref{a0}/string) -> {{held}}
                var held = node@move
                let other = held@move
                held = other@move
                return pass(held@move, line)
            """));
    }

    // SPEC 8.2.3, 8.9.2, 15.6 (PLAN G4280): a table of two columns is a `Column` of each, at references that differ by an Origin alone, and a scan of the left one holds its cursor.
    // While the Origins of a local are open either column may give the cursor, so the value and the local that takes it have it in two forms: they are one Type all the same, and the
    // name is lent for as long as the scan is used (9:9).
    [Theory]
    [InlineData("()", "names + 1")]
    [InlineData("let held = names@ref", "held + 1")]
    [InlineData("let held = (names@move, 1)", "held.0 + 1")]
    [InlineData("let held = [names@move]", "held[0] + 1")]
    [InlineData("let held = Option.Some(names@move)", "match held\n        .Some(let it) => it + 1\n        .None => 0")]
    [InlineData("let held = Shelf.init(names@move)", "held.one + 1")]
    [InlineData("let held: Scan<Table<ref/string, ref/string>> = names@move", "held + 1")]
    public void AStoredProjectionThatOriginsAloneDecideIsLentWhereverItsValueGoes(string held, string used)
    {
        string Program(string before, string after) => $$"""
            public func main()
                var name = "ann \(1)"
                var note = "late \(2)"
                if note == "none"
                    note = "early"
                let names = scan(name@ref, note@ref)
                {{held}}
                do
                    {{before}}
                let seen = {{used}}
                {{after}}
                Console.writeLine("\(seen)")
            func scan(name: ref/string, note: ref/string) -> Scan<Table<ref{name}/string, ref{note}/string>>{name}
                return Scan<Table<ref{name}/string, ref{note}/string>>{name}.init(.Some(name))
            {{Columns}}struct Shelf<T>
                public let one: T
                public init(one: T) => self.one = one@move
            struct Scan<X> {origin n}
                X is Left<ref{n}/string>
                Self is Addable<i32>
                associate Addable<i32>.Output is i32
                let cursor: X.(Column<ref{n}/string>).Cursor
                public init(cursor: X.(Column<ref{n}/string>).Cursor) => self.cursor = cursor@move
                public func added(self: ref/Self, right: ref/i32) -> i32 => right@follow
            """;
        Assert.Equal("9:9", Cells(Program("name = \"bo \\(3)\"", "()")));
        Assert.Equal(string.Empty, Cells(Program("()", "name = \"bo \\(3)\"")));
    }

    // SPEC 8.2.3, 15.6.1 (PLAN G4280): the scan is made in the body that uses it, from a name that lives for the whole program, at either side of the table. One of a name that does not
    // has the record of the relation that it lacks, at the argument. It is so where the scan makes another one of its own Type, too.
    [Theory]
    [InlineData("Left", "ref{static}/string, ref{a}/string", "scan + 1", "3:74")]
    [InlineData("Right", "ref{a}/string, ref{static}/string", "scan + 1", "3:74")]
    [InlineData("Left", "ref{static}/string, ref{a}/string", "-scan", "3:74")]
    [InlineData("Left", "ref{static}/string, ref{a}/string", "if scan == OTHER => 1 else => 0", "3:74")]
    [InlineData("Left", "ref{static}/string, ref{static}/string", "scan + 1", "3:79")]
    public void AScanMadeInTheBodyHoldsWhatItsSideGives(string side, string columns, string used, string at)
    {
        string Made(string given) => $"Scan<Table<{columns}>>.init(.Some({given}))";
        string Program(string given) => $$"""
            public func main() => ()
            func count(name: ref{static}/string, note: ref{origin a}/string) -> i32
                let scan = {{Made(given)}}
                return {{used.Replace("OTHER", Made("name"), StringComparison.Ordinal)}}
            {{Columns}}struct Scan<X>
                X is {{side}}<ref{static}/string>
                X.(Column<ref{static}/string>).Cursor is Copy
                Self is Addable<i32>
                associate Addable<i32>.Output is i32
                Self is Negatable
                associate Negatable.Output is i32
                Self is Equatable
                let cursor: X.(Column<ref{static}/string>).Cursor
                public init(cursor: X.(Column<ref{static}/string>).Cursor) => self.cursor = cursor@move
                public func added(self: ref/Self, right: ref/i32) -> i32
                    if right@follow > 3 => return right@follow
                    let next = Scan<X>.init(self.cursor)
                    return next + (right@follow + 1)
                public func negated(self: ref/Self) -> i32 => 0 - 1
                public func equals(self: ref/Self, other: ref/Self) -> bool => true
            """;
        Assert.Equal(string.Empty, Cells(Program("name")));
        Assert.Equal($"{at} UnprovenOriginRelation_Kd", Cells(Program("note")));
    }

    // What `start` opens is written with a line that ends at the end of the block; `shown` is read inside it or after it.
    private static string WrittenLate(string inside, string outside) => $$"""
        public func main()
            let fallback = "none \(1)"
            var shown = fallback@ref
            let lines = [fallback@ref]
            do
                let given = "given \(2)"
                let variable = start(lines.slice(), shown@uniq).open()
                variable@follow = given@ref
                {{inside}}
            {{outside}}

        """;
}
