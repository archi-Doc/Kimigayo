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
        var c = Combination.Parse("route=stored");
        Assert.True(Validity.TryComplete(ref c));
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
