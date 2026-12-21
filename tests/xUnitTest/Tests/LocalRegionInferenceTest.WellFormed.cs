// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// SPEC 15.6.1 "Every written or inferred Type must be well-formed" (PLAN G1995; DECISIONS R7-M310): the body states the relations that the
// Type of an unannotated local, a Pattern binding and a for slot needs (a Type's clause, a borrow layer's stored Origins), where the
// shorter end is a region or a fixed Origin below one of the binding's own; a raw Borrow's own layer is stated where a body that assumes it
// takes it, a selected call or a Closure's creation. A local's Loan is the call's (PLAN G2022: MirBorrowsTest.Receivers). Labels from SPEC
// before the runs: `artifacts/units/g1995/` (labels.txt, rescope/labels.txt, review2-probes/labels.txt, impl-rows/roads/labels.txt).
public partial class LocalRegionInferenceTest
{
    private const string SlotsA = "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: ";

    private const string InitSlots = "        self.p = p\n        self.q = q\n";

    // Two stored views whose Origins a clause relates; D's with a candidate each, or (Open) Options, whose `.None` gives none.
    private const string PairSlots = SlotsA + "ref/i32 during a\n    public let q: ref/i32 during b\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n" + InitSlots;

    private const string EqualSlots = "struct D {a, b}\n    Self is Copy\n    origin a == b\n    public let p: ref/i32 during a\n    public let q: ref/i32 during b\n" +
        "    public init(p: ref/i32 during a, q: ref/i32 during b)\n" + InitSlots;

    private const string HalfSlots = SlotsA + "Option<ref/i32 during a>\n    public let q: ref/i32 during b\n    public init(p: Option<ref/i32 during a>, q: ref/i32 during b)\n" + InitSlots;

    private const string OpenSlots = "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    public var p: Option<ref/i32 during a>\n    public var q: Option<ref/i32 during b>\n" +
        "    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n" + InitSlots;

    private const string StoredView = "struct V {a}\n    Self is Copy\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a) => self.p = p\n";

    private const string ContraSlot = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

    private const string RelatedView = "struct D {a, b}\n    origin a outlives b\n    public var x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n";

    private const string ShortView = "    public func short(self: ref/Self) -> ref/i32 during self.b => self.x\n";

    private const string RelatedSink = "struct E {a, b, c}\n    origin a outlives b\n    origin b outlives c\n    public var x: ref/i32 during a\n    public let s: uniq/(ref/i32 during b) during c\n    public init(x: ref/i32 during a, s: uniq/(ref/i32 during b) during c)\n        self.x = x\n        self.s = s@move\n    drop => self.s@follow = self.x\n";

    // `own`, the function's local, must not come back as `x`; `y` may. `take` gives a view at t's first Origin back at its second.
    private const string GivesX = "func f(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    origin y outlives x\n    let own: i32 = 7\n";

    private const string Take = "let take = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n";

    private const string TakeLayer = "let take = func [t] (z: ref/i32 during t.a) -> ref/i32 during t => z\n";

    private const string ReturnsTaken = "    " + Take + "    return take({z})\n";

    // `out` is read after the block of `own`, which a view at the holder's Origin must outlive: own's end conflicts with its Loan.
    private const string Outlasts = "    var out = y\n    do\n        let own: i32 = 7\n";

    private const string ReadsOut = "    return out@follow\n";

    private const string OwnEnds = "ComparisonLoanConflict_Kd: let own: i32 = 7";

    private const string OwnReturned = "UnsatisfiedOriginRelation_Kd: return take(own@ref)";

    private const string OwnOrY = "own@ref|y";

    private const string WOrY = "w|y";

    private const string Unstated = "|    origin w outlives x\n";

    private const string NamesY = "func f(y: ref/i32) -> Option<ref/i32 during y>\n";

    private const string QNamesY = "let k = func [t] () -> Option<ref/i32 during y> => t.q";

    private const string QDuringY = "    " + QNamesY + "\n";

    // `zk` gives its slot `own.s` the lower bound `hb` or `h.b` through the `let`'s region, which RS-F3's letlayer-inf-v and letmeet-inf-v relate.
    private const string LetOfVarLayer = ContraSlot + "func f(x: ref/i32, hz: C, h: ref/(ref/i32 during ha) during hb, t: ref/i32) -> i32\n    origin x outlives hz.s\n    origin hb outlives t\n    origin hz.s outlives hb\n" +
        "    var zk: C{own} = hz@move\n    var v = h\n    let r = v\n    let e: Option<ref/(ref/i32 during own.s) during r> = .None\n    let o: ref/(ref/i32 during ha) during t = r\n" + GivesSlot;

    private const string LetOfVarClause = ContraSlot + PairSlots + "func f(x: ref/i32, hz: C, h: D, t: ref/i32) -> i32\n    origin x outlives hz.s\n    origin h.b outlives t\n    origin hz.s outlives h.b\n" +
        "    var zk: C{own} = hz@move\n    var v: D{vv} = h\n    let k = v\n    let e: Option<ref/(ref/i32 during own.s) during k.b> = .None\n    let o: ref/i32 during t = k.q\n" + GivesSlot;

    private const string GivesSlot = "    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during own.s => y\n    return 0\n";

    // StaticBoundRows' parts: a view whose slot a `var` holds, the Owned need (`hold` without a result), an invariant slot (rs-5's st twins),
    // whose Closure reads the captured region, and a shared raw anchor beside a `static` view.
    private const string ViewD = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n";

    private const string NeedOwned = "func need<T>(t: T) -> ()\n    T is Owned\n";

    private const string HoldOwned = "func hold<T>(x: T)\n    T is Owned\n    return\n";

    private const string InvariantE = "struct E {s}\n    public let v: ref/i32 during s\n    public let call: (ref/i32 during s) -> i32\n    public init(v: ref/i32 during s, call: (ref/i32 during s) -> i32)\n        self.v = v\n        self.call = call@move\n" +
        "func look(v: ref/(Option<E during static>)) -> i32 => 0\nfunc f<s/T>(w: ref/i32) -> i32\n    s is owner or ref\n    var h: Option<E{x}> = .None\n";

    private const string InvariantUse = "    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [h@move] () -> i32\n";

    private const string AnchorIf = "func f(g: ref/i32 during static, p: raw/i32, c: bool) -> i32\n    unsafe\n        let u = (*p)@ref\n";

    // `{: T}` is the holder's annotation, written in the twin only; `{z}` the ill end and the valid one of Ends, the second in a program
    // that is accepted; an empty Ends is a program with no such pair. A row's records are the same in both spellings.
    public static TheoryData<string, string, string, string> WellFormedRows => new()
    {
        // A clause or a layer over the regions of a `var`: the chain ends at the fixed `x`.
        { "var", PairSlots + GivesX + "    var t{: D} = D.init(p: y, q: x)\n" + ReturnsTaken, OwnOrY, OwnReturned },
        { "equality", EqualSlots + GivesX + "    var t{: D} = D.init(p: x, q: x)\n" + ReturnsTaken, OwnOrY, OwnReturned },
        { "joined", PairSlots + GivesX + "    var t{: D} = if x@follow == 1 => D.init(p: y, q: x) else => D.init(p: y, q: x)\n" + ReturnsTaken, OwnOrY, OwnReturned },
        { "tuple", PairSlots + GivesX + "    var w{: (D, i32)} = (D.init(p: y, q: x), 1)\n    let t = w.0\n" + ReturnsTaken, OwnOrY, OwnReturned },
        { "layer", StoredView + "func f(v: ref/V during x, y: ref/i32 during v.a) -> ref/i32 during x\n    let own: i32 = 7\n    var t{: ref/V} = v\n    " + TakeLayer + "    return take({z})\n", OwnOrY, OwnReturned },
        { "pattern", PairSlots + GivesX + "    match Option.Some(D.init(p: y, q: x))\n        .Some(var t)\n            " + Take + "            return take({z})\n        .None => return x\n", OwnOrY, OwnReturned },
        { "for", PairSlots + GivesX + "    for var t in [D.init(p: y, q: x)]\n        " + Take + "        return take({z})\n    return x\n", OwnOrY, OwnReturned },

        // No Closure: a callee assumes its argument's Type well formed.
        { "callee", PairSlots + "func put(d: uniq/D, z: ref/i32 during d.a) -> ref/i32 during d.b => z\nfunc f(x: ref/i32, y: ref/i32, w: ref/i32) -> ref/i32 during x\n    origin y outlives x\n    var t{: D} = D.init(p: y, q: x)\n    return put(t@uniq, {z})\n", WOrY, "UnprovenOriginRelation_Kd: return put(t@uniq, w)" },
        { "callee-layer", StoredView + "func put(d: uniq/(ref/V during s), z: ref/i32 during d.a) -> ref/i32 during s => z\nfunc f(v: ref/V during x, y: ref/i32 during v.a, w: ref/i32) -> ref/i32 during x\n    var t{: ref/V} = v\n    return put(t@uniq, {z})\n", WOrY, "UnprovenOriginRelation_Kd: return put(t@uniq, w)" },

        // Slots without a candidate, where the annotated twin has the false record of PLAN G2002; a `let` of such a value states nothing
        // again: one failure, one record, at the call.
        { "open", OpenSlots + GivesX + "    var t = D.init(p: .None, q: .None)\n    let u: ref/i32 during t.b = x\n" + ReturnsTaken, OwnOrY, OwnReturned },
        { "let-of-let", HalfSlots + GivesX + "    let s = D.init(p: .None, q: x)\n    let t = s\n" + ReturnsTaken, OwnOrY, "UnsatisfiedOriginRelation_Kd: let s = D.init(p: .None, q: x)" },

        // The shorter end is a `var` region over a finite Borrow's Origin.
        { "finite-var", HalfSlots + "func f(y: ref/i32) -> i32\n    let n: i32 = 5\n    var t = D.init(p: .None, q: n@ref)\n" + Outlasts + "        " + Take + "        out = take({z})\n" + ReadsOut, OwnOrY, OwnEnds },
        { "borrow-var", StoredView + "func f(y: ref/i32) -> i32\n    var h = V.init(p: y)\n    var t{: ref/V} = h@ref\n" + Outlasts + "        " + TakeLayer + "        out = take({z})\n" + ReadsOut, OwnOrY, OwnEnds },
        { "for-var-in-place", StoredView + "func f(y: ref/i32) -> i32\n    var w = [V.init(p: y)]\n" + Outlasts + "        for var t in w\n            " + TakeLayer + "            out = take({z})\n" + ReadsOut, OwnOrY, OwnEnds },

        // The same over a contravariant Type: the relation bounds the holder's Origin, never zk's own slot.
        { "contravariant", ContraSlot + "func f(h: C, n: ref/i32 during h.s) -> i32\n    var zk: C{own} = h@move\n    let b{: ref/C} = zk@ref\n    let d = func [zk@move] (y: ref/i32 during h.s) -> i32 => (zk.call)(y)\n    return d(n)\n", string.Empty, string.Empty },
        { "contravariant-capture", ContraSlot + "func f(h: C, n: ref/i32 during h.s) -> i32\n    var zk: C{own} = h@move\n    let b = func [zk@ref] () -> i32 => 1\n    let d = func [zk@move] (y: ref/i32 during h.s) -> i32 => (zk.call)(y)\n    return d(n)\n", string.Empty, string.Empty },

        // Two holders of one view: each has its own rows, so one is as good as the other in a Closure.
        { "two-holders", StoredView + "func peek(v: ref/V) -> ref/i32 during v => v.p\nfunc f(y: ref/i32) -> i32\n    let u = V.init(p: y)\n    var m = u@ref\n    var r{: ref/V} = m\n    let k = func [r] () -> ref/i32 during m => peek(r)\n    return k()@follow\n", string.Empty, string.Empty },

        // SPEC 15.6.5, 5.2.2: a raw Place's Borrow has no bound of its own, so its formation states no relation; `{z}` is the clause.
        { "raw", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t{: ref/(ref/i32)} = (*p)@ref\n        let k = func [t] () -> ref/i32 during t => t@follow\n        return k()\n", Unstated, "UnprovenOriginRelation_Kd: return k()" },
        { "raw-view", StoredView + "func f(v: ref/V, x: ref/i32, w: ref/i32 during v.a) -> ref/i32 during x\n{z}    let p = v@follow@raw\n    unsafe\n        let t{: ref/V} = (*p)@ref\n        " + TakeLayer + "        return take(w)\n", Unstated, "UnprovenOriginRelation_Kd: return take(w)" },
        { "raw-in-place", StoredView + "func f(v: ref/V, x: ref/i32, w: ref/i32 during v.a) -> ref/i32 during x\n{z}    let o = Option.Some(v@follow)\n    let p = o@raw\n    unsafe\n        match *p\n            .Some(let t)\n                " + TakeLayer + "                return take(w)\n            .None => return x\n", Unstated, "UnprovenOriginRelation_Kd: return take(w)" },
        { "raw-nested", "func f(w: ref/i32) -> i32\n    let q = w\n    let p = q@raw\n    unsafe\n        match Option.Some((*p)@ref)\n            .Some(let t)\n                let k = func [t] () -> i32\n                    let u = t\n                    return u@follow@follow\n                return k()\n            .None => return 0\n", string.Empty, string.Empty },

        // A `let` of a `var` that has the relation by its own row keeps the region of the `var` (PLAN G1995, RS-F3's letlayer and letmeet).
        { "let-of-var-layer", LetOfVarLayer, string.Empty, string.Empty },
        { "let-of-var-clause", LetOfVarClause, string.Empty, string.Empty },

        // SPEC 15.3.6, 15.6.5: an open slot beside a fixed one. A `var`'s slot t.b has the candidate (y and t.a), and in the Closure t.a is a
        // fixed Origin with no premise, so `t.b outlives y` is Unknown: the record, also where t.a is bounded by the initializer call's region alone
        // (open-named-call: no candidate, the limit before PLAN G2483), or the nested-body limit once y bounds it too. A `let`, an omitted result
        // and the body itself need no such relation.
        { "open-named", OpenSlots + NamesY + "    let s = D.init(p: .None, q: .Some(y))\n    var t = s\n" + QDuringY + "    return k()\n", string.Empty, "UnprovenOriginRelation_Kd: " + QNamesY },
        { "open-named-call", OpenSlots + NamesY + "    var t = D.init(p: .None, q: .Some(y))\n" + QDuringY + "    return k()\n", string.Empty, "UnprovenOriginRelation_Kd: " + QNamesY },
        { "open-set", OpenSlots + NamesY + "    var t = D.init(p: .None, q: .Some(y))\n" + QDuringY + "    t.p = .Some(y)\n    return k()\n", string.Empty, "Unsupported_Kd: " + QNamesY },
        { "open-let", OpenSlots + NamesY + "    let t = D.init(p: .None, q: .Some(y))\n" + QDuringY + "    return k()\n", string.Empty, string.Empty },
        { "open-omitted", OpenSlots + NamesY + "    var t = D.init(p: .None, q: .Some(y))\n    let k = func [t] () => t.q\n    return k()\n", string.Empty, string.Empty },
        { "open-body", OpenSlots + NamesY + "    var t = D.init(p: .None, q: .Some(y))\n    return t.q\n", string.Empty, string.Empty },
    };

    // Fail first, on the base before R7-M310: callee, callee-layer and the raw rows were accepted without an annotation; the rows whose end is
    // `own` had its Loan conflict (PLAN G2022) in place of the relation's record. finite-var, borrow-var and for-var-in-place had their record
    // already: they hold that a relation ends there without a second one, as `let-of-let` does. Each annotated twin was rejected.
    [Theory]
    [MemberData(nameof(WellFormedRows))]
    public void AnInferredBindingHasItsAnnotatedTwinsType(string form, string program, string ends, string records)
    {
        foreach (var written in program.Contains("{: ", StringComparison.Ordinal) ? new[] { false, true } : [false])
        {
            var text = AnnotationMark().Replace(program, written ? "$1" : string.Empty) + MainDeclaration;
            var pair = ends.Split('|');
            CompilationTestHelper.AssertRecordsAtLines($"{form}, annotated {written}", text.Replace("{z}", pair[0], StringComparison.Ordinal), records);
            if (pair.Length == 2)
            {
                CompilationTestHelper.AssertRecordsAtLines($"{form}, valid, annotated {written}", text.Replace("{z}", pair[1], StringComparison.Ordinal), string.Empty);
            }
        }
    }

    // Each road on which a raw Borrow's layer reaches a body that assumes it, and each on which a `var`'s clause does: `p`, stored at a, comes
    // back during q, or goes through b into `slot`. Each was accepted before R7-M310 (the drop and a Closure's omitted result read freed
    // memory at O2); the twin with the clause `{z}` is accepted.
    public static TheoryData<string, string, string, string> RoadRows => new()
    {
        { "raw-named", "unsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@ref\n        func inner(v: ref/(ref/i32 during c) during u) -> ref/i32 during u => v@follow\n        return inner(u)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return inner(u)" },
        { "raw-alias", "unsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@ref\n        let w = u\n        func inner(v: ref/(ref/i32 during c) during w) -> ref/i32 during w => v@follow\n        return inner(w)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return inner(w)" },
        { "raw-view", "unsafe func f(p: raw/(ref/i32 during c), q: raw/(ref/i32 during d)) -> ref/i32 during t\n    origin c outlives t\n{z}    unsafe\n        let u = (*p)@ref\n        let w = (*q)@ref\n        func inner(a: ref/(ref/i32 during c) during u, b: ref/(ref/i32 during d) during w, k: bool) -> ref/i32 during (u and w) => if k => a@follow else => b@follow\n        return inner(u, w, false)\n", "    origin d outlives t\n", "UnprovenOriginRelation_Kd: return inner(u, w, false)" },
        { "raw-uniq", "unsafe func f(p: raw/(ref/i32 during c), e: uniq/i32 during t) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@uniq\n        func inner(v: uniq/(ref/i32 during c) during u) -> ref/i32 during u => v@follow\n        return inner(u)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return inner(u)" },
        { "raw-pair", "unsafe func f<s/T>(p: raw/(s/T during c), x: ref/i32 during c) -> ref/i32 during t\n    s is ref or uniq\n{z}    unsafe\n        let u = (*p)@ref\n        func inner<q>(v: ref/(s/T during c) during u, x: ref/i32 during c) -> ref/i32 during u\n            return x\n        return inner<i32>(u, x)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return inner<i32>(u, x)" },
        { "raw-function-value", "func out(v: ref/(ref/i32 during c) during o) -> ref/i32 during o => v@follow\nunsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@ref\n        let g: (ref/(ref/i32 during c) during u) -> ref/i32 during u = out\n        return g(u)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return g(u)" },
        { "raw-closure-parameter", "unsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@ref\n        let g = func [] (v: ref/(ref/i32 during c) during u) -> ref/i32 during u => v@follow\n        return g(u)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return g(u)" },
        { "raw-closure-layer", "unsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@ref\n        let g = func [] () -> i32\n            let h = func [] (v: ref/(ref/i32 during c) during u) -> ref/i32 during u => v@follow\n            return 1\n        let k = func [] (v: ref/(ref/i32 during c) during u) -> ref/i32 during u => v@follow\n        return k(u)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return k(u)" },
        { "raw-invariant", "struct Box<E>\n    public var item: E\n    public init(item: E) => self.item = item@move\nfunc outB(b: uniq/Box<ref/(ref/i32 during c) during o>) -> ref/i32 during o => b.item@follow\nunsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@ref\n        return outB(Box.init(u)@uniq)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return outB(Box.init(u)@uniq)" },
        { "raw-no-binding", "struct Box<E>\n    public var item: E\n    public init(item: E) => self.item = item@move\nfunc id<T>(x: T) -> T => x@move\nfunc outB(b: uniq/Box<ref/(ref/i32 during c) during o>) -> ref/i32 during o => b.item@follow\nunsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe => return outB(id(Box.init((*p)@ref))@uniq)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: unsafe => return outB(id(Box.init((*p)@ref))@uniq)" },
        { "raw-var", "func outU(v: uniq/(ref/(ref/i32 during c) during o)) -> ref/i32 during o => v@follow@follow\nunsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        var n = (*p)@ref\n        return outU(n@uniq)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return outU(n@uniq)" },

        // The parameter's layer is fixed to another Origin than the Borrow's own, `t` or the receiver's slot: the argument's own layer is the one
        // that nobody stated.
        { "raw-receiver", "struct Best {o}\n    public var item: ref/i32 during o\n    public init(item: ref/i32 during o) => self.item = item\n    public func take(self: uniq/Self, v: ref/(ref/i32 during c) during o)\n        if v@follow@follow > self.item@follow => self.item = v@follow\nunsafe func f(p: raw/(ref/i32 during c), x: ref/i32 during t) -> ref/i32 during t\n{z}    unsafe\n        var b = Best.init(x)\n        b.take((*p)@ref)\n        return b.item\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return b.item" },
        { "raw-callback", "unsafe func f(p: raw/(ref/i32 during c), g: (ref/(ref/i32 during c) during t) -> ref/i32 during t) -> ref/i32 during t\n{z}    unsafe => return g((*p)@ref)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: unsafe => return g((*p)@ref)" },
        { "raw-fixed", "unsafe func f(p: raw/(ref/i32 during c)) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@ref\n        func inner(v: ref/(ref/i32 during c) during t) -> ref/i32 during t => v@follow\n        return inner(u)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return inner(u)" },
        { "raw-fixed-uniq", "unsafe func f(p: raw/(ref/i32 during c), e: uniq/i32 during t) -> ref/i32 during t\n{z}    unsafe\n        let u = (*p)@uniq\n        func inner(v: uniq/(ref/i32 during c) during t) -> ref/i32 during t => v@follow\n        return inner(u)\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return inner(u)" },

        // The second relation of one argument, and a `var` whose held Function Type keeps its own Origin.
        { "raw-uniq-layer", "unsafe func f(p: raw/(uniq/(ref/i32 during c) during e)) -> ref/i32 during t\n    origin c outlives t\n{z}    unsafe\n        let u = (*p)@ref\n        func inner(v: ref/(uniq/(ref/i32 during c) during e) during u) -> ref/i32 during u => v@follow@follow\n        return inner(u)\n", "    origin e outlives t\n", "UnprovenOriginRelation_Kd: return inner(u)" },
        { "raw-var-function", "unsafe func f(p: raw/((i32) -> ref/i32 during c), x: ref/i32 during c) -> ref/i32 during t\n{z}    unsafe\n        var u = (*p)@ref\n        let k = func [u] () -> ref/i32 during u => (u@follow)(1)\n        return k()\n", "    origin c outlives t\n", "UnprovenOriginRelation_Kd: return k()" },

        // A Closure's creation, on each road into its environment; then a `var`'s clause at a destructor and at a Closure.
        { "rc-list", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        let k = func [t] () -> ref/i32 during t => t@follow\n        return k()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k()" },
        { "rc-nolist", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        let k = func () -> ref/i32 during t => t@follow\n        return k()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k()" },
        { "rc-nolocal", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        let k = func ()\n            let z: ref/i32 during t = t@follow\n            return z\n        return k()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k()" },
        { "rc-listlocal", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        let k = func [t] ()\n            let z: ref/i32 during t = t@follow\n            return z\n        return k()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k()" },
        { "rc-move", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        let k = func [t@move] () -> ref/i32 during t => t@follow\n        return k()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k()" },
        { "rc-var", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        let k = func [var t] () -> ref/i32 during t => t@follow\n        return k()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k()" },
        { "rc-tuple", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = ((*p)@ref, 1)\n        let u = t.0\n        let k = func [u] () -> ref/i32 during u => u@follow\n        return k()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k()" },
        { "rc-inline", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        return (func [t] () -> ref/i32 during t => t@follow)()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return (func [t] () -> ref/i32 during t => t@follow)()" },
        { "rc-outer", "func f(x: ref/i32, w: ref/i32) -> ref/i32 during x\n{z}    let q = w\n    let p = q@raw\n    unsafe\n        let t = (*p)@ref\n        let j = func [t] () -> ref/i32 during t => (func [t] () -> ref/i32 during t => t@follow)()\n        return j()\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return j()" },
        { "anchors-two", "struct V {a}\n    Self is Copy\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a) => self.p = p\n    public func pass(self: ref/Self, z: ref/i32 during a) -> ref/i32 during self => z\nfunc thru(v: ref/V during s, z: ref/i32 during v.a) -> ref/i32 during s => z\nfunc f(x: ref/i32, w: ref/i32, pi: raw/i32) -> ref/i32 during x\n{z}    unsafe\n        let h = V.init(p: (*pi)@ref)\n        let pr = h@raw\n        let t = (*pr)@ref\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t => z\n        return k(w)\n", "    origin w outlives x\n", "UnprovenOriginRelation_Kd: return k(w)" },
        { "drop", RelatedSink + "func f(p: ref/i32, q: ref/i32, slot: uniq/(ref/i32 during q))\n{z}    var d = E.init(x: q, s: slot@move)\n    d.x = p\n    ()\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: var d = E.init(x: q, s: slot@move)" },
        { "dropassign", RelatedSink + "func f(p: ref/i32, q: ref/i32, slot: uniq/(ref/i32 during q), slot2: uniq/(ref/i32 during q))\n{z}    var d = E.init(x: q, s: slot@move)\n    d.x = p\n    d = E.init(x: q, s: slot2@move)\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: d = E.init(x: q, s: slot2@move) | UnprovenOriginRelation_Kd: var d = E.init(x: q, s: slot@move)" },
        { "droptup", RelatedSink + "func f(p: ref/i32, q: ref/i32, slot: uniq/(ref/i32 during q))\n{z}    var d = E.init(x: q, s: slot@move)\n    d.x = p\n    let e = (d@move, 1)\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: var d = E.init(x: q, s: slot@move)" },
        { "droplet", RelatedSink + "func f(p: ref/i32, q: ref/i32, slot: uniq/(ref/i32 during q))\n{z}    var b = E.init(x: q, s: slot@move)\n    b.x = p\n    let d = b@move\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: var b = E.init(x: q, s: slot@move)" },
        { "droparray", RelatedSink + "func f(p: ref/i32, q: ref/i32, slot: uniq/(ref/i32 during q))\n{z}    var d = [E.init(x: q, s: slot@move)]\n    d[0].x = p\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: var d = [E.init(x: q, s: slot@move)]" },
        { "dropclo", RelatedSink + "func f(p: ref/i32, q: ref/i32, slot: uniq/(ref/i32 during q))\n{z}    var d = E.init(x: q, s: slot@move)\n    d.x = p\n    let k = func [d@move] () => ()\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: var d = E.init(x: q, s: slot@move)" },
        { "clo", RelatedView + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during q\n{z}    var d = D.init(x: q, y: q)\n    d.x = p\n    let k = func [d@move] () -> ref/i32 during q => d.x\n    return k()\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: let k = func [d@move] () -> ref/i32 during q => d.x" },
        { "cloy", RelatedView + ShortView + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during q\n{z}    var d = D.init(x: q, y: q)\n    d.x = p\n    let k = func [d@move] () -> ref/i32 during q => d.short()\n    return k()\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: let k = func [d@move] () -> ref/i32 during q => d.short()" },
        { "cloclo", RelatedView + ShortView + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during q\n{z}    var d = D.init(x: q, y: q)\n    d.x = p\n    let k = func [d@move] () => d.short()\n    let m = func [k@move] () -> ref/i32 during q => k()\n    return m()\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: let m = func [k@move] () -> ref/i32 during q => k()" },
        { "cloin", RelatedView + ShortView + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during q\n{z}    var d = D.init(x: q, y: q)\n    d.x = p\n    let k = func [d@move] () -> ref/i32 during q\n        let m = func [d@ref] () -> ref/i32 during q => d.short()\n        return m()\n    return k()\n", "    origin p outlives q\n", "UnprovenOriginRelation_Kd: let m = func [d@ref] () -> ref/i32 during q => d.short()" },

        // An abstract Type's owned atom (SPEC 15.2.3; PLAN G2439) is an Origin like another below a raw Borrow's layer: a `var` states it, and a
        // Closure's creation for a `let` that it carries.
        { "owned-var", "func st<T>(x: ref/T during static) -> i32 => 0\nunsafe func f<P>(p: raw/P, c: bool{z}) -> i32\n    unsafe\n        var t = (*p)@ref\n        return st(t)\n", ", z: ref/P during static", "UnprovenOriginRelation_Kd: return st(t)" },
        { "owned-again", "func st<T>(x: ref/T during static) -> i32 => 0\nunsafe func f<P>(p: raw/P, c: bool{z}) -> i32\n    unsafe\n        var t = (*p)@ref\n        t = (*p)@ref\n        return st(t)\n", ", z: ref/P during static", "UnprovenOriginRelation_Kd: return st(t)" },
        { "owned-join", "func st<T>(x: ref/T during static) -> i32 => 0\nunsafe func f<P>(p: raw/P, c: bool{z}) -> i32\n    unsafe\n        var t = if c => (*p)@ref else => (*p)@ref\n        return st(t)\n", ", z: ref/P during static", "UnprovenOriginRelation_Kd: return st(t)" },
        { "owned-closure", "func of<T>(x: ref/T during q) -> ref/i32 during q => $abort(\"of\")\nunsafe func f<P>(x: ref/i32, p: raw/P{z}) -> ref/i32 during x\n    unsafe\n        let t = (*p)@ref\n        let k = func [t] () => of(t)\n        return k()\n", ", z: ref/P during x", "UnprovenOriginRelation_Kd: return k()" },

        // The same over a projection's atom, which the local's region keeps whole (PLAN G2422, G2439), one that names an Origin included: the
        // local's Type names that Origin itself (PLAN G2414).
        { "projection-argument-var", "contract K\n    associate X(step)\nfunc at<T>(x: ref/T during static) -> i32 => 0\nunsafe func f<P>(p: raw/(P.(K).X(a)), x: ref/i32 during a{z}) -> i32\n    P is K\n    unsafe\n        var t = (*p)@ref\n        return at(t)\n", ", z: ref/P.(K).X(a) during static", "UnprovenOriginRelation_Kd: return at(t)" },
        { "projection-var", "contract K\n    associate Y\nfunc st<T>(x: ref/T during static) -> i32 => 0\nunsafe func f<P>(p: raw/P.(K).Y, c: bool{z}) -> i32\n    P is K\n    unsafe\n        var t = (*p)@ref\n        return st(t)\n", ", z: ref/P.(K).Y during static", "UnprovenOriginRelation_Kd: return st(t)" },
        { "projection-closure", "contract K\n    associate Y\nfunc of<T>(x: ref/T during q) -> ref/i32 during q => $abort(\"of\")\nunsafe func f<P>(x: ref/i32, p: raw/P.(K).Y{z}) -> ref/i32 during x\n    P is K\n    unsafe\n        let t = (*p)@ref\n        let k = func [t] () => of(t)\n        return k()\n", ", z: ref/P.(K).Y during x", "UnprovenOriginRelation_Kd: return k()" },

        // No raw Borrow: a call owes the solution of its own slot that only a Function Type's input gives (SPEC 15.3.4; OwesSolution; PLAN G2439).
        { "owned-solution", "struct Sink<T>\n    public let g: (T) -> i32\n    public init(g: (T) -> i32) => self.g = g@move\nfunc f<P>(g: (ref/P during static) -> i32{z}) -> i32\n    let s = Sink.init(g@move)\n    return 0\n", ", y: ref/P during static", "UnprovenOriginRelation_Kd: let s = Sink.init(g@move)" },

        // No call: a Closure's omitted result is taken well formed where it is called, and its body states it.
        { "resclo", OpenSlots + "func f(x: ref/i32, w: ref/i32) -> ref/i32 during w\n{z}    let h = func [x] ()\n        var t = D.init(p: .None, q: .None)\n        let z: ref/i32 during t.a = x\n        return t\n    let r = h()\n    let k = func [r] (z: ref/i32 during r.a) -> ref/i32 during r.b => z\n    return k(x)\n", "    origin x outlives w\n", "UnprovenOriginRelation_Kd: return k(x)" },
    };

    // What the relations must not take: no row at a raw Borrow or at a finite end, and a pair layer's only in the cases that have it.
    public static TheoryData<string, string, string> RawRows => new()
    {
        { "key-let", "struct Node {a}\n    public var key: i32\n    public var value: ref/i32 during a\nunsafe func key(p: raw/(Node during a)) -> ref/i32 during o\n    unsafe\n        let n = (*p)@ref\n        return n.key@ref\n", string.Empty },
        { "key-direct", "struct Node {a}\n    public var key: i32\n    public var value: ref/i32 during a\nunsafe func key(p: raw/(Node during a)) -> ref/i32 during o\n    unsafe => return (*p).key@ref\n", string.Empty },
        { "key-self", "struct Node {a}\n    public var key: i32\n    public var value: ref/i32 during a\nstruct List {a}\n    public let head: raw/(Node during a)\n    public init(head: raw/(Node during a)) => self.head = head\n    public unsafe func first(self: ref/Self) -> ref/i32 during self\n        unsafe\n            var n = (*self.head)@ref\n            return n.key@ref\n", string.Empty },
        { "pair-var", "unsafe func f<s/T>(p: raw/(s/T), q: raw/(s/T), c: bool) -> ref/(s/T) during o\n    unsafe\n        var a = (*p)@ref\n        return a\n", string.Empty },
        { "pair-var-uniq", "unsafe func f<s/T>(p: raw/(s/T), q: raw/(s/T), c: bool) -> uniq/(s/T) during o\n    unsafe\n        var a = (*p)@uniq\n        return a@move\n", "Unsupported_Kd: unsafe func f<s/T>(p: raw/(s/T), q: raw/(s/T), c: bool) -> uniq/(s/T) during o" }, // V: the owner case leaves T's carrier out of p's and q's crossing bound, so the result rests (the owner's O-891 (a): O-889 (A')'s class; V again with PLAN G2415)
        { "pair-pattern", "unsafe func f<s/T>(p: raw/Option<s/T>) -> Option<ref/(s/T) during o>\n    unsafe\n        match (*p)@ref\n            .Some(let t) => return .Some(t)\n            .None => return .None\n", string.Empty },
        { "pair-field", "struct W<s/T>\n    public let p: raw/(s/T)\n    public init(p: raw/(s/T)) => self.p = p\n    public unsafe func get(self: ref/Self) -> ref/(s/T) during o\n        unsafe\n            var a = (*self.p)@ref\n            return a\n", string.Empty },
        { "pair-nested", "unsafe func f<s/T>(p: raw/(s/T during c)) -> ref/(s/T during c) during t\n    s is owner or ref\n    unsafe\n        let u = (*p)@ref\n        func inner(v: ref/(s/T during c) during u) -> ref/(s/T during c) during u => v\n        return inner(u)\n", string.Empty },
        { "contra-id", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc id<T>(t: T) -> T => t@move\nfunc f(hz: C, n: ref/i32 during hz.s) -> i32\n    var zk: C{z} = hz@move\n    let b0 = id(zk@ref)\n    let d = func [zk@move] (y: ref/i32 during hz.s) -> i32 => (zk.call)(y)\n    return d(n)\n", string.Empty },
        { "contra-raw", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(hz: C, n: ref/i32 during hz.s) -> i32\n    var zk: C{z} = hz@move\n    let p = zk@raw\n    unsafe\n        let b0 = (*p)@ref\n    let d = func [zk@move] (y: ref/i32 during hz.s) -> i32 => (zk.call)(y)\n    return d(n)\n", string.Empty },
        { "contra-tuple", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc id<T>(t: T) -> T => t@move\nfunc f(hz: C, n: ref/i32 during hz.s) -> i32\n    var zk: C{z} = hz@move\n    let b0 = (zk@ref, 1)\n    let d = func [zk@move] (y: ref/i32 during hz.s) -> i32 => (zk.call)(y)\n    return d(n)\n", string.Empty },
        { "contra-borrow", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc pass(v: ref/i32) -> ref/i32 during v => v\nfunc both(a: ref/i32, b: ref/i32) -> ref/i32 => a\nfunc f(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n    origin hz.s outlives t\n    var zk: C{z} = hz@move\n    let b0 = zk@ref\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    let b = q@ref\n    return b@follow\n", string.Empty },
        { "fin-let-a", "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let m = n@ref\n    let t = D.init(p: .None, q: .Some(m))\n    let k = func [t, m] () -> Option<ref/i32 during m> => t.q\n    match k()\n        .Some(let r) => return r@follow\n        .None => return 0\n", string.Empty },
        { "jnv-clo-fix-a", "struct Mk<T>\n    Self is Copy\n    public let n: i32\n    public init() => self.n = 0\n\nfunc tag(z: ref/i32) -> Mk<ref/i32 during z> => Mk<ref/i32 during z>.init()\nfunc same(p: Mk<ref/i32 during c>, q: Mk<ref/i32 during c>) -> i32 => 0\n\nstruct I {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let m: Mk<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, m: Mk<ref/i32 during b>)\n        self.p = p\n        self.m = m\n\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let m = tag(n@ref)\n    let t = I.init(p: .Some(y), m: m)\n    let k = func [t, m] () -> i32 => same(t.m, m)\n    return k()\n", string.Empty },
        { "n-let-a", "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n\nfunc f(y: ref/i32) -> Option<ref/i32 during y>\n    let t = D.init(p: .None, q: .Some(y))\n    let k = func [t] () -> Option<ref/i32 during y> => t.q\n    return k()\n", string.Empty },

        // Sound, and errors by 15.6.1's letter (var-of-raw, closure-of-raw, omitted-result): the raw Borrow's layer needs `a outlives t`,
        // which nothing says. The repair is the clause, a `let` (var-of-raw, omitted-result) or the written result; omitted-result is
        // valid, its published Origin has no Semantics case.
        { "var-of-raw", "struct Node {a}\n    public var key: i32\n    public var value: ref/i32 during a\nunsafe func key(p: raw/(Node during a)) -> ref/i32 during o\n    unsafe\n        var n = (*p)@ref\n        return n.key@ref\n", "UnprovenOriginRelation_Kd: return n.key@ref" },
        { "closure-of-raw", "struct Node {a}\n    public var key: i32\n    public var value: ref/i32 during a\nunsafe func key(p: raw/(Node during a)) -> ref/i32 during o\n    unsafe\n        let n = (*p)@ref\n        let k = func [n] () => n.key@ref\n        return k()\n", "UnprovenOriginRelation_Kd: return k()" },
        { "omitted-result", "unsafe func f<s/T>(p: raw/(s/T)) -> ref/(s/T) during o\n    let k = func [p] ()\n        unsafe\n            var a = (*p)@ref\n            return a\n    return k()\n", "UnprovenOriginRelation_Kd: return k()" },
        // The same over an abstract Type's owned atom (PLAN G2439): errors by the letter too; stated, and a `let` with no Closure, accepted.
        { "owned-var-of-raw", "struct Node<K>\n    public var key: i32\n    public var value: K\nunsafe func key<K>(p: raw/Node<K>) -> ref/i32 during o\n    unsafe\n        var n = (*p)@ref\n        return n.key@ref\n", "UnprovenOriginRelation_Kd: return n.key@ref" },
        { "owned-var-of-raw-stated", "struct Node<K>\n    public var key: i32\n    public var value: K\nunsafe func key<K>(p: raw/Node<K>, z: ref/Node<K> during o) -> ref/i32 during o\n    unsafe\n        var n = (*p)@ref\n        return n.key@ref\n", string.Empty },
        { "owned-closure-of-raw", "struct Node<K>\n    public var key: i32\n    public var value: K\nunsafe func key<K>(p: raw/Node<K>) -> ref/i32 during o\n    unsafe\n        let n = (*p)@ref\n        let k = func [n] () => n.key@ref\n        return k()\n", "UnprovenOriginRelation_Kd: return k()" },
        { "owned-closure-of-raw-stated", "struct Node<K>\n    public var key: i32\n    public var value: K\nunsafe func key<K>(p: raw/Node<K>, z: ref/Node<K> during o) -> ref/i32 during o\n    unsafe\n        let n = (*p)@ref\n        let k = func [n] () => n.key@ref\n        return k()\n", string.Empty },
        { "owned-let-of-raw", "struct Node<K>\n    public var key: i32\n    public var value: K\nunsafe func key<K>(p: raw/Node<K>) -> ref/i32 during o\n    unsafe\n        let n = (*p)@ref\n        return n.key@ref\n", string.Empty },

        // holder-of-raw, valid (o757 ruling 8, S; O-757 (A), SPEC 15.3.2, 15.3.3): W's Field condition is W's formation, assumed of get's written
        // result `W<s/T> during o` in its body; the A2 formation twins (a2-let-i, a2-arg-i, a2-fld-i) stay rejected. Refused as on dev until
        // a construction's slot has a value per Semantics case (JoinOwnerBounds joins the pair's o, stored only in s's borrow cases, into the
        // one value every case reads; M's design-j item 4, open for F): the record is dev's.
        { "holder-of-raw", "public struct W<T> {a}\n    public let v: ref/T during a\n    public init(v: ref/T during a) => self.v = v@move\nunsafe func get<s/T>(p: raw/(s/T)) -> W<s/T> during o\n    unsafe\n        let w = W.init((*p)@ref)\n        return w@move\n", "UnprovenOriginRelation_Kd: return w@move" },
    };

    [Theory]
    [MemberData(nameof(RoadRows))]
    public void ABodyThatAssumesATypeTakesItWellFormed(string road, string program, string clause, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(road, program.Replace("{z}", string.Empty, StringComparison.Ordinal) + MainDeclaration, records);
        CompilationTestHelper.AssertRecordsAtLines($"{road}, stated", program.Replace("{z}", clause, StringComparison.Ordinal) + MainDeclaration, string.Empty);
    }

    [Theory]
    [MemberData(nameof(RawRows))]
    public void ARawBorrowStatesNoRelationOfItsOwn(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + MainDeclaration, records);

    // SPEC 15.3.6, 15.6.5 (PLAN G1944; DECISIONS R7-M358): `static outlives v` is a region's upper bound, its candidate where it is the only
    // one, on each path into the region graph: a written layer in a body (a `var`'s struct slot, a local's own omitted Origin, a pair slot in
    // its borrow cases, a Closure's, a nested function's and a `uniq` layer's region, an invariant slot), a default's initializer and an
    // initializer's fit. It hides no other upper bound (meet-i: q; leak-i: the store's finite Origin), and a pair slot holds it only in the
    // borrow case (pair-i, invariant-i: the owner case has none). With one predicate a shared raw anchor bounds an initializer's Origin as
    // an assignment and an annotation do; a region it bounds is not Owned (anchor, anchor-if, anchor-let: the owner's O-822 (B), PLAN G2081),
    // and in a Closure it is no top (anchor-closure-i). A written layer of the region's own local alone is an own relation, which gives no candidate (var, let,
    // uniq, closure, captured, nested: invalid by the owner's O-984 (A), 12-19, accepted before PLAN G2483). Labels from SPEC before the runs: `artifacts/units/rs-6h/` (labels.md, m-review/labels.md), `rs-5/labels.md`.
    // Fail first: every V row (UnprovenConstraint_Kd at `need`, `hold`; invariant: UnprovenOriginRelation_Kd at e).
    public static TheoryData<string, string, string> StaticBoundRows => new()
    {
        { "slot", ViewD + NeedOwned + "func f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    var h: Option<D{x}> = .None\n    let k2: Option<ref/(ref/i32 during static) during x.s> = .None\n    need(h@move)\n    return 0\n", string.Empty },
        { "var", NeedOwned + "func f() -> i32\n    var h: Option<ref/(ref/i32 during static)> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd: need(h@move)" },
        { "let", NeedOwned + "func f() -> i32\n    let h: Option<ref/(ref/i32 during static)> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd: need(h@move)" },
        { "uniq", NeedOwned + "func f() -> i32\n    var h: Option<uniq/(ref/i32 during static)> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd: need(h@move)" },
        { "closure", NeedOwned + "func f() -> i32\n    let k = func [] () -> i32\n        var h: Option<ref/(ref/i32 during static)> = .None\n        need(h@move)\n        return 0\n    return k()\n", "UnprovenConstraint_Kd: need(h@move)" },
        { "captured", NeedOwned + "func f() -> i32\n    var h: Option<ref/(ref/i32 during static)> = .None\n    let k = func [h] () -> i32\n        need(h)\n        return 0\n    return k()\n", "UnprovenConstraint_Kd: need(h)" },
        { "nested", NeedOwned + "func f() -> i32\n    func g() -> i32\n        var h: Option<ref/(ref/i32 during static)> = .None\n        need(h@move)\n        return 0\n    return g()\n", "UnprovenConstraint_Kd: need(h@move)" },
        { "default", NeedOwned + "func mk(e: Option<ref/(ref/i32 during static) during o> = .None) -> Option<ref/(ref/i32 during static) during o> => e\nfunc f() -> i32\n    let e = mk()\n    need(e)\n    return 0\n", string.Empty },
        { "fit", HoldOwned + "func g(s: ref/i32 during static)\n    var o: Option<ref/i32> = .Some(s)\n    hold(o)\n", string.Empty },
        { "fit-let", HoldOwned + "func g(s: ref/i32 during static)\n    let o: Option<ref/i32> = .Some(s)\n    hold(o)\n", string.Empty },
        { "pair", ViewD + NeedOwned + "func f<s/T>(q: ref/i32) -> i32\n    s is ref\n    var h: Option<D{x}> = .None\n    let k2: Option<s/(ref/i32 during static) during x.s> = .None\n    need(h@move)\n    return 0\n", string.Empty },
        { "pair-i", ViewD + NeedOwned + "func f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    var h: Option<D{x}> = .None\n    let k2: Option<s/(ref/i32 during static) during x.s> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd: need(h@move)" },
        { "pair-meet", ViewD + NeedOwned + "func f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during static) during x.s> = .None\n    need(h@move)\n    return 0\n", string.Empty },
        { "meet", ViewD + NeedOwned + "func f<s/T>(q: ref/i32, r: ref/i32) -> i32\n    s is owner or ref\n    origin r outlives static\n    var h: Option<D{x}> = .None\n    let k2: Option<ref/(ref/i32 during r) during x.s> = .None\n    need(h@move)\n    return 0\n", string.Empty },
        { "meet-i", ViewD + NeedOwned + "func f(q: ref/i32) -> i32\n    var h: Option<D{x}> = .None\n    let k: Option<ref/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during static) during x.s> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd: need(h@move)" },
        { "leak-i", "func f(g: ref/i32 during static, q: ref/i32) -> Option<ref/(ref/i32 during static) during q>\n    let own = g\n    var h: Option<ref/(ref/i32 during static)> = .None\n    h = .Some(own@ref)\n    return h\n", "ComparisonLoanConflict_Kd: let own = g | UnsatisfiedOriginRelation_Kd: return h" },
        { "invariant", InvariantE + "    let k: Option<ref/(ref/i32 during static) during x.s> = .None\n" + InvariantUse + "        let e: Option<ref/(ref/i32 during x.s) during static> = .None\n        return 0\n    return 0\n", string.Empty },
        { "invariant-pair", InvariantE + "    let k: Option<s/(ref/i32 during static) during x.s> = .None\n" + InvariantUse + "        let e: Option<s/(ref/i32 during x.s) during static> = .None\n        return 0\n    return 0\n", string.Empty },
        { "invariant-i", InvariantE + "    let k: Option<s/(ref/i32 during static) during x.s> = .None\n" + InvariantUse + "        let e: Option<ref/(ref/i32 during x.s) during static> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref/(ref/i32 during x.s) during static> = .None" },
        { "anchor", NeedOwned + "func f(p: raw/i32) -> i32\n    unsafe\n        let u = (*p)@ref\n        var o: Option<ref/i32> = .Some(u)\n        need(o)\n    return 0\n", "UnprovenConstraint_Kd: need(o)" },
        { "anchor-if", NeedOwned + AnchorIf + "        var o: Option<ref/i32> = if c => .Some(g) else => .Some(u)\n        need(o)\n    return 0\n", "UnprovenConstraint_Kd: need(o)" },
        { "anchor-let", NeedOwned + AnchorIf + "        let o: Option<ref/i32> = if c => .Some(g) else => .Some(u)\n        need(o)\n    return 0\n", "UnprovenConstraint_Kd: need(o)" },
        { "anchor-closure-i", NeedOwned + AnchorIf + "        let k = func [u, g, c] () -> i32\n            var o: Option<ref/i32> = if c => .Some(g) else => .Some(u)\n            need(o)\n            return 0\n        return k()\n", "UnprovenConstraint_Kd: need(o)" },
    };

    [Theory]
    [MemberData(nameof(StaticBoundRows))]
    public void AStaticUpperBoundIsARegionsCandidate(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + MainDeclaration, records);

    [GeneratedRegex(@"\{(: [^{}]*)\}")]
    private static partial Regex AnnotationMark();
}
