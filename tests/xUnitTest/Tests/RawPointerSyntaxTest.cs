// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC F.3, 3.3, 5: the raw pointer Semantics is spelled raw; unsafe marks only the places where a promise is made. A raw layer states
// no Origin but the owning mark (SPEC 5.7).
public partial class RawPointerSyntaxTest
{
    // A view whose slot a shared Loan keeps (requirement `ref`), and a struct whose slot keeps no Loan (Phantom).
    internal const string KeptView = "struct View {origin source}\n    internal let r: ref{source}/i32\n    public init(r: ref{source}/i32) => self.r = r\n";

    // A pair-parameterized struct (SPEC 8.1.1).
    internal const string PairHolder = "struct Holder<s/T>\n    public var value: s/T\n    public init(v: s/T) => self.value = v@move\n";

    private const string PhantomW = "struct W {origin s}\n    public let n: i32\n    public init() => self.n = 0\n";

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

    // SPEC 5.7, 15.3.1, 15.3.2: braces on a raw layer hold only the owning mark `own`, on a raw layer of inline storage (a Field's or
    // payload's Type, or a Tuple or fixed-array element of one; a one-operand group `(self)` is `self`, F.8); every other written raw
    // Origin is one InvalidOriginBinding_Kd at the layer, whatever it names and wherever it is written, with no name lookup: a parameter,
    // a Field, a local, a slot, an Origin input, a method's result or local, a meet, a name no borrow carries, an unbound name, a
    // projection, a body Type argument (a pair's too), a closure parameter, an import, a Type argument, a pointee and `self` outside
    // inline storage. The other inline positions and Function Types are OriginRedesignTest.RawSelfNamesOnlyInlineStorage's.
    [Theory]
    [InlineData("func f(b: ref/i32, p: raw{b}/i32) => ()", "InvalidOriginBinding_Kd 1:23")] // i11-o
    [InlineData("struct Lit\n    let bytes: raw{static}/u8\nfunc f(q: raw/u8)\n    let p: raw{static}/u8 = q", "InvalidOriginBinding_Kd 2:16 | InvalidOriginBinding_Kd 4:12")] // i11-static
    [InlineData("struct View {origin source}\n    let loan: Loan<ref{source}/i32>\n    let at: raw{source}/i32", "InvalidOriginBinding_Kd 3:13")] // i11-source
    [InlineData("func put<target>(t: uniq{origin target}/u8, p: raw{target}/u8) => ()", "InvalidOriginBinding_Kd 1:48")] // i11-target
    [InlineData("struct B\n    let data: raw{own}/i32\n    public init() => self.data = null\n    public func at(self: ref/Self) -> raw{own}/i32 => self.data\n    public func local(self: ref/Self) -> raw/i32\n        let q: raw{own}/i32 = self.data\n        return q", "InvalidOriginBinding_Kd 4:39 | InvalidOriginBinding_Kd 6:16")] // i11-mself
    [InlineData("struct V {origin source}\n    let at: raw{source}/i32", "InvalidOriginBinding_Kd 2:13")] // i11-phantom
    [InlineData("func f(p: raw{own}/i32) => ()", "InvalidOriginBinding_Kd 1:11")] // i11b-free
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw{a and b}/i32) => ()", "InvalidOriginBinding_Kd 1:35")]
    [InlineData("func f(x: i32, p: raw{x}/i32) => ()", "InvalidOriginBinding_Kd 1:19")]
    [InlineData("func f<T>(p: raw{d}/T) => ()", "InvalidOriginBinding_Kd 1:14")]
    [InlineData("func f<s/T>(x: s{origin a}/T, p: raw{a}/T)\n    s is value or ref\n    ()", "InvalidOriginBinding_Kd 1:34")]
    [InlineData("func f<s/T>(x: s{origin a}/T, p: raw{a}/T)\n    s is ref\n    ()", "InvalidOriginBinding_Kd 1:34")]
    [InlineData("func f(a: ref/i32, b: ref/i32, p: raw{a}/i32, q: raw{b}/i32)\n    var x = p\n    x = q", "InvalidOriginBinding_Kd 1:35 | InvalidOriginBinding_Kd 1:50")]
    [InlineData(PhantomW + "func h<o>(a: ref{origin o}/i32, w: ref/W{o}, p: raw{w.s}/i32) => ()", "InvalidOriginBinding_Kd 4:49")]
    [InlineData(PhantomW + "struct Box<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc f(w: ref/W)\n    var b = Box<raw{w.s}/i32>.init(null)\n    unsafe => *b.v = 1", "InvalidOriginBinding_Kd 8:17")]
    [InlineData(PhantomW + PairHolder + "func f(w: ref/W)\n    var b = Holder<raw{w.s}/i32>.init(v: null)\n    unsafe => *b.value = 1", "InvalidOriginBinding_Kd 8:20")]
    [InlineData(PhantomW + "func f(w: ref/W)\n    let g = func (l: ref/W, p: raw{l.s}/i32)\n        unsafe => *p = 1", "InvalidOriginBinding_Kd 5:32")]
    [InlineData("group Native\n    #LibraryImport(\"codec\", \"touch\")\n    func touch(anchor: ref/u8, text: raw{anchor}/u8) -> i32", "MissingNativeRequirement_Kd 2:5 | InvalidOriginBinding_Kd 3:38")] // adv-foreign
    [InlineData("struct S\n    let p: Option<raw{own}/i32>", "InvalidOriginBinding_Kd 2:19")]
    [InlineData("struct S\n    let p: raw/raw{own}/i32", "InvalidOriginBinding_Kd 2:16")]
    [InlineData("struct S\n    let o: obj/raw{own}/i32", "InvalidOriginBinding_Kd 2:16")] // adv-heap-i
    [InlineData("struct S {origin a}\n    let r: ref{a}/raw{own}/i32", "InvalidOriginBinding_Kd 2:19")] // adv-refpointee
    [InlineData("struct Inner\n    let d: raw{own}/i32\n    public init() => self.d = null\nstruct Outer\n    let o: obj/Inner", "")] // adv-heap-v
    [InlineData("struct A\n    let a: [2 of raw{own}/u8]", "InvalidOriginBinding_Kd 2:18")]
    [InlineData("struct A\n    let a: raw{own}/u8", "")]
    public void ARawLayerStatesOnlyTheOwningMark(string declarations, string records)
        => Assert.Equal(records, LocatedCodes(declarations));

    // SPEC 5.7 (Reading a Field), 5.4 (`P@raw`), 15.3.7: a raw value states no Origin, whether it is a Place's address, an owning layer
    // read through a Field or a pattern's payload, so locals initialized from different borrows' addresses or different holders' layers
    // relate by no Origin.
    [Theory]
    [InlineData("func f(a: ref/i32, b: ref/i32)\n    var x = a@follow@raw\n    x = b@follow@raw")] // inf-var
    [InlineData("struct B\n    internal let data: raw{own}/i32\n    public init() => self.data = null\nfunc f(a: ref/B, c: ref/B)\n    var x = a.data\n    x = c.data")] // inf-field
    [InlineData("struct H\n    internal var data: raw{own}/u8\n    public init() => self.data = null\nfunc f(h: ref/H) -> raw/(raw/u8)\n    return h.data@raw")] // rv-addr
    [InlineData("enum Cell\n    Some(raw{own}/u8)\n    None\nfunc g(a: ref/Cell, c: ref/Cell)\n    match a\n        Cell.Some(let p)\n            var y = p@follow\n            match c\n                Cell.Some(let q) => y = q@follow\n                Cell.None => ()\n        Cell.None => ()")] // rv-payload
    [InlineData("struct Own\n    internal var data: raw{own}/u8\n    public init(fresh: raw/u8)\n        self.data = null\n        var p = self.data\n        p = fresh\n        _ = p")] // inf-self: in the holder's own constructor too, the read of its layer is a `raw/u8`
    public void ARawValueStatesNoOrigin(string declarations)
        => Assert.Empty(Records(declarations));

    // SPEC 3.3.2, 5.7 (S1-h44, S2-h24): a raw layer stating an Origin other than the owning mark is one InvalidOriginBinding_Kd at the
    // layer, with no name lookup and no Phantom judgment: a struct's slot and an atom of a parameter's slot. Holding the Type inline, a
    // dereference and a call substituting it add no record.
    [Theory]
    [InlineData(
        "struct W<T> {origin s}\n    internal let at: raw{s}/T\nstruct X<T> {origin a}\n    internal let w: W<T>{a}\nfunc use(x: ref/X<i32>) -> raw/i32 => x.w.at",
        "InvalidOriginBinding_Kd: raw{s}/T")]
    [InlineData(
        "struct V {origin s}\n    internal let n: i32\nfunc h(v: V{origin a}, p: raw{a}/i32) -> raw{a}/i32 => p\nfunc k(v: V{origin b}, q: raw{b}/i32) -> raw/i32 => h(v@move, q)",
        "InvalidOriginBinding_Kd: raw{a}/i32 | InvalidOriginBinding_Kd: raw{a}/i32 | InvalidOriginBinding_Kd: raw{b}/i32")]
    public void ARejectedRawOriginHasOneRecord(string declarations, string records)
        => Assert.Equal(records, string.Join(" | ", Records(declarations)));

    // SPEC 13.5.1: an adaptation target's outer Semantics chain states no Origin, a raw layer's included, so a claim `E@raw{o}/U`
    // is one MisplacedSyntax_Kd at the claim's layer, inside or outside an unsafe context, for `self` and `static` and in a generic body;
    // the claim is no unsafe operation, so an unsafe block holding only it adds no UnnecessaryUnsafeBlock_Kd.
    [Theory]
    [InlineData("func f(r: ref/i32, p: raw/i32) -> raw/i32\n    let q = p@raw{r}/i32\n    return q", "2:15")]
    [InlineData("func f(p: raw/i32) -> raw/i32\n    unsafe => return p@raw{static}/i32", "2:24")]
    [InlineData("func adopt(pointer: raw/i32) -> raw/i32 => pointer@raw{static}/i32", "1:52")]
    [InlineData("struct B\n    let data: raw{own}/i32\n    public init()\n        unsafe => self.data = Raw.allocate<i32>(1)@raw{own}/i32\n    drop\n        unsafe => Raw.release(self.data)", "4:52")]
    [InlineData("func f<T>(a: ref/T, p: raw/T) -> raw/T\n    var q: raw/T = null\n    unsafe => q = p@raw{a}/T\n    return q\nfunc g()\n    let x: i32 = 1\n    let r = f<i32>(x@ref, x@raw)", "3:21")]
    [InlineData("struct G<T>\n    internal var d: raw{own}/T\n    public init() => self.d = null\n    public func get(self: ref/Self, p: raw/T) -> raw/T\n        var q: raw/T = self.d\n        unsafe => q = p@raw{own}/T\n        return q\nfunc h()\n    let g = G<i32>.init()\n    let x: i32 = 1\n    let r = g@ref.get(x@raw)", "6:25")]
    [InlineData("func f<s/T>(y: s/(u64)) -> u32\n    s is raw\n    let q = y@raw{static}/u32\n    unsafe => return *q", "3:15")] // pairClaimOut
    [InlineData("func f<s/T>(y: s/(raw/u64)) -> u32\n    s is owner or raw\n    let q = y@raw{static}/u32\n    unsafe => return *q", "3:15")] // twoCaseClaimOut
    [InlineData("func f(p: raw/i32) -> usize\n    unsafe => return (p@raw{static}/i32)@usize", "2:25")]
    [InlineData("func f(p: raw/(raw/u8)) -> raw/(raw/u8)\n    unsafe => return p@raw{static}/(raw/u8)", "2:24")]
    public void AClaimIsAnAdaptationOrigin(string declarations, string at)
        => Assert.Equal($"{nameof(DiagnosticCode.MisplacedSyntax_Kd)} {at}", LocatedCodes(declarations));

    // SPEC 5.7 (design-final §13 A2, raw-c C1d): a raw layer states no Origin but the owning mark, which no fit relates, so no obligation
    // names Holder.
    [Fact]
    public void NoObligationNamesARawOnlyOrigin()
    {
        const string Source = "struct Buffer\n    internal let data: raw{own}/i32\n    public init() => unsafe => self.data = Raw.allocate<i32>(1)\n" +
            "func shared(b: ref/Buffer) -> raw/i32 => b.data\nfunc pass(r: ref/i32, p: raw/i32) -> raw/i32 => p\n" +
            "func local(n: i32)\n    let r = n@ref\n    let p: raw/i32 = null\n    let q: raw/i32 = p\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(c.Binding.Obligations, static x => RawOnly(x.Longer) || RawOnly(x.Shorter));

        static bool RawOnly(BoundOrigin? origin) => origin?.Kind is OriginKind.Holder;
    }

    // SPEC 5.4, 13.5.1, 15.4.2 (the owner's O-1349): an Origin that a pointer conversion's target omits, in a local's initializer too, is the
    // operand's where the two pointee Types are the same, Origins aside (a4, rev6l), an Origin of the operand still open at the use
    // included (nc1, nc1var, no1, sib), so a Closure or an Owned bound reads it as declared (o-capture, o-capture-raw, o-static, o-erase).
    // Elsewhere it is inferred: at another pointee Type (n3, x4, k1, x4l, k1l; through a raw layer in the Core, 13.5.1: nr-reinterp) and for a
    // `usize`, an integer literal or `null` (15.3.6), in a statement, a result, a Field initializer or a default argument; an integer
    // literal beside a pointer stays a mismatch (12.3: t3i). A destination that refuses an Origin taken so records that relation (x2 to
    // ne1, x3, d3-q2 C, l1l, x6l, ne1l, r3-vl1, r3-vl1c, r3-vl1x, same-i); a nested omission of a parameter stays its own record (a1).
    [Theory]
    [InlineData("func take(b: ref/i32, p: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/i32)\n    take(b, p@raw/ref/i32)", null)] // a4
    [InlineData("func take(b: ref/i32, p: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/i32)\n    take(b, p@raw/((ref/i32)))", null)] // n1
    [InlineData("func take(b: ref/i32, p: raw/ref{b}/ref{b}/i32) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/ref{b}/i32)\n    take(b, p@raw/ref/ref/i32)", null)] // n2
    [InlineData("struct PunCell\n    internal var buffer: raw{own}/u8\n    internal init()\n        self.buffer = null\n    func write(self: uniq/Self)\n        unsafe => (*(self.buffer@raw/(uniq/i32)))@follow = 0", null)] // n3
    [InlineData("func g(b: ref/i32, p: raw/ref{b}/i32) -> raw/ref{b}/i32 => p@raw/ref/i32", null)] // n5
    [InlineData("struct Holder {origin a}\n    internal let q: raw/ref{a}/i32\n    internal init() => unsafe => self.q = null@raw/ref/i32", null)] // n6
    [InlineData("func take(b: ref/i32, p: raw/ref{b}/i32 = null@raw/ref/i32) => ()\nfunc f(b: ref/i32) => take(b)", null)] // d1
    [InlineData("func takeC64(c: ref/i32, p: raw/ref{c}/i64) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32)\n    takeC64(c, p@raw/ref/i64)", null)] // x4
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32, s: raw/ref{c}/i64)\n    use2(p@raw/ref/i64, s)", null)] // k1
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc sink<T>(x: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<raw/i32>)\n    var k0: Cursor{origin k} = Cursor.init(c)\n    sink(p@raw/(ref/Option<raw/i32>))", null)] // nr-reinterp
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/i32)\n    use2(p@raw/ref/i32, p)", null)] // rev4v
    [InlineData("func take(b: ref/i32, p: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/i32, flag: bool)\n    take(b, if flag => p@raw/ref/i32 else => p)", null)] // rev6
    [InlineData("func take(b: ref/i32, p: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/i32, flag: bool)\n    take(b, if flag => (if flag => p else => p@raw/ref/i32) else => p)", null)] // rev6n
    [InlineData("func takeR(b: ref/i32, q: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32, a: usize)\n    takeR(b, a@raw/(ref/i32))", null)] // rp-usize
    [InlineData("func takeR(b: ref/i32, q: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32)\n    takeR(b, 4096@raw/(ref/i32))", null)] // rp-lit
    [InlineData("func takeR(b: ref/i32, q: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32)\n    takeR(b, null@raw/(ref/i32))", null)] // rp-null
    [InlineData("func takeC(c: ref/i32, p: raw/ref{c}/i32) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32)\n    takeC(c, p@raw/ref/i32)", "UnprovenOriginRelation_Kd: c")] // x2
    [InlineData("func g(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32) -> raw/ref{c}/i32 => p@raw/ref/i32", "UnprovenOriginRelation_Kd: p@raw/ref/i32")] // x5
    [InlineData("func takeC(c: ref/i32, p: raw/ref{c}/i32) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32)\n    let s: raw/(ref/i32) = p\n    takeC(c, s@raw/ref/i32)", "UnprovenOriginRelation_Kd: c")] // x6
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32, q: raw/ref{c}/i32)\n    use2(p@raw/ref/i32, q)", "UnprovenOriginRelation_Kd: q")] // rev4
    [InlineData("func takeR2(c: ref/i32, q: raw/ref{c}/Option<ref{static}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{static}/i32>)\n    let p2 = p\n    takeR2(c, p2@raw/(ref/Option<ref{static}/i32>))", "UnprovenOriginRelation_Kd: c")] // l1
    [InlineData("func takeR2(c: ref/i32, q: raw/ref{c}/Option<ref{static}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{static}/i32>)\n    takeR2(c, p@raw/(ref/Option<ref{static}/i32>))", "UnprovenOriginRelation_Kd: c")] // l1d
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc takeR2(b: ref/i32, c: ref/i32, q: raw/ref{c}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>, k0: Cursor{origin k})\n    k outlives b\n    b outlives k\n    let p2: raw/ref{b}/Option<ref{k}/i32> = p\n    takeR2(b, c, p2@raw/(ref/Option<ref{b}/i32>))", "UnprovenOriginRelation_Kd: c")] // ne1
    [InlineData("func take(p: raw/(ref/i32)) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/i32)\n    take(p@raw/ref/i32)", null)] // a1
    [InlineData("func takeR2(c: ref/i32, q: raw/ref{c}/Option<ref{static}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{static}/i32>)\n    var p2 = p\n    takeR2(c, p2@raw/(ref/Option<ref{static}/i32>))", "UnprovenOriginRelation_Kd: p")] // r3-vl1
    [InlineData("func takeR2(c: ref/i32, q: raw/ref{c}/Option<ref{static}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{static}/i32>)\n    let p2 = p\n    let g = func () => takeR2(c, p2@raw/(ref/Option<ref{static}/i32>))\n    g()", "UnprovenOriginRelation_Kd: c")] // r3-vl1c
    [InlineData("func takeR(b: ref/i32, q: raw/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>)\n    let p2 = p\n    let g = func () => takeR(b, p2@raw/(ref/Option<ref{b}/i32>))\n    g()", null)] // nc1
    [InlineData("func takeR(b: ref/i32, q: raw/ref{b}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>)\n    var p2 = p\n    takeR(b, p2@raw/(ref/Option<ref{b}/i32>))", null)] // nc1var
    [InlineData("func takeO(b: ref/i32, q: raw/ref{b}/Option<ref{b}/i64>) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>)\n    takeO(b, p@raw/(ref/Option<ref/i64>)@raw/(ref/Option<ref{b}/i64>))", null)] // no1
    [InlineData("func takeC(c: ref/i32, p: raw/ref{c}/i32) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32)\n    let q = p@raw/ref/i32\n    takeC(c, q)", "UnprovenOriginRelation_Kd: c")] // x3
    [InlineData("func g(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32, takeC: (ref/i32, raw/ref{c}/i32) -> ())\n    let q = p@raw/ref/i32\n    takeC(c, q)", "UnprovenOriginRelation_Kd: q")] // d3-q2 C
    [InlineData("func takeR2(c: ref/i32, q: raw/ref{c}/Option<ref{static}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{static}/i32>)\n    let p2 = p\n    let q = p2@raw/(ref/Option<ref{static}/i32>)\n    takeR2(c, q)", "UnprovenOriginRelation_Kd: c")] // l1l
    [InlineData("func takeC(c: ref/i32, p: raw/ref{c}/i32) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32)\n    let q: raw/(ref/i32) = p@raw/ref/i32\n    takeC(c, q)", "UnprovenOriginRelation_Kd: c")] // x6l
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc takeR2(b: ref/i32, c: ref/i32, q: raw/ref{c}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>, k0: Cursor{origin k})\n    k outlives b\n    b outlives k\n    let p2: raw/ref{b}/Option<ref{k}/i32> = p\n    let q = p2@raw/(ref/Option<ref{b}/i32>)\n    takeR2(b, c, q)", "UnprovenOriginRelation_Kd: c")] // ne1l
    [InlineData("func takeC64(c: ref/i32, p: raw/ref{c}/i64) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32)\n    let q = p@raw/ref/i64\n    takeC64(c, q)", null)] // x4l
    [InlineData("func take(b: ref/i32, p: raw/ref{b}/i32) => ()\nfunc f(b: ref/i32, p: raw/ref{b}/i32, flag: bool)\n    let q = if flag => p@raw/ref/i32 else => p\n    take(b, q)", null)] // rev6l
    [InlineData("func use2<T>(x: T, y: T) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/i32, s: raw/ref{c}/i64)\n    let n = use2(p@raw/ref/i64, s)", null)] // k1l
    [InlineData("func g(b: ref/i32, c: bool, p: raw/ref{b}/i32)\n    let q = if c => 7 else => p@raw/(ref/i32)", "TypeMismatch_Kd: 7")] // t3i
    [InlineData("func takeR2(c: ref/i32, q: raw/ref{c}/Option<ref{static}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{static}/i32>)\n    var p2 = p\n    let q = p2@raw/(ref/Option<ref{static}/i32>)\n    takeR2(c, q)", "UnprovenOriginRelation_Kd: p")] // r3-vl1x
    [InlineData("func f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{static}/i32>)\n    var p2 = p\n    let q = p2@raw/(ref/Option<ref{static}/i32>)", null)] // sib
    [InlineData("func hand(b: ref/i32, p: raw/ref{b}/i32) -> i32\n    let q = p@raw/(ref/i32)\n    let f = func [q] () -> ref{b}/i32\n        unsafe => return *q\n    return f()@follow", null)] // o-capture
    [InlineData("func hand(b: ref/i32, p: raw/ref{b}/i32) -> raw/ref{b}/i32\n    let q = p@raw/(ref/i32)\n    let f = func [q] () -> raw/ref{b}/i32 => q\n    return f()", null)] // o-capture-raw
    [InlineData("func keep<T>(value: T)\n    T is Owned\n    _ = value@move\nfunc hand(p: raw/ref{static}/i32)\n    let q = p@raw/(ref/i32)\n    keep(q)", null)] // o-static
    [InlineData("func hand(p: raw/ref{static}/i32) -> () -> bool\n    let q = p@raw/(ref/i32)\n    return func [q] () -> bool => q == null", null)] // o-erase
    [InlineData("func put(p: raw/ref{origin a}/i32, v: ref{a}/i32)\n    unsafe => *p = v\nfunc shape(target: uniq/ref{origin a}/i32, q: ref{a}/i32)\n    var local: i32 = 7\n    var x0: ref{a}/i32 = q\n    var p = x0@raw@raw/(ref/i32)\n    var r = local@ref\n    put(p, r)\n    target@follow = x0\n    local = 2", "UnsatisfiedOriginRelation_Kd: x0@raw@raw/(ref/i32)")] // same-i
    public void APointerTargetTakesTheOperandsOrigins(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], Records(declarations));

    // SPEC 15.6.1, 5.4: a target that writes one Origin and takes another from the operand is a Type of its own, whose relations the conversion owes, a
    // layer's and a declared clause's alike: a callee and a Closure trust them in the Type of a pointer that they never read.
    [Theory]
    [InlineData("func later(b: ref/string, c: ref/string, q: raw/ref{b}/Option<ref{c}/string>) -> ref{b}/string => c\nfunc keep(b: ref/string, c: ref/string, p: raw/ref{b}/Option<ref{b}/string>) -> ref{b}/string => later(b, c, p@raw/(ref/Option<ref{c}/string>))", "UnprovenOriginRelation_Kd: raw/(ref/Option<ref{c}/string>)")] // w-run-i: `later` hands out c at b by what the Type of q says
    [InlineData("struct View {origin a, origin z}\n    z outlives a\n    public let one: ref{a}/string\n    public let two: ref{z}/string\n    public init(one: ref{a}/string, two: ref{z}/string)\n        self.one = one\n        self.two = two\nfunc later(b: ref/string, c: ref/string, q: raw/View{a: b, z: c}) -> ref{b}/string => c\nfunc keep(b: ref/string, c: ref/string, p: raw/View{a: b, z: b}) -> ref{b}/string => later(b, c, p@raw/View{z: c})", "UnprovenOriginRelation_Kd: raw/View{z: c}")] // w-clause-i
    [InlineData("func later(b: ref/string, c: ref/string, q: raw/ref{b}/Option<ref{c}/string>) -> ref{b}/string => c\nfunc keep(b: ref/string, c: ref/string, p: raw/ref{b}/Option<ref{b}/string>) -> ref{b}/string\n    let f = func () -> ref{b}/string => later(b, c, p@raw/(ref/Option<ref{c}/string>))\n    return f()", "UnprovenOriginRelation_Kd: raw/(ref/Option<ref{c}/string>)")] // w-closure-i
    [InlineData("func later(b: ref/string, c: ref/string, q: raw/ref{b}/Option<ref{c}/string>) -> ref{b}/string => c\nfunc keep(b: ref/string, c: ref/string, p: raw/ref{b}/Option<ref{b}/string>) -> ref{b}/string\n    c outlives b\n    return later(b, c, p@raw/(ref/Option<ref{c}/string>))")] // w-premised
    [InlineData("func hand(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>)\n    let q = p@raw/(ref/Option<ref{c}/i32>)", "UnprovenOriginRelation_Kd: raw/(ref/Option<ref{c}/i32>)")] // w-local-i
    [InlineData("func takeR(c: ref/i32, q: raw/ref{c}/Option<ref{c}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>)\n    takeR(c, p@raw/(ref/Option<ref{c}/i32>))", "UnprovenOriginRelation_Kd: p@raw/(ref/Option<ref{c}/i32>)", "UnprovenOriginRelation_Kd: raw/(ref/Option<ref{c}/i32>)")] // x9: the argument and the target
    [InlineData("func takeR(c: ref/i32, q: raw/ref{c}/Option<ref{c}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{b}/i32>)\n    takeR(c, p@raw/u8@raw/(ref/Option<ref{c}/i32>))")] // its way out
    [InlineData("struct Node {origin a}\n    public let n: i32\n    public let name: ref{a}/i32\n    public init(n: i32, name: ref{a}/i32)\n        self.n = n\n        self.name = name\nfunc count(b: ref/i32, c: ref/i32, x: raw/Node{b}) -> ref{c}/i32\n    unsafe\n        let r = (*x)@ref\n        let p = r@raw@raw/(ref/Node)\n        _ = p\n        return r.n@ref")] // a-taken: the operand's own Type owes nothing more
    public void ATargetBesideTheOperandsTypeOwesItsRelations(string declarations, params string[] records) => Assert.Equal(records, Records(declarations));

    // SPEC 5.1, 13.4 (the owner's O-1349): `==` and `!=` compare two pointers of the same Type, Origins aside, at any
    // depth and with an Origin still open; another pointee Type or kind of borrow stays a mismatch.
    [Theory]
    [InlineData("struct Pair {origin a, origin b}\n    let left: raw/ref{a}/i32\n    let right: raw/ref{b}/i32\n    public init(left: raw/ref{a}/i32, right: raw/ref{b}/i32)\n        unsafe => self.left = left\n        unsafe => self.right = right\n    public func same(self: ref/Self) -> bool => self.left == self.right", null)]
    [InlineData("func other(b: ref/i32, c: ref/i32, p: raw/raw/ref{b}/i32, q: raw/raw/ref{c}/i32) -> bool => p != q", null)]
    [InlineData("func hand(b: ref/i32, p: raw/ref{b}/i32) -> bool => p@raw/u8@raw/(ref/i32) == p", null)]
    [InlineData("func same(p: raw/i32, q: raw/u32) -> bool => p == q", "TypeMismatch_Kd: q")]
    [InlineData("func same(b: ref/i32, c: uniq/i32, p: raw/ref{b}/i32, q: raw/uniq{c}/i32) -> bool => p == q", "TypeMismatch_Kd: q")]
    public void TwoPointersAreComparedWhateverOriginsTheirPointeesName(string declarations, string? record)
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
