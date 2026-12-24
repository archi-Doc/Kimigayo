// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A Closure call keeps the Loans of every argument that its result or its environment may hold by the relations of what it
/// captured (SPEC 15.6.4, 15.8.2, 15.6.1; PLAN G2022, G2021; DECISIONS R7-M324).</summary>
public sealed partial class MirBorrowsTest
{
    // Holders of two related Origins (`==`, outlives, the converse) and one without a clause, whose methods return during the receiver.
    private const string Receivers = """
        struct Same {a, b}
            Self is Copy
            origin a == b
            public let p: Option<ref/i32 during a>
            public let q: Option<ref/i32 during b>
            public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)
                self.p = p
                self.q = q
        struct Down {a, b}
            Self is Copy
            origin a outlives b
            public let p: Option<ref/i32 during a>
            public let q: ref/i32 during b
            public init(p: Option<ref/i32 during a>, q: ref/i32 during b)
                self.p = p
                self.q = q
        struct Up {a, b}
            Self is Copy
            origin b outlives a
            public let p: Option<ref/i32 during a>
            public let q: Option<ref/i32 during b>
            public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)
                self.p = p
                self.q = q
        struct Held {a}
            Self is Copy
            public let r: ref/i32 during a
            public let v: i32
            public init(r: ref/i32 during a, v: i32)
                self.r = r
                self.v = v
            public func pick(self: ref/Self during s, z: ref/i32 during a) -> ref/i32 during s => z
            public func own(self: ref/Self during s, z: ref/i32 during a) -> ref/i32 during s => self.v@ref
            public func get(self: ref/Self during s) -> ref/i32 during s => self.v@ref
        struct Made {a, b}
            Self is Copy
            origin a == b
            public let p: Option<ref/i32 during a>
            public let q: Option<ref/i32 during b>
            public func f(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z
            public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)
                self.p = p
                self.q = q
        struct Outer {a, b}
            origin a == b
            public let p0: Option<ref/i32 during a>
            public let q0: Option<ref/i32 during b>
            public init()
                self.p0 = .None
                self.q0 = .None
            public struct Inner
                public let p: Option<ref/i32 during a>
                public let q: Option<ref/i32 during b>
                public func f(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z
                public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)
                    self.p = p
                    self.q = q
        struct Over<T> {a, b}
            public let t: T
            public let p: Option<ref/i32 during a>
            public let q: Option<ref/i32 during b>
            public func f(self: ref/Self, z: ref/i32 during a) -> Option<ref/i32 during b> => .None
            public init(t: T, p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)
                self.t = t@move
                self.p = p
                self.q = q
        struct Boxed<T>
            public let f: T
            public init(f: T) => self.f = f@move
        func same<T>(g: T) -> T => g@move
        func hold<T, A, B>(g: T, x: A, w: B) -> B => w@move

        """;

    // `own` is written while a value that may hold its borrow is read later. Each `...Bad` was accepted before G2022, as a local that holds
    // the Closure had opened its Type: the first call's Loan (called twice), by a Tuple, a Field, a generic identity, an outer Closure (once
    // over a borrow capture), with a by-case capture, with a written binding, through an exclusive argument, into a `var` binding, for a holder
    // in a Tuple and below a raw layer, and for the binding of a Pattern and of `for` items, whose slots the value relates (PLAN G2021).
    // ownBad's body never returns z, but the contract lets its result hold it (15.6.1: h.a outlives the receiver's Origin), as its method twin
    // ownMethodBad's does; countBad is its everyday form. Since PLAN G2037: a Closure that another made, whose own body rests on its maker's
    // environment (madeBad, madeLayerBad), and a region that only a later input's premise names, below a raw layer (rawInputBad) or the
    // callee's own maker's input names (rawMadeBad), and a held Item of a nested function, whose maker's input relates its Origins (itemBad).
    // Since PLAN G2045: a member of a Type whose clause makes its two Origins one, over the instance (initBad), an enclosing Type's clause
    // (outerBad), and an Item that a Closure made, neither a Closure nor held, whose maker's input relates the contract's
    // regions only through a local's values (itemValueBad: a local's region is one with its candidate for a nested body, SPEC 15.6.4, 15.6.5). The raw input of rawInputBad and rawMadeBad (and of their valid twins) names b0,
    // not the `var` region b whose value b0 is: with `during b` the call's premise at `null` (PLAN G2044) bounds b, which then is no longer
    // b0, and their Closures are refused (PLAN G2052, whose repair restores `during b`). Until then rawFwdBad keeps G2037's later input's
    // regions read at their values guarded with `during b`: its wrapper Closure takes the raw input as a parameter, so the inner call's
    // argument is typed and exact, asks no premise, and b stays b0; its record is the wrapper's, which has no name (": own = 8").
    // converseBad and madeConverseBad: where neither slot has a value, a has only the bound b, "read as what the row forms from them as recorded" (SPEC
    // 15.3.6, No candidate), so that t.a and t.b are "two regions that are one fixed Origin there" (15.6.4), whose relation passes the Loan both ways.
    [Fact]
    public void AClosureCallKeepsWhatItsEnvironmentRelates()
        => Assert.Equal(
            ["equalBad: own = 8", "twiceBad: own = 8", "tupleBad: own = 8", "fieldBad: own = 8", "idBad: own = 8", "nestBad: own = 8", "layerBad: own = 8",
                "layerNestBad: own = 8", "caseBad: own = 8", "writtenBad: own = 8", "uniqBad: own = 8", "storeBad: own = 8", "heldBad: own = 8",
                "rawBad: own = 8", "patternBad: own = 8", "forBad: own = 8", "forRefBad: own = 8", "ownBad: own = 8", "ownMethodBad: own = 8",
                "madeBad: own = 8", "madeLayerBad: own = 8", "rawInputBad: own = 8", ": own = 8", "rawMadeBad: own = 8", "itemBad: own = 8", "initBad: own = 8",
                "outerBad: own = 8",
                "itemValueBad: own = 8", "converseBad: own = 8", "madeConverseBad: own = 8", "countBad: own = 8"],
            Problems(Receivers + """
                func equalBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    return w@follow
                func twiceBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    var own: i32 = 7
                    let w = k(own@ref)
                    let u = k(y)
                    own = 8
                    return w@follow
                func tupleBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let m = (k, 1)
                    var own: i32 = 7
                    let w = (m.0)(own@ref)
                    own = 8
                    return w@follow
                func fieldBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let m = Boxed.init(f: k)
                    var own: i32 = 7
                    let w = (m.f)(own@ref)
                    own = 8
                    return w@follow
                func idBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let m = same(k)
                    var own: i32 = 7
                    let w = m(own@ref)
                    own = 8
                    return w@follow
                func nestBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let j = func [k] (z: ref/i32 during t.a) => k(z)
                    var own: i32 = 7
                    let w = j(own@ref)
                    own = 8
                    return w@follow
                func layerBad(y: ref/i32) -> i32
                    let c: i32 = 5
                    let h = Held.init(r: c@ref, v: 3)
                    let k = func [h@ref] (z: ref/i32 during h.a) => h.pick(z)
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    return w@follow
                func layerNestBad(y: ref/i32) -> i32
                    let c: i32 = 5
                    let h = Held.init(r: c@ref, v: 3)
                    let k = func [h@ref] (z: ref/i32 during h.a) => h.pick(z)
                    let j = func [k] (z: ref/i32 during h.a) => k(z)
                    var own: i32 = 7
                    let w = j(own@ref)
                    own = 8
                    return w@follow
                func caseBad<s/T>(e: s/T, y: ref/i32) -> i32
                    s is owner or ref
                    T is Copy
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t, e] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    return w@follow
                func writtenBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let n: i32 = 0
                    var k = func [t, var n] (z: ref/i32 during t.a) -> ref/i32 during t.b
                        n += 1
                        return z
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    return w@follow
                func uniqBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: uniq/i32 during t.a) -> uniq/i32 during t.b => z
                    var own: i32 = 7
                    let w = k(own@uniq)
                    own = 8
                    w@follow = 9
                    return own
                func storeBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let s: ref/i32 during t.b = y
                    var k = func [t, var s] (z: ref/i32 during t.a) -> i32
                        let o = s@follow
                        s = z
                        return o
                    var own: i32 = 7
                    let r = k(own@ref)
                    own = 8
                    return k(y)
                func heldBad(y: ref/i32) -> i32
                    let c: i32 = 5
                    var d = Down.init(p: .Some(c@ref), q: c@ref)
                    let g = (d, 1)
                    let k = func [g] (z: ref/i32 during d.a) -> ref/i32 during d.b => z
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    return w@follow
                func rawBad(y: ref/i32) -> i32
                    var t = Same.init(p: .None, q: .None)
                    let g = t@raw
                    let k = func [g] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    return w@follow
                func patternBad(y: ref/i32) -> i32
                    let n: i32 = 5
                    match Option.Some((Down.init(p: .None, q: n@ref), 1))
                        .None => return 0
                        .Some((let t, _))
                            let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                            var own: i32 = 7
                            let w = k(own@ref)
                            own = 8
                            return w@follow
                func forBad(y: ref/i32) -> i32
                    let n: i32 = 5
                    for (t, _) in [(Down.init(p: .None, q: n@ref), 1)]
                        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                        var own: i32 = 7
                        let w = k(own@ref)
                        own = 8
                        return w@follow
                    return 0
                func forRefBad(y: ref/i32) -> i32
                    let n: i32 = 5
                    for t in [Down.init(p: .None, q: n@ref)]@ref
                        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                        var own: i32 = 7
                        let w = k(own@ref)
                        own = 8
                        return w@follow
                    return 0
                func ownBad(y: ref/i32) -> i32
                    let c: i32 = 5
                    let h = Held.init(r: c@ref, v: 3)
                    let v: i32 = 4
                    let k = func [h, v] (z: ref/i32 during h.a) => v@ref
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    return w@follow
                func ownMethodBad(y: ref/i32) -> i32
                    let c: i32 = 5
                    let h = Held.init(r: c@ref, v: 3)
                    var own: i32 = 7
                    let w = h.own(own@ref)
                    own = 8
                    return w@follow
                func madeBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let make = func [t] () => func [] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let k = make()
                    let g = func [k] (z: ref/i32 during t.a) -> ref/i32 during t.b => k(z)
                    var own: i32 = 7
                    let w = g(own@ref)
                    own = 8
                    return w@follow
                func madeLayerBad(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let make = func [t] () => func [] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let k = make()
                    let g = func [k@ref] (z: ref/i32 during t.a) -> ref/i32 during t.b => k(z)
                    var own: i32 = 7
                    let w = g(own@ref)
                    own = 8
                    return w@follow
                func rawInputBad() -> i32
                    let c: i32 = 1
                    var b0 = c@ref
                    var b = b0
                    let t = Up.init(p: .None, q: .None)
                    let rp = b@raw
                    let text: Array<i32> = [1]
                    let k = func [rp, text@move] (z: ref/i32 during t.a, w: raw/(ref/(ref/i32 during t.a) during b0)) -> ref/i32 during b0
                        let used = text@move
                        return z
                    var own: i32 = 7
                    let w = k@move(own@ref, null)
                    own = 8
                    return w@follow
                func rawFwdBad() -> i32
                    let c: i32 = 1
                    var b0 = c@ref
                    var b = b0
                    let t = Up.init(p: .None, q: .None)
                    let rp = b@raw
                    let k = func [rp] (z: ref/i32 during t.a, w: raw/(ref/(ref/i32 during t.a) during b)) -> ref/i32 during b0 => z
                    let g = func [k] (w: raw/(ref/(ref/i32 during t.a) during b)) -> i32
                        var own: i32 = 7
                        let r = k(own@ref, w)
                        own = 8
                        return r@follow
                    return 1
                func rawMadeBad() -> i32
                    let c: i32 = 1
                    var b0 = c@ref
                    var b = b0
                    let t = Up.init(p: .None, q: .None)
                    let rp = b@raw
                    let make = func [rp] (w: raw/(ref/(ref/i32 during t.a) during b0))
                        let text: Array<i32> = [1]
                        return func [rp, text@move] (z: ref/i32 during t.a) -> ref/i32 during b0
                            let used = text@move
                            return z
                    let k = make(null)
                    var own: i32 = 7
                    let w = k@move(own@ref)
                    own = 8
                    return w@follow
                func itemBad(y: ref/i32) -> i32
                    let t = Up.init(p: .None, q: .None)
                    let make = func (w: Option<ref/(ref/i32 during t.a) during t.b>)
                        func inner(z: ref/i32 during t.a) -> ref/i32 during t.b => z
                        return inner
                    let k = make(.None)
                    let g = func [k] (z: ref/i32 during t.a) -> ref/i32 during t.b => k(z)
                    var own: i32 = 7
                    let w = g(own@ref)
                    own = 8
                    return w@follow
                func initBad(y: ref/i32) -> i32
                    let s = Made.init(p: .None, q: .None)
                    var own: i32 = 7
                    let w = s.f(own@ref)
                    own = 8
                    return w@follow
                func outerBad(y: ref/i32) -> i32
                    let s = Outer.Inner.init(p: .None, q: .None)
                    var own: i32 = 7
                    let w = s.f(own@ref)
                    own = 8
                    return w@follow
                func itemValueBad(y: ref/i32) -> i32
                    let t = Over.init(t: 1, p: .None, q: .None)
                    let p: Option<ref/i32 during t.a> = .None
                    let q: Option<ref/i32 during t.b> = .None
                    let u = Over.init(t: 1, p: p, q: q)
                    let make = func (m: Option<ref/(ref/i32 during u.a) during u.b>)
                        func inner(z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => .None
                        return inner
                    let k = make(.None)
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    let last = w
                    return own
                func converseBad(y: ref/i32) -> i32
                    let t = Up.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => t.q
                    let j = func [k] (z: ref/i32 during t.a) => k(z)
                    var own: i32 = 7
                    let w = k(own@ref)
                    let u = j(own@ref)
                    own = 8
                    let last = (w, u)
                    return own
                func madeConverseBad(y: ref/i32) -> i32
                    let t = Up.init(p: .None, q: .None)
                    let make = func [t] () => func [t] (z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => t.q
                    let k = make()
                    let g = func [k] (z: ref/i32 during t.a) => k(z)
                    var own: i32 = 7
                    let w = g(own@ref)
                    own = 8
                    let last = w
                    return own
                func countBad() -> i32
                    let c: i32 = 1
                    let best = c@ref
                    let zero: i32 = 0
                    var tally = func [best, var zero] (z: ref/i32 during best)
                        if z@follow > best@follow => zero += 1
                        return zero@ref
                    var own: i32 = 7
                    let w = tally(own@ref)
                    own = 8
                    return w@follow

                """));

    // The valid twins: the result read before the write, another argument's value, an environment whose Origins are unrelated to z's or related
    // the other way, each slot with a value of its own (by a Closure in a Closure too, and by one that another made; without a value in either the two are
    // one, converseBad), a parameter without the captured Origin (countOk), an argument of no captured Origin, and a generic callee, which sees the Closure as an
    // abstract Type: it relates none of its other arguments. A held Item of a local's instance whose Type argument relates its Origins the
    // other way (argItemOk: Up, `b outlives a`) keeps nothing (PLAN G2045), nor does an Item that a Closure made whose maker's input relates
    // them the other way through a local's values (itemValueOk), nor a method's result where only a Type argument's clause makes that argument's
    // own Origins one: the instance's a and b are Origins of their own, which the bounds of p and q do not relate, for a relation between a
    // value's own Origins, and one that a local's declaration states, passes no Loan (argClauseOk; 15.6, rule R, PLAN G3008).
    [Fact]
    public void AClosureCallKeepsNothingItsEnvironmentDoesNotRelate()
        => Assert.Empty(
            Problems(Receivers + """
                func equalOk(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    var own: i32 = 7
                    let n = k(own@ref)@follow
                    own = 8
                    let w = k(y)
                    own = 9
                    return w@follow + n
                func otherOk(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a, m: ref/i32) -> ref/i32 during t.b => z
                    var own: i32 = 7
                    let w = k(y, own@ref)
                    own = 8
                    return w@follow
                func nestOk(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let j = func [k] (z: ref/i32 during t.a) => k(z)
                    var own: i32 = 7
                    let n = j(own@ref)@follow
                    own = 8
                    return j(y)@follow + n
                func layerOk(y: ref/i32) -> i32
                    let c: i32 = 5
                    let h = Held.init(r: c@ref, v: 3)
                    let k = func [h@ref] (z: ref/i32 during h.a) => h.pick(z)
                    var own: i32 = 7
                    let n = k(own@ref)@follow
                    own = 8
                    return k(c@ref)@follow + n
                func storeOk(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let s: ref/i32 during t.b = y
                    var k = func [t, var s] (z: ref/i32 during t.a) -> i32
                        let o = s@follow
                        s = z
                        return o
                    var own: i32 = 7
                    let r = k(own@ref)
                    own = 8
                    return own
                func converseOk(y: ref/i32) -> i32
                    let c: i32 = 5
                    let d: i32 = 6
                    let t = Up.init(p: .Some(c@ref), q: .Some(d@ref))
                    let k = func [t] (z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => t.q
                    let j = func [k] (z: ref/i32 during t.a) => k(z)
                    var own: i32 = 7
                    let w = k(own@ref)
                    let u = j(own@ref)
                    own = 8
                    let last = (w, u)
                    return own
                func genericOk(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    var own: i32 = 7
                    let o: ref/i32 during t.b = y
                    let w = hold(k, own@ref, o)
                    own = 8
                    return w@follow
                func patternOk(y: ref/i32) -> i32
                    let n: i32 = 5
                    match Option.Some((Down.init(p: .None, q: n@ref), 1))
                        .None => return 0
                        .Some((let t, _))
                            let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                            var own: i32 = 7
                            let w = k(own@ref)@follow
                            own = 8
                            return w
                func madeOk(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let make = func [t] () => func [] (z: ref/i32 during t.a) -> ref/i32 during t.b => z
                    let k = make()
                    let g = func [k] (z: ref/i32 during t.a) -> ref/i32 during t.b => k(z)
                    var own: i32 = 7
                    let n = g(own@ref)@follow
                    own = 8
                    return g(y)@follow + n
                func madeConverseOk(y: ref/i32) -> i32
                    let c: i32 = 5
                    let d: i32 = 6
                    let t = Up.init(p: .Some(c@ref), q: .Some(d@ref))
                    let make = func [t] () => func [t] (z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => t.q
                    let k = make()
                    let g = func [k] (z: ref/i32 during t.a) => k(z)
                    var own: i32 = 7
                    let w = g(own@ref)
                    own = 8
                    let last = w
                    return own
                func rawInputOk() -> i32
                    let c: i32 = 1
                    var b0 = c@ref
                    var b = b0
                    let t = Up.init(p: .None, q: .None)
                    let rp = b@raw
                    let text: Array<i32> = [1]
                    let k = func [rp, text@move] (z: ref/i32 during t.a, w: raw/(ref/(ref/i32 during t.a) during b0)) -> ref/i32 during b0
                        let used = text@move
                        return z
                    let w = k@move(b0, null)
                    return w@follow
                func rawMadeOk() -> i32
                    let c: i32 = 1
                    var b0 = c@ref
                    var b = b0
                    let t = Up.init(p: .None, q: .None)
                    let rp = b@raw
                    let make = func [rp] (w: raw/(ref/(ref/i32 during t.a) during b0))
                        let text: Array<i32> = [1]
                        return func [rp, text@move] (z: ref/i32 during t.a) -> ref/i32 during b0
                            let used = text@move
                            return z
                    let k = make(null)
                    let w = k@move(b0)
                    return w@follow
                func itemOk(y: ref/i32) -> i32
                    let t = Up.init(p: .None, q: .None)
                    let make = func (w: Option<ref/(ref/i32 during t.a) during t.b>)
                        func inner(z: ref/i32 during t.a) -> ref/i32 during t.b => z
                        return inner
                    let k = make(.None)
                    let g = func [k] (z: ref/i32 during t.a) -> ref/i32 during t.b => k(z)
                    var own: i32 = 7
                    let n = g(own@ref)@follow
                    own = 8
                    return g(y)@follow + n
                func initOk(y: ref/i32) -> i32
                    let s = Made.init(p: .None, q: .None)
                    var own: i32 = 7
                    let n = s.f(own@ref)@follow
                    own = 8
                    return s.f(y)@follow + n
                func outerOk(y: ref/i32) -> i32
                    let s = Outer.Inner.init(p: .None, q: .None)
                    var own: i32 = 7
                    let n = (s.f(own@ref))@follow
                    own = 8
                    return s.f(y)@follow + n
                func argClauseOk(y: ref/i32) -> i32
                    let t = Same.init(p: .None, q: .None)
                    let p: Option<ref/i32 during t.a> = .None
                    let q: Option<ref/i32 during t.b> = .None
                    let s = Over.init(t: t, p: p, q: q)
                    var own: i32 = 7
                    let w = s.f(own@ref)
                    own = 8
                    let last = w
                    return own
                func itemValueOk(y: ref/i32) -> i32
                    let t = Over.init(t: 1, p: .None, q: .None)
                    let p: Option<ref/i32 during t.a> = .None
                    let q: Option<ref/i32 during t.b> = .None
                    let u = Over.init(t: 1, p: p, q: q)
                    let make = func (m: Option<ref/(ref/i32 during u.b) during u.a>)
                        func inner(z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => .None
                        return inner
                    let k = make(.None)
                    var own: i32 = 7
                    let w = k(own@ref)
                    own = 8
                    let last = w
                    return own
                func countOk() -> i32
                    let c: i32 = 1
                    let best = c@ref
                    let zero: i32 = 0
                    var tally = func [best, var zero] (z: ref/i32)
                        if z@follow > best@follow => zero += 1
                        return zero@ref
                    var own: i32 = 7
                    let w = tally(own@ref)
                    own = 8
                    return w@follow

                """));
}
