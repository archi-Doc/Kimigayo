// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 8.3, 15.6.1: a Callable Constraint whose proof fails only in the Origin part of its whole-contract comparison is Unknown, never
// Refuted, and reports the Constraint code UnprovenConstraint_Kd at the value whose Type binds F, naming the clause, the member and the
// relation with both ends, instead of NoApplicableOverload_Kd.
public class CallableConstraintRecordTest(ITestOutputHelper output)
{
    private const string Apply = "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> ref/i32>\n    let r = f()\n    return r@follow\n";

    private const string ApplyInput = "func apply<F>(f: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    let r = f(x)\n    return r@follow\n";

    [Theory]
    [InlineData("EnvironmentResult", Apply + "public func main() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply(f@ref)\n", "f@ref", "the result", "closure", "call receiver", "static", "hidden environment receiver (SPEC 8.10)")]
    [InlineData("CapturedBorrow", Apply + "public func main() -> ()\n    let n = 7\n    let f = func [n@ref] () => n\n    let v = apply(f@ref)\n", "f@ref", "the result", "borrow", "n", "static", "judged from the premises alone")]
    [InlineData("EnvironmentOverInput", ApplyInput + "public func main() -> ()\n    let n = 7\n    let f = func [n] (x: ref/i32) => n@ref\n    let m = 1\n    let v = apply(f@ref, m@ref)\n", "f@ref", "the result", "closure", "call receiver", "ref/i32", "hidden environment receiver (SPEC 8.10)")]
    [InlineData("FixedInput", "func callIt<F>(f: uniq/F, x: ref/i32) -> i32\n    F is Callable<uniq, (ref/i32) -> ref/i32>\n    let r = f(x)\n    return r@follow\nfunc use(x: ref/i32) -> i32\n    let start: ref{x}/i32 = x\n    var c = func [var start] (n: ref{x}/i32) -> ref{x}/i32\n        let old = start\n        start = n\n        return old\n    return callIt(c@uniq, x)\npublic func main() -> ()\n    let a: i32 = 3\n    Console.writeLine(\"\\(use(a@ref))\")\n", "c@uniq", "the 1st parameter", "omitted", "ref/i32", "x", "judged from the premises alone")]
    [InlineData("FixedParameter", "func apply<F>(f: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref/i32) -> i32>\n    return f(x)\nfunc pick(x: ref{static}/i32) -> i32 => x@follow\npublic func main() -> ()\n    let m = 1\n    let v = apply(pick, m@ref)\n", "pick", "the 1st parameter", "omitted", "ref/i32", "static", "judged from the premises alone")]
    [InlineData("FixedResult", "func callIt<F>(f: ref/F, y: ref/i32) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    let r = f(y)\n    return r@follow\nfunc use(x: ref/i32) -> i32\n    let c = func (n: ref/i32) -> ref{x}/i32 => x\n    let local: i32 = 4\n    return callIt(c@ref, local@ref)\npublic func main() -> ()\n    let a: i32 = 3\n    Console.writeLine(\"\\(use(a@ref))\")\n", "c@ref", "the result", "expression", "x", "ref/i32", "judged from the premises alone")]
    [InlineData("Condition", "contract C\n    func go(self: ref/Self) -> i32\nstruct S<F>\n    public init() => ()\n    Self is C when F is Callable<() -> ref/i32>\n        public func go(self: ref/Self) -> i32 => 1\nfunc wrap<F>(f: ref/F) -> S<F> => S<F>.init()\npublic func main() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = wrap(f@ref).go()\n", "wrap(f@ref).go()", "the result", "closure", "call receiver", "static", "hidden environment receiver (SPEC 8.10)")]
    public void AnOriginOnlyCallableFailureIsTheConstraintRecord(string name, string source, string at, string member, string longerKind, string longer, string shorter, string note)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        output.WriteLine($"{name}: {error.Note}");
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), DiagnosticCategory.Proof, at), (error.Code, error.Category, Text(source, error.Span)));
        var reason = error.Reason!;
        Assert.Equal(["subject", "constraint", "member", "relation", "longer", "shorter"], reason.Select(static x => x.Name));
        Assert.StartsWith("F is Callable<", reason[1].Value, StringComparison.Ordinal);
        Assert.Equal((member, "outlives"), (reason[2].Value, reason[3].Value));
        Assert.Equal((longerKind, longer), (reason[4].Origin, reason[4].Value));
        Assert.Equal(shorter, reason[5].Value);
        var constraint = Assert.Single(error.Related!, static x => x.Role == "constraint");
        Assert.StartsWith("F is Callable<", Text(source, constraint.Span), StringComparison.Ordinal);
        Assert.Contains(error.Related!, static x => x.Role == "origin");
        Assert.Contains(note, error.Note, StringComparison.Ordinal);

        // SPEC 8.10: a Callable signature writes no Origin braces, so no repair candidate is offered.
        Assert.Null(error.Repairs);
    }

    // SPEC 8.3, 15.6.1 (PLAN G492-a (ii); the owner's O-363 (a), O-385 (a)): a captured `let` view's slot is its region, so a contract
    // record names the comparison's end as held, the region, related at the local's name (DIAGNOSTICS, Origin relations) with no Borrow
    // related (R4-M133's display is a relation record's), as its `var view` twin does; CapturedBorrow above keeps the captured Borrow's record.
    [Fact]
    public void ACapturedLetViewIsNamedAsItsRegion()
    {
        var source = Apply + "public func main() -> ()\n    let n = 7\n    let view = n@ref\n    let f = func [view] () => view\n    let v = apply(f@ref)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "f@ref"), (error.Code, Text(source, error.Span)));
        Assert.Contains("the result requires the omitted Origin of view outlives static", error.Note, StringComparison.Ordinal);
        Assert.Equal(new SourceSpan(source.IndexOf("view =", StringComparison.Ordinal), 4), Assert.Single(error.Related!, static x => x.Role == "origin").Span);
    }

    // SPEC 23.1, 15.6.1: a per-call Origin of a known signature has no name, so the record shows it at the argument that gives the function: the
    // function itself, the object that keeps it, or the call where the receiver keeps it; never at the callee's F.
    [Theory]
    [InlineData("take(bounded)", "bounded")]
    [InlineData("give(Job.init(bounded))", "Job.init(bounded)")]
    [InlineData("Job.init(bounded).lend()", "Job.init(bounded).lend()")]
    [InlineData("Shelf.init(Job.init(bounded))", "Job.init(bounded)")]
    public void AnOriginOfAKeptFunctionIsNamedAtItsHolder(string use, string holder)
    {
        const string Clause = "F is Callable<(ref/i32) -> T>\n", End = "return $abort(\"never\")\n";
        var source = "struct Job<F>\n    public let work: F\n    public init(work: F) => self.work = work@move\n    public func lend<T>(self: ref/Self) -> T\n        " + Clause + "        " + End +
            "struct Shelf<T, F>\n    " + Clause + "    public let job: Job<F>\n    public init(job: Job<F>) => self.job = job@move\n" +
            "func give<T, F>(job: ref/Job<F>) -> T\n    " + Clause + "    " + End + "func take<T, F>(job: F) -> T\n    " + Clause + "    " + End +
            "func bounded(n: ref/i32) -> ref{origin s}/i32\n    n outlives s\n    return n\npublic func main() -> ()\n    let r = " + use + "\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnprovenConstraint_Kd), error.Code);
        Assert.Contains($"outlives the omitted Origin of {holder};", error.Note, StringComparison.Ordinal);
        Assert.Contains(error.Related!, x => x.Role == "origin" && x.Span == new SourceSpan(source.LastIndexOf(holder, StringComparison.Ordinal), holder.Length));
    }

    // SPEC 10.5, 8.3: an Unknown Constraint proves neither applicability nor its negation, so another applicable candidate is not selected;
    // the one pending candidate's record explains the call.
    [Fact]
    public void AnUnknownCallableProofNeverSelectsAnotherCandidate()
    {
        var source = "alias One\nalias Two\ninternal group One\n    internal func apply<F>(f: ref/F) -> i32\n        F is Callable<() -> ref/i32>\n        let r = f()\n        return r@follow\ninternal group Two\n    internal func apply<F>(f: ref/F, extra: i32 = 0) -> i32 => 0\npublic func main() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply(f@ref)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "f@ref"), (error.Code, Text(source, error.Span)));
    }

    // SPEC 10.8, 10.1 (PLAN G2824): a part of S with no unbound slot is no evidence, so a lone candidate whose clause is Unknown there (U
    // fixed to T, at the argument's B) is selected and its obligation unproven: the Constraint record at the call (dev refused the
    // candidate, NoApplicableOverload_Kd). An open own slot is matched: V bound to T by `t` and to B by the signature is conflicting
    // evidence, and the candidate stays inapplicable (10.8 Solving). A written header is judged the same (an1-i; dev dropped it). A header
    // whose result leaves V unbound is refused for that slot alone (10.6, 10.8), with no header record of its own.
    [Theory]
    [InlineData("struct H<U>\n    public func each<F>(f: ref/F) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\nfunc go<T>() -> i32\n    let g = func (x: B) -> i32 => 1\n    return H<T>.each(g@ref)\n", "H<T>.each(g@ref)", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("func each<V, F>(v: ref/V, f: ref/F) -> i32\n    F is Callable<ref, (V) -> i32>\n    return 1\nfunc go<T>(t: ref/T) -> i32\n    let g = func (x: B) -> i32 => 1\n    return each(t, g@ref)\n", "each(t, g@ref)", nameof(DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData("struct H<U>\n    public func each<F>(f: ref/F) -> i32\n        F is Callable<ref, (U) -> i32>\n        return 1\nfunc go<T>() -> i32\n    return H<T>.each(func (x: B) -> i32 => 1)\n", "H<T>.each(func (x: B) -> i32 => 1)", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("struct H<U>\n    public func each<F, V>(f: ref/F) -> i32\n        F is Callable<ref, (U) -> V>\n        return 1\nfunc go<T>() -> i32\n    return H<T>.each(func (x: B) => 1)\n", "H<T>.each(func (x: B) => 1)", nameof(DiagnosticCode.UnboundTypeArgument_Kd))]
    public void ALoneCandidatesUnknownPartIsItsObligation(string program, string at, string code)
    {
        var source = "struct B\n    public init() => ()\n" + program + "public func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, at), (error.Code, Text(source, error.Span)));
    }

    // SPEC 10.1, 10.4 step 4 (O-1228 (A)): a candidate whose Callable clause is Unknown by an Origin is compared as though it applies, also beside a
    // waiting anonymous argument. Where the other candidate leaves fewer defaults, that one is selected and the Unknown clause is never owed;
    // where the first one is the only one or leaves fewer defaults, it is selected and owes the clause: the Constraint record at the
    // argument (a fact-less UnprovenConstraint_Kd at the call before). An omitted header Type rests on that record.
    [Fact]
    public void AnUnknownProofOfAWorseCandidateIsNotOwed()
        => Assert.True(DiagnosticCorpus.Check(Apply2("internal group Two\n    internal func apply2<F, G>(f: ref/F, g: ref/G) -> i32 => 0\n", "func (k: i32) -> i32 => k + 1")).Accepted);

    [Theory]
    [InlineData("internal group Two\n", "func (k: i32) -> i32 => k + 1")]
    [InlineData("internal group Two\n    internal func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0, more: i32 = 0) -> i32 => 0\n", "func (k: i32) -> i32 => k + 1")]
    [InlineData("internal group Two\n", "func (k) => k + 1")]
    public void AnUnknownProofIsOwedByTheSelectedCandidate(string other, string waiting)
    {
        var source = Apply2(other, waiting);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "f@ref"), (error.Code, Text(source, error.Span)));
        Assert.Contains("hidden environment receiver", error.Note, StringComparison.Ordinal);
    }

    // SPEC 10.1, 8.3 (PLAN G924 AF-2; F's ruling 90): a call whose selection an Unknown clause defers is bound again when its result is
    // used, and that attempt equals the first: its anonymous function still waits, so nothing is selected past the Unknown and each
    // call keeps its own record (both calls were accepted by the check while the first attempt's anonymous function was bound alone).
    [Fact]
    public void ADeferredSelectionBoundAgainKeepsItsRecord()
    {
        var source = "func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0) -> i32\n    F is Callable<() -> ref/i32>\n    G is Callable<(i32) -> i32>\n    let r = f()\n    return g(r@follow)\npublic func main() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply2(f@ref, func (k: i32) -> i32 => k + 1)\n    let w = apply2(f@ref, func (k: i32) -> i32 => k + 2)\n    Console.writeLine(\"\\(v) \\(w)\")\n";
        var output = DiagnosticCorpus.Check(source);
        Assert.False(output.Accepted);
        Assert.Equal(2, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, error => Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "f@ref"), (error.Code, Text(source, error.Span))));
    }

    // SPEC 10.1, 10.4 step 4 (O-1228 (A)): the same for any other Unknown clause that no waiting argument leaves open: beside a candidate that leaves
    // fewer defaults it is not owed; beside one that leaves more, it is; without Callable facts the record is at the call.
    [Theory]
    [InlineData("", false)]
    [InlineData(", extra: i32 = 0, more: i32 = 0", true)]
    public void AnUnknownOwnedProofIsOwedByTheSelectedCandidate(string defaults, bool owed)
    {
        var source = "alias One\nalias Two\ninternal group One\n    internal func apply<T, G>(v: T, g: ref/G, extra: i32 = 0) -> i32\n        T is Owned\n        G is Callable<(i32) -> i32>\n        return g(1)\ninternal group Two\n    internal func apply<T, G>(v: T, g: ref/G" + defaults + ") -> i32 => 0\n" +
            "func caller(p: ref/i32) -> i32 => apply(p, func (k: i32) -> i32 => k + 1)\npublic func main() => ()\n";
        var output = DiagnosticCorpus.Check(source);
        Assert.Equal(!owed, output.Accepted);
        if (!owed)
        {
            return;
        }

        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "apply(p, func (k: i32) -> i32 => k + 1)"), (error.Code, Text(source, error.Span)));
    }

    // SPEC 8.10, 10.7: a structural mismatch is still a Refuted proof, so the candidate does not apply.
    [Fact]
    public void AStructuralMismatchStaysInapplicable()
    {
        var source = Apply + "public func main() -> ()\n    let f = func () => 7\n    let v = apply(f@ref)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.NoApplicableOverload_Kd), "apply(f@ref)"), (error.Code, Text(source, error.Span)));
    }

    // SPEC 8.3, 15.6.1 (G216 (a) U2.1 f2-3 and f2-4, census #25): a Callable clause that is Unknown only in the Origin part is the
    // Constraint's one record at its use, from its proof's own U fact (design-r2 Amendments 4 and 5): the clause and the member, at a
    // written Type (f2-3) and at a Function Item reference (f2-4, whose record named only the clause before: a SPEC-faithful change of
    // evidence, the more precise record, not a weakening); each twin binds F to a signature that fits.
    [Theory]
    [InlineData("struct H<F>\n    F is Callable<(ref/i32) -> i32>\n    public init() => ()\nfunc use(h: ref/{0}) -> i32 => 0\npublic func main() => ()\n", "H<{0}>")]
    [InlineData("func pick<F>() -> i32\n    F is Callable<(ref/i32) -> i32>\n    return 0\npublic func main() -> ()\n    let p = {0}\n", "pick<{0}>")]
    public void ACallableClauseIsRecordedFromItsProof(string template, string form)
    {
        var use = string.Format(CultureInfo.InvariantCulture, form, "(ref{static}/i32) -> i32");
        var source = string.Format(CultureInfo.InvariantCulture, template, use);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), DiagnosticCategory.Proof, use), (error.Code, error.Category, Text(source, error.Span)));
        Assert.Equal(["subject", "constraint", "member", "relation", "longer", "shorter"], error.Reason!.Select(static x => x.Name));
        Assert.Equal(["F is Callable<(ref/i32) -> i32>", "the 1st parameter", "outlives", "ref/i32", "static"], error.Reason!.Skip(1).Select(static x => x.Value));
        var fits = string.Format(CultureInfo.InvariantCulture, template, string.Format(CultureInfo.InvariantCulture, form, "(ref/i32) -> i32"));
        Assert.True(DiagnosticCorpus.Check(fits).Accepted);
    }

    // SPEC 8.3, 23.1.2 (G216 (a) U2.1 r2-5, G351, BU's B1): a reference's Constraint record has one channel, from the one clause fact at
    // the clause list's combined verdict: the first Unknown clause F, whose U fact gives the member, also when a later clause is Unknown
    // (G, another Callable clause; T, an Owned clause without a U fact). Before, the later clause's record replaced F's.
    [Theory]
    [InlineData("    G is Callable<(ref/i32) -> i32>\n", "(ref{static}/i32) -> i32")]
    [InlineData("    G is Owned\n", "T")]
    public void AReferencesRecordIsItsFirstClauseAtTheVerdict(string second, string argument)
    {
        var use = $"pick<(ref{{static}}/i32) -> i32, {argument}>";
        var source = "func pick<F, G>() -> i32\n    F is Callable<(ref/i32) -> i32>\n" + second + "    return 0\n" +
            "func use<T>(x: T) -> i32\n    let p = " + use + "\n    return 0\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), DiagnosticCategory.Proof, use), (error.Code, error.Category, Text(source, error.Span)));
        Assert.Equal(["F is Callable<(ref/i32) -> i32>", "the 1st parameter", "outlives", "ref/i32", "static"], error.Reason!.Skip(1).Select(static x => x.Value));
    }

    // SPEC 23.1: the record and its related locations reach the CLI, the language server and JSON.
    [Fact]
    public void EveryOutputCarriesTheCallableRecord()
    {
        var source = Apply + "public func main() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply(f@ref)\n";
        var check = DiagnosticCorpus.Check(source);
        var record = Assert.Single(check.Diagnostics);
        var result = new DiagnosticResult(check.Diagnostics, check.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        Assert.Contains("UnprovenConstraint_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains(" = constraint: ", console.Text, StringComparison.Ordinal);
        Assert.Contains("the closure's call receiver outlives static", console.Text, StringComparison.Ordinal);

        var identity = SourceIdentity.FromPath(check.Sources[record.Source].Path);
        var plain = Assert.Single(DiagnosticPlacement.Place(check, [identity], identity, false)[identity]);
        Assert.Equal((record.Code, record.Display!.Range), (plain.Code, plain.Range));
        var withRelated = Assert.Single(DiagnosticPlacement.Place(check, [identity], identity, true)[identity]);
        Assert.Equal(record.Related!.Length, withRelated.RelatedInformation!.Length);

        var json = System.Text.Json.JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("\"constraint\"", json, StringComparison.Ordinal);
        Assert.Equal(result, System.Text.Json.JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.DiagnosticResult));
    }

    // SPEC 8.10, 10.7: the counterparts whose contracts hold run: a Copied result, and a result over the per-call input.
    [Theory]
    [InlineData("Copied", "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n    return f()\nlet n = 7\nlet f = func [n] () => n\nrequire apply(f@ref) == 7 else => $abort(\"copied\")")]
    [InlineData("PerCallInput", ApplyInput + "let m = 5\nlet f = func (x: ref/i32) => x\nrequire apply(f@ref, m@ref) == 5 else => $abort(\"input\")")]
    [InlineData("AnyBorrowParameter", "func apply<F>(f: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref/i32) -> i32>\n    return f(x)\nfunc pick(x: ref/i32) -> i32 => x@follow\nlet m = 4\nrequire apply(pick, m@ref) == 4 else => $abort(\"parameter\")")]
    [InlineData("Waiting", "func apply2<F, G>(f: ref/F, g: ref/G) -> i32\n    F is Callable<() -> i32>\n    G is Callable<(i32) -> i32>\n    return g(f())\nlet n = 7\nlet f = func [n] () => n\nrequire apply2(f@ref, func (k: i32) -> i32 => k + 1) + apply2(f@ref, func (k) => k + 2) == 17 else => $abort(\"waiting\")")]
    public void ContractsThatHoldRun(string name, string source)
        => ScalarEmissionTest.EmitFixture("CallableConstraintRecord" + name, source, string.Empty);

    // The waiting-argument check runs on every Unknown proof that a waiting argument leaves open; a warm rebind of a valid program that
    // takes it allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmWaitingCallableSelectionAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("alias One\nalias Two\ninternal group One\n    internal func apply2<F, G>(f: ref/F, g: ref/G) -> i32\n        F is Callable<() -> i32>\n        G is Callable<(i32) -> i32>\n        return g(f())\ninternal group Two\n    internal func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0) -> i32\n        F is Callable<() -> i32>\n        G is Callable<(i32) -> i32>\n        return 0\nlet n = 7\nlet f = func [n] () => n\nrequire apply2(f@ref, func (k: i32) -> i32 => k + 1) + apply2(f@ref, func (k) => k + 2) == 17 else => $abort(\"warm\")");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    private static string Apply2(string other, string waiting)
        => "alias One\nalias Two\ninternal group One\n    internal func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0) -> i32\n        F is Callable<() -> ref/i32>\n        G is Callable<(i32) -> i32>\n        let r = f()\n        return g(r@follow)\n" + other +
            "public func main() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply2(f@ref, " + waiting + ")\n    Console.writeLine(\"\\(v)\")\n";

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
