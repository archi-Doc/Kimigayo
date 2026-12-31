// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class TypedBorrowConversionTest
{
    private const string Counter = "struct Counter\n    public var value: i32 = 0\n";
    private const string Cell = "struct Cell\n    public let value: i32\n    public init(value: i32) => self.value = value\n";
    private const string Box = "struct Box<T>\n    let value: T\n    public init(value: T) => self.value = value@move\n";
    private const string Tree = "open struct Base\n    public let legs: i32 = 4\n    protected init() => ()\nstruct Leaf : Base\n    public init() : base() => ()\n" +
        "struct Other : Base\n    public init() : base() => ()\n";

    [Theory]
    [InlineData("Shared", Counter + "func read(c: ref/Counter) -> i32 => c.value\nlet c = Counter.init()\nrequire read(c@ref/Counter) == 0 else => $abort(\"value\")")]
    [InlineData("Exclusive", Counter + "func write(c: uniq/Counter) => c.value = 42\nvar c = Counter.init()\nwrite(c@uniq/Counter)\nrequire c.value == 42 else => $abort(\"value\")")]
    [InlineData("Returned", Counter + "func view(c: ref/Counter) -> ref{c}/Counter => c@follow@ref/Counter\nlet c = Counter.init()\nrequire view(c).value == 0 else => $abort(\"value\")")]
    public void Executes(string name, string source)
        => ScalarEmissionTest.EmitFixture("TypedBorrow" + name, source, string.Empty);

    [Theory]
    [InlineData(Counter + "let c = Counter.init()\nlet r = c@ref/i32")]
    [InlineData(Counter + "let c = Counter.init()\nlet r = c@uniq/Counter")]
    [InlineData(Counter + "func invalid(c: ref/Counter) => c@uniq/Counter")]
    [InlineData(Counter + "func invalid() -> ref/Counter\n    let c = Counter.init()\n    return c@ref/Counter")]
    [InlineData(Counter + "var c = Counter.init()\nlet r = c@ref/Counter\nc.value = 42\nlet n = r.value")]
    public void RejectsInvalidBorrow(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }

    // SPEC 8.2.3 with 13.5.6 (PLAN G1240): a written V identical to the stored Type by an identity premise names exactly that Type, for
    // each borrow kind and an object upcast (13.6.1, ObjectUpcastFits); a premise naming another Type is still a mismatch at the borrow,
    // and a Place that cannot lend exclusively keeps its own record.
    [Theory]
    [InlineData("func f<T>() -> i32\n    T is i32\n    let v: i32 = 1\n    let r = v@ref/T\n    return r@follow\n", "")]
    [InlineData("func f<T>() -> i32\n    T is i64\n    let v: i32 = 1\n    let r = v@ref/T\n    return 0\n", "TypeMismatch_Kd@4")]
    [InlineData("func f<T>() -> i32\n    T is i32\n    let v: [2 of i32] = [1, 2]\n    let r = v@ref/[2 of T]\n    return 0\n", "")]
    [InlineData("func f<T>() -> i32\n    T is i32\n    var v: i32 = 1\n    let r = v@uniq/T\n    r@follow = 2\n    return v\n", "")]
    [InlineData("func f<T>() -> i32\n    T is i32\n    let v: i32 = 1\n    let r = v@uniq/T\n    return 0\n", "InvalidAssignment_Kd@4")]
    [InlineData(Cell + "func f<T>(h: obj/Cell) -> i32\n    T is Cell\n    let r = h@objref/T\n    return 0\n", "")]
    [InlineData(Cell + "func f<T>() -> i32\n    T is Cell\n    var h = Cell.init(1)@obj\n    let r = h@objuniq/T\n    return 0\n", "")]
    [InlineData(Tree + "func f<T>(h: obj/Leaf) -> i32\n    T is Base\n    let b = h@objref/T\n    return 0\n", "")]
    [InlineData(Tree + "func f<T>(h: obj/Leaf) -> i32\n    T is Other\n    let b = h@objref/T\n    return 0\n", "TypeMismatch_Kd@10")]
    public void AWrittenTypeIdenticalByAPremiseIsTheStoredType(string source, string records)
        => Assert.Equal(records, TypeIdentityTest.PremiseRecords(source));

    // SPEC 13.5.6 with 15.3.6 (DECISIONS R8-M56; PLAN G1369): the written and the stored Type are read at the borrow, where a region of
    // its own body with a value is that value: `{r}` in the Core's argument names r's value p (tb_let; a borrow layer of the target
    // takes no Origin, SPEC 13.5.1, F.5), and where r's value is q the written Type is not the stored one (rv_tb_bad). A slot of c
    // that a Type beside it fixes to p is p there too (rvi_tb_eq; rvi_tb_eq_bad, k being q). A slot written `{x.source}` names
    // that Origin (OriginRedesignTest's CompletesDeclarationOriginContracts). An omitted slot is inferred (SPEC 15.4.4), so x1c_inf
    // is valid: its slot is taken from the operand (NamesOperand). A V naming the stored Type only through a region's value names that
    // Type, which replaces V where the borrow adapts its operand (13.5.6: tb_tmp, a temporary).
    [Theory]
    [InlineData(Box + "func f(p: ref/i32, x: ref/Box<ref{p}/i32>) -> i32\n    let r = p\n    let y = x@follow@ref/Box<ref{r}/i32>\n    return 0\n", "")] // tb_let
    [InlineData(Box + "func f(p: ref/i32, q: ref/i32, x: ref/Box<ref{p}/i32>) -> i32\n    let r = q\n    let y = x@follow@ref/Box<ref{r}/i32>\n    return 0\n", "TypeMismatch_Kd@6")] // rv_tb_bad
    [InlineData(LocalOriginClauseTest.EqlType + LocalOriginClauseTest.CursorType + Box + "func f(p: ref/i32, l: ref/i32, x: ref/Box<ref{p}/i32>) -> i32\n    l outlives p\n    let c: (Cursor{origin k}, Option<Eql{a: k, b: p}>) = (Cursor.init(l), .None)\n    let y = x@follow@ref/Box<ref{k}/i32>\n    return 0\n", "")] // rvi_tb_eq; Cursor.init(l) alone would give k = l
    [InlineData(LocalOriginClauseTest.EqlType + LocalOriginClauseTest.CursorType + Box + "func f(p: ref/i32, q: ref/i32, x: ref/Box<ref{p}/i32>) -> i32\n    p outlives q\n    let c: (Cursor{origin k}, Option<Eql{a: k, b: q}>) = (Cursor.init(p), .None)\n    let y = x@follow@ref/Box<ref{k}/i32>\n    return 0\n", "TypeMismatch_Kd@13")] // rvi_tb_eq_bad; Cursor.init(p) alone would give k = p
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\nfunc f(x: ref/V<i32>) -> i32\n    let y = x@follow@ref/V<i32>\n    return 0\n", "")] // x1c_inf
    [InlineData(Box + "func mk(p: ref/i32) -> Box<ref{p}/i32> => Box.init(p)\nfunc f(p: ref/i32) -> i32\n    let r = p\n    let y = mk(p)@ref/Box<ref{r}/i32>\n    return 0\n", "")] // tb_tmp
    public void ATypedBorrowReadsARegionAsItsValue(string source, string records)
        => Assert.Equal(records, TypeIdentityTest.PremiseRecords(source));

    // SPEC 13.5.6, 13.5.1, 15.4.2 (PLAN G203, DECISIONS R7-M147, R7-M176): a typed borrow's target omits its referent's Origins, in a
    // local's initializer too, which come from the stored Type read at the borrow (a parameter, a `let` read as its value, a `var` whose
    // Origins the target omits): n7, n7r, rev2s, l2, nv1, n7l, rev2i, r3-l2l, nv1l, abu; a kept Origin meets another argument's at the
    // call's fresh region, since `ref` is covariant in its target (15.6.4, 15.3.5, 15.3.6: x7, nv1i); the outer Origin is the Borrow's
    // Loan, so a literal beside it is read as its read Type (14.9.2: t1). A written Origin differing from the stored one is the
    // TypeMismatch_Kd of NamesOperand's answer (nt1, nt1l); a written Origin and a `var` region undecided at the borrow are related, so A5
    // proves the two one or gives the fit's record (r3-vl2, r3-vl2l, r3-vo2; t2). A literal beside a borrow whose V holds an omitted Origin in a
    // `let`'s root join takes the read Type at the join's own step 2, which reads BesideLiterals as every
    // formation with literal sources does, and the borrow is value-read (14.9.2 step 2, 3.5.3; DECISIONS R7-M212): t1n, and t1n_k at a
    // generic call's argument.
    [Theory]
    [InlineData("func take2(b: ref/i32, q: ref/ref{b}/i32) => ()\nfunc f(b: ref/i32, r: ref{b}/i32)\n    take2(b, r@ref/(ref/i32))", null)] // n7
    [InlineData("func take2(b: ref/i32, q: ref/ref{b}/i32) => ()\nfunc f(b: ref/i32, r: ref{b}/i32)\n    let r2 = r\n    take2(b, r2@ref/(ref/i32))", null)] // n7r
    [InlineData("func sink<T>(x: T) => ()\nfunc f(b: ref/i32, r: ref/ref{b}/i32)\n    let s: ref/(ref/i32) = r\n    sink(s@ref/(ref/(ref/i32)))", null)] // rev2s
    [InlineData("func take3(b: ref/i32, q: ref/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, r: ref{b}/Option<ref{b}/i32>)\n    let r2 = r\n    take3(b, r2@ref/(ref/Option<ref{b}/i32>))", null)] // l2
    [InlineData("func take2(b: ref/i32, q: ref/ref{b}/i32) => ()\nfunc f(b: ref/i32, r: ref{b}/i32)\n    var r2 = r\n    take2(b, r2@ref/(ref/i32))", null)] // nv1
    [InlineData("func take2(c: ref/i32, q: ref/ref{c}/i32) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref{b}/i32)\n    take2(c, r@ref/(ref/i32))", null)] // x7
    [InlineData("func take2(c: ref/i32, q: ref/ref{c}/i32) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref{b}/i32)\n    var r2 = r\n    take2(c, r2@ref/(ref/i32))", null)] // nv1i
    [InlineData("func take3(b: ref/i32, q: ref/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref{b}/Option<ref{b}/i32>)\n    take3(b, r@ref/(ref/Option<ref{c}/i32>))", "TypeMismatch_Kd: r@ref/(ref/Option<ref{c}/i32>)")] // nt1
    [InlineData("func take3(b: ref/i32, q: ref/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, r: ref{b}/Option<ref{b}/i32>)\n    var r2 = r\n    take3(b, r2@ref/(ref/Option<ref{b}/i32>))", null)] // r3-vl2
    [InlineData("func take2(b: ref/i32, q: ref/ref{b}/i32) => ()\nfunc f(b: ref/i32, r: ref{b}/i32)\n    let s = r@ref/(ref/i32)\n    take2(b, s)", null)] // n7l
    [InlineData("func sink<T>(x: T) => ()\nfunc f(b: ref/i32, r: ref/ref{b}/i32)\n    let s: ref/(ref/i32) = r\n    let t = s@ref/(ref/(ref/i32))\n    sink(t)", null)] // rev2i (d3-q2 D)
    [InlineData("func take3(b: ref/i32, q: ref/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, r: ref{b}/Option<ref{b}/i32>)\n    let r2 = r\n    let s = r2@ref/(ref/Option<ref{b}/i32>)\n    take3(b, s)", null)] // r3-l2l
    [InlineData("func take2(b: ref/i32, q: ref/ref{b}/i32) => ()\nfunc f(b: ref/i32, r: ref{b}/i32)\n    var r2 = r\n    let s = r2@ref/(ref/i32)\n    take2(b, s)", null)] // nv1l
    [InlineData("func take2(b: ref/i32, q: ref/ref{b}/i32) -> i32\n    let v: i32 = b@follow\n    return v\nfunc f(b: ref/i32, r: ref{b}/i32) -> i32\n    let n = take2(b, r@ref/(ref/i32))\n    let m: i32 = r@follow\n    return n + m", null)] // abu
    [InlineData("struct S\n    public var f: i64\n    public init(f: i64) => self.f = f\nfunc g(c: bool, s: ref/S) -> i64\n    let n = if c => 7 else => s.f@ref/i64\n    return n", null)] // t1
    [InlineData("func take3(b: ref/i32, q: ref/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref{b}/Option<ref{b}/i32>)\n    let s = r@ref/(ref/Option<ref{c}/i32>)\n    take3(b, s)", "TypeMismatch_Kd: r@ref/(ref/Option<ref{c}/i32>)")] // nt1l
    [InlineData("func take3(b: ref/i32, q: ref/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, r: ref{b}/Option<ref{b}/i32>)\n    var r2 = r\n    let s = r2@ref/(ref/Option<ref{b}/i32>)\n    take3(b, s)", null)] // r3-vl2l
    [InlineData("func take(b: ref/i32, q: ref/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, x: Option<ref{b}/i32>)\n    var o = x\n    let s = o@ref/Option<ref{b}/i32>\n    take(b, s)", null)] // r3-vo2
    [InlineData("func f(b: ref/i32, c: ref/i32, x: Option<ref{b}/i32>)\n    var o = x\n    let s = o@ref/Option<ref{c}/i32>", "UnprovenOriginRelation_Kd: o")] // t2
    [InlineData("func f<s/T>(like: s/T, v: T)\n    s is ref\n    let x: s/T = v@s/T", "UnsatisfiedOriginRelation_Kd: v")] // The original's own Origin, related once.
    [InlineData("func g(b: ref/i64, c: bool, r: ref/ref{b}/i64) -> i64\n    let n = if c => 7 else => (r@follow)@ref/(ref/i64)\n    return n", null)] // t1n
    [InlineData("func keep<T>(v: T) -> T => v@move\nfunc g(b: ref/i64, c: bool, r: ref/ref{b}/i64) -> i64\n    return keep(if c => 7 else => (r@follow)@ref/(ref/i64))", null)] // t1n_k
    public void ATypedBorrowTargetTakesTheStoredOrigins(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], RawPointerSyntaxTest.Records(declarations));

    // SPEC 14.9.2 with 8.2.3 (PLAN G1240): a join's conversion source supplies its written target as the conversion forms it, so a
    // Type target or a typed borrow identical by a premise with the other source's Type gives the join one Type.
    [Theory]
    [InlineData("func f<T>(c: bool, a: i64, b: i64) -> i32\n    T is i32\n    let r = if c => a@T else => b@i32\n    return r\n")]
    [InlineData("func f<T>(c: bool) -> i32\n    T is i32\n    let v: i32 = 1\n    let w: i32 = 2\n    let r = if c => v@ref/T else => w@ref/i32\n    return r@follow\n")]
    public void AJoinedConversionSuppliesItsFormedTarget(string source)
        => Assert.Equal(string.Empty, TypeIdentityTest.PremiseRecords(source));

    [Fact]
    public void GenericFieldOriginComesFromReceiver()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    let value: T\n    public init(value: T) => self.value = value@move\n    public func view(self: ref/Self) -> ref{self}/T => self.value@ref/T");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }
}
