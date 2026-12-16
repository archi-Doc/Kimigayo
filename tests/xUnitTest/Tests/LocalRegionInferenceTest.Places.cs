// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.6.5, 15.4.4 (PLAN G492-a (ii)): a slot's region is one per stored part and place. Each path of a reassignable binding's storage
// is its own place (a store writes one), so `var` keeps a region per path; a `let` local is one place, so a part met on several of its
// paths is one region. Rows: g492a-ii's probes (labels.md B and C, labels-rv.md), each with its records as `code@line:column`.
public partial class LocalRegionInferenceTest
{
    private const string MainDeclaration = "public func main() => ()\n";

    private const string JoinedCells = "struct Cell<T>\n    public var v: Option<T>\n    public let f: (T) -> i32\n    public init(f: (T) -> i32)\n        self.v = .None\n        self.f = f@move\n    public func put(self: uniq/Self, v: T) => self.v = .Some(v@move)\nfunc tab<T>(f: (T) -> i32) -> Cell<T> => Cell.init(f@move)\nfunc wrap<T>(t: Cell<ref/T during o>) -> Cell<ref/T during o> => t@move\nfunc one(x: ref/(ref/i32 during a) during b) -> i32 => 0\n";

    public static TheoryData<string, string, string> PlaceRows => new()
    {
        { "vp1", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    var t = (p, p)\n    t.0 = q\n    return t.1\n", string.Empty },
        { "vp1b", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    var t = (p, p)\n    t.0 = q\n    return t.0\n", "UnprovenOriginRelation_Kd@4:12" },
        { "vp1l", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    var t = (p, q)\n    t.1 = p\n    return t.0\n", string.Empty },
        { "vp2", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    var t = ((p, p), (p, p))\n    t.0.1 = q\n    return t.1.0\n", string.Empty },
        { "vp2n", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    var t = ((p, p), (p, p))\n    t.0.1 = q\n    return t.0.1\n", "UnprovenOriginRelation_Kd@4:12" },
        { "mt1", "func use() -> i32\n    let x: i32 = 1\n    let t: ref/i32 = x@ref\n    return t@follow\n", string.Empty },
        { "mt1v", "func use() -> i32\n    let x: i32 = 1\n    var t: ref/i32 = x@ref\n    return t@follow\n", string.Empty },
        { "rd1v", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    swap(a@uniq, b@uniq)\n    return 0\n", string.Empty },
        { "lp1", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    let t = (p, q)\n    return t.0\n", string.Empty },
        { "lp1n", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    let t = (p, q)\n    return t.1\n", "UnprovenOriginRelation_Kd@3:12" },
        { "lp2", "func f(p: ref/i64) -> ref/i64 during p\n    let t = (p, p)\n    let u = (t, t)\n    return u.1.0\n", string.Empty },
        { "rp1", "func f(p: ref/i64, q: ref/i64) -> i32\n    let u = (p, p)\n    let w: ((ref/i64 during q, ref/i64 during q), (ref/i64 during q, ref/i64 during q)) = (u, u)\n    return 0\n", "UnprovenOriginRelation_Kd@3:91" }, // At the initializer (R7-O1 H's D5).
        { "rp1v", "func f(p: ref/i64, q: ref/i64) -> i32\n    var u = (p, p)\n    let w: ((ref/i64 during q, ref/i64 during q), (ref/i64 during q, ref/i64 during q)) = (u, u)\n    return 0\n", "UnprovenOriginRelation_Kd@3:91" }, // At the initializer (R7-O1 H's D5).
        { "rp1q", "func f(p: ref/i64, q: ref/i64) -> i32\n    origin p outlives q\n    let u = (p, p)\n    let w: ((ref/i64 during q, ref/i64 during q), (ref/i64 during q, ref/i64 during q)) = (u, u)\n    return 0\n", string.Empty },
        { "rcs1v", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32) -> i32\n    var t = (p, p)\n    var c = func [var t] () -> ()\n        swap(t.0@uniq, t.1@uniq)\n    c()\n    return 0\n", string.Empty }, // R7-O2 A1: valid (the carried slots are fixed Origins equal to their candidate p; D-868, O-443 (a))
        { "rcs1vg", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use<U>(p: ref/U) -> i32\n    var t = (p, p)\n    var c = func [var t] () -> ()\n        swap(t.0@uniq, t.1@uniq)\n    c()\n    return 0\n", string.Empty }, // R7-O2 A1: valid (the carried slots are fixed Origins equal to their candidate p; D-868, O-443 (a))
        { "rcs1", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32) -> i32\n    let t = (p, p)\n    var c = func [var t] () -> ()\n        swap(t.0@uniq, t.1@uniq)\n    c()\n    return 0\n", string.Empty }, // PLAN G922: valid (the carried slots are fixed Origins equal to their candidate p; O-443 (a))
        { "rcs1g", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use<U>(p: ref/U) -> i32\n    let t = (p, p)\n    var c = func [var t] () -> ()\n        swap(t.0@uniq, t.1@uniq)\n    c()\n    return 0\n", string.Empty }, // PLAN G922: valid (the carried slots are fixed Origins equal to their candidate p; O-443 (a))
        { "rcs1q", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let t = (p, q)\n    var c = func [var t] () -> ()\n        swap(t.0@uniq, t.1@uniq)\n    c()\n    return 0\n", "UnprovenOriginRelation_Kd@5:24" }, // PLAN G922: invalid (the carried slots equal p and q, and p == q is Unknown; O-443 (a))
        { "rcs1b", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32) -> i32\n    let t: (ref/i32 during p, ref/i32 during p) = (p, p)\n    var c = func [var t] () -> ()\n        swap(t.0@uniq, t.1@uniq)\n    c()\n    return 0\n", string.Empty },
        { "rcs2", "func use(p: ref/i32) -> i32\n    let t = (p, p)\n    var c = func [var t] (x: ref/i32 during p) -> ()\n        t.0 = x\n    c(p)\n    return 0\n", string.Empty }, // R7-O2 A1: valid (the carried slots are fixed Origins equal to their candidate p; D-868, O-443 (a))
        { "rcs2b", "func use(p: ref/i32) -> i32\n    let t: (ref/i32 during p, ref/i32 during p) = (p, p)\n    var c = func [var t] (x: ref/i32 during p) -> ()\n        t.0 = x\n    c(p)\n    return 0\n", string.Empty },
        { "rcs2q", "func use(p: ref/i32, q: ref/i32) -> i32\n    let t = (p, p)\n    var c = func [var t] (x: ref/i32 during q) -> ()\n        t.0 = x\n    c(q)\n    return 0\n", "UnprovenOriginRelation_Kd@4:15" }, // PLAN G922: invalid (the carried slot equals p, and q outlives p is Unknown; O-443 (a))
        { "rcs3", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32) -> i32\n    let t = (p, p)\n    let u = t\n    var c = func [var u] () -> ()\n        swap(u.0@uniq, u.1@uniq)\n    c()\n    return 0\n", string.Empty }, // PLAN G922: valid (the carried slots are fixed Origins equal to their candidate p; O-443 (a))
        { "rcs3v", "func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32) -> i32\n    let t = (p, p)\n    var u = t\n    var c = func [var u] () -> ()\n        swap(u.0@uniq, u.1@uniq)\n    c()\n    return 0\n", string.Empty }, // R7-O2 A1: valid (the carried slots are fixed Origins equal to their candidate p; D-868, O-443 (a))
        { "gc1", "func f<T>(p: ref/T, q: ref/T) -> ref/T during p\n    let t = (p, q)\n    let u = (t, t)\n    return u.1.1\n", "UnprovenOriginRelation_Kd@4:12" },
        { "gc1b", "func f<T>(p: ref/T, q: ref/T) -> ref/T during p\n    let t = (p, q)\n    let u = (t, t)\n    return u.1.0\n", string.Empty },
        { "cc1", "func outer(z: ref/i64) -> i32\n    let g = func(p: ref/i64, q: ref/i64) -> ref/i64 during p\n        let t = (p, p)\n        let u = (t, t)\n        return u.1.0\n    return 0\n", string.Empty },
        { "cc1n", "func outer(z: ref/i64) -> i32\n    let g = func(p: ref/i64, q: ref/i64) -> ref/i64 during p\n        let t = (p, q)\n        let u = (t, t)\n        return u.0.1\n    return 0\n", "UnprovenOriginRelation_Kd@5:16" },
        { "cl1", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    let t = (p, q)\n    let g = func [t] () -> ref/i64 during p => t.0\n    return g()\n", string.Empty },
        { "cl1n", "func f(p: ref/i64, q: ref/i64) -> ref/i64 during p\n    let t = (p, q)\n    let g = func [t] () -> ref/i64 during p => t.1\n    return g()\n", "UnprovenOriginRelation_Kd@3:48" },
        { "cl2", "func f(p: ref/i64) -> ref/i64 during p\n    let t = (p, p)\n    let u = (t, t)\n    let g = func [u] () -> ref/i64 during p => u.1.0\n    return g()\n", string.Empty },

        // PLAN G1379 (SPEC 4.3.1 Places, 15.3.6, 15.6.1 Errors): an array literal's place over local regions, its parts' rows constraining
        // region inference: at an invariant position (e1, e1c; dev: InternalInvariant_Kd) and at a covariant one (e2u, e2c).
        { "e1", "func f() -> i32\n    var x = 1\n    var y = 2\n    var m = x@ref\n    var n = y@ref\n    let arr = [m@uniq, n@uniq]\n    return 0\n", string.Empty },
        { "e1c", "func f() -> i32\n    var x = 1\n    var y = 2\n    var m = x@ref\n    var n = y@ref\n    let arr: Array<uniq/ref/i32> = [m@uniq, n@uniq]\n    return 0\n", string.Empty },
        { "e2u", "func f() -> i32\n    var x = 1\n    var y = 2\n    let arr = [x@ref, y@ref]\n    return 0\n", string.Empty },
        { "e2c", "func f() -> i32\n    var x = 1\n    var y = 2\n    let arr: Array<ref/i32> = [x@ref, y@ref]\n    return 0\n", string.Empty },

        // PLAN G2338 (SPEC 14.9.2 step 2, 4.3.1, 15.3.6): at an invariant position the sources' regions are the place's one region, a call's
        // (join-call, join-three, array-call) and a `var`'s (join-var), so what the place takes bounds each; beside a fixed Origin the place
        // has that one, whatever the order, and two that differ stay unproven.
        { "join-call", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t = if b => wrap(tab(g@move)) else => wrap(tab(h@move))\n    t.put(x)\n", string.Empty },
        { "join-call-i", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, m: ref/i32 during p) -> Cell<ref/(ref/i32 during p) during q>\n    let r = m\n    var t = if b => wrap(tab(g@move)) else => wrap(tab(h@move))\n    t.put(r@ref)\n    return t@move\n", "UnsatisfiedOriginRelation_Kd@15:12" },
        { "join-three", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t = if b => tab(one) else if b => wrap(tab(g@move)) else => wrap(tab(h@move))\n    t.put(x)\n", string.Empty },
        { "array-call", JoinedCells + "func f(g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t = [wrap(tab(g@move)), wrap(tab(h@move))]\n    t[0].put(x)\n", string.Empty },
        { "join-fixed-first", JoinedCells + "func f(b: bool, c: Cell<ref/(ref/i32 during p) during q>, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t = if b => c@move else => wrap(tab(g@move))\n    t.put(x)\n", string.Empty },
        { "join-fixed-last", JoinedCells + "func f(b: bool, c: Cell<ref/(ref/i32 during p) during q>, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t = if b => wrap(tab(g@move)) else => c@move\n    t.put(x)\n", string.Empty },
        { "join-fixed-i", JoinedCells + "func f(b: bool, c: Cell<ref/i32 during p>, d: Cell<ref/i32 during q>)\n    var t = if b => c@move else => d@move\n", "UnprovenOriginRelation_Kd@12:13|UnprovenOriginRelation_Kd@12:13" },
        { "join-fixed-open-i", JoinedCells + "func f(b: bool, c: Cell<ref/(ref/i32 during p) during p>, d: Cell<ref/(ref/i32 during p) during q>)\n    var t = if b => wrap(tab(one)) else if b => c@move else => d@move\n", "UnprovenOriginRelation_Kd@12:13" },
        { "join-var", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t = tab(g@move)\n    var u = tab(h@move)\n    let w = if b => t@uniq else => u@uniq\n    w.put(x)\n", string.Empty },
        { "join-var-i", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, m: ref/i32 during p) -> i32\n    var t = tab(g@move)\n    var u = tab(h@move)\n    do\n        let r = m\n        let w = if b => t@uniq else => u@uniq\n        w.put(r@ref)\n    match u.v\n        .Some(_) => return 1\n        .None => return 0\n", "ComparisonLoanConflict_Kd@15:9" },
        { "join-captured", JoinedCells + "func f(b: bool, x: ref/(ref/i32 during p) during q) -> Cell<ref/(ref/i32 during p) during q>\n    var t = tab(one)\n    var u = tab(one)\n    let g = func [t@move, u@move] (c: bool) => if c => t@move else => u@move\n    t = g@move(b)\n    u = tab(one)\n    return u@move\n", string.Empty }, // An enclosing body's regions are fixed in the Closure that joins them (15.6.5).

        // The same where the sources meet another region by an equality: a call's region outlives the meet that holds it, so that meet's bounds
        // are the region's (SPEC 15.3.6): an annotation's omitted Origin, a Field's and an element's store, a result.
        { "ann-join", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t: Cell<ref/(ref/i32 during p)> = if b => wrap(tab(g@move)) else => wrap(tab(h@move))\n    t.put(x)\n", string.Empty },
        { "ann-join-i", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, m: ref/i32 during p) -> Cell<ref/(ref/i32 during p) during q>\n    let r = m\n    var t: Cell<ref/(ref/i32 during p)> = if b => wrap(tab(g@move)) else => wrap(tab(h@move))\n    t.put(r@ref)\n    return t@move\n", "UnsatisfiedOriginRelation_Kd@13:43|UnsatisfiedOriginRelation_Kd@13:43|UnsatisfiedOriginRelation_Kd@15:12" },
        { "ann-var", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t = tab(g@move)\n    var u = tab(h@move)\n    let w: uniq/Cell<ref/(ref/i32 during p)> = if b => t@uniq else => u@uniq\n    w.put(x)\n", string.Empty },
        { "ann-var-i", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, m: ref/i32 during p) -> Cell<ref/(ref/i32 during p) during q>\n    let r = m\n    var t = tab(g@move)\n    var u = tab(h@move)\n    let w: uniq/Cell<ref/(ref/i32 during p)> = if b => t@uniq else => u@uniq\n    w.put(r@ref)\n    return u@move\n", "UnsatisfiedOriginRelation_Kd@15:48|UnsatisfiedOriginRelation_Kd@15:48|UnsatisfiedOriginRelation_Kd@16:11|UnsatisfiedOriginRelation_Kd@17:12" },
        { "field-join", JoinedCells + "struct Held {a, c}\n    origin a outlives c\n    public var t: Cell<ref/(ref/i32 during a) during c>\n    public init(t: Cell<ref/(ref/i32 during a) during c>) => self.t = t@move\nfunc f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var s = Held.init(tab(one))\n    s.t = if b => tab(g@move) else => tab(h@move)\n    s.t.put(x)\n", string.Empty },
        { "field-join-i", JoinedCells + "struct Held {a, c}\n    origin a outlives c\n    public var t: Cell<ref/(ref/i32 during a) during c>\n    public init(t: Cell<ref/(ref/i32 during a) during c>) => self.t = t@move\nfunc f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, m: ref/i32 during p) -> Cell<ref/(ref/i32 during p) during q>\n    let r = m\n    var s = Held.init(tab(one))\n    s.t = if b => tab(g@move) else => tab(h@move)\n    s.t.put(r@ref)\n    return s.t@move\n", "ComparisonLoanConflict_Kd@16:5|UnsatisfiedOriginRelation_Kd@17:13|UnsatisfiedOriginRelation_Kd@17:13|UnsatisfiedOriginRelation_Kd@20:12" },
        { "element-join", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, x: ref/(ref/i32 during p) during q)\n    var t: Array<Cell<ref/(ref/i32 during p)>> = [tab(one)]\n    t[0] = if b => tab(g@move) else => tab(h@move)\n    t[0].put(x)\n", string.Empty },
        { "element-join-i", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, m: ref/i32 during p) -> Cell<ref/(ref/i32 during p) during q>\n    let r = m\n    var t: Array<Cell<ref/(ref/i32 during p)>> = [tab(one)]\n    t[0] = if b => tab(g@move) else => tab(h@move)\n    t[0].put(r@ref)\n    return t.remove(0)\n", "ComparisonLoanConflict_Kd@12:5|UnsatisfiedOriginRelation_Kd@16:12" },
        { "return-join", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32) -> Cell<ref/(ref/i32 during p) during q>\n    return if b => wrap(tab(g@move)) else => wrap(tab(h@move))\n", string.Empty },
        { "return-join-i", JoinedCells + "func f(b: bool, g: (ref/(ref/i32 during p)) -> i32, h: (ref/(ref/i32 during p)) -> i32, d: Cell<ref/(ref/i32 during p) during p>) -> Cell<ref/(ref/i32 during p) during q>\n    return if b => wrap(tab(g@move)) else => d@move\n", "UnprovenOriginRelation_Kd@12:46" },
    };

    [Theory]
    [MemberData(nameof(PlaceRows))]
    public void ASlotsRegionIsOnePerStoredPartAndPlace(string row, string body, string records)
        => Assert.True(records == LocalOriginClauseTest.Records(body + MainDeclaration), $"{row}: {LocalOriginClauseTest.Records(body + MainDeclaration)}");
}
