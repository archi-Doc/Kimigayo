// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 13.5.5, 15.6.3, 15.8.2: A5's records carry a root's Loan into every holder a value flows into, whatever the
// operation: a captured exclusive reference with a declared Origin roots its closure body (E1), a store through an exclusive
// reference retains the stored value's Loans in the referent (E2), and a closure value holds its entries' Loans (E3).
public class LoanHolderTotalityTest
{
    private const string Copy = "X is Copy";

    private const string Store = "func f<" + Copy +
        "> {origin a} (value: uniq{a}/X, other: uniq{a}/X, x: X) -> X\n    let local = value\n    var holder = other\n";

    private const string Put = "func put<X> {origin b} (slot: uniq/uniq{b}/X, v: uniq{b}/X) -> ()\n    slot@follow = v\n";

    private const string Closure = "    var v = value\n    let hh = func [v] () => v@follow\n";

    // E1: the environment binding of `view` is its own external root inside the closure body, with a declared or an elided Origin.
    [Theory]
    [InlineData("func g<" + Copy + "> {origin a} (view: uniq{a}/X, x: X, y: Option<ref{a}/i32> = .None) -> ()\n    var reader = func [view, x] () -> ()\n        let c = view\n        view@follow = x\n        _ = c@follow\n    reader()\nvar n: i32 = 1\ng(n@uniq, 9)", "view@follow = x", "let c = view", "view", "c@follow", "c@follow")]
    [InlineData("func g<" + Copy + ">(view: uniq/X, x: X) -> ()\n    var reader = func [view, x] () -> ()\n        let c = view\n        view@follow = x\n        _ = c@follow\n    reader()\nvar n: i32 = 1\ng(n@uniq, 9)", "view@follow = x", "let c = view", "view", "c@follow", "c@follow")]
    // E2: the store through `sref` installs `local` in `holder`, which retains the Loan on `value`; so does the call rule.
    [InlineData(Store + "    let sref = holder@uniq\n    sref@follow = local@move\n    value@follow = x\n    return holder@follow\nvar n: i32 = 1\nvar m: i32 = 2\n_ = f(n@uniq, m@uniq, 9)", "value@follow = x", "let local = value", "value", "holder@follow", "holder@follow")]
    [InlineData(Put + Store + "    put(holder@uniq, local)\n    value@follow = x\n    return holder@follow\nvar n: i32 = 1\nvar m: i32 = 2\n_ = f(n@uniq, m@uniq, 9)", "value@follow = x", "let local = value", "value", "holder@follow", "holder@follow")]
    // E3: the closure value holds the entry's Loan on `value` in both Origin forms, on a local slot, and after a Move into a Tuple.
    [InlineData("func h(value: uniq/i32, x: i32) -> i32\n" + Closure + "    v@follow = x\n    return hh()\nvar n: i32 = 1\n_ = h(n@uniq, 9)", "v@follow = x", "func [v] () => v@follow", "func [v] () => v@follow", "return hh()", "hh")]
    [InlineData("func h {origin a} (value: uniq{a}/i32, x: i32, y: Option<ref{a}/i32> = .None) -> i32\n" + Closure + "    v@follow = x\n    return hh()\nvar n: i32 = 1\n_ = h(n@uniq, 9)", "v@follow = x", "func [v] () => v@follow", "func [v] () => v@follow", "return hh()", "hh")]
    [InlineData("var n: i32 = 1\nvar v = n@uniq\nlet hh = func [v] () => v@follow\nv@follow = 9\n_ = hh()", "v@follow = 9", "func [v] () => v@follow", "func [v] () => v@follow", "_ = hh()", "hh")]
    [InlineData("func h(value: uniq/i32, x: i32) -> i32\n" + Closure + "    let t = (hh@move, 1)\n    v@follow = x\n    let g = t.0@move\n    return g() + t.1\nvar n: i32 = 1\n_ = h(n@uniq, 9)", "v@follow = x", "func [v] () => v@follow", "func [v] () => v@follow", "t.0", "t.0")]
    public void RejectsAccessesWhileTheRetainedLoanLives(string source, string text, string borrowIn, string borrow, string loanIn, string loan)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, static x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, static x => x.Code is DiagnosticCode.Unsupported_Kd or DiagnosticCode.InternalInvariant_Kd);

        // DIAGNOSTICS.md §10: the record is located at the conflicting statement and relates the borrow that created the Loan and the
        // later use of the holder retaining it (H5, the flip: the MIR's record), each the first `borrow` or `loan` in its context.
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), text), (error.Code, Text(source, error.Span)));
        Assert.Equal([("borrow", In(source, borrowIn, borrow)), ("loan", In(source, loanIn, loan))], error.Related!.Select(static x => (x.Role, x.Span)));
    }

    // The Loans end at the holders' last uses, so the orders that write after them run.
    [Theory]
    [InlineData("EnvironmentRoot", "func g<" + Copy + ">(view: uniq/X, x: X) -> ()\n    var reader = func [view, x] () -> ()\n        let c = view\n        _ = c@follow\n        view@follow = x\n    reader()\nvar n: i32 = 1\ng(n@uniq, 9)\nrequire n == 9 else => $abort(\"environment\")")]
    [InlineData("StoreReturn", Store + "    let sref = holder@uniq\n    sref@follow = local@move\n    return holder@follow\nvar n: i32 = 1\nvar m: i32 = 2\nlet r = f(n@uniq, m@uniq, 9)\nrequire r == 1 and n == 1 and m == 2 else => $abort(\"return\")")]
    [InlineData("StoreThenWrite", Store + "    let sref = holder@uniq\n    sref@follow = local@move\n    let r = holder@follow\n    value@follow = x\n    return r\nvar n: i32 = 1\nvar m: i32 = 2\nlet r = f(n@uniq, m@uniq, 9)\nrequire r == 1 and n == 9 and m == 2 else => $abort(\"store\")")]
    [InlineData("ReplaceThenWrite", Store + "    holder = local@move\n    let r = holder@follow\n    value@follow = x\n    return r\nvar n: i32 = 1\nvar m: i32 = 2\nlet r = f(n@uniq, m@uniq, 9)\nrequire r == 1 and n == 9 and m == 2 else => $abort(\"replace\")")]
    [InlineData("ClosureThenWrite", "func h(value: uniq/i32, x: i32) -> i32\n" + Closure + "    let r = hh()\n    v@follow = x\n    return r + v@follow\nvar n: i32 = 1\nlet r = h(n@uniq, 9)\nrequire r == 10 else => $abort(\"closure\")")]
    [InlineData("ClosureInTuple", "func h(value: uniq/i32, x: i32) -> i32\n" + Closure + "    let t = (hh@move, 1)\n    let g = t.0@move\n    let r = g() + t.1\n    v@follow = x\n    return r + v@follow\nvar n: i32 = 1\nlet r = h(n@uniq, 9)\nrequire r == 11 else => $abort(\"tuple\")")]
    public void RunsTheOrdersThatWriteAfterTheLastUse(string name, string source)
        => ScalarEmissionTest.EmitFixture("SharedEngine" + name, source, string.Empty);

    private static string Text(string source, Kimi.Diagnostics.SourceSpan? span)
        => span is { } at ? source.Substring(at.Start, at.Length) : string.Empty;

    private static Kimi.Diagnostics.SourceSpan? In(string source, string context, string text)
        => new(source.IndexOf(context, StringComparison.Ordinal) + context.IndexOf(text, StringComparison.Ordinal), text.Length);
}
