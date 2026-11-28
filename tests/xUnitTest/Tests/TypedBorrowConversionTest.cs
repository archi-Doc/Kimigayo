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
    [InlineData("Returned", Counter + "func view(c: ref/Counter) -> ref/Counter during c => c@follow@ref/Counter\nlet c = Counter.init()\nrequire view(c).value == 0 else => $abort(\"value\")")]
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
    // its own body with a value is that value: `during r` in the Core's argument names r's value p (tb_let; a borrow layer of the target
    // takes no Origin, SPEC 13.5.1, F.5), and where r's value is q the written Type is not the stored one (rv_tb_bad). A slot c's
    // equality fixes is its value there too (rvi_tb_eq; rvi_tb_eq_bad, k.at being q). A set slot the local's clause equates with
    // x.source names it (OriginRedesignTest's CompletesDeclarationOriginContracts). An omitted slot is inferred (SPEC 15.4.4), so x1c_inf
    // is valid, but an inferred slot has no fixed value at the typed borrow: rejected as on dev (PLAN's x1c_inf row).
    [Theory]
    [InlineData(Box + "func f(p: ref/i32, x: ref/Box<ref/i32 during p>) -> i32\n    let r = p\n    let y = x@follow@ref/Box<ref/i32 during r>\n    return 0\n", "")] // tb_let
    [InlineData(Box + "func f(p: ref/i32, q: ref/i32, x: ref/Box<ref/i32 during p>) -> i32\n    let r = q\n    let y = x@follow@ref/Box<ref/i32 during r>\n    return 0\n", "TypeMismatch_Kd@6")] // rv_tb_bad
    [InlineData(LocalOriginClauseTest.CursorType + Box + "func f(p: ref/i32, x: ref/Box<ref/i32 during p>) -> i32\n    let c: Cursor{k} = Cursor.init(p)\n        origin k.at == p\n    let y = x@follow@ref/Box<ref/i32 during k.at>\n    return 0\n", "")] // rvi_tb_eq
    [InlineData(LocalOriginClauseTest.CursorType + Box + "func f(p: ref/i32, q: ref/i32, x: ref/Box<ref/i32 during p>) -> i32\n    let c: Cursor{k} = Cursor.init(q)\n        origin k.at == q\n    let y = x@follow@ref/Box<ref/i32 during k.at>\n    return 0\n", "TypeMismatch_Kd@10")] // rvi_tb_eq_bad
    [InlineData("struct V<T> {source}\n    public let value: ref/T during source\nfunc f(x: ref/V<i32>) -> i32\n    let y = x@follow@ref/V<i32>{v}\n    return 0\n", "TypeMismatch_Kd@4")] // x1c_inf
    public void ATypedBorrowReadsARegionAsItsValue(string source, string records)
        => Assert.Equal(records, TypeIdentityTest.PremiseRecords(source));

    // SPEC 13.5.6, 13.5.1, 15.4.2 (PLAN G203, DECISIONS R7-M147): a typed borrow's target outside a local omits its referent's Origins,
    // which come from the stored Type read at the borrow (a parameter, a `let` read as its value, a `var` whose Origins the target
    // omits): n7, n7r, rev2s, l2, nv1; a kept Origin meets another argument's at the call's fresh region, since `ref` is covariant in
    // its target (15.6.4, 15.3.5, 15.3.6: x7, nv1i). A written Origin differing from the stored one is the identity test's
    // TypeMismatch_Kd (nt1; a raw layer's in the Core (13.5.1), compared exactly (BU-24), even one undecided at the borrow: nr-borrow); a borrow-role
    // Origin compared with a `var` region undecided at the borrow is the located Unsupported_Kd at the target (G203 (4): r3-vl2).
    [Theory]
    [InlineData("func take2(b: ref/i32, q: ref/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, r: ref/i32 during b)\n    take2(b, r@ref/(ref/i32))", null)] // n7
    [InlineData("func take2(b: ref/i32, q: ref/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, r: ref/i32 during b)\n    let r2 = r\n    take2(b, r2@ref/(ref/i32))", null)] // n7r
    [InlineData("func sink<T>(x: T) => ()\nfunc f(b: ref/i32, r: ref/(ref/i32 during b))\n    let s: ref/(ref/i32) = r\n    sink(s@ref/(ref/(ref/i32)))", null)] // rev2s
    [InlineData("func take3(b: ref/i32, q: ref/(ref/Option<ref/i32 during b> during b)) => ()\nfunc f(b: ref/i32, r: ref/Option<ref/i32 during b> during b)\n    let r2 = r\n    take3(b, r2@ref/(ref/Option<ref/i32 during b>))", null)] // l2
    [InlineData("func take2(b: ref/i32, q: ref/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, r: ref/i32 during b)\n    var r2 = r\n    take2(b, r2@ref/(ref/i32))", null)] // nv1
    [InlineData("func take2(c: ref/i32, q: ref/(ref/i32 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref/i32 during b)\n    take2(c, r@ref/(ref/i32))", null)] // x7
    [InlineData("func take2(c: ref/i32, q: ref/(ref/i32 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref/i32 during b)\n    var r2 = r\n    take2(c, r2@ref/(ref/i32))", null)] // nv1i
    [InlineData("func take3(b: ref/i32, q: ref/(ref/Option<ref/i32 during b> during b)) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref/Option<ref/i32 during b> during b)\n    take3(b, r@ref/(ref/Option<ref/i32 during c>))", "TypeMismatch_Kd: r@ref/(ref/Option<ref/i32 during c>)")] // nt1
    [InlineData("struct Cursor {at}\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\nfunc sink<T>(x: T) => ()\nfunc f(b: ref/i32, c: ref/i32, r: ref/Option<raw/i32 during b> during b)\n    var k0: Cursor{k} = Cursor.init(c)\n    sink(r@ref/(ref/Option<raw/i32 during k.at>))", "TypeMismatch_Kd: r@ref/(ref/Option<raw/i32 during k.at>)")] // nr-borrow
    [InlineData("func take3(b: ref/i32, q: ref/(ref/Option<ref/i32 during b> during b)) => ()\nfunc f(b: ref/i32, r: ref/Option<ref/i32 during b> during b)\n    var r2 = r\n    take3(b, r2@ref/(ref/Option<ref/i32 during b>))", "Unsupported_Kd: ref/(ref/Option<ref/i32 during b>)")] // r3-vl2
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
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    let value: T\n    public init(value: T) => self.value = value@move\n    public func view(self: ref/Self) -> ref/T during self => self.value@ref/T");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }
}
