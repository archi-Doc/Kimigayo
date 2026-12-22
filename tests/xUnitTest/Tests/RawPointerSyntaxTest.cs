// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC F.3, 3.3, 5: the raw pointer Semantics is spelled raw; unsafe marks only the places where a promise is made. A raw layer states
// no Origin but the owning mark (SPEC 5.7).
public class RawPointerSyntaxTest
{
    // A view whose slot a shared Loan keeps (requirement `ref`), and a struct whose slot keeps no Loan (Phantom).
    internal const string KeptView = "struct View {source}\n    internal let r: ref/i32 during source\n    public init(r: ref/i32 during source) => self.r = r\n";

    // A pair-parameterized struct (SPEC 8.1.1).
    internal const string PairHolder = "struct Holder<s/T>\n    public var value: s/T\n    public init(v: s/T) => self.value = v@move\n";

    private const string PhantomW = "struct W {s}\n    public let n: i32\n    public init() => self.n = 0\n";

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

    // SPEC 5.7, 15.3.1, 15.3.2: `during` on a raw layer names only the owning mark `self`, on a raw layer of inline storage (a Field's or
    // payload's Type, or a Tuple or fixed-array element of one; a one-operand group `(self)` is `self`, F.8); every other written raw
    // Origin is one InvalidOriginBinding_Kd at the layer, whatever it names and wherever it is written, with no name lookup: a parameter,
    // a Field, a local, a slot, an Origin input, a method's result or local, a meet, a name no borrow carries, an unbound name, a
    // projection, a body Type argument (a pair's too), a closure parameter, an import, a Type argument, a pointee and `self` outside
    // inline storage. The other inline positions and Function Types are OriginRedesignTest.RawSelfNamesOnlyInlineStorage's.
    [Theory]
    [InlineData("func f(b: ref/i32, p: raw/i32 during b) => ()", "InvalidOriginBinding_Kd 1:23")] // i11-o
    [InlineData("struct Lit\n    let bytes: raw/u8 during static\nfunc f(q: raw/u8)\n    let p: raw/u8 during static = q", "InvalidOriginBinding_Kd 2:16 | InvalidOriginBinding_Kd 4:12")] // i11-static
    [InlineData("struct View {source}\n    let loan: Loan<ref/i32 during source>\n    let at: raw/i32 during source", "InvalidOriginBinding_Kd 3:13")] // i11-source
    [InlineData("func put<target>(t: uniq/u8 during target, p: raw/u8 during target) => ()", "InvalidOriginBinding_Kd 1:47")] // i11-target
    [InlineData("struct B\n    let data: raw/i32 during self\n    public init() => self.data = null\n    public func at(self: ref/Self) -> raw/i32 during self => self.data\n    public func local(self: ref/Self) -> raw/i32\n        let q: raw/i32 during self = self.data\n        return q", "InvalidOriginBinding_Kd 4:39 | InvalidOriginBinding_Kd 6:16")] // i11-mself
    [InlineData("struct V {source}\n    let at: raw/i32 during source", "InvalidOriginBinding_Kd 2:13")] // i11-phantom
    [InlineData("func f(p: raw/i32 during self) => ()", "InvalidOriginBinding_Kd 1:11")] // i11b-free
    [InlineData("func f(p: raw/i32 during (self)) => ()", "InvalidOriginBinding_Kd 1:11")]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw/i32 during (a and b)) => ()", "InvalidOriginBinding_Kd 1:35")]
    [InlineData("func f(x: i32, p: raw/i32 during x) => ()", "InvalidOriginBinding_Kd 1:19")]
    [InlineData("func f<T>(p: raw/T during d) => ()", "InvalidOriginBinding_Kd 1:14")]
    [InlineData("func f<s/T>(x: s/T during a, p: raw/T during a)\n    s is value or ref\n    ()", "InvalidOriginBinding_Kd 1:33")]
    [InlineData("func f<s/T>(x: s/T during a, p: raw/T during a)\n    s is ref\n    ()", "InvalidOriginBinding_Kd 1:33")]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw/i32 during a, q: raw/i32 during b)\n    var x = p\n    x = q", "InvalidOriginBinding_Kd 1:35 | InvalidOriginBinding_Kd 1:56")]
    [InlineData(PhantomW + "func h<o>(a: ref/i32 during o, w: ref/(W during o), p: raw/i32 during w.s) => ()", "InvalidOriginBinding_Kd 4:56")]
    [InlineData(PhantomW + "struct Box<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc f(w: ref/W)\n    var b = Box<raw/i32 during w.s>.init(null)\n    unsafe => *b.v = 1", "InvalidOriginBinding_Kd 8:17")]
    [InlineData(PhantomW + PairHolder + "func f(w: ref/W)\n    var b = Holder<raw/i32 during w.s>.init(v: null)\n    unsafe => *b.value = 1", "InvalidOriginBinding_Kd 8:20")]
    [InlineData(PhantomW + "func f(w: ref/W)\n    let g = func (l: ref/W, p: raw/i32 during l.s)\n        unsafe => *p = 1", "InvalidOriginBinding_Kd 5:32")]
    [InlineData("group Native\n    #LibraryImport(\"codec\", \"touch\")\n    func touch(anchor: ref/u8, text: raw/u8 during anchor) -> i32", "MissingNativeRequirement_Kd 2:5 | InvalidOriginBinding_Kd 3:38")] // adv-foreign
    [InlineData("struct S\n    let p: Option<raw/i32 during self>", "InvalidOriginBinding_Kd 2:19")]
    [InlineData("struct S\n    let p: raw/(raw/i32 during self)", "InvalidOriginBinding_Kd 2:17")]
    [InlineData("struct S\n    let o: obj/(raw/i32 during self)", "InvalidOriginBinding_Kd 2:17")] // adv-heap-i
    [InlineData("struct S {a}\n    let r: ref/(raw/i32 during self) during a", "InvalidOriginBinding_Kd 2:17")] // adv-refpointee
    [InlineData("struct Inner\n    let d: raw/i32 during self\n    public init() => self.d = null\nstruct Outer\n    let o: obj/Inner", "")] // adv-heap-v
    [InlineData("struct A\n    let a: [2 of raw/u8 during self]", "")]
    [InlineData("struct A\n    let a: raw/u8 during (self)", "")]
    public void ARawLayerStatesOnlyTheOwningMark(string declarations, string records)
        => Assert.Equal(records, LocatedCodes(declarations));

    // SPEC 5.7 (Reading a Field), 5.4 (`P@raw`), 15.3.7: a raw value states no Origin, whether it is a Place's address, an owning layer
    // read through a Field or a pattern's payload, so locals initialized from different borrows' addresses or different holders' layers
    // relate by no Origin.
    [Theory]
    [InlineData("func f(a: ref/i32, b: ref/i32)\n    var x = a@follow@raw\n    x = b@follow@raw")] // inf-var
    [InlineData("struct B\n    internal let data: raw/i32 during self\n    public init() => self.data = null\nfunc f(a: ref/B, c: ref/B)\n    var x = a.data\n    x = c.data")] // inf-field
    [InlineData("struct H\n    internal var data: raw/u8 during self\n    public init() => self.data = null\nfunc f(h: ref/H) -> raw/(raw/u8)\n    return h.data@raw")] // rv-addr
    [InlineData("enum Cell\n    Some(raw/u8 during self)\n    None\nfunc g(a: ref/Cell, c: ref/Cell)\n    match a\n        Cell.Some(let p)\n            var y = p@follow\n            match c\n                Cell.Some(let q) => y = q@follow\n                Cell.None => ()\n        Cell.None => ()")] // rv-payload
    [InlineData("struct Own\n    internal var data: raw/u8 during self\n    public init(fresh: raw/u8)\n        self.data = null\n        var p = self.data\n        p = fresh\n        _ = p")] // inf-self: in the holder's own constructor too, the read of its layer is a `raw/u8`
    public void ARawValueStatesNoOrigin(string declarations)
        => Assert.Empty(Records(declarations));

    // SPEC 3.3.2, 5.7 (S1-h44, S2-h24): a raw layer stating an Origin other than the owning mark is one InvalidOriginBinding_Kd at the
    // layer, with no name lookup and no Phantom judgment: a struct's slot and an atom of a parameter's slot. Holding the Type inline, a
    // dereference and a call substituting it add no record.
    [Theory]
    [InlineData(
        "struct W<T> {s}\n    internal let at: raw/T during s\nstruct X<T> {a}\n    internal let w: W<T> during a\nfunc use(x: ref/X<i32>) -> raw/i32 => x.w.at",
        "InvalidOriginBinding_Kd: raw/T during s")]
    [InlineData(
        "struct V {s}\n    internal let n: i32\nfunc h(v: V during a, p: raw/i32 during a) -> raw/i32 during a => p\nfunc k(v: V during b, q: raw/i32 during b) -> raw/i32 => h(v@move, q)",
        "InvalidOriginBinding_Kd: raw/i32 during a | InvalidOriginBinding_Kd: raw/i32 during a | InvalidOriginBinding_Kd: raw/i32 during b")]
    public void ARejectedRawOriginHasOneRecord(string declarations, string records)
        => Assert.Equal(records, string.Join(" | ", Records(declarations)));

    // SPEC 13.5.1: an adaptation target's outer Semantics chain states no Origin, a raw layer's included, so a claim `E@(raw/U during o)`
    // is one MisplacedSyntax_Kd at the claim's layer, inside or outside an unsafe context, for `self` and `static` and in a generic body;
    // the claim is no unsafe operation, so an unsafe block holding only it adds no UnnecessaryUnsafeBlock_Kd.
    [Theory]
    [InlineData("func f(r: ref/i32, p: raw/i32) -> raw/i32\n    let q = p@(raw/i32 during r)\n    return q", "2:16")]
    [InlineData("func f(p: raw/i32) -> raw/i32\n    unsafe => return p@(raw/i32 during static)", "2:25")]
    [InlineData("func adopt(pointer: raw/i32) -> raw/i32 => pointer@(raw/i32 during static)", "1:53")]
    [InlineData("struct B\n    let data: raw/i32 during self\n    public init()\n        unsafe => self.data = Raw.allocate<i32>(1)@(raw/i32 during self)\n    drop\n        unsafe => Raw.release(self.data)", "4:53")]
    [InlineData("func f<T>(a: ref/T, p: raw/T) -> raw/T\n    var q: raw/T = null\n    unsafe => q = p@(raw/T during a)\n    return q\nfunc g()\n    let x: i32 = 1\n    let r = f<i32>(x@ref, x@raw)", "3:22")]
    [InlineData("struct G<T>\n    internal var d: raw/T during self\n    public init() => self.d = null\n    public func get(self: ref/Self, p: raw/T) -> raw/T\n        var q: raw/T = self.d\n        unsafe => q = p@(raw/T during self)\n        return q\nfunc h()\n    let g = G<i32>.init()\n    let x: i32 = 1\n    let r = g@ref.get(x@raw)", "6:26")]
    [InlineData("func f<s/T>(y: s/(u64)) -> u32\n    s is raw\n    let q = y@(raw/u32 during static)\n    unsafe => return *q", "3:16")] // pairClaimOut
    [InlineData("func f<s/T>(y: s/(raw/u64)) -> u32\n    s is owner or raw\n    let q = y@(raw/u32 during static)\n    unsafe => return *q", "3:16")] // twoCaseClaimOut
    [InlineData("func f(p: raw/i32) -> usize\n    unsafe => return (p@(raw/i32 during static))@usize", "2:26")]
    [InlineData("func f(p: raw/(raw/u8)) -> raw/(raw/u8)\n    unsafe => return p@(raw/(raw/u8) during static)", "2:25")]
    public void AClaimIsAnAdaptationOrigin(string declarations, string at)
        => Assert.Equal($"{nameof(DiagnosticCode.MisplacedSyntax_Kd)} {at}", LocatedCodes(declarations));

    // SPEC 5.7 (design-final §13 A2, raw-c C1d): a raw layer states no Origin but the owning mark, which no fit relates, so no obligation
    // names Holder.
    [Fact]
    public void NoObligationNamesARawOnlyOrigin()
    {
        const string Source = "struct Buffer\n    internal let data: raw/i32 during self\n    public init() => unsafe => self.data = Raw.allocate<i32>(1)\n" +
            "func shared(b: ref/Buffer) -> raw/i32 => b.data\nfunc pass(r: ref/i32, p: raw/i32) -> raw/i32 => p\n" +
            "func local(n: i32)\n    let r = n@ref\n    let p: raw/i32 = null\n    let q: raw/i32 = p\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(c.Binding.Obligations, static x => RawOnly(x.Longer) || RawOnly(x.Shorter));

        static bool RawOnly(BoundOrigin? origin) => origin?.Kind is OriginKind.Holder;
    }

    // SPEC 13.5.1, 15.4.2, 5.4 (PLAN G203, DECISIONS R7-M147, R7-M176): a pointer conversion's target omits its borrow layers'
    // Origins, in a local's initializer too, which come from the operand: a Copy keeps them (a4, also d3-q2 A; rev6l), a reinterpretation
    // infers them (n3, x4, x9, k1, x4l, k1l; through a raw layer in the Core, 13.5.1, beside an Origin undecided at the use: nr-reinterp),
    // and a `usize`, an integer literal or `null` leaves them inferred (15.3.6), in a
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
    [InlineData("struct Cursor {at}\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\nfunc sink<T>(x: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/(ref/Option<raw/i32> during b))\n    var k0: Cursor{k} = Cursor.init(c)\n    sink(p@raw/(ref/Option<raw/i32>))", null)] // nr-reinterp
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
    [InlineData("func take(p: raw/(ref/i32)) => ()\nfunc f(b: ref/i32, p: raw/(ref/i32 during b))\n    take(p@raw/ref/i32)", null)] // a1: the input's nested layer has an Origin of its own (SPEC 15.4.2)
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

    // The same records, each as `code line:column`, joined by " | " (empty where there is none).
    private static string LocatedCodes(string declarations)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(declarations + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ').Take(2))));
}
