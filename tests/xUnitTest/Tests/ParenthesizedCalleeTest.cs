// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 12.5.2: parentheses stay part of a referenced function name, so `(f)(1)` is the call `f(1)` under ordinary overload
// resolution; a parenthesized value is still called as a value.
public class ParenthesizedCalleeTest
{
    private const string Counter = "struct C\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func add(self, k: i32) -> i32 => self.n + k\n";

    // A receiver for two m candidates that both apply to a literal, so `(s.m)(1)` waits under take's argument probe (SPEC 10.5.1).
    private const string Receiver = "struct S\n    Self is Copy\n    public var n: i64\n    public init(n: i64) => self.n = n\n";
    private const string Take = "func take(v: i64) -> i64 => v\nfunc take(v: f64) -> i64 => 0\nlet s = S.init(n: 41)\n";

    [Theory]
    [InlineData("Sole", "func f(x: i32) -> i32 => x + 1\nrequire (f)(1) == 2 else => $abort(\"sole\")")]
    [InlineData("Overloads", "func g(x: i32) -> i32 => x + 1\nfunc g(x: bool) -> i32 => 7\nrequire (g)(1) == 2 and ((g))(true) == 7 else => $abort(\"overloads\")")]
    [InlineData("Generic", "func id<T>(x: T) -> T => x@move\nrequire (id)(1) == 1 and (id<i32>)(2) == 2 else => $abort(\"generic\")")]
    [InlineData("Qualified", "group Tools\n    public func inc(x: i32) -> i32 => x + 1\nrequire (Tools.inc)(1) == 2 else => $abort(\"qualified\")")]
    [InlineData("Method", Counter + "let c = C.init(n: 1)\nrequire (c.add)(4) == 5 and (C.add)(c@ref, 5) == 6 else => $abort(\"method\")")]
    [InlineData("Values", "let c = func (x: i32) => x + 1\nlet g: (i32) -> i32 = c\nrequire (c)(1) == 2 and (g)(2) == 3 else => $abort(\"values\")")]
    public void AParenthesizedNameIsCalledByName(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("ParenthesizedCallee" + name, source, string.Empty);
    }

    [Fact]
    public void AnInapplicableParenthesizedCallNamesItsCandidate()
    {
        var c = MinimalEmissionTest.Analyze("func f(x: i32) -> i32 => x + 1\nlet r = (f)(true)");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), error.Code);
        Assert.Equal("(f)(true)", error.Text);
    }

    // SPEC 10.5.1, 12.5.2: a parenthesized name's call that waits under its outer call's argument probe is bound again at the selected
    // candidate's Type as that name's call: a member is selected again with its receiver (DECISIONS R7-M203).
    [Theory]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc take(v: i64) -> i64 => v\nfunc take(v: bool) -> i64 => 0\nrequire take((id)(1)) == 1 else => $abort(\"generic\")")]
    [InlineData("group H\n    public func f<T>(x: T) -> T => x@move\nfunc take(v: i64) -> i64 => v\nfunc take(v: bool) -> i64 => 0\nrequire take((H.f)(1)) == 1 else => $abort(\"qualified\")")]
    [InlineData(Receiver + "    public func m(self, k: i32) -> bool => k == 0\n    public func m(self, k: i64) -> i64 => self.n + k\n" + Take + "require take((s.m)(1)) == 42 else => $abort(\"method\")")]
    public void AWaitingParenthesizedCallIsCalledByName(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc choose(v: i32) => ()\nfunc choose(v: i64) => ()\nlet r = choose((id)(1))", nameof(DiagnosticCode.AmbiguousBinding_Kd), "choose((id)(1))")]
    [InlineData(
        Receiver + "    public func m(self: uniq/Self, k: i32) -> bool => k == 0\n    public func m(self: uniq/Self, k: i64) -> i64 => self.n + k\n" + Take + "let r = take((s.m)(1))",
        nameof(DiagnosticCode.InvalidAssignment_Kd),
        "s")] // SPEC 7.3.3: no exclusive receiver from a let.
    public void AWaitingParenthesizedCallKeepsItsRecord(string source, string code, string text)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(code, error.Code);
        Assert.Equal(text, error.Text);
    }
}
