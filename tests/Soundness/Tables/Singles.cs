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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{m}/i32> => .Some(z.0)
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{x}/i32> => .Some(x)
                 func real(p: ref{origin k}/((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{origin b}/i32, i32)), y: uniq{origin d}/ref{origin c}/i32) -> Option<ref{k}/i32>
                     match p.0(y@follow, p.1)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return .None
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let h: W<(W<i32, (ref{b}/i32, i32)>.(Fn).T0, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32>.(Fn).T0 = real
                -    let g: (ref/i32, (ref{b}/i32, i32)) -> Option<ref{b}/i32> = second
                +    let g: (ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32> = first
                     let t = (g@move, (w, 0))
                     let r = h(t@ref, y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> (i32, Option<ref{m}/i32>) => (0, .Some(z.0))
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> (i32, Option<ref{x}/i32>) => (0, .Some(x))
                 func useN(n: (ref/i32, (ref{b}/i32, i32)) -> (i32, Option<ref/i32>), z: (ref{origin b}/i32, i32), y: uniq/ref{origin c}/i32) -> i32
                     match n(y@follow, z).1
                         .Some(let r) => y@follow = r
                         .None => ()
                     return 0
                 func giveAt(x: ref{origin k}/i32, i: (i32, Option<ref{origin b}/i32>, Option<ref{origin c}/i32>)) -> (((ref/i32, (ref{b}/i32, i32)) -> (i32, Option<ref/i32>), (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, Option<ref{k}/i32>) => (useN, .None)
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let h: W<i32, (i32, Option<ref{b}/i32>, Option<ref{c}/i32>), (W<i32, (ref{b}/i32, i32), i32>.(Fn).T0, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32>.(Fn).T0 = giveAt
                -    let g: (ref/i32, (ref{b}/i32, i32)) -> (i32, Option<ref{b}/i32>) = second
                +    let g: (ref/i32, (ref{b}/i32, i32)) -> (i32, Option<ref/i32>) = first
                     let s = h(w, (0, .None, .None))
                     let i = s.0(g@move, (w, 0), y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{m}/i32> => .Some(z.0)
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{x}/i32> => .Some(x)
                 func useN(n: (ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, z: (ref{origin b}/i32, i32), y: uniq/ref{origin c}/i32) -> i32
                     match n(y@follow, z)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return 0
                 func apply(h: (ref/(((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32) -> Option<ref/i32>, w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let u: ((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32 = useN
                     let t = (u@move, (w, 0))
                     let r = h(t@ref, y)
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let h: W<((W<i32, (ref{b}/i32, i32)>.(Fn).T0, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32>.(Fn).T0 = func [] (p, y)
                -        let i = p.0(second, p.1, y)
                +        let i = p.0(first, p.1, y)
                         return .None
                     apply(h@move, w, y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{m}/i32> => .Some(z.0)
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{x}/i32> => .Some(x)
                 func useN(n: (ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, z: (ref{origin b}/i32, i32), y: uniq/ref{origin c}/i32) -> i32
                     match n(y@follow, z)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return 0
                -func g(p: ref{origin k}/(((ref/i32, (ref{b}/i32, i32)) -> Option<ref{b}/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{origin b}/i32, i32)), y: uniq{origin d}/ref{origin c}/i32) -> Option<ref{k}/i32>
                +func g(p: ref{origin k}/(((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{origin b}/i32, i32)), y: uniq{origin d}/ref{origin c}/i32) -> Option<ref{k}/i32>
                -    let i = p.0(second, p.1, y)
                +    let i = p.0(first, p.1, y)
                     return .None
                 func apply(h: (ref/(((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32) -> Option<ref/i32>, w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let u: ((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32 = useN
                     let t = (u@move, (w, 0))
                     let r = h(t@ref, y)
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let h: W<((W<i32, (ref{b}/i32, i32)>.(Fn).T0, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32>.(Fn).T0 = g
                     apply(h@move, w, y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{m}/i32> => .Some(z.0)
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{x}/i32> => .Some(x)
                 struct L
                     public func useN(n: (ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, z: (ref{origin b}/i32, i32), y: uniq/ref{origin c}/i32) -> i32
                         match n(y@follow, z)
                             .Some(let r) => y@follow = r
                             .None => ()
                         return 0
                     public func apply(h: (ref/(((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32) -> Option<ref/i32>, w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                         let u: ((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32 = useN
                         let t = (u@move, (w, 0))
                         let r = h(t@ref, y)
                -func g(p: ref{origin k}/(((ref/i32, (ref{b}/i32, i32)) -> Option<ref{b}/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{origin b}/i32, i32)), y: uniq{origin d}/ref{origin c}/i32) -> Option<ref{k}/i32>
                +func g(p: ref{origin k}/(((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{origin b}/i32, i32)), y: uniq{origin d}/ref{origin c}/i32) -> Option<ref{k}/i32>
                -    let i = p.0(second, p.1, y)
                +    let i = p.0(first, p.1, y)
                     return .None
                 contract Maker
                -    func take(self: ref/Self, h: W2<(((ref/i32, (ref{b}/i32, i32)) -> Option<ref{b}/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{origin b}/i32, i32)), uniq{origin d}/ref{origin c}/i32>.(Fn).T0, w: ref{b}/i32, y: uniq{d}/ref{c}/i32)
                +    func take(self: ref/Self, h: W2<(((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{origin b}/i32, i32)), uniq{origin d}/ref{origin c}/i32>.(Fn).T0, w: ref{b}/i32, y: uniq{d}/ref{c}/i32)
                 struct D
                     Self is Maker
                     public init()
                         ()
                     public func take(self: ref/Self, h: W<((W<i32, (ref{b}/i32, i32)>.(Fn).T0, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{origin b}/i32, i32)), uniq{origin d}/ref{origin c}/i32>.(Fn).T0, w: ref{b}/i32, y: uniq{d}/ref{c}/i32)
                         L.apply(h@move, w, y)
                 func via<M>(m: ref/M, w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     M is Maker
                -    let h: W2<(((ref/i32, (ref{b}/i32, i32)) -> Option<ref{b}/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32>.(Fn).T0 = g
                +    let h: W2<(((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32), uniq/ref{c}/i32) -> i32, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32>.(Fn).T0 = g
                     m.take(h@move, w, y)
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let d = D.init()
                     via(d@ref, w, y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> (i32, Option<ref{m}/i32>) => (0, .Some(z.0))
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> (i32, Option<ref{x}/i32>) => (0, .Some(x))
                -func f(x: ref{origin a}/ref{origin b}/i32, i: i32) -> ((ref/i32, (ref{b}/i32, i32)) -> (i32, Option<ref{a}/i32>), Option<ref{a}/i32>) => (second, .None)
                +func f(x: ref{origin a}/ref{origin b}/i32, i: i32) -> ((ref/i32, (ref{b}/i32, i32)) -> (i32, Option<ref/i32>), Option<ref{a}/i32>) => (first, .None)
                 func apply(h: (ref/ref{b}/i32, i32) -> ((ref/i32, (ref{b}/i32, i32)) -> (i32, Option<ref/i32>), Option<ref/i32>), w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let s = h(w@ref, 0)
                     match s.0(y@follow, (w, 0)).1
                         .Some(let r) => y@follow = r
                         .None => ()
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let h: W<ref{b}/i32, i32, W<i32, (ref{b}/i32, i32), i32>.(Fn).T0>.(Fn).T0 = f
                     apply(h@move, w, y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{m}/i32> => .Some(z.0)
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> Option<ref{x}/i32> => .Some(x)
                 func real(p: ref{origin k}/(W<i32, (ref{origin b}/i32, i32)>.(Fn).T0, (ref{b}/i32, i32)), y: uniq{origin d}/ref{origin c}/i32) -> Option<ref{k}/i32>
                     match p.0(y@follow, p.1)
                         .Some(let r) => y@follow = r
                         .None => ()
                     return .None
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                -    let h: W<((ref/i32, (ref{b}/i32, i32)) -> Option<ref{b}/i32>, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32>.(Fn).T0 = real
                +    let h: W<((ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32>, (ref{b}/i32, i32)), uniq{d}/ref{c}/i32>.(Fn).T0 = real
                -    let g: (ref/i32, (ref{b}/i32, i32)) -> Option<ref{b}/i32> = second
                +    let g: (ref/i32, (ref{b}/i32, i32)) -> Option<ref/i32> = first
                     let t = (g@move, (w, 0))
                     let r = h(t@ref, y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                 func second(x: ref/i32, z: (ref{origin m}/i32, i32)) -> (Option<ref{m}/i32>, Option<ref{x}/i32>) => (.Some(z.0), .None)
                 func first(x: ref/i32, z: (ref{origin m}/i32, i32)) -> (Option<ref{x}/i32>, Option<ref{x}/i32>) => (.Some(x), .None)
                -func f(x: ref{origin a}/ref{origin b}/i32, i: i32) -> (W<i32, (ref{b}/i32, i32), Option<ref{a}/i32>>.(Fn).T0, Option<ref{a}/i32>) => (second, .None)
                +func f(x: ref{origin a}/ref{origin b}/i32, i: i32) -> ((ref/i32, (ref{b}/i32, i32)) -> (Option<ref/i32>, Option<ref/i32>), Option<ref{a}/i32>) => (first, .None)
                 func apply(h: (ref/ref{b}/i32, i32) -> ((ref/i32, (ref{b}/i32, i32)) -> (Option<ref/i32>, Option<ref/i32>), Option<ref/i32>), w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let s = h(w@ref, 0)
                     match s.0(y@follow, (w, 0)).0
                         .Some(let r) => y@follow = r
                         .None => ()
                 func carry(w: ref{origin b}/i32, y: uniq{origin d}/ref{origin c}/i32)
                     let h: W<ref{b}/i32, i32, (ref/i32, (ref{b}/i32, i32)) -> (Option<ref/i32>, Option<ref/i32>)>.(Fn).T0 = f
                     apply(h@move, w, y)
                 func outer(y: uniq/ref{origin c}/i32)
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
                -struct G {origin s}
                +struct G
                -    public let v: ref{s}/i32
                +    public let v: i32
                     public let seen: raw/i32
                -    public init(v: ref{s}/i32, seen: raw/i32)
                +    public init(v: i32, seen: raw/i32)
                         self.v = v
                         self.seen = seen
                     drop
                -        unsafe => *self.seen = self.v@follow
                +        unsafe => *self.seen = self.v
                 func carry(x: ref{origin a}/i32, seen: raw/i32) -> (Option<ref{static}/ref{a}/i32>) -> i32
                -    let g = G.init(x, seen)
                +    let g = G.init(x@follow, seen)
                     return func [g@move] (p: Option<ref{static}/ref{a}/i32>) -> i32 => 0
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
                -struct G {origin s}
                +struct G
                -    public let v: ref{s}/i32
                +    public let v: i32
                     public let seen: raw/i32
                -    public init(v: ref{s}/i32, seen: raw/i32)
                +    public init(v: i32, seen: raw/i32)
                         self.v = v
                         self.seen = seen
                     drop
                -        unsafe => *self.seen = self.v@follow
                +        unsafe => *self.seen = self.v
                 struct Box {origin s}
                     public let f: (Option<ref{static}/ref{s}/i32>) -> i32
                     public init(f: (Option<ref{static}/ref{s}/i32>) -> i32) => self.f = f@move
                 func carry(x: ref{origin a}/i32, seen: raw/i32) -> Box{a}
                -    let g = G.init(x, seen)
                +    let g = G.init(x@follow, seen)
                     return Box.init(func [g@move] (p: Option<ref{static}/ref{a}/i32>) -> i32 => 0)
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
                 func g<s2/U>(b: ref{origin q}/i32, w: s2/U) -> i32
                     s2 is owner or ref
                     U is Copy
                     let d: U = w@follow
                     return 11
                 func k<s/T>(z: s/T, p: ref/i32, w: s/ref{origin a}/string) -> i32
                -    s is owner or ref
                +    s is ref
                     let r = g<s/ref{a}/string>(p, w@move)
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
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{origin z} = hz@move
                         let zz = func [] (w: ref{z}/i32) -> ref{z}/i32 => w
                         let p3: (ref{z}/i32) -> ref{y}/i32 = zz@move
                         return func [p3@move] (w: ref{z}/i32) -> ref{y}/i32 => p3(w)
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
        new("published-u", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e; q bounds k from above, without which k has no candidate (15.3.6: a covariant position takes its upper bounds alone) and `c(q)` is an error in both twins")
        {
            Text = """
                 struct D {origin s}
                     public let v: ref{s}/i32
                     public init(v: ref{s}/i32) => self.v = v
                 func carry(q: ref/i32, y: ref/i32) -> ref{y}/i32
                +    origin q outlives y
                     let f1 = func [q, y] ()
                         var g: Option<D{origin k}> = .Some(D.init(q))
                         let b0: Option<ref{q}/ref{k}/i32> = .None
                         let inner = func [] (w: Option<ref{k}/i32>) -> i32 => 0
                         let zz = func [] (w: ref{k}/i32) -> ref{k}/i32 => w
                         let p3: (ref{k}/i32) -> ref{y}/i32 = zz@move
                         return func [p3@move] (w: ref{k}/i32) -> ref{y}/i32 => p3(w)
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
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y, q] ()
                         var zk: C{origin z} = hz@move
                         let zz = func [] (w: ref{z}/i32) -> ref{z}/i32 => w
                         let p3: (ref{z}/i32) -> ref{y}/i32 = zz@move
                         let e = func [zk@move, p3@move, q] () -> ref{y}/i32 => p3(q)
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
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{origin z} = hz@move
                         let zu: C{origin u} = zk@move
                         let p3: (ref{u}/i32) -> ref{y}/i32 = func [] (w: ref{u}/i32) -> ref{u}/i32 => w
                         return func [p3@move] (w: ref{u}/i32) -> ref{y}/i32 => p3(w)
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
        new("published-n2", "the published value of a solved region (`var` or `let` slot) in a header inside a Closure: the longer end is no Origin that a contract names, so it is no relation of b and e; q bounds k from above, without which k has no candidate (15.3.6: a covariant position takes its upper bounds alone) and `c(q)` is an error in both twins")
        {
            Text = """
                 struct D {origin s}
                     public let v: ref{s}/i32
                     public init(v: ref{s}/i32) => self.v = v
                 func carry(q: ref/i32, y: ref/i32) -> ref{y}/i32
                +    origin q outlives y
                     let f1 = func [q, y] ()
                         var g: Option<D{origin k}> = .Some(D.init(q))
                         let b0: Option<ref{q}/ref{k}/i32> = .None
                         let inner = func [] (w: Option<ref{k}/i32>) -> i32 => 0
                         let h: Option<D{origin u}> = g@move
                         let p3: (ref{u}/i32) -> ref{y}/i32 = func [] (w: ref{u}/i32) -> ref{u}/i32 => w
                         return func [p3@move] (w: ref{u}/i32) -> ref{y}/i32 => p3(w)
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
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y, q] ()
                         var zk: C{origin z} = hz@move
                         let zu: C{origin u} = zk@move
                         let p3: (ref{u}/i32) -> ref{y}/i32 = func [] (w: ref{u}/i32) -> ref{u}/i32 => w
                         let e = func [zu@move, p3@move, q] () -> ref{y}/i32 => p3(q)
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
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{origin z} = hz@move
                         var zv: C{origin u} = zk@move
                         let b0: Option<ref{z}/ref{u}/i32> = .None
                         let b1: Option<ref{u}/ref{z}/i32> = .None
                         let p3: (ref{u}/i32) -> ref{y}/i32 = func [] (w: ref{u}/i32) -> ref{u}/i32 => w
                         return func [p3@move] (w: ref{u}/i32) -> ref{y}/i32 => p3(w)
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
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
                     origin q outlives hz.s
                     origin y outlives hz.s
                +    origin q outlives y
                     let f1 = func [hz@move, y] ()
                         var zk: C{origin z} = hz@move
                         let zv: C{origin u} = zk@move
                         let b0: Option<ref{z}/ref{u}/i32> = .None
                         let b1: Option<ref{u}/ref{z}/i32> = .None
                         let p3: (ref{u}/i32) -> ref{y}/i32 = func [] (w: ref{u}/i32) -> ref{u}/i32 => w
                         return func [p3@move] (w: ref{u}/i32) -> ref{y}/i32 => p3(w)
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
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 func carry(q: ref/i32, y: ref/i32, hz: C, y2: ref/i32) -> ref{y2}/i32
                     origin q outlives hz.s
                     origin y2 outlives hz.s
                     origin y outlives y2
                +    origin q outlives y2
                     let f1 = func [hz@move, y, y2] ()
                         var zk: C{origin z} = hz@move
                         let zu: C{origin u} = zk@move
                         let p3: (ref{u}/i32) -> ref{y2}/i32 = func [] (w: ref{u}/i32) -> ref{u and y}/i32 => w
                         return func [p3@move] (w: ref{u}/i32) -> ref{y2}/i32 => p3(w)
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
        new("projection-identity", "the projection stands behind an identity premise, `T is P.(K).X{y}`: the layer's Type names no Origin; the plain forms (pa1, pa8, pa9, pa19, pa21) are the Source row projectionArgument. dev rejects the open twin, C1's c2 accepted it")
        {
            Text = """
                 contract K
                     associate X{origin step}
                 struct S
                     Self is K
                     associate X{_} is i32
                     public init() => ()
                 func f<T, P>(t: Option<ref{origin b}/T>, a: ref{b}/i32, y: ref/i32) -> ref{b}/i32
                     P is K
                     T is P.(K).X{y}
                +    origin y outlives b
                     return y
                 func carry(p: ref{origin e}/i32, o: ref/i32) -> ref{e}/i32
                +    origin o outlives e
                     return f<i32, S>(.None, p, o)
                -func outer(w: ref/i32) -> ref{w}/i32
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
        new("slot-meet", "the closed twin's slot is solved to a meet, `{e and b}`, and used at an Origin that both outlive: b and e stay unrelated, so no clause of the frame states it (a meet is a later row)")
        {
            Text = """
                 func mk(x8: ref/i32, x9: ref/i32) -> Option<ref{x9}/ref{x8}/i32> => .None
                 func viaResult<E>(f: (ref{x}/i32, ref{y}/i32) -> E, x8: ref{origin x}/i32, x9: ref{origin y}/i32) -> E => f(x8, x9)
                 func pick(w: Option<ref{origin z}/ref{origin a}/i32>, v: ref{a}/i32, p: uniq/ref{z}/i32)
                     p@follow = v
                -func carry(o: ref{origin b}/i32, k: ref{origin e}/i32, p: uniq/ref{e}/i32)
                +func carry(o: ref{origin b}/i32, k: ref{origin e}/i32, p: uniq/ref{origin q}/i32)
                +    origin b outlives q
                +    origin e outlives q
                     let w = viaResult(mk, o, k)
                     pick(w@move, o, p)
                -func outer(k: ref{origin e}/i32, p: uniq/ref{e}/i32)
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
                 struct D {origin s}
                     public let v: ref{s}/i32
                     public init(v: ref{s}/i32) => self.v = v
                 func carry(z: ref/i32, x: ref/i32) -> ref{z}/i32
                +    origin x outlives z
                     var a = z
                     let e: Option<D{origin u}> = .None
                     let e2: Option<D{origin u2}> = .None
                     var b = z
                     let y0: ref{u2}/i32 = x
                     let y1: ref{u}/i32 = y0
                     a = b
                     b = a
                     b = y1
                     let d = func [b] () -> ref{z}/i32 => b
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
        new("case-left-below", "as case-left, the bound left out only by the walk below a region that reads its lower bounds, v, under t, whose other bound a1 is no end of v (15.3.6's \"instead\", the owner's O-962 (B); PLAN G2199)")
        {
            Text = """
                 struct C {origin s}
                     public let call: (ref{s}/i32) -> i32
                     public init(call: (ref{s}/i32) -> i32) => self.call = call@move
                 struct D {origin s}
                     public let v: ref{s}/i32
                     public init(v: ref{s}/i32) => self.v = v
                 func carry(z: ref/i32, x: ref/i32, a1: ref/i32) -> ref{z}/i32
                +    origin x outlives z
                     var a = z
                     let e: Option<D{origin u}> = .None
                     let e0: Option<D{origin u0}> = .None
                     var m: Option<C{origin v}> = .None
                     var n: Option<D{origin t}> = .None
                     let g1: Option<ref{t}/ref{v}/i32> = .None
                     let g2: Option<ref{t}/ref{a1}/i32> = .None
                     var b = z
                     let y0: ref{u0}/i32 = x
                     let y1: ref{v}/i32 = y0
                     let y2: ref{u}/i32 = y1
                     a = b
                     b = a
                     b = y2
                     let d = func [b] () -> ref{z}/i32 => b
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
                 func carry(q: ref/i32, r: ref/i32) -> ref{r}/i32
                +    origin q outlives r
                     var h: ref/i32 = r
                     func u(p: Option<ref{r}/ref{q}/i32>) => ()
                     func m(x: ref{q}/i32) -> ref{q}/i32 => x
                     let f: (ref{q}/i32) -> ref{h}/i32 = m
                     h = f(q)
                     return h
                -func outer(w: ref/i32) -> ref{w}/i32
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
        new("signature-premise-carried", "the relation is the premise of a Closure over the region of a local of the body (15.3.4, 15.6.1), the Closure never called; another Closure, which carries the local, needs it, read through the candidate of that region (15.6.5; PLAN G2309)")
        {
            Text = """
                 func carry(q: ref/i32, r: ref/i32) -> ref{r}/i32
                +    origin q outlives r
                     var h: ref/i32 = r
                     let u = func [] (p: Option<ref{h}/ref{q}/i32>) => ()
                     let g = func [h] (x: ref{q}/i32) -> ref{h}/i32 => x
                     h = g(q)
                     return h
                -func outer(w: ref/i32) -> ref{w}/i32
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
                 struct D9 {origin s}
                     public let v: ref{s}/i32
                     public init(v: ref{s}/i32) => self.v = v
                 func carry(p: uniq/i32) -> i32
                     let x = p@follow@ref
                     let mk = func [x] ()
                         let b: Option<D9{origin y}> = .None
                         let k: ref{y}/i32 = x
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
