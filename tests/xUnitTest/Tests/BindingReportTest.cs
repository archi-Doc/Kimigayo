// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// R7-E1: Binding's problem records (docs/dev/DIAGNOSTICS.md 4.1): one problem per check key, a retried or abandoned attempt, and the facts the
// adapter reads. MinimalEmissionTest.Analyze asserts that no fact site of an analyzed program was id-less.
public sealed class BindingReportTest
{
    private const string Import = "group Native\n    #LibraryImport(\"kernel32\", \"VirtualProtect\")\n    public unsafe func imported(a: bool) -> i32\n";

    // review-r2's `wrapped` shape (Finding 3): need's T is Copy for Wrap<S<C>> rests on C is Callable<() -> ref/i32>, whose closure
    // result borrows its hidden environment receiver. Invalid: SPEC 8.10 and 15.6.1 make that Origin part Unknown, never Refuted, and
    // SPEC 8.3.3 rejects an Unknown at Final, so the record is UnprovenConstraint_Kd at need's argument, the value whose Type binds T.
    private const string Wrapped = "struct S<C>\n    public init() => ()\n    Self is Copy when C is Callable<() -> ref/i32>\n" +
        "struct Wrap<T>\n    public init() => ()\n    Self is Copy when T is Copy\nfunc need<T>(value: T) -> ()\n    T is Copy\n    return\n" +
        "func wrap<F>(f: ref/F) -> Wrap<S<F>> => Wrap<S<F>>.init()\npublic func main() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    need(wrap(f@ref))\n";

    private static readonly SourceRef Subject = new(0, 5);
    private static readonly SourceRef Other = new(0, 6);
    private static readonly DiagnosticRequirement Mismatch = DiagnosticRequirement.Binding(BindingRequirement.TypeMismatch);
    private static readonly DiagnosticRequirement Located = DiagnosticRequirement.Binding(BindingRequirement.Unsupported);
    private static readonly DiagnosticRequirement Internal = DiagnosticRequirement.Binding(BindingRequirement.Internal);
    private static readonly DiagnosticRequirement Unproven = DiagnosticRequirement.Binding(BindingRequirement.UnprovenConstraint);

    [Fact]
    public void AKeyHasOneProblemAndKeepsItsFacts()
    {
        var report = new BindingReport();
        var first = report.Add(Problem(Subject, Mismatch), [new(ProblemFactKind.Span, Subject, 1)]);
        Assert.Equal(first, report.Add(Problem(Subject, Mismatch), [new(ProblemFactKind.Span, Subject, 1)]));
        Assert.Equal(1, report.Count);
        Assert.Equal(1, Assert.Single(report.Facts(first).ToArray()).Value);
        Assert.Equal(first, report.Find(Subject, Mismatch, 0));
        Assert.Equal(-1, report.Find(Subject, Mismatch, 1));
        Assert.Equal(-1, report.Find(Subject, Located, 0));
        Assert.Equal(-1, report.Find(Other, Mismatch, 0));
    }

    // DIAGNOSTICS 4.3: for one key the code and facts are equal, a Type-valued fact by its Type and not its kept index; anything else is a
    // broken contract, and the problem keeps its first report.
    [Theory]
    [InlineData(DiagnosticCode.Unsupported_Kd, (byte)ProblemFactKind.Actual, 0, 1)]
    [InlineData(DiagnosticCode.TypeMismatch_Kd, (byte)ProblemFactKind.Expected, 0, 1)]
    [InlineData(DiagnosticCode.TypeMismatch_Kd, (byte)ProblemFactKind.Actual, 1, 1)]
    [InlineData(DiagnosticCode.TypeMismatch_Kd, (byte)ProblemFactKind.Actual, 0, 0)]
    [InlineData(DiagnosticCode.TypeMismatch_Kd, (byte)ProblemFactKind.Actual, 0, 2)]
    [InlineData(DiagnosticCode.TypeMismatch_Kd, (byte)ProblemFactKind.Instance, 1, 1, (byte)ProblemFactKind.Instance)] // R7-E2 E2-5b: an Instance fact, by its Type.
    public void ADifferingReportOfAKeyIsABrokenContract(DiagnosticCode code, byte kind, int type, int count, byte kept = (byte)ProblemFactKind.Actual)
    {
        var report = new BindingReport();
        BoundType[] types = [BoundType.Boolean, BoundType.Unit];
        var fact = new ProblemFact((ProblemFactKind)kept, Other, report.Keep(types[0]));
        var first = report.Add(Problem(Subject, Mismatch), [fact]);
        Assert.Equal(first, report.Add(Problem(Subject, Mismatch), [fact with { Value = report.Keep(types[0]) }]));
        Assert.Equal(1, report.Count);

        var differing = Enumerable.Repeat(new ProblemFact((ProblemFactKind)kind, Other, report.Keep(types[type])), count).ToArray();
        Assert.Equal(-1, report.Add(Problem(Subject, Mismatch) with { Code = code }, differing));
        Assert.Equal([first, report.Find(Subject, Internal, 0)], Chain(report, Subject));
        Assert.Equal(DiagnosticCode.InternalInvariant_Kd, report.Problem(report.Find(Subject, Internal, 0)).Code);
        Assert.Same(types[0], report.Value(Assert.Single(report.Facts(first).ToArray())));
    }

    // DIAGNOSTICS 4.3 (AF-3b's Checked fact, ProblemFact.cs): a Checked fact is equal by its expected Type and its part's outcome, not by its
    // packed kept index; another Type or outcome is a broken contract.
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(1, false, false)]
    [InlineData(0, true, false)]
    public void ACheckedFactIsEqualByItsTypeAndOutcome(int type, bool ambiguous, bool equal)
    {
        var report = new BindingReport();
        BoundType[] types = [BoundType.Boolean, BoundType.Unit];
        var first = report.Add(Problem(Subject, Mismatch), [new(ProblemFactKind.Checked, Other, report.KeepChecked(types[0], false))]);
        var again = report.Add(Problem(Subject, Mismatch), [new(ProblemFactKind.Checked, Other, report.KeepChecked(types[type], ambiguous))]);
        Assert.Equal(equal ? first : -1, again);
        Assert.Equal((types[0], false), report.Checked(Assert.Single(report.Facts(first).ToArray())));
    }

    // A further problem at a subject (one rule, Condition; R7-E2 E2-3b): an equal problem keeps its condition and adds nothing; new facts take
    // their check's condition, or the one after the subject's last when that is taken (an Origin record and a refining Contract's inherited
    // conflicts from 0); a retried attempt starts over.
    [Fact]
    public void AFurtherProblemIsNumberedAfterItsSubjectsLast()
    {
        var report = new BindingReport();
        OriginRecord first = new(null, new(null!, new(Binding.ComparisonFailureKind.Position, 0), null!, null!, false));
        OriginRecord second = new(null, new(null!, new(Binding.ComparisonFailureKind.Position, 1), null!, null!, false));
        ProblemFact[] recorded = [new(ProblemFactKind.OriginRecord, Subject, report.Keep(first))];
        ProblemFact[] again = [new(ProblemFactKind.OriginRecord, Subject, report.Keep(first))];
        ProblemFact[] further = [new(ProblemFactKind.OriginRecord, Subject, report.Keep(second))];
        Assert.Equal(1, report.Condition(Problem(Subject, Mismatch, 1), recorded));
        var kept = report.Add(Problem(Subject, Mismatch, 1), recorded);
        Assert.Equal(1, report.Condition(Problem(Subject, Mismatch, 1), again));
        Assert.Equal(kept, report.Add(Problem(Subject, Mismatch, 1), again)); // The same record kept again is equal, not a defect.
        Assert.Equal(2, report.Condition(Problem(Subject, Mismatch, 1), further));
        Assert.Equal(2, report.Condition(Problem(Subject, Mismatch), further));
        Assert.Equal(1, report.Condition(Problem(Other, Mismatch, 1), recorded));
        Assert.Equal(0, report.Condition(Problem(Other, Mismatch), recorded));
        report.Add(Problem(Other, Mismatch)); // A first failure without facts is a problem too.
        Assert.Equal(1, report.Condition(Problem(Other, Mismatch), recorded));
        report.Unlink(Subject);
        Assert.Equal(1, report.Condition(Problem(Subject, Mismatch, 1), recorded));
    }

    [Fact]
    public void ASubjectsProblemsAreInRecordingOrder()
    {
        var report = new BindingReport();
        int[] added =
        [
            report.Add(Problem(Subject, Mismatch)),
            report.Add(Problem(Other, Mismatch)),
            report.Add(Problem(Subject, Located)),
            report.Add(Problem(Subject, Mismatch, 1)),
        ];
        Assert.Equal([added[0], added[2], added[3]], Chain(report, Subject));
        Assert.Equal([added[1]], Chain(report, Other));
    }

    [Fact]
    public void KeptValuesAreTheFactsValues()
    {
        var report = new BindingReport();
        BoundType[] values = [BoundType.Boolean, BoundType.Unit];
        ProblemFact[] facts = [new(ProblemFactKind.Actual, Other, report.Keep(values[0])), new(ProblemFactKind.Expected, Other, report.Keep(values[1]))];
        var problem = report.Add(Problem(Subject, Mismatch), facts);
        Assert.Same(values[0], report.Value(report.Facts(problem)[0]));
        Assert.Same(values[1], report.Value(report.Facts(problem)[1]));
    }

    // A retried attempt: the subject's problems leave its chain and the key index, and the attempt records under the same key.
    [Fact]
    public void ARetriedAttemptRecordsItsOwnFacts()
    {
        var report = new BindingReport();
        var first = report.Add(Problem(Subject, Mismatch), [new(ProblemFactKind.Span, Subject, 1)]);
        report.Add(Problem(Other, Mismatch));
        Assert.Equal((first, first, -1), report.Unlink(Subject));
        Assert.Equal(-1, report.First(Subject));
        Assert.Equal(-1, report.Find(Subject, Mismatch, 0));
        var second = report.Add(Problem(Subject, Mismatch), [new(ProblemFactKind.Span, Subject, 2)]);
        Assert.NotEqual(first, second);
        Assert.Equal(2, Assert.Single(report.Facts(second).ToArray()).Value);
        Assert.Equal(second, report.Find(Subject, Mismatch, 0));
        Assert.Equal([second], Chain(report, Subject));
    }

    // SPEC 23.1.2 (R7-E5 c2-rw; R4-M132): a problem's causes are no part of its identity: a report over another cause is the first's problem,
    // numbered as it, never a defect, and its causes are the union; a report without one leaves none, whichever came first.
    [Theory]
    [InlineData(true, true, 2)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    [InlineData(false, false, 0)]
    public void AProblemsCausesAreNoPartOfItsIdentity(bool first, bool second, int causes)
    {
        var report = new BindingReport();
        ProblemFact part = new(ProblemFactKind.Span, Subject, 1);
        ProblemFact[] recorded = first ? [part, new(ProblemFactKind.Cause, Other, -1)] : [part];
        ProblemFact[] again = second ? [part, new(ProblemFactKind.Cause, Subject, -1)] : [part];
        var kept = report.Add(Problem(Subject, Mismatch), recorded);
        Assert.Equal(0, report.Condition(Problem(Subject, Mismatch), again));
        Assert.Equal(kept, report.Add(Problem(Subject, Mismatch), again));
        Assert.Equal(1, report.Count);
        Assert.Equal([part], report.Facts(kept).ToArray());
        Assert.Equal(causes, report.Causes(kept).Length);
        Assert.Equal(1, report.Condition(Problem(Subject, Mismatch), [new(ProblemFactKind.Span, Subject, 2), .. again[1..]])); // Another part is another problem.
    }

    // SPEC 8.5.1, 8.5.5, 23.1.2 (R7-E5 c2-rw): the associated Type C that S never specifies is S's own record beside the failed
    // associated declarations of K's ancestors, whose one record names both (the use's part is the last of them).
    [Fact]
    public void AnOwnRecordStaysBesideOneThatNamesTwoCauses()
        => Assert.Equal(
            "2*ExpectedSyntax_Kd 1*InvalidAssociatedType_Kd",
            DiagnosticCorpus.RecordProfile("contract R\n    func r(self: ref/Self) -> i32\ncontract Q\n    associate B(b, _) is i32\ncontract P : R\n    associate A(a, _) is i32\ncontract K : P, Q\n    associate C(step)\nstruct S\n    Self is K\n    public func r(self: ref/Self) -> i32 => 1\n"));

    // SPEC 23.1.2 (R7-E5 c2-rw): a check names the failed input that it read, so its record goes where that input's is reported: a loop's
    // limit over its ambiguous entry call (SPEC 14.6.2), an omitted parameter Type over the failed call that expects its closure, an
    // Expected-target conversion over its target's limit, a join over a branch that the parser supplied, a specification over its failed
    // Contract reference, a value call or Case construction over a Field whose Type fails only at the Definition deadline, a use's proof
    // over a failed declaration, a Case construction over an invalid enum, a payload Type that did not form or a list in which the parser
    // skipped text, as an array literal's length and a call do, an interpolated write over its writer, a construction over its Struct's
    // base clause, whose Constraints are judged after it (SPEC 6.3.6), a member of an omitted parameter's value whose Type the failed call
    // does not give, an associated Type missing in a Contract whose parent failed at any level, where that parent may have the name (SPEC
    // 8.4.3), an applied projection over its failed Contract reference (SPEC 8.5.2), and a join or a call over an `if` or `match` whose
    // first condition or subject the parser supplied (SPEC 14.7, 14.8). What a whole declaration answers stays: a Case's arity beside a
    // failed payload Type (SPEC 6.5.2), and a name that no parent has beside a failed one, or a Struct or an enum beside its failed
    // Constraint; a qualifier that formed no Type was not searched. A written argument's misfit, the argument count and a refused receiver
    // stay beside such an `if`, as the misfit under a written condition does, whatever failed in it and with an absent body (an omitted
    // `else` is `else => ()`); so does the count of written parts, whatever failed in one. An omitted capture list's limit stays too, which
    // reads no failed input (SPEC 7.7.2). Of a cycle of associated Types the first record stands (SPEC 8.5.5), and its uses rest on it.
    [Theory]
    [InlineData("contract Sh\n    func intoIterator(self: Self) -> i32\nfunc f<T>(b: T) -> ()\n    T is IntoIterable\n    T is Sh\n    for x in b@move => ()\n", "1*AmbiguousBinding_Kd")]
    [InlineData("func f()\n    var y = 1\n    missing(y, func (a) => a)\n", "1*UnresolvedBinding_Kd")]
    [InlineData("func f() -> ()\n    let x = (return)@objref\n", "1*Unsupported_Kd")]
    [InlineData("contract C\n    associate X\nfunc c<T, U>(x: T.(C).X, u: ref/U) -> i32\n    T is C\n    U is C\n    U.(C).X is i32\n    T.(C).X is Copy\n    let g = func () -> i32\n        let k = x@ref\n        return 0\n    return g()\n", "1*InvalidCaptureBinding_Kd 1*Unsupported_Kd")]
    [InlineData("func g(x: string, y: string = if (1 => x else => \"b\") => ()\n", "1*MissingSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("contract C<T>\n    associate Item\nstruct S<U>\n    Self is C<i32> when U is Copy\n        associate C.Item is i32\n", "1*AssociatedTypeInferenceFailed_Kd 1*TypeMismatch_Kd")]
    [InlineData("struct Holder<s/T, U>\n    s is value or valueborrow\n    public let first: s/T\n    public let other: s/U\n    public init(first: s/T, other: s/U)\n        self.first = first@move\n        self.other = other@move\nfunc run(g: (string) -> i32) -> i32\n    let x: i32 = 1\n    let y: i64 = 2\n    let h = Holder<ref/i32, i64>.init(x@ref, y@ref)\n    return g(h.other)\n", "1*MissingOriginBinding_Kd")]
    [InlineData("struct Holder<s/T, U>\n    s is value or valueborrow\n    public let first: s/T\n    public let other: s/U\n    public init(first: s/T, other: s/U)\n        self.first = first@move\n        self.other = other@move\nfunc run() -> i32\n    let x: i32 = 1\n    let y: i64 = 2\n    let h = Holder<ref/i32, i64>.init(x@ref, y@ref)\n    let o: Option<string> = .Some(h.other, 1)\n    return 0\n", "1*MissingOriginBinding_Kd")]
    [InlineData("contract C\n    associate X\nstruct S\n    Self is C\n    associate C.X is S.(C).X\n", "1*InvalidAssociatedType_Kd")]
    [InlineData("contract C<F>\n    associate X\nstruct S\n    Self is C<(ref/i32) -> i32>\n    associate X is Option<S.(C<(ref/i32) -> i32>).X>\n", "1*InvalidAssociatedType_Kd")] // A reference's own quantified Origin is no input (SPEC 6.1.4, 15.3.4; DECISIONS R7-M659): as `C` above, and four more.
    [InlineData("contract C<F>\n    associate X\nstruct S\n    Self is C<(ref/i32) -> i32>\n    associate X is raw/S.(C<(ref/i32) -> i32>).X\n", "1*InvalidAssociatedType_Kd")]
    [InlineData("contract C<F>\n    associate X\nstruct S\n    Self is C<(ref/i32) -> i32>\n    associate X is Option<U.(C<(ref/i32) -> i32>).X>\nstruct U\n    Self is C<(ref/i32) -> i32>\n    associate X is Option<S.(C<(ref/i32) -> i32>).X>\n", "1*InvalidAssociatedType_Kd")]
    [InlineData("contract C<F>\n    associate X\nstruct S\n    Self is C<(ref/i32) -> i32>\n    associate X is Option<U.(C<(ref/i32) -> i32>).X>\nstruct U\n    Self is C<(ref/i32) -> i32>\n    associate X is i32\nfunc f(x: S.(C<(ref/i32) -> i32>).X) -> Option<i32> => x\n", "clean")]
    [InlineData("contract C<F>\n    associate X\nstruct S {a}\n    Self is C<(ref/i32, ref/i32 during a) -> i32>\n    associate X is i32\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n    public func g(self: ref/Self, x: Self.(C<(ref/i32, ref/i32 during a) -> i32>).X) -> i32 => x\n", "clean")]
    [InlineData("contract D\ncontract C\n    associate X\nstruct Box<A>\n    Self is C when A is D\n        associate C.X is A\nfunc needD<V>(v: ref/V) -> ()\n    V is D\nfunc f<U>(u: ref/U) -> ()\n    Box<U>.(C).X is D\n    needD(u)\n", "1*InvalidConstraint_Kd")]
    [InlineData("enum G<T>\n    T is Missing\n    C(T)\nfunc f() -> ()\n    let a = G<i32>.C(1)\n", "1*UnresolvedBinding_Kd")]
    [InlineData("enum E\n    A(Missing)\nfunc f() -> ()\n    let a = E.A(1)\n    let b = E.A(1, 2)\n", "1*TypeMismatch_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("enum E\n    B(i32, i32)\nfunc f() -> ()\n    let a: E = .B(1, , 2)\n", "1*ExpectedSyntax_Kd")]
    [InlineData("func g(w: Missing) -> ()\n    let r = $tryWrite(w, \"p\")\n", "1*UnresolvedBinding_Kd")]
    [InlineData("struct N\n    public var v: i32 = 0\nopen struct Base<T>\n    T is Equatable\n    protected init() => ()\nstruct Leaf: Base<N>\nfunc f() -> ()\n    let leaf = Leaf.init()\n", "1*UnsatisfiedConstraint_Kd")]
    [InlineData("struct Box\n    public let v: i32\nfunc stop() -> Never => $abort(\"stop\")\nfunc p<s/W>(m: s/W, n: (s/Box) -> i32) -> i32\n    return 0\nfunc f<t/U>(k: t/U, u: U) -> i32\n    t is owner or ref\n    U is Owned\n    return p<U>(u@move, func (x) => x.v)\n", "1*UnprovenConstraint_Kd")]
    [InlineData("public contract C\n    associate X\n    associate Y\npublic struct S\n    Self is C\n    public var next: Option<S.(C).X>\n    associate X is Option<S.(C).Y>\n    associate Y is Option<S.(C).X>\n", "1*InvalidAssociatedType_Kd")]
    [InlineData("struct Outer<T>\n    public contract C\n        associate Item(a) is i32\nfunc f<U>(value: ref/U during a) -> U.(Outer<Missing>.C).Item(a)\n    U is Outer<i32>.C\n    return 42\n", "1*UnresolvedBinding_Kd")]
    [InlineData("contract HasPair\n    func take(self: ref/Self, x: i32)\nstruct W\n    Self is HasPair\n    public init() => ()\n    public func take(self: ref/Self, x: ) => ()\n", "1*ExpectedSyntax_Kd")] // log-rec3: the pending match reads the failed signature.
    [InlineData("contract HasPair\n    Self is Copy\n    func take(self: ref/Self, x: i32)\nstruct W\n    Self is HasPair\n    public init() => ()\n    public func take(self: ref/Self, x: ) => ()\n", "1*ExpectedSyntax_Kd 1*UnsatisfiedConstraint_Kd")] // cf-ref: a refuted part reads none.
    [InlineData("contract HasPair\n    func take(self: ref/Self, x: i32)\nstruct W<U>\n    Self is HasPair\n    public init() => ()\n    public func take(self: ref/Self, x: Missing) => ()\nfunc need<T, V>(t: T, v: V) -> ()\n    V is Copy\n    T is HasPair\nfunc f<U>(u: U) => need(W<U>.init(), u@move)\n", "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")] // h8-two: U is not proven Copy, whatever the parameter is.
    [InlineData("contract HasPair\n    associate E\n    Self.E is Copy\n    func take(self: ref/Self, x: i32)\nstruct W<T>\n    Self is HasPair\n    associate HasPair.E is T\n    public init() => ()\n    public func take(self: ref/Self, x: Missing) => ()\n", "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")] // h8-cl: nor is T, at the clause.
    [InlineData("contract HasPair\n    func take(self: ref/Self, x: i32)\nstruct V<T>\n    public init() => ()\n    Self is HasPair when T is Copy\n        public func take(self: ref/Self, x: Missing) => ()\nfunc need<T>(t: T) -> ()\n    T is HasPair\nfunc f<T>(t: T) => need(V<T>.init())\nfunc g() => need(V<string>.init())\n", "1*NoApplicableOverload_Kd 1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")] // h8-cd
    [InlineData("contract K\n    func k(self: ref/Self, x: i32) -> i32\ncontract HasPair : K\n    func take(self: ref/Self, x: i32)\nstruct W\n    Self is HasPair\n    public init() => ()\n    public func k(self: ref/Self, x: ) -> i32 => 1\n    public func take(self: ref/Self, x: i32) => ()\n", "1*ExpectedSyntax_Kd")] // cf-anc: an ancestor that gives no witness is its own verdict.
    [InlineData("contract D: Missing\n    X is i32\n    func f() -> X\n", "1*UnresolvedBinding_Kd")]
    [InlineData("contract C<T>\n    associate X\ncontract D: C<Missing>\n    X is i32\n    Z is i32\n", "2*UnresolvedBinding_Kd")]
    [InlineData("contract P: Missing\ncontract D: P\n    X is i32\n", "1*UnresolvedBinding_Kd")]
    [InlineData("contract P<T>: Missing\n    func m(self: ref/Self) -> i32\nfunc u<T>(x: T) -> T.X\n    T is P<i32>\n    return x\n", "1*UnresolvedBinding_Kd")]
    [InlineData("contract C<T>\n    associate X\ncontract B: C<Missing>\n    associate Y\ncontract D: B\n    X is i32\n    Y is i32\n    Z is i32\nfunc a<T>() -> T.(D).Z\n    T is D\n    $abort(\"a\")\n", "3*UnresolvedBinding_Kd")]
    [InlineData("struct N\n    public var v: i32 = 0\ngroup G\n    public struct Box<T>\n        T is Equatable\n        public init() => ()\nstruct Box<T>\n    T is Equatable\n    public init() => ()\nenum E<T>\n    T is Equatable\n    A(T)\nfunc f() -> ()\n    let a = Box<N>.nope()\n    let b = G.Box<N>.nope()\n    let c = E<N>.Nope(1)\n    let d = Box<N>.nope\n    let e = E<N>.Nope\n", "5*UnresolvedBinding_Kd 5*UnsatisfiedConstraint_Kd")]
    [InlineData("struct Box<T>\n    public init() => ()\nfunc f() -> ()\n    let a = Box<Missing>.nope()\n    let b = Box<Missing>.nope\n", "2*UnresolvedBinding_Kd")]
    [InlineData("func f(a: i32, b: bool, c: bool) -> ()\n    let x = if => a else => b\n    let y = if c => a else if => b else => a\n", "2*ExpectedSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("func f(a: i32, b: bool) -> ()\n    let x = match\n        1 => a\n        _ => b\n", "1*MissingSyntax_Kd")]
    [InlineData("func g(x: i32) -> () => ()\nfunc f(b: bool) -> ()\n    g(if => b else => b)\n", "1*ExpectedSyntax_Kd")]
    [InlineData("func g(x: i32, y: i32) -> () => ()\nfunc f(a: i32) -> ()\n    g(\"s\", if => a else => a)\n    g(a, a, if => a else => a)\n", "2*ExpectedSyntax_Kd 2*NoApplicableOverload_Kd")]
    [InlineData("struct S\n    public init() => ()\n    public func inc(self: uniq/Self, x: i32) -> () => ()\nfunc f(s: ref/S, b: bool) -> ()\n    s.inc(if => b else => b)\n", "1*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("func g(x: i32) -> () => ()\nfunc f(b: bool) -> ()\n    let v = (b and )\n    g(if v => b else => b)\n    g(if (b and ) => b else => b)\n", "2*ExpectedSyntax_Kd 2*NoApplicableOverload_Kd")]
    [InlineData("func g(x: i32) -> () => ()\nfunc f(b: bool, c: bool, n: i32) -> ()\n    g(if (b c) => b else => b)\n    g(if 1 < n < 3 => b else => b)\n    g(if b => else => \"s\")\n", "1*ChainedComparison_Kd 2*ExpectedSyntax_Kd 3*NoApplicableOverload_Kd")]
    [InlineData("func f(a: i32, c: bool) -> ()\n    let x: string = if c =>\n", "1*MissingSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("func f(a: i32, c: bool) -> ()\n    let x: string = if c => a\n", "1*TypeMismatch_Kd")]
    [InlineData("enum E\n    P(i32, i32)\nfunc f(a: i32) -> ()\n    let x = E.P(1 < a < 3)\n    let y = E.P(1 2)\n", "1*ChainedComparison_Kd 1*ExpectedSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("func g(x: i32, y: i32) -> () => ()\nfunc f(a: i32) -> ()\n    g(1 < a < 3)\n    g(1 2)\n    g(x: a, a)\n", "1*ChainedComparison_Kd 1*ExpectedSyntax_Kd 1*MisplacedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("func f(a: i32) -> ()\n    let x: [2 of bool] = [1 < a < 3]\n    let y: [2 of i32] = [1 2]\n", "1*ChainedComparison_Kd 1*ExpectedSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("enum E\n    P(i32, i32)\nfunc f() -> ()\n    let x = E.P(x: 1 2)\n", "1*ExpectedSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("enum E\n    N\nfunc f() -> ()\n    let x = E.N(1 2)\n", "1*ExpectedSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("enum E\n    P(i32, i32)\nfunc f() -> ()\n    let x = E.P(1, 2 3, 4)\n", "1*ExpectedSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("enum E\n    P(i32, i32)\nfunc f() -> ()\n    let x = E.P(1, , 2)\n", "1*ExpectedSyntax_Kd")]
    [InlineData("func f() -> ()\n    let x: [2 of i32] = [1, 2 3, 4]\n", "1*ExpectedSyntax_Kd 1*TypeMismatch_Kd")]
    [InlineData("func g(x: i32, y: i32) -> () => ()\nfunc f() -> ()\n    g(1, 2 3, 4)\n    g(1, 2 3)\n", "2*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("contract K\nenum E\n    P(i32, i32)\nfunc f(a: i32) -> ()\n    let x = E.P(match a)\n    let y = E.P(exit to )\n    let z = E.P(label z: )\n    let w = E.P(a.(K).)\n", "2*ExpectedSyntax_Kd 1*InvalidTypeFormation_Kd 1*LabelTargetExpected_Kd 1*TransferTargetExpected_Kd 4*TypeMismatch_Kd")]
    [InlineData("func f(a: i32, b: bool) -> ()\n    let x: [2 of bool] = [1 < a < 3 b]\n", "1*ChainedComparison_Kd 1*ExpectedSyntax_Kd")]
    [InlineData("func noev<T, V>(x: V) -> () => ()\nfunc f(b: bool) -> ()\n    noev<i32>(if => b else => b)\n", "1*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("struct N\n    public init() => ()\nfunc cpt<T>(x: i32) -> ()\n    T is Copy\nfunc f(b: bool) -> ()\n    cpt<N>(if => b else => b)\n    cpt<i32>(if => b else => b)\n", "2*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("struct N\n    public init() => ()\nstruct Bx<T>\n    public func sm(x: i32) -> ()\n        T is Copy\nfunc f(b: bool) -> ()\n    Bx<N>.sm(if => b else => b)\n    Bx<i32>.sm(if => b else => b)\n", "2*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("struct N\n    public init() => ()\nstruct Cq<T>\n    public init(x: i32)\n        T is Copy\nfunc f(b: bool) -> ()\n    let c = Cq<N>.init(if => b else => b)\n    let d = Cq<i32>.init(if => b else => b)\n", "2*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("struct N\n    public init() => ()\nopen struct Bc<T>\n    public init(x: i32)\n        T is Copy\nstruct De: Bc<N>\n    public init(b: bool) : base(if => b else => b) => ()\n", "1*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("func cpt<T>(x: i32) -> ()\n    T is Copy\nfunc f<V>(v: V, b: bool) -> ()\n    cpt<V>(if => b else => b)\n", "1*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("struct N\n    public init() => ()\nstruct Bz<T>\n    public func r<U>(x: i32) -> Option<U>\n        T is Copy\n        return .None\nfunc f(b: bool) -> ()\n    let p: Option<i32> = Bz<N>.r(if => b else => b)\n    let q: Option<i32> = Bz<i32>.r(if => b else => b)\n", "2*ExpectedSyntax_Kd 1*NoApplicableOverload_Kd")]
    public void ARecordGoesWhereItsNamedInputIsReported(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 23.1.2 (R7-E5 c2-rw): an Error proof names what it read as failed, so its use's record goes where that input's is reported: over a
    // Contract or a Type whose clause failed (SPEC 8.6.1), a cycle of parents (8.4.3), a duplicate clause (8.6.1), a layout cycle and an associated
    // Type without its Origin; an enum's inferred argument, a specialization, a loop's Subject and a fill over a failed conformance; a method over
    // its parameter's projection; and a height limit at the use (8.3.3). Two structs' cycles are two first records, whatever else the first reads.
    // A clause's miss that names a Name no check failed stands, and the conformance conditional on it rests on it.
    [Theory]
    [InlineData("public contract C\npublic contract Marker: Copy\n    string is Copy\npublic struct Target<T>\n    T is Marker\n    Self is C\n", "1*UnsatisfiedConstraint_Kd")]
    [InlineData("contract Z\n    func z(self: ref/Self) -> i32\ncontract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nstruct S\n    i32 is Z\n    public init() => ()\nstruct H\n    Self is C\n    associate C.Item is S\n    public init() => ()\n    public func get(self: ref/Self) -> S => S.init()\nfunc read<T>(t: ref/T) -> T.Item\n    T is C\n    return t.get()\nfunc use(h: ref/H) -> S => read(h)\n", "1*UnsatisfiedConstraint_Kd")]
    [InlineData("contract A: A\ncontract B: A\n", "1*CyclicBinding_Kd")]
    [InlineData("func view(x: ref/i32) -> ref/i32 => x\nfunc f(p: ref/i32) -> i32\n    let r: (ref/i32) -> ref/i32 during static = label b: do\n        let z = pick(p)\n        exit to b view\n    func h(v: ref/i32 during r) -> i32 => 0\n    func pick(v: ref/i32 during r) -> i32 => 0\n    return 0\n", "2*InvalidOriginBinding_Kd 1*UnprovenOriginContract_Kd")] // A local read again before its Type stands: its value's Origin record stays.
    [InlineData("contract A\n    func f(self: ref/Self) -> i32\ncontract A: A\ncontract C: A\n", "1*CyclicBinding_Kd 1*DuplicateBinding_Kd")]
    [InlineData("contract K<R>\n    associate X\n    func f(self: ref/Self, x: ref/R) -> Self.X\nstruct Inner<T>\n    let t: T\nstruct S<T>\n    Self is K<i32>\n    associate K<i32>.X is Inner<i32>\n    Self is K<T>\n    associate K<T>.X is Inner<T>\n    public func f(self: ref/Self, x: ref/i32) -> Inner<i32> => $abort(\"x\")\n", "1*DuplicateBinding_Kd")]
    [InlineData("contract C\n    associate Item\nstruct Box<T>\n    T is C\n    public var next: Option<T.(C).Item>\n    public init() => self.next = .None\nstruct S\n    Self is C\n    associate C.Item is Box<S>\n", "1*InvalidInlineLayout_Kd")]
    [InlineData("contract C\n    associate A\ncontract L\n    associate Item(step)\ncontract K\nstruct Y\nstruct W<T>\ngroup G\n    struct V<T>\nstruct Q\nstruct S<Z>\n    Self is K when Q.(L).Item(a) is K\n", "1*MissingOriginBinding_Kd 1*UnsatisfiedConstraint_Kd")]
    [InlineData("contract K\n    func need(self: ref/Self) -> i32\nstruct Bad\n    public init() => ()\n    Self is K\nenum E<T>\n    T is K\n    A(T)\nfunc h() -> ()\n    let e = E.A(Bad.init())\n    return\n", "1*MissingContractImplementation_Kd")]
    [InlineData("contract K\n    func need(self: ref/Self) -> i32\nstruct Bad\n    public init() => ()\n    Self is K\nfunc k<T>(x: T) -> i32\n    T is K\n    return 0\nspecialize func k<Bad>(x: Bad) -> i32 => 1\n", "1*MissingContractImplementation_Kd")]
    [InlineData("struct Bad\n    public init() => ()\n    Self is IntoIterable\nfunc h(b: Bad) -> ()\n    for x in b@move\n        ()\n    return\n", "2*MissingContractImplementation_Kd")]
    [InlineData("struct Bad\n    public init() => ()\n    Self is Copy\n    let v: Nope\nfunc h(b: Bad) -> ()\n    let a = [2 of b]\n    return\n", "1*UninitializedPlace_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("contract Has\n    associate Item\nstruct Box<T>\n    public init() => ()\n    T is Copy\n    Self is Has\n    associate Item is i32\nstruct NC\n    public init() => ()\nstruct S\n    public init() => ()\n    public func m(self: ref/Self, x: Box<NC>.(Has).Item) -> ()\n        return\n", "2*UnsatisfiedConstraint_Kd")]
    [InlineData("public contract C\npublic struct Target<T>\n    Self is C when T is Future, T.(Future).Item is Copy\n", "2*UnresolvedBinding_Kd")]
    [InlineData("contract F<W>\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F<S>\n    public var tag: i32 = 0\ncontract D<U>\n    Q is D<Option<U>>\n", "1*AnalysisLimit_Kd")]
    [InlineData("func need<T>(x: T)\n    T is Owned\n    ()\ncontract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: PH<W<i32>>\nfunc inspect(a: S)\n    need(a@move)\n", "1*InvalidInlineLayout_Kd")]
    [InlineData("contract HasItem\n    associate Item\ncontract It2<T, U>\n    associate X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\ncontract H1: HasItem\n    Self.(HasItem).Item is i32\ncontract H2: HasItem\n    Self.(HasItem).Item is i32\nstruct Q<V>\n    Self is H1 when V is E.(Kind).Tag\n        public func one(self: ref/Self) -> i32 => 0\n        Self is H2 when V is u8\nstruct G\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<bool> => $abort(\"unused\")\nstruct S\n    Self is It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>\n    associate It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>.X is Option<bool>\n    Self is It2<u8, i32>\n    associate It2<u8, i32>.X is Option<string>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> S.(It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>).X => $abort(\"unused\")\n", "1*InvalidConstraint_Kd")] // Q13, Q-1606: the dependent IC at E goes
    [InlineData("public contract Has\n    associate Item\n    associate Other\npublic struct Two<A, B>\n    public init() => ()\npublic struct U\n    public init() => ()\n    Self is Has\n    associate Item is Two<U.(Has).Other, V.(Has).Item>\n    associate Other is Option<U.(Has).Item>\npublic struct V\n    public init() => ()\n    Self is Has\n    associate Item is Option<V.(Has).Other>\n    associate Other is Option<V.(Has).Item>\n", "2*InvalidAssociatedType_Kd")]
    public void AnErrorsRecordGoesWhereItsInputIsReported(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 8.3.3, 8.6.1, 23.1.2 (R7-E5 c2-rw): a conformance over a requirement, or over an implementation's parameter, that a limit left without
    // its Type rests on the limit's record, so its clause adds none; the program's other failure stands beside it.
    [Fact]
    public void AConformanceOverALimitAddsNoRecord()
    {
        var chain = "contract HasItem\n    associate Item\nstruct D0<T>\n    Self is HasItem\n    associate HasItem.Item is (T, i32)\n";
        for (var i = 1; i <= 13; i++)
        {
            chain += $"struct D{i}<T>\n    Self is HasItem\n    associate HasItem.Item is D{i - 1}<D{i - 1}<T>.Item>.Item\n";
        }

        chain += "contract HasPair\n    associate Item\n    func take(self: ref/Self, x: (Self.Item, i32))\nstruct W\n    Self is HasPair\n    associate HasPair.Item is D13<i32>.Item\n" +
            "    public func take(self: ref/Self, x: (D13<i32>.Item, i32)) => ()\n    public func bad(self) -> i32 => true\n";
        Assert.Equal("1*TypeHeightLimit_Kd 1*TypeMismatch_Kd", DiagnosticCorpus.RecordProfile(chain));

        var doubled = "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\ncontract K\n    associate Y\ncontract D1: K\n    Self.(K).Y is " +
            string.Concat(Enumerable.Repeat("B<", 34)) + "L" + new string('>', 34) + ".(C).X\ncontract D2: K\n    Self.(K).Y is i32\nstruct S\n    Self is D1\n    Self is D2\n";
        Assert.Equal("2*AnalysisLimit_Kd", DiagnosticCorpus.RecordProfile(doubled));
    }

    // An abandoned attempt (PropertyTypeVisitor's snapshot): the chain comes back with its index, and what the attempt recorded goes.
    [Fact]
    public void AnAbandonedAttemptGivesTheSubjectItsChainBack()
    {
        var report = new BindingReport();
        int[] saved = [report.Add(Problem(Subject, Mismatch)), report.Add(Problem(Subject, Located))];
        var chain = report.Unlink(Subject);
        var attempt = report.Add(Problem(Subject, Mismatch, 1));
        report.Restore(Subject, chain);
        Assert.Equal(saved, Chain(report, Subject));
        Assert.Equal(saved[0], report.Find(Subject, Mismatch, 0));
        Assert.Equal(saved[1], report.Find(Subject, Located, 0));
        Assert.Equal(-1, report.Find(Subject, Mismatch, 1));
        Assert.NotEqual(attempt, report.Add(Problem(Subject, Mismatch, 1)));
    }

    // The problem that failed a subject first is kept with its chain (KeepSlot), whatever a problem beside it recorded earlier (a try's
    // failure-path record, RecordBeside, R7-P11e-2); an abandoned attempt gives it back with the chain.
    [Fact]
    public void TheProblemThatFailedASubjectIsKeptWithItsChain()
    {
        var report = new BindingReport();
        var beside = report.Add(Problem(Subject, Mismatch, 1), [new(ProblemFactKind.Span, Subject, 1)]);
        Assert.Equal(-1, report.Slot(Subject));
        var condition = report.Condition(Problem(Subject, Mismatch), [new(ProblemFactKind.Span, Subject, 2)]);
        Assert.Equal(2, condition);
        var slot = report.Add(Problem(Subject, Mismatch, condition), [new(ProblemFactKind.Span, Subject, 2)]);
        report.KeepSlot(Subject, slot);
        Assert.NotEqual(beside, slot);
        Assert.Equal(slot, report.Slot(Subject));
        var chain = report.Unlink(Subject);
        Assert.Equal(-1, report.Slot(Subject));
        report.Restore(Subject, chain);
        Assert.Equal(slot, report.Slot(Subject));
    }

    // The attempt of a subject that had no problem leaves none, and no other subject's problem takes its place.
    [Fact]
    public void AnAbandonedAttemptOfACleanSubjectLeavesNone()
    {
        var report = new BindingReport();
        report.Add(Problem(Other, Mismatch));
        var chain = report.Unlink(Subject);
        Assert.Equal(BindingReport.NoChain, chain);
        report.Add(Problem(Subject, Mismatch));
        report.Restore(Subject, chain);
        Assert.Equal(-1, report.First(Subject));
        Assert.Equal(-1, report.Find(Subject, Mismatch, 0));
    }

    [Fact]
    public void ClearEmptiesTheReport()
    {
        var report = new BindingReport();
        report.Add(Problem(Subject, Mismatch), [new(ProblemFactKind.Actual, Other, report.Keep(BoundType.Boolean))]);
        report.Clear();
        Assert.Equal(0, report.Count);
        Assert.Equal(-1, report.First(Subject));
        Assert.Equal(-1, report.Find(Subject, Mismatch, 0));
        Assert.Equal(0, report.Add(Problem(Subject, Mismatch)));
        Assert.Equal(0, report.Keep(BoundType.Boolean));
    }

    // The bridge: the slot's issue names its problem (p1: the miss at a resolved value callee, FailUnselected's record since R7-E5 c2-call).
    [Theory]
    [InlineData("let x: i32 = true", "TypeMismatch_Kd", true)]
    [InlineData(Import, "Unsupported_Kd", true)]
    [InlineData("let x: i128 = 1\nx@f64", "Unsupported_Kd", true)] // A conversion's limit, its own pending problem (R7-E5 b2-unsup-1).
    [InlineData("struct W\n    public let n: i32\n    public init() => self.n = 1\nstruct V\n    public let G: W\n    public init() => self.G = W.init()\nstruct T\n    public group G\n        public let n: i32 = 1\nfunc f(T: V) -> i32 => T.G.n", "Unsupported_Kd", true)] // A member's (b2-unsup-2): one at `T.G`, the outer member's is derived.
    [InlineData("func f(x: i128, y: i128) -> i128 => x / y", "Unsupported_Kd", true)] // An operator's (b2-unsup-3).
    [InlineData("func o<T>(x: ref/i32, z: T) -> i32\n    T is Owned\n    return 0\nspecialize func o<ref/i32 during x>(x: ref/i32, z: ref/i32 during x) -> i32 => 1", "Unsupported_Kd", true)] // A function's, at its signature.
    [InlineData("func g<s/T>(value: s/T, x: s/i128) -> ()\n    s is owner or uniq\n    x@move@follow /= 1\n    return", "Unsupported_Kd", true)] // A write's and its operator's: one record.
    [InlineData("let x = missing", "UnresolvedBinding_Kd", true)]
    [InlineData("func f(x: i32) -> i32\n    return (x)(1)\n", "UnresolvedBinding_Kd", true)]
    [InlineData("struct Holder {source}\n    let loan: Loan<i32>\n    let target: ref/i32 during source\n", "InvalidTypeFormation_Kd", true)]
    [InlineData("let entries = [1: true, +1: false]", "DuplicateDictionaryKey_Kd", true)]
    [InlineData("let l = Loan.init(5)", "InvalidTypeFormation_Kd", true)]
    [InlineData("func f<s/T, q/U>(p: ref/i32) -> i32\n    return 0\n", "OwnershipCaseLimit_Kd", true)]
    [InlineData("struct Holder {a}\n    public let item: ref/i32 during a\n\n    public init(item: ref/i32 during a) => self.item = item\n\n    public func peek(self: ref/Self) -> i32 => self.item@follow\nfunc run(h: ref/Holder{x}) -> i32\n    return (Holder{x}).peek(h)\n", "DuplicateBinding_Kd", true)]
    [InlineData("func f(pairs: ref/[2 of i32]) -> ()\n    for (a, b) in pairs => ()\n", "TypeMismatch_Kd", true)]
    [InlineData("enum E\n    let x: i32\n", "InvalidTypeFormation_Kd", true)]
    [InlineData("struct S {a, a}\n    public init() => ()\n", "DuplicateBinding_Kd", true)]
    [InlineData("func f(a: ref/[3 of i32]) -> isize => a.capacity\n", "UnresolvedBinding_Kd", true)]
    [InlineData("func f() -> Option<i32> => .Some(1, 2)\n", "TypeMismatch_Kd", true)]
    [InlineData("func f(c: bool, a: i32, b: bool) -> ()\n    let x = if c => a else => b\n", "TypeMismatch_Kd", true)] // A join's conflict.
    [InlineData("struct B\n    public init() : base() => ()\n", "InvalidTypeFormation_Kd", true)]
    [InlineData("func f(g: (i32, i32) -> i32) -> i32 => g(true, false)\n", "NoApplicableOverload_Kd", true)] // Two misfits, the call's one record.
    [InlineData("struct A\n    public init() => ()\nstruct B\n    public init() => ()\nfunc f(g: (A) -> i32, b: B) -> i32 => g(b)\n", "NoApplicableOverload_Kd", true)] // An argument that lacks its `@move` and misfits.
    [InlineData("func f(a: ref/[3 of i32], x: bool) -> ()\n    let z = a[^x..]\n", "TypeMismatch_Kd", true)]
    [InlineData("func mk<s/T>(x: s/T) -> s/i32\n    return $abort(\"no\")\nfunc g<V>(v: V) -> ()\n    let r = mk(v@move)\n    let a = r@i32\n", "UnprovenConstraint_Kd", true)]
    public void AnIssueNamesItsProblem(string source, string code, bool recorded)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var issue = Assert.Single(c.Binding.Issues, x => x.Code.ToString() == code);
        Assert.Equal(recorded, issue.Problem >= 0);
    }

    // SPEC 23.1.2 rule W (R7-E5 b2-sel): a site whose record is at another node rests on it and holds no issue: `A.B` on its ambiguous
    // `A` (p4), a projection on its failed qualifier, and a callee bound as a value that only rests, on which its call rests: a
    // parenthesized miss (p6) and an inferred Case on its failed expected Type (icr, SPEC 9.5); a tuple element on its failed receiver;
    // a Case on its qualifier, which rests on its failed written argument; a call on a match that is not exhaustive (SPEC 14.8.4), whose
    // record comes after the bodies; a rooted path on the use below it (SPEC 9.7.3); a call on a boundary of its range; a projection on a
    // Type argument of its rooted Contract; a member on the failed base clause at which its lookup ended (SPEC 6.2.2) and on the failed
    // Name below its left; and a local on a branch of a join within its call's argument (R7-E5 c4-node).
    [Theory]
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public struct B\n            public init() => ()\ngroup G2\n    public struct A\n        public struct B\n            public init() => ()\nfunc f(v: A.B) -> () => ()\n", "A.B", "AmbiguousBinding_Kd A")]
    [InlineData("func f<T>(v: T.(Nope).X) -> () => ()\n", "T.(Nope).X", "UnresolvedBinding_Kd T.(Nope)")]
    [InlineData("func f() -> i32\n    return (missing)(1)\n", "(missing)", "UnresolvedBinding_Kd missing")]
    [InlineData("func f() -> i32\n    let x: Missing = .Some(1)\n    return 0\n", ".Some", "UnresolvedBinding_Kd Missing")]
    [InlineData("func f() -> i32\n    return missing.0\n", "missing.0", "UnresolvedBinding_Kd missing")]
    [InlineData("func k(a: Option<i32>, b: i32) -> i32 => b\nfunc f() -> i32 => k(Option<ref/i32>.None, 1)\n", "Option<ref/i32>.None", "MissingOriginBinding_Kd ref/i32")]
    [InlineData("func g(x: i32) -> i32 => x\nfunc f(o: Option<i32>) -> i32\n    let v = g(match o\n        .Some(let n) => n\n    )\n    return v\n", "g(match o\n    .Some(let n) => n)", "NonExhaustiveMatch_Kd match o\n    .Some(let n) => n")]
    [InlineData("contract C\n    associate Item\nstruct P\n    public init() => ()\nstruct S\n    Self is C\n    associate C.Item is P\n    public struct Item\n        public init() => ()\nfunc g(x: ::S.Item) -> i32 => 0\n", "::S.Item", "AmbiguousBinding_Kd S.Item")]
    [InlineData("func g(x: i32) -> i32 => x\nfunc f() -> i32\n    let r = g((missing..2))\n    return 0\n", "g((missing..2))", "UnresolvedBinding_Kd missing")]
    [InlineData("contract D<T>\n    associate Item\nstruct S\n    public init() => ()\nfunc g(x: S.(::D<Missing>).Item) -> i32 => 0\n", "S.(::D<Missing>).Item", "UnresolvedBinding_Kd Missing")]
    [InlineData("open struct A: Missing\n    public init(): base() => ()\nfunc f(a: ref/A) -> i32 => a.r()\n", "a.r", "UnresolvedBinding_Kd Missing")]
    [InlineData("enum A<T>\n    C\n    func m(self: ref/Self) -> i32 => 0\nenum A<T, U>\n    C\n    func m(self: ref/Self) -> i32 => 0\nfunc f() -> i32 => A.C.m()\n", "A.C.m", "AmbiguousBinding_Kd A")]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc f(c: bool, b: bool, x: i64) -> i32\n    let j = id(if c => (if b => 2.5 else => x) else => x)\n    return 0\n", "let j = id(if c => (\n    if b => 2.5\n    else => x\n) else => x)", "TypeMismatch_Kd 2.5")]
    public void ASiteRestingOnAnotherNodesRecordHoldsNoIssue(string source, string site, string record)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal([record], c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}"));
        Assert.DoesNotContain(c.Binding.Issues.Concat(c.Binding.DerivedIssues), x => x.Node.ToString() == site);
    }

    // SPEC 23.1.2: a type test over a target that waits for a projection rests on that projection, whose conformance fails after the bodies.
    [Fact]
    public void ATypeTestRestsOnAProjectionOfItsTarget()
    {
        var c = MinimalEmissionTest.Analyze("contract Origin\n    associate Item\nstruct Source<T>\n    T is i32\n    Self is Origin\n    associate Origin.Item is i32\nstruct Target<T>\nfunc f(x: objref/Target<i32>) -> bool => x is Target<Source<string>.(Origin).Item>\n");
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.UnsatisfiedConstraint_Kd);
        Assert.DoesNotContain(c.Binding.Issues, static x => x.Code == DiagnosticCode.Unsupported_Kd);
    }

    // SPEC 10.2 row 2, 14.9.2, 23.1.2 (R7-E5 c4-node): a literal, or a join of literals, at `ref/U` with a failed part has its Type U, so the
    // borrow of its temporary is judged as its valid twin's is, beside the part's record. The join was an internal error before.
    [Theory]
    [InlineData("(1, 2)", "1*ComparisonLoanConflict_Kd")]
    [InlineData("(1, missing)", "1*ComparisonLoanConflict_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("if b => (1, 2) else => (3, 4)", "1*ComparisonLoanConflict_Kd")]
    [InlineData("if b => (1, 2) else => (3, missing)", "1*ComparisonLoanConflict_Kd 1*UnresolvedBinding_Kd")]
    public void ALiteralAtAReferenceIsJudgedBesideItsFailedPart(string value, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile($"func f(b: bool) -> i32\n    let r: ref/(i32, i32) = {value}\n    return r.0\n"));

    // SPEC 23.1.2 rule W (R7-E5 c4-node): a node that ends without a Type names the first failed input of its check, and no other: an
    // operator, a call, a Tuple, array and Dictionary literal, a range and an interpolated string over two missing Names.
    [Theory]
    [InlineData("missing1 + missing2")]
    [InlineData("f(missing1, missing2)")]
    [InlineData("(1, missing1, missing2)")]
    [InlineData("[1, missing1, missing2]")]
    [InlineData("[1: missing1, 2: missing2]")]
    [InlineData("missing1..missing2")]
    [InlineData("\"\\(missing1) \\(missing2)\"")]
    public void AnUntypedNodeNamesItsFirstFailedInput(string expression)
    {
        var c = MinimalEmissionTest.Analyze($"func f(x: i32, y: i32) -> i32 => x\npublic func main()\n    let a = {expression}\n");
        var first = c.Binding.Issues.First(static x => x.Node.ToString() == "missing1").Node;
        var value = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single().InitializerKoto!;
        var causes = c.Binding.RestingCauses(value);
        Assert.Equal([first.KeyOf(DiagnosticRequirement.Binding(BindingRequirement.MissingName))], causes!);
    }

    // A side that is no Type is a row with, packed above it, a count: the record says what the check found, by the adapter's text alone.
    [Theory]
    [InlineData("func f()\n    let g: () -> i32 = func (a: i32) -> i32 => 1\n", "found an anonymous function with 1 parameter")]
    [InlineData("func f()\n    let g: () -> i32 = func (a: i32, b: i32) -> i32 => 1\n", "found an anonymous function with 2 parameters")]
    [InlineData("func f()\n    let g: (i32) -> i32 = func () -> i32 => 1\n", "found an anonymous function with 0 parameters")]
    [InlineData("func f()\n    let x: i32 = func () => 1\n", "found an anonymous function")]
    [InlineData("func f()\n    let t: (i32, bool) = 4\n", "found integer literal")]
    [InlineData("func f()\n    let t: (f64, f64) = 2.5\n", "found floating-point literal")]
    public void AFormIsItsRowAndCount(string source, string found)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c), static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
        Assert.EndsWith(found, record.Label);
    }

    // CheckBound runs the pass's checks again without its reset, so the records keep the facts the pass recorded: the syntax a mismatch
    // shows and the part a located record names, with their text. A pair occurrence's formation cause (R7-E4 E4c, F14: FailTypeRole judged
    // again at each check) keeps its one record and Reason through two rechecks, with no InternalInvariant_Kd.
    [Theory]
    [InlineData("func f() -> i32\n    let x: i32 = true\n    return x\n", "TypeMismatch_Kd")]
    [InlineData(Import, "Unsupported_Kd")]
    [InlineData("struct Holder<s/T, U>\n    s is owner or uniq\n    let value: s/T\n    let other: s/U\n", "MissingOriginBinding_Kd")]
    public void CheckBoundKeepsAProblemsFacts(string source, string code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var first = Assert.Single(TestDiagnostics.Of(c), x => x.Code == code);
        Assert.False(c.Binding.CheckBound().IsComplete);
        Assert.False(c.Binding.CheckBound().IsComplete);
        c.Binding.ReportDiagnostics();
        var second = Assert.Single(TestDiagnostics.Of(c), x => x.Code == code);
        Assert.DoesNotContain(TestDiagnostics.Of(c), static x => x.Code == nameof(DiagnosticCode.InternalInvariant_Kd));
        Assert.Equal((first.Span, first.Message, first.Text, first.Note), (second.Span, second.Message, second.Text, second.Note));
        Assert.True(Assert.Single(c.Binding.Issues, x => x.Code.ToString() == code).Problem >= 0);
    }

    // A failure cleared inside a pass takes its problem with it, so the node's next attempt records its own facts. No program in the suite
    // reaches this with a linked problem, so the row drives ClearFailure itself and reads the private report.
    [Fact]
    public void AClearedFailureUnlinksItsProblem()
    {
        var c = MinimalEmissionTest.Analyze("let x: i32 = true");
        var issue = Assert.Single(c.Binding.Issues, static x => x.Code == DiagnosticCode.TypeMismatch_Kd);
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        var subject = SourceRef.Written(issue.Node);
        Assert.Equal(issue.Problem, report.Find(subject, Mismatch, 0));
        c.Binding.ClearFailure(issue.Node);
        Assert.Equal(-1, report.Find(subject, Mismatch, 0));
        Assert.Equal(-1, report.First(subject));
    }

    // An abandoned attempt gives each node of its syntax the chain it saved (PropertyTypeVisitor). A role's record at a Type node comes at the
    // final judgment, after every attempt, so no program reaches this; the row drives the visitor on such a node.
    [Fact]
    public void AnAbandonedPropertyAttemptRestoresItsNodesProblems()
    {
        var c = MinimalEmissionTest.Analyze("struct Holder<s/T, U>\n    let value: s/T\n    let other: s/U\n");
        var issue = Assert.Single(c.Binding.Issues, static x => x.Code == DiagnosticCode.UnprovenConstraint_Kd);
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        var subject = SourceRef.Written(issue.Node);
        var chain = Chain(report, subject);
        Assert.Contains(issue.Problem, chain);

        var visitorType = typeof(Binding).GetNestedType("PropertyTypeVisitor", BindingFlags.NonPublic)!;
        var visitor = (KotoVisitor)Activator.CreateInstance(visitorType, c.Binding)!;
        visitor.Visit(issue.Node);
        Assert.Empty(Chain(report, subject));
        visitorType.GetMethod("Restore", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(visitor, [0]);
        Assert.Equal(chain, Chain(report, subject));
        Assert.Equal(issue.Problem, report.Find(subject, Unproven, 0));
    }

    // A node's records beyond its first are issues of their own, each by its code and condition, in a report that keeps them through CheckBound.
    [Fact]
    public void AFurtherRecordIsAnIssueOfItsOwn()
    {
        var c = MinimalEmissionTest.Analyze("func f(b: bool) -> ()\n    b += 1\npublic func main() => ()");
        var issues = c.Binding.Issues.Where(static x => x.Node.ToString() == "b += 1").ToArray();
        Assert.Equal([DiagnosticCode.InvalidAssignment_Kd, DiagnosticCode.NonNumericOperand_Kd], issues.Select(static x => x.Code));
        // R7-E4 E4a-1 (rulings 2, 3): the denied write records its problem (RecordWrite), the slot's: InvalidAssignment_Kd with the
        // target `b` as its related location (role 0); the operand's NonNumericOperand_Kd is a problem of its own.
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        Assert.Equal(DiagnosticCode.InvalidAssignment_Kd, report.Problem(issues[0].Problem).Code);
        var target = Assert.Single(report.Facts(issues[0].Problem).ToArray());
        Assert.Equal((ProblemFactKind.Related, 0L, "b"), (target.Kind, target.Value, c.SyntaxOf(target.Site).ToString()));
        Assert.Equal(DiagnosticCode.NonNumericOperand_Kd, report.Problem(issues[1].Problem).Code);
        Assert.False(c.Binding.CheckBound().IsComplete);
        Assert.Equal(issues.Select(static x => x.Code), c.Binding.Issues.Where(static x => x.Node.ToString() == "b += 1").Select(static x => x.Code));
    }

    // SPEC 23.1.2, DIAGNOSTICS 4.1 (R7-E5 b1): a pending site's record (RecordPending; the resolver's miss, FailUnselected) leaves its node
    // Unresolved, a later pass may resolve it, with its problem at condition 0.
    [Fact]
    public void APendingRecordLeavesItsNodeUnresolvedAtCondition0()
    {
        var c = MinimalEmissionTest.Analyze("let x = missing");
        var issue = Assert.Single(c.Binding.Issues, static x => x.Code == DiagnosticCode.UnresolvedBinding_Kd);
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        var problem = report.Problem(issue.Problem);
        Assert.Equal((BindingState.Unresolved, DiagnosticRequirement.Binding(BindingRequirement.MissingName), (ushort)0), (issue.Node.StateOf(), problem.Requirement, problem.Condition));
    }

    // SPEC 22.6, 23.1.2, DIAGNOSTICS 4.3 (R7-E5 b1, RecordAtOrdinal): an import's failed rows are fact-less problems of its Attribute, each its
    // ordinal among the failed ones as its condition, so none merges: an expression body and the two empty arguments are three records.
    [Fact]
    public void AnImportsFailedRowsAreProblemsAtTheirOrdinals()
    {
        var c = MinimalEmissionTest.Analyze("group Native\n    #LibraryImport(\"\", \"\")\n    public func f() -> i32 => 1\n");
        var issues = c.Binding.Issues.Where(static x => x.Code == DiagnosticCode.InvalidLibraryImport_Kd).ToArray();
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        Assert.Equal([0, 1, 2], issues.Select(x => (int)report.Problem(x.Problem).Condition).Order());
        Assert.Single(issues.Select(static x => x.Node).Distinct());
    }

    // n parts at one node: a report takes one step (the key index, not the chain, DIAGNOSTICS 4.3), which a walk of the chain per report would
    // not finish in the bound. Conditions stop at ushort, so the parts spread over requirements.
    [Fact]
    public void ManyPartsAtOneNodeAreOneStepEach()
    {
        const int Parts = 400_000;
        var report = new BindingReport();
        var time = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < Parts; i++)
        {
            report.Add(Problem(Subject, new(DiagnosticPartition.Binding, (ushort)(i >> 16)), (ushort)i));
        }

        var chain = report.Unlink(Subject);
        report.Restore(Subject, chain);
        Assert.Equal(Parts, report.Count);
        Assert.InRange(time.ElapsedMilliseconds, 0, 30_000);
    }

    // PLAN G949 S1-r1b (v12; s1r1-design 8.7, F's ruling 58): a Bind's records are the same cold (a new compilation), after a second
    // Bind and after a Provisional Bind followed by a Final one, so no record depends on the Binds before it (M5: each pass's first
    // capability epoch follows the epoch before it, from the split the library pass's). A guard: no reachable program differed even
    // before S1-e's CapabilityWork.Reset emptied a work's Fact (review-r2 Finding 3). The programs: the program-independence row's ten
    // (valid) and review-r2's `wrapped` shape, which reaches that hand-out (invalid, Wrapped's label).
    [Theory]
    [InlineData("")]
    [InlineData("docs/examples/Hello/Hello.kimi")]
    [InlineData("tests/milestones/Milestone26.kimi")]
    [InlineData("tests/milestones/Milestone27.kimi")]
    [InlineData("tests/milestones/Milestone30.kimi")]
    [InlineData("tests/milestones/Milestone31.kimi")]
    [InlineData("tests/milestones/Milestone32.kimi")]
    [InlineData("tests/milestones/Milestone35.kimi")]
    [InlineData("docs/examples/Ranges/Ranges.kimi")]
    [InlineData("docs/examples/Utf8Formatting/Utf8Formatting.kimi")]
    [InlineData(Wrapped)]
    public void ABindsRecordsAreTheSameColdWarmAndAfterAProvisionalBind(string program)
    {
        var source = program.EndsWith(".kimi", StringComparison.Ordinal) ? Repository.ReadText(program.Split('/')) : program;
        var c = Prepared(source);
        c.Binding.Bind(BindingMode.Final);
        var cold = Records(c);
        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(cold, Records(c));
        var provisional = Prepared(source);
        provisional.Binding.Bind(BindingMode.Provisional);
        provisional.Binding.Bind(BindingMode.Final);
        Assert.Equal(cold, Records(provisional));
        if (program == Wrapped)
        {
            var record = Assert.Single(TestDiagnostics.Of(c));
            Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "wrap(f@ref)"), (record.Code, record.Text));
            Assert.Contains("hidden environment receiver (SPEC 8.10)", record.Note, StringComparison.Ordinal);
        }
    }

    // SPEC 6.2.2, 23.1.2: a member that repeats an inherited name has the Bind's one record; its struct's names the member as its Cause, so
    // it is derived.
    internal static void AssertAnInheritedNameIsRepeated(Compilation c, DeclarationContainerKoto structure)
    {
        var member = structure.Members.OfType<FunctionKoto>().Single();
        var own = Assert.Single(c.Binding.Issues);
        Assert.Same(member, own.Node);
        var derived = Assert.Single(c.Binding.DerivedIssues, x => ReferenceEquals(x.Node, structure));
        Assert.Equal((DiagnosticCode.DuplicateBinding_Kd, DiagnosticCode.DuplicateBinding_Kd), (own.Code, derived.Code));
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        Assert.Same(member, c.SyntaxOf(Assert.Single(report.Causes(derived.Problem).ToArray()).Site));
    }

    private static string ManyParts(int count)
        => "group Native\n    #LibraryImport(\"kernel32\", \"VirtualProtect\")\n    public unsafe func imported(" +
            string.Join(", ", Enumerable.Range(0, count).Select(static i => $"p{i}: string")) + ") -> i32\n";

    private static BindingProblem Problem(SourceRef subject, DiagnosticRequirement requirement, ushort condition = 0)
        => new(DiagnosticCode.TypeMismatch_Kd, requirement, subject, condition);

    // A new compilation of one source (none for the empty program), not yet bound.
    private static Compilation Prepared(string source)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        if (source.Length != 0)
        {
            c.Kotonoha.AddSource(new SourceDocument("Program.kimi", source));
        }

        return c;
    }

    // The latest Bind's records, each with its reason, related locations, Note and repairs, as the check's JSON writes them.
    private static string Records(Compilation c)
    {
        c.Binding.ReportDiagnostics();
        return System.Text.Json.JsonSerializer.Serialize(c.Diagnostics.Finalize(DiagnosticPartition.Input, DiagnosticPartition.Emission), DiagnosticJsonContext.Default.DiagnosticResult);
    }

    private static int[] Chain(BindingReport report, SourceRef subject)
    {
        List<int> chain = [];
        for (var i = report.First(subject); i >= 0; i = report.Next(i))
        {
            chain.Add(i);
        }

        return [.. chain];
    }

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests
    {
        // The same, through the whole cold path: an import with n Types without a C counterpart has n records, at bytes linear in n. The points lie
        // past the step a pass's tables take between 384 and 512 parameters, which a valid import has too.
        [Fact]
        public void AnImportsPartsTakeLinearBytes()
        {
            int[] parts = [512, 1024, 2048];
            var compilations = new Compilation[parts.Length];
            var bytes = AllocationMeasurement.MeasureSeries(parts.Length, i =>
            {
                var c = compilations[i] = CompilationTestHelper.Parse(ManyParts(parts[i]));
                return () => c.Bind();
            });
            Assert.True(bytes[0] < bytes[1] && MirBorrowsTest.Grows(bytes, 3), $"bytes {string.Join(", ", bytes)}");
            for (var i = 0; i < parts.Length; i++)
            {
                Assert.Equal(parts[i], compilations[i].Binding.Issues.Count(static x => x.Code == DiagnosticCode.InvalidImportSignature_Kd));
            }
        }
    }
}
