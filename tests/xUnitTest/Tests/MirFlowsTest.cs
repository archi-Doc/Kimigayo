// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>Where a Type's Origins stand and how a body's values carry them (SPEC 15.6.4, 15.3.5; PLAN G3008): <see cref="TyCtxt.Positions"/>,
/// the positions a part's stand for (<see cref="MirFlows.PartPositions"/>), each location's flows (<see cref="MirFlows.At"/>), the positions of a
/// flow's two ends that stand at one place (<see cref="MirFlows.Pairs"/>) and, in a Debug build, that each flow is related (<see cref="MirOrigins"/>' Covered).</summary>
public sealed class MirFlowsTest
{
    private const string Main = "public func main() => ()\n";

    private const string Declarations =
        "struct Own<T>\n    public var p: raw/T\n    public init(p: raw/T) => self.p = p\n" +
        "struct Cell<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" +
        "struct Pair<T, U>\n    public let first: T\n    public let second: U\n    public init(first: T, second: U)\n" +
        "        self.first = first@move\n        self.second = second@move\n" +
        "struct Meet {m, n}\n    public let r: ref/i32 during (m and n)\n    public init(r: ref/i32 during (m and n)) => self.r = r\n" +
        "struct Fixed\n    public let r: ref/i32 during static\n    public init(r: ref/i32 during static) => self.r = r\n" +
        "enum Two<T, U>\n    One(T)\n    Both(U, T)\n" +
        "open struct Root<T>\n    public let item: T\n    public init(item: T) => self.item = item@move\n" +
        "open struct Leaf<T, U>: Root<U>\n    public let own: T\n    public init(own: T, item: U): base(item@move) => self.own = own@move\n" +
        "contract Holds\n    associate Item\n" +
        "struct View {v}\n    Self is Holds\n    associate Holds.Item is ref/i32 during v\n    public let r: ref/i32 during v\n" +
        "    public init(r: ref/i32 during v) => self.r = r\n" +
        "struct Kept<P>\n    P is Holds\n    public let item: P.Item\n    public init(item: P.Item) => self.item = item@move\n" +
        "struct Taker {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
        "struct Flip<T>\n    public let call: (T) -> i32\n    public init(call: (T) -> i32) => self.call = call@move\n" +
        "contract Sized\n    func size(self: ref/Self) -> i32\n" +
        "struct Cup<s2/U>\n    public let item: s2/U\n    public init(item: s2/U) => self.item = item@move\n" +
        "enum Slot<s2/U> {c}\n    s2 is owner or ref\n    Both(s2/U during c, ref/i32 during c)\n";

    // One program per form of the flows: a Field store, a constructor, an Enum Case, a fixed array and an Array of borrows, a Closure with a
    // capture, a call whose result borrows, a swap, an upcast through a generic base, a pair binder's Copy or Reborrow, an inlined default that
    // borrows an earlier argument, a chain through two regions, two Fixed Origins that a clause orders (no row; the premises prove it), a `let`
    // Pattern binding and a for slot of a value whose variable reaches nothing (R7-M305), calls of a Closure that a Closure returned and in a
    // Closure's body, a pair layer with an owner case, one in an Enum's pair slot, two whose targets premises make, a call that borrows its Closure by case, a
    // Field whose Type a premise gives, a contravariant result, a function item called in its own body, an annotation's Origin with a bound of one case alone,
    // and calls of a Closure that keeps its argument in a captured binding: one that a maker gives
    // (PLAN G2664), one whose literal the body has, the same in a Closure's body, whose atoms are the Closure Type's Origin arguments, and one
    // whose maker gives it an Origin that each call solves.
    private const string Bodies = Declarations +
        "func pick(x: ref/i32 during s, y: ref/i32) -> ref/i32 during s => x\n" +
        "func up(v: ref/i32 during a, w: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return v\n" +
        "func build(v: ref/i32 during a, w: ref/i32 during b) -> i32\n    var p = Pair.init(v, second: w)\n    let t = (v, w)\n    let f = [v, v]\n" +
        "    let e: Two<ref/i32 during a, ref/i32 during b> = .Both(w, v)\n    let c = func [v] () -> i32 => v@follow\n" +
        "    var l = pick(v, y: w)\n    var m = v\n    Kimi.Intrinsics.swap(l@uniq, m@uniq)\n    let x = l\n    let y = x\n    return y@follow + c()\n" +
        "func widen(o: obj/Leaf<i32, ref/i32 during static>) -> obj/Root<ref/i32 during static> => o@move@obj/Root<ref/i32 during static>\n" +
        "func same<s/T>(v: s/T) -> s/T\n    s is ref or uniq\n    return v\n" +
        "func least(x: ref/i32, y: ref/i32 during x = x) -> i32 => y@follow\n" +
        "func call(v: ref/i32) -> i32 => least(v)\n" +
        "func again(v: ref/i32 during a, n: i32) -> ref/i32 during a\n    let local = 1\n    let k = again(local@ref, n: n)\n    return v\n" +
        "func none() -> Option<ref/i32 during q> => .None\nfunc held(b: bool) -> i32\n    match none()\n        .Some(let t) if b\n            let r = t\n        _ => ()\n" +
        "    for t in [none()]\n        let r = t\n    return 0\n" +
        "func made(p: ref/i32 during x) -> ref/i32 during x\n    let make = func (a: ref/i32)\n        var r = a\n        return func [r] () => r\n" +
        "    let g = make(p)\n    return g()\n" +
        "func fits(v: ref/i32 during a, w: ref/i32 during static) -> i32\n    let h: (ref/i32 during a) -> i32 = func [w] (x: ref/i32 during a) -> i32 => w@follow + x@follow\n    return h(v)\n" +
        "func shown<s/T>(v: s/T) -> i32\n    s is owner or ref\n    T is Sized\n    return v.size()\n" +
        "func second<C>(k: Kept<C>, x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during b\n    C is Holds\n" +
        "    C.Item is (ref/i32 during a, ref/i32 during b)\n    return k.item.1\n" +
        "func turn(t: Taker{x}) -> Taker{r}\n    origin r.s outlives x.s\n    return t@move\nfunc turned(t: Taker{x}) -> i32\n    let u = turn(t@move)\n    return 0\n" +
        "func itself(y: ref/i32 during k, z: ref/i32 during j) -> ref/i32 during k\n    let g = itself\n    let p: ref/i32 during j = g(z, z)\n    return y\n" +
        "func read<s3/W>(w: ref/Slot<s3/W>{v}) -> ref/i32 during v.c\n    s3 is owner or ref\n    return $abort(\"no\")\n" +
        "func slot<s/T>(p: ref/i32, z: s/i32 during m) -> i32\n    s is owner or ref\n    let w = Slot<s/i32>.Both(z@move, p)\n" +
        "    let t = read<s/i32>(w@ref)\n    return t@follow\n" +
        "func premised<s/T, t/U, V>(v: s/T during b, w: t/U, x: ref/i32 during a) -> i32\n    s is owner or ref\n    t is owner or uniq\n    T is ref/V during a\n    U is Pair<ref/i32 during a, i32>\n" +
        "    var own = (w@move, 1)\n    let q = own.0@follow@ref\n    let n = q.first@follow\n    own.0@follow = Pair.init(x, second: n)\n" +
        "    let c = Cup.init(v)\n    let l = c.item\n    return n\n" +
        "func nested() -> i32\n    var x: i32 = 1\n    var r = x@uniq\n    var inner = func [r] () => r\n    var outer = func [inner@uniq] () => inner@follow()\n" +
        "    let a = outer()\n    a@follow = 2\n    return 0\n" +
        "func taken<s/T>(value: s/T) -> i32\n    s is owner or uniq\n    T is Copy\n    var h = func [value] () -> ()\n        let local = value\n        _ = local\n" +
        "    h()\n    return 0\n" +
        "func cased<s/T>(w: ref/i32 during p, z: s/i32 during a) -> i32\n    s is owner or ref\n" +
        "    let b: (Option<View{y}>, ref/i32 during y.v, Option<s/i32 during y.v>) = (.None, w, .Some(z))\n    return 0\n" +
        "func view() -> View during q => view()\n" +
        "func given(n: i32) -> i32\n    let s = n@ref\n    let make = func [s] ()\n        var t = view()\n        var last: Option<ref/i32 during (t.v and s)> = .None\n" +
        "        return func [var last] (w: ref/i32 during (t.v and s)) -> Option<ref/i32 during (t.v and s)>\n" + Keeps + "    var c = make()\n    _ = c(s)\n    return 0\n" +
        "func written(n: i32) -> i32\n    let s = n@ref\n    var t = view()\n    var last: Option<ref/i32 during (t.v and s)> = .None\n" +
        "    var c = func [var last] (w: ref/i32 during (t.v and s)) -> Option<ref/i32 during (t.v and s)>\n" + "        let old = last\n        last = .Some(w)\n        return old\n    _ = c(s)\n    return 0\n" +
        "func within(n: i32) -> i32\n    let run = func [n] () -> i32\n        let s = n@ref\n        var t = view()\n        var last: Option<ref/i32 during (t.v and s)> = .None\n" +
        "        var c = func [var last] (w: ref/i32 during (t.v and s)) -> Option<ref/i32 during (t.v and s)>\n" + Keeps + "        _ = c(s)\n        return 0\n    return run()\n" +
        "func solved(n: i32) -> i32\n    let make = func (p: ref/i32)\n        var t = view()\n        var last: Option<ref/i32 during (t.v and p)> = .Some(p)\n" +
        "        return func [last] () -> Option<ref/i32 during (t.v and p)> => last\n    var c = make(n@ref)\n    _ = c()\n    return 0\n";

    private const string Keeps = "            let old = last\n            last = .Some(w)\n            return old\n";

    // SPEC 15.6.4, 15.3.5: the positions of a parameter's Type, in order, an exclusive one marked `!` and a contravariant one `~`. Two places of one Origin,
    // or of one abstract part, at one variance and below as many exclusive layers (none, one, more) are one position, at any depth,
    // marked `*` where it is exclusive (Many): also where the places joined before the exclusive layer.
    [Theory]
    [InlineData("v: i32", "")]
    [InlineData("v: raw/(ref/i32 during a)", "")]
    [InlineData("v: (ref/i32 during a) -> i32, w: ref/i32 during a", "")]
    [InlineData("v: ref/i32 during a", "a")]
    [InlineData("v: (ref/i32 during a, uniq/Array<ref/i32 during b> during c)", "a c b!")]
    [InlineData("v: Array<ref/i32 during a>", "a")]
    [InlineData("v: Own<ref/i32 during a>", "a!")]
    [InlineData("v: Cell<ref/i32 during a>", "a")]
    [InlineData("v: obj/Cell<ref/i32 during a>", "a!")]
    [InlineData("v: ref/obj/Cell<ref/i32 during a> during b", "b a!")]
    [InlineData("v: T", "hidden!")]
    [InlineData("v: ref/T during a", "a hidden!")]
    [InlineData("v: s/U during a", "a hidden!")]
    [InlineData("v: Taker{a}", "Input~")]
    [InlineData("v: ref/Taker{a} during b", "b Input~")]
    [InlineData("v: uniq/Taker{a} during b", "b Input!")]
    [InlineData("v: Flip<ref/i32 during a>", "a~")]
    [InlineData("v: Flip<Taker{a}>", "Input")]
    [InlineData("v: (ref/i32 during a, Option<(ref/i32 during b, ref/i32 during a)>)", "a b")]
    [InlineData("v: ref/(ref/i32 during a, ref/i32 during a) during a", "a a")]
    [InlineData("v: uniq/(ref/i32 during a, ref/i32 during a) during b", "b a!*")]
    [InlineData("v: (ref/i32 during a, uniq/(ref/i32 during a) during b)", "a b a!")]
    [InlineData("v: (ref/i32 during a, Flip<ref/i32 during a>)", "a a~")]
    [InlineData("v: (T, ref/T during a)", "hidden! a hidden!")]
    [InlineData("v: (T, uniq/T during a)", "hidden! a hidden!")]
    [InlineData("v: (uniq/T during a, uniq/(uniq/T during a) during b)", "a hidden! b a! hidden!")]
    [InlineData("v: (obj/Cell<ref/i32 during a>, uniq/Cell<ref/i32 during a> during b)", "a! b a!")]
    [InlineData("v: uniq/(uniq/T during a, uniq/(uniq/T during a) during a) during b", "b a!* hidden!* a!")]
    [InlineData("v: (uniq/(ref/i32 during a) during b, uniq/(ref/i32 during a) during c)", "b a!* c")]
    [InlineData("v: uniq/(T, T) during a", "a hidden!*")]
    public void ATypesPositionsAreItsOriginsInOrder(string parameter, string positions)
    {
        var (c, body) = Built(Declarations + $"func f<T, s/U>({parameter}) -> i32\n    s is ref or uniq\n    return 1\n", "f");
        Assert.Equal(positions, Positions(c.Types, body.Locals[1].Type));
    }

    // A Closure has its captures' positions as its Type states them, the captured Origins at the literal and a local's own regions in the local,
    // never its signature's (SPEC 15.6.4).
    [Fact]
    public void AClosuresPositionsAreItsCaptures()
    {
        var (c, body) = Built("func f(v: ref/i32 during a) -> i32\n    let g = func [v] (w: ref/i32) -> i32 => v@follow + w@follow\n    let n = 1\n    return g(n@ref)\n", "f");
        var literal = body.Statements.ToArray().First(static x => x.Rvalue is { Kind: MirRvalueKind.Aggregate, Op: (int)MirAggregateKind.Closure }).Rvalue.Type;
        Assert.Equal("a", Positions(c.Types, literal));
        var local = body.Locals.ToArray().First(static x => x.Type?.Kind == BoundTypeKind.Closure).Type!;
        Assert.Same(local.Components[0].Origin, Assert.Single(c.Types.Positions(local).ToArray()).Origin);
    }

    // SPEC 8.1.2, 8.15.2: an Enum's pair slot keeps its layer in every case, whose own Origin only the binder's borrow case has.
    [Fact]
    public void APairSlotsOriginIsThereInItsBorrowCase()
    {
        var (c, body) = Built(Declarations + "func f<s/T>(v: Slot<s/i32 during a>{x}) -> i32\n    s is owner or ref\n    return 1\n", "f");
        var cases = new MirCases(c.Types);
        for (var view = 0; view < 2; view++)
        {
            _ = cases.Select(body, view);
            Assert.Equal([true, view == 1], c.Types.Positions(cases.KnownTypeOf(new MirPlace(1))).ToArray().Select(x => cases.Has(x)));
        }
    }

    // What each position of a part stands for in the whole: an argument's own position, the one of two arguments that name one Origin, every operand of
    // a meet, `static`, nothing behind a raw layer, and every position of an argument that a projection is normalized over.
    [Theory]
    [InlineData("v: Pair<ref/i32 during a, ref/i32 during b>", nameof(MirProjectionKind.Field), 1, "1")]
    [InlineData("v: Pair<ref/i32 during a, ref/i32 during a>", nameof(MirProjectionKind.Field), 1, "0")]
    [InlineData("v: Pair<uniq/(ref/i32 during a) during a, uniq/(ref/i32 during a) during b>", nameof(MirProjectionKind.Field), 1, "2|1")]
    [InlineData("v: (i32, ref/i32 during a, ref/i32 during b)", nameof(MirProjectionKind.Field), 2, "1")]
    [InlineData("v: (ref/i32 during a, (ref/i32 during b, ref/i32 during a))", nameof(MirProjectionKind.Field), 1, "1|0")]
    [InlineData("v: ref/(ref/i32 during a, ref/i32 during c) during b", nameof(MirProjectionKind.Deref), 0, "1|2")]
    [InlineData("v: [2 of ref/i32 during a]", nameof(MirProjectionKind.ConstIndex), 0, "0")]
    [InlineData("v: Meet{x}", nameof(MirProjectionKind.Field), 0, "0 1")]
    [InlineData("v: Fixed", nameof(MirProjectionKind.Field), 0, "static")]
    [InlineData("v: raw/(ref/i32 during a)", nameof(MirProjectionKind.Deref), 0, "none")]
    [InlineData("v: Two<ref/i32 during a, ref/i32 during b>", nameof(MirProjectionKind.Downcast), 1, "1|0")]
    [InlineData("v: Two<ref/i32 during a, ref/i32 during a>", nameof(MirProjectionKind.Downcast), 1, "0")]
    [InlineData("v: Leaf<ref/i32 during a, ref/i32 during b>", nameof(MirProjectionKind.Base), 1, "1")]
    [InlineData("v: Kept<View{x}>", nameof(MirProjectionKind.Field), 0, "0")]
    [InlineData("v: Pair<View{x}, Meet{y}>", nameof(MirProjectionKind.Field), 1, "1|2")]
    public void APartsPositionsStandForTheWholes(string parameter, string kind, int arg, string expected)
    {
        var step = Enum.Parse<MirProjectionKind>(kind);
        var (c, body) = Built(Declarations + $"func f({parameter}) -> i32 => 1\n", "f");
        var map = new MirFlows(c.Types, new MirCases(c.Types)).PartPositions(body.Locals[1].Type!, step, arg, body.ProjectedType(c.Types, body.Locals[1].Type, step, arg)!);
        Assert.Equal(expected, string.Join("|", Enumerable.Range(0, map.Count).Select(i => Stands(map.Of(i)))));

        static string Stands(ReadOnlySpan<int> run)
            => run.IsEmpty ? "none" : string.Join(" ", run.ToArray().Select(static x => x == PositionMap.Static ? "static" : $"{x}"));
    }

    // Over every Place of every body of the golden programs and of Bodies, in every view: a part's position has the Origin of the one position it
    // stands for, is a meet of the Origins of those it stands for, or stands for a hidden one (a premise's part); and each position of either end of a
    // value flow is at one place with one of the other, a borrow's behind its reference's own layer. The programs have every kind of statement, rvalue and
    // terminator that a body without a record has: an Opaque value's record rejects its program.
    [Fact]
    public void EveryPlaceAndFlowKeepsItsPositions()
    {
        var parts = 0;
        var pairs = new List<PositionPair>();
        var kinds = new HashSet<MirFlowKind>();
        var (statements, rvalues, terminators) = (new HashSet<MirStatementKind>(), new HashSet<MirRvalueKind> { MirRvalueKind.Opaque }, new HashSet<MirTerminatorKind>());
        foreach (var c in MirDumpTest.Programs.Select(static x => MirDumpTest.Compile(x.Data)).Append(MirBuildTest.Compile(Bodies + Main)))
        {
            var cases = new MirCases(c.Types);
            var flows = new MirFlows(c.Types, cases);
            foreach (var body in c.BuildMir().Bodies.ToArray().Where(static x => x is { HasFinding: false, HasConstructionRecord: false }))
            {
                statements.UnionWith(body.Statements.ToArray().Select(static x => x.Kind));
                rvalues.UnionWith(body.Statements.ToArray().Where(static x => x.Kind == MirStatementKind.Assign).Select(static x => x.Rvalue.Kind));
                terminators.UnionWith(body.Blocks.ToArray().Select(static x => x.Terminator.Kind));
                for (var view = 0L; view < MirCases.Count(body); view++)
                {
                    _ = cases.Select(body, view);
                    foreach (var place in body.Operands.ToArray().Where(static x => x.Kind != MirOperandKind.Const).Select(static x => x.Place)
                        .Concat(body.Statements.ToArray().SelectMany(static x => new[] { x.Place, x.Rvalue.Place })))
                    {
                        for (var id = place.Projection; id != 0; id = body.Projections[id].Prefix)
                        {
                            var step = body.Projections[id];
                            parts += Part(flows, c.Types, cases.KnownTypeOf(place with { Projection = step.Prefix }), step.Kind, step.Arg, cases.KnownTypeOf(place with { Projection = id }));
                        }
                    }

                    for (var b = 0; b < body.Blocks.Length; b++)
                    {
                        for (var i = 0; i <= body.Blocks[b].Count; i++)
                        {
                            foreach (var flow in flows.At(b, i))
                            {
                                kinds.Add(flow.Kind);
                                if (flow is { Kind: not MirFlowKind.Fit, From: not null, To: not null } && !ReferenceEquals(flow.From, BoundType.Never))
                                {
                                    Assert.True(flows.Pairs(flow, pairs), $"{body.Key} {b}.{i}: {flow}");
                                    var given = flow.Base == 0 ? Enumerable.Range(0, c.Types.Positions(flow.From).Length) : [];
                                    var taken = flow.Kind == MirFlowKind.Borrow ? Component(c.Types, flow.To, 0) : Enumerable.Range(0, c.Types.Positions(flow.To).Length);
                                    Assert.Empty(given.Except(pairs.Select(static x => x.Given)));
                                    Assert.Equal(taken.Order(), pairs.Select(static x => x.Taken).Distinct().Order());
                                }
                            }
                        }
                    }
                }
            }
        }

        Assert.True(parts > 0);
        Assert.Equal(Enum.GetValues<MirFlowKind>(), kinds.Order());
        Assert.Equal(Enum.GetValues<MirStatementKind>(), statements.Order());
        Assert.Equal(Enum.GetValues<MirRvalueKind>(), rvalues.Order());
        Assert.Equal(Enum.GetValues<MirTerminatorKind>(), terminators.Order());
    }

    // An Origin that a Field names and Binding left unbound stands for no position: the declaration has its record.
    [Fact]
    public void AFieldsUnboundOriginStandsForNoPosition()
    {
        var c = MirBuildTest.Compile(RetentionTest.Fielded.Replace("MISSING", "C{x}\n        origin x.s == zz", StringComparison.Ordinal) + Main);
        Assert.False(c.Binding.Result.IsComplete);
        var type = c.Binding.SelfType(c.Kotonoha.RootKoto.NestedContainers.Single(static x => x.Name == "D").SymbolOf()!);
        var map = c.Types.StoredPositions(type, Binding.OwnPart.Field, 0, AdtDef.FieldType(c.Types, type, 0)!, []);
        Assert.Equal(1, map.Count);
        Assert.True(map.Of(0).IsEmpty);
    }

    // A `let` local opens a part that it holds twice once and a reassignable one at each place, so the flow between them gives one position to four, and
    // the one into a parameter with one Origin four to one: each with each, in both directions, none left out, below an exclusive layer too.
    [Theory]
    [InlineData("var y = x1", "0>0 0>1 0>2 0>3")]
    [InlineData("var y = x1\n    y = x1", "0>0 0>1 0>2 0>3")]
    [InlineData("var y = x1\n    _ = four(y)", "0>0 1>0 2>0 3>0")]
    [InlineData("var y = x1\n    _ = behind(y@uniq)", "0>0 1>1 2>1 3>1 4>1")]
    public void AFlowGivesEachPositionToEachAtItsPlace(string statements, string expected)
    {
        var (c, body) = Built(
            "func four(t: ((ref/i32 during a, ref/i32 during a), (ref/i32 during a, ref/i32 during a))) -> i32 => 0\n" +
            "func behind(t: uniq/((ref/i32 during a, ref/i32 during a), (ref/i32 during a, ref/i32 during a))) -> i32 => 0\n" +
            $"func f(s: ref/i32) -> i32\n    let x0 = (s, s)\n    let x1 = (x0, x0)\n    {statements}\n    return 0\n",
            "f");
        var cases = new MirCases(c.Types);
        _ = cases.Select(body, 0);
        var flows = new MirFlows(c.Types, cases);
        var pairs = new List<PositionPair>();
        var found = new List<string>();
        for (var b = 0; b < body.Blocks.Length; b++)
        {
            for (var i = 0; i <= body.Blocks[b].Count; i++)
            {
                foreach (var flow in flows.At(b, i))
                {
                    if (flow is { Kind: MirFlowKind.Value, From: not null, To: not null })
                    {
                        Assert.True(flows.Pairs(flow, pairs));
                        found.Add(string.Join(" ", pairs.Select(static x => $"{x.Given}>{x.Taken}")));
                    }
                }
            }
        }

        Assert.Contains(found, x => x.EndsWith(expected, StringComparison.Ordinal));
    }

    // The flows of each form, as `From > To` positions; a call's parameters name the callee's own Origins: a function's, also in its own body, an
    // item's and a Closure's. A pair binder's Reborrow (the last view) borrows the reference's referent and then moves its value, as a written
    // Borrow does. A Closure taken as a Function Type leaves its capture's position behind; the call
    // borrows that value, keeps the reference while its arguments are evaluated and gives it to the callee.
    [Theory]
    [InlineData("up", "Value a > a, Value b > b, Value a > b")]
    [InlineData("widen", "Value static! > static! base 1")]
    [InlineData("call", "Call")]
    [InlineData("again", "Value Projection > Projection, Call, Value Projection > Inference")]
    [InlineData("itself", "Value - > -, Value j > k, Value j > j, Call, Value k > j")]
    [InlineData("made", "Borrow x > - x, Value - x > - x, Value - x > Projection Inference, Call, Value Inference > x")]
    [InlineData("same", "Borrow hidden! > s hidden!, Value s hidden! > s hidden!")]
    [InlineData("fits", "Value static > static, Value static > static, Fit static > , Borrow  > -, Value - > -, Value - > -, Value a > a, Call")]
    public void AFormsFlowsKeepTheirOrder(string name, string flows)
    {
        var (c, body) = Built(Bodies, name);
        var cases = new MirCases(c.Types);
        var reader = new MirFlows(c.Types, cases);
        _ = cases.Select(body, MirCases.Count(body) - 1);
        var found = new List<string>();
        for (var b = 0; b < body.Blocks.Length; b++)
        {
            for (var i = 0; i <= body.Blocks[b].Count; i++)
            {
                foreach (var flow in reader.At(b, i))
                {
                    var (from, to) = (Positions(c.Types, flow.From), Positions(c.Types, flow.To));
                    if (flow.Kind == MirFlowKind.Call)
                    {
                        found.Add("Call");
                    }
                    else if (from.Length + to.Length > 0)
                    {
                        found.Add($"{flow.Kind} {from} > {to}{(flow.Base == 0 ? string.Empty : $" base {flow.Base}")}");
                    }
                }
            }
        }

        Assert.Contains(flows, string.Join(", ", found), StringComparison.Ordinal);
    }

    // SPEC 15.3.7, 15.6.5: every flow of Bodies is related, by a row, a chain, a value per Semantics case or the premises: a Debug build's
    // Covered does not throw while the program is analyzed.
    [Fact]
    public void EveryFlowOfAValidProgramIsRelated()
    {
        var c = MirBuildTest.Compile(Bodies + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.DoesNotContain(c.BuildMir().Problems.All.ToArray(), static x => x.Subject.Module == 0);
    }

    // A body whose value `y` is replaced by `x`, one of an unrelated Origin, has a flow without a relation: into a local, into an argument whose
    // Origin the call's result has, into a Case whose Origin the annotation omits, a region of the local, also where that Origin has another bound in
    // the same case, and, where the clause gives the first direction, the second one of an invariant position and of an exclusive borrow's referent;
    // into a pair layer, whose Origin only a later view of its class has; from one of two places whose taker has one Origin; by one of another shape,
    // also at an upcast's base (an object's Type has `static` alone), lists of two lengths. A Release build does not ask.
    [Theory]
    [InlineData("x: ref/i32 during a, y: ref/i32 during b", "let t: ref/i32 during b = y", "`a` (Parameter) outlives `b` (Parameter)")]
    [InlineData("x: ref/i32 during a, y: ref/i32 during b", "let t: ref/i32 during b = keep(y)", "`a` (Parameter) outlives `b` (Parameter)")]
    [InlineData("x: ref/i32 during a, y: ref/i32 during b", "let t: (Option<View{q}>, Option<ref/i32 during q.v>) = (.None, .Some(y))", "`a` (Parameter) outlives `Inference` (Inference)")]
    [InlineData("w: ref/i32 during p, x: s/i32 during c, y: s/i32 during a", "let t: (Option<View{q}>, ref/i32 during q.v, Option<s/i32 during q.v>) = (.None, w, .Some(y))", "`c` (Parameter) outlives `Inference` (Inference)")]
    [InlineData("x: s/i32 during a, y: s/i32 during b", "let t: s/i32 during b = y", "`a` (Parameter) outlives `b` (Parameter)")]
    [InlineData("x: (ref/i32 during b, ref/i32 during a), y: (ref/i32 during b, ref/i32 during b)", "let t: (ref/i32 during b, ref/i32 during b) = y", "`a` (Parameter) outlives `b` (Parameter)")]
    [InlineData("x: Own<ref/i32 during a>, y: Own<ref/i32 during b>", "origin a outlives b\n    let t: Own<ref/i32 during b> = y@move", "`b` (Parameter) outlives `a` (Parameter)")]
    [InlineData("p: ref/i32 during a, q: ref/i32 during b", "origin a outlives b\n    var x: ref/i32 during a = p\n    var y: ref/i32 during b = q\n    let t = y@uniq", "outlives `a` (Parameter)")]
    [InlineData("x: obj/Leaf<i32, i32>, y: obj/Leaf<i32, ref/i32 during static>", "let t = y@move@obj/Root<ref/i32 during static>", "positions")]
    [InlineData("x: i32, y: ref/i32 during b", "let t: ref/i32 during b = y", "gives 0 positions")]
    public void AFlowWithoutARelationIsABrokenContract(string parameters, string statements, string message)
    {
        var (c, body) = Built(Declarations + $"func keep(v: ref/i32 during k) -> ref/i32 during k => v\nfunc f<s/T>({parameters}) -> i32\n    s is owner or ref\n    {statements}\n    return 0\n", "f");
        AssertBroken(c, body, "y", "x", message);
    }

    // A Closure's body in a local's initializer is asked too, at the two Origins that the local's region has as its bounds in the same case.
    [Fact]
    public void AClosuresBodyInAnInitializerIsAsked()
    {
        var c = MirBuildTest.Compile(Declarations + "func f<s/T>(w: ref/i32 during p, x: s/i32 during a, y: s/i32 during p) -> i32\n    s is owner or ref\n" +
            "    let t: (Option<View{q}>, ref/i32 during q.v, Option<s/i32 during q.v>, i32) = (.None, w, .Some(x), (func [x, y] () -> i32\n" +
            "        let long = x\n        let short = y\n        let u: Option<s/i32 during p> = .Some(short)\n        return 0\n    )())\n    return 0\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        AssertBroken(c, c.BuildMir().Bodies.ToArray().Single(static x => x.Key.Kind == MirBodyKind.Closure), "short", "long", "outlives `p` (Parameter)");
    }

    // SPEC 15.8.2, 15.6.5: a captured binding stands at the Origin that the signature reads there, also where a `let` local of the Closure names it by the
    // region that a nested body supplied (PLAN G3045), beside the argument that the body stores it in: nothing is asked for in the program as written, and
    // an argument of an unrelated Origin is, which nothing but the captured binding stands with.
    [Fact]
    public void AnArgumentIsAskedWithACapturedBindingAtTheSignaturesOrigin()
    {
        var (c, body) = Built(
            Declarations + "func f(b: ref/i32, o: ref/i32, u: ref/i32 during j) -> i32\n    origin b outlives o\n    let make = func [o, b] ()\n" +
                "        var hh: Option<View{h}> = .None\n        var cc: Option<View{c}> = .None\n        let e0: Option<ref/(ref/i32 during c.v) during b> = .None\n" +
                "        let e: Option<ref/(ref/i32 during c.v) during (h.v and o)> = .None\n" +
                "        return func [e] (z: ref/i32 during b, s: uniq/(ref/i32 during (h.v and o))) => s@follow = z\n" +
                "    let g = make@move()\n    var y: ref/i32 = o\n    var x: ref/i32 = u\n    g(b, y@uniq)\n    return y@follow + x@follow\n",
            "f");
        AssertBroken(c, body, "y", "x", "outlives");
    }

    // Warm: the positions, their maps and a body's flows are read from storage the first pass formed.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPositionsAndFlowsAllocateNothing()
    {
        var c = MirBuildTest.Compile(Bodies + Main);
        var bodies = c.BuildMir().Bodies.ToArray();
        var cases = new MirCases(c.Types);
        var flows = new MirFlows(c.Types, cases);
        var count = 0;
        void Run()
        {
            count = 0;
            foreach (var body in bodies)
            {
                _ = cases.Select(body, 0);
                foreach (var statement in body.Statements)
                {
                    for (var id = statement.Place.Projection; id != 0; id = body.Projections[id].Prefix)
                    {
                        var step = body.Projections[id];
                        count += flows.PartPositions(cases.TypeOf(statement.Place with { Projection = step.Prefix }), step.Kind, step.Arg, cases.TypeOf(statement.Place with { Projection = id })).Count;
                    }
                }

                for (var b = 0; b < body.Blocks.Length; b++)
                {
                    for (var i = 0; i <= body.Blocks[b].Count; i++)
                    {
                        foreach (ref readonly var flow in flows.At(b, i))
                        {
                            count += c.Types.Positions(flow.From).Length + c.Types.Positions(flow.To).Length;
                        }
                    }
                }
            }
        }

        Run();
        Assert.True(count > 0);
        Assert.Equal(0, AllocationMeasurement.Measure(Run));
    }

    // In a Debug build, Covered over all views of `body` throws `message` once the value `from` is `to`, and not before.
    private static void AssertBroken(Compilation c, MirBody body, string from, string to, string message)
    {
        var origins = new MirOrigins(c.Types, new MirCases(c.Types));
        origins.Judge(body, MirCases.Count(body));
        origins.Covered();
        var (x, y) = (Named(to), Named(from));
        foreach (ref readonly var operand in body.Operands)
        {
            if (operand.Kind != MirOperandKind.Const && operand.Place == y)
            {
                Unsafe.AsRef(in operand) = operand with { Place = x };
            }
        }

        foreach (ref readonly var statement in body.Statements)
        {
            if (statement.Rvalue.Kind == MirRvalueKind.Ref && statement.Rvalue.Place == y)
            {
                Unsafe.AsRef(in statement) = statement with { Rvalue = statement.Rvalue with { Place = x } };
            }
        }

        origins.Judge(body, MirCases.Count(body));
#if DEBUG
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => origins.Covered()).Message, StringComparison.Ordinal);
#else
        origins.Covered();
        Assert.NotEmpty(message);
#endif

        MirPlace Named(string name) => new(body.Locals.ToArray().ToList().FindIndex(x => x.Name == name));
    }

    // One part's map against its Origins; 1 when the part has a position.
    private static int Part(MirFlows flows, TyCtxt types, BoundType? whole, MirProjectionKind step, int arg, BoundType? part)
    {
        if (whole is null || part is null)
        {
            return 0;
        }

        var map = flows.PartPositions(whole, step, arg, part);
        var (of, own) = (types.Positions(whole).ToArray(), types.Positions(part).ToArray());
        for (var i = 0; i < own.Length; i++)
        {
            var run = map.Of(i).ToArray();
            var origins = run.Select(x => x == PositionMap.Static ? BoundOrigin.Static : of[x].Origin).ToArray();
            Assert.True(
                whole.IsPointer ? run.Length == 0 : run.Any(x => x >= 0 && of[x].Hidden is not null) || (own[i].Origin is { } origin &&
                    (origins.Contains(origin) || (origin.Kind == OriginKind.Intersection && origin.Operands.All(x => origins.Contains(x))))),
                $"{whole} {step} {arg}: {part} at {i} stands for {string.Join(" ", run)}");
        }

        return own.Length > 0 ? 1 : 0;
    }

    // The positions of the whole that those of its component stand for.
    private static IEnumerable<int> Component(TyCtxt types, BoundType whole, int index)
    {
        var map = types.ComponentPositions(whole, index);
        return [.. Enumerable.Range(0, map.Count).Select(i => map.Of(i)[0])];
    }

    private static string Positions(TyCtxt types, BoundType? type)
        => string.Join(" ", types.Positions(type).ToArray().Select(static x => (x.Hidden is not null ? "hidden" : x.Origin?.Name ?? "-") + (x.Many ? "!*" : x.Exclusive ? "!" : x.Variance == OriginVariance.Contravariant ? "~" : string.Empty)));

    private static (Compilation C, MirBody Body) Built(string source, string name)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        return (c, program.Bodies.ToArray().Single(x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == name));
    }
}
