// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.1.2 (DECISIONS BU-69): a fit record with no Unbound end rests on a failed contract only when that contract could prove it: its
// bound clauses, or one repair of a failed clause whose free end ranges over the Origins visible at that clause, read wherever the premise
// extraction reads the contract (R1, a Type's premises substituted). The forms are bu85's design and review probes, each with a repair or
// valid twin where it has one: the first rows report the twin's record (independent), the rest stay derived (dependent).
public partial class OriginRelationDiagnosticTest
{
    // A function returning a pair binder's value whose Origin slot exists only in the binder's borrow cases.
    private const string PairReturn = "func g<s/T>(a: ref/i32, b: ref/i32, c: ref/i32, x: s{b}/T) -> s{a}/T\n    s is owner or ref\n" +
        "    T is Copy\n";

    // The same with an input whose pair layer makes `d` outlive `e` only in the borrow cases (the re-review's form).
    private const string PairCondition = "func g<s/T>(a: ref/i32, d: ref/i32, e: ref/i32, y: ref{e}/s{d}/T, x: s{d}/T) -> s{a}/T\n" +
        "    s is owner or ref\n    T is Copy\n";

    // A body whose Function value c returns the meet of a pair input's per-call Origin, where s is a borrow, and the deferred `static` of
    // its result slot, where s is an owner (SPEC 15.4.3, 15.4.4), over a region r that has no answer before Final.
    private const string DeferredOf = "(s/i32, Option<ref{r}/i32>) -> ";

    private const string DeferredFrame = "func g<s/T>(p: ref{static}/i32, x: s/i32, k: Option<ref{static}/i32>, b: uniq/Box{static}) -> i32\n" +
        "    s is owner or ref\n    T is Owned\n    var r = p\n";

    private const string DeferredC = DeferredFrame + "    let c: " + DeferredOf;

    private const string DeferredEnd = "    r = p\n    return 0\n";

    private const string BoxOf = "struct Box {origin a}\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n";

    private const string InvOf = BoxOf + "struct Inv {origin a}\n    public let f: (ref{a}/i32) -> ref{a}/i32\n" +
        "    public init(f: (ref{a}/i32) -> ref{a}/i32) => self.f = f@move\n";

    /// <summary>Gets each form with a failed contract and its Origin records, with its repair or valid twin (or null) and the twin's.</summary>
    public static TheoryData<string, string[], string?, string[]> FailedContracts => new()
    {
        // a-base-method (twin a-base-method-valid)
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\nopen struct B<T>\n    public init() => ()\n" +
            "struct D {origin a} : B<(ref{a}/C, i32)>\n    public init() : base() => ()\n" +
            "    public func m(self: ref/Self, l: ref/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"],
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\nopen struct B<T>\n    public init() => ()\n" +
            "struct D {origin a} : B<(ref{a}/C{a}, i32)>\n    public init() : base() => ()\n" +
            "    public func m(self: ref/Self, l: ref/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"]
        },
        // a-base-method-dep (twin a-base-method-dep-r1: the base's `b outlives a` is D's published formation, which m assumes; O-819 (B))
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\nopen struct B<T>\n    public init() => ()\n" +
            "struct D {origin a, origin b} : B<(ref{a}/C, i32)>\n" +
            "    public init() : base() => ()\n" +
            "    public func m(self: ref/Self, l: ref{b}/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"],
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\nopen struct B<T>\n    public init() => ()\n" +
            "struct D {origin a, origin b} : B<(ref{a}/C{b}, i32)>\n" +
            "    public init() : base() => ()\n" +
            "    public func m(self: ref/Self, l: ref{b}/i32) -> ref{a}/i32 => l\n",
            []
        },
        // a-fn-clause (twin a-fn-clause-valid)
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, l: ref/i32) -> ref{a}/i32\n    origin b outlives zz\n    return l\n",
            ["UnprovenOriginRelation_Kd l"],
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, l: ref/i32) -> ref{a}/i32\n    origin b outlives a\n    origin a outlives b\n    return l\n",
            ["UnprovenOriginRelation_Kd l"]
        },
        // a-fn-out-indep (twin a-fn-out-indep-valid)
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, c: ref/i32) -> ref{a}/i32\n    origin zz outlives c\n" +
            "    return b\n",
            ["UnprovenOriginRelation_Kd b"],
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, c: ref/i32) -> ref{a}/i32\n    origin a outlives c\n" +
            "    return b\n",
            ["UnprovenOriginRelation_Kd b"]
        },
        // r-dir-left (twin r-dir-left-valid)
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, l: ref/i32) -> ref{a}/i32\n    origin a outlives zz\n    return l\n",
            ["UnprovenOriginRelation_Kd l"],
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, l: ref/i32) -> ref{a}/i32\n    origin a outlives static\n    return l\n",
            ["UnprovenOriginRelation_Kd l"]
        },
        // r-m-unnameable (twin r-m-unnameable-valid)
        {
            "struct D {origin a}\n    origin zz outlives a\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"],
            "struct D {origin a}\n    origin static outlives a\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"]
        },
        // r-m-whole (twin r-m-unnameable-valid)
        {
            "struct D {origin a}\n    origin zz outlives yy\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"],
            "struct D {origin a}\n    origin static outlives a\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"]
        },
        // r-nest-unnameable (twin r-nest-unnameable-valid)
        {
            "func g(a: ref/i32) -> ref{a}/i32\n    origin zz outlives a\n" +
            "    func inner(l: ref/i32) -> ref{a}/i32 => l\n    return a\n",
            ["UnprovenOriginRelation_Kd l"],
            "func g(a: ref/i32) -> ref{a}/i32\n    origin static outlives a\n" +
            "    func inner(l: ref/i32) -> ref{a}/i32 => l\n    return a\n",
            ["UnprovenOriginRelation_Kd l"]
        },
        // n2-indep (twin n2-indep-noclause)
        {
            "func g(a: ref/i32) -> ref{a}/i32\n    origin zz outlives a\n" +
            "    func inner(l: ref/i32, k: ref/i32) -> ref{a}/i32\n        origin yy outlives k\n" +
            "        return l\n    return a\n",
            ["UnprovenOriginRelation_Kd l"],
            "func g(a: ref/i32) -> ref{a}/i32\n    func inner(l: ref/i32, k: ref/i32) -> ref{a}/i32\n" +
            "        return l\n    return a\n",
            ["UnprovenOriginRelation_Kd l"]
        },
        // m2-indep
        {
            "struct D {origin a}\n    origin zz outlives a\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32, k: ref/i32) -> ref{a}/i32\n" +
            "        origin yy outlives k\n        return l\n",
            ["UnprovenOriginRelation_Kd l"],
            null,
            []
        },
        // g-guessed-method
        {
            "struct D {origin a}\n    origin a outlives static and\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"],
            null,
            []
        },
        // c-store-failed (twin c-store-static)
        {
            "func use(p: uniq/i32, q: uniq/uniq{p}/i32) -> i32\n    origin p outlives zz\n" +
            "    var c = func [p@move, q@move] () -> i32\n        q@follow = p\n        return 0\n    return 0\n",
            ["UnprovenOriginRelation_Kd p"],
            "func use(p: uniq/i32, q: uniq/uniq{p}/i32) -> i32\n    origin p outlives static\n" +
            "    var c = func [p@move, q@move] () -> i32\n        q@follow = p\n        return 0\n    return 0\n",
            ["UnprovenOriginRelation_Kd p"]
        },
        // r-fn-other (twin r-fn-other-valid)
        {
            "struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives zz\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(other: ref/D{a: origin y}) -> ref{y}/i32 => other.rb\n",
            [],
            "struct D {origin a, origin b}\n    origin b outlives a\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(other: ref/D{a: origin y}) -> ref{y}/i32 => other.rb\n",
            []
        },
        // t2-same (twin t2-same-noclause)
        {
            "struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives zz\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(o: ref/D{a: origin y}, p: ref/D) -> ref{y}/i32 => o.rb\n",
            [],
            "struct D {origin a, origin b}\n    origin b outlives a\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(o: ref/D{a: origin y}, p: ref/D) -> ref{y}/i32 => o.rb\n",
            []
        },
        // t2-static (twin t2-static-r)
        {
            "struct D {origin a, origin b}\n    origin a outlives zz\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(o: ref/D, p: ref/D{b: origin w}) -> ref{w}/i32 => o.ra\n",
            ["UnprovenOriginRelation_Kd o.ra"],
            "struct D {origin a, origin b}\n    origin a outlives static\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(o: ref/D, p: ref/D{b: origin w}) -> ref{w}/i32 => o.ra\n",
            []
        },
        // as-fail (twin as-valid)
        {
            "contract K\n    associate Item{origin a, origin b}\n        origin b outlives a\n        origin a outlives zz\n" +
            "func use<T>(v: T.Item{p, q}, w: ref{origin q}/i32) -> ref{origin p}/i32\n    T is K\n    return w\n",
            [],
            "contract K\n    associate Item{origin a, origin b}\n        origin b outlives a\n" +
            "func use<T>(v: T.Item{p, q}, w: ref{origin q}/i32) -> ref{origin p}/i32\n    T is K\n    return w\n",
            []
        },
        // a-fn-dep (twin a-fn-dep-valid)
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    origin b outlives zz\n    return b\n",
            ["UnprovenOriginRelation_Kd b"],
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    origin b outlives a\n    origin a outlives b\n    return b\n",
            []
        },
        // a-fn-rejected (twin a-fn-rejected-valid)
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, c: ref/i32) -> ref{a}/i32\n    origin b outlives a\n" +
            "    origin c outlives zz\n    return b\n",
            [],
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, c: ref/i32) -> ref{a}/i32\n    origin b outlives a\n" +
            "    origin c outlives a\n    origin a outlives c\n    return b\n",
            []
        },
        // a-fn-chain
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, c: ref/i32) -> ref{a}/i32\n    origin b outlives c\n" +
            "    origin c outlives zz\n    return b\n",
            ["UnprovenOriginRelation_Kd b"],
            null,
            []
        },
        // r-m-other (twin r-m-other-valid)
        {
            "struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives zz\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "    public func m(self: ref/Self, other: ref/D{a: origin y}) -> ref{y}/i32 => other.rb\n",
            [],
            "struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives a\n    origin a outlives a\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "    public func m(self: ref/Self, other: ref/D{a: origin y}) -> ref{y}/i32 => other.rb\n",
            []
        },
        // r-m-other-repair (twin r-m-other-repair-valid)
        {
            "struct D {origin a, origin b}\n    origin b outlives zz\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "    public func m(self: ref/Self, other: ref/D{a: origin y}) -> ref{y}/i32 => other.rb\n",
            ["UnprovenOriginRelation_Kd other.rb"],
            "struct D {origin a, origin b}\n    origin b outlives a\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "    public func m(self: ref/Self, other: ref/D{a: origin y}) -> ref{y}/i32 => other.rb\n",
            []
        },
        // r-m-self
        {
            "struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives zz\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "    public func m(self: ref/Self) -> ref{a}/i32 => self.rb\n",
            [],
            null,
            []
        },
        // g-guessed-fn
        {
            "struct C {origin s}\n    public let r: ref{s}/i32\n" +
            "    public init(r: ref{s}/i32) => self.r = r\n" +
            "func g(a: ref/i32, b: ref/i32, l: ref/i32) -> ref{a}/i32\n    origin b outlives a and\n    return l\n",
            ["UnprovenOriginRelation_Kd l"],
            null,
            []
        },
        // g-guessed-method-dep
        {
            "struct D {origin a, origin b}\n    origin b outlives a and\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref{b}/i32) -> ref{a}/i32 => l\n",
            ["UnprovenOriginRelation_Kd l"],
            null,
            []
        },
        // n2-dep-inner (twin n2-dep-inner-r)
        {
            "func g(a: ref/i32) -> ref{a}/i32\n    origin zz outlives a\n" +
            "    func inner(l: ref/i32, k: ref/i32) -> ref{a}/i32\n        origin l outlives yy\n" +
            "        return l\n    return a\n",
            ["UnprovenOriginRelation_Kd l"],
            "func g(a: ref/i32) -> ref{a}/i32\n    origin static outlives a\n" +
            "    func inner(l: ref/i32, k: ref/i32) -> ref{a}/i32\n        origin l outlives a\n" +
            "        return l\n    return a\n",
            []
        },
        // m2-dep (twin m2-dep-r)
        {
            "struct D {origin a}\n    origin zz outlives a\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32, k: ref/i32) -> ref{a}/i32\n" +
            "        origin yy outlives a\n        return l\n",
            ["UnprovenOriginRelation_Kd l"],
            "struct D {origin a}\n    public let r: ref{a}/i32\n" +
            "    public init(r: ref{a}/i32) => self.r = r\n" +
            "    public func m(self: ref/Self, l: ref/i32, k: ref/i32) -> ref{a}/i32\n" +
            "        origin l outlives a\n        return l\n",
            []
        },
        // r-nest-dep (twin r-nest-dep-valid)
        {
            "func g(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    origin b outlives zz\n" +
            "    func inner(l: ref{b}/i32) -> ref{a}/i32 => l\n    return a\n",
            ["UnprovenOriginRelation_Kd l"],
            "func g(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    origin b outlives a\n    origin a outlives b\n" +
            "    func inner(l: ref{b}/i32) -> ref{a}/i32 => l\n    return a\n",
            []
        },
        // t2-cross (twin t2-cross-static)
        {
            "struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives zz\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(o: ref/D, p: ref/D{a: origin w}) -> ref{w}/i32 => o.rb\n",
            ["UnprovenOriginRelation_Kd o.rb"],
            "struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives static\n    origin static outlives a\n" +
            "    public let ra: ref{a}/i32\n    public let rb: ref{b}/i32\n" +
            "    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n        self.ra = ra\n" +
            "        self.rb = rb\nfunc h(o: ref/D, p: ref/D{a: origin w}) -> ref{w}/i32 => o.rb\n",
            []
        },
        // t2-cross-repair (twin t2-cross-repair-r)
        {
            "struct D {origin a, origin b}\n    origin zz outlives a\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(o: ref/D, p: ref/D{a: origin w}) -> ref{w}/i32 => o.rb\n",
            ["UnprovenOriginRelation_Kd o.rb"],
            "struct D {origin a, origin b}\n    origin b outlives a\n    public let ra: ref{a}/i32\n" +
            "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n" +
            "        self.ra = ra\n        self.rb = rb\n" +
            "func h(o: ref/D, p: ref/D{a: origin w}) -> ref{w}/i32 => o.rb\n",
            ["UnprovenOriginRelation_Kd o.rb"]
        },

        // A position that exists only in the pair binder's borrow cases (the record's Condition): `b outlives zz`'s repair, b equal to a, proves it,
        // `c outlives zz`'s does not.
        { PairReturn + "    origin b outlives zz\n    return x\n", ["UnprovenOriginRelation_Kd x"], PairReturn + "    origin b outlives a\n    origin a outlives b\n    return x\n", [] },
        {
            PairReturn + "    origin c outlives zz\n    return x\n", [Unproven + "x"], PairReturn + "    origin c outlives a\n    origin a outlives c\n    return x\n",
            [Unproven + "x"]
        },

        // The record's Condition decides: `d >= e` holds only in the borrow cases (y's pair layer), where the repair `e == a` proves the
        // record, so it is derived; in every case it would not be.
        { PairCondition + "    origin e outlives zz\n    return x\n", ["UnprovenOriginRelation_Kd x"], PairCondition + "    origin e outlives a\n    origin a outlives e\n    return x\n", [] },
    };

    [Theory]
    [MemberData(nameof(FailedContracts))]
    public void AFailedContractExplainsOnlyWhatItsRepairCouldProve(string source, string[] records, string? twin, string[] twinRecords)
    {
        Assert.Equal(records, OriginRecords(source + Main));
        if (twin is not null)
        {
            Assert.Equal(twinRecords, OriginRecords(twin + Main));
        }
    }

    // A warm rebind decides a failed contract's dependents from reused storage: a dependent record (r-m-other) and an independent one
    // (a-fn-clause).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData("struct D {origin a, origin b}\n    origin b outlives a\n    origin a outlives zz\n    public let ra: ref{a}/i32\n" +
        "    public let rb: ref{b}/i32\n    public init(ra: ref{a}/i32, rb: ref{b}/i32)\n        self.ra = ra\n        self.rb = rb\n" +
        "    public func m(self: ref/Self, other: ref/D{a: origin y}) -> ref{y}/i32 => other.rb\n")]
    [InlineData("func g(a: ref/i32, b: ref/i32, l: ref/i32) -> ref{a}/i32\n    origin b outlives zz\n    return l\n")]
    public void AWarmRebindDecidesAFailedContractsDependentsWithoutAllocating(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // R7-M95 E4d (F's ruling 39's owed rows; SPEC 10.7, 15.6.1): a whole-contract comparison's first record is its node's problem, at
    // the slot's key, so the node's one Binding.Issues row has the record's code and its one record is published: a Function-typed value
    // converted at a let (RecordComparisonFacts; p2a) and a Function Item erased at a call argument (RecordCondition or the reference's
    // comparison; p2bv-u2). p2bv-u2's inputs are uniq-invariant with their Origins written, so apply's a and b are k's x and w and h's
    // `{y}` cannot fit `{b}` without x outlives w;
    // with plain `ref/i32` inputs (p2bv) the call is valid (SPEC 15.6.4, 15.6.1, 15.3.6 and 10.8 sentence 2: b' = (k's a and k's b);
    // PLAN G2342), so that form keeps no record (CallOriginRelationTest's p2bv-v row).
    [Theory]
    [InlineData("p2a", "func k(a: ref/i32, b: ref/i32, f: (ref{a}/i32) -> ref{a}/i32) -> i32\n    let g: (ref{a}/i32) -> ref{b}/i32 = f\n    return 0\n", "UnprovenOriginContract_Kd f")]
    [InlineData("p2bv-u2", "func h(y: ref/i32, z: ref/i32) -> ref{y}/i32 => y\nfunc apply(f: (ref{a}/i32, ref{b}/i32) -> ref{b}/i32, ra: uniq/ref{origin a}/i32, rb: uniq/ref{origin b}/i32) -> i32 => 0\nfunc k(a: uniq/ref{origin x}/i32, b: uniq/ref{origin w}/i32) -> i32\n    return apply(h, a, b)\n", "UnprovenOriginContract_Kd h")]
    public void AContractsFirstRecordIsItsNodesSlotProblem(string form, string body, string records)
    {
        AssertRecords(form, body, records, null);
        var issue = Assert.Single(MirBuildTest.Compile(body + Main).Binding.Issues, static x => x.Failure == BindingRequirement.OriginContract);
        Assert.Equal(DiagnosticCode.UnprovenOriginContract_Kd, issue.Code);
        Assert.True(issue.Problem >= 0);
    }

    // SPEC 10.7, 23.1.2 (PLAN G2248): a comparison's record names a member's ends whole (cond) but for an operand that no Origin stands
    // for: a deferred result slot's atom, which Final judges by itself, beside a pair input's per-call Origin (def), in an equality (eq), a
    // comparison's input (con) and a Callable's proof (call); and the Origin of a local whose initializer failed, which a required input
    // supplies for the implementation's own (rest-two, rest-one: the failed call has its own record). Each was an internal error.
    [Theory]
    [InlineData("def", BoxOf + DeferredC + "Box = $abort(\"no\")\n    let d: " + DeferredOf + "Box{static} = c@move\n" + DeferredEnd, "UnprovenOriginContract_Kd", "the result|outlives|s/i32|static")]
    [InlineData("eq", InvOf + DeferredC + "Inv = $abort(\"no\")\n    let d: " + DeferredOf + "Inv{static} = c@move\n" + DeferredEnd, "UnprovenOriginContract_Kd", "the result|==|s/i32|static")]
    [InlineData("con", BoxOf + DeferredFrame + "    let c: (" + DeferredOf + "Box{static}) -> i32 = $abort(\"no\")\n    let d: (" + DeferredOf + "Box) -> i32 = c@move\n" + DeferredEnd, "UnprovenOriginContract_Kd", "the 1st parameter's result|outlives|s/i32|static")]
    [InlineData("call", BoxOf + "func need<F, A, B, V>(h: ref/F, w: A, k: B, v: uniq/V) -> i32\n    F is Callable<(A, B) -> V>\n    return 0\n" + DeferredC + "Box = $abort(\"no\")\n    let n = need(c@ref, x@move, k@move, b)\n" + DeferredEnd, "UnprovenConstraint_Kd", "the result|outlives|need(c@ref, x@move, k@move, b)|static")] // SPEC 15.6.4: the end is the call's own region, B's, "read as the value the call fixed"; it has none, so it is named as the call's (blind .86, 1225ef)
    [InlineData("call-vr", BoxOf + "func need<F, A, V>(h: ref/F, w: A, v: uniq/V) -> i32\n    F is Callable<(A) -> V>\n    return 0\n" + "func g<s/T>(p: ref{static}/i32, x: s/i32, b: uniq/Box{static}) -> i32\n    s is owner or ref\n    T is Owned\n    var r = p\n    let c: (s/i32) -> Box{r} = $abort(\"no\")\n" + "    let n = need(c@ref, x@move, b)\n    r = p\n    return 0\n", "UnprovenConstraint_Kd", "the result|outlives|r|static")]
    [InlineData("call-vr-sw", BoxOf + "func need<F, A, V>(w: A, h: ref/F, v: uniq/V) -> i32\n    F is Callable<(A) -> V>\n    return 0\n" + "func g<s/T>(p: ref{static}/i32, x: s/i32, b: uniq/Box{static}) -> i32\n    s is owner or ref\n    T is Owned\n    var r = p\n    let c: (s/i32) -> Box{r} = $abort(\"no\")\n" + "    let n = need(x@move, c@ref, b)\n    r = p\n    return 0\n", "UnprovenConstraint_Kd", "the result|outlives|r|static")]
    [InlineData("call-vr-ref", BoxOf + "func need<F, A, V>(h: ref/F, w: A, v: uniq/V) -> i32\n    F is Callable<(A) -> V>\n    return 0\n" + "func g(p: ref{static}/i32, x: ref/i32, b: uniq/Box{static}) -> i32\n    var r = p\n    let c: (ref/i32) -> Box{r} = $abort(\"no\")\n" + "    let n = need(c@ref, x@move, b)\n    r = p\n    return 0\n", "UnprovenConstraint_Kd", "the result|outlives|r|static")]
    [InlineData("cond", "func g<s/T>(d: ref/i32, e: ref/i32, z: ref/i32, y: ref{e}/s{d}/T, f: (i32) -> s{d and z}/i32) -> i32\n    s is owner or ref\n    let h: (i32) -> s{e}/i32 = f@move\n    return 0\n", "UnprovenOriginContract_Kd", "the result|outlives|(d and z)|e")]
    [InlineData("rest-two", "func f(r: ref/i32, q: ref/i32, h: (ref/i32, ref/i32) -> ref/i32) -> i32\n    let k: ref/i32 = nosuch()\n    let g: (ref{k}/i32, ref{r}/i32) -> ref{q}/i32 = h@move\n    return 0\n", "UnprovenOriginContract_Kd", "the result|outlives|r|q")]
    [InlineData("rest-one", "func f(r: ref/i32, q: ref/i32, h: (ref/i32) -> ref/i32) -> i32\n    let k: ref/i32 = nosuch()\n    let g: (ref{k and r}/i32) -> ref{q}/i32 = h@move\n    return 0\n", "UnprovenOriginContract_Kd", "the result|outlives|r|q")]
    public void AContractsRecordNamesTheEndsThatFail(string form, string body, string code, string evidence)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(body + Main).Diagnostics, x => x.Code == code);
        var found = string.Join("|", error.Reason!.TakeLast(4).Select(static x => x.Value));
        Assert.True(evidence == found, $"{form}: {found}");
    }
}
