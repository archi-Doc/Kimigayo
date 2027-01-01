// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.3.5 Projections, 15.3.6 (PLAN G4100): a function's header says what a part is at one Origin, and the body hands such a value on as a part. The argument fits the parameter only as the part that
// the header states, so the callee's Origin is that one. Fail-before: NoApplicableOverload_Kd, unless a row says otherwise.
public partial class TypeIdentityTest
{
    private const string StatedKind =
        """
        contract Kind
            associate Part{origin s}
            func count(part: Self.Part{origin s}) -> i32
            func size(part: Self.Part{s}, y: ref{origin s}/i32) -> i32
            func both(x: Self.Part{origin s}, y: Self.Part{s}) -> i32
            func back(part: Self.Part{origin s}) -> ref{s}/i32
            func some(part: Option<Self.Part{origin s}>) -> i32
        struct Word
            Self is Kind
            associate Part{origin s} is ref{s}/i32
            public func count(part: ref{origin s}/i32) -> i32 => part@follow
            public func size(part: ref{origin s}/i32, y: ref{s}/i32) -> i32 => part@follow + y@follow
            public func both(x: ref{origin s}/i32, y: ref{s}/i32) -> i32 => x@follow + y@follow
            public func back(part: ref{origin s}/i32) -> ref{s}/i32 => part
            public func some(part: Option<ref{origin s}/i32>) -> i32
                return match part
                    .Some(let x) => x@follow
                    .None => 0
        struct Case<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is ref{a}/i32
            public let part: P.(Kind).Part{a}
            public init(part: P.(Kind).Part{a}) => self.part = part@move
        func plain<P>(part: P.(Kind).Part{origin s}) -> i32
            P is Kind
            return P.count(part@move)
        func maybe(x: ref/i32) -> Option<ref{x}/i32> => .Some(x)

        """;

    private const string StatedAtB = "    P.(Kind).Part{b} is ref{b}/i32\n";

    // `r` lives for a, whose part the header states, and `z` for b.
    [Theory]
    [InlineData("counts it", "", "P.count(r)", "")]
    [InlineData("counts the part of a holder", "", "P.count(c.part@move)", "")]
    [InlineData("hands it to itself", "", "if r@follow == 0 => 0 else => open<P>(r, z, c@move)", "")]
    [InlineData("weighs it beside a longer number", "    b outlives a\n", "P.size(r, z)", "")]
    [InlineData("counts a longer number as it", "    b outlives a\n", "P.count(z)", "")]
    [InlineData("puts both at the shorter life, stated too", "    a outlives b\n" + StatedAtB, "P.both(r, z)", "")]
    [InlineData("counts two of unrelated lives", StatedAtB, "P.count(r) + P.count(z)", "")]
    [InlineData("counts one that a Case holds", "", "P.some(maybe(r))", "")]
    [InlineData("shortens it to where the other stands (guard)", "    a outlives b\n" + StatedAtB, "P.size(r, z)", "")]
    [InlineData("weighs it beside a shorter number", "", "P.size(r, z)", "UnprovenOriginRelation_Kd")]
    [InlineData("counts a number of which nothing is said (guard)", "", "P.count(z)", "NoApplicableOverload_Kd")]
    [InlineData("puts two of unrelated lives at one", StatedAtB, "P.both(r, z)", "UnprovenOriginRelation_Kd")]
    public void AStatedPartIsHandedOn(string does, string relations, string call, string record)
    {
        var program = StatedKind + $"func open<P>(r: ref{{origin a}}/i32, z: ref{{origin b}}/i32, c: Case<P>{{a}}) -> i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n{relations}    return {call}\n" +
            "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(n@ref, m@ref, Case<Word>.init(n@ref)))\")\n";
        CompilationTestHelper.AssertRecordsAtLines(does, program, record.Length == 0 ? string.Empty : $"{record}: return {call}");
    }

    // What the kind gives back lives as long as the part, for no other life.
    [Theory]
    [InlineData("a", "")]
    [InlineData("b", "UnprovenOriginRelation_Kd: return P.back(r)")]
    public void AStatedPartComesBackForItsOwnLife(string life, string record)
    {
        var program = StatedKind + $"func open<P>(r: ref{{origin a}}/i32, z: ref{{origin b}}/i32) -> ref{{{life}}}/i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    return P.back(r)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(life, program, record);
    }

    // The function is a value here, whose call has a solve of its own.
    [Theory]
    [InlineData("r", "")]
    [InlineData("z", "NoApplicableOverload_Kd: return f(z)")]
    public void AStatedPartIsHandedToAFunctionValue(string number, string record)
    {
        var program = StatedKind + $"func open<P>(r: ref{{origin a}}/i32, z: ref{{origin b}}/i32) -> i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    let f = plain<P>\n    return f({number})\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(number, program, record);
    }

    private const string LentKind =
        """
        contract Kind
            associate Part{origin s}
            func size(part: Self.Part{s}, y: ref{origin s}/i32) -> i32
            func back(part: Self.Part{origin s}) -> ref{s}/i32
            func put(slot: uniq/Self.Part{s}, part: Self.Part{origin s}) -> ()
        contract Lent: Kind
            associate Kind.Part{origin o} is ref{o}/i32
        contract Scale
            associate Mark{origin s}
            func weigh(mark: Self.Mark{s}, y: ref{origin s}/i32) -> i32
        contract Even: Scale
            associate Scale.Mark{_} is i32
        contract Both
            associate Part{origin s}
            associate Place{origin s}
            func join(part: Self.Part{origin s}, y: ref{s}/i32) -> i32
        contract Named: Both
            associate Both.Part{origin o} is Self.(Both).Place{o}
        contract Paired: Both
            associate Both.Part{origin o} is (Self.(Both).Place{o}, i32)
        contract Asked
            func asked(self: ref/Self) -> i32
        public func main() => ()

        """;

    private const string LentHeader = "(r: ref{origin a}/i32, z: ref{origin b}/i32, slot: uniq/ref{b}/i32) -> ";
    private const string LentAtA = "    P is Lent\n    P.(Kind).Part{a} is ref{a}/i32\n    b outlives a\n";
    private const string LentShelf = "struct Shelf<P> {origin a}\n    P is Kind\n    P.(Kind).Part{a} is ref{a}/i32\n    let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n";

    // SPEC 8.2.3 Equivalents, 15.3.5 Projections: where the Contract says what the part is at every Origin, the argument is evidence for that Type, and a premise at one Origin fixes nothing.
    // The first two rows were refused before, and the last had the record of a call that fits nothing. The others guard: a premise at a, read in the place of the Contract, refused the VALID ones.
    [Theory]
    [InlineData("weighs the shorter number beside the longer", "func open<P>" + LentHeader + "i32\n    P is Lent\n    return P.size(r, z)\n", "")]
    [InlineData("does so with a premise at the longer life", "func open<P>" + LentHeader + "i32\n    P is Lent\n    P.(Kind).Part{b} is ref{b}/i32\n    return P.size(r, z)\n", "")]
    [InlineData("gives the longer number back", "func open<P>" + LentHeader + "ref{b}/i32\n" + LentAtA + "    return P.back(z)\n", "")]
    [InlineData("gives the shorter number back as the longer", "func open<P>" + LentHeader + "ref{b}/i32\n" + LentAtA + "    return P.back(r)\n", "UnprovenOriginRelation_Kd: return P.back(r)")]
    [InlineData("puts the longer number into a slot of its life", "func open<P>" + LentHeader + "()\n" + LentAtA + "    P.put(slot, z)\n", "")]
    [InlineData("puts the shorter number there", "func open<P>" + LentHeader + "()\n" + LentAtA + "    P.put(slot, r)\n", "UnprovenOriginRelation_Kd: P.put(slot, r)")]
    [InlineData("gives the longer number back by itself", "func open<P>(x: P.(Kind).Part{origin a}, z: ref{origin b}/i32, left: i32) -> ref{a}/i32\n" + LentAtA + "    let y: ref{b}/i32 = if left == 0 => z else => open<P>(z, z, left - 1)\n    return y\n", "")]
    [InlineData("weighs a number that has no life", "func open<P>(r: ref{origin a}/i32) -> i32\n    P is Even\n    P.(Scale).Mark{a} is i32\n    let own = 5\n    return P.weigh(r@follow, own@ref)\n", "")]
    [InlineData("gives a constant back in a block", LentShelf + "    Self is Asked when P is Lent\n        public func asked(self: ref/Self) -> i32 => 1\n        public func fixed(self: ref/Self, z: ref{static}/i32) -> ref{static}/i32 => P.back(z)\n", "")]
    [InlineData("gives it back outside of the block", LentShelf + "    public func fixed(self: ref/Self, z: ref{static}/i32) -> ref{static}/i32 => P.back(z)\n", "UnprovenOriginRelation_Kd: public func fixed(self: ref/Self, z: ref{static}/i32) -> ref{static}/i32 => P.back(z)")]
    public void APartThatAContractStatesForEveryLifeIsFree(string does, string body, string record)
        => CompilationTestHelper.AssertRecordsAtLines(does, LentKind + body, record);

    // The Contract says for every Origin that the part is another part, or holds one, and a premise at a says what that one is: the call reads both. Fail-before: NoApplicableOverload_Kd.
    [Theory]
    [InlineData("a part that is another", "Named", "ref{origin a}/i32", "r", "    b outlives a\n", "")]
    [InlineData("the same beside a shorter number", "Named", "ref{origin a}/i32", "r", "", "UnprovenOriginRelation_Kd: return P.join(r, z)")]
    [InlineData("a pair that holds one", "Paired", "(ref{origin a}/i32, i32)", "r@move", "    b outlives a\n", "")]
    [InlineData("a pair beside a shorter number", "Paired", "(ref{origin a}/i32, i32)", "r@move", "", "UnprovenOriginRelation_Kd: return P.join(r@move, z)")]
    public void AContractsPartIsReadThroughToAPremise(string does, string contract, string number, string argument, string relation, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            does,
            LentKind + $"func open<P>(r: {number}, z: ref{{origin b}}/i32) -> i32\n    P is {contract}\n    P.(Both).Place{{a}} is ref{{a}}/i32\n{relation}    return P.join({argument}, z)\n",
            record);

    private const string ViewKind =
        """
        struct Num {origin n}
            public let num: ref{n}/i32
            public init(num: ref{n}/i32) => self.num = num
        struct Pair {origin u, origin w}
            public let x: ref{u}/i32
            public let y: ref{w}/i32
            public init(x: ref{u}/i32, y: ref{w}/i32)
                self.x = x
                self.y = y
        contract Kind
            associate Part{origin s}
            func size(part: Self.Part{s}, y: ref{origin s}/i32) -> i32
            func back(part: Self.Part{origin s}, y: ref{s}/i32) -> ref{s}/i32
            func first(parts: Array<Self.Part{origin s}>, y: ref{s}/i32) -> ref{s}/i32
            func make(y: ref{origin s}/i32) -> Self.Part{s}
        contract Shown: Kind
            associate Kind.Part{origin o} is Num{o}
        struct Word
            Self is Kind
            associate Kind.Part{origin s} is Option<Num{s}>
            public func size(part: Option<Num{s}>, y: ref{origin s}/i32) -> i32 => y@follow
            public func back(part: Option<Num{origin s}>, y: ref{s}/i32) -> ref{s}/i32 => y
            public func first(parts: Array<Option<Num{origin s}>>, y: ref{s}/i32) -> ref{s}/i32 => y
            public func make(y: ref{origin s}/i32) -> Option<Num{s}> => .Some(Num.init(y))
        func back<P>(part: P.(Kind).Part{origin s}, y: ref{s}/i32) -> ref{s}/i32
            P is Kind
            return P.back(part@move, y)
        contract Duo
            associate Out{origin s, origin t}
            func first(x: Self.Out{origin s, origin t}) -> ref{s}/i32
        contract Turned: Duo
            associate Duo.Out{origin o, origin p} is Pair{u: p, w: o}
        contract Source
            associate Item
        struct Cursor {origin at}
            Self is Source
            associate Item is ref{at}/i32
            public let item: ref{at}/i32
            public init(item: ref{at}/i32) => self.item = item
        contract Shelf
            associate Good{origin s}
        struct Maybe<Q>
            Q is Shelf
            Self is Shelf
            associate Shelf.Good{origin s} is Option<Q.(Shelf).Good{s}>
        func count<P>(good: P.(Shelf).Good{origin s}) -> i32
            P is Shelf
            return 1
        public func main() => ()

        """;

    // SPEC 8.2.3, 15.3.5 Projections, 15.3.6 (PLAN G4269): a part that is a view, a pair of Origins or a holder of one gives the callee's Origins what the Type that it IS gives them, as an argument and as a
    // result, and no bound by its own Origins' places. The VALID rows were refused before, each INVALID one was refused and has the one record of the plain call now, unless a row says guard.
    [Theory]
    [InlineData("hands a longer view on beside a number", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32, v: Num{b}) -> ref{a}/i32\n    P is Shown\n    b outlives a\n    return P.back(v@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32, v: Num{b}) -> ref{a}/i32\n    P is Shown\n    return P.back(v@move, r)\n", "UnprovenOriginRelation_Kd: return P.back(v@move, r)")]
    [InlineData("weighs it where a premise alone says the part", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32, v: Num{b}) -> i32\n    P is Kind\n    P.(Kind).Part{a} is Num{a}\n    b outlives a\n    return P.size(v@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32, v: Num{b}) -> i32\n    P is Kind\n    P.(Kind).Part{a} is Num{a}\n    return P.size(v@move, r)\n", "UnprovenOriginRelation_Kd: return P.size(v@move, r)")]
    [InlineData("hands a list of parts on", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32, vs: Array<P.(Kind).Part{b}>) -> ref{a}/i32\n    P is Shown\n    b outlives a\n    return P.first(vs@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32, vs: Array<P.(Kind).Part{b}>) -> ref{a}/i32\n    P is Shown\n    return P.first(vs@move, r)\n", "UnprovenOriginRelation_Kd: return P.first(vs@move, r)")]
    [InlineData("gives back what the kind makes of a longer number", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32) -> Option<Num{a}>\n    P is Kind\n    P.(Kind).Part{a} is Option<Num{a}>\n    b outlives a\n    return P.make(z)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P>(r: ref{origin a}/i32, z: ref{origin b}/i32) -> Option<Num{a}>\n    P is Kind\n    P.(Kind).Part{a} is Option<Num{a}>\n    return P.make(z)\n", "UnprovenOriginRelation_Kd: return P.make(z)")]
    [InlineData("hands a known kind its part, a holder", "func open(r: ref{origin a}/i32, z: ref{origin b}/i32, v: Option<Num{a}>) -> ref{a}/i32\n    b outlives a\n    return back<Word>(v@move, z)\n", "")]
    [InlineData("the same of a life that ends first", "func open(r: ref{origin a}/i32, z: ref{origin b}/i32, v: Option<Num{a}>) -> ref{a}/i32\n    return back<Word>(v@move, z)\n", "UnprovenOriginRelation_Kd: return back<Word>(v@move, z)")]
    [InlineData("takes the first of a pair that the Contract turns", "func open<P>(x: P.(Duo).Out{origin a, origin b}) -> ref{a}/i32\n    P is Turned\n    return P.first(x@move)\n", "")]
    [InlineData("takes the other of it", "func open<P>(x: P.(Duo).Out{origin a, origin b}) -> ref{b}/i32\n    P is Turned\n    return P.first(x@move)\n", "UnprovenOriginRelation_Kd: return P.first(x@move)")]
    [InlineData("takes the first of the turned pair itself", "func open<P>(x: Pair{u: origin b, w: origin a}) -> ref{a}/i32\n    P is Turned\n    return P.first(x@move)\n", "")]
    [InlineData("takes the other of that", "func open<P>(x: Pair{u: origin a, w: origin b}) -> ref{a}/i32\n    P is Turned\n    return P.first(x@move)\n", "UnprovenOriginRelation_Kd: return P.first(x@move)")]
    [InlineData("exchanges two kinds in each round", "func open<P, Q>(left: i32, v: P.(Kind).Part{origin b}, r: ref{origin a}/i32) -> ref{a}/i32\n    P is Shown\n    Q is Shown\n    b outlives a\n    return if left == 0 => P.back(v@move, r) else => open<Q, P>(left - 1, v@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P, Q>(left: i32, v: P.(Kind).Part{origin b}, r: ref{origin a}/i32) -> ref{a}/i32\n    P is Shown\n    Q is Shown\n    return if left == 0 => P.back(v@move, r) else => open<Q, P>(left - 1, v@move, r)\n", "UnprovenOriginRelation_Kd: return if left == 0 => P.back(v@move, r) else => open<Q, P>(left - 1, v@move, r)")]
    [InlineData("opens itself at a cursor of its own life (guard)", "func open<T>(t: T, i: T.(Source).Item, r: ref{origin k}/i32, z: ref{origin j}/i32) -> (T.(Source).Item, ref{k}/i32)\n    T is Source\n    let c: Cursor{k} = Cursor.init(r)\n    let p: (ref{k}/i32, ref{j}/i32) = open<Cursor{k}>(c@move, r, z, z)\n    return (i@move, r)\n", "")]
    [InlineData("the same with the lives of the numbers mixed up (guard)", "func open<T>(t: T, i: T.(Source).Item, r: ref{origin k}/i32, z: ref{origin j}/i32) -> (T.(Source).Item, ref{k}/i32)\n    T is Source\n    let c: Cursor{k} = Cursor.init(r)\n    let p: (ref{k}/i32, ref{j}/i32) = open<Cursor{k}>(c@move, r, r, z)\n    return (i@move, r)\n", "UnprovenOriginRelation_Kd: let p: (ref{k}/i32, ref{j}/i32) = open<Cursor{k}>(c@move, r, r, z)")]
    [InlineData("counts an optional good, whose own kind a premise knows (guard: a walk that skips the parts of a pair of Types met before refuses it)", "func open<P>(good: Option<Num{origin a}>, r: ref{origin b}/i32) -> i32\n    P is Shelf\n    P.(Shelf).Good{a} is Num{a}\n    return count<Maybe<P>>(good@move)\n", "")]
    [InlineData("the same where the premise speaks of another life (guard)", "func open<P>(good: Option<Num{origin a}>, r: ref{origin b}/i32) -> i32\n    P is Shelf\n    P.(Shelf).Good{b} is Num{b}\n    return count<Maybe<P>>(good@move)\n", "NoApplicableOverload_Kd: return count<Maybe<P>>(good@move)")]
    public void APartGivesWhatTheTypeThatItIsGives(string does, string body, string record)
        => CompilationTestHelper.AssertRecordsAtLines(does, ViewKind + body, record);

    [Fact]
    public void AStatedPartIsReadAtRun()
    {
        var program = StatedKind + "func open<P>(c: Case<P>{origin a}, y: ref{a}/i32, left: i32) -> i32\n    P is Kind\n    P.(Kind).Part{a} is ref{a}/i32\n    if left != 0 => return open<P>(c@move, y, left - 1)\n" +
            "    let r: ref{a}/i32 = c.part@move\n    let f = plain<P>\n    return P.count(r) + P.size(r, y) + P.back(r)@follow + f(r)\n" +
            "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(Case<Word>.init(n@ref), m@ref, 2))\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityStatedParts", program, "58\n");
    }
}
