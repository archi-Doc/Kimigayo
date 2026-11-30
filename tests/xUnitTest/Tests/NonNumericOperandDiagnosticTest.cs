// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 13.2, 13.3.1: arithmetic, bitwise, shift, sign, increment and decrement operators take numeric operands, so bool, Unit,
// char and string have none, and an interpolated literal is the one form that joins strings. Binding owns the check and names
// the repair (SPEC 23.1).
public sealed class NonNumericOperandDiagnosticTest(ITestOutputHelper output)
{
    private const string Strings = "let first = \"Hello, \"\nlet second = \"world\"\n";
    private const string Note = "string has no arithmetic operators; an interpolated literal creates an owning string and borrows the values it embeds (SPEC 12.4.2, 13.3.1)";
    private const string Building = "; to build text in steps, write to a Text.HeapBuffer through Text.writer and $tryWrite, then intoString";

    // SPEC 13.3.3: a user arithmetic provider whose one conformance fits i32 only (no route of V + bool, SPEC 13.3.4).
    private const string Provider = "struct V\n    Self is Addable<i32>\n    associate Addable<i32>.Output is V\n    public init() => ()\n" +
        "    public func added(self: ref/Self, right: ref/i32) -> V => V.init()\n";

    [Fact]
    public void StringPlusIsRejectedAtBindingWithTheInterpolatedLiteral()
    {
        const string Source = Strings + "let joined = first + second";
        var c = MinimalEmissionTest.Check(Source);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.NonNumericOperand_Kd), error.Code);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal("The operator + requires numeric operands, but this operand has Type string", error.Message);
        Assert.Equal("string has no +", error.Label);
        Assert.Equal("first + second", Source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal(["operand", "operator"], error.Reason!.Select(static x => x.Name));
        Assert.Equal(["string", "+"], error.Reason!.Select(static x => x.Value));
        Assert.Equal(Note, error.Note);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Empty(c.Problems);
    }

    // The operand Type and the operator are the facts; only a string operand is told about interpolation. SPEC 13.3.4's last row: a
    // built-in numeric left (a numeric Type, a proven PrimitiveInteger parameter) with a non-numeric counterpart, and a non-numeric left
    // beside a right provider, have no provider either (PLAN G1356, Q13: before, TypeMismatch_Kd at the counterpart, and
    // ArithmeticSelection_Kd NonNumericLeft for `true + value`), in every operator, numeric Type and compound form.
    [Theory]
    [InlineData("let v = true + true", "bool", "+")]
    [InlineData("let v = () + ()", "()", "+")]
    [InlineData("let v = 'a' * 'b'", "char", "*")]
    [InlineData("let v = \"a\" - \"b\"", "string", "-")]
    [InlineData("let v = true & false", "bool", "&")]
    [InlineData("var v = true\nv |= false", "bool", "|=")]
    [InlineData("var v = 'a'\nv %= 'b'", "char", "%=")]
    [InlineData("let v = \"a\" + 1", "string", "+")]
    [InlineData("func f() -> i32\n    return 1\n    true + false\npublic func main() => ()", "bool", "+")]
    [InlineData("let v = true << 1", "bool", "<<")]
    [InlineData("let v = \"a\" >> 1", "string", ">>")]
    [InlineData("var v = 'a'\nv <<= 1", "char", "<<=")]
    [InlineData("let v = -true", "bool", "-")]
    [InlineData("let v = +()", "()", "+")]
    [InlineData("let v = -\"a\"", "string", "-")]
    [InlineData("func f() -> i32\n    return 1\n    -\"text\"\npublic func main() => ()", "string", "-")]
    [InlineData("var v = true\nv++", "bool", "++")]
    [InlineData("var v = 'a'\n--v", "char", "--")]
    [InlineData("let n = 1\nlet b = true\nlet v = n + b", "bool", "+")] // PLAN G1356, Q13 (new)
    [InlineData("let n = 1\nlet b = true\nlet v = n * b", "bool", "*")] // PLAN G1356, Q13 (new)
    [InlineData("let x = 1.5\nlet b = true\nlet v = x - b", "bool", "-")] // PLAN G1356, Q13 (new)
    [InlineData("func f<T>(t: T, b: bool) -> T\n    T is PrimitiveInteger\n    return t + b\npublic func main() => ()", "bool", "+")] // PLAN G1356, Q13 (new)
    [InlineData("var n = 1\nlet b = true\nn += b", "bool", "+=")] // PLAN G1356, Q13: AFailedDestinationsMismatchIsAtItsOperand's row, was TypeMismatch_Kd
    [InlineData("let n: i32 = 1\nlet v = n + \"a\"", "string", "+")] // PLAN G1356, Q13: AKnownNumericOperandKeepsTheFailedFit's row, was TypeMismatch_Kd
    [InlineData(Provider + "let value = V.init()\nlet v = true + value", "bool", "+")] // PLAN G1356, Q13: UserArithmeticOperatorTest's row, was ArithmeticSelection_Kd
    public void EveryNonNumericPrimitiveNamesItsTypeAndOperator(string source, string type, string op)
    {
        var error = Assert.Single(Errors(MinimalEmissionTest.Check(source)));
        Assert.Equal(nameof(DiagnosticCode.NonNumericOperand_Kd), error.Code);
        Assert.Equal($"{type} has no {op}", error.Label);
        Assert.Equal(type == "string" ? Note : null, error.Note);
    }

    // SPEC 23.1.2, 13.7.1, 13.7.2: a compound assignment or update whose destination failed keeps its route, judged by the admitted path
    // (G509): the route reads neither the destination's authority nor its Holder, so both records stand, the route's as its writable twin
    // gives it (a counterpart's fit or no provider, a shift count, a pointer offset); a refused plain write keeps its value's fit, its
    // Origin part included (SPEC 15.6.1: the A5 record of its writable twin). An update of a reference binding computes in the binding's
    // read Type (SPEC 15.1.6; a raw pointer is none, SPEC 13.3.4). The destination check reads the destination only, so its record stands beside a
    // route that failed first, a user provider's selection (G1310, G509's parameter form) or a string's with a failed operand (G502's r16).
    [Theory]
    [InlineData(Provider + "func f() -> ()\n    let value = V.init()\n    value += true\n", "InvalidAssignment_Kd", "ArithmeticSelection_Kd")]
    [InlineData(Provider + "func f(x: V, y: bool) -> ()\n    x += y\n", "InvalidAssignment_Kd", "ArithmeticSelection_Kd")]
    [InlineData("func f() -> ()\n    let s = \"a\"\n    s += nope\n", "InvalidAssignment_Kd", "NonNumericOperand_Kd", "UnresolvedBinding_Kd")]
    [InlineData("func f(u: ref/string, n: i32) -> ()\n    u += n\n", "InvalidAssignment_Kd", "NonNumericOperand_Kd")]
    [InlineData("func f(n: bool) -> ()\n    n += 1\n", "InvalidAssignment_Kd", "NonNumericOperand_Kd")]
    [InlineData("func f() -> ()\n    let s = \"a\"\n    s += \"b\"\n", "InvalidAssignment_Kd", "NonNumericOperand_Kd")]
    [InlineData("func f(n: i32, b: bool) -> ()\n    n += b\n", "InvalidAssignment_Kd", "NonNumericOperand_Kd")] // PLAN G1356, Q13: was TypeMismatch_Kd
    [InlineData("func f(s: Slice<i64>) -> ()\n    s[0] += true\n", "SharedPathAccess_Kd", "NonNumericOperand_Kd")] // PLAN G1356, Q13 (new): E3d's s2cd, was TypeMismatch_Kd at `true`
    [InlineData("struct S\n    public var v: i32 = 0\nfunc f(s: ref/S) -> ()\n    s.v += true\n", "SharedPathAccess_Kd", "NonNumericOperand_Kd")] // PLAN G509, Q13 (new): was SharedPathAccess_Kd alone
    [InlineData("struct S\n    public var v: bool = false\nfunc f(s: ref/S) -> ()\n    s.v++\n", "SharedPathAccess_Kd", "NonNumericOperand_Kd")] // PLAN G509, Q13 (new)
    [InlineData("struct S\n    public var v: i32 = 0\n        get\n        private set\nfunc f(s: uniq/S) -> ()\n    s.v += true\n", "InaccessibleBinding_Kd", "NonNumericOperand_Kd")] // R7-M151, Q13 (new): was InaccessibleBinding_Kd alone
    [InlineData("func f(b: bool) -> ()\n    b <<= 1\n", "InvalidAssignment_Kd", "NonNumericOperand_Kd")]
    [InlineData("func f(b: bool) -> ()\n    b++\n", "InvalidAssignment_Kd", "NonNumericOperand_Kd")]
    [InlineData("func f(x: f64) -> ()\n    x++\n", "InvalidAssignment_Kd", "NonIntegerOperand_Kd")]
    [InlineData("func f<T>(x: T) -> ()\n    x++\n", "InvalidAssignment_Kd", "UnprovenConstraint_Kd")]
    [InlineData("func f(items: uniq/Array<i32>, n: bool) -> ()\n    for item in items\n        item += n\n", "ExclusiveBindingAssignment_Kd", "NonNumericOperand_Kd")] // PLAN G1356, Q13: was TypeMismatch_Kd
    [InlineData("func f(items: uniq/Array<bool>) -> ()\n    for item in items\n        item++\n", "ExclusiveBindingAssignment_Kd", "NonNumericOperand_Kd")]
    [InlineData("func f(u: i32, n: i64) -> ()\n    u += n\n", "InvalidAssignment_Kd", "TypeMismatch_Kd")]
    [InlineData("func f<T>(x: T, y: T) -> ()\n    x += y\n", "InvalidAssignment_Kd", "UnprovenConstraint_Kd")] // PLAN G1356, Q13: was ArithmeticSelection_Kd
    [InlineData("func f(x: ref/i32) -> ()\n    x++\n", "InvalidAssignment_Kd", "NonIntegerOperand_Kd")]
    [InlineData("func f(u: i32, s: bool) -> ()\n    u <<= s\n", "InvalidAssignment_Kd", "InvalidShiftCount_Kd")]
    [InlineData("func f(p: raw/i32, n: i32) -> ()\n    unsafe => p += n\n", "InvalidAssignment_Kd", "TypeMismatch_Kd")]
    [InlineData("func f(u: i32, n: i64) -> ()\n    u = n\n", "InvalidAssignment_Kd", "TypeMismatch_Kd")]
    [InlineData("func f(items: uniq/Array<raw/i32>) -> ()\n    for item in items\n        item += 1\n", "ExclusiveBindingAssignment_Kd", "OperatorNotDefined_Kd")]
    [InlineData("func f(items: uniq/Array<raw/i32>, n: isize) -> ()\n    for item in items\n        item += n\n", "ExclusiveBindingAssignment_Kd", "OperatorNotDefined_Kd")]
    [InlineData("func f(items: uniq/Array<i32>, s: bool) -> ()\n    for item in items\n        item <<= s\n", "ExclusiveBindingAssignment_Kd", "InvalidShiftCount_Kd")]
    [InlineData("func f(u: ref/i32 during a, v: ref/i32 during b) -> ()\n    u = v\n", "InvalidAssignment_Kd", "UnprovenOriginRelation_Kd")]
    public void AFailedDestinationKeepsItsRoute(string source, params string[] codes)
    {
        var c = MinimalEmissionTest.Check(source + "public func main() => ()");
        Assert.Equal(codes.Order(), Errors(c).Select(static x => x.Code).Order());
    }

    // SPEC 23.3: the route's or the value's mismatch after a refused destination is the operand's, with both Types, as its writable twin's
    // (PLAN G1356, Q13: `n += b` with `b: bool` has no provider, EveryNonNumericPrimitiveNamesItsTypeAndOperator's row).
    [Theory]
    [InlineData("func f(u: i32, n: i64) -> ()\n    u += n\n", "n", "i64", "i32")]
    [InlineData("func f(u: i32, n: i64) -> ()\n    u = n\n", "n", "i64", "i32")]
    [InlineData("func f(p: raw/i32, n: i32) -> ()\n    unsafe => p += n\n", "n", "i32", "isize")]
    public void AFailedDestinationsMismatchIsAtItsOperand(string source, string at, string found, string expected)
    {
        var c = MinimalEmissionTest.Check(source + "public func main() => ()");
        var mismatch = Assert.Single(Errors(c), static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
        Assert.Equal(at, mismatch.Text);
        Assert.Equal($"expected {expected}, found {found}", mismatch.Label);
    }

    // The route or the value's fit holds, or an assignment has none: the destination's record stands alone. SPEC 13.7.1: a target that
    // designates no Place or Property access (a call result) has no read Type, so its route rests on that record.
    [Theory]
    [InlineData("func f(u: i32, n: i32) -> ()\n    u += n\n", "InvalidAssignment_Kd")]
    [InlineData("func f(n: i32) -> ()\n    n++\n", "InvalidAssignment_Kd")]
    [InlineData("func f(items: uniq/Array<i32>, n: i32) -> ()\n    for item in items\n        item += n\n", "ExclusiveBindingAssignment_Kd")]
    [InlineData("struct S\n    public var v: i32 = 0\nfunc f(s: ref/S) -> ()\n    s.v += 1\n", "SharedPathAccess_Kd")]
    [InlineData("func f(u: ref/i32 during a, v: ref/i32 during a) -> ()\n    u = v\n", "InvalidAssignment_Kd")]
    [InlineData("func get() -> bool => true\nfunc f() -> ()\n    get() += true\n", "InvalidAssignment_Kd")]
    public void AHoldingRouteAddsNothing(string source, string destination)
    {
        var c = MinimalEmissionTest.Check(source + "public func main() => ()");
        Assert.Equal(destination, Assert.Single(Errors(c)).Code);
    }

    // SPEC 13.3.1 and SPEC 13.3.3, 13.3.4: a bitwise operand that is no integer names the integer requirement, and an arithmetic
    // operand, left or counterpart, that is neither built-in numeric nor a user provider has no provider (the route table's last row):
    // a Type parameter's unproven `T is PrimitiveInteger` (UnprovenConstraint_Kd), a Tuple or a raw pointer reached through a layer
    // (OperatorNotDefined_Kd); each is a Language error at the operation (PLAN G1356, Q13: before, ArithmeticSelection_Kd's NoFit
    // without a candidate, or TypeMismatch_Kd at the counterpart).
    [Theory]
    [InlineData("struct S\n    public var v: i32 = 0\nlet a = S.init()\nlet v = a & a", "a & a", nameof(DiagnosticCode.NonIntegerOperand_Kd))]
    [InlineData("func add<T>(a: T, b: T) -> T => a + b\npublic func main() => ()", "a + b", nameof(DiagnosticCode.UnprovenConstraint_Kd))] // PLAN G1356, Q13: was ArithmeticSelection_Kd
    [InlineData("func add<P>(a: P, b: P) -> P\n    P is Position\n    return a + b\npublic func main() => ()", "a + b", nameof(DiagnosticCode.UnprovenConstraint_Kd))] // PLAN G1356, Q13: was ArithmeticSelection_Kd
    [InlineData("var a = (1, 2)\na += (3, 4)", "a += (3, 4)", nameof(DiagnosticCode.OperatorNotDefined_Kd))] // PLAN G1356, Q13: was ArithmeticSelection_Kd
    [InlineData("func f(p: ref/raw/i32, n: isize) => n + p\npublic func main() => ()", "n + p", nameof(DiagnosticCode.OperatorNotDefined_Kd))] // PLAN G1356, Q13: AKnownNumericOperandKeepsTheFailedFit's row, was TypeMismatch_Kd
    [InlineData("func f<T>(n: i32, t: T) -> i32 => n + t\npublic func main() => ()", "n + t", nameof(DiagnosticCode.UnprovenConstraint_Kd))] // PLAN G1356, Q13 (new)
    [InlineData("let n = 1\nlet c = (1, 2)\nlet v = n + c", "n + c", nameof(DiagnosticCode.OperatorNotDefined_Kd))] // PLAN G1356, Q13 (new)
    public void AnOperandWithoutTheOperatorIsALanguageError(string source, string at, string code)
    {
        var error = Assert.Single(Errors(MinimalEmissionTest.Check(source)));
        Assert.Equal((code, at), (error.Code, error.Text));
    }

    [Theory]
    [InlineData("var log = \"start\"\nlog += \"!\"", "log += \"!\"")]
    [InlineData("var a = (\"a\", true)\na.0 += \"b\"", "a.0 += \"b\"")]
    [InlineData("func append(p: raw/string)\n    unsafe => *p += \"x\"\npublic func main() => ()", "*p += \"x\"")]
    [InlineData("var log = \"start\"\nlog += \"\\(1)!\"", "log += \"\\(1)!\"")]
    [InlineData("var log = \"start\"\nlet tail = \"!\"\nlog += tail", "log += tail")]
    public void CompoundUpdatesAreReportedAtTheUpdate(string source, string text)
    {
        var error = Assert.Single(Errors(MinimalEmissionTest.Check(source)));
        Assert.Equal(nameof(DiagnosticCode.NonNumericOperand_Kd), error.Code);
        Assert.Equal("string has no +=", error.Label);
        Assert.Equal(text, error.Text);
    }

    // SPEC 13.4 reads a string comparison through its layers; the operator rule judges a string operand the same way, and two
    // references with distinct Origins are not a mismatch of one Type with itself.
    [Theory]
    [InlineData("func join(a: ref/string, b: ref/string) -> string => a + b\npublic func main() => ()", "ref/string")]
    [InlineData("func join(a: uniq/string, b: ref/string) -> string => a + b\npublic func main() => ()", "uniq/string")]
    public void StringReferencesAreJudgedThroughTheirLayers(string source, string type)
    {
        var error = Assert.Single(Errors(MinimalEmissionTest.Check(source)));
        Assert.Equal(nameof(DiagnosticCode.NonNumericOperand_Kd), error.Code);
        Assert.Equal($"{type} has no +", error.Label);
    }

    [Theory]
    [InlineData("ref/string", "provider + text", "ref/string")]
    [InlineData("ref/string", "text + provider", "ref/string")]
    [InlineData("s/string during a", "provider + text", "s/string")]
    [InlineData("s/string during a", "text + provider", "s/string")]
    public void AProviderCannotEraseTheOriginalStringOperand(string type, string expression, string shown)
    {
        var source = $$"""
            struct Value
                Self is Addable<i32>
                associate Output is i32
                public func added(self: ref/Self, right: ref/i32) -> i32 => 1
            func f<s/T>(marker: s/T, provider: Value, text: {{type}}) -> i32
                s is owner or ref
                return {{expression}}
            public func main() => ()
            """;
        var error = Assert.Single(MinimalEmissionTest.Check(source).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.NonNumericOperand_Kd), error.Code);
        Assert.Equal(expression, source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal($"{shown} has no +", error.Label);
        Assert.Equal([shown, "+"], error.Reason!.Select(static fact => fact.Value));
        Assert.Equal(Note, error.Note);
    }

    // Each successful string operand independently prohibits its own join; no missing result Type erases another prohibition.
    [Theory]
    [InlineData(
        "let v = first + \" and \" + second + \"!\"",
        "first + \" and \"|first + \" and \" + second|first + \" and \" + second + \"!\"")]
    [InlineData("let v = first + (second + \"!\")", "second + \"!\"|first + (second + \"!\")")]
    [InlineData("let v = \"x\\(first)\" + second", "\"x\\(first)\" + second")]
    [InlineData("let v = \"\"\"raw\"\"\" + second", "\"\"\"raw\"\"\" + second")]
    [InlineData("let v = \"a\" + \"b\"", "\"a\" + \"b\"")]
    [InlineData("var log = \"start\"\nlog += first + second", "first + second|log += first + second")]
    [InlineData("var flag = true\nloop\n    defer => first + second\n    if flag => exit\n    continue", "first + second")]
    public void IndependentStringProhibitionsKeepTheirOperationLocations(string source, string texts)
    {
        var errors = Errors(MinimalEmissionTest.Check(Strings + source));
        Assert.Equal(texts.Split('|').Order(), errors.Select(static x => x.Text).Order());
        Assert.All(errors, x => Assert.Equal(nameof(DiagnosticCode.NonNumericOperand_Kd), x.Code));
    }

    [Theory]
    [InlineData("let v = 1 + \"a\"")]
    [InlineData("let v = \"a\" + 1")]
    public void AStringCannotSupplyAnExpectedTypeToANumericLiteral(string source)
    {
        var error = Assert.Single(Errors(MinimalEmissionTest.Check(source)));
        Assert.Equal(nameof(DiagnosticCode.NonNumericOperand_Kd), error.Code);
        Assert.Equal("string has no +", error.Label);
        Assert.Equal(Note, error.Note);
    }

    // A known numeric Type licenses a numeric expectation; a failed fit supplies no new operand fact. A typed counterpart is judged by the
    // route instead (PLAN G1356, Q13: `n + "a"` and `n + p` have no provider; EveryNonNumericPrimitiveNamesItsTypeAndOperator's and
    // AnOperandWithoutTheOperatorIsALanguageError's rows).
    [Theory]
    [InlineData("let n: i32 = 1\nlet v = n + 1.0", "expected i32, found floating-point literal")]
    public void AKnownNumericOperandKeepsTheFailedFit(string source, string label)
    {
        var error = Assert.Single(Errors(MinimalEmissionTest.Check(source)));
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
        Assert.Equal(label, error.Label);
    }

    [Fact]
    public void ARightStringProhibitionDoesNotRequireTheMissingLeftType()
    {
        const string Source = "let result = missing + \"value\"";
        var errors = Errors(MinimalEmissionTest.Check(Source));
        Assert.Equal(2, errors.Length);
        Assert.Single(errors, x => x.Code == nameof(DiagnosticCode.UnresolvedBinding_Kd));
        var prohibition = Assert.Single(errors, x => x.Code == nameof(DiagnosticCode.NonNumericOperand_Kd));
        Assert.Equal("missing + \"value\"", prohibition.Text);
        Assert.Equal(Note, prohibition.Note);
    }

    [Fact]
    public void IndependentErrorsSurviveAndRebindingRepeatsNothing()
    {
        var compilation = CompilationTestHelper.ParseSuccess(Strings + "let v = first + second\nlet x: i32 = true");
        Assert.False(compilation.Bind().IsComplete);
        Assert.Equal([DiagnosticCode.NonNumericOperand_Kd, DiagnosticCode.TypeMismatch_Kd], compilation.Binding.Issues.Select(static x => x.Code));
        Assert.False(compilation.Bind().IsComplete);
        Assert.Equal(2, compilation.Binding.Issues.Count);
        compilation.Binding.ReportDiagnostics();
        Assert.Equal(2, Errors(compilation).Length);
    }

    // The written repairs are accepted, verified and executed: the interpolated literal, the replacement assignment
    // and text built in a HeapBuffer.
    [Fact]
    public void TheWrittenRepairsAreAcceptedAndExecute()
    {
        const string Join = Strings + "let joined = \"\\(first)\\(second)\"\nvar log = \"start\"\nlog = \"\\(log)!\"\nConsole.writeLine(joined)\nConsole.writeLine(log)\nConsole.writeLine(first)";
        const string Build = """
            var buffer = Text.heap(0)
            var writer = Text.writer(buffer@uniq)
            match $tryWrite(writer@uniq, "start")
                .Ok(_) => ()
                .Err(_) => $abort("full")
            match $tryWrite(writer@uniq, "!")
                .Ok(_) => ()
                .Err(_) => $abort("full")
            match (buffer@move).intoString()@move
                .Ok(let text) => Console.writeLine(text)
                .Err(_) => $abort("utf8")
            """;
        foreach (var source in new[] { Join, Build })
        {
            var c = MinimalEmissionTest.Analyze(source);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        }

        ScalarEmissionTest.EmitFixture("StringJoinInterpolation", Join, "Hello, world\nstart!\nHello, \n");
        ScalarEmissionTest.EmitFixture("StringJoinBuffer", Build, "start!\n");
    }

    [Fact]
    public void CliAndLspCarryTheLabel()
    {
        var path = Path.GetFullPath("Hello.kimi");
        var c = MinimalEmissionTest.Check(Strings + "let joined = first + second", path);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("Hello.kimi:3:14", console.Text, StringComparison.Ordinal);
        Assert.Contains("^^^^^^^^^^^^^^ string has no +", console.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Unsupported_Kd", console.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("TypeMismatch", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var capability in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, capability)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Equal(error.Code, sent.Code);
            Assert.Contains(error.Message, sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    private static TestDiagnostic[] Errors(Compilation c)
        => [.. TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error)];
}
