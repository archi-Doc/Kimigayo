// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 15.6.1, 15.6.4 step 3: the Types that a call instantiates are well formed at the call, a value call of a Function Item (PLAN G2226)
// included.
public partial class ResultPremiseTest
{
    private const string Ends = "struct D {m, n}\n    origin m outlives n\n    public let x: ref/i32 during m\n    public let y: ref/i32 during n\n";

    private const string MakeEnds = "func mk(x: uniq/(ref/i32 during p), y: uniq/(ref/i32 during q)) -> Option<D{r}>\n    origin r.m == p\n    origin r.n == q\n    return .None\n";

    private const string Chain = nameof(DiagnosticCode.UnprovenOriginRelation_Kd) + ": ";

    // Each row is invalid with its one record, and valid with `origin b outlives e` at its clause line `#`.
    public static TheoryData<string, string, string> CallTypeRows => new()
    {
        // A value call of a Function Item owes its result Type as the named call does (PLAN G2226), with the same record, wherever the Item is
        // held; a Function Type's and a Closure's result is judged where it is written.
        { "item-clause", Ends + MakeEnds + "func outer(x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let g = mk\n    let w = g(x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = g(x, y)" },
        { "item-named", Ends + MakeEnds + "func outer(x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let w = mk(x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = mk(x, y)" },
        { "item-field", Ends + MakeEnds + "struct H<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\nfunc outer(x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let h = H.init(mk)\n    let w = h.f(x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = h.f(x, y)" },
        { "item-generic", Ends + "func mg<T>(t: ref/T, x: uniq/(ref/i32 during p), y: uniq/(ref/i32 during q)) -> Option<D{r}>\n    origin r.m == p\n    origin r.n == q\n    return .None\nfunc outer(i: ref/i32, x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let g = mg<i32>\n    let w = g(i, x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = g(i, x, y)" },
        { "function-type", Ends + "func outer(f: () -> Option<D{s}>, x: ref/i32 during b, y: ref/i32 during e)\n    origin s.m == b\n    origin s.n == e\n#\n    let w = f()\n", Chain + "func outer(f: () -> Option<D{s}>, x: ref/i32 during b, y: ref/i32 during e)" },
        { "closure", "func outer(x: ref/i32 during b, y: ref/i32 during e)\n#\n    let g = func [] () -> Option<ref/(ref/i32 during b) during e> => .None\n    let w = g()\n", Chain + "let g = func [] () -> Option<ref/(ref/i32 during b) during e> => .None" },
    };

    [Theory]
    [MemberData(nameof(CallTypeRows))]
    public void ACallOwesTheTypesItInstantiates(string form, string program, string records)
    {
        var invalid = program.Replace("#\n", string.Empty, StringComparison.Ordinal) + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, invalid, records);
        Assert.Single(DiagnosticCorpus.Check(invalid).Diagnostics);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("#\n", "    origin b outlives e\n", StringComparison.Ordinal) + Main, string.Empty);
    }

    // What a call does not owe: a relation between regions that its uses meet.
    [Theory]
    [InlineData("item-locals", Ends + MakeEnds + "func outer()\n    let one: i32 = 1\n    var sx: ref/i32 = one@ref\n    var sy: ref/i32 = one@ref\n    let g = mk\n    let w = g(sx@uniq, sy@uniq)\n")]
    public void ACallOwesNoMoreOfItsTypes(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, string.Empty);
}
