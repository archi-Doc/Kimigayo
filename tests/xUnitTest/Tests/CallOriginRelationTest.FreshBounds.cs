// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public partial class CallOriginRelationTest
{
    // t's invariant slot takes p alone, so put needs c outlives p.
    private const string FreshSlot = "struct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\n    public init(f: (ref/i32 during s) -> ref/i32 during s) => self.f = f@move\n" +
        "func put(t: ref/Inv{k}, v: ref/i32 during k.s) -> () => ()\nfunc idr<T>(v: T) -> T => v@move\n";

    private const string FreshClauses = "    s2 is owner or ref\n    origin p0 outlives r.s\n    origin a0 outlives r.s\n";

    private const string FreshMaker = "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n";

    // SPEC 8.1.2, 15.3.6, 15.6.4 (PLAN G2905): where the call binds a pair to an owner, its occurrence has no outer Origin, so an argument that waits
    // names none there, as its typed twin gives none: the callee's other bounds alone fix the call's region. `*`: the argument.
    [Theory]
    [InlineData("literal", FreshMaker, "", "mk<i32>(wp, *)", "1", "n@move")]
    [InlineData("inferred", FreshMaker, "", "mk(wp, *)", "1", "n@move")]
    [InlineData("case", FreshMaker, "", "mk<Option<i32>>(wp, *)", ".None", "o@move")]
    [InlineData("call", FreshMaker, "", "mk<i32>(wp, *)", "idr(1)", "n@move")]
    [InlineData("value-call", FreshMaker, "    let g = mk<i32>\n", "g(wp, *)", "1", "n@move")]
    [InlineData("option", "func mk<s2/U>(wp: ref/i32 during p0, wa: Option<s2/U during a0>) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", ".None", "o@move")]
    [InlineData("meet", "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during (a0 and b0)) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", "1", "n@move")]
    [InlineData("before", "func mk<s2/U>(wa: s2/U during a0, wp: ref/i32 during p0, wb: s2/U during b0) -> Inv{r}\n" + FreshClauses + "    origin b0 outlives r.s\n    return $abort(\"no\")\n", "", "mk(*, wp, m@move)", "1", "n@move")]
    [InlineData("default", "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, wb: Option<ref/i32 during a0> = .None) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", "1", "n@move")]
    public void AWaitingArgumentNamesNoOriginThatItsPositionHasNot(string form, string callee, string before, string call, string waiting, string typed)
    {
        foreach (var argument in (string[])[waiting, typed])
        {
            var program = FreshSlot + callee + "func f(wp: ref/i32 during p, x: ref/i32 during c, n: i32, m: i32, o: Option<i32>) -> i32\n#" + before + $"    var t = {call.Replace("*", argument)}\n    put(t@ref, x)\n    return 0\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {argument}", program.Replace("#", "    origin c outlives p\n"), string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{form}-i: {argument}", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = {call.Replace("*", argument)}");
        }
    }

    // The callee's own body: the Type argument names a0, which is no Origin of the position either (the formed layer has none).
    [Theory]
    [InlineData("Option<ref/i32 during a0>", ".None")]
    [InlineData("(Option<ref/i32 during a0>, i32)", "(.None, 1)")]
    public void AWaitingArgumentOfARecursiveCallNamesNoOriginThatItsTypeArgumentHolds(string type, string argument)
    {
        var program = FreshSlot + "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, x: ref/i32 during c) -> Inv{r}\n" + FreshClauses + $"#    var t = mk<{type}>(wp, {argument}, x)\n    put(t@ref, x)\n    return $abort(\"no\")\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(type, program.Replace("#", "    origin c outlives p0\n"), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(type + "-i", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = mk<{type}>(wp, {argument}, x)");
    }

    // A value call has no frame: its callee's Types are formed.
    [Theory]
    [InlineData("    let g = pq<i32>\n    return g(1, b)\n")]
    [InlineData("    let g = func (v: i32, w: ref/i32) -> ref/i32 during w => w\n    return g(1, b)\n")]
    public void AWaitingArgumentOfAValueCallReadsItsFormedType(string body)
        => CompilationTestHelper.AssertRecordsAtLines(body, "func pq<s2/U>(a: s2/U during q, b: ref/i32) -> ref/i32\n    s2 is owner or ref\n    return b\nfunc f(b: ref/i32) -> ref/i32 during b\n" + body + Main, string.Empty);

    // A Constraint reads q, which is p alone where the waiting argument's position has no Origin.
    [Theory]
    [InlineData("1")]
    [InlineData("n@move")]
    public void AWaitingArgumentLeavesAConstraintTheCallsOrigin(string argument)
    {
        var program = "contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pick<V, s2/U>(u: V, wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    V is Eats<ref/i32 during q>\n    s2 is owner or ref\n" +
            $"    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<T>(u: T, wp: ref/i32 during p, n: i32) -> i32\n    T is Eats<ref/i32 during p>\n    var t = pick<T, i32>(u@move, wp, {argument})\n    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(argument, program, string.Empty);
    }
}
