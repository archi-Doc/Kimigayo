// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// R7-N1e2-1R (the owner's O-111 (a)): a Type-name use is resolved once, in its position's row, and published on the use
// (HirTables.Lookups); every other reader reads it (SPEC 9.2, 9.5, 9.6, 23.1.2). Each invalid row has a valid counterpart.
// R7-N1e2-2a: the row is SPEC 9.2's Lookup Role, chosen by the use's position alone (Binding.UseRow).
public class UseLookupTest
{
    private const string BoundEffect = "contract P<T>\n    func value(self: ref/Self, x: T) -> T\n";
    private const string ConditionalItem = "contract C\n    associate Item\ncontract K<X>\nstruct P\n    public init() => ()\nstruct S<T>\n" +
        "    public init() => ()\n    Self is C when T is Copy\n        associate C.Item is P\n    public struct Item\n        public init() => ()\n";

    private const string ClosedInit = "struct Held\n    public let n: i32\n    init(n: i32) => self.n = n\n    func make(n: i32) -> i32 => n\n";

    private const string CoreX = "struct X\n    public let n: i32 = 1\n";
    private const string NearerContract = "group G\n    contract X\n        func m(self: ref/Self) -> i32\n";
    private const string NearerTake = "contract Take\n    func take(self: ref/Self) -> i32\ngroup G\n    group Take\n        func z() -> i32 => 0\n    contract Q: ::Take\n";
    private const string Projected = "contract C\n    associate Item\nstruct P\n    Self is C\n    associate C.Item is i32\n";
    private const string Taker = "func take<T is C>(x: T)\n    ()\nfunc use(x: G.S<i32>) => take(x@move)";
    private const string HasItem = "contract HasItem\n    associate Item\n";
    private const string Inherited = HasItem + "open struct Base\n    public struct N\n        Self is HasItem\n        associate HasItem.Item is i32\n";
    private const string Opened = "alias A\nalias B\ncontract HasItem\n    associate Item\ngroup A\n    public group X\n        public func z() -> i32 => 0\n";

    private const string Conditional = "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct S<T>\n    public struct Item\n        public init() => ()\n    Self is C when T is D\n        associate C.Item is P\n";

    private const string ConditionalGeneric = "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct S<T>\n    public struct Item<X>\n        public init() => ()\n    Self is C when T is D\n        associate C.Item is P\n";

    private const string InheritedConformance = "contract C\n    associate Item\ncontract K<X>\nstruct P\n    public init() => ()\n";

    private const string InheritingItem = "struct S: Base\n    public struct Item\n        public init() => ()\n    public init(): base() => ()\n";

    private const string BothWays = "contract C\n    associate Item\nstruct P\n    public init() => ()\nstruct S\n    Self is C\n    associate C.Item is P\n" +
        "    public struct Item\n        public init() => ()\n";

    // Am has the associated Types Tag and Mark, and with BothContracts a nested Contract of each Name.
    private const string TwoNames = "contract K\n    associate Tag\n    associate Mark\nstruct Am\n    Self is K\n    associate Tag is i64\n    associate Mark is i64\n";
    private const string BothContracts = TwoNames + "    public contract Tag<V>\n        associate X\n    public contract Mark\n        associate X\n";

    private const string ProjectedP = "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\nstruct S\n    Self is C<i32>\n" +
        "    associate C<i32>.Item is P\n";

    private const string CaseM = "enum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\n    public func make() -> i32 => 7\n";

    // A Case through a projection left, plain (rb47v) and in an `if` join (rb81v).
    private const string CaseLeft = "contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n" +
        "    associate C<i32>.Item is M\nfunc g() -> i32 => S.(C<i32>).Item.A.f()\n";

    private const string CaseLeftJoined = "contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct P\n    public init() => ()\n" +
        "    public func make() -> i32 => 7\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nstruct R\n    Self is C<i32>\n    associate C<i32>.Item is P\n" +
        "func g(c: bool) -> i32\n    let x = if c => S.(C<i32>).Item.A.f() else => 0\n    return x\n";

    // D's own clause normalizes the nested projection `T.(C).Item.(D).X` (dq7v, dq9v): a premise `T.(C).Item is D` supplies (SPEC 8.3.2).
    private const string NestedClause = CaseM + "contract D\n    associate X\n    Self.(D).X is M\ncontract C\n    associate Item is D\n";

    // A third level (dq10v): `T.(C).Item.(D).X is E` comes only from D's supply for `T.(C).Item`.
    private const string ThirdClause = CaseM + "contract E\n    associate Y\n    Self.(E).Y is M\ncontract D\n    associate X is E\ncontract C\n    associate Item is D\n";

    [Theory]
    // A qualifier is looked up once (SPEC 9.6): an opened group and an opened struct `X` make the receiver ambiguous, which dev's second
    // (NoContainer) lookup hid (t01); the same receiver behind one opened struct is a projection.
    [InlineData(Opened + "group B\n    public struct X\n        Self is HasItem\n        associate HasItem.Item is i32\nfunc f(v: X.(HasItem).Item) -> i32 => 0", "AmbiguousBinding_Kd X")]
    [InlineData("alias B\n" + HasItem + "group B\n    public struct X\n        Self is HasItem\n        associate HasItem.Item is i32\nfunc f(v: X.(HasItem).Item) -> i32 => 0", "")]
    // An inherited `N` needs a qualifier (9.5): one record for one stop, at a projection's receiver (t09, t12) and a requirement (v05).
    [InlineData(Inherited + "struct Derived : Base\n    func f(v: N.Item) -> i32 => 0", "QualificationRequired_Kd N.Item")]
    [InlineData(Inherited + "struct Derived : Base\n    func f(v: N.(HasItem).Item) -> i32 => 0", "QualificationRequired_Kd N.(HasItem).Item")]
    [InlineData(Inherited + "struct Derived : Base\n    func f<T is N.Item>(x: T) -> i32\n        return 0", "QualificationRequired_Kd N.Item")]
    [InlineData(Inherited + "struct Derived : Base\n    func f(v: Base.N.Item) -> i32 => 0", "")]
    // A pattern qualifier is a qualifier (9.6, 9.7): a nearer group stops it (p14), and so does stage 4's reference name (w02).
    [InlineData("enum E\n    A\n    B\ngroup G\n    group E\n        func z() -> i32 => 0\n    func f(e: E) -> i32\n        let n = match e\n            E.A => 1\n            E.B => 2\n        return n", "InvalidPattern_Kd E.A|InvalidPattern_Kd E.B")]
    [InlineData("enum E\n    A\n    B\ngroup G\n    func f(e: E) -> i32\n        let n = match e\n            E.A => 1\n            E.B => 2\n        return n", "")]
    [InlineData("alias A\ngroup A\n    public enum Kimi\n        X\n        Y\nfunc f(e: Kimi) -> i32\n    let n = match e\n        Kimi.X => 1\n        Kimi.Y => 2\n    return n", "InvalidPattern_Kd Kimi.X|InvalidPattern_Kd Kimi.Y")]
    [InlineData("alias A\ngroup A\n    public enum Pick\n        X\n        Y\nfunc f(e: Pick) -> i32\n    let n = match e\n        Pick.X => 1\n        Pick.Y => 2\n    return n", "")]
    // A Type argument is a Type position: a value named `Kimi` beside an opened struct `Kimi` asks Core, never stage 4 (v02).
    [InlineData("alias A\ngroup A\n    public struct Kimi\n        public let n: i32 = 1\nfunc take<T>() -> i32 => 0\nfunc f(Kimi: i32) -> i32\n    return take<Kimi>()", "")]
    // A generic adaptation target takes its Type row: a Contract alone is unresolved there (w01), as a missing Contract parent is (t05:
    // the resolver's miss, SPEC 9.5; it was InvalidConstraint_Kd until R7-E2 E2-4b, PLAN G1207, B's ruling 7), at the generic's Name as a
    // Type use's miss is (C-405 C1, B's ruling 9; ContractBindingTest's x2g).
    [InlineData("contract C<T>\n    func m(self: ref/Self) -> i32\nfunc f(x: i32) -> i32\n    let y = x@C<i32>\n    return 0", "UnresolvedBinding_Kd C")]
    [InlineData("contract D: Missing<i32>\n    func k(self: ref/Self) -> i32", "UnresolvedBinding_Kd Missing")]
    // An effect selector names its declaration and has the bound ancestor it designates as its Type (SPEC 8.11.1; review 3's v-e1, v-e2,
    // v-e5), below a root-name form too; one without its Type arguments names no reference (EffectBoundDeclarationTest).
    [InlineData(BoundEffect + "contract Q: P<i32>\n    effect ::P<i32>.value confined", "")]
    [InlineData(BoundEffect + "contract Q: P<i32>\n    effect P<i32>.value confined", "")]
    [InlineData(BoundEffect + "contract Q: P<i32>, P<i64>\n    effect P<i64>.value confined", "")]
    // An explicit generic argument is read for the slot it fills (SPEC 4.4.1, 9.5; review 4's v-u1, i-u2): a spelling whose Type reading
    // is ambiguous (two opened structs `Size`) supplies a length slot by its value, and fills no Type slot.
    [InlineData("alias A\nalias B\ngroup A\n    public struct Size\ngroup B\n    public struct Size\nlet Size: isize = 2\nfunc f<length N>() => ()\nf<Size>()", "")]
    [InlineData("alias A\nalias B\ngroup A\n    public struct Size\ngroup B\n    public struct Size\nlet Size: isize = 2\nfunc f<T>() => ()\nf<Size>()", "NoApplicableOverload_Kd f<Size>()")]
    public void AUseIsResolvedOnceInItsRow(string source, string records)
    {
        var c = CompilationTestHelper.Parse(source);
        Assert.Equal(records.Length == 0, c.Bind().IsComplete);
        Assert.Equal(records, Records(c));
    }

    [Theory]
    // Core (SPEC 9.2): a nearer Contract is not eligible in a Type position, a base clause or a formation's Type (q1, n12, e02, e04),
    // nor is one of two opened declarations (p11) or a pair binder (b02); a Contract or a binder alone is unresolved (p06, e03, b03).
    [InlineData(CoreX + NearerContract + "    func f(v: ref/X) -> i32 => v.n", "")]
    [InlineData(NearerContract + "    func f(v: ref/X) -> i32 => 0", "UnresolvedBinding_Kd X")]
    [InlineData("alias A\nalias B\ngroup A\n    public contract X\n        func m(self: ref/Self) -> i32\ngroup B\n    public struct X\n        public let n: i32 = 1\nfunc f(v: ref/X) -> i32 => v.n", "")]
    [InlineData("public open " + CoreX + NearerContract + "    struct Y : X\n        let k: i32 = 0", "")]
    [InlineData(CoreX + NearerContract + "    contract L\n        associate Item{origin step} is Copy for X", "")]
    [InlineData(CoreX + NearerContract + "    contract L\n        associate Item{origin step} for X", "")]
    [InlineData(NearerContract + "    contract L\n        associate Item{origin step} is Copy for X", "UnresolvedBinding_Kd X")]
    [InlineData("struct s\n    public let n: i32 = 1\nfunc g<s/T>(x: s/T, y: ref/s) -> i32 => y.n", "")]
    [InlineData("func g<s/T>(x: s/T, y: ref/s) -> i32 => 0", "UnresolvedBinding_Kd s")]
    // Qualifier (9.2, 9.5): a pair binder is not eligible, so an outer group is the receiver (n01); the binder alone is unresolved (b01).
    [InlineData("group s\n    public func f() -> i32 => 1\nfunc g<s/T>(x: s/T) -> i32 => s.f()", "")]
    [InlineData("func g<s/T>(x: s/T) -> i32 => s.f()", "UnresolvedBinding_Kd s.f")]
    // Contract Reference (9.2): a Contract parent, a projection's Contract, a conditional conformance's Contract and a selector, `C` or `(C)`,
    // pass a nearer group, struct or Type Parameter (p19, p21, p23, n02c, a11, a12, n04) and never reach stage 4, so
    // an opened `Kimi` is selected (n10, n11); a Core declaration alone is not one (p24, p26, n02bx): at a parent, the resolver's miss,
    // as a Contract alone is in Core's row (SPEC 9.2, 9.5; it was InvalidConstraint_Kd until R7-E2 E2-4b, G1207's rule).
    [InlineData("contract P\n    func m(self: ref/Self) -> i32\ngroup G\n    group P\n        func z() -> i32 => 0\n    contract C: P\n        func k(self: ref/Self) -> i32", "")]
    [InlineData("struct S\ncontract C: S\n    func k(self: ref/Self) -> i32", "UnresolvedBinding_Kd S")]
    [InlineData("contract C\n    associate Item\ngroup G\n    group C\n        func z() -> i32 => 0\n    func f<T is C>(x: T.(C).Item) -> i32\n        return 0", "")]
    [InlineData("contract C\n    associate Item\ngroup G\n    struct C\n    func f<T is ::C>(x: T.(C).Item) -> i32\n        return 0", "")]
    [InlineData("struct S\nfunc f<T>(x: T.(S).Item) -> i32 => 0", "UnresolvedBinding_Kd T.(S)")]
    [InlineData("contract C\ngroup G\n    struct C\n    public struct S<T>\n        Self is C when T is Copy\n" + Taker, "")]
    [InlineData("group G\n    struct C\n    struct S<T>\n        Self is C when T is Copy", "UnresolvedBinding_Kd C")]
    [InlineData("contract C\ngroup G\n    public struct S<C>\n        Self is C when C is Copy\n" + Taker, "")]
    [InlineData("contract P\n    func m(self: ref/Self) -> i32\ncontract C<P>: P\n    func k(self: ref/Self) -> P", "")]
    [InlineData("alias A\ngroup A\n    public contract Kimi\n        func m(self: ref/Self) -> i32\ncontract D: Kimi\n    func k(self: ref/Self) -> i32", "")]
    [InlineData("alias A\ngroup A\n    public contract Kimi\n        associate Item\nfunc f<T is Kimi>(x: T.(Kimi).Item) -> i32\n    return 0", "")]
    [InlineData(NearerTake + "        effect (Take).take confined", "")]
    [InlineData(NearerTake + "        effect Take.take confined", "")]
    [InlineData("contract Mark\n    func take(self: ref/Self) -> i32\nstruct Am\n    public struct Mark\n    public contract D: Mark\n        effect Mark.take confined", "")]
    [InlineData("contract Mark\n    associate X\nstruct Am\n    Self is ::Mark\n    associate Mark.X is i32\n    public struct Mark", "")]
    [InlineData("contract Mark\n    associate X{origin a}\nstruct Am\n    Self is ::Mark\n    associate Mark.X{origin a} is ref{a}/i32\n    public struct Mark", "")]
    [InlineData("struct Mark\nstruct Am\n    associate Mark.X is i32", "InvalidAssociatedType_Kd associate Mark.X is i32")]
    [InlineData("struct Mark\ncontract D\n    effect Mark.take confined", "InvalidEffectBound_Kd effect Mark.take confined")]
    // Requirement (9.2, 8.2.1): never stage 4 (p08), and a nearer struct is the requirement's Type (n08).
    [InlineData("func f<T is Kimi>(x: ref/T) -> i32\n    return 0", "UnresolvedBinding_Kd Kimi")]
    [InlineData("contract C\n    func m(self: ref/Self) -> i32\ngroup G\n    struct C\n    struct S\n        Self is C\n        func m(self: ref/Self) -> i32 => 0", "UnsatisfiedConstraint_Kd Self is C")]
    // Object View Target (9.2): every Contract is eligible, so the nearer Contract is selected and Type legality rejects it (n06).
    [InlineData(CoreX + NearerContract + "    func f(v: obj/X) -> i32 => 0", "InvalidTypeFormation_Kd X")]
    // A parenthesized name before `.` at a parameter Type forms no member access (the parser stops there: a plain group is no F.5
    // PathQualifier), so `(G)` and `(C)` are asked in Core's row, where a group or a Contract alone is unresolved (d01, d02). A
    // projection's base is spelled without the group (h03); `(P).(C).Item` is a syntax error (RequirementTypeParsingTest).
    [InlineData("group G\n    public struct S\n        public let n: i32 = 0\nfunc f(v: (G).S) -> i32 => 0", "UnresolvedBinding_Kd G")]
    [InlineData("contract C\n    associate Item\nfunc f(v: (C).Item) -> i32 => 0", "UnresolvedBinding_Kd C")]
    [InlineData("func f(v: ::Missing.Part) -> i32 => 0", "UnresolvedBinding_Kd Missing")] // At its failing step, as without the `::`.
    [InlineData(Projected + "func f(v: P.(C).Item) -> i32 => v", "")]
    public void ARoleFollowsItsPosition(string source, string records) => this.AUseIsResolvedOnceInItsRow(source, records);

    // PLAN G724 (SPEC 8.5.2, 6.3.2, 9.6): a path's projection is its walk's end, formed by BindAssociatedProjection. Construction through a
    // projection qualifier, written or short, constructs the normal form (b1, n01); another Type-side member through it is selected among
    // its normal form's members and its Constraints' requirements (b2, a Type function; r16, Cases; R7-N1 c-b's c4); a `.(C)` whose
    // reference fails forms nothing, so its record is the reference's alone (k25); a Name after a projection that names a member Type of
    // the normal form is that Type, formed in the normal form (x08);
    // an unresolved walk records at its failing step (x09: the head, a middle step, a parenthesized head). `L.(C)` is a projection
    // whatever Type its left is, a built-in, an array or a tuple included (SPEC F.5), the base bound with its own records: a missing
    // Contract records at its step, a missing member at the path, a tuple without the conformance is refuted (no tuple conforms to a
    // Contract with an associated Type, so that shape has no valid twin). A fixed array's entry is no member, so the array's row starts
    // its iterator through a Constraint (SPEC 22.1, PLAN G776-b).
    [Theory]
    [InlineData("func f(x: i32.(Addable<i32>).Output) -> i32 => x", "")]
    [InlineData(FixedArrayEntryTest.Entries + "func f() -> [2 of i32].(IntoIterable).IteratorType\n    let a: [2 of i32] = [1, 2]\n    return E.into(a@move)", "")]
    [InlineData("func f(x: i32.(Missing).Output) -> i32 => 0", "UnresolvedBinding_Kd i32.(Missing)")]
    [InlineData("func f(x: i32.(Addable<i32>).Missing) -> i32 => 0", "UnresolvedBinding_Kd i32.(Addable<i32>).Missing")]
    [InlineData("func f(x: (i32, u8).(Addable<i32>).Output) -> i32 => 0", "UnsatisfiedConstraint_Kd (i32, u8).(Addable<i32>).Output")]
    [InlineData(ProjectedP + "func g() -> P\n    return S.(C<i32>).Item.init()", "")]
    [InlineData(ProjectedP + "func g() -> P\n    return S.Item.init()", "")]
    [InlineData(ProjectedP + "func g() -> i32\n    return S.(C<i32>).Item.make()", "")]
    [InlineData(
        "contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> M\n    return S.(C<i32>).Item.B(1)\n" +
            "func h() -> M\n    return S.Item.A",
        "")]
    [InlineData(ProjectedP + "func g() -> P\n    return S.(C).Item.init()", "TypeMismatch_Kd C")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public struct Inner\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\n" +
            "func g(x: S.(C<i32>).Item.Inner) -> i32 => 0",
        "")]
    [InlineData(
        "struct S\n    public struct In\n        public init() => ()\nfunc f(v: Missing.X) -> i32 => 0\nfunc g(v: S.Missing.X) -> i32 => 0\nfunc h(v: (Missing).X) -> i32 => 0",
        "UnresolvedBinding_Kd Missing|UnresolvedBinding_Kd Missing|UnresolvedBinding_Kd S.Missing")]
    public void AProjectionIsItsPathsEnd(string source, string records) => this.AUseIsResolvedOnceInItsRow(source, records);

    // PLAN G724, the design's construction rows (SPEC 6.3.2, 8.5.2): construction through a projection qualifier over a parameter
    // with its premise (n05), a generic head written and short (r01, r01c), `Self` (r02), `::` (r03), a nested head (r04), a nested
    // projection (r05), a parenthesized Contract (r06g, r14v) and with arguments (k24); the invalid counterparts: no conformance to
    // the written reference (b1x; r10, a Type function, whose missing member rests on the projection's record), two associated Types of the short
    // name (b3x). b1x and r10 also record the unsatisfied constraint at the call, which rests on the projection's own record: PLAN
    // G724's BU-61 remainder (one independent record), asserted here as it stands.
    [Theory]
    [InlineData(
        ProjectedP +
            "func g<U is C<i32>>() -> i32\n    U.(C<i32>).Item is P\n    let p = U.(C<i32>).Item.init()\n" +
            "    return 0",
        "")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\n" +
            "struct G<T>\n    Self is C<i32>\n    associate C<i32>.Item is P\n    public init() => ()\nfunc g() -> P\n" +
            "    return G<i32>.(C<i32>).Item.init()",
        "")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\n" +
            "struct G<T>\n    Self is C<i32>\n    associate C<i32>.Item is P\n    public init() => ()\nfunc g() -> P\n" +
            "    return G<i32>.Item.init()",
        "")]
    [InlineData(
        ProjectedP +
            "    public func f() -> P => Self.(C<i32>).Item.init()",
        "")]
    [InlineData(
        ProjectedP +
            "func g() -> P\n    return ::S.(C<i32>).Item.init()",
        "")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\n" +
            "group N\n    public struct S\n        Self is C<i32>\n        associate C<i32>.Item is P\nfunc g() -> P\n" +
            "    return N.S.(C<i32>).Item.init()",
        "")]
    [InlineData(
        "contract C<T>\n    associate Item\ncontract D\n    associate Item2\nstruct Q\n    public init() => ()\n" +
            "struct P\n    Self is D\n    associate D.Item2 is Q\nstruct S\n    Self is C<i32>\n" +
            "    associate C<i32>.Item is P\nfunc g() -> Q\n    return S.(C<i32>).Item.(D).Item2.init()",
        "")]
    [InlineData(
        "contract K\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\n" +
            "struct S\n    Self is K\n    associate K.Item is P\nfunc g() -> P\n    return S.(K).Item.init()",
        "")]
    [InlineData(
        ProjectedP +
            "    public struct Item\n        public init() => ()\nfunc g() -> i32\n    let x = S.(C<i32>).Item.init()\n" +
            "    return 0",
        "")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\nstruct S\n    Self is C<i32>\n" +
            "    associate C<i32>.Item is P\nfunc g() -> P\n    return S.(C<i32>).Item.init()",
        "")]
    [InlineData(
        ProjectedP +
            "func g() -> P\n    return S.(C<i64>).Item.init()",
        "UnsatisfiedConstraint_Kd S.(C<i64>).Item|UnsatisfiedConstraint_Kd S.(C<i64>).Item.init()")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\n" +
            "struct Q\n    public init() => ()\nstruct S\n    Self is C<i32>\n    Self is C<i64>\n" +
            "    associate C<i32>.Item is P\n    associate C<i64>.Item is Q\nfunc g() -> P\n    return S.Item.init()",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        ProjectedP +
            "func g() -> i32\n    return S.(C<i64>).Item.make()",
        "UnsatisfiedConstraint_Kd S.(C<i64>).Item|UnsatisfiedConstraint_Kd S.(C<i64>).Item.make()")]
    public void AProjectionQualifierConstructsItsNormalForm(string source, string records) => this.AUseIsResolvedOnceInItsRow(source, records);

    // SPEC 8.5.2, 9.6, 6.5.2 (R7-N1 c-b, ruling 24): a projection path in a member access's left is evaluated before the left's reading is
    // decided (its written Contract reference formed first by its own former, every reading forming it alike) and formed after it, so
    // a Case reached through a projection reads as a value: written and short, through a parameter's premise, in an `if` join (rb81v,
    // whose receiver only the decided reading binds) and through a nested enum of the normal form. A written reference that names
    // nothing is recorded once, by its former, and the access rests on it. rb83c joins a payload Case through a projection with its short form.
    // A premise the Contract of a projection in the left supplies (SPEC 8.3.2, ruling 26) is read by the evaluation as by the former, plain and in
    // a join (dq7v, dq9v), at a third level (dq10v) and through the short name (dq11v); without D's clause there is no Case, recorded as
    // its sibling `S.(C<i32>).Item.Z.f` is (dq7i).
    [Theory]
    [InlineData(CaseLeft, "")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g<U is C<i32>>() -> i32\n    U.(C<i32>).Item is M\n    return U.(C<i32>).Item.A.f()\n", "")]
    [InlineData(CaseLeftJoined, "")]
    [InlineData(NestedClause + "func g<T is C>() -> i32\n    return T.(C).Item.(D).X.A.f()\n", "")]
    [InlineData(NestedClause + "func g<T is C>(c: bool) -> i32\n    let x = if c => T.(C).Item.(D).X.A.f() else => 0\n    return x\n", "")]
    [InlineData(ThirdClause + "func g<T is C>() -> i32\n    return T.(C).Item.(D).X.(E).Y.A.f()\n", "")]
    [InlineData(NestedClause + "func g<T is C>() -> i32\n    return T.(C).Item.X.A.f()\n", "")]
    [InlineData(CaseM + "contract D\n    associate X\ncontract C\n    associate Item is D\nfunc g<T is C>() -> i32\n    return T.(C).Item.(D).X.A.f()\n", "UnresolvedBinding_Kd T.(C).Item.(D).X.A.f")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public enum N\n        A\n        B(i32)\n        public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g() -> i32 => S.(C<i32>).Item.N.A.f()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public enum N\n        A\n        B(i32)\n        public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g(c: bool) -> i32\n    let x = if c => S.(C<i32>).Item.N.A.f() else => 0\n    return x\n", "")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> i32 => S.(Missing).Item.A.f()\n", "UnresolvedBinding_Kd S.(Missing)")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct P\n    public init() => ()\n    public func make() -> i32 => 7\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nstruct R\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g(c: bool) -> M\n    let m = if c => S.(C<i32>).Item.B(1) else => S.Item.A\n    return m@move\n", "")]
    public void AProjectionInTheLeftIsEvaluatedBeforeItsReading(string source, string records) => this.AUseIsResolvedOnceInItsRow(source, records);

    // SPEC 8.2.3, 8.3.2, 9.6 (R7-N1 c-b with R7-C3 C3-1; F's N1c rulings 31-33, 41 C1): a projection in the left is identified by its
    // class's one form (ClassForm, C3-1's judge), read at the member step twice: EvaluateProjection's normal form and QualifierSelection's
    // receiver Type. So the Case is reached whichever premise or clause gives the identity and in either order of an identity premise
    // and a Contract clause (K1: ti1v, ti2v, ti6v, ti7v and their joins), with both (ti3v), through a Contract's own clause (sh12v) and
    // through a parent Contract's clause reached by its own name (o8v). The programs are valid. Fail-before: on 9370ac7e1 (C3-1's merge
    // without the two ClassForm reads) each records UnresolvedBinding_Kd at the access.
    [Theory]
    [InlineData(CaseM + "contract D\n    associate X\n    associate W\n    Self.(D).X is Self.(D).W\ncontract C\n    associate Item is D\nfunc g<T is C>() -> i32\n    T.(C).Item.(D).X is M\n    return T.(C).Item.(D).X.A.f()\n")]
    [InlineData(CaseM + "contract D\n    associate X\n    associate W\n    Self.(D).X is Self.(D).W\ncontract C\n    associate Item is D\nfunc g<T is C>(c: bool) -> i32\n    T.(C).Item.(D).X is M\n    let x = if c => T.(C).Item.(D).X.A.f() else => 0\n    return x\n")]
    [InlineData(CaseM + "contract D\n    associate X\n    associate W\n    Self.(D).X is M\ncontract C\n    associate Item is D\nfunc g<T is C>() -> i32\n    T.(C).Item.(D).X is T.(C).Item.(D).W\n    return T.(C).Item.(D).X.A.f()\n")]
    [InlineData(CaseM + "contract D\n    associate X\n    associate W\n    Self.(D).X is M\ncontract C\n    associate Item is D\nfunc g<T is C>(c: bool) -> i32\n    T.(C).Item.(D).X is T.(C).Item.(D).W\n    let x = if c => T.(C).Item.(D).X.A.f() else => 0\n    return x\n")]
    [InlineData(CaseM + "contract D\n    associate X\n    Self.(D).X is M\ncontract C\n    associate Item is D\nfunc g<T is C>() -> i32\n    T.(C).Item.(D).X is M\n    return T.(C).Item.(D).X.A.f()\n")]
    [InlineData(CaseM + "contract C\n    associate Item\n    associate W\n    Self.(C).Item is Self.(C).W\nfunc g<T is C>() -> i32\n    T.(C).Item is M\n    return T.(C).Item.A.f()\n")]
    [InlineData(CaseM + "contract C\n    associate Item\n    associate W\n    Self.(C).Item is Self.(C).W\nfunc g<T is C>(c: bool) -> i32\n    T.(C).Item is M\n    let x = if c => T.(C).Item.A.f() else => 0\n    return x\n")]
    [InlineData(CaseM + "contract C\n    associate Item\n    associate W\n    Self.(C).Item is M\nfunc g<T is C>() -> i32\n    T.(C).Item is T.(C).W\n    return T.(C).Item.A.f()\n")]
    [InlineData(CaseM + "contract C\n    associate Item\n    associate W\n    Self.(C).Item is M\nfunc g<T is C>(c: bool) -> i32\n    T.(C).Item is T.(C).W\n    let x = if c => T.(C).Item.A.f() else => 0\n    return x\n")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    return T.(C).Item.(D).Z.A.f()\n")]
    [InlineData(CaseM + "contract D0\n    associate X\n    Self.(D0).X is M\ncontract D: D0\ncontract C\n    associate Item is D\nfunc g<T is C>() -> i32\n    return T.(C).Item.(D0).X.A.f()\n")]
    public void AProjectionIsReadInItsClassFormAtTheMemberStep(string source) => this.AUseIsResolvedOnceInItsRow(source, string.Empty);

    // SPEC 8.2.3, 8.3.2, 8.5.3 (O-441 (a)'s L1 class; F's N1c rulings 42-44; G1406-49 (1)): `T.(C).Item.(D0).X` is identified by D's
    // clause `Self.(D0).X is M`, where C bounds Item by D and D refines D0: `T is C` supplies `T.(C).Item is D` and D's Constraints, the
    // inherited one included, with `T.(C).Item` for Self, so the clause is a ground of the scope's identity at depth ("however deep",
    // 8.2.3), and the use reads M's members through the view's identity closure, the common rule, in every form: the arguments (S5a,
    // S5b, S5k, sh5v with its D path), a local (S5l), a Type function (S5c) and the left of `.f` (sh11v, sh9v). The supply includes
    // every Contract the bound inherits (F's N1c ruling 44's B1): the identity declared one level up (pq01v, D2: D1, D1's clause) or in
    // the bound two levels below the qualifier (pq02v). Without the ground the program is decidably invalid and keeps its Language
    // record at the access: D states no identity for X (the argument, `.f` and Type-function forms) or one that leaves it abstract
    // (`is Self.(D0).Y`), the identity is stated by a Contract the bound does not inherit (D3), Item has no bound (dq12i: its
    // UnresolvedBinding_Kd beside the unproven `T.(C).Item is D`), or a clause of the supply failed (pq04i: `is Missing`, of X or of
    // another associated Type) and gives no identity, beside its own record, as under `T is D`. dq7i,
    // AProjectionInTheLeftIsEvaluatedBeforeItsReading's row, is the direct qualifier's twin.
    [Theory]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    return h(T.(C).Item.(D0).X.A, T.(C).Item.(D0).X.A)\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    return h(T.(C).Item.(D0).X.A, M.A)\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    return T.(C).Item.(D0).X.make()\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    let m = T.(C).Item.(D0).X.A\n    return m.f()\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    return h(T.(C).Item.(D0).X.A, T.(C).Item.(D).Z.A)\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    return T.(C).Item.(D0).X.A.f()\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\n    Self.(D0).X is M\ncontract C\n    associate Item is D\nfunc h(p: M, q: M) -> i32 => 1\nfunc g<T is C>(c: bool) -> i32\n    var s = 0\n    while c\n        s += T.(C).Item.(D0).X.A.f()\n        s += T.(C).Item.(D).Z.A.f()\n    return s\n", "")]
    [InlineData(CaseM + "contract D\n    associate X\n    Self.(D).X is M\ncontract C\n    associate Item\nfunc g<T is C>() -> i32\n    return T.(C).Item.(D).X.A.f()\n", "UnprovenConstraint_Kd T.(C).Item.(D).X|UnprovenConstraint_Kd T.(C).Item.(D).X.A.f()")] // the member rests on the projection, whose conformance is unproven (SPEC 23.1.2, rule W)
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D1: D0\n    Self.(D0).X is M\ncontract D2: D1\ncontract C\n    associate Item is D2\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D1: D0\ncontract D2: D1\n    Self.(D0).X is M\ncontract C\n    associate Item is D2\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    Self.(D0).X is Missing\ncontract C\n    associate Item is D\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "UnresolvedBinding_Kd Missing|UnresolvedBinding_Kd T.(C).Item.(D0).X.A")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is Missing\ncontract C\n    associate Item is D\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "UnresolvedBinding_Kd Missing|UnresolvedBinding_Kd T.(C).Item.(D0).X.A")]
    [InlineData(CaseM + "contract D0\n    associate X\n    associate Y\ncontract D: D0\n    Self.(D0).X is Self.(D0).Y\ncontract C\n    associate Item is D\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "UnresolvedBinding_Kd T.(C).Item.(D0).X.A")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\ncontract C\n    associate Item is D\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "UnresolvedBinding_Kd T.(C).Item.(D0).X.A")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\ncontract C\n    associate Item is D\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return T.(C).Item.(D0).X.A.f()\n", "UnresolvedBinding_Kd T.(C).Item.(D0).X.A.f")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D: D0\n    associate Z\n    Self.(D).Z is M\ncontract C\n    associate Item is D\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return T.(C).Item.(D0).X.make()\n", "UnresolvedBinding_Kd T.(C).Item.(D0).X.make")]
    [InlineData(CaseM + "contract D0\n    associate X\ncontract D1: D0\ncontract D2: D1\ncontract D3: D0\n    Self.(D0).X is M\ncontract C\n    associate Item is D2\nfunc k(p: M) -> i32 => 1\nfunc g<T is C>() -> i32\n    return k(T.(C).Item.(D0).X.A)\n", "UnresolvedBinding_Kd T.(C).Item.(D0).X.A")]
    public void AnIdentityABoundSuppliesAtDepthIsReadByTheUse(string source, string records) => this.AUseIsResolvedOnceInItsRow(source, records);

    // SPEC 9.6, 8.5.2, 14.9.2 (R7-N1 c-b, rulings 24-26): the left of a Case through a projection is bound by the decided reading alone,
    // whatever asks for it: in an `if` join, whose source waits for no Type, every node of the left has the lookup,
    // selection and Type it has in the plain form (rb81v and rb47v; dq9v and dq7v; dq10v's join), the projection ends its path and the
    // access selects the Case `A` of its class's form M, the call's receiver. The projection's published Type is as ContractType gives
    // it (R7-C3 C3-1: no identity step in a producer; ClassForm forms it at the member step), so the row does not name it.
    [Theory]
    [InlineData(CaseLeft, CaseLeftJoined)]
    [InlineData(NestedClause + "func g<T is C>() -> i32\n    return T.(C).Item.(D).X.A.f()\n", NestedClause + "func g<T is C>(c: bool) -> i32\n    let x = if c => T.(C).Item.(D).X.A.f() else => 0\n    return x\n")]
    [InlineData(ThirdClause + "func g<T is C>() -> i32\n    return T.(C).Item.(D).X.(E).Y.A.f()\n", ThirdClause + "func g<T is C>(c: bool) -> i32\n    let x = if c => T.(C).Item.(D).X.(E).Y.A.f() else => 0\n    return x\n")]
    public void AProjectionLeftIsBoundAlikeInEitherOrder(string plain, string joined)
    {
        var (access, facts) = LeftFacts(plain);
        Assert.Equal(facts, LeftFacts(joined).Facts);
        Assert.Equal((BindingSymbolKind.EnumCase, "A"), (HirTables.Symbol(access)?.Kind, HirTables.Symbol(access)?.Name));
        Assert.Equal(PathEnd.Projection, HirTables.LookupOf(access.Left));
    }

    // SPEC 8.5.2, 8.6.1, 9.6 (R7-N1 c-b): a projection's member is formed by its one former after the left's reading: a Type function
    // of the normal form, short and written, through `::`, `Self`, a generic receiver and a premise (p01v-p05v, p08v, rb14v, rb39v), and
    // a Case (p06v); a missing or inaccessible member is recorded once (p06i, c09i, rb16i, rb37i, rb63i; p07i). A nested Type of the
    // normal form, no associated Type (x08's siblings: p09g, rb58v-rb60v; p09i missing), an inaccessible one recorded once (N2: rb61i,
    // p09h), and an unproven conformance in the written reference (item 1: rb15i, rb38i, rb62i). A qualified Case pattern takes the same
    // route (rb56v, rb57v).
    [Theory]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g() -> i32\n    return S.Item.make()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\nstruct G<T>\n    Self is C<i32>\n    associate C<i32>.Item is P\n    public init() => ()\nfunc g() -> i32\n    return G<i32>.(C<i32>).Item.make()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\n    public func f() -> i32 => Self.(C<i32>).Item.make()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g() -> i32\n    return ::S.(C<i32>).Item.make()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g<U is C<i32>>() -> i32\n    U.(C<i32>).Item is P\n    return U.(C<i32>).Item.make()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> M\n    return S.(C<i32>).Item.B(1)\nfunc h() -> M\n    return S.Item.A\n", "")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> M\n    return S.(C<i32>).Item.Z\n", "UnresolvedBinding_Kd S.(C<i32>).Item.Z")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    func make() -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g() -> i32\n    return S.(C<i32>).Item.make()\n", "InaccessibleBinding_Kd S.(C<i32>).Item.make")]
    [InlineData("contract K\n    func mk() -> i32\ncontract E\n    associate Item\nfunc g<U is E>() -> i32\n    U.(E).Item is K\n    return U.(E).Item.mk()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g() -> i32\n    return S.(C<i32>).Item.nope()\n", "UnresolvedBinding_Kd S.(C<i32>).Item.nope")]
    [InlineData("contract C\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 7\nstruct S\n    Self is C\n    associate C.Item is P\nfunc g() -> i32 => S.(C).Item.make()\n", "")]
    [InlineData("contract C\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 7\nstruct S\n    Self is C\n    associate C.Item is P\nfunc g() -> i32 => S.(C).Item.nope()\n", "UnresolvedBinding_Kd S.(C).Item.nope")]
    [InlineData("contract K\n    func mk() -> i32\ncontract E\n    associate Item\nfunc g<U is E>() -> i32\n    U.(E).Item is K\n    return U.(E).Item.zz()\n", "UnresolvedBinding_Kd U.(E).Item.zz")]
    [InlineData("contract K\n    func mk() -> i32\ncontract E\n    associate Item\nstruct Q<U is E>\n    U.(E).Item is K\n    public func g() -> i32 => U.(E).Item.mk()\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct G<T>\n    public struct Inner\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is G<i32>\nfunc g(x: S.(C<i32>).Item.Inner) -> i32 => 0\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public struct Inner\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g(x: S.(C<i32>).Item.Nope) -> i32 => 0\n", "UnresolvedBinding_Kd S.(C<i32>).Item.Nope")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public struct Inner\n        public init() => ()\n        public struct Deep\n            public init() => ()\n    struct Hidden\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g() -> i32\n    let x = S.(C<i32>).Item.Inner.init()\n    return 0\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public struct Inner\n        public init() => ()\n        public struct Deep\n            public init() => ()\n    struct Hidden\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g(x: S.Item.Inner) -> i32 => 0\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public struct Inner\n        public init() => ()\n        public struct Deep\n            public init() => ()\n    struct Hidden\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g(x: S.(C<i32>).Item.Inner.Deep) -> i32 => 0\n", "")]
    [InlineData("contract C<T>\n    associate Item\nstruct P\n    public struct Inner\n        public init() => ()\n        public struct Deep\n            public init() => ()\n    struct Hidden\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\nfunc g(x: S.(C<i32>).Item.Hidden) -> i32 => 0\n", "InaccessibleBinding_Kd S.(C<i32>).Item.Hidden")]
    [InlineData("contract C<T>\n    associate Item\nstruct G<T>\n    struct Inner\n        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is G<i32>\nfunc g(x: S.(C<i32>).Item.Inner) -> i32 => 0\n", "InaccessibleBinding_Kd S.(C<i32>).Item.Inner")]
    [InlineData("contract C\n    associate Item\ncontract D\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 7\nstruct S\n    Self is C\n    associate C.Item is P\nfunc g() -> i32 => S.(D).Item.make()\n", "UnsatisfiedConstraint_Kd S.(D).Item|UnsatisfiedConstraint_Kd S.(D).Item.make()")]
    [InlineData("contract C\n    associate Item\ncontract D\n    associate Item\nstruct P\n    public init() => ()\n    public func make() -> i32 => 7\nstruct S\n    Self is C\n    associate C.Item is P\nfunc g() -> i32 => S.(D).Item.nope()\n", "UnsatisfiedConstraint_Kd S.(D).Item|UnsatisfiedConstraint_Kd S.(D).Item.nope()")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> i32 => S.(C<i64>).Item.A.f()\n", "UnsatisfiedConstraint_Kd S.(C<i64>).Item|UnsatisfiedConstraint_Kd S.(C<i64>).Item.A.f()")]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> i32 => S.(C<i32>).Item.Z.f()\n", "UnresolvedBinding_Kd S.(C<i32>).Item.Z.f")]
    [InlineData("enum E<T>\n    A\n    B(T)\nfunc g(e: E<i32>) -> i32 => match e\n    E<i32>.B(let n) => n\n    E.A => 0\n", "")]
    [InlineData("group G\n    public enum M\n        A\n        B(i32)\nfunc g(m: G.M) -> i32 => match m\n    G.M.B(let n) => n\n    G.M.A => 0\n", "")]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate C.Item is P\nstruct P\n    public struct Inner\n    public struct Inner<V>\nfunc g(x: S.(C).Item.Inner) -> i32 => 0\n", "")]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate C.Item is P\nstruct P\n    public struct Inner<V>\n    public struct Inner\nfunc g(x: S.(C).Item.Inner) -> i32 => 0\n", "")] // Of two arities of one Name the use's own list selects, in either order.
    public void AProjectionMemberIsFormedAfterTheLeftsReading(string source, string records) => this.AUseIsResolvedOnceInItsRow(source, records);

    // PLAN G728 (SPEC 9.7.3, 9.7.1 step 3, 8.8.2): a nested Type named through a Core qualifier whose applied Type also has an associated
    // Type of that name with conformance evidence resolves both ways: ambiguous where its reference is formed, in a Type position, as a
    // construction qualifier, inherited, under `::` and as a nested enum's qualifier (r14b, r14, y01, y02, y16); the twins name it one
    // way (r14n, the nested Type alone; r14w, the parenthesized projection; y16n). A conditional conformance whose condition is refuted
    // for the written arguments is no evidence (y04, valid). Also over `Self` (y03), as a longer path's qualifier and an expression
    // qualifier (x06, x07), with two associated Types of the name (y07, one record), in pass 0 (x02, y08) and as a base clause (y14: its
    // Type is ambiguous, and the clause, the constructor's base and the declaration rest on it; y14n, the nested Type alone). A judgment
    // read before its evidence is complete (the conformances registered, the proofs answering) is judged again then, with the same record:
    // before the conformances register (x01, x02, y08; under `::` and of a generic nested Type, x01r, x01g), and for a conditional or
    // inherited conformance named in a signature or a header before the proofs answer (y04x, y17; a result, a Field, a requirement, a
    // conformance declaration, a condition proven through another conditional conformance or a Type's premise; under `::`, of a generic
    // nested Type, a nested enum, two conditions, a requirement's result; inh2, inh3, an inherited conditional one; a member of the
    // conditional block, whose condition is its premise (SPEC 7.5, 8.8.1), and an opening alias's target). Each such row was accepted or
    // reported Unsupported_Kd (PLAN G728); a refuted condition stays no evidence, and a later Bind reports the same records.
    // PLAN G2588: a document-local function's header and Constraints bind after the proofs answer; a clause's 9.7.3 judgment still waits
    // until the function's clauses close (r2.4: ClausesOpen, before and after the proofs answer), so a clause naming the Type both ways is
    // ambiguous and the function keeps no InvalidConstraint_Kd of its own, as a member function and dev; a header Type failed at its
    // generic head and bound again keeps the head's record (a root and a nested function's `S<Q>.Item<i32>`).
    [Theory]
    [InlineData(BothWays + "func g(x: S.Item) -> i32 => 0", "AmbiguousBinding_Kd S.Item")]
    [InlineData(BothWays + "func g() -> i32\n    let x = S.Item.init()\n    return 0", "AmbiguousBinding_Kd S.Item")]
    [InlineData(BothWays + "func g(x: ::S.Item) -> i32 => 0", "AmbiguousBinding_Kd S.Item")]
    [InlineData(BothWays + "func g(x: S.(C).Item) -> i32 => 0", "")]
    [InlineData("struct S\n    public struct Item\n        public init() => ()\nfunc g(x: S.Item) -> i32 => 0\nfunc h() -> i32\n    let y = S.Item.init()\n    return 0", "")]
    [InlineData(
        "contract C\n    associate Item\nstruct P\n    public init() => ()\nopen struct Base\n    public struct Item\n        public init() => ()\n" +
            "struct D : Base\n    Self is C\n    associate C.Item is P\nfunc g(x: D.Item) -> i32 => 0",
        "AmbiguousBinding_Kd D.Item")]
    [InlineData(
        "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct S<T>\n    public struct Item\n        public init() => ()\n" +
            "    Self is C when T is D\n        associate C.Item is P\nfunc g(x: S<i32>.Item) -> i32 => 0\nfunc h() -> i32\n    let y = S<i32>.Item.init()\n    return 0",
        "")]
    [InlineData(
        "contract C\n    associate Item\nenum M\n    A\nstruct S\n    Self is C\n    associate C.Item is M\n    public enum Item\n        A\n" +
            "func g() -> i32\n    let e = S.Item.A\n    return 0",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C\n    associate Elem\nenum M\n    A\nstruct S\n    Self is C\n    associate C.Elem is M\n    public enum Item\n        A\n" +
            "func g() -> i32\n    let e = S.Item.A\n    return 0",
        "")]
    [InlineData(
        "contract C<T>\n    associate Item\ncontract D<T>\nstruct P\n    public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\n" +
            "    public struct Item\n        public init() => ()\nstruct T\n    Self is D<S.Item>",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(BothWays + "contract K<X>\nstruct T\n    Self is K<::S.Item>", "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C\n    associate Elem\nstruct P\n    public init() => ()\nstruct S\n    Self is C\n    associate C.Elem is P\n" +
            "    public struct Item\n        public init() => ()\ncontract K<X>\nstruct T\n    Self is K<::S.Item>",
        "")]
    [InlineData(
        "contract C\n    associate Item\nstruct P\n    public init() => ()\nstruct S\n    Self is C\n    associate C.Item is P\n" +
            "    public struct Item<X>\n        public init() => ()\ncontract K<X>\nstruct T\n    Self is K<S.Item<i32>>",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C\n    associate Elem\nstruct P\n    public init() => ()\nstruct S\n    Self is C\n    associate C.Elem is P\n" +
            "    public struct Item<X>\n        public init() => ()\ncontract K<X>\nstruct T\n    Self is K<S.Item<i32>>",
        "")]
    [InlineData(
        "contract C\n    associate Item\nstruct P\n    public init() => ()\nstruct S\n    Self is C\n" +
            "    associate C.Item is P\n    public struct Item\n        public init() => ()\n" +
            "    public func f(self: ref/Self, x: Self.Item) -> i32 => 0",
        "AmbiguousBinding_Kd Self.Item")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public struct Inner\n" +
            "        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\n" +
            "    public struct Item\n        public init() => ()\n        public struct Inner\n" +
            "            public init() => ()\nfunc g(x: S.Item.Inner) -> i32\n    return 0",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C<T>\n    associate Item\nstruct P\n    public init() => ()\n    public struct Inner\n" +
            "        public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\n" +
            "    public struct Item\n        public init() => ()\n        public struct Inner\n" +
            "            public init() => ()\nfunc g() -> i32\n    let x = S.Item.Inner.init()\n    return 0",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C1\n    associate Item\ncontract C2\n    associate Item\nstruct P\n    public init() => ()\n" +
            "struct S\n    Self is C1\n    Self is C2\n    associate C1.Item is P\n    associate C2.Item is P\n" +
            "    public struct Item\n        public init() => ()\nfunc g(x: S.Item) -> i32\n    return 0",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C<T>\n    associate Item\n    associate Elem\ncontract D<T>\nstruct P\n    public init() => ()\n" +
            "struct S\n    Self is C<i32>\n    associate C<i32>.Item is P\n    associate C<i32>.Elem is P\n" +
            "    public struct Item\n        public init() => ()\nfunc f<U is D<S.Item>>(u: U) -> i32\n" +
            "    return 0",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C<T>\n    associate Item\ncontract D<T>\nstruct P\n    public init() => ()\n" +
            "    public struct Inner\n        public init() => ()\nstruct S\n    Self is C<i32>\n" +
            "    associate C<i32>.Item is P\n    public struct Item\n        public init() => ()\n" +
            "        public struct Inner\n            public init() => ()\nstruct T\n    Self is D<S.Item.Inner>\n" +
            "func f<U is D<S.Item.Inner>>(u: U) -> i32\n    return 0",
        "AmbiguousBinding_Kd S.Item|AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract C\n    associate Item\nopen struct P\n    public init() => ()\nstruct S\n    Self is C\n" +
            "    associate C.Item is P\n    public open struct Item\n        public init() => ()\nstruct T : S.Item\n" +
            "    public init() => ()",
        "AmbiguousBinding_Kd S.Item")] // PLAN G651 a2-2b (SPEC 23.1.2, F's C8 rulings 21 and 26, DECISIONS Q13): the omitted base call has no base to select through (the clause names no Type) and rests; its `InvalidTypeFormation_Kd base` goes
    [InlineData(
        "contract C\n    associate Elem\nopen struct P\n    public init() => ()\nstruct S\n    Self is C\n" +
            "    associate C.Elem is P\n    public open struct Item\n        public init() => ()\nstruct T : S.Item\n" +
            "    public init() => ()",
        "")]
    [InlineData(
        "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct Q\n    Self is D\n" +
            "struct S<T>\n    public struct Item\n        public init() => ()\n    Self is C when T is D\n" +
            "        associate C.Item is P\nfunc g(x: S<Q>.Item) -> i32\n    return 0",
        "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(
        "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct S<T>\n" +
            "    public struct Item\n        public init() => ()\n    Self is C when T is D\n" +
            "        associate C.Item is P\nfunc f<U is D>(x: S<U>.Item) -> i32\n    return 0",
        "AmbiguousBinding_Kd S<U>.Item")]
    [InlineData(Conditional + "struct Q\n    public init() => ()\nfunc g(x: S<Q>.Item) -> i32\n    return 0", "")]
    [InlineData(Conditional + "func f<U is not D>(x: S<U>.Item) -> i32\n    return 0", "")]
    [InlineData("func g() -> Option<S<Q>.Item>\n    return .None\n" + Conditional + "struct Q\n    Self is D", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    Self is D\nstruct H\n    public var f: Option<S<Q>.Item> = .None", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    Self is D\ncontract R\n    func take(self: ref/Self, x: S<Q>.Item) -> i32", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    Self is D\ncontract K<X>\nstruct H\n    Self is K<S<Q>.Item>", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    public init() => ()\ncontract K<X>\nstruct H\n    Self is K<S<Q>.Item>", "")]
    [InlineData(Conditional + "struct Q\n    Self is D\nstruct W<A>\n    Self is D when A is D\nfunc g(x: S<W<Q>>.Item) -> i32\n    return 0", "AmbiguousBinding_Kd S<W<Q>>.Item")]
    [InlineData(Conditional + "struct Q\n    public init() => ()\nstruct W<A>\n    Self is D when A is D\nfunc g(x: S<W<Q>>.Item) -> i32\n    return 0", "")]
    [InlineData(Conditional + "struct H<U is D>\n    public func take(self: ref/Self, x: S<U>.Item) -> i32 => 0", "AmbiguousBinding_Kd S<U>.Item")]
    [InlineData(Conditional + "struct Q\n    Self is D\nfunc g(x: ::S<Q>.Item) -> i32\n    return 0", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    public init() => ()\nfunc g(x: ::S<Q>.Item) -> i32\n    return 0", "")]
    [InlineData(Conditional + "struct Q\n    Self is D\nfunc g() -> i32\n    let v: Option<::S<Q>.Item> = .None\n    return 0", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    Self is D\ncontract K<X>\nstruct H\n    Self is K<::S<Q>.Item>", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    public init() => ()\ncontract K<X>\nstruct H\n    Self is K<::S<Q>.Item>", "")]
    [InlineData(ConditionalGeneric + "struct Q\n    Self is D\nfunc g(x: S<Q>.Item<i32>) -> i32\n    return 0", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(ConditionalGeneric + "struct Q\n    public init() => ()\nfunc g(x: S<Q>.Item<i32>) -> i32\n    return 0", "")]
    [InlineData(ConditionalGeneric + "struct Q\n    Self is D\nfunc g() -> i32\n    func h(x: S<Q>.Item<i32>) -> i32\n        return 0\n    return 0", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(ConditionalGeneric + "struct Q\n    Self is D\nfunc g() -> i32\n    let v: Option<S<Q>.Item<i32>> = .None\n    return 0", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(ConditionalGeneric + "struct Q\n    Self is D\ncontract K<X>\nstruct H\n    Self is K<S<Q>.Item<i32>>", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(ConditionalGeneric + "struct Q\n    public init() => ()\ncontract K<X>\nstruct H\n    Self is K<S<Q>.Item<i32>>", "")]
    [InlineData(Conditional + "struct Q\n    Self is D\ncontract R\n    func take(self: ref/Self) -> S<Q>.Item", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(Conditional + "struct Q\n    public init() => ()\ncontract R\n    func take(self: ref/Self) -> S<Q>.Item", "")]
    [InlineData(Conditional + "        public func f(self: ref/Self, x: S<T>.Item) -> i32 => 0", "AmbiguousBinding_Kd S<T>.Item")]
    [InlineData(Conditional + "        public func f<U is K<S<T>.Item>>(self: ref/Self, u: U) -> i32\n            return 0\ncontract K<X>", "AmbiguousBinding_Kd S<T>.Item")]
    [InlineData(
        "contract C\n    associate Elem\ncontract D\nstruct P\n    public init() => ()\nstruct S<T>\n    public struct Item\n        public init() => ()\n" +
            "    Self is C when T is D\n        associate C.Elem is P\n        public func f(self: ref/Self, x: S<T>.Item) -> i32 => 0",
        "")]
    [InlineData("alias S<Q>.Item\n" + Conditional + "struct Q\n    Self is D", "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData("alias S<Q>.Item\n" + Conditional + "struct Q\n    public init() => ()", "")]
    [InlineData(
        "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct Q\n    Self is D\nstruct S<T, U>\n    public struct Item\n" +
            "        public init() => ()\n    Self is C when T is D, U is D\n        associate C.Item is P\nfunc g(x: S<Q, Q>.Item) -> i32\n    return 0",
        "AmbiguousBinding_Kd S<Q, Q>.Item")]
    [InlineData(
        "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct Q\n    public init() => ()\nstruct S<T, U>\n    public struct Item\n" +
            "        public init() => ()\n    Self is C when T is D, U is D\n        associate C.Item is P\nfunc g(x: S<Q, Q>.Item) -> i32\n    return 0",
        "")]
    [InlineData(
        "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct Q\n    Self is D\nstruct S<T>\n    public enum Item\n        A\n" +
            "    Self is C when T is D\n        associate C.Item is P\nfunc g(x: S<Q>.Item) -> i32\n    return 0",
        "AmbiguousBinding_Kd S<Q>.Item")]
    [InlineData(
        "contract C\n    associate Item\ncontract D\nstruct P\n    public init() => ()\nstruct Q\n    public init() => ()\nstruct S<T>\n    public enum Item\n        A\n" +
            "    Self is C when T is D\n        associate C.Item is P\nfunc g(x: S<Q>.Item) -> i32\n    return 0",
        "")]
    [InlineData(InheritedConformance + "open struct Base\n    Self is C\n    associate C.Item is P\n    public init() => ()\n" + InheritingItem + "struct H\n    Self is K<S.Item>", "AmbiguousBinding_Kd S.Item")]
    [InlineData(InheritedConformance + "open struct Base\n    public init() => ()\n" + InheritingItem + "struct H\n    Self is K<S.Item>", "")]
    [InlineData(InheritedConformance + "open struct Base\n    Self is C\n    associate C.Item is P\n    public init() => ()\n" + InheritingItem + "func f<U is K<S.Item>>(u: U) -> i32\n    return 0", "AmbiguousBinding_Kd S.Item")]
    [InlineData(InheritedConformance + "open struct Base\n    public init() => ()\n" + InheritingItem + "func f<U is K<S.Item>>(u: U) -> i32\n    return 0", "")]
    [InlineData(
        "contract D\nstruct Q\n    Self is D\n" + InheritedConformance + "open struct Base<T>\n    public init() => ()\n    Self is C when T is D\n        associate C.Item is P\n" +
            "struct S: Base<Q>\n    public struct Item\n        public init() => ()\n    public init(): base() => ()\nfunc g(x: S.Item) -> i32\n    return 0",
        "AmbiguousBinding_Kd S.Item")]
    [InlineData(
        "contract D\nstruct Q\n    public init() => ()\n" + InheritedConformance + "open struct Base<T>\n    public init() => ()\n    Self is C when T is D\n        associate C.Item is P\n" +
            "struct S: Base<Q>\n    public struct Item\n        public init() => ()\n    public init(): base() => ()\nfunc g(x: S.Item) -> i32\n    return 0",
        "")]
    // PLAN G2588 r2.4 (SPEC 8.3.2, 9.7.3): a Constraint region's premises hold for the whole declaration, so `T is Copy` makes
    // `S<T>` C and `S<T>.Item` names both Items in every order: the clause's 9.7.3 judgment, read while the function's clauses are
    // open, waits until they close (ClausesOpen), before and after the proof gate, in a root, a nested and a member function.
    [InlineData(ConditionalItem + "func f<U is K<S<T>.Item>, T is Copy>(a: ref/T, b: ref/U) -> ()\n    ()", "AmbiguousBinding_Kd S<T>.Item")]
    [InlineData(ConditionalItem + "func f<T is Copy, U is K<S<T>.Item>>(a: ref/T, b: ref/U) -> ()\n    ()", "AmbiguousBinding_Kd S<T>.Item")]
    [InlineData(ConditionalItem + "func g() -> i32\n    func f<U is K<S<T>.Item>, T is Copy>(a: ref/T, b: ref/U) -> ()\n        ()\n    return 0", "AmbiguousBinding_Kd S<T>.Item")]
    [InlineData(ConditionalItem + "func g() -> i32\n    func f<T is Copy, U is K<S<T>.Item>>(a: ref/T, b: ref/U) -> ()\n        ()\n    return 0", "AmbiguousBinding_Kd S<T>.Item")]
    [InlineData(ConditionalItem + "group G9\n    public func f<U is K<S<T>.Item>, T is Copy>(a: ref/T, b: ref/U) -> ()\n        ()", "AmbiguousBinding_Kd S<T>.Item")]
    [InlineData("contract C\n    associate Item\ncontract K<X>\nstruct S<T>\n    public init() => ()\n    Self is C when T is Owned\n        associate C.Item is i32\n    public struct Item\n        public init() => ()\nfunc f<U is K<S<s/N>.Item>, s/N>(a: ref/U) -> ()\n    s is ref or owner\n    ()", "")] // PLAN G3441: the proof over the pair is asked while its clauses are open; it was an internal error.
    [InlineData("contract K\n    associate Item\nstruct S\n    Self is K\n    associate Item is i64\n    public contract Item<V>\ncontract D: S.Item<i32>\ncontract E: ::S.Item<i32>", "")]
    // A nested Contract is ambiguous in the Requirement role alone, `Self is C` without `when` too (9.2): every other position of a Contract has the Contract Reference
    // role, for which an associated Type is not eligible.
    [InlineData(BothContracts + "func f<T is Am.Mark>(t: ref/T) -> i32\n    return 0", "AmbiguousBinding_Kd Am.Mark")]
    [InlineData(BothContracts + "contract N\nstruct W<T>\n    Self is N when T is Am.Mark", "AmbiguousBinding_Kd Am.Mark")]
    [InlineData(BothContracts + "struct W\n    Self is Am.Mark\n    associate X is i32", "AmbiguousBinding_Kd Am.Mark")]
    [InlineData(BothContracts + "contract D: Am.Mark", "")]
    [InlineData(BothContracts + "struct W<T>\n    Self is Am.Mark when T is Copy\n        associate X is i32", "")]
    [InlineData(BothContracts + "contract D: Am.Mark\nfunc f<T is D>(t: Option<T.(Am.Mark).X>) -> i32\n    return 0", "")]
    [InlineData(BothContracts + "func f<T>(t: Option<T.(Am.Mark).X>) -> i32 => 0", "UnprovenConstraint_Kd T.(Am.Mark).X")]
    [InlineData(BothContracts + "contract D: Am.Mark\nstruct W\n    Self is D\n    associate Am.Mark.X is i32", "")]
    [InlineData(BothContracts + "contract D: Am.Mark\n    associate Am.Mark.X is Copy", "")]
    [InlineData(TwoNames + "    public contract Mark\n        func take(self: ref/Self) -> i32\ncontract D: Am.Mark\n    effect Am.Mark.take confined", "")]
    [InlineData(TwoNames + "    public contract Mark\n        associate X{origin a}\ncontract D: Am.Mark\nstruct W\n    Self is D\n    associate Am.Mark.X{origin a} is ref{a}/i32", "")]
    // An associated Type takes no Type arguments (9.7), so a Name with them is the Contract in every role.
    [InlineData(BothContracts + "func f<T is Am.Tag<i32>>(t: ref/T) -> i32\n    return 0", "")]
    [InlineData(BothContracts + "contract N\nstruct W<T>\n    Self is N when T is Am.Tag<i32>", "")]
    [InlineData(BothContracts + "struct W\n    Self is Am.Tag<i32>\n    associate X is i32", "")]
    [InlineData(BothContracts + "contract D: Am.Tag<i32>", "")]
    [InlineData(BothContracts + "contract D: Am.Tag<i32>\nstruct W\n    Self is D\n    associate Am.Tag<i32>.X is i32", "")]
    [InlineData(TwoNames + "    public contract Tag<V>\n        func take(self: ref/Self) -> i32\ncontract D: Am.Tag<i32>\n    effect Am.Tag<i32>.take confined", "")]
    public void ANestedTypeNamedBothWaysIsAmbiguous(string source, string records)
    {
        var c = CompilationTestHelper.Parse(source);
        for (var bind = 0; bind < 2; bind++)
        {
            Assert.Equal(records.Length == 0, c.Bind().IsComplete);
            Assert.Equal(records, Records(c));
        }
    }

    // PLAN G701 (SPEC 6.1.5, 8.4, 9.1, 9.2, 9.7): what a written `Self` selects is decided where names resolve. A Contract's `Self` is
    // its Self Type parameter, the conforming-Type binder, so it is no Contract reference at a projection's Contract, a parent or a
    // requirement; a struct's or enum's is the declared Type with all its bindings; and `Self` has no Type parameters, so 9.7's filter
    // leaves none for a `Self` written with Type arguments (the declaration's own included): the mismatch record of `T<i32>`,
    // InvalidTypeFormation_Kd (R7-N1 f-2, F's ruling N1-2: BU-150's Unresolved record superseded). It is no generic parameter either: a
    // function requirement's clauses take subjects rooted in its generic parameters (8.4.2). Each invalid row has a valid counterpart.
    [Theory]
    [InlineData("contract C\n    associate E\n    func get(self: ref/Self) -> Self.(Self).E", "UnresolvedBinding_Kd")]
    [InlineData("contract C\n    associate E\n    func get(self: ref/Self) -> Self.(C).E", "")]
    [InlineData("contract B\n    associate E\ncontract C: B\n    func get(self: ref/Self) -> Self.(Self).E", "UnresolvedBinding_Kd")]
    [InlineData("contract B\n    associate E\ncontract C: B\n    func get(self: ref/Self) -> Self.(B).E", "")]
    [InlineData("struct S\n    contract C\n        associate E\n        func get(self: ref/Self) -> Self.(Self).E", "UnresolvedBinding_Kd")]
    [InlineData("struct S\n    contract C\n        associate E\n        func get(self: ref/Self) -> Self.(C).E", "")]
    [InlineData("contract C\n    associate E\n    func get<U is C>(self: ref/Self, u: U)\n        U.(Self).E is i32", "UnresolvedBinding_Kd")] // G507: the clause rests on its failed subject (SPEC 23.1.2)
    [InlineData("contract C\n    associate E\n    func get<U is C>(self: ref/Self, u: U)\n        U.(C).E is i32", "")]
    [InlineData("contract C: Self\n    func get(self: ref/Self) -> i32", "UnresolvedBinding_Kd")] // The parent's Contract Reference role selects no `Self` (SPEC 9.2, 9.5): the resolver's miss at `Self` (PLAN G1207), the Contract's own record at `contract`
    [InlineData("contract B\ncontract A\n    func f(self: ref/Self)\n        Self is B", "InvalidConstraint_Kd")]
    [InlineData("contract A\n    func f(self: ref/Self)\n        Self is Copy", "InvalidConstraint_Kd")]
    [InlineData("contract A\n    func f(self: ref/Self)\n        Self is Self", "InvalidConstraint_Kd")]
    [InlineData("contract A\n    associate E\n    func f<U is Self.E>(self: ref/Self, u: U)", "")]
    [InlineData("contract A\n    Self is Copy\nstruct S\n    Self is Copy\n    Self is A\n    public var n: i32 = 0", "InvalidConstraint_Kd")] // The Contract's clause (SPEC 8.7.1; R7-M736).
    [InlineData("contract A: Copy\nstruct S\n    Self is Copy\n    Self is A\n    public var n: i32 = 0", "")]
    [InlineData("contract Put<X>\n    func put<U is Self<i32>>(self: uniq/Self, u: U)", "InvalidTypeFormation_Kd")]
    [InlineData("contract Put<X>\n    func put<U is Self<X>>(self: uniq/Self, u: U)", "InvalidTypeFormation_Kd")]
    [InlineData("contract Put<X>\n    func put<U is Self>(self: uniq/Self, u: U)", "")]
    [InlineData("contract K<X>\n    associate E\n    func get(self: ref/Self) -> Self.(Self<X>).E", "UnresolvedBinding_Kd")]
    [InlineData("contract K<X>\n    associate E\n    func get(self: ref/Self) -> Self.(K<X>).E", "")]
    [InlineData("contract K<X>\n    func take(self: ref/Self, v: Self<X>)", "InvalidTypeFormation_Kd")]
    [InlineData("contract K<X>\n    func take(self: ref/Self, v: Self)", "")]
    [InlineData("struct S\n    public func take(self: ref/Self, v: Self<i32>) => ()", "InvalidTypeFormation_Kd")]
    [InlineData("struct Box<T>\n    public func take(self: ref/Self, v: Self<i32>) => ()", "InvalidTypeFormation_Kd")]
    [InlineData("struct Box<T>\n    public func take(self: ref/Self, v: Self<T>) => ()", "InvalidTypeFormation_Kd")]
    [InlineData("struct Box<T>\n    public func take(self: ref/Self, v: Option<Self<i32>>) => ()", "InvalidTypeFormation_Kd")]
    [InlineData("struct Box<T>\n    public func take(self: ref/Self, v: Option<Self>) => ()", "")]
    [InlineData("struct Box<T>\n    public func take<U is Self<i32>>(self: ref/Self, u: U)\n        return", "InvalidTypeFormation_Kd")]
    [InlineData("struct Box<T>\n    public func take<U is Self>(self: ref/Self, u: U)\n        return", "")]
    [InlineData("enum E<T>\n    A(T)\n    B\n    public func take(self: ref/Self, v: Self<i32>) => ()", "InvalidTypeFormation_Kd")]
    [InlineData("enum E<T>\n    A(T)\n    B\n    public func take(self: ref/Self, v: Self) => ()", "")]
    // R7-N1 f-2 (F's ruling N1-8): a Case reference qualified by Self names the enum's Case, as `E.A` does (SPEC 6.1.5, 6.5.2, 9.1);
    // the Pattern form `Self.A(let n)` (F.10.3) does not parse yet (the parser's CaseReference reads a Name first: an open issue).
    [InlineData("enum E\n    A(i32)\n    B\n    public func make() -> Self => Self.A(1)", "")]
    [InlineData("enum E<T>\n    A(T)\n    B\n    public func make(t: T) -> Self => Self.A(t@move)", "")]
    public void SelfSelectsItsContextsType(string source, string codes)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.Equal(codes.Length == 0, c.Bind().IsComplete);
        Assert.Equal(codes, string.Join(" ", c.Binding.Issues.Select(static x => x.Code.ToString()).Distinct().Order()));
    }

    // The published lookup is written once: an equal publication (a path's walk evaluating the qualifier again) stands, and a
    // disagreeing one is a broken contract (InternalInvariant), never a silent re-row.
    [Fact]
    public void ADisagreeingPublicationIsABrokenContract()
    {
        var (binding, qualifier, published, selected) = PublishedQualifier();
        var publish = typeof(Binding).GetMethod("PublishUse", BindingFlags.NonPublic | BindingFlags.Instance)!;
        publish.Invoke(binding, [qualifier, published, selected, qualifier, null]);
        var thrown = Assert.Throws<TargetInvocationException>(() => publish.Invoke(binding, [qualifier, PathEnd.Unresolved, selected, qualifier, null]));
        Assert.Contains("InternalInvariant", Assert.IsType<InvalidOperationException>(thrown.InnerException).Message);
    }

    // A selected use's selection is its Symbols entry, written once: an equal write stands, and another meaning written over it (a
    // republication's other selection or a binder's) is a broken contract.
    [Fact]
    public void ASelectedUsesSymbolIsWrittenOnce()
    {
        var (binding, qualifier, published, selected) = PublishedQualifier();
        HirTables.WriteSymbol(qualifier, selected);
        Assert.Contains("InternalInvariant", Assert.Throws<InvalidOperationException>(() => HirTables.WriteSymbol(qualifier, null)).Message);
        var publish = typeof(Binding).GetMethod("PublishUse", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var thrown = Assert.Throws<TargetInvocationException>(() => publish.Invoke(binding, [qualifier, published, null, qualifier, null]));
        Assert.Contains("InternalInvariant", Assert.IsType<InvalidOperationException>(thrown.InnerException).Message);
        Assert.Same(selected, HirTables.Symbol(qualifier));
    }

    // A bound Contract qualifier (SPEC 8.6.1, 9.7.1): at each level its Symbols entry is the name's selection, the declaration, and its
    // Type is the bound reference its Type arguments form, which a reader takes the reference from (ContractReferenceOf).
    // PLAN G704 (SPEC 3.1.3, 22.1, 9.5, 18.2.1): `Never` is a Kimi declaration, so a Type position names it by ordinary lookup: a nearer
    // declaration shadows it (dev: the intrinsic won), `Kimi.Never` (stage 4) and `::Kimi.Never` name the declaration (dev:
    // UnresolvedBinding_Kd), `::Kimi` stays unshadowed where `Kimi` is, and an opening alias may open it. Invalid twins follow, each rejected by
    // its own rule; 3.8's Never fitting is why only the struct-to-Never direction is one.
    [Theory]
    [InlineData("struct Never\n    public var v: i32\nfunc h(a: ref/Never) -> i32 => a.v", "clean")]
    [InlineData("group G\n    struct Never\n        public var v: i32\n    func h(a: ref/Never) -> i32 => a.v", "clean")]
    [InlineData("func h(a: ::Kimi.Never) -> () => ()\nfunc g() -> ::Kimi.Never => $abort(\"x\")", "clean")]
    [InlineData("func h(a: Kimi.Never) -> () => ()", "clean")]
    [InlineData("group G\n    struct Kimi\n        var v: i32\n    func h(a: ::Kimi.Never) -> () => ()", "clean")]
    [InlineData("struct Never\n    public var v: i32\nfunc g() -> ::Kimi.Never => $abort(\"x\")\nfunc h(a: ref/Never) -> i32 => a.v", "clean")]
    [InlineData("func g(a: Never) -> () => ()\nfunc h(a: ::Kimi.Never) -> () => g(a@move)", "clean")]
    [InlineData("alias Kimi.Never\nfunc f() -> () => ()", "clean")]
    [InlineData("alias N = Kimi.Never\nfunc f() -> N => $abort(\"x\")", "clean")]
    [InlineData("struct Never\n    public var v: i32\nfunc g(a: ::Kimi.Never) -> () => ()\nfunc h(a: Never) -> () => g(a@move)", "1*NoApplicableOverload_Kd")]
    [InlineData("group G\n    struct Kimi\n        var v: i32\n    func h(a: Kimi.Never) -> () => ()", "1*UnresolvedBinding_Kd")]
    [InlineData("func h(a: ref/::Kimi.Never) -> i32 => a.v", "1*UnresolvedBinding_Kd")]
    [InlineData("func use() -> ()\n    let a = Never()\n    ()", "1*UnresolvedBinding_Kd")]
    [InlineData("func h(a: Never<i32>) -> () => ()", "1*InvalidTypeFormation_Kd")]
    public void NeverIsAKimiDeclarationFoundByOrdinaryLookup(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    [Fact]
    public void ABoundContractQualifiersReferenceIsItsType()
    {
        var c = CompilationTestHelper.Parse("contract C<E>\n    associate Item\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is i32\n");
        Assert.True(c.Bind().IsComplete);
        var declaration = HirTables.Symbol(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ContractKoto>().First());
        var qualifier = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single().Left;
        Assert.All([qualifier, KotoTree.Walk(qualifier).OfType<GenericsKoto>().Single()], level =>
        {
            Assert.Same(declaration, HirTables.Symbol(level));
            var type = Assert.IsType<BoundType>(HirTables.TypeOf(level));
            Assert.Equal((BoundTypeKind.Constructed, declaration), (type.Kind, type.Symbol));
            Assert.Equal("i32", Assert.Single(type.Components).Name);
        });

        // No node's Symbols entry is a bound reference (HirTables.WriteSymbol, the column's one writer): writing one is a broken contract.
        var bound = typeof(Binding).GetMethod("BoundContractReference", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(c.Binding, [HirTables.TypeOf(qualifier)]);
        Assert.Contains("InternalInvariant", Assert.Throws<InvalidOperationException>(() => HirTables.WriteSymbol(qualifier.Parent!, Assert.IsType<BindingSymbol>(bound))).Message);
    }

    // SPEC 9.4, 9.4.1, 23.3 (R7-E2 E2-4b): an inaccessible member at a use is located at the use and relates the declaration whose
    // accessibility does not cover it (RecordAccess): a selected private Field (u1: one related line, as the member-access arm gave, and no
    // fallback miss beside it, m2), a private nested Type at a Type path (u2) and as the qualifier that explains its member's miss (u6, the
    // member resting on it), both fact-less before, and a hidden base member (u3, as before). The twins are valid.
    [Theory]
    [InlineData("struct S\n    var h: i32 = 0\n    public init() => ()\nfunc f(s: ref/S) -> i32 => s.h\n", "InaccessibleBinding_Kd 4:28 s.h, inaccessible declaration 'h'")] // u1, m2
    [InlineData("struct S\n    public var h: i32 = 0\n    public init() => ()\nfunc f(s: ref/S) -> i32 => s.h\n", "")] // u1t
    [InlineData("group G\n    struct N\nfunc f(n: ref/G.N) -> () => ()\n", "InaccessibleBinding_Kd 3:15 G.N, inaccessible declaration 'N'")] // u2
    [InlineData("group G\n    struct N\nfunc f(n: ref/::G.N) -> () => ()\n", "InaccessibleBinding_Kd 3:17 G.N, inaccessible declaration 'N'")] // As u2, from the root.
    [InlineData("group G\n    public struct N\nfunc f(n: ref/G.N) -> () => ()\n", "")] // u2t
    [InlineData("group G\n    struct N\n        public struct M\nfunc f(m: ref/G.N.M) -> () => ()\n", "InaccessibleBinding_Kd 4:15 G.N, inaccessible declaration 'N'")] // u6
    [InlineData("group G\n    public struct N\n        public struct M\nfunc f(m: ref/G.N.M) -> () => ()\n", "")] // u6t
    [InlineData("open struct B\n    private func g(self: ref/Self) -> i32 => 0\n    public init() => ()\nstruct D: B\n    public init(): base() => ()\n    func f(self: ref/Self) -> i32 => base.g()\n", "InaccessibleBinding_Kd 6:38 base.g, inaccessible declaration 'g'")] // u3
    public void AnInaccessibleMemberAtAUseRelatesItsDeclaration(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));

    // SPEC 6.3.2, 9.4.3, 23.1.2 (PLAN G4444): a construction and a base call select among the constructors that they may access; where there is none,
    // it is the access record that a function in that place gives (f1, f2), beside what an argument records, whatever the arguments are. Where one
    // is accessible, the others are no part of the call's group before it (m1 and its function m2).
    [Theory]
    [InlineData(ClosedInit + "func f() -> i32 => Held.init(1).n\n", "InaccessibleBinding_Kd 5:20 Held.init, inaccessible declaration 'init'")]
    [InlineData(ClosedInit + "func f() -> i32 => Held.make(1)\n", "InaccessibleBinding_Kd 5:20 Held.make, inaccessible declaration 'make'")] // f1
    [InlineData(ClosedInit + "func f() -> i32 => Held.init(missing).n\n", "InaccessibleBinding_Kd 5:20 Held.init, inaccessible declaration 'init'|UnresolvedBinding_Kd 5:30 missing")]
    [InlineData(ClosedInit + "func f() -> i32 => Held.make(missing)\n", "InaccessibleBinding_Kd 5:20 Held.make, inaccessible declaration 'make'|UnresolvedBinding_Kd 5:30 missing")] // f2
    [InlineData(ClosedInit + "func f(x: i32 = Held.init(1).n) -> i32 => x\n", "InaccessibleBinding_Kd 5:17 Held.init, inaccessible declaration 'init'")]
    [InlineData(ClosedInit + "alias Kept = Held\nfunc f() -> i32 => Kept.init(1).n\n", "InaccessibleBinding_Kd 6:20 Kept.init, inaccessible declaration 'init'")]
    [InlineData(ClosedInit + "func f<T is Held>() -> i32 => T.init(1).n\n", "InaccessibleBinding_Kd 5:31 T.init, inaccessible declaration 'init'")]
    [InlineData("struct Box<A, B>\n    init(a: A, b: B) => ()\nfunc f<K>(a: K, b: K) -> Box<K, K> => Box.init(a@move, b@move)\n", "InaccessibleBinding_Kd 3:39 Box.init, inaccessible declaration 'init'")]
    [InlineData("struct Box<A, B>\n    init(a: A, b: B) => ()\n    public func f<K>(a: K, b: K) -> Box<K, K> => Box<K, K>.init(a@move, b@move)\n    public struct In\n        public func g() -> Box<i32, i32> => Box<i32, i32>.init(1, 2)\n", "")]
    [InlineData("open struct Base\n    protected init() => ()\nfunc outside() -> Base => Base.init()\n", "InaccessibleBinding_Kd 3:27 Base.init, inaccessible declaration 'init'")] // SPEC 9.4.3's example
    [InlineData("open struct Base\n    protected init() => ()\nstruct Left: Base\n    public init(): base() => ()\n    public func make() -> Base => Base.init()\n", "")] // its valid part
    [InlineData("open struct Base\n    init(n: i32) => ()\nstruct Left: Base\n    public init(): base(missing) => ()\n", "InaccessibleBinding_Kd 4:20 base, inaccessible declaration 'init'|UnresolvedBinding_Kd 4:25 missing")]
    [InlineData("open struct Base\n    init(n: i32) => ()\n    protected init() => ()\nstruct Left: Base\n    public init(): base() => ()\n", "")]
    [InlineData("struct Held\n    public init(b: bool) => ()\n    init(n: i32) => ()\nfunc f() => Held.init(1)\n", "NoApplicableOverload_Kd 4:13 Held.init(1), init")] // m1
    [InlineData("struct Held\n    public func make(b: bool) => ()\n    func make(n: i32) => ()\nfunc f() => Held.make(1)\n", "NoApplicableOverload_Kd 4:13 Held.make(1), make")] // m2
    public void AConstructorIsSelectedAmongTheAccessibleOnes(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));

    // An inaccessible member's record rebinds without allocating, a construction's and a base call's too: RecordAccess's facts are a stack span
    // (R7-E2 E2-4b).
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("struct S\n    var h: i32 = 0\n    public init() => ()\nfunc f(s: ref/S) -> i32 => s.h")]
    [InlineData(ClosedInit + "func f() -> i32 => Held.init(1).n")]
    [InlineData("open struct Base\n    init() => ()\nstruct Left: Base\n    public init() => ()")]
    public void AnInaccessibleMemberRebindsWithoutAllocation(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.False(c.Binding.Result.IsComplete);
    }

    private static (Binding Binding, Koto Qualifier, PathEnd Published, BindingSymbol Selected) PublishedQualifier()
    {
        var c = CompilationTestHelper.Parse("struct N\n    public struct Inner\nfunc f(v: N.Inner) -> i32 => 0");
        Assert.True(c.Bind().IsComplete);
        var qualifier = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single().Left;
        var published = HirTables.LookupOf(qualifier);
        Assert.Equal(PathEnd.Selected, published);
        return (c.Binding, qualifier, published, Assert.IsType<BindingSymbol>(HirTables.Symbol(qualifier)));
    }

    // The access `….A` of a bound program and each node of it with its published lookup, selection and Type.
    private static (MemberAccessKoto Access, List<(string Node, PathEnd Lookup, string Symbol, string? Type)> Facts) LeftFacts(string source)
    {
        var c = CompilationTestHelper.Parse(source);
        Assert.True(c.Bind().IsComplete);
        var access = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single(static x => x.Right is IdentifierNameKoto { IdentifierName: "A" });
        return (access, [.. KotoTree.Walk(access).Select(static n => (n.ToString(), HirTables.LookupOf(n), $"{HirTables.Symbol(n)?.Kind} {HirTables.Symbol(n)?.Name}", HirTables.TypeOf(n)?.ToString()))]);
    }

    private static string Records(Compilation c) => string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal));
}
