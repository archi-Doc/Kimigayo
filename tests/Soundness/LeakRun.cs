// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>Runs combinations through the compiler and natively, and judges what came out. SPEC rejects every open and every cut twin and accepts every
/// closed one, so what is accepted is judged by its twin alone; the values show that a leak reads dead storage.</summary>
internal sealed class LeakRun
{
    private readonly List<string> findings = [];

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
        for (var i = 0; i < pairs.Length; i++)
        {
            if (cuts[i].IsAccepted)
            {
                this.Find("The frame itself leaks: the cut twin is accepted", pairs[i]);
            }

            this.Judge(pairs[i]);
        }

        Console.WriteLine($"{pairs.Length} pairs: {pairs.Count(static x => x.Closed.IsAccepted)} closed twins accepted; the use of {pairs.Count(static x => x.IsLeak)} open twins accepted, that of {pairs.Count(static x => x.IsUnreached)} not reached.");
        Console.WriteLine(string.Join(Environment.NewLine, this.findings.Prepend($"{this.findings.Count} findings.")));
        return this.findings.Count == 0;
    }

    private void Judge(Pair pair)
    {
        if (pair.IsLeak)
        {
            this.Find($"An invalid use is accepted{(pair.Open.IsAccepted ? $" and reads {pair.Open.Value}" : ", only the frame around it is rejected")}", pair);
        }

        if (pair.Closed is { IsAccepted: true, Value: not NativeRun.Alive })
        {
            this.Find($"A valid program reads {pair.Closed.Value}, not {NativeRun.Alive}", pair);
        }

        foreach (var twin in pair.Twins.Where(static x => Checker.IsInternalError(x.Verdict)))
        {
            this.Find($"An internal error, {twin.Group}: {twin.Verdict}", pair);
        }
    }

    private void Find(string finding, Pair pair) => this.findings.Add($"{finding}: {pair.Name}");
}
