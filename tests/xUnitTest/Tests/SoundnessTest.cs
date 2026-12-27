// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Soundness;
using Xunit;

namespace XunitTest;

/// <summary>The leak generator's own rules (tests/Soundness, PLAN G2257): its tables admit every row, its covering set holds every tuple, and its report
/// neither hides a family nor keeps a closed one. What its programs make of the compiler is the tool's run, not a test.</summary>
public class SoundnessTest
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
    [InlineData("use:$(gne)")]
    [InlineData("sauce:borrow")]
    public void AConditionNamesRows(string condition) => Assert.Throws<FormatException>(() => Condition.Parse(condition));

    // A misspelled hole would else stand in every program of its row. The writer lets none stand open.
    [Fact]
    public void AnUnknownHoleIsRefusedByItsName()
    {
        Assert.Equal("ref{b}/T\n  x\n  y", Template.Fill("ref{$(b)}/T\n  $(+lines)\n  $(+none)", new() { ["b"] = "b", ["lines"] = "x\ny", ["none"] = string.Empty }));
        Assert.Contains("'gne'", Assert.Throws<InvalidOperationException>(static () => Template.Fill("pick$(gne)()", new() { ["gen"] = "<T>" })).Message);
        Assert.Contains("'gne'", Assert.Throws<InvalidOperationException>(static () => Template.Fill("$(+gne)", [])).Message);
        Assert.Contains("'+gne'", Assert.Throws<InvalidOperationException>(static () => Template.Fill("f() $(+gne)", [])).Message); // A block hole stands alone on its line.
    }

    // A signature declares each Origin once, at its first mention, unless an input or what stands around it gives the name.
    [Fact]
    public void ASignatureDeclaresItsOriginsOnce()
    {
        var signature = new Signature { Result = "ref{e}/i32", Visible = { "m" } };
        signature.Inputs.AddRange([new("o", "Option<ref{e}/Dc{a: b, z: e}>"), new("k", "(ref{b}/i32, ref{o}/i32) -> ref{static}/Rc{m}")]);
        Assert.Equal("func f(o: Option<ref{origin e}/Dc{a: origin b, z: e}>, k: (ref{b}/i32, ref{o}/i32) -> ref{static}/Rc{m}) -> ref{e}/i32\n    ()", signature.Function("f", "()"));
        Assert.Equal(["a", "z", "s"], Origins.DeclaredIn("struct M {origin a, origin z}\n    origin a outlives z\n    func f(x: ref{origin s}/i32)"));
    }

    // The writer says with its text what each row states: no two combinations have one text. Of the open twin: the closed one of lent=perCall is that of
    // lent=shared.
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

    // Errors of the frame alone leave the use accepted, whatever the closed twin is. A pair judges the relation only beside an accepted closed twin and
    // by an Error of SPEC's at the use. A fault is no Error of a broken contract, which known.tsv may name.
    [Theory]
    [InlineData(Checker.Accepted, true, true, false, false)]
    [InlineData("frame:A frame:B", true, true, false, false)]
    [InlineData("carrier:A", false, false, false, false)]
    [InlineData("carrier:A frame:B", false, false, false, false)]
    [InlineData("carrier:A use:B", false, true, false, false)]
    [InlineData("frame:A use:B", false, true, false, false)]
    [InlineData("frame:A use:OwnershipDepthLimit_Kd use:Unsupported_Kd", false, false, false, false)]
    [InlineData("use:InternalInvariant_Kd", false, false, true, false)]
    [InlineData("fault:no end", false, false, true, true)]
    [InlineData("", false, false, true, true)]
    public void AVerdictSaysWhatWasJudged(string verdict, bool isLeak, bool isJudged, bool isInternalError, bool isFault)
    {
        var pair = Pair.Of(Validity.Tables.Complete(default), 0);
        (pair.Open.Verdict, pair.Closed.Verdict) = (verdict, Checker.Accepted);
        Assert.Equal((isLeak, isJudged, isInternalError, isFault), (pair.IsLeak, pair.IsJudged, pair.HasInternalError, Checker.IsFault(verdict)));
        pair.Closed.Verdict = "frame:A";
        Assert.Equal((isLeak, false), (pair.IsLeak, pair.IsJudged));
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
        const string Head = "group G\n    func pick(w: Option<ref{origin z}/(ref{origin a}/i32)>, v: ref{a}/i32, p: uniq/ref{z}/i32)\n        p@follow = v\n" +
            "    func carry(o: ref{origin b}/i32, p: uniq/ref{origin e}/i32)\n";
        const string Clause = "        origin b outlives e\n";
        const string Read = "        return slot@follow\n";
        const string Dies = "        pick(.None, o, p)\n    func outer(p: uniq/ref{origin e}/i32)\n        let short: i32 = 7\n        carry(short@ref, p)\n" +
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
        Assert.Contains("# PLAN row\tfamily\tcloses with", LeakRun.KnownText()); // the table is found and read; it may name no family
        Assert.All(KnownLeak.Parse(LeakRun.KnownText()), static x => Assert.NotEmpty(x.Row));
        Assert.Throws<FormatException>(static () => KnownLeak.Parse("G1\tsingle:none\tu"));
        Assert.Throws<FormatException>(static () => KnownLeak.Parse("G1\tsource:borrow"));
        var known = KnownLeak.Parse("G1\tsource:borrow\tu\nG2\tsource:borrow,slotCo\tu\nG1\tsource:slotCo\tu");
        AssertCounts(Checker.Accepted, Checker.Accepted, (1, 0, 1), (1, 0, 1), (0, 0, 0));
        known = [known[0], known[2]];
        AssertCounts(Checker.Accepted, Checker.Accepted, (1, 1, 1), (0, 0, 0));
        AssertCounts("frame:A", "frame:A", (1, 1, 1), (0, 0, 0));
        AssertCounts("use:A", Checker.Accepted, (0, 0, 1), (0, 0, 0));
        AssertCounts("use:A", "use:A", (0, 0, 0), (0, 0, 0));

        void AssertCounts(string open, string closed, params (int Failures, int Alone, int Tested)[] counts) => Assert.Equal(counts, known.Select(x => x.Count([Judged(open, closed)], known)));
    }

    // One combination, three ways to fail, and a line names its own alone: a leak line no accepted program among SPEC's exclusions, which is there to
    // find another cause, and an error line no check that throws or does not end. The line of an exclusion ends as the others do.
    [Fact]
    public void AKnownLineNamesOneKindOfFailure()
    {
        var known = KnownLeak.Parse("G1\tsource:borrow\tu\nG1\terror source:borrow\tu\nG1\texcluded source:borrow\tu");
        Assert.Equal([Failure.Leak, Failure.Error, Failure.Excluded], known.Select(static x => x.Kind));
        AssertNames("use:A", Checker.Accepted, false, false, true);
        AssertNames(Checker.Accepted, "use:A", true, false, false);
        AssertNames("use:InternalInvariant_Kd", "use:A", false, true, false);
        AssertNames("fault:no end", "use:InternalInvariant_Kd", false, false, false);
        Assert.Equal((0, 0, 1), known[2].Count([Judged("use:A", "use:A")], known));

        void AssertNames(string open, string closed, params bool[] names) => Assert.Equal(names, known.Select(x => x.Describes(Judged(open, closed))));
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
        Assert.Equal(isFirstKnown ? [second] : [first, second], found.SelectMany(static x => x.Leaks));
        Assert.Equal(Of("source=tuple use=method"), found[^1].Example);
    }

    // An exclusion that the others leave nothing says nothing.
    [Fact]
    public void EachExclusionExcludesSomething() => Assert.All([.. FrameP.Invalid, .. TwinWriter.Refused], static x => Assert.NotEmpty(Validity.ExcludedBy(x, 1)));

    private static Pair Judged(string open, string closed)
    {
        var pair = Pair.Of(Validity.Tables.Complete(default), 0);
        (pair.Open.Verdict, pair.Closed.Verdict) = (open, closed);
        return pair;
    }
}
