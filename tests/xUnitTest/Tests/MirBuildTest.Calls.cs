// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>The calls of the MIR build: reservations of exclusive inputs, evaluation order and operand reads, the temporaries' destruction in
/// reverse creation order, pair acquisitions, diverging arguments and Value callees.</summary>
public sealed partial class MirBuildTest
{
    // Values with a destructor, their calls, method, getter, constructor and Contract operator (SPEC 3.6's temporaries).
    private const string Temporaries = """
        struct Noisy
            public let name: i32
            public computed twin: Noisy
                get() => Noisy.init(2)
            public init(name: i32) => self.name = name
            public func make(self, n: i32) -> Noisy => Noisy.init(n)
            public func bump(self: uniq/Self, other: ref/Noisy) -> Noisy => Noisy.init(4)
            drop => ()
        struct Echo
            public let n: i32
            public init(a: ref/Noisy) => self.n = a.name
            drop => ()
        struct Num
            Self is Addable<Num>
            associate Addable<Num>.Output is Num
            public let v: i32
            public init(v: i32) => self.v = v
            public func added(self: ref/Self, right: ref/Num) -> Num => Num.init(4)
            drop => ()
        func pass(a: ref/Noisy) -> Noisy => Noisy.init(2)
        func show(a: ref/Noisy) => ()
        func see(e: ref/Echo) => ()
        func sum(n: ref/Num) => ()
        func pair(t: ref/(Noisy, i32)) => ()
        func two(a: ref/Noisy, b: i32) => ()
        func both(a: Noisy, b: i32, c: i32 = 0) => ()
        func noisies(a: ref/Noisy) -> Array<Noisy> => [Noisy.init(2)]
        func keys(d: ref/Dictionary<i32, Noisy>) => ()

        """;

    // Owners of a part, which a borrow in place of T makes a guard of something else, and an author's index.
    private const string Owners = """
        struct Owner<T>
            public let item: T
            public init(item: T) => self.item = item@move
            drop => ()
        struct Row
            Self is Indexable<i32>
            associate Element is Noisy
            let only: Noisy
            public init() => self.only = Noisy.init(1)
            public func index(self: ref/Self, key: ref/i32) -> ref{self}/Noisy => self.only@ref
        open struct Calm
            public init() => ()
            drop => ()
        struct Loud: Calm
            public init() => ()
        func same(a: ref/Noisy) -> ref{a}/Noisy => a
        func at(a: ref/Noisy) -> isize => 0

        """;

    // SPEC 13.7.1 (R7-P11d-3a, the Middle's C-2): a call's prepared operand (CallPlan.Prepared) is given by its expansion exactly where
    // Binding published its position, within the call's arguments, so a plan whose published position disagrees with its expansion's giver
    // (an update's setter given its value at -1 or out of range, its getter given none at 0) is a broken contract, recorded once as
    // InternalInvariant_Kd at the call's node and never built. Prepared is its creator's init-only fact; the test writes it as a broken
    // creator would.
    [Theory]
    [InlineData(true, -1)]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public void APreparedOperandItsPlanDoesNotPublishIsABrokenContract(bool setter, int evaluated)
    {
        const string Source = "struct Counter\n    public var stored: i32\n    public var count: i32\n        get() => self.stored\n" +
            "        set(value: i32) => self.stored = value\nfunc bump(counter: uniq/Counter, step: i32)\n    counter.count += step\n";
        static int Calls(MirProgram program) => program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "bump" && x.Source.Module == 0)
            .Blocks.ToArray().Count(static x => x.Terminator.Kind == MirTerminatorKind.Call);
        var built = Calls(Compile(Source).BuildMir());
        var c = Compile(Source);
        var target = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single(static x => x.ToString() == "counter.count");
        var plan = c.Binding.CallOf(c.Binding.PropertyCall(target, setter ? PropertyAccessorKind.Set : PropertyAccessorKind.Get)!)!;
        typeof(CallPlan).GetProperty(nameof(CallPlan.Prepared), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(plan, evaluated);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var record = Assert.Single(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        Assert.Equal((DiagnosticCode.InternalInvariant_Kd, SourceRef.Of(setter ? target.Parent! : target)), (record.Code, record.Subject));
        Assert.True(Calls(program) < built); // The broken call is never built.
    }

    // SPEC 15.6.7: every exclusive borrow that produces an invocation's argument or receiver is reserved (TwoPhaseUniq): a written @uniq,
    // also in parentheses, the Reborrow of a stored uniq at a uniq parameter and a synthesized receiver (a Dictionary literal's entry
    // layout; an Array literal is one aggregate and borrows nothing, DECISIONS R5-M129); a written @uniq on a receiver's path is not formed
    // (DECISIONS R4-M52), so the receiver has one reservation, at its lending point; a borrow saved in storage or a control-flow result is
    // live when formed (Uniq).
    [Fact]
    public void ReservedCallInputsAreTwoPhase()
    {
        var source = "func take(a: uniq/i32, b: i32) => ()\nfunc f()\n    var p: i32 = 1\n    take(p@uniq, p + 1)\n    take((p@uniq), 2)\n" +
            "    var r = p@uniq\n    take(r, 3)\n    let values = [1, 2]\n    let table = [1: 2, 3: 4]\n" +
            "struct Counter\n    var count: i32\n    public init() => self.count = 0\n" +
            "    public func bump(self: uniq/Self, by: i32) => self.count = self.count + by\nstruct Holder\n    public var c: Counter\n" +
            "    public init() => self.c = Counter.init()\nfunc g(h: uniq/Holder)\n    h@follow@uniq.c.bump(1)\n    h@follow@uniq.c@uniq.bump(2)\nfunc chosen()\n    var p: i32 = 1\n" +
            "    take(if p > 0 => p@uniq else => p@uniq, 4)\nstruct Bag\n    public var items: Array<i32>\n    public var count: i32\n" +
            "    public init()\n        self.items = []\n        self.count = 0\nfunc fill()\n    var bag = Bag.init()\n    bag@uniq.items.append(bag.count)\n";
        Assert.Equal(
            [MirRefKind.TwoPhaseUniq, MirRefKind.TwoPhaseUniq, MirRefKind.Uniq, MirRefKind.TwoPhaseUniq, MirRefKind.TwoPhaseUniq, MirRefKind.Shared,
                MirRefKind.Shared, MirRefKind.TwoPhaseUniq],
            Refs(Body(source, "f")).Select(static x => x.Kind));
        var g = Body(source, "g");
        var lent = Refs(g).ToArray();
        Assert.Equal([MirRefKind.TwoPhaseUniq, MirRefKind.TwoPhaseUniq], lent.Select(static x => x.Kind));
        Assert.All(lent, x => Assert.Equal("_1*.0", Steps(g, x.Place))); // (*h).c, each time.
        Assert.Equal([MirRefKind.Uniq, MirRefKind.Uniq], Refs(Body(source, "chosen")).Select(static x => x.Kind));
        var fill = Body(source, "fill");
        var items = Assert.Single(Refs(fill));
        Assert.Equal(MirRefKind.TwoPhaseUniq, items.Kind);
        Assert.Matches(@"^_\d+\.0$", Steps(fill, items.Place)); // bag.items, at the local.

        static IEnumerable<(MirRefKind Kind, MirPlace Place)> Refs(MirBody body) => body.Statements.ToArray()
            .Where(static x => x.Kind == MirStatementKind.Assign && x.Rvalue.Kind == MirRvalueKind.Ref).Select(static x => ((MirRefKind)x.Rvalue.Op, x.Rvalue.Place));
    }

    // SPEC 15.6.7 (DECISIONS R4-M54): the preparation path of an input that starts a reservation is one preparation even when it contains
    // written exclusive borrows, so the three spellings of one call build the same MIR.
    [Theory]
    [InlineData("holder@uniq.items.append(x)", "holder.items.append(x)")]
    [InlineData("holder.items@uniq.append(x)", "holder.items.append(x)")]
    [InlineData("(holder@uniq).items.append(x)", "holder.items.append(x)")]
    public void AWrittenBorrowOnAPreparationPathIsThePlaceItLends(string written, string path)
    {
        Assert.Equal(Built(Holder + $"    {path}\n"), Built(Holder + $"    {written}\n"));
    }

    // SPEC 11.3.1, 13.7.2 (PLAN G295): a static Property has no receiver, so an update beside a custom `get`, a custom `set` or both builds the same MIR
    // by the bare name as by the qualified one.
    [Theory]
    [InlineData("        get\n        set(value: i32) => storage = value\n")]
    [InlineData("        get() => storage\n        set\n")]
    [InlineData("        get() => storage\n        set(value: i32) => storage = value\n")]
    public void AStaticPropertysUpdateIsOnePlaceByEitherName(string accessors)
    {
        Assert.Equal(Update("Config.count"), Update("count"));

        string Update(string target) => Built($"group Config\n    public var count: i32 = 0\n{accessors}    public func bump(step: i32) => {target} += step\n");
    }

    // SPEC 15.6.7, 7.3.3 (DECISIONS R4-M54): on the path of an input that starts no reservation, a shared one, and off input paths, a
    // written exclusive borrow is a live exclusive borrow of its operand (holder@uniq.items.length lends holder exclusively, then reads).
    [Theory]
    [InlineData("    inspect(holder@uniq.items)\n")]
    [InlineData("    let r = holder.items[0]@ref\n    let n = holder@uniq.items.length\n    see(r)\n")]
    public void AWrittenBorrowOffAReservationIsLive(string statements)
    {
        var body = Body(Holder + statements, "f");
        var holder = Enumerable.Range(0, body.Locals.Length).Single(x => body.Locals[x].Name == "holder");
        Assert.Contains(body.Statements.ToArray(), x => x is { Kind: MirStatementKind.Assign, Rvalue: { Kind: MirRvalueKind.Ref, Place.Projection: 0 } } &&
            x.Rvalue.Place.Root == holder && x.Rvalue.Op == (byte)MirRefKind.Uniq);
    }

    // SPEC 12.2 (DECISIONS R4-M55): operands are evaluated once, left to right, so a Place operand is read where it is evaluated: where a
    // later operand of its operation builds code, it is secured into a temp first, and on the runtime path no read of the variable follows
    // that operand's write or borrow of it: a call's argument, a tuple's element, an operator's left operand, an Array literal's element,
    // a moved argument and the receiver of a Slice or raw element selection.
    [Theory]
    [InlineData("x", "    _ = take(x, do => x = 5)")]
    [InlineData("x", "    pair((x, do => x = 5))")]
    [InlineData("x", "    _ = x + reset(x@uniq)")]
    [InlineData("x", "    _ = [x, reset(x@uniq)]")]
    [InlineData("s", "    var s = \"a\"\n    consume(s@move, do => s = \"b\")")]
    [InlineData("v", "    var v = view\n    _ = v[touch(v@uniq)]")]
    [InlineData("p", "    var p = raw\n    unsafe => _ = p[jump(p@uniq)]")]
    public void AnOperandIsReadWhereItIsEvaluated(string variable, string statements)
    {
        var body = Body(Operations + statements + "\n", "f");
        var local = Enumerable.Range(0, body.Locals.Length).Single(x => body.Locals[x].Name == variable);
        var (writes, late) = (0, false);
        var uses = new Uses(local);
        foreach (var at in RuntimePath(body))
        {
            (uses.Reads, uses.Writes) = (false, false);
            MirUses.ForEach(body, at, ref uses);
            late |= uses.Reads && writes > 1;
            writes += uses.Writes ? 1 : 0;
        }

        Assert.True(writes > 1);
        Assert.False(late, statements);
    }

    // SPEC 12.2: a Place operand that no later operand of its operation builds code after is read by its operation, unsecured.
    [Fact]
    public void AnOperandBeforeNoCodeIsReadByItsOperation()
    {
        var body = Body(Operations + "    let y: i32 = 2\n    _ = take(x, ())\n    pair((x, ()))\n    _ = x + y\n    _ = [x, y]\n    _ = view[y]\n", "f");
        var read = Enumerable.Range(0, body.Locals.Length).Where(x => body.Locals[x].Name is "x" or "view").ToArray();
        Assert.Equal(2, read.Length);
        Assert.DoesNotContain(
            body.Statements.ToArray(),
            x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Use } && body.Locals[x.Place.Root].Kind == MirLocalKind.Temp &&
                body.Operands[x.Rvalue.Start] is { Kind: MirOperandKind.Copy, Place.Projection: 0 } copy && read.Contains(copy.Place.Root));
    }

    // SPEC 12.2, 10.1.1, 7.3.4, 13.7.1, 7.7.1 (A3 E13 (2)): operands are read in their evaluation order, so a Place operand that an operand
    // evaluated after it precedes in the operation's operand order is secured where it is evaluated, as one before a later operand that
    // builds code is (R4-M55): a named argument, an argument before an unbound reference's receiver supplied after it, a setter's value and
    // a capture before one whose acquisition builds code; an operand in order is read by its operation (tests/mir/order shows each form).
    [Theory]
    [InlineData("    give2(b: x, a: y)\n", true)]
    [InlineData("    give2(a: x, b: y)\n", false)]
    [InlineData("    Box.put(x, box)\n", true)]
    [InlineData("    box.put(x)\n", false)]
    [InlineData("    gauge.level = x\n", true)]
    [InlineData("    let c = func [x, y@uniq] () => ()\n", true)]
    [InlineData("    let c = func [y@uniq, x] () => ()\n", false)]
    public void AnOperandIsReadInItsEvaluationOrder(string statement, bool secured)
    {
        var body = Body(Order + statement, "f");
        Assert.Equal(secured, body.Statements.ToArray().Any(x => x is { Kind: MirStatementKind.Assign, Place.Projection: 0, Rvalue.Kind: MirRvalueKind.Use } &&
            body.Locals[x.Place.Root].Kind == MirLocalKind.Temp &&
            body.Operands[x.Rvalue.Start] is { Kind: MirOperandKind.Copy, Place: { Root: 1, Projection: 0 } }));
    }

    // SPEC 12.2 (R4-M37's Open): a pair-layer argument is acquired where it is evaluated, before a later argument's code, not at its Call:
    // by case where its cases differ (`owner or uniq`: a Copy and a Reborrow), and as a plain Copy of the parameter where every case
    // Copies (`owner or ref`; SPEC 8.15.2, 8.14: Copy in every case is the engine's Proven, the owner's O-417 (a); the Middle's C-398 N1).
    [Theory]
    [InlineData("owner or uniq", false)]
    [InlineData("owner or ref", true)]
    public void APairLayerArgumentIsAcquiredWhereItIsEvaluated(string semantics, bool copies)
    {
        var source = $"func pass<s/T>(a: s/T, b: i32)\n    s is {semantics}\n    T is Copy\n    _ = b\nfunc one() -> i32 => 1\n" +
            $"func pending<s/T>(x: s/T)\n    s is {semantics}\n    T is Copy\n    pass(x, one())\n";
        var body = Body(source, "pending");
        var path = RuntimePath(body).ToArray();
        var one = Array.FindIndex(path, at => at.Index == body.Blocks[at.Block].Count && body.Blocks[at.Block].Terminator.Callee.Symbol?.Name == "one");
        Assert.InRange(Array.FindIndex(path, Acquires), 0, one - 1);

        bool Acquires(MirLocation at) => at.Index < body.Blocks[at.Block].Count &&
            body.Statements[body.Blocks[at.Block].Start + at.Index] is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Use } statement &&
            body.Operands[statement.Rvalue.Start] is var operand &&
            (copies ? operand is { Kind: MirOperandKind.Copy, Place: { Root: 1, Projection: 0 } } : operand.Kind == MirOperandKind.PairAcquire);
    }

    // PLAN G703 (SPEC 3.5.3, 10.2; the Middle's C-219 N2 and condition 1): a value read through qualifying pair layers at an annotated
    // let, an argument, an operand and a result, through one layer and through 17 and 18, is a Copy of the projection that takes every
    // layer in the one body every Semantics case shares, and forms no reference.
    [Theory]
    [InlineData("    let v: i32 = x\n    return v\n", 1)]
    [InlineData("    return h(x)\n", 1)]
    [InlineData("    return x\n", 1)]
    [InlineData("    let v: i32 = x\n    return v + h(x) + x\n", 17)]
    [InlineData("    let v: i32 = x\n    return v + h(x) + x\n", 18)]
    public void AValueReadThroughAPairLayerCopiesItsProjection(string read, int layers)
    {
        var body = Body($"func h(v: i32) -> i32 => v\nfunc f<s/T>(x: {TypeDagScalingTest.PairLayers(layers, "i32")}, m: s/T) -> i32\n    s is value or valueborrow\n" + read, "f");
        Assert.DoesNotContain(body.Statements.ToArray(), static x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref });
        Assert.Contains(body.Operands.ToArray(), x => x.Kind == MirOperandKind.Copy && PairLayerSteps(x.Place.Projection) == layers);

        // The steps of a projection chain that takes only pair layers, else -1.
        int PairLayerSteps(int projection)
        {
            var steps = 0;
            for (var id = projection; id != 0; id = body.Projections[id].Prefix, steps++)
            {
                if (body.Projections[id].Kind != MirProjectionKind.PairLayer)
                {
                    return -1;
                }
            }

            return steps;
        }
    }

    // A3 E13 (4): a pair-layer acquisition is always the whole rvalue of its own Assign to a local, marked with the Reborrow its exclusive
    // case makes: TwoPhaseUniq where it produces an invocation's input, else Uniq (a local's initializer, a tuple's element, a capture);
    // an Adapt that produces an input has its input bit, so its exclusive case is a two-phase borrow there (MirCases.Adapt).
    [Fact]
    public void APairLayerAcquisitionIsMarkedWithItsBorrow()
    {
        var c = Compile("func inner<s/T>(a: s/T, b: i32) -> ()\n    s is ref or uniq\n    return\nfunc pairs<s/T>(p: s/T, item: T)\n    s is ref or uniq\n" +
            "    var v = p\n    inner(v, 1)\n    let t = (v, 1)\n    let c = func [v] () => ()\n    var x = item@move\n    inner(x@s, 2)\n" +
            "    let a = x@s\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "pairs" });
        var assigns = body.Statements.ToArray().Where(static x => x.Kind == MirStatementKind.Assign).ToArray();
        Assert.Equal(
            [MirRefKind.Uniq, MirRefKind.TwoPhaseUniq, MirRefKind.Uniq, MirRefKind.Uniq],
            assigns.Where(x => x.Rvalue.Kind == MirRvalueKind.Use && body.Operands[x.Rvalue.Start].Kind == MirOperandKind.PairAcquire)
                .Select(static x => (MirRefKind)x.Rvalue.Op));
        var adapts = assigns.Where(static x => x.Rvalue.Kind == MirRvalueKind.Adapt).Select(static x => x.Rvalue).ToArray();
        Assert.Equal(new[] { (int)MirRvalue.AdaptInput, 0 }, adapts.Select(static x => x.Op & MirRvalue.AdaptInput));
        var cases = new MirCases(c.Types);
        var uniq = Enumerable.Range(0, (int)MirCases.Count(body)).Single(x => cases.Select(body, x)[0].Semantics == SemanticsKind.Uniq);
        cases.Select(body, uniq);
        Assert.Equal([MirRefKind.TwoPhaseUniq, MirRefKind.Uniq], adapts.Select(x => (MirRefKind)cases.Adapt(x, out _).Op));
    }

    // SPEC 15.6.7, 14.10.3: a call whose argument does not complete is still built where that argument's code continues for the checks,
    // so its activation is checked there, and the reservation the transfer abandons ends on the transfer's runtime edge only. Each argument
    // is built as at run time (DECISIONS R4-M62): a Tuple with a Never element is formed, of its expected Type (SPEC 3.8), and a continued
    // inner call's result reaches the outer call.
    [Fact]
    public void ADivergingArgumentContinuesItsCallForTheChecks()
    {
        var source = "func three(a: uniq/i32, b: i32, c: uniq/i32) => ()\nfunc f() -> i32\n    var p: i32 = 1\n    three(p@uniq, (return 1), p@uniq)\n" +
            "    return 2\nfunc pair(x: (i32, i32)) => ()\nfunc g() -> i32\n    pair((1, (return 1)))\n    return 2\n" +
            "func keep(a: uniq/i32, b: i32) -> uniq{a}/i32 => a\nfunc both(x: uniq/i32, y: uniq/i32) => ()\nfunc h() -> i32\n" +
            "    var p: i32 = 1\n    both(keep(p@uniq, (return 1)), p@uniq)\n    return 0\n";
        static MirTerminator Called(MirBody body, string name) => Assert.Single(
            body.Blocks.ToArray(),
            x => x.Terminator is { Kind: MirTerminatorKind.Call } call && call.Callee.Symbol?.Name == name).Terminator;
        var paired = Body(source, "g");
        var tuple = paired.Operands[Called(paired, "pair").Start].Place;
        Assert.Equal("(i32, i32)", TyCtxt.Name(paired.TypeOf(tuple)!));
        Assert.Contains(paired.Statements.ToArray(), x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Aggregate } && x.Place == tuple);
        var kept = Body(source, "h");
        Assert.Equal(Called(kept, "keep").Place, kept.Operands[Called(kept, "both").Start].Place);
        var body = Body(source, "f");
        var reach = new MirReach();
        reach.Clear(body.Blocks.Length);
        reach.Walk(body, 0, checks: false);
        var blocks = body.Blocks.ToArray();
        var call = Assert.Single(
            Enumerable.Range(0, blocks.Length),
            b => blocks[b].Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "three" });
        Assert.False(reach[call]);
        var ends = Enumerable.Range(0, blocks.Length).Where(b => body.Statements.Slice(blocks[b].Start, blocks[b].Count).ToArray()
            .Any(static x => x.Kind == MirStatementKind.EndBorrow)).ToArray();
        Assert.NotEmpty(ends);
        Assert.All(ends, b => Assert.True(reach[b]));
        var transfers = Enumerable.Range(0, blocks.Length).Where(b => blocks[b].Terminator is { Kind: MirTerminatorKind.Goto, CheckTarget: >= 0 }).ToArray();
        Assert.NotEmpty(transfers);
        Assert.DoesNotContain(transfers, b => ends.Contains(b)); // The branching block, which the checks' edge leaves too, ends nothing.
    }

    // SPEC 3.8, 14.10.3 (DECISIONS R4-M62): where only the checks continue, any acquisition takes the Never value as it is (a comparison's
    // borrow, a tuple operator's leaves, R5-M75), an update of an element whose index diverges is at the element's Type (R5-M159),
    // and a rejected node of Type Never keeps its Opaque value: each body validates.
    [Theory]
    [InlineData("func f() -> bool\n    let s = \"a\"\n    return s == (return false)\n")]
    [InlineData("func f(b: (string, i32)) -> bool\n    return (return false) < b\n")]
    [InlineData("func f() -> i32\n    var a: [1 of i32] = [0]\n    a[(return 42)] += 1\n    return 0\n")]
    [InlineData("func f() -> i32\n    return true\n")]
    public void TheNeverValueValidatesWhereOnlyTheChecksContinue(string source) => _ = Body(source, "f");

    // SPEC 8.2.3, 3.8, 3.1.3, 14.10.3 (PLAN G704, G355; the owner's O-147 (c)): a Place whose Type the body's identity premises make Never
    // (a: T under `T is Never`, through `owner/`, the root path or a chain) is a Place of Type Never (MirTypes.IsNever): a Never form
    // acquires it into the Never value and a call whose result the premises make Never diverges, so each body validates and gets the
    // records of its non-generic twin (a: Never), the first form; `let b: i32 = a` leaves b uninitialized (fail-before: the Place's Copy
    // at T where another Type is expected, MirValidator's Type or Operation finding, InternalInvariant_Kd). A call of `k: () -> T` diverges
    // (fail-before: a returning Call wrote the Never value, MirValidator's NeverWrite; the Middle's f37), and a local it or the value
    // initializes stays uninitialized (f33, f38: accepted on dev under `owner/Never`). The assumed path after the value is still checked
    // (14.10.3; the last rows, design review 2's adversarial twins L1-L4, M1, M2): a Loan conflict across a `let`, an argument, a
    // comparison or a `return`, and a read after a Move, stay rejected. `{A}` in a row is the value's Type.
    [Theory]
    [InlineData("return a", "i32", "clean")]
    [InlineData("return a + 1", "i32", "clean")]
    [InlineData("return 1 + a", "i32", "clean")]
    [InlineData("return a == 1", "bool", "clean")]
    [InlineData("return not a", "bool", "clean")]
    [InlineData("let b: i32 = a\n    return b", "i32", "1*UninitializedPlace_Kd")]
    [InlineData("let b: i32 = a@move\n    return 0", "i32", "clean")]
    [InlineData("return if c => a else => 1", "i32", "clean")]
    [InlineData("return g(a)", "i32", "clean")]
    [InlineData("let t: (i32, i32) = (a, 2)\n    return 0", "i32", "clean")]
    [InlineData("while a\n        ()\n    return 0", "i32", "clean")]
    [InlineData("return id(a)", "i32", "clean")]
    [InlineData("return k()", "i32", "clean")]
    [InlineData("let b = a\n    return b", "i32", "1*UninitializedPlace_Kd")]
    [InlineData("let b: {A} = k()\n    return b", "i32", "1*UninitializedPlace_Kd")]
    [InlineData("var x: i32 = 1\n    let r = x@uniq\n    let b: i32 = a\n    x = 2\n    use(r)", "()", "1*ComparisonLoanConflict_Kd")]
    [InlineData("var x: i32 = 1\n    let r = x@uniq\n    let d = g(a@move)\n    x = 2\n    use(r)", "()", "1*ComparisonLoanConflict_Kd")]
    [InlineData("var x: i32 = 1\n    let r = x@uniq\n    let d = a == 1\n    x = 2\n    use(r)", "()", "1*ComparisonLoanConflict_Kd")]
    [InlineData("var x: i32 = 1\n    let r = x@uniq\n    return a\n    x = 2\n    use(r)\n    return 0", "i32", "1*ComparisonLoanConflict_Kd")]
    [InlineData("pass(a@move, a)", "()", "1*MovedPlace_Kd")]
    [InlineData("let b = a@move\n    return a", "i32", "1*MovedPlace_Kd")]
    public void APlaceThePremisesMakeNeverIsAcquiredAsTheNeverValue(string statements, string result, string records)
    {
        const string helpers = "func g(x: i32) -> i32 => x\nfunc id<U>(x: U) -> U => x@move\nfunc use(r: uniq/i32) -> () => ()\nfunc pass(x: i32, y: i32) -> () => ()\n";
        (string Generics, string Type, string Premises)[] forms =
        [
            (string.Empty, "Never", string.Empty), ("<T is Never>", "T", string.Empty), ("<T is owner/Never>", "T", string.Empty),
            ("<T is ::Kimi.Never>", "T", string.Empty), ("<T is U, U is Never>", "T", string.Empty),
        ];
        foreach (var (generics, type, premises) in forms)
        {
            var source = $"{helpers}func f{generics}(a: {type}, c: bool, k: () -> {type}) -> {result}\n{premises}    {statements.Replace("{A}", type)}\n";
            Assert.Empty(Compile(source).BuildMir().Findings);
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));
        }
    }

    // SPEC 8.2.3, 3.8 (PLAN G704): a Field a conditional member's premise makes Never is such a Place too (fail-before: a Type finding).
    [Fact]
    public void AFieldAMembersPremiseMakesNeverIsAcquiredAsTheNeverValue()
        => _ = Body("struct Box<E>\n    var v: E\n    public func f(self: ref/Self) -> i32\n        E is Never\n        return self.v\n", "f");

    // SPEC 13.4, 13.4.1, 23.1.2 (DECISIONS BU-38, R5-M166, R7-M54 (R7-T1 c4)): what a tuple operator's leaf's witness runs does not depend
    // on the leaf's storage, so a tuple operator whose leaf's storage rests on a part Binding rejected, inline or through a handle, or nests
    // past Binding's bound (Wrap^80<i32>, a complete program) has its comparison: its comparison call (equals under the operator mode) builds,
    // with no record of the builder's (fail-before: for the deep leaf, TyCtxt.Comparison's Limit, Unsupported_Kd at the operator with an
    // Opaque value, the builder's B1; for the rejected ones, that Limit before BU-38).
    [Theory]
    [MemberData(nameof(TupleOperators))]
    public void ATupleOperatorBuildsItsComparisonWhateverItsStorage(string source, string errors)
    {
        var c = Compile(source);
        Assert.Equal(errors, string.Join(' ', CompilationTestHelper.BindingErrors(c).Select(static x => x.Code)));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        var f = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "f");
        Assert.False(f.HasOpaque);
        Assert.Contains(f.Blocks.ToArray(), static x => x.Terminator is
        {
            Kind: MirTerminatorKind.Call, Callee: { Kind: MirCalleeKind.Requirement, Symbol.Name: "equals", Arg: (int)ComparisonMode.Operator },
        });
    }

    // ATupleOperatorBuildsItsComparisonWhateverItsStorage's programs and their Binding records.
    public static TheoryData<string, string> TupleOperators => new()
    {
        { "struct Bad\n    Self is Equatable\n    public var m: Missing\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nfunc f(a: ref/Bad, b: ref/Bad) -> bool => (a, 1) == (b, 1)\n", "UnresolvedBinding_Kd" },
        { "struct Bad\n    public var m: Missing\nstruct Sx\n    Self is Equatable\n    public var x: rc/Bad\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nfunc f(a: ref/Sx, b: ref/Sx) -> bool => (a, 1) == (b, 1)\n", "UnresolvedBinding_Kd" },
        {
            "struct Wrap<V>\n    Self is Equatable\n    public init() => ()\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
                $"func f(a: ref/{string.Concat(Enumerable.Repeat("Wrap<", 80))}i32{new string('>', 80)}, b: ref/{string.Concat(Enumerable.Repeat("Wrap<", 80))}i32{new string('>', 80)}) -> bool => (a, 1) == (b, 1)\n",
            string.Empty
        },
    };

    // SPEC 8.2.3, 13.4 (R8-OT): a comparison operand whose Type an identity premise makes layered (T is ref/string or uniq/string, ref/U
    // over U is ref/string, under an explicit ref, uniq or pair layer, on either side, in a Closure or before a Literal Pattern) compares
    // the terminal string: each comparison is its witness's call (no equality BinaryOp; an ordering compares compare's i32 with 0), walked
    // from a borrow retyped to the premised Type (Viewed), with no finding (fail-before: InternalInvariant_Kd where the other side reaches
    // the witness, else a BinaryOp at T); a conflict through the retyped view is the analysis' record.
    [Theory]
    [InlineData("func same<s/U, T is ref{x}/string>(x: ref/string, value: s/T) -> bool\n    s is ref or uniq\n    return value == \"x\"\n", false)]
    [InlineData("func same<T is ref{x}/string>(x: ref/string, l: T) -> bool\n    return \"x\" == l\n", false)]
    [InlineData("func same<T is ref{x}/string>(x: ref/string, a: ref/string, l: T) -> bool\n    return a == l\n", false)]
    [InlineData("func same<T is uniq{x}/string>(x: uniq/string, l: T) -> bool\n    return \"x\" == l\n", false)]
    [InlineData("func f<T is ref{x}/string>(x: ref/string, l: T) -> bool\n    let c = func [l] () => l == \"a\"\n    return c()\n", false)]
    [InlineData("func same<T is ref{x}/string, U is string>(x: ref/string, l: T, r: U) -> bool\n    return l == r and r <= l\n", false)]
    [InlineData("func pick<T is ref{x}/string>(x: ref/string, l: T) -> i32\n    if l == \"a\" => return 1\n    match l\n        \"b\" => return 2\n        _ => return 3\n", false)]
    [InlineData("func same<T is ref{x}/U, U is string>(x: ref/string, l: T, r: T) -> bool\n    return l == \"a\" or l < r\n", false)]
    [InlineData("func same<T is ref{x}/string>(x: ref/string, v: uniq/T) -> bool\n    return v == \"a\"\n", false)]
    [InlineData("func same<T is uniq{x}/string>(x: uniq/string, v: ref/T) -> bool\n    return v == \"a\"\n", false)]
    [InlineData("func same<T is uniq{x}/string>(x: uniq/string, l: T, r: T) -> bool\n    return l == r or l < r\n", false)]
    [InlineData("func same<T is uniq{x}/string>(x: uniq/string, l: ref/T, r: ref/T) -> bool\n    return l == r\n", false)]
    [InlineData("func same<T is ref{x}/ref{x}/string>(x: ref/string, l: T, r: T) -> bool\n    return l == r\n", false)]
    [InlineData("func same<T is ref{x}/U, U is ref{x}/string>(x: ref/string, l: T, r: T) -> bool\n    return l == r or l < r\n", false)]
    [InlineData("func same<T is uniq{x}/string>(x: uniq/string, l: T, r: T) -> bool\n    return l == r\n", false)]
    [InlineData("func f<T is ref{x}/string>(x: ref/string, v: uniq/T) -> bool\n    let u = v@follow@uniq\n    let b = v == \"a\"\n    u@follow = x\n    return b\n", true)]
    public void APremiseGivenLayerIsWalkedToTheComparedPlace(string source, bool conflict)
    {
        var program = Compile(source).BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "same" or "pick" or "f" });
        Assert.DoesNotContain(body.Statements.ToArray(), static x => x.Rvalue is { Kind: MirRvalueKind.BinaryOp, Op: (byte)MirBinaryOp.Eq or (byte)MirBinaryOp.Ne });
        Assert.Equal(conflict, program.Problems.All.ToArray().Any(static x => x.Code == DiagnosticCode.ComparisonLoanConflict_Kd));
    }

    // SPEC 3.5.3, 8.2.3 (PLAN G355, G697; R7-C3e): a value read follows a ref or uniq layer an identity premise gives as it follows a written
    // one, at every read position (an operator's operand, a condition, a result, an argument, a typed binding, an assignment's source, a
    // range bound, a Field's receiver: f1 under a written premise, f2 through `T is U`; V by 8.2.3, 6.2.2, 13.4), since a local's Type is
    // the Type the body's premises make it (MirBody.AddLocal): the body validates, records nothing and copies no Place of a Type
    // parameter's own Type (fail-before: `copy _2` at T, the validator's findings, InternalInvariant_Kd).
    [Theory]
    [InlineData("func f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    return y + 1\n")]
    [InlineData("func f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    return -y * y\n")]
    [InlineData("func f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    return (y << 1@u8) + (y & 1)\n")]
    [InlineData("func f<T is ref{x}/bool>(x: ref/bool, y: T) -> bool\n    return not y\n")]
    [InlineData("func f<T is uniq{x}/i32>(x: ref/i32, y: T) -> i32\n    return y + 1\n")]
    [InlineData("func f<T is uniq{x}/i32>(x: ref/i32, y: T) -> bool\n    return y == 1\n")]
    [InlineData("func f<T is U, U is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    return y + 1 + (-y)\n")]
    [InlineData("func f<T is ref{x}/U, U is i32>(x: ref/i32, y: T) -> i32\n    return y + 1\n")]
    [InlineData("func f<T is ref{x}/bool>(x: ref/bool, y: T) -> i32\n    if y\n        return 1\n    return 0\n")]
    [InlineData("func f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    return y\n")]
    [InlineData("func g(v: i32) -> i32 => v\nfunc f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    return g(y)\n")]
    [InlineData("func f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    let z: i32 = y\n    return z\n")]
    [InlineData("func f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    var s = 0\n    s = y\n    return s\n")]
    [InlineData("func f<T is ref{x}/i32>(x: ref/i32, y: T) -> i32\n    var s = 0\n    for i in 0..y\n        s += i\n    return s\n")]
    [InlineData("struct Pair\n    public var a: i32 = 0\n    public var b: i32 = 0\nfunc f<T is ref{w}/Pair>(w: ref/i32, s: T) -> i32\n    return s.a\n")]
    [InlineData("struct Pair\n    public var a: i32 = 0\n    public var b: i32 = 0\nfunc f<T is U, U is ref{w}/Pair>(w: ref/i32, s: T) -> i32\n    return s.a\n")]
    public void APremiseGivenLayerIsReadToItsTerminal(string source)
    {
        var program = Compile(source).BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "f" });
        Assert.DoesNotContain(body.Operands.ToArray(), x => x.Kind == MirOperandKind.Copy && body.TypeOf(x.Place) is { Kind: BoundTypeKind.Parameter });
    }

    // SPEC 8.2.3, 10.2, 9.6, 13.4, 3.4.3, 5.4 (PLAN G355, G593; R7-C3e): a Place spelled T is the Type the body's premises make it
    // (MirBody.AddLocal), so a layer an identity premise gives is followed as a written one: an argument whose parameter takes fewer layers
    // (b02, b07, and at `h(v: ref/i32)` r3's uniq layer and r3r's ref over ref, V by 8.2.3, 10.2, 13.4; outer layers add no dependency),
    // a receiver (b03 = cr2v's form, b06; cr2s under a ref layer), a comparison (i1, m1u, m1v, m1w), `@follow` on an object handle (o3, o4) and a raw pointer's conversion (r5, r6) are built with no record or finding, a cast from
    // the pointer is a Pointer cast (r6, fail-before IntToPointer: wrong code), and the invalid twin iu1, a follow of the moved handle, keeps
    // its Language record (fail-before: InternalInvariant_Kd at each). r7's `p + 1` is MirValidatorTest's raw-displacement
    // body. Each row: f's premise, its parameters, its result, its statements, the module-0 problems and a text of f's MIR ("" for none).
    [Theory]
    [InlineData("T is uniq{w}/Meter", "x: T, w: ref/i32", "i32", "g(x)\n    return 0", "", "")]
    [InlineData("T is uniq{w}/Meter", "x: T, w: ref/i32", "i32", "x.bump()\n    return 0", "", "")]
    [InlineData("T is uniq{w}/Meter", "x: T, w: ref/i32", "i32", "return x.look()", "", "")]
    [InlineData("T is uniq{w}/Meter", "x: T, w: ref/i32", "i32", "return lk(x)", "", "")]
    [InlineData("T is uniq{w}/i32", "x: T, w: ref/i32", "i32", "return h(x)", "", "")]
    [InlineData("T is ref{w}/ref{w}/i32", "x: T, w: ref/i32", "i32", "return h(x)", "", "")]
    [InlineData("T is ref{w}/Meter", "m: T, w: ref/i32", "i32", "return m.look()", "", "")]
    [InlineData("T is uniq{w}/i32", "l: T, r: T, w: ref/i32", "bool", "return l == r", "", "")]
    [InlineData("T is uniq{w}/i32", "l: T, w: ref/i32", "bool", "return l == w", "", "")]
    [InlineData("T is uniq{w}/i32", "l: T, w: ref/i32", "bool", "return w == l", "", "")]
    [InlineData("T is uniq{w}/i32", "l: T, w: ref/i32", "bool", "return 1 == l", "", "")]
    [InlineData("T is objref{w}/string", "l: T, w: ref/i32", "bool", "return l@follow == \"a\"", "", "")]
    [InlineData("T is objref{w}/string", "l: T, w: ref/i32", "i32", "return len(l@follow)", "", "")]
    [InlineData("T is objref{w}/string", "l: T, w: ref/i32", "i32", "let k = l@move\n    return len(l@follow)", "MovedPlace_Kd l@follow", "")]
    [InlineData("T is raw/i32", "p: T", "usize", "return p@usize", "", " as usize (Pointer)")]
    [InlineData("T is raw/i32", "p: T", "raw/u8", "return p@raw/u8", "", " as raw/u8 (Pointer)")]
    public void APremiseGivenLayerIsFollowedAsAWrittenOne(string premise, string parameters, string result, string statements, string problems, string text)
    {
        var c = Compile("struct Meter\n    public var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\n" +
            "    public func look(self) -> i32 => self.n\nfunc g(m: uniq/Meter) => m.bump()\nfunc lk(m: ref/Meter) -> i32 => m.n\n" +
            $"func len(s: ref/string) -> i32 => 0\nfunc h(v: ref/i32) -> i32 => 0\nfunc f<{premise}>({parameters}) -> {result}\n    {statements}\n" +
            "public func main() => ()\n");
        Assert.Empty(c.Binding.Issues);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Equal(
            problems.Split('|', StringSplitOptions.RemoveEmptyEntries),
            program.Problems.All.ToArray().Where(static x => x.Subject.Module == 0).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}"));
        var dump = new StringBuilder();
        MirDump.Write(program, 0, dump);
        Assert.Contains(text, dump.ToString()[dump.ToString().IndexOf("fn f @", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    // SPEC 8.2.3, 13.5.5, 3.4.3 (R7-C3e commit 3, design 8 point 3; R8-M9): a method of a conditional conformance's block reads the block's
    // premise and its own in one scope, so `l: T` under the block's `T is U` and the method's `U is objref{o}/string` is the handle
    // `@follow` walks, and Binding's target agrees with the Place below it as it is (V): `check` accepts, and the comparison reads the
    // handle's referent.
    [Fact]
    public void AFollowUnderABlockAndAMethodPremiseReachesItsTargetAsItIs()
    {
        const string Source = "contract C\nstruct S<T, U>\n    var n: i32 = 0\n    Self is C when T is U\n" +
            "        public func f(self, l: T, w: ref/i32) -> bool\n            U is objref{w}/string\n" +
            "            return l@follow == \"a\"\npublic func main() => ()\n";
        var c = Compile(Source);
        Assert.Empty(c.Binding.Issues);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Problems.All.ToArray(), static x => x.Subject.Module == 0);
        Assert.Equal(string.Empty, MirBorrowsTest.Records(Source));
        var dump = new StringBuilder();
        MirDump.Write(program, 0, dump);
        var f = dump.ToString()[dump.ToString().IndexOf("fn f @", StringComparison.Ordinal)..];
        Assert.Contains("_2: objref/string arg l", f, StringComparison.Ordinal);
        Assert.Contains("= &(*_2): ref/string", f, StringComparison.Ordinal);
    }

    // SPEC 7.7.3, 15.6.4 (DECISIONS R4-M41): a Value callee names the Callable signature its callee declares, a TypeToken constant: the
    // Function Type with its own Origins, not the call's, whose result is bound to the argument.
    [Fact]
    public void ValueCalleesNameTheirSignature()
    {
        var body = Body("func apply(f: (ref/i32) -> ref/i32, x: ref/i32) -> ref{x}/i32 => f(x)\n", "apply");
        var call = Assert.Single(body.Blocks.ToArray(), static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value });
        var signature = body.Consts[call.Terminator.Callee.Arg];
        Assert.Equal(MirConstKind.TypeToken, signature.Kind);
        Assert.Same(body.TypeOf(new MirPlace(1)), signature.Type);
    }

    // SPEC 7.7.3, 7.3.3, 3.4.3, 13.5.5 (PLAN G1120, D-888): a value call's callee stored behind several ref and uniq layers, or behind a
    // layer over an `obj` handle in a Shared call, is acquired on the path through every layer (`p@follow@ref`, `p@follow@uniq`): the
    // Value call's operand is one reference in the call's mode to the Callable, which code generation, the collector and the MIR analyses
    // read below one layer (TyCtxt.Layer), with a result naming the call receiver too. Fail-before: the operand kept every layer
    // (`ref/ref/F`, `ref/obj/F`), and code generation's Value call reported InternalInvariant_Kd.
    [Theory]
    [InlineData("    let g = func () -> i32 => 2\n    let r = g@ref\n    let rr = r@ref\n    return rr()\n", SemanticsKind.Ref)]
    [InlineData("    var g = func () -> i32 => 2\n    let u = g@uniq\n    let ru = u@ref\n    return ru()\n", SemanticsKind.Ref)]
    [InlineData("    let n: i32 = 7\n    let g = func [n] () => n@ref\n    let r = g@ref\n    let rr = r@ref\n    let v = rr()\n    return v\n", SemanticsKind.Ref)]
    [InlineData("    let count: i32 = 0\n    var next = func [var count] () -> i32\n        count += 1\n        return count\n    var u = next@uniq\n    let uu = u@uniq\n    return uu()\n", SemanticsKind.Uniq)]
    [InlineData("    let o = (func () -> i32 => 2)@obj\n    let ro = o@ref\n    return ro()\n", SemanticsKind.Ref)]
    [InlineData("    var o = (func () -> i32 => 2)@obj\n    let uo = o@uniq\n    return uo()\n", SemanticsKind.Ref)]
    public void AValueCalleeThroughLayersIsOneReferenceToItsCallable(string body, SemanticsKind mode)
    {
        var f = Body("func f() -> i32\n" + body + "public func main() => ()\n", "f");
        var call = Assert.Single(f.Blocks.ToArray(), static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value }).Terminator;
        var callee = f.TypeOf(call.Operand.Place)!;
        Assert.Equal(mode, callee.Semantics);
        Assert.Equal(HirPlaceKind.Deref, TyCtxt.Layer(callee, out var callable, out _));
        Assert.Equal(BoundTypeKind.Closure, callable!.Kind);
    }

    // SPEC 3.6, 16.2.1, 7.2.3, 14.6.2 (DECISIONS R4-M129): a temporary is destroyed before every temporary created while it was evaluated
    // (a call's result before its receiver's and arguments' temporaries, an aggregate before its operands', a Subject or iterator before its
    // expression's, a pending slot before its argument's), on the normal end and on an exit that interrupts the statement: a cleanup chain
    // after a Drop of the first drops the second, and none after a Drop of the second drops the first. A binding is destroyed by
    // declaration, after its initializer's temporaries, and before an earlier binding initialized after it (fail-before: each temp's Drop
    // registered where its storage began, so the second was destroyed first, but for the bindings). The temporary that a local keeps stands
    // right before the local: behind the other temporaries of its statement and every later binding, before every earlier one.
    [Theory]
    [InlineData("show(pass(Noisy.init(1)))", "pass(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("show(Noisy.init(1).make(2))", "Noisy.init(1).make(2)", "Noisy.init(1)")]
    [InlineData("show(pass(Noisy.init(1)).bump(Noisy.init(3)))", "pass(Noisy.init(1)).bump(Noisy.init(3))", "pass(Noisy.init(1))")]
    [InlineData("show(Noisy.init(1).twin)", "Noisy.init(1).twin", "Noisy.init(1)")]
    [InlineData("see(Echo.init(Noisy.init(1)))", "Echo.init(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("sum(Num.init(1) + Num.init(3))", "Num.init(1) + Num.init(3)", "Num.init(3)")]
    [InlineData("pair((pass(Noisy.init(1)), 5))", "(pass(Noisy.init(1)), 5)", "Noisy.init(1)")]
    [InlineData("show(pass(pass(Noisy.init(1))))", "pass(pass(Noisy.init(1)))", "pass(Noisy.init(1))")]
    [InlineData("_ = pass(Noisy.init(1))", "pass(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("pass(Noisy.init(1))", "pass(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("match pass(Noisy.init(1))\n        _ => ()", "pass(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("for x in noisies(Noisy.init(1))@ref => ()", "noisies(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("for x in noisies(Noisy.init(1)) => ()", "ArrayOwningIterator<Noisy>", "Noisy.init(1)")]
    [InlineData("two(pass(Noisy.init(1)), try n)", "pass(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("both(pass(Noisy.init(1)), try n)", "pass(Noisy.init(1))", "Noisy.init(1)")]
    [InlineData("let kept = pass(Noisy.init(1))", "Noisy.init(1)", "kept")]
    [InlineData("let a: Noisy\n    let b = Noisy.init(2)\n    a = Noisy.init(1)", "b", "a")]
    [InlineData("let r = pass(Noisy.init(1))@ref", "Noisy.init(1)", "pass(Noisy.init(1))")]
    [InlineData("let r = Noisy.init(1)@ref\n    let q = Noisy.init(2)@ref", "Noisy.init(2)", "Noisy.init(1)")]
    [InlineData("let r = Noisy.init(1)@ref\n    let b = Noisy.init(2)", "b", "Noisy.init(1)")]
    [InlineData("let a = Noisy.init(1)\n    let r = Noisy.init(2)@ref", "Noisy.init(2)", "a")]
    public void ATemporaryIsDestroyedBeforeTheTemporariesOfItsEvaluation(string statement, string first, string then)
    {
        var (c, body) = Temporaried(statement);
        var (a, b) = (Dropped(c, body, first), Dropped(c, body, then));
        Assert.True(Precedes(body, a, b));
        Assert.False(Precedes(body, b, a));
    }

    // SPEC 3.6: a local keeps the temporary that owns the Place its initializer borrows, and no other temporary of it: the temporaries, by their
    // syntax, that end after the local r. In each group the rows that keep none differ in what stands between the borrow and the temporary.
    [Theory]

    // The borrow is the initializer, as written or as the local's Type takes an owner value or a Place; a call's, an element's and a payload's is not.
    [InlineData("let r = Noisy.init(1)@ref", "Noisy.init(1)")]
    [InlineData("var r = (Noisy.init(1)@uniq)", "Noisy.init(1)")]
    [InlineData("let r: ref/Noisy = Noisy.init(1)", "Noisy.init(1)")]
    [InlineData("let r: ref/Noisy = (Noisy.init(1), 2).0", "(Noisy.init(1), 2)")]
    [InlineData("let r: ref/Noisy = if true => Noisy.init(1) else => Noisy.init(2)", "if true => Noisy.init(1)\nelse => Noisy.init(2)")]
    [InlineData("let noisy = Noisy.init(1)\n    let r = noisy.twin@ref", "noisy.twin")]
    [InlineData("let r = same(Noisy.init(1)@ref)", "")]
    [InlineData("let r = noisies(Noisy.init(1)).slice()", "")]
    [InlineData("let r = (Noisy.init(1)@ref, 2)", "")]
    [InlineData("let r: Option<ref/Noisy> = .Some(Noisy.init(1))", "")]
    [InlineData("let r = do => Noisy.init(1)@ref", "")]
    [InlineData("let r = Noisy.init(1)@raw", "")]
    [InlineData("let r: ref/Noisy\n    r = Noisy.init(1)@ref", "")]

    // A part, also behind an owning handle, and not behind a borrow or an object view; the slot that holds a borrow is a part.
    [InlineData("let r = Owner.init(Noisy.init(1)).item@ref", "Owner.init(Noisy.init(1))")]
    [InlineData("let r = Owner.init(Noisy.init(1)@obj)@rc.item.name@ref", "Owner.init(Noisy.init(1)@obj)@rc")]
    [InlineData("let r = Noisy.init(1)@arc@follow@ref", "Noisy.init(1)@arc")]
    [InlineData("let noisy = Noisy.init(1)\n    let r = Owner.init(noisy@ref).item@ref", "Owner.init(noisy@ref)")]
    [InlineData("let noisy = Noisy.init(1)\n    let r = Owner.init(noisy@ref).item@follow@ref", "")]
    [InlineData("let noisy = Noisy.init(1)\n    let r = Owner.init(noisy@ref).item.name@ref", "")]
    [InlineData("let noisy = Noisy.init(1)@obj\n    let r = Owner.init(noisy@objref).item.name@ref", "")]
    [InlineData("let noisy = Noisy.init(1)\n    unsafe\n        let r = (*Owner.init(noisy@raw).item)@ref", "")]

    // An element that an index selects, with the key's temporary or without, and not one of a borrowed or viewed sequence.
    [InlineData("let r = [Noisy.init(1), Noisy.init(2)][at(Noisy.init(3))]@ref", "[Noisy.init(1), Noisy.init(2)]")]
    [InlineData("let r = noisies(Noisy.init(1))[at(Noisy.init(3))]@ref", "noisies(Noisy.init(1))")]
    [InlineData("let r = [1: Noisy.init(1)][1]@ref", "[1: Noisy.init(1)]")]
    [InlineData("let r = Owner.init(Row.init()).item[1]@ref", "Owner.init(Row.init())")]
    [InlineData("let row = Row.init()\n    let r = Owner.init(row@ref).item[1]@ref", "")]
    [InlineData("let all = noisies(Noisy.init(1))\n    let r = Owner.init(all@ref).item[0]@ref", "")]
    [InlineData("let all = noisies(Noisy.init(1))\n    let r = Owner.init(all.slice()).item[0]@ref", "")]
    [InlineData("var all = noisies(Noisy.init(1))\n    let r = Owner.init(all.sliceUniq()).item[0]@ref", "")]

    // The object of a handle, lent by an object borrow, as written, by the local's Type or as a base (13.6.1), and not the object of a view.
    [InlineData("let r = Noisy.init(1)@obj@objref", "Noisy.init(1)@obj")]
    [InlineData("let r: objref/Noisy = Owner.init(Noisy.init(1)@obj).item", "Owner.init(Noisy.init(1)@obj)")]
    [InlineData("let r = Owner.init(Loud.init()@obj).item@objref/Calm", "Owner.init(Loud.init()@obj)")]
    [InlineData("let noisy = Noisy.init(1)@obj\n    let r = Owner.init(noisy@objref).item@objref", "")]
    [InlineData("let noisy = Noisy.init(1)@obj\n    let r: objref/Noisy = Owner.init(noisy@objref).item", "")]
    [InlineData("var loud = Loud.init()@obj\n    let r = Owner.init(loud@objuniq).item@objref/Calm", "")]

    // A pair layer may be a borrow's, so nothing below one is kept, in no case (8.14, 13.5.5).
    [InlineData("let r = pair@move@follow@ref", "")]
    [InlineData("let r = pair@move.name@ref", "")]
    public void ALocalKeepsTheTemporaryThatOwnsWhatItBorrows(string statement, string kept)
    {
        var c = Compile(Temporaries + Owners + "func f<s/T>(pair: s/Noisy, other: s/T) -> ()\n    s is owner or ref\n    " + statement + "\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        var ended = EndedAfter(body, "r").Where(static x => x.Kind == MirLocalKind.Temp && !ReferenceEquals(x.Type, BoundType.Unit)); // No statement's own Unit.
        Assert.Equal(kept, string.Join(" ", ended.Select(x => c.SyntaxOf(x.Source.Syntax))));
    }

    // SPEC 14.2.1, 16.2.2 step 3 (DECISIONS R4-M129): an if clause's body is its own Body, as a match arm's is, so the temporaries of its
    // result end with it, before the call that takes the if's value (fail-before: they were the enclosing statement's, destroyed after the
    // call).
    [Fact]
    public void AnIfClausesTemporariesEndWithIt()
    {
        var (c, body) = Temporaried("show(if true => pass(Noisy.init(1)) else => Noisy.init(3))");
        var blocks = body.Blocks.ToArray();
        var argument = Dropped(c, body, "Noisy.init(1)");
        var all = Enumerable.Range(0, blocks.Length);
        var drop = Assert.Single(all, x => blocks[x].Terminator is { Kind: MirTerminatorKind.Drop } d && d.Place.Root == argument);
        var call = Assert.Single(all, x => blocks[x].Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "show" });
        Assert.True(Reaches(body, drop, call));
        Assert.False(Reaches(body, call, drop));
    }

    // SPEC 12.4.3, 16.2.1, 3.6 (DECISIONS R4-M129): a dictionary literal places its entries in a value of its own, which an exit from an
    // entry destroys after the temporaries created since, and moves it to the literal's value after the last entry, where that is created,
    // so it is destroyed before its entries' temporaries (fail-before: the entries placed in the literal's value, held before them).
    [Fact]
    public void ADictionaryLiteralsEntriesArePlacedInAValueOfItsOwn()
    {
        var (c, body) = Temporaried("keys([1: pass(Noisy.init(1)), 2: Noisy.init(try n)])");
        var moved = Assert.Single(
            body.Statements.ToArray(),
            x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Use } && TyCtxt.Name(body.TypeOf(x.Place)!) == "Dictionary<i32, Noisy>");
        var (literal, entries, argument) = (moved.Place.Root, body.Operands[moved.Rvalue.Start].Place.Root, Dropped(c, body, "Noisy.init(1)"));
        Assert.True(Precedes(body, literal, argument));
        Assert.False(Precedes(body, argument, literal));
        Assert.True(Precedes(body, argument, entries));
    }

    // SPEC 22.5.1 (DECISIONS R5-M144, R5-M145; PLAN G157 (32)): a failure of a Dictionary literal entry's insertion, its allocation included,
    // reports the entry's key expression, as its duplicate key does: each later entry's lookup (the first has none, SPEC 12.4.3, PLAN G442
    // U1), its literal's storage handle and its placement are located at its key (fail-before: the handle and the placement at its value).
    [Fact]
    public void ADictionaryLiteralsEntryInsertionIsLocatedAtItsKey()
    {
        var c = Compile("func key() -> i32 => 1\nfunc f() -> Dictionary<i32, i32> => [key(): 10, 2: 20]\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        var steps = body.Blocks.ToArray().Select(static x => x.Terminator)
            .Where(static x => x.Kind == MirTerminatorKind.Call && x.Callee.Symbol?.Name is "findEntry" or "placeEntry")
            .Select(x => x.Callee.Symbol!.Name + " " + c.SyntaxOf(x.Source.Syntax));
        Assert.Equal(
            ["placeEntry key()", "findEntry 2", "placeEntry 2"],
            steps);
    }

    // SPEC 22.10.4, 22.10.1 (PLAN G157 (35)): a $tryWrite evaluates an embedded expression only after a test that its
    // adapter is healthy: a first segment that is an expression follows the adapter's status, and a text's write returns the recorded failure
    // itself, so a text first needs none (fail-before: next() ran first, on an adapter that may have failed already).
    [Theory]
    [InlineData("\\(next())x", new[] { "status", "next", "write" })]
    [InlineData("x\\(next())", new[] { "write", "next", "write" })]
    public void ATryWritesFirstExpressionFollowsItsAdaptersStatus(string literal, string[] calls)
    {
        var body = Body("func next() -> i32 => 1\nfunc f(w: uniq/Utf8Writer) -> Result<(), BufferFull> => $tryWrite(w, \"" + literal + "\")\n", "f");
        Assert.Equal(calls, HealthyPath(body, calls.Length));

        // The first test's failure arm reaches the result's status without the expression (SPEC 22.10.4).
        var failed = new List<string>();
        var first = Array.FindIndex(body.Blocks.ToArray(), static x => x.Terminator.Kind == MirTerminatorKind.SwitchInt);
        for (var block = body.Blocks[first].Terminator.Target; block >= 0 && body.Blocks[block].Terminator.Kind != MirTerminatorKind.Return;)
        {
            var terminator = body.Blocks[block].Terminator;
            if (terminator.Kind == MirTerminatorKind.Call)
            {
                failed.Add(terminator.Callee.Symbol!.Name);
            }

            block = terminator.Target;
        }

        Assert.Equal(["status"], failed);
    }

    // SPEC 22.10.4, 14.10.3 (PLAN G410; DECISIONS R4-M62): a $tryWrite's writer is evaluated first; one of Type Never is the Never value,
    // which its status and writes take as it is, so its writes and embedded expressions are built in their order where only the checks
    // continue, and A1 checks them as with a real writer, and its result, a call's, is placed; the last row's real writer (`w`, a
    // `uniq/Utf8Writer` parameter) has its writes built and checked the same way. Each row: the parameters, the statements
    // around the write (WRITE), its writer and literal, then A1's problems; the MIR layer observes the rule, the body's write calls and A1's
    // records (fail-before: the builder went to the result at the Never writer, building no write, so A1 reported nothing at b or u and
    // UninitializedPlace_Kd at r).
    [Theory]
    [InlineData("", "let b = Box.init()\n    eat(b@move)\n    _ = WRITE\n    return 0", "do => return 7", "\\(b)", "MovedPlace_Kd b")]
    [InlineData("", "let b = Box.init()\n    eat(b@move)\n    _ = WRITE\n    return 0", "$abort(\"w\")", "\\(b)", "MovedPlace_Kd b")]
    [InlineData("c: bool", "if c\n        let u: i32 = fail()\n        _ = WRITE\n    return 0", "do => return 7", "\\(u)", "UninitializedPlace_Kd u")]
    [InlineData("", "let b = Box.init()\n    _ = WRITE\n    return 0", "do => return 7", "\\(b)", "")]
    [InlineData("", "let r = WRITE\n    match r\n        .Ok(_) => return 1\n        .Err(_) => return 2", "do => return 7", "\\(42)", "")]
    [InlineData("w: uniq/Utf8Writer", "let b = Box.init()\n    _ = WRITE\n    return 0", "w", "\\(b)x\\(b)", "")]
    public void ATryWritesWritesAreBuiltWithANeverOrARealWriter(string parameters, string statements, string writer, string literal, string problems)
    {
        var c = Compile("struct Box\n    Self is Utf8Format\n    public init() => ()\n" +
            "    public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => $tryWrite(writer, \"v\")\n" +
            $"func eat(b: Box) => ()\nfunc fail() -> Never => $abort(\"f\")\nfunc f({parameters}) -> i32\n    " +
            statements.Replace("WRITE", $"$tryWrite({writer}, \"{literal}\")", StringComparison.Ordinal) + "\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        Assert.Contains(body.Blocks.ToArray(), static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "write" });
        Assert.Equal(
            problems.Split('|', StringSplitOptions.RemoveEmptyEntries),
            program.Problems.All.ToArray().Where(static x => x.Code is DiagnosticCode.MovedPlace_Kd or DiagnosticCode.UninitializedPlace_Kd)
                .Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}"));
    }

    // SPEC 22.10.4, 15.1.5, 15.6.7 (DECISIONS R9-M37): a $tryWrite's writer is each call's prepared input, which the builder forms at the
    // $tryWrite (its writer operand's span): each write's a two-phase exclusive Reborrow of the writer's referent, the status's a shared
    // one (fail-before: formed at the writer node Binding made, another site).
    [Fact]
    public void ATryWritesWriterIsReborrowedAtEachCallsPreparedPosition()
    {
        var body = Body("func f(w: uniq/Utf8Writer) -> Result<(), BufferFull> => $tryWrite(w, \"a\\(1)\")\n", "f");
        var at = body.Blocks.ToArray().First(static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "status" }).Terminator.Source.Syntax;
        Assert.Equal(
            [MirRefKind.TwoPhaseUniq, MirRefKind.TwoPhaseUniq, MirRefKind.Shared],
            body.Statements.ToArray().Where(x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref } && x.Source.Syntax.Equals(at))
                .Select(static x => (MirRefKind)x.Rvalue.Op));
    }

    // SPEC 22.10.3, 22.10.5 (DECISIONS R5-M133; R8-W2 c1, c2b): before each write position an owning interpolation stores its hint, the
    // term of the later literal bytes and values' Types, into the writer's Field Utf8Writer.hint: an Integer where it folds, as in every
    // closed body, else a Length its instance decides (the generic row); then the position's write: a value's is its write; a literal
    // segment's is no write but its text's constant record through the library, Utf8Writer.deferLiteral where a value follows in the
    // template, else string's built-in format, and so is an embedded string literal's (as if written: a constant has no effect). Each is
    // tested, so text alone has the failed block too (fail-before: each hint was a FormatSegment step over the later bytes and a token of
    // the later values' Types; before c1 the text was its operand too; before R5-M133 each literal was a write<string>). A $tryWrite's text
    // stays a write (above).
    [Theory]
    [InlineData(
        "func f(n: i32) -> string => \"n=\\(n)!\"\n",
        new[] { "heap", "writer", "hint 12", "deferLiteral \"n=\"", "hint 1", "write", "hint 0", "format \"!\"", "finish", "intoString" })]
    [InlineData(
        "func f(n: i32) -> string => \"\\(\"lit\")\\(n)\"\n",
        new[] { "heap", "writer", "hint 11", "deferLiteral \"lit\"", "hint 0", "write", "finish", "intoString" })]
    [InlineData(
        "func f() -> string => \"\\(\"only\")\"\n",
        new[] { "heap", "writer", "hint 0", "format \"only\"", "finish", "intoString" })]
    [InlineData(
        "func f() -> string => \"x\\(\"y\")z\"\n",
        new[] { "heap", "writer", "hint 2", "format \"x\"", "hint 1", "format \"y\"", "hint 0", "format \"z\"", "finish", "intoString" })]
    [InlineData(
        "func f(n: i32) -> string => \"a\\(\"b\")\\(n)\"\n",
        new[] { "heap", "writer", "hint 12", "deferLiteral \"a\"", "hint 11", "deferLiteral \"b\"", "hint 0", "write", "finish", "intoString" })]
    [InlineData(
        "func f<T is Utf8Format>(a: ref/string, b: ref/T) -> string\n    return \"\\(a)\\(b)\"\n",
        new[] { "heap", "writer", "hint (0 + hint(T))", "write", "hint 0", "write", "finish", "intoString" })]
    public void AnOwningInterpolationsLiteralTextIsALibraryCall(string source, string[] steps)
        => Assert.Equal(steps, HealthyPath(Body(source, "f"), int.MaxValue));

    // SPEC 22.7, 22.10.3, rule L (R8-W2 a2; consents C-180): a direct line is one expansion over one writer local of Binding's plan writer
    // Type. A constant term builds one form: the fixed one, a zero-filled region of exactly the literal bytes and the values' bounds
    // (2 + 11), Text.fixed, its writer, the writes, text() and writeLine(Utf8Slice); or the owning one (an unbounded value), Text.heap,
    // its writer, the writes, finish, intoString and writeLine(ref/string). A generic body's term (Len of the region) branches twice: both
    // buffers' calls and both ends, each once, around writes built once (fail-before: the stack form was FormatBuffer's region home, and
    // a generic line's MIR had no fixed form). The owning path is the healthy path here (the test's 0 arm).
    [Theory]
    [InlineData(
        "func f(n: i32) => Console.writeLine(\"n=\\(n)\")\n",
        "[13 of u8]",
        new[] { "fixed", "writer", "hint 11", "deferLiteral \"n=\"", "hint 0", "write", "text", "writeLine" },
        new[] { "deferLiteral", "fixed", "text", "write", "writeLine", "writer" })]
    [InlineData(
        "func f(s: ref/string) => Console.writeLine(\"s=\\(s)\")\n",
        null,
        new[] { "heap", "writer", "hint 0", "deferLiteral \"s=\"", "hint 0", "write", "finish", "intoString", "writeLine" },
        new[] { "deferLiteral", "finish", "heap", "intoString", "write", "writeLine", "writer" })]
#pragma warning disable SA1118 // The generic line's healthy path, wrapped at the 160-character line limit.
    [InlineData(
        "func f<T is Utf8Format>(v: ref/T)\n    Console.writeLine(\"v=\\(v)\")\n",
        "[(2 + bound(T)) of u8]",
        new[]
        {
            "fixed", "heap", "writer", "hint (0 + hint(T))", "deferLiteral \"v=\"", "hint 0", "write", "finish", "intoString", "writeLine",
        },
        new[] { "deferLiteral", "finish", "fixed", "heap", "intoString", "text", "write", "writeLine", "writeLine", "writer", "writer" })]
#pragma warning restore SA1118
    public void ADirectLineIsOneExpansionOverOneWriter(string source, string? region, string[] healthy, string[] calls)
    {
        var body = Body(source, "f");
        Assert.Equal(healthy, HealthyPath(body, int.MaxValue));
        Assert.Equal(calls, body.Blocks.ToArray().Where(static x => x.Terminator.Kind == MirTerminatorKind.Call).Select(x => Step(body, x.Terminator).Split(' ')[0])
            .Where(static x => x != "Fail").Order(StringComparer.Ordinal));
        Assert.Equal(region, Enumerable.Range(0, body.Locals.Length).Select(x => body.Locals[x].Type!)
            .Where(static x => x.Kind == BoundTypeKind.FixedArray).Select(TyCtxt.Name).SingleOrDefault());
        var writers = Enumerable.Range(0, body.Locals.Length).Where(x => body.Locals[x].Type!.Symbol?.LibraryDeclaration == KimiDeclarationId.Utf8Writer);
        Assert.Single(writers); // One writer local, both arms' (consent 1).
    }

    // SPEC 22.10.5 (DECISIONS R8-M24 as amended at R8-W2 c3b): an owning interpolation's buffer is the plan's first call, Text.heap, of the
    // constant capacity 0. A generic direct line makes both buffers before its first branch, Text.fixed over the region, whose Len the
    // branch's test read first, then Text.heap, and each arm makes only the writer; so each end reads a buffer initialized on every path,
    // and the owning buffer's one Drop is MirDrops' ordinary flagged one, since the owning end's intoString moves it (R8-W2 c3a; at c3b
    // Keep, with no flag) (fail-before: FormatBuffer of the instance's estimate; each buffer made in its arm, the fixed end's read
    // accepted by A1's rule for a temp).
    [Fact]
    public void AGenericLinesBuffersAreMadeBeforeItsFirstBranch()
    {
        var program = Compile("func f<T is Utf8Format>(v: ref/T)\n    Console.writeLine(\"v=\\(v)\")\n").BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Problems.All.ToArray());
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        int Next(int block, List<string> calls)
        {
            for (; body.Blocks[block].Terminator is { Kind: MirTerminatorKind.Call or MirTerminatorKind.Goto } terminator; block = terminator.Target)
            {
                if (terminator.Kind == MirTerminatorKind.Call)
                {
                    calls.Add(Step(body, terminator));
                }
            }

            return block;
        }

        var before = new List<string>();
        var branch = body.Blocks[Next(0, before)].Terminator;
        Assert.Equal(MirTerminatorKind.SwitchInt, branch.Kind);
        Assert.Equal(["fixed", "heap"], before);
        var heap = body.Blocks.ToArray().Single(x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "heap" }).Terminator;
        Assert.Equal(MirConstKind.Integer, body.Consts[body.Operands[heap.Start].Arg].Kind);
        Assert.Equal(Int128.Zero, body.Consts[body.Operands[heap.Start].Arg].Bits);
        foreach (var arm in new[] { Assert.Single(body.Cases.Slice(branch.Start, branch.Count).ToArray()).Target, branch.Target })
        {
            var calls = new List<string>();
            _ = Next(arm, calls);
            Assert.Equal("writer", calls[0]); // Each arm makes only the writer (Text.writer's call, R8-W2 b2-1); the writes follow their join.
        }

        var lines = MirDumpTest.Unsited(program, body).Split('\n').Select(static x => x.TrimStart(' ', '*')).ToArray();
        Assert.Equal(["flags 1"], lines.Where(static x => x.StartsWith("flags", StringComparison.Ordinal)));
        Assert.Single(lines, x => x.StartsWith($"drop _{heap.Place.Root} ", StringComparison.Ordinal) && x.Contains("[flag f0]", StringComparison.Ordinal));
    }

    // SPEC 22.7, 22.10.2, 22.10.3 (R8-W2 b2-1; the Middle's C-330 note N3, its twin g2): a direct line embedded in another formatting
    // plan is its own expansion inside that plan's writes: the outer plan's buffer and its writer, then, where the embedded expression
    // is evaluated, the inner line's region of exactly its bytes, Text.fixed, its own Text.writer call, its writes and its end, then the
    // outer write of the line's Unit ("()"); the outer position's hint is stored before its expression is evaluated (the builder's
    // order, which no program observes). Rows labelled from SPEC before running, both valid, without a finding or a problem: a line in
    // a line, two regions (1 + 2 and 1 + 11 bytes) and two writers over two FixedBuffers; a line in an owning interpolation, the
    // HeapBuffer's writer and the FixedBuffer's (the nested rows above embed an owning interpolation, whose line never reaches Erase).
    [Theory]
    [InlineData(
        "func f(n: i32) => Console.writeLine(\"o\\(Console.writeLine(\"i\\(n)\"))\")\n",
        new[] { "[3 of u8]", "[12 of u8]" },
        new[] { "FixedBuffer", "FixedBuffer" },
        new[] { "fixed", "writer", "hint 2", "deferLiteral \"o\"", "hint 0", "fixed", "writer", "hint 11", "deferLiteral \"i\"", "hint 0", "write", "text", "writeLine", "write", "text", "writeLine" })]
    [InlineData(
        "func f(n: i32) -> string => \"a\\(Console.writeLine(\"m=\\(n)\"))b\"\n",
        new[] { "[13 of u8]" },
        new[] { "HeapBuffer", "FixedBuffer" },
        new[] { "heap", "writer", "hint 3", "deferLiteral \"a\"", "hint 1", "fixed", "writer", "hint 11", "deferLiteral \"m=\"", "hint 0", "write", "text", "writeLine", "write", "hint 0", "format \"b\"", "finish", "intoString" })]
    public void ADirectLineInsideAnotherPlanIsItsOwnExpansion(string source, string[] regions, string[] writers, string[] healthy)
    {
        var program = Compile(source).BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Problems.All.ToArray());
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        Assert.Equal(healthy, HealthyPath(body, int.MaxValue));
        var locals = Enumerable.Range(0, body.Locals.Length).Select(x => body.Locals[x].Type!).ToArray();
        Assert.Equal(regions, locals.Where(static x => x.Kind == BoundTypeKind.FixedArray).Select(TyCtxt.Name));
        Assert.Equal(writers, Regex.Matches(MirDumpTest.Unsited(program, body), @"= writer<(\w+)>\(").Select(static x => x.Groups[1].Value));
        Assert.Equal(writers.Length, locals.Count(static x => x.Symbol?.LibraryDeclaration == KimiDeclarationId.Utf8Writer)); // One writer local for each plan.
    }

    // SPEC 22.10.3, 22.9.3 (R8-W2 c3a): an owning interpolation's end is Utf8Writer.finish, the writer's last use, so its Loan on the buffer
    // ends there, then HeapBuffer.intoString of the moved buffer. Rows labelled from SPEC before running, none with a Binding issue: valid,
    // so accepted (22.10.3), an owning interpolation in a let, a generic body's owning instance and a nested one in a direct line; the
    // builder's shape written out (EndShape), the writer's status for its finish: valid with the writer's last use before intoString, and
    // exactly one Loan conflict with intoString moving the buffer while the writer is used after it, by its status or by a write. A guard,
    // not a fail-before row: rows 1-3, the interpolations, call FormatFinish on the base, which took the writer by move and gave no
    // problem, and only the three EndShape rows call no FormatFinish, so every row passes before c3a.
    [Theory]
    [InlineData("func f(x: i32) -> string\n    let t = \"a\\(x)b\"\n    return t@move\n", null)]
    [InlineData("func g<T is Utf8Format>(v: ref/T) -> string\n    return \"v=\\(v)\"\nfunc f() -> string => g(\"abc\")\n", null)]
    [InlineData("func f(x: i32) => Console.writeLine(\"o\\(\"i\\(x)\")\")\n", null)]
    [InlineData(EndShape + "    _ = writer.status()\n    let taken = (buffer@move).intoString()\n" + EndTaken, null)]
    [InlineData(EndShape + "    let taken = (buffer@move).intoString()\n    _ = writer.status()\n" + EndTaken, DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData(EndShape + "    let taken = (buffer@move).intoString()\n    _ = (writer@uniq).write(n)\n" + EndTaken, DiagnosticCode.ComparisonLoanConflict_Kd)]
    public void AnOwningEndTakesTheBufferAfterTheWritersLastUse(string source, DiagnosticCode? conflict)
    {
        var c = Compile(source);
        Assert.Empty(c.Binding.Issues);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Equal(conflict is { } code ? [code] : [], program.Problems.All.ToArray().Select(static x => x.Code));
    }

    // The builder's owning end written out (AnOwningEndTakesTheBufferAfterTheWritersLastUse): the buffer, its writer, a `var` for the
    // writer's uniq/Self methods (SPEC 7.3.3), and one write.
    private const string EndShape =
        "func f(n: i32) -> string\n    var buffer = Text.heap(0)\n    var writer = Text.writer(buffer@uniq)\n    _ = (writer@uniq).write(n)\n";

    // The owning end's string taken from intoString's Result (AnOwningEndTakesTheBufferAfterTheWritersLastUse).
    private const string EndTaken = "    match taken@move\n        .Ok(let s) => return s@move\n        .Err(_) => $abort(\"invalid\")\n";

    // DECISIONS R5-M133: an interpolation of text alone leaves the program analyzable, so a true error elsewhere in it is still reported
    // (fail-before: its unreachable failure block was a validator finding, and the analyses ran on no body).
    [Fact]
    public void TextAloneKeepsTheProgramsOtherErrors()
    {
        var program = Compile(
            "func touch(v: uniq/i32) => ()\nfunc f() -> string\n    var x = 1\n    let r = x@uniq\n    let s = \"a\\(x)b\"\n    touch(r)\n    return s@move\n" +
            "func only() -> string => \"\\(\"only\")\"\n").BuildMir();
        Assert.Empty(program.Findings);
        Assert.Contains(program.Problems.All.ToArray(), static x => x.Code == DiagnosticCode.ComparisonLoanConflict_Kd);
    }

    // The steps on a body's healthy path from its entry, at most count: a call's, a goto's or a Drop's target and a Result test's Ok arm
    // continue it. A block's hint stores (Hints) come before its call (Step).
    private static List<string> HealthyPath(MirBody body, int count)
    {
        var path = new List<string>();
        for (var block = 0; block >= 0 && path.Count < count;)
        {
            path.AddRange(Hints(body, body.Blocks[block]));
            var terminator = body.Blocks[block].Terminator;
            if (terminator.Kind == MirTerminatorKind.Call)
            {
                path.Add(Step(body, terminator));
            }

            block = terminator.Kind switch
            {
                MirTerminatorKind.SwitchInt => Assert.Single(body.Cases.Slice(terminator.Start, terminator.Count).ToArray(), static x => x.Value == 0).Target,
                MirTerminatorKind.Call or MirTerminatorKind.Goto or MirTerminatorKind.Drop => terminator.Target,
                _ => -1,
            };
        }

        return path;
    }

    // A call's step (HealthyPath): an intrinsic by its id; another call by its function's name, with the text of a constant record among
    // its operands (a literal position's).
    private static string Step(MirBody body, in MirTerminator call)
    {
        if (call.Callee.Kind == MirCalleeKind.Intrinsic)
        {
            return ((IntrinsicId)call.Callee.Arg).ToString();
        }

        var records = body.Operands.Slice(call.Start, call.Count).ToArray().Where(x => x.Kind == MirOperandKind.Const && body.Consts[x.Arg].IsRecord)
            .Select(x => $" \"{body.Consts[x.Arg].Value}\"");
        return call.Callee.Symbol!.Name + string.Concat(records);
    }

    // A block's stores of an owning interpolation's hint (R8-W2 c2b), the writer's Field Utf8Writer.hint, each a Use of a Const (asserted)
    // as `hint` and its constant: an Integer's value, or a Length's term as diagnostics spell it.
    private static IEnumerable<string> Hints(MirBody body, MirBlock block)
    {
        foreach (var statement in body.Statements.Slice(block.Start, block.Count).ToArray())
        {
            if (statement is { Kind: MirStatementKind.Assign, Place: { Projection: > 0 } place } &&
                body.Projections[place.Projection] is { Kind: MirProjectionKind.Field, Prefix: 0 } field &&
                body.Locals[place.Root].Type is { Symbol.LibraryDeclaration: KimiDeclarationId.Utf8Writer } writer &&
                field.Arg == AdtDef.IndexOf(writer, "hint"))
            {
                Assert.Equal(MirRvalueKind.Use, statement.Rvalue.Kind);
                var operand = body.Operands[statement.Rvalue.Start];
                Assert.Equal(MirOperandKind.Const, operand.Kind);
                var constant = body.Consts[operand.Arg];
                yield return "hint " + (constant.Kind == MirConstKind.Length ? TyCtxt.Name((BoundLength)constant.Value!) : $"{constant.Bits}");
            }
        }
    }

    // A function f of the temporaries' program that runs a statement, built without validator findings.
    private static (Compilation C, MirBody Body) Temporaried(string statement)
    {
        var c = Compile(Temporaries + "func f(n: Option<i32>) -> Option<i32>\n    " + statement + "\n    return .Some(0)\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        return (c, program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f"));
    }

    // The one local a key names among those a body drops whole: a binding by its name, else a temp by its syntax or its Type.
    private static int Dropped(Compilation c, MirBody body, string key)
    {
        var dropped = body.Blocks.ToArray().Where(static x => x.Terminator is { Kind: MirTerminatorKind.Drop, Place.Projection: 0 })
            .Select(static x => x.Terminator.Place.Root).Distinct().ToArray();
        return dropped.Any(x => body.Locals[x].Name == key) ? Assert.Single(dropped, x => body.Locals[x].Name == key)
            : Assert.Single(dropped, x => TyCtxt.Name(body.Locals[x].Type!) == key || c.SyntaxOf(body.Locals[x].Source.Syntax).ToString() == key);
    }

    // Whether a body drops a local and, in the cleanup chain after some Drop of it (along Drops and Gotos), another; an assignment's Drop
    // of the old value, which the new value's write follows, starts no chain (SPEC 13.7.1).
    private static bool Precedes(MirBody body, int first, int then)
    {
        var blocks = body.Blocks.ToArray();
        foreach (var start in blocks.Where(x => x.Terminator is { Kind: MirTerminatorKind.Drop } drop && drop.Place.Root == first &&
            (body.Statements.Slice(blocks[drop.Target].Start, blocks[drop.Target].Count).ToArray() is not [{ Kind: MirStatementKind.Assign } write, ..]
            || write.Place != drop.Place)))
        {
            var seen = new HashSet<int>();
            for (var block = start.Terminator.Target; block >= 0 && seen.Add(block) && blocks[block].Terminator.Kind is MirTerminatorKind.Drop or
                MirTerminatorKind.Goto; block = blocks[block].Terminator.Target)
            {
                if (blocks[block].Terminator is { Kind: MirTerminatorKind.Drop } drop && drop.Place.Root == then)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The locals whose storage ends after a named one's, in the cleanup chain (along Drops and Gotos) that first ends it.
    private static IEnumerable<MirLocal> EndedAfter(MirBody body, string name)
    {
        var (blocks, statements, ended) = (body.Blocks.ToArray(), body.Statements.ToArray(), new List<MirLocal>());
        IEnumerable<MirLocal> Ends(MirBlock block) => statements.Skip(block.Start).Take(block.Count)
            .Where(static x => x.Kind == MirStatementKind.StorageDead).Select(x => body.Locals[x.Place.Root]);
        for (var at = Array.FindIndex(blocks, x => Ends(x).Any(x => x.Name == name)); at >= 0;
            at = blocks[at].Terminator is { Kind: MirTerminatorKind.Drop or MirTerminatorKind.Goto } next ? next.Target : -1)
        {
            ended.AddRange(Ends(blocks[at]));
        }

        return ended.SkipWhile(x => x.Name != name).Skip(1);
    }

    // Whether a body's runtime edges lead from one block to another.
    private static bool Reaches(MirBody body, int from, int to)
    {
        var reach = new MirReach();
        reach.Clear(body.Blocks.Length);
        reach.Walk(body, from, checks: false);
        return reach[to];
    }

    // Whether a location reads (Copies or Moves) or writes (assigns or borrows) a Place rooted at a local.
    private struct Uses(int local) : IMirUses
    {
        public bool Reads { get; set; }

        public bool Writes { get; set; }

        public readonly void Operand(in MirOperand operand)
        {
        }

        public void Place(MirPlace place, MirAccess access, MirRefKind kind)
        {
            if (place.Root == local)
            {
                this.Reads |= (access & (MirAccess.Reads | MirAccess.Moves)) != 0;
                this.Writes |= (access & (MirAccess.Writes | MirAccess.Borrows)) != 0;
            }
        }

        public readonly void Effect(MirEffect effects, int site)
        {
        }
    }
}
