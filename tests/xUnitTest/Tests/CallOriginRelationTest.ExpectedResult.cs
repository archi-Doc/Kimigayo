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
    [InlineData("static", "Result<ref/i32 during b1, Err>", "ok(p)", "ok(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("call", "Result<ref/i32 during b1, Err>", "ok(pick(p, .None))", "ok(pick(m@ref, .None))", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("premise", "Result<ref/i32 during b1, Err>", "ok(q)", "ok(u)", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData("slots-reversed", "Result<ref/i32 during b1, Err>", "okr(p)", "okr(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("method", "Result<ref/i32 during b1, Err>", "Mk.init().ok(p)", "Mk.init().ok(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("constructor", "Pair<ref/i32 during b1, Err>", "Pair.init(p)", "Pair.init(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("tuple", "(ref/i32 during b1, Option<Err>)", "tag(p)", "tag(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("below", "Result<Option<ref/i32 during b1>, Err>", "oko(p)", "oko(m@ref)", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("contravariant", "Result<(ref/i32 during q1) -> i32, Err>", "ok(f@move)", "ok(g@move)", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData("nested", "Result<Result<ref/i32 during b1, Err>, Err>", "ok(ok(p))", "ok(ok(m@ref))", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("open-call", "ref/i32 during b1", "keep(ok(p), Err.init())", "keep(ok(m@ref), Err.init())", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))]
    [InlineData("open-slot", "ref/i32 during b1", "r.add(ok(t), 3)", "r.add(ok(w), 3)", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    public void AnExpectedResultFillsASlotPastAnOriginRelation(string form, string result, string value, string longer, string code)
    {
        const string Head = "struct Err\n    public init() => ()\nstruct Pair<T, U>\n    public let a: T\n    public let b: Option<U>\n    public init(a: T)\n        self.a = a@move\n        self.b = .None\n" +
            "struct Mk\n    public init() => ()\n    public func ok<T, U>(self: ref/Self, a: T) -> Result<T, U> => .Ok(a@move)\n" +
            "struct Reg<T>\n    public init() => ()\n    public func add<V>(self: ref/Self, x: Result<(T, V), Err>, z: V) -> T => $abort(\"no\")\n" +
            "func pick(d: ref/i32 during k, own: Option<ref/i32 during k>) -> ref/i32 during k\n    return match own\n        .Some(let r) => r\n        .None => d\n" +
            "func ok<T, U>(a: T) -> Result<T, U> => .Ok(a@move)\nfunc okr<U, T>(a: T) -> Result<T, U> => .Ok(a@move)\nfunc tag<T, U>(a: T) -> (T, Option<U>) => (a@move, .None)\n" +
            "func oko<T, U>(a: T) -> Result<Option<T>, U> => .Ok(.Some(a@move))\nfunc keep<V>(x: Result<ref/i32 during k, V>, z: V) -> ref/i32 during k => $abort(\"no\")\n" +
            "func use(p: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, u: ref/i32 during u1, f: (ref/i32 during b1) -> i32, g: (ref/i32 during u1) -> i32, " +
            "r: Reg<ref/i32 during b1>, t: (ref/i32 during static, i32), w: (ref/i32 during u1, i32)) -> ";
        var program = Head + result + "\n    origin q1 outlives b1\n    let m: i32 = 3\n    return ";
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
            "func pick(d: ref/i32 during k, own: Option<ref/i32 during k>) -> ref/i32 during k\n    return match own\n        .Some(let r) => r\n        .None => d\n" +
            "func read(r: ref/Result<ref/i32 during k, Err>) -> i32 => match r\n    .Ok(let v) => v@follow\n    .Err(_) => -1\nfunc use() -> i32\n    var m: i32 = 3\n" +
            $"    let r: Result<ref/i32, Err> = {value}\n";
        CompilationTestHelper.AssertRecordsAtLines(value, program + "    let z = read(r@ref)\n    m = 5\n    return z\n" + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(value + "-i", program + "    m = 5\n    return read(r@ref)\n" + Main, "ComparisonLoanConflict_Kd: m = 5");
    }
}
