// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Verification;
using Xunit;

namespace XunitTest;

public class NeverContinuationTest
{
    private const string Stop = "func stop() -> Never => $abort(\"stop\")\n";

    private const string Joins = "struct P\n    public var x: i64 = 5\nfunc g(t: (i64, i64)) => ()\nfunc id<T>(value: T) -> T => value@move\n" +
        "func f(c: bool, d: bool, a: i64, p: P) -> i64\n    ";

    private const string Animals = "open struct Animal\n    public init() => ()\nstruct Dog : Animal\n    public init() : base() => ()\n    public func score(self: ref/Self) -> i32 => 1\n";

    // Owned fixed arrays whose element a diverging key selects, and the start of their function f.
    private const string Elements = "struct S\n    public var n: i32 = 0\n    public init() => ()\n    public func inc(self: uniq/Self) => self.n += 1\n" +
        "struct Counter\n    Self is Addable<Counter>\n    associate Output is Counter\n    public let value: i32\n    public init(value: i32) => self.value = value\n" +
        "    public func added(self: ref/Self, right: ref/Counter) -> Counter => Counter.init(self.value + right.value)\n    drop => ()\n" +
        "func make() -> i32 => 1\nfunc see(v: ref/string) => ()\nfunc bump(s: uniq/string) => ()\nfunc take(s: string) => ()\n" +
        "func make2(k: i32) -> (string, i32) => (\"m\", k)\n" +
        "func f() -> i32\n    var a: [1 of string] = [\"old\"]\n    var b: [1 of S] = [S.init()]\n    var other = \"other\"\n    let n: [1 of [1 of i32]] = [[1]]\n" +
        "    let t: [1 of (i32, bool)] = [(1, true)]\n    var u: [1 of Counter] = [Counter.init(1)]\n    ";

    // A construct's value with a Never part on one path (PLAN G442's X).
    private const string Joined = "(if c => (a, (return 1)) else => (a, a))";

    // The program of JoinedLiteralsRunAtTheirJoinsType.
    private const string JoinedLiterals =
        "struct P\n    public var x: i64 = 5\n" +
        "func tuple(c: bool, a: i64) -> i64\n    let t = if c => (a, a) else => (a, (return 7))\n    return t.0 + t.1\n" +
        "func nested(c: bool, d: bool, a: i64) -> i64\n    let t = if c => (a, a) else => (if d => (a, (return 8)) else => (a, (return 9)))\n    return t.1\n" +
        "func array(c: bool, a: i64) -> i64\n    let x = if c => [(a, a)] else => [(a, a), (a, (return 6))]\n    return x[0].0\n" +
        "func dictionary(c: bool, a: i64) -> i64\n    let x = if c => [\"k\": (a, a)] else => [\"k\": (a, a), \"j\": (a, (return 4))]\n    return x[\"k\"].1\n" +
        "func entries(c: bool, a: i64) -> i64\n    let x = if c => [\"k\": (a, a)] else => [\"k\": (a, (return 3))]\n    return x[\"k\"].1\n" +
        "func values(c: bool, p: P) -> i64\n    let x = if c => [\"k\": p.x] else => [\"k\": 4000000000]\n    return x[\"k\"]\n" +
        "func grouped(c: bool, a: i64) -> i64\n    let t = if c => (a, a) else => ((a, (return 5)))\n    return t.1\n" +
        "func literal(c: bool, p: P) -> i64\n    let t = if c => p.x else => 4000000000\n    return t\n" +
        "func leaf(c: bool, a: i64) -> i64\n    let t = if c => (a, a) else => (a, 3000000000)\n    return t.1\n" +
        "func elements(c: bool, p: P) -> i64\n    let x = if c => [p.x] else => [1, 4000000000]\n    return x[1]\n" +
        "func deep(c: bool, d: bool, p: P) -> i64\n    let t = if c => p.x else => (if d => 4000000000 else => 3 * 1000000000)\n    return t\n" +
        "require tuple(true, 2) == 4 and tuple(false, 2) == 7 else => $abort(\"tuple\")\n" +
        "require nested(true, true, 3) == 3 and nested(false, true, 3) == 8 and nested(false, false, 3) == 9 else => $abort(\"nested\")\n" +
        "require array(true, 2) == 2 and array(false, 2) == 6 and dictionary(true, 2) == 2 and dictionary(false, 2) == 4 else => $abort(\"array\")\n" +
        "require grouped(true, 2) == 2 and grouped(false, 2) == 5 else => $abort(\"grouped\")\n" +
        "require entries(true, 2) == 2 and entries(false, 2) == 3 and values(false, P.init()) == 4000000000 else => $abort(\"entries\")\n" +
        "require literal(true, P.init()) == 5 and literal(false, P.init()) == 4000000000 and leaf(false, 2) == 3000000000 else => $abort(\"literal\")\n" +
        "require elements(false, P.init()) == 4000000000 and deep(false, true, P.init()) == 4000000000 and deep(false, false, P.init()) == 3000000000 else => $abort(\"deep\")\n" +
        "Console.writeLine(\"ok\")";

    [Theory]
    [InlineData("Nested", "var n: i32 = do => do => loop => continue\nConsole.writeLine(\"after\")")]
    [InlineData("Default", "func f(y: i32 = (do => loop => continue)) -> i32 => y\nvar n: i32 = f()\nConsole.writeLine(\"after\")")]
    public void TransparentDivergentScopesHaveNoRuntimeSuccessor(string name, string source)
        => ScalarEmissionTest.EmitFixture(
            "NeverWrapper" + Configuration + name,
            "Console.writeLine(\"begin\")\n" + source,
            "begin\n",
            observationMilliseconds: 200);

    [Theory]
    [InlineData("stop() + 1", "i32")]
    [InlineData("stop() * wide", "i64")]
    [InlineData("stop() == 1", "bool")]
    [InlineData("stop() < wide", "bool")]
    public void ANonCompletingLeftOperandFitsTheOtherOperand(string expression, string type)
    {
        // SPEC 3.1.3, 13.3.1, 13.4: Never fits the other operand's Type; it imposes no expected Never on that operand.
        var c = MinimalEmissionTest.Analyze(Stop + "let wide: i64 = 2\nlet n: " + type + " = " + expression);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 3.8 and 12.3.1: Never supplies no numeric Type; a legitimate counterpart or literal default supplies it.
    [Theory]
    [InlineData("let n = stop() & 1")]
    [InlineData("let n = stop() % 1")]
    [InlineData("let n = 1 & stop()")]
    [InlineData("let n = 1 % stop()")]
    [InlineData("let wide: i64 = 2\nlet n = wide & stop()")]
    [InlineData("let wide: i64 = 2\nlet n = wide % stop()")]
    [InlineData("let wide: i64 = 2\nlet n = wide * stop()")] // PLAN G1356: a typed Never counterpart keeps no verdict (the route's counterpart row)
    [InlineData("let n = 1.5 + stop()")]
    [InlineData("let n = (1 + 2) & stop()")]
    [InlineData("let n = stop() < stop()")]
    [InlineData("let n = stop() and true")]
    [InlineData("let n = true and stop()")]
    [InlineData("let n = 1 << stop()")]
    [InlineData("let p: raw/i32 = null\nunsafe\n    let n = p + stop()")]
    public void TheOperatorTypeComesFromTheCompletingOperand(string source)
    {
        var c = MinimalEmissionTest.Analyze(Stop + source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Empty(c.Binding.Issues);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 12.3.1, 13.4 (PLAN G2977; the revised words replace PLAN G51's reading (A)): a built-in numeric declared Type reaches a built-in
    // operator's operands where none has a Type of its own, and a Never operand has none, so `1` is i64 in either operand order, as in a
    // literal-only expression and beside a typed counterpart; no other declared Type reaches them.
    [Theory]
    [InlineData("g51-l", "let value: i64 = 1 & stop()\n", "")]
    [InlineData("g51-r", "let value: i64 = stop() & 1\n", "")]
    [InlineData("g51-s", "let value: string = 1 & stop()\n", "TypeMismatch_Kd: let value: string = 1 & stop()")]
    [InlineData("g51-lit", "let value: i64 = 1 + 2\n", "")]
    [InlineData("g51-wide", "let wide: i64 = 2\nlet value: i64 = 1 & wide\n", "")]
    public void ADeclaredNumericTypeReachesOperandsWithoutAType(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Stop + program, records);

    [Theory]
    [InlineData("func f() -> i32\n    +(return 1)", DiagnosticCode.OperatorNotDefined_Kd)]
    [InlineData("func f() -> Never => +stop()", DiagnosticCode.OperatorNotDefined_Kd)]
    [InlineData("func f() -> i32\n    -(return 1)", DiagnosticCode.OperatorNotDefined_Kd)]
    [InlineData("func f() -> i32\n    (return 1) << 1", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("func f() -> i32\n    (return 1) >> 1", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("func f(x: Never)\n    var y = x\n    y <<= 1", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("func f(x: Never)\n    var y = x\n    y &= 1", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("func f() -> i32\n    (return 42)[0] = 1\n    return 0", DiagnosticCode.InvalidAssignment_Kd)] // A Never receiver has no element.
    [InlineData("func f() -> i32\n    let ia: [1 of i32] = [1]\n    let x: bool = ia[(return 42)]\n    return 0", DiagnosticCode.TypeMismatch_Kd)] // R5-M159.
    [InlineData("let n = stop() & stop()", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("let n = stop() + stop()", DiagnosticCode.OperatorNotDefined_Kd)] // SPEC 13.3.4: no Never proves a direction, no provider (PLAN G1356, Q13: was ArithmeticSelection_Kd)
    [InlineData("let n = stop() & true", DiagnosticCode.NonNumericOperand_Kd)]
    [InlineData("let n = stop() & missing", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("let n = 2147483648 & stop()", DiagnosticCode.InvalidNumericLiteral_Kd)]
    [InlineData("let n = 1.5 & stop()", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("let p: raw/i32 = null\nunsafe\n    let n = stop() + p", DiagnosticCode.TypeMismatch_Kd)]
    public void NeverDoesNotProveAnOtherwiseInvalidOperator(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(Stop + source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(code, Assert.Single(c.Binding.Issues).Code);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
    }

    // SPEC 13.3.4, 13.7.2 (PLAN G1356, F's C1, B's ruling 5): a compound assignment performs its operation in the destination's read
    // Type and never swaps sides, so a Never destination has no provider whatever its right is: the operation's record is its own, beside
    // the right's independent one (Q13: dev gave TypeMismatch_Kd at `b` and at `1`, and no record at `y += missing`).
    [Theory]
    [InlineData("bool", "func f(x: Never, b: bool)\n    var y = x\n    y += b", "OperatorNotDefined_Kd: y += b")]
    [InlineData("literal", "func f(x: Never)\n    var y = x\n    y += 1", "OperatorNotDefined_Kd: y += 1")]
    [InlineData("missing", "func f(x: Never)\n    var y = x\n    y += missing", "OperatorNotDefined_Kd: y += missing | UnresolvedBinding_Kd: y += missing")]
    public void ANeverDestinationHasNoProviderWhateverItsRightIs(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", records);

    // SPEC 3.8: a Never element of a Tuple literal fits its expected element Type, which the literal's Type takes, so the literal fits its
    // expected Type, also as an enum Case's payload.
    [Theory]
    [InlineData("func pair(x: (i32, i32)) => ()\nfunc f() -> i32\n    pair((1, (return 1)))\n    return 0\n")]
    [InlineData("func opt(x: Option<(i32, i32)>) => ()\nfunc f() -> i32\n    opt(.Some((1, (return 1))))\n    return 0\n")]
    [InlineData("func f() -> i32\n    let t: (i32, i32) = (1, (return 1))\n    return 0\n")]
    [InlineData("func f() -> i32\n    let o: Option<(i32, i32)> = .Some((1, (return 1)))\n    return 0\n")]
    public void ANeverElementTakesItsExpectedType(string source)
    {
        var c = MirBuildTest.Compile(source);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal("(i32, i32)", TyCtxt.Name(HirTables.TypeOf(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<TupleLiteralKoto>().Single())!));
    }

    // SPEC 3.1.3, 4.7.1 (DECISIONS R5-M159): an element access is no Never form, so an owned fixed-array element whose key diverges has its
    // element Type, as an Array's element has: its Field is written and updated, it is updated by a user operator, it is borrowed for a
    // call, shared or exclusively, it is a `uniq/Self` receiver and an intrinsic's exclusive input (fail-before: UnresolvedBinding_Kd,
    // ArithmeticSelection_Kd, NoApplicableOverload_Kd). `swap`'s later input, unreachable, is checked as its reachable twin (SPEC
    // 14.10.3, R5-M159's twin rule) and has no record since the MIR decides acceptance (1a, the owner's list of 2026-11-03: the old
    // analysis's located Unsupported_Kd at its first unreachable local use went with H5). Each program is generated as a Library.
    [Theory]
    [InlineData("b[(return 42)].n = 1")]
    [InlineData("b[(return 42)].n += make()")]
    [InlineData("u[(return 42)] += Counter.init(2)")]
    [InlineData("see(a[(return 42)]@ref)")]
    [InlineData("bump(a[(return 42)]@uniq)")]
    [InlineData("b[(return 42)].inc()")]
    [InlineData("let old = a[(return 42)]@exchange(\"new\")")]
    [InlineData("a[(return 42)]@swap(other@uniq)")]
    public void AnElementBelowADivergingKeyIsUsedAtItsElementType(string statement)
    {
        var source = Elements + statement + "\n    return 0\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join('\n', c.Binding.Issues));
        c.ReportAnalysis();
        Assert.DoesNotContain(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error);
        MinimalEmissionTest.GeneratedBodies(source, OutputKind.Library, accepted: true);
    }

    // SPEC 14.10.3, 15.1.3, 3.5 (DECISIONS R5-M159): an element consumed where its access cannot complete normally is checked on the
    // assumed path by its reachable twin's Move rules, with the twin's codes at the element: an explicit Move into a local or into a
    // call has no static Move Path, nor has a dynamic Array's element (4.7.1, 15.1.5: an index through a conformance never offers Take)
    // (fail-before: each accepted, the old analysis checking nothing there; the Array row is a guard). A part of a temporary is moved as
    // its twin `take(make2(42).0@move)` is, with no
    // record (1a, the owner's list of 2026-11-03: the old analysis's StaticMovePathRequired_Kd there went with H5, the MIR deciding
    // acceptance). A Copy element, a Tuple element's or an element's own, is read as its twin is, with no record. A program without a
    // record is generated as a Library, one with a record is not.
    [Theory]
    [InlineData("let s = a[(return 42)]@move", "a[(return 42)]", "StaticMovePathRequired_Kd")]
    [InlineData("take(a[(return 42)]@move)", "a[(return 42)]", "StaticMovePathRequired_Kd")]
    [InlineData("var xs: Array<string> = [\"a\"]\n    let s = xs[(return 42)]@move", "xs[(return 42)]", "StaticMovePathRequired_Kd")]
    [InlineData("take(make2((return 42)).0@move)", "make2((return 42)).0", "")]
    [InlineData("let k = t[(return 42)].1", "t[(return 42)].1", "")]
    [InlineData("let c = n[0][(return 42)]", "n[0][(return 42)]", "")]
    public void AMoveBelowADivergingKeyIsCheckedAsItsReachableTwin(string statement, string element, string codes)
    {
        var source = Elements + statement + "\n    return 0\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join('\n', c.Binding.Issues));
        c.ReportAnalysis();
        Assert.Equal(
            codes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => (x, (string?)element)),
            TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => (x.Code, x.Text)));
        MinimalEmissionTest.GeneratedBodies(source, OutputKind.Library, accepted: codes.Length == 0);
    }

    // The bare consume of that theory (`let x = a[(return 42)]`) is Binding's TransferRequired_Kd at the element (R6-check H1, DECISIONS
    // BU-84), its one published record: the MIR adds none. The old analysis's Unsupported_Kd at the element path beside it is not
    // restored (1x: the old analysis's limit record, withdrawn at H3b round 0; DECISIONS Q13, R5-M185).
    [Fact]
    public void ABareConsumeBelowADivergingKeyIsBindingsRecord()
    {
        var c = MinimalEmissionTest.Analyze(Elements + "let x = a[(return 42)]\n    return 0\n");
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        Assert.Equal(string.Empty, MinimalEmissionTest.Problems(c));
        Assert.Equal(
            [(nameof(DiagnosticCode.TransferRequired_Kd), (string?)"a[(return 42)]")],
            TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => (x.Code, x.Text)));
    }

    // SPEC 3.1.3, 4.7.1 (DECISIONS R5-M159): the HIR publishes that element Type for the element, for an element and a Tuple element
    // below it and for the local it initializes, which MIR builds with no record (fail-before: Never, and a Type finding at the local).
    [Theory]
    [InlineData("let x = b[(return 42)].n", "b[(return 42)]", "S")]
    [InlineData("let x = n[0][(return 42)]", "n[0][(return 42)]", "i32")]
    [InlineData("let x = n[(return 42)][0]", "n[(return 42)][0]", "i32")]
    [InlineData("let x = t[(return 42)].0", "t[(return 42)].0", "i32")]
    public void AnElementBelowADivergingKeyHasItsElementType(string statement, string element, string type)
    {
        var c = MirBuildTest.Compile(Elements + statement + "\n    return 0\n");
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(type, TyCtxt.Name(HirTables.TypeOf(KotoTree.Walk(c.Kotonoha.RootKoto).Single(x => x.ToString() == element))!));
        var f = c.BuildMir().Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "f" });
        Assert.Equal("i32", TyCtxt.Name(f.Locals.ToArray().Single(static x => x.Name == "x").Type!));
        BuildsWithoutRecords(c);
    }

    // SPEC 14.9.2 step 3, 3.8: a literal whose element is Never awaits its position: beside a source that supplies a candidate it supplies
    // none, and it takes the Target Result Type once the join selects it, nested, in parentheses, as an array element, a dictionary value,
    // a part of a Tuple, array or dictionary literal source and a call argument too, which its published Type shows; where no source
    // supplies a candidate, the Type is formed part by part over the sources other than Never (step 2; DECISIONS R4-M134, BU-43): Tuples
    // by element, arrays as Array<T>, fills at their length and Dictionaries by key and value, through nested selections, `do` and `loop`;
    // MIR builds it at that Type with no record and no finding, also where each exit or yield of an indented body is an assumed delivery
    // (SPEC 14.10.3; DECISIONS R4-M175).
    [Theory]
    [InlineData("let t = if c => (a, (return 1)) else => ((return 2), a)", "((return 2), a)")]
    [InlineData("let t = match c\n        true => (a, (return 1))\n        false => ((return 2), a)", "((return 2), a)")]
    [InlineData("let t = if c => (if d => (a, (return 1)) else => ((return 2), a)) else => (a, a)", "((return 2), a)")]
    [InlineData("let t = if c => (if d => (a, (return 1)) else => ((return 2), a)) else => ((return 3), a)", "((return 3), a)")]
    [InlineData("let t = if c => (a, (return 1)) else if d => ((return 2), a) else => ((return 3), (return 4))", "((return 2), a)")]
    [InlineData("let t = if c => (do => (a, (return 1))) else => ((return 2), a)", "(a, (return 1))")]
    [InlineData("let t = loop\n        if c => exit (a, (return 1))\n        exit ((return 2), a)", "((return 2), a)")]
    [InlineData("let t = label w: do\n        if c => exit to w (a, (return 1))\n        exit to w ((return 2), a)", "((return 2), a)")]
    [InlineData("let t = label s: match c\n        true\n            yield to s (a, (return 1))\n        false\n            yield to s ((return 2), a)", "((return 2), a)")]
    [InlineData("let t = label s: if c\n        yield to s (a, (return 1))\n    else\n        yield to s ((return 2), a)", "((return 2), a)")]
    [InlineData("let g = func [a] (e: bool) => if e => (a, $abort(\"x\")) else => ($abort(\"y\"), a)", "($abort(\"y\"), a)")]
    [InlineData("let t = if c => ((a, (return 1)), a) else => (((return 2), a), a)", "((return 2), a)")]
    [InlineData("let t = if c => [(a, (return 1))] else => [((return 2), a)]", "[((return 2), a)]", "Array<(i64, i64)>")]
    [InlineData("let t = if c => [2 of (a, (return 1))] else => [2 of ((return 2), a)]", "[2 of ((return 2), a)]", "[2 of (i64, i64)]")]
    [InlineData("let t = if c => [2 of (a, (return 1))] else => [((return 2), a), ((return 3), a)]", "[((return 2), a), ((return 3), a)]", "[2 of (i64, i64)]")] // SPEC 4.3.1 bullet 2: the fill fixes the list literal to its length (R7-I2 e1 E8b, I2D2-50 item 5, class 3).
    [InlineData("let t = if c => [\"k\": (a, (return 1))] else => [\"k\": ((return 2), a)]", "[\"k\": ((return 2), a)]", "Dictionary<string, (i64, i64)>")]
    [InlineData("let t = if c => (a, (return 1)) else => (a, (return 2))", "(a, (return 2))", "(i64, Never)")]
    [InlineData("let r = a@ref\n    let t = if c => (r, (return 1)) else => (a, (return 2))", "(r, (return 1))", "(i64, Never)")]
    [InlineData("let t: (() -> i64, i64) = if c => (func [a] () => a, (return 1)) else => ((return 2), a)", "((return 2), a)", "(() -> i64, i64)")]
    [InlineData("let t = if c => (a, a) else => (a, (return 1))", "(a, (return 1))")]
    [InlineData("let t = if c => (a, (return 1)) else => (a, a)", "(a, (return 1))")]
    [InlineData("let t = match c\n        true => (a, a)\n        false => (a, (return 1))", "(a, (return 1))")]
    [InlineData("let t = if c => (a, a) else => (if d => (a, (return 1)) else => (a, (return 2)))", "(a, (return 2))")]
    [InlineData("let t = loop\n        if c => exit (a, (return 1))\n        exit (a, a)", "(a, (return 1))")]
    [InlineData("let t = if c => (a, a) else => ((a, (return 1)))", "(a, (return 1))")]
    [InlineData("let t = if c => (p.x, p.x) else => (p.x, (return 1))", "(p.x, (return 1))")]
    [InlineData("let x = [(a, a), (a, (return 1))]", "(a, (return 1))")]
    [InlineData("let x = [\"k\": (a, a), \"j\": (a, (return 1))]", "(a, (return 1))")]
    [InlineData("g(if c => (a, (return 1)) else => (a, (return 2)))", "(a, (return 2))")]
    [InlineData("let r: (i64, i64) = id(if c => (a, (return 1)) else => (a, (return 2)))", "(a, (return 1))")]
    [InlineData("let t = if c => ((a, a), a) else => ((a, (return 1)), a)", "(a, (return 1))")]
    [InlineData("let t = if c => [(a, a)] else => [(a, (return 1))]", "(a, (return 1))")]
    [InlineData("let t = if c => [\"k\": (a, a)] else => [\"k\": (a, (return 1))]", "(a, (return 1))")]
    [InlineData("let t = if c => [\"k\": a] else => [\"k\": (return 1)]", "[\"k\": (return 1)]", "Dictionary<string, i64>")]
    [InlineData("let t = if c => (a, [\"k\": a]) else => (a, [\"k\": (return 1)])", "[\"k\": (return 1)]", "Dictionary<string, i64>")]
    [InlineData("let t = if c => [1, 2] else => [(return 1)]", "[(return 1)]", "Array<i32>")]
    [InlineData("let t = if c => [] else => [(return 1)]", "[(return 1)]", "Array<Never>")] // SPEC 4.3.1: a place only Never reaches is Never (PLAN G1123 (a)).
    public void ANeverElementLiteralTakesItsJoinsType(string statement, string literal, string type = "(i64, i64)")
    {
        var c = MirBuildTest.Compile(Joins + statement + "\n    return 0\n");
        Assert.Empty(c.Binding.Issues);
        var node = KotoTree.Walk(c.Kotonoha.RootKoto).Single(x => x is TupleLiteralKoto or ArrayLiteralKoto or DictionaryLiteralKoto && x.ToString() == literal);
        Assert.Equal(type, TyCtxt.Name(HirTables.TypeOf(node)!));
        BuildsWithoutRecords(c);
    }

    // SPEC 14.9.2 step 3: the literals a join types late run at its Type: a Never element diverges where it is evaluated, and a literal
    // source or leaf, nested or an array element, holds a value only its join's Type has.
    [Fact]
    public void JoinedLiteralsRunAtTheirJoinsType()
        => ScalarEmissionTest.EmitFixture("NeverContinuation" + Configuration + "Joins", JoinedLiterals, "ok\n");

    // The counterparts: such a literal takes the Target Result Type only when its parts fit it, an array literal's elements included
    // (SPEC 4.3); otherwise the join is a Type mismatch. An @move operand takes no Type from its position, so it keeps its own (SPEC
    // 12.3.1, 13.5.2; the owner, 2026-10-19).
    [Theory]
    [InlineData("let t = if c => (d, d) else => (a, (return 1))")]
    [InlineData("let t = if c => [(a, a)] else => [(a, (return 1)), (a, true)]")]
    [InlineData("let t = if c => [\"k\": (a, a)] else => [\"k\": (a, (return 1)), \"j\": (a, true)]")]
    [InlineData("let t = if c => (a, a) else => (a, (return 1))@move")]
    [InlineData("let t: (i64, i64) = if c => (a, a) else => (a, (return 1))@move")]
    [InlineData("let t = if c => (a, (return 1)) else => (c, a)")]
    [InlineData("let t = if c => (a, (return 1)) else => ((return 2), a, a)")]
    [InlineData("let t = if c => (a, (return 1)) else => [a, (return 2)]")]
    [InlineData("let t = if c => (if d => (a, (return 1)) else => ((return 2), c)) else => (a, a)")]
    [InlineData("let t = if c => [2 of (a, (return 1))] else => [3 of ((return 2), a)]")]
    [InlineData("let t = if c => [2 of 5] else => [3 of a]")]
    [InlineData("let t = if c => [\"k\": (a, (return 1))] else => [\"k\": (c, (return 2))]")]
    [InlineData("let t = if c => (1, (return 1)) else => (2.5, a)")]
    public void ANeverElementLiteralThatDoesNotFitItsJoinIsAMismatch(string statement)
    {
        var c = MirBuildTest.Compile(Joins + statement + "\n    return 0\n");
        Assert.Contains(c.Binding.Issues, static x => x.Node is IfKoto && x.Failure == BindingRequirement.TypeMismatch);
    }

    // SPEC 23.1.2: a conflict in a join formed part by part is one record, at the join whose sources conflict, also when a later use
    // binds its declaration again (a bound source that awaits supplies no candidate, DECISIONS BU-43), and when a nested
    // join holding a waiting literal conflicts within itself: it fails at once, and its outer join rests on that part's record.
    [Theory]
    [InlineData("let t = if c => (if d => (a, (return 1)) else => ((return 2), c)) else => (a, a)")]
    [InlineData("let t = if c => (if d => (a, (return 1)) else => ((return 2), a)) else => (c, (return 3))")]
    [InlineData("let t = if c => (if d => (a, (return 1)) else => (c, (return 2))) else => (a, a)")]
    [InlineData("let t = if c => (if d => (5, a) else => ((return 1), c)) else => ((return 2), a)")]
    public void AConflictInAJoinFormedPartByPartIsOneRecord(string statement)
    {
        var c = MirBuildTest.Compile(Joins + statement + "\n    return t.0\n");
        var issue = Assert.Single(c.Binding.Issues);
        Assert.Equal(BindingRequirement.TypeMismatch, issue.Failure);
    }

    // SPEC 14.9.2 step 3 ("a literal result is not fixed before outer constraints"), 23.1.2 (DECISIONS BU-43): a conflict among literal
    // defaults is the root's, the outermost join of the tree, judged over every position of the flattened tree: one record at the root,
    // also for two inner conflicts (dev: two, one at each inner join) and beside the root's own typed conflict (dev: one, at the inner
    // join); every nested join rests on it.
    [Theory]
    [InlineData("let t = if c => (if d => 5 else => 2.5) else => 2.5")]
    [InlineData("let t = if c => (if d => (if c => 5 else => 2.5) else => 2.5) else => 2.5")]
    [InlineData("let t = if c => (if d => (5, (return 1)) else => (2.5, (return 2))) else => ((return 3), a)")]
    [InlineData("let t = if c => (if d => 5 else => 2.5) else => (return 3)")]
    [InlineData("let t = if c => ((if d => 5 else => 2.5), (if d => 6 else => 3.5)) else => ((return 1), (return 2))")]
    [InlineData("let t = if c => ((if d => 5 else => 2.5), a, (return 1)) else => ((return 2), true, (return 3))")]
    public void ADefaultsConflictIsRecordedOnceAtTheOutermostJoin(string statement)
    {
        var c = MirBuildTest.Compile(Joins + statement + "\n    return 0\n");
        var issue = Assert.Single(c.Binding.Issues);
        Assert.Equal(BindingRequirement.TypeMismatch, issue.Failure);
        Assert.Same(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IfKoto>().First(), issue.Node);
    }

    // SPEC 23.1.2, 14.9.2 step 3 (DECISIONS BU-43): a failed part stops no formation, so a defaults conflict among the other parts of
    // the tree is still found and is the root's record, beside the other failure's own record (dev: at the inner join), also when the
    // other failure is a sibling join's own conflict.
    [Theory]
    [InlineData("let t = if c => (if d => 5 else => 2.5) else => nope")]
    [InlineData("let t = if c => (if d => 5 else => 2.5) else => missing()")]
    [InlineData("let t = if c => (if d => 5 else => 2.5) else => id(nope)")]
    [InlineData("let t = if c => nope else => (if d => 5 else => 2.5)")]
    [InlineData("let t = if c => ((if d => 5 else => 2.5), (return 1)) else => (nope, (return 2))")]
    [InlineData("let t = if c => (if d => (5, (return 1)) else => (2.5, (return 2))) else => (if d => (a, a) else => (true, a))")]
    [InlineData("let t = if c => [(if d => 5 else => 2.5)] else => [nope]")]
    [InlineData("let t = if c => [\"k\": (if d => 5 else => 2.5)] else => [\"k\": nope]")]
    [InlineData("let t = if c => (if d => (if c => 5 else => 2.5) else => 2.5) else => nope")]
    public void ADefaultsConflictBesideAnotherFailureIsTheRootsRecord(string statement)
    {
        var c = MirBuildTest.Compile(Joins + statement + "\n    return 0\n");
        var root = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IfKoto>().First();
        Assert.Equal(2, c.Binding.Issues.Count);
        Assert.Single(c.Binding.Issues, x => x.Failure == BindingRequirement.TypeMismatch && ReferenceEquals(x.Node, root));
    }

    // SPEC 23.1.2 (DECISIONS BU-43): an unreadable character literal is bound as `char`, its lexer record standing for it, so a join
    // forms its Type over it and a later use keeps its own record. The read is unreachable and only the first arm places `t.0`, so it is
    // also UninitializedPlace_Kd, as in SPEC 14.9.2's `pick` (14.10.3 per part; the owner's 「A で進める（推奨）」, DECISIONS R4-M175).
    [Fact]
    public void AnUnreadableLiteralIsATypedPartOfItsJoin()
    {
        const string Source = "func f(c: bool, a: i64) -> i64\n    let t = if c => ('ab', (return 1)) else => ((return 2), 'x')\n    let z: i64 = t.0\n    return 0\n" +
            "public func main() => ()\n";
        var codes = DiagnosticCorpus.Check(Source).Diagnostics.Select(static x => x.Code).Order();
        Assert.Equal([nameof(DiagnosticCode.InvalidCharLiteral_Kd), nameof(DiagnosticCode.TypeMismatch_Kd), nameof(DiagnosticCode.UninitializedPlace_Kd)], codes);
    }

    // DECISIONS BU-9 r1, BU-43: a failed part is no waiting part, so no Type is formed over it and no literal is bound twice; its join
    // rests on it, and so does each source of that join that holds no literal: the program keeps the failed part's one record. An empty
    // literal at a place no other part reaches has no Type (SPEC 4.3.1, 14.9.2 step 4): its own record (PLAN G1123 (a)).
    [Theory]
    [InlineData("let t = if c => (missing, (return 1)) else => ((return 2), [a])")]
    [InlineData("let t = if c => ([], (return 1)) else => ((return 2), [a])")]
    public void AFailedPartIsNoWaitingPart(string statement)
    {
        var source = "func f(c: bool, a: i64) -> i64\n    " + statement + "\n    return 0\npublic func main() => ()\n";
        var diagnostic = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnresolvedBinding_Kd), diagnostic.Code);
    }

    // SPEC 3.8: Never is a subtype of no other Type, at any depth: a Type holding Never relates only by identity, a Function Type's result
    // and input included (the section's own example), and through a Type argument in either direction; Never fitting is the judgment of
    // a Never expression alone.
    [Theory]
    [InlineData("struct Sink<T>\n    public var f: (T) -> ()\nfunc g(s: Sink<i32>)\n    let t: Sink<Never> = s@move\n")]
    [InlineData("struct Sink<T>\n    public var f: (T) -> ()\nfunc g(s: Option<Sink<i32>>)\n    let t: Option<Sink<Never>> = s@move\n")]
    [InlineData("func f(handler: (i32) -> Never) -> ()\n    let g: (i32) -> i32 = handler@move\n")]
    [InlineData("func f(handler: (i32) -> ()) -> ()\n    let g: (Never) -> () = handler@move\n")]
    [InlineData("func f(a: i64) -> i64\n    let u = (a, (return 1))\n    let t: (i64, i64) = u\n    return 0\n")]
    [InlineData("func take(t: (i64, i64)) => ()\nfunc f(a: i64, u: (i64, Never))\n    take(u)\n")]
    public void ATypeHoldingNeverRelatesOnlyByIdentity(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Contains(c.Binding.Issues, static x => x.Failure is BindingRequirement.TypeMismatch or BindingRequirement.NoApplicableCandidate);
    }

    // SPEC 3.8, 10.7: Never fitting at a value position, and 10.7's result compatibility (R <: Q or R is Never) at an implementation's
    // result: a Function Item and a contract implementation whose result is Never.
    [Theory]
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc f()\n    let x: i64 = stop()\n    let t: (i64, i64) = (1, stop())\n")]
    [InlineData("func h(x: i32) -> Never => $abort(\"x\")\nlet g: (i32) -> i32 = h\n")]
    [InlineData("contract Empty\n    func empty() -> Self\nstruct Impossible\n    Self is Empty\n    public func empty() -> Never => $abort(\"no value\")\n")]
    public void NeverFittingIsAValueAndResultJudgment(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.4 step 2: parameter Types rank no candidates, Never's included: `f(x: Never)` and `f(x: i32)` both take `stop()`, by
    // Never fitting, and are incomparable.
    [Fact]
    public void ANeverParameterRanksNoCandidate()
    {
        var c = MinimalEmissionTest.Analyze(Stop + "func f(x: Never) -> i32 => 1\nfunc f(x: i32) -> i32 => 2\nlet r = f(stop())\n");
        Assert.Contains(c.Binding.Issues, static x => x.Failure == BindingRequirement.Ambiguous);
    }

    // SPEC 14.9.2 step 3: a literal holding Never that a join types late fits a Target Result Type fixed by an outer expectation through
    // its late Type, not by Never fitting, also in parentheses and when a nested join waited for it.
    [Theory]
    [InlineData("let t: (i64, i64) = if c => (a, a) else => ((a, (return 1)))", "(a, (return 1))")]
    [InlineData("let t: (i64, i64) = if c => (a, a) else => (if d => (a, (return 1)) else => (a, 4000000000))", "(a, (return 1))")]
    [InlineData("let t = if c => (a, a) else => (if d => (a, (return 1)) else => (a, 4000000000))", "(a, (return 1))")]
    [InlineData("let t: (i64, i64) = if c => (a, a) else => (a, (return 1))", "(a, (return 1))")]
    public void ANeverElementLiteralFitsAnExpectedJoinByItsLateType(string statement, string literal)
    {
        var c = MirBuildTest.Compile(Joins + statement + "\n    return 0\n");
        Assert.Empty(c.Binding.Issues);
        var tuple = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<TupleLiteralKoto>().Single(x => x.ToString() == literal);
        Assert.Equal("(i64, i64)", TyCtxt.Name(HirTables.TypeOf(tuple)!));
        BuildsWithoutRecords(c);
    }

    // SPEC 3.1.3: Never is Copy and Owned, so a Type storing it is Copy and Owned by its structure, and a bare read of a Place of such
    // a Type is a Copy. The MIR accepts every row (R6-check H5).
    [Theory]
    [InlineData("func f()\n    var t = (1, stop())\n", "t", 0)]
    [InlineData("func f()\n    let a: Option<Never> = .None\n", "a", 0)]
    [InlineData("func f(a: Option<Never>) => ()\n", "a", 0)]
    [InlineData("func f()\n    let a: Option<Never> = .None\n    let b = a\n    let c = a\n", "a", 2)]
    [InlineData("func g(a: Never, b: Never) => ()\nfunc f(x: Never) => g(x, x)\n", "x", 2)]
    public void APlaceHoldingNeverIsReadByCopy(string source, string place, int copies)
    {
        var c = MinimalEmissionTest.Analyze(Stop + source);
        Assert.Empty(c.Binding.Issues);
        Assert.Empty(c.Problems);
        HirTables.Publish(c);
        var reads = KotoTree.Walk(c.Kotonoha.RootKoto).Where(x => x.ToString() == place && HirTables.AdjustOf(x).Acquire != HirAcquire.Unset).ToArray();
        Assert.Equal(copies, reads.Length);
        Assert.All(reads, static x => Assert.Equal(HirAcquire.Copy, HirTables.AdjustOf(x).Acquire));
    }

    // SPEC 14.9.3, 14.10.3, 13.5.3: an explicit acquisition of a Place of Type Never supplies no normal completion and keeps its effect:
    // `x@move` Moves x, and the later bare read is a Copy checked on the assumed path; `x@copy` and `x@Never` stay an Identity.
    [Theory]
    [InlineData("x@move", true)]
    [InlineData("x@copy", false)]
    [InlineData("x@Never", false)]
    public void AnExplicitAcquisitionOfANeverPlaceKeepsItsOperation(string acquisition, bool moves)
    {
        var operand = moves ? HirAcquire.Move : HirAcquire.Copy;
        var c = MinimalEmissionTest.Analyze("func pass(x: Never, y: Never) => ()\nfunc absurd(x: Never) => pass(" + acquisition + ", x)\n");
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(moves, MirTargetSide.MirSide(c).Any(static x => x.Code == DiagnosticCode.MovedPlace_Kd));
        HirTables.Publish(c);
        var conversion = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>().Single();
        Assert.Equal((HirOp.Group, HirCompletion.Diverges), (HirTables.Op(conversion), HirTables.CompletionOf(conversion)));
        Assert.Equal(operand, HirTables.AdjustOf(conversion.Left).Acquire);
        var read = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto), x => x.ToString() == "x" && !ReferenceEquals(x, conversion.Left) && HirTables.AdjustOf(x).Acquire != HirAcquire.Unset);
        Assert.Equal(HirAcquire.Copy, HirTables.AdjustOf(read).Acquire);
    }

    // SPEC 14.9.3, 14.10.3, 13.5.6: an explicit borrow of a Place of Type Never forms its Loan like any explicit borrow and supplies no
    // normal completion, so a later Move of the Place is a Loan conflict on the assumed path. `var y = x` supplies no value either
    // (SPEC 14.10.3), so the exclusive borrows read an uninitialized `y`: the MIR's UninitializedPlace_Kd at the borrow (ledger row a1-c3).
    [Theory]
    [InlineData("func pass(a: ref/Never, b: Never) => ()\nfunc absurd(x: Never) => pass(x@(ref/Never), x@move)\n", "x@(ref/Never)", DiagnosticCode.ComparisonLoanConflict_Kd, "x@move", "x")]
    [InlineData("func pass(a: ref/Never, b: Never) => ()\nfunc absurd(x: Never) => pass(x@ref, x@move)\n", "x@ref", DiagnosticCode.ComparisonLoanConflict_Kd, "x@move", "x")]
    [InlineData("func pass(a: uniq/Never) => ()\nfunc absurd(x: Never)\n    var y = x\n    pass(y@(uniq/Never))\n", "y@(uniq/Never)", DiagnosticCode.UninitializedPlace_Kd, "y@(uniq/Never)", null)]
    [InlineData("func pass(a: uniq/Never) => ()\nfunc absurd(x: Never)\n    var y = x\n    pass(y@uniq)\n", "y@uniq", DiagnosticCode.UninitializedPlace_Kd, "y@uniq", null)]
    public void AnExplicitBorrowOfANeverPlaceFormsItsLoan(string source, string borrow, DiagnosticCode code, string at, string? subject)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Empty(c.Binding.Issues);
        MirTargetSide.Check(c, (code, MirTargetSide.At(at, subject)));
        HirTables.Publish(c);
        var conversion = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>().Single(x => x.ToString() == borrow);
        Assert.Equal((HirOp.Borrow, HirCompletion.Diverges), (HirTables.Op(conversion), HirTables.CompletionOf(conversion)));
        var type = conversion.TypeOf()!;
        Assert.Equal((borrow.Contains("uniq", StringComparison.Ordinal) ? SemanticsKind.Uniq : SemanticsKind.Ref, BoundType.Never), (type.Semantics, type.Components[0]));
    }

    // SPEC 14.9.3: a borrow of a Never value, which is no Place, only diverges.
    [Fact]
    public void ABorrowOfANeverValueOnlyDiverges()
    {
        var c = MinimalEmissionTest.Analyze(Stop + "func pass(a: ref/Never) => ()\nfunc f() => pass(stop()@ref)\nfunc g() => pass(stop()@(ref/Never))\n");
        Assert.Empty(c.Binding.Issues);
        HirTables.Publish(c);
        Assert.All(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>(), static x => Assert.Equal(HirOp.Convert, HirTables.Op(x)));
    }

    // The counterpart: a Type storing a Non-Copy part beside Never is Non-Copy, so a bare read of its Place is a Move that needs @move
    // (SPEC 3.5): Binding's TransferRequired_Kd at each read (R6-check H1, DECISIONS BU-84).
    [Fact]
    public void APlaceHoldingNeverAndANonCopyPartIsNotCopied()
    {
        var c = MinimalEmissionTest.Analyze("func f(a: Option<(string, Never)>)\n    let b = a\n    let c = a\n");
        Assert.Equal([(DiagnosticCode.TransferRequired_Kd, "a"), (DiagnosticCode.TransferRequired_Kd, "a")], c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
    }

    // SPEC 14.10.3 (DECISIONS Q123): the item after a stop is checked as if it were reached, and from there the code has the paths of
    // reached code, so each body has behind an `$abort` the records that it has without it. An arm of an if or a match, a try's failure
    // path, a require's failure body, a yield or an exit of a value that never completes, a right operand of `and` or `or` and a loop's
    // body that leaves end there, in either spelling: a value placed, a local assigned, a value Moved in the arm (fail-before: a record at
    // each of them behind the `$abort` alone). Where every path is behind a stop of its own, all of them join, however deep each one
    // lies in its construct, and so do both sides of a condition that never completes. What is wrong in reached code stays wrong: a second
    // Move, a value read where a path gives none, a Loan conflict.
    [Theory]
    [InlineData("    let v = if c => 80 else => return 100\n    return v\n", "")]
    [InlineData("    let v = if c\n        yield 80\n    else\n        return 100\n    return v\n", "")]
    [InlineData("    let v = if c => 80 else => fail()\n    return v\n", "")]
    [InlineData("    let v = match o\n        .Some(let n) => n\n        .None => return 100\n    return v\n", "")]
    [InlineData("    let v = try h(c)\n    return .Ok(v)\n", "")]
    [InlineData("    var v: i32\n    v = try h(c)\n    return .Ok(v)\n", "")]
    [InlineData("    var v: i32\n    require c else => return 0\n    v = 1\n    return v\n", "")]
    [InlineData("    var v: i32\n    if c => v = 1 else => return 0\n    return v\n", "")]
    [InlineData("    let v = if c => 1 else => give(s@move)\n    eat(s@move)\n    return v\n", "")]
    [InlineData("    let v = if c => len(s@move) else => return 0\n    eat(s@move)\n    return v\n", "MovedPlace_Kd s")]
    [InlineData("    let v = if c\n        eat(s@move)\n        yield fail()\n    else => 100\n    return v\n", "")]
    [InlineData("    let v = loop\n        if c => exit 1\n        exit fail()\n    return v\n", "")]
    [InlineData("    let v = c or return 0\n    return if v => 1 else => 2\n", "")]
    [InlineData("    let v = c and fail()\n    return if v => 1 else => 2\n", "")]
    [InlineData("    var v: bool\n    v = c or return 0\n    return if v => 1 else => 2\n", "")]
    [InlineData("    let v = fail() or c\n    return if v => 1 else => 2\n", "UninitializedPlace_Kd v")]
    [InlineData("    for n in [1, 2]\n        return len(s@move) + n\n    return len(s@move)\n", "")]
    [InlineData("    while c\n        return len(s@move)\n    return len(s@move)\n", "")]
    [InlineData("    let v = loop\n        if c => return 0\n        exit len(s@move)\n    return v\n", "")]
    [InlineData("    var v: i32\n    loop\n        v = 1\n        exit\n    return v\n", "")]
    [InlineData("    for n in [1, 2]\n        eat(s@move)\n    return 0\n", "MovedPlace_Kd s")]
    [InlineData("    if c => return 0\n    else\n        eat(s@move)\n        return 1\n    eat(s@move)\n    return 2\n", "MovedPlace_Kd s")]
    [InlineData("    if c => return 0\n    else\n        do\n            eat(s@move)\n            return 1\n    eat(s@move)\n    return 2\n", "MovedPlace_Kd s")]
    [InlineData("    match o\n        .Some(let n)\n            if n > 3\n                eat(s@move)\n                return 0\n            else => fail()\n        .None => return 1\n    eat(s@move)\n    return 2\n", "MovedPlace_Kd s")]
    [InlineData("    var v: i32\n    if c\n        v = 1\n        return 0\n    else\n        do => return 1\n    return v\n", "UninitializedPlace_Kd v")]
    [InlineData("    let v: (i32, i32) = if c => (1, (return 1)) else => (do => (do => ((return 2), 1)))\n    return v.0\n", "UninitializedPlace_Kd v.0")]
    [InlineData("    var v: i32\n    if (return 1) => v = 1 else => ()\n    return v\n", "UninitializedPlace_Kd v")]
    [InlineData("    let v = if (return 1) => fail() else => 2\n    return v\n", "")]
    [InlineData("    eat(s@move)\n    eat(s@move)\n    return 0\n", "MovedPlace_Kd s")]
    [InlineData("    var v: i32\n    if c => v = 1\n    return v\n", "UninitializedPlace_Kd v")]
    [InlineData("    var v = 1\n    let r = v@ref\n    v = 2\n    return r@follow\n", "ComparisonLoanConflict_Kd v = 2")]
    public void CodeBehindAStopHasThePathsOfReachedCode(string body, string records)
    {
        var result = body.Contains(".Ok(", StringComparison.Ordinal) ? "Result<i32, string>" : "i32";
        foreach (var stop in new[] { string.Empty, "    $abort(\"not written yet\")\n" })
        {
            var c = MinimalEmissionTest.Analyze(
                "func fail() -> Never => fail()\nfunc give(s: string) -> Never => fail()\nfunc eat(s: string) => ()\nfunc len(s: string) -> i32 => 1\n" +
                "func h(c: bool) -> Result<i32, string> => if c => .Ok(1) else => .Err(\"e\")\n" +
                $"func f(c: bool, s: string, o: Option<i32>) -> {result}\n{stop}{body}",
                output: OutputKind.Library);
            Assert.Empty(c.Binding.Issues);
            Assert.Equal(records, MinimalEmissionTest.Problems(c));
        }
    }

    // SPEC 14.10.3 (DECISIONS Q123): a source of Type Never completes no construct of another Type, whether a body is written `=> return x`,
    // ends behind a `return x` on a line of its own or yields a value that never comes, a `yield fail()` or a loop's `exit fail()`
    // (Target.Delivery), so beside an arm that gives its value behind a stop it does not reach the construct's end:
    // an overwrite whose value Moves the target, a let, a match arm, a reference pointed elsewhere (fail-before: a record in the first
    // spelling alone). Where no arm completes, the construct is of Type Never itself and each arm is a way on, so what one of them lacks or
    // Moved counts, in both spellings; and so does a Never part of a Tuple, which is not of Type Never. Each body has no record without its
    // `$abort`.
    [Theory]
    [InlineData("    var t = \"t\"\n    t = if c\n        $abort(\"x\")\n        yield same(t@move)\n    else => return 0\n    return len(t@move)\n", "")]
    [InlineData("    var t = \"t\"\n    t = if c\n        $abort(\"x\")\n        yield same(t@move)\n    else\n        return 0\n    return len(t@move)\n", "")]
    [InlineData("    var t = \"t\"\n    t = if c => fail() else\n        $abort(\"x\")\n        yield same(t@move)\n    return len(t@move)\n", "")]
    [InlineData("    var t = \"t\"\n    t = if c\n        $abort(\"x\")\n        yield same(t@move)\n    else\n        yield fail()\n    return len(t@move)\n", "")]
    [InlineData("    var t = \"t\"\n    t = loop\n        if c\n            $abort(\"x\")\n            exit same(t@move)\n        exit fail()\n    return len(t@move)\n", "")]
    [InlineData("    let v = if c\n        $abort(\"x\")\n        yield 80\n    else\n        yield (return 100)\n    return v\n", "")]
    [InlineData("    let v = if c\n        $abort(\"x\")\n        yield 80\n    else => return 100\n    return v\n", "")]
    [InlineData("    let v = if c\n        $abort(\"x\")\n        yield 80\n    else\n        return 100\n    return v\n", "")]
    [InlineData("    let v = match o\n        .Some(let n)\n            $abort(\"x\")\n            yield n\n        .None => return 0\n    return v\n", "")]
    [InlineData("    var a = 1\n    var b = 2\n    var r = a@ref\n    r = if c\n        $abort(\"x\")\n        yield b@ref\n    else => return 0\n    a = 3\n    return r@follow\n", "")]
    [InlineData("    var v: i32\n    if c\n        $abort(\"x\")\n        v = 80\n    else => return 100\n    return v\n", "UninitializedPlace_Kd v")]
    [InlineData("    var v: i32\n    if c\n        $abort(\"x\")\n        v = 80\n    else\n        return 100\n    return v\n", "UninitializedPlace_Kd v")]
    [InlineData("    if c\n        eat(s@move)\n        return 0\n    else\n        $abort(\"x\")\n        ()\n    eat(s@move)\n    return 1\n", "MovedPlace_Kd s")]
    [InlineData("    let v = if c\n        $abort(\"x\")\n        yield (1, 2)\n    else => (1, (return 2))\n    return v.1\n", "UninitializedPlace_Kd v.1")]
    public void ASourceOfTypeNeverCompletesNoOtherConstruct(string body, string records)
    {
        var reached = string.Join('\n', body.Split('\n').Where(static x => !x.Contains("$abort", StringComparison.Ordinal)));
        foreach (var (source, expected) in new[] { (reached, string.Empty), (body, records) })
        {
            var c = MinimalEmissionTest.Analyze(
                "func fail() -> Never => fail()\nfunc eat(s: string) => ()\nfunc same(s: string) -> string => s@move\nfunc len(s: string) -> i32 => 1\n" +
                $"func f(c: bool, s: string, o: Option<i32>) -> i32\n{source}",
                output: OutputKind.Library);
            Assert.Empty(c.Binding.Issues);
            Assert.Equal(expected, MinimalEmissionTest.Problems(c));
        }
    }

    // SPEC 14.10.3, 16.1.2 (DECISIONS Q123): a transfer whose value is of Type Never delivers nothing, so it leaves no scope and ends where it
    // stands: the cleanup that a real path runs has that path's state alone, as where the value stands on a line of its own ({0} empty). A
    // transfer that comes there has its own (fail-before: the record of each defer).
    [Theory]
    [InlineData("    label work: do\n        defer => show(s)\n        if c => {0}lose(s@move)\n        use(1)\n", "exit to work ", "")]
    [InlineData("    var total: i32\n    label work: do\n        defer => use(total)\n        if c => {0}fail()\n        total = 3\n", "exit to work ", "")]
    [InlineData("    label work: if c\n        defer => show(s)\n        if d => {0}lose(s@move)\n        use(1)\n    else => ()\n", "yield to work ", "")]
    [InlineData("    label work: do\n        defer => show(s)\n        if c => {0}lose(s@move)\n        use(1)\n", "return ", "")]
    [InlineData("    $abort(\"x\")\n    label work: do\n        defer => show(s)\n        if c => {0}lose(s@move)\n        use(1)\n", "exit to work ", "")]
    [InlineData("    var total: i32\n    label work: do\n        defer => use(total)\n        if find(1) as n => {0}fail()\n        total = 3\n", "exit to work ", "")]
    [InlineData("    defer => show(s)\n    require find(1) as n else => {0}lose(s@move)\n    use(n)\n", "return ", "")]
    [InlineData("    var total: i32\n    label work: do\n        defer => use(total)\n        if c => exit to work\n        if d => {0}fail()\n        total = 3\n", "exit to work ", "UninitializedPlace_Kd use(total)")]
    public void ATransferOfANeverValueLeavesNoScope(string body, string transfer, string records)
    {
        foreach (var head in new[] { string.Empty, transfer })
        {
            var c = MinimalEmissionTest.Analyze(
                "func fail() -> Never => fail()\nfunc lose(s: string) -> Never => fail()\nfunc show(s: ref/string) => ()\nfunc use(n: i32) => ()\n" +
                "func find(n: i32) -> Option<i32> => .None\nfunc f(c: bool, d: bool, s: string)\n" + body.Replace("{0}", head, StringComparison.Ordinal),
                output: OutputKind.Library);
            Assert.Empty(c.Binding.Issues);
            Assert.Equal(records, MinimalEmissionTest.Problems(c));
        }
    }

    // SPEC 14.10.3's examples, and those of 14.9.2 that rest on it, each with its comment's answer.
    [Theory]
    [InlineData("func f(label: string, numbers: Array<i32>) -> string\n    $abort(\"not written yet\")\n    for n in numbers => return join(label@move, n)\n    return label@move\n", "")]
    [InlineData("func f()\n    var p: i32\n    label w: do\n        defer => loop => ()\n        exit to w\n    use(p)\n", "UninitializedPlace_Kd use(p)")]
    [InlineData("func f(x: string)\n    consume(x@move)\n    fail()\n    consume(x@move)\n", "MovedPlace_Kd x")]
    [InlineData("func f()\n    let y: i32 = fail()\n    use(y)\n", "UninitializedPlace_Kd use(y)")]
    [InlineData("func pass(x: Never, y: Never) => ()\nfunc absurd(x: Never)\n    pass(x@move, x)\n", "MovedPlace_Kd x")]
    [InlineData("func f() -> i32\n    var s = \"s\"\n    _ = s == pick((return 1), poke(s@uniq))\n    return 0\n", "")]
    [InlineData("func f() -> i32\n    var s = \"s\"\n    _ = s == pick(fail(), poke(s@uniq))\n    return 0\n", "CallActivationConflict_Kd poke(s@uniq)")]
    [InlineData("func f(ready: bool, large: i64) -> i64\n    let both = if ready => (large, (return 1)) else => ((return 2), large)\n    return both.0\n", "UninitializedPlace_Kd both.0")]
    [InlineData("func f(ready: bool, large: i64) -> i64\n    let fills = if ready => [2 of (large, (return 1))] else => [2 of ((return 2), large)]\n    return fills[0].0\n", "UninitializedPlace_Kd fills[0].0")]
    [InlineData(Animals + "func scoreInBranch(animal: objref/Animal) -> i32\n    if animal as dog: objref/Dog\n        return 0\n        return dog.score()\n    return 0\n", "")]
    [InlineData(Animals + "func scoreAfterReturn(animal: objref/Animal) -> i32\n    return 0\n    require animal as dog: objref/Dog else => return 1\n    return dog.score()\n", "")]
    [InlineData(Animals + "func f()\n    if fail() as dog: objref/Dog => use(dog.score())\n", "UninitializedPlace_Kd dog")]
    public void TheExamplesOfUnreachableCodeHold(string source, string records)
    {
        var c = MinimalEmissionTest.Analyze(
            "func fail() -> Never => fail()\nfunc use(n: i32) => ()\nfunc consume(s: string) => ()\nfunc join(label: string, n: i32) -> string => label@move\n" +
            "func pick(a: string, b: string) -> string => a@move\nfunc poke(s: uniq/string) -> string => \"\"\n" + source,
            output: OutputKind.Library);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(records, MinimalEmissionTest.Problems(c));
    }

    // SPEC 14.9.1, 14.10.3 (the owner's 「SPEC's letter」; DECISIONS R4-M175): an explicit source in unreachable code counts and is assumed
    // delivered, and a construct that is no Never form gets no completion from its body's end arrival, so a do and a loop whose bodies end
    // after a transfer or a Never call initialize their local through their exits (fail-before: UninitializedPlace_Kd at `r`). An
    // assumed completion initializes nothing: a value end or a delivery of a Never value places nothing, and a Never form (a `loop` or an
    // `if` whose condition diverges) nothing it is placed into, so each read below is UninitializedPlace_Kd; an exit's drop tree runs.
    // A source that leaves beside one that completes ends there, after `return` as where it is reached (DECISIONS Q123): an
    // arm (the `if` after `return 0`), a loop's exit of a Never value, a right operand of `and`.
    [Theory]
    [InlineData("func f() -> i32\n    let r = label w: do\n        return 1\n        exit to w 3\n    return r\n", "")]
    [InlineData("func f() -> i32\n    let r = loop\n        return 1\n        exit 3\n    return r\n", "")]
    [InlineData("func f() -> i32\n    let r = label w: do\n        fail()\n        exit to w 3\n    return r\n", "")]
    [InlineData("func f() -> i32\n    var p: i32\n    let r = label w: do\n        return 1\n        exit to w 3\n    return p\n", "UninitializedPlace_Kd p")]
    [InlineData("func f() -> i32\n    let r: i32 = label w: do\n        return 1\n    return r\n", "UninitializedPlace_Kd r")]
    [InlineData("func f(c: bool) -> i32\n    let r: i32 = label w: do\n        exit to w fail()\n    return r\n", "UninitializedPlace_Kd r")]
    [InlineData("func g()\n    let r = loop => fail()\n    let s = r\n", "UninitializedPlace_Kd r")]
    [InlineData("func f(c: bool, a: i64) -> i64\n    return 9\n    let t = loop\n        if c => exit a\n        exit fail()\n    let u = t\n    return u\n", "")]
    [InlineData("func f(c: bool, a: i64) -> i64\n    let t = loop\n        if c => exit a\n        exit fail()\n    let u = t\n    return u\n", "")]
    [InlineData("func f() -> i32\n    let r = if (return 1) => fail() else => 2\n    return r\n", "")]
    [InlineData("func f() -> i32\n    let r = if fail() => fail() else => 2\n    return r\n", "")]
    [InlineData("func f(c: bool) -> i32\n    return 0\n    let r = if c => fail() else => 2\n    return r\n", "")]
    [InlineData("func g(c: bool) -> i32\n    let r = match fail()\n        _ if c => fail()\n        _ => 2\n    return r\n", "")]
    [InlineData("func f(c: bool) -> bool\n    return true\n    let b = c and fail()\n    return b\n", "")]
    [InlineData(
        "struct T\n    drop => ()\nfunc take(x: T) => ()\nfunc f(x: T) -> i32\n    label w: do\n        defer => take(x@move)\n        exit to w fail()\n" +
        "    take(x@move)\n    return 1\n",
        "MovedPlace_Kd x")]
    public void AnAssumedSourceCountsAndInitializesNothing(string source, string records)
    {
        var c = MinimalEmissionTest.Analyze("func fail() -> Never => fail()\n" + source, output: OutputKind.Library);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(records, MinimalEmissionTest.Problems(c));
    }

    // SPEC 14.10.3 per part (the owner's 「A で進める（推奨）」; DECISIONS R4-M175): a construction holding a Never part places its other parts
    // and nothing into the Never part, as a value end, through an exit (an assumed delivery places its operand's value) and nested, in any
    // position, a Tuple or a fixed array; a read of a placed part is valid, of the Never part UninitializedPlace_Kd. Each read is
    // unreachable (after `return`, or after an `if` whose arms both diverge). Fail-before on dev 66de6a02a: it rejected the do rows'
    // placed-part reads (an exit holding a Never part built no delivery) and accepted every Never-part read but the do's, and the whole read.
    // An exit's operand `(a, (return 1)).0` reads the placed part, so it is valid. A dynamic Array's unplaced element leaves the whole
    // Array incomplete, so `t[1]`, an element without a Move Path, is UninitializedPlace_Kd (SPEC 15.1.3; PLAN D-661: dev accepted it, the
    // stated limit). A construct nested in an aggregate gives its component what each path placed (the
    // owner's 「修正して進める」): on a real path the read is valid (fail-before at 878717d52: UninitializedPlace_Kd, the parts applied on every
    // path); after `return` it is valid too beside a source that completes (DECISIONS Q123).
    [Theory]
    [InlineData("return 9\n    let t = loop\n        if c => exit (a, a)\n        exit (a, (return 1))\n    return t.0", "")]
    [InlineData("return 9\n    let t = loop\n        if c => exit (a, a)\n        exit (a, (return 1))\n    return t.1", "")]
    [InlineData("return 9\n    let t = loop\n        if c => exit (a, a)\n        exit ((return 2), a)\n    return t.1", "")]
    [InlineData("return 9\n    let t = loop\n        if c => exit (a, a)\n        exit (a, fail())\n    return t.0", "")]
    [InlineData("return 9\n    let t = label w: do\n        if c => exit to w (a, a)\n        exit to w (a, (return 1))\n    return t.0", "")]
    [InlineData("return 9\n    let t = label w: do\n        if c => exit to w (a, a)\n        exit to w (a, (return 1))\n    return t.1", "")]
    [InlineData("return 9\n    let t = label w: do\n        if c => exit to w (a, (return 1))\n        exit to w (a, (return 2))\n    return t.0", "")]
    [InlineData("return 9\n    let t = label w: do\n        if c => exit to w (a, (return 1))\n        exit to w (a, (return 2))\n    return t.1", "UninitializedPlace_Kd t.1")]
    [InlineData("return 9\n    let t = if c => (a, a) else => (a, (return 1))\n    return t.0", "")]
    [InlineData("return 9\n    let t = if c => (a, a) else => (a, (return 1))\n    return t.1", "")]
    [InlineData("return 9\n    let t = match c\n        true => (a, a)\n        false => ((return 2), a)\n    return t.1", "")]
    [InlineData("return 9\n    let t = match c\n        true => (a, a)\n        false => ((return 2), a)\n    return t.0", "")]
    [InlineData("let t = if c => (a, (return 1)) else => (a, (return 2))\n    return t.0", "")]
    [InlineData("let t = if c => (a, (return 1)) else => (a, (return 2))\n    return t.1", "UninitializedPlace_Kd t.1")]
    [InlineData("return 9\n    let t = ((return 1), a, a)\n    return t.1 + t.2", "")]
    [InlineData("return 9\n    let t = ((return 1), a, a)\n    return t.0", "UninitializedPlace_Kd t.0")]
    [InlineData("return 9\n    let t = (a, (return 1), a)\n    return t.0 + t.2", "")]
    [InlineData("return 9\n    let t = (a, (return 1), a)\n    return t.1", "UninitializedPlace_Kd t.1")]
    [InlineData("return 9\n    let t = (a, a, fail())\n    return t.0 + t.1", "")]
    [InlineData("return 9\n    let t = (a, a, fail())\n    return t.2", "UninitializedPlace_Kd t.2")]
    [InlineData("return 9\n    let t = ((a, (return 1)), a)\n    return t.0.0 + t.1", "")]
    [InlineData("return 9\n    let t = ((a, (return 1)), a)\n    return t.0.1", "UninitializedPlace_Kd t.0.1")]
    [InlineData("return 9\n    let t: [2 of i64] = [a, (return 1)]\n    return t[0]", "")]
    [InlineData("return 9\n    let t: [2 of i64] = [a, (return 1)]\n    return t[1]", "UninitializedPlace_Kd t[1]")]
    [InlineData("return 9\n    let t = (a, (return 1))\n    let u = t\n    return u.0", "UninitializedPlace_Kd t")]
    [InlineData("return 9\n    let t = loop\n        if c => exit a\n        exit (a, (return 1)).0\n    return t", "")]
    [InlineData("return 9\n    let t = label s: if c\n        yield to s a\n    else\n        yield to s (a, (return 1)).0\n    return t", "")]
    [InlineData("return 9\n    let t: Array<i64> = [a, (return 1)]\n    return t[1]", "UninitializedPlace_Kd t[1]")]
    [InlineData("let t = ((if c => (a, (return 1)) else => (a, a)), a)\n    return t.0.1", "")]
    [InlineData("let t = ((if c => (a, fail()) else => (a, a)), a)\n    return t.0.1", "")]
    [InlineData("let t = [2 of (if c => (a, (return 1)) else => (a, a))]\n    return t[1].1", "")]
    [InlineData("let t = ((label w: do\n        if c => exit to w (a, (return 1))\n        exit to w (a, a)\n    ), a)\n    return t.0.1", "")]
    [InlineData("let t = (a, (if c => (a, (return 1)) else => (a, a)))\n    return t.1.1", "")]
    [InlineData("return 9\n    let t = ((if c => (a, (return 1)) else => (a, a)), a)\n    return t.0.0", "")]
    [InlineData("return 9\n    let t = ((if c => (a, (return 1)) else => (a, a)), a)\n    return t.0.1", "")]
    [InlineData("return 9\n    let t = [2 of (if c => (a, (return 1)) else => (a, a))]\n    return t[1].0", "")]
    [InlineData("return 9\n    let t = [2 of (if c => (a, (return 1)) else => (a, a))]\n    return t[1].1", "")]
    [InlineData("return 9\n    let t = [" + Joined + "]\n    return t[0].0", "")]
    [InlineData("return 9\n    let t = [" + Joined + "]\n    return t[0].1", "")]
    [InlineData("return 9\n    let t = ((label w: do\n        if c => exit to w (a, (return 1))\n        exit to w (a, a)\n    ), a)\n    return t.0.1", "")]
    [InlineData("return 9\n    let t = (a, (if c => (a, (return 1)) else => (a, a)))\n    return t.1.1", "")]
    [InlineData("return 9\n    let t = (if c => (a, (return 1)) else => (a, a)).1\n    return t", "")]
    public void AConstructionHoldingANeverPartPlacesItsOtherParts(string body, string records)
    {
        var c = MinimalEmissionTest.Analyze("func fail() -> Never => fail()\nfunc f(c: bool, a: i64) -> i64\n    " + body + "\n", output: OutputKind.Library);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(records, MinimalEmissionTest.Problems(c));
    }

    // PLAN G442 (SPEC 14.10.3, 15.1.2, 15.1.3, 3.4; DECISIONS R4-M175): A1 checks a temp's use as a program Place's but for its own bit,
    // so a construct's value whose Never part no path placed is reported where a call, a comparison or a read of the part consumes it; a
    // placing location takes a whole temp without a use: an aggregate (an Array or tuple literal) and a Dictionary literal's insertion, a
    // Places call (the owner's O-97 (a)) whose first entry looks no key up (U1), while a write where no Move Path exists (a Dictionary
    // value, `d["j"] = X`) uses it (the owner's O-319 (a)). The reachable twins and the Never value consumed directly
    // (M's Q2) stay valid; a part read of a temp absent on one assumed path is rejected as its Var twin is (SPEC 14.10.3's
    // `let y: i32 = fail()`); a Dictionary literal received whole while an entry's value holds an unplaced part is incomplete, as an
    // aggregate is (its insertion's carries, MirMoveData; SPEC 12.4.3), while an unused one and its later entries stay valid. An arm that
    // leaves beside one that completes gives the temp nothing to lack (SPEC 14.10.3; DECISIONS Q123): those rows are valid.
    [Theory]
    [InlineData("return 9\n    g(" + Joined + ")", "")]
    [InlineData("g(" + Joined + ")", "")]
    [InlineData("return 9\n    let b = " + Joined + " == (a, a)", "")]
    [InlineData("let b = " + Joined + " == (a, a)", "")]
    [InlineData("g((a, (return 1)))", "UninitializedPlace_Kd g((a, (return 1)))")]
    [InlineData("return 9\n    h(" + Joined + ".0)", "")]
    [InlineData("return 9\n    h(" + Joined + ".1)", "")]
    [InlineData("h(" + Joined + ".1)", "")]
    [InlineData("return 9\n    return " + Joined + ".1", "")]
    [InlineData("return 9\n    h((return 1))", "")]
    [InlineData("return 9\n    h(if c => a else => (return 1))", "")]
    [InlineData("return 9\n    h((if c => (a, a) else => fail()).0)", "")]
    [InlineData("h((if c => (a, a) else => fail()).0)", "")]
    [InlineData("return 9\n    _ = d.tryInsert(\"j\", " + Joined + ")", "")]
    [InlineData("return 9\n    _ = d.insertOrReplace(\"j\", " + Joined + ")", "")]
    [InlineData("return 9\n    d[\"j\"] = " + Joined, "")]
    [InlineData("let x: Dictionary<(i64, i64), i64> = [(a, (return 4)): 1]", "")]
    [InlineData("let x: Dictionary<(i64, i64), i64> = [(a, a): 1, (a, (return 4)): 2]", "UninitializedPlace_Kd (a, (return 4))")]
    [InlineData("let x = [\"j\": (a, (return 4)), \"k\": (a, a)]", "")]
    [InlineData("let x: Dictionary<string, Dictionary<string, (i64, i64)>> = [\"j\": [\"k\": (a, (return 4))], \"m\": [\"n\": (a, a)]]", "")]
    [InlineData("return 9\n    let x = if c => [\"j\": " + Joined + "] else => [\"j\": (a, a)]", "")]
    [InlineData("return 9\n    let x = [\"j\": g2(" + Joined + ")]", "")]
    [InlineData("return 9\n    let x = [\"j\": " + Joined + ".1]", "")]
    [InlineData("return 9\n    take([\"j\": (a, (return 4))])", "UninitializedPlace_Kd take([\"j\": (a, (return 4))])")]
    [InlineData("return 9\n    let x = [" + Joined + "]", "")]
    [InlineData("let x = [" + Joined + "]", "")] // R7-I2 e1 (SPEC 4.3.1 Places, 14.9.2 steps 2-3): under a collecting literal a join waits for the literal's root, which forms its places (the root `(i64, i64)`) and binds it there; its twins follow.
    [InlineData("return 9\n    let x = [\"j\": " + Joined + "]", "")]
    [InlineData("return 9\n    let x = [(if c => (a, (return 1)) else => ((return 2), a))]", "")]
    [InlineData("let x = [(if c => (a, []) else => (a, [a]))]", "")]
    [InlineData("let x = [[" + Joined + "]]", "")]
    [InlineData("let x = [(" + Joined + ", a)]", "")]
    [InlineData("let w = [(if c => [] else => []), (if c => (return 1) else => [a])]", "")]
    [InlineData("return 9\n    let t = (" + Joined + ", a)", "")]
    public void ATempsUnplacedPartIsReportedWhereItIsConsumed(string body, string records)
    {
        var c = MinimalEmissionTest.Analyze(
            "func fail() -> Never => fail()\nfunc g(x: (i64, i64)) => ()\nfunc g2(x: (i64, i64)) -> i64 => 0\nfunc h(x: i64) => ()\n" +
            "func take(d: Dictionary<string, (i64, i64)>) => ()\n" +
            "func f(c: bool, a: i64, d: uniq/Dictionary<string, (i64, i64)>) -> i64\n    " + body + "\n    return 0\n",
            output: OutputKind.Library);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(records, MinimalEmissionTest.Problems(c));
    }

    // SPEC 14.9.1, 14.9.2 (DECISIONS BU-101, R4-M175): a construct whose every transfer Binding rejected has no source and is a Never form,
    // so its join is reached and the MIR adds no InternalInvariant_Kd: the program keeps its two published records.
    [Theory]
    [InlineData("func f(c: bool)\n    match c\n        true\n            yield 1\n        false\n            yield 2\n")]
    [InlineData("func f(a: i32)\n    if a > 0\n        yield 1\n    else\n        yield 2\n    let z = 1\n")]
    public void AConstructOfRejectedTransfersIsANeverForm(string source)
    {
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        Assert.Equal(string.Empty, MinimalEmissionTest.Problems(c));
        Assert.Equal(
            [nameof(DiagnosticCode.DiscardedTransferTarget_Kd), nameof(DiagnosticCode.DiscardedTransferTarget_Kd)],
            TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => x.Code));
    }

    [Fact]
    public void ANonCompletingLeftOperandSkipsTheOperation()
        => ScalarEmissionTest.EmitFixture("NeverOperand" + Configuration + "Left", Stop + "Console.writeLine(\"begin\")\nlet n: i32 = stop() + 1\nConsole.writeLine(\"after\")", "begin\n", 1, "Hello.kimi:1:25: abort KIMI_E_ABORT: stop\n");

    [Theory]
    [InlineData("BitwiseRight", "1 & stop()")]
    [InlineData("RemainderRight", "1 % stop()")]
    public void ANonCompletingRightOperandSkipsTheOperation(string name, string expression)
        => ScalarEmissionTest.EmitFixture(
            "NeverOperand" + Configuration + name,
            Stop + "Console.writeLine(\"begin\")\nlet n = " + expression + "\nConsole.writeLine(\"after\")",
            "begin\n",
            1,
            "Hello.kimi:1:25: abort KIMI_E_ABORT: stop\n");

    [Fact]
    public void DivergentOperatorSkipsCalleeAndLaterOutput()
        => ScalarEmissionTest.EmitFixture(
            "NeverOperand" + Configuration + "Divergence",
            "Console.writeLine(\"begin\")\nvar n: i32 = 1 << (loop => continue)\nConsole.writeLine(\"after\")",
            "begin\n",
            observationMilliseconds: 200);

    [Fact]
    public void NoncompletingFirstArgumentSkipsLaterAcquisitionsAndCallee()
        => ScalarEmissionTest.EmitFixture(
            "NeverContinuation" + Configuration + "FirstArgument",
            "func spin() -> Never => loop => ()\nfunc f(a: i32, b: i32) => Console.writeLine(\"bad\")\nConsole.writeLine(\"begin\")\nf(spin(), 2)\nConsole.writeLine(\"bad\")",
            "begin\n",
            observationMilliseconds: 200);

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    // MIR builds the program with no record and no validator finding.
    private static void BuildsWithoutRecords(Compilation c)
    {
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
    }
}
