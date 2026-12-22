// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 15.6.4 step 3, 15.6.5, 3.8, 10.8 (PLAN G3012, DECISIONS R7-M599): an argument of Type Never fits its input without being an instance
// of the input's Type, so it proves nothing for the input's well-formedness and the call proves it, as `.None` there does. Labelled from
// SPEC before any build's output (artifacts/units/g3012/labels.tsv).
public partial class CallOriginRelationTest
{
    private const string NeverRelated = "Option<ref/(ref/i32 during k0) during q>";

    private const string NeverRelatedHead = "Option<ref/(ref/i32 during b) during a>";

    private const string NeverCaller = "func f(kk: ref/i32 during k0, qq: ref/i32 during q) -> ref/i32 during q\n#";

    private const string NeverClosure = "    let d = func [] (w: " + NeverRelated + ") -> " + NeverRelated + " => w\n";

    // Two inputs that fix `a` and `b` of a declared function, invariantly, and the arguments of f that fix them to q and k0.
    private const string NeverFixing = "fa: (ref/i32 during a) -> ref/i32 during a, fb: (ref/i32 during b) -> ref/i32 during b";

    private const string NeverFixed = "    let fa = func [] (x: ref/i32 during q) -> ref/i32 during q => x\n    let fb = func [] (x: ref/i32 during k0) -> ref/i32 during k0 => x\n";

    private const string NeverFunction = "func mk(" + NeverFixing + ", w: " + NeverRelatedHead + ") -> " + NeverRelatedHead + " => w\n";

    private const string NeverFields = "    public let fa: (ref/i32 during a) -> ref/i32 during a\n    public let fb: (ref/i32 during b) -> ref/i32 during b\n" +
        "    public init(" + NeverFixing + ")\n        self.fa = fa@move\n        self.fb = fb@move\n";

    private const string NeverMethod = "struct Kt {a, b}\n" + NeverFields + "    public func mk(self: ref/Self, w: " + NeverRelatedHead + ") -> " + NeverRelatedHead + " => w\n";

    private const string NeverVirtual = "open struct Kt {a, b}\n" + NeverFields + "    public virtual func mk(self: objref/Self, w: " + NeverRelatedHead + ") -> " + NeverRelatedHead + " => w\n";

    private const string NeverRequirement = "contract Mkr\n    func mk(self: ref/Self, " + NeverFixing + ", w: " + NeverRelatedHead + ") -> " + NeverRelatedHead + "\n" +
        "func f<M>(kk: ref/i32 during k0, qq: ref/i32 during q, m: ref/M) -> ref/i32 during q\n    M is Mkr\n    M is Owned\n#";

    private const string NeverBase = "open struct Bs\n    public let n: i32\n    public init(" + NeverFixing + ", w: " + NeverRelatedHead + ") => self.n = 1\nstruct Dv {q, k0}: Bs\n#" +
        "    public let x: ref/i32 during q\n    public let y: ref/i32 during k0\n";

    private const string NeverBaseCall = "public init(x: ref/i32 during q, y: ref/i32 during k0, fa: (ref/i32 during q) -> ref/i32 during q, fb: (ref/i32 during k0) -> ref/i32 during k0) : base(fa@move, fb@move, $abort(\"no\"))";

    private const string NeverClause = "struct Rel {a, b}\n    origin b outlives a\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
        "func mk(" + NeverFixing + ", w: Option<Rel{x}>) -> " + NeverRelatedHead + "\n    origin x.a == a\n    origin x.b == b\n    return .None\n";

    // The result's Type lends `k0 outlives q` to what reads it, so each reader below trusts what the call proved: a Closure that keeps the
    // result, and a function that takes it.
    private const string NeverKept = "    let g = func [o@move] (z: ref/i32 during k0) -> ref/i32 during q => z\n    return g(kk)\n";

    private const string NeverTwoLayers = "Option<(ref/(ref/i32 during k1) during q, ref/(ref/i32 during k0) during q)>";

    // Each call owes `k0 outlives q`, which only f's clause at `#` proves; the program without it was accepted before this rule and read freed
    // storage. The forms: each expression of Type Never, each callee and each premise a well-formed input asks for.
    [Theory]
    [InlineData("abort", NeverCaller, NeverClosure, "d($abort(\"no\"))")]
    [InlineData("return", NeverCaller, NeverClosure, "d(return qq)")]
    [InlineData("call", "func stop() -> Never => $abort(\"no\")\n" + NeverCaller, NeverClosure, "d(stop())")]
    [InlineData("selection", NeverCaller, NeverClosure, "d(if qq@follow > 200 => return qq else => $abort(\"no\"))")]
    [InlineData("nested-call", NeverCaller, NeverClosure + "    let e = func [] (w: " + NeverRelated + ") -> " + NeverRelated + " => w\n", "d(e($abort(\"no\")))")]
    [InlineData("function-value", NeverCaller, "    let d: (" + NeverRelated + ") -> " + NeverRelated + " = func [] (w: " + NeverRelated + ") -> " + NeverRelated + " => w\n", "d($abort(\"no\"))")]
    [InlineData("nested-function", NeverCaller, "    func nf<T>(x: T, w: " + NeverRelated + ") -> " + NeverRelated + " => w\n", "nf(1, $abort(\"no\"))")]
    [InlineData("function", NeverFunction + NeverCaller, NeverFixed, "mk(fa, fb, $abort(\"no\"))")]
    [InlineData("item", NeverFunction + NeverCaller, NeverFixed + "    let d = mk\n", "d(fa, fb, $abort(\"no\"))")]
    [InlineData("method", NeverMethod + NeverCaller, NeverFixed + "    let kit = Kt.init(fa, fb)\n", "kit.mk($abort(\"no\"))")]
    [InlineData("virtual", NeverVirtual + NeverCaller, NeverFixed + "    let kit = Kt.init(fa, fb)@obj\n", "kit.mk($abort(\"no\"))")]
    [InlineData("requirement", NeverRequirement, NeverFixed, "m.mk(fa, fb, $abort(\"no\"))")]
    [InlineData("declared-clause", NeverClause + NeverCaller, NeverFixed, "mk(fa, fb, $abort(\"no\"))")]
    [InlineData("formation", "struct Rr<T> {b}\n    public let d: ref/T during b\n" + NeverCaller, "    let d = func [] (w: Option<Rr<ref/i32 during k0> during q>) -> " + NeverRelated + " => .None\n", "d($abort(\"no\"))")]
    [InlineData("second-input", NeverCaller, "    let d = func [] (w: Option<ref/(ref/i32 during q) during q>, v: " + NeverRelated + ") -> " + NeverRelated + " => v\n", "d($abort(\"no\"), $abort(\"no\"))")]
    [InlineData("second-premise", "func f(kk: ref/i32 during k0, qq: ref/i32 during q, hh: ref/i32 during k1) -> ref/i32 during q\n    origin k1 outlives q\n#", "    let d = func [] (w: " + NeverTwoLayers + ") -> " + NeverTwoLayers + " => w\n", "d($abort(\"no\"))")]
    public void AnArgumentThatNeverReturnsProvesNothingForItsInput(string form, string head, string callee, string call)
    {
        var line = "let o = if qq@follow > 100 => " + call + " else => .None";
        AssertOwesTheRelation(form, head + callee + "    " + line + "\n" + NeverKept, line);
    }

    // The same rule where the expression needs its own surroundings: a transfer inside a loop, a `try`, a Place of Type Never (a payload and
    // a parameter), a reader that is a function and no Closure, and a generic body.
    [Theory]
    [InlineData("exit", NeverCaller + "    loop\n        let d = func [] (w: " + NeverRelated + ") -> " + NeverRelated + " => w\n        let o = if qq@follow > 100 => d(exit) else => .None\n        let g = func [o@move] (z: ref/i32 during k0) -> ref/i32 during q => z\n        return g(kk)\n    return qq\n", "let o = if qq@follow > 100 => d(exit) else => .None")]
    [InlineData("try", "func f(kk: ref/i32 during k0, qq: ref/i32 during q) -> Option<ref/i32 during q>\n#" + NeverClosure + "    let nv: Option<Never> = .None\n    let o = if qq@follow > 100 => d(try nv) else => .None\n    let g = func [o@move] (z: ref/i32 during k0) -> ref/i32 during q => z\n    return .Some(g(kk))\n", "let o = if qq@follow > 100 => d(try nv) else => .None")]
    [InlineData("payload", NeverCaller + NeverClosure + "    let nv: Option<Never> = .None\n    let o = match nv@move\n        .Some(let n) => d(n)\n        _ => .None\n" + NeverKept, ".Some(let n) => d(n)")]
    [InlineData("parameter", NeverCaller + "    let h = func [] (n: Never)\n        let d = func [] (w: " + NeverRelated + ") -> " + NeverRelated + " => w\n        return d(n)\n    let o = if qq@follow > 100 => h($abort(\"no\")) else => .None\n" + NeverKept, "return d(n)")]
    [InlineData("function-reader", "func lend(" + NeverFixing + ", w: " + NeverRelatedHead + ", z: ref/i32 during b) -> ref/i32 during a => z\n" + NeverCaller + NeverFixed + NeverClosure + "    let o = if qq@follow > 100 => d($abort(\"no\")) else => .None\n    return lend(fa, fb, o, kk)\n", "let o = if qq@follow > 100 => d($abort(\"no\")) else => .None")]
    [InlineData("base-constructor", NeverBase + "    " + NeverBaseCall + "\n        self.x = x\n        self.y = y\n", NeverBaseCall)]
    [InlineData("generic-body", "func body<T>(z: ref/T during k0, r: ref/i32 during q, h: (Option<ref/(ref/T during k0) during q>) -> i32) -> i32\n#    return if r@follow > 100 => h($abort(\"no\")) else => 1\n", "return if r@follow > 100 => h($abort(\"no\")) else => 1")]
    public void AnExpressionOfTypeNeverProvesNothingInItsSurroundings(string form, string program, string line)
        => AssertOwesTheRelation(form, program, line);

    // A part of Type Never beside another part of a Tuple or Dictionary literal: its position is asked as the other parts' are. `...` is
    // UninitializedPlace_Kd, the false record of PLAN G1768, which the valid twin has too: with G1768 the first loses `...` and the second is
    // accepted.
    [Theory]
    [InlineData("tuple", "(" + NeverRelated + ", i32)", "d(($abort(\"no\"), 1))")]
    [InlineData("tuple-last", "(i32, " + NeverRelated + ")", "d((1, $abort(\"no\")))")]
    [InlineData("dictionary", "Dictionary<string, ref/(ref/i32 during k0) during q>", "d([\"a\": $abort(\"no\")])")]
    public void APartThatNeverReturnsProvesNothingForItsPosition(string form, string input, string call)
    {
        var line = "let o = if qq@follow > 100 => " + call + " else => .None";
        var program = NeverCaller + "    let d = func [] (w: " + input + ") -> " + NeverRelated + " => .None\n    " + line + "\n" + NeverKept + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", string.Empty), "UnprovenOriginRelation_Kd: " + line + " | ...");
        Assert.DoesNotContain(DiagnosticCorpus.Check(program.Replace("#", "    origin k0 outlives q\n")).Diagnostics, static x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd));
    }

    // Valid without a clause: the premise is proven by a branch beside the Never one or by another argument, whose Types are premises of f; by
    // the call's own solution, which shortens `b` or opens the omitted Origins; or `T` comes from the other argument alone.
    [Theory]
    [InlineData("other-branch", "func f(kk: ref/i32 during k0, qq: ref/i32 during q, pp: " + NeverRelated + ") -> ref/i32 during q\n" + NeverClosure + "    let o = if qq@follow > 100 => d(if qq@follow > 200 => pp else => $abort(\"no\")) else => .None\n" + NeverKept)]
    [InlineData("other-argument", "func mk(" + NeverFixing + ", w: " + NeverRelatedHead + ", v: " + NeverRelatedHead + ") -> " + NeverRelatedHead + " => v\nfunc f(kk: ref/i32 during k0, qq: ref/i32 during q, pp: " + NeverRelated + ") -> ref/i32 during q\n" + NeverFixed + "    let o = if qq@follow > 100 => mk(fa, fb, pp, $abort(\"no\")) else => .None\n" + NeverKept)]
    [InlineData("shortened", "func mix(x: ref/i32 during a, y: ref/i32 during b, w: " + NeverRelatedHead + ") -> i32 => 0\nfunc f(kk: ref/i32 during k0, qq: ref/i32 during q) -> i32 => if qq@follow > 100 => mix(qq, kk, $abort(\"no\")) else => 1\n")]
    [InlineData("omitted", "func f(qq: ref/i32 during q) -> i32\n    let d = func [] (w: Option<ref/(ref/i32)>) -> i32 => 0\n    return if qq@follow > 100 => d($abort(\"no\")) else => 1\n")]
    [InlineData("inferred", "func own<T>(x: T, y: Option<T>) -> i32\n    T is Owned\n    return 1\nfunc f(qq: ref/i32 during q, s: ref/i32 during static) -> i32 => if qq@follow > 100 => own(s, $abort(\"no\")) else => 1\n")]
    [InlineData("generic", "func wrap<T>(x: T, w: Option<ref/T during a>, y: ref/i32 during a) -> Option<ref/T during a> => w\nfunc f(qq: ref/i32 during q) -> ref/i32 during q\n    let o = if qq@follow > 100 => wrap(qq, $abort(\"no\"), qq) else => .None\n    return qq\n")]
    public void AnInputProvenOtherwiseTakesAnArgumentThatNeverReturns(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, string.Empty);

    private static void AssertOwesTheRelation(string form, string program, string line)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", string.Empty) + Main, "UnprovenOriginRelation_Kd: " + line);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("#", "    origin k0 outlives q\n") + Main, string.Empty);
    }
}
