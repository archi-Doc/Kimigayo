// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Soundness;
using Xunit;

namespace XunitTest;

/// <summary>The leak generator's own rules (tests/Soundness, PLAN G2257): its tables admit every row and its covering set holds every tuple. What its
/// programs make of the compiler is the tool's run, not a test.</summary>
public class SoundnessTest
{
    // A pair rule too many would silently take a row out of every run.
    [Fact]
    public void EveryRowStandsInAValidCombination()
    {
        foreach (var axis in Combination.Axes)
        {
            for (var row = 1; row <= FrameP.Rows[(int)axis].Length; row++)
            {
                var c = default(Combination).With(axis, row);
                Assert.Equal(!c.Row(axis).Is("later"), Validity.TryComplete(ref c));
                Assert.True(Validity.IsValid(c), c.ToString());
            }
        }
    }

    // A shape that the tables can no longer write would silently leave the recall.
    [Fact]
    public void EveryRecallShapeIsACombinationOfItsOwn()
    {
        Combination[] shapes = [.. FrameP.Recall.SelectMany(static x => x.Coordinates).Select(static x => Validity.Complete(Combination.Parse(x)))];
        Assert.Equal(shapes.Length, shapes.Distinct().Count());
        Assert.Throws<FormatException>(static () => Validity.Complete(Combination.Parse("position=receiver use=call")));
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
        var pair = Pair.Of(Validity.Complete(default), 0);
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
        var pair = Pair.Of(Validity.Complete(default), 0);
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
        Assert.All(combinations, static c => Assert.True(Validity.IsValid(c), c.ToString()));
        Assert.Superset(set.Tuples.ToHashSet(), combinations.SelectMany(CoveringSet.TuplesOf).ToHashSet());
        var again = new CoveringSet();
        Assert.Equal(combinations, again.Cover(again.Tuples));
    }

    // The three twins of one combination: the open one states no relation and lets the storage die, the cut one states it.
    [Fact]
    public void ATwinStatesTheRelationOrNot()
    {
        var c = Validity.Complete(Combination.Parse("route=stored"));
        const string Head = "group G\n    func pick(w: Option<ref/(ref/i32 during a) during z>, v: ref/i32 during a, p: uniq/(ref/i32 during z))\n        p@follow = v\n" +
            "    func carry(o: ref/i32 during b, p: uniq/(ref/i32 during e))\n";
        const string Clause = "        origin b outlives e\n";
        const string Clobber = "    func clobber(a: i32) -> i32\n        var b: i32 = a * 3\n        var c: i32 = b + 1000\n        return b + c\n";
        const string Read = "        let c1: i32 = clobber(11)\n        return slot@follow\n";
        const string Dies = "        pick(.None, o, p)\n    func outer(p: uniq/(ref/i32 during e))\n        let short: i32 = 7\n        carry(short@ref, p)\n" + Clobber +
            "    public func run() -> i32\n        let one: i32 = 1\n        var slot: ref/i32 = one@ref\n        outer(slot@uniq)\n" + Read;
        Assert.Equal(Head + Dies, TwinWriter.Write(c, Twin.Open, "G"));
        Assert.Equal(Head + Clause + Dies, TwinWriter.Write(c, Twin.Cut, "G"));
        Assert.Equal(
            Head + Clause + "        pick(.None, o, p)\n" + Clobber + "    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        var slot: ref/i32 = one@ref\n        carry(short@ref, slot@uniq)\n" + Read,
            TwinWriter.Write(c, Twin.Closed, "G"));
    }
}
