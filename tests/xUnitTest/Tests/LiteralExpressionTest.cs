// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 12.3: a literal-only expression is fitted to candidates, expected Types, comparison operands and branch
/// results as one literal; its operators then evaluate in the fitted Type at run time, and a shift count is typed
/// independently of the shifted operand.</summary>
public class LiteralExpressionTest
{
    private const string Fitting =
        "func widen(value: i64) -> i64 => value\nfunc pick(value: u8) -> u8 => value\n" +
        "func take(value: i32) -> string => \"value\"\nfunc take(value: ref/i64) -> string => \"borrow\"\n" +
        "let x: i64 = 7\n" +
        "require widen(2 * 5) == 10 and widen(-(3) + 1) == -2 else => $abort(\"candidate\")\n" +
        "require pick(200 + 55) == 255 and pick(1 << 7) == 128 else => $abort(\"u8\")\n" +
        "require x == 2 * 5 + -3 and 2 * 5 - 3 == x and (3 << 2) + x == 19 else => $abort(\"comparison\")\n" +
        "let wide: i64 = 1 << 40\nrequire wide == 1099511627776 else => $abort(\"shift\")\n" +
        "let r = if x > 0 => 2 * 3 else => x\nrequire r == 6 else => $abort(\"branch\")\n" +
        "require take(1 + 1) == \"value\" else => $abort(\"class\")\n" +
        "let n = 4 * 4\nlet m: i64 = n@i64 + (1 << 2)\nrequire m == 20 else => $abort(\"default\")\n" +
        "let buffer: [(2 * 3) of u8] = [(2 * 3) of 0]\nrequire buffer.length == 6 else => $abort(\"length\")\n" +
        "let pairs = [(x, x), (x, 2000000000 + 2000000000)]\nrequire pairs[1].1 == 4000000000 else => $abort(\"element\")\n" +
        "Console.writeLine(\"ok\")";

    [Fact]
    public void FitsLiteralOnlyExpressionsAsLiterals()
        => ScalarEmissionTest.EmitFixture("LiteralExpressionFitting", Fitting, "ok\n");

    [Fact]
    public void OperatorsEvaluateInTheFittedTypeAtRunTime()
        => ScalarEmissionTest.EmitFixture(
            "LiteralExpressionOverflow",
            "Console.writeLine(\"before\")\nlet a: u8 = 200 + 100\nConsole.writeLine(\"after\")",
            "before\n",
            1,
            "Hello.kimi:2:13: abort KIMI_E_INT_OVERFLOW: Integer overflow\n");

    [Fact]
    public void ShiftCountIsTypedIndependently()
        => ScalarEmissionTest.EmitFixture(
            "LiteralExpressionShiftCount",
            "Console.writeLine(\"before\")\nlet bad: u8 = 1 << 256\nConsole.writeLine(\"after\")",
            "before\n",
            1,
            "Hello.kimi:2:15: abort KIMI_E_INT_SHIFT_COUNT: Shift count out of range\n");

    // SPEC 10.5.1, 14.9.2: a control-flow argument whose result sources are all literals is a Literal: each candidate's Type propagates to
    // every source, at a position of a Tuple literal too and shared-borrowed at `ref/T`, and only a candidate every source fits applies.
    [Theory]
    [InlineData("func take(value: i64) -> () => ()\ntake(if c => 1 else => 2)")]
    [InlineData("func pick(value: u8) -> () => ()\npick(if c => 255 else => 0)")]
    [InlineData("func read(value: ref/i32) -> () => ()\nread(if c => 1 else => 2)")]
    [InlineData("func take(value: i64) -> () => ()\ntake(if c => (if d => 1 else => 2) else => 3)")]
    [InlineData("func take(value: i64) -> () => ()\ntake(match c\n    true => 1\n    false => 2\n)")]
    [InlineData("func take(value: i64) -> () => ()\ntake(loop => exit 1)")]
    [InlineData("func g(x: (i64, i64)) => ()\nlet a: i64 = 2\ng((if c => 1 else => 2, a))")]
    [InlineData("func f(value: i8) -> () => ()\nfunc f(value: i64) -> () => ()\nf(if c => 1 else => 200)")]
    public void AControlFlowArgumentOfLiteralsIsALiteral(string source)
    {
        var c = MinimalEmissionTest.Analyze("let c = true\nlet d = false\n" + source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.1, 10.2.1, 10.5.1 bullet 2, 10.8: `null`, which has no default Type, is checked at a parameter Type whose slot another argument's
    // default binds once the call has selected, and fails there before selection where no binding admits it; a flow of `null` alike.
    [Theory]
    [InlineData("raw(", ", 1)", "")]
    [InlineData("borrowed(", ", 1)", "")]
    [InlineData("pick(", ")", "")]
    [InlineData("same(first(", "), x)", "")]
    [InlineData("option(", ", 1)", "NoApplicableOverload_Kd")]
    [InlineData("alone(", ")", "UnboundTypeArgument_Kd")]
    public void ANullArgumentIsCheckedAtAnUnboundSlot(string call, string rest, string record)
    {
        const string Prelude = "func raw<T>(v: raw/T, w: T) -> () => ()\nfunc borrowed<T>(v: ref/(raw/T), w: T) -> () => ()\n" +
            "func pick<T>(r: Range<T, T>) -> ()\n    T is PrimitiveInteger\n    return ()\nfunc pick(p: raw/i64) -> () => ()\n" +
            "func first<T>(v: raw/T) -> T => $abort(\"x\")\nfunc same<T>(a: T, b: T) -> () => ()\nfunc option<T>(v: Option<T>, w: T) -> () => ()\n" +
            "func alone<T>(v: raw/T) -> () => ()\nfunc f(c: bool, x: i64) -> ()\n    ";
        Assert.All(["null", "if c => null else => null", "if c => null else => $abort(\"x\")"], argument =>
        {
            var line = call + argument + rest;
            CompilationTestHelper.AssertRecordsAtLines(line, Prelude + line + "\npublic func main() => ()", record.Length == 0 ? string.Empty : $"{record}: {line}");
        });
    }

    // SPEC 3.1.1, 10.2.1 (the owner's O-737 (A)): an integer literal fits `Wrapping<T>` with T unbound, as it fits every `Wrapping<U>`, so
    // the call waits for its expected result there, and beside an overload of an integer Type it is ambiguous; a flow of literals alike.
    // SPEC 3.1.1, 10.5.1 (the owner's O-739 (A)): it binds nothing there, in any argument order, so T comes from another argument or the
    // expected result, else it is unbound.
    [Theory]
    [InlineData("same(mv(", "), x)", "1", "2", "")]
    [InlineData("let j = hw(", ")", "1", "2", "AmbiguousBinding_Kd")]
    [InlineData("let j = mv(", ")", "1.5", "2.5", "NoApplicableOverload_Kd")]
    [InlineData("let j = qw(1, ", ")", "2", "3", "")]
    [InlineData("let j = qr(", ", 1)", "2", "3", "")]
    [InlineData("let j = qr(", ", x)", "2", "3", "")]
    [InlineData("let j: i64 = mv(", ")", "1", "2", "")]
    [InlineData("let j = mv(", ")", "1", "2", "UnboundTypeArgument_Kd")]
    [InlineData("let j = hf(", ")", "1", "2", "UnboundTypeArgument_Kd")]
    public void AnIntegerLiteralFitsAnUnboundWrapping(string call, string rest, string first, string second, string record)
    {
        const string Prelude = "func mv<T>(v: Wrapping<T>) -> T\n    T is PrimitiveInteger\n    return $abort(\"x\")\nfunc hw(r: i64) -> i64 => 1\n" +
            "func hw<T>(r: Wrapping<T>) -> T\n    T is PrimitiveInteger\n    return $abort(\"x\")\nfunc hf(r: f64) -> i64 => 1\n" +
            "func hf<T>(r: Wrapping<T>) -> T\n    T is PrimitiveInteger\n    return $abort(\"x\")\nfunc qw<T>(w: T, r: Wrapping<T>) -> T\n    T is PrimitiveInteger\n    return w\n" +
            "func qr<T>(r: Wrapping<T>, w: T) -> T\n    T is PrimitiveInteger\n    return w\nfunc same<T>(a: T, b: T) -> () => ()\nfunc f(c: bool, x: i64) -> ()\n    ";
        Assert.All([first, $"if c => {first} else => {second}"], argument =>
        {
            var line = call + argument + rest;
            CompilationTestHelper.AssertRecordsAtLines(line, Prelude + line + "\npublic func main() => ()", record.Length == 0 ? string.Empty : $"{record}: {line}");
        });
    }

    // SPEC 10.5.1, 14.9.1 (DECISIONS R7-M314; the owner's O-732 (A)): a control-flow argument whose results other than Never are literals
    // is a Literal once its tree is bound, whatever its Never sources are and wherever they stand, so it has the verdict its literals have
    // as arguments of their own: at a range slot beside an overload, at one slot beside a borrow, and in one array beside it.
    [Theory]
    [InlineData("let j = start(", ")", "0..3", "1..2", "")]
    [InlineData("pick(", ")", "0..3", "1..2", "AmbiguousBinding_Kd")]
    [InlineData("same(", ", m)", "1", "2", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("let j = id([", ", m])", "1", "2", "")]
    public void AControlFlowArgumentOfLiteralsIsDecidedByItsBoundTree(string call, string rest, string first, string second, string record)
    {
        const string Prelude = "func start<T>(range: Range<T, T>) -> T\n    T is PrimitiveInteger\n    return range.start\n" +
            "func pick<T>(range: Range<T, T>) -> ()\n    T is PrimitiveInteger\n    return ()\nfunc pick(range: Range<i64, i64>) -> () => ()\n" +
            "func same<T>(a: T, b: T) -> () => ()\nfunc id<T>(v: T) -> T => v@move\nfunc f(c: bool, d: bool, m: ref/i32, nv: (Never, i32)) -> ()\n    ";
        string[] arguments = [first, $"if c => {first} else => {second}", $"if c => {first} else if d => {second} else => $abort(\"x\")",
            $"if c => {first} else if d => {second} else => nv.0", $"if c => {first} else if d => {second} else => (return ())",
            $"if c => (yield {first}) else => (yield {second})", $"loop => if c => (exit {first}) else => (exit {second})"];
        Assert.All(arguments, argument =>
        {
            var line = call + argument + rest;
            CompilationTestHelper.AssertRecordsAtLines(line, Prelude + line + "\npublic func main() => ()", record.Length == 0 ? string.Empty : $"{record}: {line}");
        });
    }

    // SPEC 14.9.2 step 3, 4.3, 12.3: a literal source of a join, or a literal leaf of a Tuple, array or dictionary literal source or of an
    // array or dictionary literal's element, is not fixed before its position's Type: it waits for the Type the other sources or elements
    // supply once they are bound, nested too, is bound once at it and generates in it.
    [Theory]
    [InlineData("let t = if c => p.x else => 1", "1", "i64")]
    [InlineData("let t = if c => n else => (if d => 1 else => 2)", "2", "i64")]
    [InlineData("let t = if c => p.x + n else => 1", "1", "i64")]
    [InlineData("let t = if c => p.x else => 2 * 3", "2 * 3", "i64")]
    [InlineData("let t = if c => p.x else => (if d => 1 else => 2)", "2", "i64")]
    [InlineData("let t = if c => (n, n) else => (1, 2)", "(1, 2)", "(i64, i64)")]
    [InlineData("let t = if c => (n, n) else => (n, 1)", "(n, 1)", "(i64, i64)")]
    [InlineData("let x = [(n, 1), (n, n)]", "(n, 1)", "(i64, i64)")]
    [InlineData("let x = if c => [1, 2] else => [p.x]", "[1, 2]", "Array<i64>")]
    [InlineData("let t = match n\n        1 => p.x\n        _ => 4000000000", "4000000000", "i64")]
    [InlineData("let t = loop\n        if c => exit 4000000000\n        exit p.x", "4000000000", "i64")]
    [InlineData("let g = func [] (e: bool, q: P)\n        if e => return q.x\n        return 4000000000", "4000000000", "i64")]
    [InlineData("let t = if c => (p.x, p.x) else => (p.x, if d => 4000000000 else => 2)", "2", "i64")]
    [InlineData("let t = if c => p.x else => (if d => (if c => 4000000000 else => 1) else => -2)", "-2", "i64")]
    [InlineData("let g = func [] (e: bool)\n        return func [] ()\n            return 7", "7", "i32")]
    [InlineData("let g = func [] (e: bool, q: P) => if e => (return q.x) else => 4000000000", "4000000000", "i64")]
    [InlineData("let t = if c => p.x else => (label inner: if d => 4000000000 else => 3)", "3", "i64")]
    [InlineData("let t = if c => p.x else => (4000000000)", "4000000000", "i64")]
    [InlineData("let t = if c => (n, (return 1)) else => (n, 5)", "(n, (return 1))", "(i64, i32)")]
    [InlineData("let t = if c => (n, (return 1)) else => (5, n)", "(5, n)", "(i64, i64)")]
    [InlineData("let t = if c => (n, 5) else => (6, n)", "(n, 5)", "(i64, i64)")]
    [InlineData("let t = if c => (n, 5) else => (6, 7)", "(6, 7)", "(i64, i32)")]
    [InlineData("let t = if c => [2 of 5] else => [2 of n]", "[2 of 5]", "[2 of i64]")]
    [InlineData("let x: i32 = 1\n    let r = x@ref\n    let t = if c => r else => (if d => 6 else => (return 1))", "6", "i32")]
    [InlineData("let x = [[2 of 5], [2 of n]]", "[2 of 5]", "[2 of i64]")]
    [InlineData("let g = func [] (e: bool, a: i64)\n        if e => return (1, 2)\n        return (a, a)", "(1, 2)", "(i64, i64)")]
    [InlineData("let t = if c => [\"k\": p.x] else => [\"k\": 4000000000]", "[\"k\": 4000000000]", "Dictionary<string, i64>")]
    [InlineData("let t = if c => [p.x: \"x\"] else => [4000000000: \"y\"]", "[4000000000: \"y\"]", "Dictionary<i64, string>")]
    [InlineData("let x = [(n, n), (n, 2000000000 + 2000000000)]", "2000000000 + 2000000000", "i64")]
    [InlineData("let x = [(n, 4000000000), (n, n)]", "4000000000", "i64")]
    [InlineData("let x = [[n], [4000000000]]", "4000000000", "i64")]
    [InlineData("let x = [\"k\": (n, n), \"j\": (n, 4000000000)]", "4000000000", "i64")]
    [InlineData("let x = [n, if c => 1 else => 4000000000]", "4000000000", "i64")]
    public void ALiteralSourceTakesItsJoinsType(string statement, string literal, string type)
    {
        var c = MinimalEmissionTest.Analyze("struct P\n    public var x: i64 = 5\nfunc f(c: bool, d: bool, n: i64, p: P) -> i64\n    " + statement + "\n    return 0\n" +
            "let r = f(true, false, 1, P.init())");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var nodes = KotoTree.Walk(c.Kotonoha.RootKoto).Where(x => x.ToString() == literal).ToArray();
        Assert.NotEmpty(nodes);
        Assert.All(nodes, x => Assert.Equal(type, TyCtxt.Name(x.TypeOf()!)));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 14.9.2 step 4, 12.3: a literal source is checked once, at its join's Type or, with none decided, at its default, so one that
    // does not fit that Type is the literal's own problem, on which the join rests; a source bound at its default is decided. SPEC 12.3.1,
    // 13.5.2 (the owner, 2026-10-19): an @move or @copy operand takes no Type from its position, so its literal takes its default.
    [Theory]
    [InlineData("let t = if c => p.y else => 300", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "300")]
    [InlineData("let t = if c => p.b else => 1", nameof(DiagnosticCode.TypeMismatch_Kd), "1")]
    [InlineData("let t = if c => (p.y, p.y) else => (p.y, 300)", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "300")]
    [InlineData("let t = if c => [p.y] else => [300]", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "300")]
    [InlineData("let t = if c => [2 of p.y] else => [2 of 300]", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "300")]
    [InlineData("let t = if c => [1, 4000000000] else => [2]", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "4000000000")]
    [InlineData("let t = if c => [[1, 4000000000]] else => [[2]]", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "4000000000")]
    [InlineData("let t = if c => [1, 4000000000] else => [(return)]", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "4000000000")]
    [InlineData("let t = if c => p.x else => (4000000000)@copy", nameof(DiagnosticCode.InvalidNumericLiteral_Kd), "4000000000")]
    [InlineData("let t = if c => p.x else => (2)@copy", nameof(DiagnosticCode.TypeMismatch_Kd), "if c => p.x else => (2)@copy")]
    [InlineData("let x = p.x\n    let t = loop\n        if c => exit 0..3\n        exit x", nameof(DiagnosticCode.TypeMismatch_Kd), "loop\n        if c => exit 0..3\n        exit x")]
    public void ALiteralSourceThatDoesNotFitItsJoinsTypeIsItsOwnProblem(string statement, string code, string at)
    {
        var source = "struct P\n    public var y: i8 = 1\n    public var b: bool = true\n    public var x: i64 = 5\nfunc f(c: bool, p: P)\n    " + statement +
            "\n    _ = t@move\npublic func main() => ()\n"; // An Array join is no Copy, so the discard moves it explicitly (SPEC 3.5 row 3).
        var diagnostic = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, at), (diagnostic.Code, source.Substring(diagnostic.Span!.Value.Start, diagnostic.Span.Value.Length)));
    }

    [Theory]
    [InlineData("struct P\n    public var y: i8 = 1\nfunc f(c: bool, p: P) -> i8\n    let t = if c => p.y else => 300\n    return t")]
    [InlineData("func choose(value: i32) -> () => ()\nfunc choose(value: i64) -> () => ()\nchoose(2 * 5)")]
    [InlineData("let a: u8 = -(1)")]
    [InlineData("let a: u8 = 256 + 0")]
    [InlineData("let a: f64 = 1 + 2")]
    [InlineData("let invalid: [(4 / 0) of u8] = []")]
    [InlineData("let x = 10\nmatch x\n    2 * 5 => ()\n    _ => ()")]
    public void RejectsWhatLiteralFittingDoesNotAdmit(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && TestDiagnostics.Of(c, "Hello.kimi").Length == 0, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void NumericConversionTypesItsOperandIndependently()
        => ScalarEmissionTest.EmitFixture(
            "LiteralExpressionConversion",
            "Console.writeLine(\"before\")\nlet a = (200 + 100)@u8\nConsole.writeLine(\"after\")",
            "before\n",
            1,
            "Hello.kimi:2:9: abort KIMI_E_INT_CONVERSION: Integer conversion out of range\n");

    // SPEC 12.3, 13.5.4 (O-79 (a)): literals fit isize and usize at the profile's width in every Compilation, with or without a target.
    [Theory]
    [InlineData("func p() -> isize => 65536", true)]
    [InlineData("func p() -> isize => 9223372036854775807", true)]
    [InlineData("func p() -> isize => -9223372036854775808", true)]
    [InlineData("func p() -> usize => 18446744073709551615", true)]
    [InlineData("func p() -> Wrapping<isize> => 65536", true)]
    [InlineData("func p() -> isize => 300@wrap<isize>", true)]
    [InlineData("func p() -> isize => 65536.5@isize", true)]
    [InlineData("func p() -> isize => 9223372036854775808", false)]
    [InlineData("func p() -> usize => -1", false)]
    [InlineData("func p() -> isize => 1e30@isize", false)]
    public void PointerSizedLiteralsUseTheProfileWidthInEveryTargetMode(string source, bool valid)
    {
        string[] expected = valid ? [] : [nameof(DiagnosticCode.InvalidNumericLiteral_Kd)];
        Assert.Equal(expected, CompilationTestHelper.BindInEveryTargetMode(source));
    }

    // SPEC 10.2 row 2, 10.5.1, 10.8 (PLAN G2095; the owner's O-732 (A)): an integer literal at a borrow is a temporary that ends with its
    // statement, whose Origin is its own evidence, so beside `m: ref/i32 during a` the slot is m's Type and the temporary does not
    // outlive a, alone and as control flow of literals. In one array beside m, and as `null` at a raw slot, it takes its position's Type.
    [Theory]
    [InlineData("same(1, m)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("same(if c => 1 else => 2, m)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("let j: i32 = pk(1, m)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("let j: i32 = pk(if c => 1 else => 2, m)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("sopt(1, om)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("sopt(if c => 1 else => 2, om)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("pair(1, m)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("pair(if c => 1 else => 2, m)", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("let j = id([1, m])", "")]
    [InlineData("same(null, rp)", "")]
    [InlineData("same(if c => null else => null, rp)", "")]
    public void ALiteralsTemporaryIsItsOwnEvidence(string line, string record)
    {
        const string Prelude = "func pk<T>(a: T, b: T) -> T => a@move\nfunc same<T>(a: T, b: T) -> () => ()\nfunc sopt<T>(a: T, b: Option<T>) -> () => ()\n" +
            "func pair<s/T>(a: s/T, b: s/T) -> () => ()\nfunc id<T>(v: T) -> T => v@move\n" +
            "func f(c: bool, m: ref/i32 during a, om: Option<ref/i32 during a>, rp: raw/i32) -> ()\n    ";
        CompilationTestHelper.AssertRecordsAtLines(line, Prelude + line + "\npublic func main() => ()", record.Length == 0 ? string.Empty : $"{record}: {line}");
    }
}
