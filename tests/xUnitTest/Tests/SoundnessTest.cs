// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Soundness;
using Xunit;

namespace XunitTest;

/// <summary>The leak generator's own rules (tests/Soundness, PLAN G2257): its tables admit every row, its covering set holds every tuple, and its report
/// neither hides a family nor keeps a closed one. What its programs make of the compiler is the tool's run, not a test.</summary>
public partial class SoundnessTest
{
    // An exclusion too many would silently take a row out of every run.
    [Fact]
    public void EveryRowStandsInAValidCombination()
        => Assert.All(
            from axis in Combination.Axes from row in Enumerable.Range(1, FrameP.Rows[(int)axis].Length) select default(Combination).With(axis, row),
            static c => Assert.True(Validity.Tables.IsValid(Validity.Tables.Complete(c)), c.ToString()));

    // A condition that stands for no row would exclude nothing, and say nothing.
    [Theory]
    [InlineData("source:#generik")]
    [InlineData("source:borow")]
    [InlineData("use:{gne}")]
    [InlineData("sauce:borrow")]
    public void AConditionNamesRows(string condition) => Assert.Throws<FormatException>(() => Condition.Parse(condition));

    // The writer says with its text what each row states: no two combinations have one text, and no hole stays open. Of the open twin: the closed one
    // of lent=perCall is that of lent=shared.
    [Fact]
    public void EachCombinationHasATextOfItsOwn()
    {
        var set = new CoveringSet();
        var drawn = set.Cover(set.Tuples);
        var neighbors = from c in drawn.Where(static (_, i) => i % 40 == 0) from axis in Combination.Axes from row in Enumerable.Range(1, FrameP.Rows[(int)axis].Length) select c.With(axis, row);
        Dictionary<string, Combination> texts = [];
        Assert.All(drawn.Concat(neighbors.Where(Validity.Tables.IsValid)).Distinct(), c =>
        {
            var text = TwinWriter.Write(c, Twin.Open, "G");
            Assert.True(texts.TryAdd(text, c), $"{c}\nhas the text of\n{texts[text]}");
            Assert.DoesNotMatch(Hole(), text);
        });
    }

    // A shape that the tables can no longer write would silently leave the recall.
    [Fact]
    public void EveryRecallShapeIsACombinationOfItsOwn()
    {
        Combination[] shapes = [.. FrameP.Recall.SelectMany(static x => x.Coordinates).Select(static x => Validity.Tables.Complete(Combination.Parse(x)))];
        Assert.Equal(shapes.Length, shapes.Distinct().Count());
        Assert.Throws<FormatException>(static () => Validity.Tables.Complete(Combination.Parse("position=receiver use=call")));
    }

    // Each twin of a single holds the common lines and its own, so an edit of one twin cannot change the other unseen.
    [Fact]
    public void ASingleKeepsItsTwinsApart()
    {
        var single = new TwinText("s", "r") { Text = " func f()\n-    open()\n+    closed()\n     both()" };
        Assert.Equal("group G\n    func f()\n        open()\n        both()\n", single.Write(Twin.Open, "G"));
        Assert.Equal("group G\n    func f()\n        closed()\n        both()\n", single.Write(Twin.Closed, "G"));
        Assert.Throws<FormatException>(static () => new TwinText("s", "r") { Text = "func f()" }.Write(Twin.Open, "G"));
        Assert.All(Singles.All, static x => Assert.NotEqual(x.Write(Twin.Open, "G"), x.Write(Twin.Closed, "G")));
    }

    // The oracle is the verdict of the twins, and the place of an Error says what it judged.
    [Fact]
    public async Task AVerdictKeepsThePlaceOfEachError()
    {
        var pair = Pair.Of(Validity.Tables.Complete(default), 0);
        Sample broken = new("G", "group G\n    func carry() -> i32\n        let w1: i32 = none\n        return none\n    func outer() -> i32 => none\n    public func run() -> i32 => none\n");
        await Checker.Check([.. pair.Twins, broken]);
        Assert.Equal(("use:UnprovenOriginRelation_Kd", Checker.Accepted), (pair.Open.Verdict, pair.Closed.Verdict));
        Assert.Equal("carrier:UnresolvedBinding_Kd frame:UnresolvedBinding_Kd use:UnresolvedBinding_Kd", broken.Verdict);
    }

    // Beside an accepted closed twin a rejected frame alone leaves the use accepted, and a rejected carrier leaves it unasked; where the closed twin
    // is rejected too, only an accepted open one says anything. No Error at all, or a broken check, is the compiler's failure.
    [Theory]
    [InlineData(Checker.Accepted, true, false, false)]
    [InlineData("frame:A frame:B", true, false, false)]
    [InlineData("carrier:A", false, true, false)]
    [InlineData("carrier:A frame:B", false, true, false)]
    [InlineData("carrier:A use:B", false, false, false)]
    [InlineData("frame:A use:B", false, false, false)]
    [InlineData("use:InternalInvariant_Kd", false, false, true)]
    [InlineData("fault:no end", false, false, true)]
    [InlineData("", false, false, true)]
    public void AVerdictSaysWhatWasJudged(string verdict, bool isLeak, bool isUnreached, bool isInternalError)
    {
        var pair = Pair.Of(Validity.Tables.Complete(default), 0);
        (pair.Open.Verdict, pair.Closed.Verdict) = (verdict, Checker.Accepted);
        Assert.Equal((isLeak, isUnreached, isInternalError), (pair.IsLeak, pair.IsUnreached, Checker.IsInternalError(verdict)));
        pair.Closed.Verdict = "frame:A";
        Assert.Equal((verdict == Checker.Accepted, false), (pair.IsLeak, pair.IsUnreached));
    }

    // Head and base are compared line by line, so both must draw the same combinations.
    [Fact]
    public void TheCoveringSetIsCompleteAndAlwaysTheSame()
    {
        var set = new CoveringSet();
        var combinations = set.Cover(set.Tuples);
        Assert.All(combinations, static c => Assert.True(Validity.Tables.IsValid(c), c.ToString()));
        Assert.Superset(set.Tuples.ToHashSet(), combinations.SelectMany(CoveringSet.TuplesOf).ToHashSet());
        var again = new CoveringSet();
        Assert.Equal(combinations, again.Cover(again.Tuples));
    }

    // The three twins of one combination: the open one states no relation and lets the storage die, the cut one states it.
    [Fact]
    public void ATwinStatesTheRelationOrNot()
    {
        var c = Validity.Tables.Complete(Combination.Parse("route=stored"));
        const string Head = "group G\n    func pick(w: Option<ref/(ref/i32 during a) during z>, v: ref/i32 during a, p: uniq/(ref/i32 during z))\n        p@follow = v\n" +
            "    func carry(o: ref/i32 during b, p: uniq/(ref/i32 during e))\n";
        const string Clause = "        origin b outlives e\n";
        const string Read = "        return slot@follow\n";
        const string Dies = "        pick(.None, o, p)\n    func outer(p: uniq/(ref/i32 during e))\n        let short: i32 = 7\n        carry(short@ref, p)\n" +
            "    public func run() -> i32\n        let one: i32 = 1\n        var slot: ref/i32 = one@ref\n        outer(slot@uniq)\n" + Read;
        Assert.Equal(Head + Dies, TwinWriter.Write(c, Twin.Open, "G"));
        Assert.Equal(Head + Clause + Dies, TwinWriter.Write(c, Twin.Cut, "G"));
        Assert.Equal(
            Head + Clause + "        pick(.None, o, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        var slot: ref/i32 = one@ref\n        carry(short@ref, slot@uniq)\n" + Read,
            TwinWriter.Write(c, Twin.Closed, "G"));
    }

    // A line of known.tsv is stale where its family can be tested and no failure needs it; a misspelled one never would be.
    [Fact]
    public void AKnownLineEndsWithItsFamily()
    {
        Assert.NotEmpty(KnownLeak.Parse(LeakRun.KnownText()));
        Assert.Throws<FormatException>(static () => KnownLeak.Parse("G1\tsingle:none\tu"));
        Assert.Throws<FormatException>(static () => KnownLeak.Parse("G1\tsource:borrow"));
        var pair = Pair.Of(Validity.Tables.Complete(default), 0);
        KnownLeak leak = new("G1", "source:borrow", "u"), error = new("G1", "error source:borrow", "u"), other = new("G1", "source:slotCo", "u"), wider = new("G2", "source:borrow,slotCo", "u");
        (pair.Open.Verdict, pair.Closed.Verdict) = (Checker.Accepted, Checker.Accepted);
        Assert.Equal((1, 1, 1), leak.Count([pair], [leak, error, other]));
        Assert.Equal((1, 0, 1), leak.Count([pair], [leak, wider]));
        Assert.Equal((0, 0, 1), error.Count([pair], [leak, error]));
        Assert.Equal((0, 0, 0), other.Count([pair], [other]));
        pair.Open.Verdict = "use:InternalInvariant_Kd";
        Assert.Equal((0, 0, 1), leak.Count([pair], [leak]));
        Assert.Equal((1, 1, 1), error.Count([pair], [leak, error]));
        pair.Closed.Verdict = "use:A";
        Assert.Equal((0, 0, 0), leak.Count([pair], [leak]));
    }

    // Two families: every slotCo leaks, and a tuple leaks at a method. The second's leak comes to the first by single steps, yet the report names both.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALeakKeepsItsFamily(bool isFirstKnown)
    {
        static bool IsLeak(Combination c) => c.Source.Name == "slotCo" || c is { Source.Name: "tuple", Use.Name: "method" };
        static Combination Of(string coordinates) => Validity.Tables.Complete(Combination.Parse(coordinates));
        Combination first = Of("source=slotCo caller=nested"), second = Of("source=tuple use=method route=stored caller=generic");
        var found = await new Reducer(static x => Task.FromResult(x.Select(IsLeak).ToArray()), x => isFirstKnown && x.Source.Name == "slotCo").Reduce(isFirstKnown ? [second] : [first, second]);
        Assert.Equal([.. isFirstKnown ? Array.Empty<string>() : ["source=slotCo"], "source=tuple use=method"], found.Select(static x => x.Form.ToString()));
        Assert.All(found, static x => Assert.Equal(1, x.Count));
        Assert.Equal(Of("source=tuple use=method"), found[^1].Example);
    }

    // An exclusion that the others leave nothing says nothing.
    [Fact]
    public void EachExclusionExcludesSomething() => Assert.All([.. FrameP.Invalid, .. TwinWriter.Refused], static x => Assert.NotEmpty(Validity.ExcludedBy(x, 1)));

    // Braces that are no program's: not after a declaration's name, and not a set's.
    [GeneratedRegex(@"(?<!(struct|enum) \w+(<[^>\n]*>)? )\{(?!hn?\d)\+?\w+\}")]
    private static partial Regex Hole();
}
