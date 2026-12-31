// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 8.10: normalize the whole contract set, validate its shape, then select by ordinary argument ranking.
public class CallableSignatureSelectionTest
{
    private const string Main = "public func main() -> ()\n    Console.writeLine(\"done\")\n";

    // A Contract whose clause makes `Self.(Holder).F` callable, with requirements whose results are that Type at depth 1, 2 and 3.
    private const string HolderHead = "contract Holder[9]\n    associate Next is Holder\n    associate F\n";

    private const string HolderResults = "    func near(self: ref/Self) -> ref/Self.(Holder).F\n    func deep(self: ref/Self) -> ref/Self.(Holder).Next.(Holder).F\n" +
        "    func deep3(self: ref/Self) -> ref/Self.(Holder).Next.(Holder).Next.(Holder).F\n";

    private const string Holder = HolderHead + "    Self.(Holder).F is Callable<(i32) -> i32>\n" + HolderResults;

    private const string HolderWithoutClause = HolderHead + HolderResults;

    private const string Apply = "func apply<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(1)\n";

    private const string NoCall = "func noCall<F>(f: ref/F) -> i32\n    F is not Callable<(i32) -> i32>\n    return 0\n";

    // R7-C2c2 c2-5b: Holder whose clause is the negation, and its rows' callees: `noCall64`, another signature's negation; the pairs
    // `pick`, `pick64` and `pickr`, whose first requires the Callable Constraint and is strictly best (SPEC 10.1); `needNot`,
    // `needNot2` and `needCall`, signatures with per-call binders (a premise and a requirement written apart are one proposition, 8.10).
    private const string NotHolder = HolderHead + "    Self.(Holder).F is not Callable<(i32) -> i32>\n" + HolderResults;

    private const string NoCall64 = "func noCall64<F>(f: ref/F) -> i32\n    F is not Callable<(i64) -> i32>\n    return 0\n";

    private const string Pick = "internal group One\n    internal func pick<F>(f: ref/F) -> i32\n        F is Callable<(i32) -> i32>\n        return 1\ninternal group Two\n    internal func pick<F>(f: ref/F, tag: i32 = 0) -> i32\n        return 2\n";

    private const string Pick64 = "internal group One\n    internal func pick64<F>(f: ref/F) -> i32\n        F is Callable<(i64) -> i32>\n        return 1\ninternal group Two\n    internal func pick64<F>(f: ref/F, tag: i32 = 0) -> i32\n        return 2\n";

    private const string PickRef = "internal group One\n    internal func pickr<F>(f: ref/F) -> i32\n        F is Callable<(ref/i32) -> i32>\n        return 1\ninternal group Two\n    internal func pickr<F>(f: ref/F, tag: i32 = 0) -> i32\n        return 2\n";

    private const string NeedNot = "func needNot<F>(f: ref/F) -> i32\n    F is not Callable<(ref/i32) -> i32>\n    return 0\n";

    private const string NeedNot2 = "func needNot2<F>(f: ref/F) -> i32\n    F is not Callable<(ref/i32, ref/i32) -> i32>\n    return 0\n";

    private const string NeedCall = "func needCall<F>(f: ref/F) -> i32\n    F is Callable<(ref/i32) -> i32>\n    return 0\n";

    // PLAN G2824's rows (artifacts/units/g2824/p): `each`'s keep shape, whose first candidate's clause S follows `Free` or `Member` and
    // whose second has no clause and one default more (SPEC 10.4 step 4: the first is strictly best when both apply).
    private const string B = "struct B\n    public init() => ()\n";

    private const string Free = "internal group One\n    internal func each<F>(f: ref/F) -> i32\n        F is Callable<ref, ";

    private const string FreeKeep = ">\n        return 1\ninternal group Two\n    internal func each<F>(f: ref/F, tag: i32 = 0) -> i32\n        return 2\n";

    private const string Member = "    public func each<F, K>(f: ref/F, k: K) -> i32\n        F is Callable<ref, ";

    private const string KeepMember = "    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        return 2\n";

    private const string MemberKeep = ">\n        return 1\n" + KeepMember;

    private const string HU = B + "struct H<U>\n" + Member + "(U) -> i32" + MemberKeep;

    private const string Go = "func go<T>() -> i32\n";

    private const string GoPair = "func go<s2/T>(x: s2/T) -> i32\n";

    private const string Explicit = "alias One\nalias Two\n" + B + "internal group One\n    internal func each<U, F>(f: ref/F) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\ninternal group Two\n    internal func each<U, F>(f: ref/F, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    T is Owned\n";

    // A Contract requirement `T.each` (SPEC 8.6.4): K's clause S follows `RequireK`, B's implementation's follows `RequireB`.
    private const string RequireK = "contract K\n    func each<F>(f: ref/F, n: i32) -> i32\n        F is Callable<ref, ";

    private const string RequireB = ">\ncontract J\n    func each<F>(f: ref/F, n: ref/i64) -> i32\nstruct B\n    Self is K\n    Self is J\n    public init() => ()\n" +
        "    public func each<F>(f: ref/F, n: i32) -> i32\n        F is Callable<ref, ";

    private const string RequireGo = ">\n        return 1\n    public func each<F>(f: ref/F, n: ref/i64) -> i32 => 2\n" + Go + "    T is K\n    T is J\n    let g = func (x: B) -> i32 => 1\n    return T.each(g@ref, 5)\n";

    private const string Erasure = B + "struct H<U>\n    public func each(f: (U) -> i32) -> i32 => 1\n    public func each(f: (B) -> i32, tag: i32 = 0) -> i32 => 2\n" + Go + "    T is Owned\n";

    private const string Forward = "func both<T, F>(action: ref/F, value: ref/T) -> i32\n    F is Callable<(ref/T) -> i32>\n    F is Callable<(ref/i32) -> i32>\n    return action(value)\nfunc read(value: ref/i32) -> i32 => value@follow\nlet n: i32 = 42\nrequire both(read, n@ref) == 42 else => $abort(\"selected\")";

    [Theory]
    [InlineData("func both<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i32>\n    return action(1)\n", "action(1)", DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData("func both<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i32>\n    return action(true)\n", "action(true)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func both<F>(action: ref/F) -> ()\n    F is Callable<(i32) -> ()>\n    F is Callable<(ref/i32) -> ()>\n    let n: i32 = 1\n    action(n)\n", "action(n)", DiagnosticCode.ParameterShapeMismatch_Kd)]
    [InlineData("func both<F>(action: uniq/F) -> ()\n    F is Callable<ref, (i32) -> ()>\n    F is Callable<uniq, (i64) -> ()>\n    action(1@i32)\n", "action(1@i32)", DiagnosticCode.ReceiverShapeMismatch_Kd)]
    [InlineData("func generic<T, F>(action: ref/F, value: T) -> T\n    F is Callable<(T) -> T>\n    F is Callable<(i32) -> i32>\n    return action(value)\n", "action(value)", DiagnosticCode.ParameterShapeMismatch_Kd)]
    public void InvalidCallsExplainTheSelectionFailure(string body, string text, DiagnosticCode code)
    {
        var source = body + Main;
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((code.ToString(), DiagnosticCategory.Language, text), (error.Code, error.Category, error.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty));
        Assert.Equal(2, error.Related!.Length);
        Assert.False(string.IsNullOrWhiteSpace(error.Note));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallableCandidateRelatesTheClauseThatSuppliedItsReceiver(bool reversed)
    {
        const string Weaker = "    F is Callable<ref, (i32) -> ()>\n";
        const string Stronger = "    F is Callable<uniq, (i32) -> ()>\n";
        var source = "func both<F>(action: uniq/F) -> ()\n" + (reversed ? Weaker + Stronger : Stronger + Weaker) +
            "    F is Callable<uniq, (i64) -> ()>\n    action(1@i32)\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ReceiverShapeMismatch_Kd), error.Code);
        Assert.Equal(["Callable<ref, (i32) -> ()>", "Callable<uniq, (i64) -> ()>"], error.Related!.Select(x => x.Label).Order(StringComparer.Ordinal));
        Assert.All(error.Related!, candidate =>
        {
            Assert.Equal("candidate", candidate.Role);
            var span = candidate.Span!.Value;
            Assert.Equal("F is " + candidate.Label, source.Substring(span.Start, span.Length));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TypedArgumentsSelectIndependentlyOfConstraintOrder(bool reversed)
    {
        var clauses = new[] { "    F is Callable<(i32) -> i32>\n", "    F is Callable<(i64) -> i64>\n" };
        var source = "func both<F>(action: ref/F) -> i32\n" + clauses[reversed ? 1 : 0] + clauses[reversed ? 0 : 1] + "    return action(1@i32)\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    [Fact]
    public void ExpectedResultsExcludeButDoNotRankCandidates()
        => Assert.Empty(DiagnosticCorpus.Check("func both<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i64>\n    return action(1)\n" + Main).Diagnostics);

    [Fact]
    public void SelectedContractsExecuteAfterGenericSubstitution()
        => ScalarEmissionTest.EmitFixture("CallableSelectionForward", Forward, string.Empty);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IdentityAndPerCallBindersNormalizeBeforeReceiverMerging(bool reversed)
    {
        var a = "    F is Callable<uniq, (ref/T) -> ref/T>\n";
        var b = "    F is Callable<(ref/i32) -> ref/i32>\n";
        var source = "func same<T, F>(f: ref/F, n: ref/i32) -> ref{f and n}/i32\n    T is i32\n" + (reversed ? b + a : a + b) + "    return f(n)\nfunc identity(n: ref/i32) -> ref/i32 => n\nlet n: i32 = 42\nlet f: (ref/i32) -> ref/i32 = identity\nrequire same<i32, (ref/i32) -> ref/i32>(f, n@ref)@follow == 42 else => $abort(\"identity\")";
        ScalarEmissionTest.EmitFixture("CallableSelectionIdentity" + reversed, source, string.Empty);
    }

    [Theory]
    [InlineData("((i32, bool)) -> i32", "((i64, bool)) -> i64", "(1@i32, true)")]
    [InlineData("([2 of i32]) -> i32", "([3 of i32]) -> i32", "[1, 2]")]
    [InlineData("(i32?) -> i32", "(i64?) -> i64", ".Some(1@i32)")]
    public void ContextualInputsAreProbedWithoutCommittingAnAlternative(string first, string second, string argument)
    {
        var source = "func both<F>(f: ref/F) -> i32\n    F is Callable<" + first + ">\n    F is Callable<" + second + ">\n    return f(" + argument + ")\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    [Fact]
    public void ATypeMustSatisfyEveryCallableConstraint()
    {
        var source = "func both<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i64>\n    return f(1@i32)\nfunc identity(n: i32) -> i32 => n\nlet n = both(identity)";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), error.Code);
        Assert.Equal("both(identity)", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
    }

    [Fact]
    public void TheSelectedSignatureSuppliesAnAnonymousArgumentsContextOnce()
    {
        var source = "func both<F>(f: ref/F) -> i32\n    F is Callable<((i32) -> i32, i32) -> i32>\n    F is Callable<((i64) -> i64, i64) -> i32>\n    F is Owned\n    return f(func [] (n) => n, 1@i32)\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    // SPEC 7.7.4 (PLAN G2986; the owner's O-1112 question 1 (A), which supersedes O-249 Q4 (a); DECISIONS R7-M595):
    // an anonymous argument erased in `both<F>` holds nothing, so without `F is Owned` its erasure is valid as with it (the two rows around
    // this one), beside its body's own failure, a parser recovery's included (SPEC 23.1.2; G1141-B5a).
    [Theory]
    [InlineData("n", new string[0])]
    [InlineData("\"bad\"", new[] { nameof(DiagnosticCode.TypeMismatch_Kd) })]
    [InlineData("(n +)", new[] { nameof(DiagnosticCode.ExpectedSyntax_Kd) })]
    public void AnAnonymousArgumentsErasureAsksNothingOfTheEnclosingParameter(string body, string[] codes)
    {
        var source = "func both<F>(f: ref/F) -> i32\n    F is Callable<((i32) -> i32, i32) -> i32>\n    F is Callable<((i64) -> i64, i64) -> i32>\n    return f(func [] (n) => " + body + ", 1@i32)\n" + Main;
        Assert.Equal(codes, DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code));
    }

    [Fact]
    public void ResultsWithoutAnExpectationNeverRank()
    {
        var source = "func both<F>(f: ref/F)\n    F is Callable<(i32) -> i32>\n    F is Callable<(i32) -> i64>\n    _ = f(1@i32)\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.AmbiguousBinding_Kd), error.Code);
    }

    [Fact]
    public void ASelectedAnonymousBodyFailureDoesNotRetryAnotherSignature()
    {
        var source = "func both<F>(f: ref/F) -> i32\n    F is Callable<((i32) -> i32, i32) -> i32>\n    F is Callable<((i64) -> i64, i64) -> i32>\n    F is Owned\n    return f(func [] (n) => \"bad\", 1@i32)\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
        Assert.Equal("\"bad\"", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("i64", false)]
    public void OnlyTheSelectedContractsBoundsApply(string type, bool confined)
    {
        var source = "func both<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n        effect confined\n    F is Callable<(i64) -> i32>\n    return f(1@" + type + ")\n" + Main;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), static x => x.ValueCallOf() is not null);
        var plan = call.ValueCallOf()!;
        Assert.Equal(confined ? ConstraintProof.Proven : ConstraintProof.Refuted, c.Binding.AvailableCallableEffects(plan.CalleeType.Components[0], plan.DeclaredSignature, plan.ReceiverKind, c.Binding.ConstraintScope(call)));
    }

    [Fact]
    public void NormalizedSignatureEffectsRemainAvailable()
    {
        const string Source = "func bounded<G>(g: ref/G, n: ref/i32) -> ref{g and n}/i32\n    G is Callable<(ref/i32) -> ref/i32>\n        effect confined\n    return g(n)\nfunc forward<T, F>(f: ref/F, n: ref/i32) -> ref{f and n}/i32\n    T is i32\n    F is Callable<(ref/T) -> ref/T>\n        effect confined\n    F is Callable<uniq, (ref/i32) -> ref/i32>\n    return bounded(f, n)\n";
        Assert.Empty(DiagnosticCorpus.Check(Source + Main).Diagnostics);
    }

    [Fact]
    public void AChangedContractInvalidatesThePreviousSelection()
    {
        var c = MinimalEmissionTest.Analyze("func both<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i64>\n    return f(1)\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var clause = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IsKoto>().Last();
        var donor = MinimalEmissionTest.Analyze("func other<F>(f: ref/F)\n    F is Callable<(i64) -> i32>\n    return\n" + Main);
        var replacement = KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<IsKoto>().Last();
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(clause.Parent!, clause, replacement));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void WarmSelectionReusesCandidateAndOperationStorage()
    {
        var c = MinimalEmissionTest.Analyze(Forward);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void RejectedSelectionReusesItsDiagnosticFacts()
    {
        var c = MinimalEmissionTest.Analyze("func both<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i32>\n    return f(1)\n" + Main);
        Assert.False(c.Binding.Result.IsComplete);
        var rejected = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => rejected &= !c.Bind().IsComplete));
        Assert.True(rejected);
        Assert.Single(c.Binding.Issues);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AmbiguityNamesTheAvailableContractsInCliAndLsp(bool checkBound)
    {
        const string Source = "func both<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i32>\n    return f(1)\n" + Main;
        var path = Path.GetFullPath("CallableSelection.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        if (checkBound)
        {
            Assert.False(c.Binding.CheckBound().IsComplete);
        }

        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.AmbiguousBinding_Kd), record.Code);
        Assert.Equal(2, record.Related!.Length);
        Assert.All(record.Related!, static x => Assert.Equal("candidate", x.Role));
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("Callable<ref, (i32) -> i32>", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
        }
    }

    // R7-C2c2 c2-3b (SPEC 8.3.2, 8.10, 10.5.5): `T is Holder` supplies Holder's Callable clause at every depth of T's chain, whatever
    // spelling the scope gives the Type. A value whose Type is a requirement's result or a field's Type is called (the call's
    // candidates, kd, rfa) and passed to a function requiring the Constraint (its proof, kdp) as one spelled in the scope is, also
    // through a parameter identity (SPEC 8.2.3); without the clause, or for another signature, each is rejected as at depth 1. A
    // `not Callable` premise at such a depth contradicts the supplied clause (rncp: accepted before c2-3b, class 1). R7-C2c2 c2-5b
    // (SPEC 8.3.2 Exact assumption and Negation, 10.1): a negated clause is supplied at every depth too: it proves a `not Callable`
    // requirement (nd; run-meth through another Contract's chain, instantiated concretely) and refutes a Callable Constraint, so the
    // candidate requiring it is inapplicable and one requiring the negation is selected (ndr, tw17-sel); a written Callable premise at
    // such a depth contradicts it, also without a use and through a mid-chain identity (ncp, mc-nocall, tw15-midc: accepted before
    // c2-5b, class 1), a written `not Callable` premise agrees with it (nd2-agree), and a value call finds no candidate (kd2-not).
    // Without the clause, with the positive clause, for another signature or on T itself each stays as it was, and depth 1 (nd1,
    // ncp1s) answers as before. The depth-0 forms with no projection and no identity premise (na: per-call binders, an overload pair,
    // a contradiction) are answered by the rows instead of Supply's fact scan, as before. Rows as
    // CompilationTestHelper.AssertRecordsAtLines reads them.
    [Theory]
    [InlineData("kd2", Holder + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return g(1)\n", "")]
    [InlineData("kd3", Holder + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep3()\n    return g(1)\n", "")]
    [InlineData("kd2i", Holder + "func probe<T, U>(t: ref/U) -> i32\n    U is T\n    T is Holder\n    let g = t.deep()\n    return g(1)\n", "")]
    [InlineData("rfa2", Holder + "struct Box<T>\n    T is Holder\n    public var f: T.(Holder).Next.(Holder).F\nfunc probe<T>(b: ref/Box<T>) -> i32\n    T is Holder\n    let g = b.f@ref\n    return g(1)\n", "")]
    [InlineData("kd2n", HolderWithoutClause + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return g(1)\n", "NotCallable_Kd: return g(1)")]
    [InlineData("kdp2", Holder + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return apply(g)\n", "")]
    [InlineData("kdp3", Holder + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep3()\n    return apply(g)\n", "")]
    [InlineData("kdp2i", Holder + Apply + "func probe<T, U>(t: ref/U) -> i32\n    U is T\n    T is Holder\n    let g = t.deep()\n    return apply(g)\n", "")]
    [InlineData("kdp2n", HolderWithoutClause + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return apply(g)\n", "UnprovenConstraint_Kd: return apply(g)")]
    [InlineData("kdpb2", Holder + "func applyB<F>(f: ref/F) -> i32\n    F is Callable<(bool) -> bool>\n    return 0\n" + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return applyB(g)\n", "UnprovenConstraint_Kd: return applyB(g)")] // PLAN G2824 (SPEC 10.8, 10.1): S holds no slot, so g's signature is no evidence; a premise (i32) -> i32 never refutes (bool) -> bool (8.10: F may have several), so the lone candidate's clause is Unknown (NoApplicableOverload_Kd before)
    [InlineData("rncp2", Holder + NoCall + "func probe<T, U>(t: ref/T) -> i32\n    T is Holder\n    U is T\n    U.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>\n    let g = t.deep()\n    return noCall(g)\n", "InvalidConstraint_Kd: func probe<T, U>(t: ref/T) -> i32 <- U.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>")] // R7-C3 C3-1b (F's C2 rulings 284 (3), 294; DECISIONS Q13, location): one premise error, reported where the premises meet (SPEC 8.2.3): at `func probe`, naming the clause
    [InlineData("rncp2o", Holder + NoCall + "func probe<T, U>(t: ref/T) -> i32\n    U.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>\n    U is T\n    T is Holder\n    let g = t.deep()\n    return noCall(g)\n", "InvalidConstraint_Kd: func probe<T, U>(t: ref/T) -> i32 <- U.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>")] // R7-C3 C3-1b (F's C2 rulings 284 (3), 294; DECISIONS Q13, location): one premise error, reported where the premises meet (SPEC 8.2.3): at `func probe`, naming the clause
    [InlineData("rncp2r", Holder + NoCall + "func probe<T, U>(t: ref/T) -> i32\n    T is Holder\n    T is U\n    U.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>\n    let g = t.deep()\n    return noCall(g)\n", "InvalidConstraint_Kd: func probe<T, U>(t: ref/T) -> i32 <- U.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>")] // R7-C3 C3-1b (F's C2 rulings 284 (3), 294; DECISIONS Q13, location): one premise error, reported where the premises meet (SPEC 8.2.3): at `func probe`, naming the clause
    [InlineData("rncp2s", Holder + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>\n    let g = t.deep()\n    return noCall(g)\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32 <- T.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>")] // R7-C3 C3-1b (F's C2 rulings 284 (3), 294; DECISIONS Q13, location): one premise error, reported where the premises meet (SPEC 8.2.3): at `func probe`, naming the clause
    [InlineData("nd2", NotHolder + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return noCall(g)\n", "")] // c2-5b: rejected before
    [InlineData("nd3", NotHolder + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep3()\n    return noCall(g)\n", "")] // c2-5b: rejected before
    [InlineData("nd2i", NotHolder + NoCall + "func probe<T, U>(t: ref/U) -> i32\n    U is T\n    T is Holder\n    let g = t.deep()\n    return noCall(g)\n", "")] // c2-5b: rejected before
    [InlineData("ndr2", "alias One\nalias Two\n" + NotHolder + Pick + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return pick(g)\n", "")] // c2-5b: rejected before
    [InlineData("tw17-sel", "alias One\nalias Two\n" + NotHolder + "internal group One\n    internal func sel<F>(f: ref/F) -> i32\n        F is Callable<(i32) -> i32>\n        return 1\ninternal group Two\n    internal func sel<F>(f: ref/F, tag: i32 = 0) -> i32\n        F is not Callable<(i32) -> i32>\n        return 2\n" + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return sel(g)\n", "")] // c2-5b: rejected before
    [InlineData("run-meth", "contract Leaf\n    associate F\n    Self.(Leaf).F is not Callable<(i32) -> i32>\ncontract Outer\n    associate In is Leaf\n    func inner(self: ref/Self) -> ref/Self.(Outer).In.(Leaf).F\n" + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Outer\n    let g = t.inner()\n    return noCall(g)\nstruct Box\n    public var n: i32 = 0\nstruct L\n    Self is Leaf\n    associate Leaf.F is Box\n    public var n: i32 = 0\nstruct S\n    Self is Outer\n    associate Outer.In is L\n    public var b: Box = Box.init()\n    public func inner(self: ref/Self) -> ref/Box\n        return self.b\nfunc run() -> i32\n    let s = S.init()\n    return probe<S>(s)\n", "")] // c2-5b: rejected before
    [InlineData("ncp2s", NotHolder + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next.(Holder).F is Callable<(i32) -> i32>\n    let g = t.deep()\n    return apply(g)\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32 <- T.(Holder).Next.(Holder).F is Callable<(i32) -> i32>")] // c2-5b: class 1, accepted before
    [InlineData("ncp3s", NotHolder + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next.(Holder).Next.(Holder).F is Callable<(i32) -> i32>\n    let g = t.deep3()\n    return apply(g)\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32 <- T.(Holder).Next.(Holder).Next.(Holder).F is Callable<(i32) -> i32>")] // c2-5b: class 1, accepted before
    [InlineData("ncp2i", NotHolder + Apply + "func probe<T, U>(t: ref/T) -> i32\n    T is Holder\n    U is T\n    U.(Holder).Next.(Holder).F is Callable<(i32) -> i32>\n    let g = t.deep()\n    return apply(g)\n", "InvalidConstraint_Kd: func probe<T, U>(t: ref/T) -> i32 <- U.(Holder).Next.(Holder).F is Callable<(i32) -> i32>")] // c2-5b: class 1, accepted before
    [InlineData("mc-nocall", NotHolder + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next.(Holder).F is Callable<(i32) -> i32>\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")] // c2-5b: class 1, accepted before
    [InlineData("tw15-midc", NotHolder + "func probe<T, U>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next is U\n    U.(Holder).F is Callable<(i32) -> i32>\n    return 0\n", "InvalidConstraint_Kd: func probe<T, U>(t: ref/T) -> i32")] // c2-5b: class 1, accepted before
    [InlineData("nd2-apply", NotHolder + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return apply(g)\n", "NoApplicableOverload_Kd: return apply(g)")] // c2-5b: UnprovenConstraint_Kd before (record selection, Q13: rejected on both)
    [InlineData("nd2-agree", NotHolder + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>\n    let g = t.deep()\n    return noCall(g)\n", "")]
    [InlineData("kd2-not", NotHolder + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return g(1)\n", "NotCallable_Kd: return g(1)")]
    [InlineData("nd1", NotHolder + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.near()\n    return noCall(g)\n", "")]
    [InlineData("nd2n-sig", NotHolder + NoCall64 + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return noCall64(g)\n", "UnprovenConstraint_Kd: return noCall64(g)")]
    [InlineData("nd2n-bare", HolderWithoutClause + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return noCall(g)\n", "UnprovenConstraint_Kd: return noCall(g)")]
    [InlineData("nd2n-pos", Holder + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return noCall(g)\n", "NoApplicableOverload_Kd: return noCall(g)")]
    [InlineData("nd0n-self", NotHolder + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    return noCall(t)\n", "UnprovenConstraint_Kd: return noCall(t)")]
    [InlineData("ndr2-pos", "alias One\nalias Two\n" + Holder + Pick + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return pick(g)\n", "")]
    [InlineData("ndr2n-bare", "alias One\nalias Two\n" + HolderWithoutClause + Pick + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return pick(g)\n", "UnprovenConstraint_Kd: return pick(g)")]
    [InlineData("ndr2n-sig", "alias One\nalias Two\n" + NotHolder + Pick64 + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    let g = t.deep()\n    return pick64(g)\n", "UnprovenConstraint_Kd: return pick64(g)")]
    [InlineData("ndr2n-self", "alias One\nalias Two\n" + NotHolder + Pick + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    return pick(t)\n", "UnprovenConstraint_Kd: return pick(t)")]
    [InlineData("ncp1s", NotHolder + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).F is Callable<(i32) -> i32>\n    let g = t.near()\n    return apply(g)\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("ncp2-sig", NotHolder + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next.(Holder).F is Callable<(i64) -> i32>\n    return 0\n", "")]
    [InlineData("ncp2-bare", HolderWithoutClause + Apply + "func probe<T>(t: ref/T) -> i32\n    T is Holder\n    T.(Holder).Next.(Holder).F is Callable<(i32) -> i32>\n    let g = t.deep()\n    return apply(g)\n", "")]
    [InlineData("na0", NeedNot + "func probe<G>(g: ref/G) -> i32\n    G is not Callable<(ref/i32) -> i32>\n    return needNot(g)\n", "")]
    [InlineData("na0two", NeedNot2 + "func probe<G>(g: ref/G) -> i32\n    G is not Callable<(ref/i32, ref/i32) -> i32>\n    return needNot2(g)\n", "")]
    [InlineData("na0r", "alias One\nalias Two\n" + PickRef + "func probe<G>(g: ref/G) -> i32\n    G is not Callable<(ref/i32) -> i32>\n    return pickr(g)\n", "")]
    [InlineData("na0p", NeedCall + "func probe<G>(g: ref/G) -> i32\n    G is Callable<(ref/i32) -> i32>\n    return needCall(g)\n", "")]
    [InlineData("na0i", NoCall + "func probe<G>(g: ref/G) -> i32\n    G is not Callable<(i32) -> i32>\n    return noCall(g)\n", "")]
    [InlineData("na0c", "func probe<G>(g: ref/G) -> i32\n    G is Callable<(ref/i32) -> i32>\n    G is not Callable<(ref/i32) -> i32>\n    return 0\n", "InvalidConstraint_Kd: func probe<G>(g: ref/G) -> i32")]
    [InlineData("na0n-sig", NeedNot + "func probe<G>(g: ref/G) -> i32\n    G is not Callable<(ref/i64) -> i32>\n    return needNot(g)\n", "UnprovenConstraint_Kd: return needNot(g)")]
    [InlineData("na0n-none", NeedNot + "func probe<G>(g: ref/G) -> i32\n    return needNot(g)\n", "UnprovenConstraint_Kd: return needNot(g)")]
    [InlineData("na0rn", "alias One\nalias Two\n" + PickRef + "func probe<G>(g: ref/G) -> i32\n    return pickr(g)\n", "UnprovenConstraint_Kd: return pickr(g)")]
    [InlineData("nw2i", HolderWithoutClause + NoCall + "func probe<T, U>(t: ref/T) -> i32\n    T is Holder\n    U is T\n    U.(Holder).Next.(Holder).F is not Callable<(i32) -> i32>\n    let g = t.deep()\n    return noCall(g)\n", "")]
    // SPEC 8.3.2, 8.10 (PLAN G1399): a premise over a chain of generic Contracts supplies the negation at its own Type argument.
    [InlineData("tw11-gen", "contract GHolder[9]<X>\n    associate Next is GHolder<X>\n    associate F\n    Self.(GHolder<X>).F is not Callable<(X) -> i32>\n    func deep(self: ref/Self) -> ref/Self.(GHolder<X>).Next.(GHolder<X>).F\n" + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is GHolder<i32>\n    let g = t.deep()\n    return noCall(g)\nfunc probeD<T>(t: ref/T) -> i32\n    T is GHolder<i64>\n    T.(GHolder<i64>).Next.(GHolder<i64>).F is Callable<(i32) -> i32>\n    return 0\n", "")]
    [InlineData("tw12-genarg", "contract GHolder[9]<X>\n    associate Next is GHolder<X>\n    associate F\n    Self.(GHolder<X>).F is not Callable<(X) -> i32>\n    func deep(self: ref/Self) -> ref/Self.(GHolder<X>).Next.(GHolder<X>).F\n" + NoCall + "func probe<T>(t: ref/T) -> i32\n    T is GHolder<i64>\n    let g = t.deep()\n    return noCall(g)\n", "UnprovenConstraint_Kd: return noCall(g)")]
    public void AContractsCallableClauseIsSuppliedAtEveryDepth(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ContractChain.Expand(program + "public func main() => ()\n"), records);

    // SPEC 10.8 call-signature matching, 10.1 (PLAN G2824): only the parts of S holding an unbound slot are matched; a part with none is
    // no evidence and fits by 10.7, the Callable Constraint at F proven at step 5. A candidate whose clause is Unknown there (T against B:
    // a distinct Type parameter is never Refuted, 8.2.3) stays unproven, never dropped so that another wins: strictly best it is an error
    // at the call, tied with a proven one the call is ambiguous (dev dropped it at step 3 and selected the second, printing 2). Each
    // misfit exit (the leaf, the slot by a qualifier, a receiver, a constructor and explicit Type arguments, the length place, the pair
    // target, the layer target) and each argument side (a closure, a generic premise, a Function Item; a waiting anonymous argument
    // beside, the Pending arm) has a row. The twins keep their candidate (`selected`): Proven, Refuted at each exit and kind of
    // difference (head, arity, Semantics, result, length, pair head), the Unknown candidate the worse one, an open own slot (matched;
    // conflicting evidence fails, 10.8 Solving) and the adaptations at a common Function Type, which judge their own fit. A written
    // header at F (the `an` rows; top-level or inside a Tuple, S complete or open) filters only where Refuted (10.5.4: InferClosureHeader
    // with the Callable judge's refutation), a Never result compatible (10.7); at a common Function Type its erasure's header fit decides,
    // at an open Type too (rv-ane-v, aneuo-v, opt-v: a literal at `Option<T>` fits no candidate there).
    [Theory]
    [InlineData("fa-i", "alias One\nalias Two\n" + B + Free + "(B) -> i32" + FreeKeep + Go + "    let g = func (x: T) -> i32 => 1\n    return each(g@ref)\n", "UnprovenConstraint_Kd: return each(g@ref)", 0)]
    [InlineData("fa-v", "alias One\nalias Two\n" + B + Free + "(B) -> i32" + FreeKeep + Go + "    let g = func (x: B) -> i32 => 1\n    return each(g@ref)\n", "", 1)]
    [InlineData("far-v", "alias One\nalias Two\n" + B + Free + "(i64) -> i32" + FreeKeep + Go + "    let g = func (x: B) -> i32 => 1\n    return each(g@ref)\n", "", 2)]
    [InlineData("clh2-i", HU + Go + "    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(g@ref, 0@i32)", 0)]
    [InlineData("sqr-v", HU + Go + "    let g = func (x: B) -> i32 => 1\n    return H<i64>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("ip-v", HU + Go + "    T is B\n    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "", 1)]
    [InlineData("ar-v", HU + Go + "    let g = func (x: B, y: i64) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("sm-v", B + "struct H<U>\n" + Member + "(ref/U) -> i32" + MemberKeep + Go + "    let g = func (x: uniq/B) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("rh-v", B + "struct H<U>\n" + Member + "(U) -> i64" + MemberKeep + Go + "    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("ga-i", HU + "func go<T, G>(t: Option<T>, g: ref/G) -> i32\n    G is Callable<ref, (B) -> i32>\n    return H<T>.each(g, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(g, 0@i32)", 0)]
    [InlineData("fi-i", HU + "func bf(x: B) -> i32 => 1\n" + Go + "    return H<T>.each(bf, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(bf, 0@i32)", 0)]
    [InlineData("mi-i", B + "struct H<U>\n    public init() => ()\n    public func each<F, K>(self: ref/Self, f: ref/F, k: K) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F>(self: ref/Self, f: ref/F, k: i32, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    let h = H<T>.init()\n    let g = func (x: B) -> i32 => 1\n    return h.each(g@ref, 0@i32)\n", "UnprovenConstraint_Kd: return h.each(g@ref, 0@i32)", 0)]
    [InlineData("ct-i", B + "struct W<U, G, K>\n    public let k: i32\n    public init(g: ref/G, a: Option<K>)\n        G is Callable<ref, (U) -> i32>\n        self.k = 1\n    public init(g: ref/G, a: Option<i32>, tag: i32 = 0) => self.k = 2\nfunc go<T, G>(t: Option<T>, g: ref/G) -> i32\n    G is Callable<ref, (B) -> i32>\n    let w = W<T, G, i32>.init(g, .None)\n    return w.k\n", "UnprovenConstraint_Kd: let w = W<T, G, i32>.init(g, .None)", 0)]
    [InlineData("fx-o-i", Explicit + "    let g: (B) -> i32 = func (x: B) -> i32 => 1\n    return each<T, (B) -> i32>(g@ref)\n", "UnprovenConstraint_Kd: return each<T, (B) -> i32>(g@ref)", 0)]
    [InlineData("fx-o-v", Explicit + "    let g: (T) -> i32 = func (x: T) -> i32 => 1\n    return each<T, (T) -> i32>(g@ref)\n", "", 1)]
    [InlineData("rq-i", RequireK + "(Self) -> i32" + RequireB + "(B) -> i32" + RequireGo, "UnprovenConstraint_Kd: return T.each(g@ref, 5)", 0)]
    [InlineData("rqr-v", RequireK + "(i64) -> i32" + RequireB + "(i64) -> i32" + RequireGo, "", 2)]
    [InlineData("ln-i", "alias One\nalias Two\n" + B + Free + "(ref/[4 of i32]) -> i32" + FreeKeep + "func go<length M>() -> i32\n    let g = func (x: ref/[M of i32]) -> i32 => 1\n    return each(g@ref)\n", "UnprovenConstraint_Kd: return each(g@ref)", 0)]
    [InlineData("lnr-v", "alias One\nalias Two\n" + B + Free + "(ref/[4 of i32]) -> i32" + FreeKeep + "func go<length M>() -> i32\n    let g = func (x: ref/[3 of i32]) -> i32 => 1\n    return each(g@ref)\n", "", 2)]
    [InlineData("pt-i", B + "struct H<s/U>\n    s is owner or ref\n" + Member + "(U) -> i32" + MemberKeep + GoPair + "    s2 is owner or ref\n    let g = func (y: B) -> i32 => 1\n    return H<s2/T>.each(g@ref, 0@i32)\n", "UnprovenConstraint_Kd: return H<s2/T>.each(g@ref, 0@i32)", 0)]
    [InlineData("pt-v", B + "struct H<s/U>\n    s is owner or ref\n" + Member + "(U) -> i32" + MemberKeep + GoPair + "    s2 is owner or ref\n    let g = func (y: T) -> i32 => 1\n    return H<s2/T>.each(g@ref, 0@i32)\n", "", 1)]
    [InlineData("pl-i", B + "struct H<s/U>\n    s is owner or ref or uniq\n" + Member + "(s/B) -> i32" + MemberKeep + GoPair + "    s2 is ref or uniq\n    let g = func (y: ref/B) -> i32 => 1\n    return H<s2/T>.each(g@ref, 0@i32)\n", "UnprovenConstraint_Kd: return H<s2/T>.each(g@ref, 0@i32)", 0)]
    [InlineData("pl-v", B + "struct H<s/U>\n    s is owner or ref or uniq\n" + Member + "(s/B) -> i32" + MemberKeep + GoPair + "    s2 is ref or uniq\n    let g = func (y: s2/B) -> i32 => 1\n    return H<s2/T>.each(g@ref, 0@i32)\n", "", 1)]
    [InlineData("plr-v", B + "struct H<s/U>\n    s is owner or ref or uniq\n" + Member + "(s/B) -> i32" + MemberKeep + GoPair + "    s2 is uniq\n    let g = func (y: ref/B) -> i32 => 1\n    return H<s2/T>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("ps2r-v", B + "struct H<s/U>\n" + Member + "(s/U) -> i32" + MemberKeep + GoPair + "    s2 is uniq\n    let g = func (y: ref/B) -> i32 => 1\n    return H<s2/T>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("mx-i", B + "struct H<U>\n    public func each<V, F>(f: ref/F, k: i32) -> i32\n        F is Callable<ref, (U, V) -> i32>\n        return 1\n" + KeepMember + Go + "    let g = func (x: B, y: i64) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(g@ref, 0@i32)", 0)]
    [InlineData("nx-i", B + "struct P2<X, Y>\n    public init() => ()\nstruct H<U>\n    public func each<V, F>(f: ref/F, k: i32) -> i32\n        F is Callable<ref, (P2<U, V>) -> i32>\n        return 1\n" + KeepMember + Go + "    let g = func (x: P2<B, i64>) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(g@ref, 0@i32)", 0)]
    [InlineData("gp-v", B + "func each<V, F>(f: ref/F) -> i32\n    F is Callable<ref, (V) -> i32>\n    return 1\nfunc each<F>(f: ref/F, tag: i32 = 0) -> i32\n    return 2\n" + Go + "    let g = func (x: T) -> i32 => 1\n    return each(g@ref)\n", "", 1)]
    [InlineData("clo2-v", "alias One\nalias Two\n" + B + "internal group One\n    internal func each<U, F>(u: Option<U>, f: ref/F) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\ninternal group Two\n    internal func each<U, F>(u: Option<U>, f: ref/F, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    let g = func (x: B) -> i32 => 1\n    let none: Option<T> = .None\n    return each(none@move, g@ref)\n", "", 2)]
    [InlineData("wk-v", B + "struct H<U>\n    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F, K>(f: ref/F, k: K) -> i32\n        return 2\n" + Go + "    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("dfx-i", B + "struct H<U>\n    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F, K>(f: ref/F, k: K, tag: i64 = 0) -> i32\n        F is Callable<ref, (B) -> i32>\n        return 2\n" + Go + "    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@ref, 0@i32)\n", "AmbiguousBinding_Kd: return H<T>.each(g@ref, 0@i32)", 0)]
    [InlineData("dfx-v", B + "struct H<U>\n    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F, K>(f: ref/F, k: K, tag: i64 = 0) -> i32\n        F is Callable<ref, (B) -> i32>\n        return 2\n" + Go + "    let g = func (x: B) -> i32 => 1\n    return H<i64>.each(g@ref, 0@i32)\n", "", 2)]
    [InlineData("inc-i", B + "func each<F>(f: ref/F, a: i32, b: ref/i64) -> i32\n    F is Callable<ref, (B) -> i32>\n    return 1\nfunc each<F>(f: ref/F, a: ref/i64, b: i32) -> i32 => 2\n" + Go + "    let g = func (x: T) -> i32 => 1\n    return each(g@ref, 5, 6)\n", "AmbiguousBinding_Kd: return each(g@ref, 5, 6)", 0)]
    [InlineData("pw-o-i", B + "struct H<U>\n    public func each<F, K>(f: ref/F, k: (i32) -> i32, n: K) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F>(f: ref/F, k: (i32) -> i32, n: i32, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    T is Owned\n    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@ref, func (x: i32) -> i32 => x, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(g@ref, func (x: i32) -> i32 => x, 0@i32)", 0)]
    [InlineData("er-o-v", Erasure + "    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@move)\n", "", 2)]
    [InlineData("ae-o-v", Erasure + "    return H<T>.each(func (x: B) -> i32 => 1)\n", "", 2)]
    [InlineData("ft-o-v", Erasure + "    let h: (B) -> i32 = func (x: B) -> i32 => 1\n    return H<T>.each(h@move)\n", "", 2)]
    [InlineData("an-i", HU + Go + "    return H<T>.each(func (x: B) -> i32 => 1, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(func (x: B) -> i32 => 1, 0@i32)", 0)]
    [InlineData("an-v", HU + Go + "    return H<T>.each(func (x: T) -> i32 => 1, 0@i32)\n", "", 1)]
    [InlineData("anr-v", HU + Go + "    return H<B>.each(func (x: i64) -> i32 => 1, 0@i32)\n", "", 2)]
    [InlineData("ano-i", B + "struct H<U>\n    public func each<F, K>(f: F, k: K) -> i32\n        F is Callable<owner, (U) -> i32>\n        return 1\n    public func each<F>(f: F, k: i32, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    return H<T>.each(func (x: B) -> i32 => 1, 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(func (x: B) -> i32 => 1, 0@i32)", 0)]
    [InlineData("andx-i", B + "struct H<U>\n    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F, K>(f: ref/F, k: K, tag: i64 = 0) -> i32\n        F is Callable<ref, (B) -> i32>\n        return 2\n" + Go + "    return H<T>.each(func (x: B) -> i32 => 1, 0@i32)\n", "AmbiguousBinding_Kd: return H<T>.each(func (x: B) -> i32 => 1, 0@i32)", 0)]
    [InlineData("andr-v", B + "struct H<U>\n    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F, K>(f: ref/F, k: K, tag: i64 = 0) -> i32\n        F is Callable<ref, (B) -> i32>\n        return 2\n" + Go + "    return H<i64>.each(func (x: B) -> i32 => 1, 0@i32)\n", "", 2)]
    [InlineData("andr2-v", B + "struct H<U>\n    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F, K>(f: ref/F, k: K, tag: i64 = 0) -> i32\n        F is Callable<ref, (B) -> i32>\n        return 2\n" + Go + "    return H<i64>.each(func (x: i64) -> i32 => 1, 0@i32)\n", "", 1)]
    [InlineData("anp-v", HU + Go + "    T is B\n    return H<T>.each(func (x: B) -> i32 => 1, 0@i32)\n", "", 1)]
    [InlineData("ann-v", HU + Go + "    return H<T>.each(func (x: T) -> Never => $abort(\"no\"), 0@i32)\n", "", 1)]
    [InlineData("anar-v", HU + Go + "    return H<B>.each(func (x: B, y: B) -> i32 => 1, 0@i32)\n", "", 2)]
    [InlineData("anrh-v", HU + Go + "    return H<B>.each(func (x: B) -> i64 => 1, 0@i32)\n", "", 2)]
    [InlineData("anrs2-i", B + "struct H<U>\n" + Member + "(i32) -> U" + MemberKeep + Go + "    return H<T>.each(func (x: i32) -> B => $abort(\"no\"), 0@i32)\n", "UnprovenConstraint_Kd: return H<T>.each(func (x: i32) -> B => $abort(\"no\"), 0@i32)", 0)]
    [InlineData("anos-v", B + "struct H<U>\n    public func each<F, V>(f: ref/F) -> i32\n        F is Callable<ref, (U, V) -> i32>\n        return 1\n    public func each<F>(f: ref/F, tag: i32 = 0) -> i32\n        F is Callable<ref, (i64, i32) -> i32>\n        return 2\n" + Go + "    return H<B>.each(func (x: i64, y) -> i32 => 1)\n", "", 2)]
    [InlineData("anosb-v", B + "struct H<U>\n    public func each<F, V>(f: ref/F) -> i32\n        F is Callable<ref, (U, V) -> i32>\n        return 1\n    public func each<F>(f: ref/F, tag: i32 = 0) -> i32\n        F is Callable<ref, (i64, i32) -> i32>\n        return 2\n" + Go + "    return H<B>.each(func (x: i64, y: i32) -> i32 => 1)\n", "", 2)]
    [InlineData("rv-ane-v", B + "struct H<U>\n    public func each<V>(f: (U, V) -> i32) -> i32\n        return 1\n    public func each(f: (i64, i32) -> i32, tag: i32 = 0) -> i32\n        return 2\nfunc go() -> i32\n    return H<B>.each(func (x: i64, y) -> i32 => 1)\n", "", 2)]
    [InlineData("tupr-v", B + "struct H<U>\n    public func each<F, K>(p: (F, i32), k: K) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n    public func each<F>(p: (F, i32), k: i32, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    return H<B>.each((func (x: i64) -> i32 => 1, 5), 0@i32)\n", "", 2)]
    [InlineData("tup-i", B + "struct H<U>\n    public func each<F>(p: (F, i32)) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\n" + Go + "    return H<T>.each((func (x: B) -> i32 => 1, 5))\n", "UnprovenConstraint_Kd: return H<T>.each((func (x: B) -> i32 => 1, 5))", 0)]
    [InlineData("sma-v", B + "struct H<U>\n" + Member + "(U) -> i32>\n        return 1\n    public func each<F>(f: ref/F, k: i32, tag: i32 = 0) -> i32\n        F is Callable<ref, (ref/B) -> i32>\n        return 2\n" + Go + "    return H<B>.each(func (x: ref/B) -> i32 => 1, 0@i32)\n", "", 2)]
    [InlineData("aneuo-v", B + "struct H<U>\n    public func each<V>(f: (U, V) -> i32) -> i32\n        return 1\n    public func each(f: (B, i32) -> i32, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    T is Owned\n    return H<T>.each(func (x: B, y) -> i32 => 1)\n", "", 2)]
    [InlineData("aneubo-v", B + "struct H<U>\n    public func each<V>(f: (U, V) -> i32) -> i32\n        return 1\n    public func each(f: (B, i32) -> i32, tag: i32 = 0) -> i32\n        return 2\n" + Go + "    T is Owned\n    return H<T>.each(func (x: B, y: i32) -> i32 => 1)\n", "", 2)]
    [InlineData("opt-v", "func each<T>(x: Option<T>) -> i32\n    return 1\nfunc each(x: (i32) -> i32, tag: i32 = 0) -> i32\n    return 2\nfunc go() -> i32\n    return each(func (x: i32) -> i32 => x)\n", "", 2)]
    public void AnUnprovenPartOfSNeverDropsItsCandidate(string form, string program, string records, int selected)
    {
        var source = program + "public func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
        if (selected > 0)
        {
            var root = MinimalEmissionTest.Analyze(source).Kotonoha.RootKoto;
            var call = Assert.Single(KotoTree.Walk(root).OfType<InvocationKoto>(), static x => x.CallOf()?.Target.Name == "each");
            var candidates = KotoTree.Walk(root).OfType<FunctionKoto>().Where(static x => x.Name == "each").ToList();
            Assert.Equal((form, selected), (form, candidates.IndexOf((FunctionKoto)call.CallOf()!.Target.Declaration!) + 1));
        }
    }

    // One signature with a shared and an exclusive receiver is one candidate, and forwarding several signatures makes no call.
    [Theory]
    [InlineData("func one<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<uniq, (i32) -> i32>\n    return action(1)\nfunc inc(value: i32) -> i32 => value + 1\npublic func main() -> ()\n    require one(inc) == 2 else => $abort(\"b\")\n    Console.writeLine(\"done\")\n")]
    [InlineData("func both<F>(action: ref/F) -> ()\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i64>\n    return ()\nfunc outer<G>(action: ref/G) -> ()\n    G is Callable<(i32) -> i32>\n    G is Callable<(i64) -> i64>\n    both(action)\n" + Main)]
    public void OneSignatureOrNoCallIsAccepted(string source)
        => Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
}
