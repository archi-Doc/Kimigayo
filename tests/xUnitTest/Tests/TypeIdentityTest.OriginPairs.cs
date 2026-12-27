// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// PLAN G1418-O1 (SPEC 8.2.3, 15.2.2, 15.6.5): two Types that differ in Origins alone are one exactly where each pair of their Origins is proven
// equal in the view, whether or not a Type-identity premise stands in it: by `outlives` both ways (a chain, or `static`, included), never by
// one direction, by one pair of two, or by the bounds of a `var` region (`var-*-i`). The view is the scope's: a nested body reads the
// function around it, never the reverse. The same proof answers `T is U`, its negation, a concrete conformance and a premise of a
// parameter; two premises that it makes one are one candidate (`two-prem-v`). The function references pick the only candidate left (forms
// eqid, eqst, eqmt, eqml and noceq), whatever the order of the clauses and of the declarations.
public partial class TypeIdentityTest
{
    private const string OriginPair =
        "contract Has<E>\n    associate Z\n    func get(self: ref/Self) -> i32\nstruct E {p}\n    Self is Has<ref/i32 during p>\n    associate Z is i32\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\n    public func get(self: ref/Self) -> i32 => 0\n" +
        "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
        "func has<T>(x: Option<T>, n: ref/i32 during k) -> i32\n    T is Has<ref/i32 during k>\n    return n@follow\nfunc hasr<T>(x: ref/T, n: ref/i32 during k) -> i32\n    T is Has<ref/i32 during k>\n    return n@follow\n" +
        "func same<T, U>(x: Option<T>, y: Option<U>) -> i32\n    T is U\n    return 0\nfunc diff<T, U>(x: Option<T>, y: Option<U>) -> i32\n    T is not U\n    return 0\n";

    private const string OriginPairReference =
        "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
        "func f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\n";

    // SPEC 8.2.3, 8.3.2, 15.2.3 (PLAN G3285): a declaration's premises are whole before its body is read, so a use adds none, and an
    // unresolved projection's Origins are its class's in the view, however many identities stand between the two (AddKeyPremises). Each
    // valid program (-v) with its invalid twin (-i).
    // key-*: `Self.(Tree).N is Owned` of a Type two names, two Contracts, a cycle, a family's application or a proven-equal Origin away
    // (key-origin-i: equal modulo Origins alone), of another Type of the class, one or two Contracts below a premise (key-below, key-deep: no list
    // holds it, AddClassPremises), and an Origin that a deeper identity bounds. own-*: that join proves no identity itself, whose
    // Origins the declaration's own relations compare: `T.(P).X.(Q).Z` and `U.(Q).Z` are one Type for what both are said to be, which
    // `origin a == c` alone allows. again-*: the identity table asks for an Origin while it is built, and the join waits for it. read-*: it asks while
    // it is read (a family's own application beside its instance), and the join waits too: the premises' own error, that V(o) is an Option and a Gq, which
    // Option is not (8.3.2), or a false closed clause elsewhere, is the one record, and without it there is none. bad-*: a class
    // in error joins nothing, and what misses it rests on its record. func-*: two spellings of one Function Type are one argument (SPEC
    // 15.6.1). order-*: one answer with no use before the call, with one before it and with one behind it.
    public static TheoryData<string, string, string> UsesThatSupplyNothingRows()
    {
        const string Trees = "contract Tree\n    associate N\ncontract OTree: Tree\n    Self.(Tree).N is Owned\ncontract P\n    associate X\ncontract Q\n    associate Z\n" +
            "contract R<V>\n    associate Y\ncontract L\n    associate Item(o)\ncontract L1: L\n    Self.(L).Item(static) is OTree\n    associate L.Item(o) is Tree\n" +
            "contract P0: P\n    Self.(P).X is Tree\ncontract P1: P\n    Self.(P).X is OTree\ncontract P2: P\n    Self.(P).X is P0\ncontract P3: P\n    Self.(P).X is P1\n";
        const string Functions = "contract W<A>\n    associate I\ncontract W2<A>\n    associate J is W<A>\ncontract G\nfunc need<Y>(y: ref/Y) -> i32\n    Y is G\n    return 0\n";
        const string Steps = "contract D4\n    associate X4\ncontract D3\n    associate X3 is D4\ncontract D2\n    associate X2 is D3\ncontract D1\n    associate X1 is D2\n" +
            "func need<Y>(y: ref/Y) -> i32\n    Y is D4\n    return 0\n";
        const string Origins = "p: ref/i32 during a, q: ref/i32 during c";
        const string Relation = "UnprovenOriginRelation_Kd: ";
        const string Proof = "UnprovenConstraint_Kd: ";
        var rows = new TheoryData<string, string, string>();
        foreach (var (row, types, premises, valid, invalid, held) in new[]
        {
            ("key-via", "T, U, V", "T is P|T.(P).X is U|T.(P).X is V", "U is OTree", "U is Tree", "V"),
            ("key-two", "T, U, V", "T is P|U is Q|T.(P).X is U|U.(Q).Z is V", "V is OTree", "V is Tree", "T.(P).X.(Q).Z"),
            ("key-cycle", "T", "T is P|T.(P).X is T", "T is OTree", "T is Tree", "T.(P).X.(P).X"),
            ("key-family", "T, V", "T is L1", "V is T.(L).Item(static)", "V is T.(L).Item(a)", "V"),
            ("key-below", "T, V", "T is P|V is T.(P).X", "T is P1", "T is P0", "V"),
            ("key-deep", "T, U, V", "T is P|T.(P).X is P|T.(P).X is U|U.(P).X is V", "T is P3", "T is P2", "V"),
            ("key-origin", "T, U", "T is R<ref/i32 during a>|T is R<ref/i32 during c>|T.(R<ref/i32 during c>).Y is Tree|U is OTree|T.(R<ref/i32 during a>).Y is U",
                "origin a == c", "origin a outlives c", "T.(R<ref/i32 during c>).Y"),
            ("again", "T, U, V", "T is P|T is Q|T.(P).X is U|T.(P).X is V|T.(Q).Z is ref/i32 during a|T.(Q).Z is ref/i32 during c|origin a == c",
                "U is OTree", "U is Tree", "V"),
        })
        {
            Held(row + "-v", types, $"{premises}|{valid}", held, string.Empty);
            Held(row + "-i", types, $"{premises}|{invalid}", held, Relation);
        }

        foreach (var (row, projection) in new[] { ("bad-same-i", "T.(P).X"), ("bad-other-i", "T.(Q).Z") })
        {
            var premises = $"T is P|T is Q|U is OTree|T.(P).X is U|T.(P).X is V|{projection} is Option<string>|{projection} is Option<i32>";
            Held(row, "T, U, V", premises, "V", $"InvalidConstraint_Kd: {projection} is Option<i32>");
        }

        foreach (var (row, types, premises, last) in new[]
        {
            ("own-congruent", "T, U", "T is P|U is Q|T.(P).X is U|T.(P).X.(Q).Z is ref/i32 during a", "U.(Q).Z is ref/i32 during c"),
            ("own-self", "T, U", "T is P|T.(P).X is U|T.(P).X is ref/i32 during a", "U is ref/i32 during c"),
            ("own-pair", "T, U", "T is P|U is Q|T.(P).X is U.(Q).Z|T.(P).X is ref/i32 during a", "U.(Q).Z is ref/i32 during c"),
        })
        {
            Add(row + "-v", Trees, $"{types}>({Origins}", $"{premises}|{last}|origin a == c", "return 0", string.Empty);
            Add(row + "-i", Trees, $"{types}>({Origins}", $"{premises}|{last}", "return 0", Proof + last);
        }

        foreach (var (twin, relation) in new[] { ("-v", "|origin a outlives b"), ("-i", string.Empty) })
        {
            // V is `ref/i32 during a` through a key that names S's projection by T's.
            const string Use = "let w: Option<ref/V during b> = .None";
            Add("key-congruent" + twin, Trees, "T, S, V>(p: ref/i32 during a, q: ref/i32 during b", $"T is P|S is Q|T.(P).X is S|V is T.(P).X.(Q).Z|S.(Q).Z is ref/i32 during a{relation}", Use + "|return 0", Refused(twin, Relation + Use));
        }

        foreach (var (twin, bound, argument, input) in new[] { ("-v", "ref/i32 during a", "A", "ref/i32"), ("-i", "i32", "B", "uniq/i32") })
        {
            const string Use = "let w: Option<ref/(ref/i32 during a) during q> = .None";
            var closed = $"let n: Option<ref/T.(W2<({input}) -> i32>).J.(W<({input}) -> i32>).I> = .None";
            var bounds = $"T is P|U is Q|T.(P).X is U|U.(Q).Z is R<{bound}>";
            Add("key-bound" + twin, Trees, "T, U>(p: ref/i32 during a, y: ref/T.(P).X.(Q).Z during q", bounds, Use + "|return 0", Refused(twin, Relation + Use));
            const string Facts = "T is W2<(ref/i32, A) -> i32>|T is W2<(ref/i32, B) -> i32>|T.(W2<(ref/i32, A) -> i32>).J is U|U is G";
            var header = $"T, A, B, U>(u: ref/T.(W2<(ref/i32, {argument}) -> i32>).J";
            Add("func-fact" + twin, Functions, header, Facts, "return need(u)", Refused(twin, Proof + "return need(u)"));
            Add("func-closed" + twin, Functions, "T>(i: ref/T.(W2<(ref/i32) -> i32>).J", "T is W2<(ref/i32) -> i32>", closed + "|return 0", Refused(twin, Proof + closed));
        }

        foreach (var (row, parent, clauses, record) in new[]
        {
            ("read-v", string.Empty, "V(o) is Gq", string.Empty),
            ("read-clash-i", string.Empty, "V(o) is Gq|V(o) is Self.(Fam).W(o)", "InvalidConstraint_Kd: contract Pr: Fam"),
            ("read-turned-i", string.Empty, "V(o) is Self.(Fam).W(o)|V(o) is Gq", "InvalidConstraint_Kd: contract Pr: Fam"),
            ("read-far-i", ", Bad", "V(o) is Gq", "UnsatisfiedConstraint_Kd: Foo is Mark"),
        })
        {
            var source = $"contract Mark\nstruct Foo\n    public init() => ()\n{(parent.Length == 0 ? string.Empty : "contract Bad\n    Foo is Mark\n")}" +
                "contract Fam\n    associate V(a)\n    associate W(a)\n    associate Z(a)\ncontract Gam\n    associate H(a)\n    associate G(a)\n" +
                $"contract Gq: Gam{parent}\n    associate Gam.H(u) is Self.(Gam).H(static)\n    associate Gam.G(u) is Self.(Gam).H(static)\n" +
                $"contract Pr: Fam\n    associate Fam.W(o) is Option<Self.(Fam).Z(o)>\n    associate Fam.{clauses.Replace("|", "\n    associate Fam.", StringComparison.Ordinal)}\n" +
                "func h<T>(x: ref/T.(Fam).V(z), q: ref/i32 during z) -> ()\n    T is Pr\n    ()\npublic func main() => ()\n";
            rows.Add(row, source, record);
        }

        foreach (var (twin, last) in new[] { ("-v", ".(D3).X3"), ("-i", string.Empty) })
        {
            const string Use = "let a: Option<ref/T.(D1).X1.(D2).X2.(D3).X3.(D4).X4> = .None";
            const string Call = "let r = need(u)";
            foreach (var (row, body) in new[] { ("order-none", $"{Call}|return r"), ("order-before", $"{Use}|{Call}|return r"), ("order-behind", $"{Call}|{Use}|return r") })
            {
                Add(row + twin, Steps, "T, U>(u: ref/U", $"T is D1|T.(D1).X1.(D2).X2{last} is U", body, Refused(twin, Proof + Call));
            }
        }

        return rows;

        // One use whose Type holds `held`'s N behind a borrow: well formed where N's Origins outlive it.
        void Held(string row, string types, string premises, string held, string records)
        {
            var use = $"let w: Option<ref/{held}.(Tree).N during b> = .None";
            Add(row, Trees, $"{types}>({Origins}, b: ref/i32", premises, use + "|return 0", records == Relation ? Relation + use : records);
        }

        void Add(string row, string contracts, string header, string premises, string body, string records)
            => rows.Add(row, $"{contracts}func f<{header}) -> i32\n    {$"{premises}|{body}".Replace("|", "\n    ", StringComparison.Ordinal)}\npublic func main() => ()\n", records);

        static string Refused(string twin, string record) => twin == "-i" ? record : string.Empty;
    }

    [Theory]
    [InlineData("conf-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return has<E during a>(.None, y)\n", "")]
    [InlineData("conf-swap-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    origin a outlives b\n    return has<E during a>(.None, y)\n", "")]
    [InlineData("conf-ab-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    return has<E during a>(.None, y)\n", "UnprovenConstraint_Kd: return has<E during a>(.None, y)")]
    [InlineData("conf-ba-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    return has<E during a>(.None, y)\n", "UnprovenConstraint_Kd: return has<E during a>(.None, y)")]
    [InlineData("ref-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<ref/i32 during a, ref/i32 during b>(.None, .None)\n", "")]
    [InlineData("ref-exch-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<ref/i32 during b, ref/i32 during a>(.None, .None)\n", "")]
    [InlineData("inv-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "")]
    [InlineData("inv-ab-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("inv-static-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives static\n    origin b outlives static\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "")]
    [InlineData("inv-static-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives static\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("chain-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives c\n    origin c outlives a\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "")]
    [InlineData("chain-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives c\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("two-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<(ref/i32 during a, ref/i32 during c), (ref/i32 during b, ref/i32 during c)>(.None, .None)\n", "")]
    [InlineData("two-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<(ref/i32 during a, ref/i32 during c), (ref/i32 during b, ref/i32 during a)>(.None, .None)\n", "UnprovenConstraint_Kd: return same<(ref/i32 during a, ref/i32 during c), (ref/i32 during b, ref/i32 during a)>(.None, .None)")]
    [InlineData("not-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return diff<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "NoApplicableOverload_Kd: return diff<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("prem-v", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    origin a outlives b\n    origin b outlives a\n    return has<W>(.None, y)\n", "")]
    [InlineData("prem-i", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    origin a outlives b\n    return has<W>(.None, y)\n", "UnprovenConstraint_Kd: return has<W>(.None, y)")]
    [InlineData("two-prem-v", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    W is Has<ref/i32 during b>\n    origin a outlives b\n    origin b outlives a\n    return w.get()\n", "")]
    [InlineData("two-prem-i", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    W is Has<ref/i32 during b>\n    origin a outlives b\n    return w.get()\n", "AmbiguousBinding_Kd: return w.get()")]
    [InlineData("let-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    let e = E.init(x)\n    return hasr(e@ref, y)\n", "")]
    [InlineData("let-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    let e = E.init(x)\n    return hasr(e@ref, y)\n", "UnprovenConstraint_Kd: return hasr(e@ref, y)")]
    [InlineData("var-late-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    var e = E.init(y)\n    let n = hasr(e@ref, y)\n    e = E.init(x)\n    return n\n", "UnprovenConstraint_Kd: let n = hasr(e@ref, y)")]
    [InlineData("var-early-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    var e = E.init(y)\n    e = E.init(x)\n    return hasr(e@ref, y)\n", "UnprovenConstraint_Kd: return hasr(e@ref, y)")]
    [InlineData("inner-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    let c = func () -> i32 => same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n    return c()\n", "")]
    [InlineData("outer-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    func m(p: ref/i32 during c, q: ref/i32 during d) -> i32\n        origin c outlives d\n        origin d outlives c\n        return 0\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("eqid-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives q1\n    origin q1 outlives p1\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqid-exch-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin q1 outlives p1\n    origin p1 outlives q1\n    let g: (Inv<ref/i32 during q1>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqst-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives static\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during static>, Inv<ref/i32 during static>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqst-exch-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives static\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqml-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives q1\n    let w = if c => p else => q\n    let g: (Inv<ref/i32 during w>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqmt-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives q1\n    var v = p\n    var w = v\n    w = q\n    let g: (Inv<ref/i32 during w>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    v = p\n    return 0\n", "")]
    [InlineData("noceq-v", OriginPairReference + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    var j: Option<D{x}> = .None\n    var k: Option<D{y}> = .None\n        origin x.s == y.s\n    let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>) -> i32 = f\n    return 0\n", "")]
    [InlineData("one-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: U, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    origin r outlives p\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during r>, Inv<ref/i32 during r>) -> i32 = f\n    return 0\n", "")]
    [InlineData("one-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: U, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during r>, Inv<ref/i32 during r>) -> i32 = f\n    return 0\n", "AmbiguousBinding_Kd: let g: (Inv<ref/i32 during p>, Inv<ref/i32 during r>, Inv<ref/i32 during r>) -> i32 = f")]
    public void TypesThatDifferInOriginsAloneAreOneWhereEachPairIsProvenEqual(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1418-O1]", program + "()", records);

    // SPEC 8.2.3, 8.5.3 (PLAN G3285): families bound to each other, or to themselves with their Origins turned, are one Type at each application, and
    // every spelling of it has one form, whichever Contract and whichever family stands first and whether or not a premise names one application:
    // the call's fit compares two forms. Fail-before (both clauses in the supply): InternalInvariant_Kd at the call. A family that is built of
    // itself is the premises' own error, and Y is another Type.
    [Theory]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("Y Z X", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("X Z Y", "Z(o, p) is Self.(Fam).X(o, p)|X(o, p) is Self.(Fam).Z(o, p)", "X", "", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)", "X", "", "")]
    [InlineData("X Z Y", "Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "    T.(Fam).X(e, f) is Q\n", "")]
    [InlineData("Y Z X", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "    T.(Fam).Z(e, f) is Q\n", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(p, o)|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("Y Z X", "X(o, p) is Self.(Fam).Z(p, o)|Z(o, p) is Self.(Fam).Y(o, p)|Y(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(p, o)|Z(o, p) is Self.(Fam).X(o, p)", "X", "    T.(Fam).Z(f, e) is Q\n", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).X(p, o)", "X", "    T.(Fam).X(e, f) is Q\n", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "Y", "", "NoApplicableOverload_Kd: h<T>(x, q, r)")]
    [InlineData("X Z Y", "X(o, p) is Option<Self.(Fam).Z(p, o)>|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "InvalidConstraint_Kd: func h<T>(x: ref/T.(Fam).X(z, y), q: ref/i32 during z, r: ref/i32 during y) -> () | InvalidConstraint_Kd: func g<T>(x: ref/T.(Fam).X(e, f), q: ref/i32 during e, r: ref/i32 during f) -> ()")]
    public void FamiliesBoundToEachOtherHaveOneForm(string families, string clauses, string parameter, string premise, string records)
    {
        var bound = clauses.Split('|');
        var contracts = string.Concat(bound.Select(static (clause, i) => $"contract P{i}: Fam\n    associate Fam.{clause}\n"));
        var premises = string.Concat(bound.Select(static (_, i) => $"    T is P{i}\n"));
        var named = string.Concat(families.Split(' ').Select(static name => $"    associate {name}(a, b)\n"));
        var program = $"contract Q\n    associate N\ncontract Fam\n{named}{contracts}" +
            $"func h<T>(x: ref/T.(Fam).{parameter}(z, y), q: ref/i32 during z, r: ref/i32 during y) -> ()\n{premises}    ()\n" +
            $"func g<T>(x: ref/T.(Fam).X(e, f), q: ref/i32 during e, r: ref/i32 during f) -> ()\n{premises}{premise}    h<T>(x, q, r)\n    ()\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"{families}: {clauses} [G3285]", program, records);
    }

    [Theory]
    [MemberData(nameof(UsesThatSupplyNothingRows))]
    public void AUseSuppliesNoPremise(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, source, records);
}
