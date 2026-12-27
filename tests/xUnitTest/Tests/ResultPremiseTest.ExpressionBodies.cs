// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// The G216 (a) acceptance tests of expression bodies (problem statement d3 §4.5; see OriginRelationDiagnosticTest.ContextualParts.cs): a
// declared result is a premise of its definition (SPEC 15.6.1), so an expression body `=> .None` or `=> .Some(x)` is judged against it
// as a statement body is and keeps dev's verdicts (probe 1: the existing `=> .None` rows and t7n). D-1 decides call arguments only, so a
// payload that does not fit the declared result keeps its record at the payload.
public partial class ResultPremiseTest
{
    private const string H2Field = "struct H2 {origin a}\n    public let r: Option<ref{a}/i32>\n    public init(o: Option<ref{a}/i32>) => self.r = o@move\n";
    private const string MakeH2 = "func mk(o: Option<ref{origin s}/i32>) -> H2{s} => H2.init(o@move)\n";
    private const string WrapH2 = "struct W {origin c}\n    public var h: H2{c}\n    public init(h: H2{c}) => self.h = h@move\n";
    private const string Getter = "struct G {origin a, origin b}\n    public let q: ref{a}/i32\n    public let p: ref{b}/i32\n    public init(q: ref{a}/i32, p: ref{b}/i32)\n        self.q = q\n        self.p = p\n    public computed v: Option<ref{a}/i32>\n";

    [Theory]
    [InlineData("q", "")]
    [InlineData("p", "UnprovenOriginRelation_Kd mk(.Some(p)).r")]
    public void ASelectionFitsAnAnnotatedBindingAtEachSource(string argument, string records)
    {
        var body = $"func g(c: bool, q: ref/i32, p: ref/i32) -> Option<ref{{q}}/i32>\n    let v: Option<ref{{q}}/i32> = if c => mk(.Some({argument})).r else => .None\n    return v\n";
        OriginRelationDiagnosticTest.AssertRecords("annotated selection", H2Field + MakeH2 + body, records, null);
    }

    // Each valid body has a twin whose payload does not outlive the declared result's Origin (Unknown between fixed Origins).
    [Theory]
    [InlineData("u1", "func f() -> Option<ref{static}/i32> => .None\n", "")]
    [InlineData("u1_n", "func f(x: ref/i32) -> Option<ref{static}/i32> => .Some(x)\n", "UnprovenOriginRelation_Kd x")]
    [InlineData("u2", "func f(x: ref/i32) -> Option<ref{x}/i32> => .Some(x)\n", "")]
    [InlineData("u2_n", "func f(x: ref/i32, y: ref/i32) -> Option<ref{x}/i32> => .Some(y)\n", "UnprovenOriginRelation_Kd y")]
    [InlineData("u6", "func none() -> Option<ref{origin s}/i32> => .None\n", "")]
    [InlineData("u6_n", "func some(x: ref/i32) -> Option<ref{origin s}/i32> => .Some(x)\n", "UnprovenOriginRelation_Kd x")]
    public void AnExpressionBodyAssumesItsDeclaredResult(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // SPEC 14.2.2, 10.2, 15.3.6, 15.6.4 step 1 (PLAN G517): a function's or a `get`'s single-item body returns its value, so it is fitted
    // as its `return` twin is: a call region reaching the result through a Field read or an enclosing call's argument is solved by that
    // use (each expression form Unsupported_Kd before), and an invalid twin keeps its relation's record in both forms, `local`'s
    // alone too: the failed relation passes no Loan on `n` (15.6.5).
    [Theory]
    [InlineData("field", MakeH2, "func g(q: ref/i32) -> Option<ref{q}/i32>", "mk(.Some(q)).r", "")]
    [InlineData("field in selection", MakeH2, "func g(c: bool, q: ref/i32) -> Option<ref{q}/i32>", "if c => mk(.Some(q)).r else => .None", "")]
    [InlineData("other field in selection", MakeH2, "func g(c: bool, q: ref/i32, p: ref/i32) -> Option<ref{q}/i32>", "if c => mk(.Some(p)).r else => .None", "UnprovenOriginRelation_Kd mk(.Some(p)).r")]
    [InlineData("init", "", "func g(q: ref/i32) -> Option<ref{q}/i32>", "H2.init(.Some(q)).r", "")]
    [InlineData("nested", MakeH2 + "struct O {origin a}\n    public let h: H2{a}\n    public init(h: H2{a}) => self.h = h@move\nfunc mo(o: Option<ref{origin s}/i32>) -> O{s} => O.init(mk(o@move))\n", "func g(q: ref/i32) -> Option<ref{q}/i32>", "mo(.Some(q)).h.r", "")]
    [InlineData("method", "struct M\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func mk(self, o: Option<ref{origin s}/i32>) -> H2{s} => H2.init(o@move)\n", "func g(m: ref/M, q: ref/i32) -> Option<ref{q}/i32>", "m.mk(.Some(q)).r", "")]
    [InlineData("never", "struct H {origin a}\n    public let r: ref{a}/i32\n    public init(x: ref{a}/i32) => self.r = x\nfunc mkh(x: ref{origin s}/i32) -> H{s} => H.init(x)\n", "func g(q: ref/i32) -> ref{q}/i32", "mkh($abort(\"x\")).r", "")]
    [InlineData("argument", WrapH2, "func g(q: ref/i32) -> W{q}", "W.init(H2.init(.None))", "")]
    [InlineData("function argument", MakeH2 + WrapH2 + "func wrapw(h: H2{origin c}) -> W{c} => W.init(h@move)\n", "func g(q: ref/i32) -> W{q}", "wrapw(mk(.None))", "")]
    [InlineData("get", Getter, "        get() -> Option<ref{a}/i32>", "H2.init(.Some(self.q)).r", "")]
    [InlineData("other", MakeH2, "func g(q: ref/i32, p: ref/i32) -> Option<ref{q}/i32>", "mk(.Some(p)).r", "UnprovenOriginRelation_Kd mk(.Some(p)).r")]
    [InlineData("local", MakeH2, "func g(n: i32, q: ref/i32) -> Option<ref{q}/i32>", "mk(.Some(n@ref)).r", "UnsatisfiedOriginRelation_Kd mk(.Some(n@ref)).r")]
    [InlineData("get other", Getter, "        get() -> Option<ref{a}/i32>", "H2.init(.Some(self.p)).r", "UnprovenOriginRelation_Kd H2.init(.Some(self.p)).r")]
    public void ASingleItemBodyFitsItsResultAsItsReturnTwin(string form, string declarations, string signature, string value, string records)
    {
        var indent = new string(' ', signature.Length - signature.TrimStart().Length + 4);
        OriginRelationDiagnosticTest.AssertRecords(form + " (return)", H2Field + declarations + signature + "\n" + indent + "return " + value + "\n", records, null);
        OriginRelationDiagnosticTest.AssertRecords(form, H2Field + declarations + signature + " => " + value + "\n", records, null);
    }
}
