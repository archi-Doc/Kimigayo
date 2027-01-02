// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using Kimi.Command;

namespace Kimi.Testing;

internal sealed class TestOptions
{
    // The options whose value is a nonnegative Int32 (IMPL 20.6.2), in the option table's order: Validate reports each with a value
    // that does not read, and Number reads only these.
    private static readonly string[] Numbers =
        ["--jobs", "--case-diagnostic-count", "--case-diagnostic-bytes", "--case-log-bytes", "--run-diagnostic-count", "--run-diagnostic-bytes", "--run-log-bytes"];

    private readonly ILookup<string, string> values;
    private readonly List<string> inputs;
    private readonly List<string> errors;

    private TestOptions(string[] args) => this.values = KimiOptions.Read(TestCommand.Name, args, out this.inputs, out this.errors);

    internal KimiOptions Compiler { get; private set; } = new();

    internal string? Input => this.inputs.Count == 0 ? null : this.inputs[0];

    /// <summary>Gets the full path of <c>--results-dir</c>, or <see langword="null"/> for the input's default.</summary>
    internal string? ResultsDirectory { get; private set; }

    internal bool List => this.values.Contains("--list");

    internal bool Json => this.Get("--Format") == "json";

    internal bool AllowEmpty => this.values.Contains("--allow-empty");

    /// <summary>Gets the run's limits: the options' numbers over the defaults.</summary>
    internal TestLimits Limits
    {
        get
        {
            var defaults = new TestLimits();
            return new()
            {
                Jobs = this.values.Contains("--no-parallel") ? 1 : this.Number("--jobs", defaults.Jobs),
                DiagnosticCount = this.Number("--run-diagnostic-count", defaults.DiagnosticCount),
                DiagnosticBytes = this.Number("--run-diagnostic-bytes", defaults.DiagnosticBytes),
                LogBytes = this.Number("--run-log-bytes", defaults.LogBytes),
            };
        }
    }

    /// <summary>Reads test's arguments (<see cref="KimiOptions.Read"/>) before any check, so the result form reads its <c>--Format</c>
    /// also when an option is invalid (<see cref="Validate"/>).</summary>
    /// <param name="args">The words after the command's name, each unchanged.</param>
    /// <returns>The options read.</returns>
    internal static TestOptions Read(string[] args) => new(args);

    /// <summary>Raises each of test's option failures as one <see cref="CommandInputException"/> (SPEC 23.1.2; IMPL 20.3, 20.6.2, 20.6.4:
    /// 2): the reader's invalid options in argument order, a removed one named by its removal (Tatara B6b4), then the checks of IMPL
    /// 20.6.2, each once over every value of its options (PLAN G1715): the input count, the conflict, each number that does not read (in
    /// the option table's order), the deadlines (TestSettings' rule) and --results-dir.</summary>
    internal void Validate()
    {
        List<string> errors = [.. this.errors];
        if (this.inputs.Count > 1)
        {
            errors.Add("Test accepts one project, source, solution or directory input.");
        }

        if ((this.Get("--filter") is not null && this.Get("--case") is not null) ||
            (this.Get("--jobs") is not null && this.Get("--no-parallel") is not null) ||
            this.values["--jobs"].Any(x => TryNumber(x, out var jobs) && jobs == 0))
        {
            errors.Add("Invalid or conflicting test selection or concurrency options.");
        }

        foreach (var name in Numbers)
        {
            if (this.values[name].Any(x => !TryNumber(x, out _)))
            {
                errors.Add("Invalid nonnegative integer: " + name);
            }
        }

        this.Compiler = KimiOptions.From(this.values);
        if (TestSettings.DurationsFailure(this.values["--timeout"].Concat(this.values["--recovery-grace"])) is { } durations)
        {
            errors.Add(durations);
        }

        // Each value is named here, an invalid one an option error before any project is prepared (IMPL 20.6.2, 20.6.4: 2): the
        // directory is the first value's, and the first failure is the one record, Solution.FullPath's own Input error (a word naming
        // no file on this host, a word the host cannot make full, or the invocation directory), collected with the other errors (SPEC
        // 23.1.2; DECISIONS R9-M29).
        try
        {
            foreach (var directory in this.values["--results-dir"])
            {
                var full = Solution.FullPath(directory);
                this.ResultsDirectory ??= full;
            }
        }
        catch (CommandInputException ex)
        {
            errors.AddRange(ex.Messages);
        }

        if (errors.Count != 0)
        {
            throw new CommandInputException(errors);
        }
    }

    // An option's first value (the reader keeps each occurrence's), or null when it is absent.
    internal string? Get(string name) => this.values[name].FirstOrDefault();

    // A number option's first value, or the fallback when it is absent or does not read: Validate has reported an invalid one, and every
    // reader runs after Validate succeeded, as construction reads a failed setting as its default (ProjectFile.Load).
    internal int Number(string name, int fallback)
    {
        Debug.Assert(Numbers.Contains(name), "Number reads only the Numbers options.");
        return this.Get(name) is { } text && TryNumber(text, out var value) ? value : fallback;
    }

    // The options' first values merged over the project's settings (TestCommand). It cannot fail: the project's Test passed
    // TestSettings.Validate in preparation, Validate checked every value of the options, and each of its rules reads one field.
    internal TestSettings Settings(TestSettings defaults) => defaults with
    {
        Timeout = this.Get("--timeout") ?? defaults.Timeout,
        RecoveryGrace = this.Get("--recovery-grace") ?? defaults.RecoveryGrace,
        DiagnosticCount = this.Number("--case-diagnostic-count", defaults.DiagnosticCount),
        DiagnosticBytes = this.Number("--case-diagnostic-bytes", defaults.DiagnosticBytes),
        LogBytes = this.Number("--case-log-bytes", defaults.LogBytes),
    };

    private static bool TryNumber(string text, out int value) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
