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
            func count {origin s} (part: Self.Part{s}) -> i32
            func size {origin s} (part: Self.Part{s}, y: ref{s}/i32) -> i32
            func both {origin s} (x: Self.Part{s}, y: Self.Part{s}) -> i32
            func back {origin s} (part: Self.Part{s}) -> ref{s}/i32
            func some {origin s} (part: Option<Self.Part{s}>) -> i32
        struct Word
            Self is Kind
            associate Part{origin s} is ref{s}/i32
            public func count(part: ref/i32) -> i32 => part@follow
            public func size {origin s} (part: ref{s}/i32, y: ref{s}/i32) -> i32 => part@follow + y@follow
            public func both {origin s} (x: ref{s}/i32, y: ref{s}/i32) -> i32 => x@follow + y@follow
            public func back(part: ref/i32) -> ref{part}/i32 => part
            public func some(part: Option<ref/i32>) -> i32
                return match part
                    .Some(let x) => x@follow
                    .None => 0
        struct Case<P is Kind> {origin a}
            P.(Kind).Part{a} is ref{a}/i32
            public let part: P.(Kind).Part{a}
            public init(part: P.(Kind).Part{a}) => self.part = part@move
        func plain<P is Kind> {origin s} (part: P.(Kind).Part{s}) -> i32
            return P.count(part@move)
        func maybe(x: ref/i32) -> Option<ref{x}/i32> => .Some(x)

        """;

    private const string StatedAtB = "    P.(Kind).Part{z} is ref{z}/i32\n";

    // `r` lives for a, whose part the header states, and `z` for b.
    [Theory]
    [InlineData("counts it", "", "P.count(r)", "")]
    [InlineData("counts the part of a holder", "", "P.count(c.part@move)", "")]
    [InlineData("hands it to itself", "", "if r@follow == 0 => 0 else => open<P>(r, z, c@move)", "")]
    [InlineData("weighs it beside a longer number", "    z outlives a\n", "P.size(r, z)", "")]
    [InlineData("counts a longer number as it", "    z outlives a\n", "P.count(z)", "")]
    [InlineData("puts both at the shorter life, stated too", "    a outlives z\n" + StatedAtB, "P.both(r, z)", "")]
    [InlineData("counts two of unrelated lives", StatedAtB, "P.count(r) + P.count(z)", "")]
    [InlineData("counts one that a Case holds", "", "P.some(maybe(r))", "")]
    [InlineData("shortens it to where the other stands (guard)", "    a outlives z\n" + StatedAtB, "P.size(r, z)", "")]
    [InlineData("weighs it beside a shorter number", "", "P.size(r, z)", "UnprovenOriginRelation_Kd")]
    [InlineData("counts a number of which nothing is said (guard)", "", "P.count(z)", "NoApplicableOverload_Kd")]
    [InlineData("puts two of unrelated lives at one", StatedAtB, "P.both(r, z)", "UnprovenOriginRelation_Kd")]
    public void AStatedPartIsHandedOn(string does, string relations, string call, string record)
    {
        var program = StatedKind + $"func open<P is Kind> {{origin a}} (r: ref{{a}}/i32, z: ref/i32, c: Case<P>{{a}}) -> i32\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n{relations}    return {call}\n" +
            "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(n@ref, m@ref, Case<Word>.init(n@ref)))\")\n";
        CompilationTestHelper.AssertRecordsAtLines(does, program, record.Length == 0 ? string.Empty : $"{record}: return {call}");
    }

    // What the kind gives back lives as long as the part, for no other life.
    [Theory]
    [InlineData("r", "")]
    [InlineData("z", "UnprovenOriginRelation_Kd: return P.back(r)")]
    public void AStatedPartComesBackForItsOwnLife(string life, string record)
    {
        var program = StatedKind + $"func open<P is Kind>(r: ref/i32, z: ref/i32) -> ref{{{life}}}/i32\n    P.(Kind).Part{{r}} is ref{{r}}/i32\n    return P.back(r)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(life, program, record);
    }

    // The function is a value here, whose call has a solve of its own.
    [Theory]
    [InlineData("r", "")]
    [InlineData("z", "NoApplicableOverload_Kd: return f(z)")]
    public void AStatedPartIsHandedToAFunctionValue(string number, string record)
    {
        var program = StatedKind + $"func open<P is Kind>(r: ref/i32, z: ref/i32) -> i32\n    P.(Kind).Part{{r}} is ref{{r}}/i32\n    let f = plain<P>\n    return f({number})\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(number, program, record);
    }

    private const string HandedKind = StatedKind +
        """
        struct Bag<T>
            public let item: T
            public init(item: T) => self.item = item@move
        func weigh<P is Kind> {origin s} (bag: ref/Bag<P.(Kind).Part{s}>, y: ref{s}/i32) -> i32 => y@follow

        """;

    private const string HandedHeader = "func open<P is Kind>(u: uniq/i32, r: ref{u}/i32, z: ref/i32, bag: Bag<ref{u}/i32>, xs: Array<ref{u}/i32>, o: ref/Option<ref{u}/i32>) -> i32\n    P.(Kind).Part{u} is ref{u}/i32\n";

    // SPEC 10.2, 15.3.6 (PLAN G4268): an argument stands at a part as the common adaptation hands it there: a number that is lent alone, or out of a list, as the shared number that the part is, a bag as what
    // is lent of it. Each row had the record of a call that fits nothing before, unless it says guard. The last guard keeps an answer that SPEC does not ask for: by 15.3.6 both stated parts take the number, one by a value read, so the other bounds would decide.
    [Theory]
    [InlineData("counts a number that is lent to it alone", "", "return P.count(u)", "")]
    [InlineData("the same by a rule kept in a local", "", "let f = plain<P>\n    return f(u)", "")]
    [InlineData("weighs it beside a longer number", "    z outlives u\n", "return P.size(u, z)", "")]
    [InlineData("weighs it beside a number that dies first", "", "return P.size(u, z)", "UnprovenOriginRelation_Kd: return P.size(u, z)")]
    [InlineData("has it back and changes the number behind the last look", "", "let k = P.back(u)@follow\n    u@follow = 8\n    return k + u@follow", "")]
    [InlineData("changes the number while it is lent on", "", "let k = P.back(u)\n    u@follow = 8\n    return k@follow", "ComparisonLoanConflict_Kd: u@follow = 8")]
    [InlineData("counts each of a list", "", "var sum = 0\n    for x in xs => sum += P.count(x)\n    return sum", "")]
    [InlineData("counts one that an Option holds", "", "return match o\n        .Some(let x) => P.count(x)\n        .None => 0", "")]
    [InlineData("looks into a bag", "    z outlives u\n", "return weigh<P>(bag, z)", "")]
    [InlineData("the same by a rule kept in a local (guard)", "    z outlives u\n", "let f = weigh<P>\n    return f(bag, z)", "")]
    [InlineData("looks into it beside a number that dies first", "", "return weigh<P>(bag, z)", "UnprovenOriginRelation_Kd: return weigh<P>(bag, z)")]
    [InlineData("counts a number of its own (guard)", "", "let own = 5\n    return P.count(own)", "NoApplicableOverload_Kd: return P.count(own)")]
    [InlineData("counts a shared number where another part is a plain one (guard)", "    P.(Kind).Part{z} is i32\n", "return P.count(r)", "")]
    public void AnArgumentStandsAtAPartAsItIsHandedOver(string does, string relations, string body, string record)
        => CompilationTestHelper.AssertRecordsAtLines(does, HandedKind + HandedHeader + relations + "    " + body + "\npublic func main() => ()\n", record);

    // PLAN G4414: a function as an argument of a function value whose parameter is a part that a premise states as a Function Type is erased once the call has said which part it is. Before: InternalInvariant_Kd.
    [Theory]
    [InlineData("add")]
    [InlineData("kept")]
    public void AFunctionIsHandedToAFunctionValueAsAPart(string rule)
    {
        var program =
            $$"""
            contract Kind
                associate Part{origin s}
                func run {origin s} (part: Self.Part{s}, n: i32) -> i32
            struct Word
                Self is Kind
                associate Part{_} is (i32) -> i32
                public func run(part: (i32) -> i32, n: i32) -> i32 => part(n)
            func add(n: i32) -> i32 => n + 4
            func run<P is Kind> {origin s} (part: P.(Kind).Part{s}, y: ref{s}/i32) -> i32 => P.run(part@move, y@follow)
            func open<P is Kind>(y: ref/i32) -> i32
                P.(Kind).Part{y} is (i32) -> i32
                let f = run<P>
                let kept = add
                return f({{rule}}, y)
            public func main()
                let m = 30
                Console.writeLine("\(open<Word>(m@ref))")

            """;
        ScalarEmissionTest.EmitFixture("TypeIdentityHandedRule_" + rule, program, "34\n");
    }

    private const string HeldKind =
        """
        enum Either<T, U>
            Left(T)
            Right(U)
        struct Box<T, U>
            public let item: T
            public let rest: Option<U>
            public init(item: T)
                self.item = item@move
                self.rest = .None
        func left<T, U>(x: T) -> Either<T, U> => .Left(x@move)
        func lend<U>(x: ref/i32) -> Either<ref{x}/i32, U> => .Left(x)
        func hand<T>(x: T, n: i32) -> T => x@move
        func hand<T>(x: T, n: i64) -> Option<T> => .Some(x@move)
        contract Kind
            associate Part{origin s}
            func count {origin s} (part: Self.Part{s}) -> i32
        func size<P is Kind> {origin s} (part: P.(Kind).Part{s}, y: ref{s}/i32) -> i32 => P.count(part@move) + y@follow
        func back<P is Kind> {origin s} (part: P.(Kind).Part{s}, y: ref{s}/i32) -> ref{s}/i32 => y

        """;

    // SPEC 15.3.6 Applications, 10.5.1 (PLAN G4268): an argument without a Type of its own stands for the part that the header states by what it holds: a literal, a Case, a pair, a list and each source of
    // an `if` by their parts, a call that waits by what its own resolution gives there. Each VALID row was refused before, in the named call and in the function value; a number that dies before the part is
    // the INVALID twin of each, and its record stands at the relation that fails.
    [Theory]
    [InlineData("i32", "5")]
    [InlineData("i32", "2 + 3")]
    [InlineData("Option<ref{r}/i32>", ".Some(r)")]
    [InlineData("Option<ref{r}/i32>", ".None")]
    [InlineData("Option<ref{r}/i32>", "if r@follow == 7 => .Some(r) else => .None")]
    [InlineData("Option<ref{r}/i32>", ".Some(hand(r, 5))")]
    [InlineData("(ref{r}/i32, i32)", "(r, 5)")]
    [InlineData("(Option<ref{r}/i32>, i32)", "(.Some(r), 5)")]
    [InlineData("Array<ref{r}/i32>", "[r, r]")]
    [InlineData("(i32) -> i32", "func [] (n: i32) -> i32 => n + 5")]
    [InlineData("Either<ref{r}/i32, i32>", "Either.Left(r)")]
    [InlineData("Either<ref{r}/i32, i32>", "left(r)")]
    [InlineData("Either<ref{r}/i32, i32>", "lend(r)")]
    [InlineData("Box<ref{r}/i32, i32>", "Box.init(r)")]
    [InlineData("ref{r}/i32", "hand(r, 5)")]
    public void AnArgumentWithoutATypeStandsForAPartByWhatItHolds(string part, string argument)
    {
        foreach (var (form, call) in HeldCalls(argument))
        {
            var program = HeldKind + $"func open<P is Kind>(r: ref/i32, y: ref/i32) -> i32\n    P.(Kind).Part{{r}} is {part}\n";
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {part}, {argument}", program + "    y outlives r\n" + call + "public func main() => ()\n", string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{form}, dies first: {part}, {argument}", program + call + "public func main() => ()\n", "UnprovenOriginRelation_Kd: " + call.Split('\n')[^2].Trim());
        }
    }

    // A number that lives longer than the stated part fits it; one of a life of which nothing is said does not, so nothing says what the callee's Origin is.
    [Theory]
    [InlineData("Option<ref{r}/i32>", ".Some(w)")]
    [InlineData("Option<ref{r}/i32>", ".Some(hand(w, 5))")]
    [InlineData("(ref{r}/i32, i32)", "(w, 5)")]
    [InlineData("Array<ref{r}/i32>", "[r, w]")]
    [InlineData("Either<ref{r}/i32, i32>", "Either.Left(w)")]
    [InlineData("Either<ref{r}/i32, i32>", "left(w)")]
    [InlineData("Either<ref{r}/i32, i32>", "lend(w)")]
    [InlineData("Box<ref{r}/i32, i32>", "Box.init(w)")]
    [InlineData("ref{r}/i32", "hand(w, 5)")]
    public void WhatItHoldsFitsTheStatedPartOrSaysNothing(string part, string argument)
    {
        var program = HeldKind + $"func open<P is Kind>(r: ref/i32, w: ref/i32, y: ref/i32) -> i32\n    P.(Kind).Part{{r}} is {part}\n    y outlives r\n";
        foreach (var (form, call) in HeldCalls(argument))
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {part}, {argument}", program + "    w outlives r\n" + call + "public func main() => ()\n", string.Empty);
        }

        CompilationTestHelper.AssertRecordsAtLines($"another life: {part}, {argument}", program + $"    return size<P>({argument}, y)\npublic func main() => ()\n", $"NoApplicableOverload_Kd: return size<P>({argument}, y)");
    }

    // Guard: a call that waits for its number may give back a part itself, at a life of which the header says nothing. The stated part is another one, and the number beside gives the Origin.
    [Theory]
    [InlineData("y", true)]
    [InlineData("r", false)]
    public void AWaitingCallMayBeAnotherPart(string number, bool holds)
    {
        foreach (var (form, call) in HeldCalls("hand(v@move, 5)", number))
        {
            CompilationTestHelper.AssertRecordsAtLines(
                $"{form}: {number}",
                HeldKind + $"func open<P is Kind>(r: ref/i32, y: ref/i32, v: P.(Kind).Part{{y}}) -> i32\n    P.(Kind).Part{{r}} is ref{{r}}/i32\n{call}public func main() => ()\n",
                holds ? string.Empty : "UnprovenOriginRelation_Kd: " + call.Split('\n')[^2].Trim());
        }
    }

    // SPEC 15.3.6 Applications: the stated parts are asked with what the argument holds as it stands first, as for one with a Type. The number fits the second part so and the first only by its value, so the
    // callee's Origin is z (refused before); the same call does not give a number for x.
    [Theory]
    [InlineData("#", "hand(x, 5)")]
    [InlineData("Option<#>", ".Some(x)")]
    [InlineData("(#, i32)", "(x, 5)")]
    public void WhatAnArgumentHoldsIsAskedAsItStandsFirst(string part, string argument)
    {
        foreach (var (life, record) in new[] { ("z", string.Empty), ("x", $"NoApplicableOverload_Kd: return back<P>({argument}, x)") })
        {
            var premises = $"    x outlives z\n    P.(Kind).Part{{x}} is {part.Replace("#", "i32")}\n    P.(Kind).Part{{z}} is {part.Replace("#", "ref{z}/i32")}\n";
            CompilationTestHelper.AssertRecordsAtLines(
                $"{life}: {part}, {argument}",
                HeldKind + $"func open<P is Kind>(x: ref/i32, z: ref/i32) -> ref{{{life}}}/i32\n{premises}    return back<P>({argument}, x)\npublic func main() => ()\n",
                record);
        }
    }

    // SPEC 15.3.6 Applications (DECISIONS Q203): two stated parts that both take what the argument holds give the callee's Origin nothing, and nothing else decides it here. Guard: refused before too.
    [Theory]
    [InlineData("i32", "5")]
    [InlineData("Option<ref{#}/i32>", ".Some(y)")]
    public void TwoStatedPartsThatTakeWhatItHoldsSayNothing(string part, string argument)
        => CompilationTestHelper.AssertRecordsAtLines(
            argument,
            HeldKind + $"func open<P is Kind>(r: ref/i32, y: ref/i32) -> i32\n    y outlives r\n    P.(Kind).Part{{r}} is {part.Replace("#", "r")}\n    P.(Kind).Part{{y}} is {part.Replace("#", "y")}\n    return P.count({argument})\npublic func main() => ()\n",
            $"NoApplicableOverload_Kd: return P.count({argument})");

    [Fact]
    public void WhatAnArgumentHoldsIsReadAtRun()
    {
        var program = HeldKind +
            """
            struct Maybe
                Self is Kind
                associate Part{origin s} is Option<ref{s}/i32>
                public func count(part: Option<ref/i32>) -> i32
                    return match part
                        .Some(let x) => x@follow
                        .None => 1
            struct Pick
                Self is Kind
                associate Part{origin s} is Either<ref{s}/i32, i32>
                public func count(part: Either<ref/i32, i32>) -> i32
                    return match part
                        .Left(let x) => x@follow
                        .Right(let n) => n
            func some<P is Kind>(r: ref/i32, y: ref/i32) -> i32
                P.(Kind).Part{r} is Option<ref{r}/i32>
                y outlives r
                let f = size<P>
                return size<P>(.Some(r), y) + f(if y@follow == 30 => .Some(hand(r, 5)) else => .None, y) + f(.None, y)
            func pick<P is Kind>(r: ref/i32, y: ref/i32) -> i32
                P.(Kind).Part{r} is Either<ref{r}/i32, i32>
                y outlives r
                let f = size<P>
                return size<P>(left(r), y) + f(lend(r), y) + f(Either.Left(r), y)
            public func main()
                let n = 7
                let m = 30
                Console.writeLine("\(some<Maybe>(n@ref, m@ref)) \(pick<Pick>(n@ref, m@ref))")

            """;
        ScalarEmissionTest.EmitFixture("TypeIdentityHeldParts", program, "105 111\n");
    }

    private const string AtU = "    P.(Kind).Part{u} is ref{u}/i32\n";

    // SPEC 15.3.6, 15.6.4, 8.2.3 (PLAN G4439): a function value whose input is a part is called at the part that the header states, as a named function is: the call solves the callee's Origin, and the part has
    // its form there alone. Fail-before: InternalInvariant_Kd at the call, unless a row says otherwise; the last two before the guards NoApplicableOverload_Kd.
    [Theory]
    [InlineData("hands it a number", "(#) -> i32", "", "return f(r)", "")]
    [InlineData("hands it a longer number", "(#) -> i32", "    z outlives r\n", "return f(z)", "")]
    [InlineData("hands it a part and a longer number", "(#, ref{s}/i32) -> i32", "    z outlives r\n", "return f(r, z)", "")]
    [InlineData("the same beside a number that dies first", "(#, ref{s}/i32) -> i32", "", "return f(r, z)", "UnprovenOriginRelation_Kd: return f(r, z)")]
    [InlineData("hands it a number that both stated parts take, where the one beside says the life", "(#, ref{s}/i32) -> i32", "    z outlives r\n" + StatedAtB, "return f(z, r)", "")]
    [InlineData("has the part back", "(#) -> #", "", "let k: ref{r}/i32 = f(r)\n    return k@follow", "")]
    [InlineData("has it back for another life", "(#) -> #", "", "let k: ref{z}/i32 = f(r)\n    return k@follow", "UnprovenOriginRelation_Kd: let k: ref{z}/i32 = f(r)")]
    [InlineData("hands it a pair", "((#, i32)) -> i32", "", "let p = (r, 2)\n    return f(p)", "")]
    [InlineData("hands it a number that may be missing", "(Option<#>) -> i32", "", "return f(maybe(r))", "")]
    [InlineData("lends it the part", "(ref/#) -> i32", "", "return f(r@ref)", "")]
    [InlineData("changes a number behind the rule's last look", "(#) -> ref{s}/i32", AtU, "let k = f(u)@follow\n    u@follow = 8\n    return k + u@follow", "")]
    [InlineData("changes it while the rule's result lives", "(#) -> ref{s}/i32", AtU, "let k = f(u)\n    u@follow = 8\n    return k@follow", "ComparisonLoanConflict_Kd: u@follow = 8")]
    [InlineData("hands it a number of which nothing is said (guard)", "(#) -> i32", "", "return f(z)", "NoApplicableOverload_Kd: return f(z)")]
    [InlineData("hands it a number that both stated parts take, where nothing says the life (guard)", "(#) -> i32", "    z outlives r\n" + StatedAtB, "return f(z)", "NoApplicableOverload_Kd: return f(z)")]
    [InlineData("calls a rule written in place (guard)", "(#) -> i32", "", "let g = func [] {origin s} (x: #) -> # => x@move\n    let k: ref{r}/i32 = g(r)\n    return k@follow", "")]
    public void AFunctionValueIsCalledAtAStatedPart(string does, string signature, string relations, string body, string record)
    {
        var program = $"func open<P is Kind>(r: ref/i32, z: ref/i32, u: uniq/i32, f: {{origin s}} {signature}) -> i32\n    P.(Kind).Part{{r}} is ref{{r}}/i32\n{relations}    {body}\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(does, StatedKind + program.Replace("#", "P.(Kind).Part{s}"), record);
    }

    [Fact]
    public void AFunctionValueIsCalledAtAStatedPartAtRun()
    {
        var program = StatedKind +
            """
            func twice(x: ref/i32) -> i32 => x@follow * 2
            func more<P is Kind>(r: ref/i32, f: {origin s} (P.(Kind).Part{s}) -> i32, n: i32 = f(r)) -> i32
                P.(Kind).Part{r} is ref{r}/i32
                return n + 1
            func open<P is Kind>(r: ref/i32, z: ref/i32, u: uniq/i32, f: {origin s} (P.(Kind).Part{s}) -> P.(Kind).Part{s}, g: {origin s} (P.(Kind).Part{s}, ref{s}/i32) -> i32) -> i32
                P.(Kind).Part{r} is ref{r}/i32
                P.(Kind).Part{u} is ref{u}/i32
                z outlives r
                let k: ref{r}/i32 = f(r)
                let j: ref{u}/i32 = f(u)
                return k@follow + j@follow + g(r, z)
            public func main()
                let n = 7
                let m = 30
                var k = 2
                let sum = open<Word>(n@ref, m@ref, k@uniq, func (x: ref/i32) => x, func (x: ref/i32, y: ref/i32) => x@follow * 2 + y@follow)
                Console.writeLine("\(sum) \(more<Word>(n@ref, twice))")

            """;
        ScalarEmissionTest.EmitFixture("TypeIdentityCalledAtParts", program, "53 15\n");
    }

    private const string LentKind =
        """
        contract Kind
            associate Part{origin s}
            func size {origin s} (part: Self.Part{s}, y: ref{s}/i32) -> i32
            func back {origin s} (part: Self.Part{s}) -> ref{s}/i32
            func put {origin s} (slot: uniq/Self.Part{s}, part: Self.Part{s}) -> ()
        contract Lent: Kind
            associate Kind.Part{origin o} is ref{o}/i32
        contract Scale
            associate Mark{origin s}
            func weigh {origin s} (mark: Self.Mark{s}, y: ref{s}/i32) -> i32
        contract Even: Scale
            associate Scale.Mark{_} is i32
        contract Both
            associate Part{origin s}
            associate Place{origin s}
            func join {origin s} (part: Self.Part{s}, y: ref{s}/i32) -> i32
        contract Named: Both
            associate Both.Part{origin o} is Self.(Both).Place{o}
        contract Paired: Both
            associate Both.Part{origin o} is (Self.(Both).Place{o}, i32)
        contract Asked
            func asked(self: ref/Self) -> i32
        public func main() => ()

        """;

    private const string LentHeader = " {origin b} (r: ref/i32, z: ref{b}/i32, slot: uniq/ref{b}/i32) -> ";
    private const string LentAtR = "    P.(Kind).Part{r} is ref{r}/i32\n    b outlives r\n";
    private const string LentShelf = "struct Shelf<P is Kind> {origin a}\n    P.(Kind).Part{a} is ref{a}/i32\n    let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n";

    // SPEC 8.2.3 Equivalents, 15.3.5 Projections: where the Contract says what the part is at every Origin, the argument is evidence for that Type, and a premise at one Origin fixes nothing.
    // The first two rows and the last were refused before, and so were the numbers that 10.2 lends there (PLAN G4268: weighed, each had an Origin relation that fails). The others guard: a premise at a, read in the place of the Contract, refused the VALID ones.
    [Theory]
    [InlineData("weighs the shorter number beside the longer", "func open<P is Lent>" + LentHeader + "i32\n    return P.size(r, z)\n", "")]
    [InlineData("does so with a premise at the longer life", "func open<P is Lent>" + LentHeader + "i32\n    P.(Kind).Part{b} is ref{b}/i32\n    return P.size(r, z)\n", "")]
    [InlineData("gives the longer number back", "func open<P is Lent>" + LentHeader + "ref{b}/i32\n" + LentAtR + "    return P.back(z)\n", "")]
    [InlineData("gives the shorter number back as the longer", "func open<P is Lent>" + LentHeader + "ref{b}/i32\n" + LentAtR + "    return P.back(r)\n", "UnprovenOriginRelation_Kd: return P.back(r)")]
    [InlineData("puts the longer number into a slot of its life", "func open<P is Lent>" + LentHeader + "()\n" + LentAtR + "    P.put(slot, z)\n", "")]
    [InlineData("puts the shorter number there", "func open<P is Lent>" + LentHeader + "()\n" + LentAtR + "    P.put(slot, r)\n", "UnprovenOriginRelation_Kd: P.put(slot, r)")]
    [InlineData("gives the longer number back by itself", "func open<P is Lent> {origin a} (x: P.(Kind).Part{a}, z: ref/i32, left: i32) -> ref{a}/i32\n    P.(Kind).Part{a} is ref{a}/i32\n    z outlives a\n    let y: ref{z}/i32 = if left == 0 => z else => open<P>(z, z, left - 1)\n    return y\n", "")]
    [InlineData("weighs a number that is lent to it alone", "func open<P is Lent>(u: uniq/i32, z: ref/i32) -> i32\n    return P.size(u, z)\n", "")]
    [InlineData("gives it back as one that lives longer", "func open<P is Lent>(u: uniq/i32, z: ref/i32) -> ref{z}/i32\n    return P.back(u)\n", "UnprovenOriginRelation_Kd: return P.back(u)")]
    [InlineData("weighs a number of its own", "func open<P is Lent>(z: ref/i32) -> i32\n    let own = 5\n    return P.size(own, z)\n", "")]
    [InlineData("gives a number of its own back", "func open<P is Lent>(z: ref/i32) -> ref{z}/i32\n    let own = 5\n    return P.back(own)\n", "UnsatisfiedOriginRelation_Kd: return P.back(own)")]
    [InlineData("weighs a number that has no life", "func open<P is Even>(r: ref/i32) -> i32\n    P.(Scale).Mark{r} is i32\n    let own = 5\n    return P.weigh(r@follow, own@ref)\n", "")]
    [InlineData("gives a constant back in a block", LentShelf + "    Self is Asked when P is Lent\n        public func asked(self: ref/Self) -> i32 => 1\n        public func fixed(self: ref/Self, z: ref{static}/i32) -> ref{static}/i32 => P.back(z)\n", "")]
    [InlineData("gives it back outside of the block", LentShelf + "    public func fixed(self: ref/Self, z: ref{static}/i32) -> ref{static}/i32 => P.back(z)\n", "UnprovenOriginRelation_Kd: public func fixed(self: ref/Self, z: ref{static}/i32) -> ref{static}/i32 => P.back(z)")]
    public void APartThatAContractStatesForEveryLifeIsFree(string does, string body, string record)
        => CompilationTestHelper.AssertRecordsAtLines(does, LentKind + body, record);

    // The Contract says for every Origin that the part is another part, or holds one, and a premise at a says what that one is: the call reads both. Fail-before: NoApplicableOverload_Kd.
    [Theory]
    [InlineData("a part that is another", "Named", "ref{a}/i32", "r", "    z outlives a\n", "")]
    [InlineData("the same beside a shorter number", "Named", "ref{a}/i32", "r", "", "UnprovenOriginRelation_Kd: return P.join(r, z)")]
    [InlineData("a pair that holds one", "Paired", "(ref{a}/i32, i32)", "r@move", "    z outlives a\n", "")]
    [InlineData("a pair beside a shorter number", "Paired", "(ref{a}/i32, i32)", "r@move", "", "UnprovenOriginRelation_Kd: return P.join(r@move, z)")]
    public void AContractsPartIsReadThroughToAPremise(string does, string contract, string number, string argument, string relation, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            does,
            LentKind + $"func open<P is {contract}> {{origin a}} (r: {number}, z: ref/i32, named: ref{{a}}/i32) -> i32\n    P.(Both).Place{{a}} is ref{{a}}/i32\n{relation}    return P.join({argument}, z)\n",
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
            func size {origin s} (part: Self.Part{s}, y: ref{s}/i32) -> i32
            func back {origin s} (part: Self.Part{s}, y: ref{s}/i32) -> ref{s}/i32
            func first {origin s} (parts: Array<Self.Part{s}>, y: ref{s}/i32) -> ref{s}/i32
            func make(y: ref/i32) -> Self.Part{y}
        contract Shown: Kind
            associate Kind.Part{origin o} is Num{o}
        struct Word
            Self is Kind
            associate Kind.Part{origin s} is Option<Num{s}>
            public func size {origin s} (part: Option<Num{s}>, y: ref{s}/i32) -> i32 => y@follow
            public func back {origin s} (part: Option<Num{s}>, y: ref{s}/i32) -> ref{s}/i32 => y
            public func first {origin s} (parts: Array<Option<Num{s}>>, y: ref{s}/i32) -> ref{s}/i32 => y
            public func make(y: ref/i32) -> Option<Num{y}> => .Some(Num.init(y))
        func back<P is Kind> {origin s} (part: P.(Kind).Part{s}, y: ref{s}/i32) -> ref{s}/i32
            return P.back(part@move, y)
        contract Duo
            associate Out{origin s, origin t}
            func first {origin s, origin t} (x: Self.Out{s, t}) -> ref{s}/i32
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
        struct Maybe<Q is Shelf>
            Self is Shelf
            associate Shelf.Good{origin s} is Option<Q.(Shelf).Good{s}>
        func count<P is Shelf> {origin s} (good: P.(Shelf).Good{s}) -> i32
            return 1
        public func main() => ()

        """;

    // SPEC 8.2.3, 15.3.5 Projections, 15.3.6 (PLAN G4269): a part that is a view, a pair of Origins or a holder of one gives the callee's Origins what the Type that it IS gives them, as an argument and as a
    // result, and no bound by its own Origins' places. The VALID rows were refused before, each INVALID one was refused and has the one record of the plain call now, unless a row says guard.
    [Theory]
    [InlineData("hands a longer view on beside a number", "func open<P is Shown> {origin b} (r: ref/i32, z: ref{b}/i32, v: Num{b}) -> ref{r}/i32\n    b outlives r\n    return P.back(v@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P is Shown> {origin b} (r: ref/i32, z: ref{b}/i32, v: Num{b}) -> ref{r}/i32\n    return P.back(v@move, r)\n", "UnprovenOriginRelation_Kd: return P.back(v@move, r)")]
    [InlineData("weighs it where a premise alone says the part", "func open<P is Kind> {origin b} (r: ref/i32, z: ref{b}/i32, v: Num{b}) -> i32\n    P.(Kind).Part{r} is Num{r}\n    b outlives r\n    return P.size(v@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P is Kind> {origin b} (r: ref/i32, z: ref{b}/i32, v: Num{b}) -> i32\n    P.(Kind).Part{r} is Num{r}\n    return P.size(v@move, r)\n", "UnprovenOriginRelation_Kd: return P.size(v@move, r)")]
    [InlineData("hands a list of parts on", "func open<P is Shown> {origin b} (r: ref/i32, z: ref{b}/i32, vs: Array<P.(Kind).Part{b}>) -> ref{r}/i32\n    b outlives r\n    return P.first(vs@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P is Shown> {origin b} (r: ref/i32, z: ref{b}/i32, vs: Array<P.(Kind).Part{b}>) -> ref{r}/i32\n    return P.first(vs@move, r)\n", "UnprovenOriginRelation_Kd: return P.first(vs@move, r)")]
    [InlineData("gives back what the kind makes of a longer number", "func open<P is Kind>(r: ref/i32, z: ref/i32) -> Option<Num{r}>\n    P.(Kind).Part{r} is Option<Num{r}>\n    z outlives r\n    return P.make(z)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P is Kind>(r: ref/i32, z: ref/i32) -> Option<Num{r}>\n    P.(Kind).Part{r} is Option<Num{r}>\n    return P.make(z)\n", "UnprovenOriginRelation_Kd: return P.make(z)")]
    [InlineData("hands a known kind its part, a holder", "func open {origin a} (r: ref{a}/i32, z: ref/i32, v: Option<Num{a}>) -> ref{a}/i32\n    z outlives a\n    return back<Word>(v@move, z)\n", "")]
    [InlineData("the same of a life that ends first", "func open {origin a} (r: ref{a}/i32, z: ref/i32, v: Option<Num{a}>) -> ref{a}/i32\n    return back<Word>(v@move, z)\n", "UnprovenOriginRelation_Kd: return back<Word>(v@move, z)")]
    [InlineData("takes the first of a pair that the Contract turns", "func open<P is Turned> {origin a, origin b} (x: P.(Duo).Out{a, b}) -> ref{a}/i32\n    return P.first(x@move)\n", "")]
    [InlineData("takes the other of it", "func open<P is Turned> {origin a, origin b} (x: P.(Duo).Out{a, b}) -> ref{b}/i32\n    return P.first(x@move)\n", "UnprovenOriginRelation_Kd: return P.first(x@move)")]
    [InlineData("takes the first of the turned pair itself", "func open<P is Turned>(x: Pair) -> ref{x.w}/i32\n    return P.first(x@move)\n", "")]
    [InlineData("takes the other of that", "func open<P is Turned>(x: Pair) -> ref{x.u}/i32\n    return P.first(x@move)\n", "UnprovenOriginRelation_Kd: return P.first(x@move)")]
    [InlineData("exchanges two kinds in each round", "func open<P is Shown, Q is Shown> {origin b} (left: i32, v: P.(Kind).Part{b}, r: ref/i32) -> ref{r}/i32\n    b outlives r\n    return if left == 0 => P.back(v@move, r) else => open<Q, P>(left - 1, v@move, r)\n", "")]
    [InlineData("the same of a life that ends first", "func open<P is Shown, Q is Shown> {origin b} (left: i32, v: P.(Kind).Part{b}, r: ref/i32) -> ref{r}/i32\n    return if left == 0 => P.back(v@move, r) else => open<Q, P>(left - 1, v@move, r)\n", "UnprovenOriginRelation_Kd: return if left == 0 => P.back(v@move, r) else => open<Q, P>(left - 1, v@move, r)")]
    [InlineData("opens itself at a cursor of its own life (guard)", "func open<T is Source>(t: T, i: T.(Source).Item, r: ref/i32, z: ref/i32) -> (T.(Source).Item, ref{r}/i32)\n    let c: Cursor{r} = Cursor.init(r)\n    let p: (ref{r}/i32, ref{z}/i32) = open<Cursor{r}>(c@move, r, z, z)\n    return (i@move, r)\n", "")]
    [InlineData("the same with the lives of the numbers mixed up (guard)", "func open<T is Source>(t: T, i: T.(Source).Item, r: ref/i32, z: ref/i32) -> (T.(Source).Item, ref{r}/i32)\n    let c: Cursor{r} = Cursor.init(r)\n    let p: (ref{r}/i32, ref{z}/i32) = open<Cursor{r}>(c@move, r, r, z)\n    return (i@move, r)\n", "UnprovenOriginRelation_Kd: let p: (ref{r}/i32, ref{z}/i32) = open<Cursor{r}>(c@move, r, r, z)")]
    [InlineData("counts an optional good, whose own kind a premise knows (guard: a walk that skips the parts of a pair of Types met before refuses it)", "func open<P is Shelf> {origin a} (good: Option<Num{a}>, r: ref/i32) -> i32\n    P.(Shelf).Good{a} is Num{a}\n    return count<Maybe<P>>(good@move)\n", "")]
    [InlineData("the same where the premise speaks of another life (guard)", "func open<P is Shelf>(good: Option<Num>, r: ref/i32) -> i32\n    P.(Shelf).Good{r} is Num{r}\n    return count<Maybe<P>>(good@move)\n", "NoApplicableOverload_Kd: return count<Maybe<P>>(good@move)")]
    public void APartGivesWhatTheTypeThatItIsGives(string does, string body, string record)
        => CompilationTestHelper.AssertRecordsAtLines(does, ViewKind + body, record);

    [Fact]
    public void AHandedPartIsReadAtRun()
    {
        var program = HandedKind + "func open<P is Kind>(u: uniq/i32, z: ref/i32, bag: Bag<ref{u}/i32>, xs: Array<ref{u}/i32>) -> i32\n    P.(Kind).Part{u} is ref{u}/i32\n    z outlives u\n    let f = plain<P>\n" +
            "    var sum = 0\n    for x in xs => sum += P.count(x)\n    return sum + P.count(u) + f(u) + P.size(u, z) + weigh<P>(bag, z)\n" +
            "public func main()\n    var n = 7\n    let m = 30\n    let k = 2\n    Console.writeLine(\"\\(open<Word>(n@uniq, m@ref, Bag.init(k@ref), [k@ref, k@ref]))\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityHandedParts", program, "85\n");
    }

    [Fact]
    public void AStatedPartIsReadAtRun()
    {
        var program = StatedKind + "func open<P is Kind> {origin a} (c: Case<P>{a}, y: ref{a}/i32, left: i32) -> i32\n    P.(Kind).Part{a} is ref{a}/i32\n    if left != 0 => return open<P>(c@move, y, left - 1)\n" +
            "    let r: ref{a}/i32 = c.part@move\n    let f = plain<P>\n    return P.count(r) + P.size(r, y) + P.back(r)@follow + f(r)\n" +
            "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(Case<Word>.init(n@ref), m@ref, 2))\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityStatedParts", program, "58\n");
    }

    // The named call and the function value, which asks by a solve of its own.
    private static (string Form, string Call)[] HeldCalls(string argument, string number = "y")
        => [("named", $"    return size<P>({argument}, {number})\n"), ("value", $"    let f = size<P>\n    return f({argument}, {number})\n")];
}
