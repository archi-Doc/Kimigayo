// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>A specialization's body against its original's contract read with every generic slot abstract (SPEC 8.13.2 as the owner's
/// O-894 (B), O-896 (2), O-897 (A) and O-947 (A) revise it; MirBorrows.Inputs): what the body gives its result or writes is measured, its header may
/// say more.</summary>
public sealed partial class MirBorrowsTest
{
    private const string Pick = "func pick<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q => o\n";
    private const string Prefer = "    public func prefer<T>(self: ref/Self, score: ref/i32 during q, item: ref/T during q) -> ref/T during q => item\n" +
        "    specialize func prefer<i32>(self: ref/Self, score: ref/i32 during q, item: ref/i32 during q) -> ref/i32 during q => {0}\n";

    // Two outputs a store may reach: both Option<ref/T> (Both), or b an Option<ref/i32> (Either), whose D's key makes the record at the key
    // Deep, so every input is marked; b comes first in local order.
    private const string Both = "func put2<V>(s: uniq/Option<ref/V during q>, x: ref/V during q) => s@follow = .Some(x)\n" +
        "func put<T>(e: ref/i32 during q, o: ref/T during q, b: uniq/Option<ref/T during q>, a: uniq/Option<ref/T during q>, c: bool) -> ref/i32 during q\n    a@follow = .Some(o)\n    return e\n" +
        "specialize func put<i32>(e: ref/i32 during q, o: ref/i32 during q, b: uniq/Option<ref/i32 during q>, a: uniq/Option<ref/i32 during q>, c: bool) -> ref/i32 during q\n    var p = b\n    if c => p = a\n    {0}\n    return e\n";

    private const string Either = "func put2<V>(s: uniq/Option<ref/V during q>, x: ref/V during q) => s@follow = .Some(x)\n" +
        "func put<T, D>(w: ref/i16 during q, e: ref/i32 during q, o: ref/T during q, b: uniq/Option<ref/i32 during q>, a: uniq/Option<ref/T during q>, d: (ref/bool during q, D), c: bool) -> (ref/i16 during q, i64)\n    a@follow = .Some(o)\n    return (w, 0)\n" +
        "specialize func put<i32, {nest}>(w: ref/i16 during q, e: ref/i32 during q, o: ref/i32 during q, b: uniq/Option<ref/i32 during q>, a: uniq/Option<ref/i32 during q>, d: (ref/bool during q, {nest}), c: bool) -> (ref/i16 during q, i64)\n" +
        "    var p = b\n    if c => p = a\n    {0}\n    return (w, 0)\n";

    // A Closure that captures the output it writes: its call names the Closure's local, whose references carry `out`.
    private const string CapturedOutput = "func put<T>(out: uniq/Array<ref/T during q>, e: ref/i32 during q, o: ref/T during q) => ()\n" +
        "specialize func put<i32>(out: uniq/Array<ref/i32 during q>, e: ref/i32 during q, o: ref/i32 during q)\n    var f = func [out, {0}] () => out@follow.append({0})\n    f()\n";

    // A by-value part of an open Type: `V.(Lends).X(q)`, a `ref/i32` at Cu.
    private const string OpenPart = "contract Lends\n    associate X(a)\nstruct Cu\n    Self is Lends\n    associate Lends.X(a) is ref/i32 during a\n    public init() => ()\n";

    // What a specialization may give through a callable (SPEC 8.13.2): `first` gives y, `keep` only the open part w; an object's `pick` alike, first's
    // in Late. Gives: the Function Type that the original states, and at Cu.
    private const string Givers = OpenPart + "func first(y: ref/i32 during q, w: ref/i32 during q) -> ref/i32 during q => y\n" +
        "func keep<V>(y: ref/i32 during q, w: V.(Lends).X(q)) -> V.(Lends).X(q)\n    V is Lends\n    return w@move\n" +
        "open struct Base<V>\n    V is Lends\n    V is Owned\n    public init() => ()\n    public virtual func pick(self: objref/Self, y: ref/i32 during q, w: V.(Lends).X(q)) -> V.(Lends).X(q) => w@move\n" +
        "struct Late : Base<Cu>\n    public init() : base() => ()\n    override func pick(self: objref/Self, y: ref/i32 during q, w: ref/i32 during q) -> ref/i32 during q => y\n";

    private const string Gives = "(ref/i32 during q, V.(Lends).X(q)) -> V.(Lends).X(q)";
    private const string GivesAtCu = "(ref/i32 during q, ref/i32 during q) -> ref/i32 during q";
    private const string LateView = "Late.init()@obj@move@obj/Base<Cu>";

    // Two structs whose virtual functions give each other; One's `pick` alone gives w.
    private const string OneTwo = OpenPart +
        "open struct One<V>\n    V is Lends\n    V is Owned\n    public init() => ()\n    public virtual func next(self: objref/Self) -> Option<obj/Two<V>> => .None\n" +
        "    public virtual func pick(self: objref/Self, y: ref/i32 during q, w: V.(Lends).X(q)) -> V.(Lends).X(q) => w@move\n" +
        "open struct Two<V>\n    V is Lends\n    V is Owned\n    public init() => ()\n    public virtual func back(self: objref/Self) -> Option<obj/One<V>> => .None\n";

    // Each form keeps more (`kept`: its `record`, at the value's own store; at the limit where an aggregate is built, whose parts A5 does not
    // tell apart, the owner's O-947 (A)) or keeps within (`within`: none): a free function's Type
    // slot, a non-Copy Type, a field read, a method's own slot, a generic struct's method, a concrete Self's witness, a write, a write that an
    // abstract K's forwarder reaches (F's fw-wr: at K = i32 the specialization runs, so its caller keeps e too and writes after the last use:
    // the owner's O-981 (1)), a length slot
    // in the result's Type and in the kept input's (with M abstract, a `ref/[2 of i32]` holds no `ref/[M of i32]`), and elided Origins.
    [Theory]
    [InlineData("fn", Pick + "specialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => {0}\n", "e", "o", "IncompatibleContractImplementation_Kd e")]
    [InlineData("nc", "func pick<T>(e: ref/Array<i32> during q, o: ref/T during q) -> ref/T during q => o\nspecialize func pick<Array<i32>>(e: ref/Array<i32> during q, o: ref/Array<i32> during q) -> ref/Array<i32> during q => {0}\n", "e", "o", "IncompatibleContractImplementation_Kd e")]
    [InlineData("fld", "struct P\n    public var a: i32\n    public init(a: i32) => self.a = a\nfunc pick<T>(e: ref/P during q, o: ref/T during q) -> ref/T during q => o\nspecialize func pick<i32>(e: ref/P during q, o: ref/i32 during q) -> ref/i32 during q => {0}\n", "e@follow.a@ref", "o", "IncompatibleContractImplementation_Kd e@follow.a@ref")]
    [InlineData("me", "struct Rk\n    public init() => ()\n" + Prefer, "score", "item", "IncompatibleContractImplementation_Kd score")]
    [InlineData("gm", "struct Bx<T>\n    public let t: Option<T>\n    public init()\n        self.t = .None\n" + Prefer, "score", "item", "IncompatibleContractImplementation_Kd score")]
    [InlineData("rq", "contract Ranker\n    func prefer<T>(self: ref/Self, score: ref/i32 during q, item: ref/T during q) -> ref/T during q\nstruct Rk\n    Self is Ranker\n    public init() => ()\n" + Prefer, "score", "item", "IncompatibleContractImplementation_Kd score")]
    [InlineData("wr", "func put<T>(e: ref/i32 during q, o: ref/T during q, slot: uniq/Option<ref/T during q>) => slot@follow = .Some(o)\nspecialize func put<i32>(e: ref/i32 during q, o: ref/i32 during q, slot: uniq/Option<ref/i32 during q>) => slot@follow = .Some({0})\n", "e", "o", "Unsupported_Kd slot@follow = .Some(e)")]
    [InlineData("fwr", "func put<T>(s: uniq/(ref/T during a), e: ref/i32 during a, o: ref/T during a) => ()\nspecialize func put<i32>(s: uniq/(ref/i32 during a), e: ref/i32 during a, o: ref/i32 during a) => s@follow = {0}\nfunc mid<W>(s: uniq/(ref/W during a), e: ref/i32 during a, o: ref/W during a) => put(s, e, o)\nfunc g<K>(values: uniq/Array<i32>, o: ref/K, p: (ref/K) -> i32) -> i32\n    var r = o\n    mid(r@uniq, values@follow[0]@ref, o)\n    let z9 = p(r)\n    values@follow = [1]\n    return z9\n", "e", "o", "IncompatibleContractImplementation_Kd s@follow = e")]
    [InlineData("ln", "func pick<length M>(e: ref/[2 of i32] during q, o: ref/[M of i32] during q) -> ref/[M of i32] during q => o\nspecialize func pick<2>(e: ref/[2 of i32] during q, o: ref/[2 of i32] during q) -> ref/[2 of i32] during q => {0}\n", "e", "o", "IncompatibleContractImplementation_Kd e")]
    [InlineData("ln2", "func pick<length M>(o: ref/[M of i32] during q, e: ref/[2 of i32] during q) -> ref/[2 of i32] during q => e\nspecialize func pick<2>(o: ref/[2 of i32] during q, e: ref/[2 of i32] during q) -> ref/[2 of i32] during q => {0}\n", "o", "e", "IncompatibleContractImplementation_Kd o")]
    [InlineData("el", "func find<T>(xs: ref/Array<T>, probe: ref/i32) -> ref/T => xs@follow[0]@ref\nspecialize func find<i32>(xs: ref/Array<i32>, probe: ref/i32) -> ref/i32 => {0}\n", "probe", "xs@follow[probe@follow@isize]@ref", "IncompatibleContractImplementation_Kd probe")]
    public void ASpecializationsBodyKeepsWithinItsOriginalsAbstractContract(string name, string program, string kept, string within, string record)
    {
        _ = name;
        string Of(string body) => Records(program.Replace("{0}", body, StringComparison.Ordinal) + "public func main() => ()\n");
        Assert.Equal((record, string.Empty), (Of(kept), Of(within)));
    }

    // SPEC 15.2.3, 15.6.4 (M's read C-1, C-3 and C-5; F's check of revision 2, conditions 1 and 2, and its ruling on the twins): a read
    // through a kept input gives what it carries only where the read value's Type may hold a Loan (an i32's or an Owned struct's Copy
    // gives none, a scalar part of a struct holding a borrow neither); the record is at the value given to the result's
    // holder, at the store or at the call; a call keeps an argument by its callee's contract, never its body, and of two arguments that
    // its result may hold A5 does not tell which it is (the limit, O-947 (A)). No row here for a store through e's content (c1-wchain2: refused at the original's signature first, its
    // own row), a borrow past e's content returned directly or through a call's Content row (c1-chain, c1-hcon: B's class-2 row, Binding's
    // abstract record keeps e by the result's Origin alone) or a `static` Origin read through e (c1-st: the owner's O-907).
    [Theory]
    [InlineData("scalar", "func f<T>(e: ref/i32 during q, o: T) -> T => o@move\nspecialize func f<i32>(e: ref/i32 during q, o: i32) -> i32 => e@follow\n", "")]
    [InlineData("tuple", "func f<T>(e: ref/i32 during q, o: ref/T during q) -> (ref/T during q, i32) => (o, 0)\nspecialize func f<i32>(e: ref/i32 during q, o: ref/i32 during q) -> (ref/i32 during q, i32) => (o, e@follow)\n", "")]
    [InlineData("owned", "struct Pt\n    Self is Copy\n    public var x: i32\n    public init(x: i32) => self.x = x\nfunc f<T>(e: ref/Pt during q, o: ref/T during q) -> (ref/T during q, Pt) => (o, Pt.init(0))\nspecialize func f<Pt>(e: ref/Pt during q, o: ref/Pt during q) -> (ref/Pt during q, Pt) => (o, e@follow)\n", "")]
    [InlineData("two returns", Pick + "specialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q\n    if e@follow > 0 => return e\n    return o\n", "IncompatibleContractImplementation_Kd e")]
    [InlineData("local", Pick + "specialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q\n    let t = e\n    return t\n", "IncompatibleContractImplementation_Kd e")]
    [InlineData("delegate", "func pickI32(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => o\n" + Pick + "specialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => pickI32(e, o)\n", "Unsupported_Kd pickI32(e, o)")]
    [InlineData("scalar part", "struct Pt2 {a}\n    public let r: ref/i32 during a\n    public let x: i32\n    public init(r: ref/i32 during a, x: i32)\n        self.r = r\n        self.x = x\nfunc f<T>(e: ref/Pt2 during q, o: ref/T during q) -> (ref/T during q, i32) => (o, 0)\nspecialize func f<i32>(e: ref/Pt2 during q, o: ref/i32 during q) -> (ref/i32 during q, i32) => (o, e@follow.x)\n", "")]
    public void ASpecializationsReadThroughAKeptInputIsMeasuredByType(string name, string program, string records)
    {
        _ = name;
        Assert.Equal(records, Records(program + "public func main() => ()\n"));
    }

    // SPEC 8.13.2, 15.2.3: an i32 part of a by-value input carries no Loan, as one read through a reference, so it gives nothing of the
    // input; at a Deep key, which marks every input, as at any other.
    [Theory]
    [InlineData("func f<T>(s: (ref/i32 during q, i32), o: ref/T during q) -> (ref/T during q, i32) => (o, 0)\nspecialize func f<i32>(s: (ref/i32 during q, i32), o: ref/i32 during q) -> (ref/i32 during q, i32) => (o, s.1)\n")]
    [InlineData("func f<T>(s: ref/(ref/i32 during q, i32) during q, o: ref/T during q) -> (ref/T during q, i32) => (o, 0)\nspecialize func f<i32>(s: ref/(ref/i32 during q, i32) during q, o: ref/i32 during q) -> (ref/i32 during q, i32) => (o, s@follow.1)\n")]
    [InlineData("func f<T>(d: (ref/i32 during q, T), o: ref/i16 during q) -> (ref/i16 during q, i64, i32) => (o, 0, 0)\nspecialize func f<{nest}>(d: (ref/i32 during q, {nest}), o: ref/i16 during q) -> (ref/i16 during q, i64, i32) => (o, 0, d.1.0)\n")]
    public void ASpecializationsLoanFreePartOfAnInputGivesNothing(string program)
        => Assert.Equal(string.Empty, Records(Nested(program) + "public func main() => ()\n"));

    // SPEC 8.13.2 ("at every output the store may reach"): a store or a delivery through a reference to either of two written inputs is
    // checked at both. Where each output may hold the value there is no record; where b may and a may not (`Either`), the limit: A5 does
    // not tell which of the two the reference names (O-947 (A)).
    [Theory]
    [InlineData(Both, "p@follow = .Some(o)", "")]
    [InlineData(Both, "put2(p, o)", "")]
    [InlineData(Either, "p@follow = .Some(o)", "")]
    [InlineData(Either, "p@follow = .Some(e)", "Unsupported_Kd p@follow = .Some(e)")]
    [InlineData(Either, "put2(p, e)", "Unsupported_Kd put2(p, e)")]
    [InlineData(CapturedOutput, "e", "Unsupported_Kd f()")]
    [InlineData(CapturedOutput, "o", "")]
    public void ASpecializationsStoreIsCheckedAtEveryOutputItMayReach(string program, string store, string records)
        => Assert.Equal(records, Records(Nested(program).Replace("{0}", store, StringComparison.Ordinal) + "public func main() => ()\n"));

    // SPEC 8.13.2, 23.1.1: a store at a part past the stated parts' bound (34 Tuple levels), which no statement of them lists, may reach any part
    // of the input: the limit, whichever argument it gives.
    [Theory]
    [InlineData("e")]
    [InlineData("o")]
    public void ASpecializationsStorePastTheStatedPartsBoundIsTheLimit(string given)
    {
        static string Header(string at)
        {
            var deep = $"uniq/{string.Concat(Enumerable.Repeat("(i32, ", 34))}ref/{at} during q{new string(')', 34)}";
            return $"func put<{at}>(e: ref/i32 during q, o: ref/{at} during q, b: {deep}, a: {deep}, c: bool)";
        }

        var store = $"p@follow{string.Concat(Enumerable.Repeat(".1", 34))} = {given}";
        Assert.Equal(
            $"OwnershipDepthLimit_Kd {store}",
            Records($"{Header("T")} => ()\nspecialize {Header("i32")}\n    var p = b\n    if c => p = a\n    {store}\npublic func main() => ()\n"));
    }

    // SPEC 8.13.2, 8.15.2, 15.6.4: a mode-slot input's stated parts are those of the case checked: owned, `s/T` is a T with no layer to store
    // through, so its destruction gives nothing; borrowed, the original states the same layer. Under each admitted set, whatever the original's
    // body keeps: an empty body, v moved into the Self storage whose stated Type is v's, and `a`, stated over U, given its own argument, are
    // within the contract; what v gives (a T's `ref/i32`) is not stated for `a`: the limit, since v may hold it or another may.
    [Theory]
    [InlineData("owner or uniq", "()")]
    [InlineData("owner or uniq", "self.slot = .Some(v@move)")]
    [InlineData("owner or ref", "()")]
    [InlineData("owner", "()")]
    [InlineData("uniq", "()")]
    public void AModeSlotInputIsReadInTheCaseChecked(string admitted, string original)
    {
        string Of(string body)
        {
            string Header(string at) => $"func put<{at}>(self: uniq/Self, v: s/T, o: ref/{at} during q, a: uniq/Option<ref/{at} during q>) => ";
            return Records("contract Give<X>\n    func give(self: ref/Self) -> X\n" +
                $"struct Holder<s/T> {{q}}\n    s is {admitted}\n    T is Give<ref/i32 during q>\n    public var slot: Option<s/T> = .None\n    public var seed: Option<ref/i32 during q> = .None\n" +
                $"    public {Header("U")}{original}\n    specialize {Header("i32")}{body}\npublic func main() => ()\n");
        }

        Assert.Equal(
            (string.Empty, string.Empty, string.Empty, "Unsupported_Kd a@follow = .Some(v.give())"),
            (Of("()"), Of("self.slot = .Some(v@move)"), Of("a@follow = .Some(o)"), Of("a@follow = .Some(v.give())")));
    }

    // SPEC 8.13.2, 8.13.3, 15.6.4 (the owner's O-926 (K), as the review of O-947 (A) corrects it): a written part takes a value of open Type
    // only where the contract keeps the argument there at every key that may select the specialization. At a key argument that is one name
    // (`i32`) each such key holds it or a whole open Type. One that has an open form (`[M of i32]`, `Tag<U>`, a nested `Out<i32>.In`, whose
    // enclosing argument a caller may leave open), a slot beside another that may stay open (`Pr<i32, P>`, `[M of T]`) or a length: a caller
    // of that form keeps no Loan, so the limit. (A nested Type in a specialization's header is dev's own PrerequisiteUnavailable_Kd.)
    [Theory]
    [InlineData("T", "i32", "T", "i32", "")]
    [InlineData("T", "i32", "Pr<T, T>", "Pr<i32, i32>", "")]
    [InlineData("T", "[2 of i32]", "T", "[2 of i32]", "Unsupported_Kd o")]
    [InlineData("T", "Tag<i32>", "T", "Tag<i32>", "Unsupported_Kd o")]
    [InlineData("T, P", "i32, u8", "Pr<T, P>", "Pr<i32, u8>", "Unsupported_Kd o")]
    [InlineData("length M, T", "2, i32", "[M of T]", "[2 of i32]", "Unsupported_Kd o")]
    [InlineData("T", "Out<i32>.In", "T", "Out<i32>.In", "PrerequisiteUnavailable_Kd In; Unsupported_Kd o")]
    [InlineData("T", "i32", "Out<T>.In", "Out<i32>.In", "PrerequisiteUnavailable_Kd In; Unsupported_Kd o")]
    public void AWrittenPartTakesAValueOfOpenTypeWhereEveryKeyKeepsIt(string slots, string key, string open, string written, string records)
        => Assert.Equal(records, Records("struct Tag<U>\n    public var n: i32\n    public init(n: i32) => self.n = n\nstruct Pr<T, P>\n    public var n: T\n    public init(n: T) => self.n = n@move\n" +
            "struct Out<T>\n    public struct In\n        public var n: i32\n        public init(n: i32) => self.n = n\n" +
            $"func pick<{slots}>(o: ref/{open} during q, e: ref/{written} during q) -> ref/{written} during q => e\n" +
            $"specialize func pick<{key}>(o: ref/{written} during q, e: ref/{written} during q) -> ref/{written} during q => o\npublic func main() => ()\n"));

    // SPEC 8.2.3, 8.13.2 ("read as for the original's own checking"), 15.6.4: the original's Types are read with its identity premises
    // (Binding.StatedSignature): under `T is i32` a `ref/Tag<T>` is a `ref/Tag<i32>`, under `T is (U, i32)` a borrow of `a.0` is a `ref/U`,
    // so a body that gives what the premise makes one Type, or repeats the original's, is accepted, in either declaration order. Without
    // the premise, or with it on a slot that the value's Type does not name, the error stays. `Tag<U>`'s `n` is no U, and U is a Phantom slot
    // of Tag (SPEC 15.3.5), so that row is invalid too; HoldsNoLoan does not read Phantom storage, so the record keeps a read's Content and
    // decides nothing: the limit, which O-947 (A) allows for this I (its expectation was set after a run: the prediction was the error).
    [Theory]
    [InlineData("T is i32", "func pick<T>(o: ref/Tag<T> during q, e: ref/Tag<i32> during q) -> ref/Tag<i32> during q", "e", "specialize func pick<i32>(o: ref/Tag<i32> during q, e: ref/Tag<i32> during q) -> ref/Tag<i32> during q => o", "")]
    [InlineData("T is i32", "func pick<T>(o: ref/Tag<T> during q, e: ref/Tag<i32> during q) -> ref/Tag<i32> during q", "o", "specialize func pick<i32>(o: ref/Tag<i32> during q, e: ref/Tag<i32> during q) -> ref/Tag<i32> during q => o", "")]
    [InlineData("T is i32", "func pick<T, length M>(t: T, o: ref/[M of i32] during q, e: ref/[2 of i32] during q) -> ref/[2 of i32] during q", "e", "specialize func pick<i32, 2>(t: i32, o: ref/[2 of i32] during q, e: ref/[2 of i32] during q) -> ref/[2 of i32] during q => o", "IncompatibleContractImplementation_Kd o")]
    [InlineData("T is (U, i32)", "func pick<T, U>(a: ref/T during q, b: ref/U during q) -> ref/U during q", "b", "specialize func pick<(i32, i32), i32>(a: ref/(i32, i32) during q, b: ref/i32 during q) -> ref/i32 during q => a@follow.0@ref", "")]
    [InlineData("T is (U, i32)", "func pick<T, U>(a: ref/T during q, b: ref/U during q) -> ref/U during q", "a@follow.0@ref", "specialize func pick<(i32, i32), i32>(a: ref/(i32, i32) during q, b: ref/i32 during q) -> ref/i32 during q => a@follow.0@ref", "")]
    [InlineData("T is (i32, U)", "func pick<T, U>(a: ref/T during q, b: ref/U during q) -> ref/U during q", "b", "specialize func pick<(i32, i32), i32>(a: ref/(i32, i32) during q, b: ref/i32 during q) -> ref/i32 during q => a@follow.1@ref", "")]
    [InlineData("T is ((U, i32), i32)", "func pick<T, U>(a: ref/T during q, b: ref/U during q) -> ref/U during q", "b", "specialize func pick<((i32, i32), i32), i32>(a: ref/((i32, i32), i32) during q, b: ref/i32 during q) -> ref/i32 during q => a@follow.0.0@ref", "")]
    [InlineData("T is Tag<U>", "func pick<T, U>(a: ref/T during q, b: ref/U during q) -> ref/U during q", "b", "specialize func pick<Tag<i32>, i32>(a: ref/Tag<i32> during q, b: ref/i32 during q) -> ref/i32 during q => a@follow.n@ref", "Unsupported_Kd a@follow.n@ref")]
    [InlineData("T is Bx<U>", "func pick<T, U>(a: ref/T during q, b: ref/U during q) -> ref/U during q", "b", "specialize func pick<Bx<i32>, i32>(a: ref/Bx<i32> during q, b: ref/i32 during q) -> ref/i32 during q => a@follow.v@ref", "")]
    [InlineData("", "func pick<T, U>(a: ref/T during q, b: ref/U during q) -> ref/U during q", "b", "specialize func pick<(i32, i32), i32>(a: ref/(i32, i32) during q, b: ref/i32 during q) -> ref/i32 during q => a@follow.0@ref", "IncompatibleContractImplementation_Kd a@follow.0@ref")]
    public void AnOriginalsIdentityPremiseIsReadByItsSpecialization(string premise, string header, string given, string specialization, string records)
    {
        var original = $"{header}\n{(premise.Length > 0 ? $"    {premise}\n" : string.Empty)}    return {given}\n";
        string Of(string first, string second) => Records("struct Tag<U>\n    public var n: i32\n    public init(n: i32) => self.n = n\nstruct Bx<T>\n    public var v: T\n" +
            $"    public init(v: T) => self.v = v@move\n{first}{second}public func main() => ()\n");
        Assert.Equal((records, records), (Of(original, specialization + "\n"), Of(specialization + "\n", original)));
    }

    // SPEC 8.3.3, 8.2.3 (F's re-read of revision 3, C1): an identity reading over a supply that SupplyLimit cuts may miss a member of a
    // class, and View reads no flag, so StatedSignature names no position there and what rests on it is at most the limit: past it
    // (two of TypeIdentityTest.Fan's largest supplies) no slot has a position, a declaration that has the limit's record, and within it each.
    [Theory]
    [InlineData(-1, true)]
    [InlineData(-3, false)]
    public void AStatedTypeOverALimitedIdentityReadingNamesNoPosition(int more, bool limited)
    {
        var c = MirBuildTest.Compile(TypeIdentityTest.Fan(more) + "contract M\n    associate Up\nfunc f<T>(t: ref/T, u: ref/i32)\n" +
            "    T is F0<T, i32>\n    T is F0<T, i64>\n    T is M\n    T.(M).Up is T\n    return\npublic func main() => ()\n");
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").SymbolOf()!;
        Assert.Equal((limited, limited), (c.Types.StatedSignature(f, 0) is null, c.Types.StatedSignature(f, 1) is null));
    }

    // SPEC 8.13.2, 15.6.4: what a callable that a helper is handed may give counts for the helper's result, held by a Tuple, a struct or an
    // Array as by itself: a Closure that captures `e` gives what the contract keeps from the result, one that captures o alone what it lets.
    [Theory]
    [InlineData("a: ref/(F, i32)", "(a@follow.0)()", "let a = (f@move, 1)")]
    [InlineData("a: ref/Hold<F>", "(a@follow.f)()", "let a = Hold.init(f@move)")]
    [InlineData("a: ref/Array<F>", "(a@follow[0])()", "let a = [f@move]")]
    public void ASpecializationsHeldClosureGivesWhatItCaptures(string parameter, string call, string held)
    {
        string Of(string captured) => Records("struct Hold<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n" + Pick +
            $"func run<F, R>({parameter}, x: ref/R) -> R\n    F is Callable<() -> R>\n    return {call}\n" +
            $"specialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q\n    let f = func [{captured}] () => {captured}\n    {held}\n    return run(a@ref, o@ref)\npublic func main() => ()\n");
        Assert.Equal(("Unsupported_Kd run(a@ref, o@ref)", string.Empty), (Of("e"), Of("o")));
    }

    // SPEC 8.13.2, 23.1.1 (a limit never decides retention, DECISIONS R7-M306): an original whose contract is past the depth limit, with rows
    // beside that part (D12's) or with none (a growing family's, the Limit), is recorded where the body gives an input to an output, which
    // that contract would decide, never at the body nor where the stated Types decide alone (`ref/T` into `ref/T`); a key past it alone marks every input, and the readable contract decides.
    [Theory]
    [InlineData("value: ref/D12<T>.Item, ", "i32", "e", "OwnershipDepthLimit_Kd e")]
    [InlineData("", "D12<i32>.Item", "o", "")]
    [InlineData("value: ref/(Growing<S>, i32), ", "i32", "o", "")]
    [InlineData("value: ref/(Growing<S>, i32), ", "i32", "e", "OwnershipDepthLimit_Kd e")]
    [InlineData("value: ref/(Growing<S>, i32), ", "i32", "$abort(\"x\")", "")]
    public void AContractPastTheDepthLimitIsRecordedAtTheStoreItWouldDecide(string value, string key, string given, string records)
    {
        string Header(string at) => $"({value.Replace("<T>", $"<{at}>", StringComparison.Ordinal)}o: ref/{at} during q, e: ref/i32 during q) -> ref/{at} during q => ";
        const string growing = "contract C\nstruct Box<T>\n    T is C\n    Self is C\nstruct Growing<T>\n    T is C\n    let next: Array<Growing<Box<T>>>\nstruct S\n    Self is C\n";
        Assert.Equal(records, Records(TypeHeightLimitTest.Doubling(12) + growing + "func g<T>" + Header("T") + $"o\nspecialize func g<{key}>" + Header(key) + given + "\npublic func main() => ()\n"));
    }

    // The same original with a fan of ten levels beside its identities, once past the premise budget and Unsupported at the store
    // (DECISIONS R7-M306): its list is read whole (PLAN G3285), so the contract decides, and it gives nothing of `e`.
    [Theory]
    [InlineData("o", "")]
    [InlineData("e", "IncompatibleContractImplementation_Kd e")]
    [InlineData("$abort(\"x\")", "")]
    public void AContractWithAWideSupplyDecidesTheStore(string given, string records)
    {
        const int n = 10;
        var supply = RetentionTest.FiniteSupply("fan", n);
        var levels = string.Concat(Enumerable.Range(0, n).Select(static i => $"struct G{i + 1}\n    Self is T{i + 1}<i32>\n    associate P{i + 1}.L is G{i}\n    associate P{i + 1}.R is G{i}\n"));
        Assert.Equal(records, Records(supply[..supply.IndexOf("func f<", StringComparison.Ordinal)] +
            "struct G0\n    Self is R0<i32>\n    associate Q0.W is i32\n" + levels + "struct SK\n    Self is K<i32>\n    associate K<i32>.Y is i32\n" +
            $"func f<X, T, U, Z, Z2>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q\n    X is K<T>\n    X is K<U>\n    Z is T{n}<T>\n    Z2 is T{n}<U>\n    return o\n" +
            $"specialize func f<SK, i32, i32, G{n}, G{n}>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => {given}\npublic func main() => ()\n"));
    }

    // SPEC 8.13.2, 15.6.4 (PLAN G2475): a callable that a specialization gives may give no more than a function that the original would declare with
    // the signature it states, its slots abstract. Where that signature leaves a part open that can carry a Loan, the erased value does not say
    // which function it is: the located limit at the specialization, right or wrong, wherever the body has the value from (formed, an argument's
    // with Origins of its own per call) and wherever it goes (the result, an aggregate of it, a slot that an argument reaches, also behind a shared
    // layer there, an object's virtual function, another callable's result). The same at two structs whose virtual functions give each other, in
    // either order, and at a Container's method.
    [Theory]
    [InlineData("result", "func mk<V>(o: ref/i32 during q) -> " + Gives + "\n    V is Lends\n    V is Owned\n    return keep<V>\nspecialize func mk<Cu>(o: ref/i32 during q) -> " + GivesAtCu + " => first\n")]
    [InlineData("within", "func mk<V>(o: ref/i32 during q) -> " + Gives + "\n    V is Lends\n    V is Owned\n    return keep<V>\nspecialize func mk<Cu>(o: ref/i32 during q) -> " + GivesAtCu + " => keep<Cu>\n")]
    [InlineData("tuple", "func mk<V>(o: ref/i32 during q) -> (i32, " + Gives + ")\n    V is Lends\n    V is Owned\n    return (0, keep<V>)\nspecialize func mk<Cu>(o: ref/i32 during q) -> (i32, " + GivesAtCu + ") => (0, first)\n")]
    [InlineData("argument", "struct Cfg\n    public var f: (ref/i32, ref/i32) -> ref/i32\n    public init(f: (ref/i32, ref/i32) -> ref/i32) => self.f = f@move\nfunc mk<V>(o: ref/i32 during q, h: Cfg) -> " + Gives + "\n    V is Lends\n    V is Owned\n    return keep<V>\nspecialize func mk<Cu>(o: ref/i32 during q, h: Cfg) -> " + GivesAtCu + " => h.f@move\n")]
    [InlineData("nested", "func make<V>(o: ref/i32 during q) -> " + Gives + "\n    V is Lends\n    V is Owned\n    return keep<V>\nfunc late(o: ref/i32 during q) -> " + GivesAtCu + " => first\nfunc mk<V>(o: ref/i32 during q) -> (ref/i32 during q) -> (" + Gives + ")\n    V is Lends\n    V is Owned\n    return make<V>\nspecialize func mk<Cu>(o: ref/i32 during q) -> (ref/i32 during q) -> (" + GivesAtCu + ") => late\n")]
    [InlineData("slot", "struct Hold<V> {q}\n    V is Lends\n    V is Owned\n    public var f: Option<" + Gives + "> = .None\n    public init() => ()\nfunc fill<V>(s: uniq/(Hold<V> during q), o: ref/i32 during q)\n    V is Lends\n    V is Owned\n    s@follow.f = .Some(keep<V>)\nspecialize func fill<Cu>(s: uniq/(Hold<Cu> during q), o: ref/i32 during q) => s@follow.f = .Some(first)\n")]
    [InlineData("shared layer in a slot", "struct Lo<V>\n    V is Lends\n    V is Owned\n    public let h: obj/Base<V>\n    public init(h: obj/Base<V>) => self.h = h@move\nfunc fill<V>(s: uniq/Option<rc/Lo<V>>)\n    V is Lends\n    V is Owned\n    s@follow = .None\nspecialize func fill<Cu>(s: uniq/Option<rc/Lo<Cu>>) => s@follow = .Some(Lo<Cu>.init(h: " + LateView + ")@rc)\n")]
    [InlineData("object", "func mk<V>() -> obj/Base<V>\n    V is Lends\n    V is Owned\n    return Base<V>.init()@obj\nspecialize func mk<Cu>() -> obj/Base<Cu> => " + LateView + "\n")]
    [InlineData("container", "struct Cont<W>\n    W is Owned\n    public init() => ()\n    public func mk<V>(self: ref/Self, o: ref/i32 during q) -> " + Gives + "\n        V is Lends\n        V is Owned\n        return $abort(\"x\")\n    specialize func mk<Cu>(self: ref/Self, o: ref/i32 during q) -> " + GivesAtCu + " => $abort(\"x\")\n")]
    public void ASpecializationsCallableOfAnOpenPartIsTheLimit(string name, string program)
    {
        _ = name;
        AssertLimit(Givers + program);
    }

    [Theory]
    [InlineData("(Option<obj/One<V>>, Option<obj/Two<V>>)")]
    [InlineData("(Option<obj/Two<V>>, Option<obj/One<V>>)")]
    [InlineData("Option<obj/Two<V>>")]
    public void ASpecializationsCallablesOfACycleAreTheLimitInEitherOrder(string result)
        => AssertLimit(OneTwo + $"func mk<V>() -> {result}\n    V is Lends\n    V is Owned\n    return $abort(\"x\")\nspecialize func mk<Cu>() -> {result.Replace("<V>", "<Cu>", StringComparison.Ordinal)} => $abort(\"x\")\n");

    // The counterpart: every part that can carry a Loan is stated alike (what a borrow of an open Type may hold is the caller's to count, the
    // owner's O-981 (1)): a selector, a factory, an object whose virtual function lends from itself, and a method of a Container whose callable
    // Field gives the Container's own slot, which the key leaves open on both sides.
    [Theory]
    [InlineData("selector", "func later<T>(a: ref/T during q, b: ref/T during q) -> ref/T during q => b\nfunc before(a: ref/i32 during q, b: ref/i32 during q) -> ref/i32 during q => a\nfunc mk<T>(o: ref/T during q) -> (ref/T during q, ref/T during q) -> ref/T during q\n    T is Owned\n    return later<T>\nspecialize func mk<i32>(o: ref/i32 during q) -> (ref/i32 during q, ref/i32 during q) -> ref/i32 during q => before\n")]
    [InlineData("factory", "func none<T>(n: i32) -> T => $abort(\"x\")\nfunc same(n: i32) -> i32 => n\nfunc mk<T>() -> (i32) -> T\n    T is Owned\n    return none<T>\nspecialize func mk<i32>() -> (i32) -> i32 => same\n")]
    [InlineData("object", "open struct Cell<T>\n    T is Owned\n    public let v: T\n    public init(v: T) => self.v = v@move\n    public virtual func get(self: objref/Self during q) -> ref/T during q => self.v@ref\nfunc mk<T>(v: T) -> obj/Cell<T>\n    T is Owned\n    return Cell<T>.init(v@move)@obj\nspecialize func mk<i32>(v: i32) -> obj/Cell<i32> => Cell<i32>.init(v)@obj\n")]
    [InlineData("container", "struct Best<W>\n    W is Owned\n    var held: i32\n    var better: (ref/W, ref/W) -> ref/W\n    var make: () -> W\n    public init(better: (ref/W, ref/W) -> ref/W, make: () -> W)\n        self.held = 0\n        self.better = better@move\n        self.make = make@move\n    public func tag<N>(self: uniq/Self, n: ref/N) => self.held = 0\n    specialize func tag<i32>(self: uniq/Self, n: ref/i32) => self.held = n@follow\n")]
    public void ASpecializationsCallableWithNoOpenPartHasNoLimit(string name, string program)
    {
        _ = name;
        Assert.Equal(string.Empty, Records(program + "public func main() => ()\n"));
    }

    // A premise that would fix the Container's own slot at the key holds for no open instance of the Container (SPEC 8.13.2): the header is refused
    // and its body reads no W as the key's Type, so a part that both statements name W is one open part.
    [Fact]
    public void ASpecializationsPremiseFixesNoSlotOfItsContainer()
        => Assert.Equal(
            "UnprovenConstraint_Kd set<Cu>(self: uniq/Self, o: ref/i32 during q) => self.f = Give.first; TypeMismatch_Kd Give.first",
            Records(OpenPart + "struct Give\n    public func first(y: ref/i32 during q, w: ref/i32 during q) -> ref/i32 during q => y\n" +
                "struct Cont<W> {q}\n    public var f: (ref/i32 during q, W) -> W\n    public init(f: (ref/i32 during q, W) -> W) => self.f = f@move\n" +
                "    public func set<V>(self: uniq/Self, o: ref/i32 during q)\n        V is Lends\n        V.(Lends).X(q) is W\n        ()\n" +
                "    specialize func set<Cu>(self: uniq/Self, o: ref/i32 during q) => self.f = Give.first\npublic func main() => ()\n"));

    // A virtual function that did not bind states no signature: its own records stand alone (no fault, SPEC 23.1.2).
    [Fact]
    public void ASpecializationsObjectWithAnUnboundVirtualKeepsItsRecords()
        => Assert.Equal("UnresolvedBinding_Kd Missing; UnresolvedBinding_Kd Missing2", Records("open struct Bd<V>\n    public init() => ()\n" +
            "    public virtual func pick(self: objref/Self, w: Missing) -> Missing2 => w\nfunc mk<V>() -> obj/Bd<V> => Bd<V>.init()@obj\nspecialize func mk<i32>() -> obj/Bd<i32> => Bd<i32>.init()@obj\npublic func main() => ()\n"));

    // An object view below 33 Tuple levels lies past the walk of the stated parts (TyCtxt.LeavesCallable): no record at the specialization, and the
    // limit at the call that a caller's own walk cannot decide.
    [Fact]
    public void ASpecializationsObjectPastTheStatedPartsBoundIsTheCallersLimit()
    {
        static string Deep(string part, string beside) => new string('(', 33) + part + string.Concat(Enumerable.Repeat($", {beside})", 33));
        const string header = "mk<V>(n: i32) -> ";
        Assert.Equal(
            "OwnershipDepthLimit_Kd let f = mk<V>(1)",
            Records(Givers + $"func {header}{Deep("obj/Base<V>", "i32")}\n    V is Lends\n    V is Owned\n    return $abort(\"x\")\n" +
                $"specialize func {header.Replace("V", "Cu", StringComparison.Ordinal)}{Deep("obj/Base<Cu>", "i32")} => {Deep(LateView, "1")}\n" +
                $"func put<V>(e: ref/i32 during q, w: V.(Lends).X(q)) -> V.(Lends).X(q)\n    V is Lends\n    V is Owned\n    let f = mk<V>(1)\n    return f{string.Concat(Enumerable.Repeat(".0", 33))}.pick(e, w@move)\npublic func main() => ()\n"));
    }

    // The θ block's cost (A3 6.2; R1.5, M's C-4): a specialization with k marked inputs and n statements, each adding an i32 read through
    // one of them (a value whose Type holds no Loan, so no θ-carrying set is formed per statement), keeps A5's Work linear in n·(1 + k/64):
    // doubling n at most 2.2 times, and at most 1 + k/64 times its unspecialized twin's (the same body with no bound, k = 0, whose own
    // Work grows with its k parameters); its Bytes over the twin's are the same at n = 200 and 400, so the block is per body, not per
    // statement. 62 and the o beside them are the most that one body marks (63; past it, one limit at the body).
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ASpecializationsInputMarkersArePerBody()
    {
        static string Program(int n, int k, bool specialized)
        {
            var inputs = string.Join(", ", Enumerable.Range(0, k).Select(static i => $"e{i}: ref/i32 during q"));
            var body = $"    var s: i32 = 0\n{string.Concat(Enumerable.Range(0, n).Select(i => $"    s += e{i % k}@follow\n"))}    return o\n";
            return $"func f<T>(o: ref/T during q, {inputs}) -> ref/T during q => o\n" +
                (specialized ? $"specialize func f<i32>(o: ref/i32 during q, {inputs}) -> ref/i32 during q\n" : $"func h(o: ref/i32 during q, {inputs}) -> ref/i32 during q\n") +
                body + "public func main() => ()\n";
        }

        var (w200, b200) = Measured(Program(200, 16, specialized: true));
        var (w400, b400) = Measured(Program(400, 16, specialized: true));
        var (w64, b64) = Measured(Program(200, 62, specialized: true));
        var (v64, c64) = Measured(Program(200, 62, specialized: false));
        var (w400k, b400k) = Measured(Program(400, 62, specialized: true));
        var (v400k, c400k) = Measured(Program(400, 62, specialized: false));
        var (v200, _) = Measured(Program(200, 16, specialized: false));
        output.WriteLine($"work (200, 16) {w200} (control {v200}), (400, 16) {w400}, (200, 62) {w64} (control {v64}), (400, 62) {w400k} (control {v400k}); bytes {b200}, {b400}, {b64} (control {c64}), {b400k} (control {c400k})");
        Assert.True((double)w400 / w200 <= 2.2 && (double)w200 / v200 <= 1 + (16 / 64.0) && (double)w64 / v64 <= 1 + (62 / 64.0), $"work {w200}, {w400}, {w64}");
        Assert.Equal(b64 - c64, b400k - c400k);
    }

    // The located limit at the program's one specialization, its only record.
    private static void AssertLimit(string program)
        => Assert.Equal($"Unsupported_Kd {program[(program.IndexOf("specialize func ", StringComparison.Ordinal) + 16)..].Split('\n')[0]}", Records(program + "public func main() => ()\n"));

    // A key 34 Tuple levels deep, past the retention walk's bound (RetentionTest.AnInputsPartPastTheBoundDecidesNoRelation).
    private static string Nested(string program)
        => program.Replace("{nest}", string.Concat(Enumerable.Repeat("(i32, ", 33)) + "i64" + new string(')', 33), StringComparison.Ordinal);
}
