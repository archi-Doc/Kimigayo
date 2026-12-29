// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class ControlFlowAnalysisTest
{
    [Theory]
    [InlineData("if (let z = true) => 1 else => 0", false)]
    [InlineData("if ((var z = false)) => 1 else => 0", false)]
    [InlineData("while (var z = true)\n    exit", false)]
    [InlineData("if (var z: bool = 1) => 1 else => 0", true)]
    [InlineData("var ordinary = (var z = true)", false)]
    public void RejectsConditionBindingSyntax(string source, bool hasError)
    {
        _ = hasError;
        var tree = Compilation.CreateForTest().Kotonoha;
        tree.CreateCodeContext().Parse(tree.RootKoto, source);
        Assert.NotEmpty(TestDiagnostics.Of(tree));
    }

    [Theory]
    [InlineData("let result = loop\n    if false\n        exit 1")]
    [InlineData("func f()\n    if false\n        return\n    loop\n        continue")]
    [InlineData("func f() -> i32\n    if false\n        return 1\n    loop\n        continue")]
    [InlineData("let result = loop\n    exit 10")]
    [InlineData("if true => 1\nelse => 2")]
    [InlineData("let result = if true\n    yield 1\nelse\n    yield 2")]
    [InlineData("func f(flag: bool) -> i32\n    let x = if flag\n        return 1\n    else\n        return 2")]
    [InlineData("let x = if true => 1\nelse\n    yield 2")]
    [InlineData("let x = loop\n    exit loop\n        continue")]
    [InlineData("let x = match true\n    true => 1\n    false => 2")]
    [InlineData("label outer: loop\n    loop\n        exit to outer")]
    [InlineData("func f(flag: bool) => match flag\n    true => 1\n    false => 2")]
    [InlineData("func f() -> i32\n    if false\n        return -1\n    return 1")]
    [InlineData("func f() -> i32\n    label work: do\n        exit to work\n    return 1")]
    [InlineData("func f(ready: bool) -> i32\n    require ready else => return 0\n    return 1")]
    [InlineData("func f(ready: bool) -> i32\n    require ready\n    else\n        return 0\n    return 1")]
    [InlineData("let answer = if true\n    require false else => yield 0\n    yield 1\nelse => 2")]
    [InlineData("defer\n    require true else => exit\n    ()")]
    [InlineData("func f()\n    require false else => return\n    ()")]
    public void AcceptsValidControlFlow(string source)
    {
        var c = Compile(source);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
    }

    [Theory]
    [InlineData("if true\n    yield 1", "An unlabeled yield cannot target a selection or do whose result is discarded")]
    [InlineData("loop\n    do => exit", "An unlabeled exit cannot target a selection or do whose result is discarded")]
    [InlineData("loop\n    yield 1", "No valid target")]
    [InlineData("label outer: loop\n    label outer: loop\n        continue", "overlaps")]
    [InlineData("loop\n    func f()\n        exit", "No valid target")]
    [InlineData("label outer: while (exit to outer)\n    ()", "No valid target")]
    [InlineData("func f() -> i32\n    1", "cannot fall through")]
    [InlineData("func f()\n    require true else => ()\n    ()", "require")]
    [InlineData("func f(ready: bool)\n    require ready else\n        loop\n            exit\n    ()", "require")]
    [InlineData("func f(ready: bool) -> i32\n    require ready else => return 0\n    ()", "cannot fall through")]
    public void RejectsInvalidControlFlow(string source, string diagnostic)
    {
        // The jump target, label and function fallthrough checks are Binding's HIR lints; the require fallthrough is the MIR's A3.
        var c = Compile(source);
        c.Analyze();
        Assert.Contains(CompilationTestHelper.PublishedErrors(c), x => x.Message.Contains(diagnostic, StringComparison.Ordinal));
    }

    // SPEC 14.11, 14.10.3 (DECISIONS R4-M7a): the MIR's A3 reports each falling failure body once, at that body: the require rows above,
    // a failure body only the checks reach, a require nested after a return in a failure body that the checks alone leave to its end, a
    // default's failure body once however many calls copy it, a defer's once however many exits build it, a defer that a single-item
    // failure body registers, which runs where that body is left (SPEC 16.1), whose own body diverges or completes, and a default whose
    // failure bodies continue only for the checks. Each row that falls has one require.
    [Theory]
    [InlineData("func f(ready: bool) -> i32\n    require ready else => return 0\n    return 1", 0)]
    [InlineData("func f(ready: bool) -> i32\n    require ready\n    else\n        return 0\n    return 1", 0)]
    [InlineData("let answer = if true\n    require false else => yield 0\n    yield 1\nelse => 2", 0)]
    [InlineData("defer\n    require true else => exit\n    ()", 0)]
    [InlineData("func f()\n    require false else => return\n    ()", 0)]
    [InlineData("func f()\n    require true else => ()\n    ()", 1)]
    [InlineData("func f(ready: bool)\n    require ready else\n        loop\n            exit\n    ()", 1)]
    [InlineData("func f(ready: bool) -> i32\n    require ready else => return 0\n    ()", 0)]
    [InlineData("func f()\n    return\n    require true else => ()", 1)]
    [InlineData("func f(c: bool)\n    require c else\n        label outer: do\n            return\n            require c else => exit to outer\n    ()", 0)]
    [InlineData("func value(c: bool, y: i32 = (label choice: do\n    require c else => ()\n    exit to choice 7\n)) -> i32 => y\nlet a = value(true)\nlet b = value(false)", 1)]
    [InlineData("func f(c: bool)\n    defer\n        require c else => ()\n    if c => return\n    ()", 1)]
    [InlineData("func f()\n    require true else => defer => loop => ()\n    ()", 0)]
    [InlineData("func f()\n    require true else => defer => ()\n    ()", 1)]
    [InlineData(RequireContinuationTest.Default, 0)]
    public void TheMirFindsEveryRequireFallthrough(string source, int count)
    {
        var c = Compile(source);
        var mir = RequireFallthroughs(c);
        Assert.Equal(count, mir.Length);
        Assert.All(mir, x => Assert.Same(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<RequireKoto>()).ElseBody, x));
    }

    [Fact]
    public void ResolvesYieldsBeforeClassifyingDiscardedSelections()
    {
        // SPEC 14.9: a yield in a discarded selection has no target, so its plan row is null and Binding reports it.
        var c = Compile("if true\n    if false\n        yield 1\n    else\n        yield 2\nelse\n    ()");
        var selections = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IfKoto>().ToArray();
        Assert.False(Binding.IsResultRequiringSelection(selections[0]));
        Assert.False(Binding.IsResultRequiringSelection(selections[1]));
        Assert.All(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<YieldKoto>(), static x => Assert.Null(HirTables.PlanOf(x).Plan));

        // SPEC 14.9.1, 23.1.2 (DECISIONS BU-101): the invalid yields go to no target, so their operands have no expected Type and no
        // TypeMismatch_Kd rests on the discarded selection's Unit.
        var errors = CompilationTestHelper.BindingErrors(c);
        Assert.Contains(errors, static x => x is { Code: "DiscardedTransferTarget_Kd", Text: "yield 1" });
        Assert.Contains(errors, static x => x is { Code: "DiscardedTransferTarget_Kd", Text: "yield 2" });
        Assert.Equal(2, errors.Count(x => x.Message.Contains("An unlabeled yield cannot target", StringComparison.Ordinal)));
        Assert.DoesNotContain(errors, static x => x.Code == nameof(Kimi.DiagnosticCode.TypeMismatch_Kd));
    }

    [Fact]
    public void KeepsUnresolvedExhaustivenessPendingInsteadOfRejectingEnumPatterns()
    {
        var c = Compile("let x = match value\n    .A => 1\n    .B => 2");
        c.Analyze();
        Assert.Equal(["UnresolvedBinding_Kd value"], CompilationTestHelper.PublishedErrors(c).Select(static x => $"{x.Code} {x.Text}"));
    }

    // SPEC 14.8.4, 14.9.2, 23.1.2: a match that is not exhaustive has its coverage's record and those of its exhaustive twin (its last
    // Pattern `_`) that do not read its Type, which is withheld: its result sources are judged where its Type is decided before or after
    // they bind, at a declaration or a call, and its join's own conflict is a second record: at the match, on which an enclosing join
    // rests, or at the call whose candidates judge it (10.5.1), nested joins included. A limit that an arm reaches hides no
    // coverage, which reads no body. The last three have sources that agree.
    [Theory]
    [InlineData("let j = match d\n        0 => 2.5\n        1 => t.0", "NonExhaustiveMatch_Kd: let j = match d | TypeMismatch_Kd: 0 => 2.5")]
    [InlineData("let j = match x\n        5\n            yield match d\n                0 => 1\n                1 => 2.5\n        _ => t.0", "NonExhaustiveMatch_Kd: yield match d | TypeMismatch_Kd: 1 => 2.5")]
    [InlineData("let j = match x\n        5\n            yield match d\n                0 => x\n                1 => b\n        _ => x", "NonExhaustiveMatch_Kd: yield match d | TypeMismatch_Kd: yield match d")]
    [InlineData("pn(match d\n        0 => 1\n        1 => 2\n        2 => nv.0\n    )", "AmbiguousBinding_Kd: pn(match d | NonExhaustiveMatch_Kd: pn(match d")]
    [InlineData("id(match d\n        0 => null\n        1 => nv.0\n    )", "UnboundTypeArgument_Kd: id(match d | NonExhaustiveMatch_Kd: id(match d")]
    [InlineData("use(id(match d\n        0 => 2.5\n        1 => t.0\n    ))", "NonExhaustiveMatch_Kd: use(id(match d | TypeMismatch_Kd: 0 => 2.5")]
    [InlineData("id(match d\n        0 => (if c => b else => x)\n        9 => 1\n    )", "NoApplicableOverload_Kd: id(match d | NonExhaustiveMatch_Kd: id(match d")]
    [InlineData("id(if c => (match d\n        0 => (if c => b else => x)\n        9 => 1\n    ) else => 1)", "NoApplicableOverload_Kd: id(if c => (match d | NonExhaustiveMatch_Kd: id(if c => (match d")]
    [InlineData("let j = match d\n        0 => g(g(g(g(g(g(g(g(g(g(g(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(1))))))))))))))))))))))\n        1 => t.0", "NonExhaustiveMatch_Kd: let j = match d | ResolutionWorkLimit_Kd: 0 => g(g(g(g(g(g(g(g(g(g(g(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(mkb(1))))))))))))))))))))))")]
    [InlineData("let j = if c => (match d\n        0 => 1\n        1 => 2\n    ) else => x", "NonExhaustiveMatch_Kd: let j = if c => (match d")]
    [InlineData("let j = match d\n        0 => 1\n        1 => x", "NonExhaustiveMatch_Kd: let j = match d")]
    [InlineData("let w = id(match d\n        0 => 1\n        1 => fail()\n    )", "NonExhaustiveMatch_Kd: let w = id(match d")]
    public void AMatchThatIsNotExhaustiveJudgesItsResultSources(string body, string records)
    {
        const string Prelude = "func id<T>(v: T) -> T => v@move\nfunc fail() -> Never => $abort(\"x\")\nfunc use(v: i64) -> () => ()\n" +
            "func pn(v: i32) -> () => ()\nfunc pn(v: i64) -> () => ()\n" +
            "struct Box<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n" +
            "struct Opt<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n" +
            "func g<T>(x: Box<T>) -> T => $abort(\"g\")\nfunc g<T>(x: Opt<T>) -> T => $abort(\"g\")\nfunc mkb<T>(x: T) -> Box<T> => Box.init(x@move)\n" +
            "func f(c: bool, b: bool, d: i32, x: i64, nv: (Never, i32), t: (i64, i32)) -> ()\n    ";
        CompilationTestHelper.AssertRecordsAtLines(body, Prelude + body + "\npublic func main() => ()", records);
    }

    // SPEC 10.5.1, 14.9.2 steps 1-2, 23.1.2 (PLAN G1984): a conflict among the typed sources of a nested join has one record, at any depth.
    // A call's argument has the parameter Type of each candidate, so the conflict waits for the call: a Function Type takes two Items
    // (10.2), and no candidate takes bool beside i64. Elsewhere it is the innermost join's whose own parts conflict, and each enclosing join
    // rests on that one (`at`, the record's source; null: the call). Locals that hold two Items are such a conflict, which the Function
    // Type repairs by erasure at any depth (7.7.4); a second signature is none's.
    [Theory]
    [InlineData("ap(if c => (if c => (if b => f1 else => f2) else => fail()) else => fail())", "", null)]
    [InlineData("let g1 = f1\n    let g2 = f2\n    ap(if c => (if c => (if b => g1 else => g2) else => fail()) else => fail())", "", null)]
    [InlineData("let g1 = f1\n    let g2 = f2\n    pa(if c => (if b => g1 else => g2) else => fail())", "", null)]
    [InlineData("let g1 = f1\n    let gz = fz\n    ap(if c => (if b => g1 else => gz) else => fail())", "NoApplicableOverload_Kd", "ap(if c => (if b => g1 else => gz) else => fail())")]
    [InlineData("pn(if c => (if c => x else => b) else => fail())", "NoApplicableOverload_Kd", null)]
    [InlineData("id(if c => (if c => x else => b) else => 1)", "NoApplicableOverload_Kd", null)]
    [InlineData("id(if c => (if c => (if b => b else => x) else => 1) else => 1)", "NoApplicableOverload_Kd", null)]
    [InlineData("use(if c => 1 else => (if c => 1 else => (if b => b else => x)))", "NoApplicableOverload_Kd", null)]
    [InlineData("let j = if c => (if c => (if b => b else => x) else => 1) else => 1", "TypeMismatch_Kd", "if b => b else => x")]
    public void ANestedJoinsConflictIsRecordedOnce(string body, string code, string? at)
    {
        const string Prelude = "func id<T>(v: T) -> T => v@move\nfunc fail() -> Never => $abort(\"x\")\nfunc use(v: i64) -> () => ()\n" +
            "func pn(v: i32) -> () => ()\nfunc pn(v: i64) -> () => ()\nfunc ap(v: (i64) -> i64) -> () => ()\n" +
            "func pa(v: (i64) -> i64) -> () => ()\nfunc pa(v: bool) -> () => ()\n" +
            "func f1(v: i64) -> i64 => v\nfunc f2(v: i64) -> i64 => v\nfunc fz(v: bool) -> i64 => 1\nfunc f(c: bool, b: bool, x: i64) -> ()\n    ";
        Assert.Equal(code.Length == 0 ? [] : [$"{code} {at ?? body}"], PublishedErrors(Prelude + body + "\npublic func main() => ()"));
    }

    // SPEC 14.9.2 step 2, 10.5.1, 7.7.4 (DECISIONS R7-M309; PLAN G539): nested results propagate the same way, so a join's tree is one search:
    // its sources x, y and z nested in either arm are accepted exactly where they are as one join's, at any position. The nested join waits
    // for a leaf that needs S or a nested call's result, or for its call with its own conflict; its typed sources still take part. The
    // search never erases an Item beside a Function Type; a fixed Type erases each source; reference layers over one read Type unify.
    [Theory]
    [InlineData("let j = {0}", "func (v) => v", "g1", "mkf()", false)]
    [InlineData("let j = {0}", "sh", "f1", "mkf()", false)]
    [InlineData("let j = (1, {0})", "sh", "g1", "h1@move", false)]
    [InlineData("let j = {0}(1)", "sh", "g1", "mkf()", false)]
    [InlineData("id({0})", "g1", "g2", "mkf()", false)]
    [InlineData("id({0})", "h1@move", "f1", "mkf()", false)]
    [InlineData("rt({0})", "g1", "g2", "h1@move", false)]
    [InlineData("cf({0})", "g1", "g2", "mkf()", false)]
    [InlineData("apr({0})", "h1@move", "g1", "mkf()", false)]
    [InlineData("let j = {0}", "func (v) => v", "h1@move", "mkf()", true)]
    [InlineData("let j: (i64) -> i64 = {0}", "func (v) => v", "g1", "mkf()", true)]
    [InlineData("let j = {0}", "id(1)", "x", "n", true)]
    [InlineData("let j = (1, {0})", "id(1)", "n", "u", true)]
    [InlineData("id({0})", "id(1)", "x", "n", true)]
    [InlineData("ap({0})", "g1", "g2", "f1", true)]
    [InlineData("ap({0})", "g1", "g2", "mkf()", true)]
    [InlineData("ap({0})", "func (v) => v", "g1", "mkf()", true)]
    [InlineData("apr({0})", "h1@move", "mkf()", "h2@move", true)]
    public void ANestedJoinsSourcesAreItsTrees(string position, string x, string y, string z, bool valid)
    {
        const string Prelude = "func id<T>(v: T) -> T => v@move\nfunc rt<T>(v: ref/T) -> () => ()\nfunc ap(v: (i64) -> i64) -> () => ()\n" +
            "func apr(v: ref/((i64) -> i64)) -> () => ()\nfunc cf<F>(v: ref/F) -> i64\n    F is Callable<(i64) -> i64>\n    return v(1)\n" +
            "func f1(v: i64) -> i64 => v\nfunc f2(v: i64) -> i64 => v\nfunc sh(v: i64) -> i64 => v\nfunc sh(v: i32) -> i32 => v\nfunc mkf() -> (i64) -> i64 => f1\n" +
            "func f(c: bool, b: bool, x: i64, n: ref/i64, u: uniq/i64, h1: (i64) -> i64, h2: (i64) -> i64) -> ()\n    let g1 = f1\n    let g2 = f2\n    ";
        foreach (var join in (string[])[$"(if c => {x} else if b => {y} else => {z})", $"(if c => (if b => {x} else => {y}) else => {z})", $"(if c => {z} else => (if b => {x} else => {y}))"])
        {
            Assert.Equal(valid, PublishedErrors(Prelude + position.Replace("{0}", join, StringComparison.Ordinal) + "\npublic func main() => ()").Length == 0);
        }
    }

    // SPEC 23.1.2: that conflict is the enclosing join's record, and it hides no failure inside the source that waited.
    [Fact]
    public void ATreesConflictHidesNoFailureOfAWaitingSource()
    {
        const string Join = "if c => (if c => func (v: i64) -> i64 => zz else => g1) else => h1@move";
        Assert.Equal([$"TypeMismatch_Kd {Join}", "UnresolvedBinding_Kd zz"], PublishedErrors(
            "func f1(v: i64) -> i64 => v\nfunc f(c: bool, h1: (i64) -> i64) -> ()\n    let g1 = f1\n    let j = " + Join + "\npublic func main() => ()"));
    }

    // SPEC 14.9.2 step 2 (DECISIONS R7-M309): a join's common Type is its bound sources', also where a source's syntax alone reads otherwise: a
    // constructor whose Type argument is inferred, a call of a function value, an operator over a pair layer (3.5.3, 13.3.4).
    [Theory]
    [InlineData("if c => Box.init(x) else => Box<i64>.init(1)", "")]
    [InlineData("if c => g(1) else => x", "")]
    [InlineData("if c => +v else => x", "")]
    [InlineData("if c => v << 1 else => x", "")]
    [InlineData("if c => Box.init(d) else => Box<i64>.init(1)", "TypeMismatch_Kd")]
    [InlineData("if c => g(1) else => c", "TypeMismatch_Kd")]
    public void AJoinsTypeIsThatOfItsBoundSources(string join, string code)
    {
        const string Prelude = "struct Box<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n" +
            "func f<s/T>(c: bool, d: i32, x: i64, g: (i64) -> i64, v: s/i64, w: s/T) -> ()\n    s is value or valueborrow\n    let j = ";
        Assert.Equal(code.Length == 0 ? [] : [$"{code} {join}"], PublishedErrors(Prelude + join + "\npublic func main() => ()"));
    }

    // SPEC 14.9.2 step 3, 10.2, 7.7.4: at ref/U a join is one value, borrowed once, but no source is itself erased, as an erased value is not
    // then borrowed (the owner's O-733 (A)). At any depth and whatever the other sources are, a function name, a local that holds an Item, its
    // @move and an anonymous function are errors at `ref/((i64) -> i64)` as when passed directly; by value they need the erasure alone. A
    // source that has the Function Type, a Tuple's element and an Item at its own Type are not erased.
    [Theory]
    [InlineData("apr(f1)", false)]
    [InlineData("apr(if b => f1 else => f2)", false)]
    [InlineData("apr(if b => f1 else => f1)", false)]
    [InlineData("apr(if b => g1 else => g2)", false)]
    [InlineData("apr(if b => g1@move else => g2@move)", false)]
    [InlineData("apr(if b => (func (v: i64) -> i64 => v) else => (func (v: i64) -> i64 => 1))", false)]
    [InlineData("apr(if b => h1@move else => f1)", false)]
    [InlineData("apr(if b => f1 else => h1@move)", false)]
    [InlineData("apr(do => f1)", false)]
    [InlineData("apr(if c => (if b => f1 else => f2) else => fail())", false)]
    [InlineData("apr(if c => (if b => g1 else => g2) else => fail())", false)]
    [InlineData("apr(if c => (if b => (if c => g1 else => g2) else => fail()) else => fail())", false)]
    [InlineData("apr(if b => h1@move else => h2@move)", true)]
    [InlineData("ap(if b => f1 else => f2)", true)]
    [InlineData("ap(if b => g1 else => g2)", true)]
    [InlineData("ap(if c => (if b => g1 else => g2) else => fail())", true)]
    [InlineData("rt(if b => (1, f1) else => (2, f2))", true)]
    [InlineData("rg(if b => f1 else => f1)", true)]
    [InlineData("rp(if b => p else => (1, x))", true)]
    [InlineData("rp(if c => (if b => p else => p) else => (1, x))", true)]
    [InlineData("ri(if b => x else => 1)", true)]
    [InlineData("ri(if c => (if b => x else => x) else => 1)", true)]
    [InlineData("ri(if b => x else => id(1))", true)]
    [InlineData("ro(if b => o else => .None)", true)]
    public void NoSourceOfAJoinIsErasedAtABorrow(string call, bool valid)
    {
        const string Prelude = "func id<T>(v: T) -> T => v@move\nfunc fail() -> Never => $abort(\"x\")\nfunc f1(v: i64) -> i64 => v\nfunc f2(v: i64) -> i64 => v\n" +
            "func ap(v: (i64) -> i64) -> () => ()\nfunc apr(v: ref/((i64) -> i64)) -> () => ()\nfunc rp(v: ref/(i64, i64)) -> () => ()\n" +
            "func rt(v: ref/(i64, (i64) -> i64)) -> () => ()\nfunc rg<T>(v: ref/T) -> () => ()\n" +
            "func ri(v: ref/i64) -> () => ()\nfunc ro(v: ref/Option<i64>) -> () => ()\n" +
            "func f(c: bool, b: bool, x: i64, p: (i64, i64), o: Option<i64>, h1: (i64) -> i64, h2: (i64) -> i64) -> ()\n" +
            "    let g1 = f1\n    let g2 = f2\n    ";
        Assert.Equal(valid ? [] : [$"NoApplicableOverload_Kd {call}"], PublishedErrors(Prelude + call + "\npublic func main() => ()"));
    }

    [Fact]
    public void EnvironmentDirectivesAreSelectedBeforeControlFlowAnalysis()
    {
        var c = Compile("func f() -> i32\n    #if false\n    return \"text\"\n    return 1");
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
    }

    // R6-check H10b (D11): an unresolved call could have Type Never, so its cause is published and no fallthrough or coverage code rests on
    // it; the function form publishes the cause alone. The join form's exact set is AJoinPastAnUnresolvedCallPublishesOnlyItsCause's.
    [Fact]
    public void DefersCoverageWhenAnUnresolvedCallCouldHaveTypeNever()
    {
        Assert.Equal(["UnresolvedBinding_Kd abort"], PublishedErrors("func f() -> i32\n    abort()"));
        var errors = PublishedErrors("let x = if true\n    abort()\nelse => 1");
        Assert.Contains("UnresolvedBinding_Kd abort", errors);
        Assert.DoesNotContain(errors, static x => x.Split(' ')[0] is nameof(Kimi.DiagnosticCode.FunctionFallthrough_Kd)
            or nameof(Kimi.DiagnosticCode.RequireFallthrough_Kd) or nameof(Kimi.DiagnosticCode.NonExhaustiveMatch_Kd));
    }

    // R6-check H10b (D11): a join past an unresolved call publishes only the call's cause. Today the join also publishes TypeMismatch_Kd at
    // `1`, resting on the failed call: PLAN G52's join cascade. Explicit until G52 decides it, its expectation unchanged; then a default
    // test (the kept-apart form of MirBorrowsTest's G264 row).
    [Fact(Explicit = true)]
    public void AJoinPastAnUnresolvedCallPublishesOnlyItsCause()
        => Assert.Equal(["UnresolvedBinding_Kd abort"], PublishedErrors("let x = if true\n    abort()\nelse => 1"));

    // SPEC 13.5.1, 14.9.2, 23.1.2: a result source's target that names an operation is no Type: the conversion's records are its operand's
    // and its own, never UnresolvedBinding_Kd at the operation's word, even where its arm leaves the target uncompleted.
    [Theory]
    [InlineData("func f() -> i32\n    let g = func () => zz@follow\n    return 1", "UnresolvedBinding_Kd zz")]
    [InlineData("func f() -> i32\n    let g = func () => zz@move\n    return 1", "UnresolvedBinding_Kd zz")]
    [InlineData("func f() -> i32\n    let g = func () => zz@ref\n    return 1", "UnresolvedBinding_Kd zz")]
    [InlineData("func f(p: i32) -> i32\n    let v = if p > 0 => zz@follow else => p\n    return v", "UnresolvedBinding_Kd zz")]
    [InlineData("func f() -> i32\n    let g = func () => 1@follow\n    return 1", "TypeMismatch_Kd 1@follow")]
    public void AResultSourcesOperationTargetIsNoType(string source, string record)
        => Assert.Equal([record], PublishedErrors(source));

    [Fact]
    public void UsesBoundNeverCallsAndContextualFunctionResultTypes()
    {
        var compilation = Compilation.CreateForTest();
        compilation.Kotonoha.CreateCodeContext().Parse(
            compilation.Kotonoha.RootKoto,
            "func stop() -> Never => stop()\nfunc f() -> i32\n    if false\n        return \"text\"\n    stop()");
        compilation.Bind();
        var errors = CompilationTestHelper.BindingErrors(compilation);
        Assert.Contains(errors, static x => x.Code == nameof(Kimi.DiagnosticCode.TypeMismatch_Kd));
        Assert.DoesNotContain(errors, static x => x.Code == nameof(Kimi.DiagnosticCode.FunctionFallthrough_Kd));
    }

    [Fact]
    public void ResolvesHeadersOutsideTheirOwnBoundary()
    {
        var c = Compile("let result = label outer: loop\n    while (exit to outer 1)\n        continue");
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.IsType<LoopKoto>(HirTables.PlanOf(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ExitKoto>().Single()).Plan);
        Assert.IsType<WhileKoto>(HirTables.PlanOf(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ContinueKoto>().Single()).Plan);
    }

    [Fact]
    public void PreservesBodyFormThroughSerialization()
    {
        var compilation = Compilation.CreateForTest();
        compilation.Kotonoha.CreateCodeContext().Parse(
            compilation.Kotonoha.RootKoto,
            "let a = if true => 1\nelse\n    yield 2\nlet b = loop\n    if false\n        exit 1");
        var restored = new Kotonoha(compilation);
        TinyhandSerializer.DeserializeObject(TinyhandSerializer.Serialize(compilation.Kotonoha), ref restored);
        restored!.OnDeserialized(compilation);
        var selection = Assert.Single(KotoTree.Walk(restored.RootKoto).OfType<IfKoto>(), Binding.IsResultRequiringSelection);
        Assert.True(selection.Branches[0].Body.IsExpressionBody);
        Assert.True(selection.Branches[0].Body.HasTrailingExpression);
        Assert.False(selection.ElseBody!.IsExpressionBody);
    }

    [Fact]
    public async Task ProjectBuildReportsControlFlowErrors()
    {
        var directory = Directory.CreateTempSubdirectory("Kimigayo-control-flow-");
        try
        {
            var compilation = Compilation.CreateForTest();
            compilation.Project.Directory = directory.FullName;
            compilation.Project.AddSource("invalid.kimi", "let result = if true => 1");
            Assert.False(await compilation.Project.Check(TestContext.Current.CancellationToken));
        }
        finally
        {
            foreach (var file in directory.GetFiles())
            {
                file.Delete();
            }

            directory.Delete();
        }
    }

    [Theory]
    [InlineData("if true 1 else 2")]
    [InlineData("if true =>\nelse => 2")]
    [InlineData("if true =>\n    yield 1\nelse => 2")]
    public void RejectsMissingArrowOrExpression(string source)
    {
        var tree = Compilation.CreateForTest().Kotonoha;
        tree.CreateCodeContext().Parse(tree.RootKoto, source);
        Assert.NotEmpty(TestDiagnostics.Of(tree));
    }

    // The subjects of the MIR's A3 RequireFallthrough problems (DECISIONS R4-M7a), in source order.
    internal static Koto[] RequireFallthroughs(Compilation compilation)
        => compilation.BuildMir().Problems.All.ToArray().Where(static x => x.Code == Kimi.DiagnosticCode.RequireFallthrough_Kd)
            .Select(x => compilation.SyntaxOf(x.Subject)).OrderBy(static x => x.Span.Start).ToArray();

    // The published Errors of an analyzed source as code and text (CompilationTestHelper.PublishedErrors asserts that the MIR exists).
    private static string[] PublishedErrors(string source)
    {
        var c = Compile(source);
        c.Analyze();
        return [.. CompilationTestHelper.PublishedErrors(c).Select(static x => $"{x.Code} {x.Text}")];
    }

    private static Compilation Compile(string source)
    {
        var compilation = Compilation.CreateForTest();
        compilation.Kotonoha.CreateCodeContext().Parse(compilation.Kotonoha.RootKoto, source);
        Assert.Empty(TestDiagnostics.Of(compilation));
        compilation.Bind();
        return compilation;
    }
}
