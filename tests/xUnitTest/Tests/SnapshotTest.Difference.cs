// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// Settled design 5.6: the records of a state against those of an earlier one, whose places are carried over what changed between them.
public sealed partial class SnapshotTest
{
    // An edit before a place moves it, also at its beginning; one behind it leaves it, also at its end; one inside moves its end. One across a border has no answer, and
    // neither has a text that is put in at an empty place.
    [Theory]
    [InlineData(4, 3, "0+0=ab", "6+3")]
    [InlineData(4, 3, "4+0=ab", "6+3")]
    [InlineData(4, 3, "2+2=", "2+3")]
    [InlineData(4, 3, "7+0=ab", "4+3")]
    [InlineData(4, 3, "7+2=abc", "4+3")]
    [InlineData(4, 3, "5+1=abc", "4+5")]
    [InlineData(4, 3, "4+1=", "4+2")]
    [InlineData(4, 3, "4+3=x", "4+1")]
    [InlineData(4, 3, "3+2=ab", null)]
    [InlineData(4, 3, "6+2=ab", null)]
    [InlineData(4, 3, "3+5=x", null)]
    [InlineData(4, 0, "4+0=x", null)]
    [InlineData(4, 0, "3+2=ab", null)]
    [InlineData(4, 0, "3+1=ab", "5+0")]
    [InlineData(4, 0, "4+1=ab", "4+0")]
    [InlineData(4, 3, "0+1= 4+0=ab 5+1= 7+0=c", "5+2")]
    [InlineData(4, 3, "0+1= 6+2=", null)]
    public void APlaceIsCarriedOverEdits(int start, int length, string edits, string? carried)
    {
        TextEdit[] made = [.. edits.Split(' ').Select(static x => x.Split('+', '=')).Select(static x => new TextEdit(int.Parse(x[0]), int.Parse(x[1]), x[2]))];
        Assert.Equal(carried, TextEdits.Carry(new(start, length), made) is { } place ? $"{place.Start}+{place.Length}" : null);
        Assert.Equal(carried, Carried(new(start, length), 12, made) is { } slow ? $"{slow.Start}+{slow.Length}" : null);
    }

    // The same for any edits that stand apart, as the borders move that are put into the text itself.
    [Fact]
    public void APlaceIsCarriedAsItsBordersMove()
    {
        var random = new Random(20270103);
        var counts = new int[2];
        for (var i = 0; i < 50_000; i++)
        {
            var (length, edits) = (random.Next(13), new List<TextEdit>());
            var (one, two) = (random.Next(length + 1), random.Next(length + 1));
            for (var at = random.Next(5); at <= length; at = Math.Max(edits[^1].End, at + 1) + random.Next(5))
            {
                edits.Add(new(at, random.Next(Math.Min(4, length - at + 1)), new string('x', random.Next(3))));
            }

            var place = SourceSpan.FromBounds(Math.Min(one, two), Math.Max(one, two));
            var carried = TextEdits.Carry(place, edits.ToArray());
            Assert.Equal(Carried(place, length, edits), carried);
            counts[carried is null ? 0 : 1]++;
        }

        Assert.All(counts, static x => Assert.InRange(x, 5_000, int.MaxValue));
    }

    // On files with many errors, many of the same words, and random edits: each unit's words are those of a comparison of every record with every other, where the edits
    // are known, and where the two texts tell them; and nothing is counted twice or lost.
    [Fact]
    public void TheDifferenceIsThatOfASlowComparison()
    {
        string[] functions =
        [
            "func f~() -> i32 => none\n",
            "func f~()\n    let s = \"日本😀\"\n    let t = s\n    _ = t@move\n",
            "func f~() -> i32\n    var a = 1\n    let r = a@ref\n    a = 2\n    a = 2\n    return r@follow\n",
            "func f~(a: i32, b: string) -> i32 => f~(b, a)\n",
            "func same(x: i32) -> i32 => x\n",
            "func f~() -> i32 => 1\n",
            "func f~(n: Option<i32>) -> i32\n    match n\n        .Some(let v) => v\n",
        ];
        var (random, names, totals) = (new Random(20270104), 0, new int[6]);
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", Tested, ("main.kimi", Text(6)), ("t.kimi", Tests + Text(2)))));
        var (main, tests) = (this.In("main.kimi"), this.In("t.kimi"));
        var state = session.Take();
        session.Hold(state);
        for (var i = 0; i < 250; i++)
        {
            var file = random.Next(4) == 0 ? tests : main;
            var text = PathChange.TextOf(state.StateOf(file)!.Content)!.SourceText;
            var edits = new List<DocumentEdit>();
            for (var at = random.Next(text.Length / 2); at < text.Length && edits.Count < 4; at += 1 + random.Next(text.Length))
            {
                var line = text.LastIndexOf('\n', at) + 1;
                var end = text.IndexOf('\n', at) + 1;
                var word = Enumerable.Range(at, end - at).TakeWhile(x => char.IsAsciiLetter(text[x])).Count();
                edits.Add(new DocumentEdit.Splice(file, (word == 0 ? 0 : random.Next(4)) switch { 0 => new(line, 0), 1 => new(at, word), 2 => new(at, 0), _ => SourceSpan.FromBounds(line, end) }, random.Next(3) switch { 0 => "// 語\n", 1 => "x", _ => Text(1) }));
                at = end;
            }

            var (changes, candidate) = session.Prepare(state, edits);
            if (candidate is null)
            {
                continue;
            }

            session.Hold(candidate);
            Compare(state, candidate, changes.Changes);
            Compare(state, candidate, null);
            if (PathChange.TextOf(candidate.StateOf(main)!.Content)!.SourceText.Length is > 100 and < 1_500)
            {
                state = candidate;
            }
        }

        Assert.All(totals, static x => Assert.InRange(x, 20, int.MaxValue));

        string Text(int count) => string.Concat(Enumerable.Range(0, count).Select(_ => functions[random.Next(functions.Length)].Replace("~", (names++ % 9).ToString(), StringComparison.Ordinal)));

        void Compare(Snapshot from, Snapshot to, IReadOnlyList<PathChange>? made)
        {
            var (before, after) = (Units(from), Units(to));
            var difference = UnitDifference.Of(from, before, to, after, made);
            Assert.Equal([CheckMode.Product, CheckMode.Test], difference.Select(static x => x.Mode));
            foreach (var (unit, earlier, later) in difference.Zip(before, after))
            {
                var (stayed, left) = (new bool[later.Diagnostics.Length], earlier.Diagnostics.ToList());
                for (var i = 0; i < stayed.Length; i++)
                {
                    var record = later.Diagnostics[i];
                    var same = left.FindIndex(x => Said(x, earlier) == Said(record, later) && Place(x, earlier) == record.Span);
                    stayed[i] = same >= 0;
                    if (same >= 0)
                    {
                        left.RemoveAt(same);
                    }
                }

                // Of equal records it says nothing which is meant, but that as many go: the last ones.
                Assert.Null(unit.Reason);
                Assert.Equal(stayed, unit.Stayed);
                Assert.Equal(left.Select(x => $"{Said(x, earlier)} {x.Span}").Order(StringComparer.Ordinal), unit.Gone!.Diagnostics.Select(x => $"{Said(x, earlier)} {x.Span}").Order(StringComparer.Ordinal));
                Assert.Equal((left.Count != 0 && !later.Accepted, stayed.Contains(false) && !earlier.Accepted), (unit.GoneMayBeHidden, unit.NewMayHaveBeenHidden));
                totals[0] += stayed.Count(static x => x);
                totals[1] += stayed.Count(static x => !x);
                totals[2] += left.Count;
                totals[3] += unit.Gone.Diagnostics.Count(x => Place(x, earlier) is null);
                totals[4] += unit.GoneMayBeHidden ? 1 : 0;
                totals[5] += unit.NewMayHaveBeenHidden ? 1 : 0;
            }

            SourceSpan? Place(CheckDiagnostic x, CheckUnitResult unit)
            {
                var file = SourceIdentity.FromPath(unit.Sources[x.Source].Path);
                var (was, now) = (PathChange.TextOf(from.StateOf(file)!.Content)!, PathChange.TextOf(to.StateOf(file)!.Content)!);
                return Carried(x.Span!.Value, was.SourceText.Length, made is null ? TextEdits.Between(was, now) : made.FirstOrDefault(y => y.File == file)?.Exact() ?? []);
            }
        }

        CheckUnitResult[] Units(Snapshot snapshot) => session.CheckUnits(snapshot, Target, null, false, TestContext.Current.CancellationToken).Document.Units;

        static string Said(CheckDiagnostic x, CheckUnitResult unit) => $"{x.Code} {x.Severity} {x.Message} {x.Label} {string.Join(' ', x.Reason ?? [])} {unit.Sources[x.Source].Path}";
    }

    // Edits that somebody made by hand on programs with errors, and the words for each record by its line, as a computation by other means gives them
    // (tests/diagnostics/difference.json): two texts tell the edits here. `proj` has no Loan record since Q-1982 (DECISIONS Q197): its takers of a lending iterator are valid but for their Types.
    [Fact]
    public void TheWordsOfEditsMadeByHand()
    {
        var count = 0;
        foreach (var program in JsonElement.Parse(File.ReadAllText(DiagnosticCorpus.RepositoryPath("tests", "diagnostics", "difference.json"))).EnumerateArray())
        {
            var file = SourceIdentity.FromPath(this.Write("hand/p.kimi", program.GetProperty("text").GetString()!));
            var session = new Session(file);
            var before = session.Take();
            session.Hold(before);
            foreach (var edit in program.GetProperty("edits").EnumerateArray())
            {
                var after = session.Prepare(before, [new DocumentEdit.Write(file, edit.GetProperty("text").GetString()!)]).Candidate!;
                var units = session.CheckUnits(after, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Document.Units;
                var difference = Assert.Single(UnitDifference.Of(before, session.CheckUnits(before, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Document.Units, after, units, null));
                Assert.Equal(
                    $"{program.GetProperty("name")}.{edit.GetProperty("name")} | {edit.GetProperty("stayed")} | {edit.GetProperty("new")} | {edit.GetProperty("gone")}",
                    $"{program.GetProperty("name")}.{edit.GetProperty("name")} | {Told(units[0].Diagnostics.Where((_, i) => difference.Stayed![i]))} | {Told(units[0].Diagnostics.Where((_, i) => !difference.Stayed![i]))} | {Told(difference.Gone!.Diagnostics)}");
                count++;
            }
        }

        Assert.Equal(28, count);

        static string Told(IEnumerable<CheckDiagnostic> records)
            => string.Join(' ', records.Select(static x => (Line: (x.Display?.Range?.Start.Line + 1) ?? 0, Code: x.Code[..^3])).OrderBy(static x => x.Line).ThenBy(static x => x.Code, StringComparer.Ordinal).Select(static x => $"{x.Line}:{x.Code}"));
    }

    // A unit is compared with the same unit of the earlier state alone: where one of them has none, or was not checked to its end, that is said, and by which of the two.
    [Fact]
    public void AUnitWithoutTheOtherIsNotCompared()
    {
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", string.Empty, ("main.kimi", Broken))));
        var without = session.Take();
        var unit = Assert.Single(session.CheckUnits(without, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Document.Units);
        var (test, blocked) = (unit with { Unit = unit.Unit with { Mode = CheckMode.Test } }, unit with { Outcome = CheckOutcome.Blocked });
        Assert.Equal("Product - True; Test NoUnitBefore", Told([unit], [unit, test]));
        Assert.Equal("Product - True; Test NoUnitNow", Told([unit, test], [unit]));
        Assert.Equal("Product NotCompletedBefore; Test NoUnitBefore", Told([blocked], [unit, test]));
        Assert.Equal("Product NotCompletedNow", Told([unit], [blocked]));
        Assert.Equal("Product NotCompletedBefore", Told([blocked], [unit]));
        Assert.Equal("Product NotCompletedNow", Told([blocked], [blocked]));
        Assert.Equal("Product NotCompletedNow", Told([], [blocked]));
        Assert.Equal("Product NoUnitBefore", Told([], [unit]));

        string Told(CheckUnitResult[] before, CheckUnitResult[] after)
            => string.Join("; ", UnitDifference.Of(without, before, without, after, null).Select(static x => $"{x.Mode} {(x.Reason is { } reason ? reason.ToString() : $"- {string.Join(' ', x.Stayed!)}")}"));
    }

    // Records without a place, or of no file, are the same by their words; those of a dependency are carried over what changed in its text.
    [Fact]
    public void ARecordWithoutAPlaceIsOneByItsWords()
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Valid));
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", $"Dependencies={{{Lib}}}", ("main.kimi", Broken))));
        this.WriteLock(session.Take().Input.Value);
        this.Write("Lib/lib.kimi", Valid + Broken);
        var before = session.Take();
        this.Write("Lib/lib.kimi", "// 1\n" + Valid + Broken);
        var after = session.Take();
        var (was, now) = (Unit(before), Unit(after));
        var library = Assert.Single(now.Diagnostics, x => x.Source >= 0 && now.Sources[x.Source].Path.EndsWith("lib.kimi", StringComparison.Ordinal));
        Assert.Equal([true], now.Diagnostics.Zip(Of(was, now).Stayed!).Where(x => x.First == library).Select(static x => x.Second));
        var (whole, none) = (library with { Span = null }, library with { Source = -1, Span = null });
        Assert.Equal([true, true, false], Of(was with { Diagnostics = [whole, none] }, now with { Diagnostics = [none, whole, whole] }).Stayed!);

        // Not the explanation of a record, but each of its words and facts makes another one.
        var (own, one) = (was with { Diagnostics = [none with { Reason = [new("a", DiagnosticValueKind.Text, "1")], Label = "l" }] }, none with { Reason = [new("a", DiagnosticValueKind.Text, "1")], Label = "l" });
        Assert.Equal(
            [true, false, false, false, false],
            ((CheckDiagnostic[])[one with { Note = "n", Related = [new("r", -1, null, null, null)], Omissions = [new("p", 1)] }, one with { Code = "c" }, one with { Message = "m" }, one with { Label = null }, one with { Reason = [new("a", DiagnosticValueKind.Text, "2")] }]).Select(x => Assert.Single(Of(own, now with { Diagnostics = [x] }).Stayed!)));

        CheckUnitResult Unit(Snapshot snapshot) => Assert.Single(session.CheckUnits(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Document.Units);

        UnitDifference Of(CheckUnitResult earlier, CheckUnitResult later) => Assert.Single(UnitDifference.Of(before, [earlier], after, [later], null));
    }

    // The place as its borders carry it, which are put into the text, the first before the place's first character, the other behind its last.
    private static SourceSpan? Carried(SourceSpan place, int length, IReadOnlyList<TextEdit> edits)
    {
        const int first = -1;
        const int last = -2;
        List<int> text = [.. Enumerable.Range(0, length)];
        text.Insert(place.End, last);
        text.Insert(place.Start, first);
        foreach (var edit in edits.Reverse())
        {
            if (edit.Length == 0 && place.Length == 0 && edit.Start == place.Start)
            {
                return null;
            }

            var at = edit.Length != 0 ? text.IndexOf(edit.Start) :
                edit.Start == place.Start ? text.IndexOf(first) :
                edit.Start == place.End ? text.IndexOf(last) + 1 :
                edit.Start == length ? text.Count : text.IndexOf(edit.Start);
            var taken = edit.Length == 0 ? 0 : text.IndexOf(edit.End - 1) + 1 - at;
            if (taken != edit.Length)
            {
                return null;
            }

            text.RemoveRange(at, taken);
            text.InsertRange(at, Enumerable.Repeat(int.MaxValue, edit.Text.Length));
        }

        return SourceSpan.FromBounds(text.IndexOf(first), text.IndexOf(last) - 1);
    }
}
