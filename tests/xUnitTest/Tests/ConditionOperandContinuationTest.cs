// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class ConditionOperandContinuationTest
{
    private const string Stop = "func stop() -> Never => $abort(\"stop\")\n";

    [Theory]
    [InlineData("NoElse", "if stop() => Console.writeLine(\"bad\")\nConsole.writeLine(\"after\")")]
    [InlineData("ElseIf", "func f(c: bool)\n    if c => return\n    else if stop() => Console.writeLine(\"bad\")\n    else => Console.writeLine(\"bad\")\n    Console.writeLine(\"after\")\nf(false)")]
    [InlineData("Leaves", "func f()\n    if stop() => return\n    Console.writeLine(\"after\")\nf()")]
    [InlineData("LeavesElseIf", "func f(c: bool)\n    if c => return else if stop() => return\n    Console.writeLine(\"after\")\nf(false)")]
    public void MissingConditionsNeverExecuteSourceBranches(string name, string source)
        => ScalarEmissionTest.EmitFixture("NeverCondition" + Configuration + name, Stop + source, string.Empty, 1, "Hello.kimi:1:25: abort KIMI_E_ABORT: stop\n");

    // SPEC 14.7, 14.9.1, 14.10.3 (PLAN G4062): an omitted `else` is exactly `else => ()`, also after a condition that does not complete, so
    // each program (`~` where the written one stands) has one answer in both forms: the selection ends in that Unit whatever its other
    // bodies do, and what it does not reach is checked on the join of both ends. Fail-before: without the `else`, InternalInvariant_Kd at
    // the `if` where every other body leaves, and the row of `p = 1` was accepted.
    [Theory]
    [InlineData("func f()\n    if stop() => return~\n    work()", "")]
    [InlineData("func f() -> i32\n    if stop() => return 1~\n    return 2", "")]
    [InlineData("func f() -> i32\n    if stop() => return 1~", "")]
    [InlineData("func f()\n    if $abort(\"no\") => return~\n    work()", "")]
    [InlineData("func f()\n    if (return) => return~\n    work()", "")]
    [InlineData("func f()\n    if stop() == 1 => return~\n    work()", "")]
    [InlineData("func f()\n    if stop() => stop()~\n    work()", "")]
    [InlineData("func f()\n    if stop() => $abort(\"no\")~\n    work()", "")]
    [InlineData("func f(c: bool)\n    if c => return else if stop() => return~\n    work()", "")]
    [InlineData("func f(c: bool)\n    if c\n        if stop() => return~\n    work()", "")]
    [InlineData("func f()\n    for i in 0..3\n        if stop() => continue~\n        work()", "")]
    [InlineData("func f()\n    loop\n        if stop() => exit~\n        work()", "")]
    [InlineData("func f()\n    defer\n        if stop() => exit~\n        work()\n    work()", "")]
    [InlineData("func f(n: i32)\n    match n\n        1 => if stop() => return~\n        _ => ()\n    work()", "")]
    [InlineData("func f()\n    let g = func ()\n        if stop() => return~\n        work()\n    g()", "")]
    [InlineData("func f(s: string)\n    if stop() => return~\n    keep(s@move)", "")]
    [InlineData("func f(s: string)\n    if stop() => keep(s@move)~\n    keep(s@move)", "MovedPlace_Kd: keep(s@move)")]
    [InlineData("func f() -> i32\n    var p: i32\n    if stop() => p = 1~\n    return p", "UninitializedPlace_Kd: return p")]
    [InlineData("func f()\n    let u: () = do\n        if stop() => return~\n    _ = u", "UninitializedPlace_Kd: _ = u")]
    public void AnOmittedElseAfterAMissingConditionIsAWrittenUnitElse(string source, string records)
    {
        const string Declarations = Stop + "func work() => ()\nfunc keep(s: string) => ()\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines("omitted", Declarations + source.Replace("~", string.Empty, StringComparison.Ordinal), records);
        CompilationTestHelper.AssertRecordsAtLines("written", Declarations + source.Replace("~", " else => ()", StringComparison.Ordinal), records);
    }

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif
}
