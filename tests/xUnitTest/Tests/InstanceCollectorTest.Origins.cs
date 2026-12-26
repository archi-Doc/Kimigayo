// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Backend;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

// DECISIONS R7-M659 (PLAN G1418-O1; SPEC 8.13.3, 15.6.5, 21.3.1): what a body writes, a Type or a callee's substitution, is settled
// (TyCtxt.Settled) before and after it is put in its instance, so a premise that names an Origin of its function (`during k`) selects its conformance in every body that holds that
// instance, whose key binds no Origin, and in every order of the requests that make it. Fail-before: on dev `named` and `stored` are
// InternalInvariant_Kd, `call`, `both`, `both-late` and `local` refused; with an instance's Type erased after its substitution alone, every row but
// `both-late`, `stored` and `item-i` is InternalInvariant_Kd.
// PLAN G3388: `region` and `visit` hold a premise at an Origin that their call publishes as its region; dev 50ab36d3f: InternalInvariant_Kd for both.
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
    private const string SelectRegion = "func reg<T>(o: uniq/(ref/i32 during b), w: Option<(ref/i32 during q) -> i32>, t: ref/T, n: ref/i32 during q) -> i32\n    T is Sel<ref/i32 during b>\n    origin b outlives q\n    return t.get()\n";
    private const string SelectVisit = "func visit<T>(t: ref/T, n: ref/i32 during k, see: (ref/i32 during k) -> i32) -> i32\n    T is Sel<ref/i32 during k>\n    return t.get() + see(n)\n";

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
    [InlineData("region", Select + SelectRegion + "func at(o: uniq/(ref/i32 during b), e: ref/(E during b)) -> i32\n    let n = o@follow\n    return reg(o, .None, e, n)\n", "")]
    [InlineData("region-i", Select + SelectRegion + "func at(o: uniq/(ref/i32 during b), e: ref/(E during c)) -> i32\n    let n = o@follow\n    return reg(o, .None, e, n)\n", "UnprovenConstraint_Kd: return reg(o, .None, e, n)")]
    [InlineData("visit", Select + SelectVisit + "func at(e: ref/(E during b), n: ref/i32 during b) -> i32 => visit(e, n, (func (x) => x@follow))\n", "")]
    [InlineData("visit-i", Select + SelectVisit + "func at(e: ref/(E during c), n: ref/i32 during b) -> i32 => visit(e, n, (func (x) => x@follow))\n", "UnprovenConstraint_Kd: *")]
    [InlineData("item-i", Select + SelectUse + "    let c = func [t]() -> i32 => t.get()\n    return c()\nfunc half(d: ref/D, x: ref/i32 during a) -> i32 => use<D>(d, x)\n", "UnprovenConstraint_Kd: func half(d: ref/D, x: ref/i32 during a) -> i32 => use<D>(d, x)")]
    public void AnInstanceSelectsWithNoOrigin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    private const string Items =
        "contract Sel<T>\n    associate Item\n    func item(self: ref/Self) -> Self.Item\nfunc so<T>(t: ref/T) -> i32 => 1\nspecialize func so<Option<i64>>(t: ref/Option<i64>) -> i32 => 8\n";

    private const string ItemAt = Items +
        "struct D\n    Self is Sel<ref/i32 during static>\n    associate Sel<ref/i32 during static>.Item is i64\n    public init() => ()\n    public func item(self: ref/Self) -> i64 => 70\n" +
        "struct Kp<T>\n    public let v: Option<T>\n    public init() => self.v = .None\nfunc sk<T>(t: ref/T) -> i32 => 1\nspecialize func sk<Kp<i64>>(t: ref/Kp<i64>) -> i32 => 8\n";

    private const string ItemUse = "func f(d: ref/D, x: Option<ref/i32 during a>) -> i32\n    origin a outlives static\n";
    private const string ItemName = "D.(Sel<ref/i32 during a>).Item";
    private const string ItemStored =
        "struct Ks<T> {k}\n    T is Sel<ref/i32 during k>\n    public let v: Option<T.(Sel<ref/i32 during k>).Item>\n    public let w: Option<ref/i32 during k>\n" +
        "    public init(t: ref/T, w: Option<ref/i32 during k>)\n        self.v = .Some(t.item())\n        self.w = w\n";

    private const string ItemPer = Items +
        "struct D\n    Self is Sel<(ref/i32) -> i32>\n    associate Item is i64\n    public init() => ()\n    public func item(self: ref/Self) -> i64 => 70\n";

    private const string ItemPerName = "(Sel<(ref/i32) -> i32>).Item";
    private const string ItemHeads =
        "contract Sel<F>\n    associate Item\ncontract P1<F>: Sel<F>\n    associate Sel<F>.Item is i32\ncontract P2<F>: Sel<F>\n    associate Sel<F>.Item is i64\n" +
        "func so<T>(t: ref/T) -> i32 => 1\nspecialize func so<Option<i64>>(t: ref/Option<i64>) -> i32 => 8\n" +
        "struct Dg<V>\n    Self is P1<(ref/i32) -> i32> when V is i32\n    Self is P2<(ref/i32 during static) -> i32> when V is i64\n    public let v: Option<V>\n    public init() => self.v = .None\n" +
        "func u1<T>(t: ref/T) -> i32\n    T is Sel<(ref/i32) -> i32>\n    let i: Option<T.(Sel<(ref/i32) -> i32>).Item> = .None\n    return so(i@ref)\n" +
        "func u2<T>(t: ref/T) -> i32\n    T is Sel<(ref/i32 during static) -> i32>\n    let i: Option<T.(Sel<(ref/i32 during static) -> i32>).Item> = .None\n    return so(i@ref)\n";

    // SPEC 8.2.3, 8.13.3, 21.3.1 (DECISIONS R7-M659): an associated projection and the Type it names have one instance, so a body that names the
    // Item by a reference its view relates to its subject's declared one in no Origin (`during a` for `static`, a quantified input) runs the
    // specialization its Type selects: `so`, `sk`, `sn`, `st`, `m` and `ask` have no instance of their first declaration. Of two paths with one
    // erased reference the one that holds gives the Item. Fail-before: dev refuses them (UnprovenConstraint_Kd; `quantified` is
    // InternalInvariant_Kd; so is `quantified-stored`, whose path no selection took); with Types erased but not settled, an instance of the
    // first declaration, which prints 1 for 8, or, `quantified`, `quantified-*` and `heads-*`, InternalInvariant_Kd.
    [Theory]
    [InlineData("local", ItemAt + ItemUse + "    let i: Option<" + ItemName + "> = .None\n    return so(i@ref)\n", "")]
    [InlineData("tuple", ItemAt + "func st<T>(t: ref/T) -> i32 => 1\nspecialize func st<(Option<i64>, i32)>(t: ref/(Option<i64>, i32)) -> i32 => 8\n" + ItemUse + "    let i: (Option<" + ItemName + ">, i32) = (.None, 1)\n    return st(i@ref)\n", "")]
    [InlineData("argument", ItemAt + ItemUse + "    let b = Kp<" + ItemName + ">.init()\n    return sk(b@ref)\n", "Fn init [Kp<i64>]")]
    [InlineData("item", ItemAt + ItemUse + "    let b = Kp<" + ItemName + ">.init()\n    let g = sk<Kp<" + ItemName + ">>\n    return g(b@ref)\n", "Fn init [Kp<i64>]")]
    [InlineData("result", ItemAt + "func mk<T>(t: ref/T, n: Option<ref/i32 during k>) -> Option<T.(Sel<ref/i32 during k>).Item>\n    T is Sel<ref/i32 during k>\n    return .Some(t.item())\n" + ItemUse + "    let i = mk<D>(d, x)\n    return so(i@ref)\n", "Fn mk [D]")]
    [InlineData("input", ItemAt + ItemUse + "    let b = Kp<" + ItemName + ">.init()\n    let c = func (x: ref/Kp<" + ItemName + ">) -> i32 => sk(x)\n    return c(b@ref)\n", "Fn init [Kp<i64>]")]
    [InlineData("erased", ItemAt + ItemUse + "    let b = Kp<" + ItemName + ">.init()\n    let g: (ref/Kp<" + ItemName + ">) -> i32 = func (x: ref/Kp<" + ItemName + ">) -> i32 => sk(x)\n    return g(b@ref)\n", "Fn init [Kp<i64>]")]
    [InlineData("closure", ItemAt + ItemUse + "    let c = func []() -> i32\n        let i: Option<" + ItemName + "> = .None\n        return so(i@ref)\n    return c()\n", "")]
    [InlineData("length", ItemAt + "func sn<length N, T>(t: ref/[N of T]) -> i32 => 1\nspecialize func sn<2, Option<i64>>(t: ref/[2 of Option<i64>]) -> i32 => 8\n" + ItemUse + "    let i: [2 of Option<" + ItemName + ">] = [.None, .None]\n    return sn(i@ref)\n", "")]
    [InlineData("member", ItemAt + "struct Ms\n    public init() => ()\n    public func m<T>(self: ref/Self, t: ref/T) -> i32 => 1\n    specialize func m<Option<i64>>(self: ref/Self, t: ref/Option<i64>) -> i32 => 8\n" + ItemUse + "    let i: Option<" + ItemName + "> = .None\n    let s = Ms.init()\n    return s.m(i@ref)\n", "")]
    [InlineData("requirement", ItemAt + "contract Ask\n    func ask<T>(self: ref/Self, t: ref/T) -> i32\nstruct An\n    Self is Ask\n    public init() => ()\n    public func ask<T>(self: ref/Self, t: ref/T) -> i32 => 1\n    specialize func ask<Option<i64>>(self: ref/Self, t: ref/Option<i64>) -> i32 => 8\nfunc via<A, T>(a: ref/A, t: ref/T) -> i32\n    A is Ask\n    return a.ask(t)\n" + ItemUse + "    let i: Option<" + ItemName + "> = .None\n    let s = An.init()\n    return via(s@ref, i@ref)\n", "Fn via [An, Option<i64>]")]
    [InlineData("stored", ItemAt + ItemStored + ItemUse + "    let k = Ks.init(d, x)\n    return so(k.v@ref)\n", "Fn init [Ks<D>]")]
    [InlineData("held", ItemAt + ItemStored + ItemUse + "    let k = Ks.init(d, x)\n    return 8\n", "Fn init [Ks<D>]")]
    [InlineData("quantified", ItemPer + "func f(d: ref/D) -> i32\n    let i: Option<D." + ItemPerName + "> = .None\n    return so(i@ref)\n", "")]
    [InlineData("quantified-local", ItemPer + "func use<T>(t: ref/T) -> i32\n    T is Sel<(ref/i32) -> i32>\n    let i: Option<T." + ItemPerName + "> = .Some(t.item())\n    return so(i@ref)\nfunc f(d: ref/D) -> i32 => use(d)\n", "Fn use [D]")]
    [InlineData("quantified-result", ItemPer + "func mk<T>(t: ref/T) -> Option<T." + ItemPerName + ">\n    T is Sel<(ref/i32) -> i32>\n    return .Some(t.item())\nfunc f(d: ref/D) -> i32\n    let i = mk(d)\n    return so(i@ref)\n", "Fn mk [D]")]
    [InlineData("quantified-stored", ItemPer + "struct Kh<T>\n    T is Sel<(ref/i32) -> i32>\n    public let v: Option<T." + ItemPerName + ">\n    public init(t: ref/T) => self.v = .Some(t.item())\nfunc f(d: ref/D) -> i32\n    let k = Kh.init(d)\n    return so(k.v@ref)\n", "Fn init [Kh<D>]")]
    [InlineData("heads-1", ItemHeads + "func f(a: ref/Dg<i32>) -> i32 => u1(a)\n", "Fn so [Option<i32>] | Fn u1 [Dg<i32>]")]
    [InlineData("heads-2", ItemHeads + "func f(b: ref/Dg<i64>) -> i32 => u2(b)\n", "Fn u2 [Dg<i64>]")]
    public void AProjectionAndTheTypeItNamesAreOneInstance(string form, string source, string instances) => AssertInstances(form, source, instances);

    private const string PerCall = "(ref/i32) -> i32";
    private const string AtStatic = "(ref/i32 during static) -> i32";
    private const string Holder = "contract Has<G>\nstruct E\n    Self is Has<" + PerCall + ">\n    public init() => ()\n";
    private const string Slots = "struct Vb<T, V>\n    public init() => ()\n    public virtual func h(self: objref/Self) -> i32\n        ";
    private const string Slot = "open " + Slots + "V is Has<T>\n        return 4\n";
    private const string PerSlot = "    let q = Vb<" + PerCall + ", E>.init()@obj\n    let a = q.h()\n";
    private const string StaticSlot = "    let s = Vb<" + AtStatic + ", E>.init()@obj\n";
    private const string ItemPath = "contract C\n    associate It\nstruct G<T>\n    Self is C when T is " + PerCall + "\n        associate It is i64\n    public init() => ()\n" +
        "func k<U>(u: ref/U, x: U.(C).It) -> U.(C).It\n    U is C\n    return x@move\n";

    // SPEC 6.4.3, 8.2.3, 8.8.2, 8.13.3 (DECISIONS R7-M659): a condition is read at the key of the instance (Binding.KeyScope): a virtual has its slot
    // and a requirement its witness where the condition holds for a Type of the key, a negated condition too, and a conditional conformance gives its
    // Item. What is per call is in the key (the owner's O-1224, O-1226, O-1227), so the two objects of `slot-*` are two instances, of which one has `h`,
    // in either order. Fail-before: one instance for both; with the Types settled but not the conditions, `slot-*`, `not` and `path` had no `h` (a null
    // entry without a record) or InternalInvariant_Kd.
    [Theory]
    [InlineData("slot-qs", Holder + Slot + "func f()\n" + PerSlot + StaticSlot, "Fn h [Vb<(ref/i32) -> i32, E>] | Fn init [Vb<(ref/i32) -> i32, E>] | Fn init [Vb<(ref/i32) -> i32, E>]")]
    [InlineData("slot-sq", Holder + Slot + "func f()\n" + StaticSlot + PerSlot, "Fn h [Vb<(ref/i32) -> i32, E>] | Fn init [Vb<(ref/i32) -> i32, E>] | Fn init [Vb<(ref/i32) -> i32, E>]")]
    [InlineData("not", AtStaticHolder + "open " + Slots + "V is not Has<T>\n        return 4\nfunc f()\n" + PerSlot, "Fn h [Vb<(ref/i32) -> i32, E>] | Fn init [Vb<(ref/i32) -> i32, E>]")]
    [InlineData("path", Holder + "contract Nm\n    func n(self: ref/Self) -> i32\nstruct W<T, V>\n    Self is Nm when V is Has<T>\n        public func n(self: ref/Self) -> i32 => 4\n    public init() => ()\nfunc u<X>(x: ref/X) -> i32\n    X is Nm\n    return x.n()\nfunc f()\n    let w = W<" + PerCall + ", E>.init()\n    let a = u(w@ref)\n", "Fn init [W<(ref/i32) -> i32, E>] | Fn n [W<(ref/i32) -> i32, E>] | Fn u [W<(ref/i32) -> i32, E>]")]
    [InlineData("item", ItemPath + "func f()\n    let g = G<" + PerCall + ">.init()\n    let a = k(g@ref, 8)\n", "Fn init [G<(ref/i32) -> i32>] | Fn k [G<(ref/i32) -> i32>]")]
    public void AConditionIsReadAtTheKey(string form, string source, string instances) => AssertInstances(form, source, instances);

    private const string Paths =
        Holder + "contract Mark\nstruct K<V, W>\n    Self is Mark when V is Has<W>\n    public init() => ()\nstruct M\n    Self is Mark\n    public init() => ()\n" +
        "contract P<U>\n    func f(self: ref/Self, u: ref/U) -> i32\ncontract A<U>: P<U>\ncontract B<U>: P<U>\n";

    private const string FirstPath = "    Self is A<T> when X is Mark\n        public func f(self: ref/Self, u: ref/T) -> i32 => 1\n";
    private const string SecondPath = "    Self is B<V> when V is Mark\n        public func f(self: ref/Self, u: ref/V) -> i32 => 2\n";
    private const string PathUse =
        "    public init() => ()\nfunc u<X, U>(x: ref/X, u: ref/U) -> i32\n    X is P<U>\n    return x.f(u)\nfunc g()\n    let q = K<E, " + PerCall + ">.init()\n    let s = K<E, " + AtStatic + ">.init()\n";

    private const string Joined = "    let d = D<K<E, " + AtStatic + ">, K<E, " + PerCall + ">, M>.init()\n    let a = u(d@ref, q@ref)\n";

    private const string IdentityPaths =
        Holder + "contract P<U>\n    func f(self: ref/Self, u: ref/U) -> i32\ncontract A<U>: P<U>\ncontract B<U>: P<U>\ncontract Mark\nstruct K<V, W>\n    Self is Mark when V is Has<W>\n    public init() => ()\n";

    private const string IdentityUse = "    public init() => ()\nfunc u<X, U>(x: ref/X, u: ref/U) -> i32\n    X is P<U>\n    return x.f(u)\nfunc g()\n    let n: i32 = 3\n";

    // SPEC 8.9.2, 8.13.3 (DECISIONS R7-M659): two paths whose conditions exclude each other may map one requirement to two members. At a key at
    // which both may hold, since what excludes them is an identity that the key leaves open (Binding.KeyScope), no member is the key's: the located limit at
    // the call, once, in either order of the paths (CapabilityGap.JoinedWitness), never the first member. Where the Types' per-call Origins, which
    // the key keeps (the owner's O-1224, O-1226, O-1227), or their heads (`plain`) keep the paths apart, each runs.
    [Theory]
    [InlineData("joined-ab", Paths + "struct D<T, V, X>\n    T is not Mark\n" + FirstPath + SecondPath + PathUse + Joined, "")]
    [InlineData("joined-ba", Paths + "struct D<T, V, X>\n    T is not Mark\n" + SecondPath + FirstPath + PathUse + Joined, "")]
    [InlineData("joined-both", Paths + "struct D<T, V, X>\n    T is not Mark\n" + FirstPath + SecondPath + PathUse + Joined + "    let b = u(d@ref, s@ref)\n", "")]
    [InlineData("identity-ab", IdentityPaths + "struct D<T, V, X, Y, Z>\n    X is not Has<Y>\n    Self is A<T> when X is Has<Z>\n        public func f(self: ref/Self, u: ref/T) -> i32 => 1\n    Self is B<V> when Z is Y\n        public func f(self: ref/Self, u: ref/V) -> i32 => 2\n" + IdentityUse + "    let d = D<i32, i32, E, " + AtStatic + ", " + PerCall + ">.init()\n    let a = u(d@ref, n@ref)\n", "Unsupported_Kd: return x.f(u)")]
    [InlineData("identity-ba", IdentityPaths + "struct D<T, V, X>\n    Self is B<V> when X is Mark\n        public func f(self: ref/Self, u: ref/V) -> i32 => 2\n    Self is A<T> when X is K<E, " + AtStatic + ">\n        public func f(self: ref/Self, u: ref/T) -> i32 => 1\n" + IdentityUse + "    let d = D<i32, i32, K<E, " + PerCall + ">>.init()\n    let a = u(d@ref, n@ref)\n", "Unsupported_Kd: return x.f(u)")]
    [InlineData("declared", Paths + "struct D<T, V, X>\n    T is not Mark\n" + FirstPath + SecondPath + PathUse, "")]
    [InlineData("plain", Paths + "struct D<T, V, X>\n    T is not Mark\n" + FirstPath + SecondPath + PathUse + "    let d = D<i32, M, M>.init()\n    let m = M.init()\n    let i: i32 = 3\n    let a = u(d@ref, i@ref)\n    let b = u(d@ref, m@ref)\n", "")]
    public void AKeyWithTwoWitnessesIsTheLocatedLimit(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    private const string AtStaticHolder = "contract Has<G>\nstruct E\n    Self is Has<" + AtStatic + ">\n    public init() => ()\n";

    // SPEC 6.4.3, 8.9.2, 8.13.3 (DECISIONS R7-M659): a key that names no Origin is one Type, and a condition at it is read as written, an Origin that the
    // condition itself writes included. Fail-before: with every key read as if it named one, `not` filled a slot that does not exist, whose body meets the
    // backend's limit (Unsupported_Kd), `two` joined a path that holds with one that does not (Unsupported_Kd), and `grow` filled `Vb<W<V>>`
    // of `Vb<V>` without end (GenerationResourceLimit_Kd). dev accepts all three.
    [Theory]
    [InlineData("not", "contract Has<G>\nstruct E\n    Self is Has<ref/i32 during static>\n    public init() => ()\nopen struct Vb<T, V>\n    T is PrimitiveInteger\n    public init() => ()\n    public virtual func h(self: objref/Self, x: T) -> T\n        V is not Has<ref/i32 during static>\n        return x / x\n    public virtual func i(self: objref/Self) -> i32 => 9\nfunc g() -> i32\n    let o = Vb<i128, E>.init()@obj\n    return o.i()\n")]
    [InlineData("two", Holder + "struct F\n    Self is Has<" + AtStatic + ">\n    public init() => ()\nstruct N\n    public init() => ()\ncontract Mark\nstruct M\n    Self is Mark\n    public init() => ()\nstruct K<V>\n    Self is Mark when V is Has<" + AtStatic + ">\n    public init() => ()\ncontract P<U>\n    func f(self: ref/Self, u: ref/U) -> i32\ncontract A<U>: P<U>\ncontract B<U>: P<U>\nstruct D<T, V, X>\n    T is not Mark\n" + FirstPath + SecondPath + "    public init() => ()\nfunc u<X, U>(x: ref/X, u: ref/U) -> i32\n    X is P<U>\n    return x.f(u)\nfunc g()\n    let d = D<K<E>, K<E>, M>.init()\n    let k = K<E>.init()\n    let a = u(d@ref, k@ref)\n    let c = D<N, K<F>, N>.init()\n    let h = K<F>.init()\n    let b = u(c@ref, h@ref)\n")]
    [InlineData("grow", Holder + "struct W<V>\n    Self is Has<" + AtStatic + "> when V is Has<" + AtStatic + ">\n    public init() => ()\nopen struct Vb<V>\n    public init() => ()\n    public virtual func h(self: objref/Self) -> i32\n        V is Has<" + AtStatic + ">\n        let o = Vb<W<V>>.init()@obj\n        return o.i()\n    public virtual func i(self: objref/Self) -> i32 => 9\nfunc g() -> i32\n    let o = Vb<E>.init()@obj\n    return o.i()\n")]
    public void AKeyOfOneTypeIsReadAsThatType(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", string.Empty);

    private const string SubtypeView =
        AtStaticHolder + "open struct Vb<T, V>\n    let g: Option<T>\n    public init() => self.g = .None\n    public virtual func h(self: objref/Self) -> i32\n        V is Has<T>\n        return 4\n" +
        "    public virtual func i(self: objref/Self) -> i32 => 9\nfunc c(o: objref/Vb<" + AtStatic + ", E>) -> i32 => o.h()\nlet o = Vb<";

    private const string SubtypeCall = ", E>.init()@obj\nConsole.writeLine(\"\\(c(o@objref))\")\n";

    private const string SecondInstance =
        "contract Sel<F>\nstruct D\n    Self is Sel<" + PerCall + ">\n    public init() => ()\nopen struct Sv<T, E>\n    public let n: T\n    public let e: E\n    public init(n: T, e: E)\n        self.n = n@move\n        self.e = e@move\n" +
        "    public virtual func f(self: objref/Self) -> i32\n        E is Sel<T>\n        return 5\nfunc pc(x: ref/i32) -> i32 => x@follow\nfunc ps(x: ref/i32 during static) -> i32 => 1\n" +
        "public func main()\n    let s: " + AtStatic + " = ps\n    let p: " + PerCall + " = pc\n    let a = Sv.init(s@move, D.init())@obj\n    let b = Sv.init(p@move, D.init())@obj\n    Console.writeLine(\"\\(b.f())\")\n";

    // SPEC 6.4.3 (DECISIONS R7-M659, PLAN G3368): an object has the slots of its own Type. `Sv<(ref/i32) -> i32, D>` has `f`, and the Type created before
    // it, which differs in what is per call alone, has none. dev ended with an access violation, at O0 and O2, where the two had one vtable.
    [Fact]
    public void ASlotOfOneTypeIsThereForItsKey() => ScalarEmissionTest.EmitFixture("KeySlotSecondInstance", SecondInstance, "5\n");

    // SPEC 15.3.5 (PLAN G3447; the owner's O-1232 (A)): `V is Has<T>` of the virtual `h` fixes the quantification of T, so an object of
    // `Vb<(ref/i32) -> i32, E>`, which has no `h`, is not viewed as `Vb<(ref/i32 during static) -> i32, E>`, which has one; an object made at that Type is.
    [Theory]
    [InlineData("changed", SubtypeView + PerCall + SubtypeCall, "UnprovenOriginContract_Kd: Console.writeLine(\"\\(c(o@objref))\")")]
    [InlineData("own", SubtypeView + AtStatic + SubtypeCall, "")]
    public void AViewKeepsTheQuantificationThatAVirtualsConstraintReads(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 6.4.3, 8.2.3, 8.13.3 (DECISIONS R7-M659; PLAN G2541, G2544, G2706): a condition on an associated Type that names an Origin is read at the
    // instance's key: at a virtual slot, at a requirement whose Contract argument is such a Type, and beside the Loan conflict of an INVALID
    // program. Fail-before, on 50ab36d3f: InternalInvariant_Kd at each.
    [Theory]
    [InlineData("virtual-v", "contract HasItem\n    associate Item\nopen struct Sg<D>\n    D is HasItem\n    public init() => ()\n    public virtual func m(self: objref/Self, c: uniq/Array<i32> during w) -> D.(HasItem).Item\n        D.(HasItem).Item is ref/i32 during w\n        return c@follow[0]@ref\nstruct Hs {a}\n    Self is HasItem\n    associate HasItem.Item is ref/i32 during a\n    public init(z: ref/i32 during a) => ()\nfunc m1<E>(m: objref/Sg<E>, b: uniq/Array<i32> during c, d: ref/E) -> i32\n    E is HasItem\n    E.(HasItem).Item is ref/i32 during c\n    let r = m.m(b)\n    let u = r@follow\n    b@follow = [1, 2, 3, 4]\n    return u\nfunc m2(b: uniq/Array<i32> during c, y: ref/i32 during c) -> i32\n    let h: Hs during c = Hs.init(y)\n    let m = Sg<Hs during c>.init()@obj\n    return m1(m@objref, b, h@ref)\npublic func main()\n    let y: i32 = 5\n    var b: Array<i32> = [7, 8, 9]\n    let x = m2(b@uniq, y@ref)\n    Console.writeLine(\"read \\(x)\")\n", "")]
    [InlineData("requirement-v", "contract HasItem\n    associate Item\ncontract Put<X, V>\n    func put(self: ref/Self, k: uniq/X, v: V)\nstruct Ky {c, d}\n    origin c outlives d\n    Self is Copy\n    Self is HasItem\n    associate HasItem.Item is uniq/(ref/i32 during c) during d\n    public init() => ()\nstruct Im {c, d}\n    origin c outlives d\n    Self is Put<uniq/(ref/i32 during c) during d, ref/i32 during c>\n    public init() => ()\n    public func put(self: ref/Self, k: uniq/(uniq/(ref/i32 during c) during d), v: ref/i32 during c) => k@follow@follow = v\nfunc eat<Q>(x: Q) => ()\nfunc use<M, E>(m: ref/M, e: ref/E, b: uniq/i32 during c, x: E.(HasItem).Item)\n    E is HasItem\n    E is Copy\n    M is Put<E.(HasItem).Item, ref/i32 during c>\n    var r = x@move\n    b@follow = 7\n    m.put(r@uniq, b@follow@ref)\n    eat(r@move)\nfunc run(m: ref/Im {t}, e: ref/Ky {u}, n: uniq/i32 during t.c, s: uniq/(ref/i32 during t.c) during t.d)\n    origin u.c == t.c\n    origin u.d == t.d\n    use(m, e, n, s)\npublic func main()\n    var n: i32 = 7\n    let z: i32 = 1\n    var s: ref/i32 = z@ref\n    let m = Im.init()\n    let e = Ky.init()\n    run(m@ref, e@ref, n@uniq, s@uniq)\n    Console.writeLine(\"read \\(s@follow)\")\n", "")]
    [InlineData("virtual-i", "group G\n    public func leak<T>(x: T) -> ref/T during a\n        let p = Raw.allocate<T>(1)\n        unsafe\n            Raw.initialize(p, x@move)\n            return (*p)@ref\ncontract Fam\n    associate View(o)\nstruct M\n    Self is Fam\n    associate View(o) is ref/(i32, ref/i32 during o) during o\n    public init() => ()\nopen struct Sv<T, X>\n    T is Fam\n    X is Copy\n    public init() => ()\n    public virtual func f(self: objref/Self, k: uniq/(T.(Fam).View(a)) during s, v: ref/i32 during a, z: ref/i32 during e)\n        T.(Fam).View(a) is ref/(X, ref/i32 during a) during e\n        let x: X = k@follow@follow.0\n        k@follow = G.leak((x, v))\nfunc use<W, Y>(m: objref/Sv<W, Y>, b: uniq/i32 during c, y: ref/i32 during d, x: (W.(Fam).View(c))) -> i32\n    W is Fam\n    W.(Fam).View(c) is ref/(Y, ref/i32 during c) during d\n    Y is Copy\n    var r = x@move\n    m.f(r@uniq, b@follow@ref, y)\n    b@follow = 91\n    return r@follow.1@follow\nfunc go(m: objref/Sv<M, i32>, b: uniq/i32 during c, y: ref/i32 during c, x: ref/(i32, ref/i32 during c) during c) -> i32 => use<M, i32>(m, b, y, x)\npublic func main()\n    var b: i32 = 1\n    let o: i32 = 5\n    let t = (7, o@ref)\n    let m = Sv<M, i32>.init()@obj\n    let n = go(m@objref, b@uniq, o@ref, t@ref)\n    Console.writeLine(\"\\(n)\")\n", "ComparisonLoanConflict_Kd: b@follow = 91")]
    public void AConditionOnAnAssociatedTypeIsReadAtTheKey(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    private const string PerCallUnit = "(ref/i32) -> ()";
    private const string AtStaticUnit = "(ref/i32 during static) -> ()";
    private const string Widgets = "open struct Widget\n    public init() => ()\nstruct Tag<T> : Widget\n    public init() : base() => ()\nfunc ask(w: objref/Widget) -> bool => w is Tag<" + PerCallUnit + ">\n";

    private const string Tags = Widgets +
        "func make<T>() -> obj/Widget\n    T is Owned\n    return Tag<T>.init()@obj@move@obj/Widget\nfunc maker<T>() -> () -> obj/Widget\n    T is Owned\n    return func [] () => Tag<T>.init()@obj@move@obj/Widget\n" +
        "contract Maker\n    func make(self: ref/Self) -> obj/Widget\nstruct Kit<T>\n    T is Owned\n    Self is Maker\n    public init() => ()\n    public func make(self: ref/Self) -> obj/Widget => Tag<T>.init()@obj@move@obj/Widget\n" +
        "func through<M>(m: ref/M) -> obj/Widget\n    M is Maker\n    return m.make()\ncontract P<U>\n    associate Item\ncontract A<U>: P<U>\ncontract B<U>: P<U>\n" +
        "struct D<T, V>\n    Self is A<T>\n    Self is B<V>\n    associate P<T>.Item is T\n    associate P<V>.Item is V\n    public init() => ()\nfunc kid<X, U>() -> obj/Widget\n    X is P<U>\n    X.(P<U>).Item is Owned\n    return Tag<X.(P<U>).Item>.init()@obj@move@obj/Widget\n" +
        "func say(form: string, x: obj/Widget, y: obj/Widget) => Console.writeLine(\"\\(form) \\(ask(x@objref)) \\(ask(y@objref))\")\n" +
        "func both(w: objref/Widget) -> bool => w is Tag<(ref/i32, ref/i32) -> ref/i32>\npublic func main()\n    say(\"call\", make<" + PerCallUnit + ">(), make<" + AtStaticUnit + ">())\n" +
        "    let f = maker<" + PerCallUnit + ">()\n    let g = maker<" + AtStaticUnit + ">()\n    say(\"closure\", f(), g())\n" +
        "    let a = Kit<" + PerCallUnit + ">.init()\n    let b = Kit<" + AtStaticUnit + ">.init()\n    say(\"witness\", through(a@ref), through(b@ref))\n" +
        "    say(\"item\", kid<D<" + PerCallUnit + ", " + AtStaticUnit + ">, " + PerCallUnit + ">(), kid<D<" + PerCallUnit + ", " + AtStaticUnit + ">, " + AtStaticUnit + ">())\n" +
        "    let x = make<(ref/i32, ref/i32) -> ref/i32>()\n    let y = make<(ref/i32, ref/i32 during static) -> ref/i32>()\n    Console.writeLine(\"meet \\(both(x@objref)) \\(both(y@objref))\")\n";

    private const string SettledPaths = Paths + "struct D<T, V, X>\n    T is not Mark\n" + FirstPath + SecondPath + PathUse + Joined + "    let b = u(d@ref, s@ref)\n    Console.writeLine(\"\\(a) \\(b)\")\npublic func main() => g()\n";

    private const string Buttons =
        "open struct Widget\n    public init() => ()\nstruct Button<F> : Widget\n    public var onClick: F\n    public init(onClick: F) : base() => self.onClick = onClick@move\n" +
        "func fromWidget(w: objref/Widget) -> bool => w is Button<" + PerCallUnit + ">\nfunc fromButton(w: objref/Button<" + AtStaticUnit + ">) -> bool => w is Button<" + PerCallUnit + ">\npublic func main()\n" +
        "    let s: " + AtStaticUnit + " = func [] (x: ref/i32 during static) -> () => ()\n    let q: " + PerCallUnit + " = func [] (x: ref/i32) -> () => ()\n    let a = Button.init(s@move)@obj\n    let b = Button.init(q@move)@obj\n" +
        "    Console.writeLine(\"\\(fromWidget(a@objref/Widget)) \\(fromButton(a@objref))\")\n    Console.writeLine(\"\\(fromWidget(b@objref/Widget)) \\(fromButton(b@objref))\")\n";

    private const string SlotView = Widgets +
        "open struct Vb<T> : Widget\n    T is Owned\n    let g: Option<T>\n    public init() : base() => self.g = .None\n    public virtual func make(self: objref/Self) -> obj/Widget => Tag<T>.init()@obj@move@obj/Widget\n" +
        "func see(o: objref/Vb<" + AtStaticUnit + ">) -> obj/Widget => o.make()\npublic func main()\n    let o = Vb<" + PerCallUnit + ">.init()@obj\n    let x = see(o@objref)\n    Console.writeLine(\"\\(ask(x@objref))\")\n";

    private const string GuardBody =
        "\n    T is Owned\n    let g: Option<T>\n    public init() => self.g = .None\n    drop\n        let w = Tag<T>.init()@obj@move@obj/Widget\n        Console.writeLine(\"\\(w@objref is Tag<" + PerCallUnit + ">)\")\n";

    private const string Guards = Widgets + "struct Guard<T>" + GuardBody;
    private const string DropView = Guards +
        "func eat(g: Guard<" + AtStaticUnit + ">) => ()\npublic func main()\n    let a = Guard<" + PerCallUnit + ">.init()\n    eat(a@move)\n    let b = Guard<" + PerCallUnit + ">.init()\n";

    private const string Handles = Guards + "open struct Vessel<T>" + GuardBody + "struct Late<T> : Vessel<T>\n    T is Owned\n    public init() : base() => ()\n" +
        "struct Box<T>\n    T is Owned\n    let h: rc/Guard<T>\n    public init(h: rc/Guard<T>) => self.h = h@move\n" +
        "func eat(g: rc/Guard<" + AtStaticUnit + ">) => ()\nfunc eatArc(g: arc/Guard<" + AtStaticUnit + ">) => ()\nfunc eatLate(g: rc/Late<" + AtStaticUnit + ">) => ()\nfunc eatVessel(g: rc/Vessel<" + AtStaticUnit + ">) => ()\nfunc eatBox(g: Box<" + AtStaticUnit + ">) => ()\n" +
        "func last()\n    let a = Guard<" + PerCallUnit + ">.init()@rc\n    let b = Kimi.Intrinsics.clone(a@ref)\n    eat(a@move)\n    eat(b@move)\n" +
        "func lastOwn()\n    let a = Guard<" + PerCallUnit + ">.init()@rc\n    let b = Kimi.Intrinsics.clone(a@ref)\n    eat(a@move)\n" +
        "public func main()\n    eat(Guard<" + AtStaticUnit + ">.init()@rc)\n    eat(Guard<" + PerCallUnit + ">.init()@rc)\n    eatArc(Guard<" + PerCallUnit + ">.init()@arc)\n    last()\n    lastOwn()\n" +
        "    eatBox(Box<" + PerCallUnit + ">.init(Guard<" + PerCallUnit + ">.init()@rc))\n    eatLate(Late<" + PerCallUnit + ">.init()@rc)\n    eatVessel(Vessel<" + PerCallUnit + ">.init()@rc)\n";

    // SPEC 3.3.1, 3.8, 6.4.3, 13.6.2, 16.3.3 (the owner's O-1224, O-1226, O-1227): what is per call is part of a runtime identity, in each body that makes a Type
    // or tests one; an object keeps its own through a view, a virtual call and the release of a shared handle of a supertype, whichever goes last,
    // while a value that moves to a wider Type is destroyed as that one. Fail-before, dev: `SettledTags`, `SettledButtons` and the first row of `SettledHandles`
    // are true throughout. With a handle releasing the payload that it names, `SettledHandles` is false but for `Vessel`'s.
    [Theory]
    [InlineData("SettledTags", Tags, "call true false\nclosure true false\nwitness true false\nitem true false\nmeet true false\n")]
    [InlineData("SettledButtons", Buttons, "false false\ntrue true\n")]
    [InlineData("SettledPaths", SettledPaths, "2 1\n")]
    [InlineData("SettledSlotView", SlotView, "true\n")]
    [InlineData("SettledDropView", DropView, "false\ntrue\n")]
    [InlineData("SettledHandles", Handles, "false\ntrue\ntrue\ntrue\ntrue\ntrue\ntrue\ntrue\n")]
    public void WhatIsPerCallIsPartOfTheRuntimeIdentity(string fixture, string source, string output) => ScalarEmissionTest.EmitFixture(fixture, source, output);

    private static void AssertInstances(string form, string source, string instances)
    {
        var c = MirBuildTest.Compile(source + "()");
        Assert.True(c.Binding.Result.IsComplete, form + ": " + MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(instances, string.Join(" | ", set.Items[set.RootCount..].ToArray().Where(static x => x.Key.Body.Def.Kind == MirBodyKind.Fn && x.Representative is not null)
            .Select(x => Label(program, x)).Order(StringComparer.Ordinal)));
    }
}
