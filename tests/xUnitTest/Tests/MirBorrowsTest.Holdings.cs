// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// A5 over what a value holds (TyCtxt.Holdings, G416 U2): the rows the entry table must keep, each form labelled from SPEC.
public sealed partial class MirBorrowsTest
{
    private const string HoldingShapes = """
        struct Window {a}
            internal let loan: Loan<uniq/(ref/i32 during a) during a>
            public init(target: uniq/(ref/i32 during a) during a) => self.loan = Loan<uniq/(ref/i32 during a) during a>.init(target)
        func grow(h: uniq/(uniq/(Window during a) during b), extra: ref/i32 during a) => ()

        """;

    // SPEC 15.3.5, 15.6.4 item 1: a `Loan<T>` Field counts as storing a T for all slot properties, with no address and no access, so its slot
    // keeps a real requirement. Past an exclusive reference a call may replace the whole value, so the Type argument stays Exclusive and the
    // write reaches the holder: chainBad (invalid) stores y's Loan in w's slot past `hh`. The Loan on w itself stands in hh's own Origin,
    // which w's slot outlives, never the reverse, so by rule R (SPEC 15.6, "with `a outlives b`, each Loan in `a` is in `b` too"; DECISIONS
    // Q34) w does not carry it and `w@ref` is no error. In the value's own storage the same entry is LoanOnly (windowOk, oracle E).
    [Fact]
    public void ATypeArgumentStaysExclusivePastAnExclusiveReference()
    {
        Assert.Equal(["chainBad: y = 5"], Problems(HoldingShapes + """
            func chainBad()
                var z = 1
                var y = 2
                var slot = z@ref
                var w = Window.init(target: slot@uniq)
                var hh = w@uniq
                grow(hh@uniq, y@ref)
                y = 5
                inspect(w@ref)

            """));
    }

    // SPEC 15.6, 15.6.2, 15.6.4, 15.6.6: where Loans go is what the Types say, however deep a storage nest is. With an exclusive reference to
    // `slot` at the nest's leaf, grow's `a` is slot's own Origin, so the call may leave y's Loan there and `y = 5` conflicts. `slot@ref` is no
    // second conflict: slot lends to itself, and that reference alone is borrowed. In a Loan-free nest, under an exclusive reference or by
    // value, nothing leads to r, and its destruction observes no Origin: no record. The depths are those about a bound of 32 entries.
    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(31)]
    public void ADictionaryNestIsDecidedAtEveryDepth(int depth)
        => AssertNest(x => Repeated("Dictionary<i32, ", depth) + x + Repeated(">", depth), string.Empty);

    // The same of a mixed nest: a Field, a Tuple or an Array over a Dictionary at each level, and one Dictionary under 30 Tuples.
    [Theory]
    [InlineData("field", 10)]
    [InlineData("field", 11)]
    [InlineData("field", 12)]
    [InlineData("tuple", 10)]
    [InlineData("tuple", 11)]
    [InlineData("tuple", 12)]
    [InlineData("array", 10)]
    [InlineData("array", 11)]
    [InlineData("array", 12)]
    [InlineData("tuples", 30)]
    public void AMixedNestIsDecidedAtEveryDepth(string form, int levels)
    {
        var (open, close) = form switch
        {
            "field" => ("Hd<Dictionary<i32, ", ">>"),
            "tuple" => ("(i32, Dictionary<i32, ", ">)"),
            "array" => ("Array<Dictionary<i32, ", ">>"),
            _ => ("(", ", i32)"),
        };
        var inner = form == "tuples" ? (Func<string, string>)(static x => $"Dictionary<i32, {x}>") : static x => x;
        AssertNest(x => Repeated(open, levels) + inner(x) + Repeated(close, levels), "struct Hd<T>\n    public var item: T\n");
    }

    private static string Repeated(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    // A nest's records in the three forms: an exclusive reference at its leaf (invalid: the call may store y's Loan in `slot`), and a Loan-free
    // nest under an exclusive reference and by value (valid, MirBorrowsTest.DepthLimit's GuardForm).
    private static void AssertNest(Func<string, string> nest, string shapes)
    {
        const string Target = "uniq/(ref/i32 during a) during a";
        var (held, loanFree) = (nest(Target), nest("i32"));
        Assert.Equal(["y = 5 ComparisonLoanConflict_Kd"], Records($"func make(target: {Target}) -> {held} => $abort(\"x\")\nfunc grow(h: uniq/({held}) during c, extra: ref/i32 during a) => ()\n" +
            "func inspect<T>(value: ref/T) => ()\nfunc f()\n    var z = 1\n    var y = 2\n    var slot = z@ref\n    var w = make(slot@uniq)\n    grow(w@uniq, y@ref)\n    y = 5\n    inspect(slot@ref)\n"));
        Assert.Empty(Records(Guard($"uniq/{loanFree} during e", $"uniq/{loanFree}", "z")));
        Assert.Empty(Records(Guard(loanFree, loanFree, "z@move")));

        static string Guard(string part, string parameter, string read) => "func inspect<T>(value: ref/T) => ()\n" +
            $"func store(t: uniq/((ref/i32 during a, ref/(ref/i32 during b) during c, {part})), v: ref/i32 during a) => ()\n" +
            $"func f(z: {parameter}) -> ()\n    var value = 42\n    var x = 1\n    var r = x@ref\n    var d = (x@ref, r@ref, {read})\n" +
            "    store(d@uniq, value@ref)\n    value = 99\n    inspect(r@ref)\n    return\n";

        IEnumerable<string> Records(string source)
        {
            var c = CompileDepthForm(shapes + source + "public func main() => ()\n");
            return DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}");
        }
    }
}
