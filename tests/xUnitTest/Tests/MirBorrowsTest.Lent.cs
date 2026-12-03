// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;

namespace XunitTest;

/// <summary>The shapes of `during self` layers and the chain programs A5's work bounds read (CallableRegionScalingTest; SPEC 5.7, 15.6
/// Holders): a read of a layer carries its layer only, since a raw pointer's value carries no Loan (SPEC 5).</summary>
public sealed partial class MirBorrowsTest
{
    // F's Packet (data .0, pair .1, arr .2, nest .3), Cell (Some case 0, Two case 1), Outer and Duo, and Mixed2 (mix .0) and Arr2.
    private const string LentShapes = """
        func usep(p: raw/u8) => ()
        struct Packet
            internal var data: raw/u8 during self
            internal var pair: (raw/u8 during self, i32)
            internal var arr: [2 of raw/u8 during self]
            internal var nest: ((raw/u8 during self, i32), i32)
            public init()
                self.data = null
                self.pair = (null, 0)
                self.arr = [null, null]
                self.nest = ((null, 1), 2)
        enum Cell
            Some(raw/u8 during self)
            Two((raw/u8 during self, i32))
            None
        struct Mixed2
            internal var mix: (raw/u8 during self, raw/u8)
            public init() => self.mix = (null, null)
        struct Outer
            internal var inner: Packet
            public init() => self.inner = Packet.init()
        struct Duo
            internal var duo: (Packet, i32)
            public init() => self.duo = (Packet.init(), 1)
        struct Arr2
            internal var ps: [2 of Packet]
            public init() => self.ps = [Packet.init(), Packet.init()]

        """;

    // A call whose result keeps its argument's Origin, so a read through the result has no closed lent position (G1301's class 1).
    private const string PickR = "func pickR(r: ref/(raw/u8, i32)) -> ref/(raw/u8, i32) during r => r\n";

    // A loop condition the body cannot decide, for the store-cycle rows.
    private const string Cond = "func cond() -> bool => true\n";

    // A struct holding a `during self` layer that reaches itself through an owning handle (SPEC 6.2 permits it), for the store-cycle rows
    // whose cycle runs through a payload (G1301 U1d: cyo, cyov, cyw, cyoqr).
    private const string CycleNode = "struct Node\n    internal var data: raw/u8 during self\n    internal var next: obj/Node\n";

    // A program whose body Copies a borrow of b.pair n times, each Copy from the one before and read through right after it is made
    // (CallableRegionScalingTest.PlacedReadsAreLinearInACopyChain).
    internal static string LentChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    let r0 = b.pair@ref\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    let r{i} = r{i - 1}\n    usep(r{i}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body stores a borrow of b.pair in r n + 1 times and reads through r after each later store: r's key forks n + 1
    // ways (CallableRegionScalingTest.StoredReadsScaleWithTheDenseTerm).
    internal static string StoredChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    var r = b.pair@ref\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append("    r = b.pair@ref\n    usep(r@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body borrows b as r0 and Copies r_(k-1) to r_k for k < n, then round a loop stores each r_k from r_(k+1) and the
    // last from r0's old value, and reads through each after the loop: an n-member store cycle read at each member
    // (CallableRegionScalingTest.StoreCyclesScaleWithTheDenseTerm).
    internal static string StoredCycle(int n)
    {
        var text = new StringBuilder(LentShapes).Append(Cond).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    var r0 = b@ref\n");
        for (var i = 1; i < n; i++)
        {
            text.Append($"    var r{i} = r{i - 1}\n");
        }

        text.Append("    while cond()\n        let t = r0\n");
        for (var i = 0; i < n - 1; i++)
        {
            text.Append($"        r{i} = r{i + 1}\n");
        }

        text.Append($"        r{n - 1} = t\n");
        for (var i = 0; i < n; i++)
        {
            text.Append($"    usep(r{i}@follow.pair.0)\n");
        }

        return text.ToString();
    }

    // A program whose body stores a borrow of b.pair in h n times, then n times Copies h to a local that a branch may store a borrow of
    // e.pair in, read through after the join: each local's key forks to h's key, a hub of n stores
    // (CallableRegionScalingTest.ForksThroughAHubScaleWithTheDenseTerm).
    internal static string StoredHub(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8, c: bool)\n    let b = Packet.init()\n    let e = Packet.init()\n")
            .Append("    var h = b.pair@ref\n").Append(string.Concat(Enumerable.Repeat("    h = b.pair@ref\n", n - 1)));
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    var y{i} = h\n    if c\n        y{i} = e.pair@ref\n    usep(y{i}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body borrows b.pair as p0, then n times borrows p_(k-1) as q_k and Copies p_k out of q_k's referent, each read
    // through right after it is made: p_k's key continues past q_k's Deref to p_(k-1)'s
    // (CallableRegionScalingTest.RefDerefChainsScaleWithTheDenseTerm).
    internal static string RefDerefChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    let p0 = b.pair@ref\n");
        for (var k = 1; k <= n; k++)
        {
            text.Append($"    let q{k} = p{k - 1}@ref\n    let p{k} = q{k}@follow\n    usep(p{k}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body makes a0 the borrows of b.pair and d.pair, then n times a_k of a_(k-1)'s element at a runtime index twice,
    // read through a_n's element at that index: each key forks over its operands, one key
    // (CallableRegionScalingTest.IndexChainsScaleWithTheDenseTerm).
    internal static string IndexChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8, i: isize)\n    let b = Packet.init()\n    let d = Packet.init()\n")
            .Append("    let a0: [2 of ref/(raw/u8, i32)] = [b.pair@ref, d.pair@ref]\n");
        for (var k = 1; k <= n; k++)
        {
            text.Append($"    let a{k}: [2 of ref/(raw/u8, i32)] = [a{k - 1}[i], a{k - 1}[i]]\n");
        }

        return text.Append($"    usep(a{n}[i]@follow.0)\n").ToString();
    }

    // A program whose body makes t0 a Tuple of a borrow of b.pair, then n times stores in t_k a Tuple of t_(k-1)'s element, again on a
    // branch, read through t_n's element: each key forks over its two stores to one key
    // (CallableRegionScalingTest.TupleChainsScaleWithTheDenseTerm).
    internal static string TupleChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8, c: bool)\n    let b = Packet.init()\n    let t0 = (b.pair@ref, 0)\n");
        for (var k = 1; k <= n; k++)
        {
            text.Append($"    var t{k} = (t{k - 1}.0, {k})\n    if c\n        t{k} = (t{k - 1}.0, {k})\n");
        }

        return text.Append($"    usep(t{n}.0@follow.0)\n").ToString();
    }

    // A program over n structs S_k, each with fields a and b of S_(k+1) and the last with a Packet p, whose body borrows S1's value as p1,
    // then stores in p_k a Reborrow of p_(k-1)'s a, or on a branch its b, read through p_n's Packet: each span holds at most two
    // candidates, where whole runs would be 2^n (CallableRegionScalingTest.NestedStructReborrowsScaleWithTheDenseTerm).
    internal static string NestedStructs(int n)
    {
        var text = new StringBuilder(LentShapes);
        for (var k = 1; k < n; k++)
        {
            text.Append($"struct S{k}\n    internal var a: S{k + 1}\n    internal var b: S{k + 1}\n    public init()\n        self.a = S{k + 1}.init()\n")
                .Append($"        self.b = S{k + 1}.init()\n");
        }

        text.Append($"struct S{n}\n    internal var p: Packet\n    public init() => self.p = Packet.init()\n")
            .Append("func f(fresh: raw/u8, c: bool)\n    let s = S1.init()\n    let p1 = s@ref\n");
        for (var k = 2; k <= n; k++)
        {
            text.Append($"    var p{k} = p{k - 1}@follow.a@ref\n    if c\n        p{k} = p{k - 1}@follow.b@ref\n");
        }

        return text.Append($"    usep(p{n}@follow.p.pair.0)\n").ToString();
    }

    // A program whose body reads b.pair's layer n times, each through a call's result made from a borrow of b.pair right before it:
    // reads of a raw layer through a call's result (CallableRegionScalingTest.UnplacedReadsScaleWithTheDenseTerm).
    internal static string UnplacedChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append(PickR).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    let q{i} = pickR(b.pair@ref)\n    usep(q{i}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body Copies b.pair, a Tuple enclosing a `during self` layer, n times through no dereference, each Copy used right
    // after it is made (CallableRegionScalingTest.EnclosingCopiesScaleWithTheDenseTerm).
    internal static string EnclosingCopyChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    let t{i} = b.pair\n    usep(t{i}.0)\n");
        }

        return text.ToString();
    }

    // A program whose body reads whole a Field enclosing a `during self` layer k Tuples deep and uses the layer through the Copy's k steps
    // (CallableRegionScalingTest.ADeepEnclosingReadIsWithinItsWalk).
    internal static string DeepEnclosingRead(int k)
        => LentShapes + $"struct Deep\n    internal var t: {new string('(', k)}raw/u8 during self{string.Concat(Enumerable.Repeat(", i32)", k))}\n" +
            $"    public init() => self.t = {new string('(', k)}null{string.Concat(Enumerable.Repeat(", 1)", k))}\n" +
            $"func f(fresh: raw/u8)\n    let b = Deep.init()\n    let t = b.t\n    usep(t{string.Concat(Enumerable.Repeat(".0", k))})\n";
}
