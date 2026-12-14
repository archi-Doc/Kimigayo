// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;
using static XunitTest.HirColumnsTest;

namespace XunitTest;

/// <summary>The HIR rows each form publishes (docs/dev/COMPILER_ARCHITECTURE.md, R2b), as SPEC states them: a parameter read from a later
/// default, an omitted default, a virtual body, completions, jump targets, Adjusts, Place shapes, expansion plans, a user index's
/// selection, accessors, constructors and built-in forms; those of the nodes Binding rejected or left unresolved are in
/// HirFormsTest.Errors.cs. Each program also satisfies the corpus contract (HirColumnsTest).</summary>
public sealed partial class HirFormsTest
{
    // The Types of the takes a later take overwrites (AnOverwrittenTakeClaimsNothing).
    private const string OverwrittenTakes = """
            struct One<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                public init(first: T) => self.first = first@move
                public func index(self, key: ref/isize) -> ref/T during self => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self => self.first@uniq
            struct Two<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                public var uniqCalls: i32 = 0
                public init(first: T) => self.first = first@move
                public func index(self, key: ref/isize) -> ref/T during self => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self
                    self.uniqCalls += 1
                    return self.first@uniq
            struct Holder<T>
                public var items: T
                public init(items: T) => self.items = items@move
            struct Vec2
                Self is Addable<Vec2>
                associate Addable<Vec2>.Output is Vec2
                public var x: i32 = 0
                public init() => ()
                public func added(self: ref/Self, right: ref/Vec2) -> Vec2 => Vec2.init()

            """;

    // The by-case Closure calls' shape (C-487's rows): a function whose `value` is a pair layer, a Closure body taking its capture bare, and
    // a call while a shared borrow of the callee is live.
    private const string ByCaseOwnerOrUniq = "func f<s/T>(value: s/T, w: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n";
    private const string ByCaseBody = "        let local = value\n        _ = local\n";
    private const string ByCaseLive = "    let r = h@ref\n    h()\n    inspect(r)\n";
    private const string ByCaseResult = "    var h = func [value] () => value\n"; // A by-case Closure whose inferred result names ρ (SPEC 15.8.2).
    private const string ParenthesizedPoint = "struct Point\n    public var x: i32\n    public init(x: i32) => self.x = x\n";

    // The programs AnAcceptedProgramLeavesNoDiscardRowUnsetOrFailed sweeps: every SPEC example variant without an expected record that the MIR
    // accepts too (Binding records none), the library and the milestone programs.
    public static TheoryData<string> AcceptedPrograms
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var example in DiagnosticCorpus.SpecCases)
            {
                for (var i = 0; i < example.Variants.Length; i++)
                {
                    if (example.Variants[i] is { Expected.Length: 0 } variant && (variant.Mir?.Records.Length ?? 0) == 0)
                    {
                        data.Add($"spec/{example.Name}/{i}");
                    }
                }
            }

            foreach (var name in SemanticSnapshotTest.CaseNames())
            {
                if (name == "library" || name.StartsWith("milestone/", StringComparison.Ordinal))
                {
                    data.Add(name);
                }
            }

            return data;
        }
    }

    // SPEC 7.2.3: a later default reads the slot its call prepared for an earlier parameter; a closure there reads its capture.
    [Fact]
    public void ParametersReadInLaterDefaultsAreThePreparedSlots()
    {
        var c = MinimalEmissionTest.Analyze("func run(k: i32, m: i32 = k + 1, action: (i32) -> i32 = func [k] (v) => v + k, other: (i32) -> i32 = func (v) => v + m) -> i32 => action(m) + other(k)\n" +
            "require run(1) == 6 else => $abort(\"run\")\n");
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var function = Reachable(c.Kotonoha).OfType<FunctionKoto>().Single(static x => x.Name == "run");
        var reads = Reachable(c.Kotonoha).Where(x => x is IdentifierNameKoto && HirTables.Op(x) == HirOp.Name && IsWithin(x, function)).Select(static x => HirTables.ResOf(x));

        // k in the default of m; v, the capture k; v, the capture m; then action, m, other and k in the body.
        Assert.Equal([HirRes.PreparedParam, HirRes.Param, HirRes.Capture, HirRes.Param, HirRes.Capture, HirRes.Param, HirRes.Param, HirRes.Param, HirRes.Param], reads);
    }

    // Plan 5.6.2: a call omitting a default evaluates its selected declaration's default, whose earlier parameters are prepared slots and
    // whose Types the call's substitution instantiates.
    [Fact]
    public void OmittedDefaultsAreTheirDeclarationsDefaults()
    {
        var c = MinimalEmissionTest.Analyze("func copy<T>(x: T) -> T\n    T is Copy\n    return x\nfunc f<T>(x: T, y: T = copy(x)) -> T\n    T is Copy\n    return y\n" +
            "require f(7) == 7 and f(true) else => $abort(\"call\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var f = Reachable(c.Kotonoha).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        var calls = Reachable(c.Kotonoha).OfType<InvocationKoto>().Select(x => CallPlan.Of(c.Binding, x)).Where(x => ReferenceEquals(x?.Target.Declaration, f)).ToArray();
        Assert.Equal([BoundType.I32, BoundType.Boolean], calls.Select(x => c.Types.Apply(DefaultDecl.Of(x!.DefaultArguments[0]).Parameter(1), c.Types.SubstOf(x)!).Type));
        var declaration = DefaultDecl.Of(calls[0]!.DefaultArguments[0]);
        Assert.Equal((f, 1, HirOp.Call), (declaration.Function, declaration.Index, HirTables.Op(declaration.Expression)));
        Assert.Same(declaration.Parameter(0), declaration.Parameter(1));
        Assert.Equal(HirRes.PreparedParam, HirTables.ResOf(((InvocationKoto)declaration.Expression).ArgumentNodes[0]));
    }

    // SPEC 17.4.2, 22.5.1: the macro owns the call and its message acquisition; its inner invocation is covered syntax.
    [Theory]
    [InlineData("$abort(\"body\")")]
    [InlineData("require false else => $abort(\"require\")")]
    [InlineData("func f(message: string = $abort(\"default\")) => ()\nf()")]
    [InlineData("$abort($abort(\"inner\"))")]
    public void AbortCallsArePublishedAtTheirMacros(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var macros = Reachable(c.Kotonoha).OfType<MacroKoto>().ToArray();
        Assert.NotEmpty(macros);
        foreach (var macro in macros)
        {
            var invocation = Assert.IsType<InvocationKoto>(macro.Operand);
            Assert.Equal((HirOp.Call, HirOp.Syntax), (HirTables.Op(macro), HirTables.Op(invocation)));
            Assert.Same(invocation.CallOf(), CallPlan.Of(c.Binding, macro));
            Assert.Null(CallPlan.Of(c.Binding, macro, 1));
            Assert.Equal(HirCompletion.Diverges, HirTables.CompletionOf(macro));
            Assert.Equal(HirCompletion.Unset, HirTables.CompletionOf(invocation));
            Assert.Equal(HirAcquire.Unset, HirTables.AdjustOf(invocation).Acquire);
            Assert.NotEqual(HirAcquire.Unset, HirTables.AdjustOf(invocation.ArgumentNodes[0]).Acquire);
        }
    }

    // A virtual or override body Binding bound is built, the conditional one too; the corpus has none.
    [Fact]
    public void VirtualBodiesArePublished()
    {
        var c = MinimalEmissionTest.Analyze(VirtualSource);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var functions = Reachable(c.Kotonoha).OfType<FunctionKoto>().Where(static x => x.IsVirtual || x.IsOverride).ToArray();
        Assert.Equal(7, functions.Length);
        Assert.All(functions, static x => Assert.Equal(HirOp.Body, HirTables.Op(x)));
    }

    // SPEC 6.3.3, 6.3.6, 14.2.1 (DECISIONS R7-M115 as R7-M364 amends it): a struct is published Body exactly where its Field initializers
    // are a layer body: an initializer published and no constructor, declared or synthesized, published with its body; MIR builds that
    // Layer body exactly there.
    [Theory]
    [InlineData("struct S\n    public let p: i32\n    public var n: i32 = 1\n", true)] // No constructor: p has no initializer.
    [InlineData("struct S\n    public var n: i32 = 1\n", false)] // The synthesized constructor places n.
    [InlineData("struct S\n    public var n: i32 = 1\n    public init() => ()\n", false)] // A declared one does.
    [InlineData("struct S\n    public var n: i32 = 1\n    public init()\n", true)] // Its Body is missing.
    [InlineData("struct S\n    public let p: i32\n", false)] // No initializer.
    [InlineData("struct Box<s/T, q/U>\n    var n: i32 = 1\n", false)] // Beyond the case bound: n's initializer is unpublished, and so is the synthesized constructor.
    public void AStructIsPublishedBodyWhereItsFieldInitializersAreALayer(string source, bool layer)
    {
        var c = MinimalEmissionTest.Analyze(source + "let zz = 1\n");
        var program = c.BuildMir();
        Assert.Equal(layer ? HirOp.Body : HirOp.Syntax, HirTables.Op(Reachable(c.Kotonoha).OfType<StructKoto>().Single()));
        Assert.Equal(layer, program.Bodies.ToArray().Any(static x => x.Key.Kind == MirBodyKind.Layer));
    }

    // SPEC 14.10: a return, an exit, a call of a Never function and a loop no exit leaves diverge, and so does an if or a match
    // whose every arm diverges; a loop an exit leaves completes.
    [Fact]
    public void CompletionFollowsTheNeverRule()
    {
        var c = MinimalEmissionTest.Analyze("func choose(c: bool) -> i32\n    if c\n        return 1\n    else\n        return 2\n" +
            "func pick(x: i32) -> i32\n    match x\n        0 => return 1\n        _ => $abort(\"pick\")\n" +
            "func spin() -> i32\n    var i: i32 = 0\n    loop\n        i = i + 1\n" +
            "func count() -> i32\n    var i: i32 = 0\n    loop\n        require i < 3 else => exit\n        i = i + 1\n    return i\n" +
            "require choose(true) == 1 and pick(0) == 1 and count() == 3 else => $abort(\"completion\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var nodes = Reachable(c.Kotonoha);
        var functions = nodes.OfType<FunctionKoto>().Where(static x => x.Name is "choose" or "pick" or "spin" or "count").ToDictionary(static x => x.Name);
        HirCompletion First<T>(string function)
            where T : Koto => HirTables.CompletionOf(nodes.OfType<T>().First(x => IsWithin(x, functions[function])));

        Assert.Equal(HirCompletion.Diverges, First<IfKoto>("choose"));
        Assert.Equal(HirCompletion.Diverges, First<JumpKoto>("choose"));
        Assert.Equal(HirCompletion.Diverges, First<MatchKoto>("pick"));
        Assert.Equal(HirCompletion.Diverges, First<MacroKoto>("pick"));
        Assert.Equal(HirCompletion.Diverges, First<LoopKoto>("spin"));
        Assert.Equal(HirCompletion.Completes, First<LoopKoto>("count"));
        Assert.Equal(HirCompletion.Diverges, First<JumpKoto>("count"));
        Assert.Equal(HirCompletion.Completes, First<RequireKoto>("count"));
    }

    // SPEC 7.2.3, 14.1: a default's transfers target only constructs inside it, so its completion is its own: a default that never
    // completes leaves the body of its function completing.
    [Theory]
    [InlineData("do => 1", true)]
    [InlineData("loop => exit 1", true)]
    [InlineData("label choice: do => exit to choice 1", true)]
    [InlineData("if true => 1 else => 2", true)]
    [InlineData("loop => continue", false)]
    public void ADefaultHasItsOwnCompletion(string expression, bool completes)
    {
        var c = MinimalEmissionTest.Analyze("func f(x: i32 = (" + expression + ")) => ()\nf(3)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var function = Reachable(c.Kotonoha).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        Assert.Equal(completes ? HirCompletion.Completes : HirCompletion.Diverges, HirTables.CompletionOf(function.Parameters[0].DefaultValue!));
        Assert.Equal(HirCompletion.Completes, HirTables.CompletionOf(function.ExpressionBody!));
    }

    // SPEC 14.7: a yield in a selection inside a match arm ends that selection, not the match.
    [Fact]
    public void AYieldInAMatchArmTargetsItsSelection()
    {
        var c = MinimalEmissionTest.Analyze("func f(x: bool) -> i32 => match x\n    true => (if x\n        yield 1\n    else\n        yield 2\n    )\n    false => 0");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var f = Reachable(c.Kotonoha).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        var jumps = Reachable(c.Kotonoha).Where(x => HirTables.Op(x) is HirOp.Jump or HirOp.Continue && IsWithin(x, f)).ToArray();
        Assert.Equal(2, jumps.Length);
        Assert.All(jumps, static x => Assert.IsType<IfKoto>(HirTables.PlanOf(Assert.IsType<YieldKoto>(x)).Plan));
    }

    // SPEC 14.5.2, 14.7: the jump binding writes a transfer's target row only when the transfer may go there; with no target (none
    // in scope, behind a defer or a default) or an unlabeled yield whose selection discards its result the row is null, and Binding
    // records row 9 or 10 at the jump, from which the MIR's jump is derived, with no record of its own (DECISIONS R5-M42).
    [Theory]
    [InlineData("loop\n    yield 1", "InvalidJumpTarget_Kd")]
    [InlineData("func f()\n    defer => return", "InvalidJumpTarget_Kd")]
    [InlineData("func f(x: i32 = (return 1)) => ()", "InvalidJumpTarget_Kd")]
    [InlineData("if true\n    yield 1", "UnlabeledYieldTarget_Kd")]
    public void AnInvalidTransferHasANullTargetRow(string source, string code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        HirTables.Publish(c);
        var jump = Assert.Single(Reachable(c.Kotonoha).OfType<JumpKoto>());
        Assert.True(HirTables.Op(jump) is HirOp.Jump or HirOp.Continue, MinimalEmissionTest.Describe(c));
        Assert.Null(HirTables.JumpTarget(jump));
        Assert.True(HoldsItsTarget(jump));
        Assert.Contains(CompilationTestHelper.BindingErrors(c), x => x.Code == code && x.Span == jump.Span);
        Assert.DoesNotContain(c.BuildMir().Records(MirRecordClass.Construction), x => x.Subject == SourceRef.Of(jump));
    }

    // SPEC 3.5.3, 13.4, 13.5.5: a comparison operand of Unit behind ref layers alone is read (ReferentRead); one below qualifying pair
    // layers is inspected through a shared borrow, at every depth Binding follows them, the eighth included (R8-S1e: the walk's
    // fallthrough there once left the ref layer, so the operand was read).
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(8, false)]
    public void AUnitOperandBelowPairLayersIsNotRead(int layers, bool read)
    {
        var type = "ref/() during o0";
        for (var k = 1; k <= layers; k++)
        {
            type = $"s/({type}) during o{k}";
        }

        var c = MinimalEmissionTest.Analyze($"func f<s/T>(value: {type}) -> bool\n    s is ref or uniq\n    return value == ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var comparison = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<BinaryKoto>().Single(static x => x.Akind == KotoKind.EqualsEquals);
        Assert.Equal(read ? HirAdaptation.ReferentRead : HirAdaptation.SharedBorrow, HirTables.AdjustOf(comparison.Left).Adaptation);
    }

    // SPEC 3.5, 10.2, 15.1.5, 15.1.6: a Copy Place is Copied, a stored exclusive reference Reborrowed, a Place a ref parameter takes
    // shared-borrowed in place, an @move operand moved, a Subject borrowed in place, and a value taken as a Temporary.
    [Fact]
    public void AdjustStatesTheRecordedOperations()
    {
        const string Source = "func read(p: ref/i32) -> i32 => p@follow\nfunc bump(target: uniq/i32) => target@follow += 1\nfunc count(text: string) -> i32 => 1\n" +
            "func twice(slot: uniq/i32)\n    bump(slot)\nfunc pick(value: Option<i32>) -> i32\n    match value\n        .Some(let inner) => return inner\n        .None => return 0\n" +
            "var number: i32 = 1\nlet owned = \"owned\"\ntwice(number@uniq)\nlet copied = number\n" +
            "require read(number) == 2 and count(owned@move) == 1 and copied == 2 and pick(.Some(5)) == 5 else => $abort(\"adjust\")\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var adjusted = Reachable(c.Kotonoha).Where(static x => HirTables.AdjustOf(x).Acquire != HirAcquire.Unset)
            .Select(x => $"{Source.Substring(x.Span.Start, x.Span.Length)} {HirTables.AdjustOf(x).Acquire}/{HirTables.AdjustOf(x).Adaptation}");
        // The require's condition operands and the abort message are Temporaries.
        string[] expected =
        [
            "p@follow Copy/None", "p None/None", "target@follow None/None", "target None/None", "1 Temporary/None", "1 Temporary/None",
            "slot Reborrow/None", "value None/SharedBorrow", "let inner None/SharedBorrow", "inner None/ReferentRead", "0 Temporary/None",
            "1 Temporary/None", "\"owned\" Temporary/None", "number@uniq Temporary/None", "number None/None", "number Copy/None",
            "read(number) == 2 and count(owned@move) == 1 and copied == 2 and pick(.Some(5)) == 5 Temporary/None",
            "read(number) == 2 and count(owned@move) == 1 and copied == 2 Temporary/None", "read(number) == 2 and count(owned@move) == 1 Temporary/None",
            "read(number) == 2 Temporary/None", "read(number) Temporary/None", "number None/SharedBorrow", "2 Temporary/None",
            "count(owned@move) == 1 Temporary/None", "count(owned@move) Temporary/None", "owned@move Temporary/None", "owned Move/None",
            "1 Temporary/None", "copied == 2 Temporary/None", "copied Copy/None", "2 Temporary/None", "pick(.Some(5)) == 5 Temporary/None",
            "pick(.Some(5)) Temporary/None", ".Some(5) Temporary/None", "5 Temporary/None", "5 Temporary/None",
            "\"adjust\" Temporary/None",
        ];
        Assert.Equal(expected, adjusted);
    }

    // SPEC 3.4.1, 14.2.2, 10.2 (PLAN G814-L): an adaptation recorded for a parenthesized operand, by an expected Type passed through the
    // parentheses to the operand (pl, pj, ps, g2) or by its consumer at the group (g1, g3, g4), is the group's one row (AdaptationRows),
    // which the consumer's Adjust reads: the Place is borrowed or read where it is, never acquired as a copy of the reference.
    [Theory]
    [InlineData("func k(c: bool, v: i32) -> i32\n    let s: ref/i32 = (v)\n    let z: i32 = s\n    return z\n", "None/SharedBorrow")]
    [InlineData("func k(c: bool, v: i32, w: i32) -> i32\n    let s: ref/i32 = if c => (v) else => w\n    let z: i32 = s\n    return z\n", "None/SharedBorrow")]
    [InlineData("func k(n: ref/i32) -> i32\n    let s: i32 = (n)\n    return s\n", "None/ReferentRead")]
    [InlineData("func neg(b: ref/bool) -> bool => not (b)\n", "None/ReferentRead")]
    [InlineData("func f(r: ref/i32) -> i32 => (r) + 1\n", "None/ReferentRead")]
    [InlineData("func e(s: ref/(ref/string during a), t: string) -> bool => (s) == t\n", "None/ReferenceRead")]
    [InlineData(ParenthesizedPoint + "func m(r: ref/(ref/Point during a)) -> i32 => (r).x\n", "None/ReferenceRead")]
    public void AGroupReadsTheAdaptationRecordedForItsOperand(string source, string adjust)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var group = HirTables.AdjustOf(Reachable(c.Kotonoha).OfType<ParenthesizedKoto>().Single());
        Assert.Equal(adjust, $"{group.Acquire}/{group.Adaptation}");
    }

    // SPEC 3.4.1, 10.2 (PLAN G2109): parentheses keep a Place at any nesting, so a stored `uniq` read at `ref/i64` takes the
    // shared-reference row in place, `(u)` and `((u))` as `u`: the recorded Reborrow's mode is the group's operand's, not that of the Type
    // a bare-Place group delivers (ChildAdjust).
    [Fact]
    public void AParenthesizedUniqPlaceIsReadInItsOwnMode()
    {
        const string Source = "func f(u: uniq/i64) -> i64\n    let r: ref/i64 = (u)\n    let s: ref/i64 = ((u))\n    let t: ref/i64 = u\n" +
            "    let z: i64 = r + s + t\n    return z\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var adjusts = new[] { "(u)", "((u))", "u" }.Select(x => Source.IndexOf("= " + x + "\n", StringComparison.Ordinal) + 2)
            .Select(start => Reachable(c.Kotonoha).Where(x => x.Span.Start == start).MaxBy(x => x.Span.Length)!)
            .Select(x => $"{Source.Substring(x.Span.Start, x.Span.Length)} {HirTables.AdjustOf(x).Acquire}/{HirTables.AdjustOf(x).Adaptation}");
        Assert.Equal(["(u) None/ReferenceRead", "((u)) None/ReferenceRead", "u None/ReferenceRead"], adjusts);
    }

    // The generated code of AGroupReadsTheAdaptationRecordedForItsOperand's consumer forms: each reads its operand's referent.
    [Fact]
    public void AGroupedReadGeneratesTheRecordedRead()
    {
        const string Source = ParenthesizedPoint + "func f(r: ref/i32) -> i32 => (r) + 1\nfunc neg(b: ref/bool) -> bool => not (b)\n" +
            "func e(s: ref/(ref/string during a), t: string) -> bool => (s) == t\nfunc m(r: ref/(ref/Point during a)) -> i32 => (r).x\n" +
            "let n: i32 = 4\nlet yes = true\nlet a = \"x\"\nlet ra = a@ref\nlet p = Point.init(7)\nlet rp = p@ref\n" +
            "require f(n@ref) == 5 and not neg(yes@ref) and e(ra@ref, \"x\") and m(rp@ref) == 7 else => $abort(\"groups\")\n";
        ScalarEmissionTest.EmitFixture("ParenthesizedRecordedReads", Source, string.Empty);
    }

    // SPEC 3.5, 8.14: a bare Place whose Type's Copy is unproven needs a Move, Binding's TransferRequired_Kd (R6-check H1, DECISIONS
    // BU-84), and a pair layer whose every admitted case Copies or Reborrows is acquired by case.
    [Fact]
    public void ABarePlaceIsAcquiredAsBindingDecides()
    {
        var c = MinimalEmissionTest.Analyze("func keep<T>(x: T) -> T\n    T is Owned\n    return x\nfunc pass<s/T>(value: s/T) -> s/T\n    s is owner or uniq\n    T is Copy\n" +
            "    return value\nrequire keep(1) == 1 else => $abort(\"bare\")\n");
        Assert.Equal([(DiagnosticCode.TransferRequired_Kd, "x")], c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
        HirTables.Publish(c);
        Assert.Equal(HirAcquire.ByCase, HirTables.AdjustOf(Reachable(c.Kotonoha).OfType<JumpKoto>().Last().Expression!).Acquire);
    }

    // SPEC 3.5, 3.5.1, 8.15.2 (R6-check (b2)): a pair layer's owner case acquires its target by SPEC 3.5's rows: a Copy target Copies, an
    // exclusive reference Reborrows unless a shared layer is on its path (the binder's own layers are owners there), a nested pair layer
    // acquires by its own cases; a target without a plan is SPEC 3.5's error there (TransferJudgmentTest, R6-check H1).
    [Theory]
    [InlineData("s/T", "value: s/T", "s is owner or uniq\n    T is Copy", "value", nameof(HirAcquire.ByCase))]
    [InlineData("s/T", "value: s/(uniq/i32 during a)", "s is owner or uniq", "value", nameof(HirAcquire.ByCase))]
    [InlineData("s/T", "value: s/(s/(uniq/i32 during a) during b)", "s is owner or ref", "value@follow", nameof(HirAcquire.ByCase))]
    [InlineData("t/U, s/T", "value: s/t/U", "s is owner or uniq\n    t is owner or uniq\n    U is Copy", "value", nameof(HirAcquire.ByCase))]
    public void APairLayersOwnerCaseAcquiresItsTargetByItsPlan(string generics, string parameters, string constraints, string place, string acquire)
    {
        var c = MinimalEmissionTest.Analyze($"func f<{generics}>({parameters}) -> ()\n    {constraints}\n    let local = {place}\n    _ = local@move\n");
        HirTables.Publish(c);
        var local = Reachable(c.Kotonoha).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "local");
        Assert.Equal(acquire, HirTables.AdjustOf(local.InitializerKoto!).Acquire.ToString());
    }

    // SPEC 13.5.6 (R6-check Q14 (b); DECISIONS R4-M142): a case adaptation's operand is used as the builder's Adapt reads it, a Place in
    // place and a value through a Temporary, never acquired by Move.
    [Fact]
    public void ACaseAdaptationUsesItsOperandInPlace()
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public let value: i32 = 9\nstruct Derived: Base\n    public init() => ()\n" +
            "func widen<s/T>(value: s/Derived) -> s/Base\n    s is object\n    return value@move@s/Base\n" +
            "func inspect<s/T>(value: s/Derived) -> i32\n    s is object\n    let view = value@objref/Base\n    return view.value\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var operands = Reachable(c.Kotonoha).OfType<ConversionKoto>().Where(static x => x.ToString()!.EndsWith("/Base", StringComparison.Ordinal))
            .Select(static x => $"{x.Left} {HirTables.AdjustOf(x.Left).Acquire}/{HirTables.AdjustOf(x.Left).Adaptation}");
        Assert.Equal(["value@move Temporary/None", "value None/None"], operands);
    }

    // SPEC 7.7.4, 12.4.1, 10.5.4 (G386; DECISIONS BU-83's rule E): an erasure is adjusted once, at the node Binding erased, whatever
    // groups enclose it: a named call's anonymous function or function group, also at a generic callee, a method or an initializer, as
    // its unparenthesized twin is; a Closure local's group, erased itself; a `let` initializer's group and a payload's.
    [Theory]
    [InlineData("return k(func [] (o) => 0)", "func [] (o) => 0")]
    [InlineData("return k((func [] (o) => 0))", "func [] (o) => 0")]
    [InlineData("return k(((func [] (o) => 0)))", "func [] (o) => 0")]
    [InlineData("return k((func [] (o: i32) => 0))", "func [] (o: i32) => 0")]
    [InlineData("return k0((func [] () => 0))", "func [] () => 0")]
    [InlineData("return gk(func [] (o: i32) => o, 1)", "func [] (o: i32) => o")]
    [InlineData("return gk((func [] (o: i32) => o), 1)", "func [] (o: i32) => o")]
    [InlineData("return k(g1)", "g1")]
    [InlineData("return k((g1))", "g1")]
    [InlineData("return k((gid))", "gid")]
    [InlineData("let b = Box.init()\n    return b.apply((func [] (o) => o))", "func [] (o) => o")]
    [InlineData("let h = Holder.init((func [] (o) => o))\n    return 0", "func [] (o) => o")]
    [InlineData("let c = func [] (o: i32) => 0\n    return k((c))", "(c)")]
    [InlineData("let f: (i32) -> i32 = (func [] (o) => 0)\n    return 0", "func [] (o) => 0")]
    [InlineData("let f: Option<(i32) -> i32> = .Some((func [] (o) => 0))\n    return 0", "func [] (o) => 0")]
    public void AnErasureIsAdjustedOnceAtTheNodeBindingErased(string body, string erased)
    {
        const string Callees = "func k(g: (i32) -> i32) -> i32 => 0\nfunc k0(g: () -> i32) -> i32 => 0\nfunc gk<T>(g: (T) -> T, x: T) -> T => x@move\n" +
            "func g1(o: i32) -> i32 => o\nfunc g1(o: bool) -> i32 => 0\nfunc gid<T>(o: T) -> T => o@move\n" +
            "struct Box\n    public var v: i32\n    public init() => self.v = 1\n    public func apply(self: ref/Self, g: (i32) -> i32) -> i32 => 0\n" +
            "struct Holder\n    public var v: i32\n    public init(g: (i32) -> i32) => self.v = 1\n";
        var source = Callees + "func run() -> i32\n    " + body + "\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var adjusted = Reachable(c.Kotonoha).Where(static x => HirTables.AdjustOf(x).Adaptation == HirAdaptation.Erasure)
            .Select(x => source.Substring(x.Span.Start, x.Span.Length));
        var recorded = Reachable(c.Kotonoha).Where(static x => HirTables.ErasedType(x) is not null).Select(x => source.Substring(x.Span.Start, x.Span.Length));
        Assert.Equal([erased], adjusted);
        Assert.Equal([erased], recorded);
    }

    // SPEC 3.4.3, 4.7.1, 15.1.3, 15.1.6: a Field through two reference layers follows both, a literal fixed-array position is a
    // ConstIndex and a runtime one an Index, a user index designates the referent of its selected call's reference, which an update through its Field takes by indexUniq
    // (its receiver borrowed exclusively) and a read by index, and a borrowed Case payload is its Downcast.
    [Fact]
    public void PlaceShapeStatesThePlaceForms()
    {
        const string Source = "struct Point\n    public var x: i32\n    public init(x: i32) => self.x = x\n" +
            "struct Pair<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    var first: T\n    var second: T\n" +
            "    public init(first: T, second: T)\n        self.first = first@move\n        self.second = second@move\n" +
            "    public func index(self, key: ref/isize) -> ref/T during self => self.first@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self => self.first@uniq\n" +
            "func through(p: ref/(ref/Point during a)) -> i32 => p.x\nfunc pick(value: Option<Point>) -> i32\n    match value\n        .Some(let inner) => return inner.x\n        .None => return 0\n" +
            "var pts = Pair<Point>.init(Point.init(1), Point.init(2))\npts[0].x = 5\nlet fixed: [3 of i32] = [1, 2, 3]\nlet i: isize = 2\nlet p = Point.init(3)\nlet r = p@ref\n" +
            "require through(r@ref) == 3 and pick(.Some(Point.init(4))) == 4 and pts[1].x == 5 and fixed[1] + (fixed)[i] == 5 else => $abort(\"place\")\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var start = Source.IndexOf("func through", StringComparison.Ordinal);
        var places = Reachable(c.Kotonoha).Where(x => x.Span.Start >= start && HirTables.PlaceOf(x).Kind is not (HirPlaceKind.Unset or HirPlaceKind.Value))
            .Select(x => $"{Source.Substring(x.Span.Start, x.Span.Length)} {HirTables.PlaceOf(x).Kind}+{HirTables.PlaceOf(x).Layers} {HirTables.AdjustOf(x).Adaptation}");
        // A Field's receiver keeps the access Binding recorded for it (SPEC 3.4.3: one reference through its layers, a shared access of a
        // user index's element); its layers are followed from its own Type.
        string[] expected =
        [
            "p.x Field+0 None", "p Local+2 ReferenceRead", "value Local+0 SharedBorrow", "let inner Downcast+0 SharedBorrow", "inner.x Field+0 None",
            "inner Local+1 None", "pts[0].x Field+0 None", "pts[0] CallResult+0 SharedBorrow", "pts Local+0 ExclusiveBorrow", "p Local+0 None",
            "r Local+0 None", "pts[1].x Field+0 None", "pts[1] CallResult+0 SharedBorrow", "pts Local+0 SharedBorrow", "fixed[1] ConstIndex+0 None",
            "fixed Local+0 None", "(fixed)[i] Index+0 None", "(fixed) Local+0 None", "fixed Local+0 None", "i Local+0 None",
        ];
        Assert.Equal(expected, places);
    }

    // SPEC 3.2, 15.1.3 (Q8 package §3.5 V2): a Tuple element and a fixed-array element at a literal position keep their position on their
    // own plan row (Folded), at which the builder projects; a stored Field keeps none.
    [Fact]
    public void ElementPositionsAreOnTheirOwnRows()
    {
        const string Source = "struct Point\n    public var x: i32\n    public init(x: i32) => self.x = x\n" +
            "let t = (1, 3)\nlet fixed: [3 of i32] = [1, 2, 3]\nlet p = Point.init(3)\nrequire t.1 + fixed[2] + p.x + t.0 == 10 else => $abort(\"rows\")\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var start = Source.IndexOf("require", StringComparison.Ordinal);
        var rows = Reachable(c.Kotonoha).Where(x => x.Span.Start >= start && HirTables.PlaceOf(x).Kind is HirPlaceKind.Field or HirPlaceKind.ConstIndex)
            .Select(x => $"{Source.Substring(x.Span.Start, x.Span.Length)} {HirTables.PlanOf(x).Folded?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        Assert.Equal(["t.1 1", "fixed[2] 2", "p.x -", "t.0 0"], rows);
    }

    // SPEC 3.1, 13.5.4 (G620): an Integer constant has one encoding on its own plan row (Folded), its Type's N-bit sign-extended payload,
    // whether a literal or a folded conversion spells it.
    [Theory]
    [InlineData("let a: u8 = 255", "255", "-1")]
    [InlineData("let a = (-1)@wrap<u8>", "(-1)@wrap<u8>", "-1")]
    [InlineData("let a: u64 = 18446744073709551615", "18446744073709551615", "-1")]
    [InlineData("let a: Wrapping<u16> = 65535", "65535", "-1")]
    [InlineData("let a: i8 = -128", "-128", "-128")]
    [InlineData("let a: u8 = 127", "127", "127")]
    public void AnIntegerConstantIsItsSignExtendedPayload(string source, string spelling, string folded)
    {
        var c = MinimalEmissionTest.Analyze(source + "\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var node = Reachable(c.Kotonoha).First(x => source.Substring(x.Span.Start, x.Span.Length) == spelling && HirTables.PlanOf(x).Folded is not null);
        Assert.Equal(folded, HirTables.PlanOf(node).Folded!.Value.ToString(CultureInfo.InvariantCulture));
    }

    // SPEC 4.7.1, 11.6, 13.4, SPEC 22.7: a Property update names its getter and its setter, which takes the computed value; a user
    // index its selected index or indexUniq call, a view its element or slice call; a key resolution reads the evaluated receiver's length;
    // an interpolation passed directly to writeLine is marked; a ResolvedRange loop names its entry and step (SPEC 4.6.4, 14.6.2).
    [Fact]
    public void ExpansionPlansNameTheirCalls()
    {
        const string Source = "struct Pair<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    var first: T\n    var second: T\n" +
            "    public init(first: T, second: T)\n        self.first = first@move\n        self.second = second@move\n" +
            "    public func index(self, key: ref/isize) -> ref/T during self => self.first@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self => self.first@uniq\n" + CopyPropertyEmissionTest.Meter +
            "var m = Meter.init()\nm.level += 1\nm.doubled -= 2\nvar pts = Pair<i32>.init(1, 2)\npts[0] += 5\nvar values: [2 of i32] = [1, 2]\nvar view = values.sliceUniq()\n" +
            "view[0] = 7\nlet range = (0..2).resolve(2)\nlet tail = ^1\nvar total: isize = 0\nfor i in values.indices\n    total += i\n" +
            "Console.writeLine(\"n=\\(total)\")\nlet text = \"\\(pts[1])\"\n" +
            "require m.level == 4 and view[range][1] == 2 and values[tail] == 2 and text == \"6\" else => $abort(\"expansion\")\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var start = Source.IndexOf("var m = ", StringComparison.Ordinal);
        // Max(First, Second) is the prepared position only while an interpolation's ExpansionPlan has no First (C3 publishes 0 on its calls); giving it one moves this golden and SemanticSnapshotTest's.
        var plans = Reachable(c.Kotonoha).Where(x => x.Span.Start >= start && ExpansionPlan.Of(c.Binding, x) is not null).Select(x => (Node: x, Plan: ExpansionPlan.Of(c.Binding, x)!.Value))
            .Select(x => $"{Source.Substring(x.Node.Span.Start, x.Node.Span.Length)} {x.Plan.Kind} {x.Plan.First?.Target.Name}/{x.Plan.Second?.Target.Name} {Math.Max(x.Plan.First?.Prepared ?? -1, x.Plan.Second?.Prepared ?? -1)} {x.Plan.Direct}");
        string[] expected =
        [
            "m.level += 1 CompoundAssign level.Get/level.Set 0 False", "m.doubled -= 2 CompoundAssign doubled.Get/doubled.Set 0 False", "pts[0] += 5 CompoundAssign / -1 False",
            "pts[0] Index /indexUniq -1 False", "view[0] Index /indexPositionUniq -1 False", "for i in values.indices\n    total += i Iteration / -1 False",
            "total += i CompoundAssign / -1 False", "\"n=\\(total)\" Format / -1 True", "\"\\(pts[1])\" Format / -1 False", "pts[1] Index /index -1 False",
            "view[range][1] Index / -1 False", "view[range] Index /slice -1 False", "values[tail] Index resolved/ 1 False",
        ];
        Assert.Equal(expected, plans);
        var loop = Reachable(c.Kotonoha).OfType<ForKoto>().Single();
        Assert.NotNull(BoundMatch.Of(c.Binding, loop));
        Assert.Equal(("intoIterator", "next"), (CallPlan.Of(c.Binding, loop)!.Target.Name, CallPlan.Of(c.Binding, loop, 1)!.Target.Name));
    }

    // SPEC 4.6.4, 14.6.2: a ResolvedRange Subject's mode selects its entry, as every Iterable's: a Shared Subject (a Place, a
    // ref/ResolvedRange value) calls iterate and an Exclusive one (`r@uniq`, a uniq/ResolvedRange value) iterateUniq. The Subject is
    // acquired as SPEC 15.1.6 states (a Place borrowed in place, an `@uniq` value as it is, a stored reference Reborrowed in its own
    // mode: a ref/ copied, a uniq/ Reborrowed) and the entry's receiver by reference-path selection (SPEC 3.4.3), so a stored
    // reference's referent is not read first. Each row: the entry, the step, whether the Subject reads its referent, its Adjust.
    [Theory]
    [InlineData("let r = (0..2).resolve(2)\nfor i in r\n    total += i\n", "iterate next False None/SharedBorrow")]
    [InlineData("var r = (0..2).resolve(2)\nfor i in r@uniq\n    total += i\n", "iterateUniq next False Temporary/None")]
    [InlineData("let r = (0..2).resolve(2)\nlet w = r@ref\nfor i in w\n    total += i\n", "iterate next False Copy/None")]
    [InlineData("var r = (0..2).resolve(2)\nlet u = r@uniq\nfor i in u\n    total += i\n", "iterateUniq next False Reborrow/None")]
    public void AResolvedRangeSubjectsModeSelectsItsEntry(string body, string expected)
    {
        var c = MinimalEmissionTest.Analyze("var total: isize = 0\n" + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var loop = Reachable(c.Kotonoha).OfType<ForKoto>().Single();
        var subject = HirTables.AdjustOf(loop.Iterable);
        Assert.Equal(expected, $"{CallPlan.Of(c.Binding, loop)?.Target.Name} {CallPlan.Of(c.Binding, loop, 1)?.Target.Name} {c.Binding.ReadsReferent(loop.Iterable)} {subject.Acquire}/{subject.Adaptation}");
        Assert.NotNull(BoundMatch.Of(c.Binding, loop));
    }

    // SPEC 4.7.1, 4.7.2, 5.2, 7.3, 10.2, 13.5.5, 15.6.2 (DECISIONS BU-8): a user index whose element Place's use needs write or exclusive
    // capability selects indexUniq: a write, an update or an exclusive borrow through a follow of the stored reference, an exclusive
    // Reborrow of it (an argument, a bare acquisition, a Subject) and an exclusive receiver of a method or a setter, by its parameter Type
    // also through an object handle's payload, and below another element; a read, a shared borrow, a shared receiver (a base's
    // included), a getter and a raw pointer's pointee or element select index, and an rc payload offers no exclusive receiver. An
    // exclusive receiver over Binding's in-place read states its own borrow. A discarded element (SPEC 14.2.2) is a bare acquisition: a
    // stored exclusive reference's Reborrow selects indexUniq through the discard row's claim (PLAN G426) in every Discard Context, in
    // groups, below a Field and by a pair layer's exclusive case; a Copy element selects index. A raw address of an element is a read
    // (SPEC 4.7.1 step 3, 5.4; the owner's O-445 (A)): it selects index on a `var` receiver as on a `let` one, and the pointer has the
    // selected reference's shared authority (SPEC 5.2.1 (3)).
    [Fact]
    public void AnExclusiveUseOfTheElementSelectsIndexUniq()
    {
        const string Source = """
            struct Point
                public var x: i32 = 0
                public init() => ()
                public func mutate(self: uniq/Self) => self.x = 7
                public func look(self) -> i32 => self.x
            struct Meter
                public var raw: i32 = 2
                public computed doubled: i32
                    get() -> i32 => self.raw * 2
                    set(value: i32) -> () => self.raw = value / 2
                public init() => ()
                public func bump(self: uniq/Self) => self.raw += 1
                public func level(self) -> i32 => self.raw
            open struct Base
                public var b: i32 = 0
                public init() => ()
                public func peek(self) -> i32 => self.b
            struct Derived : Base
                public var d: i32 = 0
                public init() => ()
            struct Pair<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                var second: T
                public init(first: T, second: T)
                    self.first = first@move
                    self.second = second@move
                public func index(self, key: ref/isize) -> ref/T during self => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self => self.first@uniq
            func change(value: uniq/i32) => value@follow = 99
            func write(value: uniq/i32 during a)
                var entries: Dictionary<i32, uniq/i32 during a> = [1: value@move]
                entries[1]@follow = 99
                entries[1]@follow += 1
                let child = entries[1]@follow@uniq
                child@follow = 3
            func reborrow(value: uniq/i32 during a)
                var entries: Dictionary<i32, uniq/i32 during a> = [1: value@move]
                change(entries[1])
                let c = entries[1]
                c@follow = 4
                match entries[1]
                    let r => r@follow = 5
            func receivers(value: uniq/Meter during a)
                var entries: Dictionary<i32, uniq/Meter during a> = [1: value@move]
                entries[1].bump()
                var pts = Pair<Point>.init(Point.init(), Point.init())
                pts[0].mutate()
                require pts[1].look() == 0 else => $abort("look")
                var meters = Pair<Meter>.init(Meter.init(), Meter.init())
                meters[0].doubled = 8
                meters[1].doubled += 2
                let d = meters[1].doubled
                var grid = Pair<Pair<Point>>.init(Pair<Point>.init(Point.init(), Point.init()), Pair<Point>.init(Point.init(), Point.init()))
                grid[0][1].mutate()
                var outer = Pair<Array<Point>>.init([Point.init()], [Point.init()])
                let i: isize = 0
                outer[0][i].mutate()
            func handles(value: objuniq/Meter during a)
                var objs = Pair<obj/Meter>.init(Meter.init()@obj, Meter.init()@obj)
                objs[0].bump()
                var entries: Dictionary<i32, objuniq/Meter during a> = [1: value@move]
                entries[1].bump()
                var rcs = Pair<rc/Meter>.init(Meter.init()@rc, Meter.init()@rc)
                require rcs[0].level() == 2 else => $abort("rc")
                var ds = Pair<Derived>.init(Derived.init(), Derived.init())
                require ds[1].peek() == 0 else => $abort("base")
            func reads(value: uniq/i32 during a)
                var entries: Dictionary<i32, uniq/i32 during a> = [1: value@move]
                let r: i32 = entries[1]@follow
                let s = entries[1]@follow@ref
                let slot = entries[1]@uniq
                slot@follow@follow = 6
            func pointers()
                let p: raw/i32 = Raw.allocate(1)
                unsafe => Raw.initialize(p, 1)
                var ptrs = Pair<raw/i32>.init(p, p)
                unsafe => *ptrs[0] = 5
                unsafe => ptrs[1][0] = 6
                var two = Pair<i32>.init(1, 2)
                let q = two[0]@raw
                let fixed = Pair<i32>.init(1, 2)
                let r = fixed[0]@raw
            struct Shelf {a}
                public var d: Dictionary<i32, uniq/i32 during a>
            struct Link {a}
                public var link: uniq/i32 during a
            func discards(value: uniq/i32 during a, d: uniq/Dictionary<i32, uniq/i32 during a>, e: uniq/(Dictionary<i32, uniq/i32 during b>) during s, c: bool)
                var entries: Dictionary<i32, uniq/i32 during a> = [1: value@move]
                entries[1]
                (entries[1])
                d[1]
                (d[1])
                e[1]
                (e[1])
                if c => d[1]
                do
                    d[1]
                match c
                    true => d[1]
                    false => ()
                ((d[1]))
            func parts(shelf: uniq/(Shelf during a) during s, links: uniq/Dictionary<i32, Link during a>, pair: uniq/(Pair<uniq/i32 during a>) during s)
                shelf.d[1]
                links[1].link
                pair[0]
                (pair[0])
            func cases<s/T>(d: uniq/Dictionary<i32, s/T during a>)
                s is uniq
                d[1]
            func copies(d: uniq/Dictionary<i32, i32>, ints: uniq/Pair<i32>)
                d[1]
                ints[0]

            """;
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var start = Source.IndexOf("func write", StringComparison.Ordinal);
        var selections = Reachable(c.Kotonoha).Where(x => x is IndexKoto && x.Span.Start >= start && ExpansionPlan.Of(c.Binding, x)?.Second is not null)
            .Select(x => $"{Line(x.Span.Start)} {ExpansionPlan.Of(c.Binding, x)!.Value.Second!.Target.Name}");
        string[] expected =
        [
            "entries[1]@follow = 99 indexUniq", "entries[1]@follow += 1 indexUniq", "let child = entries[1]@follow@uniq indexUniq", "change(entries[1]) indexUniq",
            "let c = entries[1] indexUniq", "match entries[1] indexUniq", "entries[1].bump() indexUniq", "pts[0].mutate() indexUniq",
            "require pts[1].look() == 0 else => $abort(\"look\") index", "meters[0].doubled = 8 indexUniq", "meters[1].doubled += 2 indexUniq",
            "let d = meters[1].doubled index", "grid[0][1].mutate() indexUniq", "grid[0][1].mutate() indexUniq", "outer[0][i].mutate() indexUniq",
            "objs[0].bump() indexUniq", "entries[1].bump() indexUniq", "require rcs[0].level() == 2 else => $abort(\"rc\") index",
            "require ds[1].peek() == 0 else => $abort(\"base\") index", "let r: i32 = entries[1]@follow index", "let s = entries[1]@follow@ref index",
            "let slot = entries[1]@uniq indexUniq", "unsafe => *ptrs[0] = 5 index", "unsafe => ptrs[1][0] = 6 index",
            "let q = two[0]@raw index", "let r = fixed[0]@raw index",
            "entries[1] indexUniq", "(entries[1]) indexUniq", "d[1] indexUniq", "(d[1]) indexUniq", "e[1] indexUniq", "(e[1]) indexUniq",
            "if c => d[1] indexUniq", "d[1] indexUniq", "true => d[1] indexUniq", "((d[1])) indexUniq", "shelf.d[1] indexUniq",
            "links[1].link indexUniq", "pair[0] indexUniq", "(pair[0]) indexUniq", "d[1] indexUniq", "d[1] index", "ints[0] index",
        ];
        Assert.Equal(expected, selections);
        var receiver = Reachable(c.Kotonoha).Single(x => x is IndexKoto && Line(x.Span.Start) == "pts[0].mutate()");
        Assert.Equal(new HirAdjust(HirAcquire.None, HirAdaptation.ExclusiveBorrow, ExclusiveMode: true), HirTables.AdjustOf(receiver));
        var shared = MinimalEmissionTest.Analyze(
            Source.Replace("require rcs[0].level() == 2 else => $abort(\"rc\")", "rcs[0].bump()", StringComparison.Ordinal));
        var issue = Assert.Single(shared.Binding.Issues);
        // R7-M171, Q13 (recode): was NoApplicableOverload_Kd
        Assert.Equal("rcs[0].bump() SharedPathAccess_Kd", $"{issue.Node} {issue.Code}");

        static string Line(int offset) => Source[(Source.LastIndexOf('\n', offset) + 1)..Source.IndexOf('\n', offset)].Trim();
    }

    // SPEC 3.4.3, 7.3.3, 9.6.1, 10.2, 13.5.5 (PLAN G147 (2)): a row an operation gives states its target's mode, whatever its adaptation
    // (DECISIONS BU-8): a handle's payload, a base and one reference through layers, whatever the layers offer (a recorded read of
    // exclusive layers at a shared receiver), and a Reborrow. A compound update's getter and setter differ by that mode alone, which the
    // plan row keeps. A use in place forms no reference: a Field's receiver, an inherited stored Field's
    // StorageProjection included (SPEC 9.6.1), states no mode, in a read or a write, and the use's capability reaches what it selects
    // through (ExclusiveUse: the user index below, whose element keeps Binding's recorded read). An exclusive base receiver is still Unsupported_Kd
    // (InheritedReceiverBindingTest.ProjectedCallsProveSharedReceiversAndRetainExclusiveObligations).
    [Fact]
    public void AdaptationsStateTheirModes()
    {
        const string Source = """
            struct Meter
                public var n: i32 = 0
                public computed doubled: i32
                    get() -> i32 => self.n * 2
                    set(self: uniq/Self, value: i32) -> () => self.n = value / 2
                public init() => ()
                public func look(self) -> i32 => self.n
                public func bump(self: uniq/Self) => self.n += 1
            open struct Base
                public var item: i32 = 0
                public init() => ()
                public func peek(self) -> i32 => self.item
            struct Derived : Base
                public init() => ()
            struct One<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                public init(first: T) => self.first = first@move
                public func index(self, key: ref/isize) -> ref/T during self => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self => self.first@uniq
            func payloads() -> i32
                var handle = Meter.init()@obj
                handle.bump()
                return handle.look()
            func layers(shared: ref/(ref/Meter during a) during b, exclusive: uniq/(uniq/Meter during a) during b) -> i32
                exclusive.bump()
                exclusive.n = shared.look()
                let r: ref/Meter = shared
                return exclusive.look() + exclusive.n + r.n
            func bases(d: uniq/Derived) -> i32
                d.item = 2
                return d.peek() + d.item
            func stored(pairs: uniq/(One<Derived>) during s) -> i32
                pairs[0].item = 3
                return pairs[1].item
            func updates(exclusive: uniq/(uniq/Meter during a) during b)
                exclusive.doubled += 1
            func change(value: uniq/Meter) => value.bump()
            func reborrows(value: uniq/Meter) => change(value)

            """;
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var start = Source.IndexOf("func payloads", StringComparison.Ordinal);
        string[] names = ["handle", "shared", "exclusive", "d", "pairs[0]", "pairs[1]"];
        var adjusted = Reachable(c.Kotonoha).Where(x => x.Span.Start >= start && names.Contains(Text(x)) && HirTables.AdjustOf(x).Adaptation != HirAdaptation.None)
            .Select(x => $"{Line(x.Span.Start)}: {Text(x)} {HirTables.AdjustOf(x).Adaptation} {HirTables.AdjustOf(x).ExclusiveMode}");
        string[] expected =
        [
            "handle.bump(): handle PayloadProjection True", "return handle.look(): handle PayloadProjection False",
            "exclusive.bump(): exclusive ReferenceRead True", "exclusive.n = shared.look(): exclusive ReferenceRead False",
            "exclusive.n = shared.look(): shared ReferenceRead False", "let r: ref/Meter = shared: shared ReferenceRead False",
            "return exclusive.look() + exclusive.n + r.n: exclusive ReferenceRead False", "return exclusive.look() + exclusive.n + r.n: exclusive ReferenceRead False",
            "d.item = 2: d StorageProjection False", "return d.peek() + d.item: d BaseBorrow False", "return d.peek() + d.item: d StorageProjection False",
            "pairs[0].item = 3: pairs[0] SharedBorrow False", "return pairs[1].item: pairs[1] SharedBorrow False",
            "exclusive.doubled += 1: exclusive ReferenceRead True",
        ];
        Assert.Equal(expected, adjusted);
        var updated = Reachable(c.Kotonoha).Single(x => Text(x) == "exclusive" && Line(x.Span.Start) == "exclusive.doubled += 1");
        Assert.Equal(new HirAdjust(HirAcquire.None, HirAdaptation.ReferenceRead), HirTables.PlanOf(updated).Adjust);
        var reborrowed = Reachable(c.Kotonoha).Single(x => Text(x) == "value" && Line(x.Span.Start) == "func reborrows(value: uniq/Meter) => change(value)" && x.Span.Start > Source.IndexOf("change(value)", StringComparison.Ordinal));
        Assert.Equal(new HirAdjust(HirAcquire.Reborrow, HirAdaptation.None, ExclusiveMode: true), HirTables.AdjustOf(reborrowed));
        var selections = Reachable(c.Kotonoha).Where(x => x is IndexKoto && x.Span.Start >= start).Select(x => ExpansionPlan.Of(c.Binding, x)!.Value.Second!.Target.Name);
        Assert.Equal(["indexUniq", "index"], selections);

        static string Text(Koto node) => Source.Substring(node.Span.Start, node.Span.Length);

        static string Line(int offset) => Source[(Source.LastIndexOf('\n', offset) + 1)..Source.IndexOf('\n', offset)].Trim();
    }

    // SPEC 3.4.3, 4.7.1, 7.3, 15.1.6 (PLAN G147 (2b)): a part below an element storing reference layers is a Place reached through those
    // layers, as below a local of the element's Type: a receiver borrows it in place in the receiver's mode, and a Subject or a compared
    // operand (SPEC 13.4) in place. A compared element storing two or more layers above `string` (an Array's, a Dictionary's) is read
    // once, through its layers (G147 ruling 60: its element read and its layers' read were both formed).
    [Fact]
    public void APartBelowAStoredReferenceIsAPlace()
    {
        const string Source = """
            struct Inner
                public var x: i32 = 0
                public var name: string = ""
                public init() => ()
                public func mutate(self: uniq/Self) => self.x = 7
                public func look(self) -> i32 => self.x
            struct Point
                public var inner: Inner = Inner.init()
                public var opt: Option<string> = .None
                public var name: string = ""
                public init() => ()
                public func bump(self: uniq/Self) => self.inner.x += 1
            func parts(value: uniq/Point during a) -> i32
                var entries: Dictionary<i32, uniq/Point during a> = [1: value@move]
                entries[1].inner.mutate()
                entries[1].bump()
                match entries[1].opt
                    .Some(let s) => return 0
                    .None => return entries[1].inner.look()
            func layers(value: uniq/(uniq/Point during a) during b)
                var entries: Dictionary<i32, uniq/(uniq/Point during a) during b> = [1: value@move]
                entries[1].inner.mutate()
            func tuples(value: uniq/(Inner, i32) during a)
                var entries: Dictionary<i32, uniq/(Inner, i32) during a> = [1: value@move]
                entries[1].0.mutate()
            func local(p: uniq/Point) => p.inner.mutate()
            func compared(value: uniq/Point during a) -> bool
                var entries: Dictionary<i32, uniq/Point during a> = [1: value@move]
                return entries[1].name == "a" and entries[1].inner.name == "b"
            func pairs(value: uniq/(string, i32) during a) -> bool
                var entries: Dictionary<i32, uniq/(string, i32) during a> = [1: value@move]
                return entries[1].0 == "a"
            func shared(value: ref/Point during a) -> bool
                var entries: Dictionary<i32, ref/Point during a> = [1: value]
                return entries[1].name == "a"
            func layered(value: uniq/(uniq/string during a) during b) -> bool
                var rows: Array<uniq/(uniq/string during a) during b> = [value@move]
                return rows[0] == "b"
            func keyed(value: uniq/(uniq/string during a) during b) -> bool
                var named: Dictionary<i32, uniq/(uniq/string during a) during b> = [1: value@move]
                return named[1] == "b"

            """;
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        string[] parts = ["entries[1].inner", "entries[1].opt", "entries[1].0", "p.inner", "entries[1].name", "entries[1].inner.name", "rows[0]", "named[1]"];
        var adjusted = Reachable(c.Kotonoha).Where(x => x.Span.Start >= Source.IndexOf("func parts", StringComparison.Ordinal) && parts.Contains(Text(x)))
            .Select(x => $"{Line(x.Span.Start)}: {Text(x)} {HirTables.AdjustOf(x).Acquire}/{HirTables.AdjustOf(x).Adaptation}");
        string[] expected =
        [
            "entries[1].inner.mutate(): entries[1].inner None/ExclusiveBorrow", "match entries[1].opt: entries[1].opt None/SharedBorrow",
            ".None => return entries[1].inner.look(): entries[1].inner None/SharedBorrow", "entries[1].inner.mutate(): entries[1].inner None/ExclusiveBorrow",
            "entries[1].0.mutate(): entries[1].0 None/ExclusiveBorrow", "func local(p: uniq/Point) => p.inner.mutate(): p.inner None/ExclusiveBorrow",
            "return entries[1].name == \"a\" and entries[1].inner.name == \"b\": entries[1].name None/SharedBorrow",
            "return entries[1].name == \"a\" and entries[1].inner.name == \"b\": entries[1].inner.name None/SharedBorrow",
            "return entries[1].name == \"a\" and entries[1].inner.name == \"b\": entries[1].inner None/SharedBorrow",
            "return entries[1].0 == \"a\": entries[1].0 None/SharedBorrow", "return entries[1].name == \"a\": entries[1].name None/SharedBorrow",
            "return rows[0] == \"b\": rows[0] None/ReferenceRead", "return named[1] == \"b\": named[1] None/ReferenceRead",
        ];
        Assert.Equal(expected, adjusted);
        var element = Reachable(c.Kotonoha).Single(x => Text(x) == "entries[1]" && Line(x.Span.Start) == "entries[1].bump()");
        Assert.Equal(new HirAdjust(HirAcquire.Reborrow, HirAdaptation.None, ExclusiveMode: true), HirTables.AdjustOf(element)); // SPEC 3.4.3: the stored uniq/Point.

        static string Text(Koto node) => Source.Substring(node.Span.Start, node.Span.Length);

        static string Line(int offset) => Source[(Source.LastIndexOf('\n', offset) + 1)..Source.IndexOf('\n', offset)].Trim();
    }

    // SPEC 4.7, 4.9.5, 6.3.6, 11.3: an accessor's executing function takes its receiver and its input (a static setter only its input),
    // an implicit constructor of a derived structure initializes its Fields and calls the base constructor its omitted base clause selects,
    // and each sequence metadata member is published with its form.
    [Fact]
    public void AccessorsConstructorsAndBuiltinFormsArePublished()
    {
        const string Source = "open struct Counter\n    protected var count: i32 = 0\n    protected init() => ()\nstruct Tally : Counter\n    var extra: i32 = 1\n" +
            "group Api\n    public computed item: i32\n        get() -> i32 => 1\n        set(value: i32) -> ()\n            _ = value\n" + CopyPropertyEmissionTest.Meter +
            "let tally = Tally.init()\nApi.item = 5\nvar meter = Meter.init()\nmeter.level = Api.item\nvar values: Array<i32> = [1, 2, 3]\nlet empty = values.isEmpty\n" +
            "let capacity = values.capacity\nlet span = values[0..2]\nvar total: isize = 0\nfor i in values.indices\n    total += i\nConsole.writeLine(\"n=\\(capacity)\")\n" +
            "let some: Option<i32> = .Some(5)\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        Assert.Empty(Problems(c, c.Kotonoha));
        var nodes = Reachable(c.Kotonoha);
        var accessors = nodes.OfType<PropertyAccessorKoto>().Where(static x => HirTables.Op(x) == HirOp.Body).Select(x => CallPlan.Accessor(c.Binding, x))
            .Select(x => x.Name + ":" + string.Join(',', ((FunctionKoto)x.Declaration).Parameters.Select((_, i) => CallPlan.Parameter(c.Binding, x, i)!.Name)));
        Assert.Equal(["item.Get:", "item.Set:value", "level.Get:self", "level.Set:self,value", "doubled.Get:self", "doubled.Set:self,value"], accessors);
        var tally = nodes.OfType<FunctionKoto>().Single(static x => x.IsImplicitConstructor);
        Assert.Equal(("Counter", 1), (CallPlan.Of(c.Binding, tally.BaseInitializer!)!.Target.Scope.Owner.SymbolOf()!.Name, AdtDef.Count(AdtDef.ReceiverType(c.Binding, tally)!)));
        Assert.Equal(HirOp.Literal, HirTables.Op(AdtDef.Field(AdtDef.ReceiverType(c.Binding, tally)!, 0).InitializerKoto!));
        BuiltinForm[] forms = [BuiltinForm.IsEmpty, BuiltinForm.Capacity, BuiltinForm.Indices];
        Assert.Equal(forms, nodes.Select(static x => Binding.FormOf(x)).Where(static x => x != BuiltinForm.None));
        Assert.Equal("Some", BoundEnumConstruction.Of(c.Binding, nodes.OfType<InvocationKoto>().Last())!.Case.Symbol.Name);
    }

    // SPEC 23.1.2 (DECISIONS R5-M63, Z16): a closure whose definition Binding completed keeps its parts as a Closure wherever its creation
    // stands: inside a parent Binding rejects for its own reason (a let whose Type annotation fails, which keeps its initializer, the
    // creation, in place since Z16), or the kept operand of a failed Index, whose creation is evaluated there (a Closure, in place); a
    // closure whose capture entry failed is bound (DECISIONS R7-M150): its creation, without a Type, is an Error, and its body is
    // published. An inferred result over the call's own storage keeps the Closure's Type, and its returned value is built, the `return` statement as a Jump or the expression body as a Borrow: A5's row judges it
    // (R7-O1 H; Binding failed them, DECISIONS R4-M152, until then).
    [Fact]
    public void AClosureDefinitionIsPublishedWhereverItsCreationStands()
    {
        const string Source = "func take(a: string, b: string) -> i32 => 1\nfunc f(m: i32)\n" +
            "    _ = func (n: i32)\n        let t = \"x\"\n        _ = take(t@move, t@move)\n        return n@ref\n" +
            "    let g = func (k: i32)\n        return k@ref\n    let h: Missing = func (k: i32)\n        return k\n" +
            "    _ = func (s: string) => s@ref\n    let w = \"w\"\n    _ = func [w] () => 1\n" +
            "    _ = m[func (k: i32) -> i32 => k]\n";
        var c = MinimalEmissionTest.Analyze(Source);
        HirTables.Publish(c);
        var closures = Reachable(c.Kotonoha).OfType<FunctionKoto>().Where(static x => x.IsAnonymous).ToArray();
        var rows = closures.Select(static x => (Koto?)x.Body ?? x.ExpressionBody!)
            .Select(static x => $"{HirTables.Op(x.Parent!)} {HirTables.Op(x)} {HirTables.AdjustOf(x).Acquire}");
        Assert.Equal(["Closure Block Unset", "Closure Block Unset", "Closure Block Unset", "Closure Borrow Temporary", "Error Literal Temporary", "Closure Name Copy"], rows);
        Assert.Equal(new HirAdjust(HirAcquire.None, HirAdaptation.None), HirTables.AdjustOf(closures[^1]));
        var statements = Reachable(c.Kotonoha).Where(x => x.Parent is CodeBlockKoto && IsWithin(x, closures[0])).Select(static x => HirTables.Op(x));
        Assert.Equal([HirOp.Let, HirOp.Discard, HirOp.Jump], statements);
    }

    // SPEC 14.2.2, 3.5 (DECISIONS R4-M145): a Place in Discard Context is acquired by bare acquisition, as at a value position, and
    // discarded. Its plan row's Adjust is that acquisition (a pair layer by case, a Copy, a stored exclusive reference's Reborrow; a bare
    // Non-Copy Place is Binding's TransferRequired_Kd since R6-check H1, published Error, so it has no row), while its Adjust column keeps its reading: unset, the
    // container discarding its item, or a group's in-place take of its operand. A Place a consumer takes (an initializer, `_ = k`'s
    // operand) has the take in its column and no such row. Each row: the node, its column, its plan row's Adjust.
    [Fact]
    public void ADiscardedPlaceIsTakenByItsBareAcquisitionInItsPlanRow()
    {
        const string Source = "func f<s/T>(value: s/T, count: i32, r: uniq/i32, items: [2 of i32], title: string, c: bool)\n    s is owner or uniq\n" +
            "    T is Copy\n    value\n    count\n    r\n    (r)\n    items[1]\n    title\n    if c\n        count\n    let k = count\n    _ = k\n" +
            "public func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.Equal([(DiagnosticCode.TransferRequired_Kd, "title")], c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
        HirTables.Publish(c);
        var f = Reachable(c.Kotonoha).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        var rows = Reachable(c.Kotonoha)
            .Where(x => IsWithin(x, f) && x.Parent is CodeBlockKoto or ParenthesizedKoto or VariableKoto or DiscardKoto &&
                HirTables.PlaceOf(x).Kind is not (HirPlaceKind.Unset or HirPlaceKind.Value))
            .Select(static x => $"{Source.Substring(x.Span.Start, x.Span.Length)} {Adjust(HirTables.AdjustOf(x))} {Adjust(HirTables.PlanOf(x).Adjust)}");
        Assert.Equal(
            [
                "value Unset/None ByCase/None", "count Unset/None Copy/None", "r Unset/None Reborrow/None", "(r) Unset/None Reborrow/None",
                "r None/None Reborrow/None", "items[1] Unset/None Copy/None", "count Unset/None Copy/None",
                "count Copy/None Unset/None", "k Copy/None Unset/None",
            ],
            rows);

        static string Adjust(HirAdjust adjust) => $"{adjust.Acquire}/{adjust.Adaptation}";
    }

    // SPEC 3.5.1, 8.14, 8.15.2 (PLAN G262, DECISIONS BU-45): a bare acquisition Reborrows a stored exclusive reference, or a pair layer in
    // its exclusive case, only where the path grants exclusive access in that case; through a shared layer (a `ref` follow, a Slice
    // element, a `let`-owned Array element, a Field through `ref`, another binder's pair layer) it has no plan: Binding's TransferRequired_Kd
    // (R6-check H1, DECISIONS BU-84). An exclusive path, a `var` Array element and the acquiring binder's own layers keep the Reborrow or
    // the acquisition by case. Each row: the Place, its Adjust (the plan row's for the discarded one).
    [Fact]
    public void ABareAcquisitionReborrowsOnlyThroughAnExclusivePath()
    {
        const string Source = "struct Holder {source}\n    public var link: uniq/i32 during source\nstruct Box<s/T>\n    public var v: s/T\n" +
            "func f(r: ref/(uniq/i32 during a) during b, u: uniq/(uniq/i32 during c) during d, s: Slice<uniq/i32 during e> during g, h: ref/(Holder during k) during m, n: uniq/i32, o: uniq/i32)\n" +
            "    let shared = r@follow\n    _ = r@follow\n    r@follow\n    let element = s[0]\n    let field = h.link\n    let exclusive = u@follow\n" +
            "    let values: Array<uniq/i32> = [n@move]\n    let denied = values[0]\n    var owned: Array<uniq/i32> = [o@move]\n    let granted = owned[0]\n" +
            "func p<s/T, t/U>(x: ref/(s/T during a) during b, w: t/(s/T during c) during d, z: s/(s/T during e) during g, bx: s/Box<s/T>, q: uniq/(s/T during h) during k)\n" +
            "    s is ref or uniq\n    t is ref or uniq\n    let pair = x@follow\n    let other = w@follow\n    let own = z@follow\n    let part = bx.v\n    let through = q@follow\n" +
            "public func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.Equal(
            new[] { "r@follow", "r@follow", "r@follow", "s[0]", "h.link", "values[0]", "x@follow", "w@follow" }.Select(static x => (DiagnosticCode.TransferRequired_Kd, x)),
            c.Binding.Issues.OrderBy(static x => x.Node.Span.Start).Select(static x => (x.Code, x.Node.ToString())));
        var failed = c.Binding.Issues.Select(static x => x.Node).ToHashSet();
        HirTables.Publish(c);
        var rows = Reachable(c.Kotonoha)
            .Where(x => !failed.Contains(x) && ((x.Parent is VariableKoto { InitializerKoto: { } initializer } && ReferenceEquals(initializer, x) && x is not ArrayLiteralKoto) ||
                x.Parent is DiscardKoto || (x.Parent is CodeBlockKoto && HirTables.PlaceOf(x).Kind is not (HirPlaceKind.Unset or HirPlaceKind.Value))))
            .Select(static x => $"{Source.Substring(x.Span.Start, x.Span.Length)} {(x.Parent is CodeBlockKoto ? HirTables.PlanOf(x).Adjust : HirTables.AdjustOf(x)).Acquire}");
        Assert.Equal(["u@follow Reborrow", "owned[0] Reborrow", "z@follow ByCase", "bx.v ByCase", "q@follow ByCase"], rows);
    }

    // SPEC 14.2.2, 23.1.2 (DECISIONS R4-M145, BU-103): in a program Binding accepts, every Place the MIR builder takes as its value by its
    // plan row (a Place no consumer's Adjust takes, or a group's operand in Discard Context) has its bare acquisition there, neither unset
    // nor failed, so the builder's derived reading of a failed row arises only beside a Binding error
    // (MirBuildTest.AFailedDiscardRowIsDerivedFromABindingError).
    // The forms below each discard a Place; a group's operand is a parenthesized one (a label wraps only a control-flow construct, never
    // a Place: Parser's label rule).
    [Theory]
    [InlineData("func f(count: i32, r: uniq/i32, items: [2 of i32])\n    count\n    r\n    (r)\n    ((count))\n    items[1]\n")]
    [InlineData("func f<s/T>(value: s/T, c: bool)\n    s is owner or uniq\n    T is Copy\n    value\n    if c\n        value\n    match c\n        true => value\n        false => ()\n")]
    [InlineData("struct P\n    public var x: i32 = 0\n    public init() => ()\nfunc f(p: ref/P, q: uniq/(uniq/i32 during a) during b, d: ref/Dictionary<i32, i32>)\n    p.x\n    q@follow\n    d[1]\n")]
    [InlineData("func f(value: uniq/i32)\n    var h = func [value] () -> ()\n        value\n        (value)\n    h()\n")]
    public void EveryDiscardedPlaceHasItsAcquisition(string source)
    {
        var c = MinimalEmissionTest.Analyze(source + "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var built = BuiltByTheirRow(c.Kotonoha).ToArray();
        Assert.NotEmpty(built);
        Assert.All(built, static x => Assert.True(HirTables.PlanOf(x).Adjust.Acquire is not (HirAcquire.Unset or HirAcquire.Failed), $"{x}"));
        var held = HeldByTheirRow(c.Kotonoha).ToArray();
        Assert.NotEmpty(held);
        Assert.All(held, static x => Assert.NotNull(HirTables.PlanOf(x).DiscardedType));
    }

    // SPEC 14.2.2, 14.2.4, 15.6.3 (DECISIONS BU-98, PLAN G233): the Place a container or an explicit discard takes holds the Type its bare
    // acquisition supplies in its plan row (DiscardedType), which no consumer states: a stored exclusive reference's Reborrow by Binding's
    // name, the meet of the layers reaching it (BU-27), the same for `_ = h.link`, `h.link` and `(h.link)`, the last its group's Meaning; a
    // Copy Place its own Type. A group's operand and a value statement have none (the builder holds a value statement's Meaning). Each row:
    // the node, its row's Type.
    [Fact]
    public void ADiscardedPlaceHoldsTheTypeItsAcquisitionSupplies()
    {
        const string Source = "struct Holder2 {a}\n    public var link: uniq/i32 during a\nfunc id(x: i32) -> i32 => x\n" +
            "func f(h: uniq/(Holder2 during a) during s, n: i32) -> ()\n    _ = h.link\n    h.link\n    (h.link)\n    _ = (h.link)\n    n\n    _ = n\n" +
            "    id(n)\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var f = Reachable(c.Kotonoha).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        var rows = Reachable(c.Kotonoha)
            .Where(x => IsWithin(x, f) && x is not (FunctionKoto or DiscardKoto) && x.Parent is CodeBlockKoto or ParenthesizedKoto or DiscardKoto)
            .Select(x => $"{Source.Substring(x.Span.Start, x.Span.Length)} {(HirTables.PlanOf(x).DiscardedType is { } type ? c.Binding.HoverTypeName(type) : "-")}");
        const string Name = "uniq/i32 during (s and a)";
        Assert.Equal(
            [$"h.link {Name}", $"h.link {Name}", $"(h.link) {Name}", "h.link -", $"(h.link) {Name}", "h.link -", "n i32", "n i32", "id(n) -"],
            rows);
        var group = Reachable(c.Kotonoha).First(x => IsWithin(x, f) && x is ParenthesizedKoto);
        Assert.Same(HirTables.Meaning(group), HirTables.PlanOf(group).DiscardedType);
    }

    // SPEC 14.2.4, 5.2.3, 15.1.5 (PLAN G670): an explicit discard destroys in place (its plan row Flag, HirTables.DestroysInPlace) exactly
    // when Binding allowed its operand `P@move`, parenthesized or not, as a raw Place's Take: the raw Place, its Field or element, `p[n]`.
    // A local's Take does not, nor does a raw Take Binding rejected: a Slice element inside a raw Place (SharedPathAccess_Kd) and a
    // referent past a pair layer (ExclusivePathTake_Kd). The Flag states the Take's judgment alone: a raw Place formed outside an unsafe
    // context is its own error (UnsafeBlockRequired_Kd), and the Take Binding allowed still marks the discard. Each row: the operand, its
    // discard's Flag.
    [Fact]
    public void AnExplicitDiscardDestroysInPlaceWhereBindingAllowedARawTake()
    {
        const string Source = "struct Res\n    drop => ()\nfunc f(q: raw/Res, p: raw/(i64, Res), s: raw/Slice<Res>, r: Res)\n    unsafe\n" +
            "        _ = (*q)@move\n        _ = ((*p).1)@move\n        _ = (q[0]@move)\n        _ = r@move\n        _ = (*s)[0]@move\n" +
            "func g<s/T>(p: raw/(s/T))\n    s is owner\n    unsafe => _ = (*p)@follow@move\nfunc h(q: raw/Res)\n    _ = (*q)@move\n" +
            "public func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        HirTables.Publish(c);
        Assert.Equal(
            ["(*q)@move True", "((*p).1)@move True", "(q[0]@move) True", "r@move False", "(*s)[0]@move False", "(*p)@follow@move False",
                "(*q)@move True"],
            Reachable(c.Kotonoha).OfType<DiscardKoto>()
                .Select(x => $"{Source.Substring(x.Operand.Span.Start, x.Operand.Span.Length)} {HirTables.DestroysInPlace(x)}"));
        Assert.Equal(
            ["SharedPathAccess_Kd", "ExclusivePathTake_Kd", "UnsafeBlockRequired_Kd"],
            CompilationTestHelper.BindingErrors(c).Select(static x => x.Code));
    }

    // SPEC 4.7.1, 13.7.2, 14.6.2, 15.1.6 (R7-Y1c, superseding BU-8's and R4-M142's accumulation): a user index's selection as ExpansionPlan
    // gives it, which equal IR does not show where index and indexUniq have equal bodies. A take a later take replaces is no use of the
    // element: a for's Subject is read by its shared entry call (a stored uniq over ref, a pair of ref or uniq, the weakest mode) and a
    // compound assignment's right side as its operator's `right: ref/Vec2` requires, so each selects index.
    [Fact]
    public void AnOverwrittenTakeClaimsNothing()
    {
        const string Source = OverwrittenTakes + """
            func stored(v: uniq/One<(uniq/(ref/Array<i32> during a) during b, i32)>) -> i32
                var total: i32 = 0
                for x in v[0].0
                    total += x
                return total
            func pair<s/T>(v: uniq/One<(s/Array<i32> during a, i32)>, marker: s/T) -> i32
                s is ref or uniq
                var total: i32 = 0
                for x in v[0].0
                    total += x
                return total
            func counted(v: uniq/Two<(uniq/(ref/Array<i32> during a) during b, i32)>) -> i32
                var total: i32 = 0
                for x in v[0].0
                    total += x
                return total
            func element(v: uniq/One<uniq/Vec2 during a>) -> i32
                var total = Vec2.init()
                total += v[0]
                return total.x
            func part(v: uniq/One<Holder<uniq/Vec2 during a>>) -> i32
                var total = Vec2.init()
                total += v[0].items
                return total.x

            """;
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var selections = Reachable(c.Kotonoha).Where(x => x is IndexKoto && ExpansionPlan.Of(c.Binding, x)?.Second is not null).Select(x => ExpansionPlan.Of(c.Binding, x)!.Value.Second!.Target.Name);
        Assert.Equal(Enumerable.Repeat("index", 5), selections);
    }

    // The acceptance the selection moves (SPEC 15.6.2): a shared view stays live across a read, which an exclusive indexUniq rejected (the
    // first four), and a `let` Closure whose body only reads the element makes a Shared call (SPEC 7.7.3, 15.1.5, 15.1.6), where indexUniq
    // needed the environment exclusively (the fifth; base gave InternalInvariant_Kd); and its invalid twins stay rejected: a read below a
    // live exclusive Reborrow, a write through a shared Subject's item, and an Exclusive call on a `let` Closure (the last).
    [Theory]
    [InlineData(true, "func f(v: uniq/One<(uniq/(ref/Array<i32> during a) during b, i32)>) -> i32\n    let view = v@ref\n    var total: i32 = 0\n    for x in v[0].0\n        total += x\n    return total + view[0].1\n")]
    [InlineData(true, "func f<s/T>(v: uniq/One<(s/Array<i32> during a, i32)>, marker: s/T) -> i32\n    s is ref or uniq\n    let view = v@ref\n    var total: i32 = 0\n    for x in v[0].0\n        total += x\n    return total + view[0].1\n")]
    [InlineData(true, "func f(v: uniq/One<uniq/Vec2 during a>) -> i32\n    let view = v@ref\n    var total = Vec2.init()\n    total += v[0]\n    return total.x + view[0].x\n")]
    [InlineData(true, "func f(v: uniq/One<Holder<uniq/Vec2 during a>>) -> i32\n    let view = v@ref\n    var total = Vec2.init()\n    total += v[0].items\n    return total.x + view[0].items.x\n")]
    [InlineData(true, "func f(v: uniq/One<(uniq/(ref/Array<i32> during a) during b, i32)>) -> i32\n    let g = func [v] () -> i32\n        var total: i32 = 0\n        for x in v[0].0\n            total += x\n        return total\n    return g()\n")]
    [InlineData(false, "func hit(v: uniq/One<(uniq/(ref/Array<i32> during a) during b, i32)>) -> () => ()\nfunc f(v: uniq/One<(uniq/(ref/Array<i32> during a) during b, i32)>) -> i32\n    let e = v@follow@uniq\n    var total: i32 = 0\n    for x in v[0].0\n        total += x\n    hit(e)\n    return total\n")]
    [InlineData(false, "func hit(v: uniq/One<uniq/Vec2 during a>) -> () => ()\nfunc f(v: uniq/One<uniq/Vec2 during a>) -> i32\n    let e = v@follow@uniq\n    var total = Vec2.init()\n    total += v[0]\n    hit(e)\n    return total.x\n")]
    [InlineData(false, "func f(v: uniq/One<(uniq/(ref/Array<i32> during a) during b, i32)>)\n    for x in v[0].0\n        x@follow = 1\n")]
    [InlineData(false, "func f<s/T>(v: uniq/One<(s/Array<i32> during a, i32)>, marker: s/T)\n    s is ref or uniq\n    for x in v[0].0\n        x@follow = 1\n")]
    [InlineData(false, "func f(v: uniq/One<(uniq/(ref/Array<i32> during a) during b, i32)>) -> i32\n    let g = func [v] () -> i32\n        var total: i32 = 0\n        for x in v[0].0\n            total += x\n        v[0].1 = 2\n        return total\n    return g()\n")]
    public void AnOverwrittenTakeLeavesAReadAccepted(bool accepted, string program)
    {
        var c = MinimalEmissionTest.Analyze(OverwrittenTakes + program + "()\n");
        Assert.True(accepted == c.Accepts, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.14, 13.5.6, 4.7.1, 15.6.2 (DECISIONS R7-Y2; BU-8's open item: the selection is per node): a case adaptation of a user index's
    // element that borrows it exclusively in an admitted case needs exclusive capability (Binding.UseOf), so it selects indexUniq, where
    // base selected index and MIR found an exclusive borrow of index's shared result (InternalInvariant_Kd); its invalid twin, a shared
    // view of the owner live across, is that case's activation conflict.
    [Theory]
    [InlineData("    var a = One<Vec2>.init(Vec2.init())\n    let c = a[0]@s/Vec2\n    return 0\n", null)]
    [InlineData("    var a = One<Vec2>.init(Vec2.init())\n    let view = a@ref\n    let c = a[0]@s/Vec2\n    return view[0].x\n", nameof(DiagnosticCode.CallActivationConflict_Kd))]
    public void ACaseAdaptationOfAUserIndexsElementSelectsByItsExclusiveCase(string body, string? code)
    {
        var source = OverwrittenTakes + "func h<s/T>(marker: s/T) -> i32\n    s is ref or uniq\n" + body + "()\n";
        Assert.Equal(code is null ? [] : [code], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
        var c = MinimalEmissionTest.Analyze(source);
        HirTables.Publish(c);
        var selection = Reachable(c.Kotonoha).Single(x => x is IndexKoto { Parent: ConversionKoto } && ExpansionPlan.Of(c.Binding, x)?.Second is not null);
        Assert.Equal("indexUniq", ExpansionPlan.Of(c.Binding, selection)!.Value.Second!.Target.Name);
    }

    // SPEC 4.7.1 step 3, 8.14, 13.5.5 (R7 plan Z23; PLAN G147 (2) (a)): a standing bare take of a user index's element that Reborrows in
    // some admitted case and Copies in another selects per case, as the take's Copy or Reborrow is ("each operation applies the rule of each
    // admitted Semantics"): a selection by case (HirTables.CaseDecider) whose decider is the Type of the Place taken by case, the
    // element's (a `let` in the ref or uniq and the owner or uniq cases, an explicit discard, a Dictionary element) or a Field's below it
    // (SPEC 3.4.3: its receiver needs exclusive capability only where the Field's take Reborrows), and whose expansion names both calls;
    // a user index below such an element, whose receiver the element's selection takes exclusively only where it selects indexUniq,
    // selects by the same decider (`w[0][0]`; F's ruling 3), also through a Field between the two (`v[0].items[0]`, SPEC 3.4.3), while a
    // key's own take keeps its own (`u[0]` in r1, `r/U`), a compound assignment target's key included, whose update selects indexUniq in
    // every case (`a[pick(v[0])] += 1`, SPEC 13.7.2, 4.7.4). The legality stays the generic body's (SPEC 8.15): an Indexable without
    // indexUniq selects index, the uniq case's Reborrow of the Field below it the Language error (SPEC 3.5.1); `s is ref` alone is a read
    // in its one case.
    [Theory]
    [InlineData("func f<s/T>(v: uniq/Two<s/T>)\n    s is ref or uniq\n    let x = v[0]\n    _ = x\n", "v[0] indexUniq index s/T", null)]
    [InlineData("func f<s/T>(v: uniq/Two<s/T>)\n    s is owner or uniq\n    T is Copy\n    let x = v[0]\n    _ = x\n", "v[0] indexUniq index s/T", null)]
    [InlineData("func f<s/T>(v: uniq/Two<s/T>)\n    s is ref or uniq\n    _ = v[0]\n", "v[0] indexUniq index s/T", null)]
    [InlineData("func f<s/T>(v: uniq/Two<Holder<s/T>>)\n    s is ref or uniq\n    let y = v[0].items\n    _ = y\n", "v[0] indexUniq index s/T", null)]
    [InlineData("func f<s/T>(d: uniq/Dictionary<i32, s/T>)\n    s is ref or uniq\n    let x = d[1]\n    _ = x\n", "d[1] indexUniq index s/T", null)]
    [InlineData("func f<s/T>(w: uniq/Two<Two<s/T>>)\n    s is ref or uniq\n    let x = w[0][0]\n    _ = x\n", "w[0][0] indexUniq index s/T | w[0] indexUniq index s/T", null)]
    [InlineData("func pick<T>(x: T) -> isize => 0\nfunc f<s/T, r/U>(w: uniq/Two<Two<s/T>>, u: uniq/Two<r/U>)\n    s is ref or uniq\n    r is ref or uniq\n    let x = w[0][pick(u[0])]\n    _ = x\n", "w[0][pick(u[0])] indexUniq index s/T | w[0] indexUniq index s/T | u[0] indexUniq index r/U", null)]
    [InlineData("func pick<T>(x: T) -> isize => 0\nfunc f<s/T>(w: uniq/Two<Two<s/T>>, u: uniq/Two<s/T>)\n    s is ref or uniq\n    let x = w[0][pick(u[0])]\n    _ = x\n", "w[0][pick(u[0])] indexUniq index s/T | w[0] indexUniq index s/T | u[0] indexUniq index s/T", null)]
    [InlineData("func f<s/T>(v: uniq/Two<Holder<Two<s/T>>>)\n    s is ref or uniq\n    let x = v[0].items[0]\n    _ = x\n", "v[0].items[0] indexUniq index s/T | v[0] indexUniq index s/T", null)]
    [InlineData("func pick<T>(x: T) -> isize => 0\nfunc f<s/T>(v: uniq/Two<s/T>, a: uniq/Two<i32>)\n    s is ref or uniq\n    a[pick(v[0])] += 1\n", "a[pick(v[0])] indexUniq - - | v[0] indexUniq index s/T", null)]
    [InlineData("func f<s/T>(v: uniq/Two<s/T>)\n    s is ref\n    let x = v[0]\n    _ = x\n", "v[0] index - -", null)]
    [InlineData("struct Peek<T>\n    Self is Indexable<isize>\n    associate Element is T\n    var first: T\n    public init(first: T) => self.first = first@move\n    public func index(self, key: ref/isize) -> ref/T during self => self.first@ref\nfunc f<s/T>(v: uniq/Peek<Holder<s/T>>)\n    s is ref or uniq\n    let y = v[0].items\n    _ = y\n", "v[0] index - -", nameof(DiagnosticCode.TransferRequired_Kd))]
    public void ATakeByCaseSelectsByItsCases(string program, string expected, string? code)
    {
        var source = OverwrittenTakes + program + "()\n";
        Assert.Equal(code is null ? [] : [code], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
        var c = MinimalEmissionTest.Analyze(source);
        HirTables.Publish(c);
        var selections = Reachable(c.Kotonoha).Where(x => x is IndexKoto && ExpansionPlan.Of(c.Binding, x)?.Second is not null).ToArray();
        Assert.Equal(expected, string.Join(" | ", selections.Select(x => Selection(c, x))));
        foreach (var receiver in selections.Where(x => HirTables.CaseDecider(c.Binding, x) is not null).Select(static x => ((IndexKoto)x).Left))
        {
            // Both calls' inputs (DECISIONS R4-M145): the receiver's column is indexUniq's exclusive take, its plan row index's shared one.
            var (last, earlier) = (HirTables.AdjustOf(receiver), HirTables.PlanOf(receiver).Adjust);
            Assert.Equal((true, false, true), (last.ExclusiveMode, earlier.ExclusiveMode, earlier != default));
        }

        static string Selection(Compilation c, Koto index)
        {
            var plan = ExpansionPlan.Of(c.Binding, index)!.Value;
            var decider = HirTables.CaseDecider(c.Binding, index);
            return $"{index} {plan.Second!.Target.Name} {plan.Shared?.Target.Name ?? "-"} {(decider is null ? "-" : c.Binding.HoverTypeName(decider))}";
        }
    }

    // SPEC 7.7.3, 8.15.2 (PLAN G13; DECISIONS R4-M145): a value call of a Closure that is Exclusive exactly in the admitted cases where a
    // capture Reborrows (`s is owner or uniq`: a moved, a bare or a nested entry, two binders, a call inside a Closure) acquires its callee by
    // case: its CallPlan's decider (HirTables.CaseDecider) is the callee's Closure Type, its Shared acquisition is published beside the
    // Exclusive one at the same callee and Origin, and the callee's two takes stand in its two rows, the plan row's shared and the column's
    // exclusive: an owned callee borrowed (its operation default), a reference callee (`u = h@uniq`) Reborrowed at `ref`, a payload callee
    // (`o = makeObj(h@move)`) projected at `ref`, a Tuple element's. A Closure Shared in every case (`s is ref or raw`: every case Copies,
    // SPEC 8.14) or Exclusive in every case (`outer`, which calls its captured `h`: PLAN G13 (c)) has none, nor has a Callable-bound `F`
    // (no Closure Type), and a callee that supplies no Exclusive call (`ref/F`: rl3, hm4; a `let` Closure: Binding's InvalidAssignment_Kd)
    // publishes no call. The labels are SPEC's (C-487's labels.md): every row but cw1f, rl2, po2, cc2 and the Callable-bound `F` is invalid
    // in its uniq cases only, which the MIR's per-case analysis decides. The last three rows (a result naming ρ, inferred, through an
    // owned, a reference and a payload callee; the Z4-F review's x4-x6) are valid by SPEC 15.8.2 (PLAN G1319: no Type of a source exists
    // before it binds, so none fixes the result at the binder's Origin); the by-case call publishes its Shared acquisition at the Exclusive
    // one's Origin, which the result's receiver image rests on.
    [Theory]
    [InlineData(ByCaseOwnerOrUniq + "    let x = w\n    _ = x\n    var h = func [value@move] () -> ()\n" + ByCaseBody + ByCaseLive, true, "h owned SharedBorrow,False/ExclusiveBorrow,False")]
    [InlineData(ByCaseOwnerOrUniq + "    let x = w\n    _ = x\n    var h = func [value@move] () -> ()\n        var inner = func [value] () -> ()\n            let local = value\n            _ = local\n        inner()\n" + ByCaseLive, true, "inner owned SharedBorrow,False/ExclusiveBorrow,False | h owned SharedBorrow,False/ExclusiveBorrow,False")]
    [InlineData("func tb1<s/T, r/U>(a: s/T, b: r/U) -> ()\n    s is owner or uniq\n    r is owner or uniq\n    T is Copy\n    U is Copy\n    var h = func [a, b] () -> ()\n        let la = a\n        _ = la\n        let lb = b\n        _ = lb\n" + ByCaseLive, true, "h owned SharedBorrow,False/ExclusiveBorrow,False")]
    [InlineData(ByCaseOwnerOrUniq + "    var h = func [value] () -> ()\n" + ByCaseBody + "    let u = h@uniq\n    let r = u@ref\n    u()\n    inspect(r)\n", true, "u Reborrow Ref ReferenceRead,False/None,True")]
    [InlineData(ByCaseOwnerOrUniq + "    var h = func [value] () -> ()\n" + ByCaseBody + "    var o = Kimi.Intrinsics.makeObj(h@move)\n    let r = o@follow@ref\n    o()\n    inspect(r)\n", true, "o PayloadProjection Ref PayloadProjection,False/PayloadProjection,True")]
    [InlineData(ByCaseOwnerOrUniq + "    var h = func [value] () -> ()\n" + ByCaseBody + "    var o = Kimi.Intrinsics.makeObj(h@move)\n    o()\n    o()\n", false, "o PayloadProjection Ref PayloadProjection,False/PayloadProjection,True | o PayloadProjection Ref PayloadProjection,False/PayloadProjection,True")]
    [InlineData(ByCaseOwnerOrUniq + "    var h = func [value] () -> ()\n" + ByCaseBody + "    var t = (h@move, 0)\n    let r = t@ref\n    t.0()\n    inspect(r)\n", true, "t.0 owned SharedBorrow,False/ExclusiveBorrow,False")]
    [InlineData(ByCaseOwnerOrUniq + "    var h = func [value] () -> ()\n" + ByCaseBody + "    var outer = func [var h@move] () -> ()\n        h()\n    outer()\n    outer()\n", false, "h owned SharedBorrow,False/ExclusiveBorrow,False | outer - | outer -")]
    [InlineData("func cw1f<s/T>(value: s/T, w: s/T) -> ()\n    s is ref or raw\n    T is Copy\n    let x = w\n    _ = x\n    var h = func [value@move] () -> ()\n" + ByCaseBody + ByCaseLive, false, "h -")]
    [InlineData(ByCaseOwnerOrUniq + "    var h = func [value] () -> ()\n" + ByCaseBody + "    let q = h@ref\n    let r = q\n    q()\n    inspect(r)\n", true, "")]
    [InlineData(ByCaseOwnerOrUniq + "    let h = func [value@move] () -> ()\n" + ByCaseBody + "    h()\n", true, "")]
    [InlineData(ByCaseOwnerOrUniq + "    var h = func [value@move] () -> ()\n" + ByCaseBody + "    let r = h@ref\n    r()\n", true, "")]
    [InlineData("func cb<F>(action: F) -> ()\n    F is Callable<() -> ()>\n    action()\n", false, "action -")]
    [InlineData(ByCaseOwnerOrUniq + ByCaseResult + "    let y = h()\n    _ = y\n", false, "h owned SharedBorrow,False/ExclusiveBorrow,False")]
    [InlineData(ByCaseOwnerOrUniq + ByCaseResult + "    let u = h@uniq\n    let y = u()\n    _ = y\n", false, "u Reborrow Ref ReferenceRead,False/None,True")]
    [InlineData(ByCaseOwnerOrUniq + ByCaseResult + "    var o = Kimi.Intrinsics.makeObj(h@move)\n    let y = o()\n    _ = y\n", false, "o PayloadProjection Ref PayloadProjection,False/PayloadProjection,True")]
    public void AByCaseClosureCallPublishesItsSharedReceiver(string program, bool invalid, string expected)
    {
        var source = "func inspect<T>(value: ref/T) => ()\n" + program + "()\n";
        Assert.Equal(invalid, DiagnosticCorpus.Check(source).Diagnostics.Length > 0);
        var c = MinimalEmissionTest.Analyze(source);
        HirTables.Publish(c);
        var calls = Reachable(c.Kotonoha).OfType<InvocationKoto>().Where(x => CallPlan.Of(c.Binding, x) is { Kind: CalleeKind.Value });
        Assert.Equal(expected, string.Join(" | ", calls.Select(x => Receivers(c, x))));

        static string Receivers(Compilation c, InvocationKoto call)
        {
            var plan = CallPlan.Of(c.Binding, call)!;
            if (HirTables.CaseDecider(c.Binding, call) is not { } decider)
            {
                Assert.Equal(default, plan.SharedReceiver);
                return $"{call.Method} -";
            }

            var closure = BoundClosure.Of(decider)!;
            Assert.Equal((SemanticsKind.Uniq, SemanticsKind.Ref, SemanticsKind.Uniq), (plan.ReceiverKind, closure.CaseFreeReceiver, closure.Receiver));
            Assert.Same(plan.ReceiverOperation.Source, plan.SharedReceiver.Source);
            Assert.Same(plan.ReceiverOperation.AdaptedType?.Origin, plan.SharedReceiver.AdaptedType?.Origin);
            var taken = plan.SharedReceiver.Source ?? call.Method!;
            var (last, earlier) = (HirTables.AdjustOf(taken), HirTables.PlanOf(taken).Adjust);
            var shared = plan.SharedReceiver.Source is null ? "owned" : $"{plan.SharedReceiver.Kind} {plan.SharedReceiver.AdaptedType!.Semantics}";
            return $"{call.Method} {shared} {earlier.Adaptation},{earlier.ExclusiveMode}/{last.Adaptation},{last.ExclusiveMode}";
        }
    }

    // PLAN G13: a call's storage is reused on a rebind (CallPlan), so a by-case value call that an in-place edit rebinds as a named call
    // (the local `h` removed, `h()` selecting the function `h`: CallPlan.Set's reset, met from the by-case state), and then as a value call
    // of a case-free Closure, keeps neither its decider nor its Shared acquisition, nor the callee's plan-row take.
    [Fact]
    public void ARebindClearsAByCaseReceiver()
    {
        const string Source = "func h() -> () => ()\nfunc g<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    var h = func [value] () -> ()\n        let local = value\n        _ = local\n    h()\n" +
            "func donor() -> ()\n    var h = func () -> () => ()\n    let z = 3\npublic func main() => ()\n";
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", Source));
        c.Bind();
        HirTables.Publish(c);
        var functions = Reachable(c.Kotonoha).OfType<FunctionKoto>().ToArray();
        var g = functions.Single(static x => x.Name == "g");
        var donor = functions.Single(static x => x.Name == "donor");
        var call = (InvocationKoto)g.Body!.Items[1];
        Assert.Equal((true, true), (HirTables.CaseDecider(c.Binding, call) is not null, HirTables.PlanOf(call.Method!).Adjust != default));
        for (var i = 0; i < 2; i++)
        {
            var replaced = g.Body.Items[0];
            Assert.True(KotoHelper.Replace(replaced.Parent!, replaced, ParseTestHelper.Detach(donor.Body!.Items[1 - i], new CodeBlockKoto(donor.CodeContext))));
            c.Bind();
            HirTables.Publish(c);
            var plan = CallPlan.Of(c.Binding, call)!;
            var expected = (i == 0 ? CalleeKind.Function : CalleeKind.Value, (BoundType?)null, default(BoundArgumentOperation), default(HirAdjust));
            Assert.Equal(expected, (plan.Kind, HirTables.CaseDecider(c.Binding, call), plan.SharedReceiver, HirTables.PlanOf(call.Method!).Adjust));
        }
    }

    // SPEC 14.6.2, 13.7.1 (DECISIONS R4-M145; PLAN G13; C-487's v1, v2): an operand take before its consumer's first call is no earlier
    // take of that call's input (Binding.EarlierAdjust: each record's preceding input is reset by Call), so a for's Subject, which the
    // entry call takes next, and a compound assignment's right side, taken before its operator's call, have no plan-row Adjust. Neither
    // row fails without Call's reset (the review's mutant M5, which no row of the unit's classes observes either): the right side is not
    // its operator call's first input, and the Subject's operand take meets no differing take at the entry call, so EarlierAdjust writes
    // none; the rows hold the operand side's meaning should a take there change.
    [Theory]
    [InlineData("var total: isize = 0\nvar r = (0..2).resolve(2)\nfor _ in r\n    total = total + 1\n")]
    [InlineData("var total = Vec2.init()\nvar w = Vec2.init()\ntotal += w\n")]
    public void AnOperandTakeBeforeACallIsNoEarlierTake(string body)
    {
        var c = MinimalEmissionTest.Analyze(OverwrittenTakes + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var operand = Reachable(c.Kotonoha).Select(static x => x is ForKoto loop ? loop.Iterable : HirTables.Op(x) == HirOp.CompoundAssign ? (x as BinaryKoto)?.Right : null).Last(static x => x is not null)!; // The program's own, after OverwrittenTakes' (`self.uniqCalls += 1`).
        Assert.Equal((default(HirAdjust), true), (HirTables.PlanOf(operand).Adjust, HirTables.AdjustOf(operand) != default));
    }

    // DECISIONS BU-98 (implementation review 1's B-1): every publish writes a node's discarded Type, so an in-place edit and re-bind that
    // turns a discarded Place into a value (`let x = 2` replaced, so the statement `x` names the function `x`) leaves no earlier pass's
    // Type in its row, which MirBuilder.Held would hold the value at.
    [Fact]
    public void AnEditedDiscardKeepsNoEarlierType()
    {
        const string Source = "func x() -> i32 => 1\nfunc g() -> ()\n    let x = 2\n    x\nfunc donor() -> ()\n    let z = 3\npublic func main() => ()\n";
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", Source));
        c.Bind();
        HirTables.Publish(c);
        var functions = Reachable(c.Kotonoha).OfType<FunctionKoto>().ToArray();
        var g = functions.Single(static x => x.Name == "g");
        var donor = functions.Single(static x => x.Name == "donor");
        var statement = g.Body!.Items[1];
        Assert.Equal("i32", c.Binding.HoverTypeName(HirTables.PlanOf(statement).DiscardedType!));
        var replaced = g.Body.Items[0];
        Assert.True(KotoHelper.Replace(replaced.Parent!, replaced, ParseTestHelper.Detach(donor.Body!.Items[0], new CodeBlockKoto(donor.CodeContext))));
        c.Bind();
        HirTables.Publish(c);
        Assert.Equal((HirOp.Name, HirPlaceKind.Value), (HirTables.Op(statement), HirTables.PlaceOf(statement).Kind));
        Assert.Null(HirTables.PlanOf(statement).DiscardedType);
        Assert.Equal(default, HirTables.PlanOf(statement).Adjust); // A publish clears it, so no earlier pass's take claims the node (Binding.Claimed).
    }

    // SPEC 8.5.2, 9.6 (R7-N1 c-b; F's N1c ruling 36): a projection path names a Type (its published lookup PathEnd.Projection), so the HIR
    // publishes every node of it, the contract-qualified head `L.(C)` included, as Syntax, a Type reading nothing evaluates, and no node is
    // a broken contract (Z1's HasFacts) where the path is the left of a static call (with a Type or a Type parameter at its head), of a
    // Case, of a nested projection, or of a nested Type's Case in a join. The programs are valid. Fail-before: each head `L.(C)` carries no
    // symbol, so it was a PrimitiveOp lacking a sequence's form: Broken, InternalInvariant_Kd from the builder (`kimi check`).
    [Theory]
    [InlineData("contract C\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 7\nstruct S\n    Self is C\n    associate C.Item is P\nfunc g() -> i32 => S.(C).Item.make()\n", "S.(C)")]
    [InlineData("contract K\n    func mk() -> i32\ncontract E\n    associate Item\nstruct Q<U>\n    U is E\n    U.(E).Item is K\n    public func g() -> i32 => U.(E).Item.mk()\n", "U.(E)")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> i32 => S.(C<i32>).Item.A.f()\n", "S.(C<i32>)")]
    [InlineData("enum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\n    public func make() -> i32 => 7\ncontract D\n    associate X\n    Self.(D).X is M\ncontract C\n    associate Item is D\nfunc g<T>() -> i32\n    T is C\n    return T.(C).Item.(D).X.A.f()\n", "T.(C).Item.(D)")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public enum N\n        A\n        B(i32)\n        public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g(c: bool) -> i32\n    let x = if c => S.(C<i32>).Item.N.A.f() else => 0\n    return x\n", "S.(C<i32>)")]
    public void AProjectionPathIsATypeReading(string source, string head)
    {
        var c = MinimalEmissionTest.Analyze(source);
        HirTables.Publish(c);
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
        var projections = Reachable(c.Kotonoha).Where(static x => HirTables.LookupOf(x) == PathEnd.Projection).ToArray();
        Assert.Contains(projections, x => x.ToString() == head);
        Assert.All(projections, static x => Assert.Equal((x.ToString(), HirOp.Syntax), (x.ToString(), HirTables.Op(x))));
        Assert.Empty(HirTables.In(c.Kotonoha.Syntax).Broken!);
    }

    // The same over the accepted SPEC examples and the corpus (R5's sweep): no Place the builder reads by its row has it unset or failed.
    [Theory]
    [MemberData(nameof(AcceptedPrograms))]
    public void AnAcceptedProgramLeavesNoDiscardRowUnsetOrFailed(string name)
    {
        Compilation reader;
        Kotonoha module;
        if (name.StartsWith("spec/", StringComparison.Ordinal))
        {
            var example = DiagnosticCorpus.SpecCases.Single(x => x.Name == name[5..name.LastIndexOf('/')]);
            var variant = example.Variants[int.Parse(name[(name.LastIndexOf('/') + 1)..], CultureInfo.InvariantCulture)];
            var c = VerifiedSpecExampleTest.Bind(DiagnosticCorpus.Source(example, variant));
            Assert.True(c.Binding.Result.IsComplete, name);
            (reader, module) = (c, c.Kotonoha);
        }
        else
        {
            (reader, module) = SemanticSnapshotTest.Bind(name); // "library": the frozen library's module, read through its reader (U3).
        }

        HirTables.Publish(reader);
        var unset = BuiltByTheirRow(module).Where(static x => HirTables.PlanOf(x).Adjust.Acquire is HirAcquire.Unset or HirAcquire.Failed);
        Assert.Empty(unset.Select(static x => $"{x.Span.Start} {x}"));
        var untyped = HeldByTheirRow(module).Where(static x => HirTables.PlanOf(x).DiscardedType is null);
        Assert.Empty(untyped.Select(static x => $"{x.Span.Start} {x}"));
    }

    // The Places the MIR builder acquires by their plan row (MirBuilder.Into's Place case): a Place no consumer's Adjust takes (a
    // discarded item, or an item no consumer took), or a group's operand in Discard Context, as the publisher writes them.
    private static IEnumerable<Koto> BuiltByTheirRow(Kotonoha module) => Reachable(module).Where(static x =>
        HirTables.Op(x) is HirOp.Name or HirOp.Field or HirOp.Index or HirOp.Deref or HirOp.Call &&
        HirTables.PlaceOf(x).Kind is not (HirPlaceKind.Unset or HirPlaceKind.Value) && (HirTables.AdjustOf(x).Acquire == HirAcquire.Unset ||
        (x.Parent is { } parent && HirTables.Op(parent) == HirOp.Group && !Binding.IsValueContext(x))));

    // The Places the MIR builder holds by their row's Type (MirBuilder.Held, DECISIONS BU-98): a Place outside any group that a container
    // discards (no consumer's Adjust takes it, in Discard Context) or an explicit discard takes, as the publisher writes them.
    private static IEnumerable<Koto> HeldByTheirRow(Kotonoha module) => Reachable(module).Where(static x =>
        HirTables.PlaceOf(x).Kind is not (HirPlaceKind.Unset or HirPlaceKind.Value) && x.Parent is not ParenthesizedKoto &&
        (x.Parent is DiscardKoto || (HirTables.AdjustOf(x).Acquire == HirAcquire.Unset && !Binding.IsValueContext(x))));
}
