// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler.Backend;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class GenericCallbackEmissionTest
{
    private const string FunctionTypeRun = "func first(v: ref/i32) -> ref/i32 => v\nfunc run<T>(f: (T) -> (), g: (T) -> (), h: T, k: T) -> ()\n    f(h@move)\n    g(k@move)\n" +
        "func use1(h: (ref/i32) -> ref/i32) -> ()\n    let n: i32 = 1\n    Console.writeLine(\"u1 \\(h(n@ref)@follow)\")\n" +
        "func use2(h: (ref/i32) -> ref/i32) -> ()\n    let n: i32 = 2\n    Console.writeLine(\"u2 \\(h(n@ref)@follow)\")\n" +
        "let h: (ref/i32) -> ref/i32 = first\nlet k: (ref/i32) -> ref/i32 = first\n";

    private const string KeptItself = "struct Res\n    let id: i32\n    public init(id: i32) => self.id = id\n    drop => Console.writeLine(\"drop \\(self.id)\")\n" +
        "func walk<s/U>(a: s/U, d: i32) -> i32\n    s is owner or ref or rc\n    if d == 0 => return 1\n    let g = walk<s/U>\n    return g(a@move, d - 1)\n" +
        "do\n    let r = Res.init(7)\n    Console.writeLine(\"\\(walk(r@ref, 2))\")\n    let k = walk<rc/Res>(Res.init(8)@rc, 2)\n" +
        "    let n = walk<owner/Res>(Res.init(9), 2)\n    Console.writeLine(\"\\(k * n)\")\n";

    private const string KeptMemberOfAGroup = "group G\n    public var log: Array<i32> = [1, 2]\nstruct Loud\n    public init() => ()\n    drop => G.log.append(3)\n" +
        "struct Cell<h/V>\n    h is owner or ref\n    public init() => ()\n    public group S\n        public func down(a: h/V, d: i32) -> i32\n            if d == 0 => return 4\n" +
        "            let next = Cell<h/V>.S.down\n            return next(a@move, d - 1)\n" +
        "func use() -> isize\n    let r = G.log@ref\n    let n = Cell<owner/i32>.S.down(5, 2)\n    return r.length + n@isize\nConsole.writeLine(\"\\(use())\")\n";

    private const string AskedOfAPair = "group G\n    public var log: Array<i32> = [1, 2]\ncontract Size<h/V>\n    func count() -> i32\n" +
        "struct Plain<T>\n    Self is Size<T>\n    public init() => ()\n    public func count() -> i32 => 1\n" +
        "func total<E, h/V>(e: ref/E, n: i32 = E.count()) -> i32\n    E is Size<h/V>\n    return n\n" +
        "func use<s/U>(p: ref/Plain<s/U>) -> i32\n    s is owner or ref\n    let r = G.log@ref\n    let n = total<Plain<s/U>, s/U>(p)\n    return n + r.length@i32\n" +
        "Console.writeLine(\"\\(use(Plain<owner/i32>.init()@ref))\")\n";

    [Theory]
    [InlineData("i8", "7")]
    [InlineData("i32", "7")]
    [InlineData("i64", "7")]
    [InlineData("bool", "true")]
    public void AdaptsInstantiatedParameter(string type, string value)
        => ScalarEmissionTest.EmitFixture(
            "GenericCallback" + type,
            "func accepts<T>(value: T, f: (T) -> bool) -> bool => f(value@move)\nif not accepts<" + type + ">(" + value + ", func (x: " + type + ") => x == " + value + ")\n    $abort(\"callback\")",
            string.Empty);

    [Theory]
    [InlineData("Twice", "func invoke<T>(x: T, f: (T) -> bool) -> bool\n    T is Copy\n    let first = f(x)\n    return f(x)\nlet f: (i32) -> bool = func (x: i32)\n    Console.writeLine(\"called\")\n    return x == 7\nrequire invoke<i32>(7, f@move) else => $abort(\"value\")", "called\ncalled\n")]
    [InlineData("TwoArguments", "func invoke<T>(x: T, y: T, f: (T, T) -> bool) -> bool => f(x@move, y@move)\nrequire invoke<i32>(3, 7, func (x: i32, y: i32) => x == 3 and y == 7) else => $abort(\"order\")", "")]
    [InlineData("Isize", "func invoke<T>(x: T, f: (T) -> isize) -> isize => f(x@move)\nrequire invoke<i32>(7, func (x: i32) => 42) == 42 else => $abort(\"result\")", "")]
    [InlineData("Unit", "func invoke<T>(x: T, f: (T) -> ()) => f(x@move)\ninvoke<i32>(7, func (x: i32) => Console.writeLine(\"called\"))", "called\n")]
    [InlineData("NoArguments", "func invoke<T>(x: T, f: () -> bool) -> bool => f()\nrequire invoke<i32>(7, func () => true) else => $abort(\"result\")", "")]
    // An instance's `(T) -> T` value call returns the substituted T: its scalar result was left without a value, so building
    // any instance failed with GenerationFailed_Kd ("Missing scalar computation") after the check passed.
    [InlineData("GenericResult", "func apply<T>(f: (T) -> T, v: T) -> T => f(v@move)\nlet g = func [] (value: i32) -> i32 => value + 1\nrequire apply(g, 2) == 3 else => $abort(\"result\")", "")]
    [InlineData("GenericResultNested", "func twice<T>(f: (T) -> T, v: T) -> T\n    T is Copy\n    return f(f(v))\nlet g = func [] (value: i64) -> i64 => value * 3\nrequire twice(g, 2@i64) == 18 else => $abort(\"nested\")", "")]
    [InlineData("GenericResultTuple", "func apply<T>(f: (T) -> T, v: T) -> T => f(v@move)\nlet g = func [] (p: (i32, i32)) -> (i32, i32) => (p.1, p.0)\nlet r = apply(g, (1, 2))\nrequire r.0 == 2 and r.1 == 1 else => $abort(\"tuple\")", "")]
    [InlineData("GenericResultString", "func apply<T>(f: (T) -> T, v: T) -> T => f(v@move)\nlet g = func [] (s: string) -> string => s@move\nrequire apply(g, \"abc\") == \"abc\" else => $abort(\"string\")", "")]
    // SPEC 10.5: a written closure header is evidence for T before the literal's body is checked, so an untyped integer
    // argument is fitted to it; it was UnprovenConstraint_Kd for `T is Copy`.
    [InlineData("HeaderEvidence", "func apply<T>(f: (T) -> T, v: T) -> T\n    T is Copy\n    return f(v)\nrequire apply(func [] (value: i32) -> i32 => value + 1, 2) == 3 else => $abort(\"header\")", "")]
    [InlineData("GenericElementCall", "func callAt<T>(fs: ref/Array<(T) -> T>, x: T) -> T => fs[0](x@move)\nlet fs: Array<(i32) -> i32> = [func [] (v) => v * 2]\nlet ws: Array<(i64) -> i64> = [func [] (v) => v + 7]\nrequire callAt(fs@ref, 3) == 6 and callAt(ws@ref, 1@i64) == 8@i64 else => $abort(\"element\")", "")]
    [InlineData("GenericFieldCall", "struct H<T>\n    public var f: (T) -> T\n    public init(f: (T) -> T) => self.f = f@move\nfunc run<T>(h: ref/H<T>, x: T) -> T => (h.f)(x@move)\nlet h = H<i32>.init(func [] (v) => v + 5)\nrequire run(h@ref, 1) == 6 else => $abort(\"field\")", "")]
    // SPEC 8.15.2 (PLAN G4202): a function over a pair that keeps itself in a value and calls it, in each case: each value is destroyed once (its
    // check did not end).
    [InlineData("KeptItself", KeptItself, "1\ndrop 8\ndrop 9\n1\ndrop 7\n")]
    // The same of a member of a group inside a Type over a pair (its summary met the bound of 32, OwnershipDepthLimit_Kd).
    [InlineData("KeptMemberOfAGroup", KeptMemberOfAGroup, "6\n")]
    // SPEC 8.6.1, 8.15.2: a Contract over a pair is asked in the owner case as the case's Self states it, so its requirement is found and lends nothing.
    [InlineData("AskedOfAPair", AskedOfAPair, "3\n")]
    // SPEC 10.8: structural slot inference compares normalized Types, so the Function Types that two parameters spell, each with its own
    // per-call input, are one binding of T; it was NoApplicableOverload_Kd (2026-10-05).
    [InlineData("FunctionTypeSpellings", FunctionTypeRun + "run(use1, use2, h@move, k@move)", "u1 1\nu2 2\n")]
    [InlineData("FunctionTypeSpellingsHeader", FunctionTypeRun + "run(func (p: (ref/i32) -> ref/i32) => use1(p@move), use2, h@move, k@move)", "u1 1\nu2 2\n")]
    public void SharedCallsPreserveBehavior(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("GenericCallback" + name, source, stdout);

    // SPEC 10.8: Function Types that differ in structure stay two bindings of one slot.
    [Fact]
    public void DistinctFunctionTypesDoNotBindOneSlot()
    {
        var c = MinimalEmissionTest.Analyze(FunctionTypeRun + "func use3(h: (ref/i32) -> ref/i64) -> () => ()\nrun(use1, use3, h@move, k@move)");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), error.Code);
        Assert.Equal("run(use1, use3, h@move, k@move)", error.Text);
    }

    [Fact]
    public void AClosureHeaderThatContradictsAnotherArgumentIsInapplicable()
    {
        var c = MinimalEmissionTest.Analyze("func apply<T>(f: (T) -> T, v: T) -> T\n    T is Copy\n    return f(v)\nlet two: i32 = 2\nlet r = apply(func [] (value: i64) -> i64 => value, two)");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, static issue => issue.Code == Kimi.DiagnosticCode.NoApplicableOverload_Kd);
    }
}
