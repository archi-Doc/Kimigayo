// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC F.3, 3.3, 5: the raw pointer Semantics is spelled raw; unsafe marks only the places where a promise is made. A raw layer may
// state an Origin (SPEC 5.7).
public class RawPointerSyntaxTest
{
    // A view whose slot a shared Loan keeps (requirement `ref`), and a struct whose slot keeps no Loan (Phantom).
    internal const string KeptView = "struct View {source}\n    internal let r: ref/i32 during source\n    public init(r: ref/i32 during source) => self.r = r\n";

    // A pair-parameterized struct (SPEC 8.1.1) and its Type-slot counterpart.
    internal const string PairHolder = "struct Holder<s/T>\n    public var value: s/T\n    public init(v: s/T) => self.value = v@move\n";

    internal const string SlotLocal = "struct Local<T>\n    public var value: T\n    public init(v: T) => self.value = v@move\n";

    // A pair function's and a Type slot's identities, an enum over a pair, and a function whose annotation binds a pair's outer Origin.
    private const string Identities = "func id<s/T>(v: s/T) -> s/T => v@move\nfunc idt<T>(v: T) -> T => v@move\n";

    private const string PairChoice = "enum Choice<s/T>\n    First(s/T)\n    Second(i32)\n";

    private const string Annotated = "func ann<s/T>(v: s/T during b, w: ref/i32 during b) -> s/T during b\n    s is ref or raw\n    return v\n";

    private const string PhantomW = "struct W {s}\n    public let n: i32\n    public init() => self.n = 0\n";

    // A struct whose slot an exclusive borrow keeps, with a raw Field stating it.
    private const string RetainedU = "struct U {s}\n    internal let r: uniq/i32 during s\n    internal let at: raw/i32 during s\n";

    [Fact]
    public void UnsafeIsNoSemanticsName()
    {
        Assert.True(SemanticsMaskHelper.TryParse("raw", out SemanticsKind raw));
        Assert.Equal(SemanticsKind.Raw, raw);
        Assert.False(SemanticsMaskHelper.TryParse("unsafe", out SemanticsKind _));
        Assert.Equal("raw", SemanticsKind.Raw.ToText());
    }

    // raw is reserved only in Semantics positions and after '@'; elsewhere it is an ordinary Name.
    [Fact]
    public void RawIsAnOrdinaryNameElsewhere()
    {
        var c = MinimalEmissionTest.Analyze("struct Sample\n    public let raw: i32\n    public init(raw: i32) => self.raw = raw\n" +
            "func read(pointer: raw/i32) -> raw/i32 => pointer\npublic func main()\n    let raw = Sample.init(raw: 1)\n    let total = raw.raw + 1\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void TheOldSpellingIsNoSemantics()
    {
        var c = MinimalEmissionTest.Analyze("func read(pointer: unsafe/i32) -> () => ()\npublic func main() => ()\n");
        Assert.False(c.Binding.Result.IsComplete);
    }

    // SPEC 5.7, 3.3.2, 13.5.1 (DECISIONS BU-24): a raw layer states an Origin wherever a Type is written, also inside a Type argument or
    // a pointee, and a grouped adaptation target states its outer raw layer's (the claim, valid in an unsafe context).
    [Theory]
    [InlineData("func f(b: ref/i32, p: raw/i32 during b) => ()")]
    [InlineData("func f(b: ref/i32, p: raw/i32 during b) -> raw/i32 during b => p")]
    [InlineData("struct View {source}\n    let value: ref/i32 during source\n    let at: raw/i32 during source")]
    [InlineData("struct Buffer\n    let data: raw/i32 during self")]
    [InlineData("enum Cell\n    Some(raw/i32 during self)\n    None")]
    [InlineData("func f(b: ref/i32, p: Option<raw/i32 during b>) => ()")]
    [InlineData("func f(b: ref/i32, p: raw/(raw/i32 during b)) => ()")]
    [InlineData("func f(p: raw/i32) -> raw/i32 during static\n    unsafe => return p@(raw/i32 during static)")]
    [InlineData("func f<T>(x: T)\n    T is raw/i32 during static\n    ()")]
    public void AWrittenRawOriginIsStated(string declarations)
        => Assert.Empty(Records(declarations));

    // SPEC 5.7 (D17, D18): `during` on a raw layer writes one atom of a borrow: never a meet, a name no borrow, slot or static carries,
    // or `self` outside a raw layer of inline storage; a signature's name is never introduced by a raw layer (bu19).
    [Theory]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw/i32 during (a and b)) => ()", "InvalidOriginBinding_Kd: raw/i32 during (a and b)")]
    [InlineData("func f(x: i32, p: raw/i32 during x) => ()", "InvalidOriginBinding_Kd: x")]
    [InlineData("func f<T>(p: raw/T during d) => ()", "MissingOriginBinding_Kd: d")]
    [InlineData("struct S\n    let p: Option<raw/i32 during self>", "InvalidOriginBinding_Kd: raw/i32 during self")]
    [InlineData("struct S\n    let p: raw/(raw/i32 during self)", "InvalidOriginBinding_Kd: raw/i32 during self")]
    public void ARawOriginIsOneAtomOfABorrow(string declarations, string record)
        => Assert.Equal([record], Records(declarations));

    // SPEC 5.7 (DECISIONS BU-24): a written raw Origin that belongs to no borrow is rejected at its annotation, once, after the last
    // requirement fixed point: a Phantom slot and an atom no borrow holds (bound only by a slot that keeps no Loan). Holding the Type
    // inline, a dereference and a call substituting it add no record.
    [Theory]
    [InlineData(
        "struct W<T> {s}\n    internal let at: raw/T during s\nstruct X<T> {a}\n    internal let w: W<T> during a\nfunc use(x: ref/X<i32>) -> raw/i32 => x.w.at",
        "InvalidOriginBinding_Kd: raw/T during s")]
    [InlineData(
        "struct V {s}\n    internal let n: i32\nfunc h(v: V during a, p: raw/i32 during a) -> raw/i32 during a => p\nfunc k(v: V during b, q: raw/i32 during b) -> raw/i32 => h(v@move, q)",
        "InvalidOriginBinding_Kd: raw/i32 during a | InvalidOriginBinding_Kd: raw/i32 during a | InvalidOriginBinding_Kd: raw/i32 during b")]
    public void ARejectedRawOriginHasOneRecord(string declarations, string records)
        => Assert.Equal(records, string.Join(" | ", Records(declarations)));

    // SPEC 5.7 Origins (DECISIONS BU-24, the delta review's D1, the re-read's R2 (a)): a Phantom slot a raw layer states, also through
    // a written projection, is one record in every position: a body annotation, a body Type argument (a pair's too, judged as written
    // though the slot binds it unstated, DECISIONS BU-34), a closure parameter and a declaration, its explicit slot argument
    // (`w: ref/(W during o)`) included.
    [Theory]
    [InlineData(PhantomW + "func h<o>(a: ref/i32 during o, w: ref/(W during o), p: raw/i32 during w.s) => ()", "InvalidOriginBinding_Kd: raw/i32 during w.s")]
    [InlineData(PhantomW + "func f(v: ref/W)\n    let q: raw/i32 during v.s = null\n    unsafe => *q = 1", "InvalidOriginBinding_Kd: raw/i32 during v.s")]
    [InlineData(PhantomW + "func f(v: ref/W)\n    let q: raw/i32 during v.s = null\n    unsafe => q[0] = 2", "InvalidOriginBinding_Kd: raw/i32 during v.s")]
    [InlineData(PhantomW + "func f(v: ref/W)\n    let q: raw/i32 during v.s = null\n    let r = (q, 1)\n    unsafe => *r.0 = 1", "InvalidOriginBinding_Kd: raw/i32 during v.s")]
    [InlineData(PhantomW + "struct Box<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc f(w: ref/W)\n    var b = Box<raw/i32 during w.s>.init(null)\n    unsafe => *b.v = 1", "InvalidOriginBinding_Kd: raw/i32 during w.s")]
    [InlineData(PhantomW + PairHolder + "func f(w: ref/W)\n    var b = Holder<raw/i32 during w.s>.init(v: null)\n    unsafe => *b.value = 1", "InvalidOriginBinding_Kd: raw/i32 during w.s")]
    [InlineData(PhantomW + "func f(w: ref/W)\n    let g = func (l: ref/W, p: raw/i32 during l.s)\n        unsafe => *p = 1", "InvalidOriginBinding_Kd: raw/i32 during l.s")]
    public void APhantomRawOriginIsOneRecordInEveryPosition(string declarations, string record)
        => Assert.Equal([record], Records(declarations));

    // SPEC 5.7, 15.3.5 (DECISIONS BU-44): a projected slot is Phantom in the case its input's Type selects: `Holder<i32>`'s owner case
    // stores no borrow, `Holder<uniq/i32 during r>`'s uniq case does; a Type parameter argument selects no case, so beside its
    // UnprovenConstraint_Kd neither Phantom nor kept is claimed, whatever the binder admits.
    [Theory]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func f(h: ref/Holder<i32>, p: raw/i32 during h.a) => ()", "InvalidOriginBinding_Kd: raw/i32 during h.a")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func f(r: uniq/i32, h: ref/Holder<uniq/i32 during r>, p: raw/i32 during h.a) => ()", null)]
    [InlineData(
        "struct Holder<s/T> {a}\n    s is owner or ref or uniq\n    public let item: s/T during a\nfunc f<U>(h: ref/Holder<U>, p: raw/i32 during h.a) => ()",
        "UnprovenConstraint_Kd: Holder<U>")]
    [InlineData(PairAnnotationBindingTest.HolderRefUniq + "func f<U>(h: ref/Holder<U>, p: raw/i32 during h.a) => ()", "UnprovenConstraint_Kd: Holder<U>")]
    public void AProjectedSlotIsPhantomInTheInstancesCase(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // SPEC 5.7 (Authority, Origins; DECISIONS BU-24, the owner's 「静的な権限判定をやめる (推奨)」): a written raw Origin is the atom
    // its name binds, whatever position it is written in, and no access through it is a compile-time error, so the forms that had a step
    // the representation could not express (the re-read's R1, a fault: an exclusive borrow outside the binder of a shared-only atom)
    // and those whose verdict depended on the position (R2 (b)-(d), the delta review's D2), N1-N4 of reading 1 and the owner's examples
    // are valid with no record; a universal bound to a Slice input belongs to it (SPEC 5.7 Origins), and a pair input admitting only
    // borrows of mixed modes is a member like any borrow (U1 keeps only the non-borrow case).
    [Theory]
    [InlineData(KeptView + "func f(v: ref/View, x: uniq/i32 during v.source)\n    let q: raw/i32 during x = null")]
    [InlineData("struct V2 {source}\n    internal let r: ref/i32 during source\n    public func m(x: uniq/i32 during source)\n        let q: raw/i32 during x = null")]
    [InlineData(KeptView + "func f(v: ref/View, x: uniq/i32 during v.source)\n    let g = func (p: raw/i32 during x)\n        unsafe => *p = 1")]
    [InlineData(RetainedU + "func f<o>(a: ref/i32 during o)\n    let g = func (l: ref/(U during o), p: raw/i32 during l.s) => ()")]
    [InlineData(RetainedU + "func f<o>(a: ref/i32 during o)\n    let g = func (l: ref/(U during o)) -> raw/i32 during l.s => null")]
    [InlineData(KeptView + "func h<o>(a: uniq/i32 during o, v: ref/(View during o), p: raw/i32 during v.source)\n    unsafe => *p = 1")]
    [InlineData(KeptView + "func f<o>(a: uniq/i32 during o)\n    let g = func (v: ref/(View during o), p: raw/i32 during v.source)\n        unsafe => *p = 1")]
    [InlineData(KeptView + "func h<o>(a: uniq/i32 during o, v: ref/(View during o))\n    let q: raw/i32 during v.source = null\n    unsafe => *q = 1")]
    [InlineData(KeptView + "func h(l: ref/View, x: uniq/i32 during l.source, p: raw/i32 during x)\n    unsafe => *p = 1")]
    [InlineData(KeptView + "func h(l: ref/View, x: uniq/i32 during l.source)\n    unsafe => *(x@follow@raw) = 1")]
    [InlineData(KeptView + "func f()\n    let g = func (l: ref/View, x: uniq/i32 during l.source, p: raw/i32 during l.source)\n        unsafe => *p = 1")]
    [InlineData(RetainedU + "func outer<q>(a: ref/i32 during q)\n    let g = func (l: ref/(U during q))\n        unsafe => *l.at = 1")]
    [InlineData(RetainedU + "func h<q>(a: ref/i32 during q, l: ref/(U during q))\n    unsafe => *l.at = 1")]
    [InlineData(RetainedU + "func outer(a: ref/i32 during q)\n    func inner(l: ref/(U during q))\n        unsafe => *l.at = 1")]
    [InlineData("struct V2 {source}\n    internal let r: ref/i32 during source\n    public func m(x: uniq/i32 during source)\n        unsafe => *(x@follow@raw) = 1")]
    [InlineData(KeptView + "func f(v: ref/View, x: uniq/i32 during v.source)\n    unsafe => *(x@follow@raw) = 1")]
    [InlineData("func f<o>(a: ref/i32 during o)\n    let g = func (y: uniq/i32 during o, p: raw/i32 during y) => ()")]
    [InlineData("func f(a: ref/i32 during o, q: raw/i32 during static)\n    unsafe\n        let z: uniq/i32 during o = (*q)@uniq\n        let p: raw/i32 during z = null\n        *(z@follow@raw) = 1")]
    [InlineData("func pick(x: ref/i32 during q, y: uniq/i32 during q) -> ref/i32 during q => x\nfunc f(a: ref/i32 during o, b: uniq/i32 during o)\n    unsafe => *(pick(a, b)@follow@raw) = 3")]
    [InlineData("func f(a: ref/i32 during o, b: uniq/i32 during o, p: raw/i32 during a)\n    unsafe => *p = 1")]
    [InlineData(KeptView + "func h(l: ref/View, p: raw/i32 during l.source)\n    unsafe => *p = 1")]
    [InlineData(KeptView + "func f()\n    let n = 1\n    let v = View.init(n@ref)\n    let g = func (l: ref/View, p: raw/i32 during l.source)\n        unsafe => *p = 1\n    g(v@ref, v.r@follow@raw)")]
    [InlineData(KeptView + "func f()\n    let n = 1\n    let v = View.init(n@ref)\n    let g = func (l: ref/View) -> raw/i32 during l.source => l.r@follow@raw\n    unsafe => *g(v@ref) = 1")]
    [InlineData("func f(s: Slice<i32> during o, p: raw/i32 during o) => ()")]
    [InlineData("func f<s/T>(x: s/T during a, p: raw/T during a)\n    s is ref or uniq\n    ()")]
    [InlineData("func f<s/T>(x: s/T during a, p: raw/T during a) -> T\n    s is ref or uniq\n    T is Copy\n    unsafe => return *p\nfunc g(r: ref/i32, q: raw/i32 during r) -> i32 => f(r, q)")]
    public void AWrittenRawOriginNeedsNoStep(string declarations)
        => Assert.Empty(Records(declarations));

    // SPEC 5.7, 8.3.4 (U1): a raw layer stating the Origin of a pair input that admits a non-borrow case belongs to no borrow in that case:
    // a located Unsupported_Kd at the annotation.
    [Theory]
    [InlineData("func f<s/T>(x: s/T during a, p: raw/T during a)\n    s is value or ref\n    ()", "Unsupported_Kd: raw/T during a")]
    [InlineData("func f<s/T>(x: s/T during a, p: raw/T during a)\n    s is ref\n    ()", null)]
    public void APairOriginAdmittingANonBorrowCaseIsUnsupported(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // SPEC 5.7, Fits and claims: a raw layer without `during` states an Origin every Origin outlives, so dropping or narrowing an Origin
    // is a fit and stating one is a claim, valid only in an unsafe context; elsewhere it is an Origin relation error (rulings S4), at the
    // value whose unstated Origin does not outlive the stated one. An invariant position relates both ways.
    [Theory]
    [InlineData("func adopt(pointer: raw/i32) -> raw/i32 during static\n    return pointer", "UnsatisfiedOriginRelation_Kd: pointer")]
    [InlineData("func adopt(pointer: raw/i32) -> raw/i32 during static => pointer@(raw/i32 during static)", "UnsatisfiedOriginRelation_Kd: pointer")]
    [InlineData("func f(r: ref/i32, p: raw/i32)\n    let q: raw/i32 during r = p", "UnsatisfiedOriginRelation_Kd: p")]
    [InlineData("func g(b: ref/i32, p: raw/i32 during b) => ()\nfunc f(b: ref/i32, q: raw/i32) => g(b, q)", "UnsatisfiedOriginRelation_Kd: q")]
    [InlineData("func f(r: ref/i32, a: uniq/Array<raw/i32 during r>)\n    let b: uniq/Array<raw/i32> = a", "UnsatisfiedOriginRelation_Kd: a")]
    [InlineData("func g(a: uniq/Array<raw/i32>) => ()\nfunc f(r: ref/i32, a: uniq/Array<raw/i32 during r>) => g(a)", "UnsatisfiedOriginRelation_Kd: a")]
    [InlineData("func f(r: ref/i32, a: raw/i32 during r)\n    var c = a\n    let u: uniq/(raw/i32) = c@uniq", "UnsatisfiedOriginRelation_Kd: c@uniq")]
    public void StatingARawOriginIsAClaim(string declarations, string record)
        => Assert.Equal([record], Records(declarations));

    [Theory]
    [InlineData("func adopt(pointer: raw/i32) -> raw/i32 during static\n    unsafe => return pointer@(raw/i32 during static)")]
    [InlineData("func f(r: ref/i32, p: raw/i32 during r) -> raw/i32 => p")]
    [InlineData("func f(r: ref/i32, p: raw/i32 during r) -> raw/i32 during r => p@(raw/i32 during r)")]
    [InlineData("func f(r: ref/i32) -> raw/i32 during r => null@(raw/i32 during r)")]
    [InlineData("func g(p: raw/i32) => ()\nfunc f(r: ref/i32, p: raw/i32 during r) => g(p)")]
    [InlineData("func f(r: ref/i32, p: raw/i32 during r) -> raw/u8 during r => p@raw/u8")]
    public void DroppingOrKeepingARawOriginIsAFit(string declarations)
        => Assert.Empty(Records(declarations));

    // SPEC 5.7, 15.3.5 (B′ §8 keep-rebuilds): an instance, a closure's inferred result and a Semantics case view keep a raw Origin, so an
    // invariant position still compares it.
    [Theory]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc f(r: ref/i32, p: raw/i32 during r)\n    var q = id(p)\n    let u: uniq/(raw/i32) = q@uniq", "UnsatisfiedOriginRelation_Kd: q@uniq")]
    [InlineData("func f(r: ref/i32, p: raw/i32 during r)\n    let g = func [p] () => p\n    var q = g()\n    let u: uniq/(raw/i32) = q@uniq", "UnsatisfiedOriginRelation_Kd: q@uniq")]
    [InlineData("func f<s/T>(x: s/T, r: ref/i32, p: raw/i32 during r)\n    s is ref or uniq\n    var q = p\n    let u: uniq/(raw/i32) = q@uniq", "UnsatisfiedOriginRelation_Kd: q@uniq")]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc f(r: ref/i32, p: raw/i32 during r)\n    var q = id(p)\n    let u: uniq/(raw/i32 during r) = q@uniq", null)]
    public void InstancesClosuresAndCaseViewsKeepARawOrigin(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // SPEC 8.1.1, 8.1.2, 5.7 (R4-M117 item 4; DECISIONS BU-34): a raw argument fits a pair by dropping its Origin, so the slot binds the
    // unstated pointer and an unstated value fits every position the pair supplies: a constructor, a Field, a Case payload, an explicit
    // or annotated call, an Item, a Type slot forwarding the pair, a Contract's requirement, an Origin slot's Field and an associated Type;
    // an instance or Item is the same Type with or without the dropped Origin. A Type slot keeps its argument whole, so there the
    // unstated value is a claim.
    [Theory]
    [InlineData(PairHolder + "func f(x: ref/i32, q: raw/i32)\n    let h = Holder<raw/i32 during x>.init(v: q)", null)]
    [InlineData(PairHolder + "func f(q: raw/i32)\n    let h = Holder<raw/i32 during static>.init(v: q)", null)]
    [InlineData(PairHolder + "func f(x: ref/i32, h: Holder<raw/i32>) -> Holder<raw/i32 during x> => h@move", null)]
    [InlineData(PairHolder + "func f(x: ref/i32, q: raw/i32)\n    let k: Holder<raw/i32 during x> = Holder<raw/i32>.init(v: q)", null)]
    [InlineData(PairHolder + "func f(x: ref/i32, h: uniq/Holder<raw/i32 during x>, q: raw/i32)\n    h.value = q", null)]
    [InlineData(PairChoice + "func f(x: ref/i32, q: raw/i32) -> Choice<raw/i32 during x> => .First(q)", null)]
    [InlineData(Identities + "func f(x: ref/i32, q: raw/i32)\n    let r = id<raw/i32 during x>(q)", null)]
    [InlineData(Identities + "func f(x: ref/i32)\n    var g = id<raw/i32 during x>\n    g = id<raw/i32>", null)]
    [InlineData(Identities + "func f(x: ref/i32, q: raw/i32)\n    let g = id<raw/i32 during x>\n    let r = g(q)", null)]
    [InlineData(Annotated + "func g(x: ref/i32, y: ref/i32, q: raw/i32) -> raw/i32\n    return ann<raw/i32 during x>(q, y)", null)]
    [InlineData(PairHolder + "struct Wrap<T>\n    public var h: Holder<T>\n    public init(h: Holder<T>) => self.h = h@move\nfunc f(x: ref/i32, q: raw/i32)\n    let w = Wrap<raw/i32 during x>.init(h: Holder<raw/i32>.init(v: q))", null)]
    [InlineData(PairHolder + SlotLocal + "func f(x: ref/i32, q: raw/i32)\n    let l = Local<Holder<raw/i32 during x>>.init(v: Holder<raw/i32>.init(v: q))", null)]
    [InlineData("contract K<s/T>\n    func get(self: ref/Self) -> s/T\nstruct S\n    Self is K<raw/i32 during static>\n    public func get(self: ref/Self) -> raw/i32 => null", null)]
    [InlineData(PairHolder + "struct Box {a}\n    public var r: ref/i32 during a\n    public var h: Holder<raw/i32 during a>\n    public init(r: ref/i32 during a, q: raw/i32)\n        self.r = r\n        self.h = Holder<raw/i32>.init(v: q)", null)]
    [InlineData(PairHolder + "contract C\n    associate Item\nstruct S\n    Self is C\n    associate C.Item is Holder<raw/i32 during static>\nfunc h(v: Holder<raw/i32>) -> S.(C).Item => v@move", null)]
    [InlineData(SlotLocal + "func f(x: ref/i32, q: raw/i32)\n    let h = Local<raw/i32 during x>.init(v: q)", "UnsatisfiedOriginRelation_Kd: q")]
    [InlineData(Identities + "func f(x: ref/i32)\n    var g = idt<raw/i32 during x>\n    g = idt<raw/i32>", "UnsatisfiedOriginRelation_Kd: idt<raw/i32>")]
    public void APairParameterDropsARawArgumentsOrigin(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // SPEC 8.1.1, 5.7 (DECISIONS BU-34): what a pair slot binds for a raw argument, the unstated pointer, is what each position the pair
    // supplies reads, so returning it as stating the dropped Origin is a claim: an Origin relation error at the value, read through an
    // inferred or explicit call, a Field, an annotated result, a Case payload, nested instances, a Type slot forwarding the pair, an Option
    // of it, an inferred constructor, a binder with another slot, a nested Type, a generic caller, a Function Type parameter given a
    // Function Item (a Closure there is not erased, ErasureAfterSelectionTest's e08), an Origin slot's Field or Case payload and an
    // associated Type. A Type slot keeps the argument's Origin, and a borrow argument's inner layers keep theirs.
    [Theory]
    [InlineData(Identities + "func f(x: ref/i32, p: raw/i32 during x) -> raw/i32 during x => id(p)", "UnsatisfiedOriginRelation_Kd: id(p)")]
    [InlineData(Identities + "func f(x: ref/i32, p: raw/i32 during x) -> raw/i32 during x => id<raw/i32 during x>(p)", "UnsatisfiedOriginRelation_Kd: id<raw/i32 during x>(p)")]
    [InlineData(PairHolder + "func f(x: ref/i32, h: ref/Holder<raw/i32 during x>) -> raw/i32 during x => h.value", "UnsatisfiedOriginRelation_Kd: h.value")]
    [InlineData(Annotated + "func g(x: ref/i32, y: ref/i32, p: raw/i32 during x) -> raw/i32 during x\n    return ann(p, y)", "UnsatisfiedOriginRelation_Kd: ann(p, y)")]
    [InlineData(PairChoice + "func f(x: ref/i32, c: Choice<raw/i32 during x>) -> raw/i32 during x\n    match c@move\n        .First(let v) => return v\n        .Second(_) => return null", "UnsatisfiedOriginRelation_Kd: v")]
    [InlineData(PairHolder + "func f(x: ref/i32, h: ref/Holder<Holder<raw/i32 during x>>) -> raw/i32 during x => h.value.value", "UnsatisfiedOriginRelation_Kd: h.value.value")]
    [InlineData(PairHolder + SlotLocal + "func f(x: ref/i32, h: ref/Local<Holder<raw/i32 during x>>) -> raw/i32 during x => h.value.value", "UnsatisfiedOriginRelation_Kd: h.value.value")]
    [InlineData(PairHolder + "func wrap<T>(v: T) -> Holder<T> => Holder<T>.init(v: v@move)\nfunc f(x: ref/i32, p: raw/i32 during x) -> raw/i32 during x\n    let h = wrap(p)\n    return h.value", "UnsatisfiedOriginRelation_Kd: h.value")]
    [InlineData("func g<s/T>(a: s/T) -> Option<s/T> => .Some(a@move)\nfunc f(x: ref/i32, p: raw/i32 during x) -> Option<raw/i32 during x> => g(p)", "UnsatisfiedOriginRelation_Kd: g(p)")]
    [InlineData(PairHolder + "func f(x: ref/i32) -> raw/i32 during x\n    let h = Holder.init(v: x@follow@raw)\n    return h.value", "UnsatisfiedOriginRelation_Kd: h.value")]
    [InlineData("struct Anchored<s/T, U> {a}\n    s is owner or ref or uniq or raw\n    public var anchor: ref/i32 during a\n    public var value: s/T\n    public var other: s/U during a\nfunc f(x: ref/i32, h: ref/Anchored<raw/i32 during x, i64> during x) -> raw/i32 during x => h.value", "UnsatisfiedOriginRelation_Kd: h.value")]
    [InlineData("struct Outer<s/T>\n    public struct Inner\n        public var v: s/T\nfunc f(x: ref/i32, i: ref/Outer<raw/i32 during x>.Inner) -> raw/i32 during x => i.v", "UnsatisfiedOriginRelation_Kd: i.v")]
    [InlineData(PairHolder + "func g<U>(x: ref/i32, h: ref/Holder<raw/U during x>) -> raw/U during x => h.value", "UnsatisfiedOriginRelation_Kd: h.value")]
    [InlineData("func call<s/T>(v: s/T, f: (s/T) -> s/T) -> s/T => f(v@move)\nfunc same(w: raw/i32) -> raw/i32 => w\nfunc g(x: ref/i32, p: raw/i32 during x) -> raw/i32 during x => call(p, same)", "UnsatisfiedOriginRelation_Kd: call(p, same)")]
    [InlineData(PairHolder + "struct Box {a}\n    public var r: ref/i32 during a\n    public var h: Holder<raw/i32 during a>\nfunc f(x: ref/i32, b: ref/Box during x) -> raw/i32 during x => b.h.value", "UnsatisfiedOriginRelation_Kd: b.h.value")]
    [InlineData(PairHolder + "enum E {a}\n    Some(Holder<raw/i32 during a>, ref/i32 during a)\n    None\nfunc f(x: ref/i32, e: ref/E during x) -> raw/i32 during x\n    match e\n        .Some(let h, _) => return h.value\n        .None => return null", "UnsatisfiedOriginRelation_Kd: h.value")]
    [InlineData(PairHolder + "contract C\n    associate Item\nstruct S\n    Self is C\n    associate C.Item is Holder<raw/i32 during static>\nfunc g(v: ref/S.(C).Item) -> raw/i32 during static => v.value", "UnsatisfiedOriginRelation_Kd: v.value")]
    [InlineData(SlotLocal + "func f(x: ref/i32, h: ref/Local<raw/i32 during x>) -> raw/i32 during x => h.value", null)]
    [InlineData(PairHolder + "func f(x: ref/i32, a: ref/i32, h: ref/Holder<ref/(raw/i32 during x) during a>) -> raw/i32 during x => h.value@follow", null)]
    public void APairBindingStatesNoRawOrigin(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // B′ §8 (design-final §14; DECISIONS BU-24): the census of published raw Origins. In every node's Type (signatures, Field and Case
    // declarations and bodies) and every function's result, a raw layer's Origin is `static`, a shared view or meet of allowed atoms,
    // or an atom whose declaration encloses the node; `self` (Holder) only in a stored shape (a Field or Case declaration, outside any
    // body), which every read replaces; never Unbound or Unstated. So no Inference, callee or local-region atom is published past its
    // body.
    [Theory]
    [InlineData(RawStorageTest.Buffer + "func use()\n    var b = Buffer<i32>.init(capacity: 4)\n    b.push(1)\n    let v = b.view()\n    let s = v.get(0)@follow + b.get(0)@follow")]
    [InlineData(RawStorageTest.Block + "func more(b: ref/Block, u: uniq/Block)\n    let c = Cell.Two((null, 1))\n    unsafe => *u.data = 1\n    let p: raw/u8 = b.pair.0")]
    [InlineData(RawPlaceAccessTest.Lenses + "func f(lens: ref/Lens<i32>) -> i32\n    unsafe => return *lens.at\nfunc g(y: uniq/B)\n    unsafe => *y.data = 1")]
    [InlineData("func choose(c: bool, a: ref/i32, b: ref/i32) -> ref/i32 => if c => a else => b\nfunc f(c: bool, x: ref/i32, y: ref/i32) -> raw/i32 => choose(c, x, y)@follow@raw\nfunc h<s/T>(x: s/i32) -> i32\n    s is ref or uniq\n    let p = x@follow@raw\n    unsafe => return *p")]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc k(r: ref/i32, p: raw/i32 during r) -> raw/i32\n    let q = id(p)\n    let n: i32 = 1\n    let local = n@raw\n    let g = func [q] () => q\n    return g()")]
    public void PublishedRawOriginsStayWithinTheirDeclarations(string declarations)
    {
        var source = declarations.Replace("{0}", "()", StringComparison.Ordinal).Replace("{1}", "()", StringComparison.Ordinal) + "\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var census = 0;
        var leaks = new List<string>();
        foreach (var node in KotoTree.Walk(c.Kotonoha.RootKoto))
        {
            Audit(node, node.TypeOf());
            Audit(node, (node as FunctionKoto)?.SymbolOf()?.Type);
        }

        Assert.True(census > 0);
        Assert.Empty(leaks);

        void Audit(Koto node, BoundType? type)
        {
            for (var i = 0; type is not null && i < type.Components.Count; i++)
            {
                Audit(node, type.Components[i]);
            }

            if (type?.RawOrigin is { } raw)
            {
                census++;
                if (!Allowed(raw, node))
                {
                    leaks.Add($"{node.GetType().Name} `{node.ToString()?.Split('\n')[0]}`: {raw.Kind} {raw.Name}");
                }
            }
        }

        static bool Allowed(BoundOrigin origin, Koto node) => origin.Kind switch
        {
            OriginKind.Static => true,
            OriginKind.Holder => Declaration(node) is not FunctionKoto,
            OriginKind.Intersection => origin.Operands.All(x => Allowed(x, node)),
            OriginKind.Unbound or OriginKind.Unstated => false,
            _ => origin.Binder is { } binder && Encloses(Declaration(binder), node),
        };

        static Koto Declaration(Koto binder)
        {
            for (Koto? at = binder; at is not null; at = at.Parent)
            {
                if (at is FunctionKoto or DeclarationContainerKoto)
                {
                    return at;
                }
            }

            return binder;
        }

        static bool Encloses(Koto outer, Koto node)
        {
            for (Koto? at = node; at is not null; at = at.Parent)
            {
                if (ReferenceEquals(at, outer))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 5.7 (Q-O6): a var local keeps its initializer's raw Origin; raw Origins that differ have the unstated common Type, never a meet,
    // also where one branch is a call whose result states its argument's Origin.
    [Theory]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw/i32 during a, q: raw/i32 during b)\n    var x = p\n    x = q", "UnprovenOriginRelation_Kd: q")]
    [InlineData("func f(a: ref/i32, b: ref/i32)\n    var x = a@follow@raw\n    x = b@follow@raw", "UnprovenOriginRelation_Kd: b@follow@raw")]
    public void AVarLocalKeepsItsRawOrigin(string declarations, string record)
        => Assert.Equal([record], Records(declarations));

    [Theory]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw/i32 during a, q: raw/i32 during b)\n    var x = p\n    x = p")]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw/i32 during a, q: raw/i32 during b)\n    let both = [p, q]\n    let x: raw/i32 = both[0]")]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw/i32 during a, q: raw/i32 during b) -> bool => p == q")]
    [InlineData("func f(a: ref/i32, n: i32)\n    var x = a@follow@raw\n    x = a@follow@raw\n    let both = [a@follow@raw, n@raw]")]
    [InlineData("func get(b: ref/i32, q: raw/i32 during b) -> raw/i32 during b => q\nfunc f(c: bool, a: ref/i32, b: ref/i32, p: raw/i32 during a, q: raw/i32 during b) -> raw/i32\n    let x = if c => get(b, q) else => p\n    return x")]
    public void DifferingRawOriginsJoinUnstated(string declarations)
        => Assert.Empty(Records(declarations));

    // SPEC 5.7 (rulings S4, design-final §13 A2): a relation with an unstated end forms no obligation, and no obligation names Shared,
    // Holder or Unstated.
    [Fact]
    public void NoObligationNamesARawOnlyOrigin()
    {
        const string Source = "struct Buffer\n    internal let data: raw/i32 during self\n    public init() => unsafe => self.data = Raw.allocate<i32>(1)@(raw/i32 during self)\n" +
            "func shared(b: ref/Buffer) -> raw/i32 => b.data\nfunc pass(r: ref/i32, p: raw/i32 during r) -> raw/i32 => p\n" +
            "func local(n: i32)\n    let r = n@ref\n    let p: raw/i32 during r = null\n    let q: raw/i32 = p\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(c.Binding.Obligations, static x => RawOnly(x.Longer) || RawOnly(x.Shorter));

        static bool RawOnly(BoundOrigin? origin) => origin?.Kind is OriginKind.Holder or OriginKind.Unstated;
    }

    // SPEC 10.7, 15.3.7 (review 2 B-B1): a conversion's contract compares raw Origins too; a required unstated input the implementation
    // states an Origin for is the member that fails, with the unstated end first.
    [Fact]
    public void AConversionComparesRawOrigins()
        => Assert.Equal(
            ["UnprovenOriginContract_Kd: f"],
            Records("func f(r: ref/i32, p: raw/i32 during r) => ()\nfunc g()\n    let h: (ref/i32, raw/i32) -> () = f"));

    // SPEC 15.3.6, 5.7 (review 2 §6 item 7): a closure's inferred result names no body-local region: a raw Origin over a var local is
    // resolved to that local's sources, as a borrow's is.
    [Fact]
    public void AClosureResultNamesNoLocalRawRegion()
    {
        const string Source = "func f(x: ref/i32) -> raw/i32\n    let g = func [x] ()\n        var v = x\n        let p: raw/i32 during v = null\n        return p\n" +
            "    return g()\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var result = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.IsAnonymous).SymbolOf()!.Type!;
        Assert.NotNull(result.RawOrigin);
        Assert.False(Binding.IsLocalRegion(result.RawOrigin!));
    }

    // SPEC 5.4, 5.7: a provable claim needs no unsafe context, so an unsafe block holding only it is unnecessary; an unprovable one needs it.
    [Theory]
    [InlineData("func f(r: ref/i32, p: raw/i32 during r) -> raw/i32 during r\n    unsafe => return p@(raw/i32 during r)", "UnnecessaryUnsafeBlock_Kd: unsafe")]
    [InlineData("func f(r: ref/i32, p: raw/i32) -> raw/i32 during r\n    unsafe => return p@(raw/i32 during r)", null)]
    [InlineData("func g(y: raw/u64 during static, r: uniq/u32) -> raw/u32 during r\n    unsafe => return y@(raw/u32 during r)", "UnnecessaryUnsafeBlock_Kd: unsafe")] // fitMarkIn
    [InlineData("func g(x: ref/u32, r: ref/u32, y: raw/u64 during x) -> raw/u32 during r\n    unsafe => return y@(raw/u32 during r)", null)] // unprovenClaimIn
    public void AClaimNeedsAnUnsafeContextOnlyWhenItIsNoFit(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // SPEC 13.5.5, 5.4, 5.7 Fits and claims (G843): a pair binder's case whose operand is a pointer, in the raw case or the owner case, is a
    // fit or a claim as on the plain path: outside an unsafe context a claim is an Origin relation error in each admitted case (23.1.2), and
    // two cases' equal records are one (twoCaseClaimOut);
    // inside one it is formed and uses the block's permission (14.3).
    [Theory]
    [InlineData("func f<s/T>(y: s/(u64)) -> u32\n    s is raw\n    let q = y@(raw/u32 during static)\n    unsafe => return *q", "UnsatisfiedOriginRelation_Kd: y")] // pairClaimOut
    [InlineData("func f<s/T>(y: s/(raw/u64)) -> u32\n    s is owner\n    let q = y@(raw/u32 during static)\n    unsafe => return *q", "UnsatisfiedOriginRelation_Kd: y")] // ownerClaimOut
    [InlineData("func f<s/T>(y: s/(raw/u64)) -> u32\n    s is owner or raw\n    let q = y@(raw/u32 during static)\n    unsafe => return *q", "UnsatisfiedOriginRelation_Kd: y")] // twoCaseClaimOut
    [InlineData("func f<s/T>(y: s/(u64)) -> u32\n    s is raw\n    var r: u32 = 0\n    unsafe\n        let q = y@(raw/u32 during static)\n        r = *q\n    return r", "")] // pairClaimIn
    [InlineData("func f<s/T>(y: s/(raw/u64)) -> u32\n    s is owner\n    var r: u32 = 0\n    unsafe\n        let q = y@(raw/u32 during static)\n        r = *q\n    return r", "")] // ownerClaimIn
    [InlineData("func f<s/T>(y: s/(u64)) -> raw/u32 during static\n    s is raw\n    unsafe => return y@(raw/u32 during static)", "")] // pairClaimLint
    [InlineData("func f<s/T>(y: s/(u64), r: ref/u32) -> raw/u32 during r\n    s is raw\n    unsafe => return y@(raw/u32 during r)", "")] // claimMarkCase
    [InlineData("func f<s/T>(y: s/(raw/u64 during static), r: uniq/u32) -> raw/u32 during r\n    s is owner\n    return y@(raw/u32 during r)", "")] // fitMarkCaseOut
    public void EachCaseOfAPointerConversionIsAFitOrAClaim(string declarations, string records)
        => Assert.Equal(records.Length == 0 ? [] : records.Split('|'), Records(declarations));

    // PLAN G765: a Phantom slot's failing cases are rows reused between passes, so a warm rebind of the rejected declaration allocates
    // nothing, for an unconditional slot and for one Phantom in the case its instance selects (SPEC 5.7, 15.3.5, 23.1.2).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData(PhantomW + "func h<o>(a: ref/i32 during o, w: ref/(W during o), p: raw/i32 during w.s) => ()")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func f(h: ref/Holder<i32>, p: raw/i32 during h.a) => ()")]
    public void AWarmPhantomRawOriginReusesItsCaseFacts(string declarations)
    {
        var c = MinimalEmissionTest.Analyze(declarations + "\npublic func main() => ()\n");
        var rejected = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => rejected &= !c.Bind().IsComplete));
        Assert.True(rejected);
        Assert.Equal([nameof(DiagnosticCode.InvalidOriginBinding_Kd)], c.Binding.Issues.Select(static x => x.Code.ToString()));
    }

    // SPEC 13.5.1, 15.4.2, 5.4 (PLAN G203, DECISIONS R7-M147, R7-M176): a pointer conversion's target omits its borrow layers'
    // Origins, in a local's initializer too, which come from the operand: a Copy keeps them (a4, also d3-q2 A; rev6l), a reinterpretation
    // infers them (n3, x4, x9, k1, x4l, k1l; a raw layer in the Core (13.5.1) stating another Origin than the operand's, compared exactly
    // (BU-24), even one undecided at the use: nr-reinterp), and a `usize`, an integer literal or `null` leaves them inferred (15.3.6), in a
    // statement, a result, a Field initializer or a default argument; an integer literal beside a pointer stays a mismatch (12.3: t3i). A
    // Copy that keeps an Origin the destination refuses is that relation's record (x2 to ne1, x3, d3-q2 C, l1l, x6l, ne1l); a nested
    // omission of a parameter stays its own record (a1). A written target Origin compared with one undecided at the use (a `var` region,
    // a captured `let`, an inner target's stand-in) is the located Unsupported_Kd at the target, valid or not (G203 (4): r3-vl1, r3-vl1c,
    // nc1, nc1var, no1, r3-vl1x, sib).
    [Theory]
    [InlineData("func take(b: ref/i32, p: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b))\n    take(b, p@raw/ref/i32)", null)] // a4
    [InlineData("func take(b: ref/i32, p: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b))\n    take(b, p@raw/((ref/i32)))", null)] // n1
    [InlineData("func take(b: ref/i32, p: raw/(ref/(ref/i32 during b) during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/(ref/i32 during b) during b))\n    take(b, p@raw/ref/ref/i32)", null)] // n2
    [InlineData("struct PunCell\n    internal var buffer: raw/u8 during self\n    internal init()\n        self.buffer = null\n    func write(self: uniq/Self)\n        unsafe => (*(self.buffer@raw/(uniq/i32)))@follow = 0", null)] // n3
    [InlineData("func g(b: ref/i32, p: raw/(ref/i32 during b)) -> raw/(ref/i32 during b) => p@raw/ref/i32", null)] // n5
    [InlineData("struct Holder {a}\n    internal let q: raw/(ref/i32 during a) = null@raw/ref/i32\n    internal init() => ()", null)] // n6
    [InlineData("func take(b: ref/i32, p: raw/(ref/i32 during b) = null@raw/ref/i32) => ()\nfunc f(b: ref/i32) => take(b)", null)] // d1
    [InlineData("func takeC64(c: ref/i32, p: raw/(ref/i64 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b))\n    takeC64(c, p@raw/ref/i64)", null)] // x4
    [InlineData("func takeR(c: ref/i32, q: raw/(ref/Option<ref/i32 during c> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during b> during b))\n    takeR(c, p@raw/(ref/Option<ref/i32 during c>))", null)] // x9
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b), s: raw/(ref/i64 during c))\n    use2(p@raw/ref/i64, s)", null)] // k1
    [InlineData("struct Cursor {at}\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\nfunc sink<T>(x: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<raw/i32 during b> during b))\n    var k0: Cursor{k} = Cursor.init(c)\n    sink(p@raw/(ref/Option<raw/i32 during k.at>))", null)] // nr-reinterp
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b))\n    use2(p@raw/ref/i32, p)", null)] // rev4v
    [InlineData("func take(b: ref/i32, p: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b), flag: bool)\n    take(b, if flag => p@raw/ref/i32 else => p)", null)] // rev6
    [InlineData("func take(b: ref/i32, p: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b), flag: bool)\n    take(b, if flag => (if flag => p else => p@raw/ref/i32) else => p)", null)] // rev6n
    [InlineData("func takeR(b: ref/i32, q: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, a: usize)\n    takeR(b, a@raw/(ref/i32))", null)] // rp-usize
    [InlineData("func takeR(b: ref/i32, q: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32)\n    takeR(b, 4096@raw/(ref/i32))", null)] // rp-lit
    [InlineData("func takeR(b: ref/i32, q: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32)\n    takeR(b, null@raw/(ref/i32))", null)] // rp-null
    [InlineData("func takeC(c: ref/i32, p: raw/(ref/i32 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b))\n    takeC(c, p@raw/ref/i32)", "UnprovenOriginRelation_Kd: c")] // x2
    [InlineData("func g(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b)) -> raw/(ref/i32 during c) => p@raw/ref/i32", "UnprovenOriginRelation_Kd: p@raw/ref/i32")] // x5
    [InlineData("func takeC(c: ref/i32, p: raw/(ref/i32 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b))\n    let s: raw/(ref/i32) = p\n    takeC(c, s@raw/ref/i32)", "UnprovenOriginRelation_Kd: c")] // x6
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b), q: raw/(ref/i32 during c))\n    use2(p@raw/ref/i32, q)", "UnprovenOriginRelation_Kd: q")] // rev4
    [InlineData("func takeR2(c: ref/i32, q: raw/(ref/Option<ref/i32 during static> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during static> during b))\n    let p2 = p\n    takeR2(c, p2@raw/(ref/Option<ref/i32 during static>))", "UnprovenOriginRelation_Kd: c")] // l1
    [InlineData("func takeR2(c: ref/i32, q: raw/(ref/Option<ref/i32 during static> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during static> during b))\n    takeR2(c, p@raw/(ref/Option<ref/i32 during static>))", "UnprovenOriginRelation_Kd: c")] // l1d
    [InlineData("struct Cursor {at}\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\nfunc takeR2(b: ref/i32, c: ref/i32, q: raw/(ref/Option<ref/i32 during b> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during b> during b))\n    var k0: Cursor{k} = Cursor.init(b)\n        origin k.at == b\n    let p2: raw/(ref/Option<ref/i32 during k.at> during b) = p\n    takeR2(b, c, p2@raw/(ref/Option<ref/i32 during b>))", "UnprovenOriginRelation_Kd: c")] // ne1
    [InlineData("func take(p: raw/(ref/i32)) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b))\n    take(p@raw/ref/i32)", "MissingOriginBinding_Kd: ref/i32")] // a1
    [InlineData("func takeR2(c: ref/i32, q: raw/(ref/Option<ref/i32 during static> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during static> during b))\n    var p2 = p\n    takeR2(c, p2@raw/(ref/Option<ref/i32 during static>))", "Unsupported_Kd: raw/(ref/Option<ref/i32 during static>)")] // r3-vl1
    [InlineData("func takeR2(c: ref/i32, q: raw/(ref/Option<ref/i32 during static> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during static> during b))\n    let p2 = p\n    let g = func () => takeR2(c, p2@raw/(ref/Option<ref/i32 during static>))\n    g()", "Unsupported_Kd: raw/(ref/Option<ref/i32 during static>)")] // r3-vl1c
    [InlineData("func takeR(b: ref/i32, q: raw/(ref/Option<ref/i32 during b> during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/Option<ref/i32 during b> during b))\n    let p2 = p\n    let g = func () => takeR(b, p2@raw/(ref/Option<ref/i32 during b>))\n    g()", "Unsupported_Kd: raw/(ref/Option<ref/i32 during b>)")] // nc1
    [InlineData("func takeR(b: ref/i32, q: raw/(ref/Option<ref/i32 during b> during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/Option<ref/i32 during b> during b))\n    var p2 = p\n    takeR(b, p2@raw/(ref/Option<ref/i32 during b>))", "Unsupported_Kd: raw/(ref/Option<ref/i32 during b>)")] // nc1var
    [InlineData("func takeO(b: ref/i32, q: raw/(ref/Option<ref/i64 during b> during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/Option<ref/i32 during b> during b))\n    takeO(b, p@raw/(ref/Option<ref/i64>)@raw/(ref/Option<ref/i64 during b>))", "Unsupported_Kd: raw/(ref/Option<ref/i64 during b>)")] // no1
    [InlineData("func takeC(c: ref/i32, p: raw/(ref/i32 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b))\n    let q = p@raw/ref/i32\n    takeC(c, q)", "UnprovenOriginRelation_Kd: c")] // x3
    [InlineData("func g(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b), takeC: (ref/i32, raw/(ref/i32 during c)) -> ())\n    let q = p@raw/ref/i32\n    takeC(c, q)", "UnprovenOriginRelation_Kd: q")] // d3-q2 C
    [InlineData("func takeR2(c: ref/i32, q: raw/(ref/Option<ref/i32 during static> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during static> during b))\n    let p2 = p\n    let q = p2@raw/(ref/Option<ref/i32 during static>)\n    takeR2(c, q)", "UnprovenOriginRelation_Kd: c")] // l1l
    [InlineData("func takeC(c: ref/i32, p: raw/(ref/i32 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b))\n    let q: raw/(ref/i32) = p@raw/ref/i32\n    takeC(c, q)", "UnprovenOriginRelation_Kd: c")] // x6l
    [InlineData("struct Cursor {at}\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\nfunc takeR2(b: ref/i32, c: ref/i32, q: raw/(ref/Option<ref/i32 during b> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during b> during b))\n    var k0: Cursor{k} = Cursor.init(b)\n        origin k.at == b\n    let p2: raw/(ref/Option<ref/i32 during k.at> during b) = p\n    let q = p2@raw/(ref/Option<ref/i32 during b>)\n    takeR2(b, c, q)", "UnprovenOriginRelation_Kd: c")] // ne1l
    [InlineData("func takeC64(c: ref/i32, p: raw/(ref/i64 during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b))\n    let q = p@raw/ref/i64\n    takeC64(c, q)", null)] // x4l
    [InlineData("func take(b: ref/i32, p: raw/(ref/i32 during b)) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b), flag: bool)\n    let q = if flag => p@raw/ref/i32 else => p\n    take(b, q)", null)] // rev6l
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/i32 during b), s: raw/(ref/i64 during c))\n    let n = use2(p@raw/ref/i64, s)", null)] // k1l
    [InlineData("func g(b: ref/i32, c: bool, p: raw/(ref/i32 during b))\n    let q = if c => 7 else => p@raw/(ref/i32)", "TypeMismatch_Kd: 7")] // t3i
    [InlineData("func takeR2(c: ref/i32, q: raw/(ref/Option<ref/i32 during static> during c)) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during static> during b))\n    var p2 = p\n    let q = p2@raw/(ref/Option<ref/i32 during static>)\n    takeR2(c, q)", "Unsupported_Kd: raw/(ref/Option<ref/i32 during static>)")] // r3-vl1x
    [InlineData("func f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<ref/i32 during static> during b))\n    var p2 = p\n    let q = p2@raw/(ref/Option<ref/i32 during static>)", "Unsupported_Kd: raw/(ref/Option<ref/i32 during static>)")] // sib
    public void APointerTargetTakesTheOperandsOrigins(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // The check's records of declarations completed by an empty main, each as `code: primary span text` (SPEC 23.1).
    internal static string[] Records(string declarations)
    {
        var source = declarations + "\npublic func main() => ()\n";
        return [.. DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Span is { } span && x.Source == 0 ? $"{x.Code}: {source.Substring(span.Start, span.Length)}" : x.Code)];
    }
}
