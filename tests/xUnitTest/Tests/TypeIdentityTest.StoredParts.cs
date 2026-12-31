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
            func count(part: Self.Part{origin s}) -> i32
            func size(part: Self.Part{s}, y: ref{origin s}/i32) -> i32
            func back(part: Self.Part{origin s}) -> ref{s}/i32
        struct Word
            Self is Kind
            associate Part{origin s} is ref{s}/i32
            public func count(part: ref{origin s}/i32) -> i32 => part@follow
            public func size(part: ref{origin s}/i32, y: ref{s}/i32) -> i32 => part@follow + y@follow
            public func back(part: ref{origin s}/i32) -> ref{s}/i32 => part
        struct Case<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is ref{a}/i32
            public let part: P.(Kind).Part{a}
            public init(part: P.(Kind).Part{a}) => self.part = part@move

        """;

    private const string FieldSink =
        "struct H<P> {origin a}\n    P is K\n    P.(K).X{a} is Snk{static}\n    public let v: Option<ref{a}/i32>\n    public let x: P.(K).X{a}\n    public init(x: P.(K).X{a})\n        self.v = .None\n        self.x = x@move\n" +
        "func pass<P>(h: H<P>{origin c}) -> H<P>{c}\n    P is K\n    P.(K).X{c} is Snk{static}\n    return h@move\n";

    [Theory]
    [InlineData("counts the part", "return P.count(d.part@move)", "i32", "")]
    [InlineData("counts it from a local", "let q = d.part@move\n    return P.count(q@move)", "i32", "")]
    [InlineData("weighs it beside a number that lives as long", "return P.size(d.part@move, y)", "i32", "")]
    [InlineData("gives it back", "return P.back(d.part@move)", "ref{a}/i32", "")]
    [InlineData("gives it back for another number's life", "return P.back(d.part@move)", "ref{b}/i32", "UnprovenOriginRelation_Kd: return P.back(d.part@move)")]
    public void APartOfAVarHolderIsTakenOut(string does, string body, string result, string record)
        => CompilationTestHelper.AssertRecordsAtLines(does, Opened(body, result), record);

    // The part is an exclusive borrow, a maybe-borrow or a view of its own.
    [Theory]
    [InlineData("uniq{s}/i32", " => part@follow", "n@uniq")]
    [InlineData("Option<ref{s}/i32>", "\n        return match part\n            .Some(let x) => x@follow\n            .None => 0", ".Some(n@ref)")]
    [InlineData("View{s}", " => part.n@follow", "View.init(n@ref)")]
    public void AnyPartOfAVarHolderIsTakenOut(string part, string count, string made)
    {
        var (header, premise) = (part.Replace("{s}", "{origin s}"), $"    P is Kind\n    P.(Kind).Part{{a}} is {part.Replace("{s}", "{a}")}\n");
        var program =
            "struct View {origin c}\n    public let n: ref{c}/i32\n    public init(n: ref{c}/i32) => self.n = n\ncontract Kind\n    associate Part{origin s}\n    func count(part: Self.Part{origin s}) -> i32\n" +
            $"struct Word\n    Self is Kind\n    associate Part{{origin s}} is {part}\n    public func count(part: {header}) -> i32{count}\n" +
            $"struct Case<P> {{origin a}}\n{premise}    public let part: P.(Kind).Part{{a}}\n    public init(part: P.(Kind).Part{{a}}) => self.part = part@move\n" +
            $"func open<P>(c: Case<P>{{origin a}}) -> i32\n{premise}    var d = c@move\n    return P.count(d.part@move)\n" +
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
    [InlineData("a pair", "struct Pair<T> {origin a}\n    T is ref{a}/i32\n    public let left: T\n    public let right: ref{a}/i32\n    public init(left: T, right: ref{a}/i32)\n        self.left = left@move\n        self.right = right\n", "Pair.init(NUMBER, NUMBER)", "v.right")]
    [InlineData("a reader over its source", "contract Source<E>\n    func read(self: ref/Self) -> E\nstruct Fixed {origin c}\n    Self is Source<ref{c}/i32>\n    public let v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func read(self: ref/Self) -> ref{c}/i32 => self.v\nstruct Reader<T> {origin a}\n    T is Source<ref{a}/i32>\n    public let src: T\n    public let last: ref{a}/i32\n    public init(src: T, last: ref{a}/i32)\n        self.src = src@move\n        self.last = last\n", "Reader.init(Fixed.init(NUMBER), NUMBER)", "v.src.read()")]
    public void AVarHolderTakesASecondNumber(string does, string holder, string made, string read)
        => CompilationTestHelper.AssertRecordsAtLines(
            does,
            holder + $"func last(first: bool, p: ref/i32, q: ref/i32) -> ref{{p and q}}/i32\n    var v = {made.Replace("NUMBER", "p")}\n    if not first => v = {made.Replace("NUMBER", "q")}\n    return {read}\npublic func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(last(false, n@ref, m@ref)@follow)\")\n",
            string.Empty);

    // The part of the later of two cases: the region is read as b, where a premise says what the part is; without an order of the two it is read as (a and b), where none does (8.2.3).
    [Theory]
    [InlineData("    a outlives b\n", "")]
    [InlineData("", "UnprovenConstraint_Kd: var last = x@move")]
    public void AVarHolderTakesASecondCase(string order, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            order,
            Cases + $"func pick<P>(first: bool, x: Case<P>{{origin a}}, y: Case<P>{{origin b}}) -> i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    P.(Kind).Part{{b}} is ref{{b}}/i32\n{order}    var last = x@move\n    if not first => last = y@move\n    return P.count(last.part@move)\n" +
                "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(pick<Word>(false, Case<Word>.init(n@ref), Case<Word>.init(m@ref)))\")\n",
            record);

    [Fact]
    public void APartOfAVarHolderIsReadAtRun()
        => ScalarEmissionTest.EmitFixture("TypeIdentityStoredParts", Opened("return P.size(d.part@move, y)", "i32"), "37\n");

    private static string Opened(string body, string result)
        => Cases + $"func open<P>(c: Case<P>{{origin a}}, y: ref{{a}}/i32, z: ref{{origin b}}/i32) -> {result}\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    var d = c@move\n    {body}\n" +
            $"public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(Case<Word>.init(n@ref), m@ref, m@ref){(result == "i32" ? string.Empty : "@follow")})\")\n";
}
