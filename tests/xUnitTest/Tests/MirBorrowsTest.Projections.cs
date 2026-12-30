// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A projection that a declaration stores counts for Loans as one more Type argument of it, the Type that it is at the value's Type (SPEC 15.3.5,
/// 15.6; PLAN G4072). The invalid programs have no `unsafe` in what they show and read a dead string before that; all are labelled from SPEC before any run.</summary>
public sealed partial class MirBorrowsTest
{
    private const string Opened = "    public func open(self: Self) -> C.Item\n        let me = self@move\n        return me.";

    private const string Made = "Desk<Fill{a: a, w: w, d: d}>.init(Fill{a: a, w: w, d: d}.init(lines), item)";

    private const string Kinds = "    self.kind = kind@move\n        ";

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
