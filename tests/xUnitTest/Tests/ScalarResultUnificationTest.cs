// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 14.9.2, 10.2: result sources that differ only in safe reference layers over one Scalar Type have that
/// Scalar as their common Type; sources with the same layers keep the borrow result with every dependency.</summary>
public class ScalarResultUnificationTest
{
    private const string UnificationSource =
        "let x: Option<i32> = .Some(3)\nlet count = match x\n    .Some(let n) => n\n    .None => 0\n" +
        "var number = 5\nlet r = number@ref\nlet flag = count == 3\nlet chosen = if flag => r else => 7\nnumber = 6\n" +
        "require count == 3 and chosen == 5 else => $abort(\"unify\")\nConsole.writeLine(\"ok\")";

    // R7-P7b-2 (design-b23-stop8 §1, §5): Ph<T> (T Phantom: invariant); Qh<T>, of Ph's shape under another name; and the start of a
    // function holding a static and a per-call Ph.
    private const string PhType = "struct Ph<T>\n    T is Copy\n    public let n: isize\n    public init(v: T) => self.n = 4\n";

    private const string PickPh = PhType + "struct Qh<T>\n    T is Copy\n    public let n: isize\n    public init(v: T) => self.n = 4\n" +
        "func pick(c: bool, d: bool, s: ref/i32 during static, x: ref/i32) -> isize\n" +
        "    let ps = Ph<ref/i32 during static>.init(v: s)\n    let px = Ph<ref/i32>.init(v: x)\n";

    // SPEC 14.9.2 step 2 (PLAN G758, G443's part): sources that differ in Origins alone, a pair layer's slot (j0, j2v, j3-PRU, k06) or a
    // typed Option or Tuple variable (j1, j3) included, join to their common Type (dev: TypeMismatch_Kd); an escape keeps its relation
    // (j1e, j3e, k07 with its concrete twin). A join of an invariant position whose Origins alone differ relates them: one
    // UnprovenOriginRelation_Kd per unproven direction, j5's two (before: FailJoin's located Unsupported_Kd, DECISIONS BU-156 as amended
    // by R7-P7b-2 commit 2). owj's sources are all `during static`, one Type, so it is accepted (before: its waiting inner join's
    // Unsupported_Kd). A source whose structure differs is a Type mismatch in any source order (15.6.1,
    // JoinFailure's rank): o3a-o3c. A join a premise proves is one Type (b1-selfjoin, `origin a == source`). Each row's records by code.
    [Theory]
    [InlineData("func f(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, c: bool) -> i32\n    let z = if c => p else => q\n    _ = z\n    return 0\n", "clean")] // j1-option-join
    [InlineData("func f(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, c: bool) -> Option<ref/i32 during a>\n    return if c => p else => q\n", "1*UnprovenOriginRelation_Kd")] // j1e-option-join-escape
    [InlineData("func f(t: (ref/i32 during a, i32), u: (ref/i32 during b, i32), c: bool) -> i32\n    let z = if c => t else => u\n    _ = z\n    return 0\n", "clean")] // j3-tuple-var-join
    [InlineData("func f(t: (ref/i32 during a, i32), u: (ref/i32 during b, i32), c: bool) -> (ref/i32 during a, i32)\n    return if c => t else => u\n", "1*UnprovenOriginRelation_Kd")] // j3e-tuple-var-join-escape
    [InlineData("func f(p: uniq/(ref/i32 during a) during x, q: uniq/(ref/i32 during b) during y, c: bool) -> i32\n    let z = if c => p else => q\n    _ = z\n    return 0\n", "2*UnprovenOriginRelation_Kd")] // j5-uniq-inner-invariant; R7-I2 e1 (I2D2-51 item 2, class 2 under F3): neither direction proven, two.
    [InlineData("func f<s/T>(value: s/T, other: s/T during a, c: bool) -> i32\n    s is owner or uniq\n    T is Copy\n    let z = if c => value else => other\n    _ = z\n    return 0\n", "clean")] // k06-pou-join-local
    [InlineData("func f<s/T>(value: s/T, other: s/T during a, c: bool) -> s/T during a\n    s is uniq\n    return if c => value else => other\n", "1*UnprovenOriginRelation_Kd")] // k07-pu-join-escape
    [InlineData("func f(value: uniq/i32 during b, other: uniq/i32 during a, c: bool) -> uniq/i32 during a\n    return if c => value else => other\n", "2*UnprovenOriginRelation_Kd")] // The join's fit at its source and the containment edge there (counted, Q13). // k07c-concrete-join-escape
    [InlineData("func f<s/T>(value: s/T, other: s/T during a, b: bool) -> ()\n    s is ref or uniq\n    let r = if b => other else => value\n    _ = r\n", "clean")] // j0-PRU
    [InlineData("func f<s/T>(x: s/T during a, y: s/T during c, b: bool) -> ()\n    s is ref or uniq\n    let r = if b => x else => y\n    _ = r\n", "clean")] // j3-PRU
    [InlineData("func f<s/T>(value: s/T, b: bool) -> ()\n    s is ref or uniq\n    var local = value\n    let r = if b => local else => value\n    _ = r\n", "clean")] // j2v-PRU
    [InlineData("func f<s/T>(value: s/T, b: bool) -> ()\n    s is ref\n    var local = value\n    let r = if b => local else => value\n    _ = r\n", "clean")] // j2v-PR
    [InlineData(PickPh + "    let qx = Qh<ref/i32>.init(v: x)\n    let g = if c => ps@move else if d => px@move else => qx@move\n    return 4\n", "1*TypeMismatch_Kd")] // o3a
    [InlineData(PickPh + "    let qx = Qh<ref/i32>.init(v: x)\n    let g = if c => ps@move else if d => qx@move else => px@move\n    return 4\n", "1*TypeMismatch_Kd")] // o3b
    [InlineData(PickPh + "    let qs = Qh<ref/i32 during static>.init(v: s)\n    let g = if c => px@move else if d => ps@move else => qs@move\n    return 4\n", "1*TypeMismatch_Kd")] // o3c
    [InlineData(PhType + "func pick(c: bool, d: bool, s: ref/i32 during static, t: ref/i32 during static) -> isize\n    let ps = Ph<ref/i32 during static>.init(v: s)\n    let pt = Ph<ref/i32 during static>.init(v: t)\n    let pu = Ph<ref/i32 during static>.init(v: s)\n    let g = if c => (if d => (ps@move, 1) else => (pt@move, 2)) else => (pu@move, 3)\n    return 4\n", "clean")] // owj; R7-I2 e1 (I2D2-51 item 2, class 3 fixed under F3): every source is (Ph<ref/i32 during static>, i32).
    [InlineData("struct Box2<T> {source}\n    T is Copy\n    public var v: T\n    public let d: ref/i32 during source\n    public var f = func [] (x: T) -> T => x\n    public init(v: T, d: ref/i32 during source)\n        self.v = v\n        self.d = d\n    public func both(self: ref/Self, other: ref/(Box2<T> during a), c: bool) -> i32\n        origin a == source\n        let g = if c => self.f else => other.f\n        return 1\n", "clean")] // b1-selfjoin
    public void SourcesThatDifferInOriginsAloneJoin(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source + "public func main() => ()\n", "Application"));

    [Fact]
    public void ReferenceAndValueSourcesUnifyToTheScalar()
        => ScalarEmissionTest.EmitFixture("ScalarResultUnification", UnificationSource, "ok\n");

    [Theory]
    [InlineData("let x: Option<i32> = .Some(3)\nlet count = match x\n    .Some(let n) => n\n    .None => 0", "count", "i32")]
    [InlineData("func f(c: bool, a: ref/i32, b: ref/i32) -> i32\n    let r = if c => a else => b\n    return r", "r", "ref")]
    [InlineData("func f(c: bool, a: ref/i32, b: uniq/i32) -> i32\n    let r = if c => a else => b\n    return r", "r", "i32")]
    public void OnlyDifferingLayersUnifyToTheScalar(string source, string name, string expected)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var local = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(x => x.NameKoto.IdentifierName == name);
        var type = local.SymbolOf()!.Type!;
        Assert.Equal(expected, type.Kind == BoundTypeKind.Semantics && type.Semantics == SemanticsKind.Ref ? "ref" : type.Name);
    }

    [Fact]
    public void DifferentScalarsStillNeedAnAnnotation()
    {
        var c = MinimalEmissionTest.Analyze("func f(c: bool, a: ref/i32, b: i64) -> ()\n    let r = if c => a else => b");
        Assert.False(c.Binding.Result.IsComplete);
    }
}
