// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 8.11.3, 15.6.4 (the adopted proposal Abstract Calls Reach by Paths): a call whose callee is abstract reaches what a concrete
// call reaches, the Places reachable by path from its inputs in their modes, and its result keeps the Loans of 15.6.4; no Origin of
// an input lets it reach another Loan, and nothing relates two calls.
public class AbstractCallReachTest
{
    private const string Source = "contract Source\n    associate Item\n    func take(self: uniq/Self) -> Option<Self.Item>\n";

    private const string Main = "public func main() => ()\n";

    private const string Counter = "struct Counter\n    Self is Iterator\n    associate Iterator.Item is i32\n    var value: i32\n    var limit: i32\n" +
        "    public init(value: i32, limit: i32)\n        self.value = value\n        self.limit = limit\n" +
        "    public func next(self: uniq/Self) -> Option<i32>\n        if self.value == self.limit => return .None\n        self.value += 1\n        return .Some(self.value)\n";

    private const string Native = "contract Take\n    associate Item\n    func take(self: uniq/Self) -> Option<Self.Item>\n" + Counter +
        "struct Merge<J is Iterator>\n    Self is Take\n    associate Take.Item is J.Item\n    var left: J\n    var right: J\n" +
        "    public init(left: J, right: J)\n        self.left = left@move\n        self.right = right@move\n" +
        "    public func take(self: uniq/Self) -> Option<J.Item>\n        match self.left.next()\n            .Some(let item) => return .Some(item@move)\n            .None => return self.right.next()\n" +
        "func takeTwo<S is Take>(source: uniq/S) -> (Option<S.Item>, Option<S.Item>)\n    let first = source.take()\n    let second = source.take()\n    return (first@move, second@move)\n" +
        "func zip<I is Iterator>(left: uniq/I, right: uniq/I) -> (Option<I.Item>, Option<I.Item>)\n    let a = right.next()\n    let b = left.next()\n    return (a@move, b@move)\n" +
        "func value(item: Option<i32>) -> i32\n    match item\n        .Some(let n) => return n\n        .None => return 0\n" +
        "var merge = Merge<Counter>.init(Counter.init(0, 1), Counter.init(10, 12))\nlet taken = takeTwo(merge@uniq)\n" +
        "require value(taken.0) == 1 and value(taken.1) == 11 else => $abort(\"takeTwo\")\n" +
        "var left = Counter.init(0, 2)\nvar right = Counter.init(20, 22)\nlet zipped = zip(left@uniq, right@uniq)\n" +
        "require value(zipped.0) == 21 and value(zipped.1) == 1 else => $abort(\"zip\")\nConsole.writeLine(\"reach by paths\")\n";

    // An Opener's items keep a Loan of the values it starts from; Concrete is its conformance over ArrayUniqIterator.
    private const string Opener = "contract Opener\n    associate Iter{origin o} is Iterator for uniq{o}/Array<i32>\n" +
        "    func start(values: uniq/Array<i32>) -> Self.Iter{values}\nstruct Concrete\n    Self is Opener\n" +
        "    associate Opener.Iter{origin o} is ArrayUniqIterator<i32>{o}\n" +
        "    public func start(values: uniq/Array<i32>) -> ArrayUniqIterator<i32>{values} => values.iterateUniq()\n" +
        "func inspect<T>(value: ref/T) => ()\n";

    // The generic programs of the rows below, after Source.
    private const string TakeTwo = "func takeTwo<S is Source>(source: uniq/S) -> (Option<S.Item>, Option<S.Item>)\n    let first = source.take()\n    let second = source.take()\n    return (first@move, second@move)\n";

    private const string Tupled = "func tupled<S is Source>(source: uniq/S) -> i32\n    let pair = (source.take(), 1)\n    let second = source.take()\n    _ = pair@move\n    _ = second@move\n    return 0\n";

    private const string Through = "func through<S is Source>(source: uniq/S) -> (Option<S.Item>, Option<S.Item>)\n    let first = source.take()\n    let second = Helpers.again(source)\n    return (first@move, second@move)\ngroup Helpers\n    public func again<T is Source>(value: uniq/T) -> Option<T.Item>\n        return value.take()\n";

    private const string NextPair = "func nextPair<I is Iterator>(source: uniq/I) -> (Option<I.Item>, Option<I.Item>)\n    let first = source.next()\n    let second = source.next()\n    return (first@move, second@move)\n";

    private const string SumTwo = "contract View\n    func read(self: ref/Self) -> ref/i32\n        effect confined\nfunc sumTwo<V is View>(view: ref/V) -> i32\n    let first = view.read()\n    let second = view.read()\n    return first@follow + second@follow\n";

    private const string Pairs = "func pairs<C is Iterable>(values: ref/C) -> i32\n    var count: i32 = 0\n    for a in values\n        for b in values\n            count += 1\n    return count\n";

    private const string TakeLate = "func takeLate<S is Source>(source: uniq/S) -> Option<S.Item>\n    let first = source.take()\n    _ = first@move\n    let second = source.take()\n    return second@move\n";

    private const string Zip = "func zip<I is Iterator>(left: uniq/I, right: uniq/I) -> (Option<I.Item>, Option<I.Item>)\n    let a = left.next()\n    let b = right.next()\n    return (a@move, b@move)\n";

    private const string Both = "func both<S is Source>(left: uniq/S, right: uniq/S) -> (Option<S.Item>, Option<S.Item>)\n    let a = left.take()\n    let b = right.take()\n    return (a@move, b@move)\n";

    private const string KeepTouch = "func keep<V is Copy>(v: V) -> Option<V>\n    return .Some(v)\nfunc touch<V is Copy>(v: V) -> isize\n    return 1\nfunc put<K is Copy>(k: K) -> isize\n    let r = keep(k)\n    let n = touch(k)\n    match r\n        .Some(_) => return n\n        .None => return 0\n";

    private const string Fill = "func fill<V is Copy>(d: uniq/Dictionary<i32, V>, v: V) -> Result<(), (i32, V)>\n    return d.tryInsert(1, v)\nfunc put<V is Copy>(v: V) -> isize\n    var d: Dictionary<i32, V> = [:]\n    let r = fill(d@uniq, v)\n    var e: Dictionary<i32, V> = [:]\n    let s = fill(e@uniq, v)\n    match r\n        .Ok(()) => return 1\n        .Err(_) => return 0\n";

    private const string Merge = "struct Merge<J is Iterator>\n    Self is Source\n    associate Source.Item is J.Item\n    var left: J\n    var right: J\n    public func take(self: uniq/Self) -> Option<J.Item>\n        match self.left.next()\n            .Some(let item) => return .Some(item@move)\n            .None => return self.right.next()\n";

    private const string Swapped = "struct Swapped<J is Iterator>\n    Self is Source\n    associate Source.Item is J.Item\n    var inner: J\n    var spare: J\n    public func take(self: uniq/Self) -> Option<J.Item>\n        self.inner@swap(self.spare@uniq)\n        return self.inner.next()\n";

    private const string Lending = "struct Lending<J is LendingIterator> {origin a}\n    Self is Source\n    associate Source.Item is ref{a}/i32\n    var inner: J\n    let value: ref{a}/i32\n    public func take(self: uniq/Self) -> Option<ref{a}/i32>\n        _ = self.inner.next()\n        return .Some(self.value)\n";

    private const string Topped = "contract Refill\n    associate Item\n    func take(self: uniq/Self, spare: Option<Self.Item>) -> Option<Self.Item>\n" +
        "struct Topped<J is Iterator>\n    Self is Refill\n    associate Refill.Item is J.Item\n    var inner: J\n    public func take(self: uniq/Self, spare: Option<J.Item>) -> Option<J.Item>\n" +
        "        match self.inner.next()\n            .Some(let item) => return .Some(item@move)\n            .None => return spare@move\n";

    private const string CallablePair = "struct Pair<F is Callable<uniq, () -> Option<I.Item>>,I is Iterator>\n    Self is Source\n    associate Source.Item is I.Item\n    var first: F\n    var second: F\n" +
        "    public func take(self: uniq/Self) -> Option<I.Item>\n        if true => return self.first@uniq()\n        return self.second@uniq()\n";

    // The bodies of the guard rows, after an Opener's Iterator over a local Array.
    private const string GuardWrite = "    let item = it.next()\n    values[0] = 5\n    inspect(item@ref)\n";

    private const string GuardReborrow = "    var r = it@uniq\n    let item = r.next()\n    values[0] = 5\n    inspect(item@ref)\n";

    private const string GuardReassign = "    let item = it.next()\n    it = S.start(values@uniq)\n    inspect(item@ref)\n";

    private const string GuardAggregate = "    let item = it.next()\n    var box = (item@move, 0)\n    values[0] = 5\n    inspect(box@ref)\n";

    private const string LendingTwice = "func twice<I is LendingIterator>(source: uniq/I) -> ()\n    let first = source.next()\n    let second = source.next()\n    _ = first@move\n    _ = second@move\n";

    // The proposal's section 6 again: a first result through a Reborrow of the receiver, then a call on the receiver itself.
    private const string Again = "func again<I is Iterator>(it: uniq/I) -> (Option<I.Item>, Option<I.Item>)\n" +
        "    var r = it@follow@uniq\n    let first = r.next()\n    let second = it.next()\n    return (first@move, second@move)\n";

    // PLAN G217's gx9 body: a shared read of the source while an exclusive item lives.
    private const string SharedRead = "    let item = it.next()\n    inspect(values@ref)\n    inspect(item@ref)\n";

    // Instances whose implementations use most of their contracts: a Source whose items keep a uniq Loan of its source, a LendingIterator
    // whose item keeps the step Loan, and a View that lends its own Field.
    private const string Cells = "struct Cells {origin source}\n    Self is Source\n    associate Source.Item is uniq{source}/i32\n" +
        "    var rest: ArrayUniqIterator<i32>{source}\n    public func take(self: uniq/Self) -> Option<uniq{source}/i32> => self.rest.next()\n";

    private const string Cursor = "struct Cursor {origin source}\n    Self is LendingIterator\n    associate LentItem{origin step} is ref{step}/i32\n" +
        "    let value: uniq{source}/i32\n    public func next(self: uniq/Self) -> Option<ref{self}/i32>\n" +
        "        return .Some(self.value)\n";

    private const string Cell = "struct Cell\n    Self is View\n    var value: i32 = 1\n    public func read(self: ref/Self) -> ref/i32 => self.value@ref\n";

    // A conformance to RequirementIdentityTest's Q<i32>, one take per key Type, and one to Q<uniq{source}/i32> whose results keep a
    // uniq Loan of its source.
    private const string Keyed = "struct Keyed\n    Self is Q<i32>\n    public func take(self: uniq/Self, key: i32) -> i32 => key\n" +
        "    public func take(self: uniq/Self, key: i64) -> i32 => 2\n";

    private const string KeyedCells = "struct KeyedCells {origin source}\n    Self is Q<uniq{source}/i32>\n    var rest: ArrayUniqIterator<i32>{source}\n" +
        "    public func take(self: uniq/Self, key: i32) -> uniq{source}/i32\n        match self.rest.next()\n" +
        "            .Some(let item) => return item@move\n            .None => $abort(\"empty\")\n" +
        "    public func take(self: uniq/Self, key: i64) -> uniq{source}/i32\n        match self.rest.next()\n" +
        "            .Some(let item) => return item@move\n            .None => $abort(\"empty\")\n";

    // L1's generic cases: the section 7 generic programs and section 6's again, U1's guard rows with gx9, and the 2f-S1 and spec-readings
    // ids that exist as tests (c11 takeFirst, c13/h5 takeTwo, c14 tupled, c15/h1 through, c16 either, c17 and c18 the Callable rows, c19
    // zip and both, c20 pairs, c21 takeLate and sumTwo, c30 Merge, c31 and c32 the ordinary conformances, c33 Lending, c35 Swapped and
    // Topped), each with the Type parameter its instances replace and their names: the concrete Types its tests use and one whose
    // implementation uses most of the contract, whose items keep a Loan of their source, except under a Callable constraint, which cannot
    // name the instance's Origin (InvalidConstraint_Kd). Either fixes its R. Left out, adding no form: shared-item Iterators such as
    // ArrayIterator (p4's own, whose again instance shows again's pinned record) and zip with the right call first.
    private static readonly (string Name, string Parameter, string Text, string Instances)[] Generics =
    [
        ("takeTwo", "S", TakeTwo, "Merge Cells"),
        ("tupled", "S", Tupled, "Merge Cells"),
        ("through", "S", Through, "Merge Cells"),
        ("takeLate", "S", TakeLate, "Merge Cells"),
        ("both", "S", Both, "Merge Cells"),
        ("takeFirst", "S", DiagnosticCorpus.SpecExample("15.6.3", "func takeFirst<S is Take>").Replace("S is Take", "S is Source", StringComparison.Ordinal),
            "Merge Cells"),
        ("either", "S", Instantiate(RequirementIdentityTest.EitherRequirement("i64"), "R", "i32", string.Empty), "Keyed"),
        ("eitherLent", "S", Instantiate(RequirementIdentityTest.EitherRequirement("i64"), "R", "uniq{q}/i32", string.Empty), "KeyedCells"),
        ("nextPair", "I", NextPair, "Counter UniqItems"),
        ("zip", "I", Zip, "Counter UniqItems"),
        ("again", "I", Again, "Counter UniqItems"),
        ("sumTwo", "V", SumTwo, "Cell"),
        ("pairs", "C", Pairs, "Array"),
        ("keep", "K", KeepTouch, "i32 Shared"),
        ("fill", "V", Fill, "i32 Shared"),
        ("lend", "I", LendingTwice, "Counter Cursor"),
        ("callable", "S", CallableEffectBoundTest.TwiceByReference, "Merge"),
        ("sameCallable", "S", CallableEffectBoundTest.Replacing(CallableEffectBoundTest.SameCallable), "Merge"),
        ("replacedCallable", "S", CallableEffectBoundTest.Replacing(CallableEffectBoundTest.ReplacedCallable), "Merge"),
        ("otherCallable", "S", CallableEffectBoundTest.Replacing(CallableEffectBoundTest.OtherCallable), "Merge"),
        ("guardWrite", "S", Opened(true, GuardWrite), "Concrete"),
        ("guardReborrow", "S", Opened(true, GuardReborrow), "Concrete"),
        ("guardReassign", "S", Opened(true, GuardReassign), "Concrete"),
        ("guardAggregate", "S", Opened(true, GuardAggregate), "Concrete"),
        ("gx9", "S", Opened(true, SharedRead), "Concrete"),
        ("Merge", "J", Merge, "Counter UniqItems"),
        ("Swapped", "J", Swapped, "Counter UniqItems"),
        ("Lending", "J", Lending, "Counter Cursor"),
        ("Topped", "J", Topped, "Counter UniqItems"),
        ("Pair", "I", CallablePair, "Counter"),
        ("Wrap", "T", IteratorOriginEffectsTest.OrdinaryWrap, "i32 Shared"),
        ("Hold", "I", IteratorOriginEffectsTest.OrdinaryHold, "Counter UniqItems"),
        ("Outer", "I", IteratorOriginEffectsTest.OrdinaryOuter, "Counter UniqItems"),
        ("Chain", "I", IteratorOriginEffectsTest.OrdinaryChain, "Counter UniqItems"),
        ("Peek", "I", IteratorOriginEffectsTest.OrdinaryPeek, "Counter UniqItems"),
    ];

    // L1's concrete Types by name: the Type, its Item and its declarations, which follow the case's text in both compilations; a Type
    // with Loans names its Origin q (Instantiate). Concrete is declared with Opener.
    private static readonly Dictionary<string, (string Type, string Item, string Declarations)> Instances = new()
    {
        ["Counter"] = ("Counter", "i32", Counter),
        ["UniqItems"] = ("ArrayUniqIterator<i32>{q}", "uniq{q}/i32", string.Empty),
        ["Merge"] = ("Merge<Counter>", "i32", Counter + Merge),
        ["Cells"] = ("Cells{q}", "uniq{q}/i32", Cells),
        ["Cursor"] = ("Cursor{q}", string.Empty, Cursor),
        ["Concrete"] = ("Concrete", string.Empty, string.Empty),
        ["Cell"] = ("Cell", string.Empty, Cell),
        ["Array"] = ("Array<i32>", string.Empty, string.Empty),
        ["i32"] = ("i32", string.Empty, string.Empty),
        ["Shared"] = ("ref{q}/i32", string.Empty, string.Empty),
        ["Keyed"] = ("Keyed", string.Empty, RequirementIdentityTest.KeyedTake + Keyed),
        ["KeyedCells"] = ("KeyedCells{q}", string.Empty, RequirementIdentityTest.KeyedTake + KeyedCells),
    };

    /// <summary>Gets L1's pairs: each generic case with each of its instances.</summary>
    public static TheoryData<string, string> Instantiations => [.. Generics.SelectMany(static x => x.Instances.Split(' ').Select(i => (x.Name, i)))];

    // A later call that reaches no Place a kept result's Loans name is valid, whatever earlier call on the same value, another value of
    // the same Type or a user generic function produced the result (Take-only takeTwo, tupled, through, zip, both and the concrete
    // callees of user generic functions were errors under rule 1's former Origin reach, which the adoption deleted).
    [Theory]
    [InlineData(TakeTwo)]
    [InlineData(Tupled)]
    [InlineData(Through)]
    [InlineData(NextPair)]
    [InlineData(SumTwo)]
    [InlineData(TakeLate)]
    [InlineData(Zip)]
    [InlineData(Both)]
    [InlineData(KeepTouch)]
    [InlineData(Fill)]
    public void AcceptsLaterCallsThatReachNoKeptLoan(string declarations)
    {
        var c = MinimalEmissionTest.Analyze(Source + declarations + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.6.4 (R4-M170): pairs is valid, but since G264 (S) S2 A5 errs twice at each `for` (the lent item's composed erased destruction
    // stores next()'s Loan into the iterator, a self-row; ledger 7f5e32eec17f). H5's (e) list, row "S2's self-row family" (the owner's O-9,
    // 「(a) 加えて着地」): PLAN G416 restores the acceptance and moves Pairs back to AcceptsLaterCallsThatReachNoKeptLoan.
    [Fact]
    public void PairsOverOneIterableIsRefusedPendingG416()
    {
        var c = MinimalEmissionTest.Analyze(Source + Pairs + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Accepts);
        var (outer, inner) = (new SyntaxLocation("for a in values\n        for b in values\n            count += 1"), new SyntaxLocation("for b in values\n            count += 1"));
        MirTargetSide.Check(
            c,
            (DiagnosticCode.ComparisonLoanConflict_Kd, outer),
            (DiagnosticCode.ComparisonLoanConflict_Kd, outer),
            (DiagnosticCode.ComparisonLoanConflict_Kd, inner),
            (DiagnosticCode.ComparisonLoanConflict_Kd, inner));
    }

    // An implementation body is an ordinary body: its abstract calls on stored values, of one requirement or of a Callable, reach their
    // Places by path, whichever value, earlier result or argument produced what it returns (the adopted proposal's Merge, a swap of the
    // stepped value, a lending inner iterator, an argument returned as the result and two Callable values were preserves results violations
    // before the adoption; their programs now declare no bound).
    [Theory]
    [InlineData(Merge)]
    [InlineData(Swapped)]
    [InlineData(Lending)]
    [InlineData(Topped)]
    [InlineData(CallablePair)]
    public void AnImplementationBodyReachesByPaths(string declarations)
    {
        var c = MinimalEmissionTest.Analyze(Source + declarations + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // The abstract calls the adoption accepts (the proposal's section 6 forms) generate and run: a Take-only takeTwo over a
    // Merge of two iterators, and zip, each keeping its first result across the second call.
    [Fact]
    public void AcceptedAbstractCallsRunNatively()
        => ScalarEmissionTest.EmitFixture("AbstractCallsReachByPaths", Native, "reach by paths\n");

    // SPEC 15.6.4, 15.6.3, 8.11.3 rule 1 by path (the adopted proposal Abstract Calls Reach by Paths, U1's guard rows): an abstract
    // call's result keeps the Loans its Type's Origins name, since a projection may retain any Origin of its base and an unproven
    // absence of retention never permits access; so a generic body that builds an Iterator from a local Borrow cannot write, borrow
    // or re-borrow the source while an item lives, directly, through a Reborrow, by re-assigning the Iterator or through an
    // aggregate, as the same body over a concrete conformance cannot.
    [Theory]
    [InlineData(true, GuardWrite, "values[0] = 5")]
    [InlineData(false, GuardWrite, "values[0] = 5")]
    [InlineData(true, GuardReborrow, "values[0] = 5")]
    [InlineData(false, GuardReborrow, "values[0] = 5")]
    [InlineData(true, GuardReassign, "it = S.start(values@uniq)")]
    [InlineData(false, GuardReassign, "it = S.start(values@uniq)")]
    [InlineData(true, GuardAggregate, "values[0] = 5")]
    [InlineData(false, GuardAggregate, "values[0] = 5")]
    public void AbstractResultsKeepTheLoansTheirOriginsName(bool generic, string body, string at)
    {
        var write = generic ? at : at.Replace("S.start", "Concrete.start", StringComparison.Ordinal);
        var source = Opener + Opened(generic, body) + Main;
        var start = source.LastIndexOf(write, StringComparison.Ordinal);
        Assert.True(start >= 0, write);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        c.ReportAnalysis();
        var errors = TestDiagnostics.Of(c);
        Assert.Contains(errors, x => x.Code is nameof(DiagnosticCode.ComparisonLoanConflict_Kd) or nameof(DiagnosticCode.CallActivationConflict_Kd) &&
            x.Span.Start >= start && x.Span.End <= start + write.Length);
    }

    // A lending item keeps the receiver borrow itself; the second receiver Borrow meets it once (the MIR's ComparisonLoanConflict_Kd at
    // the second `source`, H5).
    [Fact]
    public void ALendingItemKeepsItsReceiverConflict()
    {
        var c = MinimalEmissionTest.Analyze(LendingTwice + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        c.ReportAnalysis();
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        Assert.Equal(new Kimi.Diagnostics.SourceSpan(LendingTwice.IndexOf("second = source", StringComparison.Ordinal) + "second = ".Length, "source".Length), error.Span);
    }

    // SPEC 8.15.1, 15.3.7 (L1 of the adopted proposal Abstract Calls Reach by Paths, its 4.1): a generic body is checked at least as
    // strictly as each concrete instantiation, so every record an instance reports, its generic reports in the same declaration at the
    // same or an earlier line (and an accepted generic has accepted instances), on the MIR for every pair.
    [Theory]
    [MemberData(nameof(Instantiations))]
    public void AGenericBodyIsAtLeastAsStrictAsItsInstances(string name, string instance)
    {
        var (_, parameter, text, _) = Generics.Single(x => x.Name == name);
        var (type, item, declarations) = Instances[instance];
        var generic = Records(Source + Opener + text + "\n" + declarations + Main);
        var concrete = Records(Source + Opener + Instantiate(text, parameter, type, item) + "\n" + declarations + Main);
        Assert.Empty(Uncovered(generic, concrete));
    }

    // Warm ownership analysis of a body with requirement calls reuses its tables.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmRequirementCallAnalysisDoesNotAllocate()
    {
        var c = MinimalEmissionTest.Analyze(Source + TakeTwo + Main);
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var verified = true;
        var allocated = AllocationMeasurement.Measure(() => verified &= c.Analyze().IsVerified);
        Assert.True(verified);
        Assert.Equal(0, allocated);
    }

    // The guard rows' function over an Opener's Iterator of a local Array: generic over S is Opener, or over Concrete.
    private static string Opened(bool generic, string body)
    {
        var head = generic ? "func f<S is Opener>() -> ()\n" : "func f() -> ()\n";
        return (head + "    var values: Array<i32> = [1, 2]\n    var it = S.start(values@uniq)\n" + body).Replace("S.start", generic ? "S.start" : "Concrete.start", StringComparison.Ordinal);
    }

    // An instance of a generic program, every line kept: the declarations that the parameter parameterizes lose it and its requirement,
    // its projections P.Item and P.(C).Item become the Type's Item, and P becomes the Type. The Type's Origin q becomes the first
    // own Origin of a struct that loses P, or such a struct declares q; a function says q as SayOrigin does.
    private static string Instantiate(string text, string parameter, string type, string item)
    {
        var p = Regex.Escape(parameter);
        if (Regex.Match(text, $@"(?m)^struct \w+<[^>\n]*\b{p}\b[^>\n]*> \{{[^}},\n]*?(\w+)[,}}]") is { Success: true } own)
        {
            (type, item) = (Regex.Replace(type, @"\bq\b", own.Groups[1].Value), Regex.Replace(item, @"\bq\b", own.Groups[1].Value));
        }

        var origin = Regex.IsMatch(type, @"\bq\b") ? "q" : string.Empty;
        text = Regex.Replace(text, $@"(?m)^ +{p} is .*$", string.Empty);
        text = Regex.Replace(text, @"(?m)^( *(?:public )?(func|struct) \w+)<(.*?)>(?=\(| \{|\n)(?: \{origin ([^}\n]*)\})?", m =>
        {
            var parameters = m.Groups[3].Value.Split(',', StringSplitOptions.TrimEntries);
            if (!parameters.Any(x => x.Split(' ')[0] == parameter))
            {
                return m.Value;
            }

            var kept = string.Join(", ", parameters.Where(x => x.Split(' ')[0] != parameter));
            var origins = string.Join(", ", new[] { m.Groups[4].Value, m.Groups[2].Value == "struct" ? origin : string.Empty }.Where(static x => x.Length > 0));
            return m.Groups[1].Value + (kept.Length > 0 ? $"<{kept}>" : string.Empty) + (origins.Length > 0 ? $" {{origin {origins}}}" : string.Empty);
        });
        text = Regex.Replace(text, $@"\b{p}\.(?:\(\w+\)\.)?Item\b", item);
        text = Regex.Replace(text, $@"\b{p}\b", type);
        return Regex.Replace(text, @"(?m)^func .*(\n .*|\n(?=\n))*", static m => SayOrigin(m.Value.Replace(" {origin q} (", "(", StringComparison.Ordinal)));
    }

    // SPEC 15.3.4: the Name of the one input that q stands at says it, as the input's borrow or as the slot `source` of its Type; else the header declares it.
    private static string SayOrigin(string function)
    {
        if (!function.Contains("{q}", StringComparison.Ordinal))
        {
            return function;
        }

        var end = function.IndexOf(") ->", StringComparison.Ordinal);
        var inputs = function[..end];
        return Regex.Count(inputs, @"\{q\}") == 1 && Regex.Match(inputs, @"(\w+): (?:uniq/)?(ref|\w+(?:<\w+>)?)\{q\}") is { Success: true } own
            ? inputs.Replace("{q}", string.Empty, StringComparison.Ordinal) + function[end..].Replace("{q}", $"{{{own.Groups[1].Value}{(own.Groups[2].Value == "ref" ? string.Empty : ".source")}}}", StringComparison.Ordinal)
            : function.Insert(function.IndexOf('('), " {origin q} ");
    }

    // A program's Error records in its source as their declaration's line, their line and their code at the line's text: the MIR's
    // construction records and every analysis's problems, with no validator finding.
    private static (int Owner, int Line, string Text)[] Records(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var mir = program.Records(MirRecordClass.Construction)
            .Concat(program.Problems.All.ToArray().Where(static x => !x.IsRecord).Select(static x => new Problem(x.Code, x.Subject)))
            .Where(static x => x.Subject.Module == 0).Select(x => (x.Code, c.SyntaxOf(x.Subject)));
        var lines = source.Split('\n');
        return [.. Sites(mir)];

        IEnumerable<(int, int, string)> Sites(IEnumerable<(DiagnosticCode Code, Koto Node)> records)
            => records.Where(static x => DiagnosticEntries.TryGet(x.Code, out var entry) && entry.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error)
                .Select(x => (Line(Function(x.Node)), Line(x.Node), $"{x.Code} at {lines[Line(x.Node)].Trim()}"));

        int Line(Koto? node) => node is null ? -1 : source.AsSpan(0, node.Span.Start).Count('\n');

        static Koto? Function(Koto? node)
        {
            while (node is not null and not FunctionKoto)
            {
                node = node.Parent;
            }

            return node;
        }
    }

    // An instance's records that no generic record of the same declaration reports at the same or an earlier line.
    private static string[] Uncovered((int Owner, int Line, string Text)[] generic, (int Owner, int Line, string Text)[] instance)
        => [.. instance.Where(x => !generic.Any(g => g.Owner == x.Owner && g.Line <= x.Line)).Select(static x => x.Text).Distinct()];
}
