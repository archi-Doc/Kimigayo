// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public partial class CallOriginRelationTest
{
    // SPEC 10.1 step 4, 10.3, 15.6.1 (PLAN G2349): the expected result fills U, whatever the Origin relation at T's position, which the
    // destination judges: a result stated shorter than the argument's Origin is valid, and each twin, where it would outlive the argument,
    // is refused by the relation (or the Loan), never by applicability. open-slot: the receiver's T stands beside add's unbound V, a closed
    // part after them, at the binding's open-slot place.
    [Theory]
    [InlineData("static", "Result<ref{b1}/i32, Err>", "ok(p)", "ok(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("call", "Result<ref{b1}/i32, Err>", "ok(pick(p, .None))", "ok(pick(m@ref, .None))", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("premise", "Result<ref{b1}/i32, Err>", "ok(q)", "ok(u)", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData("slots-reversed", "Result<ref{b1}/i32, Err>", "okr(p)", "okr(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("method", "Result<ref{b1}/i32, Err>", "Mk.init().ok(p)", "Mk.init().ok(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("constructor", "Pair<ref{b1}/i32, Err>", "Pair.init(p)", "Pair.init(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("tuple", "(ref{b1}/i32, Option<Err>)", "tag(p)", "tag(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("below", "Result<Option<ref{b1}/i32>, Err>", "oko(p)", "oko(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("contravariant", "Result<(ref{q}/i32) -> i32, Err>", "ok(f@move)", "ok(g@move)", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData("nested", "Result<Result<ref{b1}/i32, Err>, Err>", "ok(ok(p))", "ok(ok(m@ref))", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("open-call", "ref{b1}/i32", "keep(ok(p), Err.init())", "keep(ok(m@ref), Err.init())", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("open-slot", "ref{b1}/i32", "r.add(ok(t), 3)", "r.add(ok(w), 3)", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    public void AnExpectedResultFillsASlotPastAnOriginRelation(string form, string result, string value, string longer, string code)
    {
        const string Head = "struct Err\n    public init() => ()\nstruct Pair<T, U>\n    public let a: T\n    public let b: Option<U>\n    public init(a: T)\n        self.a = a@move\n        self.b = .None\n" +
            "struct Mk\n    public init() => ()\n    public func ok<T, U>(self: ref/Self, a: T) -> Result<T, U> => .Ok(a@move)\n" +
            "struct Reg<T>\n    public init() => ()\n    public func add<V>(self: ref/Self, x: Result<(T, V), Err>, z: V) -> T => $abort(\"no\")\n" +
            "func pick {origin k} (d: ref{k}/i32, own: Option<ref{k}/i32>) -> ref{k}/i32\n    return match own\n        .Some(let r) => r\n        .None => d\n" +
            "func ok<T, U>(a: T) -> Result<T, U> => .Ok(a@move)\nfunc okr<U, T>(a: T) -> Result<T, U> => .Ok(a@move)\nfunc tag<T, U>(a: T) -> (T, Option<U>) => (a@move, .None)\n" +
            "func oko<T, U>(a: T) -> Result<Option<T>, U> => .Ok(.Some(a@move))\nfunc keep<V> {origin k} (x: Result<ref{k}/i32, V>, z: V) -> ref{k}/i32 => $abort(\"no\")\n" +
            "func use {origin b1, origin u1} (p: ref{static}/i32, q: ref/i32, b: ref{b1}/i32, u: ref{u1}/i32, f: (ref{b1}/i32) -> i32, g: (ref{u1}/i32) -> i32, " +
            "r: Reg<ref{b1}/i32>, t: (ref{static}/i32, i32), w: (ref{u1}/i32, i32)) -> ";
        var program = Head + result + "\n    q outlives b1\n    let m: i32 = 3\n    return ";
        CompilationTestHelper.AssertRecordsAtLines(form, program + value + "\n" + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", program + longer + "\n" + Main, $"{code}: return {longer}");
    }

    // SPEC 15.6, 15.6.4: an annotation's omitted Origin is the argument's Loan, which the filled result keeps.
    [Theory]
    [InlineData("ok(m@ref)")]
    [InlineData("ok(pick(m@ref, .None))")]
    public void AResultThatTheExpectedTypeFillsKeepsItsArgumentsLoan(string value)
    {
        var program = "struct Err\n    public init() => ()\nfunc ok<T, U>(a: T) -> Result<T, U> => .Ok(a@move)\n" +
            "func pick {origin k} (d: ref{k}/i32, own: Option<ref{k}/i32>) -> ref{k}/i32\n    return match own\n        .Some(let r) => r\n        .None => d\n" +
            "func read(r: ref/Result<ref/i32, Err>) -> i32 => match r\n    .Ok(let v) => v@follow\n    .Err(_) => -1\nfunc use() -> i32\n    var m: i32 = 3\n" +
            $"    let r: Result<ref/i32, Err> = {value}\n";
        CompilationTestHelper.AssertRecordsAtLines(value, program + "    let z = read(r@ref)\n    m = 5\n    return z\n" + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(value + "-i", program + "    m = 5\n    return read(r@ref)\n" + Main, "ComparisonLoanConflict_Kd: m = 5");
    }

    // SPEC 3.6, 7.7.3, 10.2, 10.3 (PLAN G3494): at an expected `ref/T` a function value's result of the slot T is the owner temporary that a result of `i32` is at
    // `ref/i32`: borrowed once, and its Loan ends with the statement, or, where a local keeps the temporary, with the block.
    [Theory]
    [InlineData("    let r: ref/T = make(x)\n    return 1\n", "")]
    [InlineData("    return size(make(x))\n", "")]
    [InlineData("    let r: ref/T = make(x)\n    return size(r)\n", "")]
    [InlineData("    var r: ref/T = x\n    r = make(r)\n    return size(r)\n", "ComparisonLoanConflict_Kd: r = make(r)")]
    public void AFunctionValuesResultOfASlotIsATemporaryAtItsBorrow(string body, string records)
    {
        const string Size = "func size<U>(x: ref/U) -> i32 => 1\n";
        CompilationTestHelper.AssertRecordsAtLines("slot", Size + "func shown<T>(x: ref/T, make: (ref/T) -> T) -> i32\n" + body + Main, records);
        string Concrete(string text) => text.Replace("ref/T", "ref/i32", StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines("i32", Size + "func shown(x: ref/i32, make: (ref/i32) -> i32) -> i32\n" + Concrete(body) + Main, Concrete(records));
    }

    // SPEC 8.2.3, 8.6.1, 10.3, 15.3.6 (PLAN G3388): a projection by a reference that names an Origin of the call is the Item of the conformance that the call's
    // solution selects, so an expected Type, an argument, a waiting Closure, an overload and a member of the result meet the Item. The clause puts b above q,
    // which the Function Type's `.None` leaves waiting, so b is solved as its region with one value: only the trial has it until the candidate is selected.
    // Fail-before, dev: each valid row NoApplicableOverload_Kd, `member` InternalInvariant_Kd. An `-i` row's Item, reference or Borrow is another one's.
    [Theory]
    [InlineData("expected", "", "C.Item", "let r: i32 = put(o, .None, M<ref{b}/i32>.init()@ref, n)", "")]
    [InlineData("expected-i", "", "C.Item", "let r: bool = put(o, .None, M<ref{b}/i32>.init()@ref, n)", "NoApplicableOverload_Kd: *")]
    [InlineData("reference-i", "", "C.Item", "let r: i32 = put(o, .None, M<ref{d}/i32>.init()@ref, n)", "NoApplicableOverload_Kd: *")]
    [InlineData("argument", ", x: C.Item", "i32", "let r = put(o, .None, M<ref{b}/i32>.init()@ref, n, 3)", "")]
    [InlineData("argument-i", ", x: C.Item", "i32", "let r = put(o, .None, M<ref{b}/i32>.init()@ref, n, true)", "NoApplicableOverload_Kd: *")]
    [InlineData("closure", ", f: (C.Item) -> i32", "i32", "let r = put(o, .None, M<ref{b}/i32>.init()@ref, n, (func (x) => x + 1))", "")]
    [InlineData("borrow", "", "C.Item", "let r: ref{b}/i32 = put(o, .None, L<ref{b}/i32>.init()@ref, n)", "")]
    [InlineData("borrow-i", "", "C.Item", "let r: ref{d}/i32 = put(o, .None, L<ref{b}/i32>.init()@ref, n)", "UnprovenOriginRelation_Kd: *")]
    [InlineData("beside", "", "(C.Item, ref{b}/i32)", "let r: (i32, ref{b}/i32) = put(o, .None, M<ref{b}/i32>.init()@ref, n)", "")]
    [InlineData("beside-i", "", "(C.Item, ref{b}/i32)", "let r: (i32, ref{d}/i32) = put(o, .None, M<ref{b}/i32>.init()@ref, n)", "UnprovenOriginRelation_Kd: *")]
    [InlineData("overload", ", x: ref/C.Item", "i32", "let r = put(o, .None, M<ref{b}/i32>.init()@ref, n, true@ref)", "")]
    [InlineData("member", "", "C.Item", "let r = put(o, .None, F<ref{b}/i32>.init()@ref, n).v", "")]
    public void AProjectionInATrialIsReadAtTheSolvedOrigin(string form, string input, string result, string use, string records)
    {
        const string Head = "contract K<T>\n    associate Item\nstruct M<T>\n    Self is K<T>\n    associate Item is i32\n    public init() => ()\nstruct L<T>\n    Self is K<T>\n    associate Item is T\n    public init() => ()\n" +
            "struct V\n    public let v: i32\n    public init() => self.v = 1\nstruct F<T>\n    Self is K<T>\n    associate Item is V\n    public init() => ()\n";
        const string Clauses = "    b outlives q\n    return $abort(\"no\")\n";
        const string Inputs = "func put<C is K<ref{b}/i32>> {origin b, origin q} (o: uniq/ref{b}/i32, w: Option<(ref{q}/i32) -> i32>, t: ref/C, n: ref{q}/i32";
        var program = Head + $"{Inputs}{input}) -> {result}\n{Clauses}" + (form == "overload" ? $"{Inputs}, x: ref/bool) -> i32\n{Clauses}" : string.Empty) +
            $"func at {{origin b}} (o: uniq/ref{{b}}/i32, d: ref/i32) -> i32\n    let n = o@follow\n    {use}\n    return 0\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Headed(program) + Main, records);
    }
}
