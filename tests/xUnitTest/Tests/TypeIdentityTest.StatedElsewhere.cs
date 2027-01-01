// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.3.6, 15.6.1 (PLAN G4147, G4131): a body that infers a generic holder at a region of its own owes the holder's clause there, as it owes a concrete holder's: at the Origin that the
// region is read as, where a premise states it.
public partial class TypeIdentityTest
{
    // `Word` gives its part for the number that it is shown; a sign that ends shows its text to `P`, and keeps the part for ever.
    private const string Signs =
        """
        group Store
            public let zero: i32 = 5
            public var kept: ref{static}/i32 = Store.zero@ref
        contract Kind
            associate Part{origin s}
            func give(y: ref{origin s}/i32) -> Self.Part{s}
            func keep(x: Self.Part{static}) -> ()
        struct Word
            Self is Kind
            associate Part{origin s} is ref{s}/i32
            public func give(y: ref{origin s}/i32) -> ref{s}/i32 => y
            public func keep(x: ref{static}/i32) -> () => Store.kept = x
        struct Sign<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is ref{static}/i32
            public var text: ref{a}/i32
            public init(text: ref{a}/i32) => self.text = text
            public func swap(self: Self, other: OTHER/i32) -> ()
                var v = self@move
                v.text = other
            drop
                Store.kept = P.give(self.text)
        func make<P>(t: ref{origin b}/i32) -> Sign<P>{b}
            P is Kind
            P.(Kind).Part{b} is ref{static}/i32
            return Sign<P>.init(t)

        """;

    // `S` stores a function that takes a number which lives for ever, and is shown one.
    private const string Sinks =
        """
        contract K
            associate X{origin s}
            func eat(x: Self.X{s}, y: ref{origin s}/i32) -> ref{static}/i32
            func look(x: ref/Self.X{s}, y: ref{origin s}/i32) -> ref{static}/i32
        struct Snk {origin c}
            public let f: (ref{c}/i32) -> ref{static}/i32
            public init(f: (ref{c}/i32) -> ref{static}/i32) => self.f = f@move
        struct S
            Self is K
            associate X{origin s} is Snk{s}
            public func eat(x: Snk{origin s}, y: ref{s}/i32) -> ref{static}/i32 => x.f(y)
            public func look(x: ref/Snk{origin s}, y: ref{s}/i32) -> ref{static}/i32 => x.f(y)
        open struct Box<T>
            public let x: T
            public init(x: T) => self.x = x@move
            public func out(self: ref/Self) -> ref{self}/T => self.x@ref
        open struct Outer<U>: Box<U>
            public init(x: U) : base(x@move) => ()
        enum E<P> {origin a}
            P is K
            P.(K).X{a} is Snk{static}
            One(P.(K).X{a})
            Two(ref{a}/i32)

        """;

    // The region stands in the subject of the projection: a tag shows the number that it is made over.
    private const string SubjectSign =
        """
        contract Mark
            associate Kept
            func get(self: ref/Self) -> Self.Kept
        struct Tag {origin s}
            Self is Mark
            associate Kept is ref{s}/i32
            public let n: ref{s}/i32
            public init(n: ref{s}/i32) => self.n = n
            public func get(self: ref/Self) -> ref{s}/i32 => self.n
        contract Kind
            associate Part{origin s} is Mark
            func tag(y: ref{origin s}/i32) -> Self.Part{s}
        struct Word
            Self is Kind
            associate Part{origin s} is Tag{s}
            public func tag(y: ref{origin s}/i32) -> Tag{s} => Tag.init(y)
        struct Sign<P> {origin a}
            P is Kind
            P.(Kind).Part{a}.(Mark).Kept is ref{static}/i32
            public var text: ref{a}/i32
            public init(text: ref{a}/i32) => self.text = text
            drop
                let t = P.tag(self.text)
                Store.kept = t.get()
        func use<P>(short: ref/i32, e: ref{static}/i32, h: Sign<P>{static}) -> ()
            P is Kind
            P.(Kind).Part{static}.(Mark).Kept is ref{static}/i32
            var v = h@move
            v.text = NUMBER

        """;

    // The region stands in a projection within the other side: the part is the item, or none.
    private const string NestedSign =
        """
        contract Kind
            associate Part{origin s}
            associate Item{origin s}
            func item(y: ref{origin s}/i32) -> Self.Item{s}
            func keep(x: Self.Part{origin s}, y: ref{s}/i32) -> ()
        struct Word
            Self is Kind
            associate Part{_} is Option<ref{static}/i32>
            associate Item{origin s} is ref{s}/i32
            public func item(y: ref{origin s}/i32) -> ref{s}/i32 => y
            public func keep(x: Option<ref{static}/i32>, y: ref/i32) -> ()
                match x
                    .Some(let r) => Store.kept = r
                    .None => ()
        struct Sign<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is Option<P.(Kind).Item{a}>
            public var text: ref{a}/i32
            public init(text: ref{a}/i32) => self.text = text
            drop
                let o: P.(Kind).Part{a} = .Some(P.item(self.text))
                P.keep(o@move, self.text)
        func use<P>(short: ref/i32, e: ref{static}/i32, h: Sign<P>{static}) -> ()
            P is Kind
            P.(Kind).Part{static} is Option<P.(Kind).Item{static}>
            var v = h@move
            v.text = NUMBER

        """;

    // Two walkers over two sources, each stated at its own Origin; two cursors whose view is an item, or none.
    private const string TwoWalkers =
        """
        contract Steps
            associate Item
            func step(self: uniq/Self) -> Option<Self.Item>
        contract Source
            associate Walker{origin s} is Steps
            func start(self: ref/Self) -> Self.Walker{self}
        struct Down {origin s}
            Self is Steps
            associate Item is i32
            public let top: ref{s}/i32
            public var left: i32
            public init(top: ref{s}/i32)
                self.top = top
                self.left = top@follow
            public func step(self: uniq/Self) -> Option<i32>
                self.left -= 1
                return if self.left >= 0 => .Some(self.left) else => .None
        struct Num
            Self is Source
            associate Walker{origin s} is Down{s}
            public let n: i32
            public init(n: i32) => self.n = n
            public func start(self: ref/Self) -> Down{self} => Down.init(self.n@ref)
        struct Walk<C> {origin a}
            C is Source
            C.(Source).Walker{a}.(Steps).Item is i32
            public var it: C.(Source).Walker{a}
            public var last: i32
            public init(it: C.(Source).Walker{a})
                self.it = it@move
                self.last = 0
        func use<C>(x: ref{origin b}/C, y: ref{origin c}/C, on: bool) -> i32
            C is Source
            C.(Source).Walker{b}.(Steps).Item is i32
            C.(Source).Walker{c}.(Steps).Item is i32
            var v = Walk<C>.init(x.start())
            var w = Walk<C>.init(y.start())
            w.last = 3
            return w.last + v.last
        public func main()
            let n = Num.init(3)
            let m = Num.init(4)
            Console.writeLine("\(use<Num>(n@ref, m@ref, true))")

        """;

    private const string TwoCursors =
        """
        contract Reader
            associate View{origin s}
            associate Item{origin s}
            func item(y: ref{origin s}/i32) -> Self.Item{s}
        struct Plain
            Self is Reader
            associate View{origin s} is Option<ref{s}/i32>
            associate Item{origin s} is ref{s}/i32
            public func item(y: ref{origin s}/i32) -> ref{s}/i32 => y
        struct Cursor<P> {origin a}
            P is Reader
            P.(Reader).View{a} is Option<P.(Reader).Item{a}>
            public var text: ref{a}/i32
            public init(text: ref{a}/i32) => self.text = text
        func use<P>(x: ref{origin b}/i32, y: ref{origin c}/i32, on: bool) -> i32
            P is Reader
            P.(Reader).View{b} is Option<P.(Reader).Item{b}>
            P.(Reader).View{c} is Option<P.(Reader).Item{c}>
            var v = Cursor<P>.init(x)
            var w = Cursor<P>.init(y)
            return v.text@follow + w.text@follow
        public func main()
            let n: i32 = 7
            let m: i32 = 8
            Console.writeLine("\(use<Plain>(n@ref, m@ref, true))")

        """;

    private const string Stated = "    P.(Kind).Part{static} is ref{static}/i32\n";
    private const string StatedB = "    P.(Kind).Part{b} is ref{static}/i32\n";

    // Each program keeps, or reads, a number of the caller for ever where NUMBER is the short one. Fail-before: each was accepted so, and read a dead frame.
    [Theory]
    [InlineData("a sign made over the long number", Stated + "    var v = Sign<P>.init(long)\n    v.text = NUMBER\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(long)")]
    [InlineData("a sign that a caller gives", Stated + "    var v = h@move\n    v.text = NUMBER\n", "UnprovenConstraint_Kd: var v = h@move")]
    [InlineData("a sign that a maker gives", Stated + "    var v = make<P>(long)\n    v.text = NUMBER\n", "UnprovenConstraint_Kd: var v = make<P>(long)")]
    [InlineData("from one var to another", Stated + "    var v = Sign<P>.init(long)\n    var w = v@move\n    w.text = NUMBER\n", "UnprovenConstraint_Kd: var w = v@move")]
    [InlineData("made again in a loop", Stated + "    var v = Sign<P>.init(long)\n    var i = 0\n    while i < 3\n        v = Sign<P>.init(long)\n        v.text = NUMBER\n        i = i + 1\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(long)")]
    public void ASignShowsNoNumberThatEnds(string does, string body, string record)
    {
        CompilationTestHelper.AssertRecordsAtLines(does, Shown("static", body, "short"), record);
        CompilationTestHelper.AssertRecordsAtLines(does, Shown("static", body, "long"), string.Empty);
    }

    // SPEC 8.2.3, 15.3.6: of two premises that state the identity none is preferred, in either order: the region is read as the Origin of one of them.
    [Theory]
    [InlineData(StatedB + Stated)]
    [InlineData(Stated + StatedB)]
    public void ARegionIsTheOriginOfOneOfTwoPremises(string premises)
    {
        foreach (var number in new[] { "y", "short" })
        {
            var errors = CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(Shown("origin b", premises + "    var v = h@move\n    v.text = NUMBER\n", number)));
            Assert.Equal(number == "short", errors.Length != 0);
            Assert.All(errors, x => Assert.Equal("UnprovenConstraint_Kd", x.Code));
        }
    }

    // The clause makes the part at the region the part for ever, and the premise says so of the caller's Origin.
    [Theory]
    [InlineData("short", "UnprovenConstraint_Kd: var v = h@move")]
    [InlineData("y", "")]
    public void APartIsThePartForEver(string number, string record)
    {
        const string Part = "P.(Kind).Part";
        var program = Shown("origin b", $"    {Part}{{b}} is {Part}{{static}}\n    var v = h@move\n    v.text = NUMBER\n", number).Replace("} is ref{static}/i32", "} is " + Part + "{static}")
            .Replace("Store.kept = P.give(self.text)", "P.keep(P.give(self.text))");
        CompilationTestHelper.AssertRecordsAtLines(number, program, record);
    }

    // At any depth of either side, a region stands where the premise has its Origin. In the last row two premises prove the clause together where the region is `static`.
    [Theory]
    [InlineData(SubjectSign, "", "UnprovenConstraint_Kd: var v = h@move")]
    [InlineData(NestedSign, "", "UnprovenConstraint_Kd: var v = h@move")]
    [InlineData(NestedSign, "Option<ref{static}/i32>\n    P.(Kind).Item{static} is ref{static}/i32", "UnprovenConstraint_Kd: var v = h@move")]
    public void ARegionStandsWithinTheClause(string sign, string apart, string record)
    {
        const string Store = "group Store\n    public let zero: i32 = 5\n    public var kept: ref{static}/i32 = Store.zero@ref\n", Whole = "Option<P.(Kind).Item{static}>";
        const string Main = "public func main()\n    let n: i32 = 7\n    use<Word>(n@ref, Store.zero@ref, Sign<Word>.init(Store.zero@ref))\n    Console.writeLine(\"\\(Store.kept@follow)\")\n";
        var program = Store + (apart.Length == 0 ? sign : sign.Replace(Whole, apart)) + Main;
        CompilationTestHelper.AssertRecordsAtLines("shown", program.Replace("NUMBER", "short"), record);
        CompilationTestHelper.AssertRecordsAtLines("shown", program.Replace("NUMBER", "e"), string.Empty);
    }

    [Theory]
    [InlineData("two walkers", TwoWalkers)]
    [InlineData("two cursors", TwoCursors)]
    public void EachOfTwoRegionsIsTheOriginOfItsPremise(string does, string program) => CompilationTestHelper.AssertRecordsAtLines(does, program, string.Empty);

    // The sign's own method, whose premise is the declaration's at the receiver's Origin.
    [Theory]
    [InlineData("ref", "UnprovenConstraint_Kd: var v = self@move")]
    [InlineData("ref{a}", "")]
    public void AMethodOfTheSignShowsNoOther(string other, string record)
        => CompilationTestHelper.AssertRecordsAtLines(other, Shown("static", Stated + "    h@move.swap(long)\n", "long", other), record);

    // The part stands in a Field of a base, of a base's base, comes from the base's own method, in a Case and in the holder's own Case.
    [Theory]
    [InlineData("a Field of the base", "struct H<P> {origin a}: Box<P.(K).X{a}>\n    P is K\n    P.(K).X{a} is Snk{static}\n    public let v: Option<ref{a}/i32>\n    public init(x: P.(K).X{a}) : base(x@move)\n        self.v = .None\n", "init(x@move)", "P.eat(g.x@move, NUMBER)")]
    [InlineData("a Field of the base's base", "struct H<P> {origin a}: Outer<P.(K).X{a}>\n    P is K\n    P.(K).X{a} is Snk{static}\n    public let v: Option<ref{a}/i32>\n    public init(x: P.(K).X{a}) : base(x@move)\n        self.v = .None\n", "init(x@move)", "P.eat(g.x@move, NUMBER)")]
    [InlineData("the base's method", "struct H<P> {origin a}: Box<P.(K).X{a}>\n    P is K\n    P.(K).X{a} is Snk{static}\n    public let v: Option<ref{a}/i32>\n    public init(x: P.(K).X{a}) : base(x@move)\n        self.v = .None\n", "init(x@move)", "P.look(g.out(), NUMBER)")]
    [InlineData("a Case that a Field holds", "struct H<P> {origin a}\n    P is K\n    P.(K).X{a} is Snk{static}\n    public let x: E<P>{a}\n    public let v: Option<ref{a}/i32>\n    public init(x: P.(K).X{a})\n        self.v = .None\n        self.x = .One(x@move)\n", "init(x@move)", "match g.x@move\n        .One(let w) => P.eat(w@move, NUMBER)\n        .Two(let r) => e")]
    [InlineData("the holder's Case", "enum H<P> {origin a}\n    P is K\n    P.(K).X{a} is Snk{static}\n    Full(P.(K).X{a}, Option<ref{a}/i32>)\n", "Full(x@move, .None)", "match g@move\n        .Full(let x, let v) => P.eat(x@move, NUMBER)")]
    public void ASinkIsShownNoNumberThatEnds(string holds, string holder, string made, string take)
    {
        CompilationTestHelper.AssertRecordsAtLines(holds, Fed(holder, made, $"var g = h@move\n    return {take}", "y"), "UnprovenConstraint_Kd: var g = h@move");
        CompilationTestHelper.AssertRecordsAtLines(holds, Fed(holder, made, $"var g = h@move\n    return {take}", "e"), string.Empty);
    }

    // A written Type whose clause names a region of its body is asked once the body's regions have closed (JudgeOccurrence, AwaitsRegions; PLAN G710). Fail-before: the limit for either number.
    [Theory]
    [InlineData("e", "")]
    [InlineData("y", "UnprovenConstraint_Kd: var l: Array<H<P>> = [h@move]")]
    public void ARowOfHoldersIsShownNoNumberThatEnds(string number, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            number,
            Fed("struct H<P> {origin a}\n    P is K\n    P.(K).X{a} is Snk{static}\n    public let x: P.(K).X{a}\n    public let v: Option<ref{a}/i32>\n    public init(x: P.(K).X{a})\n        self.v = .None\n        self.x = x@move\n", "init(x@move)", "var l: Array<H<P>> = [h@move]\n    return P.look(l[0].x@ref, NUMBER)", number),
            record);

    [Fact]
    public void ASignKeepsTheLongNumber()
        => ScalarEmissionTest.EmitFixture("TypeIdentityStatedElsewhere", Shown("static", Stated + "    var v = Sign<P>.init(long)\n    v.text = NUMBER\n", "long"), "5\n");

    private static string Shown(string held, string body, string number, string other = "ref{a}")
        => Signs.Replace("OTHER", other) + $"func use<P>(short: ref/i32, long: ref{{static}}/i32, h: Sign<P>{{{held}}}, y: ref{{{held.Split(' ')[^1]}}}/i32) -> ()\n    P is Kind\n" + body.Replace("NUMBER", number) + "public func main()\n    let n: i32 = 7\n    use<Word>(n@ref, Store.zero@ref, Sign<Word>.init(Store.zero@ref), Store.zero@ref)\n    Console.writeLine(\"\\(Store.kept@follow)\")\n";

    private static string Fed(string holder, string made, string body, string number)
        => Sinks + holder + $"func mk<P>(x: P.(K).X{{static}}) -> H<P>{{static}}\n    P is K\n    P.(K).X{{static}} is Snk{{static}}\n    return H<P>.{made}\n" +
            $"func gen<P>(h: H<P>{{static}}, y: ref{{origin q}}/i32, e: ref{{static}}/i32) -> ref{{static}}/i32\n    P is K\n    P.(K).X{{static}} is Snk{{static}}\n    {body.Replace("NUMBER", number)}\n" +
            "group Store\n    public let zero: i32 = 5\nfunc same(r: ref{static}/i32) -> ref{static}/i32 => r\npublic func main()\n    let n: i32 = 7\n    Console.writeLine(\"\\(gen<S>(mk<S>(Snk.init(same)), n@ref, Store.zero@ref)@follow)\")\n";
}
