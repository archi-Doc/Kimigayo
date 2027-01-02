// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class ConditionalConformanceBindingTest
{
    // `Q<P<ref{q}/i32>{x}>` is Copy where `P` is `K`, so where `q outlives x`, and `Wc` needs the Copy of its argument.
    internal const string CopyTypes = EvidenceTypes + "struct Q<T>\n    Self is Copy when T is K\n    public let n: i32\nstruct Wc<T is Copy>\n    public let v: Option<T>\n";

    // `P<X>` is `K` where `OwnedOrigins(X) outlives z` (its `Item`), and the formation of `Wk<P<X>>` uses that conformance as evidence (PLAN G2242).
    private const string EvidenceTypes = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n" +
        "struct P<X> {origin z}\n    Self is K\n    public let v: Option<X>\n    public let y: ref{z}/i32\n" +
        "    public func mk(self: ref/Self) -> Option<ref{z}/X>\n        return .None\n" +
        "struct Wk<T is K>\n    public let v: Option<T>\n";

    private const string CopyPart = "{m}/Q<P<ref{q}/i32>{x}>";

    private const string CopyInput = "/Q<P<ref{q}/i32>{x}>"; // The same where no other place names `m`.

    // A slot `r` with x's value (StatedRow) and one that a value bounds from above alone (StatedBelow), each with a Type that states a relation of it: the
    // condition of `s/Q<..>`'s Copy, so in `s`'s owner case alone. NestedStatedRow states it in a nested body.
    private const string StatedRow = "var r0: Option<S{origin r}> = .Some(S.init(.Some(n)))|let c0: Option<Wc<s{m}/Q<P<ref{q}/i32>{r}>>> = .None|";
    private const string StatedBelow = "var r0: Option<C{origin r}> = .None|let e1: Option<ref{m}/ref{r}/i32> = .None|let c0: Option<Wc<s{m}/Q<P<ref{r}/i32>{x}>>> = .None|";
    private const string HandOut = "let g = func [r0] (u: ref{q}/i32) -> ref{r}/i32 => u|return g(p)"; // q's value at the slot
    private const string NestedStatedRow = "let mk = func [n] ()|    var r0: Option<S{origin r}> = .Some(S.init(.Some(n)))|    let b = func [r0] ()|        let c0: Option<Wc<s{m}/Q<P<ref{q}/i32>{r}>>> = .None|    return ";

    private const string ResOfCases = ResultPremiseTest.Convs + ResultPremiseTest.ConvSink + "    wb.o outlives a0\n    a0 outlives wb.o\n" + ResultPremiseTest.ConvEnds + "    return idc()\n" +
        ResultPremiseTest.ConvCaller + ResultPremiseTest.ConvCall + ResultPremiseTest.ConvRead;

    // g's result needs `q outlives x` for its layer in every case and for the Copy of `Q<P<..>>` where s2 is an owner; `#` is f's relations.
    private const string LayerAndCopy = CopyTypes +
        "func g<s2/U> {origin p1Origin, origin x} (p1: s2{p1Origin}/U, p0: ref/i32) -> (Option<Wc<s2{p1Origin and p0}/Q<P<ref{p0}/i32>{x}>>>, Option<ref{x}/ref{p0}/i32>)\n    s2 is owner or ref\n    return (.None, .None)\nfunc f<s/T>(v: s/i32, y: ref/i32, z: ref/i32) -> i32\n    s is owner or ref\n#    let t = g<s/i32>(v@move, y)\n    let u = t.1\n    let w: Option<ref{z}/ref{y}/i32> = u\n    return 0\n";

    private const string BorrowCasePremise = "x: t{q}/ref{p}/i32, ";
    private const string PinnedQ = "z: uniq/ref{q}/i32, ";

    private const string BlockMemberNamesItsConformance = """
        contract C
            func m(self: ref/Self, other: ref/Box<Self>) -> i32
        struct Box<T is C>
            public init() => ()
        struct S<T>
            public init() => ()
            Self is C when T is Copy
                public func m(self: ref/Self, other: ref/Box<S<T>>) -> i32 => 1
        func use(s: ref/S<i32>, b: ref/Box<S<i32>>) -> i32 => s.m(b)
        """;

    private const string MemberOutsideTheBlockLacksTheCondition = """
        contract C
            func m(self: ref/Self, other: ref/Box<Self>) -> i32
        struct Box<T is C>
            public init() => ()
        struct S<T>
            Self is C when T is Copy
            public init() => ()
            public func m(self: ref/Self, other: ref/Box<S<T>>) -> i32 => 1
        """;

    private const string ConditionalMemberStatesTheCondition = """
        contract C
            func m(self: ref/Self, other: ref/Box<Self>) -> i32
        struct Box<T is C>
            public init() => ()
        struct S<T>
            Self is C when T is Copy
            public init() => ()
            public func m(self: ref/Self, other: ref/Box<S<T>>) -> i32
                T is Copy
                return 1
        """;

    private const string RefutedConditionAtAWrittenType = """
        contract C
            func m(self: ref/Self, other: ref/Box<Self>) -> i32
        struct Box<T is C>
            public init() => ()
        struct N
            public init() => ()
        struct S<T>
            public init() => ()
            Self is C when T is Copy
                public func m(self: ref/Self, other: ref/Box<S<T>>) -> i32 => 1
        func use(b: ref/Box<S<N>>) -> i32 => 1
        """;

    // PLAN G831's further forms of an implementation input's pair layer (AnImplementationInputsPairLayerIsProvenWellFormedInEachForm),
    // `«y»` the required `y2`'s Origin.
    private const string PairTargetInAField = """
        struct Box<E>
            public let item: E
            public init(item: E) => self.item = item@move
        contract M
            func put<t/U>(self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, x: t{q2}/Box<ref{j}/i32>, y2: t{«y»}/i32) -> t{q2}/i32
                t is owner or ref
        struct H
            Self is M
            public func put<t/U> {origin q, origin p} (self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, x: t{q}/Box<ref{p}/i32>, y2: t{p}/i32) -> t{q}/i32
                t is owner or ref
                return y2@move
        """;

    private const string NestedPairLayersOfTwoBinders = """
        contract M
            func put<t/U, s/W>(self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, r2: ref/i32, x: t{r2}/s{q2}/ref{j}/i32, y2: s{«y»}/i32) -> s{q2}/i32
                t is owner or ref
                s is owner or ref
                k outlives r2
        struct H
            Self is M
            public func put<t/U, s/W> {origin q, origin p} (self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, r2: ref/i32, x: t/s{q}/ref{p}/i32, y2: s{p}/i32) -> s{q}/i32
                t is owner or ref
                s is owner or ref
                return y2@move
        """;

    private const string RenamedImplementationBinder = """
        contract M
            func put<t/U>(self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, x: t{q2}/ref{j}/i32, y2: t{«y»}/i32) -> t{q2}/i32
                t is owner or ref
        struct H
            Self is M
            public func put<w/U> {origin q, origin p} (self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, x: w{q}/ref{p}/i32, y2: w{p}/i32) -> w{q}/i32
                w is owner or ref
                return y2@move
        """;

    // The owner's O-44, SPEC 8.8: a member names the conformance its signature needs under the premises it has: P in a block (8.8.1), its own
    // Constraints as a conditional member (7.5), none outside the block (8.8.2).
    [Theory]
    [InlineData(BlockMemberNamesItsConformance, "clean")]
    [InlineData(MemberOutsideTheBlockLacksTheCondition, "1*UnprovenConstraint_Kd")]
    [InlineData(ConditionalMemberStatesTheCondition, "clean")]
    [InlineData(RefutedConditionAtAWrittenType, "1*UnsatisfiedConstraint_Kd")]
    public void AConditionalImplementationsSignatureUsesItsPremises(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 8.9.2, 23.1.2 (G1141-B2): three conditional refinements of K map K.Item to three Types, so each pair disagrees, and each path's
    // clause reports its own disagreement: D3's, which the agreement loop judges after the failing pair, is reported too (lost before, Q13
    // class 4: an independent record regained).
    [Fact]
    public void EveryDisagreeingConditionalMappingReportsAtItsClause()
        => Assert.Equal(
            "IncompatibleContractImplementation_Kd 10:5 Self is D1 | IncompatibleContractImplementation_Kd 12:5 Self is D2 | IncompatibleContractImplementation_Kd 14:5 Self is D3",
            string.Join(" | ", DiagnosticCorpus.LocatedRecords("contract K\n    associate Item\ncontract P1\ncontract P2\ncontract P3\ncontract D1: K\ncontract D2: K\ncontract D3: K\nstruct W<T>\n    Self is D1 when T is P1\n        associate K.Item is i32\n    Self is D2 when T is P2\n        associate K.Item is i64\n    Self is D3 when T is P3\n        associate K.Item is u8\npublic func main() => ()\n")));

    // SPEC 8.9.2: the mappings of two paths whose references may be one Type (`P<T>` and `P<V>` where T is V) are compared where both paths'
    // whole conditions can hold there, whichever clause is written first and whichever head's parameter a condition names. `i32` is not Mark, and
    // it is Copy: that pair meets at T = V = i32 and disagrees.
    [Theory]
    [InlineData("V is Mark", "V is i32", "clean")]
    [InlineData("T is Mark", "V is i32", "clean")]
    [InlineData("V is string", "V is i32", "clean")]
    [InlineData("V is Copy", "V is i32", "1*IncompatibleContractImplementation_Kd")]
    public void TheOrderOfTwoConditionalClausesDecidesNoAgreement(string left, string right, string records)
    {
        const string Head = "contract Mark\ncontract P<U>\n    func f(self: ref/Self, u: ref/U) -> i32\ncontract A<U>: P<U>\ncontract B<U>: P<U>\nstruct S<T, V>\n    var value: T\n";
        var a = $"    Self is A<T> when {left}\n        public func f(self: ref/Self, u: ref/T) -> i32 => 1\n";
        var b = $"    Self is B<V> when {right}\n        public func f(self: ref/Self, u: ref/V) -> i32 => 2\n";
        Assert.Equal((records, records), (DiagnosticCorpus.RecordProfile(Head + a + b), DiagnosticCorpus.RecordProfile(Head + b + a)));
    }

    // SPEC 8.9.2, 8.2.3 (Q-1730): both paths can hold, where T.(K).A is `ref{a}/i32` and `ref{b}/i32`, and must map PA.C to one Type there. The head of Y gives i32 whatever T.(K).A is.
    [Theory]
    [InlineData("i32", "clean")]
    [InlineData("i64", "2*IncompatibleContractImplementation_Kd")]
    public void PathsThatMeetAtTwoOriginsOfOneTypeMustAgree(string other, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile($$"""
            contract K
                associate A
            contract L
                associate C
            struct Y<U>
                Self is L
                associate L.C is i32
            contract PA
                associate C
            contract CA: PA
            contract CB: PA
            struct Op<T is K> {origin a, origin b}
                Self is CA when T.(K).A is ref{a}/i32
                    associate PA.C is Y<T.(K).A>.(L).C
                Self is CB when T.(K).A is ref{b}/i32
                    associate PA.C is {{other}}
                public let s: ref{a}/i32
                public let l: ref{b}/i32
            """));

    // SPEC 8.9.2, 8.2.3, 15.3.4 (PLAN G3409): `E is (D) -> i32` holds where D is the parameter's whole Function Type, whatever per-call Origin
    // that one quantifies, so both paths can hold and must map Base.A to one Type. Taken as apart, they let the value of one mapping be read
    // as the other's: 4096 as a reference, an access violation in safe code.
    [Theory]
    [InlineData("ref/i32", "Held", "v.r@follow@i64", "2*IncompatibleContractImplementation_Kd")]
    [InlineData("i32", "Held", "v.r@follow@i64", "2*IncompatibleContractImplementation_Kd")]
    [InlineData("ref/i32", "Fake", "v.x", "clean")]
    public void PathsThatANestedSignatureLeavesOpenMustAgree(string input, string taken, string read, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(PathsOverANestedSignature(input, taken, read), "Application"));

    [Fact]
    public void AgreeingPathsOverANestedSignatureExecute()
        => ScalarEmissionTest.EmitFixture("ConditionalPathsNestedSignature", PathsOverANestedSignature("ref/i32", "Fake", "v.x"), "4096\n");

    // SPEC 8.2.3 ("Other contradictory evidence is an Error only for a proposition obtained directly or queried"), 8.3.2: the Type's own
    // Constraint is obtained directly, and a path's condition refutes each of its alternatives, whatever D is. That 8.8.2 verifies a path
    // "even if no Type satisfies `P`" keeps such an error; it does not excuse it. The last row's path can hold. The conformance rests on the path's failed
    // condition, in which its implementation stands (SPEC 23.1.2).
    [Theory]
    [InlineData("string or bool", "i32", "2*InvalidConstraint_Kd")]
    [InlineData("string or bool", "Option<D>", "2*InvalidConstraint_Kd")]
    [InlineData("string or ((ref/i32) -> i32) -> string", "(D) -> i32", "2*InvalidConstraint_Kd")]
    [InlineData("string or ((ref/i32) -> i32) -> i32", "(D) -> i32", "clean")]
    public void APathThatRefutesItsTypesConstraintIsAnError(string constraint, string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("contract Base\n    associate A\ncontract L: Base\n    func make(self: ref/Self) -> Self.A\n" +
            $"struct P<E is {constraint}, D>\n    public init() => ()\n    Self is L when E is {condition}\n        associate Base.A is i32\n        public func make(self: ref/Self) -> i32 => 7\n"));

    // SPEC 8.9.2, 8.2.3 (Projections; PLAN G3452): at a position of a Function Type `M.(Q).B` and `M2.(Q).B` may be one Type though M and M2
    // differ (both are i32), so both paths can hold and must map Port.Item to one Type. Only values that differ (M3's borrow) take them apart.
    [Theory]
    [InlineData("string or (i32) -> M.(Q).B", "X is Owned", "(i32) -> M2.(Q).B", "ref{static}/i32", "2*IncompatibleContractImplementation_Kd")]
    [InlineData("string or (M.(Q).B, ref/i32) -> i32", "X is Owned", "(M2.(Q).B, ref/i32) -> i32", "ref{static}/i32", "2*IncompatibleContractImplementation_Kd")]
    [InlineData("string or (i32) -> M.(Q).B", "X is Owned", "(i32) -> M2.(Q).B", "i64", "clean")]
    [InlineData("(i32) -> M.(Q).B or (i32) -> M3.(Q).B", "F is (i32) -> M.(Q).B", "(i32) -> M3.(Q).B", "ref{static}/i32", "clean")]
    public void PathsOverProjectionsOfTwoSubjectsMustAgree(string own, string takes, string gives, string taken, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile($$"""
            contract Q
                associate B
            struct M
                Self is Q
                associate Q.B is i32
            struct M2
                Self is Q
                associate Q.B is i32
            struct M3
                Self is Q
                associate Q.B is ref{static}/i32
            contract Port
                associate Item
            contract Gives: Port
                func give(self: ref/Self) -> Self.Item
            contract Takes: Port
                func take(self: ref/Self, item: Self.Item) -> i32
            struct Hook<F is {{own}}, X>
                Self is Takes when {{takes}}
                    associate Port.Item is ({{taken}},)
                    public func take(self: ref/Self, item: ({{taken}},)) -> i32 => 1
                Self is Gives when F is {{gives}}
                    associate Port.Item is (i64,)
                    public func give(self: ref/Self) -> (i64,) => (4096,)

            """));

    // SPEC 8.9.2: two pairs of one Type ask one question, each in its own view: `T is Copy` where T is V and V is Option<W>, W string or i32; `T.E is
    // i32` where T is V and V is Es or Ei. A pair's scopes are lent (Binding.LendScope), and two stores answer by the scope alone: a capability
    // work (`Option<W> is Copy`) and a closed root (T's identities). So a pair that asked one keeps its scopes for the pass: lent again, they gave
    // the second pair the first one's answer, a false record after `meets` and a lost one after `apart`.
    [Theory]
    [InlineData("T is Copy", "V is Option<W>, W is string", "V is Option<W>, W is i32")]
    [InlineData("T is K, T.(K).E is i32", "V is Es", "V is Ei")]
    public void APairOfPathsAnswersInItsOwnView(string left, string apart, string meets)
    {
        CompilationTestHelper.AssertRecordsAtLines("apart first", TwoPairs(left, apart, meets), $"IncompatibleContractImplementation_Kd: Self is B2<V> when {meets}");
        CompilationTestHelper.AssertRecordsAtLines("meets first", TwoPairs(left, meets, apart), $"IncompatibleContractImplementation_Kd: Self is B1<V> when {meets}");
    }

    // SPEC 8.9.1: the same of two premises of one function: `Option<X> is Copy` where U is Option<X> and the specifications of K2's E meet, X string or i32.
    [Theory]
    [InlineData("string", "i32")]
    [InlineData("i32", "string")]
    public void APairOfPremisesAnswersInItsOwnView(string first, string second)
    {
        var header = $"func f<T is K2<U, X> and K2<Option<X>, {first}> and K2<Option<X>, {second}>, U is Copy, X>(t: T)";
        var source = $"contract K2<X, Y>\n    associate E\n{header}\n    T.(K2<U, X>).E is i32\n" +
            $"    T.(K2<Option<X>, {first}>).E is string\n    T.(K2<Option<X>, {second}>).E is string\n    ()\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(first, source, "InvalidAssociatedType_Kd: " + header);
    }

    // A pass lends the same scopes in the same order, the kept ones included, so a warm rebind allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void KeptPairScopesRebindWithoutAllocation()
    {
        var c = MinimalEmissionTest.Analyze(TwoPairs("T is Copy", "V is Option<W>, W is string", "V is Option<W>, W is string"));
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.NotEqual(0, PairScopes(c, "lentScopes"));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // SPEC 8.9.2 (Q-1562): no scope is kept per pair where no store took an answer under one: 64 pairs share the scopes that 8 lend.
    [Fact]
    public void PairsOfPathsShareTheirScopes()
    {
        Assert.Equal((0, Pool(8)), (PairScopes(Pairs(64), "lentScopes"), Pool(64)));

        static int Pool(int pairs) => PairScopes(Pairs(pairs), "scopePool");

        static Compilation Pairs(int pairs)
        {
            var c = MinimalEmissionTest.Analyze("contract A\n    associate E is i32\n    property item: E has get\ncontract B: A\n" +
                string.Concat(Enumerable.Range(0, pairs).Select(static x => $"struct S{x}<T>\n    Self is A when T is Copy\n    Self is B when T is Owned\n    public var item: i32\n")) + "public func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, Describe(c));
            return c;
        }
    }

    // SPEC 8.9.2, 23.1.2: `Bad`'s failed conformance decides whether two conditions can meet, so the pair's mappings rest on it; the associated
    // Types are compared where the heads meet, whatever the conditions, so their disagreement is recorded beside it at both clauses.
    [Theory]
    [InlineData("associate X", "", "        associate P.X is i32\n", "        associate P.X is string\n", "IncompatibleContractImplementation_Kd: Self is A when V is Show | IncompatibleContractImplementation_Kd: Self is B when V is Bad | MissingContractImplementation_Kd: Self is Show")]
    [InlineData("func f(self: ref/Self) -> i32", "    public func f(self: ref/Self) -> i32 => 1\n", "", "", "MissingContractImplementation_Kd: Self is Show")]
    public void AFailedConditionLeavesTheAssociatedTypesCompared(string requirement, string member, string left, string right, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            requirement,
            $"contract Show\n    func show(self: ref/Self) -> i32\ncontract P\n    {requirement}\ncontract A: P\ncontract B: P\nstruct Bad\n    Self is Show\nstruct S<V>\n    var value: V\n{member}    Self is A when V is Show\n{left}    Self is B when V is Bad\n{right}public func main() => ()\n",
            records);

    // SPEC 8.9.2, 23.1.2: the same rest across two references: `Bad`'s record alone, in either order.
    [Theory]
    [InlineData("A<T>", "Show", "T", "B<V>", "Bad", "V")]
    [InlineData("B<V>", "Bad", "V", "A<T>", "Show", "T")]
    public void AFailedConditionRestsTheMappingsOfTwoReferences(string first, string condition, string input, string second, string other, string otherInput)
        => Assert.Equal("1*MissingContractImplementation_Kd", DiagnosticCorpus.RecordProfile(
            "contract Show\n    func show(self: ref/Self) -> i32\ncontract P<U>\n    func f(self: ref/Self, u: ref/U) -> i32\ncontract A<U>: P<U>\ncontract B<U>: P<U>\nstruct Bad\n    Self is Show\nstruct S<T, V>\n    var value: T\n" +
            $"    Self is {first} when V is {condition}\n        public func f(self: ref/Self, u: ref/{input}) -> i32 => 1\n    Self is {second} when V is {other}\n        public func f(self: ref/Self, u: ref/{otherInput}) -> i32 => 2\n"));

    // SPEC 15.3.7, 15.6.1, 15.6.5 (PLAN G831): an implementation input's pair layer is a borrow layer in its binder's borrow cases, so the
    // comparison proves its well-formedness as the definition assumes it: the solve makes `p` at most `j` and `k` and `q` the required
    // `q2`, and `p outlives q` needs `k outlives q2` in the `ref` case (accepted before G831), also below a borrow layer, when every
    // case is a borrow and for a pair target that stores the Origin in a Type argument. With `j` at `y`, the required `x` proves it.
    [Theory]
    [InlineData("x: t{q2}/ref{j}/i32, y: t{k}/i32) -> t{q2}/i32", "x: t{q}/ref{p}/i32, y: t{p}/i32) -> t{q}/i32", "owner or ref", "return y@move", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("x: t{q2}/ref{j}/i32, y: t{k}/i32) -> t{q2}/i32", "x: t{q}/ref{p}/i32, y: t{p}/i32) -> t{q}/i32", "ref", "return y@move", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("x: t{q2}/ref{j}/i32, y: ref{k}/i32) -> ref{q2}/i32", "x: t{q}/ref{p}/i32, y: ref{p}/i32) -> ref{q}/i32", "ref", "return y", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("x: ref{r2}/t{q2}/ref{j}/i32, y: t{k}/i32) -> t{q2}/i32\n        k outlives r2", "x: ref/t{q}/ref{p}/i32, y: t{p}/i32) -> t{q}/i32", "owner or ref", "return y@move", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("x: t{q2}/Option<ref{j}/i32>, y: t{k}/i32) -> t{q2}/i32", "x: t{q}/Option<ref{p}/i32>, y: t{p}/i32) -> t{q}/i32", "owner or ref", "return y@move", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("x: t{q2}/ref{j}/i32, y: t{j}/i32) -> t{q2}/i32", "x: t{q}/ref{p}/i32, y: t{p}/i32) -> t{q}/i32", "owner or ref", "return y@move", "clean")]
    [InlineData("x: ref{r2}/t{q2}/ref{j}/i32, y: t{j}/i32) -> t{q2}/i32", "x: ref/t{q}/ref{p}/i32, y: t{p}/i32) -> t{q}/i32", "owner or ref", "return y@move", "clean")]
    [InlineData("x: t{q2}/Option<ref{j}/i32>, y: t{j}/i32) -> t{q2}/i32", "x: t{q}/Option<ref{p}/i32>, y: t{p}/i32) -> t{q}/i32", "owner or ref", "return y@move", "clean")]
    public void AnImplementationInputsPairLayerIsProvenWellFormedInItsBorrowCases(string required, string written, string admitted, string body, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"contract M\n    func put<t/U>(self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, r2: ref/i32, {required}\n        t is {admitted}\n" +
            $"struct H\n    Self is M\n    public func put<t/U> {{origin q, origin p}} (self: uniq/Self, j: ref/i32, k: ref/i32, q2: ref/i32, r2: ref/i32, {written}\n        t is {admitted}\n        {body}\n"));

    // SPEC 15.3.7, 15.6.1, 15.6.5 (PLAN G831): the same proof for a pair target that stores the Origin in a field, for nested pair layers
    // of two binders (the inner `s` layer's premise fails) and under a renamed implementation binder; with `j` at `y2` it holds.
    [Theory]
    [InlineData(PairTargetInAField, "k", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(PairTargetInAField, "j", "clean")]
    [InlineData(NestedPairLayersOfTwoBinders, "k", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(NestedPairLayersOfTwoBinders, "j", "clean")]
    [InlineData(RenamedImplementationBinder, "k", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(RenamedImplementationBinder, "j", "clean")]
    public void AnImplementationInputsPairLayerIsProvenWellFormedInEachForm(string source, string origin, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source.Replace("«y»", origin, StringComparison.Ordinal)));

    [Theory]
    [InlineData("i32", ConstraintProof.Proven)]
    [InlineData("string", ConstraintProof.Refuted)]
    public void ConditionsControlEvidenceWithoutRestrictingFormation(string argument, ConstraintProof expected)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    func f()\nstruct S<T>\n    Self is C when T is Copy\n    public func f() => ()\nfunc use(x: S<{argument}>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        var type = use.Parameters[0].Type.TypeOf()!;
        var contract = Container(c, "C").SymbolOf()!;
        var definition = c.Binding.GetConformanceDefinition(type, contract)!;
        Assert.True(definition.IsVerified);
        Assert.Single(definition.Paths);
        Assert.Null(c.Binding.GetConformance(type, contract));
        Assert.Equal(expected, c.Binding.ResolveConformance(type, contract, use, out var path));
        Assert.Equal(expected == ConstraintProof.Proven, path is not null);
        if (path is not null)
        {
            Assert.Equal("f", Assert.Single(path.Witnesses).Implementation.Name);
        }
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void GenericCallDischargesSubstitutedConditions(string argument, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\nstruct S<T>\n    Self is C when T is Copy\nfunc take<T is C>(x: T)\n    ()\nfunc use(x: S<{argument}>) => take(x@move)");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    // SPEC 8.8.2, 8.4 (PLAN G2956): in a Contract, the condition of `Self is K2 when T is K` at `Box<Self>` is asked of the Contract's Self,
    // never of `Box<Self>`, whose own K1 (the second row) does not prove it and whose own K2 (the fourth) is not what it needs.
    [Theory]
    [InlineData("K1", "K1", "clean")]
    [InlineData("K1", "K3", "1*UnprovenConstraint_Kd")]
    [InlineData("K3", "K3", "clean")]
    [InlineData("K2", "K2", "clean")]
    [InlineData("K2", "K1", "1*UnprovenConstraint_Kd")]
    public void AConditionAtAContractsSelfIsAskedOfThatSelf(string condition, string stated, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"contract K1\ncontract K2\ncontract K3\nstruct Need<T is K2>\nstruct Box<T>\n    Self is K1\n    Self is K2 when T is {condition}\n" +
            $"contract Src: {stated}\n    func f(self: ref/Self, n: ref/Need<Box<Self>>)\n"));

    [Fact]
    public void TheSameGenericTypeUsesTheCallersProofEnvironment()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\nstruct S<T>\n    Self is C when T is Copy\nfunc yes<T is Copy>(x: S<T>)\n    ()\nfunc unknown<T>(x: S<T>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var contract = Container(c, "C").SymbolOf()!;
        foreach (var name in new[] { "yes", "unknown", "yes", "unknown" })
        {
            var use = Function(c, name);
            Assert.Equal(name == "yes" ? ConstraintProof.Proven : ConstraintProof.Unknown, c.Binding.ResolveConformance(use.Parameters[0].Type.TypeOf()!, contract, use, out _));
        }
    }

    // SPEC 8.3.4, 8.8.2, 15.3.5 (PLAN G801): a requirement is compared in its conformance scope, whose Semantics premises (D and P) give
    // the admitted set: a `when` that leaves only covariant Semantics makes the pair layer covariant in its target, so the written input
    // accepts the required one (rejected before G801); an invariant Semantics left admitted keeps the target invariant, and covariance
    // never reverses the fit.
    [Theory]
    [InlineData("ref or uniq", " when s is ref", "static", "a", "clean")]
    [InlineData("ref", "", "static", "a", "clean")]
    [InlineData("ref or uniq", "", "static", "a", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref or uniq", " when s is uniq", "static", "a", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref or uniq", " when s is ref", "a", "static", "1*IncompatibleContractImplementation_Kd")]
    public void ARequirementIsComparedUnderItsConformanceScopesAdmittedSet(string admitted, string condition, string required, string written, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            $"struct H<s/T> {{origin a}}\n    s is {admitted}\n    Self is M<s{{a}}/ref{{{required}}}/i32>{condition}\n" +
            $"    var store: s{{a}}/ref{{{written}}}/i32\n" +
            $"    public func put(self: uniq/Self, value: s{{a}}/ref{{{written}}}/i32) -> () => self.store = value@move\n"));

    // SPEC 8.3.4, 8.8.2, 15.3.5 (PLAN G801): a conformance's `when` narrows only the binder it names: `when u is ref` makes the layer
    // over `u` covariant in its target (rejected before G801); `when s is ref` leaves `u` admitting `uniq`, so its target stays invariant.
    [Theory]
    [InlineData("u", "clean")]
    [InlineData("s", "1*IncompatibleContractImplementation_Kd")]
    public void AConformanceConditionNarrowsOnlyTheBinderItNames(string named, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            "struct H<s/T, u/V> {origin a}\n    s is ref or uniq\n    u is ref or uniq\n" +
            $"    Self is M<u{{a}}/ref{{static}}/i32> when {named} is ref\n" +
            "    var store: u{a}/ref{a}/i32\n" +
            "    public func put(self: uniq/Self, value: u{a}/ref{a}/i32) -> () => self.store = value@move\n"));

    // SPEC 8.3.4, 8.8.2, 15.3.5 (PLAN G801): a property setter's requirement is compared in the same conformance scope: under
    // `when s is ref` the written setter accepts the required input (rejected before G801); without the `when` it stays invariant.
    [Theory]
    [InlineData(" when s is ref", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void ARequirementsSetterIsComparedUnderItsConformanceScopesAdmittedSet(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            $"struct H<s/T> {{origin a}}\n    s is ref or uniq\n    Self is L<s{{a}}/ref{{a}}/i32, s{{a}}/ref{{static}}/i32>{condition}\n" +
            "    var store: s{a}/ref{a}/i32\n    public computed item: ref/s{a}/ref{a}/i32\n" +
            "        get() => self.store@ref\n" +
            "        set(value: s{a}/ref{a}/i32) => self.store = value@move\n"));

    // SPEC 8.3.4, 8.8.2, 15.3.5 (PLAN G801): a requirement's own pair binder, and the implementation's own, are not in scope of the
    // conformance scope's chain; each is read at its own signature's clauses, as before G801 (these rows keep that answer). `ref` on
    // both makes the target covariant; an invariant Semantics on both, or no clause on the requirement, keeps it invariant. A signature
    // is formed under its own clauses (the owner's O-302 (a)): an implementation without the requirement's clause fails at its own
    // input Type, before the comparison.
    [Theory]
    [InlineData("        t is ref\n", "        t is ref\n", "static", "clean")]
    [InlineData("        t is ref\n", "        t is ref\n", "r", "clean")]
    [InlineData("        t is ref or uniq\n", "        t is ref or uniq\n", "static", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("", "        t is ref\n", "static", "1*IncompatibleContractImplementation_Kd 1*UnprovenConstraint_Kd")]
    [InlineData("        t is ref\n", "", "static", "1*UnprovenConstraint_Kd")] // in the comparison the binder is the requirement's, `ref`, so the target is covariant there too (8.6.3)
    public void ARequirementsOwnBinderIsReadAtItsSignaturesClauses(string requirementClause, string implementationClause, string required, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"contract M\n    func put<t/U>(self: uniq/Self, r: ref/i32, value: t{{r}}/ref{{{required}}}/i32) -> i32\n{requirementClause}" +
            "struct H\n    Self is M\n    public func put<t/U>(self: uniq/Self, r: ref/i32, value: t{r}/ref{r}/i32) -> i32\n" +
            $"{implementationClause}        return 0\n"));

    // SPEC 8.1.2, 8.8.2 (PLAN G801): a pair layer's outer-Origin slot is active only in the borrow cases the conformance scope admits:
    // under `when s is owner` the slots' difference is no relation (rejected before G801), inside an `Option` argument too.
    [Theory]
    [InlineData(" when s is owner", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(" when s is owner", "clean", "Option<", ">")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd", "Option<", ">")]
    public void ARequirementsPairSlotIsActiveOnlyInItsConformanceScopesBorrowCases(string condition, string records, string open = "", string close = "")
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            $"struct H<s/T> {{origin a, origin b}}\n    s is owner or ref\n    Self is M<{open}s{{b}}/i32{close}>{condition}\n" +
            $"    var store: {open}s{{a}}/i32{close}\n    var other: s{{b}}/i32\n" +
            $"    public func put(self: uniq/Self, value: {open}s{{a}}/i32{close}) -> () => self.store = value@move\n"));

    // SPEC 8.1.2, 8.8.2, 15.6.1, 15.3.7 (PLAN G801): an implementation input's well-formedness needs a pair layer's slot only in the
    // borrow cases the conformance scope admits: under `when s is owner` the input stores no `a`, as the layer itself or as a borrow's
    // target, so it needs no premise (rejected before G801's merge fix); without the `when` the ref case needs `p outlives a` (or
    // `a outlives p`), which no premise of the requirement gives where `a` stores the layer; where p is the implementation's own layer
    // (the second pair), the comparison's solve shortens p by the input's well-formedness (the owner's O-802 (A); RR-1 c2 commit 3).
    [Theory]
    [InlineData(" when s is owner", "s{a}/ref{static}/i32", "s{a}/ref{p}/i32", "clean")]
    [InlineData("", "s{a}/ref{static}/i32", "s{a}/ref{p}/i32", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(" when s is owner", "ref{static}/s{static}/ref{static}/i32", "ref{p}/s{a}/ref{static}/i32", "clean")]
    [InlineData("", "ref{static}/s{static}/ref{static}/i32", "ref{p}/s{a}/ref{static}/i32", "clean")]
    public void AnImplementationInputsPairSlotNeedsAPremiseOnlyInTheConformanceScopesBorrowCases(string condition, string required, string written, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, p: ref/i32, value: P) -> i32\n" +
            $"struct H<s/T> {{origin a}}\n    s is owner or ref\n    Self is M<{required}>{condition}\n" +
            "    var store: s{a}/ref{static}/i32\n" +
            $"    public func put(self: uniq/Self, p: ref/i32, value: {written}) -> i32\n        return 0\n"));

    // SPEC 8.1.2, 8.8.2, 15.6.1, 15.3.7 (PLAN G801): a required input's pair slot is a premise of the comparison in the borrow cases the
    // conformance scope admits: under `when s is ref` the required `w` gives `a outlives p` in every case, which the written `value`
    // needs (rejected before G801's merge fix); without the `when` the owner case has no such premise, and the comparison's solve shortens
    // the written `value`'s per-call layer by its own well-formedness instead (the owner's O-802 (A); RR-1 c2 commit 3).
    [Theory]
    [InlineData(" when s is ref", "clean")]
    [InlineData("", "clean")]
    public void ARequiredInputsPairSlotIsAPremiseInTheConformanceScopesBorrowCases(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, p: ref/i32, w: ref{p}/P, value: ref{p}/ref{static}/i32) -> i32\n" +
            $"struct H<s/T> {{origin a}}\n    s is owner or ref\n    Self is M<s{{a}}/ref{{static}}/i32>{condition}\n" +
            "    var store: s{a}/ref{static}/i32\n" +
            "    public func put(self: uniq/Self, p: ref/i32, w: ref{p}/s{a}/ref{static}/i32, " +
            "value: ref{p}/ref{a}/i32) -> i32\n        return 0\n"));

    // SPEC 8.1.2, 8.8.2, 15.6.1, 15.3.7 (PLAN G269 (C)): the solve's bounds for an implementation's result need a pair layer's slot only in
    // the borrow cases the conformance scope admits, as its proof does: under `when s is owner` the result stores no `a`, so x stays the
    // requirement's (rejected before: the bound `a outlives x` was read in no conformance scope, in every case); under `when s is ref` the
    // required result's own well-formedness gives `a outlives x`.
    [Theory]
    [InlineData(" when s is owner")] // scope-own-v
    [InlineData(" when s is ref")] // scope-ref2-v
    public void AnImplementationResultsPairSlotBoundsTheSolveOnlyInTheConformanceScopesBorrowCases(string condition)
        => Assert.Equal("clean", DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func get(self: ref/Self, x: ref/i32) -> Option<ref{x}/P>\n" +
            $"struct H<s/T> {{origin a}}\n    s is owner or ref\n    Self is M<s{{a}}/i32>{condition}\n    var store: s{{a}}/i32\n" +
            "    public func get(self: ref/Self, x: ref/i32) -> Option<ref{x}/s{a}/i32> => .None\n"));

    // SPEC 7.5, 8.3.4, 15.3.5 (PLAN G801): a fit in a conditional member's body reads the admitted set at its use, the member's clauses
    // and an enclosing `when` included: under `s is ref` the longer target fits the stored one, directly or through a local (rejected
    // before G801); without the clause, or under `s is uniq`, the target stays invariant; covariance never reverses the fit (the shorter
    // target into a stored longer one under `s is ref`). The clause's forms narrow alike (`not uniq`, a second clause intersecting
    // the Type's), and every position of the body reads it: a Closure, a return, a call argument, a generic caller that proves the
    // clause (one that does not fails only that proof), and a local named function, whose body reads its enclosing member's clauses
    // as it reads the enclosing `T is Copy` (SPEC 7.5, 8.2.1, 8.15.2; the Middle's C3, F's reading).
    [Theory]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref\n        self.store = value@move\n", "clean")]
    [InlineData("    Self is K when s is ref\n        public func touch(self: ref/Self) -> i32\n            return 0\n        public func put(self: uniq/Self, value: V) -> ()\n            self.store = value@move\n", "clean")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref\n        let held: s{a}/ref{a}/i32 = value@move\n        self.store = held@move\n", "clean")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        self.store = value@move\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is uniq\n        self.store = value@move\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        let held: s{a}/ref{a}/i32 = value@move\n        self.store = held@move\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    var other: V\n    public func put(self: uniq/Self, value: s{a}/ref{a}/i32) -> ()\n        s is ref\n        self.other = value@move\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is not uniq\n        self.store = value@move\n", "clean")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is not ref\n        self.store = value@move\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref or owner\n        self.store = value@move\n", "clean")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref or uniq\n        self.store = value@move\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref\n        let f = func (v: V) -> s{a}/ref{a}/i32 => v@move\n        self.store = f(value@move)\n", "clean")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        let f = func (v: V) -> s{a}/ref{a}/i32 => v@move\n        self.store = f(value@move)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func conv(self: ref/Self, value: V) -> s{a}/ref{a}/i32\n        s is ref\n        return value@move\n", "clean")]
    [InlineData("    public func conv(self: ref/Self, value: V) -> s{a}/ref{a}/i32\n        return value@move\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func take(self: uniq/Self, v: s{a}/ref{a}/i32) -> () => self.store = v@move\n    public func put(self: uniq/Self, value: V) -> ()\n        s is ref\n        self.take(value@move)\n", "clean")]
    [InlineData("    public func take(self: uniq/Self, v: s{a}/ref{a}/i32) -> () => self.store = v@move\n    public func put(self: uniq/Self, value: V) -> ()\n        self.take(value@move)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref\n        func conv(v: V) -> s{a}/ref{a}/i32 => v@move\n        self.store = conv(value@move)\n", "clean")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        func conv(v: V) -> s{a}/ref{a}/i32 => v@move\n        self.store = conv(value@move)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref\n        self.store = value@move\nfunc g<s/T> {origin b} (h: uniq/H<s/T>{b}, v: s{b}/ref{static}/i32) -> ()\n    s is ref\n    h.put(v@move)\n", "clean")]
    [InlineData("    public func put(self: uniq/Self, value: V) -> ()\n        s is ref\n        self.store = value@move\nfunc g<s/T> {origin b} (h: uniq/H<s/T>{b}, v: s{b}/ref{static}/i32) -> ()\n    s is ref or uniq\n    h.put(v@move)\n", "1*UnprovenConstraint_Kd")]
    public void AFitInAConditionalMembersBodyReadsTheAdmittedSetAtItsUse(string member, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract K\n    func touch(self: ref/Self) -> i32\n" +
            "struct H<s/T> {origin a}\n    s is ref or uniq\n    var store: s{a}/ref{a}/i32\n" +
            member.Replace("V", "s{a}/ref{static}/i32")));

    // SPEC 11.9.1, 11.9.2, 8.8.2, 15.3.5 (PLAN G801, the Middle's C2): a stored Field's `set` bridge is the requirement's comparison
    // too: the required input fits the Field's Type in the conformance scope, whose Semantics premises give the admitted set. A `when`
    // (or the struct's own clause) that leaves only `ref` makes the pair layer covariant; `uniq` left admitted keeps its target
    // invariant (accepted before this row's fix: the bridge compared without the scope); covariance never reverses the fit. A `when`
    // naming `owner` leaves the plain borrows (SPEC 8.1.2; the Middle's s-owner-v); without it `uniq` is admitted (s-owner-nowhen-i,
    // accepted before).
    [Theory]
    [InlineData("ref or uniq", " when s is ref", "static", "a", "clean")]
    [InlineData("ref or uniq", "", "static", "a", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref or uniq", " when s is uniq", "static", "a", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref or uniq", " when s is ref", "a", "static", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref", "", "static", "a", "clean")]
    [InlineData("ref", "", "a", "static", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref or uniq", "", "a", "a", "clean")]
    [InlineData("ref or uniq or owner", " when s is owner", "static", "a", "clean")]
    [InlineData("ref or uniq or owner", "", "static", "a", "1*IncompatibleContractImplementation_Kd")]
    public void AStoredFieldsSetBridgeIsComparedUnderItsConformanceScopesAdmittedSet(string admitted, string condition, string input, string field, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            $"struct H<s/T> {{origin a}}\n    s is {admitted}\n" +
            $"    Self is L<s{{a}}/ref{{{field}}}/i32, s{{a}}/ref{{{input}}}/i32>{condition}\n" +
            $"    public var item: s{{a}}/ref{{{field}}}/i32\n"));

    // SPEC 11.9.1, 11.9.2, 8.8.2, 15.2 (PLAN G801, the Middle's C2): the `set` bridge's fit is proven from the conformance scope's
    // premises: the Type's own `b outlives a` lets the required input `{b}` fit the Field `{a}` (rejected before:
    // the bridge compared without premises); without it, or with the reverse relation, the fit is unproven.
    [Theory]
    [InlineData("    b outlives a\n", "b", "clean")]
    [InlineData("", "b", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("    a outlives b\n", "b", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("", "static", "clean")]
    [InlineData("", "a", "clean")]
    public void AStoredFieldsSetBridgeIsProvenFromItsConformanceScopesPremises(string premise, string input, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            $"struct H {{origin a, origin b}}\n{premise}    Self is L<ref{{a}}/i32, ref{{{input}}}/i32>\n" +
            "    public var item: ref{a}/i32\n    var other: ref{b}/i32\n"));

    // SPEC 11.9.1, 11.9.2, 8.8.2, 15.3.5 (PLAN G801, the Middle's C2): the Copy bridge compares the Field's Type with the required
    // result in the same conformance scope: its premises prove the fit (rejected before), and its admitted set decides the pair
    // layer's variance and Copy; the reverse fit, and a layer whose binder still admits `uniq`, stay rejected.
    [Theory]
    [InlineData("struct H {origin a, origin b}\n    b outlives a\n", "", "ref{a}/i32", "ref{b}/i32", "clean")]
    [InlineData("struct H {origin a, origin b}\n", "", "ref{a}/i32", "ref{b}/i32", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("struct H {origin a, origin b}\n    a outlives b\n", "", "ref{a}/i32", "ref{b}/i32", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("struct H<s/T> {origin a}\n    s is ref\n", "", "s{a}/ref{a}/i32", "s{a}/ref{static}/i32", "clean")]
    [InlineData("struct H<s/T> {origin a}\n    s is ref or uniq\n", " when s is ref", "s{a}/ref{a}/i32", "s{a}/ref{static}/i32", "clean")]
    [InlineData("struct H<s/T> {origin a}\n    s is ref\n", "", "s{a}/ref{static}/i32", "s{a}/ref{a}/i32", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("struct H<s/T> {origin a}\n    s is ref or uniq\n", "", "s{a}/ref{a}/i32", "s{a}/ref{static}/i32", "1*IncompatibleContractImplementation_Kd")]
    public void AStoredFieldsCopyBridgeIsComparedInItsConformanceScope(string header, string condition, string result, string field, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract R<G>\n    property item: G has get\n" +
            $"{header}    Self is R<{result}>{condition}\n    public var item: {field}\n    var other: ref{{a}}/i32\n"));

    // SPEC 11.9.2, 8.3.4, 8.8.2, 15.3.5 (PLAN G801; the Front review's R8, R9): the `set` bridge reads each binder's admitted set at the
    // conformance scope: a `when` on another binder leaves the Field's own binder admitting `uniq` (accepted before C2).
    [Theory]
    [InlineData("u", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("s", "clean")]
    public void AStoredFieldsBridgeConditionNarrowsOnlyTheBinderItNames(string named, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            "struct H<s/T, u/U> {origin a}\n    s is ref or uniq\n    u is ref or uniq\n" +
            $"    Self is L<s{{a}}/ref{{a}}/i32, s{{a}}/ref{{static}}/i32> when {named} is ref\n" +
            "    public var item: s{a}/ref{a}/i32\n    var w: u{a}/ref{a}/i32\n"));

    // SPEC 11.9.2, 8.3.4, 8.8.2, 15.3.5 (PLAN G801; the Middle's s-nest-both, s-nest-s, s-nest-u, the Front review's R10-R12): under
    // nested pair binders the `set` bridge's innermost target is covariant only when the `when` narrows both (one `when` alone was
    // accepted before C2).
    [Theory]
    [InlineData(" when s is ref, u is ref", "clean")]
    [InlineData(" when s is ref", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(" when u is ref", "1*IncompatibleContractImplementation_Kd")]
    public void AStoredFieldsSetBridgeReadsEachNestedBindersAdmittedSet(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            "struct H<s/T, u/V> {origin a}\n    s is ref or uniq\n    u is ref or uniq\n" +
            "    Self is L<s{a}/u{a}/ref{a}/i32, s{a}/u{a}/ref{static}/i32>" + condition +
            "\n    public var item: s{a}/u{a}/ref{a}/i32\n"));

    // SPEC 11.9.2, 8.3.4, 8.8.2, 15.3.5 (PLAN G801; the Middle's k-nest-both, k-nest-s, k-nest-u): the Copy bridge under nested pair
    // binders alike (`when s is ref` alone was accepted before C2; under `when u is ref` the fit fails before the Copy proof, so
    // the conformance's record is the fit's, where it was `UnprovenConstraint_Kd`).
    [Theory]
    [InlineData(" when s is ref, u is ref", "clean")]
    [InlineData(" when s is ref", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(" when u is ref", "1*IncompatibleContractImplementation_Kd")]
    public void AStoredFieldsCopyBridgeReadsEachNestedBindersAdmittedSet(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract R<G>\n    property item: G has get\n" +
            "struct H<s/T, u/V> {origin a}\n    s is ref or uniq\n    u is ref or uniq\n" +
            $"    Self is R<s{{a}}/u{{a}}/ref{{a}}/i32>{condition}\n" +
            "    public var item: s{a}/u{a}/ref{static}/i32\n"));

    // SPEC 11.9.2, 3.8, 8.8.2, 15.3.5 (PLAN G801; the Middle's s-fn-v, s-fn-i): a Function Type through the `set` bridge reverses the
    // fit under the same admitted set: the required `(A) -> ()` fits the Field's `(S) -> ()` only while the layer is covariant
    // (accepted without the `when` before C2).
    [Theory]
    [InlineData(" when s is ref", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void AStoredFieldsSetBridgeReversesAFunctionTypesInput(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            "struct H<s/T> {origin a}\n    s is ref or uniq\n" +
            $"    Self is L<(s{{a}}/ref{{static}}/i32) -> (), (s{{a}}/ref{{a}}/i32) -> ()>{condition}\n" +
            "    public var item: (s{a}/ref{static}/i32) -> ()\n"));

    // SPEC 11.9.2, 8.1.2, 8.8.2, 15.3.5 (PLAN G801; the Middle's k-owner-v, k-uniq-i): the Copy bridge reads the case its `when`
    // names: `owner` leaves the plain `ref/i32`, Copy and covariant; `uniq` is invariant and not Copy.
    [Theory]
    [InlineData("ref or uniq or owner", " when s is owner", "clean")]
    [InlineData("ref or uniq", " when s is uniq", "1*IncompatibleContractImplementation_Kd")]
    public void AStoredFieldsCopyBridgeReadsItsConditionsCase(string admitted, string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract R<G>\n    property item: G has get\n" +
            $"struct H<s/T> {{origin a}}\n    s is {admitted}\n    Self is R<s{{a}}/ref{{a}}/i32>{condition}\n" +
            "    public var item: s{a}/ref{static}/i32\n"));

    // SPEC 11.9.2, 8.8.2, 15.2 (PLAN G801; the Middle's MR5: k-eq-when, k-eq-nowhen): where the conformance scope's equality of a and b
    // proves the fit in any variance (rejected before C2: the bridge compared without premises), the Copy proof decides: `when s is
    // ref` proves it; without the `when` Copy is unproven, so the conformance's one record is `UnprovenConstraint_Kd` at the same
    // location (the move opposite to the invariant rows', whose fit now fails first).
    [Theory]
    [InlineData(" when s is ref", "clean")]
    [InlineData("", "1*UnprovenConstraint_Kd")]
    public void ACopyBridgeWhoseFitHoldsIsDecidedByItsCopyProof(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract R<G>\n    property item: G has get\n" +
            "struct H<s/T> {origin a, origin b}\n    s is ref or uniq\n    a outlives b\n    b outlives a\n" +
            $"    Self is R<s{{a}}/ref{{a}}/i32>{condition}\n" +
            "    public var item: s{a}/ref{b}/i32\n    var other: ref{b}/i32\n"));

    // SPEC 11.6, 11.9.2, 15.3.7, 15.6.1 (PLAN G801; the Middle's MR4: k-self-v, k-selfset-i): a required getter's result elided to
    // the receiver needs the Field's `a` to outlive the receiver's Origin, which the receiver's own well-formedness gives; the bridge's
    // comparison assumes it as every requirement comparison does (rejected before C2). A `set` input's independent per-call Origin has
    // no such premise into the Field.
    [Theory]
    [InlineData("get", "clean")]
    [InlineData("get, set", "1*IncompatibleContractImplementation_Kd")]
    public void AStoredFieldsBridgeAssumesTheRequiredReceiversWellFormedness(string accessors, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"contract V\n    property item: ref/i32 has {accessors}\n" +
            "struct H {origin a}\n    Self is V\n    public var item: ref{a}/i32\n"));

    // SPEC 3.3.2, 8.6.1, 15.6.1, 15.3.7 (PLAN G801, G2242; the Front review's R19, R20; the owner's O-833 (A)): what a conformance argument
    // needs and D's premises do not prove is the conformance's condition, not D's: D records nothing, the comparison, which assumes the
    // required signature's well-formedness, adds no conformance record, and the conformance's use owes the relation once. The stored Field's
    // bridge (which added `IncompatibleContractImplementation_Kd` before C2) reports as its computed twin.
    [Theory]
    [InlineData("    public var item: ref{a}/ref{a}/i32\n    var other: ref{b}/i32\n")]
    [InlineData("    var store: ref{a}/ref{a}/i32\n    var other: ref{b}/i32\n    public computed item: ref/ref{a}/ref{a}/i32\n        get() => self.store@ref\n        set(value: ref{a}/ref{a}/i32) => self.store = value\n")]
    public void AStoredFieldsBridgeAssumesTheRequiredInputsWellFormednessAsAComputedSetterDoes(string members)
    {
        var source = "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            "struct H {origin a, origin b}\n    Self is L<ref{a}/ref{a}/i32, ref{a}/ref{b}/i32>\n" + members +
            "func take<T is L<ref{x}/ref{x}/i32, ref{x}/ref{y}/i32>>(t: ref/T, x: ref/i32, y: ref/i32) -> ()\n    return ()\n";
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source));
        foreach (var (given, records) in new[] { (string.Empty, "1*UnprovenOriginRelation_Kd"), ("    y outlives x\n", "clean") })
        {
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(
                source + "func use(h: ref/H{a: x, b: y}, x: ref/i32, y: ref/i32) -> ()\n" + given + "    take(h, x, y)\n"));
        }
    }

    // SPEC 6.2.2, 11.9.2, 8.8.2, 15.3.2 (PLAN G801; the Middle's MR7: inh-v, inh-base-i; O-819 (B)): an inherited conformance's bridge is
    // compared under the derived Type's premises: `y outlives x` proves the base's fit through the path, and without it the base's
    // clause is D's published condition, which D assumes. Either way D records nothing and its use owes the relation once.
    [Theory]
    [InlineData("    y outlives x\n")]
    [InlineData("")]
    public void AnInheritedConformancesBridgeIsComparedUnderTheDerivedTypesPremises(string premise)
    {
        var source = "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            "open struct Base {origin a, origin b}\n    b outlives a\n    Self is L<ref{a}/i32, ref{b}/i32>\n" +
            "    public var item: ref{a}/i32\n    public var other: ref{b}/i32\n" +
            "struct D {origin x, origin y} : Base{a: x, b: y}\n" + premise;
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source));
        Assert.Equal("1*UnprovenOriginRelation_Kd", DiagnosticCorpus.RecordProfile(
            source + "func use(x: ref/i32, y: ref/i32)\n    let d: Option<D{x: x, y: y}> = .None\n"));
    }

    // SPEC 8.8.2, 11.9.2 (PLAN G801; the Middle's MR7: g-copy-v, g-copy-i): a generic caller of a Copy-bridge conformance proves its
    // `when` at the call; a caller whose binder still admits `uniq` fails only that proof.
    [Theory]
    [InlineData("ref", "clean")]
    [InlineData("ref or uniq", "1*UnprovenConstraint_Kd")]
    public void AGenericCallerOfACopyBridgeConformanceProvesItsCondition(string clause, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract R<G>\n    property item: G has get\n" +
            "struct H<s/T> {origin a}\n    s is ref or uniq\n    Self is R<s{a}/ref{a}/i32> when s is ref\n" +
            "    public var item: s{a}/ref{static}/i32\n" +
            "func read<X is R<G>, G>(x: ref/X) -> G\n    return x.item\n" +
            $"func g<s/T>(h: ref/H<s/T>) -> s{{h.a}}/ref{{h.a}}/i32\n    s is {clause}\n" +
            "    return read<H<s/T>{h.a}, s{h.a}/ref{h.a}/i32>(h)\n"));

    // SPEC 8.8.2, 11.9.2 (PLAN G801; the Middle's MR7: g-set-v, g-set-i): the same through a `set`-bridge conformance.
    [Theory]
    [InlineData("ref", "clean")]
    [InlineData("ref or uniq", "1*UnprovenConstraint_Kd")]
    public void AGenericCallerOfASetBridgeConformanceProvesItsCondition(string clause, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract L<G, P>\n    property item: ref/G\n        get()\n        set(value: P)\n" +
            "struct H<s/T> {origin a}\n    s is ref or uniq\n" +
            "    Self is L<s{a}/ref{a}/i32, s{a}/ref{static}/i32> when s is ref\n" +
            "    public var item: s{a}/ref{a}/i32\n" +
            "func put<X is L<G, P>, G, P>(x: uniq/X, v: P) -> ()\n    x.item = v@move\n" +
            $"func g<s/T> {{origin b}} (h: uniq/H<s/T>{{b}}, v: s{{b}}/ref{{static}}/i32) -> ()\n    s is {clause}\n" +
            "    put<H<s/T>{b}, s{b}/ref{b}/i32, s{b}/ref{static}/i32>(h, v@move)\n"));

    // SPEC 8.8.2, 15.3.7, 15.3.5 (PLAN G801): a requirement's result is compared in the same conformance scope, in the result's
    // direction (the written result fits the required one): covariant under `when s is ref`, invariant without it, never reversed.
    [Theory]
    [InlineData(" when s is ref", "a", "static", "clean")]
    [InlineData("", "a", "static", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(" when s is ref", "static", "a", "1*IncompatibleContractImplementation_Kd")]
    public void ARequirementsResultIsComparedUnderItsConformanceScopesAdmittedSet(string condition, string required, string written, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func get(self: ref/Self) -> P\n" +
            $"struct H<s/T> {{origin a}}\n    s is ref or uniq\n    Self is M<s{{a}}/ref{{{required}}}/i32>{condition}\n" +
            "    var store: s{a}/ref{a}/i32\n" +
            $"    public func get(self: ref/Self) -> s{{a}}/ref{{{written}}}/i32 => $abort(\"x\")\n"));

    // SPEC 8.8.2, 15.3.5, 15.3.7 (PLAN G801): a Function Type input reverses the fit under the same admitted set: the written
    // `f` takes the longer target, which the required `f`'s input fits only while the layer is covariant.
    [Theory]
    [InlineData(" when s is ref", "a", "static", "clean")]
    [InlineData("", "a", "static", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(" when s is ref", "static", "a", "1*IncompatibleContractImplementation_Kd")]
    public void ARequirementsFunctionTypeInputIsComparedUnderItsConformanceScopesAdmittedSet(string condition, string required, string written, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func apply(self: uniq/Self, f: (P) -> ()) -> ()\n" +
            $"struct H<s/T> {{origin a}}\n    s is ref or uniq\n    Self is M<s{{a}}/ref{{{required}}}/i32>{condition}\n" +
            "    var store: s{a}/ref{a}/i32\n" +
            $"    public func apply(self: uniq/Self, f: (s{{a}}/ref{{{written}}}/i32) -> ()) -> () => ()\n"));

    // SPEC 8.3.4, 8.8.2, 15.3.5 (PLAN G801): each of two nested pair layers reads its own binder's admitted set: the innermost target
    // is covariant only when the `when` narrows both binders.
    [Theory]
    [InlineData(" when s is ref, u is ref", "clean")]
    [InlineData(" when s is ref", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(" when u is ref", "1*IncompatibleContractImplementation_Kd")]
    public void NestedPairLayersEachReadTheirBindersAdmittedSetInTheConformanceScope(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            "struct H<s/T, u/V> {origin a}\n    s is ref or uniq\n    u is ref or uniq\n" +
            $"    Self is M<s{{a}}/u{{a}}/ref{{static}}/i32>{condition}\n" +
            "    var store: s{a}/u{a}/ref{a}/i32\n" +
            "    public func put(self: uniq/Self, value: s{a}/u{a}/ref{a}/i32) -> () => self.store = value@move\n"));

    // SPEC 8.8.2, 8.8.3, 15.3.5 (PLAN G801): a parent Contract's requirement, reached through the child's conformance, is compared in
    // that conformance's scope.
    [Theory]
    [InlineData(" when s is ref", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void AParentsRequirementIsComparedUnderTheChildConformancesScope(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\ncontract N<P>: M<P>\n    func touch(self: ref/Self) -> i32\n" +
            $"struct H<s/T> {{origin a}}\n    s is ref or uniq\n    Self is N<s{{a}}/ref{{static}}/i32>{condition}\n" +
            "    var store: s{a}/ref{a}/i32\n" +
            "    public func put(self: uniq/Self, value: s{a}/ref{a}/i32) -> () => self.store = value@move\n" +
            "    public func touch(self: ref/Self) -> i32 => 0\n"));

    // SPEC 8.6.3, 8.8.2, 15.3.5 (PLAN G801): one implementation compared for two conformances reads each conformance's own scope, in
    // either declaration order: only the conformance without the `when` fails.
    [Theory]
    [InlineData("M", " when s is ref", "N", "", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("N", "", "M", " when s is ref", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("M", " when s is ref", "N", " when s is ref", "clean")]
    public void OneImplementationIsComparedInEachConformancesOwnScope(string first, string firstCondition, string second, string secondCondition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\ncontract N<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            "struct H<s/T> {origin a}\n    s is ref or uniq\n" +
            $"    Self is {first}<s{{a}}/ref{{static}}/i32>{firstCondition}\n" +
            $"    Self is {second}<s{{a}}/ref{{static}}/i32>{secondCondition}\n" +
            "    var store: s{a}/ref{a}/i32\n" +
            "    public func put(self: uniq/Self, value: s{a}/ref{a}/i32) -> () => self.store = value@move\n"));

    // SPEC 8.8.1, 8.8.2, 7.5, 15.3.5 (PLAN G801): a conditional block's member has the block's condition as a premise of its
    // comparison and of its body; the same body outside the block keeps its own signature (D only), so its fit stays invariant.
    [Theory]
    [InlineData("        ", "a", "clean")]
    [InlineData("        ", "static", "clean")]
    [InlineData("    ", "static", "1*UnprovenOriginRelation_Kd")]
    public void AConditionalBlocksMemberReadsTheBlocksConditionAndAnOutsideMemberDoesNot(string indent, string written, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            "struct H<s/T> {origin a}\n    s is ref or uniq\n    var store: s{a}/ref{a}/i32\n" +
            "    Self is M<s{a}/ref{static}/i32> when s is ref\n" +
            $"{indent}public func put(self: uniq/Self, value: s{{a}}/ref{{{written}}}/i32) -> () => self.store = value@move\n"));

    // SPEC 8.6.3, 8.8.2, 7.5 (PLAN G801): an implementation's own clause `s is ref` is proven by the conformance's `when`; without the
    // `when` the conformance scope leaves `uniq` admitted and the comparison fails.
    [Theory]
    [InlineData(" when s is ref", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void AnImplementationsOwnClauseIsProvenByTheConformancesCondition(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            $"struct H<s/T> {{origin a}}\n    s is ref or uniq\n    Self is M<s{{a}}/ref{{static}}/i32>{condition}\n" +
            "    var store: s{a}/ref{a}/i32\n" +
            "    public func put(self: uniq/Self, value: s{a}/ref{a}/i32) -> ()\n        s is ref\n        self.store = value@move\n"));

    // SPEC 8.3.4, 8.8.2, 15.3.5 (PLAN G801): a requirement's own binder `t` over the conforming Type's `s` layer: `t` is read at its
    // signature's clauses and `s` at the conformance scope, so the fit needs both covariant.
    [Theory]
    [InlineData("ref", " when s is ref", "clean")]
    [InlineData("ref", "", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref or uniq", " when s is ref", "1*IncompatibleContractImplementation_Kd")]
    public void ARequirementsOwnBinderOverTheConformingTypesLayerReadsEachBinderAtItsPoint(string admitted, string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"contract M<P>\n    func put<t/U>(self: uniq/Self, r: ref/i32, value: t{{r}}/P) -> i32\n        t is {admitted}\n" +
            $"struct H<s/T> {{origin a}}\n    s is ref or uniq\n    Self is M<s{{a}}/ref{{static}}/i32>{condition}\n" +
            "    var store: s{a}/ref{a}/i32\n" +
            "    public func put<t/U>(self: uniq/Self, r: ref/i32, value: t{r}/s{a}/ref{a}/i32) -> i32\n" +
            $"        t is {admitted}\n        return 0\n"));

    // SPEC 23.1.2, 15.3.5 (PLAN G801): an invalid member keeps its record beside its Type's conformance, valid or invalid.
    [Theory]
    [InlineData(" when s is ref", "1*UnprovenOriginRelation_Kd")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd 1*UnprovenOriginRelation_Kd")]
    public void AnInvalidMemberKeepsItsRecordBesideItsTypesConformance(string condition, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract M<P>\n    func put(self: uniq/Self, value: P) -> ()\n" +
            $"struct H<s/T> {{origin a}}\n    s is ref or uniq\n    Self is M<s{{a}}/ref{{static}}/i32>{condition}\n" +
            "    var store: s{a}/ref{a}/i32\n" +
            "    public func put(self: uniq/Self, value: s{a}/ref{a}/i32) -> () => self.store = value@move\n" +
            "    public func put2(self: uniq/Self, value: s{a}/ref{static}/i32) -> ()\n        self.store = value@move\n"));

    // SPEC 15.6.1, 15.6.5, 15.3.7 (PLAN G809): a bound of the comparison's solve that a pair layer's slot requires exists only in its
    // binder's borrow cases, so a premise of those cases proves it: the requirement's `x` gives `p outlives q` in the `ref` (or `uniq`)
    // case, where the result's or `y`'s slot needs it (rejected before G809). Without `x`, or when every case requires the relation (no
    // pair layer at `y`), it stays unproven. A slot difference the implementation's per-call Origin solves needs no premise (the first
    // row, PLAN G801's: accepted before and after both units).
    [Theory]
    [InlineData("y: t{p}/i32) -> i32", "y: t{q}/i32) -> i32", "return 0", "clean")]
    [InlineData(BorrowCasePremise + "y: t{p}/i32) -> t{q}/i32", BorrowCasePremise + "y: t{p}/i32) -> t{p}/i32", "return y@move", "clean")]
    [InlineData(PinnedQ + BorrowCasePremise + "y: t{p}/i32) -> i32", PinnedQ + BorrowCasePremise + "y: t{q}/i32) -> i32", "return 0", "clean")]
    [InlineData(PinnedQ + BorrowCasePremise + "y: t{p}/i32) -> i32", PinnedQ + BorrowCasePremise + "y: t{q}/i32) -> i32", "return 0", "clean", "uniq")]
    [InlineData("y: t{p}/i32) -> t{q}/i32", "y: t{p}/i32) -> t{p}/i32", "return y@move", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(PinnedQ + "y: t{p}/i32) -> i32", PinnedQ + "y: t{q}/i32) -> i32", "return 0", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(PinnedQ + "y: t{p}/i32) -> i32", PinnedQ + "y: t{q}/i32) -> i32", "return 0", "1*IncompatibleContractImplementation_Kd", "uniq")]
    [InlineData(BorrowCasePremise + "y: ref{p}/i32) -> ref{q}/i32", BorrowCasePremise + "y: ref{p}/i32) -> ref{p}/i32", "return y", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(PinnedQ + BorrowCasePremise + "y: ref{p}/i32) -> i32", PinnedQ + BorrowCasePremise + "y: ref{q}/i32) -> i32", "return 0", "1*IncompatibleContractImplementation_Kd")]
    public void ARequirementBindersBorrowCasePremiseProvesTheBoundsOfThatCase(string required, string written, string body, string records, string borrow = "ref")
        => Assert.Equal(records, ProfileOfEitherBinder(
            $"contract M\n    func put<t/U>(self: uniq/Self, p: ref/i32, q: ref/i32, {required}\n        t is owner or {borrow}\n" +
            $"struct H\n    Self is M\n    public func put<t/U>(self: uniq/Self, p: ref/i32, q: ref/i32, {written}\n        t is owner or {borrow}\n        {body}\n"));

    // SPEC 15.3.6 (PLAN G809, the owner's O-233 (C)): the written `a`'s candidate is the meet of its unconditional upper bound `u` and of
    // each conditional bound (`l1` in `t`'s borrow cases, `l2` in `s`'s) not proven, in its cases, to outlive `u`; the floor `f` (`s`'s
    // borrow cases) then needs `l1 outlives f` there, which only `v2` gives. The verdict does not depend on the order of `b` and `c`.
    [Theory]
    [InlineData("", false, "1*IncompatibleContractImplementation_Kd")]
    [InlineData("", true, "1*IncompatibleContractImplementation_Kd")]
    [InlineData("v2: s{f}/ref{l1}/i32, ", false, "clean")]
    [InlineData("v2: s{f}/ref{l1}/i32, ", true, "clean")]
    public void AConditionalUpperBoundIsJudgedAgainstTheUnconditionalMeet(string premise, bool swapped, string records)
    {
        var premises = "u: ref/i32, l1: ref/i32, l2: ref/i32, f: ref/i32, w: t{l2}/ref{l1}/i32, " +
            "x2: s{f}/ref{l2}/i32, y2: ref{f}/ref{u}/i32, ";
        var required = swapped ? "c: s{l2}/i32, b: t{l1}/i32" : "b: t{l1}/i32, c: s{l2}/i32";
        var written = swapped ? "c: s{a}/i32, b: t{a}/i32" : "b: t{a}/i32, c: s{a}/i32";
        Assert.Equal(records, ProfileOfEitherBinder(
            $"contract M\n    func put<t/U, s/W>(self: uniq/Self, {premises}{premise}a: ref{{u}}/i32, {required}) -> s{{f}}/i32\n" +
            "        t is owner or ref\n        s is owner or ref\n" +
            $"struct H\n    Self is M\n    public func put<t/U, s/W>(self: uniq/Self, {premises}{premise}a: ref/i32, {written}) -> s{{a}}/i32\n" +
            "        t is owner or ref\n        s is owner or ref\n        return c@move\n"));
    }

    // SPEC 15.3.6, 15.6.5 (PLAN G809, the owner's O-233 (C)): the bound `l outlives a`, required by `b` in `t`'s borrow cases and by `c`
    // in `s`'s (or `t`'s), exists in the union of those cases, not in every case, so it is no limit of the every-case meet `u`: neither
    // `l` nor `l2` (`t`'s) is proven there to outlive `u`, both join the candidate, and the every-case floor `f` needs `l2 outlives f`,
    // which no premise gives. Rejected for both binders of `c` (accepted before by a merge that read "every case").
    [Theory]
    [InlineData("s")]
    [InlineData("t")]
    public void ABoundRequiredUnderTwoBindersExistsInTheUnionOfTheirCases(string binder)
    {
        var inputs = "u: ref/i32, l: ref/i32, l2: ref/i32, f: ref/i32, w: t{l}/ref{l2}/i32, " +
            "y2: ref{f}/ref{u}/i32, x3: ref{f}/ref{l}/i32, ";
        Assert.Equal("1*IncompatibleContractImplementation_Kd", ProfileOfEitherBinder(
            $"contract M\n    func put<t/U, s/W>(self: uniq/Self, {inputs}a: ref{{u}}/i32, b: t{{l}}/i32, c: {binder}{{l}}/i32, " +
            "d: t{l2}/i32) -> ref{f}/i32\n        t is owner or ref\n        s is owner or ref\n" +
            $"struct H\n    Self is M\n    public func put<t/U, s/W>(self: uniq/Self, {inputs}a: ref/i32, b: t{{a}}/i32, c: {binder}{{a}}/i32, " +
            "d: t{a}/i32) -> ref{a}/i32\n        t is owner or ref\n        s is owner or ref\n        return a\n"));
    }

    // SPEC 15.3.6, 15.6.5 (PLAN G809, the owner's O-233 (C)): the bound `l outlives a`, required by `b` in `t`'s borrow cases and by `c`
    // in `s`'s, is proven in each set of cases from that set's premises: `w` gives `l outlives u` in `t`'s and `x2` in `s`'s, so `l` does
    // not join the every-case meet `u`, and the floor `f` needs only `u outlives f` (`y2`; rejected before G809). Without `x2` nothing
    // proves it in `s`'s cases: `l` joins, and `f` needs `l outlives f`, which no premise gives.
    [Theory]
    [InlineData("x2: s{u}/ref{l}/i32, ", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void ABoundRequiredInSeveralCaseSetsIsProvenInEachFromItsPremises(string premise, string records)
    {
        var inputs = $"u: ref/i32, l: ref/i32, f: ref/i32, w: t{{u}}/ref{{l}}/i32, {premise}y2: ref{{f}}/ref{{u}}/i32, ";
        Assert.Equal(records, ProfileOfEitherBinder(
            $"contract M\n    func put<t/U, s/W>(self: uniq/Self, {inputs}a: ref{{u}}/i32, b: t{{l}}/i32, c: s{{l}}/i32) -> ref{{f}}/i32\n" +
            "        t is owner or ref\n        s is owner or ref\n" +
            $"struct H\n    Self is M\n    public func put<t/U, s/W>(self: uniq/Self, {inputs}a: ref/i32, b: t{{a}}/i32, c: s{{a}}/i32) -> ref{{a}}/i32\n" +
            "        t is owner or ref\n        s is owner or ref\n        return a\n"));
    }

    // SPEC 15.3.6 (PLAN G809, the owner's O-233 (C)): with no upper bound in every case, every conditional upper bound joins the
    // candidate: the written covariant `a` is `l` (`b`, `t`'s borrow cases), and the floor `f` (the result, `t`'s borrow cases) holds by
    // `w` there (rejected before G809). Without `w` nothing proves `l outlives f`.
    [Theory]
    [InlineData("w: t{f}/ref{l}/i32, ", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void WithoutAnEveryCaseUpperBoundEveryConditionalOneJoins(string premise, string records)
        => Assert.Equal(records, ProfileOfEitherBinder(
            $"contract M\n    func put<t/U>(self: uniq/Self, l: ref/i32, f: ref/i32, {premise}b: t{{l}}/i32) -> t{{f}}/i32\n        t is owner or ref\n" +
            $"struct H\n    Self is M\n    public func put<t/U> {{origin a}} (self: uniq/Self, l: ref/i32, f: ref/i32, {premise}b: t{{a}}/i32) -> t{{a}}/i32\n" +
            "        t is owner or ref\n        return b@move\n"));

    // SPEC 15.3.6 (PLAN G809): the written `a` sits at `b`'s covariant pair slot and at `g`'s contravariant Function Type input, so it
    // takes the invariant row's candidate, and no equality is proven: rejected with or without a pair layer at `b`.
    [Fact]
    public void AnOriginOfBothPolaritiesNeedsAnEqualityProof()
        => Assert.Equal("1*IncompatibleContractImplementation_Kd", ProfileOfEitherBinder(
            "contract M\n    func put<t/U>(self: uniq/Self, l: ref/i32, f: ref/i32, w: t{f}/ref{l}/i32, b: t{l}/i32, " +
            "g: (ref{f}/i32) -> i32) -> i32\n        t is owner or ref\n" +
            "struct H\n    Self is M\n    public func put<t/U> {origin a} (self: uniq/Self, l: ref/i32, f: ref/i32, w: t{f}/ref{l}/i32, " +
            "b: t{a}/i32, g: (ref{a}/i32) -> i32) -> i32\n        t is owner or ref\n        return 0\n"));

    // SPEC 15.3.7, 15.6.5, 8.1.2 (PLAN G2957): a binder of the conforming Type has its number in the comparison, though the requirement's node
    // does not see it: what a slot of `u` gives, it gives in `u`'s borrow cases alone. `y` gives `q outlives z` there and the result needs it in
    // every case (accepted before G2957: a dangling read through `X is Sh`); a result under the same slot, or a binder of borrows only, needs no more.
    [Theory]
    [InlineData("owner or ref", "ref{y.z}/i32", "ref{q}/i32", "d", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("owner or ref", "Fz<t{q}/i32>{y.z}", "Fz<u{q}/i32>{y.z}", "y@move", "clean")]
    [InlineData("ref or uniq", "ref{y.z}/i32", "ref{q}/i32", "d", "clean")]
    public void AConformingTypesBinderGivesARelationInItsBorrowCasesAlone(string admitted, string required, string written, string value, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(NumberedBinders(0, 0, string.Empty, admitted, required, written, value)));

    // SPEC 15.3.7, 15.6.5 (PLAN G2957): the same through an argument's clause: the result `Gz<t{q}/i32>{z and q}` owes `q outlives z`
    // in `t`'s borrow cases, which `w` gives in its own binder's: `t`'s proves it, the unrelated `p`'s does not (accepted before G2957).
    [Theory]
    [InlineData("t", "u", "clean")]
    [InlineData("p", "o", "1*IncompatibleContractImplementation_Kd")]
    public void APremiseOfOneConformingBinderProvesNothingUnderAnother(string required, string written, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "struct Gz<s/T> {origin z}\n    s is owner or ref\n    public let v: Option<ref{z}/(s/T)>\n    public init(v: Option<ref{z}/(s/T)>) => self.v = v\n" +
            $"contract Sh<t/W, p/B>\n    func sh {{origin q, origin z}} (self: ref/Self, y: t{{q}}/i32, w: {required}{{z}}/ref{{q}}/i32, put: uniq/t{{z}}/i32) -> Option<Gz<t{{q}}/i32>{{z and q}}>\n" +
            "        t is owner or ref\n        p is owner or ref\n" +
            "struct Cx<u/V, o/C>\n    u is owner or ref\n    o is owner or ref\n    Self is Sh<u/V, o/C>\n" +
            $"    public func sh {{origin q, origin z}} (self: ref/Self, y: u{{q}}/i32, w: {written}{{z}}/ref{{q}}/i32, put: uniq/u{{z}}/i32) -> Option<Gz<u{{q}}/i32>{{z}}>\n" +
            "        put@follow = y@move\n        return .None\n"));

    // SPEC 15.6.1, 15.3.7, 15.6.5 (PLAN G2957, G2242): the same for a condition of a conformance that the required signature's Type uses as evidence:
    // `P is K` needs `OwnedOrigins(X) outlives z`, so `y` gives `q outlives x` in `t`'s borrow cases: no result needs it in the others (a
    // dangling read through `X is Sh`), and one that needs it in those alone has it.
    [Theory]
    [InlineData("owner or ref", "ref{x}/i32", "ref{q}/i32", "d", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("owner or ref", "Option<ref{x}/t{q}/i32>", "Option<ref{x}/u{q}/i32>", ".None", "clean")]
    [InlineData("ref", "ref{x}/i32", "ref{q}/i32", "d", "clean")]
    public void AConformancesConditionIsGivenInTheConformingBindersBorrowCases(string admitted, string required, string written, string value, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            EvidenceTypes +
            $"contract Sh<t/W>\n    func sh {{origin q, origin x}} (self: ref/Self, y: Wk<P<t{{q}}/i32>{{x}}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> {required}\n        t is {admitted}\n" +
            $"struct Cx<u/V>\n    u is {admitted}\n    Self is Sh<u/V>\n" +
            $"    public func sh {{origin q, origin x}} (self: ref/Self, y: Wk<P<u{{q}}/i32>{{x}}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> {written}\n        return {value}\n"));

    // The same premise from the required result, against a clause that the implementation states in every case.
    [Theory]
    [InlineData("owner or ref", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref", "clean")]
    public void ARequiredResultGivesAConformancesConditionInTheConformingBindersBorrowCases(string admitted, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            EvidenceTypes +
            $"contract Sh<t/W>\n    func sh(self: ref/Self, d: ref/i32, e: ref/i32) -> Option<Wk<P<t{{d}}/i32>{{e}}>>\n        t is {admitted}\n" +
            $"struct Cx<u/V>\n    u is {admitted}\n    Self is Sh<u/V>\n" +
            "    public func sh(self: ref/Self, d: ref/i32, e: ref/i32) -> Option<Wk<P<u{d}/i32>{e}>>\n        d outlives e\n        return .None\n"));

    // SPEC 8.6.1, 15.3.7, 15.6.5 (PLAN G2957, G2242): the comparisons of a conformance assume its own published conditions: the binding of `Item` needs
    // `a outlives z` in `u`'s borrow cases. The comparison numbers the conforming Type's binders as they are numbered where it is declared, then the
    // requirement's own: `sh`'s own `t` is another binder, though each is the first of its list.
    [Theory]
    [InlineData("Z", "<t/W>", "ref{z}/i32", "t", "        t is owner or ref\n", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("Z, t/W", "", "ref{z}/i32, u/V", "u", "", "clean")]
    public void AConformancesOwnConditionIsReadInTheComparisonsNumbers(string contract, string method, string arguments, string binder, string clause, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "struct Gz<s/T> {origin z}\n    s is owner or ref\n    public let v: Option<ref{z}/(s/T)>\n" +
            $"contract Sh<{contract}>\n    associate Item\n    func sh{method}(self: ref/Self, y: ref/Z) -> Option<t{{y}}/i32>\n        t is owner or ref\n" +
            $"struct Cx<u/V> {{origin a, origin z}}\n    u is owner or ref\n    Self is Sh<{arguments}>\n    associate Item is Gz<u{{a}}/i32>{{z}}\n" +
            "    public let r: Option<ref{a}/i32>\n    public let k: Option<ref{z}/i32>\n" +
            $"    public func sh{method}(self: ref/Self, y: ref/ref{{z}}/i32) -> Option<{binder}{{a}}/i32>\n{clause}        return .None\n"));

    // SPEC 15.6.5, 8.15.2, 3.5.2 (PLAN G2957, G2242): the Copy of `u/Q<..>` needs `Q<..> is Copy`, so `q outlives x`, in `u`'s owner case alone. A Type that no
    // definition states gives it where the conformance's scope admits `owner` and nothing else (accepted for a borrow before G2957: a dangling
    // read through `X is Sh`), by the Type's clause, the requirement's or the path's, and through a Tuple's component.
    [Theory]
    [InlineData("owner", "owner", "", "clean")]
    [InlineData("owner", "owner or ref", "", "clean")]
    [InlineData("owner", "owner or ref", " when u is owner", "clean")]
    [InlineData("ref", "ref", "", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref", "owner or ref", "", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref", "owner or ref", " when u is ref", "1*IncompatibleContractImplementation_Kd")]
    public void AnOwnerCasesCopyIsGivenWhereTheConformingBinderAdmitsOwnerAlone(string required, string admitted, string premise, string records)
    {
        foreach (var (before, after) in new[] { (string.Empty, string.Empty), ("(", ", i32)") })
        {
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(
                CopyTypes + $"contract Sh<t/W>\n    func sh {{origin q, origin x}} (self: ref/Self, y: Wc<{before}t/Q<P<ref{{q}}/i32>{{x}}>{after}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n        t is {required}\n" +
                $"struct Cx<u/V>\n    u is {admitted}\n    Self is Sh<u/V>{premise}\n    public let n: Option<u/V>\n" +
                $"    public func sh {{origin q, origin x}} (self: ref/Self, y: Wc<{before}u/Q<P<ref{{q}}/i32>{{x}}>{after}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{q}}/i32\n        return d\n"));
        }
    }

    // The same where a constructor's call owes it: its Type's binder admits a borrow alone, by the Type's own clause, which the caller's scope
    // does not see, so its Copy needs nothing of `Q`.
    [Theory]
    [InlineData("ref", "ref{static}/i32", "clean")]
    [InlineData("owner", "i32", "1*UnprovenOriginRelation_Kd")]
    public void AConstructorsCallOwesAnOwnerCasesCopyWhereItsTypeAdmitsOwner(string admitted, string argument, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"struct S<s/T> {{origin a, origin z, origin m}}\n    s is {admitted}\n    public let w: Option<Wc<s{{m}}/Q<P<ref{{a}}/i32>{{z}}>>>\n    public let n: Option<s/T>\n" +
            "    public init(w: Option<Wc<s{m}/Q<P<ref{a}/i32>{z}>>>, r: uniq/ref{a}/i32, k: uniq/ref{z}/i32, n: Option<s/T>)\n        self.w = w@move\n        self.n = n@move\n" +
            $"func g(d: uniq/ref/i32, e: uniq/ref/i32, n: Option<{argument}>) -> i32\n    let s = S<{argument}>.init(.None, d, e, n@move)\n    return 0\n"));

    // SPEC 15.6.5 (PLAN G2957): where the binder mixes, the relation holds in its owner case alone. A body by its signature, a method by its struct's column
    // and an implementation by the required signature or by its conformance's own condition have it only there (accepted in the `ref` case before).
    [Theory]
    [InlineData("owner", "clean", "clean")]
    [InlineData("owner or ref", "1*UnprovenOriginRelation_Kd", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("ref", "1*UnprovenOriginRelation_Kd", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("owner or raw", "1*UnprovenOriginRelation_Kd", "1*IncompatibleContractImplementation_Kd")]
    [InlineData("owner or ref or raw", "1*UnprovenOriginRelation_Kd", "1*IncompatibleContractImplementation_Kd")]
    public void AnOwnerCasesCopyIsAPremiseInThatCaseAlone(string admitted, string body, string conformance)
    {
        Assert.Equal(body, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"func f<t/W> {{origin q, origin x}} (y: Wc<t{CopyInput}>, w: Option<t/W>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n    t is {admitted}\n    return d\n"));
        Assert.Equal(body, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"struct S<s/T> {{origin q, origin x, origin m}}\n    s is {admitted}\n    public let w: Option<Wc<s{CopyPart}>>\n    public let r: ref{{q}}/i32\n    public let n: Option<s/T>\n" +
            "    public func mt(self: ref/Self) -> ref{x}/i32\n        return self.r\n"));
        Assert.Equal(conformance, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"contract Sh<t/W>\n    func sh {{origin q, origin x}} (self: ref/Self, y: Wc<t{CopyInput}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n        t is {admitted}\n" +
            $"struct Cx<u/V>\n    u is {admitted}\n    Self is Sh<u/V>\n    public let n: Option<u/V>\n" +
            $"    public func sh {{origin q, origin x}} (self: ref/Self, y: Wc<u{CopyInput}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{q}}/i32\n        return d\n"));
        Assert.Equal(conformance, DiagnosticCorpus.RecordProfile(
            CopyTypes + "contract Sh<D, Z>\n    associate Item\n    func sh(self: ref/Self, d: D) -> Z\n" +
            $"struct Cx<u/V> {{origin q, origin x, origin m}}\n    u is {admitted}\n    Self is Sh<ref{{q}}/i32, ref{{x}}/i32>\n    associate Item is Option<Wc<u{CopyPart}>>\n    public let n: Option<u/V>\n" +
            "    public let r: ref{q}/i32\n    public let k: ref{x}/i32\n    public let j: ref{m}/i32\n" +
            "    public func sh(self: ref/Self, d: ref{q}/i32) -> ref{q}/i32\n        return d\n"));
    }

    // SPEC 15.6.5, 3.5.2, 8.15.2 (PLAN G2957): the same where the row is a struct's, read at an occurrence of the signature, and where the struct leaves the binder free
    // and its method narrows it: `d` lives as long as the result only where the binder is `owner` alone.
    [Theory]
    [InlineData("owner", "clean")]
    [InlineData("owner or raw", "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or ref or raw", "1*UnprovenOriginRelation_Kd")]
    public void AStructsOwnerCaseCopyIsAPremiseInThatCaseAlone(string admitted, string records)
    {
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"struct S<s/T> {{origin a, origin z, origin m}}\n    s is owner or ref or raw\n    public let w: Option<Wc<s{{m}}/Q<P<ref{{a}}/i32>{{z}}>>>\n    public let n: Option<s/T>\n" +
            $"func f<t/W> {{origin q, origin x, origin m}} (y: Option<S<t/W>{{a: q, z: x, m: m}}>, d: ref{{q}}/i32, e: ref{{x}}/i32, j: ref{{m}}/i32) -> ref{{x}}/i32\n    t is {admitted}\n" +
            "    q outlives m\n    x outlives m\n    return d\n"));
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"struct S<s/T>\n    public let n: Option<s/T>\n    public func mt {{origin q, origin x}} (self: ref/Self, y: Option<Wc<s{CopyInput}>>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n" +
            $"        s is {admitted}\n        return d\n"));
    }

    // SPEC 15.3.7, 15.6.5, 23.1.1 (PLAN G2957): an implementation that owes a relation in every case of its requirement has it where each case gives it: `w`'s row where it is
    // `owner`, its layer where it is `ref`. The other binders' rows give it in cases that these two hold already, so 2 * 3^n cases are asked, 54 for n = 3 though they have
    // seven numbers (three of a binder's four patterns are cases). Without the layer nothing gives it where `w` is `ref` and no other is `owner`.
    [Theory]
    [InlineData(0, true, "clean")]
    [InlineData(1, true, "clean")]
    [InlineData(3, true, "clean")]
    [InlineData(3, false, "1*IncompatibleContractImplementation_Kd")]
    public void AnImplementationsDebtIsProvenInEachCaseOfItsRequirement(int others, bool layer, string records)
    {
        var binders = string.Concat(Enumerable.Range(0, others).Select(static i => $"t{i}/T{i}, "));
        var clauses = string.Concat(Enumerable.Range(0, others).Select(static i => $"        t{i} is owner or ref or raw\n"));
        var inputs = string.Concat(Enumerable.Range(0, others).Select(static i => $"p{i}: Option<Wc<t{i}{CopyPart}>>, "));
        string Signature(string result) => $"func sh<{binders}w/W> {{origin m, origin q, origin x}} (self: ref/Self, {inputs}y: Option<Wc<w{CopyPart}>>, {(layer ? "b: Option<w{x}/ref{q}/i32>, " : string.Empty)}o: Option<w/W>, " +
            $"d: ref{{q}}/i32, e: ref{{x}}/i32, j: ref{{m}}/i32) -> ref{{{result}}}/i32\n{clauses}        w is owner or ref\n";
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"contract Sh\n    {Signature("x")}struct Cx\n    Self is Sh\n    public let n: i32\n    public {Signature("q")}        return d\n"));
    }

    // And it is owed there alone: a generic and a closed call, a call through the requirement and a constructor's call owe nothing where the argument is a borrow
    // (UnprovenOriginRelation_Kd before).
    [Theory]
    [InlineData("owner or ref", "ref", "ref{static}/i32", "clean", "clean")]
    [InlineData("owner or ref", "owner", "i32", "1*UnprovenOriginRelation_Kd", "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or raw", "raw", "raw/i32", "clean", "clean")]
    [InlineData("owner or raw", "owner", "i32", "1*UnprovenOriginRelation_Kd", "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or ref or raw", "ref or raw", "raw/i32", "clean", "clean")]
    public void AnOwnerCasesCopyIsOwedInThatCaseAlone(string stated, string admitted, string argument, string calls, string construction)
    {
        const string Inputs = "d: ref/i32, e: ref/i32, j: ref/i32", Shared = "d: ref{q}/i32, e: ref{x}/i32, j: ref{m}/i32";
        var callee = $"func g<s/N> {{origin q, origin x, origin m}} (y: Option<Wc<s{CopyPart}>>, w: Option<s/N>, {Shared}) -> ref{{x}}/i32\n    s is {stated}\n    return e\n";
        Assert.Equal(calls, DiagnosticCorpus.RecordProfile(
            CopyTypes + callee + $"func f<t/W>(w: Option<t/W>, {Inputs}) -> ref{{e}}/i32\n    t is {admitted}\n    return g<t/W>(.None, w@move, d, e, j)\n"));
        Assert.Equal(calls, DiagnosticCorpus.RecordProfile(CopyTypes + callee + $"func f({Inputs}) -> ref{{e}}/i32\n    return g<{argument}>(.None, .None, d, e, j)\n"));
        Assert.Equal(calls, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"contract Sh<t/W>\n    func sh {{origin q, origin x, origin m}} (self: ref/Self, y: Option<Wc<t{CopyPart}>>, {Shared}) -> ref{{x}}/i32\n        t is {stated}\n" +
            $"func f<X is Sh<t/W>, t/W>(h: ref/X, w: Option<t/W>, {Inputs}) -> ref{{e}}/i32\n    t is {admitted}\n    return h.sh(.None, d, e, j)\n"));
        Assert.Equal(construction, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"struct S<s/T> {{origin q, origin x, origin m}}\n    s is {stated}\n    public let w: Option<Wc<s{CopyPart}>>\n    public let n: Option<s/T>\n" +
            $"    public init(w: Option<Wc<s{CopyPart}>>, r: uniq/ref{{q}}/i32, k: uniq/ref{{x}}/i32, j: ref{{m}}/i32, n: Option<s/T>)\n        self.w = w@move\n        self.n = n@move\n" +
            $"func f(d: uniq/ref/i32, e: uniq/ref/i32, j: ref/i32, n: Option<{argument}>) -> i32\n    let s = S<{argument}>.init(.None, d, e, j, n@move)\n    return 0\n"));
    }

    // SPEC 23.1.2, 15.6.4 step 3 (PLAN G3122): the one record stands at the argument `.None`, whose Type needs `q outlives x` in the owner case; the call's result,
    // which reads the same `x`, repeats nothing, and no result need name it. Labels: their author's. So is it where the callee is a constructor, whose signature states it (PLAN G2017: a second
    // record stood at the whole construction).
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd 21:19", "UnprovenOriginRelation_Kd 25:25")]
    [InlineData("    q outlives x\n", "", "")]
    public void AnOwnerCasesCopyThatFailsAtItsArgumentAloneIsRecordedThere(string given, string records, string construction)
    {
        var caller = given.Length == 0 ? "(d: uniq/ref/i32, e: uniq/ref/i32, j: ref/i32)" : " {origin q, origin x} (d: uniq/ref{q}/i32, e: uniq/ref{x}/i32, j: ref/i32)";
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(
            CopyTypes + $"func g<s/N> {{origin q, origin x, origin m}} (y: Option<Wc<s{CopyPart}>>, w: Option<s/N>, d: uniq/ref{{q}}/i32, e: uniq/ref{{x}}/i32, j: ref{{m}}/i32) -> i32\n    s is owner or ref\n    return 0\n" +
            $"func f{caller} -> i32\n{given}    return g<i32>(.None, .None, d, e, j)\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));
        Assert.Equal(construction, string.Join(" | ", DiagnosticCorpus.LocatedRecords(
            CopyTypes + $"struct S<s/T> {{origin q, origin x, origin m}}\n    s is owner or ref\n    public let w: Option<Wc<s{CopyPart}>>\n    public let n: Option<s/T>\n" +
            $"    public init(w: Option<Wc<s{CopyPart}>>, n: Option<s/T>, r: uniq/ref{{q}}/i32, k: uniq/ref{{x}}/i32, j: ref{{m}}/i32)\n        self.w = w@move\n        self.n = n@move\n" +
            $"func f{caller} -> i32\n{given}    let r = S<i32>.init(.None, .None, d, e, j)\n    return 0\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));
    }

    // A caller whose binder mixes too owes it in that case alone, also where the relation constrains the call's own Origins (UnprovenOriginRelation_Kd before): what
    // its own signature gives of `t` proves it there, and its `ref` case needs nothing. The relation turned around, or another binder's, proves nothing.
    [Theory]
    [InlineData("t", "Q<P<ref{q}/i32>{x}>", "clean")]
    [InlineData("t", "Q<P<ref{x}/i32>{q}>", "1*UnprovenOriginRelation_Kd")]
    [InlineData("v", "Q<P<ref{q}/i32>{x}>", "1*UnprovenOriginRelation_Kd")]
    public void AnOwnerCasesCopyIsProvenByTheCallersOwnInThatCase(string binder, string given, string records)
    {
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"func g<s/N> {{origin q, origin x}} (y: Option<Wc<s{CopyInput}>>, w: Option<s/N>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n    s is owner or ref\n    return e\n" +
            $"func f<t/W, v/U> {{origin q, origin x}} (p: Wc<{binder}/{given}>, w: Option<t/W>, u: Option<v/U>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n    t is owner or ref\n    v is owner or ref\n" +
            "    return g<t/W>(.None, w@move, d, e)\n"));
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"struct S<s/T> {{origin q, origin x, origin m}}\n    s is owner or ref\n    public let w: Option<Wc<s{CopyPart}>>\n    public let n: Option<s/T>\n" +
            $"    public init(w: Option<Wc<s{CopyPart}>>, r: uniq/ref{{q}}/i32, k: uniq/ref{{x}}/i32, j: ref{{m}}/i32, n: Option<s/T>)\n        self.w = w@move\n        self.n = n@move\n" +
            $"func f<t/W, v/U> {{origin m, origin q, origin x}} (p: Wc<{binder}{{m}}/{given}>, d: uniq/ref{{q}}/i32, e: uniq/ref{{x}}/i32, j: ref{{m}}/i32, n: Option<t/W>, u: Option<v/U>) -> i32\n    t is owner or ref\n    v is owner or ref\n" +
            "    let s = S<t/W>.init(.None, d, e, j, n@move)\n    return 0\n"));
    }

    // SPEC 8.15.2, 15.6.5: what a Type gives of its last binder's `owner` case it gives where the argument there is `owner` alone, however many binders
    // stand before that one: the number of a binder with three kinds is its own past the 32nd too (the row held at `raw`, so the program was accepted).
    [Theory]
    [InlineData(1, "owner or ref or raw", "i32", "clean")]
    [InlineData(1, "owner or ref or raw", "raw/i32", "1*UnprovenOriginRelation_Kd")]
    [InlineData(33, "owner or ref or raw", "i32", "clean")]
    [InlineData(33, "owner or ref or raw", "raw/i32", "1*UnprovenOriginRelation_Kd")]
    public void ALaterBindersOwnerCaseIsGivenInThatCaseAlone(int last, string stated, string argument, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"struct Big<{PairBinders(last - 1)}s/T> {{origin q, origin x, origin m}}\n{PairClauses(last - 1, stated)}    s is {stated}\n    q outlives m\n    x outlives m\n" +
            $"    public let y: Option<Wc<s{CopyPart}>>\n    public let n: Option<s/T>\n    public let z: ref{{m}}/i32\n" +
            $"func k {{origin q, origin x}} (p: ref{{q}}/i32, n: ref{{x}}/i32, v: Option<Big<{string.Concat(Enumerable.Repeat("i32, ", last - 1))}{argument}>{{q: q, x: x}}>) -> ref{{x}}/i32\n" +
            "    return p\n"));

    // SPEC 15.8.2, 15.6.5, 8.15.2: a relation of a region that holds in some Semantics cases alone bounds the region, and is a source of it, in those alone. A
    // nested body assumed one of the owner case in every case, so `g` handed out q's value as x's, and a caller at `ref` read freed storage (accepted before).
    // So it is at either end of the relation, for two relations that together leave cases out, and for `raw` as for `owner`; where a clause gives the relation in
    // every case, and for x's own value, the region is read as ever. What a Type in a nested body only states "is no source" of the region (refused before).
    [Theory]
    [InlineData("owner or ref", "", StatedRow + HandOut, "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or ref", "q outlives x|", StatedRow + HandOut, "clean")]
    [InlineData("owner or raw", "", StatedRow + HandOut, "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or raw", "q outlives x|", StatedRow + HandOut, "clean")]
    [InlineData("owner or ref or raw", "", StatedRow + HandOut, "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or ref", "", StatedRow + "let c1: Option<Wc<t{m}/Q<P<ref{q}/i32>{r}>>> = .None|" + HandOut, "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or ref", "x outlives m|q outlives m|", StatedBelow + "let g = func [r0@move] (u: ref{r}/i32) -> ref{x}/i32 => u|return g(p)", "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or raw", "x outlives m|q outlives m|", StatedBelow + "let g = func [r0@move] (u: ref{r}/i32) -> ref{x}/i32 => u|return g(p)", "1*UnprovenOriginRelation_Kd")]
    [InlineData("owner or ref", "x outlives m|q outlives m|q outlives x|", StatedBelow + "let e2: Option<ref{x}/ref{r}/i32> = .None|let g = func [r0@move] (u: ref{r}/i32) -> ref{x}/i32 => u|return g(p)", "clean")]
    [InlineData("owner or ref", "", StatedRow + "let g = func [r0] (u: ref{r}/i32) -> ref{x}/i32 => u|return g(n)", "clean")]
    [InlineData("owner or raw", "", StatedRow + "let g = func [r0] (u: ref{r}/i32) -> ref{x}/i32 => u|return g(n)", "clean")]
    [InlineData("owner or ref", "", NestedStatedRow + "r0|let f = mk()|let e: Option<S{x}> = f|return n", "clean")]
    [InlineData("owner or ref", "", NestedStatedRow + "func [r0] (w: ref{r}/i32) -> ref{x}/i32 => w|let f = mk()|return f(n)", "clean")]
    [InlineData("owner or ref", "", NestedStatedRow + "func [r0] (w: ref{r}/i32) -> ref{x}/i32 => w|let f = mk()|return f(p)", "1*UnprovenOriginRelation_Kd")]
    public void ARelationOfSomeCasesBoundsARegionInThoseAlone(string admitted, string clauses, string body, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + "struct S {origin s}\n    Self is Copy\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\n" +
            "struct C {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
            $"func k<s/T, t/U> {{origin q, origin x, origin m}} (p: ref{{q}}/i32, n: ref{{x}}/i32, o: Option<s/T>, w: Option<t/U>, y: Option<Wc<s{CopyPart}>>, z: Option<Wc<t{CopyPart}>>, j: ref{{m}}/i32) -> ref{{x}}/i32\n" +
            $"    s is {admitted}\n    t is {admitted}\n{string.Concat(clauses.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(static x => $"    {x}\n"))}    {body.Replace("|", "\n    ")}\n"));

    // SPEC 15.3.6 ("bounds that lead ... to a fixed or finite Origin", in one Semantics case), 15.6.4 step 3: x's one bound is q in the callee's owner case, q's is w0 in its borrow case, so x has a candidate in no
    // case, and a call that states `x outlives b` owes nothing of w0. Where q has a bound in every case, x is that in the owner case, and b's reader at y needs it.
    [Theory]
    [InlineData("origin q, ", "q", "p0: s2{q}/U", "v@move", "i32", "return 0", "clean")]
    [InlineData("origin q, ", "q", "p0: s2{q}/U", "v@move", "ref{y}/i32", "return t.0", "clean")] // c546-n-read, blind .81 (1225ds): b is y in every case, whatever x is
    [InlineData("", "p0", "p0: ref/i32, z: s2/U", "w, v@move", "i32", "return 0", "clean")]
    [InlineData("", "p0", "p0: ref/i32, z: s2/U", "w, v@move", "ref{y}/i32", "return t.0", "1*UnprovenOriginRelation_Kd")]
    public void APremiseOfOneCaseAndABoundOfAnotherGiveNoCandidate(string declared, string named, string inputs, string arguments, string result, string read, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"func g<s2/U> {{{declared}origin x, origin m}} ({inputs}, y: ref/i32, e: Option<ref{{x}}/i32> = .None) -> (ref{{y}}/i32, Option<Wc<s2{{m}}/Q<P<ref{{{named}}}/i32>{{x}}>>>)\n" +
            "    s2 is owner or ref\n    x outlives y\n    return (y, .None)\n" +
            $"func f<s/T>(v: s/i32, w: ref/i32, y: ref/i32) -> {result}\n    s is owner or ref\n    let t = g<s/i32>({arguments}, y)\n    {read}\n"));

    // SPEC 15.3.6 ("Each case keeps its own bounds and the premises of its proofs"), 8.15.2, 15.6.4 step 3: what a case has serves no other, whatever the number of cases.
    // A raw layer states no Origin (SPEC 5), so its cases ask what the owner's do: a0 of `res` is z there and (z and a) where s is a borrow, and wy needs `y outlives z`.
    [Theory]
    // p leads by gc's region down to a0 and x0: a and b, each where its own binder is a borrow. Label, blind: .83 (1225ds).
    [InlineData("chain-raw-v", "owner or ref or raw", CallOriginRelationTest.ChainOfCases, "", "")]
    // y outlives a alone: refused at the reading, not at the call. Labels, blind: .87, .87 (1225ds), .92, .89 (1225-m-qj, -qk), .88 (-qn).
    [InlineData("res-i", "owner or ref", ResOfCases, "    wy outlives a\n", "UnprovenOriginRelation_Kd: return g@follow(wy)")]
    [InlineData("res-raw-i", "owner or ref or raw", ResOfCases, "    wy outlives a\n", "UnprovenOriginRelation_Kd: return g@follow(wy)")]
    [InlineData("equal-i", "owner or ref", ResultPremiseTest.Convs + "func sink<s2/U> {origin a0} (wz: ref{a0}/V, wp: ref/V, wa: s2{a0}/U, wb: Conv{o: a0}, wd: C) -> ref{wd.s}/V\n    s2 is owner or ref\n    wp outlives wb.i\n    a0 outlives wd.s\n    let g = wb.call@ref\n    return g@follow(wp)\n" + ResultPremiseTest.ConvCaller + "    let gc = idc()\n    return sink(wz, wy, wa@move, gc@move, wd@move)\n", "    wy outlives a\n", "UnprovenOriginRelation_Kd: return sink(wz, wy, wa@move, gc@move, wd@move)")]
    [InlineData("copy-i", "owner or ref", ResultPremiseTest.Convs + ResultPremiseTest.CopyRes + "func sink<s2/U> {origin a0} (wz: ref/V, wa: s2{a0}/U, wb: Conv{o: a0}, wd: C) -> " + ResultPremiseTest.CopySink + "" + ResultPremiseTest.ConvEnds + ResultPremiseTest.ConvResult + ResultPremiseTest.ConvCaller + ResultPremiseTest.ConvCall + ResultPremiseTest.ConvRead, "    wy outlives a\n", "UnprovenOriginRelation_Kd: return g@follow(wy)")]
    // Both parts of a bound: x is b in every case, by the layer. Labels, blind: .83, .83 / .93 (f-1225dp).
    [InlineData("both-first-v", "owner or ref", LayerAndCopy, "    y outlives z\n", "")]
    [InlineData("both-last-v", "owner or ref", CopyTypes + "func g<s2/U> {origin p1Origin, origin x} (p1: s2{p1Origin}/U, p0: ref/i32) -> (Option<ref{x}/ref{p0}/i32>, Option<Wc<s2{p1Origin and p0}/Q<P<ref{p0}/i32>{x}>>>)\n    s2 is owner or ref\n    return (.None, .None)\nfunc f<s/T>(v: s/i32, y: ref/i32, z: ref/i32) -> i32\n    s is owner or ref\n#    let t = g<s/i32>(v@move, y)\n    let u = t.0\n    let w: Option<ref{z}/ref{y}/i32> = u\n    return 0\n", "    y outlives z\n", "")]
    [InlineData("both-first-i", "owner or ref", LayerAndCopy, "", "UnprovenOriginRelation_Kd: let w: Option<ref{z}/ref{y}/i32> = u")]
    // t.b is y in every case, so where s is a borrow m needs `w0 outlives y`. Label, blind: .81 (1225ds).
    [InlineData("stated-i", "owner or ref", CopyTypes + "struct S5<A> {origin b}\n    public let v: ref{b}/i32\n    public let w: Option<A>\n    public init(v: ref{b}/i32)\n        self.v = v\n        self.w = .None\nfunc g<s2/U> {origin q, origin x, origin m} (p0: s2{q}/U, y: ref/i32, e: Option<ref{x}/i32> = .None) -> S5<Wc<s2{m}/Q<P<ref{q}/i32>{x}>>>{y}\n    s2 is owner or ref\n    x outlives y\n    return S5<Wc<s2{m}/Q<P<ref{q}/i32>{x}>>>.init(y)\nfunc f<s/T> {origin w0} (v: s{w0}/i32, v2: s{w0}/i32, y: ref/i32) -> i32\n    s is owner or ref\n    let t = g<s/i32>(v@move, y)\n    let m: s{t.b}/i32 = v2@move\n    return 0\n", "", "UnprovenOriginRelation_Kd: let m: s{t.b}/i32 = v2@move")]
    public void ACallsRegionKeepsEachCasesOwnBounds(string form, string admitted, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal).Replace("owner or ref", admitted, StringComparison.Ordinal) + "public func main() => ()\n", records);

    // SPEC 15.6.1: the result Type is one of the signature, so its owner case's relation is the body's premise (UnprovenOriginRelation_Kd before), and every
    // caller owes it: one at `i32` or in the owner case of its own binder has to give it, one at a borrow nothing.
    [Theory]
    [InlineData("", "ref{static}/i32", "", "clean")]
    [InlineData("", "i32", "    d outlives e\n", "clean")]
    [InlineData("", "i32", "", "2*UnprovenOriginRelation_Kd")]
    [InlineData("<t/W>", "t/W", "    t is owner or ref\n", "2*UnprovenOriginRelation_Kd")]
    public void AResultsOwnerCaseCopyIsOwedByItsCallers(string parameters, string argument, string clause, string records)
    {
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + "struct S<u/V> {origin a, origin z, origin h}\n    u is owner or ref\n    public let y: Option<Wc<u{h}/Q<P<ref{a}/i32>{z}>>>\n    public let w: Option<u/V>\n" +
            "    public let ra: ref{a}/i32\n    public let rz: ref{z}/i32\n    public let rh: ref{h}/i32\n" +
            "    public init(ra: ref{a}/i32, rz: ref{z}/i32, rh: ref{h}/i32)\n        self.y = .None\n        self.w = .None\n        self.ra = ra\n        self.rz = rz\n        self.rh = rh\n" +
            "func f<t/W>(d: ref/i32, e: ref/i32, s: ref/i32) -> S<t/W>{a: d, z: e, h: s}\n    t is owner or ref\n    d outlives s\n    e outlives s\n" +
            "    return S<t/W>.init(d, e, s)\n" +
            $"func go{parameters}(d: ref/i32, e: ref/i32, s: ref/i32) -> i32\n{clause}    d outlives s\n    e outlives s\n" +
            $"    let k: S<{argument}>{{a: d, z: e, h: s}} = f<{argument}>(d, e, s)\n    return 1\n"));
    }

    // An implementation whose binder mixes states it in its owner case, which a requirement of `ref` never asks (IncompatibleContractImplementation_Kd before).
    [Theory]
    [InlineData("ref")]
    [InlineData("owner")]
    [InlineData("owner or ref")]
    public void AnImplementationOwesNoOwnerCaseThatTheRequirementLeavesOut(string required)
        => Assert.Equal("clean", DiagnosticCorpus.RecordProfile(
            CopyTypes + $"contract Sh<t/W>\n    func sh {{origin q, origin x}} (self: ref/Self, y: Wc<t{CopyInput}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n        t is {required}\n" +
            "struct Cx<u/V>\n    u is owner or ref\n    Self is Sh<u/V>\n    public let n: Option<u/V>\n" +
            $"    public func sh {{origin q, origin x}} (self: ref/Self, y: Wc<u{CopyInput}>, d: ref{{q}}/i32, e: ref{{x}}/i32) -> ref{{x}}/i32\n        return e\n"));

    // SPEC 23.1.1, 8.15.2 (PLAN G2957, G2676): the comparison numbers the binders of the conforming Type, then the requirement's own; the Contract's
    // are its reference's arguments and take no number, however many. A binder has a number where its own declaration admits a borrow beside another Semantics,
    // or `owner` beside one that is neither, one number for both. After 63 others `u` has the 64th, judged as ever; after 64 it has none, which is the
    // conformance's limit, and the member's, never that the implementation does not fit, but only where a slot of the signature needs that number. The
    // bodies there pass the limit of the cases as well.
    [Theory]
    [InlineData(64, 0, "owner or ref", "owner or ref", "ref{y.z}/i32", "ref{q}/i32", "d", "1*IncompatibleContractImplementation_Kd")]
    [InlineData(64, 0, "owner or ref", "owner or ref", "Fz<t{q}/i32>{y.z}", "Fz<u{q}/i32>{y.z}", "y@move", "clean")]
    [InlineData(0, 63, "owner or ref", "owner or ref", "ref{y.z}/i32", "ref{q}/i32", "d", "1*IncompatibleContractImplementation_Kd 2*OwnershipCaseLimit_Kd")]
    [InlineData(0, 63, "owner or ref", "owner or ref", "Fz<t{q}/i32>{y.z}", "Fz<u{q}/i32>{y.z}", "y@move", "2*OwnershipCaseLimit_Kd")]
    [InlineData(0, 64, "owner or ref", "owner or ref", "ref{y.z}/i32", "ref{q}/i32", "d", "2*OwnershipCaseLimit_Kd 2*Unsupported_Kd")]
    [InlineData(0, 64, "owner or ref", "owner or ref", "Fz<t{q}/i32>{y.z}", "Fz<u{q}/i32>{y.z}", "y@move", "2*OwnershipCaseLimit_Kd 2*Unsupported_Kd")]
    [InlineData(0, 64, "owner or ref", "ref or uniq", "ref{y.z}/i32", "ref{q}/i32", "d", "2*OwnershipCaseLimit_Kd")]
    [InlineData(0, 63, "owner or ref or raw", "owner or ref", "ref{y.z}/i32", "ref{q}/i32", "d", "1*IncompatibleContractImplementation_Kd 2*OwnershipCaseLimit_Kd")]
    [InlineData(0, 63, "owner or ref or raw", "owner or ref", "Fz<t{q}/i32>{y.z}", "Fz<u{q}/i32>{y.z}", "y@move", "2*OwnershipCaseLimit_Kd")]
    [InlineData(0, 64, "owner or ref or raw", "owner or ref", "ref{y.z}/i32", "ref{q}/i32", "d", "2*OwnershipCaseLimit_Kd 2*Unsupported_Kd")]
    [InlineData(0, 64, "owner or ref or raw", "owner or ref", "Fz<t{q}/i32>{y.z}", "Fz<u{q}/i32>{y.z}", "y@move", "2*OwnershipCaseLimit_Kd 2*Unsupported_Kd")]
    public void ABinderWithoutANumberIsTheConformancesLimit(int others, int own, string mixing, string admitted, string required, string written, string value, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(NumberedBinders(others, own, mixing, admitted, required, written, value)));

    // The same where `u` is `owner` or `raw`, so that only "is it `owner`" needs its number: what its Copy needs there is owed and given by one signature on both sides.
    [Theory]
    [InlineData(63, "x", "e", "1*OwnershipCaseLimit_Kd")]
    [InlineData(63, "q", "d", "1*IncompatibleContractImplementation_Kd 1*OwnershipCaseLimit_Kd")]
    [InlineData(64, "x", "e", "1*OwnershipCaseLimit_Kd 2*Unsupported_Kd")]
    [InlineData(64, "q", "d", "1*OwnershipCaseLimit_Kd 2*Unsupported_Kd")]
    public void ABinderOfOwnerOrRawWithoutANumberIsTheConformancesLimit(int own, string written, string value, string records)
    {
        string Signature(char binder, string result) => $"func sh {{origin m, origin q, origin x}} (self: ref/Self, y: Option<Wc<{binder}{CopyPart}>>, d: ref{{q}}/i32, e: ref{{x}}/i32, j: ref{{m}}/i32) -> ref{{{result}}}/i32\n";
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            CopyTypes + $"contract Sh<t/W>\n    {Signature('t', "x")}        t is owner or raw\n" +
            $"struct Cx<{PairBinders(own)}u/V>\n{PairClauses(own, "owner or ref or raw")}    u is owner or raw\n    Self is Sh<u/V>\n    public let n: Option<u/V>\n    public {Signature('u', written)}        return {value}\n"));
    }

    // A signature judges its own layers from its own inputs. Where `t` has no number, a layer of its borrow case is owed in every case and given in none: a limit, located at the
    // relation in a signature without parts and at the binder in a definition with them, never UnprovenOriginRelation_Kd; a signature that needs no such number has none.
    [Theory]
    [InlineData(63, "owner or ref", "t/ref/i32", false, "clean")]
    [InlineData(64, "owner or ref", "t/ref/i32", false, "1*Unsupported_Kd")]
    [InlineData(64, "owner or ref", "t/W", false, "clean")]
    [InlineData(63, "owner or ref or raw", "t/ref/i32", false, "clean")]
    [InlineData(64, "owner or ref or raw", "t/ref/i32", false, "1*Unsupported_Kd")]
    [InlineData(64, "owner or ref or raw", "t/W", false, "clean")]
    [InlineData(64, "owner or ref or raw", "t/ref/i32", true, "1*OwnershipCaseLimit_Kd 1*Unsupported_Kd")]
    public void ASignaturesLayerOfABinderWithoutANumberIsALimit(int others, string mixing, string layer, bool body, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"{(body ? "struct" : "contract")} Sh\n    func sh<{string.Concat(Enumerable.Range(0, others).Select(static i => $"x{i}/X{i}, "))}t/W>(self: ref/Self, b: Option<{layer}>)\n" +
            string.Concat(Enumerable.Range(0, others).Select(i => $"        x{i} is {mixing}\n")) + "        t is owner or ref\n" + (body ? "        return\n" : string.Empty)));

    [Fact]
    public void StandardGetterCanUseTheConformanceCondition()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Box<T>\n    Self is Copy when T is Copy\n    var value: T\ncontract C\n    associate E\n    property item: E has get\nstruct S<T>\n    Self is C when T is Copy\n    associate C.E is Box<T>\n    public var item: Box<T>\nfunc use(x: S<i32>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        Assert.Equal(ConstraintProof.Proven, c.Binding.ResolveConformance(use.Parameters[0].Type.TypeOf()!, Container(c, "C").SymbolOf()!, use, out var path));
        Assert.Equal(PropertyWitnessKind.StorageCopy, Assert.Single(path!.PropertyWitnesses).Kind);
    }

    [Theory]
    [InlineData("public func f(x: T) -> T => copy(x)")]
    [InlineData("public var item: T\n        get(self: ref/Self) => storage")]
    public void ConditionsDoNotLeakIntoOutsideMemberDeclarationsOrBodies(string member)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\nfunc copy<U is Copy>(x: U) -> U\n    return x\nstruct S<T>\n    Self is C when T is Copy\n    {member}");
        Assert.False(c.Bind().IsComplete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChildPathDoesNotRequireTheDirectParentsCondition(bool reversed)
    {
        var parent = "    Self is Parent when T is Copy\n";
        var child = "    Self is Child when T is Owned\n";
        var c = CompilationTestHelper.ParseSuccess("contract Parent\n    func f()\ncontract Child: Parent\nstruct S<T>\n" + (reversed ? child + parent : parent + child) + "    public func f() => ()\nfunc use(x: S<string>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        Assert.Equal(ConstraintProof.Proven, c.Binding.ResolveConformance(use.Parameters[0].Type.TypeOf()!, Container(c, "Parent").SymbolOf()!, use, out var path));
        Assert.Equal("Child", path!.RootContract.Name);
        Assert.Equal(2, c.Binding.GetConformanceDefinition(use.Parameters[0].Type.TypeOf()!, Container(c, "Parent").SymbolOf()!)!.Paths.Count);
    }

    // SPEC 8.8.3, 8.8.2 (the owner's O-1106 no. 7): a member inside the parent's conditional block serves the child path exactly where the Type's own
    // Constraints and the child's condition prove the block's condition (`own` a Constraint of the Type).
    [Theory]
    [InlineData("c7-together", "T", "T is i32", "")]
    [InlineData("c7-type-constraint", "T is Copy", "T is Equatable", "")]
    [InlineData("c7-control", "T", "T is Equatable", "UnprovenConstraint_Kd: Self is Tagged when T is Equatable | ...")]
    public void AParentBlocksMemberServesTheChildPathThatProvesItsCondition(string form, string slot, string child, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ParentBlockMember(slot, string.Empty, child) + "public func main() => ()\n", records);

    // The same reached through the child Contract from a generic caller (g7-call).
    [Fact]
    public void AParentBlocksMemberIsCalledThroughTheChildPath()
    {
        var program = ParentBlockMember("T is Copy", "    public init() => ()\n", "T is Equatable") +
            "func use<X is Tagged>(x: ref/X) -> i32\n    return x.name() + x.tag()\n" +
            "public func main()\n    let b = Box<i32>.init()\n    let n = use(b)\n    ()\n";
        CompilationTestHelper.AssertRecordsAtLines("g7-call", program, string.Empty);
    }

    // A computed Property in the parent's block follows the same rule as a function.
    [Theory]
    [InlineData("t7-computed-v", "T is Copy and Equatable", "")]
    [InlineData("t7-computed-i", "T is Equatable", "UnprovenConstraint_Kd: Self is Tagged when T is Equatable | ...")]
    public void AParentBlocksComputedPropertyServesTheChildPathThatProvesItsCondition(string form, string child, string records)
    {
        var program = "contract Sized\n    property size: i32 has get\ncontract Tagged: Sized\n    func tag(self: ref/Self) -> i32\nstruct Box<T>\n" +
            "    Self is Sized when T is Copy\n        public computed size: i32\n            get() => 7\n" +
            $"    Self is Tagged when {child}\n        public func tag(self: ref/Self) -> i32 => 1\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 8.8.3 (the owner's O-1106 no. 7): an associated-Type specification in the parent's block serves the parent's path alone, also where the child's
    // condition proves the block's (g7-assoc-child).
    [Fact]
    public void AParentBlocksAssociatedSpecificationServesTheParentsPathAlone()
    {
        const string Program = "contract Holder\n    associate Item\ncontract Bag: Holder\n    func size(self: ref/Self) -> i32\nstruct Box<T>\n" +
            "    Self is Holder when T is Copy\n        associate Holder.Item is T\n" +
            "    Self is Bag when T is Copy and Equatable\n        public func size(self: ref/Self) -> i32 => 1\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines("g7-assoc-child", Program, "AssociatedTypeInferenceFailed_Kd: Self is Bag when T is Copy and Equatable | ...");
    }

    [Theory]
    [InlineData("T is Copy", "T is Owned")]
    [InlineData("T is i32", "T is string")]
    public void DuplicateDirectDeclarationsAreRejectedRegardlessOfConditions(string a, string b)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\nstruct S<T>\n    Self is C when {a}\n    Self is C when {b}");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
    }

    [Fact]
    public void DifferentInheritedAssociatedBindingsAreRejectedAtDefinition()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    associate E\ncontract B: A\n    Self.(A).E is i32\ncontract C: A\n    Self.(A).E is string\nstruct S<T>\n    Self is B when T is Copy\n    Self is C when T is Owned");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.IncompatibleContractImplementation_Kd);
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void ConjoinedDirectContractsRetainDistinctRootEvidence(string second, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract A\n    associate E\ncontract B: A\n    Self.(A).E is i32\ncontract C: A\n    Self.(A).E is {second}\nstruct S\n    Self is B and C");
        Assert.Equal(valid, c.Bind().IsComplete);
        var identity = c.Binding.GetConformanceDefinition(Container(c, "S").TypeOf()!, Container(c, "A").SymbolOf()!)!;
        Assert.Equal(2, identity.Paths.Count);
        Assert.NotSame(identity.Paths[0].RootContract, identity.Paths[1].RootContract);
    }

    [Theory]
    [InlineData("struct")]
    [InlineData("enum")]
    public void InvalidConditionsAreCheckedEvenWithoutUses(string kind)
    {
        var source = $"contract C\n{kind} S<T>\n    Self is C when T is Missing" + (kind == "enum" ? "\n    None" : string.Empty);
        var c = CompilationTestHelper.ParseSuccess(source, "ConditionalPremise.kimi");
        Assert.False(c.Bind().IsComplete);
        // SPEC 23.1.2: an independent missing Name remains visible when its premise environment is invalid.
        var diagnostic = Assert.Single(CompilationTestHelper.BindingErrors(c), x => x.Code == nameof(DiagnosticCode.UnresolvedBinding_Kd));
        Assert.Equal("Missing", diagnostic.Text);
        Assert.Equal(source.IndexOf("Missing", StringComparison.Ordinal), diagnostic.Span.Start);
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void AssociatedProjectionRequiresAProvenConditionalPath(string argument, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    associate E is i32\nstruct S<T>\n    Self is C when T is Copy\nfunc use(x: S<{argument}>.(C).E) -> i32 => x");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("T is C, T.(C).E is Copy")]
    [InlineData("T.(C).E is Copy, T is C")]
    public void ConditionsCanDependOnAssociatedProjections(string conditions)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    associate E\ncontract D\nstruct V\n    Self is C\n    associate C.E is i32\nstruct S<T>\n    Self is D when {conditions}\nfunc use(x: S<V>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        Assert.Equal(ConstraintProof.Proven, c.Binding.ResolveConformance(use.Parameters[0].Type.TypeOf()!, Container(c, "D").SymbolOf()!, use, out _));
    }

    [Fact]
    public void DirectAndUnconditionalDeclarationsAreDuplicatesAfterFragmentMerging()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\nstruct S<T>\n    Self is C\nstruct S<T>\n    Self is C when T is Copy");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
    }

    [Fact]
    public void APrivateChildDoesNotNarrowAConditionalParentsAccess()
    {
        var c = CompilationTestHelper.ParseSuccess("public contract A\n    func f()\ncontract B: A\npublic struct S<T>\n    Self is B when T is Copy\n    internal func f() => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.IncompatibleContractImplementation_Kd);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CircularDeclarationsCannotVerifyOneAnother(bool reverse)
    {
        // A<T> is C needs B<A<T>> is D, which needs A<T> is C.
        var a = "struct A<T>\n    Self is C when T is Copy\n    associate C.E is B<A<T>>\n";
        var b = "struct B<T>\n    Self is D when T is C\n";
        var c = CompilationTestHelper.ParseSuccess("contract D\ncontract C\n    associate E is D\n" + (reverse ? b + a : a + b));
        Assert.False(c.Bind().IsComplete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FiniteEvidenceIsIndependentOfDeclarationOrder(bool reverse)
    {
        var a = "struct A<T>\n    Self is C when T is Copy\n    associate C.E is B<T>\n";
        var b = "struct B<T>\n    Self is C when T is Copy\n    associate C.E is Leaf\n";
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate E\nstruct Leaf\n" + (reverse ? b + a : a + b) + "func use(x: A<i32>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void AnInvalidAlternativeIsNotHiddenByASuccessfulPath()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\ncontract B: A\nstruct S<T>\n    Self is A when T is Copy\n    Self is B when T is Missing\nfunc use(x: S<i32>) => ()");
        Assert.False(c.Bind().IsComplete);
        var use = Function(c, "use");
        Assert.Equal(ConstraintProof.Error, c.Binding.ResolveConformance(use.Parameters[0].Type.TypeOf()!, Container(c, "A").SymbolOf()!, use, out var path));
        Assert.Null(path);
    }

    [Fact]
    public void OrdinaryConstraintsStillRestrictFormation()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\nstruct S<T is Copy>\n    Self is C when T is Owned\nfunc use(x: S<string>) => ()");
        Assert.False(c.Bind().IsComplete);
    }

    [Fact]
    public void RequirementPremisesAndConformanceConditionsAreCombined()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f<U is Copy>(x: U)\nstruct S<T>\n    Self is C when T is Owned\n    public func f<V is Copy>(x: V)\n        ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void ConditionalCopyOptInSatisfiesAConditionalRefinementOfCopy()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C: Copy\nstruct S<T>\n    Self is Copy when T is Copy\n    Self is C when T is Copy\n    let value: T\nfunc use(x: S<i32>, y: S<string>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(use.Parameters[0].Type.TypeOf()!, use));
        Assert.Equal(ConstraintProof.Refuted, c.Binding.ProveCopy(use.Parameters[1].Type.TypeOf()!, use));
    }

    [Fact]
    public void DuplicateConditionalCopyUsesTheSameIdentityRule()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S<T>\n    Self is Copy when T is Copy\n    Self is Copy when T is Owned");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
    }

    [Theory]
    [InlineData("s is owner", "i32", ConstraintProof.Proven)]
    [InlineData("s is ref", "i32", ConstraintProof.Refuted)]
    [InlineData("T is i32", "i32", ConstraintProof.Proven)]
    public void ConditionsAcceptEnclosingSemanticsAndTargetProjections(string condition, string argument, ConstraintProof expected)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\nstruct S<s/T>\n    Self is C when {condition}\nfunc use(x: S<{argument}>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        Assert.Equal(expected, c.Binding.ResolveConformance(use.Parameters[0].Type.TypeOf()!, Container(c, "C").SymbolOf()!, use, out _));
    }

    [Fact]
    public void TypeSubstitutionsAreComparedUnderTheOverlapConditions()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    associate E\ncontract B: A\n    Self.(A).E is i32\nstruct S<T>\n    Self is A when T is i32\n    Self is B when T is i32\n    associate A.E is T");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void AssociatedRequirementsUseDeclaredResultsUnderPathPremises()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate E\n    func read() -> E\nstruct S<T>\n    Self is C when T is Copy\n    public func read() -> i32 => 1");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void IdenticalTypeArgumentsDoNotShareProofBetweenConditionalAndOuterScopes()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\ncontract D\nstruct S<T>\n    Self is C when T is Copy\nstruct Outer<T>\n    Self is D when T is Copy\n    public func inspect(x: S<T>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var inspect = Function(c, "inspect");
        var type = inspect.Parameters[0].Type.TypeOf()!;
        var conditional = Container(c, "Outer").Members.OfType<SyntaxFormKoto>().Single();
        var contract = Container(c, "C").SymbolOf()!;
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(ConstraintProof.Proven, c.Binding.ResolveConformance(type, contract, conditional, out _));
            Assert.Equal(ConstraintProof.Unknown, c.Binding.ResolveConformance(type, contract, inspect, out _));
        }
    }

    [Fact]
    public void AConditionalTypeIdentityCanJustifyTheStorageCopyBridge()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate E\n    property item: E has get\nstruct S<T>\n    Self is C when T is i32\n    associate C.E is T\n    public var item: T");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var path = Assert.Single(c.Binding.GetConformanceDefinition(Container(c, "S").TypeOf()!, Container(c, "C").SymbolOf()!)!.Paths);
        Assert.Equal(PropertyWitnessKind.StorageCopy, Assert.Single(path.PropertyWitnesses).Kind);
    }

    // SPEC 8.6.4, 13.3.3, 13.4.1, 15.3.6 (PLAN G2335, G2324): a requirement call's use proves that its Self conforms, once every bound of the
    // body's regions is known, whichever operator makes the call: the last assignment bounds t's region by `n` too, so `T is Owned` holds
    // where n is static and is unproven where it is not, with one record at the operator.
    [Theory]
    [InlineData("let e = o == o")]
    [InlineData("let e = o != o")]
    [InlineData("let e = (o@ref, 1) == (o@ref, 1)")]
    [InlineData("let e = o < o")]
    [InlineData("let e = o + 1")]
    [InlineData("let e = -o")]
    public void AnOperatorsConformanceIsProvenAgainstTheBodysLastBound(string use)
    {
        var source = "struct Eq<T>\n    Self is Equatable when T is Owned\n        public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
            "    Self is Comparable when T is Owned\n        public func compare(self: ref/Self, other: ref/Self) -> i32 => 0\n" +
            "    Self is Addable<i32> when T is Owned\n        associate Addable<i32>.Output is i32\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 1\n" +
            "    Self is Negatable when T is Owned\n        associate Negatable.Output is i32\n        public func negated(self: ref/Self) -> i32 => 1\n" +
            "    public let v: T\n    public init(v: T) => self.v = v@move\n" +
            "func pick {origin q} (x: ref{q}/i32, y: Option<ref{q}/i32>) -> ref{q}/i32 => x\n" +
            "func k(p: ref{static}/i32, n: ref{static}/i32)\n    var b = p\n    let t = pick(p, .Some(b))\n    let o = Eq.init(t)\n    " + use + "\n    b = n\n";
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source));
        Assert.Equal("1*UnprovenConstraint_Kd", DiagnosticCorpus.RecordProfile(source.Replace("n: ref{static}/i32", "n: ref/i32", StringComparison.Ordinal)));
    }

    // SPEC 8.5.1, 8.8.2 (PLAN G695): a Contract clause naming the Contract's Self is read with the path's Self normalized in its
    // conformance scope, as the specification is, so under an identity condition `E is Option<Self>` agrees with
    // `associate K.E is Option<Self>`; Option<i32> does not. `T is Copy` is the control.
    [Theory]
    [InlineData("T is Option<i32>", "Option<Self>", "clean")]
    [InlineData("T is Copy", "Option<Self>", "clean")]
    [InlineData("T is Option<i32>", "Option<i32>", "1*InvalidAssociatedType_Kd")]
    public void AContractClauseNamingSelfIsReadUnderTheConditionsIdentity(string condition, string associated, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("contract K\n    associate E\n    E is Option<Self>\n    func get(self: ref/Self) -> i32\nstruct S<T>\n    Self is K when " + condition + "\n        associate K.E is " + associated + "\n    public func get(self: ref/Self) -> i32 => 1\n"));

    // SPEC 8.8.1, 8.8.2, 9.7.1 (PLAN G2607): a block's scope names no Contract reference, so under `Self is G<B>.K when ...` the T of its
    // headers, its bodies and its premise is G's own: the member that takes K's T takes a B, another returns G's T, and B's Copy copies no T.
    [Theory]
    [InlineData("T is Copy", "B", "T", "clean")]
    [InlineData("T is Copy", "T", "T", "1*MissingContractImplementation_Kd")]
    [InlineData("T is Copy", "B", "B", "1*TypeMismatch_Kd")]
    [InlineData("T is J", "B", "T", "1*TransferRequired_Kd")]
    public void AConditionalBlockReadsItsOwnTypesUnderABoundReference(string condition, string input, string output, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("contract J\nstruct B\n    Self is Copy\nstruct G<T>\n    Self is G<B>.K when " + condition + "\n        public func r(self: ref/Self, x: " + input + ") -> i32 => 1\n        public func h(self: ref/Self) -> " + output + " => self.y\n    public let y: T\n    public init(y: T) => self.y = y@move\n    public contract K\n        func r(self: ref/Self, x: T) -> i32\n"));

    [Theory]
    [InlineData("C")]
    [InlineData("Copy")]
    public void ChangedConditionsInvalidateEarlierSuccessfulAndFailedQueries(string contractName)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\nstruct S<T>\n    Self is {contractName} when T is Copy\nfunc use(x: S<string>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var syntax = Container(c, "S").Members.OfType<SyntaxFormKoto>().Single();
        var original = ((IsKoto)((SyntaxFormKoto)syntax.Operands[1]).Operands[0]).Right;
        var fragment = CompilationTestHelper.ParseSuccess("struct R<T>\n    Self is Copy when T is Owned");
        var replacement = ((IsKoto)((SyntaxFormKoto)Container(fragment, "R").Members.OfType<SyntaxFormKoto>().Single().Operands[1]).Operands[0]).Right;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        var parent = original.Parent!;
        var use = Function(c, "use");
        var type = use.Parameters[0].Type.TypeOf()!;
        var contract = contractName == "Copy" ? c.Binding.Library.Copy : Container(c, "C").SymbolOf()!;
        Assert.Equal(ConstraintProof.Refuted, c.Binding.ResolveConformance(type, contract, use, out _));
        Assert.True(KotoHelper.Replace(parent, original, replacement));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Equal(ConstraintProof.Proven, c.Binding.ResolveConformance(type, contract, use, out _));
        Assert.True(KotoHelper.Replace(parent, replacement, original));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Equal(ConstraintProof.Refuted, c.Binding.ResolveConformance(type, contract, use, out _));
    }

    [Theory]
    [InlineData("i32", ConstraintProof.Proven)]
    [InlineData("string", ConstraintProof.Refuted)]
    public void GenericEnumsUseTheSameConditionalConformanceValidation(string argument, ConstraintProof expected)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    func f()\nenum S<T>\n    Self is C when T is Copy\n    None\n    Some(T)\n    public func f() => ()\nfunc use(x: S<{argument}>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        Assert.Equal(expected, c.Binding.ResolveConformance(use.Parameters[0].Type.TypeOf()!, Container(c, "C").SymbolOf()!, use, out _));
    }

    [Fact]
    public void DisjointEvidenceMayRetainDifferentAssociatedBindings()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    associate E\ncontract B: A\n    Self.(A).E is i32\ncontract C: A\n    Self.(A).E is string\nstruct S<T>\n    Self is B when T is i32\n    Self is C when T is string\nfunc use(x: S<i32>, y: S<string>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        var a = Container(c, "A").SymbolOf()!;
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(ConstraintProof.Proven, c.Binding.ResolveConformance(use.Parameters[i].Type.TypeOf()!, a, use, out var path));
            Assert.Equal(i == 0 ? "i32" : "string", Assert.Single(path!.AssociatedTypes).Value.Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RebindingInvalidatesAndRestoresEvidence(bool condition)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f()\nstruct S<T>\n    Self is C when T is Copy\n    public func f() => ()\nfunc use(x: S<i32>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = Function(c, "use");
        var contract = Container(c, "C").SymbolOf()!;
        var type = use.Parameters[0].Type.TypeOf()!;
        var identity = c.Binding.GetConformanceDefinition(type, contract)!;
        var path = Assert.Single(identity.Paths);
        var fragment = CompilationTestHelper.ParseSuccess("contract C\nstruct Replacement<T>\n    Self is C when T is Missing\n    private func f() => ()");
        Koto original = condition ? ((IsKoto)path.Premises!.Operands[0]).Right : Function(c, "f", implementation: true);
        Koto replacement = condition
            ? ((IsKoto)((SyntaxFormKoto)KotoTree.Walk(fragment.Kotonoha.RootKoto).OfType<SyntaxFormKoto>().First(x => x.Akind == KotoKind.ConditionalConformance && x.Parent is DeclarationContainerKoto).Operands[1]).Operands[0]).Right
            : Function(fragment, "f");
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        var parent = original.Parent!;
        Assert.True(KotoHelper.Replace(parent, original, replacement));
        Assert.False(c.Binding.Bind(BindingMode.Final).IsComplete);
        Assert.False(identity.IsVerified);
        Assert.Equal(ConstraintProof.Error, c.Binding.ResolveConformance(type, contract, use, out _));
        Assert.True(KotoHelper.Replace(parent, replacement, original));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Same(identity, c.Binding.GetConformanceDefinition(type, contract));
        Assert.Same(path, Assert.Single(identity.Paths));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(512)]
    public void WarmBindingReusesConditionalPathsWithoutAllocations(int count)
    {
        var source = new System.Text.StringBuilder("contract A\n    associate E is i32\n    property item: E has get\ncontract B: A\n");
        for (var i = 0; i < count; i++)
        {
            source.Append("struct S").Append(i).Append("<T>\n    Self is A when T is Copy\n    Self is B when T is Owned\n    public var item: i32\n");
        }

        var c = CompilationTestHelper.ParseSuccess(source.ToString());
        Assert.True(c.Bind().IsComplete, Describe(c));
        var allocated = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.Equal(0, allocated);
    }

    [Theory]
    [InlineData("struct", "PrimitiveInteger", false, DiagnosticCode.ClosedContractConformance_Kd)]
    [InlineData("struct", "PrimitiveInteger", true, DiagnosticCode.ClosedContractConformance_Kd)]
    [InlineData("enum", "PrimitiveInteger", false, DiagnosticCode.ClosedContractConformance_Kd)]
    [InlineData("enum", "PrimitiveInteger", true, DiagnosticCode.ClosedContractConformance_Kd)]
    [InlineData("struct", "ObjectPayload", false, DiagnosticCode.InvalidSelfClause_Kd)]
    [InlineData("struct", "ObjectPayload", true, DiagnosticCode.InvalidSelfClause_Kd)]
    [InlineData("enum", "ObjectPayload", false, DiagnosticCode.InvalidSelfClause_Kd)]
    [InlineData("enum", "ObjectPayload", true, DiagnosticCode.InvalidSelfClause_Kd)]
    [InlineData("struct", "Sealed", false, DiagnosticCode.InvalidConstraint_Kd)]
    [InlineData("struct", "Sealed", true, DiagnosticCode.InvalidConstraint_Kd)]
    [InlineData("enum", "Sealed", false, DiagnosticCode.InvalidConstraint_Kd)]
    [InlineData("enum", "Sealed", true, DiagnosticCode.InvalidConstraint_Kd)]
    public void IntrinsicSelfClausesReportOneErrorAtTheClause(string kind, string contract, bool conditional, DiagnosticCode expected)
    {
        var clause = $"Self is {contract}";
        var condition = conditional ? " when T is Copy" : string.Empty;
        var source = $"{kind} S<T>\n    {clause}{condition}" + (kind == "enum" ? "\n    None" : string.Empty);
        var c = CompilationTestHelper.ParseSuccess(source, "IntrinsicSelf.kimi");
        Assert.False(c.Bind().IsComplete);
        var diagnostic = Assert.Single(CompilationTestHelper.BindingErrors(c));
        Assert.Equal(expected.ToString(), diagnostic.Code);
        Assert.Equal(clause, diagnostic.Text);
        Assert.Equal(source.IndexOf(clause, StringComparison.Ordinal), diagnostic.Span.Start);
    }

    // R7-E2 E2-5a (B's O8, M1; labelled from SPEC first): a Self clause whose conjunction names a closed Contract and ObjectPayload fails
    // two independent requirements, 8.7 (a closed Contract's conforming Types are fixed) and 8.7.1 (ObjectPayload is decided by the
    // Type's structure), so each is its own record at the clause (SPEC 23.1.2; dev kept the first only); either order is the same rule.
    // Twins: either conjunct beside a Contract the struct may declare gives its one record.
    [Theory]
    [InlineData("m1r", "struct S\n    Self is PrimitiveInteger and ObjectPayload", "ClosedContractConformance_Kd: Self is PrimitiveInteger and ObjectPayload | InvalidSelfClause_Kd: Self is PrimitiveInteger and ObjectPayload")]
    [InlineData("m1s", "struct S\n    Self is ObjectPayload and PrimitiveInteger", "ClosedContractConformance_Kd: Self is ObjectPayload and PrimitiveInteger | InvalidSelfClause_Kd: Self is ObjectPayload and PrimitiveInteger")]
    [InlineData("m1rt", "contract Marker\nstruct S\n    Self is PrimitiveInteger and Marker", "ClosedContractConformance_Kd: Self is PrimitiveInteger and Marker")]
    [InlineData("m1st", "contract Marker\nstruct S\n    Self is ObjectPayload and Marker", "InvalidSelfClause_Kd: Self is ObjectPayload and Marker")]
    public void AClauseFailingTwoIntrinsicRequirementsKeepsBothRecords(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", records);

    // R7-E2 E2-5a (B's O8, the touched path's allocation row): the clause's two problems are the report's kept rows, so a warm rebind of
    // the rejected program allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AClauseWithTwoRecordsRebindsWithoutAllocation()
    {
        var c = MinimalEmissionTest.Analyze("struct S\n    Self is PrimitiveInteger and ObjectPayload\npublic func main() => ()");
        var rejected = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => rejected &= !c.Bind().IsComplete));
        Assert.True(rejected);
        Assert.Equal(2, c.Binding.Issues.Count);
    }

    // R7-E2 E2-5a (probe c4, labelled from SPEC 8.7 and 23.1.2 first): each closed-Contract clause is its own failed requirement, and the
    // clause's unsatisfied use rests on its own rejected registration, which it reads: no UnsatisfiedConstraint_Kd beside them. A regression
    // row for the records E2-5's first prototype published at each clause.
    [Theory]
    [InlineData("c4", "struct S\n    Self is PrimitiveInteger\n    Self is PrimitiveInteger", "ClosedContractConformance_Kd: Self is PrimitiveInteger")]
    public void ARepeatedClosedClauseAddsNoUnsatisfiedRecord(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", records);

    // PLAN G949 S1-b1 (the review's N1; DECISIONS BU-220) guarded a conditional block's declaring path after an edit that keeps its
    // clause's key but registers the conformance no more: the clause's subject `Self` made `T`. Under SPEC Appendix F (normative) that
    // program is invalid syntax: F.6.2's ConditionalConformance is `"Self" "is" ContractReference "when" ConformanceConditions` and SPEC
    // 8.8.1 lets a generic struct or enum declare `Self is C when P`, so `T is K when T is Copy` is Parsing's ExpectedSyntax_Kd at its
    // subject (PB3). An F.6.2 head in a generic Type registers unless its key changes, so the registration path S1-b1 guarded is
    // unreachable through valid syntax; S1-b1's rule (the block's path is the one registered in this pass) stands. The row states the
    // SPEC verdict on the program it edited (F's ruling 182).
    [Fact]
    public void ASubjectOtherThanSelfCannotUnregisterAConditionalConformance()
    {
        const string Edited = "contract K\n    associate E\n    func get(self: ref/Self) -> i32\nstruct S<T>\n    T is K when T is Copy\n        associate K.E is i32\n    public func get(self: ref/Self) -> i32 => 1\n";
        var record = Assert.Single(TestDiagnostics.Of(CompilationTestHelper.Parse(Edited, "Hello.kimi"), "Hello.kimi"));
        Assert.Equal(nameof(DiagnosticCode.ExpectedSyntax_Kd), record.Code);
        Assert.Contains("Self as a conditional conformance's subject", record.Message, StringComparison.Ordinal);
        Assert.Equal(Edited.IndexOf("T is K", StringComparison.Ordinal), record.Span.Start);
        Assert.Equal(1, record.Span.Length);
    }

    // SPEC 8.3.2, 8.6.1, 8.8.2 (PLAN G2658; `rp-inst/p/{or,fo}-*`): several conformances of a Type may name one Contract reference, each under its own
    // condition, and all of them answer whether the Type has it, whatever their order: one whose condition holds proves it, one whose reference or
    // condition is undecided leaves it open, and it is refuted where each is. The first alone answered.
    [Theory]
    [InlineData("a call", "func u(d: ref/D<i32, i32, i32, i32>) -> i32 => go(d, 5)\n", "")]
    [InlineData("an item", "func u() -> i32\n    let n: D<i32, i32, i32, i32>.(P<i32>).Item = 7\n    return n\n", "")]
    [InlineData("a negation", "func u(d: ref/D<i32, i32, i32, i32>) -> i32 => no(d)\n", "NoApplicableOverload_Kd no(d)")]
    [InlineData("a definition whose instance has both references one", "func u<X, Y>(d: ref/D<i32, X, Y, i32>, y: ref/Y) -> i32 => go(d, y)\n", "")]
    [InlineData("undecided, a negation", "func u<Y>(d: ref/D<i32, i32, Y, i32>) -> i32 => no(d)\n", "UnprovenConstraint_Kd no(d)")]
    [InlineData("undecided, an overload", "func u<Y>(d: ref/D<i32, i32, Y, i32>, n: i32) -> i32 => k(d, n)\n", "AmbiguousBinding_Kd k(d, n)")]
    [InlineData("another reference, a negation", "func u(d: ref/D<i32, i32, bool, i32>) -> i32 => no(d)\n", "")]
    [InlineData("no condition holds, a negation", "func u(d: ref/D<f64, i32, i32, i32>) -> i32 => no(d)\n", "")]
    public void EveryConformanceThatMayNameAReferenceAnswers(string form, string use, string records)
    {
        foreach (var clauses in new[] { "AB", "BA", "AEB", "ABE", "BAE", "BEA", "EAB", "EBA" })
        {
            OriginRelationDiagnosticTest.AssertRecords($"{form} {clauses}", EveryWay(clauses) + use, records, null);
        }
    }

    // The same (`fo-day-und-i`): a conformance without a condition whose reference a parameter decides, beside one that is refuted.
    [Theory]
    [InlineData("U", "UnprovenConstraint_Kd no(d)")]
    [InlineData("i32", "NoApplicableOverload_Kd no(d)")]
    [InlineData("bool", "")]
    public void AnUndecidedReferenceIsNotRuledOutBesideARefutedOne(string argument, string records)
    {
        foreach (var clauses in new[] { "    Self is A<i32> when T is string\n    Self is P<U>\n", "    Self is P<U>\n    Self is A<i32> when T is string\n" })
        {
            var source = $"contract P<U>\ncontract A<U>: P<U>\nstruct S<T, U>\n{clauses}    public init() => ()\nfunc no<V is not P<i32>>(x: ref/V) -> i32\n    return 4\n" +
                $"func h{(argument == "U" ? "<U>" : string.Empty)}(d: ref/S<i32, {argument}>) -> i32 => no(d)\n";
            OriginRelationDiagnosticTest.AssertRecords(argument + clauses, source, records, null);
        }
    }

    // SPEC 8.9.2, 8.11.3 (PLAN G2658): what runs is the member of the conformance that holds, `B`'s, also where an instance alone makes the references one
    // (`show`: InternalInvariant_Kd before), and the overload whose Constraint it proves (2 for 1 before).
    [Theory]
    [InlineData("AB")]
    [InlineData("BA")]
    public void TheConformanceThatHoldsRuns(string clauses)
    {
        const string Uses = "func show<X, Y>(d: ref/D<i32, X, Y, i32>, y: ref/Y) -> i32 => go(d, y)\nlet d = D<i32, i32, i32, i32>.init()\nlet n: i32 = 5\n" +
            "Console.writeLine(\"\\(go(d@ref, 5)) \\(show(d@ref, 5)) \\(k(d@ref, n))\")\n";
        ScalarEmissionTest.EmitFixture("ConformanceThatHolds" + clauses, EveryWay(clauses) + Uses, "2 2 1\n");
    }

    // PLAN G2658: a question asks each of n conformances whether it names the reference a bounded number of times: proven by the last alone, refuted by
    // each, and undecided.
    [Theory]
    [InlineData("i32", "i32", "is")]
    [InlineData("bool", "i32", "is not")]
    [InlineData("i32", "bool", "is not")]
    public void AQuestionAsksEachConformanceABoundedNumberOfTimes(string condition, string argument, string relation)
    {
        var (eight, sixteen, thirtyTwo) = (Work(8), Work(16), Work(32));
        Assert.InRange(eight, 8, 64);
        Assert.InRange(sixteen, 0, (2 * eight) + 8);
        Assert.InRange(thirtyTwo, 0, (2 * sixteen) + 8);

        int Work(int count) => Asked(count, true) - Asked(count, false);

        int Asked(int count, bool asks)
        {
            var c = MinimalEmissionTest.Analyze("contract P<U>\n" + string.Concat(Enumerable.Range(0, count).Select(static i => $"contract A{i}<U>: P<U>\n")) +
                $"struct D<T, {string.Join(", ", Enumerable.Range(0, count).Select(static i => $"X{i}"))}>\n" +
                string.Concat(Enumerable.Range(0, count).Select(i => $"    Self is A{i}<X{i}> when T is {(i == count - 1 ? "i32" : "string")}\n")) +
                $"    public init() => ()\nfunc ask<V {relation} P<i32>>(x: ref/V) -> i32\n    return 0\n" +
                $"func u(d: ref/D<{condition}, {string.Join(", ", Enumerable.Repeat(argument, count))}>) -> i32 => {(asks ? "ask(d)" : "0")}\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, Describe(c));
            return c.Binding.ReferenceWork;
        }
    }

    // SPEC 8.7.1, 8.8.1, 8.3.3 Finality (PLAN G3460): Note's Copy asks `Tagged<Leaf> is Marker`, which asks `Leaf is Copy`, a judgment not made yet: that answer is
    // of one evaluation of Note's Copy, and the next one, made once Leaf's stands, asks again. So too where two judgments ask it (`two`).
    [Theory]
    [InlineData("one", "Log<Note<Tagged<Leaf>>>")]
    [InlineData("two", "Log<(Note<Tagged<Leaf>>, Twin<Tagged<Leaf>>)>")]
    public void AnAnswerOverAJudgmentNotMadeYetIsAskedAgain(string form, string type)
    {
        var program = "contract Marker\ncontract K\nstruct Leaf\n    Self is Copy\n    public let n: i32\nstruct Tagged<V>\n    Self is Marker when V is Copy\n" +
            "struct Note<U>\n    Self is Copy when U is Marker\nstruct Twin<U>\n    Self is Copy when U is Marker\nstruct Log<X>\n    Self is K when X is Copy\n" +
            $"func need<T is K>(t: ref/T)\n    ()\nfunc use(t: ref/{type}) => need(t)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("struct Leaf\n    Self is Copy\n", "struct Leaf\n", StringComparison.Ordinal), $"NoApplicableOverload_Kd: func use(t: ref/{type}) => need(t)");
    }

    // SPEC 8.2.3, 8.6.2, 8.3.3 (PLAN G3460): Heir's premise on its own inherited X makes the identity classes of Heir's premises ask whether Heir is C, so its base clauses are
    // asked while those classes form, where `U is K` is not seen (U is K as T's Item alone). That answer is of the forming alone: Heir is E by the same clauses, asked
    // again once the classes stand. Without the premise that T's Item is K they fail.
    [Fact]
    public void AnAnswerMadeWhileTheClassesFormIsAskedAgain()
    {
        const string Item = "    T.(Has).Item is U\n", Known = "    T.(Has).Item is K\n";
        const string Head = "contract K\ncontract J\ncontract K1\ncontract K2\ncontract E\ncontract Z\ncontract Has\n    associate Item\ncontract C\n    associate X\ncontract Q\n    associate Y is Z\n" +
            "struct W<A>\n    Self is K1 when A is K\n    Self is K2 when A is K\n    Self is J when A is K\nstruct Hold<A>\n    Self is Z when A is E\n" +
            "open struct Base<V is K1 and K2>\n    Self is E\n    Self is C\n    associate C.X is V\n";
        const string Asker = "struct S<T is Has, U>\n" + Item + Known + "    Self is Q\n    associate Q.Y is Hold<Heir<T, U>>\n", Main = "public func main() => ()\n";
        const string Heir = "struct Heir<T is Has, U>: Base<W<U>>\n" + Item + Known + "    Heir<T, U>.(C).X is J\n";
        CompilationTestHelper.AssertRecordsAtLines("asker first", Head + Asker + Heir + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines("heir first", Head + Heir + Asker + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines("not K", Head + Asker + Heir.Replace(Known, string.Empty, StringComparison.Ordinal) + Main, "UnprovenConstraint_Kd: struct Heir<T is Has, U>: Base<W<U>> | UnprovenConstraint_Kd: Heir<T, U>.(C).X is J");
    }

    // SPEC 8.2.3, 8.3.2 (PLAN G3460): below a reading that forms (S's premise on Heir's inherited X), a proof reads the written facts alone: there `W<Option<T>> is K2` is
    // Refuted. Outside, Heir's premise, read as `Option<T> is K`, contradicts that, an Error. Two questions, so neither answers the other: 4 proofs fewer where one did.
    [Fact]
    public void AProofBelowAReadingIsAQuestionOfItsOwn()
    {
        const string Program = "contract K\ncontract J\ncontract K2\ncontract Has\n    associate Item\ncontract C\n    associate X\ncontract Q\n    associate Y is J\nstruct Box<T>\n    Self is Has\n    associate Has.Item is Option<T>\n" +
            "struct W<A>\n    Self is K2 when A is K\n    Self is J when A is K\nstruct S<U>\n    Heir<U>.(C).X is J\n    Self is Q\n    associate Q.Y is Heir<U>.(C).X\n" +
            "struct Heir<T>: Base<W<Option<T>>>\n    Box<T>.(Has).Item is K\nopen struct Base<V is K2>\n    Self is C\n    associate C.X is V\npublic func main() => ()\n";
        Assert.Equal(47, MinimalEmissionTest.Analyze(Program).Binding.RequestProofWork);
        CompilationTestHelper.AssertRecordsAtLines("premise", Program, "InvalidConstraint_Kd: struct Heir<T>: Base<W<Option<T>>> | UnprovenConstraint_Kd: Self is Q");
    }

    // SPEC 8.8.2, 15.3.4: the condition of a conformance that declares an Origin is asked at that Origin: the conformance's own Block proves it from the same premise,
    // at no other Origin, and each call of its members asks the premise again.
    [Theory]
    [InlineData("U is K<Cur{p}>", "return Fs.at(o, y)", "")]
    [InlineData("U is K<Cur{p}>", "return Fs.at(o, z)", "UnprovenConstraint_Kd 13:20")]
    [InlineData("U is K<Cur{z}>", "return Fs.at(o, y)", "UnprovenConstraint_Kd 13:20")]
    [InlineData("U is K<Cur{p}>", "return o.use(y)", "")]
    [InlineData("U is K<Cur{p}>", "return o.use(z)", "UnprovenOriginRelation_Kd 13:26")]
    [InlineData("U", "return o.use(y)", "UnprovenConstraint_Kd 13:20")]
    public void AConditionIsAskedAtTheConformancesOrigin(string slot, string body, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("contract K<X>\nstruct Cur {origin at}\n    public let item: ref{at}/i32\nstruct Fs\n    public func at<X is K<Cur{y}>>(x: ref/X, y: ref/i32) -> i32\n        return 0\nstruct Q<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n    Self is K<Cur{origin p}> when T is K<Cur{p}>\n        public func use(self: ref/Self, y: ref{p}/i32) -> i32 => Fs.at(self.t@ref, y)\n        public func m<" + slot + ">(self: ref/Self, o: ref/Q<U>, y: ref{p}/i32, z: ref/i32) -> i32\n            " + body + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ').Take(2)))));

    // The parent Contract's member in its block under `T is Copy`, the child's under `child`; `slot` is the Type's slot, `own` its own lines.
    private static string ParentBlockMember(string slot, string own, string child)
        => $"contract Named\n    func name(self: ref/Self) -> i32\ncontract Tagged: Named\n    func tag(self: ref/Self) -> i32\nstruct Box<{slot}>\n" + own +
            "    Self is Named when T is Copy\n        public func name(self: ref/Self) -> i32 => 5\n" +
            $"    Self is Tagged when {child}\n        public func tag(self: ref/Self) -> i32 => 1\n";

    // D has `P<X>` by A where T is string, `P<Y>` by B where T is i32 and `P<Z>` by E where T is bool, in the order of `clauses`; X's member gives 1, Y's 2, Z's 3.
    private static string EveryWay(string clauses)
        => "contract P<U>\n    associate Item\n    func get(self: ref/Self, u: ref/U) -> i32\ncontract A<U>: P<U>\ncontract B<U>: P<U>\ncontract E<U>: P<U>\nstruct D<T, X, Y, Z>\n" +
            string.Concat(clauses.Select(static x => $"    Self is {(x == 'A' ? "A<X> when T is string" : x == 'B' ? "B<Y> when T is i32" : "E<Z> when T is bool")}\n")) +
            $"    associate P<X>.Item is i32\n    associate P<Y>.Item is i32\n{(clauses.Contains('E', StringComparison.Ordinal) ? "    associate P<Z>.Item is i32\n" : string.Empty)}    public init() => ()\n" +
            "    public func get(self: ref/Self, u: ref/X) -> i32 => 1\n    public func get(self: ref/Self, u: ref/Y) -> i32 => 2\n    public func get(self: ref/Self, u: ref/Z) -> i32 => 3\n" +
            "func go<V is P<U>, U>(x: ref/V, u: ref/U) -> i32\n    return x.get(u)\nfunc no<V is not P<i32>>(x: ref/V) -> i32\n    return 4\n" +
            "func k<V is P<i32>>(x: ref/V, u: i32) -> i32\n    return 1\nfunc k<V is not P<i32>, W>(x: ref/V, u: W) -> i32\n    return 9\n";

    private static string PairBinders(int count) => string.Concat(Enumerable.Range(0, count).Select(static i => $"x{i}/X{i}, "));

    private static string PairClauses(int count, string admitted) => string.Concat(Enumerable.Range(0, count).Select(i => $"    x{i} is {admitted}\n"));

    // A contract over `others` unrelated pairs and `t/W`, conformed to by `Cx<.., u/V>` with `own` unrelated pairs, each of the Semantics `mixing`,
    // whose `y` stores `u`'s slot below `z` (PLAN G2957).
    private static string NumberedBinders(int others, int own, string mixing, string admitted, string required, string written, string value)
        => "struct Fz<T> {origin z}\n    public let v: Option<ref{z}/T>\n    public init(v: Option<ref{z}/T>) => self.v = v\n" +
            $"contract Sh<{PairBinders(others)}t/W>\n{PairClauses(others, mixing)}" +
            $"    func sh {{origin q}} (self: ref/Self, y: Fz<t{{q}}/i32>, d: ref{{q}}/i32) -> {required}\n        t is {admitted}\n" +
            $"struct Cx<{PairBinders(own)}u/V>\n{PairClauses(own, mixing)}    u is {admitted}\n    Self is Sh<{string.Concat(Enumerable.Repeat("i32, ", others))}u/V>\n" +
            $"    public func sh {{origin q}} (self: ref/Self, y: Fz<u{{q}}/i32>, d: ref{{q}}/i32) -> {written}\n        return {value}\n";

    // The records of a conformance whose method declares the pair binders, asserted to be those of the same one whose contract and Type declare
    // them (PLAN G2957): where a binder is declared changes no verdict.
    private static string ProfileOfEitherBinder(string source)
    {
        var profile = DiagnosticCorpus.RecordProfile(source);
        var at = source.IndexOf("put<", StringComparison.Ordinal) + 3;
        var binders = source[at..(source.IndexOf('>', at) + 1)];
        var clauses = string.Concat(source.Split('\n').Where(static x => x.StartsWith("        ", StringComparison.Ordinal) && x.Contains(" is ", StringComparison.Ordinal)).Distinct().Select(static x => x[4..] + "\n"));
        Assert.Equal(profile, DiagnosticCorpus.RecordProfile(source.Replace("put" + binders, "put", StringComparison.Ordinal)
            .Replace("contract M\n", $"contract M{binders}\n", StringComparison.Ordinal)
            .Replace("struct H\n    Self is M\n", $"struct H{binders}\n{clauses}    Self is M{binders}\n", StringComparison.Ordinal)));
        return profile;
    }

    private static string PathsOverANestedSignature(string input, string taken, string read)
        => $$"""
            contract Base
                associate A
            contract L: Base
                func make(self: ref/Self) -> Self.A
            contract R: Base
                func take(self: ref/Self, v: Self.A) -> i64
            struct Fake
                public let x: i64
                public init(x: i64) => self.x = x
            struct Held
                public let r: ref{static}/i32
                public init(r: ref{static}/i32) => self.r = r
            struct P<E is string or (({{input}}) -> i32) -> i32, D>
                public init() => ()
                Self is L when E is (D) -> i32
                    associate Base.A is Fake
                    public func make(self: ref/Self) -> Fake => Fake.init(4096)
                Self is R when D is Owned
                    associate Base.A is {{taken}}
                    public func take(self: ref/Self, v: {{taken}}) -> i64 => {{read}}
            func go<T is L and R>(t: ref/T) -> i64
                return t.take(t.make())
            let p = P<(({{input}}) -> i32) -> i32, ({{input}}) -> i32>.init()
            Console.writeLine("\(go(p))")
            """;

    // Two Contracts, each with two paths of S whose references meet where T is V: one under `left`, one under `first`, then under `second`.
    private static string TwoPairs(string left, string first, string second)
        => "contract K\n    associate E\ncontract Ei: K\n    Self.(K).E is i32\ncontract Es: K\n    Self.(K).E is string\n" +
            string.Concat(Enumerable.Range(1, 2).Select(static x => $"contract P{x}<U>\n    func f{x}(self: ref/Self, u: ref/U) -> i32\ncontract A{x}<U>: P{x}<U>\ncontract B{x}<U>: P{x}<U>\n")) +
            "struct S<T, V, W>\n    var value: i32\n" +
            string.Concat(new[] { first, second }.Select((right, x) => $"    Self is A{x + 1}<T> when {left}\n        public func f{x + 1}(self: ref/Self, u: ref/T) -> i32 => 1\n" +
                $"    Self is B{x + 1}<V> when {right}\n        public func f{x + 1}(self: ref/Self, u: ref/V) -> i32 => 2\n")) + "public func main() => ()\n";

    // The scopes that ContractAgreement's pool holds (scopePool), or lends still (lentScopes).
    private static int PairScopes(Compilation c, string field)
        => typeof(Binding).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding) switch { System.Collections.ICollection pool => pool.Count, int lent => lent, _ => -1 };

    private static DeclarationContainerKoto Container(Compilation c, string name) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<DeclarationContainerKoto>().Single(x => x.Name == name);

    private static FunctionKoto Function(Compilation c, string name) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == name);

    private static FunctionKoto Function(Compilation c, string name, bool implementation) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == name && x.IsRequirement != implementation);

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
