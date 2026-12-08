// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 8.3.2, 8.5, 8.6.1, 8.9: bound Contract references, projections, requirements and conformances are identified by their
// normalized form under all of a declaration's premises, and a Type identical with a proper part of itself is a premise error.
public partial class TypeIdentityTest
{
    private const string PairStruct = "struct Pair\n    public var a: i32 = 1\n    public init() => ()\n";

    private const string HasItem = "contract HasItem\n    associate Item\nstruct SrcI\n    Self is HasItem\n    associate HasItem.Item is i32\n    public init() => ()\nstruct SrcU\n    Self is HasItem\n    associate HasItem.Item is u8\n    public init() => ()\n";

    private const string Iter = "contract Iter<T>\n    func size(self: ref/Self) -> i32\ncontract Seq<T>: Iter<T>\nfunc use<T>(x: ref/T) -> i32\n    T is Iter<i32>\n    return x.size()\n";

    private const string Tagged = "contract Iter<T>\n    associate Tag\n";

    private const string TagSeq = "contract Iter<T>\n    associate Tag\ncontract Seq<E>: Iter<E>\n";

    private const string Pick = "contract Pick<T>\n    func pick(self: ref/Self, v: T) -> i32\n";

    private const string PickAlone = "contract Pick<T>\n    func pick(self: ref/Self) -> i32\n";

    private const string UsePick = "func use<X, W>(x: ref/X) -> i32\n    X is Pick<W>\n    return x.pick()\n";

    private const string Holders = "contract Holder<A>\n    associate Item\ncontract Sub<A, B>: Holder<A>, Holder<B>\n";

    private const string Shape = "contract P<T>\n    func size(self: ref/Self, v: T) -> i32\ncontract Q<A>: P<A.(HasItem).Item>\n    A is HasItem\n";

    private const string Effect = "contract P<T>\n    func value(self: ref/Self, x: T) -> T\ncontract Safe\n    func run(self: ref/Self) -> i32\n        effect confined\n";

    private const string Run = "    Self is Safe\n    let inner: T\n    public func run(self: ref/Self) -> i32\n        let x: i32 = 7\n        return self.inner.value(x)\n";

    private const string Base = "contract Base\n    func size(self: ref/Self) -> i32\ncontract Sub: Base\nfunc use<X>(x: ref/X) -> i32\n    X is Base\n    return x.size()\n";

    private const string Nest = "struct Outer<A>\n    public struct Inner\n        public init() => ()\n";

    private const string Converge = "contract C<E>\ncontract Q<U>: C<i32>, C<U>\nfunc need<T>(x: ref/T) -> i32\n    T is C<i32>\n    return 1\n";

    private const string Agree = "contract C<E>\n    associate Item\ncontract Q<U>: C<i32>, C<U>\nstruct Gx<A>\n    Self is Q<A>\n";

    private const string UseItem = "    public init() => ()\nfunc f(a: ref/Gx<i32>) -> ()\n    let v: Gx<i32>.(C<i32>).Item = 1\n    return\n";

    private const string Merged = "struct B<S, R>\n    S is HasItem\n    R is HasItem\n    S.(HasItem).Item is i32\n    R.(HasItem).Item is i32\n";

    private const string MergedWhen = "struct B<S, R>\n    S is HasItem\n    R is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool\n    Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item\n";

    private const string UseTag = "func f(a: ref/B<SrcI, SrcI>) -> ()\n    let t: B<SrcI, SrcI>.(Iter<i32>).Tag = true\n    return\n";

    private const string Two = "contract Q<U, V>: Iter<U>, Iter<V>\n";

    private const string Direct = "contract Q2<U>: Iter<U>\n";

    private const string Key = "struct Name\n    Self is Copy\n    public let id: isize\n    public init(id: isize) => self.id = id\n";

    private const string ShortItem = "contract P<T>\n    associate Item\ncontract R\n    associate X\n";

    private const string Box = "struct Box<A>\n    Self is HasItem\n    associate HasItem.Item is A\n    public init() => ()\n";

    private const string Opt = "contract Marker\nstruct Opt<A>\n    Self is HasItem when A is Marker\n        associate HasItem.Item is A\n    public init() => ()\n";

    // O-639 (e) A1a's rows (r8 §5.2's declarations): two paths to C through D1 and D2, K's binding Y, two references It<..>, HasMore.
    private const string PathC = "contract C\n    associate X\ncontract D1: C\ncontract D2: C\n";

    private const string PathK = "contract Marker\ncontract Describe\n    func describe(self: ref/Self) -> string\ncontract K\n    associate Y\ncontract K1: K\ncontract K2: K\n    Self.(K).Y is i32\n" + PathC;

    private const string PathIt = "contract It<T>\n    associate X\ncontract J1<T>: It<T>\ncontract J2<T>: It<T>\n";

    private const string More = "contract HasItem\n    associate Item\ncontract HasMore: HasItem\n    associate Elem\n    associate HasItem.Item is Elem\n";

    // A1a r1.5's limit rows (RecursiveContractTest's ground-deep chain: B<..<L>>.(C).X is i32 one ground per B, PastLimit past the closure
    // limit) and two paths to K (LimGround), or to K with two associated Types or two references It<..> (the A1a review's C1).
    private const string LimChain = "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\n";

    private const string LimMarkers = "contract Marker\ncontract Describe\n    func describe(self: ref/Self) -> string\n";

    private const string LimGround = LimChain + "contract K\n    associate Y\ncontract D1: K\ncontract D2: K\n" + LimMarkers;

    private const string PastLimit = "B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X";

    // A1b's align rows (SPEC 8.5.1, 8.5.5): Qv through P1v and P2v over two Types' inferred Items, Vv's `i32` and Ww's `u8`.
    private const string PendingQv = "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct Ww\n    Self is HasItem\n    public func item(self: ref/Self) -> u8 => 0\n";

    private const string Need = "contract Marker\nfunc need<X>()\n    X is Marker\n    ()\n";

    private const string PiHeader = "contract PI: Copy, Owned, Addable<Self>, Subtractable<Self>, Multipliable<Self>, Dividable<Self>, RemainderProvider<Self>\n    Self.(Addable<Self>).Output is Self\n    Self.(Subtractable<Self>).Output is Self\n    Self.(Multipliable<Self>).Output is Self\n    Self.(Dividable<Self>).Output is Self\n    Self.(RemainderProvider<Self>).Output is Self\n";

    // A row is (unit, form, program, records). Its verdict comes from SPEC, never from a build: records is empty for a valid program, which
    // also generates, and otherwise lists each expected Error as `Code: source line` (see CompilationTestHelper.AssertRecordsAtLines). unit
    // guard: the row runs today and must keep passing. Any other unit is the plan's unit that makes the row pass: the row is Explicit
    // until that unit lands and removes the marker. `dotnet xUnitTest.dll -class <class> -explicit on` runs all of them.
    [Theory]
    // SPEC 8.2.3, 8.3.1: identity is closed under replacement inside Contract arguments and propositions compare normalized Types, so a premise's
    // reference proves the reference it is identical with, also for a subject identical with a constructed Type (s5). Without the identity the
    // requirement is Unknown (the twins).
    [InlineData("guard", "s1", HasItem + Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Iter<U.(HasItem).Item>\n    return use(x)\n", "")]
    [InlineData("guard", "s1n", HasItem + Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    return use(x)\n", "UnprovenConstraint_Kd: return use(x)")]
    [InlineData("guard", "s2", HasItem + Iter + "func useU<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    return x.size()\nfunc g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Iter<i32>\n    return useU(x, u)\n", "")]
    [InlineData("guard", "s2n", HasItem + Iter + "func useU<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    return x.size()\nfunc g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    T is Iter<i32>\n    return useU(x, u)\n", "UnprovenConstraint_Kd: return useU(x, u)")]
    [InlineData("guard", "s3", HasItem + Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Seq<U.(HasItem).Item>\n    return use(x)\n", "")]
    [InlineData("guard", "s3n", HasItem + Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is HasItem\n    T is Seq<U.(HasItem).Item>\n    return use(x)\n", "UnprovenConstraint_Kd: return use(x)")]
    [InlineData("guard", "s4", Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is i32\n    T is Iter<U>\n    return use(x)\n", "")]
    [InlineData("guard", "s4n", Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is u8\n    T is Iter<U>\n    return use(x)\n", "UnprovenConstraint_Kd: return use(x)")]
    [InlineData("guard", "s5", HasItem + Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is SrcI\n    T is Iter<U.(HasItem).Item>\n    return use(x)\n", "")]
    [InlineData("guard", "s5n", HasItem + Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is SrcU\n    T is Iter<U.(HasItem).Item>\n    return use(x)\n", "UnprovenConstraint_Kd: return use(x)")]
    [InlineData("guard", "s5s", HasItem + Iter + "func g<T, U>(x: ref/T, u: ref/U) -> i32\n    U is SrcI\n    T is Seq<U.(HasItem).Item>\n    return use(x)\n", "")]

    // SPEC 8.5.2, 8.9, 8.9.2: an associated Type is identified by its declaration and normalized bindings, so equal paths count once and the short name
    // is unique; paths with different bindings stay distinct and the short name is ambiguous.
    [InlineData("guard", "fa1", HasItem + Tagged + "func f<T, U>(x: ref/T, t: T.Tag) -> ()\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Iter<i32>\n    T is Iter<U.(HasItem).Item>\n    ()\n", "")]
    [InlineData("guard", "fa2", HasItem + Tagged + "func f<T, U>(x: ref/T, t: T.Tag) -> ()\n    U is HasItem\n    T is Iter<i32>\n    T is Iter<U.(HasItem).Item>\n    ()\n", "AmbiguousBinding_Kd: func f<T, U>(x: ref/T, t: T.Tag) -> ()")]
    [InlineData("guard", "fa4", Tagged + "func f<T>(x: ref/T, t: T.Tag) -> ()\n    T is Iter<i32>\n    T is Iter<i32>\n    ()\n", "")]
    [InlineData("guard", "fa5", HasItem + TagSeq + "func f<T, U>(x: ref/T, t: T.Tag) -> ()\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Seq<U.(HasItem).Item>\n    T is Iter<i32>\n    ()\n", "")]
    [InlineData("guard", "fa6", HasItem + TagSeq + "func f<T, U>(x: ref/T, t: T.Tag) -> ()\n    U is HasItem\n    T is Seq<U.(HasItem).Item>\n    T is Iter<i32>\n    ()\n", "AmbiguousBinding_Kd: func f<T, U>(x: ref/T, t: T.Tag) -> ()")]
    [InlineData("guard", "ar15", HasItem + "func f<T, U>(a: T, b: i32) -> T.Output\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Addable<i32>\n    T is Addable<U.(HasItem).Item>\n    return a + b\nlet sum = f<i32, SrcI>(1, 2)\nrequire sum == 3 else => $abort(\"add\")\n", "")]
    [InlineData("guard", "ar16", HasItem + "func f<T, U>(a: T, b: i32) -> T.Output\n    U is HasItem\n    T is Addable<i32>\n    T is Addable<U.(HasItem).Item>\n    return a + b\n", "AmbiguousBinding_Kd: func f<T, U>(a: T, b: i32) -> T.Output")]
    [InlineData("guard", "an1", HasItem + Holders + "func f<T, U>(x: ref/T, t: T.Item) -> ()\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Sub<i32, U.(HasItem).Item>\n    ()\n", "")]
    [InlineData("guard", "an1n", HasItem + Holders + "func f<T, U>(x: ref/T, t: T.Item) -> ()\n    U is HasItem\n    T is Sub<i32, U.(HasItem).Item>\n    ()\n", "AmbiguousBinding_Kd: func f<T, U>(x: ref/T, t: T.Item) -> ()")]
    [InlineData("C3", "an1c", HasItem + Holders + "func f<T>(x: ref/T, t: T.Item) -> ()\n    T is Sub<i32, SrcI.(HasItem).Item>\n    ()\n", "")]
    [InlineData("guard", "an1cu", HasItem + Holders + "func f<T>(x: ref/T, t: T.Item) -> ()\n    T is Sub<i32, SrcU.(HasItem).Item>\n    ()\n", "AmbiguousBinding_Kd: func f<T>(x: ref/T, t: T.Item) -> ()")]

    // SPEC 8.6.4, 8.9.2, 10.2.1, 12.3.1: equal bound references give one requirement. Distinct ones are distinct candidates: a literal adopts no
    // abstract Type, so rq1n has one candidate; it fits two integer Types (rq1u), and a call with no argument matches both (rq2n).
    [InlineData("guard", "rq1", HasItem + Pick + "func f<T, U>(x: ref/T) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    return x.pick(1)\n", "")]
    [InlineData("guard", "rq1n", HasItem + Pick + "func f<T, U>(x: ref/T) -> i32\n    U is HasItem\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    return x.pick(1)\n", "")]
    [InlineData("guard", "rq1u", HasItem + Pick + "func f<T, U>(x: ref/T) -> i32\n    U is HasItem\n    U.(HasItem).Item is u8\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    return x.pick(1)\n", "AmbiguousBinding_Kd: return x.pick(1)")]
    [InlineData("guard", "rq2", HasItem + PickAlone + "func f<T, U>(x: ref/T) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    return x.pick()\n", "")]
    [InlineData("guard", "rq2n", HasItem + PickAlone + "func f<T, U>(x: ref/T) -> i32\n    U is HasItem\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    return x.pick()\n", "AmbiguousBinding_Kd: return x.pick()")]
    [InlineData("guard", "ad1", HasItem + "contract Bump<T>\n    func bump(self: ref/Self, v: T) -> i32\nstruct Bumper\n    Self is Bump<i32>\n    public init() => ()\n    public func bump(self: ref/Self, v: i32) -> i32 => v\nfunc f<T, U>(x: ref/T, v: U.(HasItem).Item) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Bump<i32>\n    T is Bump<U.(HasItem).Item>\n    return x.bump(v)\nlet n = Bumper.init()\nrequire f<Bumper, SrcI>(n, 4) == 4 else => $abort(\"bump\")\n", "")]

    // SPEC 8.2.3: an available completed binding is a ground of identity, also through a refinement's ancestor (pr1s, s5s).
    [InlineData("guard", "pr1", HasItem + Iter + "func g<T>(x: ref/T) -> i32\n    T is Iter<SrcI.(HasItem).Item>\n    return use(x)\n", "")]
    [InlineData("guard", "pr1u", HasItem + Iter + "func g<T>(x: ref/T) -> i32\n    T is Iter<SrcU.(HasItem).Item>\n    return use(x)\n", "UnprovenConstraint_Kd: return use(x)")]
    [InlineData("guard", "pr1s", HasItem + Iter + "func g<T>(x: ref/T) -> i32\n    T is Seq<SrcI.(HasItem).Item>\n    return use(x)\n", "")]

    // SPEC 8.2.3: premises are judged together, never in written order.
    [InlineData("guard", "o1", HasItem + Pick + "func f<T, U>(x: ref/T) -> i32\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    U.(HasItem).Item is i32\n    U is HasItem\n    return x.pick(1)\n", "")]
    [InlineData("guard", "o1n", HasItem + Pick + "func f<T, U>(x: ref/T) -> i32\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    U.(HasItem).Item is u8\n    U is HasItem\n    return x.pick(1)\n", "AmbiguousBinding_Kd: return x.pick(1)")]
    [InlineData("guard", "o2", HasItem + Iter + "func g<T, U>(x: ref/T) -> i32\n    T is Iter<U.(HasItem).Item>\n    U.(HasItem).Item is i32\n    U is HasItem\n    return use(x)\n", "")]
    [InlineData("guard", "o2n", HasItem + Iter + "func g<T, U>(x: ref/T) -> i32\n    T is Iter<U.(HasItem).Item>\n    U is HasItem\n    return use(x)\n", "UnprovenConstraint_Kd: return use(x)")]

    // SPEC 7.5: a member's clause on its Type's parameter is a conditional member's premise; a literal adopts no abstract Type (oi1n).
    [InlineData("guard", "oi1", HasItem + Pick + "struct W<T, U>\n    U is HasItem\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    let t: T\n    public func run(self: ref/Self) -> i32\n        U.(HasItem).Item is i32\n        return self.t.pick(1)\n", "")]
    [InlineData("guard", "oi1n", HasItem + Pick + "struct W<T, U>\n    U is HasItem\n    T is Pick<i32>\n    T is Pick<U.(HasItem).Item>\n    let t: T\n    public func run(self: ref/Self) -> i32\n        return self.t.pick(1)\n", "")]
    [InlineData("guard", "oi2", HasItem + Iter + "group G\n    public func use<T>(x: ref/T) -> i32\n        T is Iter<i32>\n        return x.size()\nstruct W<T, U>\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    let t: T\n    public func run(self: ref/Self) -> i32\n        U.(HasItem).Item is i32\n        return G.use(self.t)\n", "")]
    [InlineData("guard", "oi2n", HasItem + Iter + "struct W<T, U>\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    let t: T\n    public func run(self: ref/Self) -> i32\n        return use(self.t)\n", "*: return use(self.t)")]

    // SPEC 8.2.3: a chain of premises reaches a Contract argument; 8.3.2 Closed world: without it a distinct parameter is Unknown, never Refuted.
    [InlineData("guard", "pi1", PickAlone + "struct B<S>\n    Self is Pick<S>\n    public init() => ()\n    public func pick(self: ref/Self) -> i32 => 1\n" + UsePick + "func f<U, V, W>(b: ref/B<U>) -> i32\n    V is U\n    V is W\n    return use<B<U>, W>(b)\n", "")]
    [InlineData("guard", "pi1n", PickAlone + "struct B<S>\n    Self is Pick<S>\n    public init() => ()\n    public func pick(self: ref/Self) -> i32 => 1\n" + UsePick + "func f<U, V, W>(b: ref/B<U>) -> i32\n    V is U\n    return use<B<U>, W>(b)\n", "UnprovenConstraint_Kd: return use<B<U>, W>(b)")]
    [InlineData("guard", "pi2", PickAlone + UsePick + "func f<T, U, V>(x: ref/T) -> i32\n    V is U\n    T is Pick<V>\n    return use<T, U>(x)\n", "")]
    [InlineData("guard", "pi3", PickAlone + UsePick + "func f<T, U, V, W>(x: ref/T) -> i32\n    V is U\n    V is W\n    T is Pick<U>\n    return use<T, W>(x)\n", "")]
    [InlineData("guard", "pi3n", PickAlone + UsePick + "func f<T, U, V, W>(x: ref/T) -> i32\n    V is U\n    T is Pick<U>\n    return use<T, W>(x)\n", "UnprovenConstraint_Kd: return use<T, W>(x)")]
    [InlineData("guard", "pi4", Pick + "func f<T, U, V, W>(x: ref/T, w: W) -> i32\n    V is U\n    V is W\n    T is Pick<U>\n    T is Pick<W>\n    return x.pick(w@move)\n", "")]

    // SPEC 8.2.3 Projections, 8.5.2: equal projections of identical subjects and Contract arguments are identical. A qualifier needs conformance
    // evidence (k1n; its `return x` fails on its own, SPEC 23.1.2: the premise alone would not make the Tag u8).
    [InlineData("guard", "k1", HasItem + Tagged + "func f<T, U>(x: T.(Iter<i32>).Tag) -> u8\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is u8\n    return x\n", "")]
    [InlineData("guard", "k1n", HasItem + Tagged + "func f<T, U>(x: T.(Iter<i32>).Tag) -> u8\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is u8\n    return x\n", "UnprovenConstraint_Kd: func f<T, U>(x: T.(Iter<i32>).Tag) -> u8 | TypeMismatch_Kd: return x")]
    [InlineData("guard", "k1c", HasItem + Tagged + "func f<T>(x: T.(Iter<SrcI.(HasItem).Item>).Tag) -> u8\n    T is Iter<SrcI.(HasItem).Item>\n    T.(Iter<SrcI.(HasItem).Item>).Tag is u8\n    return x\n", "")]
    [InlineData("guard", "k2", HasItem + Tagged + "func f<T, U>(x: T.(Iter<U.(HasItem).Item>).Tag) -> u8\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is u8\n    return x\n", "")]
    [InlineData("guard", "k2d", HasItem + Tagged + "func f<T, U>(x: T.(Iter<U.(HasItem).Item>).Tag) -> u8\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is u8\n    return x\n", "")]
    [InlineData("guard", "k3", HasItem + Tagged + Base + "func f<T, U>(x: ref/T.(Iter<U.(HasItem).Item>).Tag) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is Sub\n    return use(x)\n", "")]
    [InlineData("guard", "k3d", HasItem + Tagged + Base + "func f<T, U>(x: ref/T.(Iter<U.(HasItem).Item>).Tag) -> i32\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is Sub\n    return use(x)\n", "")]
    [InlineData("guard", "k4", HasItem + Tagged + Base + "func f<T, U>(x: ref/T.(Iter<U.(HasItem).Item>).Tag) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is Base\n    return x.size()\n", "")]
    [InlineData("c2-5c", "k4c", HasItem + Tagged + Base + "func f<T>(x: ref/T.(Iter<SrcI.(HasItem).Item>).Tag) -> i32\n    T is Iter<SrcI.(HasItem).Item>\n    T.(Iter<SrcI.(HasItem).Item>).Tag is Base\n    return x.size()\n", "")]
    [InlineData("guard", "k4d", HasItem + Tagged + Base + "func f<T, U>(x: ref/T.(Iter<U.(HasItem).Item>).Tag) -> i32\n    U is HasItem\n    T is Iter<U.(HasItem).Item>\n    T.(Iter<U.(HasItem).Item>).Tag is Base\n    return x.size()\n", "")]

    // SPEC 8.2.3, 8.3.1, 8.3.2, 8.5.2, 8.8.2 (R7-C2c2 c2-5c): a fact's Contract argument is read by its completed binding wherever a
    // proof reads it, whatever other premises the declaration has (k4c-w: an unrelated identity premise); without the binding (a
    // distinct Type, a distinct parameter, a refinement in the wrong direction or an unavailable conditional binding) the requirement
    // is Unknown.
    [InlineData("guard", "k4c-w", HasItem + Tagged + Base + "func f<T, W>(x: ref/T.(Iter<SrcI.(HasItem).Item>).Tag) -> i32\n    T is Iter<SrcI.(HasItem).Item>\n    T.(Iter<SrcI.(HasItem).Item>).Tag is Base\n    W is i32\n    return x.size()\n", "")]
    [InlineData("guard", "k4cu", HasItem + Tagged + Base + "func f<T>(x: ref/T.(Iter<SrcI.(HasItem).Item>).Tag) -> i32\n    T is Iter<SrcU.(HasItem).Item>\n    T.(Iter<SrcU.(HasItem).Item>).Tag is Base\n    return x.size()\n", "UnprovenConstraint_Kd: func f<T>(x: ref/T.(Iter<SrcI.(HasItem).Item>).Tag) -> i32 | UnresolvedBinding_Kd: return x.size()")]
    [InlineData("c2-5c", "kq1", HasItem + TagSeq + "func f<T>(x: ref/T, t: T.(Iter<i32>).Tag) -> ()\n    T is Seq<SrcI.(HasItem).Item>\n    ()\n", "")]
    [InlineData("guard", "kq1n", HasItem + TagSeq + "func f<T>(x: ref/T, t: T.(Iter<i32>).Tag) -> ()\n    T is Seq<SrcU.(HasItem).Item>\n    ()\n", "UnprovenConstraint_Kd: func f<T>(x: ref/T, t: T.(Iter<i32>).Tag) -> ()")]
    [InlineData("guard", "kq1r", HasItem + TagSeq + "func f<T>(x: ref/T, t: T.(Seq<i32>).Tag) -> ()\n    T is Iter<SrcI.(HasItem).Item>\n    ()\n", "UnprovenConstraint_Kd: func f<T>(x: ref/T, t: T.(Seq<i32>).Tag) -> ()")]
    [InlineData("c2-5c", "kq2", HasItem + Box + Tagged + "func f<T, U>(x: ref/T, t: T.(Iter<U>).Tag) -> ()\n    T is Iter<Box<U>.(HasItem).Item>\n    ()\n", "")]
    [InlineData("guard", "kq2n", HasItem + Box + Tagged + "func f<T, U>(x: ref/T, t: T.(Iter<U>).Tag) -> ()\n    T is Iter<Box<i64>.(HasItem).Item>\n    ()\n", "UnprovenConstraint_Kd: func f<T, U>(x: ref/T, t: T.(Iter<U>).Tag) -> ()")]
    [InlineData("c2-5c", "kq3", HasItem + Opt + Tagged + "func f<T, V>(x: ref/T, t: T.(Iter<V>).Tag) -> ()\n    V is Marker\n    T is Iter<Opt<V>.(HasItem).Item>\n    ()\n", "")]
    [InlineData("guard", "kq3n", HasItem + Opt + Tagged + "func f<T, V>(x: ref/T, t: T.(Iter<V>).Tag) -> ()\n    T is Iter<Opt<V>.(HasItem).Item>\n    ()\n", "UnprovenConstraint_Kd: func f<T, V>(x: ref/T, t: T.(Iter<V>).Tag) -> () | UnprovenConstraint_Kd: T is Iter<Opt<V>.(HasItem).Item>")]

    // SPEC 8.2.3, 8.5.2 (R7-C2c2 c2-5c): a qualifier's demand inside a premise clause is read by its completed binding too. SPEC 23.1.2
    // (F's CC-33, CC-34): one unproven demand in a premise clause is one record at the clause; G-decl's rows (k4mu, k4ms, k4mc) stay
    // Explicit while a second record of the same demand stands at the whole declaration (ValidateDeclarationProjectionInputs). kq3n above
    // guards its labelled lines: the helper groups records by line, so its header line hides that second record.
    [InlineData("c2-5c", "k4m", HasItem + Tagged + Base + "func f<T>(x: ref/T) -> i32\n    T is Iter<i32>\n    T.(Iter<SrcI.(HasItem).Item>).Tag is Base\n    return 0\n", "")]
    [InlineData("G-decl", "k4mu", HasItem + Tagged + Base + "func f<T>(x: ref/T) -> i32\n    T is Iter<u8>\n    T.(Iter<SrcI.(HasItem).Item>).Tag is Base\n    return 0\n", "UnprovenConstraint_Kd: T.(Iter<SrcI.(HasItem).Item>).Tag is Base", Explicit = true)]
    [InlineData("G-decl", "k4ms", HasItem + Tagged + Base + "func f<T>(x: ref/T) -> i32\n    T is Iter<i32>\n    T.(Iter<SrcU.(HasItem).Item>).Tag is Base\n    return 0\n", "UnprovenConstraint_Kd: T.(Iter<SrcU.(HasItem).Item>).Tag is Base", Explicit = true)]
    [InlineData("G-decl", "k4mc", HasItem + Opt + Tagged + Base + "func f<T, V>(x: ref/T) -> i32\n    T is Iter<V>\n    T.(Iter<Opt<V>.(HasItem).Item>).Tag is Base\n    return 0\n", "UnprovenConstraint_Kd: T.(Iter<Opt<V>.(HasItem).Item>).Tag is Base", Explicit = true)]
    // SPEC 8.2.3 (R7-C2c2 c2-5a; c2-5c's kq1x): `T is Seq<SrcI.(HasItem).Item>` supplies Iter<i32> through the completed binding, so
    // `T is not Iter<i32>` is contradictory evidence, the function's premise error.
    [InlineData("guard", "kq1x", HasItem + TagSeq + "func f<T>(x: ref/T) -> ()\n    T is Seq<SrcI.(HasItem).Item>\n    T is not Iter<i32>\n    ()\n", "InvalidConstraint_Kd: func f<T>(x: ref/T) -> ()")]

    // SPEC 8.9, 12.3.1: a refinement substitutes its bindings, so the requirement takes the substituted Type.
    [InlineData("guard", "sh1", HasItem + Shape + "func g<T>(x: ref/T) -> i32\n    T is Q<SrcI>\n    return x.size(1)\n", "")]
    [InlineData("guard", "sh1n", HasItem + Shape + "func g<T, U>(x: ref/T) -> i32\n    U is HasItem\n    T is Q<U>\n    return x.size(1)\n", "*: return x.size(1)")]
    [InlineData("guard", "sh1u", HasItem + Shape + "func g<T>(x: ref/T) -> i32\n    T is Q<SrcU>\n    let v: i32 = 1\n    return x.size(v)\n", "*: return x.size(v)")]
    [InlineData("guard", "sh3", HasItem + Shape + "func g<T, U>(x: ref/T) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Q<U>\n    return x.size(1)\n", "")]

    // SPEC 8.11.3, DIAGNOSTICS Bound violations: a requirement call uses the bounds of the Contracts its premises prove; without one the conformance is
    // rejected at its Self clause.
    [InlineData("guard", "ef1", HasItem + Effect + "contract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct Wrapper<T, U>\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is Q<U.(HasItem).Item>\n" + Run, "")]
    [InlineData("guard", "ef1c", Effect + "contract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct Wrapper<T>\n    T is Q<i32>\n" + Run, "")]
    [InlineData("guard", "ef1n", HasItem + Effect + "contract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct Wrapper<T, U>\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is P<U.(HasItem).Item>\n" + Run, "IncompatibleContractImplementation_Kd: Self is Safe")]
    [InlineData("guard", "ef2", HasItem + Effect + "contract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct Wrapper<T>\n    T is Q<SrcI.(HasItem).Item>\n" + Run, "")]
    [InlineData("guard", "ef3", HasItem + Effect + "contract Q<A>: P<A.(HasItem).Item>\n    A is HasItem\n    effect (P<A.(HasItem).Item>).value confined\nstruct Wrapper<T>\n    T is Q<SrcI>\n" + Run, "")]
    [InlineData("guard", "ef3n", HasItem + Effect + "contract Q<A>: P<A.(HasItem).Item>\n    A is HasItem\nstruct Wrapper<T>\n    T is Q<SrcI>\n" + Run, "IncompatibleContractImplementation_Kd: Self is Safe")]
    // SPEC 8.11.1, 8.4.3 (R7-M164): the conformance path reads an ancestor's bound through a bound reference (Q<i32>'s
    // `(P<T>).value confined` under T := i32): W's `value` calls under `T is Q<i32>` and meets it; under `T is P<i32>` it does not.
    [InlineData("guard", "ef4", Effect + "contract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct W<T>\n    T is Q<i32>\n    Self is Q<i32>\n    let inner: T\n    public func value(self: ref/Self, x: i32) -> i32\n        return self.inner.value(x)\n", "")]
    [InlineData("guard", "ef4n", Effect + "contract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct W<T>\n    T is P<i32>\n    Self is Q<i32>\n    let inner: T\n    public func value(self: ref/Self, x: i32) -> i32\n        return self.inner.value(x)\n", "IncompatibleContractImplementation_Kd: Self is Q<i32>")]

    // SPEC 8.2.3, 8.6.1 (R7-C2c2 c2-5c, F's CC-35): a completed binding is a ground of identity with no premise, so a requirement reached
    // through `P<SrcI.(HasItem).Item>` and `P<i32>` is one candidate, whatever other premises the declaration has (-w: an unrelated
    // identity premise) and whether the references are written or inherited (sh1-p: P written; sh1-2: both written).
    [InlineData("c2-5c", "ef2-w", HasItem + Effect + "contract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct Wrapper<T, W>\n    T is Q<SrcI.(HasItem).Item>\n    W is i32\n" + Run, "")]
    [InlineData("c2-5c", "sh1-w", HasItem + Shape + "func g<T, W>(x: ref/T) -> i32\n    T is Q<SrcI>\n    W is i32\n    return x.size(1)\n", "")]
    [InlineData("guard", "sh1-p", HasItem + Shape + "func g<T>(x: ref/T) -> i32\n    T is P<SrcI.(HasItem).Item>\n    return x.size(1)\n", "")]
    [InlineData("c2-5c", "sh1-pw", HasItem + Shape + "func g<T, W>(x: ref/T) -> i32\n    T is P<SrcI.(HasItem).Item>\n    W is i32\n    return x.size(1)\n", "")]
    [InlineData("c2-5c", "sh1-2", HasItem + Shape + "func g<T>(x: ref/T) -> i32\n    T is P<SrcI.(HasItem).Item>\n    T is P<i32>\n    return x.size(1)\n", "")]

    // SPEC 8.2.3, 8.6.1, 8.6.4 (R7-C2c2 c2-5c, F's CC-36 C2): the same ground through a deeper inherited chain (dA-1: R<SrcI>, Q<SrcI>,
    // P<SrcI.(HasItem).Item>), a constructed subject (dA-3: Q<Box<i32>>, P<Box<i32>.(HasItem).Item>), a premise's class in either
    // premise order (cB-1, cB-1r) and a premise beside a completed binding (cB-2: three spellings of P<i32>). P<u8> beside P<i32> stays
    // two candidates the literal fits (-n).
    [InlineData("c2-5c", "dA-1", HasItem + Shape + "contract R<B>: Q<B>\n    B is HasItem\nfunc g<T>(x: ref/T) -> i32\n    T is R<SrcI>\n    T is P<i32>\n    return x.size(1)\n", "")]
    [InlineData("guard", "dA-n", HasItem + Shape + "contract R<B>: Q<B>\n    B is HasItem\nfunc g<T>(x: ref/T) -> i32\n    T is R<SrcU>\n    T is P<i32>\n    return x.size(1)\n", "AmbiguousBinding_Kd: return x.size(1)")]
    [InlineData("c2-5c", "dA-3", HasItem + Shape + Box + "contract R2<B>: Q<Box<B>>\nfunc g<T>(x: ref/T) -> i32\n    T is R2<i32>\n    T is P<i32>\n    return x.size(1)\n", "")]
    [InlineData("c2-5c", "cB-1", HasItem + Shape + "func g<T, U>(x: ref/T) -> i32\n    U is SrcI\n    T is P<U.(HasItem).Item>\n    T is P<i32>\n    return x.size(1)\n", "")]
    [InlineData("c2-5c", "cB-1r", HasItem + Shape + "func g<T, U>(x: ref/T) -> i32\n    U is SrcI\n    T is P<i32>\n    T is P<U.(HasItem).Item>\n    return x.size(1)\n", "")]
    [InlineData("guard", "cB-n", HasItem + Shape + "func g<T, U>(x: ref/T) -> i32\n    U is SrcU\n    T is P<U.(HasItem).Item>\n    T is P<i32>\n    return x.size(1)\n", "AmbiguousBinding_Kd: return x.size(1)")]
    [InlineData("c2-5c", "cB-2", HasItem + Shape + "func g<T, U>(x: ref/T) -> i32\n    U is HasItem\n    U.(HasItem).Item is i32\n    T is P<U.(HasItem).Item>\n    T is Q<SrcI>\n    return x.size(1)\n", "")]
    [InlineData("guard", "cB-2n", HasItem + Shape + "func g<T, U>(x: ref/T) -> i32\n    U is HasItem\n    U.(HasItem).Item is u8\n    T is P<U.(HasItem).Item>\n    T is Q<SrcI>\n    return x.size(1)\n", "AmbiguousBinding_Kd: return x.size(1)")]

    // SPEC 8.5.1, 8.5.5, 8.6.1: a specification's qualifier is a direct conformance, normalized; a Tag left unspecified and uninferred fails at the
    // conformance on its own.
    [InlineData("C3", "sp2", HasItem + Tagged + "struct B<S>\n    S is HasItem\n    S.(HasItem).Item is i32\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\nfunc f(a: ref/B<SrcI>) -> ()\n    let t: B<SrcI>.(Iter<i32>).Tag = true\n    return\n", "")]
    [InlineData("guard", "sp2n", HasItem + Tagged + "struct B<S>\n    S is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\n", "AssociatedTypeInferenceFailed_Kd: Self is Iter<S.(HasItem).Item> | InvalidAssociatedType_Kd: associate Iter<i32>.Tag is bool")]
    [InlineData("guard", "sp2u", HasItem + Tagged + "struct B<S>\n    S is HasItem\n    S.(HasItem).Item is i32\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<u8>.Tag is bool\n", "AssociatedTypeInferenceFailed_Kd: Self is Iter<S.(HasItem).Item> | InvalidAssociatedType_Kd: associate Iter<u8>.Tag is bool")]
    [InlineData("C3", "sp3", HasItem + TagSeq + "struct B<S>\n    S is HasItem\n    S.(HasItem).Item is i32\n    Self is Seq<S.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\nfunc f(a: ref/B<SrcI>) -> ()\n    let t: B<SrcI>.(Iter<i32>).Tag = true\n    return\n", "")]
    [InlineData("guard", "sp3u", HasItem + TagSeq + "struct B<S>\n    S is HasItem\n    S.(HasItem).Item is i32\n    Self is Seq<S.(HasItem).Item>\n    associate Iter<u8>.Tag is bool\n", "AssociatedTypeInferenceFailed_Kd: Self is Seq<S.(HasItem).Item> | InvalidAssociatedType_Kd: associate Iter<u8>.Tag is bool")]

    // SPEC 8.6.1, 8.9.2 (PLAN G798): conformances naming one bound reference at an instance are one conformance, explicit or implied by
    // refinement, through one direct conformance or two; two direct conformances that collide are an error at the later clause (8.9.1).
    [InlineData("guard", "cv1", Converge + "struct Gx<A>\n    Self is Q<A>\n    public init() => ()\nlet g = Gx<i32>.init()\nlet n = need(g@ref)\n", "")]
    [InlineData("guard", "cv2", Converge + "struct G<A>\n    Self is Q<A>\n    Self is C<i32>\n    public init() => ()\nlet g = G<i32>.init()\nlet n = need(g@ref)\n", "")]
    [InlineData("guard", "cv3", "contract C<E>\ncontract Q1<U>: C<U>\ncontract Q2: C<i32>\nfunc need<T>(x: ref/T) -> i32\n    T is C<i32>\n    return 1\nstruct H<A>\n    Self is Q1<A>\n    Self is Q2\n    public init() => ()\nlet h = H<i32>.init()\nlet n = need(h@ref)\n", "")]
    [InlineData("guard", "cv4", "contract C<E>\nfunc need<T>(x: ref/T) -> i32\n    T is C<i32>\n    return 1\nstruct M<S>\n    Self is C<S>\n    Self is C<i32>\n    public init() => ()\nlet m = M<i32>.init()\nlet n = need(m@ref)\n", "DuplicateBinding_Kd: Self is C<i32> | UnprovenConstraint_Kd: let n = need(m@ref)")]
    [InlineData("guard", "cv5", "contract C<E>\ncontract Q<U, V>: C<U>, C<V>\nfunc need<T>(x: ref/T) -> i32\n    T is C<i32>\n    return 1\nstruct G<A, B>\n    Self is Q<A, B>\n    public init() => ()\nlet g = G<i32, i32>.init()\nlet n = need(g@ref)\n", "")]

    // SPEC 8.9.2: one conformance's paths at an instance agree, so a use selects it through any of them; a disagreement is the declaration's error.
    [InlineData("C3", "cv6", Agree + "    associate C<i32>.Item is i32\n    associate C<A>.Item is i32\n" + UseItem, "")]
    [InlineData("guard", "cv6n", Agree + "    associate C<i32>.Item is i32\n    associate C<A>.Item is i64\n" + UseItem, "IncompatibleContractImplementation_Kd: Self is Q<A> | InvalidConstraint_Kd: let v: Gx<i32>.(C<i32>).Item = 1")]

    // SPEC 8.6.1, 8.9.2, 8.5.1 (PLAN G1300): a specification whose qualifier names one conformance through several members (merging paths
    // under the premises) specifies the set's one associated Type, whatever member it names and whatever the members' order, and an
    // unqualified name counts the set once (paths with equal bindings count once); a use reads it through any member. The set's
    // specifications must agree: a disagreement is the conformance's error at its declaring clause, as two specifications of one member
    // are (InvalidAssociatedType_Kd), once per clause declaring the conformance (mg3d: two).
    [InlineData("guard", "mg1", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\n" + UseTag, "")]
    [InlineData("guard", "mg2", HasItem + Tagged + Direct + Merged + "    Self is Iter<S.(HasItem).Item>\n    Self is Q2<R.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\n" + UseTag, "")]
    [InlineData("guard", "mg2r", HasItem + Tagged + Direct + Merged + "    Self is Q2<R.(HasItem).Item>\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\n" + UseTag, "")]
    [InlineData("guard", "mg1b", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool\n    associate Iter<R.(HasItem).Item>.Tag is bool\n" + UseTag, "")]
    [InlineData("guard", "mg2b", HasItem + Tagged + Direct + Merged + "    Self is Iter<S.(HasItem).Item>\n    Self is Q2<R.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool\n    associate Iter<R.(HasItem).Item>.Tag is bool\n" + UseTag, "")]
    [InlineData("guard", "mg2bm", HasItem + Tagged + Direct + Merged + "    Self is Iter<S.(HasItem).Item>\n    Self is Q2<R.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool\n    associate Iter<R.(HasItem).Item>.Tag is bool\nfunc f(a: ref/B<SrcI, SrcI>, t: B<SrcI, SrcI>.(Iter<i32>).Tag) -> ()\n    return\n", "")]
    [InlineData("guard", "mg1c", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Iter<i32>.Tag is bool and Copy\n" + UseTag, "")]
    [InlineData("guard", "mg1u", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Tag is bool\n" + UseTag, "")]
    [InlineData("guard", "mg1uu", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\nfunc f(a: ref/B<SrcI, SrcI>) -> ()\n    let t: B<SrcI, SrcI>.Tag = true\n    return\n", "")]
    [InlineData("guard", "mg1us", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Tag is bool\n    public func g(self: ref/Self, t: Self.Tag) -> bool => t\n", "")]
    [InlineData("guard", "mg1i", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\nfunc f(a: ref/B<SrcI, SrcI>) -> ()\n    let t: B<SrcI, SrcI>.(Iter<i32>).Tag = 1\n    return\n", "TypeMismatch_Kd: let t: B<SrcI, SrcI>.(Iter<i32>).Tag = 1")]
    [InlineData("guard", "mg3", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool\n    associate Iter<R.(HasItem).Item>.Tag is i64\n", "InvalidAssociatedType_Kd: Self is Q<S.(HasItem).Item, R.(HasItem).Item>")]
    [InlineData("guard", "mg3x", HasItem + Tagged + Two + Merged + "    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    associate Iter<i32>.Tag is bool\n    associate Iter<i32>.Tag is i64\n", "InvalidAssociatedType_Kd: Self is Q<S.(HasItem).Item, R.(HasItem).Item>")]
    [InlineData("guard", "mg3d", HasItem + Tagged + Direct + Merged + "    Self is Iter<S.(HasItem).Item>\n    Self is Q2<R.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool\n    associate Iter<R.(HasItem).Item>.Tag is i64\n", "InvalidAssociatedType_Kd: Self is Iter<S.(HasItem).Item> | InvalidAssociatedType_Kd: Self is Q2<R.(HasItem).Item>")]

    // SPEC 8.8.1, 8.8.2, 8.6.1 (11), 8.9.2 (owner O-651 (a), OE-38; O-639 (e) A1b): a conditional block's specification names its conformance
    // or that conformance's ancestors, compared in the head scope of the Type's Constraints alone: the block's condition never makes its
    // reference the member outside (mg4o: `Iter<S.(HasItem).Item>` names the outside conformance, not the block's, which keeps no binding);
    // its obligation is the block's (mg4m); a binding the member outside gives differently is 8.9.2's disagreement across two references
    // that may meet (mg4n). mg4n's InvalidConstraint_Kd at the outside clause is derived from that record (SPEC 23.1.2: its constraint use
    // reads the identity the disagreement Invalidated, whose cause-less Error records it), pre-existing on dev and exposed by the move:
    // asserted as a named added record (Q13) until PLAN G<mg4n> (Front, class 4) rests it on the disagreement's record (OE-196 item 3).
    [InlineData("guard", "mg4", HasItem + Tagged + Direct + MergedWhen + "        associate Iter<R.(HasItem).Item>.Tag is bool\n", "")]
    [InlineData("guard", "mg4c", HasItem + Tagged + Direct + MergedWhen + "        associate Iter<R.(HasItem).Item>.Tag is bool and Copy\n", "")]
    [InlineData("guard", "mg4o", HasItem + Tagged + Direct + MergedWhen + "        associate Iter<S.(HasItem).Item>.Tag is bool\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item | InvalidAssociatedType_Kd: associate Iter<S.(HasItem).Item>.Tag is bool")]
    [InlineData("guard", "mg4n", HasItem + Tagged + Direct + MergedWhen + "        associate Iter<R.(HasItem).Item>.Tag is i64\n", "InvalidConstraint_Kd: Self is Iter<S.(HasItem).Item> | IncompatibleContractImplementation_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item")]
    [InlineData("guard", "mg4m", HasItem + Tagged + Direct + "contract Marker\n" + MergedWhen + "        associate Iter<R.(HasItem).Item>.Tag is bool and Marker\n", "UnsatisfiedConstraint_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item")]

    // SPEC 8.8.1, 8.8.2, 8.5.1, 8.6.1 (11), 8.9.2 (owner O-651 (a), OE-38; O-639 (e) A1b; PLAN G1385's reading replaced): the Type-level
    // specification of the member outside specifies its own conformance only: the references are compared in the head scope of the Type's
    // Constraints alone, so a block's condition never makes the block's conformance the member outside, and the block conformance's Tag,
    // specified nowhere, is undetermined (mg5, mg5c, mg5mv, mg5m, as mg5f, mg5cf).
    [InlineData("guard", "mg5", HasItem + Tagged + Direct + MergedWhen, "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item")]
    [InlineData("guard", "mg5c", Tagged + Direct + "struct B<T>\n    Self is Iter<i32>\n    associate Iter<i32>.Tag is bool\n    Self is Q2<T> when T is i32\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<T> when T is i32")]
    [InlineData("guard", "mg5f", HasItem + Tagged + Direct + "struct B<S, R>\n    S is HasItem\n    R is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool\n    Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is Copy\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is Copy")]
    [InlineData("guard", "mg5cf", Tagged + Direct + "struct B<T>\n    Self is Iter<i32>\n    associate Iter<i32>.Tag is bool\n    Self is Q2<T> when T is i64\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<T> when T is i64")]
    // SPEC 6.1.4 (R7-C2c2 c2-5a): forming `Q2<..>` judges only its reference input conditions, and Q2's clause names its Self, so the
    // conformance's unsatisfied requirement is the one record (PLAN G1260's UnprovenConstraint_Kd at `Q2<..>` is gone), and a Tag that
    // meets it is accepted (mg6); the same for a direct conformance (mg6, mg6m). B's G1384 probes c2, c7, c8 and c8i. Under O-651 (a) the
    // block conformance's Tag in mg5m and mg5mv is specified nowhere (above), so their record is the block's undetermined Tag.
    [InlineData("guard", "mg5m", HasItem + Tagged + "contract Marker\ncontract Q2<U>: Iter<U>\n    Self.(Iter<U>).Tag is Marker\n" + MergedWhen, "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item")]
    [InlineData("guard", "mg5mv", HasItem + Tagged + "contract Marker\nstruct Tg\n    Self is Marker\ncontract Q2<U>: Iter<U>\n    Self.(Iter<U>).Tag is Marker\nstruct B<S, R>\n    S is HasItem\n    R is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is Tg\n    Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item")]
    [InlineData("guard", "mg6", Tagged + "contract Marker\nstruct Tg\n    Self is Marker\ncontract Q3<U>: Iter<U>\n    Self.(Iter<U>).Tag is Marker\nstruct B<T>\n    Self is Q3<T>\n    associate Iter<T>.Tag is Tg\n", "")]
    [InlineData("guard", "mg6m", Tagged + "contract Marker\ncontract Q3<U>: Iter<U>\n    Self.(Iter<U>).Tag is Marker\nstruct B<T>\n    Self is Q3<T>\n    associate Iter<T>.Tag is bool\n", "UnsatisfiedConstraint_Kd: Self is Q3<T>")]
    // A Type-level obligation is each root path's, once per clause declaring a conformance it specifies (mg5b, as mg3d; PLAN G1384's c0m).
    [InlineData("guard", "mg5b", HasItem + Tagged + Direct + "contract Marker\nstruct B<S, R>\n    S is HasItem\n    R is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is bool and Marker\n    Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item | UnsatisfiedConstraint_Kd: Self is Iter<S.(HasItem).Item>")]
    // SPEC 23.1.2 (PLAN G1405): a conformance resting on a specification whose Type is an unknown name rests on the name's record, alone
    // (mg5us) or with the block conformance it specifies (mg5u); a block conformance P does not identify keeps its own record (mg5uf).
    [InlineData("guard", "mg5us", HasItem + Tagged + "struct B<S>\n    S is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is Undefined\n", "UnresolvedBinding_Kd: associate Iter<S.(HasItem).Item>.Tag is Undefined")]
    [InlineData("guard", "mg5u", HasItem + Tagged + Direct + "struct B<S, R>\n    S is HasItem\n    R is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is Undefined\n    Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is S.(HasItem).Item | UnresolvedBinding_Kd: associate Iter<S.(HasItem).Item>.Tag is Undefined")]
    [InlineData("guard", "mg5uf", HasItem + Tagged + Direct + "struct B<S, R>\n    S is HasItem\n    R is HasItem\n    Self is Iter<S.(HasItem).Item>\n    associate Iter<S.(HasItem).Item>.Tag is Undefined\n    Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is Copy\n", "AssociatedTypeInferenceFailed_Kd: Self is Q2<R.(HasItem).Item> when R.(HasItem).Item is Copy | UnresolvedBinding_Kd: associate Iter<S.(HasItem).Item>.Tag is Undefined")]

    // SPEC 8.5.2, 8.5.1, 8.4.3, 8.2.3 (PLAN G722): inside a Contract a short name means its own or an inherited associated Type, and paths to one
    // declaration whose bindings are one under the Contract's premises count once, in either parent order; distinct bindings stay two (a01i).
    [InlineData("guard", "a01", ShortItem + "contract Q: R, P<i32>, P<Self.(R).X>\n    Self.(R).X is i32\n    func get(self: ref/Self) -> Item\n", "")]
    [InlineData("guard", "a01r", ShortItem + "contract Q: R, P<Self.(R).X>, P<i32>\n    Self.(R).X is i32\n    func get(self: ref/Self) -> Item\n", "")]
    [InlineData("guard", "a01i", ShortItem + "contract Q: R, P<i32>, P<Self.(R).X>\n    Self.(R).X is i64\n    func get(self: ref/Self) -> Item\n", "AmbiguousBinding_Kd: func get(self: ref/Self) -> Item")]

    // SPEC 8.7.4, 8.3.2, 8.2.3 (O-639 (e) S1): PrimitiveInteger refines the five binary arithmetic Contracts with Output Self, so a proven
    // `T is PrimitiveInteger` supplies `T is Addable<T>` and `T.(Addable<T>).Output is T`, a ground of identity with no built-in row:
    // X, the Output and T are one Type (ar-out-i; it was UnprovenConstraint_Kd), as through a user Contract with the same header (s1-hdr);
    // without the Output clause nothing makes the Output T (s1-hdr-n), and an Output of T says nothing of another PrimitiveInteger U
    // (ar-out-u). The supplied `Addable<T>` gives `added` on its own row, at a parameter (s1-total) and at a projection whose Contract
    // supplies the PrimitiveInteger (s1rr-proj).
    [InlineData("S1", "ar-out-i", Need + "func ai<T, X>()\n    T is PrimitiveInteger\n    X is T.(Addable<T>).Output\n    X is Marker\n    need<T>()\n", "")]
    [InlineData("guard", "ar-out", Need + "func f<T>()\n    T is PrimitiveInteger\n    T.(Addable<T>).Output is Marker\n    need<T>()\n", "")]
    [InlineData("guard", "s1-hdr", Need + PiHeader + "func f<T>()\n    T is PI\n    T.(Addable<T>).Output is Marker\n    need<T>()\n", "")]
    [InlineData("guard", "s1-hdr-n", Need + "contract PI: Copy, Owned, Addable<Self>\nfunc f<T>()\n    T is PI\n    T.(Addable<T>).Output is Marker\n    need<T>()\n", "UnprovenConstraint_Kd: need<T>()")]
    [InlineData("guard", "ar-out-u", Need + "func au<T, U, X>()\n    T is PrimitiveInteger\n    U is PrimitiveInteger\n    X is T.(Addable<T>).Output\n    X is Marker\n    need<U>()\n", "UnprovenConstraint_Kd: need<U>()")]
    [InlineData("guard", "s1-total", "func total<T>(a: ref/T, b: ref/T) -> T\n    T is PrimitiveInteger\n    return a.added(b)\n", "")]
    [InlineData("guard", "s1rr-proj", "contract K\n    associate Y is PrimitiveInteger\nfunc total<T>(a: ref/T.(K).Y, b: ref/T.(K).Y) -> T.(K).Y\n    T is K\n    return a.added(b)\n", "")]

    // SPEC 8.9.1: conformances that can collide are an error at the later clause, an unresolved projection included (step 4); the use is ambiguous.
    [InlineData("guard", "x2", "struct M<S>\n    Self is Indexable<S>\n    Self is Indexable<i32>\n    associate Indexable<S>.Element is i32\n    associate Indexable<i32>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/S) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/i32) -> ref/i64 during self => self.large@ref\nlet m = M<i32>.init(3, 4)\nlet k: i32 = 1\nlet b = m[k]\n", "DuplicateBinding_Kd: Self is Indexable<i32> | AmbiguousBinding_Kd: let b = m[k]")]
    [InlineData("guard", "x4", HasItem + "struct M<S>\n    S is HasItem\n    Self is Indexable<S.(HasItem).Item>\n    Self is Indexable<i32>\n    associate Indexable<S.(HasItem).Item>.Element is i32\n    associate Indexable<i32>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/S.(HasItem).Item) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/i32) -> ref/i64 during self => self.large@ref\nlet m = M<SrcI>.init(3, 4)\nlet k: i32 = 1\nlet b = m[k]\n", "DuplicateBinding_Kd: Self is Indexable<i32> | AmbiguousBinding_Kd: let b = m[k]")]
    [InlineData("guard", "x11", HasItem + Key + "struct M<S>\n    S is HasItem\n    Self is Indexable<Option<S.(HasItem).Item>>\n    Self is UniqIndexable<Name>\n    associate Indexable<Option<S.(HasItem).Item>>.Element is i32\n    associate Indexable<Name>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/Option<S.(HasItem).Item>) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/Name) -> ref/i64 during self => self.large@ref\n    public func indexUniq(self: uniq/Self, key: ref/Name) -> uniq/i64 during self => self.large@uniq\nvar m = M<SrcI>.init(3, 4)\nlet k: Option<i32> = .Some(1)\nm[k] = 5\n", "SharedPathAccess_Kd: m[k] = 5")]

    // SPEC 8.2.3 Premise errors and Cycles: a Type identical with a proper part of itself is InvalidConstraint_Kd (tests/diagnostics/spec-cases.json,
    // 8.2.3-identity-premises) where the premises meet, at a Contract for what its Constraints alone cause and never again at uses. `T is U` with `U is
    // T` identifies them, and a projection is no proper part.
    [InlineData("C3", "cyclic", "func cyclic<T, U>(value: T) -> i32\n    T is Option<U>\n    U is Option<T>\n    return 0\n", "InvalidConstraint_Kd: U is Option<T>")]
    [InlineData("guard", "cyc-swap", "func same<T, U>(value: T) -> U\n    T is U\n    U is T\n    return value@move\n", "")]
    [InlineData("C3", "cyc-self", "func f<T>(value: T) -> i32\n    T is Option<T>\n    return 0\n", "InvalidConstraint_Kd: T is Option<T>")]
    [InlineData("guard", "cyc-proj", "contract C\n    associate X\nfunc f<T>(value: T) -> i32\n    T is C\n    T is T.(C).X\n    return 0\n", "")]
    [InlineData("guard", "cyc-part", "contract C\n    associate X\nfunc f<T>(value: T) -> i32\n    T is C\n    T is Option<T.(C).X>\n    return 0\n", "InvalidConstraint_Kd: T is Option<T.(C).X> | InvalidConstraint_Kd: func f<T>(value: T) -> i32")] // O-344 (a): Option declares no C
    [InlineData("C3", "cyc-both", "contract C\n    associate X\nfunc f<T>(value: T) -> i32\n    T is C\n    T is Option<T.(C).X>\n    T.(C).X is T\n    return 0\n", "InvalidConstraint_Kd: T.(C).X is T")]
    [InlineData("C3", "cyc-contract", "contract C\n    associate X\n    associate Y\n    Self.X is Option<Self.Y>\n    Self.Y is Option<Self.X>\nfunc f<T>(value: T) -> i32\n    T is C\n    return 0\n", "InvalidConstraint_Kd: Self.Y is Option<Self.X>")]
    // R7-C3 C3d (PLAN G830, G797): one record per error group at the last own premise clause with a Type in it: a cycle through a nested
    // Type's enclosing argument, at a Type declaration, through a supplied Constraint joined by the declaration's own premise, and the Proof
    // row's cycle through an owner-admitting pair; each with its valid twin.
    [InlineData("C3", "cyc-nest", Nest + "func f<T>(value: T) -> i32\n    T is Outer<T>.Inner\n    return 0\n", "InvalidConstraint_Kd: T is Outer<T>.Inner")]
    [InlineData("C3", "cyc-nest-t", Nest + "func f<T>(value: T) -> i32\n    T is Outer<i32>.Inner\n    return 0\n", "")]
    [InlineData("C3", "cyc-nest2", Nest + "func f<T, U>(value: T) -> i32\n    T is Outer<U>.Inner\n    U is Option<T>\n    return 0\n", "InvalidConstraint_Kd: U is Option<T>")]
    [InlineData("C3", "cyc-type", "struct S<T, U>\n    T is Option<U>\n    U is Option<T>\n", "InvalidConstraint_Kd: U is Option<T>")]
    [InlineData("C3", "cyc-type-t", "struct S<T, U>\n    T is Option<U>\n    U is Option<i32>\n", "")]
    [InlineData("C3", "cyc-use", "func cyclic<T, U>(value: T) -> i32\n    T is Option<U>\n    U is Option<T>\n    let y: Option<U> = value@move\n    return 0\n", "InvalidConstraint_Kd: U is Option<T>")]
    [InlineData("C3", "cyc-contract-t", "contract C\n    associate X\n    associate Y\n    Self.X is Option<Self.Y>\n    Self.Y is Option<i32>\nfunc f<T>(value: T) -> i32\n    T is C\n    return 0\n", "")]
    [InlineData("C3", "cyc-supply", "contract C\n    associate X\n    associate Y\n    Self.X is Option<Self.Y>\nfunc f<T>(value: T) -> i32\n    T is C\n    T.(C).Y is T.(C).X\n    return 0\n", "InvalidConstraint_Kd: T.(C).Y is T.(C).X")]
    [InlineData("C3", "cyc-supply-t", "contract C\n    associate X\n    associate Y\n    Self.X is Option<Self.Y>\nfunc f<T>(value: T) -> i32\n    T is C\n    T.(C).Y is i32\n    return 0\n", "")]
    [InlineData("C3", "cyc-pair", "func f<s/A>(x: ref/A) -> ()\n    s is owner or ref\n    A is s/A\n    ()\n", "UnprovenConstraint_Kd: A is s/A")]
    [InlineData("C3", "cyc-pair-t", "func f<s/A>(x: ref/A) -> ()\n    s is owner\n    A is s/A\n    ()\n", "")]

    // SPEC 8.9.2 as revised (14b), 8.9.1 step 1 (O-639 (e) A1a): two paths of one Type to one Contract declaration agree on their
    // associated Types in their joint head scope, which holds the heads' identity and Semantics atoms and connectives over identity atoms
    // only. A condition's or the Type's judgment (`A is K2`, `T is Marker`, a supplied `A.(K).Y is i32`, `Copy`) neither makes their
    // bindings one (path2-a, path2-d, a1a-vs, adv-supply, mix-c) nor keeps them apart (path2-b, adv-ctor; adv-ref across two references);
    // an identity premise, a selected binding or one written binding makes them one (a1a-vs-r, a1a-idc, a1a-gnd, adv-ref-v); a
    // contradictory joint head keeps them apart (excl-*, not-*, or-*; -r: the blocks in the other order), never by case analysis (oror-d).
    // A binding read through another Type's reference with Type arguments grounds nothing (mut-ok, invalid). rank2 and own-z wait for A2's
    // grounds of conditional paths, mut-ref and own-ref for A3's references with Type arguments.
    [InlineData("A1a", "path2-a", PathK + "struct S<A>\n    A is K\n    Self is D1 when A is K1\n        associate C.X is A.(K).Y\n    Self is D2 when A is K2\n        associate C.X is i32\n", "IncompatibleContractImplementation_Kd: Self is D1 when A is K1 | IncompatibleContractImplementation_Kd: Self is D2 when A is K2")]
    [InlineData("A1a", "path2-b", PathK + "struct S<T>\n    Self is D1 when T is Marker\n        associate C.X is string\n    Self is D2 when T is i32\n        associate C.X is u8\n", "IncompatibleContractImplementation_Kd: Self is D1 when T is Marker | IncompatibleContractImplementation_Kd: Self is D2 when T is i32")]
    [InlineData("A1a", "path2-d", PathK + "struct S3<A>\n    A is K2\n    Self is D1 when A is Marker\n        associate C.X is A.(K).Y\n    Self is D2 when A is Describe\n        associate C.X is i32\n", "IncompatibleContractImplementation_Kd: Self is D1 when A is Marker | IncompatibleContractImplementation_Kd: Self is D2 when A is Describe")]
    [InlineData("A1a", "a1a-vs", More + "struct V<S>\n    Self is HasItem when S is HasItem\n        associate HasItem.Item is S.(HasItem).Item\n    Self is HasMore when S is HasMore\n        associate HasMore.Elem is S.(HasMore).Elem\n", "IncompatibleContractImplementation_Kd: Self is HasItem when S is HasItem | IncompatibleContractImplementation_Kd: Self is HasMore when S is HasMore")]
    [InlineData("A1a", "a1a-vs-r", More + "struct V<S>\n    Self is HasItem when S is HasItem\n        associate HasItem.Item is S.(HasItem).Item\n    Self is HasMore when S is HasMore\n        associate HasItem.Item is S.(HasItem).Item\n        associate HasMore.Elem is S.(HasMore).Elem\n", "")]
    [InlineData("A1a", "a1a-idc", PathK + "struct S8<A>\n    A is K\n    Self is D1 when A is Marker\n        associate C.X is A.(K).Y\n    Self is D2 when A.(K).Y is i32\n        associate C.X is i32\n", "")]
    [InlineData("A1a", "a1a-gnd", "contract HasItem\n    associate Item\n" + PathK + "struct Bx<A>\n    Self is HasItem\n    associate HasItem.Item is A\nstruct S9<A>\n    Self is D1 when A is Marker\n        associate C.X is Bx<A>.(HasItem).Item\n    Self is D2 when A is Describe\n        associate C.X is A\n", "")]
    [InlineData("A1a", "adv-supply", PathK + "struct S5<A, B>\n    A is K2\n    A.(K).Y is B\n    Self is D1 when A is Marker\n        associate C.X is B\n    Self is D2 when A is Describe\n        associate C.X is i32\n", "IncompatibleContractImplementation_Kd: Self is D1 when A is Marker | IncompatibleContractImplementation_Kd: Self is D2 when A is Describe")]
    [InlineData("A1a", "adv-ctor", PathK + "struct S6<T>\n    Self is D1 when T is Marker\n        associate C.X is string\n    Self is D2 when T is Option<i32>\n        associate C.X is u8\n", "IncompatibleContractImplementation_Kd: Self is D1 when T is Marker | IncompatibleContractImplementation_Kd: Self is D2 when T is Option<i32>")]
    [InlineData("A1a", "adv-ref", PathK + PathIt + "struct S7<A>\n    Self is J1<A> when A is Marker\n        associate It<A>.X is string\n    Self is J2<i32> when A is Describe\n        associate It<i32>.X is u8\n", "IncompatibleContractImplementation_Kd: Self is J2<i32> when A is Describe")]
    [InlineData("A1a", "adv-ref-v", PathK + PathIt + "struct S7<A>\n    Self is J1<A> when A is Marker\n        associate It<A>.X is string\n    Self is J2<i32> when A is Describe\n        associate It<i32>.X is string\n", "")]
    [InlineData("A1a", "excl-w", PathC + "struct S11<T>\n    Self is D1 when T is i32\n        associate C.X is string\n    Self is D2 when T is u8\n        associate C.X is u8\n", "")]
    [InlineData("A1a", "excl-x", PathK + PathIt + "struct S12<A>\n    Self is J1<A> when A is u8\n        associate It<A>.X is string\n    Self is J2<i32> when A is Describe\n        associate It<i32>.X is u8\n", "")]
    [InlineData("A1a", "excl-x-r", PathK + PathIt + "struct S12<A>\n    Self is J2<i32> when A is Describe\n        associate It<i32>.X is u8\n    Self is J1<A> when A is u8\n        associate It<A>.X is string\n", "")]
    [InlineData("A1a", "not-d", PathC + "struct S<A, B>\n    A is not i32\n    Self is D1 when A is B\n        associate C.X is string\n    Self is D2 when B is i32\n        associate C.X is u8\n", "")]
    [InlineData("A1a", "not-d-r", PathC + "struct S<A, B>\n    A is not i32\n    Self is D2 when B is i32\n        associate C.X is u8\n    Self is D1 when A is B\n        associate C.X is string\n", "")]
    [InlineData("A1a", "or-d", PathC + "struct S<A, B>\n    A is i32 or u8\n    Self is D1 when A is B\n        associate C.X is string\n    Self is D2 when B is string\n        associate C.X is u8\n", "")]
    [InlineData("A1a", "or-d-r", PathC + "struct S<A, B>\n    A is i32 or u8\n    Self is D2 when B is string\n        associate C.X is u8\n    Self is D1 when A is B\n        associate C.X is string\n", "")]
    [InlineData("A1a", "oror-d", PathC + "struct S<A, B, E>\n    A is i32 or u8\n    B is string or bool\n    Self is D1 when A is E\n        associate C.X is string\n    Self is D2 when B is E\n        associate C.X is u8\n", "IncompatibleContractImplementation_Kd: Self is D1 when A is E | IncompatibleContractImplementation_Kd: Self is D2 when B is E")]
    [InlineData("A1a", "oror-d-r", PathC + "struct S<A, B, E>\n    A is i32 or u8\n    B is string or bool\n    Self is D2 when B is E\n        associate C.X is u8\n    Self is D1 when A is E\n        associate C.X is string\n", "IncompatibleContractImplementation_Kd: Self is D1 when A is E | IncompatibleContractImplementation_Kd: Self is D2 when B is E")]
    [InlineData("A1a", "not-x", PathIt + "struct S<A>\n    A is not i32\n    Self is J1<A> when A is Copy\n        associate It<A>.X is string\n    Self is J2<i32> when A is Copy\n        associate It<i32>.X is u8\n", "")]
    [InlineData("A1a", "not-x-r", PathIt + "struct S<A>\n    A is not i32\n    Self is J2<i32> when A is Copy\n        associate It<i32>.X is u8\n    Self is J1<A> when A is Copy\n        associate It<A>.X is string\n", "")]
    [InlineData("A1a", "or-x", PathIt + "struct S<A>\n    A is u8 or bool\n    Self is J1<A> when A is Copy\n        associate It<A>.X is string\n    Self is J2<i32> when A is Copy\n        associate It<i32>.X is u8\n", "")]
    [InlineData("A1a", "or-x-r", PathIt + "struct S<A>\n    A is u8 or bool\n    Self is J2<i32> when A is Copy\n        associate It<i32>.X is u8\n    Self is J1<A> when A is Copy\n        associate It<A>.X is string\n", "")]
    // r1.5: the joint head scope's Types (both paths' bindings, its connective atoms' Types) are seeds of its tables, so a selected binding
    // grounds them: not-gnd's negated atom over Bx's projection is Same (the heads never meet), and co-late-v's E.(Kind2).Tag2 is bool by
    // E's unconditional path. A ground chain past the closure limit is the limit's refusal, never a disagreement, reported once at the
    // declaration that reaches it (lim-gnd: S, first refused in its pair's held agreement request, A1c; 8.3.3).
    [InlineData("A1a", "not-gnd", "contract HasItem\n    associate Item\n" + PathC + "struct Bx<A>\n    Self is HasItem\n    associate HasItem.Item is A\nstruct S<A, B>\n    Bx<A>.(HasItem).Item is not i32\n    Self is D1 when A is B\n        associate C.X is string\n    Self is D2 when B is i32\n        associate C.X is u8\n", "")]
    [InlineData("A1a", "not-gnd-r", "contract HasItem\n    associate Item\n" + PathC + "struct Bx<A>\n    Self is HasItem\n    associate HasItem.Item is A\nstruct S<A, B>\n    Bx<A>.(HasItem).Item is not i32\n    Self is D2 when B is i32\n        associate C.X is u8\n    Self is D1 when A is B\n        associate C.X is string\n", "")]
    [InlineData("A1a", "co-late-v", "contract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\ncontract Kind2\n    associate Tag2\n    func tag2(self: ref/Self) -> Option<Self.Tag2>\ncontract It<T>\n    associate X\ncontract J1<T>: It<T>\n    Self.(It<T>).X is Option<bool>\ncontract J2<T, U>: It<T>\n    Self.(It<T>).X is Option<U>\nstruct H\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<i32> => $abort(\"unused\")\nstruct F\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<H.(Kind).Tag> => $abort(\"unused\")\nstruct S\n    Self is J1<i32>\n    Self is J2<F.(Kind).Tag, E.(Kind2).Tag2>\nstruct E\n    Self is Kind2\n    public func tag2(self: ref/Self) -> Option<bool> => $abort(\"unused\")\n", "")]
    [InlineData("A1a", "lim-gnd", LimGround + "struct S<A>\n    Self is D1 when A is Marker\n        associate K.Y is " + PastLimit + "\n    Self is D2 when A is Describe\n        associate K.Y is i32\n", "AnalysisLimit_Kd: struct S<A>")]
    [InlineData("A1a", "lim-gnd-in", LimGround + "struct S<A>\n    Self is D1 when A is Marker\n        associate K.Y is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X\n    Self is D2 when A is Describe\n        associate K.Y is i32\n", "")]
    // SPEC 8.3.3 Limits, 8.2.3 Projections, 23.1.2 (O-639 (e) OE-200, OE-208 C2): a limit refusal recorded at its declaration keeps the
    // declaration's context, so the typed readers of a projection whose paths agree only past the limit (lim-gate: S's member under both
    // conditions; lim-gate-u: S's member and a free function over unconditional paths) read no failed context: the limit's records alone
    // (lim-gate-u: D1's own specification reaches it too). d59d54132 gave TypeMismatch_Kd (lim-gate) and InvalidConstraint_Kd (lim-gate-u).
    [InlineData("A1a", "lim-gate", LimChain + "contract K\n    associate Z\ncontract D1: K\ncontract D2: K\n" + LimMarkers + "struct S<A>\n    Self is D1 when A is Marker\n        associate K.Z is " + PastLimit + "\n    Self is D2 when A is Describe\n        associate K.Z is i32\n    public func get(self: ref/Self, x: Self.(K).Z) -> i32\n        A is Marker\n        A is Describe\n        return x\n", "AnalysisLimit_Kd: struct S<A>")]
    [InlineData("A1a", "lim-gate-u", LimChain + "contract K\n    associate Y\ncontract D1: K\n    Self.(K).Y is " + PastLimit + "\ncontract D2: K\n    Self.(K).Y is i32\nstruct S\n    Self is D1\n    Self is D2\n    public func get(self: ref/Self, x: Self.(K).Y) -> i32\n        return x\nfunc use(s: ref/S, y: S.(K).Y) -> i32\n    return y\n", "AnalysisLimit_Kd: contract D1: K | AnalysisLimit_Kd: struct S")]
    // SPEC 23.1.2, 8.3.3 Limits (the A1a review's C1; O-639 (e) OE-189): every associated Type of a pair is compared, past one that differs,
    // so a key's limit refusal is recorded whatever the keys' order (-r: Z declared first) and the pair's records are one set: a key past
    // the closure limit is the limit's record at S, a key that differs the pair's IncompatibleContractImplementation_Kd beside it (lim-ord:
    // the key past the limit is Y), within one reference (lim-two) and across two (lim-two-x, whose keys no held agreement entry reads
    // until A3). SPEC 8.3.4, 8.9.2 as revised (14b) (C2): the conditions' Semantics atoms are collision conditions, so disjoint admitted
    // sets keep two paths apart (sem-w) and one set does not.
    [InlineData("A1a", "lim-two", LimChain + "contract K\n    associate Y\n    associate Z\ncontract D1: K\ncontract D2: K\n" + LimMarkers + "struct S<A>\n    Self is D1 when A is Marker\n        associate K.Y is string\n        associate K.Z is " + PastLimit + "\n    Self is D2 when A is Describe\n        associate K.Y is u8\n        associate K.Z is i32\n", "AnalysisLimit_Kd: struct S<A> | IncompatibleContractImplementation_Kd: Self is D1 when A is Marker | IncompatibleContractImplementation_Kd: Self is D2 when A is Describe")]
    [InlineData("A1a", "lim-two-r", LimChain + "contract K\n    associate Z\n    associate Y\ncontract D1: K\ncontract D2: K\n" + LimMarkers + "struct S<A>\n    Self is D1 when A is Marker\n        associate K.Z is " + PastLimit + "\n        associate K.Y is string\n    Self is D2 when A is Describe\n        associate K.Z is i32\n        associate K.Y is u8\n", "AnalysisLimit_Kd: struct S<A> | IncompatibleContractImplementation_Kd: Self is D1 when A is Marker | IncompatibleContractImplementation_Kd: Self is D2 when A is Describe")]
    [InlineData("A1a", "lim-ord", LimChain + "contract K\n    associate Y\n    associate Z\ncontract D1: K\ncontract D2: K\n" + LimMarkers + "struct S<A>\n    Self is D1 when A is Marker\n        associate K.Y is " + PastLimit + "\n        associate K.Z is string\n    Self is D2 when A is Describe\n        associate K.Y is i32\n        associate K.Z is u8\n", "AnalysisLimit_Kd: struct S<A> | IncompatibleContractImplementation_Kd: Self is D1 when A is Marker | IncompatibleContractImplementation_Kd: Self is D2 when A is Describe")]
    [InlineData("A1a", "lim-two-x", LimChain + "contract It<T>\n    associate Y\n    associate Z\ncontract J1<T>: It<T>\ncontract J2<T>: It<T>\n" + LimMarkers + "struct S<A>\n    Self is J1<A> when A is Marker\n        associate It<A>.Y is string\n        associate It<A>.Z is " + PastLimit + "\n    Self is J2<i32> when A is Describe\n        associate It<i32>.Y is u8\n        associate It<i32>.Z is i32\n", "AnalysisLimit_Kd: struct S<A> | IncompatibleContractImplementation_Kd: Self is J2<i32> when A is Describe")]
    [InlineData("A1a", "lim-two-x-r", LimChain + "contract It<T>\n    associate Z\n    associate Y\ncontract J1<T>: It<T>\ncontract J2<T>: It<T>\n" + LimMarkers + "struct S<A>\n    Self is J1<A> when A is Marker\n        associate It<A>.Z is " + PastLimit + "\n        associate It<A>.Y is string\n    Self is J2<i32> when A is Describe\n        associate It<i32>.Z is i32\n        associate It<i32>.Y is u8\n", "AnalysisLimit_Kd: struct S<A> | IncompatibleContractImplementation_Kd: Self is J2<i32> when A is Describe")]
    [InlineData("A1a", "sem-w", PathC + "struct H<s/T>\n    s is ref or uniq\n    Self is D1 when s is ref\n        associate C.X is i32\n    Self is D2 when s is uniq\n        associate C.X is string\n", "")]
    [InlineData("A1a", "sem-w-m", PathC + "struct H<s/T>\n    s is ref or uniq\n    Self is D1 when s is ref\n        associate C.X is i32\n    Self is D2 when s is ref\n        associate C.X is string\n", "IncompatibleContractImplementation_Kd: Self is D1 when s is ref | IncompatibleContractImplementation_Kd: Self is D2 when s is ref")]
    [InlineData("A1a", "mix-c", PathC + "struct S<A, B>\n    A is not i32 and Copy\n    Self is D1 when B is i32 and Copy\n        associate C.X is string\n    Self is D2 when A is B\n        associate C.X is u8\n", "IncompatibleContractImplementation_Kd: Self is D1 when B is i32 and Copy | IncompatibleContractImplementation_Kd: Self is D2 when A is B")]
    [InlineData("A1a", "mut-ok", "contract It<T>\n    associate X\ncontract J1<T>: It<T>\n    Self.(It<T>).X is Option<bool>\ncontract J3<T, U>: It<T>\n    Self.(It<T>).X is U\nstruct S\n    Self is J1<i32>\n    Self is J3<i32, Tb.(It<i32>).X>\nstruct Tb\n    Self is J1<i32>\n    Self is J3<i32, S.(It<i32>).X>\n", "IncompatibleContractImplementation_Kd: Self is J1<i32> | IncompatibleContractImplementation_Kd: Self is J3<i32, Tb.(It<i32>).X> | InvalidConstraint_Kd: Self is J3<i32, Tb.(It<i32>).X> | IncompatibleContractImplementation_Kd: Self is J3<i32, S.(It<i32>).X> | InvalidConstraint_Kd: Self is J3<i32, S.(It<i32>).X>")]
    // SPEC 8.6.2, 8.3.3 Finality, 8.5.5 (O-639 (e) A1e; DECISIONS R7-M<c>): an inherited path's eligibility is a held fact of its
    // heir's name closure, so a read of it inside an inference request is the held state of its entry, never a certain verification of the
    // open component. elig-req-dec's runs of E read B's and D's bindings through D's entry (a fault before A1e); B's and D's Inner, which
    // only 8.5.1 decomposition fixes, stay undetermined (PLAN G1248). elig-excl-o's inherited path is excluded once Refuted. Inside a
    // request a binding missing from a path's storage is undecided, never a failed part: the a1e-inh rows' inherited paths read a source
    // whose binding is inferred or written over an inferred one (a1e-inh-conf's and a1e-inh-inf-x's records stand). The rest record
    // outcomes: valid twins whose components gain an eligibility entry (elig-form through `Pick<D>`, a1e-parent-arg through a Contract
    // parent's Type argument; no bindings' request reads an eligibility on this head, so neither acceptance rests on its entry, and d2's
    // guard is TypeDagScalingTest's held-state row), elig-init (an un-annotated stored Property's Initializer, which no request reads:
    // PLAN G1849) and invalid ones whose records stand.
    [InlineData("A1e", "elig-excl-o", "contract C\n    associate X\n    func same(self: ref/Self, other: ref/Self) -> bool\nopen struct B\n    Self is C\n    associate C.X is string\n    public func same(self: ref/Self, other: ref/B) -> bool => true\n    public func same(self: ref/Self, other: ref/D) -> bool => false\nstruct D : B\n    Self is C\n    associate C.X is i32\nfunc u<X>(x: X) -> i32\n    X is D.(C).X\n    return x@move\n", "")]
    [InlineData("A1e", "elig-agree", "contract C\n    associate X\nopen struct B\n    Self is C\n    associate C.X is string\nstruct D : B\n    Self is C\n    associate C.X is string\nfunc u<X>(x: X) -> string\n    X is D.(C).X\n    return x@move\n", "")]
    [InlineData("A1e", "elig-two", "contract C\n    associate X\nopen struct B\n    Self is C\n    associate C.X is string\nstruct D : B\n    Self is C\n    associate C.X is i32\n", "IncompatibleContractImplementation_Kd: Self is C")]
    [InlineData("A1e", "elig-held", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nopen struct B\n    Self is C\n    associate C.X is Option<bool>\n    public func get(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"unused\")\nstruct D : B\n    Self is C\n    associate C.X is Option<bool>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> D.(C).X => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "elig-two-key", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\n    func tag2(self: ref/Self) -> Option<Self.Tag>\ncontract K2\n    associate U\n    func u(self: ref/Self) -> Option<Self.U>\nopen struct B\n    Self is C\n    associate C.X is Option<bool>\n    public func get(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"unused\")\nopen struct D : B\n    Self is C\n    associate C.X is Option<bool>\nstruct D2 : D\n    Self is C\n    associate C.X is Option<bool>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> D.(C).X => $abort(\"unused\")\n    public func tag2(self: ref/Self) -> Option<F.(K2).U> => $abort(\"unused\")\nstruct F\n    Self is K2\n    public func u(self: ref/Self) -> D2.(C).X => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "elig-req", "contract K2\n    associate Y\n    func k(self: ref/Self) -> Option<Self.Y>\ncontract C\n    associate X is K2\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Self.Tag\nstruct Q\n    Self is K2\n    associate K2.Y is Q\n    public func k(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"unused\")\nopen struct B\n    Self is C\n    associate C.X is Q\nstruct D : B\n    Self is C\n    associate C.X is Q\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> D.(C).X => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "a2r-heir-req", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\n    func tag2(self: ref/Self) -> Option<Self.Tag>\n    func tag3(self: ref/Self) -> Option<Self.Tag>\ncontract K2\n    associate U\n    func u(self: ref/Self) -> Option<Self.U>\nopen struct B\n    Self is C\n    associate C.X is Option<bool>\n    public func get(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"unused\")\nopen struct D : B\nstruct D2 : D\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> D.(C).X => $abort(\"unused\")\n    public func tag2(self: ref/Self) -> Option<F.(K2).U> => $abort(\"unused\")\n    public func tag3(self: ref/Self) -> Option<bool> => $abort(\"unused\")\nstruct F\n    Self is K2\n    public func u(self: ref/Self) -> D2.(C).X => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "elig-form", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\n    func tag3(self: ref/Self) -> Option<Self.Tag>\ncontract Pk\n    associate V\nopen struct B\n    Self is C\n    associate C.X is Option<bool>\n    public func get(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"unused\")\nstruct D : B\nstruct Pick<T>\n    T is C\n    Self is Pk\n    associate Pk.V is bool\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<Pick<D>.(Pk).V> => $abort(\"unused\")\n    public func tag3(self: ref/Self) -> Option<bool> => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "elig-init", "contract C\n    associate X\n    property p: Self.X has get\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\n    func tag3(self: ref/Self) -> Option<Self.Tag>\ngroup Mk\n    public func mk() -> E.(Kind).Tag => $abort(\"unused\")\nopen struct B\n    Self is C\n    associate C.X is bool\n    public var p = Mk.mk()\nstruct D : B\n    Self is C\n    associate C.X is bool\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<D.(C).X> => $abort(\"unused\")\n    public func tag3(self: ref/Self) -> Option<bool> => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "elig-req-dec", "contract K2\n    associate Y\n    func k(self: ref/Self) -> Option<Self.Y>\ncontract C\n    associate Inner is K2\n    associate Outer is Option<Inner>\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Self.Tag\nstruct Q\n    Self is K2\n    associate K2.Y is Q\n    public func k(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"unused\")\nopen struct B\n    Self is C\n    associate C.Outer is Option<Q>\nstruct D : B\n    Self is C\n    associate C.Outer is Option<Q>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> D.(C).Inner => $abort(\"unused\")\n", "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is Kind | IncompatibleContractImplementation_Kd: Self is K2 | InvalidConstraint_Kd: public func k(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"unused\") | InvalidConstraint_Kd: public func tag(self: ref/Self) -> D.(C).Inner => $abort(\"unused\")")]
    [InlineData("A1e", "elig-excl", "contract C\n    associate X\n    func same(self: ref/Self, other: ref/Self) -> bool\nopen struct B\n    Self is C\n    associate C.X is string\n    public func same(self: ref/Self, other: ref/Self) -> bool => true\nstruct D : B\n    Self is C\n    associate C.X is i32\n    public func same(self: ref/Self, other: ref/Self) -> bool => false\nfunc u<X>(x: X) -> i32\n    X is D.(C).X\n    return x@move\n", "DuplicateBinding_Kd: public func same(self: ref/Self, other: ref/Self) -> bool => false | DuplicateBinding_Kd: struct D : B | InvalidConstraint_Kd: Self is C | InvalidConstraint_Kd: X is D.(C).X | InvalidConstraint_Kd: func u<X>(x: X) -> i32 | TypeMismatch_Kd: return x@move")]
    [InlineData("A1e", "a1e-inh-inf", "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\nopen struct Base<T>\n    Self is C\n    public func read(self: ref/Self) -> T => $abort(\"unused\")\nstruct S: Base<i32>\n", "")]
    [InlineData("A1e", "a1e-inh-inf2", "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\nopen struct Base<T>\n    Self is C\n    public func read(self: ref/Self) -> T => $abort(\"unused\")\nopen struct S: Base<i32>\nstruct S2: S\ncontract K\n    associate Out\n    func get(self: ref/Self) -> Self.Out\nstruct E\n    Self is K\n    public func get(self: ref/Self) -> S2.(C).Item => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "a1e-inh-spec", "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\nstruct Base<T>\n    Self is C\n    public func read(self: ref/Self) -> T => $abort(\"unused\")\nopen struct P\n    Self is C\n    associate C.Item is Base<i32>.(C).Item\n    public func read(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct S: P\n", "")]
    [InlineData("A1e", "a1e-inh-rival", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nopen struct B<T>\n    Self is C\n    public func get(self: ref/Self) -> T => $abort(\"unused\")\nstruct D : B<bool>\n    Self is C\n    associate C.X is bool\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<D.(C).X> => $abort(\"unused\")\n    public func peek(self: ref/Self) -> B<bool>.(C).X => $abort(\"unused\")\n", "")]
    [InlineData("A1e", "a1e-inh-conf", "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func peek(self: ref/Self) -> Self.Item\nopen struct Base<T>\n    Self is C\n    public func read(self: ref/Self) -> T => $abort(\"unused\")\n    public func peek(self: ref/Self) -> Option<T> => $abort(\"unused\")\nstruct S: Base<i32>\n", "AssociatedTypeInferenceFailed_Kd: Self is C | InvalidConstraint_Kd: struct S: Base<i32>")]
    [InlineData("A1e", "a1e-inh-inf-x", "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func same(self: ref/Self, other: Self) -> bool\nopen struct Base<T>\n    Self is C\n    public func read(self: ref/Self) -> T => $abort(\"unused\")\n    public func same(self: ref/Self, other: Base<T>) -> bool => $abort(\"unused\")\nstruct S: Base<i32>\nstruct Pick<T>\n    T is C\nstruct U\n    public var p: Pick<S>\n", "UnsatisfiedConstraint_Kd: public var p: Pick<S>")]
    [InlineData("A1e", "a1e-parent-arg", "contract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\ncontract G<T>\n    T is Kind\n    func get(self: ref/Self) -> Option<T.(Kind).Tag>\ncontract C: G<E>\n    associate X\nopen struct B\n    Self is C\n    associate C.X is Option<bool>\n    public func get(self: ref/Self) -> Option<bool> => $abort(\"unused\")\nstruct D : B\n    Self is C\n    associate C.X is Option<bool>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> D.(C).X => $abort(\"unused\")\n", "")]
    // SPEC 8.4.3, 8.5.1 Qualification, 8.6.1, 8.9.2 (O-639 (e) A1b; DECISIONS R4-M253): a qualifier names a direct conformance or an
    // ancestor, each reference read at the Type (ReferenceOf: `contract MyNum: Addable<Self>` gives V8 `Addable<V8>`): an ancestor of an
    // ancestor (a1b-q-anc2, a1b-q-tw-two), a generic one (a1b-q-gen), two paths to one (a1b-q-diamond), an explicit conformance one with an
    // implied one (a1b-q-join; unqualified, a1b-q-unq-join), an ancestor a held clause names once Vv's Item is inferred (a1b-q-held-self)
    // and two conformances of one declaration, apart (a1b-q-anc-two) or meeting where their instances unify (a1b-q-ovl-i: X is A = i32 and
    // u8 at A = i32); a reference no path reaches is none (a1b-q-tw-nopath). `associate C.X` names the X that `C` declares, not one it
    // inherits (a1b-q-c5-sub, a1b-q-tw-two-mid); X is then inferred from the member.
    [InlineData("A1b", "a1b-q-anc2", "contract Base<T>\n    associate Out\ncontract Mid<T>: Base<T>\ncontract Top: Mid<Self>\nstruct V3\n    Self is Top\n    associate Base<V3>.Out is i32\n", "")]
    [InlineData("A1b", "a1b-q-tw-two", "contract MyNum: Addable<Self>\ncontract MyReal: MyNum\nstruct V3\n    Self is MyReal\n    associate Addable<V3>.Output is V3\n    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/V3) -> V3\n        return V3.init(self.x + right.x)\n", "")]
    [InlineData("A1b", "a1b-q-gen", "contract NumG<T>: Addable<Self>\nstruct V5<T>\n    Self is NumG<T>\n    associate Addable<V5<T>>.Output is V5<T>\n    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/V5<T>) -> V5<T>\n        return V5<T>.init(self.x + right.x)\n", "")]
    [InlineData("A1b", "a1b-q-diamond", "contract A1: Addable<Self>\ncontract A2: Addable<Self>\nstruct V9\n    Self is A1\n    Self is A2\n    associate Addable<V9>.Output is V9\n    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/V9) -> V9\n        return V9.init(self.x + right.x)\n", "")]
    [InlineData("A1b", "a1b-q-join", "contract Hx<T>\n    associate X\ncontract Kx: Hx<Self>\nstruct V10\n    Self is Kx\n    Self is Hx<V10>\n    associate Hx<V10>.X is i32\n", "")]
    [InlineData("A1b", "a1b-q-unq-join", "contract Hx<T>\n    associate X\ncontract Kx: Hx<Self>\nstruct V10\n    Self is Kx\n    Self is Hx<V10>\n    associate X is i32\n", "")]
    [InlineData("A1b", "a1b-q-held-self", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Hs<S, T>\n    associate X\ncontract Ks<T>: Hs<Self, T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R7\n    Self is Ks<Vv.(HasItem).Item>\n    associate Hs<R7, i32>.X is bool\n", "")]
    [InlineData("A1b", "a1b-q-anc-two", "contract MyNum: Addable<Self>\nstruct V8\n    Self is MyNum\n    Self is Addable<i32>\n    associate Addable<V8>.Output is V8\n    associate Addable<i32>.Output is i32\n    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/V8) -> V8\n        return V8.init(self.x + right.x)\n    public func added(self: ref/Self, right: ref/i32) -> i32 => 0\n", "")]
    [InlineData("A1b", "a1b-q-ovl-i", "contract G<T>\n    associate X\ncontract K: G<Self>\nstruct S<A>\n    Self is K\n    Self is G<S<i32>>\n    associate G<S<A>>.X is A\n    associate G<S<i32>>.X is u8\n", "IncompatibleContractImplementation_Kd: Self is G<S<i32>>")]
    [InlineData("A1b", "a1b-q-tw-nopath", "contract MyNum: Addable<Self>\nstruct V2\n    Self is MyNum\n    associate Addable<i32>.Output is V2\n    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/V2) -> V2\n        return V2.init(self.x + right.x)\n", "InvalidAssociatedType_Kd: associate Addable<i32>.Output is V2")]
    [InlineData("A1b", "a1b-q-c5-sub", "contract Qv<A>\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract P1v<A>: Qv<A>\nstruct S<A>\n    Self is P1v<A>\n    associate P1v<A>.X is bool\n    public func get(self: ref/Self) -> bool => true\n", "InvalidAssociatedType_Kd: associate P1v<A>.X is bool")]
    [InlineData("A1b", "a1b-q-tw-two-mid", "contract MyNum: Addable<Self>\ncontract MyReal: MyNum\nstruct V3\n    Self is MyReal\n    associate MyNum.Output is V3\n    public let x: i32\n    public init(x: i32)\n        self.x = x\n    public func added(self: ref/Self, right: ref/V3) -> V3\n        return V3.init(self.x + right.x)\n", "InvalidAssociatedType_Kd: associate MyNum.Output is V3")]
    // SPEC 8.6.1, 23.1.2 (O-639 (e) A1b; PLAN G1798's regression row): self-dup declares `It<i32>` twice once E's Tag is inferred `i32`,
    // judged after completion: its DuplicateBinding_Kd is SPEC's own; the InvalidConstraint_Kd at S's later clauses and E's member and the
    // AssociatedTypeInferenceFailed_Kd at `Self is Kind` are records SPEC does not give (an Invalid identity's cause-less Error, PLAN G<mg4n>),
    // asserted until that row's fix. SPEC 8.5.1, 8.8.1: a qualified held clause names the candidate One with its qualifier once the values
    // it reads are published (a1b-alg-q2: each clause its own; a1b-alg-q2-d: each atom proven on the conformance it names; a1b-alg-q2-i: a
    // third clause re-specifying one is that conformance's one failed obligation); a candidate Apart from it that no held clause names
    // (a1b-alg-qa) and a held clause in a conditional block (a1b-alg-blk, each clause) are the located Unsupported_Kd.
    [InlineData("A1b", "self-dup", "contract It<T>\n    associate X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct S\n    Self is It<i32>\n    associate It<i32>.X is Option<bool>\n    Self is It<E.(Kind).Tag>\n    associate It<E.(Kind).Tag>.X is Option<i32>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> S.(It<E.(Kind).Tag>).X => $abort(\"unused\")\n", "DuplicateBinding_Kd: Self is It<E.(Kind).Tag> | InvalidConstraint_Kd: Self is It<E.(Kind).Tag> | InvalidConstraint_Kd: associate It<E.(Kind).Tag>.X is Option<i32> | AssociatedTypeInferenceFailed_Kd: Self is Kind | InvalidConstraint_Kd: public func tag(self: ref/Self) -> S.(It<E.(Kind).Tag>).X => $abort(\"unused\")")]
    [InlineData("A1b", "a1b-alg-q2", PendingQv + "struct R4\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<Ww.(HasItem).Item>\n    associate Qv<i32>.X is bool\n    associate Qv<u8>.X is bool\n    public func x(self: ref/Self) -> bool => false\n", "")]
    [InlineData("A1b", "a1b-alg-q2-d", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qw<T>\n    associate X\ncontract P1w<T>: Qw<T>\ncontract P2w<T>: Qw<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct Ww\n    Self is HasItem\n    public func item(self: ref/Self) -> u8 => 0\nstruct R6\n    Self is P1w<Vv.(HasItem).Item>\n    Self is P2w<Ww.(HasItem).Item>\n    associate Qw<i32>.X is bool\n    associate Qw<u8>.X is u8\n", "")]
    [InlineData("A1b", "a1b-alg-q2-i", PendingQv + "struct R4\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<Ww.(HasItem).Item>\n    associate Qv<i32>.X is bool\n    associate Qv<u8>.X is bool\n    associate Qv<i32>.X is u8\n    public func x(self: ref/Self) -> bool => false\n", "UnsatisfiedConstraint_Kd: Self is P1v<Vv.(HasItem).Item>")]
    [InlineData("A1b", "a1b-alg-qa", PendingQv + "struct R3\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<Ww.(HasItem).Item>\n    associate Qv<i32>.X is bool\n    public func x(self: ref/Self) -> bool => false\n", "Unsupported_Kd: associate Qv<i32>.X is bool")]
    [InlineData("A1b", "a1b-alg-blk", PendingQv + "struct B4<T>\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<Ww.(HasItem).Item> when T is Copy\n        associate Qv<i32>.X is bool\n        associate Qv<u8>.X is bool\n    public func x(self: ref/Self) -> bool => false\n", "Unsupported_Kd: associate Qv<i32>.X is bool | Unsupported_Kd: associate Qv<u8>.X is bool")]
    // SPEC 8.5.1, 8.5.5, 23.1.2 (O-639 (e) A1b): a held clause's obligation is proved while its grouping waits (CheckConformance Unknown,
    // verified again): R2's unqualified clause names Qv<i32>'s X, `i32` (its atom, a1b-c1-atom, or inferred from `x`, a1b-c1-noatom), and
    // `i32 is Marker` fails at both conformances carrying Qv<i32>. The three records at Uu rest on that failure (rule W (2), A1b's D row),
    // asserted until their row's fix.
    [InlineData("A1b", "a1b-c1-atom", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R2\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is i32 and Marker\n    public func x(self: ref/Self) -> i32 => 0\nstruct Uu\n    Self is HasItem\n    public func item(self: ref/Self) -> R2.(Qv<i32>).X => 0\ncontract Marker\n", "UnsatisfiedConstraint_Kd: Self is P1v<Vv.(HasItem).Item> | UnsatisfiedConstraint_Kd: Self is P2v<i32> | IncompatibleContractImplementation_Kd: Self is HasItem | InvalidConstraint_Kd: public func item(self: ref/Self) -> R2.(Qv<i32>).X => 0")]
    [InlineData("A1b", "a1b-c1-noatom", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R2\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is Marker\n    public func x(self: ref/Self) -> i32 => 0\nstruct Uu\n    Self is HasItem\n    public func item(self: ref/Self) -> R2.(Qv<i32>).X => 0\ncontract Marker\n", "UnsatisfiedConstraint_Kd: Self is P1v<Vv.(HasItem).Item> | UnsatisfiedConstraint_Kd: Self is P2v<i32> | IncompatibleContractImplementation_Kd: Self is HasItem | InvalidConstraint_Kd: public func item(self: ref/Self) -> R2.(Qv<i32>).X => 0")]
    // SPEC 8.5.1, 8.6.1 (11), 8.6.3, 8.9.1 (13a) as revised (O-639 (e) A1b; DECISIONS R7-M<c>, R7-M<h>): a Type's two references to one
    // Contract declaration are compared in the head scope of its Constraints (per pair), reading another definition's written or inferred
    // binding once final: duplicates and collisions after completion (a1b-dupv-ok, a1b-dupi-ok and the limit's inside, a1b-lim-in; their
    // invalid counterparts a1b-dupv, a1b-dupi, a1b-cond-r: a block's condition never exempts), the occurs check through a merged class
    // (a1b-occ-cyc; its invalid counterpart a1b-occ-ab, SPEC 8.9.1 step 2; an occurrence under a residual merges and compares heads,
    // a1b-occ-res), and qualification by that relation, decided in completion where it reads a value not yet final (ref-v, a1b-refvi,
    // a1b-refh through a head premise, a1b-refvi-m as the specification; a1b-ambi, a1b-refh-i: two groups; a1b-refvi-mi: `x`'s u8
    // implements neither conformance's X, `i32`). a1b-pairh (an unrelated reference's projection never cuts a pair's table) is a guard.
    // a1b-nest is valid (8.5.1), and its A is A3's: a binding through a Contract reference with Type arguments (`R.(Hq<i32>).Item`) is
    // selected by no Type head until A3, so X's pair reads it ungrounded, its table is final and may meet, and X's clause is decided. Its
    // three records here: the decided clause's AmbiguousBinding_Kd and, under rule W (2) until PLAN G<not-gnd-h> rests them on that clause,
    // the two conformances' AssociatedTypeInferenceFailed_Kd; a counted move (Q13) from the base's seven.
    [InlineData("A1b", "a1b-dupv-ok", "contract HasItem\n    associate Item\ncontract Iter<T>\n    associate Tag\nstruct Vi\n    Self is HasItem\n    associate HasItem.Item is u8\nstruct D2\n    Self is Iter<Vi.(HasItem).Item>\n    associate Iter<Vi.(HasItem).Item>.Tag is bool\n    Self is Iter<i32>\n    associate Iter<i32>.Tag is string\n", "")]
    [InlineData("A1b", "a1b-dupi-ok", "contract It<T>\n    associate X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct S\n    Self is It<i32>\n    associate It<i32>.X is bool\n    Self is It<E2.(Kind).Tag>\n    associate It<E2.(Kind).Tag>.X is string\nstruct E2\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<u8> => $abort(\"unused\")\n", "")]
    [InlineData("A1b", "a1b-occ-cyc", "contract Pair<K, L>\n    associate Item\nstruct G<A, B>\n    Self is Pair<A, B>\n    Self is Pair<Option<B>, Option<A>>\n    associate Pair<A, B>.Item is u8\n    associate Pair<Option<B>, Option<A>>.Item is u8\n", "")]
    [InlineData("A1b", "a1b-occ-ab", "contract Box<K>\n    associate Item\nstruct G<A, B>\n    Self is Box<A>\n    Self is Box<Option<B>>\n    associate Box<A>.Item is u8\n    associate Box<Option<B>>.Item is u8\n", "DuplicateBinding_Kd: Self is Box<Option<B>>")]
    [InlineData("A1b", "a1b-occ-res", "contract K\n    associate X\ncontract P<L, M>\nstruct G<A>\n    A is K\n    Self is P<A, A>\n    Self is P<Option<i32>, Option<Option<A.(K).X>>>\n", "")]
    [InlineData("A1b", "a1b-refvi", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R2\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-refh", "contract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct E2\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<i32> => $abort(\"unused\")\nstruct R5<A>\n    A is E2.(Kind).Tag\n    Self is P1v<A>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    // a1b-dec-id, -qd3 (`A is B<L>`), -inf, -vb, -vi (SPEC 8.2.3, 8.5.1): a projection on a parameter the Type head identifies with a Type
    // reads that Type's binding, at any depth through a binding; the clause is held and its entry reads the Type's name closure.
    [InlineData("A1b", "a1b-dec-id", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is C\n    A is L\n    Self is P1v<A.(C).X>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-qd3", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is C\n    A is B<L>\n    Self is P1v<A.(C).X>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-inf", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is C\n    A is L\n    Self is P1v<A.(C).X>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-vb", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\ncontract HasItem\n    associate Item\nstruct Vv\n    Self is HasItem\n    associate HasItem.Item is L\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is C\n    A is Vv.(HasItem).Item\n    Self is P1v<A.(C).X>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-vi", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\ncontract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> L => $abort(\"unused\")\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is C\n    A is Vv.(HasItem).Item\n    Self is P1v<A.(C).X>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    // a1b-hubn-1 (SPEC 8.5.5, 8.5.1; OE-219): R's batch reads R's held clause inside their one request; the clause's grouping is read
    // under the open hold, so it names X there.
    [InlineData("A1b", "a1b-hubn-1", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract P0<T>: Qv<T>\ncontract P1<T>: Qv<T>\nstruct V1\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R\n    Self is P0<i32>\n    Self is P1<V1.(HasItem).Item>\n    Self is K\n    associate X is bool\n    public func y(self: ref/Self) -> Self.(Qv<i32>).X => $abort(\"unused\")\n", "")]
    // There a Refuted earlier clause does not wait (a1b-hubq2), and an earlier clause waiting on an Unknown read with the same atom lets a
    // later Proven clause name (a1b-hubq2-wu) (OE-223, OE-225).
    [InlineData("A1b", "a1b-hubq2", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract P0v<T>: Qv<T>\ncontract P1v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R4\n    Self is P0v<u8>\n    Self is P1v<Vv.(HasItem).Item>\n    Self is K\n    associate Qv<Vv.(HasItem).Item>.X is bool\n    associate Qv<u8>.X is string\n    public func y(self: ref/Self) -> Self.(Qv<u8>).X => $abort(\"unused\")\n", "")]
    [InlineData("A1b", "a1b-hubq2-wu", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract P0v<T>: Qv<T>\ncontract P1v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> R4.(K).Y => $abort(\"unused\")\nstruct R4\n    Self is P0v<u8>\n    Self is P1v<Vv.(HasItem).Item>\n    Self is K\n    associate Qv<Vv.(HasItem).Item>.X is string\n    associate Qv<u8>.X is string\n    public func y(self: ref/Self) -> Self.(Qv<u8>).X => $abort(\"unused\")\n", "")]
    // SPEC 18.2.2 (the parts table's alias row, O-639 (e) A1b): an alias fixes its target's bindings, so the head it imported reads the
    // target as its qualifier, opened (a1b-dec-id-al2; al3 through a generic argument; al4 with a generic segment after it) or named (al5),
    // as the written path does (al4w); al2-i's L binds u8, so the references are apart and X's clause alone is ambiguous.
    [InlineData("A1b", "a1b-dec-id-al2", "alias Family<L>\ncontract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public struct Token\n        Self is D\n        associate D.Y is T.(C).X\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is D\n    A is Token\n    Self is P1v<A.(D).Y>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-al3", "alias Family<Box<L>>\ncontract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct Box<U>\n    U is C\n    Self is C\n    associate C.X is U.(C).X\n    public func get(self: ref/Self) -> U.(C).X => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public struct Token\n        Self is D\n        associate D.Y is T.(C).X\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is D\n    A is Token\n    Self is P1v<A.(D).Y>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-al4", "alias Family<L>\ncontract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public group Helpers\n        public struct Token<V>\n            Self is D\n            associate D.Y is T.(C).X\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is D\n    A is Helpers.Token<i32>\n    Self is P1v<A.(D).Y>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-al5", "alias N => Family<L>.Helpers\ncontract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public group Helpers\n        public struct Token<V>\n            Self is D\n            associate D.Y is T.(C).X\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is D\n    A is N.Token<i32>\n    Self is P1v<A.(D).Y>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-al4w", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public group Helpers\n        public struct Token<V>\n            Self is D\n            associate D.Y is T.(C).X\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is D\n    A is Family<L>.Helpers.Token<i32>\n    Self is P1v<A.(D).Y>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dec-id-al2-i", "alias Family<L>\ncontract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> u8 => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public struct Token\n        Self is D\n        associate D.Y is T.(C).X\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is D\n    A is Token\n    Self is P1v<A.(D).Y>\n    Self is P2v<i32>\n    associate X is bool\n", "AmbiguousBinding_Kd: associate X is bool")]
    [InlineData("A1b", "a1b-refvi-m", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Source\n    associate Element\ncontract IntSource: Source\n    Self.(Source).Element is i32\ncontract Qv<T>\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R2<A>\n    A is IntSource\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is i32\n    public func x(self: ref/Self) -> A.(Source).Element => $abort(\"unused\")\n", "")]
    [InlineData("A1b", "a1b-lim-in", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract Iter<T>\n    associate Tag\nstruct D2\n    Self is Iter<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X>\n    associate Iter<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X>.Tag is bool\n    Self is Iter<u8>\n    associate Iter<u8>.Tag is string\n", "")]
    [InlineData("A1b", "a1b-nest", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Hq<T>\n    associate Item\ncontract H1<T>: Hq<T>\ncontract H2<T>: Hq<T>\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R\n    Self is H1<Vv.(HasItem).Item>\n    Self is H2<i32>\n    associate Item is u8\n    Self is P1v<R.(Hq<i32>).Item>\n    Self is P2v<u8>\n    associate X is bool\n", "AmbiguousBinding_Kd: associate X is bool | AssociatedTypeInferenceFailed_Kd: Self is P1v<R.(Hq<i32>).Item> | AssociatedTypeInferenceFailed_Kd: Self is P2v<u8>")]
    [InlineData("A1b", "a1b-pairh", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Zz<T>\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R<A>\n    A is i32\n    Self is Zz<Ww.(HasItem).Item>\n    Self is P1v<A>\n    Self is P2v<i32>\n    associate X is bool\nstruct Ww\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n", "")]
    [InlineData("A1b", "ref-v", "contract HasItem\n    associate Item\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    associate HasItem.Item is i32\nstruct R2\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is bool\n", "")]
    [InlineData("A1b", "a1b-dupv", "contract HasItem\n    associate Item\ncontract Iter<T>\n    associate Tag\nstruct Vi\n    Self is HasItem\n    associate HasItem.Item is i32\nstruct D2\n    Self is Iter<Vi.(HasItem).Item>\n    associate Iter<Vi.(HasItem).Item>.Tag is bool\n    Self is Iter<i32>\n    associate Iter<i32>.Tag is string\n", "DuplicateBinding_Kd: Self is Iter<i32>")]
    [InlineData("A1b", "a1b-dupi", "contract It<T>\n    associate X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct S\n    Self is It<i32>\n    associate It<i32>.X is bool\n    Self is It<E2.(Kind).Tag>\n    associate It<E2.(Kind).Tag>.X is string\nstruct E2\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<i32> => $abort(\"unused\")\n", "DuplicateBinding_Kd: Self is It<E2.(Kind).Tag>")]
    [InlineData("A1b", "a1b-cond-r", "contract Q<T>\n    associate X\nstruct Sc<A>\n    Self is Q<u8>\n    associate Q<u8>.X is string\n    Self is Q<A> when A is i32\n        associate Q<A>.X is bool\n", "DuplicateBinding_Kd: Self is Q<A> when A is i32")]
    [InlineData("A1b", "a1b-ambi", "contract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct E2\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<i32> => $abort(\"unused\")\nstruct R4\n    Self is P1v<E2.(Kind).Tag>\n    Self is P2v<u8>\n    associate X is bool\n", "AmbiguousBinding_Kd: associate X is bool")]
    [InlineData("A1b", "a1b-refh-i", "contract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct E2\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<u8> => $abort(\"unused\")\nstruct R5<A>\n    A is E2.(Kind).Tag\n    Self is P1v<A>\n    Self is P2v<i32>\n    associate X is bool\n", "AmbiguousBinding_Kd: associate X is bool")]
    [InlineData("A1b", "a1b-refvi-mi", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Source\n    associate Element\ncontract IntSource: Source\n    Self.(Source).Element is i32\ncontract Qv<T>\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\nstruct R2<A>\n    A is IntSource\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is i32\n    public func x(self: ref/Self) -> u8 => $abort(\"unused\")\n", "IncompatibleContractImplementation_Kd: Self is P1v<Vv.(HasItem).Item> | IncompatibleContractImplementation_Kd: Self is P2v<i32>")]
    // SPEC 8.3.3 Limits (O-639 (e) A1b; Q13 record moves, lim-gnd's reason): references apart (a1b-lim) or one (a1b-lim-q; a1b-dec-id-lim
    // through a head premise) only past the closure limit are the declaration's one refusal, with no Language record beside it.
    [InlineData("A1b", "a1b-lim", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract Iter<T>\n    associate Tag\nstruct D2\n    Self is Iter<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X>\n    associate Iter<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X>.Tag is bool\n    Self is Iter<u8>\n    associate Iter<u8>.Tag is string\n", "AnalysisLimit_Kd: struct D2")]
    [InlineData("A1b", "a1b-lim-q", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R3\n    Self is P1v<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X>\n    Self is P2v<i32>\n    associate X is bool\n", "AnalysisLimit_Kd: struct R3")]
    [InlineData("A1b", "a1b-dec-id-lim", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct R4<A>\n    A is C\n    A is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>\n    Self is P1v<A.(C).X>\n    Self is P2v<i32>\n    associate X is bool\n", "AnalysisLimit_Kd: struct R4<A>")]
    // SPEC 8.8.1, 8.9.2 (O-639 (e) A1b): a block clause is held (the located Unsupported_Kd) only where a pair's
    // Type-head table reads a value not yet final at bind time. A `not` premise seeds no identity, so a1b-not-gnd-h's tables read no
    // binding: each block clause is decided where it stands, and the valid program is accepted.
    [InlineData("A1b", "a1b-not-gnd-h", "contract HasItem\n    associate Item\ncontract It<T>\n    associate X\ncontract J1<T>: It<T>\ncontract J2<T>: It<T>\nstruct Bx<A>\n    Self is HasItem\n    associate HasItem.Item is A\nstruct S<A, B>\n    Bx<A>.(HasItem).Item is not i32\n    Self is J1<A> when A is B\n        associate It<A>.X is string\n    Self is J2<B> when B is i32\n        associate It<B>.X is u8\n", "")]
    [InlineData("A2", "rank2", PathK + "struct W2<A>\n    A is K\n    Self is D1 when A is Marker\n        associate C.X is i32\n    Self is D2 when A is Describe\n        associate C.X is i32\nstruct V3<A>\n    A is K\n    Self is D1 when A is Marker\n        associate C.X is W2<A>.(C).X\n    Self is D2 when A is Describe\n        associate C.X is i32\n", "", Explicit = true)]
    [InlineData("A2", "own-z", "contract Marker\ncontract Describe\n    func describe(self: ref/Self) -> string\ncontract K\n    associate Y\ncontract C\n    associate X\n    associate Z\ncontract D1: C\ncontract D2: C\nstruct Wz<A>\n    A is K\n    Self is D1 when A is Marker\n        associate C.X is Wz<A>.(C).Z\n        associate C.Z is i32\n    Self is D2 when A is Describe\n        associate C.X is i32\n        associate C.Z is i32\n", "", Explicit = true)]
    [InlineData("A3", "mut-ref", PathK + PathIt + "struct W<A>\n    A is K\n    Self is It<string>\n    associate It<string>.X is A.(K).Y\n    Self is J1<u8> when A is Marker\n        associate It<u8>.X is A.(K).Y\n    Self is J2<u8> when A is Describe\n        associate It<u8>.X is V<A>.(It<string>).X\nstruct V<A>\n    A is K\n    Self is It<string>\n    associate It<string>.X is A.(K).Y\n    Self is J1<u8> when A is Marker\n        associate It<u8>.X is A.(K).Y\n    Self is J2<u8> when A is Describe\n        associate It<u8>.X is W<A>.(It<string>).X\n", "", Explicit = true)]
    [InlineData("A3", "own-ref", PathK + PathIt + "struct W<A>\n    A is K\n    Self is It<string>\n    associate It<string>.X is A.(K).Y\n    Self is J1<u8> when A is Marker\n        associate It<u8>.X is A.(K).Y\n    Self is J2<u8> when A is Describe\n        associate It<u8>.X is W<A>.(It<string>).X\n", "", Explicit = true)]
    public void ContractReferencesAreIdentifiedByTheirNormalizedForm(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 8.9.2 as revised (14b) (O-639 (e) A1a r1.5; DECISIONS R7-M<h>): a warm rebind of pairs whose joint head scopes hold Types
    // (a1a-gnd's S9, `count` copies over one Bx) allocates nothing: the head scopes, their Types and their tables are kept.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    public void AWarmRebindOfJointHeadScopesWithTypesAllocatesNothing(int count)
    {
        var source = new System.Text.StringBuilder("contract HasItem\n    associate Item\n" + PathK + "struct Bx<A>\n    Self is HasItem\n    associate HasItem.Item is A\n");
        for (var i = 0; i < count; i++)
        {
            source.Append("struct S").Append(i).Append("<A>\n    Self is D1 when A is Marker\n        associate C.X is Bx<A>.(HasItem).Item\n    Self is D2 when A is Describe\n        associate C.X is A\n");
        }

        var c = CompilationTestHelper.ParseSuccess(source.Append("()").ToString());
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // SPEC 8.5.1, 8.6.1 (11) (O-639 (e) A1b; DECISIONS R7-M<c>, R7-M<h>): a warm rebind of Types whose two references to one Contract
    // declaration hold an abstract part (a1b-refvi's R2, `count` copies over one Vv: each a held clause, its reference entry and the
    // per-pair Type heads) allocates nothing: the Type heads (BindingScope.TypeHeads), the held clauses (HeldClauses) and their tables are
    // kept.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    public void AWarmRebindOfTypeHeadsAndHeldClausesAllocatesNothing(int count)
    {
        var source = new System.Text.StringBuilder("contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n");
        for (var i = 0; i < count; i++)
        {
            source.Append("struct R").Append(i).Append("\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is bool\n");
        }

        var c = CompilationTestHelper.ParseSuccess(source.Append("()").ToString());
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // R7-C3 C3d (F's C2/C3 ruling 331 (B)): a declaration whose premise error stands at its clause, or at its supplying Contract's clause, is
    // Invalid with no failure and no part, and its published cause is that record: the cyclic owner's is its clause's, f's under a
    // Contract-only cycle the Contract's clause's (through the Contract, which rests on its own clause).
    [Theory]
    [InlineData("func cyclic<T, U>(value: T) -> i32\n    T is Option<U>\n    U is Option<T>\n    return 0\n", "cyclic", "U is Option<T>")]
    [InlineData("contract C\n    associate X\n    associate Y\n    Self.X is Option<Self.Y>\n    Self.Y is Option<Self.X>\nfunc f<T>(value: T) -> i32\n    T is C\n    return 0\n", "f", "Self.Y is Option<Self.X>")]
    public void ADeclarationRestingOnItsPremiseErrorsClausePublishesItsRecordAsItsCause(string program, string owner, string clause)
    {
        var c = MinimalEmissionTest.Analyze(program + "()");
        var declaration = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.FunctionKoto>().Single(x => x.Name == owner);
        Assert.Equal((Kimi.Compiler.BindingState.Invalid, Kimi.Compiler.BindingFailure.None), (declaration.StateOf(c), declaration.FailureOf(c)));
        var cause = Assert.IsType<Kimi.Compiler.Parsing.IsKoto>(Assert.Single(c.Binding.FailureCauses(declaration)!).Subject);
        Assert.Equal(program.IndexOf(clause, StringComparison.Ordinal), cause.Span.Start);
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A unit other than
    // guard is the plan's unit that makes the row pass: the row is Explicit until that unit lands and removes the marker.
    [Theory]
    // SPEC 8.2.3: a member or element access resolves through the identity of its receiver's Type, from a premise on a projection, a completed binding
    // or decomposition; a Type parameter with no identity has no member. Binding's records only: the MIR builder's row is the Middle's.
    [InlineData("guard", "ip-proj", PairStruct + "contract C\n    associate X\nfunc f<T>(s: ref/T.(C).X) -> i32\n    T is C\n    T.(C).X is Pair\n    return s.a\n", "")]
    [InlineData("guard", "ip-bind", PairStruct + "contract C\n    associate X\nstruct Cfg\n    Self is C\n    associate C.X is Pair\nfunc f(s: ref/Cfg.(C).X) -> i32\n    return s.a\n", "")]
    [InlineData("guard", "ip-dec", PairStruct + "func f<T, U>(s: ref/U) -> i32\n    T is Option<U>\n    T is Option<Pair>\n    return s.a\n", "")]
    [InlineData("guard", "ip-idx", PairStruct + "func f<T, U>(s: ref/U, i: isize) -> i32\n    T is Option<U>\n    T is Option<Array<Pair>>\n    return s[i].a\n", "")]
    [InlineData("guard", "ip-none", PairStruct + "func f<T>(s: ref/T) -> i32\n    return s.a\n", "*: return s.a")]
    [InlineData("guard", "ip-twoc", PairStruct + "func f<T, U>(s: ref/U) -> i32\n    T is Option<Pair>\n    return s.a\n", "*: return s.a")]
    public void AnAccessResolvesThroughItsReceiversIdentity(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 8.9.1, 4.7.1, 23.1.2: an index key's record relates each conformance its selection by the key weighed, labelled by the instance
    // it stands for (`related`, in order; f-x2w's Indexable<Name> is no member of the selection by Indexable<i32>), and a Note states only
    // what the check found (`note`, its start): M<SrcI> does conform to UniqIndexable, for Name.
    [Theory]
    [InlineData("C3", "x2", "struct M<S>\n    Self is Indexable<S>\n    Self is Indexable<i32>\n    associate Indexable<S>.Element is i32\n    associate Indexable<i32>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/S) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/i32) -> ref/i64 during self => self.large@ref\nlet m = M<i32>.init(3, 4)\nlet k: i32 = 1\nlet b = m[k]\n", "AmbiguousBinding_Kd", "Indexable<S> | Indexable<i32>", null)]
    [InlineData("C3", "x4", HasItem + "struct M<S>\n    S is HasItem\n    Self is Indexable<S.(HasItem).Item>\n    Self is Indexable<i32>\n    associate Indexable<S.(HasItem).Item>.Element is i32\n    associate Indexable<i32>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/S.(HasItem).Item) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/i32) -> ref/i64 during self => self.large@ref\nlet m = M<SrcI>.init(3, 4)\nlet k: i32 = 1\nlet b = m[k]\n", "AmbiguousBinding_Kd", "Indexable<S.Item> | Indexable<i32>", null)]
    [InlineData("C3", "f-x2w", Key + "struct M<S>\n    Self is Indexable<S>\n    Self is Indexable<i32>\n    Self is Indexable<Name>\n    associate Indexable<S>.Element is i32\n    associate Indexable<i32>.Element is i64\n    associate Indexable<Name>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/S) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/i32) -> ref/i64 during self => self.large@ref\n    public func index(self, key: ref/Name) -> ref/i64 during self => self.large@ref\nlet m = M<i32>.init(3, 4)\nlet k: i32 = 1\nlet b = m[k]\n", "AmbiguousBinding_Kd", "Indexable<S> | Indexable<i32>", null)]
    [InlineData("C3", "x11", HasItem + Key + "struct M<S>\n    S is HasItem\n    Self is Indexable<Option<S.(HasItem).Item>>\n    Self is UniqIndexable<Name>\n    associate Indexable<Option<S.(HasItem).Item>>.Element is i32\n    associate Indexable<Name>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/Option<S.(HasItem).Item>) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/Name) -> ref/i64 during self => self.large@ref\n    public func indexUniq(self: uniq/Self, key: ref/Name) -> uniq/i64 during self => self.large@uniq\nvar m = M<SrcI>.init(3, 4)\nlet k: Option<i32> = .Some(1)\nm[k] = 5\n", "SharedPathAccess_Kd", null, "M<SrcI> conforms to UniqIndexable<Name> but not to UniqIndexable<Option<i32>>")]
    public void AKeysRecordStatesWhatTheCheckFound(string unit, string form, string program, string code, string? related, string? note)
    {
        var c = MinimalEmissionTest.Analyze(program + "()");
        var record = CompilationTestHelper.PublishedErrors(c).Single(x => x.Code == code);
        var labels = string.Join(" | ", (record.Related ?? []).Select(static x => x.Label));
        Assert.True(related is null || labels == related, $"{form} [{unit}]: {labels}");
        Assert.True(note is null || record.Note?.StartsWith(note, StringComparison.Ordinal) == true, $"{form} [{unit}]: {record.Note}");
    }
}
