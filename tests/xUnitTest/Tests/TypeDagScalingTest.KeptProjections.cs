// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // SPEC 15.3.5, 15.6 (PLAN G4072): the projections that declarations store (DeclarationSchema.Kept): n of one declaration, one that n declarations have, each in the one before,
    // and n of which each has the next in what it is. The visits of the slots, the parts that the position lists' walks take and the Binding's work together grow linearly in n; the
    // time is printed.
    [Theory]
    [InlineData("wide")]
    [InlineData("nested")]
    [InlineData("deep")]
    public void StoredProjectionsAreWalkedOnceEach(string shape)
    {
        int[] counts = shape == "deep" ? [14, 28, 56, 112] : [7, 14, 28, 56];
        var (steps, times) = (new long[counts.Length], new long[counts.Length]);
        for (var i = 0; i < counts.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var c = MirBuildTest.Compile(StoredProjections(shape, counts[i]));
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            c.Analyze();
            Assert.Empty(c.Problems);
            (steps[i], times[i]) = (c.Binding.SlotWork.Visits + c.Binding.PositionWork + c.Binding.TermWalkWork, watch.ElapsedMilliseconds);
        }

        var text = $"{shape} n {string.Join(", ", counts)}: work {string.Join(", ", steps)}; ms {string.Join(", ", times)}";
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(steps[0] < steps[1] && MirBorrowsTest.Grows(steps[..3], 2.5) && MirBorrowsTest.Grows(steps[1..], 2.5), text);
    }

    // SPEC 8.9.2, 15.6 (PLAN G4280, G4307): what a holder stores is another holder, or two, of a higher Type, by either of two paths of its subject. Whether the paths differ by a Type or
    // by an Origin alone, and whether they hold at each Type or wait for a premise, it grows (Binding.Grows), and the walks end at the first step: two holders at each step were 2^127 Types.
    [Theory]
    [InlineData("Option<rc/Hold<Two<V, V, Box<T>>, V>>", "i32", "")]
    [InlineData("Option<rc/Hold<Two<V, V, Box<T>>, V>>", "T", " when T is Copy")]
    [InlineData("(Option<rc/Hold<Two<V, V, Box<T>>, V>>, Option<rc/Hold<Two<V, V, Bag<T>>, V>>)", "i32", "")]
    [InlineData("(Option<rc/Hold<Two<V, V, Box<T>>, V>>, Option<rc/Hold<Two<V, V, Bag<T>>, V>>)", "T", " when T is Copy")]
    public void AStoredProjectionGrowsWhateverTellsItsPathsApart(string item, string held, string when)
    {
        var block = when.Length == 0 ? string.Empty : "    "; // SPEC 8.8.1: in its block an associated Type has the condition as a premise.
        long Work(string one, string other)
        {
            var c = MirBuildTest.Compile($$"""
                public func main() => ()
                contract Kind<E>
                    associate Item
                contract First<E>: Kind<E>
                contract Second<E>: Kind<E>
                struct Box<T>
                    Self is Copy when T is Copy
                    let one: T
                struct Bag<T>
                    Self is Copy when T is Copy
                    let one: T
                struct Two<V, W, T>
                    Self is First<V>{{when}}
                    {{block}}associate Kind<V>.Item is {{item}}
                    Self is Second<W>{{when}}
                    {{block}}associate Kind<W>.Item is {{item.Replace('V', 'W')}}
                struct Hold<X, E>
                    X is Kind<E>
                    let item: X.(Kind<E>).Item
                    let count: i32
                    public func seen(self: ref/Self) -> i32 => self.count
                func count<T>(note: ref{origin a}/string, hold: ref/Hold<Two<{{one}}, {{other}}, {{held}}>, {{one}}>) -> i32
                    T is Copy
                    return hold.seen()
                """);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            c.Analyze();
            Assert.Empty(c.Problems);
            return c.Binding.PositionWork;
        }

        var (types, origins, same) = (Work("i32", "i64"), Work("ref{static}/string", "ref{a}/string"), Work("ref{static}/string", "ref{static}/string"));
        var text = $"work: by Types {types}, by an Origin {origins}, of one {same}";
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(Math.Max(origins, same) < 2 * types, text);
    }

    // SPEC 8.3.3 (PLAN G4338): two declarations in a ring, each of which says what the label of its load is. Where the next one is asked at ever new arguments, for which no line says it, the label
    // stays one Type while what the next one keeps by it would grow with each round: it keeps none, and the work is that of the ring at the same arguments.
    [Fact]
    public void ARingKeepsNothingByAPremiseThatIsNotProven()
    {
        static long Work(string next, int records)
        {
            const string Says = "    C is Carrier\n    C.(Carrier).Load is Named\n    U is Tagged<E>\n    U.(Tagged<E>).Tag is Sub\n    C.(Carrier).Load.(Named).Label is Wrap<U.(Tagged<E>).Tag>\n";
            var c = MirBuildTest.Compile($$"""
                public func main() => ()
                contract Sub
                    associate Part
                contract Tagged<E>
                    associate Tag
                contract Named
                    associate Label
                contract Carrier
                    associate Load
                struct Wrap<X>
                    X is Sub
                    public let part: X.(Sub).Part
                struct Tray<Q>
                    Q is Named
                    public let item: Q.(Named).Label
                struct Desk<C, U, E>
                {{Says}}    public let tray: Tray<C.(Carrier).Load>
                    public let next: Option<rc/Mid<C, U, E>>
                struct Mid<C, U, E>
                {{Says}}    public let next: Option<rc/Desk<C, U, {{next}}>>

                """);
            Assert.Equal(records, c.Binding.Issues.Count);
            return c.Binding.SlotWork.Visits + c.Binding.PositionWork;
        }

        var (same, grown) = (Work("E", 0), Work("Option<E>", 2));
        Assert.True(grown <= 2 * same, $"work at the same arguments {same}, at new ones {grown}");
    }

    private static string StoredProjections(string shape, int n)
    {
        string Lines(Func<int, string> line) => string.Concat(Enumerable.Range(1, n).Select(line));
        const string Work = "    Self is Work\n";
        var (items, types, holder) = shape switch
        {
            "wide" => (Lines(static i => $"    associate I{i}\n"), string.Empty, $"Desk<Fill{{w}}>"),
            "nested" => ("    associate I1\n", Lines(static i => $"struct Tray{i}<C>\n    C is Work\n    public let item: {(i == 1 ? "Desk" : $"Tray{i - 1}")}<C>\n"), $"Tray{n}<Fill{{w}}>"),
            _ => ("    associate I1\n", Lines(static i => $"struct Step{i} {{origin w}}\n{Work}    associate Work.I1 is Option<rc/Desk<{(i == 1 ? "Fill" : $"Step{i - 1}")}{{w}}>>\n    let line: ref{{w}}/string\n"), $"Desk<Step{n}{{w}}>"),
        };
        var fields = shape == "wide" ? Lines(static i => $"    public let item{i}: C.I{i}\n") : "    public let item: C.I1\n";
        var given = shape == "wide" ? Lines(static i => $"    associate Work.I{i} is ref{{w}}/string\n") : "    associate Work.I1 is ref{w}/string\n";
        return $"contract Work\n{items}struct Fill {{origin w}}\n{Work}{given}    let line: ref{{w}}/string\nstruct Desk<C>\n    C is Work\n{fields}{types}" +
            $"func pass(desk: {holder.Replace("{w}", "{origin w}", StringComparison.Ordinal)}, line: ref{{w}}/string) -> {holder} => desk@move\n" +
            $"func again(desk: {holder.Replace("{w}", "{origin w}", StringComparison.Ordinal)}, line: ref{{w}}/string) -> {holder} => pass(desk@move, line)\n{LayerMain}";
    }
}
