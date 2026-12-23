// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 13.5.5 pair layers: a pair s/T whose admitted set lies in value or valueborrow is a safe value-reference
/// layer that may or may not exist. @follow selects its direct target; each operation applies the rule of every admitted
/// Semantics, takes the weakest capability and never offers Take.</summary>
public class PairFollowTest
{
    private const string Box =
        "struct Box<E>\n    public var item: E\n    public init(item: E) => self.item = item@move\n";

    private const string Explicit = Box +
        "func view<s/T>(box: ref/Box<s/T>) -> ref/T during box\n    s is value or valueborrow\n    return box.item@follow@ref\n" +
        "func viewUniq<s/T>(box: uniq/Box<s/T>) -> uniq/T during box\n    s is owner or uniq\n    return box.item@follow@uniq\n" +
        "func read<s/T>(box: ref/Box<s/T>) -> T\n    s is value or valueborrow\n    T is Copy\n    return box.item@follow\n" +
        "func shared(number: ref/i32)\n" +
        "    let box = Box<ref/i32 during number>.init(item: number)\n" +
        "    let b = view(box)\n    require b == 11 and read(box) == 11 else => $abort(\"shared\")\n" +
        "    Console.writeLine(\"Shared followed.\")\n" +
        "func exclusive(target: uniq/i32)\n" +
        "    var box = Box<uniq/i32 during target>.init(item: target@move)\n" +
        "    let inner = viewUniq(box@uniq)\n    inner@follow = 9\n" +
        "    let c = view(box)\n    require c == 9 and read(box) == 9 else => $abort(\"exclusive\")\n" +
        "public func main()\n" +
        "    var owned = Box<i32>.init(item: 7)\n" +
        "    let a = view(owned)\n    require a == 7 else => $abort(\"view\")\n" +
        "    let slot = viewUniq(owned@uniq)\n    slot@follow = 8\n" +
        "    require owned.item == 8 and read(owned) == 8 else => $abort(\"owned\")\n" +
        "    Console.writeLine(\"Owned followed.\")\n" +
        "    let number: i32 = 11\n    shared(number@ref)\n" +
        "    var target: i32 = 2\n    exclusive(target@uniq)\n" +
        "    require target == 9 else => $abort(\"target\")\n" +
        "    Console.writeLine(\"Exclusive followed.\")\n";

    private const string Collected = Collection +
        "func view<s/T>(c: ref/Collection<s/T>, i: isize) -> ref/T during c\n    s is value or valueborrow\n    return c[i]@follow@ref\n" +
        "func viewUniq<s/T>(c: uniq/Collection<s/T>, i: isize) -> uniq/T during c\n    s is owner or uniq\n    return c[i]@follow@uniq\n" +
        "func total<s/T>(c: ref/Collection<s/T>) -> i32\n    s is value or valueborrow\n    T is Loaded\n    var sum: i32 = 0\n    for i in c.indices\n        sum += c[i].load()\n    return sum\n" +
        "public func main()\n" +
        "    var owned = Collection<Node>.init([Node.init(1), Node.init(2)])\n" +
        "    require view(owned, 0).weight == 1 else => $abort(\"owned view\")\n" +
        "    let slot = viewUniq(owned@uniq, 1)\n    slot.weight = 5\n" +
        "    require owned[1].weight == 5 and total(owned) == 6 else => $abort(\"owned\")\n" +
        "    Console.writeLine(\"Owned elements total 6.\")\n" +
        "    let a = Node.init(10)\n    let b = Node.init(20)\n" +
        "    let refs = Collection<ref/Node>.init([a@ref, b@ref])\n" +
        "    require view(refs, 1).weight == 20 and total(refs) == 30 else => $abort(\"shared\")\n" +
        "    Console.writeLine(\"Borrowed elements total 30.\")\n" +
        "    var c = Node.init(30)\n    var d = Node.init(40)\n" +
        "    var uniqs = Collection<uniq/Node>.init([c@uniq, d@uniq])\n" +
        "    let target = viewUniq(uniqs@uniq, 0)\n    target.weight = 33\n" +
        "    require view(uniqs, 1).weight == 40 and total(uniqs) == 73 else => $abort(\"exclusive\")\n" +
        "    Console.writeLine(\"Exclusive elements total 73.\")\n";

    // SPEC 3.5.3: a Scalar read and a receiver through pair layers whose outer Origins are independent.
    private const string Scaled = Collection +
        "func scaled<s/T>(item: s/T, factor: s/i32) -> i32\n    s is value or valueborrow\n    T is Loaded\n    return item.load() * factor\n" +
        "public func main()\n" +
        "    require scaled(Node.init(2), 5) == 10 else => $abort(\"owner\")\n" +
        "    let node = Node.init(4)\n    let three: i32 = 3\n" +
        "    require scaled(node@ref, three@ref) == 12 else => $abort(\"ref\")\n" +
        "    var other = Node.init(6)\n    var four: i32 = 4\n" +
        "    require scaled(other@uniq, four@uniq) == 24 else => $abort(\"uniq\")\n" +
        "    Console.writeLine(\"Scaled.\")\n";

    // SPEC 13.4, 10.2, 7.3: comparisons, fixed ref/U parameters and a returned index access through pair layers.
    private const string Positions = Collection +
        "struct Point\n    Self is Equatable\n    public var x: i32\n    public init(x: i32) => self.x = x\n" +
        "    public func equals(self: ref/Self, other: ref/Self) -> bool => self.x == other.x\n" +
        "func equal<s/T>(a: s/T, b: s/T) -> bool\n    s is value or valueborrow\n    T is Equatable\n    return a == b\n" +
        "func peek<s/T>(c: ref/Collection<s/T>, i: isize) -> ref/T during c\n    s is value or valueborrow\n    return c[i]\n" +
        "func twice(n: ref/i32) -> i32 => n * 2\n" +
        "func show<s/T>(item: s/T, factor: s/i32) -> i32\n    s is value or valueborrow\n    return twice(factor)\n" +
        "public func main()\n" +
        "    require equal(Point.init(1), Point.init(1)) else => $abort(\"owner\")\n" +
        "    let p = Point.init(2)\n    let q = Point.init(3)\n" +
        "    require not equal(p@ref, q@ref) else => $abort(\"ref\")\n" +
        "    var owned = Collection<Node>.init([Node.init(1), Node.init(2)])\n" +
        "    require peek(owned, 1).weight == 2 else => $abort(\"peek\")\n" +
        "    let a = Node.init(10)\n    let refs = Collection<ref/Node>.init([a@ref])\n" +
        "    require peek(refs, 0).weight == 10 else => $abort(\"peek ref\")\n" +
        "    let three: i32 = 3\n" +
        "    require show(Node.init(0), 4) == 8 and show(a@ref, three@ref) == 6 else => $abort(\"show\")\n" +
        "    Console.writeLine(\"Positions.\")\n";

    // SPEC 15.1.6, 14.6.2: a pair Subject iterates in the weakest mode over the admitted cases.
    private const string Iterated =
        "func sum<s/T>(items: s/Array<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    var total: i32 = 0\n    for x in items\n        total += x\n    return total\n" +
        "func bump<s/T>(items: s/Array<i32>, marker: s/T)\n    s is uniq\n    for x in items\n        x@follow += 1\n" +
        "public func main()\n" +
        "    var owned: Array<i32> = [1, 2, 3]\n    let z: i32 = 0\n    require sum(owned@move, z) == 6 else => $abort(\"owner\")\n" +
        "    let values: Array<i32> = [4, 5]\n    let m: i32 = 0\n    require sum(values@ref, m@ref) == 9 else => $abort(\"ref\")\n" +
        "    var more: Array<i32> = [7, 8]\n    var n: i32 = 0\n    bump(more@uniq, n@uniq)\n" +
        "    require sum(more@uniq, n@uniq) == 17 and more[1] == 9 else => $abort(\"uniq\")\n" +
        "    Console.writeLine(\"Iterated.\")\n";

    // SPEC 14.8.1: a structural Pattern selects through a pair layer; its bindings are references fixed at definition.
    private const string Matched =
        "func first<s/T>(o: s/Option<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    match o\n        .Some(let v) => return v\n        .None => return 0\n" +
        "func second<s/T>(pair: s/(i32, i32), marker: s/T) -> i32\n    s is value or valueborrow\n    match pair\n        (_, let b) => return b\n" +
        "func raise<s/T>(o: s/Option<i32>, marker: s/T)\n    s is uniq\n    match o\n        .Some(let v) => v@follow += 10\n        .None => ()\n" +
        "public func main()\n" +
        "    let z: i32 = 0\n    require first(Option<i32>.Some(3), z) == 3 and second((1, 2), z) == 2 else => $abort(\"owner\")\n" +
        "    let some = Option<i32>.Some(4)\n    let none = Option<i32>.None\n    let tuple = (5, 6)\n" +
        "    require first(some@ref, z@ref) == 4 and first(none@ref, z@ref) == 0 and second(tuple@ref, z@ref) == 6 else => $abort(\"ref\")\n" +
        "    var other = Option<i32>.Some(7)\n    var n: i32 = 0\n" +
        "    raise(other@uniq, n@uniq)\n" +
        "    require first(other@uniq, n@uniq) == 17 else => $abort(\"uniq\")\n" +
        "    Console.writeLine(\"Matched.\")\n";

    // SPEC 7.3: an owning receiver through a pair layer is written p@follow.m(), which Copies the selected Place.
    private const string Spent =
        "struct Coin\n    Self is Copy\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func spend(self: Self) -> i32 => self.n\n" +
        "func spend<s/T>(item: s/Coin, marker: s/T) -> i32\n    s is value or valueborrow\n    return item@follow.spend()\n" +
        "public func main()\n" +
        "    let z: i32 = 0\n    require spend(Coin.init(3), z) == 3 else => $abort(\"owner\")\n" +
        "    let c = Coin.init(4)\n    require spend(c@ref, z@ref) == 4 else => $abort(\"ref\")\n" +
        "    var d = Coin.init(5)\n    var n: i32 = 0\n    require spend(d@uniq, n@uniq) == 5 and d.n == 5 else => $abort(\"uniq\")\n" +
        "    Console.writeLine(\"Spent.\")\n";

    // SPEC 13.5.5, 10.2: adapting s/(ref/V during a) to ref/V Copies the inner ref, so the result depends only on a and the
    // slot holding the reference may change while the result is live.
    private const string Inner =
        "struct Node\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\n" +
        "func inner<s/T>(x: s/(ref/Node during a), marker: s/T) -> ref/Node during a\n    s is value or valueborrow\n    return x\n" +
        "public func main()\n" +
        "    let node = Node.init(9)\n    let z: i32 = 0\n    var holder = node@ref\n" +
        "    require inner(holder, z).weight == 9 else => $abort(\"owner\")\n" +
        "    let kept = inner(holder@ref, z@ref)\n    holder = node@ref\n" +
        "    var n: i32 = 0\n    require kept.weight == 9 and inner(holder@uniq, n@uniq).weight == 9 else => $abort(\"borrow\")\n" +
        "    Console.writeLine(\"Inner.\")\n";

    // SPEC 13.5.5, 3.5.3: a Scalar read through two pair layers; an s/U argument is matched once s is inferred, whatever
    // the argument order, so each instance has exactly the layers its bindings form.
    private const string Nested =
        "func twice<s/T, t/U>(x: s/(t/i32 during b), m: s/T, n: t/U) -> i32\n    s is value or valueborrow\n    t is valueborrow\n    return x * 2\n" +
        "public func main()\n" +
        "    var v: i32 = 4\n    let z: i32 = 0\n    var w: i32 = 0\n" +
        "    require twice(v@ref, z, z@ref) == 8 and twice(v@uniq, z, w@uniq) == 8 else => $abort(\"owner\")\n" +
        "    let r = v@ref\n    require twice(r@ref, z@ref, z@ref) == 8 else => $abort(\"ref\")\n" +
        "    var q = v@uniq\n    require twice(q@ref, z@ref, w@uniq) == 8 else => $abort(\"uniq\")\n" +
        "    Console.writeLine(\"Nested.\")\n";

    // SPEC 13.5.5: s/(t/U) needs two follows; an owner binding of the outer layer is no layer, even above a reference.
    private const string Followed =
        "func twice<s/T, t/U>(x: s/(t/i32 during b), m: s/T, n: t/U) -> i32\n    s is value or valueborrow\n    t is valueborrow\n    return x@follow@follow * 2\n" +
        "func once<s/T>(x: s/i32, m: s/T) -> i32\n    s is value or valueborrow\n    return x@follow * 3\n" +
        "public func main()\n" +
        "    var v: i32 = 4\n    let z: i32 = 0\n    var w: i32 = 0\n" +
        "    require twice(v@ref, z, z@ref) == 8 and twice(v@uniq, z, w@uniq) == 8 else => $abort(\"owner\")\n" +
        "    let r = v@ref\n    require twice(r@ref, z@ref, z@ref) == 8 else => $abort(\"ref\")\n" +
        "    require once(v, z) == 12 and once(v@ref, z@ref) == 12 and once(v@uniq, w@uniq) == 12 else => $abort(\"once\")\n" +
        "    Console.writeLine(\"Followed.\")\n";

    // SPEC 3.4.3, 7.3: a shared receiver below two pair layers; each instance reads through the layers it has.
    private const string NestedReceiver =
        "struct Node\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\n    public func load(self: ref/Self) -> i32 => self.weight\n" +
        "func weigh<s/T, t/U>(x: s/(t/Node during b), m: s/T, n: t/U) -> i32\n    s is value or valueborrow\n    t is valueborrow\n    return x.load()\n" +
        "public func main()\n" +
        "    let node = Node.init(6)\n    let z: i32 = 0\n    var w: i32 = 0\n    let r = node@ref\n" +
        "    require weigh(node@ref, z, z@ref) == 6 and weigh(r@ref, z@ref, z@ref) == 6 else => $abort(\"ref\")\n" +
        "    var v = Node.init(7)\n    var q = v@uniq\n" +
        "    require weigh(q@ref, z@ref, w@uniq) == 7 else => $abort(\"uniq\")\n" +
        "    Console.writeLine(\"Nested receiver.\")\n";

    // SPEC 13.5.5: explicit follows as comparison operands and Subjects, and an annotated ref/T local.
    private const string Combined = Collection +
        "struct Point\n    Self is Equatable\n    public var x: i32\n    public init(x: i32) => self.x = x\n" +
        "    public func equals(self: ref/Self, other: ref/Self) -> bool => self.x == other.x\n" +
        "func eq<s/T>(a: s/T, b: s/T) -> bool\n    s is value or valueborrow\n    T is Equatable\n    return a@follow == b@follow\n" +
        "func keep<s/T>(a: s/T) -> i32\n    s is value or valueborrow\n    T is Loaded\n    let r: ref/T = a\n    return r.load()\n" +
        "func first<s/T>(o: s/Option<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    match o@follow\n        .Some(let v) => return v\n        .None => return 0\n" +
        "func sum<s/T>(items: s/Array<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    var total: i32 = 0\n    for x in items@follow\n        total += x\n    return total\n" +
        "public func main()\n" +
        "    let p = Point.init(1)\n    let z: i32 = 0\n    var w: i32 = 0\n" +
        "    require eq(Point.init(1), Point.init(1)) and not eq(p@ref, Point.init(2)@ref) else => $abort(\"eq\")\n" +
        "    let n = Node.init(5)\n    var m = Node.init(6)\n" +
        "    require keep(Node.init(4)) == 4 and keep(n@ref) == 5 and keep(m@uniq) == 6 else => $abort(\"keep\")\n" +
        "    let some = Option<i32>.Some(8)\n    var other = Option<i32>.Some(9)\n" +
        "    require first(Option<i32>.Some(7), z) == 7 and first(some@ref, z@ref) == 8 and first(other@uniq, w@uniq) == 9 else => $abort(\"first\")\n" +
        "    var owned: Array<i32> = [1, 2]\n    let values: Array<i32> = [3, 4]\n    var more: Array<i32> = [5, 6]\n" +
        "    require sum(owned@move, z) == 3 and sum(values@ref, z@ref) == 7 and sum(more@uniq, w@uniq) == 11 else => $abort(\"sum\")\n" +
        "    Console.writeLine(\"Combined.\")\n";

    // SPEC 13.5.5, 14.6.2: a followed reference to an Array is iterated through that reference, shared for a bare Place.
    private const string FollowedIteration =
        "func total(values: ref/Array<i32>) -> i32\n    var sum: i32 = 0\n    for x in values@follow\n        sum += x\n    return sum\n" +
        "func peek(values: uniq/Array<i32>) -> i32\n    var sum: i32 = 0\n    for x in values@follow\n        sum += x\n    return sum\n" +
        "public func main()\n" +
        "    var a: Array<i32> = [1, 2]\n" +
        "    require total(a@ref) == 3 and peek(a@uniq) == 3 else => $abort(\"followed\")\n" +
        "    Console.writeLine(\"Followed iteration.\")\n";

    // SPEC 13.5.5: with only uniq admitted, Write reaches through a let slot; an explicit follow is an exclusive receiver.
    private const string ExclusiveFollow =
        "func grow<s/T>(values: s/Array<i32>, m: s/T)\n    s is uniq\n    values@follow.append(4)\n" +
        "public func main()\n    var a: Array<i32> = [1, 2]\n    var w: i32 = 0\n    grow(a@uniq, w@uniq)\n" +
        "    require a.length == 3 and a[2] == 4 else => $abort(\"grow\")\n    Console.writeLine(\"Exclusive follow.\")\n";

    // SPEC 13.5.5: below two pair layers, an exclusive receiver, match and for Subjects and the ref/U adaptation follow
    // every layer an instance has, each in the weakest capability over the admitted cases of every layer.
    private const string NestedLayers =
        "struct Node\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\n    public func grow(self: uniq/Self) => self.weight += 1\n" +
        "func bump<s/T, t/U>(x: s/(t/Node during b), m: s/T, n: t/U)\n    s is uniq\n    t is uniq\n    x.grow()\n" +
        "func bumpOne<s/T>(x: s/Node, m: s/T)\n    s is uniq\n    x.grow()\n" +
        "func first<s/T, t/U>(o: s/(t/Option<i32> during b), m: s/T, n: t/U) -> i32\n    s is value or valueborrow\n    t is valueborrow\n    match o\n        .Some(let v) => return v\n        .None => return 0\n" +
        "func sum<s/T, t/U>(items: s/(t/Array<i32> during b), m: s/T, n: t/U) -> i32\n    s is value or valueborrow\n    t is valueborrow\n    var total: i32 = 0\n    for x in items\n        total += x\n    return total\n" +
        "func view<s/T, t/U>(x: s/(t/Node during b), m: s/T, n: t/U) -> i32\n    s is value or valueborrow\n    t is valueborrow\n    let r: ref/Node = x\n    return r.weight\n" +
        "func raise<s/T, t/U>(items: s/(t/Array<i32> during b), m: s/T, n: t/U)\n    s is uniq\n    t is uniq\n    for x in items\n        x@follow += 1\n" +
        "public func main()\n" +
        "    var node = Node.init(1)\n    var w: i32 = 0\n    var z: i32 = 0\n    let k: i32 = 0\n" +
        "    bumpOne(node@uniq, w@uniq)\n    require node.weight == 2 else => $abort(\"bumpOne\")\n" +
        "    var inner = node@uniq\n    bump(inner@uniq, w@uniq, z@uniq)\n    require node.weight == 3 else => $abort(\"bump\")\n" +
        "    let some = Option<i32>.Some(8)\n    let held = some@ref\n" +
        "    require first(some@ref, k, k@ref) == 8 and first(held@ref, k@ref, k@ref) == 8 else => $abort(\"first\")\n" +
        "    let values: Array<i32> = [3, 4]\n    let refs = values@ref\n" +
        "    require sum(values@ref, k, k@ref) == 7 and sum(refs@ref, k@ref, k@ref) == 7 else => $abort(\"sum\")\n" +
        "    var raised: Array<i32> = [1, 2]\n    var handle = raised@uniq\n    raise(handle@uniq, w@uniq, z@uniq)\n    require raised[0] == 2 and raised[1] == 3 else => $abort(\"raise\")\n" +
        "    let shown = node@ref\n    require view(node@ref, k, k@ref) == 3 and view(shown@ref, k@ref, k@ref) == 3 else => $abort(\"view\")\n" +
        "    Console.writeLine(\"Nested layers.\")\n";

    // SPEC 13.5.5, 15.5: in a uniq instance of a borrow-only binder, a follow keeps its slot met with the borrows that reach it, and
    // an instance binds `o` wherever the body names it: in a forwarded call's Origins, a meet and a local's Origin argument.
    private const string UniqInstance = Box +
        "struct View<T> {source}\n    public var value: uniq/T during source\n    public init(value: uniq/T during source) => self.value = value@move\n" +
        "struct Holder<s/T> {a}\n    s is uniq\n    public var value: s/T during a\n    public init(value: s/T during a) => self.value = value@move\n" +
        "    public func get(self: uniq/Self) -> uniq/T\n        return self.value@follow@uniq\n" +
        "func put<T>(target: uniq/T, value: T)\n    T is Copy\n    target@follow = value\n" +
        "func slot<s/T>(b: uniq/Box<s/T during a> during c) -> uniq/T during c\n    s is uniq\n    return b.item@follow@uniq\n" +
        "func peek<s/T>(b: uniq/Box<s/T during a> during c) -> ref/T during c\n    s is ref or uniq\n    return b.item@follow@ref\n" +
        "func write<s/T>(b: uniq/Box<s/T> during c, first: T, second: T)\n    s is uniq\n    T is Copy\n" +
        "    put(b.item@follow@uniq, first)\n    var view = View.init(b.item@follow@uniq)\n    view.value@follow = second\n" +
        "public func main()\n" +
        "    var n: i32 = 3\n    var b = Box<uniq/i32>.init(n@uniq)\n    let r = slot(b@uniq)\n    r@follow = 5\n" +
        "    require peek(b@uniq) == 5 else => $abort(\"slot\")\n" +
        "    write(b@uniq, 6, 7)\n    require peek(b@uniq) == 7 else => $abort(\"write\")\n" +
        "    let m: i32 = 4\n    var d = Box<ref/i32>.init(m@ref)\n    require peek(d@uniq) == 4 else => $abort(\"shared\")\n" +
        "    var k: i32 = 1\n    var h = Holder.init(k@uniq)\n    let g = h.get()\n    g@follow = 8\n" +
        "    Console.writeLine(\"\\(n) \\(m) \\(k)\")\n";

    // SPEC 8.1.1, 15.3.7: a borrow-only pair's `o` below a borrow layer bounds a follow in ref and uniq instances: a struct getter, a
    // Box and a Tuple Field, a generic caller forwarding its own pair, a premise through another input, and a generic Item with such a
    // result erased to a Function Type in its owner instance, where the slot is vacuous.
    private const string ImplicitOuterOrigin = Box +
        "struct Holder<s/T>\n    s is ref or uniq\n    public let value: s/T\n    public init(value: s/T) => self.value = value@move\n" +
        "    public func get(self: ref/Self) -> ref/T\n        return self.value@follow@ref\n" +
        "func peek<s/T>(b: ref/Box<s/T>) -> ref/T\n    s is ref or uniq\n    return b.item@follow@ref\n" +
        "func forward<t/U>(b: ref/Box<t/U>) -> ref/U\n    t is ref or uniq\n    return peek(b)\n" +
        "func first<s/T>(b: ref/(s/T, i32)) -> ref/T\n    s is ref or uniq\n    return b.0@follow@ref\n" +
        "func pick<s/T>(x: s/T, y: ref/Box<s/T> during c) -> ref/T during c\n    s is ref\n    return x@follow@ref\n" +
        "func erased<s/T>(p: ref/i32, x: s/T) -> (Option<ref/Box<s/T> during p>, ref/i32 during p)\n    s is owner or ref\n    return (.None, p)\n" +
        "func call(p: ref/i32) -> i32\n    let h: (ref/i32 during p, i32) -> (Option<ref/Box<i32> during p>, ref/i32 during p) = erased\n    let pair = h(p, 7)\n    return pair.1\n" +
        "public func main()\n" +
        "    let n: i32 = 3\n    var m: i32 = 4\n    let h = Holder<ref/i32>.init(n@ref)\n    let k = Holder<uniq/i32>.init(m@uniq)\n" +
        "    require h.get() == 3 and k.get() == 4 else => $abort(\"holder\")\n" +
        "    let b = Box<ref/i32>.init(n@ref)\n    var u: i32 = 5\n    let c = Box<uniq/i32>.init(u@uniq)\n" +
        "    require peek(b@ref) == 3 and forward(b@ref) == 3 and forward(c@ref) == 5 else => $abort(\"box\")\n" +
        "    let t = (n@ref, 1)\n    require first(t@ref) == 3 else => $abort(\"tuple\")\n" +
        "    require pick(n@ref, b@ref) == 3 and call(n@ref) == 3 else => $abort(\"pick\")\n" +
        "    Console.writeLine(\"Implicit outer Origin.\")\n";

    // SPEC 3.4.3, 7.3, 7.7.2, 13.5.1 (PLAN G759, G760): members, receivers (MIR's payload step through the pair layer), a write, a
    // borrow, a callable payload and a capture through object pair layers, and an application local `p@s`, in each admitted case.
    private const string ObjectLayers =
        "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n" +
        "    public func get(self: ref/Self) -> i32 => self.n\n    public func bump(self: uniq/Self) => self.n += 1\n" +
        "func readLayer<s/T>(m: s/T, y: s/Node) -> i32\n    s is objref or objuniq\n    return y.get() * 10 + y.n\n" +
        "func localLayer<s/T>(m: s/T, o: obj/Node) -> i32\n    s is objref or objuniq\n    var p = o@move\n    let y: s/Node = p@s\n    return y.get() * 10 + y.n\n" +
        "func writeLayer<s/T>(m: s/T, y: s/Node) -> i32\n    s is objuniq\n    y.n = y.n + 10\n    y.bump()\n    return y.get()\n" +
        "func ownedLayer<s/T>(m: s/T, y: s/Node) -> i32\n    s is obj or rc\n    return y.get() * 10 + y.n\n" +
        "func borrowedLayer<s/T>(m: s/T, y: s/Node) -> i32\n    s is objref or objuniq\n    let r = y@ref\n    return r.n\n" +
        "func callLayer<s/T>(m: s/T, h: s/((i32) -> i32)) -> i32\n    s is objref or objuniq\n    return h(1)\n" +
        "func capturedLayer<s/T>(m: s/T, y: s/Node) -> i32\n    s is objref\n    let g = func [y] () -> i32 => y.n\n    return g()\n" +
        "public func main()\n    var a = Node.init(1)@obj\n    var b = Node.init(2)@obj\n" +
        "    let x = readLayer(a@objref, b@objref)\n    let u = readLayer(a@objuniq, b@objuniq)\n" +
        "    let z = localLayer(a@objuniq, Node.init(3)@obj)\n    let w = localLayer(a@objref, Node.init(4)@obj)\n" +
        "    let v = writeLayer(a@objuniq, b@objuniq)\n" +
        "    let o = ownedLayer(Node.init(5)@obj, Node.init(6)@obj)\n    let q = ownedLayer(Node.init(7)@rc, Node.init(8)@rc)\n" +
        "    let k = borrowedLayer(a@objref, b@objref)\n    let j = borrowedLayer(a@objuniq, b@objuniq)\n" +
        "    var e = Kimi.Intrinsics.makeObj<(i32) -> i32>(func [] (i: i32) => i + 1)\n" +
        "    var f = Kimi.Intrinsics.makeObj<(i32) -> i32>(func [] (i: i32) => i + 41)\n" +
        "    let c = callLayer(e@objref, f@objref)\n    let d = callLayer(e@objuniq, f@objuniq)\n" +
        "    let t = capturedLayer(a@objref, b@objref)\n" +
        "    Console.writeLine(\"\\(x) \\(u) \\(z) \\(w) \\(v) \\(b.n) \\(o) \\(q) \\(k) \\(j) \\(c) \\(d) \\(t)\")\n";

    // PLAN G703 (SPEC 3.5.3, 8.7.4, 10.2, 13.5.2): each read position through a qualifying pair layer and a pair target's operators, in
    // owner, ref and uniq instances, ref then pair, two binders (design review 1's native program).
    private const string Reads =
        "func h(v: i32) -> i32 => v\n" +
        "func add<s/T>(a: s/T, b: s/T) -> T\n" +
        "    s is value or valueborrow\n" +
        "    T is PrimitiveInteger\n" +
        "    return a + b\n" +
        "func read<s/T>(x: s/i32, m: s/T) -> i32\n" +
        "    s is value or valueborrow\n" +
        "    let v: i32 = x\n" +
        "    return h(x) + v\n" +
        "func wide<s/T>(x: s/i32, m: s/T) -> i64\n" +
        "    s is value or valueborrow\n" +
        "    return x@i64\n" +
        "func deep<s/T>(x: ref/(s/i32 during a), m: s/T) -> i32\n" +
        "    s is owner or ref\n" +
        "    let v: i32 = x\n" +
        "    return v + x\n" +
        "func alone<s/T>(a: T, b: T, m: s/T) -> T\n" +
        "    s is owner or ref\n" +
        "    T is PrimitiveInteger\n" +
        "    return a * b + 1\n" +
        "func two<s/T, t/U>(x: s/(t/i32 during a), m: s/T, n: t/U) -> i32\n" +
        "    s is owner or ref\n" +
        "    t is owner or ref\n" +
        "    let v: i32 = x\n" +
        "    return v\n" +
        "func cmp<s/T>(a: s/T, b: s/T) -> bool\n" +
        "    s is value or valueborrow\n" +
        "    T is PrimitiveInteger\n" +
        "    return a < b\n" +
        "public func main()\n" +
        "    var n: i32 = 20\n" +
        "    let one: i32 = 1\n" +
        "    var m: i32 = 2\n" +
        "    let a = add(n, one)\n" +
        "    let b = add(n@ref, one@ref)\n" +
        "    let c = add(n@uniq, m@uniq)\n" +
        "    let d = read(n, n) + read(n@ref, n@ref)\n" +
        "    let e = read(n@uniq, m@uniq)\n" +
        "    let rn = n@ref\n" +
        "    let w = wide(n, one) + wide(n@ref, one@ref)\n" +
        "    let p = deep(n@ref, one)\n" +
        "    let q = deep(rn@ref, one@ref)\n" +
        "    let r = alone(3, 4, one)\n" +
        "    let r2 = alone(3, 4, one@ref)\n" +
        "    let t = two(n, one, one)\n" +
        "    let t2 = two(rn, one@ref, one)\n" +
        "    let k = cmp(one, n)\n" +
        "    let k2 = cmp(n@ref, one@ref)\n" +
        "    Console.writeLine(\"\\(a) \\(b) \\(c) \\(d) \\(e) \\(w) \\(p) \\(q) \\(r) \\(r2) \\(t) \\(t2) \\(k) \\(k2)\")\n";

    private const string Layered =
        "struct Node\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\n    public func load(self: ref/Self) -> i32 => self.weight\n" +
        "func g(v: ref/i32) -> i32 => v + 0\nfunc both(a: ref/i32, b: uniq/i32) -> i32 => 0\n";

    // SPEC 7.3.3, 15.1.6: an object receiver below a pair top layer over an owning handle (Layered's Node is a value struct).
    private const string Dial = "struct Dial\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func poke(self: objuniq/Self) => ()\n    public func view(self: objref/Self) -> ref/i32 => self.n@ref\n";

    // PLAN G1122: a Meter read, viewed and updated through several layers.
    private const string Meter =
        "struct Meter\n    public var n: i32 = 0\n    public computed level: i32\n        get() -> i32 => self.n\n        set(value: i32) -> () => self.n = value\n" +
        "    public func view(self) -> ref/Self => self\n    public func add(self: uniq/Self, k: i32) => self.n += k\n" +
        "    public func show(self) -> i32 => self.n\n    public init() => ()\n";

    private const string Reached = Layered + Box +
        "struct Outer\n    public var inner: Node\n    public init(inner: Node) => self.inner = inner@move\nfunc look<T>(x: ref/T) => ()\n";

    // SPEC 4.7.1: a struct with two Key conformances, whose key Type below the key's layers selects one.
    private const string TwoKeys =
        "struct M\n    Self is Indexable<i32>\n    Self is Indexable<bool>\n    associate Indexable<i32>.Element is i32\n    associate Indexable<bool>.Element is i64\n" +
        "    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n" +
        "    public func index(self, key: ref/i32) -> ref/i32 during self => self.small@ref\n    public func index(self, key: ref/bool) -> ref/i64 during self => self.large@ref\n";

    // PLAN G794 (SPEC 10.2, 3.4.3, 7.3, 14.6.2): the shared-reference row at a let, an argument and a result, a ref/Self receiver and a
    // borrowing `for` through a qualifying pair layer below a ref layer, in an owner instance and a ref instance of each.
    private const string LayeredRow = Layered +
        "func share<s/T>(x: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or ref\n    let r: ref/i32 = x\n    return r + g(x)\n" +
        "func recv<s/T>(x: ref/(s/Node during m0), m: s/T) -> i32\n    s is value or valueborrow\n    return x.load()\n" +
        "func total<s/T>(items: ref/(s/Array<i32> during m0), m: s/T) -> i32\n    s is value or valueborrow\n    var sum: i32 = 0\n" +
        "    for e in items\n        sum += e\n    return sum\n" +
        "func back<s/T>(x: ref/(s/i32 during m0), m: s/T) -> ref/i32 during x\n    s is owner or ref\n    return x\n" +
        "public func main()\n    let n: i32 = 20\n    let one: i32 = 1\n    let rn = n@ref\n" +
        "    let a = share(n@ref, one)\n    let b = share(rn@ref, one@ref)\n" +
        "    let node = Node.init(7)\n    let rnode = node@ref\n    let c = recv(node@ref, one)\n    let d = recv(rnode@ref, one@ref)\n" +
        "    let arr: Array<i32> = [1, 2, 3]\n    let rarr = arr@ref\n    let e = total(arr@ref, one)\n    let f = total(rarr@ref, one@ref)\n" +
        "    let h = back(n@ref, one)\n    let k = back(rn@ref, one@ref)\n" +
        "    Console.writeLine(\"\\(a) \\(b) \\(c) \\(d) \\(e) \\(f) \\(h + 0) \\(k + 0)\")\n";

    public static TheoryData<string, string, string> Fixtures => new()
    {
        { "LayeredRow", LayeredRow, "40 40 7 7 6 6 20 20\n" },
        { "ImplicitOuterOrigin", ImplicitOuterOrigin, "Implicit outer Origin.\n" },
        { "UniqInstance", UniqInstance, "7 4 8\n" },
        { "NestedLayers", NestedLayers, "Nested layers.\n" },
        { "ExclusiveFollow", ExclusiveFollow, "Exclusive follow.\n" },
        { "FollowedIteration", FollowedIteration, "Followed iteration.\n" },
        { "Combined", Combined, "Combined.\n" },
        { "NestedReceiver", NestedReceiver, "Nested receiver.\n" },
        { "Followed", Followed, "Followed.\n" },
        { "Nested", Nested, "Nested.\n" },
        { "Inner", Inner, "Inner.\n" },
        { "Spent", Spent, "Spent.\n" },
        { "Matched", Matched, "Matched.\n" },
        { "Iterated", Iterated, "Iterated.\n" },
        { "Positions", Positions, "Positions.\n" },
        { "Explicit", Explicit, "Owned followed.\nShared followed.\nExclusive followed.\n" },
        { "Scaled", Scaled, "Scaled.\n" },
        { "Reads", Reads, "21 21 22 80 40 40 40 40 13 13 20 20 true false\n" },
        { "DeepReads", DeepReads(), "21 21 21 21\n" },
        { "Collected", Collected, "Owned elements total 6.\nBorrowed elements total 30.\nExclusive elements total 73.\n" },
        { "ObjectLayers", ObjectLayers, "22 22 33 44 13 13 66 88 13 13 42 42 13\n" },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Executes(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("PairFollow" + name, source, stdout);

    // SPEC 15.4.4: Origins inferred for a local initializer's construction qualifier are inferred again when the same
    // compilation is bound again.
    [Fact]
    public void InferredQualifierOriginsSurviveRebinding()
    {
        var c = MinimalEmissionTest.Analyze(Collection + "public func main()\n    let a = Node.init(10)\n    let refs = Collection<ref/Node>.init([a@ref])\n    let n = refs.indices.length");
        for (var i = 0; i < 3; i++)
        {
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        }
    }

    // PLAN P28, G25: warm rebinding, per-instance ownership analysis and emission of the Program 28 shape allocate nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPairLayerCompilationAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Collected);
        Assert.True(c.Bind().IsComplete);
        c.Binding.CheckStartup(Kimi.Compiler.OutputKind.Application);
        Assert.True(c.Analyze().IsVerified);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var success = true;
        var bindingBytes = AllocationMeasurement.Measure(() => success &= c.Bind().IsComplete);
        c.Binding.CheckStartup(Kimi.Compiler.OutputKind.Application);
        var bytes = AllocationMeasurement.Measure(() =>
        {
            success &= c.Analyze().IsVerified;
            success &= c.Generate(TextWriter.Null);
        });
        Assert.True(success);
        Assert.Equal(0, bindingBytes);
        Assert.Equal(0, bytes);
    }

    [Theory]
    [InlineData("func f<s/T>(box: ref/Box<s/T>) -> ref/T during box\n    return box.item@follow@ref", DiagnosticCode.UnprovenConstraint_Kd)]
    [InlineData("func f<s/T>(box: ref/Box<s/T>) -> ref/T during box\n    s is owner or obj\n    return box.item@follow@ref", DiagnosticCode.UnprovenConstraint_Kd)]
    [InlineData("func f<s/T>(box: uniq/Box<s/T>) -> uniq/T during box\n    s is value or valueborrow\n    return box.item@follow@uniq", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func f<s/T>(box: Box<s/T>) -> T\n    s is value\n    return box.item@follow@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func f<s/T>(box: ref/Box<s/T>) -> ref/T during box\n    s is owner or uniq\n    return box.item@follow@uniq", DiagnosticCode.SharedPathAccess_Kd)]
    public void Rejects(string function, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(Box + function);
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
    }

    [Theory]
    [InlineData("func g<s/T>(box: ref/Box<s/T>) -> ref/(s/T) during box\n    s is value or valueborrow\n    return box.item@ref")]
    [InlineData("func g<s/T>(box: ref/Box<s/T>) -> ref/T during box\n    s is value or valueborrow\n    return box.item@follow@ref")]
    [InlineData("func g<s/T>(box: ref/Box<s/T>)\n    s is value or valueborrow\n    let r = box.item@ref")]
    [InlineData("func g<s/T>(b: uniq/Box<s/T during a> during c) -> uniq/T during c\n    s is uniq\n    return b.item@follow@uniq")]
    [InlineData("func g<s/T>(b: uniq/Box<s/T during a> during c) -> ref/T during c\n    s is ref or uniq\n    return b.item@follow@ref")]
    [InlineData("struct Holder<s/T> {a}\n    s is uniq\n    public var value: s/T during a\n    public init(value: s/T during a) => self.value = value@move\n    public func get(self: uniq/Self) -> uniq/T\n        return self.value@follow@uniq")]
    public void SlotBorrowsAndFollowsVerify(string source)
    {
        var c = MinimalEmissionTest.Analyze(Box + source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 13.5.5, 15.5, 8.15: a follow through a borrow-only layer keeps the slot met with the borrows that reach the operand
    // when uniq is admitted, and an outer pair layer on the path adds its slot, as the follow of the uniq case's concrete reference
    // does; a result that detaches from those borrows is rejected with the concrete twin's code. Binding judges the fixed relation
    // (DECISIONS R4-M108), so its record is the MIR side's too (2a-4).
    [Theory]
    // A.10
    [InlineData(
        "func bad<s/T>(b: uniq/Box<s/T during a> during c) -> uniq/T during a\n    s is uniq\n    return b.item@follow@uniq",
        "func bad(b: uniq/Box<uniq/i32 during a> during c) -> uniq/i32 during a\n    return b.item@follow@uniq")]
    // A.10b: a shared follow, also bounded in the uniq case
    [InlineData(
        "func bad<s/T>(b: uniq/Box<s/T during a> during c) -> ref/T during a\n    s is ref or uniq\n    return b.item@follow@ref",
        "func bad<T>(b: uniq/Box<uniq/T during a> during c) -> ref/T during a\n    return b.item@follow@ref")]
    // g34/holder-detach2
    [InlineData(
        "struct Holder<s/T> {a}\n    s is uniq\n    public var value: s/T during a\n    public init(value: s/T during a) => self.value = value@move\n    public func bad(self: uniq/Self) -> uniq/T during a\n        return self.value@follow@uniq",
        "struct Holder<T> {a}\n    public var value: uniq/T during a\n    public init(value: uniq/T during a) => self.value = value@move\n    public func bad(self: uniq/Self) -> uniq/T during a\n        return self.value@follow@uniq")]
    // An outer pair layer on the path
    [InlineData(
        "func bad<s/T, t/U>(x: uniq/Box<s/Box<t/U during b> during a> during c, m: s/T, k: t/U) -> uniq/U during a\n    s is uniq\n    t is uniq\n    return x.item@follow.item@follow@uniq",
        "func bad<U>(x: uniq/Box<uniq/Box<uniq/U during b> during a> during c) -> uniq/U during a\n    return x.item@follow.item@follow@uniq")]
    // R3: a result premise over the slot never proves the borrows that reach it
    [InlineData(
        "func bad<s/T>(b: uniq/Box<s/T> during c, p: ref/i32) -> (Option<ref/Box<s/T> during p>, uniq/T during p)\n    s is uniq\n    return (.None, b.item@follow@uniq)",
        "func bad(b: uniq/Box<uniq/i32 during a> during c, p: ref/i32) -> (Option<ref/Box<uniq/i32 during a> during p>, uniq/i32 during p)\n    return (.None, b.item@follow@uniq)")]
    public void DetachingFollowsAreRejectedLikeTheirConcreteTwins(string pair, string concrete)
    {
        foreach (var c in new[] { MinimalEmissionTest.Analyze(Box + pair), MinimalEmissionTest.Analyze(Box + concrete) })
        {
            Assert.Empty(c.Binding.Issues); // R7-O1 H: Binding judges no body relation; the record is A5's (the MIR side below).
            Assert.Equal([DiagnosticCode.UnprovenOriginRelation_Kd], MirTargetSide.MirSide(c).Select(static x => x.Code));
        }
    }

    // SPEC 8.1.1, 8.1.2: an instance binds `o` through its Type argument wherever a body's Type names it, also as a meet operand
    // and inside an Origin argument, so no instance Type names the generic binder's atom.
    [Fact]
    public void InstancesBindTheOuterOriginInsideMeetsAndOriginArguments()
    {
        var c = MinimalEmissionTest.Analyze(UniqInstance);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var body = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.Name == "write");
        var write = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.CallOf()?.Target.Name == "write").CallOf()!;
        var named = KotoTree.Walk(body).Select(x => x.TypeOf()).OfType<BoundType>().Where(NamesOuterOrigin).Distinct().ToArray();
        Assert.Contains(named, x => x.Origin is { Kind: OriginKind.Intersection } origin && origin.Operands.Any(IsOuterOrigin));
        Assert.Contains(named, x => x.OriginArguments.Any(origin => origin.Operands.Prepend(origin).Any(IsOuterOrigin)));
        Assert.All(named, x => Assert.False(NamesOuterOrigin(c.Types.ReadableInstance(x, c.Types.SubstOf(write)!)!)));
    }

    private static bool IsOuterOrigin(BoundOrigin origin) => origin is { Kind: OriginKind.Parameter, Slot: < 0 };

    private static bool NamesOuterOrigin(BoundType type)
        => (type.Origin is { } origin && origin.Operands.Prepend(origin).Any(IsOuterOrigin)) ||
            type.OriginArguments.Any(argument => argument.Operands.Prepend(argument).Any(IsOuterOrigin)) || type.Components.Any(NamesOuterOrigin);

    private const string Collection =
        "contract Loaded\n    func load(self: ref/Self) -> i32\n" +
        "struct Node\n    Self is Loaded\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\n    public func load(self: ref/Self) -> i32 => self.weight\n" +
        "struct Collection<E>\n    Self is UniqIndexable<isize>\n    associate Element is E\n    var items: Array<E>\n" +
        "    public computed indices: ResolvedRange\n        get() -> ResolvedRange => self.items.indices\n" +
        "    public init(items: Array<E>) => self.items = items@move\n" +
        "    public func index(self, key: ref/isize) -> ref/E during self => self.items[key]@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/E during self => self.items[key]@uniq\n";

    [Theory]
    [InlineData("func n(c: ref/Collection<Node>) -> isize\n    return c.indices.length")]
    [InlineData("func n<T>(c: ref/Collection<T>) -> isize\n    return c.indices.length")]
    [InlineData("func n<s/T>(c: ref/Collection<s/T>, i: isize) -> ref/T during c\n    s is value or valueborrow\n    return c[i]@follow@ref")]
    [InlineData("func n<s/T>(c: ref/Collection<s/T>, i: isize) -> i32\n    s is value or valueborrow\n    T is Loaded\n    return c[i]@follow.load()")]
    [InlineData("func n<s/T>(c: ref/Collection<s/T>, i: isize) -> i32\n    s is value or valueborrow\n    T is Loaded\n    return c[i].load()")]
    public void CollectionAccessVerifies(string source)
    {
        var c = MinimalEmissionTest.Analyze(Collection + source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("public func main()\n    let a = Node.init(10)\n    let b = Node.init(20)\n    let refs = Collection<ref/Node>.init([a@ref, b@ref])\n    let n = refs.indices.length")]
    [InlineData("public func main()\n    var c = Node.init(30)\n    var d = Node.init(40)\n    var uniqs = Collection<uniq/Node>.init([c@uniq, d@uniq])\n    let n = uniqs.indices.length")]
    [InlineData("public func main()\n    var owned = Collection<Node>.init([Node.init(1), Node.init(2)])\n    require owned[1].weight == 2 else => $abort(\"x\")")]
    public void ConstructionQualifierOriginsAreInferred(string source)
    {
        var c = MinimalEmissionTest.Analyze(Collection + source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.6: an omitted Origin that nothing constrains has no candidate; in a body it is a local region, never invented as static.
    [Fact]
    public void UnconstrainedQualifierOriginIsALocalRegion()
    {
        var c = MinimalEmissionTest.Analyze(Collection + "public func main()\n    let refs = Collection<ref/Node>.init([])\n    let n = refs.indices.length");
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("func same<s/T>(item: s/T, left: s/i32, right: s/i32) -> bool\n    s is value or valueborrow\n    return left == right")]
    [InlineData("func equal<s/T>(a: s/T, b: s/T) -> bool\n    s is value or valueborrow\n    T is Equatable\n    return a == b")]
    [InlineData("func peek<s/T>(c: ref/Collection<s/T>, i: isize) -> ref/T during c\n    s is value or valueborrow\n    return c[i]")]
    [InlineData("func twice(n: ref/i32) -> i32 => n * 2\nfunc show<s/T>(item: s/T, factor: s/i32) -> i32\n    s is value or valueborrow\n    return twice(factor)")]
    [InlineData("func sum<s/T>(items: s/Array<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    var total: i32 = 0\n    for x in items\n        total += x\n    return total")]
    [InlineData("contract Bump\n    func bump(self: uniq/Self)\nstruct Cell\n    Self is Bump\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func bump(self: uniq/Self) => self.n += 1\nfunc bumpAll<s/T>(c: uniq/Collection<s/T>)\n    s is owner or uniq\n    T is Bump\n    for i in c.indices\n        c[i].bump()")]
    [InlineData("contract Bump\n    func bump(self: uniq/Self)\nfunc bumpOne<s/T>(item: s/T)\n    s is uniq\n    T is Bump\n    item.bump()")]
    [InlineData("func sumAll<s/T>(c: ref/Collection<s/T>) -> i32\n    s is value or valueborrow\n    T is Loaded\n    var total: i32 = 0\n    for i in c.indices\n        match c[i].load()\n            let w => total += w\n    return total")]
    [InlineData("func bump<s/T>(items: s/Array<i32>, marker: s/T)\n    s is uniq\n    for x in items\n        x@follow += 1")]
    [InlineData("func keep<s/T, t/U>(x: s/(t/i32 during b), m: s/T, n: t/U)\n    s is value or valueborrow\n    t is valueborrow\n    let r = x@follow@ref\n    let q = x@ref")]
    [InlineData("func keep<s/T>(x: s/i32, m: s/T)\n    s is value or valueborrow\n    let r = x@ref")]
    [InlineData("func same<s/T>(c: ref/Collection<s/T>) -> bool\n    s is value or valueborrow\n    T is Equatable\n    return c[0] == c[1]")]
    [InlineData("func eq<s/T>(a: s/T, b: s/T) -> bool\n    s is value or valueborrow\n    T is Equatable\n    return a@follow == b@follow")]
    [InlineData("func keep<s/T>(a: s/T) -> i32\n    s is value or valueborrow\n    T is Loaded\n    let r: ref/T = a\n    return r.load()")]
    [InlineData("func first<s/T>(o: s/Option<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    match o@follow\n        .Some(let v) => return v\n        .None => return 0")]
    [InlineData("func sum<s/T>(items: s/Array<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    var total: i32 = 0\n    for x in items@follow\n        total += x\n    return total")]
    [InlineData("func g<s/T>(value: s/T, x: s/Collection<i32>) -> i32\n    s is owner or uniq\n    let y = x[0]\n    return y")]
    [InlineData("func g<s/T>(value: s/T, x: s/Collection<i32>)\n    s is uniq\n    x[0] = 5")]
    [InlineData("func g<s/T>(value: s/T, x: uniq/(s/Collection<i32> during b))\n    s is uniq\n    x[0] = 5")]
    [InlineData("func g<s/T, U>(value: s/T, x: s/U)\n    s is owner or uniq\n    U is Indexable<isize>\n    U.(Indexable<isize>).Element is Copy\n    let y = x[0]")]
    public void PairPositionsVerify(string source)
    {
        var c = MinimalEmissionTest.Analyze(Collection + source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 7.3: an owning receiver is acquired through a pair layer only by the Scalar read; p@follow.m() Copies the Place.
    [Theory]
    [InlineData("struct Token\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func consume(self: Self) -> i32 => self.n\nfunc f<s/T>(item: s/Token, marker: s/T) -> i32\n    s is value or valueborrow\n    return item.consume()", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("struct Token\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func consume(self: Self) -> i32 => self.n\nfunc f<s/T>(item: s/Token, marker: s/T) -> i32\n    s is value or valueborrow\n    return item@follow.consume()", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("struct Coin\n    Self is Copy\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func spend(self: Self) -> i32 => self.n\nfunc f<s/T>(item: s/Coin, marker: s/T) -> i32\n    s is value or valueborrow\n    return item.spend()", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("struct Coin\n    Self is Copy\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func spend(self: Self) -> i32 => self.n\nfunc f<s/T>(item: s/Coin, marker: s/T) -> i32\n    s is value or valueborrow\n    return item@follow.spend()", null)]
    public void OwningReceivers(string source, DiagnosticCode? code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True((code is null) == (c.Binding.Result.IsComplete && c.Analysis.IsVerified), MinimalEmissionTest.Describe(c));
        if (code is { } expected)
        {
            Assert.Contains(expected, Codes(c));
        }
    }

    // SPEC 8.1.2: an s/U nested in a Type argument gains no omitted Origin; SPEC 13.5.5: a followed element Place is never
    // transferred by a bare initializer, and Write with owner admitted needs an exclusively writable operand.
    [Theory]
    [InlineData("func peekFirst<s/T>(c: ref/Collection<s/Option<i32>>, marker: s/T) -> i32\n    s is value or valueborrow\n    return 0", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("func pick<s/T>(c: ref/Collection<s/T>, i: isize) -> i32\n    s is value or valueborrow\n    T is Loaded\n    let n = c[i]\n    return n.load()", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("func grow<s/T>(values: s/Array<i32>, m: s/T)\n    s is owner or uniq\n    values@follow.append(4)", DiagnosticCode.InvalidAssignment_Kd)]
    public void PairPositionsReject(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(Collection + source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Contains(code, Codes(c));
    }

    private const string Selected = Box + Collection +
        "struct Q\n    public var w: i32\n    public var s: string\n    public init(w: i32)\n        self.w = w\n        self.s = \"a\"\n" +
        "    public func bumpW(self: uniq/Self) => self.w += 1\n" +
        "struct P\n    public var v: i32\n    public var inner: Q\n    public var items: Array<i32>\n    public var coll: Collection<i32>\n" +
        "    public init(v: i32)\n        self.v = v\n        self.inner = Q.init(v)\n        self.items = [1, 2]\n        self.coll = Collection<i32>.init(items: [1, 2])\n" +
        "    public func bump(self: uniq/Self) => self.v += 1\n" +
        "    public computed level: i32\n        get() -> i32 => self.v\n        set(value: i32) -> () => self.v = value\n" +
        "    public var tally: i32 = 0\n        get() -> i32 => storage\n" +
        "open struct Base\n    public var hits: i32 = 0\n    public computed bonus: i32\n        get() -> i32 => self.hits\n" +
        "        set(value: i32) -> () => self.hits = value\n    public func peekB(self) -> i32 => self.hits\n" +
        "    public func bumpB(self: uniq/Self) => self.hits += 1\n    public init() => ()\n" +
        "struct D: Base\n    public var extra: i32 = 0\n    public init() : base() => ()\n";

    private const string Bump = "contract Bump\n    func bump(self: uniq/Self)\n";

    private const string Mode = "enum Mode\n    A\n    B\n    public func code(self) -> i32 => 1\n";

    private const string Reader = "struct Reader\n    Self is Indexable<isize>\n    associate Element is i32\n    var value: i32\n" +
        "    public init(value: i32) => self.value = value\n    public func index(self, key: ref/isize) -> ref/i32 during self => self.value@ref\n";

    private const string Bag = "enum Bag\n    Self is Indexable<isize>\n    associate Element is i32\n    One(i32)\n" +
        "    public func index(self, key: ref/isize) -> ref/i32 during self\n        return match self\n            .One(let v) => v\n";

    // SPEC 13.5.5, 3.4.3: a member selected through a pair layer follows it as @follow does: with owner admitted, a Field inline
    // in the operand needs it exclusively writable (a let binding or an owned parameter is not), no case offers Take, and a uniq
    // reference stored in the operand still grants Write through it. A user index selects through the layer (3.4.3, 4.7.1), as a
    // Dictionary or UniqSlice index and a constrained Type-parameter or enum terminal do, also below a pair top layer over a ref or uniq
    // layer (PLAN G1137, DECISIONS R7-M207). With owner admitted, `@follow` of a newly owned temporary selects its whole Temporary Place
    // (P itself, SPEC 3.6: exclusively writable), a valid target no lowering writes whole yet: the located limit, also parenthesized and
    // for an update (D-827); a let local's is not writable, the referent under `s is uniq` is, and a ref case shares it. PLAN G1112
    // (labels from SPEC 3.5, 13.5.5, 13.7.2): an update of a Property with a custom accessor (`+=`)
    // locates its receiver once below the layer, as its assignment, its `@follow` and its concrete `uniq/P` twins do: valid under
    // `s is uniq` and, with owner admitted, through a `var` local; invalid through a ref case and through a parameter slot.
    // PLAN G1122 (labels from SPEC 3.4.3, 7.3.3, 9.6.1, 13.5.5): a receiver selected through several safe layers in either order
    // (`uniq/(s/P)`, `s/(uniq/P)`) is one reference to the declaring Type, exclusive unless a layer or case is shared, as its concrete
    // `uniq/(uniq/P)` twin is; through one pair layer a member a base declares is projected as through a reference layer: its getter
    // and shared method are valid, its update and assignment the concrete `uniq/D` twin's located limit (G1117). A Tuple element
    // through several layers is lent as a Field is (SPEC 13.5.6): `t.0@ref` and `t.0@uniq` valid in both orders and concrete, an
    // exclusive borrow through a shared case or layer or of a parameter's owned root invalid. PLAN G147 (2) (c) (R7 plan Z22; labels
    // from SPEC 3.4.3, 7.3.3, 13.5.5, 8.15): an exclusive receiver of a Type parameter below a concrete top layer, `uniq/(uniq/U)`,
    // `uniq/(s/U)` under `s is uniq` and an element storing `uniq/(uniq/U)`, is one exclusive reference through the layers; a shared
    // layer or case is invalid. PLAN G1137's pair-top half (R7-M207; labels from SPEC 3.4.3, 7.3.3, 10.2, 13.5.5, 15.6.3): a receiver, an
    // index or a fixed ref/U argument below a pair top layer over a ref or uniq layer is one reference through the layers, as its concrete
    // twin is: valid where every case and layer grants the access; a shared case or layer is invalid for an exclusive one, an owner case
    // of a let parameter too, and the result depends on the layers 10.2 meets (an inner ref restarts it; uniq layers keep the outer one).
    [Theory]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    p@move@follow = P.init(1)", DiagnosticCode.Unsupported_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner\n    (p@move)@follow = P.init(1)", DiagnosticCode.Unsupported_Kd)]
    [InlineData("func g<s/T>(value: s/T, x: s/i32)\n    s is owner or uniq\n    x@move@follow += 1", DiagnosticCode.Unsupported_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let q = p@move\n    q@follow = P.init(1)", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or ref\n    p@move@follow = P.init(1)", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p@move@follow = P.init(1)", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    p.v = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    p.v += 1", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, x: Box<s/P during b>)\n    s is owner or uniq\n    x.item.v = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T, t/U>(value: s/T, n: t/U, x: s/(t/P during b))\n    s is owner or uniq\n    t is owner or uniq\n    x.v = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T, t/U>(value: s/T, n: t/U, x: s/(t/P during b))\n    s is owner or uniq\n    t is owner or uniq\n    let y = x.inner@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    p.inner.w = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner\n    p.v = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let q = p@move\n    q.v = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    p@follow.v = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let q = p@move\n    q@follow.v = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, x: s/Box<uniq/i32 during b>, y: uniq/i32 during b)\n    s is owner or uniq\n    x.item = y@move", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let y = p.inner@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner\n    let y = p.inner@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    var q = p@move\n    let y = q.inner@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let y = p.inner.s@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let y = p.v@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let y = p@follow.inner@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    let y = p@follow@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.v = 5", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.inner.w = 5", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    let r = p.v@uniq\n    r@follow = 3", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p@follow.v = 5", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.level += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.tally += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    var q = p@move\n    q.level += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.level = 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.v += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p@follow.level += 1", null)]
    [InlineData("func g(p: uniq/P)\n    p.level += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is ref or uniq\n    p.level += 1", DiagnosticCode.SharedPathAccess_Kd)] // R7-M151, Q13 (recode): was InvalidAssignment_Kd
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    p.level += 1", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.inner.bumpW()", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.items.append(3)", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    p.coll[0] = 5", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/(uniq/P during b))\n    s is owner or uniq\n    let r = x.v@uniq", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    var q = p@move\n    q.v = 5", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    var q = p@move\n    q.inner.w = 5", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    var q = p@move\n    let r = q.v@uniq\n    r@follow = 3", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner or uniq\n    var q = p@move\n    q@follow.v = 5", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is owner\n    var q = p@move\n    q.v = 5", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/Box<uniq/i32 during b>)\n    s is owner or uniq\n    x.item@follow = 5", null)]
    [InlineData("func g<s/T, t/U>(value: s/T, n: t/U, x: s/Box<t/i32 during b>)\n    s is owner or uniq\n    t is uniq\n    x.item@follow = 5", null)]
    [InlineData("func g<s/T, t/U>(value: s/T, n: t/U, x: s/Box<t/P during b>)\n    s is owner or uniq\n    t is uniq\n    x.item.bump()", null)]
    [InlineData("func g<s/T, t/U>(value: s/T, n: t/U, x: s/Box<t/Array<i32> during b>)\n    s is owner or uniq\n    t is uniq\n    for v in x.item\n        v@follow += 1", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/Box<uniq/(uniq/P during b) during c>)\n    s is owner or uniq\n    x.item.v = 5", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/Box<uniq/Collection<Node> during b>)\n    s is owner or uniq\n    x.item[0].weight = 5", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/Collection<i32>)\n    s is owner or uniq\n    x[0] = 5", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func g<s/T>(value: s/T, x: s/Collection<i32>)\n    s is uniq\n    let y = x[0]", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/Collection<i32>)\n    s is owner or uniq\n    let y = x[0]", null)]
    [InlineData("func g<s/T>(value: s/T, x: uniq/(s/Collection<i32> during b))\n    s is uniq\n    x[0] = 5", null)]
    [InlineData("func g<s/T>(value: s/T, x: ref/(s/Collection<i32> during b))\n    s is uniq\n    x[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T, t/U>(value: s/T, other: t/U, x: s/(t/Collection<i32> during b))\n    s is owner or uniq\n    t is uniq\n    let y = x[0]", null)]
    [InlineData("func g<s/T, t/U>(value: s/T, other: t/U, x: s/(t/Collection<i32> during b))\n    s is uniq\n    t is ref or uniq\n    x[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, x: uniq/(s/(uniq/Collection<i32> during b) during c))\n    s is uniq\n    x[0] = 5", null)]
    [InlineData("func g<s/T>(value: s/T, x: ref/(s/(uniq/Collection<i32> during b) during c))\n    s is uniq\n    x[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, x: s/(uniq/Collection<i32> during b))\n    s is uniq\n    x[0] = 5", null)] // R7-M207, Q13: was Unsupported_Kd
    [InlineData("func g<s/T>(value: s/T, x: s/(ref/Collection<i32> during b))\n    s is uniq\n    x[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, x: s/(ref/Collection<i32> during b))\n    s is owner or uniq\n    let y = x[0]", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/(uniq/Collection<Q> during b))\n    s is uniq\n    x[0].bumpW()", null)]
    [InlineData("func g<s/T>(value: s/T, x: s/(uniq/Collection<Q> during b))\n    s is ref or uniq\n    x[0].bumpW()", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, d: s/(uniq/Dictionary<isize, i32> during b))\n    s is uniq\n    d[1] = 5", null)]
    [InlineData("func g<s/T>(value: s/T, d: s/(ref/Dictionary<isize, i32> during b))\n    s is uniq\n    d[1] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, v: s/(uniq/UniqSlice<i32> during b))\n    s is uniq\n    v[0] = 5", null)]
    [InlineData("func g<s/T>(value: s/T, v: s/(ref/UniqSlice<i32> during b))\n    s is uniq\n    v[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, d: s/Dictionary<isize, i32>)\n    s is owner or uniq\n    let y = d[1]", null)]
    [InlineData("func g<s/T>(value: s/T, d: s/Dictionary<isize, i32>)\n    s is owner or uniq\n    let y = d[true]", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func g<s/T>(value: s/T, v: s/UniqSlice<i32>)\n    s is uniq\n    v[0] = 5", null)]
    [InlineData("func g<s/T>(value: s/T, v: s/UniqSlice<i32>)\n    s is ref or uniq\n    v[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Reader + "func g<s/T>(value: s/T, x: s/Reader)\n    s is uniq\n    x[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T, U>(value: s/T, x: s/U)\n    s is owner or uniq\n    U is Indexable<isize>\n    U.(Indexable<isize>).Element is Copy\n    let y = x[0]", null)]
    [InlineData("func g<s/T, U>(value: s/T, x: s/U, e: U.Element)\n    s is uniq\n    U is UniqIndexable<isize>\n    x[0] = e@move", null)]
    [InlineData(Bag + "func g<s/T>(value: s/T, x: s/Bag)\n    s is owner or uniq\n    let y = x[0]", null)]
    [InlineData("func g(x: uniq/Collection<i32>)\n    x[0] = 5", null)]
    [InlineData("func g(x: ref/Collection<i32>)\n    let y = x[0]", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/P)\n    s is uniq\n    let y = p[0]", DiagnosticCode.NotIndexable_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: uniq/(s/P during b))\n    s is uniq\n    p.level += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: uniq/(s/P during b))\n    s is uniq\n    p.level = 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: uniq/(s/P during b))\n    s is uniq\n    p.bump()", null)]
    [InlineData("func g<s/T>(value: s/T, p: uniq/(s/P during b))\n    s is owner or uniq\n    p.level += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: uniq/(s/P during b))\n    s is ref or uniq\n    p.level += 1", DiagnosticCode.SharedPathAccess_Kd)] // R7-M171, Q13 (recode): was InvalidAssignment_Kd
    [InlineData("func g<s/T>(value: s/T, p: uniq/(s/P during b))\n    s is ref or uniq\n    p.bump()", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T>(value: s/T, p: s/(uniq/P during b))\n    s is uniq\n    p.level += 1", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/(uniq/P during b))\n    s is uniq\n    p.bump()", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/(uniq/P during b))\n    s is ref or uniq\n    let n = p.level", null)]
    [InlineData("func g<s/T>(value: s/T, p: s/(uniq/P during b))\n    s is ref or uniq\n    p.level += 1", DiagnosticCode.SharedPathAccess_Kd)] // R7-M151, Q13 (recode): was InvalidAssignment_Kd
    [InlineData("func g<s/T>(value: s/T, t: uniq/(s/(i32, i32) during b))\n    s is uniq\n    t.0 += 1", null)]
    [InlineData("func g<s/T>(value: s/T, d: s/D)\n    s is uniq\n    let n = d.bonus", null)]
    [InlineData("func g<s/T>(value: s/T, d: s/D)\n    s is ref or uniq\n    let n = d.peekB()", null)]
    [InlineData("func g<s/T>(value: s/T, d: s/(uniq/D during b))\n    s is uniq\n    let n = d.bonus", null)]
    [InlineData("func g<s/T>(value: s/T, d: s/D)\n    s is uniq\n    d.bonus += 1", DiagnosticCode.Unsupported_Kd)]
    [InlineData("func g<s/T>(value: s/T, d: s/D)\n    s is uniq\n    d.bonus = 1", DiagnosticCode.Unsupported_Kd)]
    [InlineData("func g(d: uniq/D)\n    d.bonus += 1", DiagnosticCode.Unsupported_Kd)]
    [InlineData("func g<s/T>(value: s/T, d: s/D)\n    s is ref or uniq\n    d.bonus += 1", DiagnosticCode.SharedPathAccess_Kd)] // R7-M151, Q13 (recode): was InvalidAssignment_Kd
    [InlineData("func g<s/T>(value: s/T, d: uniq/(s/D during b))\n    s is ref or uniq\n    d.bumpB()", DiagnosticCode.SharedPathAccess_Kd)] // R7-M171, Q13 (recode): was NoApplicableOverload_Kd
    [InlineData("func g<s/T>(value: s/T, t: uniq/(s/(i32, i32) during b))\n    s is uniq\n    let r = t.0@ref\n    t.1 = 4\n    let k = r@follow", null)]
    [InlineData("func g<s/T>(value: s/T, t: s/(uniq/(i32, i32) during b))\n    s is uniq\n    let r = t.0@ref\n    let k = r@follow", null)]
    [InlineData("func g<s/T, u/U>(value: s/T, n: u/U, t: s/(u/(i32, i32) during b))\n    s is uniq\n    u is uniq\n    let r = t.0@ref\n    let k = r@follow", null)]
    [InlineData("func g<s/T>(value: s/T, t: uniq/(s/(i32, i32) during b))\n    s is uniq\n    let r = t.0@uniq\n    r@follow = 3", null)]
    [InlineData("func g(t: uniq/(uniq/(i32, i32) during b))\n    let r = t.0@ref\n    t.1 = 4\n    let k = r@follow", null)]
    [InlineData("func g(t: uniq/(uniq/(i32, i32) during b))\n    let r = t.0@uniq\n    r@follow = 3", null)]
    [InlineData("func g<s/T>(value: s/T, t: uniq/(s/(i32, i32) during b))\n    s is ref or uniq\n    let r = t.0@uniq", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g(t: ref/(uniq/(i32, i32) during b))\n    let r = t.0@uniq", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func g<s/T, u/U>(value: s/T, n: u/U, t: s/(u/(i32, i32) during b))\n    s is owner\n    u is owner\n    let r = t.0@uniq", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData(Bump + "func f<U>(g: uniq/(uniq/U during b)) -> ()\n    U is Bump\n    g.bump()", null)]
    [InlineData(Bump + "func f<U>(g: uniq/(ref/U during b)) -> ()\n    U is Bump\n    g.bump()", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Bump + "func f<s/T, U>(g: uniq/(s/U during b), m: s/T) -> ()\n    s is uniq\n    U is Bump\n    g.bump()", null)]
    [InlineData(Bump + "func f<s/T, U>(g: uniq/(s/U during b), m: s/T) -> ()\n    s is ref or uniq\n    U is Bump\n    g.bump()", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Bump + "func f<U>(values: uniq/Array<uniq/(uniq/U during a) during b>) -> ()\n    U is Bump\n    values[0].bump()", null)]
    [InlineData(Bump + "func f<U>(values: uniq/Array<uniq/(ref/U during a) during b>) -> ()\n    U is Bump\n    values[0].bump()", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Bump + "func f<s/T, U>(g: s/(uniq/U during b), m: s/T) -> ()\n    s is uniq\n    U is Bump\n    g.bump()", null)]
    [InlineData(Bump + "func f<s/T, U>(g: s/(uniq/U during b), m: s/T) -> ()\n    s is owner or uniq\n    U is Bump\n    g.bump()", null)]
    [InlineData(Bump + "func f<s/T, U>(g: s/(uniq/U during b), m: s/T) -> ()\n    s is ref or uniq\n    U is Bump\n    g.bump()", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Bump + "func f<s/T, t/V, U>(g: s/(t/U during b), m: s/T, n: t/V) -> ()\n    s is owner\n    t is owner\n    U is Bump\n    g.bump()", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData("func f<s/T, U>(g: s/(uniq/U during b), m: s/T) -> i32\n    s is ref or uniq\n    U is Loaded\n    return g.load()", null)]
    [InlineData(Mode + "func f<s/T>(g: s/(uniq/Mode during b), m: s/T) -> i32\n    s is uniq\n    return g.code()", null)]
    public void SelectionsFollowPairLayers(string function, DiagnosticCode? code)
    {
        var c = MinimalEmissionTest.Analyze(Selected + function);
        Assert.Equal(code is { } expected ? [expected] : Array.Empty<DiagnosticCode>(), c.Binding.Issues.Select(x => x.Code));
    }

    // SPEC 13.5.5, 8.3.4 (PLAN G2467): a premise admits a set of Semantics and makes no pair layer its target, so a body follows a written
    // layer, and takes nothing past it, under `s is owner` as under `s is owner or uniq`, wherever the layer stands.
    [Theory]
    [InlineData("p: s/P", "p")]
    [InlineData("p: s/P", "(p@move)")]
    [InlineData("p: ref/(s/P during b)", "p@follow")]
    [InlineData("p: (s/P during b, i32)", "p.0")]
    [InlineData("p: ref/[2 of s/P during b]", "p[0]")]
    [InlineData("p: Box<s/P during b>", "p.item")]
    public void AnOwnerLayerIsFollowed(string parameter, string place)
    {
        Assert.Equal(string.Empty, Codes("owner", $"return {place}@follow.v"));
        Assert.Equal(string.Empty, Codes("owner or uniq", $"return {place}@follow.v"));
        var taken = Codes("owner or uniq", $"let y = {place}.inner@move\n    return 0");
        Assert.NotEqual(string.Empty, taken);
        Assert.Equal(taken, Codes("owner", $"let y = {place}.inner@move\n    return 0"));

        string Codes(string premise, string body)
            => string.Join(' ', MinimalEmissionTest.Analyze(Selected + $"func g<s/T>(value: s/T, {parameter}) -> i32\n    s is {premise}\n    {body}").Binding.Issues.Select(static x => x.Code));
    }

    // SPEC 13.5.5, 8.2.3 Structure (PLAN G2467): only a comparison reads an owner layer, and what forms a Type keeps the layers its sources write, so a
    // value that a join, a Case, a callable value, a projection or a solved or explicit slot gives is followed, and nothing is taken past its layer.
    [Theory]
    [InlineData("let r = if b => p@move else => q@move")]
    [InlineData("let r = match b\n        true => p@move\n        false => q@move")]
    [InlineData("let f = func [] (a: z/P during static) -> z/P during static => a@move\n    let r = f(p@move)")]
    [InlineData("let f: (z/P during static) -> z/P during static = same\n    let r = f(p@move)")]
    [InlineData("let f = same<z/P during static>\n    let r = f(p@move)")]
    [InlineData("let r = same<z/P during static>(p@move)")]
    [InlineData("let c = Cell<z/P during static>.init(p@move)\n    let r = c@move.out()")]
    [InlineData("let r = unw(.Some(p@move), q@move)")]
    [InlineData("let h: Sel<z/Y>.Item = p@move\n    let r = h@move")]
    public void AnOwnerLayerLeavesItsComparison(string binding)
    {
        foreach (var premise in new[] { "owner", "owner or uniq" })
        {
            Assert.Equal((premise, string.Empty), (premise, Codes(premise, "return r@follow.v")));
            Assert.Equal((premise, "ExclusivePathTake_Kd"), (premise, Codes(premise, "let t = r.inner@move\n    return 0")));
        }

        string Codes(string premise, string use)
            => string.Join(' ', MinimalEmissionTest.Analyze(Selected + "func same<T>(v: T) -> T => v@move\nstruct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n    public func out(self: Self) -> T => self.v@move\n" +
                "func unw<T>(o: Option<T>, d: T) -> T\n    match o@move\n        .Some(let q) => return q@move\n        .None => return d@move\ncontract Src\n    associate Item\n" +
                $"struct Sel<t/Y>\n    t is {premise}\n    Self is Src\n    associate Item is t/P during static\n    public init() => ()\n" +
                $"func g<z/Y>(p: z/P during static, q: z/P during static, b: bool, k: z/Y) -> i32\n    z is {premise}\n    {binding}\n    {use}\n").Binding.Issues.Select(static x => x.Code));
    }

    // SPEC 8.10, 10.8, 14.9.2 (PLAN G2467): a Closure's written header meets a Callable signature whose slot another argument binds to the same
    // layered Type, and a parameter typed through one takes the layer; an inferred array's element keeps its sources'.
    [Theory]
    [InlineData("owner", "let r = ap(func [] (v: z/i32) -> z/i32 => v, x)\n    return r@follow")]
    [InlineData("owner", "return hc(func [] (v) => v@follow, x)")]
    [InlineData("owner or ref", "return hc(func [] (v) => v@follow, x)")]
    [InlineData("owner", "let a = [x, x]\n    return a[0]@follow")]
    public void AnOwnerLayerIsKeptBesideASignature(string premise, string body)
        => Assert.Equal("clean", DiagnosticCorpus.RecordProfile($"func ap<F, T>(f: F, x: T) -> T\n    F is Callable<(T) -> T>\n    return f(x@move)\nfunc hc<F, T>(f: F, v: T) -> i32\n    F is Callable<(T) -> i32>\n    return f(v@move)\n" +
            $"func g<z/Y>(x: z/i32, k: z/Y) -> i32\n    z is {premise}\n    {body}\n"));

    // SPEC 8.1.2, 8.2.3 Structure (PLAN G2467): under `z is owner` `z/X` is X, so two Types that spell one so and the other without the layer are one
    // wherever they are compared: at the ranking of two candidates, a Pattern's qualifier, an accessor's result, an element's position, a literal at a
    // layered parameter, a Function Type's part and a binding inferred from a layered result, whose layer has no outer Origin.
    [Theory]
    [InlineData("func pk<T>(x: ref/T) -> i32 => 1\nfunc pk(x: ref/i32) -> i32 => 2\nfunc g<z/Y>(x: z/i32, k: z/Y) -> i32\n    z is owner\n    return pk(x@ref)\n")]
    [InlineData("func pk<T>(x: Option<T>) -> i32 => 1\nfunc pk(x: Option<i32>) -> i32 => 2\nfunc g<z/Y>(x: Option<z/i32>, k: z/Y) -> i32\n    z is owner\n    return pk(x@move)\n")]
    [InlineData("func g<z/Y>(x: Option<z/i32>, k: z/Y) -> i32\n    z is owner\n    return match x\n        Option<i32>.Some(_) => 1\n        Option<i32>.None => 0\n")]
    [InlineData("struct S<t/Y>\n    t is owner\n    public var n: i32 = 0\n    public init(k: t/Y) => ()\n    public computed p: t/i32\n        get() -> i32 => self.n\n")]
    [InlineData("func g<z/Y>(x: ref/i32 during a, y: z/(ref/i32 during a), k: z/Y) -> ref/i32 during a\n    z is owner\n    let r: [2 of ref/i32 during a] = [x, y]\n    return r[1]\n")]
    [InlineData("func h<t/Y>(y: t/i64, o: Option<t/i64>, f: (Option<t/i64>) -> i32, k: t/Y) -> i32\n    t is owner\n    return 1\nfunc cnt(x: Option<i64>) -> i32 => 1\nfunc g<z/Y>(k: z/Y) -> i32\n    z is owner\n    return h(5, .Some(6), cnt, k@move)\n")]
    [InlineData("contract Src\n    associate Item\n    func next(self: ref/Self) -> Self.Item\nstruct S<t/Y> {a}\n    t is owner\n    Self is Src\n    public let v: ref/i32 during a\n    public let k: t/Y\n    public init(v: ref/i32 during a, k: t/Y)\n        self.v = v\n        self.k = k@move\n    public func next(self: ref/Self) -> t/(ref/i32 during a) => self.v\n")]
    [InlineData("struct P\n    public var s: string\n    public init() => self.s = \"a\"\nstruct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc idp<s/T>(x: s/T) -> s/T\n    s is owner or ref or uniq\n    return x@move\nfunc g<z/Y>(x: Cell<z/P>, k: z/Y)\n    z is owner\n    var r = idp<Cell<z/P>>(x@move)\n    r.v@follow.s = \"b\"\n")]
    [InlineData("open struct K<T>\n    public init() => ()\nstruct D<t/Y>: K<t/i32>\n    t is owner\n    public init() : base() => ()\nfunc g<z/Y>(d: objref/D<z/Y>, k: z/Y) -> objref/K<i32> during d\n    z is owner\n    Y is Owned\n    return d@objref/K<i32>\n")]
    [InlineData("func g<z/Y>(o: Option<z/i32>, k: z/Y) -> i32\n    z is owner\n    let r = o@ref/Option<i32>\n    let s = o@Option<i32>\n    return 1\n")]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc g<z/Y>(k: z/Y) -> i32\n    z is owner\n    let f: (i32) -> i32 = id<z/i32>\n    return f(1)\n")]
    public void AnOwnerLayerAndItsTargetAreOneTypeWhereverTheyMeet(string program)
        => Assert.Equal("clean", DiagnosticCorpus.RecordProfile(program));

    // SPEC 8.1.2, 8.2.3 Structure, 14.9.2 step 2, 4.3.1, 10.8 (PLAN G2467, r7): layers of two binders are two forms, so both are read where they
    // meet (a join, a reference join, a Tuple, an array, a slot, a struct's binder beside a method's): two that admit owner alone are their one
    // target; one that admits more keeps its layer, so x meets y as its flat twin does, and beside raw (no safe value-reference layer) it fails.
    // {0} is x's Type, {1} what w admits.
    [Theory]
    [InlineData("func g<z/Y, w/W>(x: {0}, y: w/i32, b: bool, k: z/Y, m: w/W) -> i32\n    z is owner\n    w is {1}\n    let r = if b => x else => y\n    return r\n")]
    [InlineData("func g<z/Y, w/W>(x: {0}, y: w/i32, b: bool, k: z/Y, m: w/W) -> i32\n    z is owner\n    w is {1}\n    let r = if b => x else => y\n    return r + 1\n")]
    [InlineData("func g<z/Y, w/W>(x: {0}, y: w/i32, b: bool, k: z/Y, m: w/W) -> i32\n    z is owner\n    w is {1}\n    let r = match b\n        true => x\n        false => y\n    return r\n")]
    [InlineData("func g<z/Y, w/W>(x: {0}, y: w/i32, b: bool, k: z/Y, m: w/W) -> i32\n    z is owner\n    w is {1}\n    let r = if b => x@ref else => y@ref\n    return r@follow\n")]
    [InlineData("func g<z/Y, w/W>(x: {0}, y: w/i32, b: bool, k: z/Y, m: w/W) -> i32\n    z is owner\n    w is {1}\n    let t = if b => (x, 1) else => (y, 2)\n    return t.0\n")]
    [InlineData("func g<z/Y, w/W>(x: {0}, y: w/i32, b: bool, k: z/Y, m: w/W) -> i32\n    z is owner\n    w is {1}\n    let a = [x, y]\n    return a[1]\n")]
    [InlineData("func pick<T>(a: T, b: T) -> T => b@move\nfunc g<z/Y, w/W>(x: {0}, y: w/i32, b: bool, k: z/Y, m: w/W) -> i32\n    z is owner\n    w is {1}\n    return pick(x, y)\n")]
    [InlineData("struct S<z/Y>\n    z is owner\n    public let k: z/Y\n    public init(k: z/Y) => self.k = k@move\n    public func m<w/W>(self: ref/Self, x: {0}, y: w/i32, b: bool, q: w/W) -> i32\n        w is {1}\n        let r = if b => x else => y\n        return r\n")]
    public void LayersOfTwoBindersAreReadWhereTheyMeet(string program)
    {
        Assert.Equal("clean", Records("z/i32", "owner"));
        Assert.Equal(Records("i32", "owner or ref"), Records("z/i32", "owner or ref"));
        Assert.Equal(Records("i32", "owner or raw"), Records("z/i32", "owner or raw"));
        Assert.NotEqual("clean", Records("z/i32", "owner or raw"));

        string Records(string x, string w) => DiagnosticCorpus.RecordProfile(string.Format(System.Globalization.CultureInfo.InvariantCulture, program, x, w));
    }

    // SPEC 8.6.2, 8.3.2, 7.7.4 (PLAN G2467): a base clause that writes an owner layer inherits what its flat twin does, so a premise on it is proven
    // and the premise's negation refuted; and a Closure's failed erasure is one record whichever form its environment has.
    [Theory]
    [InlineData("T is Q", "clean")]
    [InlineData("T is not Q", "1*NoApplicableOverload_Kd")]
    public void ABaseWithAnOwnerLayerGivesItsConformance(string premise, string profile)
        => Assert.All(["t/i32", "i32"], x => Assert.Equal(profile, DiagnosticCorpus.RecordProfile($"contract Q\n    func n(self: ref/Self) -> i32\nopen struct B<T>\n    Self is Q\n    public init() => ()\n    public func n(self: ref/Self) -> i32 => 1\nstruct D<t/Y>: B<{x}>\n    t is owner\n    public init() : base() => ()\nfunc need<T>(t: ref/T) -> i32\n    {premise}\n    return 1\npublic func main()\n    let d = D<i32>.init()\n    _ = need(d@ref)\n")));

    [Fact]
    public void AClosureOverAnOwnerLayerFailsItsErasureOnce()
        => Assert.All(["z/(ref/i32 during a)", "ref/i32 during a"], x => Assert.Equal("1*UnprovenConstraint_Kd", DiagnosticCorpus.RecordProfile($"func g<z/Y>(x: {x}, k: z/Y) -> i32\n    z is owner\n    Y is Owned\n    let f: () -> i32 = func [x] () -> i32 => 1\n    return f()\n")));

    // SPEC 8.2.3 Structure, 13.5.5, 10.2 (PLAN G2467): under `z is owner` a program that writes z over its layers has the records of the one
    // that does not, where a value meets a destination one layer below it, a parameter or a result: no reborrow outlives what it borrows.
    [Theory]
    [InlineData("s: uniq/(ref/(z/(ref/i32 during b)) during a), x: z/(uniq/(z/(ref/i32 during b)) during a)", "s@follow = x@follow@ref", "s@follow = x@ref", false)]
    [InlineData("s: uniq/(z/(ref/i32 during a)), x: z/(uniq/i32 during a)", "s@follow = x@follow@ref", "s@follow = x@ref", false)]
    [InlineData("s: uniq/(z/(ref/i32 during a)), x: z/(uniq/i32 during a)", "s@follow = x", "s@follow = x", true)]
    [InlineData("s: uniq/(z/(uniq/(z/(uniq/i32 during b)) during a)), x: z/(uniq/(z/(uniq/i32 during b)) during a)", "keep(s, x, k@move)", "keep(s, x, k@move)", true)]
    [InlineData("s: uniq/(ref/(z/(ref/i32 during b)) during a), x: z/(ref/(z/(ref/i32 during b)) during a)", "keep(s, x, k@move)", "keep(s, x, k@move)", true)]
    [InlineData("s: uniq/(z/(ref/i32 during a)), x: z/(ref/i32 during a)", "s@follow = give(x@move, k@move)", "s@follow = give(x@move, k@move)", true)]
    [InlineData("s: uniq/(z/(ref/i32 during a)), x: z/(ref/i32 during b)", "s@follow = give(x@move, k@move)", "s@follow = give(x@move, k@move)", false)]
    public void AWrittenOwnerLayerMeetsItsDestinationAsItsTarget(string parameters, string layered, string plain, bool valid)
    {
        var destination = parameters[(parameters.IndexOf('(') + 1)..parameters.IndexOf("), x: ", StringComparison.Ordinal)];
        var records = DiagnosticCorpus.RecordProfile(Program(parameters.Replace("z/(", "("), destination.Replace("z/(", "("), plain));
        Assert.Equal(valid, records == "clean");
        Assert.Equal(valid, DiagnosticCorpus.RecordProfile(Program(parameters, destination, layered)) == "clean");

        static string Program(string parameters, string destination, string body)
            => $"func keep<z/Y>(s: uniq/({destination}), v: {destination}, k: z/Y)\n    z is owner\n    s@follow = v@move\n" +
                $"func give<z/Y>(v: {destination}, k: z/Y) -> {destination}\n    z is owner\n    return v@move\n" +
                $"func g<z/Y>({parameters}, k: z/Y)\n    z is owner\n    {body}\n";
    }

    // SPEC 3.4.3, 8.15.2, 13.5.5 (PLAN G760): a pair layer whose admitted set lies in the object family is an object handle or borrow in
    // every case, so it has its View Target's declarations, for a member and a receiver, with the weakest capability of its cases.
    // Labels from SPEC: rows 1-11 are valid (a family local `p@s`, an application parameter, `s is objuniq` alone writing and calling an
    // exclusive method, owning cases `obj or rc` reading, a writable `var` over `obj or objuniq` writing and calling an exclusive method);
    // rows 12-19 are invalid: a write or an exclusive receiver through a shared case (objref, rc) or a `let` over an owning case, or a
    // member Node lacks. Row 20 is invalid as its concrete twin: a setter needs an exclusive receiver (11.3.1). Row 21 calls each view's
    // callable payload (7.3, 7.7.3), valid.
    // Rows 22-27 adapt to a fixed object borrow, each case by the whole input rule (SPEC 10.2, 8.14): where every case adapts (an
    // `objref/Self` receiver, an `objref/Node` argument, an `objuniq/Self` receiver over a `var`) the per-case adaptation is the located
    // limit until PLAN G762; the others are invalid in one case with that case's record: the objref case lends no `objuniq/Node`, the obj
    // case lends its handle exclusively outside a Receiver Expression only when written `@objuniq` (SPEC 15.1.5), and a transferred
    // objuniq reference reaches only its own Type (10.2).
    // Rows 28-31 capture an object pair layer, an environment entry by the rule of its cases (7.7.2): a read under `objref` or
    // `objref or objuniq` is valid, a write through the objref case is invalid with its records (BU-177), and a capture of the owning
    // `obj or rc` handles is invalid, with the concrete twin's record (G254b narrowed G721's interim row (1) to families).
    // Rows 32-34 are rows 5, 22 and an `objuniq/Self` call below a `uniq` layer, with n = 0's verdicts (3.4.3: the per-case rule reads
    // the terminal below the layers); row 35 is row 34 at n = 0, its objref case denying the exclusive receiver (15.6.2).
    [Theory]
    [InlineData("o: obj/Node", "s is objref or objuniq", "    var p = o@move\n    let y = p@s\n    let v = y.n\n", "")]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = y.n\n", "")]
    [InlineData("o: obj/Node", "s is objref or objuniq", "    var p = o@move\n    let y: s/Node = p@s\n    let v = y.n\n", "")]
    [InlineData("y: s/Node", "s is objuniq", "    y.n = 1\n", "")]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = y.get()\n", "")]
    [InlineData("o: obj/Node", "s is objref or objuniq", "    var p = o@move\n    let y = p@s\n    let v = y.get()\n", "")]
    [InlineData("y: s/Node", "s is objuniq", "    y.bump()\n", "")]
    [InlineData("y: s/Node", "s is obj or rc", "    let v = y.n\n", "")]
    [InlineData("y: s/Node", "s is obj or rc", "    let v = y.get()\n", "")]
    [InlineData("a: s/Node", "s is obj or objuniq", "    var y = a@move\n    y.n = 1\n", "")]
    [InlineData("a: s/Node", "s is obj or objuniq", "    var y = a@move\n    y.bump()\n", "")]
    [InlineData("y: s/Node", "s is objref or objuniq", "    y.n = 1\n", nameof(DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("o: obj/Node", "s is objref or objuniq", "    var p = o@move\n    var y = p@s\n    y.n = 1\n", nameof(DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("y: s/Node", "s is objref or objuniq", "    y.bump()\n", nameof(DiagnosticCode.SharedPathAccess_Kd))] // R7-M171, Q13 (recode): was NoApplicableOverload_Kd
    [InlineData("y: s/Node", "s is obj or rc", "    y.bump()\n", nameof(DiagnosticCode.SharedPathAccess_Kd))] // R7-M171, Q13 (recode): was NoApplicableOverload_Kd
    [InlineData("y: s/Node", "s is obj or rc", "    y.n = 1\n", nameof(DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("a: s/Node", "s is obj or objuniq", "    let y = a@move\n    y.n = 1\n", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData("a: s/Node", "s is obj or objuniq", "    let y = a@move\n    y.bump()\n", nameof(DiagnosticCode.InvalidAssignment_Kd))] // R7-M171, Q13 (recode): was NoApplicableOverload_Kd
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = y.q\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("y: s/Gauge", "s is objref or objuniq", "    y.level = 3\n", nameof(DiagnosticCode.SharedPathAccess_Kd))] // R7-M151, Q13 (recode): was InvalidAssignment_Kd
    [InlineData("h: s/((i32) -> i32)", "s is objref or objuniq", "    let v = h(1)\n", "")]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = y.peek()\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = take(y)\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("a: s/Node", "s is obj or objuniq", "    var y = a@move\n    let v = y.claim()\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = takeU(y)\n", nameof(DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData("a: s/Node", "s is obj or objuniq", "    var y = a@move\n    let v = takeU(y)\n", nameof(DiagnosticCode.ExclusiveBorrowRequired_Kd))]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = take(y@move)\n", nameof(DiagnosticCode.Unsupported_Kd))] // R7-M308, Q13 (recode): was NoApplicableOverload_Kd
    [InlineData("y: s/Node", "s is objref", "    let g = func [y] () -> i32 => y.n\n    let v = g()\n", "")]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let g = func [y] () -> i32 => y.n\n    let v = g()\n", "")]
    [InlineData("y: s/Node", "s is objref or objuniq", "    let g = func [y] () -> i32\n        y.n = 1\n        return 0\n    let v = g()\n", nameof(DiagnosticCode.InvalidAssignment_Kd) + "," + nameof(DiagnosticCode.SharedPathAccess_Kd))]
    [InlineData("y: s/Node", "s is obj or rc", "    let g = func [y] () -> i32 => y.n\n    let v = g()\n", nameof(DiagnosticCode.TransferRequired_Kd))]
    [InlineData("r: uniq/(s/Node during k) during b", "s is objref or objuniq", "    let v = r.get()\n", "")]
    [InlineData("r: uniq/(s/Node during k) during b", "s is objref or objuniq", "    let v = r.peek()\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("r: uniq/(s/Node during k) during b", "s is objref or objuniq", "    let v = r.claim()\n", nameof(DiagnosticCode.SharedPathAccess_Kd))] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd
    [InlineData("y: s/Node", "s is objref or objuniq", "    let v = y.claim()\n", nameof(DiagnosticCode.SharedPathAccess_Kd))] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd
    public void AnObjectPairLayerHasItsViewTargetsMembers(string parameter, string premise, string body, string code)
    {
        var check = DiagnosticCorpus.Check(
            "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func get(self: ref/Self) -> i32 => self.n\n" +
            "    public func bump(self: uniq/Self) => self.n += 1\n    public func peek(self: objref/Self) -> i32 => self.n\n" +
            "    public func claim(self: objuniq/Self) -> i32 => self.n\n" +
            "struct Gauge\n    public var level: i32 = 0\n        get() -> i32\n            return storage\n        set(value: i32) -> ()\n" +
            "            storage = value\n    public init() => ()\n" +
            "func take(x: objref/Node) -> i32 => x.n\nfunc takeU(x: objuniq/Node) -> i32 => x.n\n" +
            $"func f<s/T>(m: s/T, {parameter}) -> i32\n    {premise}\n" + body + "    return 0\npublic func main()\n    Console.writeLine(\"p\")\n");
        var codes = string.Join("; ", check.Diagnostics.Select(static x => x.Code));
        Assert.True(code.Length == 0 ? check.Accepted && check.Diagnostics.Length == 0 : !check.Accepted && code.Split(',').All(x => codes.Contains(x, StringComparison.Ordinal)), codes);
    }

    // SPEC 10.2: s/U parameters are solved together with the other arguments, whatever their order, and must agree on s.
    [Fact]
    public void PairApplicationsAgreeOnSemantics()
    {
        var c = MinimalEmissionTest.Analyze("func sum<s/T>(items: s/Array<i32>, marker: s/T) -> i32\n    s is value or valueborrow\n    return 0\n" +
            "public func main()\n    let values: Array<i32> = [4, 5]\n    var m: i32 = 0\n    let r = sum(values@ref, m@uniq)");
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.NoApplicableOverload_Kd);
    }

    // SPEC 3.5.3, 13.5.5: without s is value or valueborrow the pair layer is not followed, so no Scalar is read.
    [Fact]
    public void ScalarReadNeedsAFollowablePair()
    {
        var c = MinimalEmissionTest.Analyze(Box + "func f<s/T>(item: s/T, factor: s/i32) -> i32\n    return factor * 2");
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(DiagnosticCode.OperatorNotDefined_Kd, Codes(c)); // PLAN G1356, Q13: was TypeMismatch_Kd at `2` (SPEC 13.3.4: no provider)
    }

    [Fact]
    public void ConcreteOwnedPlaceIsNotFollowed()
    {
        var c = MinimalEmissionTest.Analyze("let x: i32 = 1\nlet y = x@follow");
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(DiagnosticCode.TypeMismatch_Kd, Codes(c));
    }

    // PLAN G647 (SPEC 3.4.3, 7.3, 13.5.5): a selection (a user index and a built-in sequence's element and length included: 4.7, 4.7.1,
    // PLAN G179), a `for` Subject, arithmetic and a Case Pattern follow every qualifying pair
    // layer, past the 16 and 32 layers the walks once counted: the valid form has no record through Binding, HIR and the MIR builder,
    // and its invalid twin the record it has through 2 layers. One form goes past 64: the named Origins of 65 pair layers cost 5 to 8
    // seconds a program (the Origin proof's work, not a layer walk: PLAN G647's design section 7).
    [Theory]
    [InlineData("field", 17)]
    [InlineData("field", 33)]
    [InlineData("field", 65)]
    [InlineData("recv", 17)]
    [InlineData("recv", 33)]
    [InlineData("for", 17)]
    [InlineData("for", 33)]
    [InlineData("arith", 17)]
    [InlineData("arith", 33)]
    [InlineData("match", 17)]
    [InlineData("match", 33)]
    [InlineData("let", 17)]
    [InlineData("let", 18)]
    [InlineData("let", 33)]
    [InlineData("argval", 17)]
    [InlineData("argval", 18)]
    [InlineData("arith", 18)]
    [InlineData("lt", 17)]
    [InlineData("lt", 18)]
    [InlineData("borrow", 17)]
    [InlineData("borrow", 33)]
    [InlineData("index", 17)]
    [InlineData("index", 33)]
    [InlineData("seq", 17)]
    [InlineData("seq", 33)]
    [InlineData("length", 17)]
    [InlineData("length", 33)]
    public void EveryQualifyingPairLayerIsFollowed(string form, int layers) => TypeDagScalingTest.AssertLayeredTwins(form, true, layers);

    // Q20 B1 (D-827; SPEC 13.5.5, 3.6): through any number of owner-case `@follow`s of a newly owned temporary, a part of its Temporary
    // Place is written and the whole Place is the located limit, as through one: WritableTemporary sees through each selection once
    // (IsTemporaryPlace), and a ref case still shares the path.
    [Theory]
    [InlineData(33)]
    [InlineData(65)]
    public void OwnerCaseFollowsReachTheTemporaryAtAnyDepth(int layers)
    {
        var target = "n@move" + string.Concat(Enumerable.Repeat("@follow", layers));
        var head = $"struct N\n    public var v: i32 = 0\n    public init() => ()\nfunc f<s/T>(n: {TypeDagScalingTest.PairLayers(layers, "N")}, m: s/T)\n";
        Assert.Empty(Codes(MinimalEmissionTest.Analyze(head + $"    s is owner or uniq\n    {target}.v = 1\n")));
        Assert.Equal([DiagnosticCode.Unsupported_Kd], Codes(MinimalEmissionTest.Analyze(head + $"    s is owner or uniq\n    {target} = N.init()\n")));
        Assert.Equal([DiagnosticCode.SharedPathAccess_Kd], Codes(MinimalEmissionTest.Analyze(head + $"    s is owner or ref\n    {target}.v = 1\n")));
    }

    // PLAN G703 (SPEC 8.7.4, 8.1.1; 3.4.3, 3.5.3, 10.2; 13.5.2): a pair target standing alone has the capabilities its Constraints
    // prove, as a Type slot has; a value read follows qualifying pair layers at every read position (an annotated let, an argument,
    // a result, an assignment, a condition, an operand, a conversion's operand), in any order with ref and uniq layers, and ends
    // only in a read Type; a pair of one admitted Semantics is its head (SPEC 8.2.3). Each Loan and Move twin below has its counterpart
    // here (the read after the Loan's last use or before the Move), and the pair itself keeps its Object Target rule (SPEC 8.7.3).
    [Theory]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: T, b: T, m: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    return a + b")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: T, b: T, m: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    return (a % b) << b")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: T, b: T, m: s/T) -> bool\n    s is owner or ref\n    T is PrimitiveInteger\n    return a < b")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(m: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    let v: T = 1\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: ref/T, m: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    let v: T = a\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: T, m: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    let w = a@Wrapping<T>\n    return (-w)@T")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T, b: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    return a + b")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T, b: s/T) -> T\n    s is value or valueborrow\n    T is PrimitiveInteger\n    return a % b")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T, b: T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    return a + b + 1")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T, b: s/T) -> bool\n    s is owner or ref\n    T is PrimitiveInteger\n    return a < b and a == b")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or ref\n    let v: i32 = x\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    return h(x)")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or ref\n    return x")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or ref\n    var v: i32 = 0\n    v = x\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(c: s/bool, m: s/T) -> i32\n    s is owner or ref\n    if c\n        return 1\n    return 0")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    let v: T = a\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: ref/(s/i32 during a), m: s/T) -> i32\n    s is owner or ref\n    let v: i32 = x\n    return v + x")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i64\n    s is owner or ref\n    return x@i64")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T) -> i64\n    s is owner or ref\n    T is PrimitiveInteger\n    return a@i64")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or ref\n    let w = x@Wrapping<i32>\n    return w@i32 + x@i32")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(m: s/T) -> s/T\n    s is owner\n    T is PrimitiveInteger\n    let v: s/T = 1\n    return 1")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    let r = x@follow@uniq\n    let w: i32 = r\n    let v: i32 = x\n    return v + w")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    let r = x@follow@uniq\n    let w: i32 = r\n    return h(x) + w")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i64\n    s is uniq\n    let r = x@follow@uniq\n    let w: i32 = r\n    return x@i64")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let v: i32 = x\n    let z = x@move\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let v = h(x)\n    let z = x@move\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    let r = x@follow@uniq\n    let w: i32 = r\n    let v = x + 0\n    return v + w")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let v = x + 0\n    let z = x@move\n    return v")]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let v = x@i32\n    let z = x@move\n    return v")]
    [InlineData("func f<s/T>(x: s/T) -> i32\n    s is owner\n    T is ObjectPayload\n    let o: Option<obj/(s/T)> = .None\n    return 0")]
    public void PairTargetsAndValueReadsVerify(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // The invalid counterparts: no capability without its proof, no read through a pair layer that does not qualify, no conversion
    // by a read, no read of a Type that is no read Type, a read through a live exclusive Loan or of a Moved Place, a pair as an Object
    // Target without its owner proof (SPEC 8.7.3), and a pair target as a runtime test's target (SPEC 13.6.4; `v is s/T` does not name
    // the pair under any admitted Semantics).
    [Theory]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: T, m: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    return -a", DiagnosticCode.OperatorNotDefined_Kd)] // SPEC 8.7.4, PLAN G1805, Q13: was UnprovenConstraint_Kd relating `T is Negatable`
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(m: s/T) -> T\n    s is owner or ref\n    T is PrimitiveInteger\n    let v: T = 128\n    return v", DiagnosticCode.InvalidNumericLiteral_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: T, b: T, m: s/T) -> T\n    s is owner or ref\n    T is Copy\n    return a + b", DiagnosticCode.UnprovenConstraint_Kd)] // PLAN G1356, Q13: was ArithmeticSelection_Kd
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T, b: s/T) -> T\n    s is owner or ref\n    T is Copy\n    return a + b", DiagnosticCode.UnprovenConstraint_Kd)] // PLAN G1356, Q13: was ArithmeticSelection_Kd
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    let v: i32 = x\n    return v", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is value or object\n    return h(x)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i64\n    s is owner or ref\n    let v: i64 = x\n    return v", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(a: s/T) -> T\n    s is owner or ref\n    T is Copy\n    let v: T = a\n    return v", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i64\n    return x@i64", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(m: s/T) -> i32\n    s is owner or ref\n    T is PrimitiveInteger\n    let v: s/T = 1\n    return 0", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    let r = x@follow@uniq\n    let v: i32 = x\n    let w: i32 = r\n    return v + w", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let z = x@move\n    let v: i32 = x\n    return v", DiagnosticCode.MovedPlace_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    let r = x@follow@uniq\n    let v = h(x)\n    let w: i32 = r\n    return v + w", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let z = x@move\n    let v = h(x)\n    return v", DiagnosticCode.MovedPlace_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    let r = x@follow@uniq\n    let v = x + 0\n    let w: i32 = r\n    return v + w", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let z = x@move\n    let v = x + 0\n    return v", DiagnosticCode.MovedPlace_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is uniq\n    let r = x@follow@uniq\n    let v = x@i32\n    let w: i32 = r\n    return v + w", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData("func h(v: i32) -> i32 => v\nfunc f<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or uniq\n    let z = x@move\n    let v = x@i32\n    return v", DiagnosticCode.MovedPlace_Kd)]
    [InlineData("struct Animal\n    public var age: i32 = 0\n    public init() => ()\nfunc f<s/T>(v: obj/Animal, m: s/T) -> bool\n    s is owner or ref\n    return v is T", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("struct Animal\n    public var age: i32 = 0\n    public init() => ()\nfunc f<s/T>(v: obj/Animal, m: s/T) -> bool\n    s is owner or ref\n    return v is s/T", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("struct Animal\n    public var age: i32 = 0\n    public init() => ()\nfunc f<s/T>(v: obj/Animal, m: s/T) -> bool\n    s is owner\n    return v is s/T", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("func f<s/T>(x: s/T) -> i32\n    T is ObjectPayload\n    let o: Option<obj/(s/T)> = .None\n    return 0", DiagnosticCode.UnprovenConstraint_Kd)]
    public void PairTargetsAndValueReadsReject(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Contains(code, Codes(c));
    }

    // SPEC 13.6.4: a runtime test's target is one named struct Core, so the grouped pair of `v is (s/T)` is a syntax error, published.
    [Fact]
    public void AGroupedPairIsNoRuntimeTestTarget()
        => Assert.Contains(
            nameof(DiagnosticCode.ExpectedSyntax_Kd),
            ContextualCaptureTest.PublishedRecords("struct Animal\n    public var age: i32 = 0\n    public init() => ()\nfunc f<s/T>(v: obj/Animal, m: s/T) -> bool\n    s is owner or ref\n    return v is (s/T)\npublic func main() => ()\n").Select(static x => x.Code));

    // PLAN G794 (SPEC 10.2, 3.4.3, 13.5.5, 15.6.1): the shared-reference row, a ref/Self receiver, a borrowing `for` and a member Borrow
    // through a qualifying pair layer below ref or uniq layers, and an index key through one (SPEC 4.7.1: a Dictionary's and a user
    // Type's ref/Key), as a Non-Copy key through two concrete layers is. Below a met layer the slot of an owner- or uniq-admitting pair is
    // implied by well-formedness, so `during x` holds in every case and `during m0` only where ref alone is admitted. PLAN G1122 (labels
    // from SPEC 13.5.5, 10.2, 15.6.3): a receiver through several layers depends on the Place itself where every layer admits only owner,
    // and on the path it is reached through (a shared `x` or a ref case), as its concrete `ref/Box<uniq/(uniq/Meter)>` twin does. A
    // `for` below such a pair, Shared or Exclusive, calls its entry on the Subject as the written call does, over an Array and over a
    // user Type alike (SPEC 14.6.2; PLAN G179 (3): the Exclusive entry's receiver is acquired through every layer). PLAN G1137's
    // pair-top half (R7-M207; SPEC 3.4.3, 7.3.3, 10.2, 15.6.3): a receiver and a fixed ref/U argument below a pair top layer over a ref
    // or uniq layer are one reference read, as their concrete twins are: an inner ref restarts the result's dependency, an owner case
    // adds none. Its object half (SPEC 7.3.3, 13.5.5): an object receiver below a pair top layer over an owning handle, or below a uniq
    // layer over an object pair layer, takes the object-kind row at that terminal.
    [Theory]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or ref\n    let r: ref/i32 = x\n    return 0")]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or uniq\n    let r: ref/i32 = x\n    return 0")]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or ref\n    return g(x)")]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> ref/i32 during x\n    s is owner or ref\n    return x")]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> ref/i32 during m0\n    s is ref\n    return x")]
    [InlineData("func f<s/T>(x: uniq/(s/i32 during m0), m: s/T) -> i32\n    s is owner or ref\n    let r: ref/i32 = x\n    return 0")]
    [InlineData("func f<s/T, t/U>(x: ref/(s/(t/i32 during m1) during m0), m: s/T, n: t/U) -> i32\n    s is owner or ref\n    t is ref or uniq\n    let r: ref/i32 = x\n    return 0")]
    [InlineData("func f<s/T>(x: ref/(ref/(s/i32 during m0) during m1), m: s/T) -> i32\n    s is owner or ref\n    let r: ref/i32 = x\n    return 0")]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> i32\n    s is value or valueborrow\n    return x.load()")]
    [InlineData("func f<s/T, t/U>(x: s/(ref/(t/Node during m2) during m1), m: s/T, n: t/U) -> i32\n    s is owner or ref\n    t is owner or ref\n    return x.load()")]
    [InlineData("func f<s/T>(items: ref/(s/Array<i32> during m0), m: s/T) -> i32\n    s is value or valueborrow\n    var total: i32 = 0\n    for x in items\n        total += x\n    return total")]
    [InlineData("func f<s/T>(items: uniq/(s/Array<i32> during m0), m: s/T) -> i32\n    s is owner or ref\n    var total: i32 = 0\n    for e in items\n        total += e\n    return total")]
    [InlineData("func f<s/T>(x: uniq/(s/Node during m0), m: s/T) -> ref/i32 during x\n    s is owner or uniq\n    return x.weight@ref")]
    [InlineData("func f<s/T>(x: uniq/(s/i32 during m0), m: s/T) -> i32\n    s is owner or uniq\n    let r: ref/i32 = x\n    let v = r + 0\n    x@follow@follow = 2\n    return v")]
    [InlineData("func f<s/T>(d: ref/Dictionary<i32, i32>, k: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or ref\n    let v = d[k]\n    return v")]
    [InlineData("func f<s/T>(d: ref/Dictionary<i32, i32>, k: ref/(s/i32 during m0), m: s/T) -> i32\n    s is ref\n    let v = d[k]\n    return v")]
    [InlineData("func f<s/T>(d: ref/Dictionary<i32, i32>, k: uniq/(s/i32 during m0), m: s/T) -> i32\n    s is owner or ref\n    let v = d[k]\n    return v")]
    [InlineData("func f<s/T>(d: uniq/Dictionary<i32, i32>, k: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or ref\n    d[k] = 5\n    return 0")]
    [InlineData(TwoKeys + "func f<s/T>(m: ref/M, k: ref/(s/i32 during m0), n: s/T) -> i32\n    s is owner or ref\n    return m[k] + 0")]
    [InlineData("func f(d: ref/Dictionary<string, i32>, k: ref/(ref/string during m0)) -> i32\n    return d[k] + 0")]
    [InlineData(Meter + "func f<s/T, t/U>(p: s/(t/Meter during b), m: s/T, k: t/U) -> i32\n    s is owner\n    t is owner\n    return p.show()")]
    [InlineData(Meter + "func f<s/T, t/U>(p: s/(t/Meter during b), m: s/T, k: t/U) -> i32\n    s is owner\n    t is owner\n    var h = p@move\n    h.add(1)\n    return h.n")]
    [InlineData(Meter + "func f<s/T, t/U>(p: s/(t/Meter during b), m: s/T, k: t/U) -> i32\n    s is owner\n    t is owner\n    let r = p.view()\n    return r.n")]
    [InlineData(Box + Meter + "func f<t/U>(x: ref/Box<uniq/(t/Meter during b) during c>, k: t/U) -> i32\n    t is uniq\n    return x.item.level")]
    [InlineData(Box + Meter + "func f<t/U>(x: uniq/Box<uniq/(t/Meter during b) during c>, k: t/U) -> i32\n    t is ref or uniq\n    return x.item.show()")]
    [InlineData(Box + Meter + "func f<s/T, t/U>(x: s/Box<uniq/(t/Meter during b) during c>, m: s/T, k: t/U) -> i32\n    s is ref or uniq\n    t is uniq\n    return x.item.level")]
    [InlineData(Box + Meter + "func f(x: ref/Box<uniq/(uniq/Meter during b) during c>) -> i32\n    return x.item.level")]
    [InlineData("struct Numbers {source}\n    Self is Iterator\n    associate Iterator.Item is i32\n    let value: ref/i32 during source\n    public init(value: ref/i32 during source) => self.value = value\n    public func next(self: uniq/Self) -> Option<i32> => .None\nstruct Cell\n    Self is Iterable\n    associate Iterable.IteratorType(source) is Numbers during source\n    var value: i32 = 7\n    public init() => ()\n    public func iterate(self: ref/Self during source) -> Numbers during source => Numbers.init(self.value@ref)\nfunc f<s/T>(m: s/T, uu: ref/(s/Cell during c)) -> i32\n    s is owner or ref\n    var n = 0\n    for x in uu\n        n += x\n    return n")]
    [InlineData("func f<s/T>(items: uniq/(s/Array<i32> during m0), m: s/T) -> i32\n    s is owner or uniq\n    for e in items\n        e@follow = 0\n    return 0")]
    [InlineData(StorageBoundaryTest.OnceCell + "func f<s/T>(m: s/T, uu: uniq/(s/Cell during c)) -> i32\n    s is uniq\n    for v in uu => v@follow += 1\n    return 0")]
    [InlineData("contract Bump\n    func bump(self: uniq/Self)\nstruct Cnt\n    Self is Bump\n    var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\nfunc f<s/T, U>(g: s/(uniq/U during b), m: s/T) -> ()\n    s is uniq\n    U is Bump\n    g.bump()\npublic func main()\n    var c = Cnt.init()\n    var r = c@uniq\n    var k: i32 = 0\n    f(r@uniq, k@uniq)")]
    [InlineData("enum Mode\n    A\n    B\n    public func code(self) -> i32 => 1\nfunc f<s/T>(g: s/(uniq/Mode during b), m: s/T) -> i32\n    s is uniq\n    return g.code()\npublic func main()\n    var mode = Mode.A\n    var r = mode@uniq\n    var k: i32 = 0\n    require f(r@uniq, k@uniq) == 1 else => $abort(\"code\")")]
    [InlineData(Mode + "func look(v: ref/Mode) -> i32 => 1\nfunc f<s/T>(g: s/(uniq/Mode during b), m: s/T) -> i32\n    s is uniq\n    return look(g)")]
    [InlineData(Mode + "func look(v: ref/Mode) -> i32 => 1\nfunc f(g: uniq/(uniq/Mode during b) during a) -> i32\n    return look(g)")]
    [InlineData("func f<s/T, t/V>(m: s/T, n: t/V, x: s/(t/Dictionary<i32, i32> during c) during b) -> ref/i32 during c\n    s is ref\n    t is ref\n    return x.index(1)")]
    [InlineData("func f(x: ref/(ref/Dictionary<i32, i32> during c) during b) -> ref/i32 during c\n    return x.index(1)")]
    [InlineData("func f<s/T>(m: s/T, x: s/(uniq/Dictionary<i32, i32> during c)) -> ref/i32 during c\n    s is owner\n    return x.index(1)")]
    [InlineData("func f(x: uniq/Dictionary<i32, i32> during c) -> ref/i32 during c\n    return x.index(1)")]
    [InlineData(Dial + "func f<s/T>(p: s/(obj/Dial), m: s/T)\n    s is uniq\n    p.poke()")]
    [InlineData(Dial + "func f<s/T>(p: s/(obj/Dial), m: s/T) -> i32\n    s is ref or uniq\n    return p.view()@follow")]
    [InlineData("func f<t/T>(r: uniq/(t/Node during k) during b, m: t/T) -> i32\n    t is objref or objuniq\n    return r.load()")]
    public void LayeredPairReadsVerify(string source)
    {
        var c = MinimalEmissionTest.Analyze(Layered + source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // Their invalid twins report the violation itself (an Origin, a Loan, a shared path, a pair admitting raw, a wrong referent). PLAN
    // G1122: a receiver through owner-only layers keeps its Loan on the Place (a replacement, an exclusive call, a Move while its view is
    // live). PLAN G1137: a result read through two uniq layers below a pair top layer depends on the outer layer too, and an
    // `objuniq/Self` receiver below a pair top layer admitting ref is invalid (SPEC 15.6.2).
    [Theory]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return x", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or raw\n    let r: ref/i32 = x\n    return 0", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func f<s/T>(x: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or uniq\n    let r: uniq/i32 = x\n    return 0", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func f<s/T>(x: uniq/(s/Node during m0), m: s/T) -> ref/i32 during m0\n    s is owner or uniq\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: uniq/(s/i32 during m0), m: s/T) -> i32\n    s is owner or uniq\n    let r: ref/i32 = x\n    x@follow@follow = 2\n    return r + 0", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData("func f<s/T>(x: uniq/(s/i32 during m0), m: s/T) -> i32\n    s is owner or uniq\n    return both(x, x@follow@follow@uniq)", DiagnosticCode.CallActivationConflict_Kd)]
    [InlineData("func f<s/T>(items: uniq/(s/Array<i32> during m0), m: s/T) -> i32\n    s is owner or ref\n    for e in items\n        e@follow = 0\n    return 0", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("func f<s/T>(items: ref/(s/Array<i32> during m0), m: s/T) -> i32\n    s is owner or raw\n    var total: i32 = 0\n    for x in items\n        total += x\n    return total", DiagnosticCode.UnprovenConstraint_Kd)]
    [InlineData("func f<s/T>(d: ref/Dictionary<i32, i32>, k: ref/(s/i32 during m0), m: s/T) -> i32\n    s is owner or raw\n    let v = d[k]\n    return v", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func f<s/T>(d: ref/Dictionary<i32, i32>, k: ref/(s/i64 during m0), m: s/T) -> i32\n    s is owner or ref\n    let v = d[k]\n    return v", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("func f(d: ref/Dictionary<string, i32>, k: ref/(ref/i32 during m0)) -> i32\n    return d[k] + 0", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData(Meter + "func f<s/T, t/U>(p: s/(t/Meter during b), m: s/T, k: t/U) -> i32\n    s is owner\n    t is owner\n    var h = p@move\n    let r = h.view()\n    h = Meter.init()\n    return r.n", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData(Meter + "func f<s/T, t/U>(p: s/(t/Meter during b), m: s/T, k: t/U) -> i32\n    s is owner\n    t is owner\n    var h = p@move\n    let r = h.view()\n    h.add(1)\n    return r.n", DiagnosticCode.CallActivationConflict_Kd)]
    [InlineData(Meter + "func f<s/T, t/U>(p: s/(t/Meter during b), m: s/T, k: t/U) -> i32\n    s is owner\n    t is owner\n    let r = p.view()\n    let z = p@move\n    return r.n", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData("func f<s/T>(m: s/T, x: s/(uniq/Dictionary<i32, i32> during b) during a) -> ref/i32 during b\n    s is uniq\n    return x.index(1)", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData(Dial + "func f<s/T>(p: s/(obj/Dial), m: s/T)\n    s is ref or uniq\n    p.poke()", DiagnosticCode.SharedPathAccess_Kd)] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd
    public void LayeredPairReadsReject(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(Layered + source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Contains(code, Codes(c));
    }

    // PLAN G813 (SPEC 15.6.3, 13.5.5, 15.6.1, 3.4.3): a member Borrow reached through ref or uniq layers and a qualifying pair layer, with
    // or without `@follow`, through nested Fields, two outer layers, a root pair or a pair layer stored in a Field, derives from its last
    // shared dereference and the layers after it in each admitted case: the owner case from the operand Place, the ref case from the
    // slot, the uniq case from the layers outside it and the slot. Below a met layer a slot that does not restart is implied by
    // well-formedness in its borrow cases (`during b` holds where owner is admitted too); an outer pair layer admitting owner bounds the
    // inner slot only in its borrow cases, so the inner slot alone bounds the owner case's Borrow: used locally it needs no relation
    // (the Middle's C-291 rows), returned it needs the inner slot to outlive the result (`origin m1 outlives m0`).
    [Theory]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> ref/i32 during x\n    s is owner or uniq\n    return x@follow@follow.weight@ref")]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> ref/i32 during x\n    s is uniq\n    return x@follow@follow.weight@ref")]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> ref/i32 during m0\n    s is ref\n    return x.weight@ref")]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> ref/i32 during m0\n    s is ref\n    return x@follow@follow.weight@ref")]
    [InlineData("func f<s/T>(x: ref/(s/Outer during m0), m: s/T) -> ref/i32 during m0\n    s is ref\n    return x.inner.weight@ref")]
    [InlineData("func f<s/T>(x: ref/(ref/(s/Node during m0) during m1), m: s/T) -> ref/i32 during m0\n    s is ref\n    return x.weight@ref")]
    [InlineData("func f<s/T, U>(x: ref/(s/Box<U> during m0), m: s/T) -> ref/U during m0\n    s is ref\n    return x.item@ref")]
    [InlineData("func f<s/T>(x: s/Node during m0, m: s/T) -> ref/i32 during m0\n    s is ref\n    return x.weight@ref")]
    [InlineData("func f<s/T>(b: ref/Box<s/Node during m0>, m: s/T) -> ref/i32 during b\n    s is owner or ref\n    return b.item.weight@ref")]
    [InlineData("func f<s/T>(b: ref/Box<s/Node during m0>, m: s/T) -> ref/i32 during b\n    s is owner or ref\n    return b.item@follow.weight@ref")]
    [InlineData("func f<s/T>(b: uniq/Box<s/Node during m0>, m: s/T) -> ref/i32 during b\n    s is owner or uniq\n    return b.item.weight@ref")]
    [InlineData("func f<s/T>(b: ref/Box<s/Outer during m0>, m: s/T) -> ref/i32 during b\n    s is owner or ref\n    return b.item.inner.weight@ref")]
    [InlineData("func f<s/T>(b: ref/Box<s/Outer during m0>, m: s/T) -> ref/i32 during b\n    s is owner or ref\n    return b@follow.item.inner.weight@ref")]
    [InlineData("func f<s/T>(b: uniq/Box<ref/Box<s/Node during m0> during m1>, m: s/T) -> ref/i32 during m1\n    s is owner or ref\n    return b.item.item.weight@ref")]
    [InlineData("func f<s/T, t/U>(x: s/(t/Node during m1) during m0, m: s/T, n: t/U) -> ref/i32 during m0\n    s is owner or uniq\n    t is ref or uniq\n    origin m1 outlives m0\n    return x.weight@ref")]
    [InlineData("func f<s/T, t/U>(x: s/(t/Node during m1) during m0, m: s/T, n: t/U) -> ref/i32 during m1\n    s is owner or ref\n    t is ref\n    return x.weight@ref")]
    [InlineData("func f<s/T, t/U>(x: ref/(s/(t/Node during m1) during m0), m: s/T, n: t/U) -> ref/i32 during x\n    s is owner or uniq\n    t is ref or uniq\n    return x.weight@ref")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is uniq\n    look(x.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is ref or uniq\n    look(x.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> i32\n    s is owner or uniq\n    r is uniq\n    look(x.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is uniq\n    let y = x.weight@ref\n    look(y)\n    return 0")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is uniq\n    look(x@follow@follow.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(b: Box<s/(r/Node during a2) during a1>, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is uniq\n    look(b.item.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(b: Box<s/(r/Node during a2) during a1>, m: s/T, n: r/U) -> i32\n    s is owner or uniq\n    r is uniq\n    look(b.item.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(x: s/Box<r/Node during a2> during a1, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is uniq\n    look(x.item.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or ref\n    r is uniq\n    origin a2 outlives a1\n    return x.weight@ref")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is owner or uniq\n    look(x.weight@ref)\n    return 0")]
    [InlineData("func f<s/T>(x: s/(s/Node during a2) during a1, m: s/T) -> i32\n    s is owner or uniq\n    look(x.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(b: uniq/(s/(r/Node during a2) during a1) during c, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is uniq\n    look(b.weight@ref)\n    return 0")]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> i32\n    s is owner or ref\n    r is uniq\n    let v: ref/Node = x\n    look(v)\n    return 0")]
    public void ReachedThroughPairMembersVerify(string source)
    {
        var c = MinimalEmissionTest.Analyze(Reached + source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // Their invalid twins report the relation a case leaves unproven (the owner case's operand, the uniq case's shared dereference, an
    // inner slot the per-case judge cannot bound), and a root pair's owner case its body-local Borrow of the parameter (the in-place root:
    // without it, the record would move to A5's Loan conflict at the parameter).
    [Theory]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> ref/i32 during m0\n    s is owner or uniq\n    return x@follow@follow.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: ref/(s/Node during m0), m: s/T) -> ref/i32 during m0\n    s is ref or uniq\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: ref/(s/Outer during m0), m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return x.inner.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: s/Node during m0, m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return x.weight@ref", DiagnosticCode.UnsatisfiedOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: s/Node during m0, m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return x@follow.weight@ref", DiagnosticCode.UnsatisfiedOriginRelation_Kd)]
    [InlineData("func f<s/T>(x: s/(ref/Node during m1) during m0, m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(b: ref/Box<s/Node during m0>, m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return b.item.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(b: uniq/Box<s/Node during m0>, m: s/T) -> ref/i32 during m0\n    s is ref or uniq\n    return b.item.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T>(b: uniq/Box<ref/Box<s/Node during m0> during m1>, m: s/T) -> ref/i32 during m0\n    s is owner or ref\n    return b.item.item.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, t/U>(x: s/(t/Node during m1) during m0, m: s/T, n: t/U) -> ref/i32 during m0\n    s is owner or uniq\n    t is ref or uniq\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, t/U>(x: s/(t/Node during m1) during m0, m: s/T, n: t/U) -> ref/i32 during m0\n    s is owner or uniq\n    t is ref or uniq\n    return x@follow@follow.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, t/U>(x: s/(t/Node during m1) during m0, m: s/T, n: t/U) -> ref/i32 during m0\n    s is owner or ref\n    t is owner or ref\n    return x.weight@ref", DiagnosticCode.UnsatisfiedOriginRelation_Kd)]
    [InlineData("func f<s/T, t/U>(x: s/(t/Node during m1) during m0, m: s/T, n: t/U) -> ref/i32 during m0\n    s is owner or ref\n    t is ref\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, t/U>(b: s/Box<t/Node during m1> during m0, m: s/T, n: t/U) -> ref/i32 during m0\n    s is owner or uniq\n    t is ref or uniq\n    return b.item.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or ref\n    r is uniq\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or ref\n    r is ref\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or ref\n    r is ref or uniq\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or uniq\n    r is uniq\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(b: Box<s/(r/Node during a2) during a1>, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or ref\n    r is uniq\n    return b.item.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(b: Box<s/(r/Node during a2) during a1>, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or uniq\n    r is uniq\n    return b.item.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(b: Box<s/(r/Node during a2) during a1>, m: s/T, n: r/U) -> ref/i32 during a1\n    s is owner or ref\n    r is uniq\n    return b.item@follow@follow.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func f<s/T, r/U>(x: s/(r/Node during a2) during a1, m: s/T, n: r/U) -> ref/i32 during a2\n    s is owner or ref\n    r is uniq\n    return x.weight@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    public void ReachedThroughPairMembersReject(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(Reached + source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Contains(code, Codes(c));
    }

    // PLAN G703 (SPEC 3.4.3, 3.5.3, 10.2; the Middle's C-219 condition 1): a let, an argument and an operand read through 17 and 18
    // nested qualifying pair layers, in an owner instance and in a ref instance of as many `@ref` steps.
    private static string DeepReads()
    {
        var source = new StringBuilder("func h(v: i32) -> i32 => v\n");
        foreach (var layers in new[] { 17, 18 })
        {
            source.Append($"func f{layers}<s/T>(x: {TypeDagScalingTest.PairLayers(layers, "i32")}, m: s/T) -> i32\n    s is value or valueborrow\n    let v: i32 = x\n    return v + h(x) + x\n");
        }

        source.Append("public func main()\n    let n: i32 = 7\n    let one: i32 = 1\n    let r1 = n@ref\n");
        for (var k = 2; k <= 18; k++)
        {
            source.Append($"    let r{k} = r{k - 1}@ref\n");
        }

        return source.Append("    let a = f17(n, one)\n    let b = f17(r17, one@ref)\n    let c = f18(n, one)\n    let d = f18(r18, one@ref)\n")
            .Append("    Console.writeLine(\"\\(a) \\(b) \\(c) \\(d)\")\n").ToString();
    }

    private static IEnumerable<DiagnosticCode> Codes(Kimi.Compiler.Compilation c)
        => c.Binding.Issues.Select(x => x.Code).Concat(c.Problems.Select(x => x.Code));
}
