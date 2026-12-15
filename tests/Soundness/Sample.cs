// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>One program of a run, with what the compiler and the native run make of it.</summary>
/// <param name="group">The name of its group, which no other program of the run has.</param>
/// <param name="text">The group, which holds <c>public func run() -> i32</c>.</param>
internal sealed class Sample(string group, string text)
{
    public string Group => group;

    public string Text => text;

    /// <summary>Gets the text as a program of its own, which prints what <c>run</c> gives.</summary>
    public string Program => $"{text}public func main() => Console.writeLine(\"read \\({group}.run())\")\n";

    /// <summary>Gets or sets the verdict, which <see cref="Checker"/> writes.</summary>
    public string Verdict { get; set; } = string.Empty;

    /// <summary>Gets or sets what an accepted program read, which <see cref="NativeRun"/> writes.</summary>
    public string Value { get; set; } = string.Empty;

    public bool IsAccepted => this.Verdict == Checker.Accepted;

    /// <summary>Gets whether the program is rejected at the given places alone.</summary>
    /// <param name="places">The places.</param>
    /// <returns>Whether it is.</returns>
    public bool HasOnly(params string[] places)
        => Array.TrueForAll(this.Verdict.Split(' '), x => Array.Exists(places, y => x.StartsWith(y, StringComparison.Ordinal)));
}

/// <summary>The twins of one combination or of one of <see cref="Singles"/>: a line of a run's results.</summary>
/// <param name="Name">The coordinates, or <c>single=name</c>.</param>
/// <param name="Rows">The combination; none for a single.</param>
/// <param name="Open">The twin that SPEC rejects.</param>
/// <param name="Closed">The twin that SPEC accepts. Only where the compiler accepts it too does a rejected open twin say that the relation is judged.</param>
internal sealed record Pair(string Name, Combination Rows, Sample Open, Sample Closed)
{
    /// <summary>The columns of a line.</summary>
    public const string Header = "coordinates\topen\tclosed\topenValue\tclosedValue";

    public Sample[] Twins => [this.Open, this.Closed];

    /// <summary>Gets a value indicating whether the compiler accepts the open twin or at least its use: where the closed twin is accepted, the frame
    /// can be written, so Errors of the open one's frame alone speak of the storage and not of the use.</summary>
    public bool IsLeak => this.Open.IsAccepted || (this.Closed.IsAccepted && this.Open.HasOnly(Checker.Frame));

    /// <summary>Gets a value indicating whether a twin has no verdict of SPEC's: that is a defect of the compiler, whatever the twin's label is.</summary>
    public bool HasInternalError => Array.Exists(this.Twins, static x => Checker.IsInternalError(x.Verdict));

    /// <summary>Gets a value indicating whether the open twin is rejected before its use: then its rejection says nothing about the use.</summary>
    public bool IsUnreached => this.Closed.IsAccepted && !this.IsLeak && this.Open.HasOnly(Checker.Frame, Checker.Carrier);

    public override string ToString() => string.Join('\t', this.Name, this.Open.Verdict, this.Closed.Verdict, this.Open.Value, this.Closed.Value);

    /// <summary>Reads a line of results. It holds no program.</summary>
    /// <param name="line">What <see cref="ToString"/> wrote.</param>
    /// <returns>The verdicts.</returns>
    internal static Pair Parse(string line)
        => line.Split('\t') is [var name, var open, var closed, _, _] ? new(name, default, new(string.Empty, string.Empty) { Verdict = open }, new(string.Empty, string.Empty) { Verdict = closed })
            : throw new FormatException($"'{line}' is no line of results.");

    internal static Pair Of(Combination rows, int number)
        => new(rows.ToString(), rows, new($"P{number}o", TwinWriter.Write(rows, Twin.Open, $"P{number}o")), new($"P{number}c", TwinWriter.Write(rows, Twin.Closed, $"P{number}c")));

    internal static Pair Of(TwinText single, int number)
        => new("single=" + single.Name, default, new($"P{number}o", single.Write(Twin.Open, $"P{number}o")), new($"P{number}c", single.Write(Twin.Closed, $"P{number}c")));
}
