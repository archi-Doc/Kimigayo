// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a Field names behind a raw layer counts as behind a `uniq` layer, whatever the other Fields show (SPEC 15.3.5; PLAN G4032); storage that is
/// borrowed and only read is kept as a `Raw.Ref` (SPEC 5.6). The invalid programs of `Pen`, `Desk`, `Shop` and `Shown` printed the text of a dead string on
/// dev 95fff25fe; all are labelled from SPEC before any run.</summary>
public sealed partial class MirBorrowsTest
{
    private const string Seat = "struct Seat {origin a, origin w}\n    internal let to: uniq{a}/ref{w}/string\n    public init(to: uniq{a}/ref{w}/string) => self.to = to\n";

    private const string Cell = """
        struct Cell {origin a, origin w}
            internal let to: raw/uniq{a}/ref{w}/string
            public init(to: uniq{a}/ref{w}/string)
                unsafe
                    let p = Raw.allocate<uniq{a}/ref{w}/string>(1)
                    Raw.initialize(p, to)
                    self.to = p

        """;

    private const string Desk = """
        /// Work items: those done, which others read too, and the open one, in an allocation.
        struct Desk<T> {origin d}
            let done: Slice<T>{d}
            var item: raw/T
            public init(done: Slice<T>{d}, item: T)
                self.done = done
                unsafe
                    let p = Raw.allocate<T>(1)
                    Raw.initialize(p, item@move)
                    self.item = p
            /// Ends the desk and gives its open item.
            public func open(self: Self) -> T
                var me = self@move
                unsafe
                    let item = (*me.item)@move
                    Raw.release(me.item)
                    me.item = null
                    return item@move
            drop
                if self.item != null
                    unsafe
                        _ = (*self.item)@move
                        Raw.release(self.item)

        """;

    private const string Shop = """
        /// A named desk.
        struct Shop<T> {origin d}
            let name: string
            let desk: Desk<T>{d}
            public init(name: string, desk: Desk<T>{d})
                self.name = name@move
                self.desk = desk@move
            public func open(self: Self) -> T
                let me = self@move
                return me@move.desk@move.open()

        """;

    // Pen keeps a variable of the caller behind a raw layer, and what it held first in a safe Field. While it may still be used, `m` borrows the variable: that is
    // the conflict (8:13; 15.6.2). The twin ends the pen first.
    [Theory]
    [InlineData("uniq{a}/ref{w}/string", "slot", "(*self.at)", "")]
    [InlineData("(uniq{a}/ref{w}/string, i32)", "(slot, 1)", "(*self.at).0", "")]
    [InlineData("obj/Seat{a: a, w: w}", "Seat.init(slot)@obj/Seat{a: a, w: w}", "(*self.at)@follow.to", Seat)]
    [InlineData("Cell{a: a, w: w}", "Cell.init(slot)", "(*(*self.at).to)", Cell)]
    public void WhatAFieldNamesBehindARawLayerCountsAsBehindAUniq(string pointee, string value, string place, string declarations)
    {
        string Pen(string before, string after) => $$"""
            public func main()
                let name = "name"
                var t: (ref/string, string) = (name@ref, "second \(2)")
                let r = t@uniq
                var pen = Pen.init(name@ref, r@follow.0, r@follow.0@uniq)
                pen.put(r@follow.1@ref)
                {{before}}
                let m = t.0@ref
                {{after}}
                Console.writeLine(m@follow@follow)
            struct Pen {origin a, origin w}
                let name: ref{a}/string
                let first: ref{w}/string
                let at: raw/{{pointee}}
                public init(name: ref{a}/string, first: ref{w}/string, slot: uniq{a}/ref{w}/string)
                    self.name = name
                    self.first = first
                    unsafe
                        let p = Raw.allocate<{{pointee}}>(1)
                        Raw.initialize(p, {{value}})
                        self.at = p
                public func put(self: uniq/Self, x: ref{self.w}/string)
                    unsafe => {{place}}@follow = x
            {{declarations}}
            """;
        Assert.Equal("8:13", Cells(Pen("()", "_ = pen@move")));
        Assert.Equal(string.Empty, Cells(Pen("_ = pen@move", "()")));
    }

    // The same of a Type parameter behind a raw layer and behind a shared borrow (`Desk`), through a declaration that only passes its parameter on too (`Shop`).
    // `given` ends while `shown`, which is read later, may hold it (7:9); the twin reads `shown` before that.
    [Theory]
    [InlineData("Desk.init(done.slice(), shown@uniq)", "")]
    [InlineData("Shop.init(\"s\", Desk.init(done.slice(), shown@uniq))", Shop)]
    public void ASharedWayBesideTheRawLayerTakesNothingFromIt(string desk, string declarations)
    {
        string Main(string inside, string outside) => $$"""
            public func main()
                let fallback = "none"
                var earlier = fallback@ref
                var shown = fallback@ref
                let done = [earlier@uniq]
                do
                    let given = "given \(2)"
                    let desk = {{desk}}
                    let variable = desk@move.open()
                    variable@follow = given@ref
                    {{inside}}
                {{outside}}
            {{Desk}}{{declarations}}
            """;
        Assert.Equal("7:9", Cells(Main("()", "Console.writeLine(shown)")));
        Assert.Equal(string.Empty, Cells(Main("Console.writeLine(shown)", "()")));
    }

    // The raw layer is the outermost one that lends, above a shared one of the pointee too: `Shown`, given by value, may put the label there (6:9). The twin
    // reads the label before `cid` ends.
    [Theory]
    [InlineData("rc")]
    [InlineData("arc")]
    [InlineData("ref")]
    public void ARawLayerStandsAboveASharedLayerOfItsPointee(string shared)
    {
        string Main(string inside, string outside) => $$"""
            public func main()
                let ann = "ann \(1)"
                {{(shared == "ref" ? "let one = Label.init(ann@ref)\n    var cell = one@ref" : $"var cell = Label.init(ann@ref)@{shared}")}}
                let shown = Shown.init(cell@raw)
                do
                    let cid = "cid \(3)"
                    {{(shared == "ref" ? "let two = Label.init(cid@ref)\n        shown.show(two@ref)" : $"shown.show(Label.init(cid@ref)@{shared})")}}
                    {{inside}}
                {{outside}}
            struct Label {origin w}
                public let text: ref{w}/string
                public init(text: ref{w}/string) => self.text = text
            /// The place of the label that a page shows; whoever has it may put another one there.
            struct Shown<T>
                Self is Copy
                let at: raw/T
                public init(at: raw/T) => unsafe => self.at = at
                public func show(self: Self, label: T)
                    unsafe => *self.at = label@move
                public func label(self: ref/Self) -> ref{self}/T
                    unsafe => return (*self.at)@ref
            """;
        const string Read = "Console.writeLine(shown.label()@follow.text)";
        Assert.Equal(shared == "ref" ? "7:9; 8:9" : "6:9", Cells(Main("()", Read)));
        Assert.Equal(string.Empty, Cells(Main(Read, "()")));
    }

    // SPEC 15.6.2: past a shared layer a raw one is no exclusive reference. A page shows its own text and gives somebody's notes to be read, while both are used.
    [Fact]
    public void ARawLayerPastASharedOneIsNoExclusiveReference()
        => Assert.Equal(string.Empty, Cells("""
            public func main()
                let a = "a \(1)"
                let all = Notes<ref/string>.init(a@ref)
                var p = Page.init("own \(2)", a@ref, all@ref)
                let notes = notesOf(p@uniq)
                Console.writeLine(p.shown@follow)
                Console.writeLine(notes.first()@follow@follow)
            struct Notes<T>
                let data: raw/T
                public init(first: T)
                    unsafe
                        self.data = Raw.allocate<T>(1)
                        Raw.initialize(self.data, first@move)
                public func first(self: ref/Self) -> ref{self}/T
                    unsafe => return (*self.data)@ref
            struct Page {origin w}
                public let own: string
                public var shown: ref{w}/string
                public let notes: ref{w}/Notes<ref{w}/string>
                public init(own: string, shown: ref{w}/string, notes: ref{w}/Notes<ref{w}/string>)
                    self.own = own@move
                    self.shown = shown
                    self.notes = notes
            func notesOf(p: uniq{w}/Page{origin w}) -> ref{w}/Notes<ref{w}/string>
                p.shown = p.own@ref
                return p.notes
            """));

    // A read-only view of somebody else's elements is compared with a value that ends before the view gives an element again. The declaration of a `raw/T` beside
    // a `Loan` does not say that the view only reads, so `mine` may stand in it, whose text ends (6:9); a `Raw.Ref` says it.
    [Theory]
    [InlineData("raw/T", "unsafe => self.at = first@follow@raw", "self.at", "6:9")]
    [InlineData("Raw.Ref<T>{s}", "unsafe => self.at = Raw.lend(first@follow@raw)", "self.at.pointer", "")]
    public void AViewThatOnlyReadsKeepsARawRef(string field, string set, string pointer, string expected)
        => Assert.Equal(expected, Cells($$"""
            public func main()
                let a = "ann \(1)"
                let all = [a@ref]
                let w = Window.init(all[0]@ref)
                do
                    let c = "ann \(1)"
                    let mine = c@ref
                    _ = many(w, mine@ref, same)
                    ()
                Console.writeLine(w.get(0)@follow@follow)
            func same(x: ref/ref{origin p}/string, y: ref/ref{origin q}/string) -> bool => x@follow@follow == y@follow@follow
            func many<T>(w: Window<T>, like: ref/T, same: (ref/T, ref/T) -> bool) -> i32
                return if same(w.get(0), like) => 1 else => 0
            struct Window<T> {origin s}
                Self is Copy
                let loan: Loan<ref{s}/T>
                let at: {{field}}
                public init(first: ref{s}/T)
                    self.loan = Loan.init(first)
                    {{set}}
                public func get(self: Self, i: isize) -> ref{self.s}/T
                    unsafe => return {{pointer}}[i]@ref
            """));
}
