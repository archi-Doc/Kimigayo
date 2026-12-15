// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Numerics;

namespace Soundness;

/// <summary>Runs pairs of twins through the compiler and natively, and judges what came out: SPEC rejects every open and every cut twin and accepts
/// every closed one. A finding is what a person must look at; what the run could not judge is in its report, never left out silently.</summary>
/// <param name="output">The folder of a whole run's results; none for a short list, which only prints.</param>
internal sealed class LeakRun(string? output = null)
{
    private const int Redraws = 3;
    private const int SampleOfExclusion = 96;

    private const string Limits = """
        What this run does not show:
          poison: a destroyed value whose storage lives on keeps its bytes (a truncated Array element, the payload of an object with weak references);
            the copy slot of an owner call of a Copy Closure is never overwritten; a dead `true` still reads `true`, and an enum's case number out of range is undefined.
            So an open twin is a leak by its acceptance, and these limit only what the native run confirms.
          an open twin that is rejected before its use, or at it by a limit of the compiler alone (Unsupported_Kd, OwnershipDepthLimit_Kd): its tuples are in masked.tsv.
          the closed twins that differ from the open ones by more than the relation: lent=perCall (they are those of lent=shared), use=getter (both Origins are e, until G2236 closes).
        """;

    private readonly string? leaks = output is null ? null : Path.Combine(output, "leaks");
    private readonly KnownLeak[] known = KnownLeak.Parse(KnownText());
    private readonly List<string> findings = [];
    private readonly List<string> lines = [];
    private readonly Stopwatch watch = Stopwatch.StartNew();

    /// <summary>Reads <c>known.tsv</c>.</summary>
    /// <returns>Its text.</returns>
    internal static string KnownText()
    {
        using var reader = new StreamReader(typeof(LeakRun).Assembly.GetManifestResourceStream("Soundness.known.tsv")!);
        return reader.ReadToEnd();
    }

    /// <summary>Runs a short list, all three twins, and prints a line for each combination.</summary>
    /// <param name="combinations">The list.</param>
    /// <returns>Whether nothing was found.</returns>
    internal async Task<bool> List(IEnumerable<Combination> combinations)
    {
        Pair[] pairs = [.. combinations.Distinct().Select(Pair.Of)];
        Sample[] cuts = [.. pairs.Select(static (x, i) => new Sample($"P{i}x", TwinWriter.Write(x.Rows, Twin.Cut, $"P{i}x")))];
        await Checker.Check([.. pairs.SelectMany(static x => x.Twins), .. cuts]);
        await NativeRun.Read(pairs.SelectMany(static x => x.Twins));
        Console.WriteLine(string.Join(Environment.NewLine, pairs.Select(static x => x.ToString()).Prepend(Pair.Header)));
        foreach (var (i, pair) in pairs.Index())
        {
            if (cuts[i].IsAccepted || Checker.IsInternalError(cuts[i].Verdict))
            {
                this.Find($"The frame is not rejected for its storage, its cut twin says '{cuts[i].Verdict}': {pair.Name}");
            }

            if (pair.IsLeak && !this.IsKnown(pair, Failure.Leak))
            {
                this.Find($"An invalid program {pair.Open.Acceptance}: {pair.Name}");
            }
        }

        this.JudgeTwins(pairs);
        this.Count(pairs);
        return this.End();
    }

    /// <summary>Runs the covering set and <see cref="Singles"/>, and compares with the base.</summary>
    /// <param name="baseline">The file of the base's results; none judges no lost program.</param>
    /// <returns>Whether nothing was found.</returns>
    internal async Task<bool> Run(string? baseline)
    {
        var before = baseline is null ? null : File.ReadLines(baseline).Skip(1).Select(Pair.Parse).ToDictionary(static x => x.Name);
        Directory.CreateDirectory(output!);
        var (report, results) = (Path.Combine(output!, "report.txt"), Path.Combine(output!, "results.tsv"));
        File.Delete(report); // An earlier run's must not outlive one that fails.
        File.Delete(results);
        if (Directory.Exists(this.leaks))
        {
            Directory.Delete(this.leaks, recursive: true);
        }

        var set = new CoveringSet();
        List<Pair> pairs = [.. Singles.All.Select(Pair.Of)];
        var masked = set.Tuples.ToHashSet();
        for (var i = 0; i <= Redraws && masked.Count != 0; i++)
        {
            // The first round is the same for every compiler; a later one draws again for the tuples that no pair judges, and may find only combinations
            // that have run.
            Pair[] drawn = [.. set.Cover(set.Tuples.Where(masked.Contains)).Except(pairs.Select(static x => x.Rows)).Select((x, j) => Pair.Of(x, pairs.Count + j))];
            pairs.AddRange(drawn);
            await Checker.Check([.. (i == 0 ? pairs : [.. drawn]).SelectMany(static x => x.Twins)]);
            masked.ExceptWith(drawn.Where(static x => x.IsJudged).SelectMany(static x => CoveringSet.TuplesOf(x.Rows)));
            this.Time($"{drawn.Length} combinations checked, {masked.Count} of {set.Tuples.Count} tuples not judged");
        }

        File.WriteAllLines(results, pairs.Select(static x => x.ToString()).Prepend(Pair.Header)); // Without the native values, should their run fail.
        await NativeRun.Read(pairs.SelectMany(static x => x.Twins));
        File.WriteAllLines(results, pairs.Select(static x => x.ToString()).Prepend(Pair.Header));
        this.Time($"{pairs.Sum(static x => x.Twins.Count(static y => y.IsAccepted))} accepted programs run");

        this.Count(pairs);
        this.DescribeMasked(pairs, masked);
        this.JudgeTwins(pairs);
        this.Compare(pairs, before);
        this.JudgeKnown(pairs, await this.SampleInvalid());
        await this.ReduceUnknown([.. pairs.Where(x => x.IsLeak && !this.IsKnown(x, Failure.Leak))]);
        this.DescribeRefused();
        this.lines.AddRange(Limits.Split('\n'));
        this.Time($"done: {Path.GetFullPath(report)}");
        File.WriteAllLines(report, [$"{this.findings.Count} findings.", .. this.findings, string.Empty, .. this.lines]);
        return this.End();
    }

    private static string Names(IEnumerable<string> names) => $"{names.Count()}{string.Concat(names.Select(static x => $"{Environment.NewLine}    {x}"))}";

    private static async Task<bool[]> AreLeaks(IReadOnlyList<Combination> combinations)
    {
        Pair[] pairs = [.. combinations.Select(Pair.Of)];
        await Checker.Check([.. pairs.Select(static x => x.Open)]);
        return Array.ConvertAll(pairs, static x => x.IsLeak);
    }

    // What a leak reads: where its own frame reads 7, the first other value that another Route or Death gives.
    private static async Task<Pair> Observe(Combination leak)
    {
        Pair[] frames = [.. (from route in Enumerable.Range(1, FrameP.Routes.Length) from death in Enumerable.Range(1, FrameP.Deaths.Length) select leak.With(Axis.Route, route).With(Axis.Death, death)).Where(Validity.Tables.IsValid).Prepend(leak).Distinct().Select(Pair.Of)];
        await Checker.Check([.. frames.Select(static x => x.Open)]);
        await NativeRun.Read(frames.Select(static x => x.Open));
        return Array.Find(frames, static x => x.Open.IsAccepted && x.Open.Value != NativeRun.Alive) ?? frames[0];
    }

    private bool IsKnown(Pair pair, Failure kind) => Array.Exists(this.known, x => x.Kind == kind && x.Describes(pair));

    private void Count(IReadOnlyCollection<Pair> pairs)
        => this.Say($"{pairs.Count} pairs: {pairs.Count(static x => x.Closed.IsAccepted)} closed twins accepted; the use of {pairs.Count(static x => x.IsLeak)} open twins accepted; {pairs.Count(static x => x.IsJudged)} pairs judge the relation.");

    // An accepted valid program reads 7, an accepted program is built, and none ends in an internal error, on any base.
    private void JudgeTwins(IReadOnlyCollection<Pair> pairs)
    {
        this.FindAlike(pairs.Where(static x => x.Closed is { IsAccepted: true, IsUnbuilt: false, Value: not NativeRun.Alive }), static x => ($"A valid program reads {x.Closed.Value}, not {NativeRun.Alive}", x.Closed));
        this.JudgeCompiler(pairs);
    }

    private void JudgeCompiler(IReadOnlyCollection<Pair> pairs)
    {
        foreach (var twin in new Func<Pair, Sample>[] { static x => x.Open, static x => x.Closed })
        {
            this.FindAlike(pairs.Where(x => twin(x).IsUnbuilt), x => ($"An accepted program is {twin(x).Value}", twin(x)));
        }

        this.FindAlike(
            pairs.Where(x => x.HasInternalError && !this.IsKnown(x, Failure.Error)),
            static x => ($"An internal error, open twin '{x.Open.Verdict}', closed twin '{x.Closed.Verdict}'", Checker.IsInternalError(x.Closed.Verdict) ? x.Closed : x.Open));
    }

    // The valid programs that only the base accepts, and the failures of known families that only this compiler has.
    private void Compare(List<Pair> pairs, Dictionary<string, Pair>? before)
    {
        if (before is null)
        {
            this.Say("No base: lost valid programs are not judged, nor whether a known family grew.");
            return;
        }

        Pair[] both = [.. pairs.Where(x => before.ContainsKey(x.Name))];
        this.Say($"{both.Length} pairs compared with the base; {pairs.Count - both.Length} are not in it, as other tables and other redraws give, and are not judged against it.");
        if (both.Length == 0)
        {
            this.Find("The base holds none of this run's pairs: nothing was compared.");
        }

        this.FindAlike(both.Where(x => before[x.Name].Closed.IsAccepted && !x.Closed.IsAccepted), static x => ($"A valid program is no longer accepted, {x.Closed.Verdict}", x.Closed));
        this.FindAlike(both.Where(x => !before[x.Name].IsLeak && x.IsLeak && this.IsKnown(x, Failure.Leak)), x => ($"A known family grew, the base rejects the program, {before[x.Name].Open.Verdict}", x.Open));
        this.FindAlike(both.Where(x => !before[x.Name].HasInternalError && x.HasInternalError && this.IsKnown(x, Failure.Error)), static x => ("A known family of internal errors grew", Checker.IsInternalError(x.Closed.Verdict) ? x.Closed : x.Open));
    }

    // The commit that closes a family removes its line; from then on every member must be rejected, so a line too many hides its reopening.
    private void JudgeKnown(List<Pair> pairs, Pair[] excluded)
    {
        this.lines.Add("Known families (known.tsv): failures, those that no other line names, programs that could fail so:");
        foreach (var line in this.known)
        {
            var (failures, alone, tested) = line.Count(line.Kind == Failure.Excluded ? excluded : pairs, this.known);
            this.lines.Add($"  {failures,5} {alone,5} {tested,5}  {line.Row}: {line.Kind} {line.Pattern}; closes with {line.Unit}");
            if (alone == 0 && tested != 0)
            {
                this.Find($"A stale line of known.tsv, {(failures == 0 ? "nothing fails so any more" : "other lines name all its failures")}: {line.Row}: {line.Kind} {line.Pattern}");
            }
        }
    }

    private async Task ReduceUnknown(Pair[] unknown)
    {
        foreach (var pair in unknown.Where(static x => x.Rows == default))
        {
            this.Find($"An invalid program {pair.Open.Acceptance}: {pair.Name}", pair.Open);
        }

        var forms = await new Reducer(AreLeaks, c => Array.Exists(this.known, x => x.Kind == Failure.Leak && x.Covers(c))).Reduce(unknown.Where(static x => x.Rows != default).Select(static x => x.Rows));
        foreach (var (form, example, leaks) in forms)
        {
            // Where the simplest program is accepted but for its frame, a leak that reads the dead storage says more.
            var seen = await Observe(example);
            seen = seen.Open.IsAccepted ? seen : unknown.Where(x => x.Open.IsAccepted && leaks.Contains(x.Rows)).MinBy(static x => Reducer.Size(x.Rows)) ?? seen;
            this.Find($"An invalid program {seen.Open.Acceptance}: {seen.Name}. Leaks of the run of the form '{form}': {Names(leaks.Select(static x => x.ToString()))}", seen.Open);
        }
    }

    private void DescribeMasked(List<Pair> pairs, HashSet<Combination> masked)
    {
        var rows = from axis in Combination.Axes from row in Enumerable.Range(1, FrameP.Rows[(int)axis].Length) let c = default(Combination).With(axis, row) where !pairs.Exists(x => x.IsJudged && x.Rows[axis] == row) select c.ToString();
        this.lines.Add("Rows that no pair judges: " + string.Join(", ", rows.DefaultIfEmpty("none")));
        this.lines.Add($"{masked.Count} tuples that no pair judges (masked.tsv), by the Errors of the closed twin or, where one is accepted, of the open twin:");
        var causes = new Dictionary<Combination, string>();
        foreach (var pair in pairs.Where(static x => x.Rows != default).OrderByDescending(static x => x.Closed.IsAccepted))
        {
            foreach (var tuple in CoveringSet.TuplesOf(pair.Rows).Where(masked.Contains))
            {
                causes.TryAdd(tuple, pair.Closed.IsAccepted ? "open twin " + pair.Open.Verdict : pair.Closed.Verdict);
            }
        }

        this.lines.AddRange(causes.Values.CountBy(static x => x).OrderByDescending(static x => x.Value).Select(static x => $"  {x.Value,5}  {x.Key}"));
        File.WriteAllLines(Path.Combine(output!, "masked.tsv"), causes.Select(static x => $"{x.Key}\t{x.Value}"));
    }

    // SPEC's exclusions, tried on combinations that nothing else excludes: both twins are invalid. Where the closed one is accepted all the same, the
    // exclusion is wrong or the compiler accepts an invalid program; only a person can tell which.
    private async Task<Pair[]> SampleInvalid()
    {
        (Exclusion Rule, Pair Pair)[] sample = [.. FrameP.Invalid.SelectMany(static x => Validity.ExcludedBy(x, SampleOfExclusion).Select(y => (x, y))).Select(static (x, i) => (x.x, Pair.Of(x.y, i)))];
        Pair[] pairs = Array.ConvertAll(sample, static x => x.Pair);
        Sample[] programs = [.. pairs.SelectMany(static x => x.Twins)];
        await Checker.Check(programs);
        await NativeRun.Read(programs);
        this.JudgeCompiler(pairs);
        this.lines.Add("SPEC's exclusions, combinations tried of each, and those whose open and whose closed twin is accepted at its use, where both are invalid:");
        foreach (var rule in sample.GroupBy(static x => x.Rule, static x => x.Pair))
        {
            Pair[] open = [.. rule.Where(static x => x.Open.IsUseAccepted)], closed = [.. rule.Where(static x => x.Closed.IsUseAccepted)];
            this.lines.Add($"  {rule.Count(),5} {open.Length,5} {closed.Length,5}  {rule.Key.Pattern}: {rule.Key.Reason}");
            this.FindAlike(open.Where(x => !this.IsKnown(x, Failure.Excluded)), x => ($"An invalid program of the exclusion '{rule.Key.Pattern}' {x.Open.Acceptance}", x.Open));
            this.FindAlike(closed.Where(x => !this.IsKnown(x, Failure.Excluded)), x => ($"The exclusion '{rule.Key.Pattern}' is wrong ({rule.Key.Reason}), or an invalid program {x.Closed.Acceptance}", x.Closed));
        }

        return pairs;
    }

    private void DescribeRefused()
    {
        this.lines.Add("What the writer has no text for, in combinations of the rows named:");
        this.lines.AddRange(TwinWriter.Refused.Select(static x => $"  {Condition.ParseAll(x.Pattern).Aggregate(1, static (n, y) => n * BitOperations.PopCount(y.Rows)),5}  {x.Pattern}: {x.Reason}"));
    }

    // One finding for all pairs that fail alike: their names, and the program of the simplest.
    private void FindAlike(IEnumerable<Pair> pairs, Func<Pair, (string Failure, Sample Program)> describe)
    {
        foreach (var alike in pairs.OrderBy(static x => Reducer.Size(x.Rows)).GroupBy(x => describe(x).Failure))
        {
            this.Find($"{alike.Key}: {Names(alike.Select(static x => x.Name))}", describe(alike.First()).Program);
        }
    }

    // A finding: a line and, in a whole run, the program under leaks/.
    private void Find(string finding, Sample? program = null)
    {
        if (this.leaks is not null && program is not null)
        {
            var folder = Directory.CreateDirectory(Path.Combine(this.leaks, (this.findings.Count + 1).ToString(CultureInfo.InvariantCulture)));
            File.WriteAllText(Path.Combine(folder.FullName, "main.kimi"), program.Program);
            finding = $"{finding}{Environment.NewLine}    {Path.Combine(folder.FullName, "main.kimi")}";
        }

        this.findings.Add(finding);
    }

    private void Time(string step) => this.Say($"{this.watch.Elapsed.TotalSeconds,7:F1} s  {step}");

    private void Say(string line)
    {
        this.lines.Add(line);
        Console.WriteLine(line);
    }

    private bool End()
    {
        Console.WriteLine(string.Join(Environment.NewLine, this.findings.Prepend($"{this.findings.Count} findings.")));
        return this.findings.Count == 0;
    }
}
