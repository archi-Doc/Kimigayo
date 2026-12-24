// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// DECISIONS R7-M659 (PLAN G1418-O1; SPEC 8.13.3, 15.6.5, 21.3.1): what a body writes, a Type or a callee's substitution, is erased and then put
// in its instance, so a premise that names an Origin of its function (`during k`) selects its conformance in every body that holds that
// instance, whose key binds no Origin, and in every order of the requests that make it. Fail-before: on dev `named` and `stored` are
// InternalInvariant_Kd, `call`, `both`, `both-late` and `local` refused; with an instance's Type erased after its substitution alone, every row but
// `both-late`, `stored` and `item-i` is InternalInvariant_Kd.
public sealed partial class InstanceCollectorTest
{
    private const string Select =
        "contract Sel<T>\n    associate Item\n    func get(self: ref/Self) -> i32\n    func item(self: ref/Self) -> Self.Item\n" +
        "struct D\n    Self is Sel<ref/i32 during static>\n    associate Sel<ref/i32 during static>.Item is i32\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func get(self: ref/Self) -> i32 => self.n\n    public func item(self: ref/Self) -> i32 => self.n\n" +
        "struct E {p}\n    Self is Sel<ref/i32 during p>\n    associate Sel<ref/i32 during p>.Item is ref/i32 during p\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\n    public func get(self: ref/Self) -> i32 => self.v@follow\n    public func item(self: ref/Self) -> ref/i32 during p => self.v\n" +
        "func low<T>(t: ref/T, n: ref/i32 during k) -> i32\n    T is Sel<ref/i32 during k>\n    return t.get()\n";

    private const string SelectUse = "func use<T>(t: ref/T, n: ref/i32 during k) -> i32\n    T is Sel<ref/i32 during k>\n";
    private const string SelectCalls = "func st(d: ref/D, x: ref/i32 during static) -> i32 => use<D>(d, x)\nfunc own(e: ref/(E during a), x: ref/i32 during a) -> i32 => use<E during a>(e, x)\nlet m: i32 = 5\nlet r = m@ref\nlet e = E.init(r)\n_ = own(e@ref, r)\n";
    private const string SelectEqual = "func eq(d: ref/D, x: ref/i32 during a) -> i32\n    origin a outlives static\n    return use<D>(d, x)\n";
    private const string SelectStatic = "func st(d: ref/D, x: ref/i32 during static) -> i32 => use<D>(d, x)\n";

    [Theory]
    [InlineData("closure", Select + SelectUse + "    let c = func [t]() -> i32 => t.get()\n    return c()\n" + SelectCalls, "")]
    [InlineData("nested", Select + SelectUse + "    let c = func [t]() -> i32\n        let g = func [t]() -> i32 => t.get()\n        return g()\n    return c()\n" + SelectCalls, "")]
    [InlineData("held", Select + SelectUse + "    let c = (func [t]() -> i32 => t.get(), 1)\n    return c.0()\n" + SelectCalls, "")]
    [InlineData("named", Select + SelectUse + "    func inner(t: ref/T) -> i32 => t.get()\n    return inner(t)\n" + SelectCalls, "")]
    [InlineData("callee", Select + SelectUse + "    let c = func [t, n]() -> i32 => low<T>(t, n)\n    return c()\n" + SelectCalls, "")]
    [InlineData("projection", Select + SelectUse + "    let c = func [t]() -> i32\n        let i: Option<T.(Sel<ref/i32 during k>).Item> = .Some(t.item())\n        return 1\n    return c()\n" + SelectCalls, "")]
    [InlineData("call", Select + SelectUse + "    return t.get()\n" + SelectEqual, "")]
    [InlineData("both", Select + SelectUse + "    return t.get()\n" + SelectEqual + SelectStatic, "")]
    [InlineData("both-late", Select + SelectUse + "    return t.get()\n" + SelectStatic + SelectEqual, "")]
    [InlineData("local", Select + SelectUse + "    let i: Option<T.(Sel<ref/i32 during k>).Item> = .Some(t.item())\n    return 1\n" + SelectEqual, "")]
    [InlineData("stored", Select + "struct User {a}\n    D is Sel<ref/i32 during a>\n    public let p: Option<D.(Sel<ref/i32 during a>).Item>\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a)\n        self.p = .None\n        self.v = v\nfunc hold(x: User during q) -> i32\n    origin q == static\n    return match x.p\n        .Some(let n) => n\n        .None => 7\n", "")]
    [InlineData("item-i", Select + SelectUse + "    let c = func [t]() -> i32 => t.get()\n    return c()\nfunc half(d: ref/D, x: ref/i32 during a) -> i32 => use<D>(d, x)\n", "UnprovenConstraint_Kd: func half(d: ref/D, x: ref/i32 during a) -> i32 => use<D>(d, x)")]
    public void AnInstanceSelectsWithNoOrigin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);
}
