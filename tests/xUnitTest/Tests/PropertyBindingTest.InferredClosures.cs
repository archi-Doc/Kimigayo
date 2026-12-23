// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class PropertyBindingTest
{
    private const string P2 = "struct P2\n    public let t: ((i32) -> i32, i32)\n    public init(t: ((i32) -> i32, i32)) => self.t = t@move\n";
    private const string E2 = "enum E2\n    A(((i32) -> i32, i32))\n    B\n";
    private const string Holder = "struct Holder\n    public let a: Array<(i32) -> i32>\n    public init(a: Array<(i32) -> i32>) => self.a = a@move\n";
    private const string P6 = "group Hs\n    public func both(a: uniq/i32, b: ref/i32) -> i32 => 0\nstruct P6\n    public let f: (uniq/i32) -> i32\n    public init(f: (uniq/i32) -> i32) => self.f = f@move\n";
    private const string P7 = "struct P7\n    public let f: (ref/i32) -> ref/i32 during static\n    public init(f: (ref/i32) -> ref/i32 during static) => self.f = f@move\n";
    private const string ItemPair = "group G\n    public func eat<T>(y: T) => ()\nfunc two<T>(x: T, y: T) => ()\nfunc f(r: ref/i32) -> isize\n";

    // SPEC 15.3.5 (DECISIONS D-1507 New 1; B's rulings (z12), (z15) 5): a Function Item Type's instantiation Type arguments are
    // invariant: 15.3.5's fixed point never expands an instantiation (15:391), so the Item's signature does not give the argument its
    // parameter's or result's variance: a generic call's one solution for two instantiations at different Origins needs them equal (r1);
    // equal ones fit (r2). r1 was accepted, the argument read covariant.
    [Theory]
    [InlineData("r1", ItemPair + "    two(G.eat<ref/i32 during r>, G.eat<ref/i32 during static>)\n    return 4", "UnprovenOriginRelation_Kd: G.eat<ref/i32 during static>")]
    [InlineData("r2", ItemPair + "    two(G.eat<ref/i32 during r>, G.eat<ref/i32 during r>)\n    return 4", null)]
    public void AStoredFunctionItemsInstantiationIsInvariant(string id, string declarations, string? record)
        => Assert.Equal([id, .. new[] { record }.OfType<string>()], [id, .. RawPointerSyntaxTest.Records(declarations)]);

    // SPEC 11.6, 7.7.4 (DECISIONS BU-107, PLAN G826; PLAN G2975): an erasure in the initializer of a stored Property, whose Type is written (a
    // call argument, a Tuple element of a call argument or payload, an array element; a Case payload in EnumBindingTest): a Closure there
    // captures nothing (SPEC 7.7.2, 6.1.3), so in a struct without parameters its environment is Unit: a plain and an explicit empty list, a
    // nested Closure, per-call or static Origins, the Field read and called, a local's twin (q3l). A group's static `let` keeps only its
    // Closure storage limit at the `let` (f9group). An invalid initializer gets its local twin's Language or A5 record (k1fitbad, k2a5bad).
    [Theory]
    [InlineData("q3t", "struct S\n    public let p: P = P.init(func (x: i32) -> i32 => x)\n", null)]
    [InlineData("q3l", "func g() -> i32\n    let p = P.init(func (x: i32) -> i32 => x)\n    return 1\n", null)]
    [InlineData("q4t", "group K\n    public func idg<T>(x: i32) -> i32 => x\nstruct S\n    public let p: P = P.init(K.idg<i32>)\n", null)]
    [InlineData("h1t", P2 + "struct S\n    public let p: P2 = P2.init((func (x: i32) -> i32 => x, 1))\n", null)]
    [InlineData("h2t", E2 + "struct S\n    public let e: E2 = E2.A((func (x: i32) -> i32 => x, 1))\n", null)]
    [InlineData("h3t", Holder + "struct S\n    public let h: Holder = Holder.init([func (x: i32) -> i32 => x])\n", null)]
    [InlineData("f10use", "struct S\n    public let p: P = P.init(func (x: i32) -> i32 => x)\nfunc use(s: ref/S) -> i32 => s.p.f(1)\n", null)]
    [InlineData("f11empty", "struct S\n    public let p: P = P.init(func [] (x: i32) -> i32 => x)\n", null)]
    [InlineData("f14gen", "struct S<T>\n    var v: T\n    public let p: P = P.init(func (x: i32) -> i32 => x)\n", "UnprovenConstraint_Kd: func (x: i32) -> i32 => x")]
    [InlineData("f14genOwned", "struct S<T>\n    T is Owned\n    var v: T\n    public let p: P = P.init(func (x: i32) -> i32 => x)\n", null)]
    [InlineData("f15genT", "struct Q<T>\n    public let f: (T) -> i32\n    public init(f: (T) -> i32) => self.f = f@move\nstruct S<T>\n    var v: T\n    public let q: Q<T> = Q<T>.init(func (x: T) -> i32 => 0)\n", "UnprovenConstraint_Kd: func (x: T) -> i32 => 0")]
    [InlineData("f15genTOwned", "struct Q<T>\n    public let f: (T) -> i32\n    public init(f: (T) -> i32) => self.f = f@move\nstruct S<T>\n    T is Owned\n    var v: T\n    public let q: Q<T> = Q<T>.init(func (x: T) -> i32 => 0)\n", null)]
    [InlineData("f16nest", "struct S\n    public let p: P = P.init(func (x: i32) -> i32 => (func () -> i32 => x)())\n", null)]
    [InlineData("f18refpar", "struct P3\n    public let f: (ref/u8) -> i32\n    public init(f: (ref/u8) -> i32) => self.f = f@move\nstruct S\n    public let p: P3 = P3.init(func (x: ref/u8) -> i32 => 0)\n", null)]
    [InlineData("f19static", "struct P4\n    public let f: (ref/u8 during static) -> i32\n    public init(f: (ref/u8 during static) -> i32) => self.f = f@move\nstruct S\n    public let p: P4 = P4.init(func (x: ref/u8 during static) -> i32 => 0)\n", null)]
    [InlineData("f23use", "struct S<T>\n    var v: T\n    public let p: P = P.init(func (x: i32) -> i32 => x)\nfunc use(s: ref/S<i32>) -> i32 => s.p.f(1)\n", "UnprovenConstraint_Kd: func (x: i32) -> i32 => x")]
    [InlineData("f23useOwned", "struct S<T>\n    T is Owned\n    var v: T\n    public let p: P = P.init(func (x: i32) -> i32 => x)\nfunc use(s: ref/S<i32>) -> i32 => s.p.f(1)\n", null)]
    [InlineData("f9group", "group G\n    public let p: P = P.init(func (x: i32) -> i32 => x)\n", "Unsupported_Kd: let p: P = P.init(func (x: i32) -> i32 => x)")]
    [InlineData("k1fitbad", P7 + "struct S\n    public let p: P7 = P7.init(func (x: ref/i32) -> ref/i32 => x)\n", "UnprovenOriginContract_Kd: func (x: ref/i32) -> ref/i32 => x")]
    [InlineData("k1fitlocal", P7 + "func h() -> i32\n    let p = P7.init(func (x: ref/i32) -> ref/i32 => x)\n    return 0\n", "UnprovenOriginContract_Kd: func (x: ref/i32) -> ref/i32 => x")]
    [InlineData("k2a5bad", P6 + "struct S\n    public let p: P6 = P6.init(func (x: uniq/i32) -> i32 => Hs.both(x@follow@uniq, x@follow@ref))\n", "CallActivationConflict_Kd: Hs.both(x@follow@uniq, x@follow@ref)")]
    [InlineData("k2a5local", P6 + "func h() -> i32\n    let p = P6.init(func (x: uniq/i32) -> i32 => Hs.both(x@follow@uniq, x@follow@ref))\n    return 0\n", "CallActivationConflict_Kd: Hs.both(x@follow@uniq, x@follow@ref)")]
    // The owner's O-262 (a) (2026-11-14; PLAN G846, G856): in a generic struct the Closure holds the struct's T (SPEC 3.2.1, 6.1.3), so its
    // erasure needs `T is Owned`: f14gen, f15genT and f23use are invalid without it, and their twins with it valid (they were BU-107's located
    // limit while the Field's Type came from the initializer).
    public void AnErasureInAFieldsInitializerNeedsItsEnvironmentOwned(string id, string declarations, string? record)
        => Assert.Equal(
            [id, .. new[] { record }.OfType<string>()],
            [id, .. RawPointerSyntaxTest.Records("struct P\n    public let f: (i32) -> i32\n    public init(f: (i32) -> i32) => self.f = f@move\n\n" + declarations)]);
}
