// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class UserArithmeticOperatorTest
{
    [Theory]
    [InlineData("*", 2)]
    [InlineData("+", 1)]
    public void AnIndependentPointerProhibitionKeepsTheUnresolvedCounterpart(string op, int count)
    {
        var source = $"func f(p: raw/i32) => p {op} missing\npublic func main() => ()";
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.False(compilation.Bind().IsComplete);
        Assert.Equal(count, compilation.Binding.Issues.Count);
        Assert.Single(compilation.Binding.Issues, x => x.Code == DiagnosticCode.UnresolvedBinding_Kd);
        if (count == 2)
        {
            var prohibition = Assert.Single(compilation.Binding.Issues, x => x.Code.ToString() == "OperatorNotDefined_Kd");
            Assert.Equal($"p {op} missing", prohibition.Node.ToString());
        }
    }

    // PLAN G506: a probed operand that bound to nothing and waits for no position or call makes its operator rest at once, so a prefix
    // chain over a failed operand binds each operand once and records only the failure. Fail-before: unary minus bound such an operand
    // again under its expected Type, 2^n binds (dev took about 20 s at 26 operators); `+` and `not` take no probe.
    [Theory]
    [InlineData("- ")]
    [InlineData("+ ")]
    [InlineData("not ")]
    public void APrefixChainOverAFailedOperandBindsEachOperandOnce(string op)
    {
        var source = $"func f(c: i32) -> i32\n    return {string.Concat(Enumerable.Repeat(op, 40))}missing\npublic func main() => ()";
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.False(compilation.Bind().IsComplete);
        Assert.Equal(DiagnosticCode.UnresolvedBinding_Kd, Assert.Single(compilation.Binding.Issues).Code);
    }

    // SPEC 13.3.4 Literals: a Never operand proves no direction and no counterpart; it fits the other operand's Type, so the pair is (V, V) and only its evidence, by either
    // direction, gives the operation. Fail-before: evidence for (V, T) and (T, V) was taken for it (`r7-start/rv-b1a/f-never-i`), and `$abort("no") + v` was refused with its own.
    [Theory]
    [InlineData("$abort(\"no\") + v", "")]
    [InlineData("v + $abort(\"no\")", "")]
    [InlineData("$abort(\"no\") + v", "", "V is LeftAddable<V>")]
    [InlineData("$abort(\"no\") + v", "", "V is Addable<T>\n    V is Addable<V>")]
    [InlineData("v + $abort(\"no\")", "", "V is Addable<V>\n    V is Addable<T>")]
    [InlineData("$abort(\"no\") + v", "UnprovenConstraint_Kd", "V is LeftAddable<T>")]
    [InlineData("$abort(\"no\") + v", "UnprovenConstraint_Kd", "V is Addable<T>")]
    [InlineData("v + $abort(\"no\")", "UnprovenConstraint_Kd", "V is LeftAddable<T>")]
    [InlineData("v + $abort(\"no\")", "UnprovenConstraint_Kd", "V is Addable<T>")]
    public void ANeverOperandFitsTheOtherOperandsType(string operation, string record, string premises = "V is Addable<V>")
        => OriginRelationDiagnosticTest.AssertRecords($"{premises}: {operation}", $"func f<T, V>(t: ref/T, v: ref/V) -> ()\n    {premises}\n    let x = {operation}\n", record.Length == 0 ? string.Empty : $"{record} {operation}", null);

    // The same where the operand's Type is the provider, in an operator and in a compound assignment: `Addable<f64>` alone gives nothing beside a Never operand.
    [Theory]
    [InlineData("Vec", "let x = $abort(\"no\") + a", "")]
    [InlineData("Vec", "let x = a + $abort(\"no\")", "")]
    [InlineData("Vec", "b += $abort(\"no\")", "")]
    [InlineData("f64", "let x = $abort(\"no\") + a", "ArithmeticSelection_Kd $abort(\"no\") + a")]
    [InlineData("f64", "let x = a + $abort(\"no\")", "ArithmeticSelection_Kd a + $abort(\"no\")")]
    [InlineData("f64", "b += $abort(\"no\")", "ArithmeticSelection_Kd b += $abort(\"no\")")]
    public void ANeverOperandSelectsNoProviderOfAnotherCounterpart(string right, string statement, string records)
        => OriginRelationDiagnosticTest.AssertRecords($"{right}: {statement}", $"struct Vec\n    Self is Addable<{right}>\n    associate Output is Vec\n    public let x: f64\n    public init(x: f64) => self.x = x\n    public func added(self: ref/Self, right: ref/{right}) -> Vec => Vec.init(self.x)\nfunc f(a: ref/Vec) -> ()\n    var b = Vec.init(1.0)\n    {statement}\n", records, null);

    // SPEC 12.3.1 (PLAN G2977; the revised words replace PLAN G506's reading): a unary operand without a Type of its own takes a built-in
    // numeric expected Type; no other expected Type reaches it, and the record is the operand's.
    [Theory]
    [InlineData("func make<T>() -> T => $abort(\"x\")\nfunc f() -> i64\n    return -make()", null)]
    [InlineData("func make<T>() -> T => $abort(\"x\")\nfunc f() -> string\n    return -make()", "make()")]
    [InlineData("func make<T>() -> T => $abort(\"x\")\nfunc f() -> i64\n    return +make()", null)]
    [InlineData("enum E\n    A\nfunc f() -> E\n    return -.A", ".A")]
    [InlineData("func f() -> Wrapping<u8>\n    return -(1)", null)]
    public void AUnaryOperandTakesABuiltInNumericExpectedType(string declarations, string? failed)
    {
        var compilation = CompilationTestHelper.ParseSuccess(declarations + "\npublic func main() => ()");
        Assert.Equal(failed is null, compilation.Bind().IsComplete);
        if (failed is not null)
        {
            Assert.Equal(failed, Assert.Single(compilation.Binding.Issues).Node.ToString());
        }
    }

    [Theory]
    [InlineData("bool")]
    [InlineData("()")]
    [InlineData("char")]
    [InlineData("raw/i32")]
    public void ARightOperandCannotDisproveAnUnknownLeftProvider(string type)
    {
        var source = $"func f(value: {type}) => missing + value\npublic func main() => ()";
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.False(compilation.Bind().IsComplete);
        Assert.Equal(DiagnosticCode.UnresolvedBinding_Kd, Assert.Single(compilation.Binding.Issues).Code);
    }

    [Theory]
    [InlineData("bool", "true")]
    [InlineData("()", "()")]
    [InlineData("char", "'a'")]
    public void AnOrdinaryProviderCanTakeANonNumericCounterpart(string type, string value)
    {
        var source = $$"""
            struct Value
                Self is Addable<{{type}}>
                associate Output is i32
                public func added(self: ref/Self, right: ref/{{type}}) -> i32 => 1
            let result = Value.init() + {{value}}
            """;
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.True(compilation.Bind().IsComplete, MinimalEmissionTest.Describe(compilation));
        Assert.Empty(compilation.Binding.Issues);
    }

    [Theory]
    [InlineData("Addable", "added", "+")]
    [InlineData("RemainderProvider", "remainder", "%")]
    public void SelectedProvidersKeepTheirOwnGenericRequirement(string contract, string method, string op)
    {
        var source = $$"""
            struct Value
                Self is {{contract}}<i32>
                associate Output is i32
                public func {{method}}(self: ref/Self, right: ref/i32) -> i32 => 1
            func apply<T>(left: ref/T, right: ref/i32) -> T.({{contract}}<i32>).Output
                T is {{contract}}<i32>
                return left {{op}} right
            let result = Value.init() {{op}} 2
            """;
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.True(compilation.Bind().IsComplete, MinimalEmissionTest.Describe(compilation));
        Assert.Empty(compilation.Binding.Issues);
    }

    private const string Declarations = """
        struct Value
            Self is Addable<i32>
            Self is Subtractable<Value>
            Self is LeftMultipliable<f32>
            Self is Negatable
            associate Addable<i32>.Output is i32
            associate Subtractable<Value>.Output is i32
            associate LeftMultipliable<f32>.Output is f32
            associate Negatable.Output is i32
            public let value: i32 = 40
            public func added(self: ref/Self, right: ref/i32) -> i32 => self.value + right
            public func subtracted(self: ref/Self, right: ref/Value) -> i32 => self.value - right.value
            public func multipliedFrom(left: ref/f32, self: ref/Self) -> f32 => left * self.value@f32
            public func negated(self: ref/Self) -> i32 => -self.value
            drop => ()
        """;

    // SPEC 13.3.3's Vec2, whose Left provider's Output differs from both operands.
    private const string Vector = "\nstruct Vec2\n    Self is LeftMultipliable<f64>\n    associate LeftMultipliable<f64>.Output is Vec2\n    public let x: f64\n    public let y: f64\n" +
        "    public init(x: f64, y: f64)\n        self.x = x\n        self.y = y\n    public func multipliedFrom(left: ref/f64, self: ref/Self) -> Vec2\n        return Vec2.init(left * self.x, left * self.y)\n";

    [Fact]
    public void SharedNonCopyProvidersKeepDistinctInputsAndOutputs()
        => ScalarEmissionTest.EmitFixture("UserArithmeticShared", Declarations + "\nlet value = Value.init()\nrequire value + 2 == 42 and value - value == 0 and -value == -40 else => $abort(\"ordinary\")\nrequire 2.0 * value == 80.0 and (1.0 + 1.0) * value == 80.0 else => $abort(\"left\")\nrequire value.value == 40 else => $abort(\"not consumed\")", string.Empty);

    // SPEC 13.3.4, 14.9.2: a result source routed to a user provider has its conformance's Output, not an operand's Type, so a join
    // (also an anonymous function's single-item body) takes no evidence from its operands; a built-in route's operands (literal-only or
    // ending in a numeric Type) still supply it.
    [Theory]
    [InlineData("let g = func [] (x: Value, y: Value)\n    return x - y\nlet result = g(Value.init(), Value.init())", "i32")]
    [InlineData("func pick(c: bool, x: Value) -> i32\n    let result = if c => x - x else => -x\n    return result", "i32")]
    [InlineData("let k = func [] (s: f64, v: Vec2)\n    return s * v\nlet result = k(2.0, Vec2.init(1.0, 2.0))", "Vec2")]
    [InlineData("let f = func [] (x: Value) => x + 2\nlet result = f(Value.init())", "i32")]
    [InlineData("let g = func [] (x: Value, y: Value) => x - y\nlet result = g(Value.init(), Value.init())", "i32")]
    [InlineData("let h = func [] (x: Value) => -x\nlet result = h(Value.init())", "i32")]
    [InlineData("let k = func [] (s: f64, v: Vec2) => s * v\nlet result = k(2.0, Vec2.init(1.0, 2.0))", "Vec2")]
    [InlineData("func pick(c: bool, a: i64) -> i64\n    let result = if c => a + 1 else => 2\n    return result", "i64")]
    [InlineData("func pick(c: bool, a: i64) -> i64\n    let result = if c => -a else => 5000000000\n    return result", "i64")]
    [InlineData("func pick(c: bool, r: ref/i64) -> i64\n    let result = if c => r * 2 else => 5000000000\n    return result", "i64")]
    [InlineData("func pick(c: bool, a: i64) -> i64\n    let result = if c => 1 + 2 else => a\n    return result", "i64")]
    public void AJoinTakesAnOperatorResultFromItsRoute(string source, string type)
    {
        var c = MinimalEmissionTest.Analyze(Declarations + Vector + source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var result = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(x => x.NameKoto.IdentifierName == "result");
        Assert.Equal(type, result.SymbolOf()!.Type!.Name);
    }

    [Fact]
    public void JoinedUserRoutesExecuteTheirOutputs()
    {
        const string Program = "let g = func [] (x: Value, y: Value)\n    return x - y\nfunc pick(c: bool, x: Value) -> i32\n    let result = if c => x - x else => -x\n    return result\n" +
            "let k = func [] (s: f64, v: Vec2)\n    return s * v\nrequire g(Value.init(), Value.init()) == 0 and pick(false, Value.init()) == -40 and pick(true, Value.init()) == 0 else => $abort(\"user\")\n" +
            "require k(2.0, Vec2.init(1.0, 2.0)).y == 4.0 else => $abort(\"left\")\n" +
            "let f = func [] (x: Value) => x + 2\nlet d = func [] (x: Value, y: Value) => x - y\nlet h = func [] (x: Value) => -x\nlet m = func [] (s: f64, v: Vec2) => s * v\n" +
            "require f(Value.init()) == 42 and d(Value.init(), Value.init()) == 0 and h(Value.init()) == -40 and m(2.0, Vec2.init(1.0, 2.0)).y == 4.0 else => $abort(\"expression\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticJoin", Declarations + Vector + Program, string.Empty);
    }

    [Fact]
    public void AnEnumCanProvideAnArithmeticRequirement()
        => ScalarEmissionTest.EmitFixture("UserArithmeticEnum", "enum Marker\n    Self is Negatable\n    associate Output is i32\n    On\n    public func negated(self: ref/Self) -> i32 => -42\nlet value = Marker.On\nrequire -value == -42 else => $abort(\"enum provider\")", string.Empty);

    [Fact]
    public void InheritedArithmeticUsesTheOriginalWitness()
    {
        const string Types = "open struct Base\n    Self is Addable<i32> and LeftSubtractable<i32> and Negatable\n    associate Addable<i32>.Output is i32\n    associate LeftSubtractable<i32>.Output is i32\n    associate Negatable.Output is i32\n    public let value: i32 = 40\n    public init() => ()\n    public func added(self: ref/Self, right: ref/i32) -> i32 => self.value + right\n    public func subtractedFrom(left: ref/i32, self: ref/Self) -> i32 => left - self.value\n    public func negated(self: ref/Self) -> i32 => -self.value\nstruct Derived: Base\n    public init() : base() => ()\nlet value = Derived.init()\n";
        ScalarEmissionTest.EmitFixture("UserArithmeticInherited", Types + "require value.added(2) == 42 and value + 2 == 42 and 82 - value == 42 and -value == -40 else => $abort(\"inherited provider\")", string.Empty);
    }

    [Fact]
    public void PublishedContractsFixGenericOperatorsBeforeInstantiation()
    {
        const string Generic = "\nfunc sum<L, R>(left: ref/L, right: ref/R) -> L.(Addable<R>).Output\n    L is Addable<R>\n    return left + right\nlet value = Value.init()\nrequire sum(value, 2) == 42 and sum(40, 2) == 42 else => $abort(\"generic\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticGeneric", Declarations + Generic, string.Empty);
    }

    [Fact]
    public void KnownReferenceLayersUseTheSameSharedAcquisition()
    {
        const string Program = "\nfunc inspect(value: ref/ref{origin b}/Value) -> i32 => value + 2\nlet value = Value.init()\nlet inner = value@ref\nlet outer = inner@ref\nrequire inspect(outer) == 42 else => $abort(\"layers\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticLayers", Declarations + Program, string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumericLeftContractBorrowsBeforeEvaluatingTheRight(bool copied)
    {
        var program = "struct Value\n    Self is LeftAddable<i32>\n    associate Output is i32\n    public func addedFrom(left: ref/i32, self: ref/Self) -> i32 => left + 1\nfunc bump(value: uniq/i32) -> Value\n    value@follow += 1\n    return Value.init()\nvar number = 40\nlet result = number" + (copied ? "@copy" : string.Empty) + " + bump(number@uniq)\nrequire result == 41 and number == 41 else => $abort(\"order\")";
        var c = MinimalEmissionTest.Analyze(program);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(copied, c.Analysis.IsVerified);
        if (copied)
        {
            ScalarEmissionTest.EmitFixture("UserArithmeticCopiedLeft", program, string.Empty);
        }
    }

    [Theory]
    [InlineData("2")]
    [InlineData("scale")]
    public void LeftProviderDoesNotInventNumericConversions(string expression)
    {
        var c = MinimalEmissionTest.Analyze(Declarations + "\nlet value = Value.init()\nlet scale = 2.0\nlet result = " + expression + " * value");
        Assert.False(c.Binding.Result.IsComplete);
    }

    [Fact]
    public void PrimitiveIntegerCounterpartCanGuideASharedLiteral()
    {
        const string Program = "func increment<L, R>(left: ref/L) -> L.(Addable<R>).Output\n    L is Addable<R>\n    R is PrimitiveInteger\n    return left + 1\nrequire increment<i32, i32>(41) == 42 else => $abort(\"generic literal\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticGenericLiteral", Program, string.Empty);
    }

    // SPEC 13.3.4: the record relates both premises; its pair is read from their Contract instances (R7-E3 E3c-1): the right from the
    // ordinary premise's argument, the left from the reverse premise's, spelled as that premise writes it (`M`, one Type with `L`).
    [Theory]
    [InlineData("<L, R>", "R is LeftAddable<L>", "L")]
    [InlineData("<L, R, M>", "R is LeftAddable<M>\n    M is L", "M")]
    public void OppositeProviderPremisesConflictWithoutAnOperatorUse(string parameters, string reverse, string left)
    {
        var program = "func conflict" + parameters + "(left: ref/L, right: ref/R)\n    L is Addable<R>\n    " + reverse + "\n    ()\n()";
        var result = DiagnosticCorpus.Check(program);
        var error = Assert.Single(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.ArithmeticDirection_Kd));
        Assert.Contains("opposite providers", error.Message, StringComparison.Ordinal);
        Assert.Equal(new[] { "+", left, "R", "Addable", "LeftAddable" }, error.Reason!.Select(static x => x.Value));
        Assert.Equal(new[] { "ordinary", "reverse" }, error.Related!.Select(static x => x.Role));
    }

    // SPEC 8.7.4, 8.3.2, 13.3.4 (O-639 (e) S1): PrimitiveInteger refines `Addable<Self>`, so `T is PrimitiveInteger` supplies the ordinary
    // premise `T is Addable<T>`, and a stated `T is LeftAddable<T>` selects the opposite provider for the pair (T, T) without an operator
    // use (s1-dir; it was clean).
    [Fact]
    public void ASuppliedOrdinaryPremiseConflictsWithAnOppositeProvider()
        => Assert.Equal(
            "ArithmeticDirection_Kd 1:6 f<T>(x: T)\n    T is PrimitiveInteger\n    T is LeftAddable<T>\n    (), Addable, LeftAddable",
            string.Join(" | ", DiagnosticCorpus.LocatedRecords("func f<T>(x: T)\n    T is PrimitiveInteger\n    T is LeftAddable<T>\n    ()\n" + MainLine)));

    // x41n's contracts (design-x41n §2, §6; each valid alone). X41: `L is Z` supplies `L.(Z).E is W` (depth 1), W's Addable premise on
    // D (depth 2) and, through `associate C is K1`, K1's Left premise on C.A (depth 3). X41m (design-x41n §6.3, no user generic Contract):
    // the Left premise on the identity's other side, at depth 3. X41i: an identity supplied only at depth 2 (Zi's clause). Y1: the
    // review's two-scope twins; Y3: its y3n family.
    private const string X41 = "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\ncontract Z\n    associate E is W\n";
    private const string X41m = "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract Wm\n    associate C is K1\n    associate H\n    Self.(Wm).C is Addable<Self.(Wm).H>\ncontract Zm\n    associate E is Wm\n";
    private const string X41i = "contract Z0\n    associate A\n    associate B\n    associate C\ncontract Zi: Z0\n    Self.(Z0).B is Self.(Z0).C\ncontract G0\n    associate G is Z0\ncontract Gi: G0\n    Self.(G0).G is Zi\n";
    private const string Y1 = "contract Z0\n    associate A\n    associate B\ncontract Zq: Z0\n    Self.(Z0).A is LeftAddable<Self.(Z0).B>\ncontract G0\n    associate G is Z0\ncontract Gq: G0\n    Self.(G0).G is Zq\n";
    private const string Y3 = "contract Z0\n    associate A\n    associate B\ncontract Za: Z0\n    Self.(Z0).B is Addable<Self.(Z0).A>\ncontract Zb: Z0\n    Self.(Z0).A is LeftAddable<Self.(Z0).B>\ncontract G0\n    associate G is Z0\ncontract Ga: G0\n    Self.(G0).G is Za\ncontract Gb: G0\n    Self.(G0).G is Zb\n";
    private const string MainLine = "public func main() => ()\n";

    // Site 12's rows (R7-C2 c3): a Contract refining Addable and a Contract whose associated Type is bound by it.
    private const string MyNum = "contract MyNum: Addable<Self>\n";
    private const string HasNum = "contract HasNum\n    associate N is MyNum\n";

    // G1554's rows: V2 conforms to MyNum, so to Addable<V2> (SPEC 8.4.3), and Box<T> to Pairs<T>.
    private const string V2Members = "    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/V2) -> V2\n        return V2.init(self.x + right.x)\n";
    private const string V2 = MyNum + "struct V2\n    Self is MyNum\n    associate Addable<V2>.Output is V2\n" + V2Members;
    private const string UseV2 = "func use(a: ref/V2, b: ref/V2) -> V2\n    return a + b\n";
    private const string PairsBox = "contract Pairs<R>\n    associate Out\n    func pair(self: ref/Self, r: ref/R) -> Self.Out\nstruct Box<T>\n    Self is Pairs<T>\n    associate Pairs<T>.Out is i32\n    public func pair(self: ref/Self, r: ref/T) -> i32 => 0\n";

    // `T is P` supplies `T.X.Child.Child.L is LeftAddable<T.X.Child.Child.N>` at Tree's third unrolling (SPEC 8.3.2); Deep's operands are
    // those two projections.
    private const string Tree3 = "contract Tree[4]\n    associate Child is Tree\n    associate N\n    associate L is LeftAddable<Self.(Tree).N>\ncontract Via<A>\n    A is Tree\n    A.(Tree).Child is Tree\ncontract P\n    associate X is Tree\ncontract Q: P, Via<Self.(P).X>\n";
    private const string Deep = "u: ref/T.(P).X.(Tree).Child.(Tree).Child.(Tree).N, v: ref/T.(P).X.(Tree).Child.(Tree).Child.(Tree).L";
    private const string LeftValue = "struct Value\n    Self is LeftAddable<i32>\n    associate Output is i32\n    public func addedFrom(left: ref/i32, self: ref/Self) -> i32 => left + 1\n";

    // PLAN G882 (SPEC 13.3.4 under 8.2.3 and 8.3.2): the coverage table's programs (labels from SPEC first; design-g882 §3) and the
    // independent review's twins (t*). One operand pair is one up to the view's identity, on either side and in either direction, and
    // its opposite premise may be written or supplied by a Contract premise at any depth; the contradiction is recorded once, at the
    // declaration where its premises first meet (`at`: f, Box, or the member g whose identity joins Box's premises). The valid controls
    // are accepted. e0n and e2n keep their independent 8.2.3 conflict beside the contradiction, and x22n, x22s and x22r their 8.3.2
    // contradictory evidence (`T is Copy`, `T is not Copy`), each at the declaration (SPEC 23.1.2); x40n's two premises are both supplied
    // by `L is W`, one level deep, its identity written; k2n's contradiction is in Contract K's own environment, whose
    // parent ObjectPayload is judged of K itself: no record at K beside the contradiction (a self-read is no failed input); k2r adds a requirement r
    // stating its own premise: the pair is K's alone, once (K's module supplies K's Self rows to any view but states no premise, so no
    // scope judged it there; F's C2 ruling 326). a6n, a6k, a6v and t5f
    // have 8.3.2's closed-world record, dev's own (an identity premise makes `Option<i32> is LeftAddable<L>`, `Option<i32> is
    // Addable<R>` in a6k, `Option<u8> is LeftAddable<L>` in a6v, `Option<Option<R>> is LeftAddable<L>` in t5f, directly available
    // evidence that the closed world refutes: contradictory evidence at f, SPEC 8.3.1, 8.3.2, 8.2.3): a6n and a6k beside their
    // contradiction (SPEC 23.1.2), a6v and t5f (invalid by 8.3.2 alone; t5f by F's C2 ruling 321, DECISIONS Q13) with no direction record.
    // R7-C3's per-premise failure (F's C2 rulings 324-326): a contradiction fails only the pair's own written premises (R7-M63's gate 2
    // over rows), its owner keeps its context as a premise error's, and a member skips a pair its parent's view holds; so every other
    // premise stays evidence and each projection is proven: the declaration's record is the contradiction alone (x41n's family, the
    // written pairs a3n to t7n, Q13), beside x41e's and x41f's independent records. x41n (design-x41n §2, §6; labels from SPEC: x41v, x41u, x41x, x41mv, x41iv, x41sv, y1v, y3v valid, the others invalid): a pair's
    // premises are the rows of the parameters and projections occurring in the chain's premises, so a pair two or three levels below a
    // written Contract premise (x41n, x41o, x41t), on either side of the identity (x41m, x41md; d2n, whose identity names the projection),
    // joined by decomposition (y4n), by congruence (x41p) or by a premise of the member (x41s, y1n, y1m,
    // y1d) is found where the premises first meet (x41s2 at Box, g stating nothing); x41e and x41f keep their independent 8.2.3 conflict
    // and 8.3.2 contradictory evidence. An identity supplied only at depth is a ground however deep (8.2.3): x41i's `M is Gi` makes
    // C B through Zi's clause, so its two premises are one pair, rejected at f as x41d writes it directly (G1406-49 (2)); x41w, the same
    // depth with a pair of two operations, is valid. Pinned accepted, Closure(view)'s limit (PLAN dm1's class 1 row): y3n and y3s, both
    // premises below the premises' Types.
    // R7-E5 c2-ard: one judgment per scope and pass meets every pair: two pairs at one owner are two records (d5p; d5d, whose pairs share the
    // left operand; d5o, whose pairs swap the operands), one beside the owner's other failure (e1), one pair through two spellings is one
    // (written spellings, d5s; spellings that only a supply forms, x41p by projection subjects and x41c by Contract arguments under
    // `V is i32`), and a pair the scope writes and its Contract premise supplies is not met again by a later walk (k2w).
    [Theory]
    [InlineData("a0n", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<L>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a0r", "func f<L, R>(left: ref/L, right: ref/R)\n    R is LeftAddable<L>\n    L is Addable<R>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a0v", "func f<L, R, M>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<M>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("a1n", "func f<L, R, S>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    R is S\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a1o", "func f<L, R, S>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    S is R\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a1r", "func f<L, R, S>(left: ref/L, right: ref/R)\n    S is LeftAddable<L>\n    L is Addable<R>\n    R is S\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a1v", "func f<L, R, S>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("a1w", "func f<L, R, S, M>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<M>\n    R is S\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("a2n", "func f<L, R, M>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<M>\n    M is L\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a9n", "func f<L, R, S, M>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<M>\n    R is S\n    M is L\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a4n", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    L is LeftAddable<R>\n    L is R\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a4v", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    L is LeftAddable<R>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("a5n", "func f<L, R, S, W>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    W is Option<R>\n    W is Option<S>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a5v", "func f<L, R, S, W, V>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    W is Option<R>\n    V is Option<S>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("a7n", "contract Q\n    associate A\n    associate B\n    Self.(Q).A is Self.(Q).B\nfunc f<L, T>(left: ref/L)\n    T is Q\n    L is Addable<T.(Q).A>\n    T.(Q).B is LeftAddable<L>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a7v", "contract Q\n    associate A\n    associate B\nfunc f<L, T>(left: ref/L)\n    T is Q\n    L is Addable<T.(Q).A>\n    T.(Q).B is LeftAddable<L>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("a3n", "contract P\n    associate A\n    Self.(P).A is LeftAddable<Self>\nfunc f<L>(left: ref/L)\n    L is P\n    L is Addable<L.(P).A>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a3v", "contract P\n    associate A\n    Self.(P).A is LeftAddable<i32>\nfunc f<L>(left: ref/L)\n    L is P\n    L is Addable<L.(P).A>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("a3i", "contract P\n    associate A\n    Self.(P).A is LeftAddable<Self>\nfunc f<L, R>(left: ref/L, right: ref/R)\n    L is P\n    L is Addable<R>\n    R is L.(P).A\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a3iv", "contract P\n    associate A\n    Self.(P).A is LeftAddable<i32>\nfunc f<L, R>(left: ref/L, right: ref/R)\n    L is P\n    L is Addable<R>\n    R is L.(P).A\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("d2r", "contract P\n    associate A\n    Self.(P).A is LeftAddable<Self>\ncontract P2\n    associate B is P\nfunc f<L>(left: ref/L)\n    L is P2\n    L.(P2).B is Addable<L.(P2).B.(P).A>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("d2n", "contract P\n    associate A\n    Self.(P).A is LeftAddable<Self>\ncontract P2\n    associate B is P\nfunc f<L, R>(left: ref/L, right: ref/R)\n    L is P2\n    L.(P2).B is Addable<R>\n    R is L.(P2).B.(P).A\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("a6n", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<Option<i32>>\n    R is LeftAddable<L>\n    R is Option<i32>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("a6k", "func f<L, R, K>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<K>\n    L is Option<i32>\n    K is Option<i32>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("a6v", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<Option<i32>>\n    R is LeftAddable<L>\n    R is Option<u8>\n    ()\npublic func main() => ()\n", "1*InvalidConstraint_Kd", null)]
    [InlineData("n1n", "struct Box<L, R, S>\n    L is Addable<R>\n    S is LeftAddable<L>\n    public func g(self)\n        R is S\n        ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("n1v", "struct Box<L, R, S>\n    L is Addable<R>\n    S is LeftAddable<L>\n    public func g(self)\n        ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("n2n", "struct Box<L, R, S>\n    L is Addable<R>\n    public func g(self)\n        S is LeftAddable<L>\n        R is S\n        ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("n2v", "struct Box<L, R, S>\n    L is Addable<R>\n    public func g(self)\n        S is LeftAddable<L>\n        ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("o2v", "func f<L, R, S>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    R is S or i32\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("e1n", "func f<L, R, S>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    R is S\n    S is Option<R>\n    ()\npublic func main() => ()\n", "1*InvalidConstraint_Kd", null)]
    [InlineData("e0n", "func f<L, R, T, U>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<L>\n    T is Option<U>\n    T is Array<U>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("e2n", "func f<L, R, S, T, U>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    R is S\n    T is Option<U>\n    T is Array<U>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("x22n", "func f<L, R, S, T>(left: ref/L, right: ref/R)\n    T is Copy\n    T is not Copy\n    L is Addable<R>\n    S is LeftAddable<L>\n    R is S\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("x22s", "struct Box<L, R, S, T>\n    T is Copy\n    T is not Copy\n    L is Addable<R>\n    S is LeftAddable<L>\n    R is S\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "struct Box")]
    [InlineData("x22r", "func f<L, R, T>(left: ref/L, right: ref/R)\n    T is Copy\n    T is not Copy\n    L is Addable<R>\n    R is LeftAddable<L>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("x40n", "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\nfunc f<L>(left: ref/L)\n    L is W\n    L.(W).D is L.(W).C\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("k2w", "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\nfunc f<L>(left: ref/L)\n    L is W\n    L.(W).D is L.(W).C\n    L.(W).D is Addable<L.(W).C.(K1).A>\n    L.(W).C.(K1).A is LeftAddable<L.(W).C>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("d5s", "func f<L, R, S>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<L>\n    L is Addable<S>\n    S is LeftAddable<L>\n    R is S\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("d5p", "func f<L, R>(left: L, right: R) -> i32\n    L is Addable<R>\n    R is LeftAddable<L>\n    L is Subtractable<R>\n    R is LeftSubtractable<L>\n    return 0\npublic func main() => ()\n", "2*ArithmeticDirection_Kd", "f<")]
    [InlineData("d5d", "func f<L, R, S>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<L>\n    L is Addable<S>\n    S is LeftAddable<L>\n    ()\npublic func main() => ()\n", "2*ArithmeticDirection_Kd", "f<")]
    [InlineData("d5o", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<L>\n    R is Addable<L>\n    L is LeftAddable<R>\n    ()\npublic func main() => ()\n", "2*ArithmeticDirection_Kd", "f<")]
    [InlineData("e1", "struct Box<L, R>\n    public virtual func f(self: objref/Self, left: ref/L, right: ref/R)\n        L is Addable<R>\n        R is LeftAddable<L>\n        ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd 1*InvalidVirtualDeclaration_Kd", "f(self")]
    [InlineData("k2n", "contract K: ObjectPayload\n    associate A\n    associate B\n    Self.(K).A is Addable<Self.(K).B>\n    Self.(K).B is LeftAddable<Self.(K).A>\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "contract K")]
    [InlineData("k2r", "contract K: ObjectPayload\n    associate A\n    associate B\n    Self.(K).A is Addable<Self.(K).B>\n    Self.(K).B is LeftAddable<Self.(K).A>\n    func r<M>(self: ref/Self, m: ref/M)\n        M is Copy\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "contract K")]
    [InlineData("k2v", "contract K: ObjectPayload\n    associate A\n    associate B\n    Self.(K).A is Addable<Self.(K).B>\npublic func main() => ()\n", "clean", null)]
    [InlineData("t1i", "contract P\n    associate A\n    Self.(P).A is Addable<Self>\nfunc f<L, M>(left: ref/L)\n    L is P\n    L is LeftAddable<M>\n    M is L.(P).A\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("t1v", "contract P\n    associate A\n    Self.(P).A is Addable<i32>\nfunc f<L>(left: ref/L)\n    L is P\n    L is LeftAddable<L.(P).A>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("t2n", "contract Q\n    associate A\nfunc f<L, R, T>(left: ref/L)\n    T is Q\n    L is Addable<T.(Q).A>\n    R is LeftAddable<L>\n    R is T.(Q).A\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("t2d", "contract Q\n    associate A\nfunc f<L, R, T, W>(left: ref/L)\n    T is Q\n    L is Addable<T.(Q).A>\n    R is LeftAddable<L>\n    W is Option<T.(Q).A>\n    W is Option<R>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("t2v", "contract Q\n    associate A\nfunc f<L, R, T, W, V>(left: ref/L)\n    T is Q\n    L is Addable<T.(Q).A>\n    R is LeftAddable<L>\n    W is Option<T.(Q).A>\n    V is Option<R>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("t3m", "struct Box<L, R, S>\n    S is LeftAddable<L>\n    public func g(self)\n        L is Addable<R>\n        R is S\n        ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("t3x", "struct Box<L, R, S>\n    R is S\n    L is Addable<R>\n    public func g(self)\n        S is LeftAddable<L>\n        ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("t3c", "struct Box<L, R, S>\n    L is Addable<R>\n    S is LeftAddable<L>\n    R is S\n    public func g(self)\n        R is S\n        ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "struct Box")]
    [InlineData("t7n", "contract P\n    associate A\n    Self.(P).A is Addable<Self>\ncontract P2\n    associate B is P\nfunc f<L>(left: ref/L)\n    L is P2\n    L.(P2).B is LeftAddable<L.(P2).B.(P).A>\n    ()\npublic func main() => ()\n", "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("t5a", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftSubtractable<L>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("t5b", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<Option<L>>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("t5c", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    ()\nfunc g<L, R>(left: ref/L, right: ref/R)\n    R is LeftAddable<L>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("t5d", "contract K<X>\nfunc f<L, R, S, T>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    T is K<R>\n    T is K<S>\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("t5e", "struct Box<L, R>\n    L is Addable<R>\nstruct Box2<L, R>\n    R is LeftAddable<L>\npublic func main() => ()\n", "clean", null)]
    [InlineData("t5f", "func f<L, R, S, W>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    S is LeftAddable<L>\n    W is Option<R>\n    S is Option<W>\n    ()\npublic func main() => ()\n", "1*InvalidConstraint_Kd", null)]
    [InlineData("t5g", "func f<L, R>(left: ref/L, right: ref/R)\n    L is Addable<R>\n    R is LeftAddable<L> or Copy\n    ()\npublic func main() => ()\n", "clean", null)]
    [InlineData("x41n", X41 + "func f<L>(left: ref/L)\n    L is Z\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41o", "contract Z\n    associate E is W\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\ncontract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\nfunc f<L>(left: ref/L)\n    L.(Z).E.(W).C is L.(Z).E.(W).D\n    L is Z\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41t", X41 + "contract Y\n    associate G is Z\nfunc f<L>(left: ref/L)\n    L is Y\n    L.(Y).G.(Z).E.(W).D is L.(Y).G.(Z).E.(W).C\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41m", X41m + "func f<L>(left: ref/L)\n    L is Zm\n    L.(Zm).E.(Wm).H is L.(Zm).E.(Wm).C.(K1).A\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41md", X41m + "func f<L>(left: ref/L)\n    L is Zm\n    L.(Zm).E.(Wm).C.(K1).A is L.(Zm).E.(Wm).H\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41mv", X41m + "func f<L>(left: ref/L)\n    L is Zm\n    L.(Zm).E.(Wm).H is L.(Zm).E.(Wm).C\n    ()\n" + MainLine, "clean", null)]
    [InlineData("x41c", "contract K1<X>\n    associate A\n    Self.(K1<X>).A is LeftAddable<Self>\ncontract W<X>\n    associate C is K1<X>\n    associate D\n    Self.(W<X>).D is Addable<Self.(W<X>).C.(K1<X>).A>\ncontract Z<X>\n    associate E is W<X>\nfunc f<L, M, V>(left: ref/L, right: ref/M)\n    L is Z<V>\n    M is Z<i32>\n    V is i32\n    L.(Z<V>).E is M.(Z<i32>).E\n    L.(Z<V>).E.(W<V>).D is M.(Z<i32>).E.(W<i32>).C\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41p", X41 + "func f<L, M>(left: ref/L, right: ref/M)\n    L is Z\n    M is Z\n    L.(Z).E is M.(Z).E\n    L.(Z).E.(W).D is M.(Z).E.(W).C\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41s", X41 + "struct Box<L>\n    L is Z\n    public func g(self)\n        L.(Z).E.(W).D is L.(Z).E.(W).C\n        ()\n" + MainLine, "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("x41s2", X41 + "struct Box<L>\n    L is Z\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    public func g(self)\n        ()\n" + MainLine, "1*ArithmeticDirection_Kd", "struct Box")]
    [InlineData("x41sv", X41 + "struct Box<L>\n    L is Z\n    public func g(self)\n        L.(Z).E.(W).D is Copy\n        ()\n" + MainLine, "clean", null)]
    [InlineData("x41v", X41 + "func f<L>(left: ref/L)\n    L is Z\n    ()\n" + MainLine, "clean", null)]
    [InlineData("x41u", "contract K1\n    associate A\n    Self.(K1).A is LeftMultipliable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\ncontract Z\n    associate E is W\nfunc f<L>(left: ref/L)\n    L is Z\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    ()\n" + MainLine, "clean", null)]
    [InlineData("x41x", "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C>\ncontract Z\n    associate E is W\nfunc f<L>(left: ref/L)\n    L is Z\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    ()\n" + MainLine, "clean", null)]
    [InlineData("x41e", X41 + "func f<L, T, U>(left: ref/L)\n    L is Z\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    T is Option<U>\n    T is Array<U>\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("x41f", X41 + "func f<L, T>(left: ref/L)\n    T is Copy\n    T is not Copy\n    L is Z\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd 1*InvalidConstraint_Kd", "f<")]
    [InlineData("x41i", X41i + "func f<M>(value: ref/M)\n    M is Gi\n    M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n    M.(G0).G.(Z0).A is LeftAddable<M.(G0).G.(Z0).C>\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41d", X41i + "func f<M>(value: ref/M)\n    M is Gi\n    M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n    M.(G0).G.(Z0).A is LeftAddable<M.(G0).G.(Z0).B>\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("x41w", X41i + "func f<M>(value: ref/M)\n    M is Gi\n    M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n    M.(G0).G.(Z0).A is LeftMultipliable<M.(G0).G.(Z0).C>\n    ()\n" + MainLine, "clean", null)]
    [InlineData("x41iv", X41i + "func f<M>(value: ref/M)\n    M is G0\n    M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n    M.(G0).G.(Z0).A is LeftAddable<M.(G0).G.(Z0).C>\n    ()\n" + MainLine, "clean", null)]
    [InlineData("y4n", X41 + "func f<L, T>(left: ref/L, value: T)\n    L is Z\n    T is Option<L.(Z).E.(W).D>\n    T is Option<L.(Z).E.(W).C>\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("y1n", Y1 + "struct Box<M>\n    M is G0\n    M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n    public func g(self)\n        M is Gq\n        ()\n" + MainLine, "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("y1m", Y1 + "struct Box<M>\n    M is Gq\n    public func g(self)\n        M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n        ()\n" + MainLine, "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("y1f", Y1 + "func f<M>(value: ref/M)\n    M is G0\n    M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n    M is Gq\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("y1v", "contract Z0\n    associate A\n    associate B\ncontract Zq: Z0\n    Self.(Z0).A is LeftMultipliable<Self.(Z0).B>\ncontract G0\n    associate G is Z0\ncontract Gq: G0\n    Self.(G0).G is Zq\nstruct Box<M>\n    M is G0\n    M.(G0).G.(Z0).B is Addable<M.(G0).G.(Z0).A>\n    public func g(self)\n        M is Gq\n        ()\n" + MainLine, "clean", null)]
    [InlineData("y1d", Y1 + "struct Box<M>\n    M is Z0\n    M.(Z0).B is Addable<M.(Z0).A>\n    public func g(self)\n        M is Zq\n        ()\n" + MainLine, "1*ArithmeticDirection_Kd", "g(self)")]
    [InlineData("y3n", Y3 + "func f<M>(value: ref/M)\n    M is Ga\n    M is Gb\n    ()\n" + MainLine, "clean", null)]
    [InlineData("y3s", Y3 + "struct Box<M>\n    M is Ga\n    public func g(self)\n        M is Gb\n        ()\n" + MainLine, "clean", null)]
    [InlineData("y3d", Y3 + "func f<M>(value: ref/M)\n    M is Za\n    M is Zb\n    ()\n" + MainLine, "1*ArithmeticDirection_Kd", "f<")]
    [InlineData("y3v", "contract Z0\n    associate A\n    associate B\ncontract Za: Z0\n    Self.(Z0).B is Addable<Self.(Z0).A>\ncontract Zb: Z0\n    Self.(Z0).A is LeftMultipliable<Self.(Z0).B>\ncontract G0\n    associate G is Z0\ncontract Ga: G0\n    Self.(G0).G is Za\ncontract Gb: G0\n    Self.(G0).G is Zb\nfunc f<M>(value: ref/M)\n    M is Ga\n    M is Gb\n    ()\n" + MainLine, "clean", null)]
    public void ADirectionContradictionIsOnePairUpToIdentity(string name, string program, string records, string? at)
    {
        _ = name;
        var result = DiagnosticCorpus.Check(program);
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(result));
        Assert.All(result.Diagnostics.Where(static x => x.Code == nameof(DiagnosticCode.ArithmeticDirection_Kd)), x => Assert.Equal(program.IndexOf(at!, StringComparison.Ordinal), x.Span!.Value.Start));
    }

    // SPEC 13.3.4 through a premise two Contracts below a written one: the pair is met; behind a supply past Binding.LinkRowLimit (8.3.3
    // Limits) the direction it lacks is no answer, so the declaration has the limit's record, never an acceptance (R7-C2c3).
    [Theory]
    [InlineData(false, "ArithmeticDirection_Kd: func f<T, U>(x: ref/T, y: ref/U) -> i32")]
    [InlineData(true, "AnalysisLimit_Kd: func f<T, U>(x: ref/T, y: ref/U) -> i32")]
    public void ADirectionBelowAContractIsMetOrTheLimits(bool cut, string records)
    {
        var program = TypeIdentityTest.Fan(0) + "contract Two<A, C>\n    A is Three<A, C>\ncontract Three<A, C>\n    A is Addable<C>\nfunc f<T, U>(x: ref/T, y: ref/U) -> i32\n    T is Two<T, U>\n    U is LeftAddable<T>\n" +
            (cut ? "    T is F0<T, i32>\n" : string.Empty) + "    return 0\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"direction, cut {cut}", program, records);
    }

    // PLAN G882's scaling row: the direction check asks the rows once per written arithmetic premise of a view (OppositeRow), so the
    // pairs Closure(view) indexes grow linearly in one declaration's premises and in the declarations. Valid (SPEC 13.3.4, 8.2.3): each
    // identity joins S{i} to R{i}, whose pairs (L{i}, R{i}) and (M{i}, R{i}) differ (a1w).
    [Theory]
    [InlineData("premises")]
    [InlineData("declarations")]
    public void DirectionChecksAreLinearInTheArithmeticPremises(string grown)
    {
        var (w8, w16, w32) = (Work(grown, 8), Work(grown, 16), Work(grown, 32));
        Assert.True(w8 > 0 && w16 <= 2 * w8 && w32 <= 2 * w16, $"{grown}: {w8} at 8, {w16} at 16, {w32} at 32");

        static int Work(string grown, int n)
        {
            var (declarations, premises) = grown == "declarations" ? (n, 4) : (1, n);
            var parameters = string.Join(", ", Enumerable.Range(0, premises).Select(static i => $"L{i}, R{i}, S{i}, M{i}"));
            var clauses = string.Concat(Enumerable.Range(0, premises).Select(static i => $"    L{i} is Addable<R{i}>\n    S{i} is LeftAddable<M{i}>\n    R{i} is S{i}\n"));
            return Closure(string.Concat(Enumerable.Range(0, declarations).Select(j => $"func f{j}<{parameters}>(left: ref/L0)\n{clauses}    ()\n"))) - Closure(string.Empty);
        }

        static int Closure(string source)
        {
            var c = MinimalEmissionTest.Analyze(source + "public func main() -> ()\n    return\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.ClosureIndexWork;
        }
    }

    // x41n's scaling row: a scope with premises of its own asks the rows of each seed of its chain once (each parameter or projection
    // occurring in the chain's premises, once per check) and a scope with none asks nothing, so the seeds grow linearly in the members
    // with premises (members x (own + enclosing seeds)), in the enclosing premises and in a written projection's depth, and premise-less
    // members add none. The work is Closure(view)'s pairs (ClosureIndexWork, G882's measure): a view whose class keys are final keeps its
    // entry, formed once, so it is linear too; a view with a derived identity fact (K's `Self.(K).A is Self.(K).B`, `-derived`) forms its
    // entry again for each request (ContractSolver's RowsRequest keeps only final keys), so a scope pays its chain seeds x its view's
    // pairs: with n enclosing premises about (3n seeds) x (2n facts) per scope, quadratic in n (`enclosing-derived`, the bound asserted:
    // at most 4x per doubling; RP8's unit-specific kernel for x41n). `depth`'s link walks (a request per prefix, each walking up to n
    // links) have no counter here. Measured pairs at 8, 16, 32 (the ceilings pass a linear result too, so these are the evidence):
    // members 52, 100, 196; members-derived 5,674, 11,146, 22,090 (linear, about 690 per member); enclosing 48, 88, 168;
    // enclosing-derived 7,906, 25,138, 88,786 (x3.2, x3.5: about 87 n^2); depth 18, 34, 66. Valid (SPEC 13.3.4, 8.3.2, 8.2.3): no
    // arithmetic premise.
    [Theory]
    [InlineData("members")]
    [InlineData("members-derived")]
    [InlineData("enclosing")]
    [InlineData("enclosing-derived")]
    [InlineData("depth")]
    public void DirectionCheckCostIsItsSeedsTimesTheirViewsEntries(string grown)
    {
        var (s8, w8) = Measure(Source(grown, 8, 0));
        var (s16, w16) = Measure(Source(grown, 16, 0));
        var (s32, w32) = Measure(Source(grown, 32, 0));
        var growth = grown == "enclosing-derived" ? 4 : 2;
        Assert.True(s8 > 0 && s16 <= 2 * s8 && s32 <= 2 * s16, $"{grown} seeds: {s8} at 8, {s16} at 16, {s32} at 32");
        Assert.True(w8 > 0 && w16 <= growth * w8 && w32 <= growth * w16, $"{grown} pairs indexed: {w8} at 8, {w16} at 16, {w32} at 32");
        Assert.Equal(s8, Measure(Source(grown, 8, 8)).Seeds);

        // `members`: n members with two premises each under four enclosing premises; `enclosing`: four members under n; both with
        // `premiseless` members stating nothing. `depth`: one written projection n links deep.
        static string Source(string grown, int n, int premiseless)
        {
            if (grown == "depth")
            {
                var contracts = string.Concat(Enumerable.Range(0, n).Select(static i => $"contract C{i}\n    associate N is C{i + 1}\n")) + $"contract C{n}\n";
                var projection = "L" + string.Concat(Enumerable.Range(0, n).Select(static i => $".(C{i}).N"));
                return contracts + $"func f<L>(left: ref/L)\n    L is C0\n    {projection} is Copy\n    ()\n" + string.Concat(Enumerable.Range(0, premiseless).Select(static j => $"func h{j}<T>(value: ref/T) => ()\n"));
            }

            var members = grown.StartsWith("members", StringComparison.Ordinal) ? n : 4;
            var enclosing = grown.StartsWith("members", StringComparison.Ordinal) ? 4 : n;
            var contract = grown.EndsWith("-derived", StringComparison.Ordinal) ? "contract K\n    associate A\n    associate B\n    Self.(K).A is Self.(K).B\n" : "contract K\n";
            var parameters = string.Join(", ", Enumerable.Range(0, enclosing).Select(static i => $"L{i}").Concat(Enumerable.Range(0, 2 * members).Select(static i => $"U{i}")));
            return contract + $"struct Box<{parameters}>\n" + string.Concat(Enumerable.Range(0, enclosing).Select(static i => $"    L{i} is K\n")) +
                string.Concat(Enumerable.Range(0, members).Select(static j => $"    public func g{j}(self)\n        U{2 * j} is K\n        U{(2 * j) + 1} is K\n        ()\n")) +
                string.Concat(Enumerable.Range(0, premiseless).Select(static j => $"    public func h{j}(self)\n        ()\n"));
        }

        // The seeds the direction checks asked for and the pairs Closure(view) indexed, beyond those of the library alone.
        static (int Seeds, int Work) Measure(string source)
        {
            const string Main = "public func main() -> ()\n    return\n";
            var c = MinimalEmissionTest.Analyze(source + Main);
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            var library = MinimalEmissionTest.Analyze(Main).Binding;
            return (c.Binding.DirectionSeeds - library.DirectionSeeds, c.Binding.ClosureIndexWork - library.ClosureIndexWork);
        }
    }

    [Fact]
    public void LiteralAmbiguityRetainsBothConformancesInPublicRecords()
    {
        var source = Declarations.Replace("    Self is Negatable", "    Self is LeftMultipliable<f64>\n    Self is Negatable", StringComparison.Ordinal).Replace("    associate Negatable.Output", "    associate LeftMultipliable<f64>.Output is f64\n    associate Negatable.Output", StringComparison.Ordinal).Replace("    public func negated", "    public func multipliedFrom(left: ref/f64, self: ref/Self) -> f64 => left * self.value@f64\n    public func negated", StringComparison.Ordinal) + "\nlet value = Value.init()\nlet result: f32 = 2.0 * value";
        var path = Path.GetFullPath("arithmetic-selection.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ArithmeticSelection_Kd), error.Code);
        Assert.Equal("2.0 * value", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal(new[] { "operator", "contract", "provider", "counterpart", "cause" }, error.Reason!.Select(static x => x.Name));
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, "Ambiguous"), error.Reason![4]);
        Assert.Equal("provider: Value; counterpart: not independently typed", error.Label);
        Assert.Equal("Multiple conformances fit the counterpart structure", error.Note);
        Assert.Equal(2, error.Related!.Length);
        Assert.All(error.Related!, static x => Assert.Equal("conformance", x.Role));
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("LeftMultipliable<f32>", console.Text, StringComparison.Ordinal);
        Assert.Contains("LeftMultipliable<f64>", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Code, sent.Code);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains("Multiple conformances", sent.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AFixedProviderGuidesOneNestedCall()
    {
        var source = Declarations + "\nfunc make<T>() -> T\n    T is PrimitiveInteger\n    return 2@T\nlet value = Value.init()\nrequire value + make() == 42 else => $abort(\"expected counterpart\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticNested", source, string.Empty);
    }

    [Fact]
    public void LeftPremiseKeepsItsDirectionAndNoncommutativeArgumentOrder()
    {
        const string Program = "struct Difference\n    Self is LeftSubtractable<i32>\n    associate Output is i32\n    public func subtractedFrom(left: ref/i32, self: ref/Self) -> i32 => left - 2\nfunc subtract<L, R>(left: ref/L, right: ref/R) -> R.(LeftSubtractable<L>).Output\n    R is LeftSubtractable<L>\n    return left - right\nlet value = Difference.init()\nrequire subtract(44, value) == 42 else => $abort(\"left direction\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticLeftGeneric", Program, string.Empty);
    }

    [Fact]
    public void ResultsMayKeepExistingExternalDependencies()
    {
        const string Program = "struct View {origin a}\n    Self is Addable<()>\n    associate Output is ref{a}/i32\n    let value: ref{a}/i32\n    public init(value: ref{a}/i32) => self.value = value\n    public func added(self: ref/Self, right: ref/()) -> ref{a}/i32 => self.value\nlet n = 42\nlet view = View.init(n@ref)\nlet result = view + ()\nrequire result == 42 else => $abort(\"external dependency\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticExternal", Program, string.Empty);
    }

    [Fact]
    public void OriginsCannotChooseBetweenStructurallyEqualCounterparts()
    {
        const string Program = "struct View {origin source}\n    let value: ref{source}/i32\nfunc select<L>(left: ref/L, right: ref/View{origin a}, marker: ref{origin b}/i32) -> i32\n    L is Addable<View{a}> and Addable<View{b}>\n    return left + right\n()";
        var result = DiagnosticCorpus.Check(Program);
        var error = Assert.Single(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.ArithmeticSelection_Kd));
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, "Ambiguous"), error.Reason![4]);
        Assert.StartsWith("provider: L; counterpart: View", error.Label, StringComparison.Ordinal);
        Assert.Equal("Multiple conformances fit the counterpart structure", error.Note);
        Assert.Equal(2, error.Related!.Length);
    }

    // SPEC 10.1, 13.3.4: an undecided conditional candidate is not discarded, so it and another one are an ambiguity.
    [Fact]
    public void UnknownConditionalCandidatesCannotEstablishUniqueness()
    {
        const string Program = "struct Box<T>\n    Self is Addable<i32>\n    Self is Addable<i64> when T is Copy\n    associate Addable<i32>.Output is i32\n    associate Addable<i64>.Output is i64\n    public func added(self: ref/Self, right: ref/i32) -> i32 => right\n    public func added(self: ref/Self, right: ref/i64) -> i64 => right\nfunc use<T>(value: ref/Box<T>) -> i32 => value + 1\n()";
        var result = DiagnosticCorpus.Check(Program);
        var error = Assert.Single(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.ArithmeticSelection_Kd));
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, "Ambiguous"), error.Reason![4]);
        Assert.Equal("provider: Box<T>; counterpart: not independently typed", error.Label);
        Assert.Equal("Multiple conformances fit the counterpart structure", error.Note);
        Assert.Equal(2, error.Related!.Length);
    }

    // SPEC 13.3.4: no fitting conformance on the ordinary route (a user provider's candidates, related; a unary operand with no
    // Negatable conformance, which has no counterpart); each cause is explained by the Note alone (DECISIONS BU-111). A non-numeric
    // left beside a right provider and a Type parameter without a proven PrimitiveInteger take the built-in table's verdict
    // (NonNumericOperandDiagnosticTest; PLAN G1356, Q13: were ArithmeticSelection_Kd NonNumericLeft and NoFit).
    [Theory]
    [InlineData(Declarations + "\nlet value = Value.init()\nlet result = value + true", "Addable", "NoFit", "No proven conformance fits the counterpart structure", "provider: Value; counterpart: bool", 1)]
    [InlineData("struct M\n    Self is Addable<i32>\n    associate Output is i32\n    public func added(self: ref/Self, right: ref/i32) -> i32 => right\nlet m = M.init()\nlet result = -m", "Negatable", "NoFit", "No proven conformance fits the counterpart structure", "provider: M; counterpart: none (unary operation)", 0)]
    public void ASelectionFailureNamesItsCause(string source, string contract, string cause, string note, string label, int related)
    {
        var result = DiagnosticCorpus.Check(source);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ArithmeticSelection_Kd), error.Code);
        Assert.Equal(new[] { "operator", "contract", "provider", "counterpart", "cause" }, error.Reason!.Select(static x => x.Name));
        Assert.Equal(contract, error.Reason![1].Value);
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, cause), error.Reason[4]);
        Assert.Equal(label, error.Label);
        Assert.Equal(note, error.Note);
        Assert.Equal(related, error.Related?.Length ?? 0);
    }

    // SPEC 8.3.2, 13.3.4 (R7-C2 c3 site 12): an operator selects among the available rows the premises supply for its provider
    // (PremiseRows), so a refined Contract's ancestor is a row at the provider's own Type. `T.(HasNum).N is MyNum` supplies
    // `Addable<T.(HasNum).N>` (ar-proj), also two links down (ar-proj2) and two refinements up for another operator (ar-mul-ref2);
    // each was ArithmeticSelection_Kd NoFit, with the ancestor in its Contract's terms (`Addable<Self>`). The guards: the inherited
    // premise (ar-inh), written beside it as one conformance (ar-inh-dup, 8.3.1), unary `-` two links down (ar-neg-proj2) and a Left
    // premise a Contract supplies (ar-left-d1) are accepted; a `string` T contradicts the inherited premise (ar-str-n, 13.3.3, 8.2.3).
    // Under `U is V`, `T is Addable<U>` and `T is Addable<V>` are one conformance (8.3.1): an operand of either spelling fits it (al-u,
    // al-v, the guards of the row's Alias choice), and so does a literal (al-lit, was ArithmeticSelection_Kd: both fit).
    [Theory]
    [InlineData("ar-inh", MyNum + "func sum<T>(a: ref/T, b: ref/T) -> T.(Addable<T>).Output\n    T is MyNum\n    return a + b\n", "clean")]
    [InlineData("ar-inh-dup", MyNum + "func sum<T>(a: ref/T, b: ref/T) -> T.(Addable<T>).Output\n    T is MyNum\n    T is Addable<T>\n    return a + b\n", "clean")]
    [InlineData("ar-str-n", MyNum + "func sum<T>(a: ref/T, b: ref/T) -> T.(Addable<T>).Output\n    T is MyNum\n    T is string\n    return a + b\n", "1*InvalidConstraint_Kd")]
    [InlineData("ar-proj", MyNum + HasNum + "func sum<T>(a: ref/T.(HasNum).N, b: ref/T.(HasNum).N) -> T.(HasNum).N.(Addable<T.(HasNum).N>).Output\n    T is HasNum\n    return a + b\n", "clean")]
    [InlineData("ar-proj2", MyNum + HasNum + "contract HasHas\n    associate H is HasNum\nfunc sum<T>(a: ref/T.(HasHas).H.(HasNum).N, b: ref/T.(HasHas).H.(HasNum).N) -> T.(HasHas).H.(HasNum).N.(Addable<T.(HasHas).H.(HasNum).N>).Output\n    T is HasHas\n    return a + b\n", "clean")]
    [InlineData("ar-mul-ref2", "contract MyMul: Multipliable<Self>\ncontract MyMul2: MyMul\ncontract HasM\n    associate M is MyMul2\nfunc mul<T>(a: ref/T.(HasM).M, b: ref/T.(HasM).M) -> T.(HasM).M.(Multipliable<T.(HasM).M>).Output\n    T is HasM\n    return a * b\n", "clean")]
    [InlineData("ar-neg-proj2", "contract MyNeg: Negatable\ncontract HasNeg\n    associate N is MyNeg\ncontract HasHas\n    associate H is HasNeg\nfunc neg<T>(a: ref/T.(HasHas).H.(HasNeg).N) -> T.(HasHas).H.(HasNeg).N.(Negatable).Output\n    T is HasHas\n    return -a\n", "clean")]
    [InlineData("ar-left-d1", "contract HasL\n    associate U\n    associate V is LeftAddable<Self.(HasL).U>\nfunc addFrom<T>(u: ref/T.(HasL).U, v: ref/T.(HasL).V) -> T.(HasL).V.(LeftAddable<T.(HasL).U>).Output\n    T is HasL\n    return u + v\n", "clean")]
    [InlineData("al-u", "func f<T, U, V>(a: ref/T, b: ref/U) -> T.(Addable<U>).Output\n    T is Addable<U>\n    T is Addable<V>\n    U is V\n    return a + b\n", "clean")]
    [InlineData("al-v", "func f<T, U, V>(a: ref/T, b: ref/V) -> T.(Addable<V>).Output\n    T is Addable<U>\n    T is Addable<V>\n    U is V\n    return a + b\n", "clean")]
    [InlineData("al-lit", "func f<T, U, V>(a: ref/T, b: ref/U) -> T.(Addable<U>).Output\n    T is Addable<U>\n    T is Addable<V>\n    U is V\n    U is PrimitiveInteger\n    return a + 1\n", "clean")]
    public void AnOperatorSelectsAmongTheRowsThePremisesSupply(string name, string program, string records)
    {
        _ = name;
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(program + MainLine, "Application"));
    }

    // SPEC 13.3.4 (PLAN G1802; Q13, was ArithmeticSelection_Kd NoFit relating `Addable<T.N>`, and before it `Addable<Self>`): the one
    // conformance at the provider is `Addable<T.N>`, which a typed `i64` operand does not fit, so it is no directly applicable evidence
    // for the pair (T.N, i64): no Contract route, and the built-in table's verdict stands (ar-proj-n), as G1356's rows.
    [Fact]
    public void APremiseNoOperandFitsLeavesTheBuiltInVerdict()
    {
        const string Program = MyNum + HasNum + "func sum<T>(a: ref/T.(HasNum).N, c: ref/i64) -> T.(HasNum).N.(Addable<T.(HasNum).N>).Output\n    T is HasNum\n    return a + c\n" + MainLine;
        Assert.Equal(["UnprovenConstraint_Kd 6:12 a + c"], DiagnosticCorpus.LocatedRecords(Program));
    }

    private const string Step = "func step<T>(x: T) -> T\n    T is PrimitiveInteger\n";
    private const string Mix = "func mix<T>(x: T, y: i32) -> T\n    T is PrimitiveInteger\n";
    private const string Shift = "func shift<T>(x: T) -> T\n    T is PrimitiveInteger\n";
    private const string Flow = "func step<T>(x: T, c: bool) -> T\n    T is PrimitiveInteger\n";
    private const string Scale = "func scale<S, V>(s: ref/S, v: ref/V) -> V.(LeftMultipliable<S>).Output\n    S is PrimitiveInteger\n";
    private const string Make = "func make<U>() -> U\n    U is PrimitiveInteger\n    return 1\n";
    private const string None = "func none<U>() -> Option<U>\n    return Option<U>.None\n";
    private const string Negatable = "    T is Negatable\n    T.(Negatable).Output is T\n";
    private const string AddableT = "    T is Addable<T>\n    T.(Addable<T>).Output is T\n";
    private const string AddableOption = "    T is Addable<Option<i32>>\n    T.(Addable<Option<i32>>).Output is T\n";
    private const string LayeredPair = "struct PairOf<T>\n    T is Copy\n    Self is Addable<(T, i32)>\n    associate Output is T\n    public let x: T\n    public init(x: T) => self.x = x\n    public func added(self: ref/Self, right: ref/(T, i32)) -> T => right.0\n";
    private const string LeftBox = "struct Box<T>\n    T is PrimitiveInteger\n    Self is LeftAddable<T>\n    associate LeftAddable<T>.Output is T\n    public let value: T\n    public init(value: T)\n        self.value = value\n    public func addedFrom(left: ref/T, self: ref/Self) -> T\n        return left + self.value\nfunc g<T>(x: T, b: ref/Box<T>) -> T\n    T is PrimitiveInteger\n";

    // SPEC 13.3.4 (PLAN G1802): the route reads row 1 (both operands built-in numeric, a numeric literal-only operand counted) before
    // any premise, and a premise fixes a Contract route only as directly applicable evidence for the pair, read by the fit selection
    // shares (FitsArithmeticCounterpart), on both directions. Each arithmetic operation's route in source order (the active plan's
    // Contract, or none: the built-in table) and the records. Moved: s1-rt-p's and s1r-call-p's and s1rc-call-i32's built-in route
    // (were Addable); s1-rt-mix-p, s1f-rev-b and s1f-lit-left-b rejected (were accepted); s1r-left-p, s1f-sv-p and s1f-call-o2 accepted
    // (were ArithmeticSelection_Kd); s1-rt-mix-t, s1f-bool-p, s1f-cf-mix, s1rc-cf-range and s1rc-left-nofit take the built-in table's or
    // the right provider's record (Q13). The others are guards; s1f-call-o is O-654 (a): a premise fixes the route for a waiting right.
    // PrimitiveInteger refines the five binary arithmetic Contracts (SPEC 8.7.4, O-639 (e) S1), so the rows without a written premise
    // also read its supplied conformances, which fix no route: each counterpart is T, built-in numeric beside T (SPEC 13.3.4).
    // Unary `-` reads row 1 for its one operand (PLAN G1805): a Type parameter with proven PrimitiveInteger takes the built-in route
    // whatever Negatable premise is stated, and has no unary `-` there (SPEC 8.7.4). Moved: s1rc-neg-p, s1n-out, s1n-nest and s1n-ref
    // rejected (were accepted through the premise's `negated`); s1n-t, s1n-id and s1n-proj are guards.
    [Theory]
    [InlineData("s1-rt", Step + "    var y = x + 1\n    y += 1\n    return y\n", "none none; clean")]
    [InlineData("s1-rt-p", Step + AddableT + "    var y = x + 1\n    y += 1\n    return y\n", "none none; clean")]
    [InlineData("s1-rt-mix", Mix + "    return x + y\n", "none; TypeMismatch_Kd 3:16 y")]
    [InlineData("s1-rt-mix-p", Mix + "    T is Addable<i32>\n    T.(Addable<i32>).Output is T\n    return x + y\n", "none; TypeMismatch_Kd 5:16 y")]
    [InlineData("s1-rt-mix-t", Mix + AddableT + "    return x + y\n", "none; TypeMismatch_Kd 5:16 y")]
    [InlineData("s1r-call", Make + Step + "    return x + make()\n", "none; clean")]
    [InlineData("s1r-call-p", Make + Step + AddableT + "    return x + make()\n", "none; clean")]
    [InlineData("s1rc-call-i32", Make + Step + "    T is Addable<i32>\n    T.(Addable<i32>).Output is T\n    return x + make()\n", "none; clean")]
    [InlineData("s1f-call-o", None + Step + AddableOption + "    return x + none()\n", "Addable; clean")]
    [InlineData("s1f-call-o2", None + Step + AddableT + AddableOption + "    return x + none()\n", "Addable; clean")]
    [InlineData("s1f-rev-b", "func h<T, U>(x: T, u: U) -> bool\n    T is PrimitiveInteger\n    U is PrimitiveInteger\n    U is LeftAddable<T>\n    U.(LeftAddable<T>).Output is bool\n    return x + u\n", "none; TypeMismatch_Kd 6:16 u")]
    [InlineData("s1f-lit-left-b", "func g<U>(u: U) -> bool\n    U is PrimitiveInteger\n    U is LeftAddable<i32>\n    U.(LeftAddable<i32>).Output is bool\n    return 1 + u\n", "none; TypeMismatch_Kd 5:12 1 + u")]
    [InlineData("s1r-left", LeftBox + "    return x + b\n", "none LeftAddable; clean")]
    [InlineData("s1r-left-p", LeftBox + AddableT + "    return x + b\n", "none LeftAddable; clean")]
    [InlineData("s1f-sv", Scale + "    V is LeftMultipliable<S>\n    return s * v\n", "LeftMultipliable; clean")]
    [InlineData("s1f-sv-p", Scale + "    S is Multipliable<S>\n    S.(Multipliable<S>).Output is S\n    V is LeftMultipliable<S>\n    return s * v\n", "LeftMultipliable; clean")]
    [InlineData("s1f-bool-p", "func f<T>(t: T, b: bool) -> T\n    T is PrimitiveInteger\n" + AddableT + "    return t + b\n", "none; NonNumericOperand_Kd 5:12 t + b")]
    [InlineData("s1r-range", Shift + "    return x + (0..5)\n", "none; TypeMismatch_Kd 3:16 (0..5)")]
    [InlineData("s1r-range-p", Shift + "    T is Addable<Range<i32, i32>>\n    T.(Addable<Range<i32, i32>>).Output is T\n    return x + (0..5)\n", "Addable; clean")]
    [InlineData("s1f-cf-mix", Flow + AddableOption + "    return x + (if c => 1 else => null)\n", "none; UnresolvedBinding_Kd 5:35 null")]
    [InlineData("s1r-cf-o", Flow + AddableOption + "    return x + (if c => 1 else => 2)\n", "none; clean")]
    [InlineData("s1f-cf-o", None + Flow + AddableOption + "    return x + (if c => none() else => none())\n", "Addable; clean")]
    [InlineData("s1rc-cf-range", Flow + "    return x + (if c => 0..5 else => 1..3)\n", "none; ArithmeticSelection_Kd 3:12 x + (if c => 0..5 else => 1..3)")]
    [InlineData("s1rc-left-nofit", "func f<T, V>(x: T, v: ref/V) -> T\n    T is PrimitiveInteger\n    V is LeftAddable<i64>\n    V.(LeftAddable<i64>).Output is T\n    return x + v\n", "none; UnprovenConstraint_Kd 5:12 x + v")]
    [InlineData("s1rc-neg-p", Step + Negatable + "    return -x\n", "none; OperatorNotDefined_Kd 5:12 -x")]
    [InlineData("s1n-out", "func neg<T>(x: T) -> i64\n    T is PrimitiveInteger\n    T is Negatable\n    T.(Negatable).Output is i64\n    return -x\n", "none; OperatorNotDefined_Kd 5:12 -x")]
    [InlineData("s1n-nest", Step + Negatable + "    return -x + x\n", "none none; OperatorNotDefined_Kd 5:12 -x")]
    [InlineData("s1n-ref", "contract MyNeg: Negatable\n" + Step + "    T is MyNeg\n    T.(Negatable).Output is T\n    return -x\n", "none; OperatorNotDefined_Kd 6:12 -x")]
    [InlineData("s1n-t", "func step<T>(x: ref/T) -> T.(Negatable).Output\n    T is Negatable\n    return -x\n", "Negatable; clean")]
    [InlineData("s1n-id", "func step<T>(a: T) -> T\n    T is i32\n    return -a\n", "none; clean")]
    [InlineData("s1n-proj", "contract K\n    associate N\nfunc step<T>(a: T.(K).N) -> T.(K).N\n    T is K\n    T.(K).N is i32\n    return -a\n", "none; clean")]
    public void TheRouteReadsRowOneThenApplicableEvidence(string name, string program, string expected)
    {
        var c = MinimalEmissionTest.Analyze(program + MainLine);
        var routes = KotoTree.Walk(c.Kotonoha.RootKoto)
            .Where(static x => x is BinaryKoto { Akind: KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent or (>= KotoKind.PlusEquals and <= KotoKind.PercentEquals) } or UnaryKoto { Akind: KotoKind.PrefixMinus })
            .Select(static x => (x is BinaryKoto binary ? HirTables.ArithmeticStorage(binary) : HirTables.ArithmeticStorage((UnaryKoto)x)) is { Active: true } plan ? ArithmeticContractSyntax.Identity(plan.Candidates[0]).ToString() : "none");
        var records = DiagnosticCorpus.LocatedRecords(program + MainLine);
        Assert.Equal($"{name}: {expected}", $"{name}: {string.Join(' ', routes)}; {(records.Length == 0 ? "clean" : string.Join(" | ", records))}");
    }

    // SPEC 8.4.3, 8.6.1, 13.3.4 (G1554, DECISIONS R4-M166's order): a declared identity's reference is read at the receiver with the
    // declaration's Self as the declaring Type first (ConformanceInstance), so MyNum's implied `Addable<Self>` is V2's `Addable<V2>`:
    // the operator fits it and the specification qualifies by it (t0; t5 in reverse order), a premise `T is Addable<T>` at V2 is
    // proven (t8), at `W<Option<T>>` the slot is substituted once (t10), and the implied and the explicit identity are one conformance
    // (t11). Each was rejected (AssociatedTypeInferenceFailed_Kd, ArithmeticSelection_Kd); a valid program generates. The guards: a
    // Contract whose ancestor names no Self (t3), a direct conformance (t4), and a Self the receiver carries from K's context (t9).
    [Theory]
    [InlineData("t0-main", V2 + UseV2)]
    [InlineData("t5-sw", UseV2 + "struct V2\n    Self is MyNum\n    associate Addable<V2>.Output is V2\n" + V2Members + MyNum)]
    [InlineData("t8-gcall", V2 + "func twice<T>(x: ref/T) -> T.(Addable<T>).Output\n    T is Addable<T>\n    return x + x\nfunc use(a: ref/V2) -> V2\n    return twice(a)\n")]
    [InlineData("t10-ownslot", MyNum + "struct W<T>\n    Self is MyNum\n    public func added(self: ref/Self, right: ref/Self) -> i32 => 0\n    public func g(self: ref/Self, a: ref/W<Option<T>>, b: ref/W<Option<T>>) -> i32\n        return a + b\n")]
    [InlineData("t11-redund", MyNum + "struct V2\n    Self is MyNum\n    Self is Addable<V2>\n    associate Addable<V2>.Output is V2\n" + V2Members + UseV2)]
    [InlineData("t3-gen", "contract MyNum<R>: Addable<R>\nstruct V2\n    Self is MyNum<V2>\n    associate Addable<V2>.Output is V2\n" + V2Members + UseV2)]
    [InlineData("t4-direct", MyNum + "struct V2\n    Self is Addable<V2>\n    associate Addable<V2>.Output is V2\n" + V2Members + UseV2)]
    [InlineData("t9-ctxself", PairsBox + "contract K\n    func f(self: ref/Self) -> Box<Self>.(Pairs<Self>).Out\n")]
    public void AnImpliedIdentityIsReadAtTheConformingType(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1554]", program + MainLine, string.Empty);

    // The twins (G1554, Q13): t7's `added` takes ref/i32, so Addable<V2> has no implementation (SPEC 8.6.1; was
    // AssociatedTypeInferenceFailed_Kd) and `a + b` now selects Addable<V2> and rests on that failed conformance (was
    // ArithmeticSelection_Kd); in K, V2's only Addable is Addable<V2>, so
    // `V2.(Addable<Self>).Output` has no evidence (t12, Unknown: 8.3.3; were V2's AssociatedTypeInferenceFailed_Kd and
    // InvalidAssociatedType_Kd and InvalidConstraint_Kd at the projection); `Box<Self>` in K is only `Pairs<Self>` (t9n); D's inherited
    // identity is read with D as Self (t14, the named limit: `right: ref/B` fits no `Addable<D>`; B's own conformance is verified, so
    // its false InvalidConstraint_Kd at `added` is gone). t7's second MissingContractImplementation_Kd at 3:5 is Addable<V2>'s own `added`,
    // judged by the ancestor path inside MyNum's check (G1141-B2; SPEC 8.6.3, and 8.5.5: identification never filters by result), beside
    // MyNum's `Output` (Q13 class 4: an independent record regained).
    [Theory]
    [InlineData("t7-badimpl", MyNum + "struct V2\n    Self is MyNum\n    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/i32) -> V2\n        return V2.init(self.x)\n" + UseV2, "MissingContractImplementation_Kd 3:5 Self is MyNum,  | MissingContractImplementation_Kd 3:5 Self is MyNum, ")]
    [InlineData("t12-ctxI", V2 + "contract K\n    func f(self: ref/Self) -> V2.(Addable<Self>).Output\n", "UnprovenConstraint_Kd 11:31 V2.(Addable<Self>).Output")]
    [InlineData("t9n-ctxself", PairsBox + "contract K\n    func f(self: ref/Self) -> Box<Self>.(Pairs<Box<Self>>).Out\n", "UnsatisfiedConstraint_Kd 9:31 Box<Self>.(Pairs<Box<Self>>).Out")]
    [InlineData("t14-inh-dd", MyNum + "open struct B\n    Self is MyNum\n    public func added(self: ref/Self, right: ref/B) -> i32 => 0\nstruct D : B\nfunc use(d: ref/D, d2: ref/D) -> i32\n    return d + d2\n", "ArithmeticSelection_Kd 7:12 d + d2, Addable<D>")]
    public void AnInstanceThatIsNotTheRequiredReferenceStaysRejected(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + MainLine))}");

    // SPEC 13.3.4 (R7-C2 c3-3 b1a): the route is the operands' own Types and the right operand's evidence. Over a failed right operand a left
    // that takes no Contract route by its own Type is judged, though a Left premise names it (rest-lp, rest-deep: the UnprovenConstraint_Kd
    // is new, a dependent record on a rejected program, DECISIONS Q13). A typed non-numeric left takes the right's Left Contract only by
    // evidence at the right, at any depth (sh-pq-3): W's premise names the left but is no evidence for the pair (rev-w; rev-wp-i, whose
    // record was ArithmeticSelection_Kd), and a built-in numeric left needs none beside a provider (rev-wp-v). A string literal left has
    // no Type and names no counterpart (lp-str-i, 13.3.3; its record at the premise is the premise's own).
    [Theory]
    [InlineData("rest-lp", "func f<T, U>(u: ref/T, v: ref/U) -> ()\n    U is LeftAddable<T>\n    let x = u + missing\n    return ()\n", "UnprovenConstraint_Kd 3:13 u + missing | UnresolvedBinding_Kd 3:17 missing")]
    [InlineData("rest-np", "func f<T, U>(u: ref/T, v: ref/U) -> ()\n    let x = u + missing\n    return ()\n", "UnprovenConstraint_Kd 2:13 u + missing | UnresolvedBinding_Kd 2:17 missing")]
    [InlineData("rest-deep", Tree3 + "func add<T>(" + Deep + ") -> ()\n    T is P\n    let x = u + missing\n    return ()\n", "UnprovenConstraint_Kd 21:13 u + missing | UnresolvedBinding_Kd 21:17 missing")]
    [InlineData("sh-pq-3", Tree3 + "func add<T>(" + Deep + ") -> T.(P).X.(Tree).Child.(Tree).Child.(Tree).L.(LeftAddable<T.(P).X.(Tree).Child.(Tree).Child.(Tree).N>).Output\n    T is P\n    return u + v\n", "")]
    [InlineData("rev-w", "func f<T, U, W>(u: ref/T, v: ref/U) -> ()\n    W is LeftAddable<T>\n    U is LeftAddable<i32>\n    let x = u + v\n    return ()\n", "UnprovenConstraint_Kd 4:13 u + v")]
    [InlineData("rev-wp-i", LeftValue + "func f<T, W>(u: ref/T, v: Value) -> ()\n    W is LeftAddable<T>\n    let x = u + v\n    return ()\n", "UnprovenConstraint_Kd 7:13 u + v")]
    [InlineData("rev-wp-v", LeftValue + "func f<T, W>(u: i32, v: Value) -> ()\n    W is LeftAddable<T>\n    let x = u + v\n    return ()\n", "")]
    [InlineData("lp-str-i", "func f<V>(v: ref/V) -> ()\n    V is LeftAddable<string>\n    let x = \"a\" + v\n    return ()\n", "InvalidConstraint_Kd 1:6 f<V>(v: ref/V) -> ()\n    V is LeftAddable<string>\n    let x = \"a\" + v\n    return () | NonNumericOperand_Kd 3:13 \"a\" + v")]
    public void ALeftRoutesByItsOwnTypeOrTheRightsEvidence(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {string.Join(" | ", DiagnosticCorpus.LocatedRecords(ContractChain.Expand(program + MainLine)))}");

    // SPEC 13.3.4 under 8.2.3 (R7-C2 c3-3 b1a): the right's evidence holds for a left that is the counterpart by an identity premise
    // (lp-id-v, lp-id-out-v, generated at i32 by lp-id-run-v) or by structure, its Origins then checked (o1-v, o1-i), as on the ordinary
    // route. The valid rows were UnprovenConstraint_Kd or OperatorNotDefined_Kd unless another premise named the left.
    // A literal that its operation bound before its call (inline-i) is judged as the same value in a local is (inline-let-i, 15.6.5).
    [Theory]
    [InlineData("lp-id-v", "func f<T, U, V>(t: ref/T, v: ref/V) -> ()\n    T is U\n    V is LeftAddable<U>\n    let x = t + v\n    return ()\n" + MainLine, "")]
    [InlineData("lp-id-out-v", "func f<T, U, V>(t: ref/T, v: ref/V) -> V.(LeftAddable<T>).Output\n    T is U\n    V is LeftAddable<U>\n    return t + v\n" + MainLine, "")]
    [InlineData("lp-id-run-v", LeftValue + "func f<T, U, V>(t: ref/T, v: ref/V) -> V.(LeftAddable<U>).Output\n    T is U\n    V is LeftAddable<U>\n    return t + v\nfunc g(v: ref/Value, n: i32) -> i32 => f<i32, i32, Value>(n, v)\n" + MainLine, "")]
    [InlineData("lp-id-w-i", "func f<T, U, V, W>(t: ref/T, v: ref/V) -> ()\n    T is U\n    V is LeftAddable<W>\n    let x = t + v\n" + MainLine, "UnprovenConstraint_Kd: let x = t + v")]
    [InlineData("lp-id-two-v", "func f<T, U, V>(t: ref/T, v: ref/V) -> ()\n    T is U\n    V is LeftAddable<U> and LeftAddable<T>\n    let x = t + v\n" + MainLine, "")]
    [InlineData("o1-v", "func f<V>(u: ref/(ref{origin y}/i32, i32), v: ref/V, n: ref{origin z}/i32) -> ()\n    y outlives z\n    V is LeftAddable<(ref{z}/i32, i32)>\n    let x = u + v\n" + MainLine, "")]
    [InlineData("o1-i", "func f<V>(u: ref/(ref{origin y}/i32, i32), v: ref/V, n: ref{origin z}/i32) -> ()\n    V is LeftAddable<(ref{z}/i32, i32)>\n    let x = u + v\n" + MainLine, "UnprovenOriginRelation_Kd: let x = u + v")]
    [InlineData("compound-v", "func f<T, U, V>(t: T, v: ref/V) -> T\n    T is Copy\n    T is U\n    V is LeftAddable<U>\n    V.(LeftAddable<U>).Output is T\n    var a = t\n    a += v\n    return a\n" + MainLine, "")]
    [InlineData("inline-let-i", "func f<V>(v: ref/V, n: ref{origin z}/i32) -> ()\n    V is LeftAddable<(ref{z}/i32, i32)>\n    let a = 1\n    let t = (a@ref, 2)\n    let x = t + v\n" + MainLine, "UnsatisfiedOriginRelation_Kd: let x = t + v")]
    [InlineData("inline-i", "func f<V>(v: ref/V, n: ref{origin z}/i32) -> ()\n    V is LeftAddable<(ref{z}/i32, i32)>\n    let a = 1\n    let x = (a@ref, 2) + v\n" + MainLine, "UnsatisfiedOriginRelation_Kd: let x = (a@ref, 2) + v")]
    public void TheRightsEvidenceHoldsForTheLeftItNames(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [c3-3 b1a]", program, records);

    // SPEC 15.6.1, 15.6.5 (PLAN G2467, G3250): a composite literal that its operator bound before its call is judged by its own Type where the
    // selection read an owner layer: in an operand (type), in the literal's own part (part) or in the premise that is the evidence (right, left).
    [Theory]
    [InlineData("type-i", LayeredPair + "func f<t/Z>(k: t/Z, v: ref/PairOf<t/(ref{origin s}/i32)>, n: ref{origin c}/i32) -> ref{s}/i32\n    t is owner\n    return v + (n, 2)\n", "UnprovenOriginRelation_Kd: return v + (n, 2)")]
    [InlineData("type-v", LayeredPair + "func f<t/Z>(k: t/Z, v: ref/PairOf<t/(ref{origin s}/i32)>, n: ref{origin c}/i32) -> ref{s}/i32\n    t is owner\n    c outlives s\n    return v + (n, 2)\n", "")]
    [InlineData("part-i", LayeredPair + "func f<t/Z>(k: t/Z, v: ref/PairOf<ref{origin s}/i32>, n: t/(ref{origin c}/i32)) -> ref{s}/i32\n    t is owner\n    return v + (n, 2)\n", "UnprovenOriginRelation_Kd: return v + (n, 2)")]
    [InlineData("part-v", LayeredPair + "func f<t/Z>(k: t/Z, v: ref/PairOf<ref{origin s}/i32>, n: t/(ref{origin c}/i32)) -> ref{s}/i32\n    t is owner\n    c outlives s\n    return v + (n, 2)\n", "")]
    [InlineData("right-i", "func f<t/Z, V>(k: t/Z, v: ref/V, m: ref{origin s}/i32, n: ref{origin c}/i32) -> ()\n    t is owner\n    V is Addable<(t/(ref{s}/i32), i32)>\n    let x = v + (n, 2)\n", "UnprovenOriginRelation_Kd: let x = v + (n, 2)")]
    [InlineData("right-v", "func f<t/Z, V>(k: t/Z, v: ref/V, m: ref{origin s}/i32, n: ref{origin c}/i32) -> ()\n    t is owner\n    c outlives s\n    V is Addable<(t/(ref{s}/i32), i32)>\n    let x = v + (n, 2)\n", "")]
    [InlineData("left-i", "func f<t/Z, V>(k: t/Z, v: ref/V, m: ref{origin s}/i32, n: ref{origin c}/i32) -> ()\n    t is owner\n    V is LeftAddable<(t/(ref{s}/i32), i32)>\n    let x = (n, 2) + v\n", "UnprovenOriginRelation_Kd: let x = (n, 2) + v")]
    [InlineData("left-v", "func f<t/Z, V>(k: t/Z, v: ref/V, m: ref{origin s}/i32, n: ref{origin c}/i32) -> ()\n    t is owner\n    c outlives s\n    V is LeftAddable<(t/(ref{s}/i32), i32)>\n    let x = (n, 2) + v\n", "")]
    public void ALiteralThatItsOperatorBoundIsJudgedByItsOwnType(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + MainLine, records);

    // R7-C2 c3-3 b1a: a pair's route asks its right operand's rows (SPEC 13.3.4), which a view with final keys keeps, so n operators under n
    // Left premises over their left index each view's pairs once: linear in n (ClosureIndexWork, G882's measure).
    [Fact]
    public void RoutesAreLinearInThePremisesAndTheOperators()
    {
        var (w8, w16, w32) = (Work(8), Work(16), Work(32));
        Assert.True(w8 > 0 && w16 <= 2 * w8 && w32 <= 2 * w16, $"{w8} at 8, {w16} at 16, {w32} at 32");

        static int Work(int n)
        {
            var parameters = string.Concat(Enumerable.Range(0, n).Select(static i => $", V{i}"));
            var values = string.Concat(Enumerable.Range(0, n).Select(static i => $", v{i}: ref/V{i}"));
            var c = MinimalEmissionTest.Analyze($"func f<T{parameters}>(u: ref/T{values}) -> ()\n" + string.Concat(Enumerable.Range(0, n).Select(static i => $"    V{i} is LeftAddable<T>\n")) +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    let x{i} = u + v{i}\n")) + "    return ()\n" + MainLine);
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.ClosureIndexWork;
        }
    }

    [Theory]
    [InlineData("0..1")]
    [InlineData("Option<i32>.Some(1)")]
    public void OrdinaryLibraryTypesUseTheOrdinaryProviderRule(string value)
    {
        var result = DiagnosticCorpus.Check("let value = " + value + "\nlet result = value + ()");
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ArithmeticSelection_Kd), error.Code);
        Assert.Contains("Addable", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("value + missing")]
    [InlineData("missing * value")]
    public void AnInvalidOperandDoesNotInventAConformanceFailure(string expression)
    {
        var source = Declarations + "\nlet value = Value.init()\nlet result = " + expression;
        var result = DiagnosticCorpus.Check(source);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnresolvedBinding_Kd), error.Code);
        Assert.Equal("missing", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.DoesNotContain(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.ArithmeticSelection_Kd));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericOperatorEffectsUseOnlyPublishedBounds(bool bounded)
    {
        var source = "contract ConfinedAdd<T>: Addable<T>\n    effect (Addable<T>).added confined\ncontract Operation<T>\n    func run(self: ref/Self, left: ref/T, right: ref/T) -> i32\n        effect confined\nstruct Forward<T>\n    T is " + (bounded ? "ConfinedAdd<T>" : "Addable<T>") + "\n    T.(Addable<T>).Output is i32\n    Self is Operation<T>\n    public func run(self: ref/Self, left: ref/T, right: ref/T) -> i32 => left + right\npublic func main() => ()";
        EffectBoundImplementationTest.AssertBound(MinimalEmissionTest.Analyze(source), bounded, "Self is Operation<T>"); // A4's record (R6-check H3b T40)
    }

    [Fact]
    public void AnEditedProviderCannotReuseItsPreviousOperatorSelection()
    {
        var c = MinimalEmissionTest.Analyze(Declarations + "\nlet value = Value.init()\nlet result = value + 2");
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var original = Assert.Single(c.Kotonoha.RootKoto.NestedContainers.OfType<StructKoto>());
        var donor = MinimalEmissionTest.Analyze("struct Value\n    public let value: i32 = 40\nlet value = Value.init()");
        var changed = Assert.Single(donor.Kotonoha.RootKoto.NestedContainers.OfType<StructKoto>());
        ParseTestHelper.Detach(changed, new GroupKoto(changed.CodeContext, default, default));
        Assert.True(KotoHelper.Replace(original.Parent!, original, changed));
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.ArithmeticSelection_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void AnImplementationCannotReturnItsFreshInspectionLoan()
    {
        const string Source = "struct View {origin a}\n    Self is Addable<()>\n    associate Output is ref{a}/i32\n    let value: i32 = 42\n    public func added(self: ref/Self, right: ref/()) -> ref{a}/i32 => self.value@ref\n()";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
        var error = Assert.Single(CompilationTestHelper.PublishedErrors(c));
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), error.Code);
        Assert.Equal("self.value@ref", error.Text);
        Assert.DoesNotContain(c.Problems, static x => x.Code is DiagnosticCode.Unsupported_Kd or DiagnosticCode.InternalInvariant_Kd);
    }

    [Fact]
    public void UserAbortKeepsItsImplementationLocationAndSkipsWriteback()
    {
        const string Source = "struct Value\n    Self is Addable<i32>\n    associate Output is Self\n    public func added(self: ref/Self, right: ref/i32) -> Self => $abort(\"operation\")\n    drop => Console.writeLine(\"unexpected cleanup\")\nvar value = Value.init()\nvalue += 1\nConsole.writeLine(\"unexpected continuation\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticAbort", Source, string.Empty, 1, "Hello.kimi:4:66: abort KIMI_E_ABORT: operation\n");
    }

    [Fact]
    public void ResultOutputPropagatesOnlyThroughExplicitTry()
    {
        const string Source = "struct Value\n    Self is Dividable<i32>\n    associate Output is Result<i32, i32>\n    public func divided(self: ref/Self, right: ref/i32) -> Result<i32, i32>\n        require right != 0 else => return .Err(7)\n        return .Ok(84 / right)\nfunc divide(right: i32) -> Result<i32, i32>\n    let value = Value.init()\n    let result = try (value / right)\n    return .Ok(result)\nmatch divide(2)\n    .Ok(let value) => require value == 42 else => $abort(\"value\")\n    .Err(_) => $abort(\"unexpected failure\")\nmatch divide(0)\n    .Ok(_) => $abort(\"unexpected success\")\n    .Err(let value) => require value == 7 else => $abort(\"error\")";
        ScalarEmissionTest.EmitFixture("UserArithmeticResult", Source, string.Empty);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmOperatorPlansReuseTheirStorage()
    {
        var c = MinimalEmissionTest.Analyze(Declarations + "\nlet value = Value.init()\nlet added = value + 2\nlet scaled = 2.0 * value\nlet negative = -value\nfunc left<T, V>(u: ref/T, v: ref/V) -> ()\n    V is LeftAddable<T>\n    let sum = u + v");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }
}
