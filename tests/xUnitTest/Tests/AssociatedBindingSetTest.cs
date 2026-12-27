// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class AssociatedBindingSetTest
{
    private const string Related = "struct Related {origin first, origin second}\n    origin first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\n";
    private const string Family = "contract C\n    associate Item{origin a, origin b} is Related{first: a, second: b}\nstruct S\n    Self is C\n";

    // A result in the family's applied spelling and in the direct one it denotes (SPEC 8.5.1), each before its relation line.
    private const string Applied = "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n";
    private const string Direct = "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> Related{first: a, second: b}\n";

    // Callers of f: one whose clause proves p outlives q, one without it, and one passing a single Origin.
    private const string Proving = "func g(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    origin p outlives q\n    let t = f(p, q)\n    return t.right\n";
    private const string Unproving = "func g(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    let t = f(p, q)\n    return t.right\n";
    private const string OneOrigin = "func g(p: ref/i32) -> ref{p}/i32\n    let t = f(p, p)\n    return t.right\n";
    private const string Main = "public func main() => ()\n";

    [Fact]
    public void BoundNominalFamilyExecutes()
    {
        const string source = "struct View {origin source}\n    public let value: ref{source}/i32\n    public init(value: ref{source}/i32) => self.value = value\ncontract C\n    associate Item{origin a} is View{a}\nstruct S\n    Self is C\nfunc wrap(value: ref{origin a}/i32) -> S.Item{a} => View.init(value)\nvar value = 7\nlet view = wrap(value@ref)\nrequire view.value == 7 else => $abort(\"view\")\nvalue = 9\nConsole.writeLine(\"bound\")";
        ScalarEmissionTest.EmitFixture("AssociatedBindingSet", source, "bound\n");
    }

    // SPEC 8.5.1, 8.5.4, 8.2.3, 15.6.1, 15.3.7 (PLAN G962 rulings 11 and 18): `S.Item{a, b}` denotes Related{first: a, second: b}, and a
    // named definition assumes its result Type well formed, the bound nominal domain `a outlives b` included, as it does for the direct `->
    // Related{first: a, second: b}`; so every row is valid. The rows "" and "origin b outlives a" were labelled invalid before that
    // reading: a corrected label, not a weakening, since each call still proves the domain (ACallProvesTheBoundNominalDomain).
    [Theory]
    [InlineData("origin a outlives b")]
    [InlineData("")]
    [InlineData("origin b outlives a")]
    public void BindingSetsPublishTheBoundNominalDomain(string relation)
    {
        var source = Related + Family + Applied + "    " + relation + "\n    $abort(\"unused\")";
        ParseTestHelper.ParseSuccess(source);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.5.4 ("A use proves the substituted conditions"), 15.6.4 step 3, 8.2.3: a call proves the instantiated domain, in the applied
    // and the direct spelling alike. The domain bounds the call's solve as its result's other relations do (SPEC 15.3.6; PLAN G990's D2,
    // DECISIONS R7-M318), so `f(p, q)` gives b = (p and q) and is well formed; returning t.right as `ref{q}/i32` then needs p outlives
    // q: the caller's clause proves it, else the read has the record, once; with one Origin both relations hold.
    [Theory]
    [InlineData("", false, Proving, null)]
    [InlineData("", true, Proving, null)]
    [InlineData("", false, Unproving, "t.right")]
    [InlineData("", true, Unproving, "t.right")]
    [InlineData("origin b outlives a", false, OneOrigin, null)]
    [InlineData("origin b outlives a", true, OneOrigin, null)]
    [InlineData("origin b outlives a", false, Unproving, "t.right")]
    [InlineData("origin b outlives a", true, Unproving, "t.right")]
    public void ACallProvesTheBoundNominalDomain(string relation, bool direct, string caller, string? at)
    {
        var source = Related + Family + (direct ? Direct : Applied) + "    " + relation + "\n    $abort(\"unused\")\n" + caller + Main;
        (string, string)[] expected = at is null ? [] : [(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at)];
        Assert.Equal(expected, DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
    }

    // The same reading at the signature's other positions (SPEC 8.2.3, 15.6.1): a method's, a Contract requirement's and a nested result,
    // and an input; an application in a body under the direct result's premise, and one under `-> i32`, where nothing gives the domain.
    [Theory]
    [InlineData("struct H\n    public func get(self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n        $abort(\"unused\")", true)]
    [InlineData("contract D\n    func make(self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}", true)]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> Option<S.Item{a, b}>\n    return .None", true)]
    [InlineData("func g(x: ref{origin a}/i32, y: ref{origin b}/i32, z: S.Item{a, b}) -> i32\n    return 0", true)]
    [InlineData("func k(x: ref{origin a}/i32, y: ref{origin b}/i32) -> Related{first: a, second: b}\n    let o: Option<S.Item{a, b}> = .None\n    $abort(\"unused\")", true)]
    [InlineData("func k(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    let o: Option<S.Item{a, b}> = .None\n    return 0", false)]
    public void ASignaturesApplicationAssumesItsDomain(string declaration, bool valid)
    {
        var source = Related + Family + declaration;
        ParseTestHelper.ParseSuccess(source);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(!valid, c.Binding.Issues.Any(static x => x.Code == DiagnosticCode.InvalidOriginBinding_Kd));
    }

    [Theory]
    [InlineData("origin a outlives b", true)]
    [InlineData("", false)]
    public void ImplementationCannotAddTheNominalDomain(string relation, bool valid)
    {
        var source = Related + "contract C\n    associate Item{origin a, origin b}\n        " + relation + "\nstruct S\n    Self is C\n    associate C.Item{origin a, origin b} is Related{first: a, second: b}\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
