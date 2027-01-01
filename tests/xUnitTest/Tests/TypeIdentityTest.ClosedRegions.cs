// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.2.3, 15.3.6, 15.6.4, 15.6.5: a clause of a Type that names a region of a body is asked once the body's regions have closed, each region read as its candidate, whoever
// forms the Type: a call, a construction, a written Type, a Case. The candidate counts every later write of its own body, the region outlives it, and the two pass each other's Loans.
// Where the declaration that forms the Type fails, a later call asks the same clause of the same Type again; SPEC 23.1.2 leaves it open whether that one has a record too (`...`).
// `guard` marks a row whose answer must not change where the regions are read as their candidates.
public partial class TypeIdentityTest
{
    private const string Lives = "Show and Copy and Owned";
    private const string IsLong = "ref{static}/i32";
    private const string GivesLong = "Gives<ref{static}/i32>";

    // A shop's Types: what a sign, a card or a box names is logged, and shown when the body that filed it has ended. CLAUSE is what a holder asks of the part that `P` gives.
    private const string Filing =
        """
        group Store
            public let zero: i32 = 5
            public var log: Array<() -> i32> = []
        contract Show
            func show(self: ref/Self) -> i32
        contract Gives<R>
            func gives(self: ref/Self) -> R
        contract File
            func file(self: ref/Self) -> ()
        contract Kind
            associate Part{origin s}
            func give(y: ref{origin s}/i32) -> Self.Part{s}
        struct Tag {origin c}
            Self is Copy
            Self is Show
            Self is Gives<ref{c}/i32>
            public let n: ref{c}/i32
            public init(n: ref{c}/i32) => self.n = n
            public func show(self: ref/Self) -> i32 => self.n@follow
            public func gives(self: ref/Self) -> ref{c}/i32 => self.n
        struct Word
            Self is Kind
            associate Part{origin s} is PART
            public func give(y: ref{origin s}/i32) -> PART => MADE
        struct Sign<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is CLAUSE
            public var text: ref{a}/i32
            public init(text: ref{a}/i32) => self.text = text
            public func set(self: uniq/Self, y: ref{a}/i32) -> () => self.text = y
            public func file(self: ref/Self) -> ()
                let t = P.give(self.text)TAKEN
                Store.log.append(func [t] () -> i32 => SHOWN)
        struct Card<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is CLAUSE
            public var text: Option<ref{a}/i32>
            public init() => self.text = .None
            public func file(self: ref/Self) -> ()
                match self.text
                    .Some(let y) => Sign<P>.init(y).file()
                    .None => ()
        enum Slot<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is CLAUSE
            Full(ref{a}/i32)
            Empty
        struct Box<T>
            T is Copy
            public var held: T
            public init(held: T) => self.held = held
            Self is File when T is ref{static}/i32
                public func file(self: ref/Self) -> ()
                    let t = self.held
                    Store.log.append(func [t] () -> i32 => t@follow)
        struct Job<B>
            B is File
            public var box: B
            public init(box: B) => self.box = box@move
            public func run(self: ref/Self) -> () => self.box.file()

        """;

    // A label takes a title that lives as long as its slot asks; the names that the title is one of are replaced where LATE stands, `more` is a second list.
    private const string Labels =
        """
        contract Slot<V>
            func put(self: uniq/Self, value: V)
        struct Label {origin a}
            Self is Slot<ref{a}/string>
            public var text: ref{a}/string
            public init(text: ref{a}/string) => self.text = text
            public func put(self: uniq/Self, value: ref{a}/string) => self.text = value
        struct Pen<Y> {origin o}
            Y is Slot<ref{o}/string>
            public var text: ref{o}/string
            public init(text: ref{o}/string) => self.text = text
            public func write(self: ref/Self, to: uniq/Y) => to.put(self.text)
        func store<Y>(s: uniq/Y, t: ref{origin o}/string)
            Y is Slot<ref{o}/string>
            s.put(t)
        func each<X, F>(s: uniq/X, f: uniq/F)
            F is Callable<uniq, (uniq/X) -> ()>
            f(s)
        func relabel<X>(slot: uniq/X, names: uniq{origin a}/Array<string>, more: uniq{a}/Array<string>)
            X is Slot<ref{a}/string>
        BODYLATEpublic func main()
            var names: Array<string> = ["first of the names, long enough for the heap"]
            var more: Array<string> = ["first of the second list, long enough for the heap"]
            var other = "another name, long enough for the heap as well"
            var slot = Label.init(other@ref)
            relabel(slot@uniq, names@uniq, more@uniq)
            Console.writeLine(slot.text)

        """;

    // A list of what is logged when it is filed.
    private const string Tasks =
        """
        struct Tasks<T>
            T is CLAUSE
            public var items: Array<T> = []
            public init() => ()
            public func withRoom(n: i32) -> Self => Self.init()
            public func add(self: uniq/Self, t: T) -> () => self.items.append(t)
            public func file(self: ref/Self) -> ()
                for i in self.items@ref
                    let t = i@follow
                    Store.log.append(func [t] () -> i32 => SHOWN)

        """;

    // A job keeps a box whose path holds for a number that lives for ever; `Last` files its box when it ends.
    private const string Last = "struct Last<B>\n    B is File\n    public var box: B\n    public init(box: B) => self.box = box@move\n    drop => self.box.file()\n";

    // A filer hands what it was told to `P` when it ends, and `P` takes a number that lives for ever.
    private const string Filer = "contract Takes<R>\n    func take(self: ref/Self, r: R) -> ()\nstruct Filer<P> {origin a}\n    P is Takes<ref{a}/i32>\n    public let p: P\n    public var text: Option<ref{a}/i32>\n    public init(p: P)\n        self.p = p@move\n        self.text = .None\n    drop\n        match self.text\n            .Some(let r) => self.p.take(r)\n            .None => ()\n" +
        "func hang<Q>(q: Q, short: ref/i32, e: ref{static}/i32) -> ()\n    Q is Takes<ref{static}/i32>\n    DECLARED\n    v.text = .Some(NUMBER)\n";

    // A box between two numbers, whose path holds where they are lent alike.
    private const string Near = "struct Near<T> {origin a}\n    T is Copy\n    public var held: T\n    public var lim: ref{a}/i32\n    public init(held: T, lim: ref{a}/i32)\n        self.held = held\n        self.lim = lim\n    Self is File when T is ref{a}/i32\n        public func file(self: ref/Self) -> () => ()\n";

    private const string Ask = "struct Ask<P> {origin a}\n    P is Gives<ref{a}/i32>\n    public var text: ref{a}/i32\n    public init(text: ref{a}/i32) => self.text = text\n    public func count(self: ref/Self) -> i32 => 1\nfunc ask<P>(x: ref{origin s}/i32, short: ref{origin t}/i32, e: ref{static}/i32) -> i32\n";
    private const string AskTwo = Ask + "    P is Gives<ref{static}/i32>\n    P is Gives<ref{s}/i32>\n    var v = Ask<P>.init(e)\n    v.text = NUMBER\n    return v.count()\n";

    // An errand takes a number that lives for ever, or a thing that can save itself.
    private const string Errand = "contract Saves\n    func save(self: ref/Self) -> i32\nstruct Errand<B>\n    B is Copy\n    B is ref{static}/i32 or Saves\n    public var box: B\n    public init(box: B) => self.box = box\n    public func count(self: ref/Self) -> i32 => 1\n";

    // What a spot lends at `b` is its number at `a`, by a parameter that says that a outlives b.
    private const string Spot = "contract Lends\n    associate Out\n    associate Long\n    func lend(self: ref/Self) -> Self.Out\n    func pick(self: ref/Self, o: Self.Out) -> Self.Long\nstruct Spot<T> {origin a, origin b}\n    T is Copy\n    public var held: T\n    public var num: ref{a}/i32\n    public var lim: ref{b}/i32\n    public init(held: T, num: ref{a}/i32, lim: ref{b}/i32)\n        self.held = held\n        self.num = num\n        self.lim = lim\n" +
        "    Self is Lends when T is ref{static}/i32\n        associate Lends.Out is Option<ref{b}/ref{a}/i32>\n        associate Lends.Long is ref{b}/i32\n        public func lend(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n        public func pick(self: ref/Self, o: Option<ref{b}/ref{a}/i32>) -> ref{b}/i32 => self.num\nfunc keep<B>(b: ref/B) -> B.(Lends).Long\n    B is Lends\n    return b.pick(b.lend())\n";

    // A clause of a trio names its Origin, another one a Type argument with an Origin of the body.
    private const string Trio = "contract Hold<E>\n    func put(self: uniq/Self, e: E)\nstruct Crate {origin c}\n    Self is Hold<ref{c}/i32>\n    public var v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func put(self: uniq/Self, e: ref{c}/i32) => self.v = e\n" +
        "struct Trio<P, B, E> {origin a}\n    P is Kind\n    P.(Kind).Part{a} is CLAUSE\n    B is Hold<E>\n    public let text: ref{a}/i32\n    public var box: B\n    public var item: E\n    public init(text: ref{a}/i32, box: B, item: E)\n        self.text = text\n        self.box = box@move\n        self.item = item@move\n";

    // `last` keeps what `held` lends where both are lent alike.
    private const string Mixed = "contract Mixes\n    func mix(self: uniq/Self) -> ()\nstruct Mixed<T> {origin a}\n    T is Copy\n    public var held: T\n    public var last: ref{a}/string\n    public init(held: T, last: ref{a}/string)\n        self.held = held\n        self.last = last\n    Self is Mixes when T is ref{a}/string\n        public func mix(self: uniq/Self) -> () => self.last = self.held\n" +
        "func mixAll<B>(b: uniq/B) -> ()\n    B is Mixes\n    b.mix()\nfunc keep(names: uniq{origin s}/Array<string>, other: ref{s}/string) -> ()\n    var v = Mixed.init(names@follow[0]@ref, other)\n    mixAll(v@uniq)\n    let l = v.last\nLATE    Console.writeLine(l)\npublic func main() => ()\n";

    // The two Options that `pick` gives are lent alike, and one of them is kept for ever.
    private const string Picking = "group Store\n    public let zero: i32 = 5\n    public var kept: ref{static}/i32 = Store.zero@ref\ncontract Gives<R>\n    func gives(self: ref/Self) -> R\ncontract Kind\n    associate Part{origin s}\n" +
        "func pick<P>(p: ref/P) -> (Option<ref{origin c}/i32>, Option<ref{c}/i32>)\n    P is Kind\n    P.(Kind).Part{c} is ref{c}/i32\n    P is Gives<P.(Kind).Part{c}>\n    let q: P.(Kind).Part{c} = p.gives()\n    let r: ref{c}/i32 = q\n    return (.Some(r), .Some(r))\n" +
        "func use<P>(p: ref/P, short: ref{origin s}/i32) -> ()\n    P is Kind\n    P.(Kind).Part{s} is ref{s}/i32\n    P is Gives<ref{s}/i32>\n    var t = pick(p)\n    t.0 = .Some(short)\n    match t.1\n        .Some(let r) => Store.kept = r\n        .None => ()\npublic func main() => ()\n";

    private const string Write = "func write(slot: uniq/ref{origin a}/i32, y: ref{a}/i32) -> () => slot@follow = y\n";
    private const string Push = "func push<T>(t: T) -> ()\n    T is Show and Copy and Owned\n    Store.log.append(func [t] () -> i32 => t.show())\n";
    private const string RunOnce = "func run<F>(f: uniq/F) -> ()\n    F is Callable<uniq, () -> ()>\n    f()\n";

    private const string Title = "    var title = names@follow[0]@ref\n";

    // SPEC 15.6.4: the callee may use as its premise that the title is lent for as long as the slot asks, and keep it there, so the names stay lent to the slot, in each case of a pair too (8.15.2).
    // Without that the label shows freed text.
    [Theory]
    [InlineData("by a function", Title + "    store(slot, title)\n")]
    [InlineData("in a Closure", Title + "    var f = func [slot, title] () -> () => store(slot, title)\n    f()\n")]
    [InlineData("in a Closure of a Closure", Title + "    var f = func [slot, title] () -> ()\n        var g = func [slot, title] () -> () => store(slot, title)\n        g()\n    f()\n")]
    [InlineData("by a Closure handed over", Title + "    var f = func [title] (s: uniq/X) -> () => store(s, title)\n    each(slot, f@uniq)\n")]
    [InlineData("in a Closure that names the title's region alone", Title + "    let f = func [] (s: uniq/X, t: ref{title}/string) -> ()\n        var own = t\n        store(s, own)\n    f(slot, title)\n")]
    [InlineData("by a pen of a Closure", Title + "    var f = func [slot, title] () -> ()\n        var own = title\n        var pen = Pen<X>.init(own)\n        pen.write(slot)\n    f()\n")]
    [InlineData("lent after the Closure", "    var title = more@follow[0]@ref\n    let f = func [] (s: uniq/X, t: ref{title}/string) -> () => store(s, t)\n    title = names@follow[0]@ref\n    f(slot, title)\n")]
    [InlineData("by a function with a pair", Title + "    store(slot, title)\n", true)]
    [InlineData("in a Closure of a function with a pair", Title + "    var f = func [slot, title] () -> ()\n        var own = title\n        store(slot, own)\n    f()\n", true)]
    public void AClauseProvenAtACandidatePassesItsLoan(string does, string body, bool pairs = false)
    {
        CompilationTestHelper.AssertRecordsAtLines(does, Labelled(body, "    names@follow = [\"second\"]\n", pairs), "ComparisonLoanConflict_Kd: names@follow = [\"second\"]");
        CompilationTestHelper.AssertRecordsAtLines(does, Labelled(body, string.Empty, pairs), string.Empty);
    }

    // SPEC 15.6: a function that has the slot past a shared layer keeps nothing there, so the names may be replaced after it, though its clause was proven at the title's candidate.
    [Fact]
    public void AClauseOfASlotThatIsOnlyReadPassesNoLoan()
        => CompilationTestHelper.AssertRecordsAtLines(
            "only read",
            Labelled(Title + "    size(slot@follow@ref, title)\n", "    names@follow = [\"second\"]\n", false) + "func size<Y>(s: ref/Y, t: ref{origin o}/string)\n    Y is Slot<ref{o}/string>\n    Console.writeLine(t)\n",
            string.Empty);

    // The same where the clause is the condition of a path: `last` keeps what `held` lends.
    [Theory]
    [InlineData("    names@follow = [\"second\"]\n", "ComparisonLoanConflict_Kd: names@follow = [\"second\"]")]
    [InlineData("", "")]
    public void APathProvenAtACandidatePassesItsLoan(string late, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            late,
            Mixed.Replace("LATE", late, StringComparison.Ordinal),
            record);

    [Fact]
    public void ALabelShowsTheTitleThatItWasGiven()
        => ScalarEmissionTest.EmitFixture("TypeIdentityClosedRegionLoan", Labelled(Title + "    var f = func [title] (s: uniq/X) -> () => store(s, title)\n    each(slot, f@uniq)\n", string.Empty, false), "first of the names, long enough for the heap\n");

    // A method of a `var` holder asks the clauses of the holder's Type, as the construction does.
    [Theory]
    [InlineData(Lives)]
    [InlineData(IsLong)]
    [InlineData(GivesLong)]
    public void AVarHolderIsCalled(string clause)
        => AssertFiled(clause, clause, string.Empty, "    var v = Sign<P>.init(e)\n    v.text = NUMBER\n    v.file()\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(e) | ...");

    // SPEC 15.4.4: the Origin that a written Type omits is the local's own region, so the Type is judged once that region has closed, as a part of another Type too.
    [Theory]
    [InlineData(Lives, "var v: Sign<P> = Sign<P>.init(e)", "    v.text = NUMBER\n    v.file()\n")]
    [InlineData(IsLong, "var v: Sign<P> = Sign<P>.init(e)", "    v.text = NUMBER\n    v.file()\n")]
    [InlineData(GivesLong, "var v: Sign<P> = Sign<P>.init(e)", "    v.text = NUMBER\n    v.file()\n")]
    [InlineData(Lives, "var v: Array<Sign<P>> = [Sign<P>.init(e)]", "    v[0].text = NUMBER\n    v[0].file()\n")]
    [InlineData(Lives, "var v: (Sign<P>, i32) = (Sign<P>.init(e), 1)", "    v.0.text = NUMBER\n    v.0.file()\n")]
    public void AWrittenHolderIsJudgedOnceItsRegionsHaveClosed(string clause, string written, string body)
        => AssertFiled(written, clause, string.Empty, $"    {written}\n{body}", $"UnprovenConstraint_Kd: {written} | ...");

    // The same below an Option, where the later value fails at its own construction.
    [Fact]
    public void AWrittenOptionOfAHolderIsJudgedOnceItsRegionsHaveClosed()
        => AssertFiled("an Option", Lives, string.Empty, "    var v: Option<Sign<P>> = .Some(Sign<P>.init(e))\n    v = .Some(Sign<P>.init(NUMBER))\n    match v@ref\n        .Some(let s) => s.file()\n        .None => ()\n", "UnprovenConstraint_Kd: v = .Some(Sign<P>.init(NUMBER))");

    // SPEC 15.4.4, 15.6.1: a holder that begins empty has the local's own region, whatever forms it: a construction, a Case, the expected Type alone.
    [Theory]
    [InlineData(Lives, "var v = Card<P>.init()", "    v.text = .Some(NUMBER)\n    v.file()\n", " | ...")]
    [InlineData(IsLong, "var v = Card<P>.init()", "    v.text = .Some(NUMBER)\n    v.file()\n", " | ...")]
    [InlineData(GivesLong, "var v = Card<P>.init()", "    v.text = .Some(NUMBER)\n    v.file()\n", " | ...")]
    [InlineData(Lives, "var v: Card<P> = Card.init()", "    v.text = .Some(NUMBER)\n    v.file()\n", " | ...")]
    [InlineData(IsLong, "var v = Slot<P>.Empty", "    v = .Full(NUMBER)\n    match v\n        .Full(let y) => Console.writeLine(\"\\(y@follow)\")\n        .Empty => ()\n", "")]
    [InlineData(IsLong, "var v: Slot<P> = .Empty", "    v = .Full(NUMBER)\n    match v\n        .Full(let y) => Console.writeLine(\"\\(y@follow)\")\n        .Empty => ()\n", "")]
    public void AHolderThatBeginsEmptyTakesTheLocalsRegion(string clause, string declared, string body, string dependent)
        => AssertFiled(declared, clause, string.Empty, $"    {declared}\n{body}", "UnprovenConstraint_Kd: " + declared + dependent);

    // SPEC 15.3.6: the candidate counts every later write of its own body, whatever writes and wherever the call stands. A nested body's write gives a region around it no bound (15.6.5): there the candidate stays `static`, the clause
    // holds, and the write fails in the Closure.
    [Theory]
    [InlineData("a function that writes", Write, "    write(v.text@uniq, NUMBER)\n    v.file()\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(e) | ...")]
    [InlineData("an exchange", "", "    let old = v.text@exchange(NUMBER)\n    v.file()\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(e) | ...")]
    [InlineData("a swap", "", "    var other = NUMBER\n    v.text@swap(other@uniq)\n    v.file()\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(e) | ...")]
    [InlineData("the next round of a loop", "", "    for i in 0..2\n        v.file()\n        v.text = NUMBER\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(e) | ...")]
    [InlineData("a branch behind the call", "", "    v.file()\n    if e@follow > 3 => v.text = NUMBER\n", "UnprovenConstraint_Kd: var v = Sign<P>.init(e) | ...")]
    [InlineData("a Closure that writes", "", "    var g = func [v@uniq, NUMBER] () -> () => v@follow.text = NUMBER\n    g()\n    v.file()\n", "UnprovenOriginRelation_Kd: var g = func [v@uniq, NUMBER] () -> () => v@follow.text = NUMBER")]
    public void ALateWriteCounts(string does, string more, string body, string records)
        => AssertFiled(does, Lives, more, "    var v = Sign<P>.init(e)\n" + body, records);

    // The same of a region in a Type argument: a function named through the Type makes the list, an exchange empties it; where the argument is written with its Origin, the late write alone fails.
    [Theory]
    [InlineData("    var v = Tasks<ref/i32>.withRoom(8)\n    v.add(e)\n    v.add(NUMBER)\n    v.file()\n", "UnprovenConstraint_Kd: var v = Tasks<ref/i32>.withRoom(8) | ...")]
    [InlineData("    var v = Tasks<ref/i32>.init()\n    v.add(e)\n    let old = v@exchange(Tasks.init())\n    old.file()\n    v.add(NUMBER)\n", "UnprovenConstraint_Kd: var v = Tasks<ref/i32>.init() | ...")]
    [InlineData("    var v: Tasks<ref{static}/i32> = Tasks.init()\n    v.add(e)\n    v.add(NUMBER)\n    v.file()\n", "UnprovenOriginRelation_Kd: v.add(NUMBER)")] // guard
    public void AListTakesNumbersThatLiveForEver(string body, string record)
        => AssertFiled(body, IsLong, string.Empty, body, record);

    // SPEC 15.2.3, 15.3.6: a region without a candidate is not read as anything, so it bounds the holder's region by nothing. That region is proven at its candidate, `static`, and has to outlive `static`, which fails where the number enters.
    [Theory]
    [InlineData("called", "", "    var v = Sign<P>.init(e)\n    v.text = k\n    v.file()\n", "v.text = k")]
    [InlineData("written", "", "    var v: Sign<P> = Sign<P>.init(e)\n    v.text = k\n    v.file()\n", "v.text = k")]
    [InlineData("asked in a Closure", Push, "    var v = e\n    let f = func [] (t: ref{v}/i32) -> () => push(Tag.init(t))\n    v = k\n    f(v)\n", "v = k")]
    public void ARegionWithoutACandidateIsNotRead(string does, string more, string body, string at)
        => AssertFiled(does, Lives, more, Unclosed + body, "UnprovenOriginRelation_Kd: " + at);

    // SPEC 15.2.3: nor is it read through its chain: the short number that enters by one chain would be kept for ever by the other. It has no valid twin: with a number that lives for ever the call is refused alike. A guard.
    [Fact]
    public void ARegionWithoutACandidateIsNotReadThroughItsChain()
        => CompilationTestHelper.AssertRecordsAtLines(
            "a pair of Options",
            Picking,
            "UnprovenConstraint_Kd: var t = pick(p)");

    // SPEC 15.6.5: a nested body reads a region of a body around it as its candidate, captured or only named; what is written behind the Closure counts.
    [Theory]
    [InlineData("captured", "    if e@follow > 3 => t = NUMBER\n    var g = func [t] () -> ()\n        let v: Sign<P> = Sign<P>.init(t)\n        v.file()\n    run(g@uniq)\n", "UnprovenConstraint_Kd: let v: Sign<P> = Sign<P>.init(t) | ...")]
    [InlineData("named", "    if e@follow > 3 => t = NUMBER\n    let g = func [] (x: ref{t}/i32) -> ()\n        let v: Sign<P> = Sign<P>.init(x)\n        v.file()\n    g(t)\n", "UnprovenConstraint_Kd: let v: Sign<P> = Sign<P>.init(x) | ...")]
    [InlineData("written in the next round", "    for i in 0..2\n        var g = func [t] () -> ()\n            let v: Sign<P> = Sign<P>.init(t)\n            v.file()\n        run(g@uniq)\n        t = NUMBER\n", "UnprovenConstraint_Kd: let v: Sign<P> = Sign<P>.init(t) | ...")]
    [InlineData("from a region without a candidate", Unclosed + "    if e@follow > 3 => t = k\n    var g = func [t] () -> ()\n        let v: Sign<P> = Sign<P>.init(t)\n        v.file()\n    run(g@uniq)\n", "UnprovenOriginRelation_Kd: if e@follow > 3 => t = k")]
    public void AClosureJudgesARegionAroundItAtItsCandidate(string does, string body, string records)
        => AssertFiled(does, IsLong, RunOnce, "    var t = e\n" + body, records);

    // SPEC 8.2.3, 8.8.2 (DECISIONS Q160): the condition of a path is answered for a `var` as for a `let`, at the region's candidate.
    [Theory]
    [InlineData("a job", "    var v = Job.init(Box.init(e))\n    v.box.held = NUMBER\n    v.run()\n", "UnprovenConstraint_Kd: var v = Job.init(Box.init(e)) | ...")]
    [InlineData("a written job", "    var v: Job<Box<ref/i32>> = Job.init(Box.init(e))\n    v.box.held = NUMBER\n    v.run()\n", "UnprovenConstraint_Kd: var v: Job<Box<ref/i32>> = Job.init(Box.init(e)) | ...")]
    public void APathsConditionHoldsForAVar(string does, string body, string records)
        => AssertFiled(does, Lives, string.Empty, body, records);

    // So is a clause that a `drop` rests on, of a filer that begins empty and is told a number later.
    [Theory]
    [InlineData("var v = Filer<Q>.init(q@move)")]
    [InlineData("var v: Filer<Q> = Filer<Q>.init(q@move)")]
    public void AClauseThatADropRestsOnIsJudgedAtTheCandidate(string declared)
        => AssertFiled(declared, Lives, Filer.Replace("DECLARED", declared, StringComparison.Ordinal), "    ()\n", "UnprovenConstraint_Kd: " + declared);

    // SPEC 8.2.3: a way of an `or`, and one of two premises that differ in an Origin alone, is selected where the Origins are equal once each region is read as its candidate.
    [Theory]
    [InlineData("a way of an or", Errand, "    var v = Errand.init(e)\n    v.box = NUMBER\n    let n = v.count()\n", "UnprovenConstraint_Kd: var v = Errand.init(e) | ...")]
    [InlineData("a way of an or, written", Errand, "    var v: Errand<ref/i32> = Errand.init(e)\n    v.box = NUMBER\n    let n = v.count()\n", "UnprovenConstraint_Kd: var v: Errand<ref/i32> = Errand.init(e) | ...")]
    [InlineData("one of two premises", AskTwo, "    ()\n", "UnprovenConstraint_Kd: var v = Ask<P>.init(e) | ...")]
    public void AWayOfAnOrAndOneOfTwoPremisesAreSelectedAtTheCandidate(string does, string more, string body, string records)
        => AssertFiled(does, Lives, more, body, records);

    // SPEC 8.2.3: two regions of one holder agree where their candidates do, and two Origins where the premises make them one; a longer one does not serve.
    [Theory]
    [InlineData("two regions", Near, "    var v = Job.init(Near.init(short, short))\n    v.run()\n", "")]
    [InlineData("two regions, one longer", Near, "    var v = Job.init(Near.init(e, short))\n    v.run()\n", "UnprovenConstraint_Kd: var v = Job.init(Near.init(e, short)) | ...")] // guard
    [InlineData("equal by the premises", Ask + "    s outlives t\n    t outlives s\n    P is Gives<ref{t}/i32>\n    var v = Ask<P>.init(x)\n    return v.count()\n", "    ()\n", "")]
    [InlineData("longer by the premises", Ask + "    s outlives t\n    P is Gives<ref{t}/i32>\n    var v = Ask<P>.init(x)\n    return v.count()\n", "    ()\n", "UnprovenConstraint_Kd: var v = Ask<P>.init(x) | ...")] // guard
    public void AClauseAgreesWhereTheCandidatesDo(string does, string more, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(does, Filed(Lives, more, body, "e"), records);

    // SPEC 8.8.2, 15.6.1: the conformance that serves at the candidate still owes its own Origin condition, that a outlives b. The region of a `var` gives way to it, so what the spot lends is short; those of a `let` are fixed by its declaration, so the call fails.
    [Theory]
    [InlineData("var", "UnprovenConstraint_Kd: Store.log.append(func [t] () -> i32 => t@follow)")]
    [InlineData("let", "UnprovenOriginRelation_Kd: let t = keep(v@ref)")] // guard
    public void EvidenceAtTheCandidateOwesItsOriginCondition(string holder, string record)
        => AssertFiled(holder, Lives, Spot, $"    {holder} v = Spot.init(e, NUMBER, e)\n    let t = keep(v@ref)\n    Store.log.append(func [t] () -> i32 => t@follow)\n", record);

    // SPEC 14.8, 15.3.6: the whole value that a named arm takes is acquired, and destroyed by it: the box is filed by the arm and by the end of `w`.
    [Fact]
    public void AWholeArmOfAWaitingHolderIsAcquired()
        => ScalarEmissionTest.EmitFixture("TypeIdentityClosedRegionArm", Filed(Lives, Last, "    var v: Last<Box<ref/i32>> = Last.init(Box.init(e))\n    match v@move\n        let w if e@follow > 9 => Console.writeLine(\"much\")\n        let w => w.box.file()\n", "e"), "5\n5\n");

    // SPEC 23.1.2 leaves it open whether what rests on a failed part has a record: here a Tuple, a list and a join have none beside their part. The join has no valid twin: each branch is refused with the long number too,
    // as the candidate of a meet of `static` and a region without a value drops `static` here (an open gap: by 15.3.6 `static` is the candidate). A member that is not there is one failure; the Type of its receiver is judged all the same, and holds.
    [Theory]
    [InlineData("    var v = (Tasks<Tag>.init(), 1)\n    v.0.items.append(Tag.init(short))\n", "1*UnprovenConstraint_Kd")]
    [InlineData("    var v = (Tasks<Tag>.init(), 1)\n    v.0.items.append(Tag.init(e))\n", "clean")]
    [InlineData("    var v = [Tasks<Tag>.init()]\n    v[0].items.append(Tag.init(short))\n", "1*UnprovenConstraint_Kd")]
    [InlineData("    var v = [Tasks<Tag>.init()]\n    v[0].items.append(Tag.init(e))\n", "clean")]
    [InlineData("    var v = if e@follow > 3 => Tasks<Tag>.init() else => Tasks<Tag>.init()\n    v.items.append(Tag.init(short))\n", "2*UnprovenConstraint_Kd")]
    [InlineData("    var v: Sign<P> = Sign<P>.init(e)\n    v.nope()\n", "1*UnresolvedBinding_Kd")]
    public void AFailedPartHasOneRecord(string body, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(Filed(Lives, string.Empty, body, "e"), "Application"));

    // SPEC 6.3.2, 15.4.4: a construction completes the Type of its name, so a name that waits is judged as the call left it, not as it was read first.
    [Theory]
    [InlineData("var v = Trio<P, Crate, ref/i32>.init(NUMBER, Crate.init(e), e)")]
    [InlineData("var v: Trio<P, Crate, ref/i32> = Trio.init(NUMBER, Crate.init(e), e)")]
    [InlineData("var v = Trio<P, Crate, ref/i32>.init(NUMBER, c@move, i)")]
    [InlineData("let v = Trio<P, Crate, ref/i32>.init(NUMBER, Crate.init(e), e)")]
    public void AConstructionsNameIsJudgedAsItStandsThen(string declared)
        => AssertFiled(declared, Lives, Trio, $"    var c = Crate.init(e)\n    var i = e\n    {declared}\n", "UnprovenConstraint_Kd: " + declared);

    // The program has the records where NUMBER is the short number, and is valid where it is the one that lives for ever.
    private static void AssertFiled(string does, string clause, string more, string body, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(does, Filed(clause, more, body, "short"), records.Replace("NUMBER", "short", StringComparison.Ordinal));
        CompilationTestHelper.AssertRecordsAtLines(does, Filed(clause, more, body, "e"), string.Empty);
    }

    private static string Filed(string clause, string more, string body, string number)
    {
        var (part, made, taken, shown) = clause switch
        {
            IsLong => ("ref{s}/i32", "y", string.Empty, "t@follow"),
            GivesLong => ("Tag{s}", "Tag.init(y)", ".gives()", "t@follow"),
            _ => ("Tag{s}", "Tag.init(y)", string.Empty, "t.show()"),
        };
        return (Filing + (clause == GivesLong ? string.Empty : Tasks) + more).Replace("PART", part, StringComparison.Ordinal).Replace("MADE", made, StringComparison.Ordinal).Replace("TAKEN", taken, StringComparison.Ordinal).Replace("SHOWN", shown, StringComparison.Ordinal).Replace("CLAUSE", clause, StringComparison.Ordinal).Replace("NUMBER", number, StringComparison.Ordinal) +
            "func use<P>(short: ref/i32, e: ref{static}/i32) -> ()\n    P is Kind\n    P.(Kind).Part{static} is " + clause + "\n" + body.Replace("NUMBER", number, StringComparison.Ordinal) +
            "func put(n: i32) -> ()\n    let short: i32 = n\n    use<Word>(short@ref, Store.zero@ref)\npublic func main()\n    put(7)\n    let log = Store.log@exchange([])\n    for f in log => Console.writeLine(\"\\(f())\")\n";
    }

    // `pairs`: the function has a pair parameter beside, so each clause of its body is proven in both of the pair's cases.
    private static string Labelled(string body, string late, bool pairs)
    {
        var program = Labels.Replace("BODY", body, StringComparison.Ordinal).Replace("LATE", late, StringComparison.Ordinal);
        return !pairs ? program : program.Replace("func relabel<X>(", "func relabel<X, s/N>(note: s{origin b}/N, ", StringComparison.Ordinal)
            .Replace("    X is Slot<ref{a}/string>\n    var title", "    X is Slot<ref{a}/string>\n    s is owner or ref\n    N is Copy\n    var title", StringComparison.Ordinal)
            .Replace("relabel(slot@uniq", "relabel(5, slot@uniq", StringComparison.Ordinal);
    }
}
