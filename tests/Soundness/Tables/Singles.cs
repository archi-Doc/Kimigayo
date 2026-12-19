// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>A pair of twins that no combination of rows expresses, as one marked text.</summary>
/// <param name="Name">The name, which a line of <c>known.tsv</c> gives as <c>single:name</c>.</param>
/// <param name="Reason">What its relation rests on, and so why it is no row.</param>
internal sealed record TwinText(string Name, string Reason)
{
    /// <summary>Gets both twins as one text: a line that begins with <c>-</c> stands only in the open twin, one with <c>+</c> only in the closed twin,
    /// and one with a space in both. The text holds <c>public func run() -> i32</c>, and names the function of the use and the one that holds the short
    /// storage as TwinWriter does, <c>carry</c> and <c>outer</c>.</summary>
    public required string Text { get; init; }

    /// <summary>Writes a twin as a group.</summary>
    /// <param name="twin">The open or the closed twin.</param>
    /// <param name="group">The name of the group.</param>
    /// <returns>The group's text.</returns>
    public string Write(Twin twin, string group)
    {
        var lines = this.Text.Split('\n').Where(x => x.FirstOrDefault() switch
        {
            ' ' => true,
            '-' => twin == Twin.Open,
            '+' => twin == Twin.Closed,
            _ => throw new FormatException($"{this.Name}: a line begins with none of the three marks: {x}"),
        });
        return $"group {group}\n{Template.Indent(string.Join('\n', lines.Select(static x => x[1..])))}\n";
    }
}

/// <summary>The pairs of twins that stand beside the covering set. A pair whose leak is closed stays: its open twin must be rejected from then on.</summary>
internal static class Singles
{
    internal static readonly TwinText[] All =
    [
        new("percall-vc", "a value call's argument: the identity of a per-call Origin where one Function Type syntax stands at two levels (15.3.4); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> Option<ref/i32>
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during m> => .Some(z.0)
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during x> => .Some(x)
                 func real(p: ref/((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32)) during k, y: uniq/(ref/i32 during c) during d) -> Option<ref/i32 during k>
                     match p.0(y@follow, p.1)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return .None
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let h: W<(W<i32, (ref/i32 during b, i32)>.(Fn).T0, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0 = real
                -    let g: (ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32 during b> = second
                +    let g: (ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32> = first
                     let t = (g@move, (w, 0))
                     let r = h(t@ref, y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("percall-vr", "a value call's result: the identity of a per-call Origin where one Function Type syntax stands at two levels (15.3.4); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V, R>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> (R, Option<ref/i32>)
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> (i32, Option<ref/i32 during m>) => (0, .Some(z.0))
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> (i32, Option<ref/i32 during x>) => (0, .Some(x))
                 func useN(n: (ref/i32, (ref/i32 during b, i32)) -> (i32, Option<ref/i32>), z: (ref/i32 during b, i32), y: uniq/(ref/i32 during c)) -> i32
                     match n(y@follow, z).1
                         .Some(let r) => y@follow = r
                         .None => ()
                     return 0
                 func giveAt(x: ref/i32 during k, i: (i32, Option<ref/i32 during b>, Option<ref/i32 during c>)) -> (((ref/i32, (ref/i32 during b, i32)) -> (i32, Option<ref/i32>), (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, Option<ref/i32 during k>) => (useN, .None)
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let h: W<i32, (i32, Option<ref/i32 during b>, Option<ref/i32 during c>), (W<i32, (ref/i32 during b, i32), i32>.(Fn).T0, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32>.(Fn).T0 = giveAt
                -    let g: (ref/i32, (ref/i32 during b, i32)) -> (i32, Option<ref/i32 during b>) = second
                +    let g: (ref/i32, (ref/i32 during b, i32)) -> (i32, Option<ref/i32>) = first
                     let s = h(w, (0, .None, .None))
                     let i = s.0(g@move, (w, 0), y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("percall-ce", "an anonymous function at an expected Type: the identity of a per-call Origin where one Function Type syntax stands at two levels (15.3.4); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> Option<ref/i32>
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during m> => .Some(z.0)
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during x> => .Some(x)
                 func useN(n: (ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, z: (ref/i32 during b, i32), y: uniq/(ref/i32 during c)) -> i32
                     match n(y@follow, z)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return 0
                 func apply(h: (ref/(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d) -> Option<ref/i32>, w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let u: ((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32 = useN
                     let t = (u@move, (w, 0))
                     let r = h(t@ref, y)
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let h: W<((W<i32, (ref/i32 during b, i32)>.(Fn).T0, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0 = func [] (p, y)
                -        let i = p.0(second, p.1, y)
                +        let i = p.0(first, p.1, y)
                         return .None
                     apply(h@move, w, y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("percall-en", "a conversion, the enclosing required side: the same identity, in one comparison chain (15.3.7); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> Option<ref/i32>
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during m> => .Some(z.0)
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during x> => .Some(x)
                 func useN(n: (ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, z: (ref/i32 during b, i32), y: uniq/(ref/i32 during c)) -> i32
                     match n(y@follow, z)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return 0
                -func g(p: ref/(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32 during b>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)) during k, y: uniq/(ref/i32 during c) during d) -> Option<ref/i32 during k>
                +func g(p: ref/(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)) during k, y: uniq/(ref/i32 during c) during d) -> Option<ref/i32 during k>
                -    let i = p.0(second, p.1, y)
                +    let i = p.0(first, p.1, y)
                     return .None
                 func apply(h: (ref/(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d) -> Option<ref/i32>, w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let u: ((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32 = useN
                     let t = (u@move, (w, 0))
                     let r = h(t@ref, y)
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let h: W<((W<i32, (ref/i32 during b, i32)>.(Fn).T0, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0 = g
                     apply(h@move, w, y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("percall-cf", "a conformance's input: the same identity, in one comparison chain (15.3.7); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> Option<ref/i32>
                 struct W2<U, V>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> Option<ref/i32>
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during m> => .Some(z.0)
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during x> => .Some(x)
                 struct L
                     public func useN(n: (ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, z: (ref/i32 during b, i32), y: uniq/(ref/i32 during c)) -> i32
                         match n(y@follow, z)
                             .Some(let r) => y@follow = r
                             .None => ()
                         return 0
                     public func apply(h: (ref/(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d) -> Option<ref/i32>, w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                         let u: ((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32 = useN
                         let t = (u@move, (w, 0))
                         let r = h(t@ref, y)
                -func g(p: ref/(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32 during b>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)) during k, y: uniq/(ref/i32 during c) during d) -> Option<ref/i32 during k>
                +func g(p: ref/(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)) during k, y: uniq/(ref/i32 during c) during d) -> Option<ref/i32 during k>
                -    let i = p.0(second, p.1, y)
                +    let i = p.0(first, p.1, y)
                     return .None
                 contract Maker
                -    func take(self: ref/Self, h: W2<(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32 during b>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0, w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                +    func take(self: ref/Self, h: W2<(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0, w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                 struct D
                     Self is Maker
                     public init()
                         ()
                     public func take(self: ref/Self, h: W<((W<i32, (ref/i32 during b, i32)>.(Fn).T0, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0, w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                         L.apply(h@move, w, y)
                 func via<M>(m: ref/M, w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     M is Maker
                -    let h: W2<(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32 during b>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0 = g
                +    let h: W2<(((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32), uniq/(ref/i32 during c)) -> i32, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0 = g
                     m.take(h@move, w, y)
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let d = D.init()
                     via(d@ref, w, y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("percall-cr", "a conversion's result: the same identity, in one comparison chain (15.3.7); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V, R>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> (R, Option<ref/i32>)
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> (i32, Option<ref/i32 during m>) => (0, .Some(z.0))
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> (i32, Option<ref/i32 during x>) => (0, .Some(x))
                -func f(x: ref/(ref/i32 during b) during a, i: i32) -> ((ref/i32, (ref/i32 during b, i32)) -> (i32, Option<ref/i32 during a>), Option<ref/i32 during a>) => (second, .None)
                +func f(x: ref/(ref/i32 during b) during a, i: i32) -> ((ref/i32, (ref/i32 during b, i32)) -> (i32, Option<ref/i32>), Option<ref/i32 during a>) => (first, .None)
                 func apply(h: (ref/(ref/i32 during b), i32) -> ((ref/i32, (ref/i32 during b, i32)) -> (i32, Option<ref/i32>), Option<ref/i32>), w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let s = h(w@ref, 0)
                     match s.0(y@follow, (w, 0)).1
                         .Some(let r) => y@follow = r
                         .None => ()
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let h: W<ref/i32 during b, i32, W<i32, (ref/i32 during b, i32), i32>.(Fn).T0>.(Fn).T0 = f
                     apply(h@move, w, y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("percall-os", "a conversion, one signature on each side: the same identity, in one comparison chain (15.3.7); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> Option<ref/i32>
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during m> => .Some(z.0)
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during x> => .Some(x)
                 func real(p: ref/(W<i32, (ref/i32 during b, i32)>.(Fn).T0, (ref/i32 during b, i32)) during k, y: uniq/(ref/i32 during c) during d) -> Option<ref/i32 during k>
                     match p.0(y@follow, p.1)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return .None
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                -    let h: W<((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32 during b>, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0 = real
                +    let h: W<((ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32>, (ref/i32 during b, i32)), uniq/(ref/i32 during c) during d>.(Fn).T0 = real
                -    let g: (ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32 during b> = second
                +    let g: (ref/i32, (ref/i32 during b, i32)) -> Option<ref/i32> = first
                     let t = (g@move, (w, 0))
                     let r = h(t@ref, y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("percall-ca", "a call, one signature on each side: the same identity, in one comparison chain (15.3.7); no relation of b and e")
        {
            Text = """
                 contract Fn
                     associate T0
                 struct W<U, V, R>
                     Self is Fn
                     associate Fn.T0 is (ref/U, V) -> (R, Option<ref/i32>)
                 func second(x: ref/i32, z: (ref/i32 during m, i32)) -> (Option<ref/i32 during m>, Option<ref/i32 during x>) => (.Some(z.0), .None)
                 func first(x: ref/i32, z: (ref/i32 during m, i32)) -> (Option<ref/i32 during x>, Option<ref/i32 during x>) => (.Some(x), .None)
                -func f(x: ref/(ref/i32 during b) during a, i: i32) -> (W<i32, (ref/i32 during b, i32), Option<ref/i32 during a>>.(Fn).T0, Option<ref/i32 during a>) => (second, .None)
                +func f(x: ref/(ref/i32 during b) during a, i: i32) -> ((ref/i32, (ref/i32 during b, i32)) -> (Option<ref/i32>, Option<ref/i32>), Option<ref/i32 during a>) => (first, .None)
                 func apply(h: (ref/(ref/i32 during b), i32) -> ((ref/i32, (ref/i32 during b, i32)) -> (Option<ref/i32>, Option<ref/i32>), Option<ref/i32>), w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let s = h(w@ref, 0)
                     match s.0(y@follow, (w, 0)).0
                         .Some(let r) => y@follow = r
                         .None => ()
                 func carry(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)
                     let h: W<ref/i32 during b, i32, (ref/i32, (ref/i32 during b, i32)) -> (Option<ref/i32>, Option<ref/i32>)>.(Fn).T0 = f
                     apply(h@move, w, y)
                 func outer(y: uniq/(ref/i32 during c))
                     let short: Array<i32> = [7, 7, 7, 7]
                     carry(short[0]@ref, y)
                 public func run() -> i32
                     let one: i32 = 7
                     var slot: ref/i32 = one@ref
                     outer(slot@uniq)
                     return slot@follow
                """,
        },
        new("owned-drop", "a Closure's own input proves its environment Owned (7.7.4): pair 12 excludes every captured conversion, so no combination reaches it")
        {
            Text = """
                -struct G {s}
                +struct G
                -    public let v: ref/i32 during s
                +    public let v: i32
                     public let seen: raw/i32
                -    public init(v: ref/i32 during s, seen: raw/i32)
                +    public init(v: i32, seen: raw/i32)
                         self.v = v
                         self.seen = seen
                     drop
                -        unsafe => *self.seen = self.v@follow
                +        unsafe => *self.seen = self.v
                 func carry(x: ref/i32 during a, seen: raw/i32) -> (Option<ref/(ref/i32 during a) during static>) -> i32
                -    let g = G.init(x, seen)
                +    let g = G.init(x@follow, seen)
                     return func [g@move] (p: Option<ref/(ref/i32 during a) during static>) -> i32 => 0
                 func outer(seen: raw/i32)
                     var z: Array<i32> = [7, 7, 7]
                     let f = carry(z[0]@ref, seen)
                     z = [1, 2, 3]
                 public func run() -> i32
                     var seen: i32 = 0
                     outer(seen@raw)
                     return seen
                """,
        },
        new("owned-box", "a Closure's own input proves its environment Owned (7.7.4): pair 12 excludes every captured conversion, so no combination reaches it")
        {
            Text = """
                -struct G {s}
                +struct G
                -    public let v: ref/i32 during s
                +    public let v: i32
                     public let seen: raw/i32
                -    public init(v: ref/i32 during s, seen: raw/i32)
                +    public init(v: i32, seen: raw/i32)
                         self.v = v
                         self.seen = seen
                     drop
                -        unsafe => *self.seen = self.v@follow
                +        unsafe => *self.seen = self.v
                 struct Box {s}
                     public let f: (Option<ref/(ref/i32 during s) during static>) -> i32
                     public init(f: (Option<ref/(ref/i32 during s) during static>) -> i32) => self.f = f@move
                 func carry(x: ref/i32 during a, seen: raw/i32) -> Box{r}
                     origin r.s == a
                -    let g = G.init(x, seen)
                +    let g = G.init(x@follow, seen)
                     return Box.init(func [g@move] (p: Option<ref/(ref/i32 during a) during static>) -> i32 => 0)
                 func outer(seen: raw/i32)
                     var z: Array<i32> = [7, 7, 7]
                     let f = carry(z[0]@ref, seen)
                     z = [1, 2, 3]
                 public func run() -> i32
                     var seen: i32 = 0
                     outer(seen@raw)
                     return seen
                """,
        },
        new("copy-case", "`is Copy` proven for an owner: two owners hold one buffer, nothing borrows")
        {
            Text = """
                 func g<s2/U>(b: ref/i32 during q, w: s2/U) -> i32
                     s2 is owner or ref
                     U is Copy
                     let d: U = w@follow
                     return 11
                 func k<s/T>(z: s/T, p: ref/i32, w: s/(ref/string during a)) -> i32
                -    s is owner or ref
                +    s is ref
                     let r = g<s/(ref/string during a)>(p, w@move)
                     return r
                 public func run() -> i32
                     let five: i32 = 5
                     let seven: i32 = 7
                     let nine: string = "n\(five)"
                +    let w1 = nine@ref
                -    let r = k(five, seven@ref, nine@ref)
                +    let r = k(five@ref, seven@ref, w1@ref)
                     return if nine == "n5" => 7 else => 0
                """,
        },
        new("published-min", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{z} = hz@move
                         let zz = func [] (w: ref/i32 during z.s) -> ref/i32 during z.s => w
                         let p3: (ref/i32 during z.s) -> ref/i32 during y = zz@move
                         return func [p3@move] (w: ref/i32 during z.s) -> ref/i32 during y => p3(w)
                     let c = f1@move()
                     return c(q)
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref, C.init(func [] (w: ref/i32) -> i32 => 0))
                     return r@follow
                """,
        },
        new("published-u", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e; q bounds k.s from above, without which k.s has no candidate (15.3.6: a covariant position takes its upper bounds alone) and `c(q)` is an error in both twins")
        {
            Text = """
                 struct D {s}
                     public let v: ref/i32 during s
                     public init(v: ref/i32 during s) => self.v = v
                 func carry(q: ref/i32, y: ref/i32) -> ref/i32 during y
                +    origin q outlives y
                     let f1 = func [q, y] ()
                         var g: Option<D{k}> = .Some(D.init(q))
                             origin k.s outlives q
                         func inner(w: Option<ref/i32 during k.s>) -> i32 => 0
                         let zz = func [] (w: ref/i32 during k.s) -> ref/i32 during k.s => w
                         let p3: (ref/i32 during k.s) -> ref/i32 during y = zz@move
                         return func [p3@move] (w: ref/i32 during k.s) -> ref/i32 during y => p3(w)
                     let c = f1()
                     return c(q)
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref)
                     return r@follow
                """,
        },
        new("published-j1", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y, q] ()
                         var zk: C{z} = hz@move
                         let zz = func [] (w: ref/i32 during z.s) -> ref/i32 during z.s => w
                         let p3: (ref/i32 during z.s) -> ref/i32 during y = zz@move
                         let e = func [zk@move, p3@move, q] () -> ref/i32 during y => p3(q)
                         return e()
                     return f1@move()
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref, C.init(func [] (w: ref/i32) -> i32 => 0))
                     return r@follow
                """,
        },
        new("published-n1", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{z} = hz@move
                         let zu: C{u} = zk@move
                         let p3: (ref/i32 during u.s) -> ref/i32 during y = func [] (w: ref/i32 during u.s) -> ref/i32 during u.s => w
                         return func [p3@move] (w: ref/i32 during u.s) -> ref/i32 during y => p3(w)
                     let c = f1@move()
                     return c(q)
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref, C.init(func [] (w: ref/i32) -> i32 => 0))
                     return r@follow
                """,
        },
        new("published-n2", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e; q bounds k.s from above, without which k.s has no candidate (15.3.6: a covariant position takes its upper bounds alone) and `c(q)` is an error in both twins")
        {
            Text = """
                 struct D {s}
                     public let v: ref/i32 during s
                     public init(v: ref/i32 during s) => self.v = v
                 func carry(q: ref/i32, y: ref/i32) -> ref/i32 during y
                +    origin q outlives y
                     let f1 = func [q, y] ()
                         var g: Option<D{k}> = .Some(D.init(q))
                             origin k.s outlives q
                         func inner(w: Option<ref/i32 during k.s>) -> i32 => 0
                         let h: Option<D{u}> = g@move
                         let p3: (ref/i32 during u.s) -> ref/i32 during y = func [] (w: ref/i32 during u.s) -> ref/i32 during u.s => w
                         return func [p3@move] (w: ref/i32 during u.s) -> ref/i32 during y => p3(w)
                     let c = f1()
                     return c(q)
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref)
                     return r@follow
                """,
        },
        new("published-n3", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y, q] ()
                         var zk: C{z} = hz@move
                         let zu: C{u} = zk@move
                         let p3: (ref/i32 during u.s) -> ref/i32 during y = func [] (w: ref/i32 during u.s) -> ref/i32 during u.s => w
                         let e = func [zu@move, p3@move, q] () -> ref/i32 during y => p3(q)
                         return e()
                     return f1@move()
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref, C.init(func [] (w: ref/i32) -> i32 => 0))
                     return r@follow
                """,
        },
        new("published-eq1", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{z} = hz@move
                         var zv: C{u} = zk@move
                             origin u.s == z.s
                         let p3: (ref/i32 during u.s) -> ref/i32 during y = func [] (w: ref/i32 during u.s) -> ref/i32 during u.s => w
                         return func [p3@move] (w: ref/i32 during u.s) -> ref/i32 during y => p3(w)
                     let c = f1@move()
                     return c(q)
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref, C.init(func [] (w: ref/i32) -> i32 => 0))
                     return r@follow
                """,
        },
        new("published-eq2", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{z} = hz@move
                         let zv: C{u} = zk@move
                             origin u.s == z.s
                         let p3: (ref/i32 during u.s) -> ref/i32 during y = func [] (w: ref/i32 during u.s) -> ref/i32 during u.s => w
                         return func [p3@move] (w: ref/i32 during u.s) -> ref/i32 during y => p3(w)
                     let c = f1@move()
                     return c(q)
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref, C.init(func [] (w: ref/i32) -> i32 => 0))
                     return r@follow
                """,
        },
        new("published-mt", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C, y2: ref/i32) -> ref/i32 during y2
                     origin q outlives hz.s
                     origin y2 outlives hz.s
                     origin y outlives y2
                +    origin q outlives y2
                     let f1 = func [hz@move, y, y2] ()
                         var zk: C{z} = hz@move
                         let zu: C{u} = zk@move
                         let p3: (ref/i32 during u.s) -> ref/i32 during y2 = func [] (w: ref/i32 during u.s) -> ref/i32 during (u.s and y) => w
                         return func [p3@move] (w: ref/i32 during u.s) -> ref/i32 during y2 => p3(w)
                     let c = f1@move()
                     return c(q)
                 public func run() -> i32
                     let one: i32 = 1
                +    let local: i32 = 7
                     var r: ref/i32 = one@ref
                     if true
                -        let local: i32 = 7
                         r = carry(local@ref, one@ref, C.init(func [] (w: ref/i32) -> i32 => 0), one@ref)
                     return r@follow
                """,
        },
        new("projection-identity", "the projection stands behind an identity premise, `T is P.(K).X(y)`: the layer's Type names no Origin; the plain forms (pa1, pa8, pa9, pa19, pa21) are the Source row projectionArgument. dev rejects the open twin, C1's c2 accepted it")
        {
            Text = """
                 contract K
                     associate X(step)
                 struct S
                     Self is K
                     associate X(step) is i32
                     public init() => ()
                 func f<T, P>(t: Option<ref/T during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b
                     P is K
                     T is P.(K).X(y)
                +    origin y outlives b
                     return y
                 func carry(p: ref/i32 during e, o: ref/i32) -> ref/i32 during e
                +    origin o outlives e
                     return f<i32, S>(.None, p, o)
                -func outer(w: ref/i32) -> ref/i32 during w
                -    let short: i32 = 7
                -    return carry(w, short@ref)
                 public func run() -> i32
                     let one: i32 = 1
                -    let d1 = outer(one@ref)
                +    let seven: i32 = 7
                +    let d1 = carry(one@ref, seven@ref)
                     return d1@follow
                """,
        },
        new("slot-meet", "the closed twin's slot is solved to a meet, `during (e and b)`, and used at an Origin that both outlive: b and e stay unrelated, so no clause of the frame states it (a meet is a later row)")
        {
            Text = """
                 func mk(x8: ref/i32, x9: ref/i32) -> Option<ref/(ref/i32 during x8) during x9> => .None
                 func viaResult<E>(f: (ref/i32 during x, ref/i32 during y) -> E, x8: ref/i32 during x, x9: ref/i32 during y) -> E => f(x8, x9)
                 func pick(w: Option<ref/(ref/i32 during a) during z>, v: ref/i32 during a, p: uniq/(ref/i32 during z))
                     p@follow = v
                -func carry(o: ref/i32 during b, k: ref/i32 during e, p: uniq/(ref/i32 during e))
                +func carry(o: ref/i32 during b, k: ref/i32 during e, p: uniq/(ref/i32 during q))
                +    origin b outlives q
                +    origin e outlives q
                     let w = viaResult(mk, o, k)
                     pick(w@move, o, p)
                -func outer(k: ref/i32 during e, p: uniq/(ref/i32 during e))
                +public func run() -> i32
                     let short: i32 = 7
                -    carry(short@ref, k, p)
                -public func run() -> i32
                     let one: i32 = 1
                     var slot: ref/i32 = one@ref
                -    outer(one@ref, slot@uniq)
                +    carry(short@ref, one@ref, slot@uniq)
                     return slot@follow
                """,
        },
        new("case-left", "a case variable's member bounded by a later `let` region without a candidate, the value read as the variable's candidate in a Closure (15.3.6: what is left out is checked against the candidate; PLAN G2420)")
        {
            Text = """
                 struct D {s}
                     public let v: ref/i32 during s
                     public init(v: ref/i32 during s) => self.v = v
                 func carry(z: ref/i32, x: ref/i32) -> ref/i32 during z
                +    origin x outlives z
                     var a = z
                     let e: Option<D{u}> = .None
                     let e2: Option<D{u2}> = .None
                     var b = z
                     let y0: ref/i32 during u2.s = x
                     let y1: ref/i32 during u.s = y0
                     a = b
                     b = a
                     b = y1
                     let d = func [b] () -> ref/i32 during z => b
                     return d()
                 func outer(z: ref/i32) -> i32
                     var n: Array<i32> = [7, 8, 9]
                     let r = carry(z, n[0]@ref)
                +    let s = r@follow
                     n = [1, 2, 3, 4]
                -    return r@follow
                +    return s
                 public func run() -> i32
                     let one: i32 = 1
                     return outer(one@ref)
                """,
        },
        new("case-left-below", "as case-left, the bound left out only by the walk below a region that reads its lower bounds, v.s, under t.s, whose other bound a1 is no end of v.s (15.3.6's \"instead\", the owner's O-962 (B); PLAN G2199)")
        {
            Text = """
                 struct C {s}
                     public let call: (ref/i32 during s) -> i32
                     public init(call: (ref/i32 during s) -> i32) => self.call = call@move
                 struct D {s}
                     public let v: ref/i32 during s
                     public init(v: ref/i32 during s) => self.v = v
                 func carry(z: ref/i32, x: ref/i32, a1: ref/i32) -> ref/i32 during z
                +    origin x outlives z
                     var a = z
                     let e: Option<D{u}> = .None
                     let e0: Option<D{u0}> = .None
                     var m: Option<C{v}> = .None
                     var n: Option<D{t}> = .None
                     let g1: Option<ref/(ref/i32 during v.s) during t.s> = .None
                     let g2: Option<ref/(ref/i32 during a1) during t.s> = .None
                     var b = z
                     let y0: ref/i32 during u0.s = x
                     let y1: ref/i32 during v.s = y0
                     let y2: ref/i32 during u.s = y1
                     a = b
                     b = a
                     b = y2
                     let d = func [b] () -> ref/i32 during z => b
                     return d()
                 func outer(z: ref/i32) -> i32
                     var n: Array<i32> = [7, 8, 9]
                     let r = carry(z, n[0]@ref, z)
                +    let s = r@follow
                     n = [1, 2, 3, 4]
                -    return r@follow
                +    return s
                 public func run() -> i32
                     let one: i32 = 1
                     return outer(one@ref)
                """,
        },
        new("signature-premise-compared", "the relation is a nested function's own premise (15.3.4, 15.6.1), the function never called; another function's comparison needs it of the region of a local of the body (PLAN G2309)")
        {
            Text = """
                 func carry(q: ref/i32, r: ref/i32) -> ref/i32 during r
                +    origin q outlives r
                     var h: ref/i32 = r
                     func u(p: Option<ref/(ref/i32 during q) during h>) => ()
                     func m(x: ref/i32 during q) -> ref/i32 during q => x
                     let f: (ref/i32 during q) -> ref/i32 during h = m
                     h = f(q)
                     return h
                -func outer(w: ref/i32) -> ref/i32 during w
                -    let short: i32 = 7
                -    return carry(short@ref, w)
                 public func run() -> i32
                     let one: i32 = 1
                -    let d1 = outer(one@ref)
                +    let seven: i32 = 7
                +    let d1 = carry(seven@ref, one@ref)
                     return d1@follow
                """,
        },
        new("signature-premise-carried", "as signature-premise-compared; a Closure that carries the local needs it, read through the candidate of the local's region (15.6.5; PLAN G2309)")
        {
            Text = """
                 func carry(q: ref/i32, r: ref/i32) -> ref/i32 during r
                +    origin q outlives r
                     var h: ref/i32 = r
                     func u(p: Option<ref/(ref/i32 during q) during h>) => ()
                     let g = func [h] (x: ref/i32 during q) -> ref/i32 during h => x
                     h = g(q)
                     return h
                -func outer(w: ref/i32) -> ref/i32 during w
                -    let short: i32 = 7
                -    return carry(short@ref, w)
                 public func run() -> i32
                     let one: i32 = 1
                -    let d1 = outer(one@ref)
                +    let seven: i32 = 7
                +    let d1 = carry(seven@ref, one@ref)
                     return d1@follow
                """,
        },
        new("letless-maker", "a maker's returned Closure over a `let` region of the maker's body with no candidate, outlived by its one source there (15.3.6, 15.6.5, 15.8.2; PLAN G2538): no Route returns a maker's Closure. The use and its write stand in carry, since the frame's Errors say nothing of the use")
        {
            Text = """
                 struct D9 {s}
                     public let v: ref/i32 during s
                     public init(v: ref/i32 during s) => self.v = v
                 func carry(p: uniq/i32) -> i32
                     let x = p@follow@ref
                     let mk = func [x] ()
                         let b: Option<D9{y}> = .None
                         let k: ref/i32 during y.s = x
                         return func [k] () -> i32 => k@follow
                     let g = mk()
                -    p@follow = 5
                     let r = g()
                +    p@follow = 5
                     return r
                 func outer() -> i32
                     var short: i32 = 7
                     return carry(short@uniq)
                 public func run() -> i32 => outer()
                """,
        },
    ];
}
