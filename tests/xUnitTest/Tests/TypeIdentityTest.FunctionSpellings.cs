// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.2.3 (Common Function Type), 15.3.4: a Function Type quantifies the Origins of its inputs' borrows, so each writing of one Type names Origins of
// its own, and all of them are one Type to a scope's premises: what is said of a Type over the one spelling is said of it over every other.
public partial class TypeIdentityTest
{
    private const string FunctionSpellings = "contract W<A>\n    associate I\ncontract W2<A>\n    associate J is W<A>\ncontract K<A>\n    associate L\ncontract Flag\nfunc need<Y is Flag>(y: ref/Y) -> i32\n    return 0\n";

    // Each valid program (-v) names the Type by a second spelling of `one`, its invalid twin (-i) by another Type or with the premise gone that makes the
    // two one: another component, a free Origin where the first quantifies one, a result's Origin, a nested Function Type, a closed one, a Type equal by a
    // premise on either side, Origins proven equal, and the target of a pair layer that admits `owner` alone.
    public static TheoryData<string, string, string> FunctionSpellingRows()
    {
        const string Unproven = "UnprovenConstraint_Kd: return need(u)";
        var rows = new TheoryData<string, string, string>();
        foreach (var (row, types, one, valid, invalid, more, twin) in new[]
        {
            ("component", "A, B", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "(ref/i32, B) -> i32", string.Empty, string.Empty),
            ("free", "A, B", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "(ref{a}/i32, A) -> i32", string.Empty, string.Empty),
            ("result", "A, B", "(a: ref/i32, b: ref/i32) -> ref{a and b}/i32", "(a: ref/i32, b: ref/i32) -> ref{a and b}/i32", "(ref/i32, ref/i32) -> ref{static}/i32", string.Empty, string.Empty),
            ("nested", "A, B", "((ref/A) -> i32) -> i32", "((ref/A) -> i32) -> i32", "((ref/B) -> i32) -> i32", string.Empty, string.Empty),
            ("closed", "A, B", "(ref/i32) -> i32", "(ref/i32) -> i32", "(uniq/i32) -> i32", string.Empty, string.Empty),
            ("replaced", "A is B, B", "(ref/i32, A) -> i32", "(ref/i32, B) -> i32", "(ref/i32, B) -> i32", string.Empty, string.Empty),
            ("turned", "A is B, B", "(ref/i32, B) -> i32", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", string.Empty, string.Empty),
            ("equal", "A, B", "(ref/i32, ref{a}/A) -> i32", "(ref/i32, ref{b}/A) -> i32", "(ref/i32, ref{b}/A) -> i32", "\n    a outlives b\n    b outlives a", "\n    a outlives b"),
            ("target", "A, B, s/X", "(ref/i32, s/X) -> i32", "(ref/i32, X) -> i32", "(ref/i32, ref/X) -> i32", "\n    s is owner", "\n    s is owner"),
        })
        {
            rows.Add(row + "-v", FunctionSpellingUse(types, one, valid, more), string.Empty);
            rows.Add(row + "-i", FunctionSpellingUse(types.Replace("A is B", "A", StringComparison.Ordinal), one, invalid, twin), Unproven);
        }

        // The premise is a Contract's clause, whose Type no premise writes: the key of the asked one finds it.
        foreach (var (row, one, valid, invalid, types) in new[]
        {
            ("supplied", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "(ref/i32, B) -> i32", "A, B"),
            ("supplied-closed", "(ref/i32) -> i32", "(ref/i32) -> i32", "(uniq/i32) -> i32", "A, B"),
            ("supplied-turned", "(ref/i32, B) -> i32", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "A is B, B"),
        })
        {
            rows.Add(row + "-v", Supplied(one, valid, types), string.Empty);
            rows.Add(row + "-i", Supplied(one, invalid, "A, B"), Unproven);
        }

        // Two Function Types of one erased form say nothing of each other, whichever stands first, and one Type is not both.
        const string Free = "(ref/i32, ref{static}/i32) -> i32";
        const string Quantified = "(ref/i32, ref/i32) -> i32";
        const string Both = $"func f<T is {Quantified} and {Free}, A, U>(i: i32) -> i32";
        rows.Add("beside-v", $"{FunctionSpellings}func f<T is {Quantified}, A, U is {Free}>(i: i32) -> i32\n    return 0\npublic func main() => ()\n", string.Empty);
        rows.Add("beside-i", $"{FunctionSpellings}{Both}\n    return 0\npublic func main() => ()\n", $"InvalidConstraint_Kd: {Both}");

        // `associate J is W<A>` holds of a Type that a premise over another spelling gives J.
        const string Closed = "(ref/i32) -> i32";
        const string Conforming = $"struct S\n    Self is W<{Closed}>\n    associate W<{Closed}>.I is i32\n    public init() => ()\n";
        const string Bound = $"func f<T is W2<{Closed}>>(i: i32) -> i32\n    T.(W2<{Closed}>).J is S\n    return 0\npublic func main() => ()\n";
        rows.Add("bound-v", $"{FunctionSpellings}{Conforming}{Bound}", string.Empty);
        rows.Add("bound-i", $"{FunctionSpellings}struct S\n    public init() => ()\n{Bound}", "InvalidConstraint_Kd: func f<T is W2<(ref/i32) -> i32>>(i: i32) -> i32");
        return rows;

        static string Supplied(string one, string asked, string types)
            => $"{FunctionSpellings}contract Q<A>: W<A>\n    Self.(W<A>).I is Flag\nfunc f<T is Q<{one}> and W<{asked}>, {types}>(u: ref/T.(W<{asked}>).I) -> i32\n    return need(u)\npublic func main() => ()\n";
    }

    // SPEC 15.3.4, 15.4.3: a result `(ref/i32) -> Window<M>` gives its per-call Origin to `o`, so Window's clause is asked of a signature in which it stands
    // free, and holds or not for every choice of it: M's callbacks answer with a number that lives as long as the window's. No signature takes it for its
    // own, whichever writing of the shape is met first (`g` has one), and two writings that hold the same free one are one Type (given, levels).
    public static TheoryData<string, string, string> FreeOriginRows()
    {
        const string Own = "(ref/i32) -> ref/i32";
        const string Opened = "(ref/i32) -> Window<M>";
        const string Mapped = $"M is Mapper<{Own}>";
        const string Pair = "struct Pair {origin x, origin y}\n    public init() => ()\n";
        const string Inner = "struct Inner<M is Mapper<(ref/i32) -> Pair{x: p, y: r}>> {origin p, origin r}\n    M.(Mapper<(ref/i32) -> Pair{x: p, y: r}>).Out is Leaf\n    public init() => ()\n";
        var window = Window("M is Mapper<(ref/i32) -> ref{o}/i32>");
        var asked = Window("M is Mapper<(ref/i32) -> ref{o}/i32>", "    M.(Mapper<(ref/i32) -> ref{o}/i32>).Out is Leaf\n");
        var nested = Pair + Conforming("Text {origin x, origin y}", "Mapper<(ref/i32) -> Pair{x: x, y: y}>") + Inner + Window("M is Free<(ref/i32) -> Inner<Text{x: o}>{p: o}>", "    M.(Free<(ref/i32) -> Inner<Text{x: o}>{p: o}>).Out is Leaf\n");
        return new()
        {
            { "callable-i", Use(window, $"{Mapped}, G is Callable<{Opened}>, I is Iterator", "i32"), "UnprovenConstraint_Kd: " + Head($"{Mapped}, G is Callable<{Opened}>, I is Iterator") },
            { "item-i", Use(window, $"{Mapped}, G, I is Iterator", Opened), $"InvalidConstraint_Kd: {Head($"{Mapped}, G, I is Iterator")} | UnprovenConstraint_Kd: I.(Iterator).Item is {Opened}" },
            { "equal-i", Use(window, $"{Mapped}, G is {Opened}, I"), "UnprovenConstraint_Kd: " + Head($"{Mapped}, G is {Opened}, I") },
            { "argument-i", Use(window, $"{Mapped}, G is Free<{Opened}>, I is i32"), "UnprovenConstraint_Kd: " + Head($"{Mapped}, G is Free<{Opened}>, I is i32") },
            { "twice-i", Use(window, $"{Mapped}, G is {Opened} and\n    {Opened}, I"), $"UnprovenConstraint_Kd: func f<{Mapped}, G is {Opened} and | InvalidConstraint_Kd: {Opened}, I>(i: i32) -> i32" }, // Each record has its own line.
            { "result-i", Use(Pair + Window("M is Free<(ref/i32) -> Pair{x: o}>"), $"M is Free<(ref/i32) -> Pair>, G is {Opened}, I"), "UnprovenConstraint_Kd: " + Head($"M is Free<(ref/i32) -> Pair>, G is {Opened}, I") },
            { "static-v", Use(window, "M is Mapper<(ref/i32) -> ref{static}/i32>, G, I is Iterator", Opened + "{static}"), string.Empty },
            { "bare-v", Use(Window(Mapped), $"{Mapped}, G, I is Iterator", Opened), string.Empty },
            { "given-v", Use(Conforming("Text {origin z}", "Mapper<(ref/i32) -> ref{z}/i32>") + asked, "M, G is Free<(ref/i32) -> Window<Text>>, I is i32"), string.Empty },
            { "given-i", Use(Conforming("Text {origin z}", $"Mapper<{Own}>") + asked, "M, G is Free<(ref/i32) -> Window<Text>>, I is i32"), "UnsatisfiedConstraint_Kd: " + Head("M, G is Free<(ref/i32) -> Window<Text>>, I is i32") },
            { "levels-v", Use(nested + Conforming("Give {origin z}", "Free<(ref/i32) -> Inner<Text{x: z}>{p: z}>"), "M, G is Free<(ref/i32) -> Window<Give>>, I is i32"), string.Empty },
            { "levels-i", Use(nested + Conforming("Give {origin z}", "Free<(ref/i32) -> Inner<Text{y: z}>{r: z}>"), "M, G is Free<(ref/i32) -> Window<Give>>, I is i32"), "UnsatisfiedConstraint_Kd: " + Head("M, G is Free<(ref/i32) -> Window<Give>>, I is i32") },
        };

        static string Window(string slot, string part = "") => $"struct Window<{slot}> {{origin o}}\n{part}    public init() => ()\n";

        static string Conforming(string name, string contract) => $"struct {name}\n    Self is {contract}\n    associate Out is Leaf\n    public init() => ()\n";

        static string Head(string slots) => $"func f<{slots}>(i: i32) -> i32";

        static string Use(string structs, string slots, string? item = null)
            => $"contract Mapper<F>\n    associate Out\ncontract Free<F>\n    associate Out\nstruct Leaf\n    public init() => ()\n{structs}{Head(slots)}\n{(item is null ? string.Empty : $"    I.(Iterator).Item is {item}\n")}    return 0\nfunc g<U is {Own}>(i: i32) -> i32\n    return 0\npublic func main() => ()\n";
    }

    [Theory]
    [MemberData(nameof(FunctionSpellingRows))]
    public void TheSpellingsOfAFunctionTypeAreOneType(string row, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, program, records);

    [Theory]
    [MemberData(nameof(FreeOriginRows))]
    public void AnOriginFreeInAFunctionTypeIsNotItsOwn(string row, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(row, program, records);

    // SPEC 3.3.1, 8.2.3, 15.2.2, 15.4.3: at run time too a Function Type is told by what it quantifies: a slot and a layer of an input against `static`, one signature
    // deeper, a meet whose operands are written in the other order, and an Origin of the outer signature in an inner one, after one syntax stood at two heights.
    [Fact]
    public void AFunctionTypesPerCallOriginsAreItsIdentityAtRunTime()
    {
        const string Source = OriginRedesignTest.TokenStruct + """
            open struct Widget
                public init() => ()
            struct Tag<T> : Widget
                public init() : base() => ()
            contract K
                associate A
            struct Three {origin m, origin a, origin b}
                public let x: ref{m}/i32
                public init(x: ref{m}/i32, y: ref{a}/i32, z: ref{b}/i32) => self.x = x
            struct One {origin a, origin b}
                Self is K
                associate K.A is Three{m: a and b, a: a, b: b}
            struct Turned {origin a, origin b}
                Self is K
                associate K.A is Three{m: a and b, a: b, b: a}
            contract P
                associate Item
            struct D<V>
                Self is P
                associate P.Item is (V, ref/i32) -> ()
            func two<T is Owned>() -> obj/Widget
                return Tag<(ref/i32, T) -> ()>.init()@obj@move@obj/Widget
            func each(w: objref/Widget) -> bool => w is Tag<(Token) -> i32>
            func pair(w: objref/Widget) -> bool => w is Tag<((Token, ref/i32)) -> i32>
            func deep(w: objref/Widget) -> bool => w is Tag<((Token) -> i32) -> i32>
            func meet(w: objref/Widget) -> bool => w is Tag<(Turned.(K).A) -> i32>
            func outer(w: objref/Widget) -> bool => w is Tag<(ref/i32, i32) -> D<ref/i32>.(P).Item>
            public func main()
                let a = two<i32>()
                let b = two<() -> ()>()
                let e = Tag<(Token) -> i32>.init()@obj@move@obj/Widget
                let es = Tag<(Token{static}) -> i32>.init()@obj@move@obj/Widget
                let p = Tag<((Token, ref/i32)) -> i32>.init()@obj@move@obj/Widget
                let ps = Tag<((Token{static}, ref/i32)) -> i32>.init()@obj@move@obj/Widget
                let d = Tag<((Token) -> i32) -> i32>.init()@obj@move@obj/Widget
                let ds = Tag<((Token{static}) -> i32) -> i32>.init()@obj@move@obj/Widget
                let m = Tag<(One.(K).A) -> i32>.init()@obj@move@obj/Widget
                let o = Tag<(ref/i32, i32) -> D<ref/i32>.(P).Item>.init()@obj@move@obj/Widget
                let os = Tag<(ref/i32, i32) -> D<ref{static}/i32>.(P).Item>.init()@obj@move@obj/Widget
                Console.writeLine("\(each(e@objref)) \(each(es@objref)) \(pair(p@objref)) \(pair(ps@objref))")
                Console.writeLine("\(deep(d@objref)) \(deep(ds@objref)) \(meet(m@objref)) \(outer(o@objref)) \(outer(os@objref))")
            """;
        ScalarEmissionTest.EmitFixture("TypeIdentityPerCallOrigins", Source, "true false true false\ntrue false true true false\n");
    }

    // The table that joins the spellings is rebuilt by each Bind, warm ones included: it allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOverTheSpellingsOfAFunctionTypeAllocatesNothing()
    {
        Assert.Equal(0, Rebind(CompilationTestHelper.BindSuccess(FunctionSpellingUse("A is B, B", "((ref/A) -> i32, ref/i32) -> i32", "((ref/B) -> i32, ref/i32) -> i32", string.Empty))));
        Assert.Equal(0, Rebind(MinimalEmissionTest.Analyze(FreeOriginRows().Single(static x => x.Data.Item1 == "equal-i").Data.Item2)));

        static long Rebind(Compilation c) => AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
    }

    // `f` reads U, to which the premise over `one` makes the projection over `asked` equal, as the Type of its value.
    private static string FunctionSpellingUse(string types, string one, string asked, string more)
        => $"{FunctionSpellings}func f<T is W2<{asked}> and W2<{one}>, {types}, U is Flag>(a: ref/i32, b: ref/i32, u: ref/T.(W2<{asked}>).J) -> i32\n    T.(W2<{one}>).J is U{more}\n    return need(u)\npublic func main() => ()\n";
}
