// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.1, 15.2.3, 15.3.6, 15.6.5 (PLAN G4157, G4158): a Type that a `var` infers owes each clause of its declaration at the Origins that its regions are read as, as a written Type and a
// call's own Types owe theirs.
public partial class TypeIdentityTest
{
    // What a job, a sign and a desk hold is logged when they end, and shown later; a note keeps for ever what its part gives.
    private const string InferredHolders =
        """
        contract Show
            func show(self: ref/Self) -> i32
        contract Gives<T>
            func take(self: ref/Self) -> T
        contract File
            func file(self: ref/Self) -> ()
        contract Hold<E>
            func put(self: uniq/Self, e: E)
        struct Tag {origin c}
            Self is Copy
            Self is Show
            Self is Gives<ref{c}/i32>
            public let n: ref{c}/i32
            public init(n: ref{c}/i32) => self.n = n
            public func show(self: ref/Self) -> i32 => self.n@follow
            public func take(self: ref/Self) -> ref{c}/i32 => self.n
        group Store
            public let zero: i32 = 5
            public let five: Tag{static} = Tag.init(Store.zero@ref)
            public var log: Array<() -> i32> = []
            public var kept: ref{static}/i32 = Store.zero@ref
        contract Kind
            associate Part{origin s}
            func give(y: ref{origin s}/i32) -> Self.Part{s}
        struct Word
            Self is Kind
            associate Part{origin s} is Tag{s}
            public func give(y: ref{origin s}/i32) -> Tag{s} => Tag.init(y)
        struct Job<T>
            T is Show and Copy
            T is Owned
            public var held: T
            public init(held: T) => self.held = held
            drop
                let t = self.held
                Store.log.append(func [t] () -> i32 => t.show())
        struct Look<s/T>
            s is owner or ref
            T is Show and Copy
            Self is Copy
            Self is Show
            public let held: s/T
            public init(held: s/T) => self.held = held
            public func show(self: ref/Self) -> i32 => self.held.show()
        struct Sign<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is Show and Owned
            public var text: ref{a}/i32
            public init(text: ref{a}/i32) => self.text = text
            drop
                let t = P.give(self.text)
                Store.log.append(func [t@move] () -> i32 => t.show())
        struct Note<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is Gives<ref{static}/i32>
            public var text: ref{a}/i32
            public init(text: ref{a}/i32) => self.text = text
            drop
                let t = P.give(self.text)
                Store.kept = t.take()
        struct Case<T>
            T is Show and Copy
            public var held: T
            public init(held: T) => self.held = held
            Self is File when T is Owned
                public func file(self: ref/Self) -> ()
                    let t = self.held
                    Store.log.append(func [t] () -> i32 => t.show())
        struct Desk<B>
            B is File
            public var box: B
            public init(box: B) => self.box = box@move
            drop
                self.box.file()
        struct Box {origin c}
            Self is Hold<ref{c}/i32>
            public var v: ref{c}/i32
            public init(v: ref{c}/i32) => self.v = v
            public func put(self: uniq/Self, e: ref{c}/i32) => self.v = e
        struct Both<S, B, E>
            B is Hold<E>
            public var sign: S
            public var box: B
            public var item: E
            public init(sign: S, box: B, item: E)
                self.sign = sign@move
                self.box = box@move
                self.item = item@move

        """;

    private const string OwnedPart = "    P.(Kind).Part{static} is Show and Owned\n";
    private const string GivingPart = "    P.(Kind).Part{static} is Gives<ref{static}/i32>\n";
    private const string Unclosed = "    let none: Option<ref{origin y}/i32> = .None\n    let k: ref{y}/i32 = NUMBER\n";

    // Fail-before: each was accepted where NUMBER is the short one, and what was logged or kept read a dead frame.
    [Theory]
    [InlineData("a job", "", "    var v = Job.init(Tag.init(e))\n    v.held = Tag.init(NUMBER)\n", "var v = Job.init(Tag.init(e))")]
    [InlineData("a value of another var", "", "    var u = Tag.init(e)\n    var v = Job.init(Tag.init(e))\n    u = Tag.init(NUMBER)\n    v.held = u\n", "var v = Job.init(Tag.init(e))")]
    [InlineData("a Pattern's binding", "", "    let o = Option.Some(Job.init(Tag.init(e)))\n    match o@move\n        .Some(var v)\n            v.held = Tag.init(NUMBER)\n        .None => ()\n", ".Some(var v)")]
    [InlineData("a job over a pair's Type", "", "    let t = Tag.init(e)\n    var v = Job.init(Look.init(Store.five@ref))\n    v.held = Look.init(TAG)\n", "var v = Job.init(Look.init(Store.five@ref))")]
    [InlineData("a sign of a known Type", "", "    var v = Sign<Word>.init(e)\n    v.text = NUMBER\n", "var v = Sign<Word>.init(e)")]
    [InlineData("signs in an Array", "", "    var v = [Sign<Word>.init(e)]\n    v[0].text = NUMBER\n", "var v = [Sign<Word>.init(e)]")]
    [InlineData("a path whose condition is Owned", "", "    var v = Desk.init(Case.init(Tag.init(e)))\n    v.box.held = Tag.init(NUMBER)\n", "var v = Desk.init(Case.init(Tag.init(e)))")]
    [InlineData("a sign of P", OwnedPart, "    var v = Sign<P>.init(e)\n    v.text = NUMBER\n", "var v = Sign<P>.init(e)")]
    [InlineData("a note of P", GivingPart, "    var v = Note<P>.init(e)\n    v.text = NUMBER\n", "var v = Note<P>.init(e)")]
    [InlineData("a sign in a Closure", OwnedPart, "    let f = func [short, e] () -> ()\n        var v = Sign<P>.init(e)\n        v.text = NUMBER\n    f()\n", "var v = Sign<P>.init(e)")]
    [InlineData("beside a clause that the relations of the body prove", OwnedPart, "    let one: i32 = 1\n    let two: i32 = 2\n    var b = Box.init(one@ref)\n    var i = two@ref\n    var v = Both.init(Sign<P>.init(e), b@move, i)\n    v.sign.text = NUMBER\n", "var v = Both.init(Sign<P>.init(e), b@move, i)")]
    public void AHolderHoldsNoNumberThatEnds(string does, string premises, string body, string at)
    {
        CompilationTestHelper.AssertRecordsAtLines(does, Holding(premises, body, "short"), "UnprovenConstraint_Kd: " + at);
        CompilationTestHelper.AssertRecordsAtLines(does, Holding(premises, body, "e"), string.Empty);
    }

    // SPEC 15.3.6, 15.6.5: a bound that is a region without a candidate gives the holder's region none, so the clause is proven at `static`, which the region then outlives: the chain from the short
    // number fails at the relation that leads into it. Fail-before: accepted, and a dead frame was read.
    [Theory]
    [InlineData("a job", "", "    var v = Job.init(Tag.init(e))\n    v.held = Tag.init(k)\n", "v.held = Tag.init(k)")]
    [InlineData("a sign of P", OwnedPart, "    var v = Sign<P>.init(e)\n    v.text = k\n", "v.text = k")]
    [InlineData("a note of P", GivingPart, "    var v = Note<P>.init(e)\n    v.text = k\n", "v.text = k")]
    public void ARegionOutlivesWhatItsClauseIsProvenAt(string does, string premises, string body, string at)
    {
        CompilationTestHelper.AssertRecordsAtLines(does, Holding(premises, Unclosed + body, "short"), "UnprovenOriginRelation_Kd: " + at);
        CompilationTestHelper.AssertRecordsAtLines(does, Holding(premises, Unclosed + body, "e"), string.Empty);
    }

    // A pair's own layer has the Origin in the case of a borrow alone. Fail-before: the first was accepted, and a dead frame was read.
    [Theory]
    [InlineData("origin b", "UnprovenConstraint_Kd: var v = Job.init(Look.init(first))")]
    [InlineData("static", "")]
    public void AJobOverAPairHoldsNoNumberThatEnds(string next, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            next,
            Holding(string.Empty, "    fill(Store.five@ref, Store.five@ref)\n", "e") + $"func fill<s/T>(first: s{{static}}/T, next: s{{{next}}}/T) -> ()\n    s is owner or ref\n    T is Show and Copy and Owned\n    var v = Job.init(Look.init(first))\n    v.held = Look.init(next)\n",
            record);

    // Two Origins of the signature that its premises make one are one where the region is read, whichever of them the clause's premise names.
    [Theory]
    [InlineData("b")]
    [InlineData("c")]
    public void AClauseStatedAtAnEqualOriginServes(string stated)
    {
        var program =
            Holding(string.Empty, "    show<Word>(short, short)\n", "e") + $"struct Card<P> {{origin a}}\n    P is Kind\n    P.(Kind).Part{{a}} is Show\n    public var text: ref{{a}}/i32\n    public init(text: ref{{a}}/i32) => self.text = text\n" +
                $"func show<P>(x: ref{{origin b}}/i32, y: ref{{origin c}}/i32) -> ()\n    P is Kind\n    b outlives c\n    c outlives b\n    P.(Kind).Part{{{stated}}} is Show\n    var v = Card<P>.init(x)\n    v.text = y\n";
        CompilationTestHelper.AssertRecordsAtLines(stated, program, string.Empty);
    }

    // SPEC 8.10, 10.7: a maker of a longer Origin serves at each shorter one, the meet of what a `var` takes (15.3.6) included; an eater of a long number does not take a short one. Fail-before: the
    // eater was accepted and kept a dead frame's number.
    [Theory]
    [InlineData("two makers", "    var m = Maker.init(f, x)\n    m = Maker.init(f, y)\n")]
    [InlineData("a number of the body", "    let near = 3\n    var m = Maker.init(f, x)\n    m.last = near@ref\n    m.last = y\n")]
    [InlineData("a number of a loop", "    let near = [1, 2, 3]\n    var m = Maker.init(f, x)\n    for i in near@ref => m.last = i\n")]
    public void AMakerServesAtEachShorterOrigin(string does, string body)
        => CompilationTestHelper.AssertRecordsAtLines(does, Making("F is Callable<() -> ref{a}/i32>\n    F is Callable<() -> ref{b}/i32>\n    F is Copy", body), string.Empty);

    [Theory]
    [InlineData("short", "UnprovenOriginRelation_Kd: var m = Eater.init(f@move, e)")]
    [InlineData("e", "")]
    public void AnEaterTakesNoShorterNumber(string number, string record)
        => CompilationTestHelper.AssertRecordsAtLines(number, Making("F is Callable<(ref{static}/i32) -> ()>", "    var m = Eater.init(f@move, e)\n    m.last = " + number + "\n"), record);

    // SPEC 14.9.2 step 2, 15.6.1 (PLAN G4176): the common Type of parts that differ has the meet of their Origins, which none of them has, so the place that forms it owes its clauses there: a selection, a
    // list, a result that no declaration states, whoever takes it. Fail-before: accepted.
    [Theory]
    [InlineData("one of two in a let", "    let v = if n > 3 => one@move else => two@move\n", "let v = if n > 3 => one@move else => two@move")]
    [InlineData("one of two by a match", "    let v = match n\n        5 => one@move\n        _ => two@move\n", "let v = match n")]
    [InlineData("one of two in a Tuple", "    let v = if n > 3 => (one@move, 1) else => (two@move, 2)\n", "let v = if n > 3 => (one@move, 1) else => (two@move, 2)")]
    [InlineData("a temporary", "    let w = (if n > 3 => one@move else => two@move).seen\n", "let w = (if n > 3 => one@move else => two@move).seen")]
    [InlineData("a list", "    let v = [one@move, two@move]\n", "let v = [one@move, two@move]")]
    [InlineData("a Dictionary's values", "    let v = [1: one@move, 2: two@move]\n", "let v = [1: one@move, 2: two@move]")]
    [InlineData("one of two in a var, in parentheses", "    var v = (if n > 3 => one@move else => two@move)\n", "var v = (if n > 3 => one@move else => two@move)")]
    [InlineData("a function's result", "    let f = func [one@move, two@move, n] () => if n > 3 => one@move else => two@move\n    let w = f@move().seen\n", "let f = func [one@move, two@move, n] () => if n > 3 => one@move else => two@move")]
    [InlineData("two returns", "    let f = func [one@move, two@move, n] ()\n        if n > 3 => return one@move\n        return two@move\n    let w = f@move().seen\n", "let f = func [one@move, two@move, n] ()")]
    public void APlaceFormsNoHolderThatNoPremiseGives(string does, string body, string at)
    {
        CompilationTestHelper.AssertRecordsAtLines(does, Choosing(string.Empty, body), "UnprovenConstraint_Kd: " + at);
        CompilationTestHelper.AssertRecordsAtLines(does + ", stated at the meet", Choosing("    P.(Kind).Part{a and b} is ref{a and b}/i32\n", body), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(does + ", one of a and b the meet", Choosing("    a outlives b\n", body), string.Empty);
    }

    // Fail-before: an internal error, since the part's Type is formed at the meet, where nothing says what it is.
    [Fact]
    public void AChosenHolderHasNoPartThatNoPremiseGives()
    {
        const string Body = "    let v = if n > 3 => one@move else => two@move\n    let w = v.part@move\n";
        CompilationTestHelper.AssertRecordsAtLines("not stated", Choosing(string.Empty, Body), "UnprovenConstraint_Kd: let v = if n > 3 => one@move else => two@move");
        CompilationTestHelper.AssertRecordsAtLines("stated at the meet", Choosing("    P.(Kind).Part{a and b} is ref{a and b}/i32\n", Body), string.Empty);
    }

    [Fact]
    public void AJobLogsTheLongNumber()
        => ScalarEmissionTest.EmitFixture("TypeIdentityInferredHolders", Holding(OwnedPart, "    var v = Job.init(Tag.init(e))\n    v.held = Tag.init(NUMBER)\n    var w = Sign<P>.init(e)\n    w.text = NUMBER\n", "e"), "5\n5\n");

    private static string Choosing(string premise, string body)
        => "contract Kind\n    associate Part{origin s}\nstruct Case<P> {origin a}\n    P is Kind\n    P.(Kind).Part{a} is ref{a}/i32\n    public let seen: ref{a}/i32\n    public let part: P.(Kind).Part{a}\n    public init(seen: ref{a}/i32, part: P.(Kind).Part{a})\n        self.seen = seen\n        self.part = part@move\n" +
            "func pick<P>(one: Case<P>{origin a}, two: Case<P>{origin b}, n: i32) -> i32\n    P is Kind\n    P.(Kind).Part{a} is ref{a}/i32\n    P.(Kind).Part{b} is ref{b}/i32\n" + premise + body + "    return n\npublic func main() => ()\n";

    private static string Making(string premises, string body)
        => "struct Maker<F> {origin a}\n    F is Callable<() -> ref{a}/i32>\n    public let make: F\n    public var last: ref{a}/i32\n    public init(make: F, last: ref{a}/i32)\n        self.make = make@move\n        self.last = last\n" +
            "struct Eater<F> {origin a}\n    F is Callable<(ref{a}/i32) -> ()>\n    public let eat: F\n    public var last: ref{a}/i32\n    public init(eat: F, last: ref{a}/i32)\n        self.eat = eat@move\n        self.last = last\n    drop\n        self.eat(self.last)\n" +
            $"func pick<F>(f: F, x: ref{{origin a}}/i32, y: ref{{origin b}}/i32, short: ref/i32, e: ref{{static}}/i32) -> i32\n    {premises}\n{body}    return m.last@follow\npublic func main() => ()\n";

    private static string Holding(string premises, string body, string number)
        => InferredHolders + "func use<P>(short: ref/i32, e: ref{static}/i32) -> ()\n    P is Kind\n" + premises + body.Replace("NUMBER", number).Replace("TAG", number == "short" ? "t@ref" : "Store.five@ref") +
            "public func main()\n    let n: i32 = 7\n    use<Word>(n@ref, Store.zero@ref)\n    let log = Store.log@exchange([])\n    for f in log => Console.writeLine(\"\\(f())\")\n";
}
