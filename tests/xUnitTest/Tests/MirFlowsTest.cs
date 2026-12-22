// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>Where a Type's Origins stand and how a body's values carry them (SPEC 15.6.4, 15.3.5; PLAN G3008): <see cref="TyCtxt.Positions"/>,
/// the positions a part's stand for (<see cref="MirFlows.PartPositions"/>), each location's flows (<see cref="MirFlows.At"/>) and, in a Debug
/// build, that each flow is related (<see cref="MirOrigins"/>' Covered).</summary>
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
        "struct Kept<P>\n    P is Holds\n    public let item: P.Item\n    public init(item: P.Item) => self.item = item@move\n";

    // One program per form of the flows: a Field store, a constructor, an Enum Case, a fixed array and an Array of borrows, a Closure with a
    // capture, a call whose result borrows, a swap, an upcast through a generic base, a pair binder's Copy or Reborrow, an inlined default that
    // borrows an earlier argument, a chain through two regions, two Fixed Origins that a clause orders (no row; the premises prove it), and a `let`
    // Pattern binding and a for slot of a value whose variable reaches nothing (R7-M305).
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
        "    for t in [none()]\n        let r = t\n    return 0\n";

    // SPEC 15.6.4: the positions of a parameter's Type, in order, an exclusive one marked.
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
    public void ATypesPositionsAreItsOriginsInOrder(string parameter, string positions)
    {
        var (c, body) = Built(Declarations + $"func f<T, s/U>({parameter}) -> i32\n    s is ref or uniq\n    return 1\n", "f");
        Assert.Equal(positions, Positions(c.Types, body.Locals[1].Type));
    }

    // A Closure has its captures' positions, never its signature's (SPEC 15.6.4).
    [Fact]
    public void AClosuresPositionsAreItsCaptures()
    {
        var (c, body) = Built("func f(v: ref/i32 during a) -> i32\n    let g = func [v] (w: ref/i32) -> i32 => v@follow + w@follow\n    let n = 1\n    return g(n@ref)\n", "f");
        var closure = body.Locals.ToArray().First(static x => x.Type?.Kind == BoundTypeKind.Closure).Type;
        Assert.Equal("a", Positions(c.Types, closure));
    }

    // What each position of a part stands for in the whole: an argument's own position though two arguments name one Origin, every operand of a
    // meet, `static`, nothing behind a raw layer, and every position of an argument that a projection is normalized over.
    [Theory]
    [InlineData("v: Pair<ref/i32 during a, ref/i32 during a>", nameof(MirProjectionKind.Field), 1, "1")]
    [InlineData("v: (i32, ref/i32 during a, ref/i32 during a)", nameof(MirProjectionKind.Field), 2, "1")]
    [InlineData("v: ref/(ref/i32 during a, ref/i32 during a) during b", nameof(MirProjectionKind.Deref), 0, "1|2")]
    [InlineData("v: [2 of ref/i32 during a]", nameof(MirProjectionKind.ConstIndex), 0, "0")]
    [InlineData("v: Meet{x}", nameof(MirProjectionKind.Field), 0, "0 1")]
    [InlineData("v: Fixed", nameof(MirProjectionKind.Field), 0, "static")]
    [InlineData("v: raw/(ref/i32 during a)", nameof(MirProjectionKind.Deref), 0, "none")]
    [InlineData("v: Two<ref/i32 during a, ref/i32 during a>", nameof(MirProjectionKind.Downcast), 1, "1|0")]
    [InlineData("v: Leaf<ref/i32 during a, ref/i32 during a>", nameof(MirProjectionKind.Base), 1, "1")]
    [InlineData("v: Kept<View{x}>", nameof(MirProjectionKind.Field), 0, "0")]
    [InlineData("v: Pair<View{x}, Meet{y}>", nameof(MirProjectionKind.Field), 1, "1|2")]
    public void APartsPositionsStandForTheWholes(string parameter, string kind, int arg, string expected)
    {
        var step = Enum.Parse<MirProjectionKind>(kind);
        var (c, body) = Built(Declarations + $"func f({parameter}) -> i32 => 1\n", "f");
        var map = MirFlows.PartPositions(c.Types, body.Locals[1].Type!, step, arg);
        Assert.Equal(c.Types.Positions(body.ProjectedType(c.Types, body.Locals[1].Type, step, arg)).Length, map.Count);
        Assert.Equal(expected, string.Join("|", Enumerable.Range(0, map.Count).Select(i => Stands(map.Of(i)))));

        static string Stands(ReadOnlySpan<int> run)
            => run.IsEmpty ? "none" : string.Join(" ", run.ToArray().Select(static x => x == PositionMap.Static ? "static" : $"{x}"));
    }

    // Over every Place of every body of the golden programs and of Bodies: a part's position has the Origin of the one position it stands for, or
    // is a meet of the Origins of those it stands for; and in every view each value flow has one list of positions on both sides (Agree).
    [Fact]
    public void EveryPlaceAndFlowKeepsItsPositions()
    {
        var parts = 0;
        var kinds = new HashSet<MirFlowKind>();
        foreach (var c in MirDumpTest.Programs.Select(static x => MirDumpTest.Compile(x.Data)).Append(MirBuildTest.Compile(Bodies + Main)))
        {
            var cases = new MirCases(c.Types);
            var flows = new MirFlows(c.Types, cases);
            foreach (var body in c.BuildMir().Bodies.ToArray().Where(static x => x is { HasFinding: false, HasConstructionRecord: false }))
            {
                foreach (var place in body.Operands.ToArray().Where(static x => x.Kind != MirOperandKind.Const).Select(static x => x.Place)
                    .Concat(body.Statements.ToArray().SelectMany(static x => new[] { x.Place, x.Rvalue.Place })))
                {
                    for (var id = place.Projection; id != 0; id = body.Projections[id].Prefix)
                    {
                        var step = body.Projections[id];
                        parts += Part(c.Types, body.TypeOf(place with { Projection = step.Prefix }), step.Kind, step.Arg, body.TypeOf(place with { Projection = id }));
                    }
                }

                for (var view = 0L; view < MirCases.Count(body); view++)
                {
                    _ = cases.Select(body, view);
                    for (var b = 0; b < body.Blocks.Length; b++)
                    {
                        for (var i = 0; i <= body.Blocks[b].Count; i++)
                        {
                            foreach (var flow in flows.At(b, i))
                            {
                                kinds.Add(flow.Kind);
                                Assert.True(
                                    flow is { From: null } or { To: null } || flow.Base != 0 || ReferenceEquals(flow.From, BoundType.Never) || c.Types.Positions(flow.From).Length == c.Types.Positions(flow.To).Length,
                                    $"{body.Key} {b}.{i}: {flow}");
                            }
                        }
                    }
                }
            }
        }

        Assert.True(parts > 0);
        Assert.Equal(Enum.GetValues<MirFlowKind>(), kinds.Order());
    }

    // The flows of each form, as `From > To` positions; a call's parameters name the callee's own Origins.
    [Theory]
    [InlineData("up", "Value a > a, Value b > b, Value a > b")]
    [InlineData("widen", "Value static! > static! base 1")]
    [InlineData("call", "Call")]
    public void AFormsFlowsKeepTheirOrder(string name, string flows)
    {
        var (c, body) = Built(Bodies, name);
        var cases = new MirCases(c.Types);
        var reader = new MirFlows(c.Types, cases);
        _ = cases.Select(body, 0);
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

    // A body whose value is replaced by one of an unrelated Origin has a flow without a relation: into a local, and into an argument whose
    // Origin the call's result has. A Release build does not ask.
    [Theory]
    [InlineData("let t: ref/i32 during b = y")]
    [InlineData("let t: ref/i32 during b = keep(y)")]
    public void AFlowWithoutARelationIsABrokenContract(string statement)
    {
        var (c, body) = Built(
            "func keep(v: ref/i32 during k) -> ref/i32 during k => v\nfunc f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    " + statement + "\n    return t@follow\n",
            "f");
        var origins = new MirOrigins(c.Types, new MirCases(c.Types));
        origins.Judge(body, 1, new MirReport());
        foreach (ref readonly var operand in body.Operands)
        {
            if (operand is { Kind: not MirOperandKind.Const, Place: { Root: 2, Projection: 0 } })
            {
                Unsafe.AsRef(in operand) = operand with { Place = new(1) };
            }
        }

#if DEBUG
        var broken = Assert.Throws<InvalidOperationException>(() => origins.Judge(body, 1, new MirReport()));
        Assert.Contains("`a` (Parameter) outlives `b` (Parameter)", broken.Message, StringComparison.Ordinal);
#else
        origins.Judge(body, 1, new MirReport());
#endif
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
                        count += MirFlows.PartPositions(c.Types, body.TypeOf(statement.Place with { Projection = step.Prefix })!, step.Kind, step.Arg).Count;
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

    // One part's map against its Origins; 1 when the part has a position.
    private static int Part(TyCtxt types, BoundType? whole, MirProjectionKind step, int arg, BoundType? part)
    {
        if (whole is null || part is null)
        {
            return 0;
        }

        var map = MirFlows.PartPositions(types, whole, step, arg);
        var (of, own) = (types.Positions(whole).ToArray(), types.Positions(part).ToArray());
        Assert.True(map.Count == own.Length, $"{whole} {step} {arg}: {part}");
        for (var i = 0; i < own.Length; i++)
        {
            var run = map.Of(i).ToArray();
            var origins = run.Select(x => x == PositionMap.Static ? BoundOrigin.Static : of[x].Origin).ToArray();
            Assert.True(
                whole.IsPointer ? run.Length == 0 : own[i].Hidden is not null ? run.Any(x => x >= 0 && of[x].Hidden is not null)
                    : own[i].Origin is { Kind: OriginKind.Intersection } meet ? origins.Any(x => ReferenceEquals(x, meet)) || meet.Operands.All(x => origins.Contains(x))
                    : origins.Contains(own[i].Origin),
                $"{whole} {step} {arg}: {part} at {i} stands for {string.Join(" ", run)}");
        }

        return own.Length > 0 ? 1 : 0;
    }

    private static string Positions(TyCtxt types, BoundType? type)
        => string.Join(" ", types.Positions(type).ToArray().Select(static x => (x.Hidden is not null ? "hidden" : x.Origin?.Name ?? "-") + (x.Exclusive ? "!" : string.Empty)));

    private static (Compilation C, MirBody Body) Built(string source, string name)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        return (c, program.Bodies.ToArray().Single(x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == name));
    }
}
