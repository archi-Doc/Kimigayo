// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 10.1, 15.3.6, 15.6.5 (PLAN G2300): a Field that stores a part of a holder has the one Type that its declaration writes, at the holder's Origins, for the body that reads it and for the
// storage: also where the holder stands in a `var`, at whose region no premise says what the part is. Fail-before: an internal error at the read, unless a row says otherwise.
public partial class TypeIdentityTest
{
    // A case keeps a part; its kind counts it, weighs it beside a number and gives it back.
    private const string Cases =
        """
        contract Kind
            associate Part{origin s}
            func count {origin s} (part: Self.Part{s}) -> i32
            func size {origin s} (part: Self.Part{s}, y: ref{s}/i32) -> i32
            func back {origin s} (part: Self.Part{s}) -> ref{s}/i32
        struct Word
            Self is Kind
            associate Part{origin s} is ref{s}/i32
            public func count(part: ref/i32) -> i32 => part@follow
            public func size {origin s} (part: ref{s}/i32, y: ref{s}/i32) -> i32 => part@follow + y@follow
            public func back(part: ref/i32) -> ref{part}/i32 => part
        struct Case<P is Kind> {origin a}
            P.(Kind).Part{a} is ref{a}/i32
            public let part: P.(Kind).Part{a}
            public init(part: P.(Kind).Part{a}) => self.part = part@move

        """;

    private const string FieldSink =
        "struct H<P is K> {origin a}\n    P.(K).X{a} is Snk{static}\n    public let v: Option<ref{a}/i32>\n    public let x: P.(K).X{a}\n    public init(x: P.(K).X{a})\n        self.v = .None\n        self.x = x@move\n" +
        "func pass<P is K>(h: H<P>) -> H<P>{h.a}\n    P.(K).X{h.a} is Snk{static}\n    return h@move\n";

    [Theory]
    [InlineData("counts the part", "return P.count(d.part@move)", "i32", "")]
    [InlineData("counts it from a local", "let q = d.part@move\n    return P.count(q@move)", "i32", "")]
    [InlineData("weighs it beside a number that lives as long", "return P.size(d.part@move, y)", "i32", "")]
    [InlineData("gives it back", "return P.back(d.part@move)", "ref{a}/i32", "")]
    [InlineData("gives it back for another number's life", "return P.back(d.part@move)", "ref{z}/i32", "UnprovenOriginRelation_Kd: return P.back(d.part@move)")]
    public void APartOfAVarHolderIsTakenOut(string does, string body, string result, string record)
        => CompilationTestHelper.AssertRecordsAtLines(does, Opened(body, result), record);

    // The part is an exclusive borrow, a maybe-borrow or a view of its own.
    [Theory]
    [InlineData("uniq{s}/i32", " => part@follow", "n@uniq")]
    [InlineData("Option<ref{s}/i32>", "\n        return match part\n            .Some(let x) => x@follow\n            .None => 0", ".Some(n@ref)")]
    [InlineData("View{s}", " => part.n@follow", "View.init(n@ref)")]
    public void AnyPartOfAVarHolderIsTakenOut(string part, string count, string made)
    {
        var (held, given) = (part.Replace("{s}", "{a}"), part.Replace("{s}", "{c.a}"));
        var program =
            "struct View {origin c}\n    public let n: ref{c}/i32\n    public init(n: ref{c}/i32) => self.n = n\ncontract Kind\n    associate Part{origin s}\n    func count {origin s} (part: Self.Part{s}) -> i32\n" +
            $"struct Word\n    Self is Kind\n    associate Part{{origin s}} is {part}\n    public func count(part: {part.Replace("{s}", string.Empty)}) -> i32{count}\n" +
            $"struct Case<P is Kind> {{origin a}}\n    P.(Kind).Part{{a}} is {held}\n    public let part: P.(Kind).Part{{a}}\n    public init(part: P.(Kind).Part{{a}}) => self.part = part@move\n" +
            $"func open<P is Kind>(c: Case<P>) -> i32\n    P.(Kind).Part{{c.a}} is {given}\n    var d = c@move\n    return P.count(d.part@move)\n" +
            $"public func main()\n    var n = 7\n    Console.writeLine(\"\\(open<Word>(Case<Word>.init({made})))\")\n";
        CompilationTestHelper.AssertRecordsAtLines(part, program, string.Empty);
    }

    // A holder whose sink takes only numbers that live for ever (Fed) shrinks to no shorter one, wherever the `var` stands: its own clause refuses the short number (JudgeInferredTypes, PLAN G4157),
    // and the long one is eaten. Fail-before: the long one alone.
    [Theory]
    [InlineData("a local", "var g = h@move\n    return P.eat(g.x@move, NUMBER)", "var g = h@move")]
    [InlineData("what a call gives", "var g = pass<P>(h@move)\n    return P.eat(g.x@move, NUMBER)", "var g = pass<P>(h@move)")]
    [InlineData("a second local", "var g = h@move\n    var k = g@move\n    return P.eat(k.x@move, NUMBER)", "var k = g@move")]
    [InlineData("a local of a Closure", "let f = func [NUMBER] (k: H<P>{static}) -> ref{static}/i32\n        var g = k@move\n        return P.eat(g.x@move, NUMBER)\n    return f(h@move)", "var g = k@move")]
    [InlineData("a Pattern's binding", "let o = Option.Some(h@move)\n    match o@move\n        .Some(var g) => return P.eat(g.x@move, NUMBER)\n        .None => return e", ".Some(var g) => return P.eat(g.x@move, y)")]
    public void ASinkInAFieldIsShownNoNumberThatEnds(string holds, string body, string at)
    {
        CompilationTestHelper.AssertRecordsAtLines(holds, Fed(FieldSink, "init(x@move)", body, "y"), "UnprovenConstraint_Kd: " + at);
        CompilationTestHelper.AssertRecordsAtLines(holds, Fed(FieldSink, "init(x@move)", body, "e"), string.Empty);
    }

    // A `var` holder that takes a second number: each clause pairs the holder's region with an Origin of what it holds, which SPEC 15.3.6 lets agree. Accepted before, too.
    [Theory]
    [InlineData("a pair", "struct Pair<T is ref{a}/i32> {origin a}\n    public let left: T\n    public let right: ref{a}/i32\n    public init(left: T, right: ref{a}/i32)\n        self.left = left@move\n        self.right = right\n", "Pair.init(NUMBER, NUMBER)", "v.right")]
    [InlineData("a reader over its source", "contract Source<E>\n    func read(self: ref/Self) -> E\nstruct Fixed {origin c}\n    Self is Source<ref{c}/i32>\n    public let v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func read(self: ref/Self) -> ref{c}/i32 => self.v\nstruct Reader<T is Source<ref{a}/i32>> {origin a}\n    public let src: T\n    public let last: ref{a}/i32\n    public init(src: T, last: ref{a}/i32)\n        self.src = src@move\n        self.last = last\n", "Reader.init(Fixed.init(NUMBER), NUMBER)", "v.src.read()")]
    public void AVarHolderTakesASecondNumber(string does, string holder, string made, string read)
        => CompilationTestHelper.AssertRecordsAtLines(
            does,
            holder + $"func last(first: bool, p: ref/i32, q: ref/i32) -> ref{{p and q}}/i32\n    var v = {made.Replace("NUMBER", "p")}\n    if not first => v = {made.Replace("NUMBER", "q")}\n    return {read}\npublic func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(last(false, n@ref, m@ref)@follow)\")\n",
            string.Empty);

    // The part of the later of two cases: the region is read as b, where a premise says what the part is; without an order of the two it is read as (a and b), where none does (8.2.3).
    [Theory]
    [InlineData("    x.a outlives y.a\n", "")]
    [InlineData("", "UnprovenConstraint_Kd: var last = x@move")]
    public void AVarHolderTakesASecondCase(string order, string record)
    {
        var program =
            Cases + $"func pick<P is Kind>(first: bool, x: Case<P>, y: Case<P>) -> i32\n    P.(Kind).Part{{x.a}} is ref{{x.a}}/i32\n    P.(Kind).Part{{y.a}} is ref{{y.a}}/i32\n{order}    var last = x@move\n    if not first => last = y@move\n    return P.count(last.part@move)\n" +
            "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(pick<Word>(false, Case<Word>.init(n@ref), Case<Word>.init(m@ref)))\")\n";
        CompilationTestHelper.AssertRecordsAtLines(order, program, record);
    }

    // SPEC 8.2.3, 15.3.5, 15.6: a store keeps a loader by the name that its family gives it; at the store's Type the family's own conformance says what the part is, whatever two Origins the
    // regions of the two arguments are (Binding.KeptType), so the end of the store reads no key. Its Type names the key's Origin (15.6), so no use of it follows the change; its count is used alone. Fail-before: where a Field's Type is its header's alone, the first two were
    // refused at the change of the key.
    [Theory]
    [InlineData("a family", "{origin o}", "{_}", "{o}", " {origin o}", "{static}", "")]
    [InlineData("a plain part", "", "", "", "", "", "")]
    [InlineData("a family, whose store is read later", "{origin o}", "{_}", "{o}", " {origin o}", "{static}", "ComparisonLoanConflict_Kd: n = 8")]
    [InlineData("a plain part, whose store is read later", "", "", "", "", "", "ComparisonLoanConflict_Kd: n = 8")]
    public void AStoreEndsAfterItsBorrowedKeyChanges(string part, string declared, string any, string named, string slot, string made, string record)
    {
        var program =
            "contract Gets<K, V>\n    func get(self: uniq/Self, k: K) -> V\nstruct Load<K, V>\n    public let load: (K) -> V\n    public init(load: (K) -> V) => self.load = load@move\n" +
            $"contract Kit<K, V>\n    associate Part{declared}\ncontract Kept<K, V>: Kit<K, V>\n    associate Kit<K, V>.Part{any} is Load<K, V>\nstruct Own<K, V>\n    Self is Kept<K, V>\n    associate Kit<K, V>.Part{any} is Load<K, V>\n    let one: i32\n" +
            $"struct Store<K, V, F is Kept<K, V>>{slot}\n    Self is Gets<K, V>\n    public let loader: F.(Kit<K, V>).Part{named}\n    public var asked: i32\n    public init(loader: F.(Kit<K, V>).Part{named})\n        self.loader = loader@move\n        self.asked = 0\n" +
            "    public func get(self: uniq/Self, k: K) -> V\n        self.asked += 1\n        return (self.loader.load)(k@move)\nfunc ask<S is Gets<K, V>, K, V>(s: uniq/S, k: K) -> V\n    return s.get(k@move)\nfunc row(n: ref/i32) -> Array<i32> => [n@follow, n@follow + 1]\n" +
            $"func made<K, V>(r: Load<K, V>) -> Store<K, V, Own<K, V>>{made} => Store<K, V, Own<K, V>>.init(r@move)\npublic func main()\n    let f = row\n    var n = 3\n    var s = made(Load.init(f))\n    let a: Array<i32> = ask(s@uniq, n@ref)\n" +
            (record.Length == 0 ? "    n = 8\n    let c = s.asked\n" : "    n = 8\n    let whole = s@ref\n    let c = whole.asked\n") + "    Console.writeLine(\"\\(a[1]) \\(c) \\(n)\")\n";
        CompilationTestHelper.AssertRecordsAtLines(part, program, record);
    }

    // SPEC 8.2.3, 8.6.2: the heir's own clauses make its two Origins one, so its base's part is what the base's conformance says. The verification of the inherited conformance reads that base before the
    // conformances stand (KeepProjections), and the storage read then is no answer for later. Fail-before: the call that reads the conformance finds no member.
    [Theory]
    [InlineData("(s.loader.load)(n@ref)")]
    [InlineData("ask(s@ref)")]
    public void AnHeirOverTwoNamesOfOneOriginReadsItsBasesPart(string read)
    {
        var program =
            "struct Load<K>\n    public let load: (K) -> i32\n    public init(load: (K) -> i32) => self.load = load@move\ncontract Kit<K>\n    associate Part\ncontract Kept<K>: Kit<K>\n    associate Kit<K>.Part is Load<K>\nstruct Own<K>\n    Self is Kept<K>\n    associate Kit<K>.Part is Load<K>\n    let one: i32\n" +
            "contract Counts\n    func seen(self: ref/Self) -> i32\nopen struct Box<T>\n    Self is Counts\n    public var uses: i32\n    public let loader: T\n    public init(loader: T)\n        self.uses = 5\n        self.loader = loader@move\n    public func seen(self: ref/Self) -> i32 => self.uses\n" +
            "open struct Store<K, F is Kept<K>>: Box<F.(Kit<K>).Part>\n    public init(loader: F.(Kit<K>).Part) : base(loader@move) => ()\n" +
            "struct Both {origin a, origin b}: Store<ref{a}/i32, Own<ref{b}/i32>>\n    a outlives b\n    b outlives a\n    public init(loader: Load<ref{a}/i32>) : base(loader@move) => ()\n" +
            $"func ask<S is Counts>(s: ref/S) -> i32\n    return s.seen()\nfunc row(n: ref/i32) -> i32 => n@follow + 1\npublic func main()\n    let f = row\n    var n = 3\n    let s = Both.init(Load.init(f))\n    let a = {read}\n    n = 8\n    Console.writeLine(\"\\(a) \\(n)\")\n";
        CompilationTestHelper.AssertRecordsAtLines(read, program, string.Empty);
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G4246): a body that no one sees names its parameter by a projection that the call chooses: the slot keeps what it is handed, whether that parameter is a pair or, the twin,
    // no pair, the Contract's or the function's own. Fail-before: an internal error for each pair.
    [Theory]
    [InlineData("<s/N>", "", "s/N", "<ref{m}/Array<i32>>")]
    [InlineData("<N>", "", "N", "<ref{m}/Array<i32>>")]
    [InlineData("", ", s/N", "s/N", "")]
    [InlineData("", ", N", "N", "")]
    public void ASlotBehindAContractKeepsAPair(string parameter, string own, string item, string argument)
    {
        var lent = "contract Slot\n    associate Item\n    func put(self: uniq/Self, item: Self.Item) -> ()\n    func show(self: ref/Self) -> ()\n" +
            $"contract Sink{parameter}\n    func take<I is Slot{own}>(self: ref/Self, item: {item}, it: uniq/I) -> ()\n        I.(Slot).Item is {item}\n" +
            $"func fill<X is Sink{argument}, I is Slot>(x: ref/X, m: uniq/Array<i32>, it: uniq/I) -> ()\n    I.(Slot).Item is ref{{m}}/Array<i32>\n    x.take(m@follow@ref, it)\n";
        CompilationTestHelper.AssertRecordsAtLines("shown", lent + "    it.show()\npublic func main() => ()\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines("overwritten", lent + "    m@follow = [91, 92]\n    it.show()\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: m@follow = [91, 92]");
    }

    // SPEC 8.1.2, 8.2.3, 15.6.4 (PLAN G4246): a pair, its occurrence at another Origin and its target are parts of one Type for the caller of a body that no one sees, also where a clause names the pair by a
    // projection. So what is lent in the one is lent in what comes back, as in the plain twin, and a struct implements the requirement with the same words. Fail-before: an internal error for each pair; behind
    // it (Q-1908's first head) each changed list was accepted, and the implementation refused where the pair stands at an Origin of its own.
    [Theory]
    [InlineData("s{u}/N", "N", "h@ref")]
    [InlineData("s{u}/N", "s/N", "h@ref")]
    [InlineData("s/N", "N", "whole(h)")]
    [InlineData("N", "s/N", "h")]
    public void APairBehindAContractIsTakenApart(string item, string result, string value)
    {
        Read("pair", ", s/N", item.Contains("{u}", StringComparison.Ordinal) ? " {origin u} " : string.Empty, "ref/i32", "        s is ref\n", item, result, "s/N", "ref{b}/ref{a}/Array<i32>");
        Read("no pair", ", N", " {origin o} ", "ref{o}/i32", string.Empty, item.Replace("s/", "ref{o}/").Replace("s{u}/", "ref/"), result.Replace("s/", "ref{o}/"), "ref{o}/N", "ref{a}/Array<i32>");

        void Read(string does, string own, string header, string pin, string binder, string item, string result, string whole, string given)
        {
            var take = $"func take<I is Cur{own}>{header}(self: ref/Self, pin: ref/uniq/{pin}, item: {item}, it: ref/I) -> {result}\n{binder}        I.(Cur).Item is {whole}\n";
            var lent = "contract Cur\n    associate Item\n    func next(self: ref/Self) -> Self.Item\nfunc look<V>(v: ref/V) => ()\n" +
                $"contract Sink\n    {take}struct Same\n    Self is Sink\n    public init() => ()\n    public {take}        $abort(\"no\")\n" +
                "func fill<X is Sink, I is Cur> {origin a, origin b} (x: ref/X, m: uniq{a}/Array<i32>, pin: ref/uniq/ref{b}/i32, whole: (ref{a}/Array<i32>) -> ref{b}/ref{a}/Array<i32>, it: ref/I) -> ()\n    a outlives b\n" +
                $"    I.(Cur).Item is ref{{b}}/ref{{a}}/Array<i32>\n    let h: ref{{a}}/Array<i32> = m@follow@ref\n    let r = x.take<I, {given}>(pin, {value}, it)\n";
            CompilationTestHelper.AssertRecordsAtLines(does, lent + "    look(r@ref)\npublic func main() => ()\n", string.Empty);
            CompilationTestHelper.AssertRecordsAtLines(does + ", changed", lent + "    m@follow = [91, 92]\n    look(r@ref)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: m@follow = [91, 92]");
        }
    }

    // The same where the target is written through the pair.
    [Theory]
    [InlineData(", s/N", " {origin u} ", "ref/i32", "        s is uniq\n", "s{u}/N", "s/N", "uniq{b}/ref{a}/Array<i32>")]
    [InlineData(", N", " {origin o} ", "ref{o}/i32", "", "uniq/N", "uniq{o}/N", "ref{a}/Array<i32>")]
    public void APairBehindAContractIsWrittenThrough(string own, string header, string pin, string binder, string to, string whole, string given)
    {
        var lent = "contract Cur\n    associate Item\n    func next(self: ref/Self) -> Self.Item\nfunc look<V>(v: ref/V) => ()\n" +
            $"contract Sink\n    func take<I is Cur{own}>{header}(self: ref/Self, pin: ref/uniq/{pin}, to: {to}, item: N, it: ref/I) -> ()\n{binder}        I.(Cur).Item is {whole}\n" +
            "func fill<X is Sink, I is Cur> {origin a, origin b} (x: ref/X, m: uniq{a}/Array<i32>, pin: ref/uniq/ref{b}/i32, old: uniq{b}/ref{a}/Array<i32>, it: ref/I) -> ()\n    a outlives b\n" +
            $"    I.(Cur).Item is uniq{{b}}/ref{{a}}/Array<i32>\n    x.take<I, {given}>(pin, old@follow@uniq, m@follow@ref, it)\n";
        CompilationTestHelper.AssertRecordsAtLines("written", lent + "    look(old@follow@ref)\npublic func main() => ()\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines("changed", lent + "    m@follow = [91, 92]\n    look(old@follow@ref)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: m@follow = [91, 92]");
    }

    [Fact]
    public void APartOfAVarHolderIsReadAtRun()
        => ScalarEmissionTest.EmitFixture("TypeIdentityStoredParts", Opened("return P.size(d.part@move, y)", "i32"), "37\n");

    private static string Opened(string body, string result)
        => Cases + $"func open<P is Kind> {{origin a}} (c: Case<P>{{a}}, y: ref{{a}}/i32, z: ref/i32) -> {result}\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    var d = c@move\n    {body}\n" +
            $"public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(Case<Word>.init(n@ref), m@ref, m@ref){(result == "i32" ? string.Empty : "@follow")})\")\n";
}
