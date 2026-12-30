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
    [InlineData("5:9", """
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
        """)]
    [InlineData("6:9", """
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
        """)]
    [InlineData("7:9", """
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
        """)]
    public void ACallMayLeaveALoanAtAStoredProjection(string conflict, string source) => Assert.Equal(conflict, Cells(source));

    // A Type whose storage leads to ever new projections keeps none of them (Binding.Grows): its value has no end, and the limits that say so stand alone.
    [Fact]
    public void ATypeThatStoresEverNewProjectionsReachesItsLimits() => Assert.Equal("2:5 GenerationResourceLimit_Kd; 2:5 OwnershipDepthLimit_Kd; 2:15 OwnershipDepthLimit_Kd; 3:26 OwnershipDepthLimit_Kd", Cells("""
        public func main()
            let top = Grow<Fill<i32>>.init(.None)
            Console.writeLine(if top.isEmpty() => "empty" else => "full")
        contract Work
            associate Item
        struct Two<X>
            public let one: X
        struct Fill<X>
            Self is Work
            associate Work.Item is Option<rc/Grow<Fill<Two<X>>>>
        struct Grow<C>
            C is Work
            let item: C.Item
            public init(item: C.Item) => self.item = item@move
            public func isEmpty(self: ref/Self) -> bool => true
        """));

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
