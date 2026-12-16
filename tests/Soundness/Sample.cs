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

    /// <summary>Gets a value indicating whether the compiler accepts the program and cannot build it.</summary>
    public bool IsUnbuilt => this.Value.StartsWith(NativeRun.Unbuilt, StringComparison.Ordinal);

    /// <summary>Gets a value indicating whether the compiler accepts the program or at least its use: Errors of the frame alone speak of the storage.</summary>
    public bool IsUseAccepted => this.IsAccepted || this.HasOnly(Checker.Frame);

    /// <summary>Gets what the compiler makes of an invalid program whose use it accepts.</summary>
    public string Acceptance => this.IsAccepted ? $"is accepted and reads {this.Value}" : $"is accepted but for the frame around its use, {this.Verdict}";

    /// <summary>Gets whether every Error of the program is one of some.</summary>
    /// <param name="errors">How those Errors begin: a place, or a place and a code.</param>
    /// <returns>Whether it is.</returns>
    public bool HasOnly(params string[] errors)
        => Array.TrueForAll(this.Verdict.Split(' '), x => Array.Exists(errors, y => x.StartsWith(y, StringComparison.Ordinal)));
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

    /// <summary>Gets a value indicating whether the compiler accepts the use of the open twin, whatever it makes of the closed one.</summary>
    public bool IsLeak => this.Open.IsUseAccepted;

    /// <summary>Gets a value indicating whether the pair says whether the relation is asked: the compiler accepts the valid twin and accepts the use of
    /// the other or rejects it there.</summary>
    public bool IsJudged => this.Closed.IsAccepted && (this.IsLeak || !(Checker.IsFault(this.Open.Verdict) || this.Open.HasOnly(Checker.NoVerdicts)));

    /// <summary>Gets a value indicating whether a twin has no verdict of SPEC's: that is a defect of the compiler, whatever the twin's label is.</summary>
    public bool HasInternalError => Array.Exists(this.Twins, static x => Checker.IsInternalError(x.Verdict));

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
