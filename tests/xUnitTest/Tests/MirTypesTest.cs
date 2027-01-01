// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>The Type facts A5 reads (docs/dev/DECISIONS.md R4-M36, R4-M147): what destructions may observe of what values hold
/// (<see cref="MirTypes.Observation"/>), and the callables a value hands a callee (TyCtxt.HandedCallables, R4-M154), over the parameter
/// Types of one function.</summary>
public sealed partial class MirTypesTest(ITestOutputHelper output)
{
    private const string Types = "struct Plain\n    var n: i32\nstruct Holder {origin a}\n    let r: ref{a}/i32\n" +
        "struct Logger {origin sink}\n    let out: uniq{sink}/i32\n    drop\n        _ = self.out@follow\n" +
        "open struct Base\n    var n: i32\nstruct Chain\n    var next: Option<obj/Chain>\nstruct Tree\n    var children: Array<Tree>\n" +
        "struct Nest<T>\n    var value: T\n    var next: Option<rc/Nest<(T, T)>>\n" +
        "struct Forest {origin a}\n    let r: ref{a}/i32\n    var children: Array<Forest{a}>\n" +
        "struct Table\n    var rows: Dictionary<i32, Table>\nstruct Logged\n    var n: i32\n    var children: Array<Logged>\n    drop\n        _ = self.n\n";

    // SPEC 16.3, 23.1.1 (DECISIONS R7-M149, R4-M153's revision 3): the need walk enters a Type at the shallowest depth it meets it, so a
    // Type met past the bound (40 levels down a Tuple of i32) and entered within it beside (8 levels down, the deep one's tail being the
    // shallow one's Type) is no Deep part: nothing needs a drop, the deep component first or last (a walk that met each Type once per
    // query would answer may-need where the deep one comes first).
    [Fact]
    public void ATypeMetPastAndWithinTheBoundNeedsNoDropInEitherOrder()
    {
        var deep = new string('(', 40) + "i32" + string.Concat(Enumerable.Repeat(", i32)", 40));
        var shallow = new string('(', 8) + "i32" + string.Concat(Enumerable.Repeat(", i32)", 8));
        var (body, c) = Probe($"func probe(deepFirst: ({deep}, {shallow}), shallowFirst: ({shallow}, {deep}))\n    return\n");
        var entered = new Dictionary<BoundType, byte>(ReferenceEqualityComparer.Instance);
        Assert.Equal(
            [("deepFirst", false), ("shallowFirst", false)],
            Parameters(body).Select(x => (x.Name, MirTypes.MayNeedDrop(c.Types, x.Type, [], entered))).ToArray());
    }

    // SPEC 23.1.1, 23.1.2 (DECISIONS R4-M153's revision 3): a walk's answer is the Join of its parts' outcomes, the same in every order of
    // a Tuple's components, an Array element's components and a struct's Fields. Beside a part past the bound (deep, a Tuple of i32
    // nested 40 deep: Deep alone) a decided part is the answer before and after it (Observation: a Logger, whose drop observes;
    // MayNeedDrop, DECISIONS R7-M149: true where a part decides, a string, whose release runs, or an abstract part, whose instance
    // decides, or where a Type stays past the bound, the deep part alone at 40), and a Limit part outranks it (an abstract part not proven
    // Copy). At depth 10 nothing is past the bound (deep: none) and each answer is the same.
    [Theory]
    [InlineData(40)]
    [InlineData(10)]
    public void AWalksAnswerIsTheSameInEveryOrderOfItsParts(int depth)
    {
        var deep = new string('(', depth) + "i32" + string.Concat(Enumerable.Repeat(", i32)", depth));
        var past = depth > 32 ? "Deep" : "None";
        var observed = Rows("o", "Logger", "T", "Decided", "Limit", past);
        var dropped = Rows("n", "string", "T", "True", "True", (depth > 32).ToString());
        var parts = observed.Concat(dropped);
        var (body, c) = Probe(
            "struct Two<A, B>\n    var a: A\n    var b: B\n" +
            $"func probe<T>({string.Join(", ", parts.Select(static x => $"{x.Name}: {x.Type}"))})\n    return\n");
        var entered = new Dictionary<BoundType, byte>(ReferenceEqualityComparer.Instance);
        Assert.Equal(
            parts.Select(static x => (x.Name, x.Answer)).ToArray(),
            Parameters(body).Select(x => (x.Name, Answer(x.Name[0], x.Type))).ToArray());

        string Answer(char walk, BoundType type) => walk == 'o'
            ? MirTypes.Observation(type, [], c.Types, body.Key.Decl, entered).ToString()
            : MirTypes.MayNeedDrop(c.Types, type, [], entered).ToString();

        // Each container of each order of a decided part (D) or a Limit part (L) and the deep part (P), and the deep part alone (deepAnswer).
        (string Name, string Type, string Answer)[] Rows(string walk, string decided, string limit, string decidedAnswer, string limitAnswer, string deepAnswer)
        {
            (string Name, string Format)[] containers = [("Tuple", "({0}, {1})"), ("Array", "Array<({0}, {1})>"), ("Field", "Two<{0}, {1}>")];
            (string Name, string First, string Second, string Answer)[] orders =
                [("DP", decided, deep, decidedAnswer), ("PD", deep, decided, decidedAnswer), ("LP", limit, deep, limitAnswer), ("PL", deep, limit, limitAnswer)];
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return
            [
                .. containers.SelectMany(x => orders.Select(o => ($"{walk}{x.Name}{o.Name}", string.Format(culture, x.Format, o.First, o.Second), o.Answer))),
                ($"{walk}Deep", deep, deepAnswer),
            ];
        }
    }

    // SPEC 15.6.6, 16.3.3: destroying a value observes what it holds where its destruction runs a user drop (Logger, also as an element
    // or a Sealed handle's payload), destroys a Function value, or releases a handle whose payload is not Sealed; an abstract part not
    // proven Copy, whose instance decides, is the Limit (DECISIONS R4-M147); a Sealed recursive handle ends. A part past the walk's depth
    // bound, also below a growing recursive handle, is Deep (DECISIONS R4-M153). An observing part is the decided answer (MirOutcome).
    // A fixed array of constant length 0 observes nothing (SPEC 4.1: it destroys nothing), one Logger does.
    [Fact]
    public void DestructionObservesUserDropsAndUnknownParts()
    {
        var (body, c) = Probe(
            "func probe<T, C>(holder: Holder, logger: Logger, loggers: Array<Logger>, owned: obj/Logger, shared: rc/Plain, atomic: arc/Plain, " +
            "based: obj/Base, action: () -> (), value: T, copied: C, chain: Chain, tree: Tree, forest: Forest, table: Table, logged: Logged, " +
            "nest: Nest<i32>, none: [0 of Logger], one: [1 of Logger])\n    C is Copy\n    return\n");
        var entered = new Dictionary<BoundType, byte>(ReferenceEqualityComparer.Instance);
        Assert.Equal(
            [("holder", "None"), ("logger", "Decided"), ("loggers", "Decided"),
                ("owned", "Decided"), ("shared", "None"), ("atomic", "None"),
                ("based", "Decided"), ("action", "Decided"), ("value", "Limit"),
                ("copied", "None"), ("chain", "None"), ("tree", "None"), ("forest", "None"),
                ("table", "None"), ("logged", "Decided"), ("nest", "Deep"), ("none", "None"), ("one", "Decided")],
            Parameters(body).Select(x => (x.Name, MirTypes.Observation(x.Type, [], c.Types, body.Key.Decl, entered).ToString())).ToArray());
    }

    // SPEC 4.9.6, 15.6.6: a library Type's `drop` is not user-defined: it observes what destroying the Type's arguments does, in each of the
    // three standard owning iterators and beside another part. A part past the walk's bound below it (deep) is decided, where the same
    // part of an Array is Deep.
    [Fact]
    public void ALibraryDropObservesWhatDestroyingItsTypeArgumentsDoes()
    {
        var deep = new string('(', 40) + "i32" + string.Concat(Enumerable.Repeat(", i32)", 40));
        var (body, c) = Probe(
            "func probe<T, C>(refs: ArrayOwningIterator<ref/i32>, loggers: ArrayOwningIterator<Logger>, actions: ArrayOwningIterator<() -> ()>, " +
            "value: ArrayOwningIterator<T>, copied: ArrayOwningIterator<C>, rows: DictionaryOwningIterator<string, ref/i32>, " +
            "logs: DictionaryOwningIterator<string, Logger>, pair: FixedArrayOwningIterator<ref/i32, [2 of ref/i32]>, " +
            "logged: FixedArrayOwningIterator<Logger, [2 of Logger]>, nested: ArrayOwningIterator<ArrayOwningIterator<Logger>>, " +
            $"beside: (ArrayOwningIterator<ref/i32>, Logger), past: ArrayOwningIterator<{deep}>, array: Array<{deep}>)\n    C is Copy\n    return\n");
        var entered = new Dictionary<BoundType, byte>(ReferenceEqualityComparer.Instance);
        Assert.Equal(
            [("refs", "None"), ("loggers", "Decided"), ("actions", "Decided"), ("value", "Limit"), ("copied", "None"), ("rows", "None"), ("logs", "Decided"),
                ("pair", "None"), ("logged", "Decided"), ("nested", "Decided"), ("beside", "Decided"), ("past", "Decided"), ("array", "Deep")],
            Parameters(body).Select(x => (x.Name, MirTypes.Observation(x.Type, [], c.Types, body.Key.Decl, entered).ToString())).ToArray());
    }

    // SPEC 4.1, 16.3.2 (R8-X1 U3): a fixed array of constant length 0 has no element, so destroying it destroys nothing whatever its
    // element is, and a Tuple, an Option or a struct whose only part that may need a drop is one needs none; one element, a symbolic
    // length (which may be other than 0) and an Array of them (its storage) may.
    [Fact]
    public void AFixedArrayWithoutAnElementDestroysNothing()
    {
        var (body, c) = Probe(
            "struct Empty {origin a}\n    var none: [0 of Logger{a}]\n" +
            "func probe<length N>(none: [0 of Logger], pair: ([0 of Logger], i32), maybe: Option<[0 of Logger]>, empty: Empty, " +
            "one: [1 of Logger], many: [N of Logger], array: Array<[0 of Logger]>)\n    return\n");
        var entered = new Dictionary<BoundType, byte>(ReferenceEqualityComparer.Instance);
        Assert.Equal(
            [("none", false), ("pair", false), ("maybe", false), ("empty", false), ("one", true), ("many", true), ("array", true)],
            Parameters(body).Select(x => (x.Name, MirTypes.MayNeedDrop(c.Types, x.Type, [], entered))).ToArray());
    }

    // SPEC 15.6.4, 8.10 (β′; DECISIONS R4-M154): the callables a value hands a callee's body that holds it (TyCtxt.HandedCallables) are its
    // Function parts at any depth: a Function value, in a Tuple, an Option, an Array and a struct's Field; Origin-free data holds none, and
    // a growing recursive Type ends at the walk's bound.
    [Fact]
    public void AValueHandsTheCallablesItsPartsHold()
    {
        var (body, c) = Probe("struct Maker<E>\n    var make: (E) -> i32\n" +
            "func probe(action: () -> (), pair: ((i32) -> i32, i32), maybe: Option<() -> ()>, many: Array<(i32) -> ()>, maker: Maker<i32>, " +
            "plain: Plain, nest: Nest<i32>)\n    return\n");
        Assert.Equal(
            [("action", 1), ("pair", 1), ("maybe", 1), ("many", 1), ("maker", 1), ("plain", 0), ("nest", 0)],
            Parameters(body).Select(x => (x.Name, c.Types.HandedCallables(x.Type, out _).Length)).ToArray());
    }

    // V16 (DECISIONS R4-M58): the destruction walk enters each Type once per query, so a Type several parts share, nested pairs 25 deep
    // (2^25 leaves as a tree), is walked in work linear in its distinct Types, and so are the facts over it and the analyses of a body
    // that holds one.
    [Fact]
    public void ADestructionWalkIsLinearInDistinctTypes()
    {
        var text = new StringBuilder("struct P0\n    var a: i32\n    var b: i32\n");
        for (var i = 1; i <= 24; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct P{i}\n    var a: P{i - 1}\n    var b: P{i - 1}\n");
        }

        var (body, c) = Probe(text.Append("func probe(pairs: P24)\n    var local: P24 = pairs@move\n    return\n").ToString());
        var pairs = Parameters(body).Single().Type;
        var seen = new HashSet<BoundType>(ReferenceEqualityComparer.Instance);
        var walk = new Walk(seen);
        Assert.False(MirTypes.Destruction(c.Types, pairs, [], ref walk));
        Assert.Equal((26, 51), (seen.Count, walk.Met)); // P24..P0 and i32; each struct's two Fields met once each.
        Assert.False(MirTypes.MayNeedDrop(c.Types, pairs, [], new(ReferenceEqualityComparer.Instance)));
        Assert.True(MirTypes.Observation(pairs, [], c.Types, body.Key.Decl, new(ReferenceEqualityComparer.Instance)).IsNone);
    }

    // V16 (DECISIONS R4-M153's revision 3): an outcome walk enters a Type again only where it meets it shallower than before (MirDepths),
    // at most once per depth within the bound, so a Type DAG whose shared parts lie at many depths, Fibonacci structs 60 deep (F(60) paths
    // as a tree), is walked in work linear in its distinct Types; the first path the walk takes passes the bound, but every F lies within
    // 30 levels of the root, so no part's Type is left unentered and nothing is Deep.
    [Fact]
    public void AnOutcomeWalkEntersATypeAtMostOncePerDepth()
    {
        var text = new StringBuilder("struct F0\n    var a: i32\nstruct F1\n    var a: F0\n    var b: i32\n");
        for (var i = 2; i <= 60; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct F{i}\n    var a: F{i - 1}\n    var b: F{i - 2}\n");
        }

        var (body, c) = Probe(text.Append("func probe(f: F60)\n    return\n").ToString());
        var f = Parameters(body).Single().Type;
        var entered = new Dictionary<BoundType, byte>(ReferenceEqualityComparer.Instance);
        var walk = new DepthWalk(entered);
        Assert.False(MirTypes.Destruction(c.Types, f, [], ref walk));
        output.WriteLine($"entered {walk.Entered} times over {entered.Count} Types");
        Assert.Equal((62, false), (entered.Count, walk.Past)); // F60..F0 and i32.
        Assert.InRange(walk.Entered, 62, 33 * 62);
        Assert.True(MirTypes.Observation(f, [], c.Types, body.Key.Decl, entered).IsNone);
    }

    // SPEC 4.6.1-4.6.2, 8.15.3 (DECISIONS R8-M13; PLAN G597): where a range key's view starts, by the Type that decides it, the start
    // boundary's of the library's Range or ClosedRange, else the key's own. It starts at its receiver's storage where that boundary is
    // Start, whatever the end (full, to, closed); it is open where the deciding Type stands for any Type of an instance (r; from, both and
    // closedFrom, whose own IsAbstract is false); else it displaces: another boundary, though the key holds a parameter (at) or ends at
    // End (back, last), a resolved range, a Type that is no range (other) and one that did not bind (fail-before: R8-M13's two-valued
    // answer read every open key as displacing).
    [Fact]
    public void ARangeKeysStartIsItsStartBoundarysDecision()
    {
        var (body, _) = Probe(
            "func probe<R, S, E>(r: R, from: Range<S, End>, both: Range<S, E>, closedFrom: ClosedRange<S, i32>, full: Range<Start, End>, " +
            "to: Range<Start, E>, closed: ClosedRange<Start, i32>, at: Range<i32, E>, back: Range<FromEnd<i32>, End>, last: Range<End, End>, " +
            "resolved: ResolvedRange, other: i32) -> ()\n    R is PositionRange\n    S is Position\n    E is Position\n    return ()\n");
        Assert.Equal(
            [("r", null), ("from", null), ("both", null), ("closedFrom", null), ("full", true), ("to", true), ("closed", true), ("at", false),
                ("back", false), ("last", false), ("resolved", false), ("other", false)],
            Parameters(body).Select(static x => (x.Name, MirTypes.StartsAtStorage(x.Type))));
        Assert.All(Parameters(body).Where(static x => x.Name is "from" or "both" or "closedFrom"), static x => Assert.False(x.Type.IsAbstract));
        Assert.False(MirTypes.StartsAtStorage(null));
    }

    // R4-M36, R4-M116: every local Type of every library body (the library check's root range, PLAN G951 U2-T) is classified and none is
    // deep. The output gives the counts.
    [Fact]
    public void LibraryTypesClassify()
    {
        var c = MirBuildTest.Compile("public func main() => ()\n");
        var entered = new Dictionary<BoundType, byte>(ReferenceEqualityComparer.Instance);
        var (locals, observing) = (0, 0);
        foreach (var body in new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1).Bodies)
        {
            foreach (var local in body.Locals.ToArray())
            {
                var observation = MirTypes.Observation(local.Type, [], c.Types, body.Key.Decl, entered);
                Assert.False(observation.IsDeep, $"{body.Key.Decl?.Name}: {local.Name}");
                (locals, observing) = (locals + 1, observing + (observation.IsNone ? 0 : 1));
            }
        }

        output.WriteLine($"library locals {locals}: observing {observing}");
        Assert.True(observing > 0);
    }

    // SPEC 13.3.3 (DECISIONS R5-M126): MIR's pairing of the table (MirTypes.ArithmeticOperation) and Binding's
    // ArithmeticContractSyntax.Operator, composed with the MIR builder's operator for that token, agree: each Contract with a built-in
    // witness on i32 has the MIR operation the builder writes for its operator on i32 operands, one each; any other Contract, a comparison
    // or a Left one, has none.
    [Fact]
    public void TheBuiltinArithmeticRowsAreTheBuildersOperators()
    {
        var contracts = Enum.GetValues<KimiDeclarationId>().Where(static x => TyCtxt.HasBuiltinArithmetic(BoundType.Primitives["i32"], x)).ToArray();
        Assert.Equal(6, contracts.Length);
        foreach (var contract in contracts)
        {
            var token = ArithmeticContractSyntax.Operator(contract);
            var spelling = token switch
            {
                KotoKind.Plus => "+",
                KotoKind.Minus or KotoKind.PrefixMinus => "-",
                KotoKind.Asterisk => "*",
                KotoKind.Slash => "/",
                KotoKind.Percent => "%",
                _ => throw new InvalidOperationException($"{contract} has no operator."),
            };
            var source = token == KotoKind.PrefixMinus ? $"func f(a: i32) -> i32 => {spelling}a\n" : $"func f(a: i32, b: i32) -> i32 => a {spelling} b\n";
            var body = Assert.Single(MirBuildTest.Compile(source).BuildMir().Bodies.ToArray(), static x => x.Key.Decl?.Name == "f");
            var rvalue = Assert.Single(body.Statements.ToArray(), static x => x.Rvalue.Kind is MirRvalueKind.BinaryOp or MirRvalueKind.UnaryOp).Rvalue;
            Assert.Equal((rvalue.Kind, rvalue.Op), MirTypes.ArithmeticOperation(contract));
        }

        Assert.Equal(contracts.Length, contracts.Select(static x => MirTypes.ArithmeticOperation(x)).Distinct().Count());
        var others = Enum.GetValues<KimiDeclarationId>().Except(contracts);
        Assert.All(others, static x => Assert.Throws<InvalidOperationException>(() => MirTypes.ArithmeticOperation(x)));
    }

    private static (MirBody Body, Compilation Compilation) Probe(string function)
    {
        var c = MirBuildTest.Compile(Types + function);
        Assert.True(c.Binding.Issues.Count == 0, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        return (program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "probe"), c);
    }

    // The Arg locals after the return local, in parameter order.
    private static IEnumerable<(string Name, BoundType Type)> Parameters(MirBody body)
        => body.Locals.ToArray().Skip(1).TakeWhile(static x => x.Kind == MirLocalKind.Arg).Select(static x => (x.Name!, x.Type!));

    // A walk that reports nothing and counts the Types it meets, each a First call.
    private struct Walk(HashSet<BoundType> seen) : IMirDestruction
    {
        public int Met { get; private set; }

        public bool First(BoundType type, int depth)
        {
            this.Met++;
            return seen.Add(type);
        }

        public readonly bool Visit(BoundType type, int depth) => false;

        public readonly bool Deep(BoundType type) => false;
    }

    // A walk that reports nothing and counts the Types it enters by the outcome walks' memo (MirDepths).
    private struct DepthWalk(Dictionary<BoundType, byte> entered) : IMirDestruction
    {
        public int Entered { get; private set; }

        public readonly bool Past => MirDepths.StaysPast(entered);

        public bool First(BoundType type, int depth)
        {
            var enters = MirDepths.Enter(entered, type, depth);
            this.Entered += enters ? 1 : 0;
            return enters;
        }

        public readonly bool Visit(BoundType type, int depth) => false;

        public readonly bool Deep(BoundType type)
        {
            MirDepths.Meet(entered, type);
            return false;
        }
    }
}
