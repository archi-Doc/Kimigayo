// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kind = Kimi.ConfigurationText.Kind;

namespace Kimi.Testing;

/// <summary>The single project-level test execution configuration.</summary>
[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial record TestSettings
{
    // Test's fields (IMPL 20.6.2): the walk's dispatch inside the Test setting (ConfigurationText's Test kind), as ProjectFile.Settings
    // is the file's. Each row names a member; Text is the Map row's entry noun.
    internal static readonly (string Name, Kind Kind, string? Text)[] Settings =
    [
        ("Timeout", Kind.Value, null),
        ("RecoveryGrace", Kind.Value, null),
        ("DiagnosticCount", Kind.Value, null),
        ("DiagnosticBytes", Kind.Value, null),
        ("LogBytes", Kind.Value, null),
        ("Environment", Kind.Map, "test environment"),
    ];

    /// <summary>Gets or sets the finite case execution deadline.</summary>
    public string Timeout { get; set; } = "30s";

    /// <summary>Gets or sets the total case recovery grace.</summary>
    public string RecoveryGrace { get; set; } = "5s";

    /// <summary>Gets or sets the retained failure count per case.</summary>
    public int DiagnosticCount { get; set; } = 1000;

    /// <summary>Gets or sets the retained diagnostic bytes per case.</summary>
    public int DiagnosticBytes { get; set; } = 1048576;

    /// <summary>Gets or sets retained bytes per case stdout/stderr stream.</summary>
    public int LogBytes { get; set; } = 4194304;

    /// <summary>Gets or sets additional case environment variables.</summary>
    public Dictionary<string, string> Environment { get; set; } = new(StringComparer.Ordinal);

    private const string DurationFailure = "Test durations require a positive integer and ms, s or m, at most 24 hours.";

    internal static TimeSpan Duration(string text)
        => TryDuration(text, out var duration) ? duration : throw new InvalidDataException(DurationFailure);

    // The deadline rule, one record over any number of deadlines (SPEC 23.1.2), or null: Validate reads it for the two fields, and
    // TestOptions.Validate for every --timeout and --recovery-grace value (PLAN G1715).
    internal static string? DurationsFailure(IEnumerable<string> texts) => texts.All(x => TryDuration(x, out _)) ? null : DurationFailure;

    // SPEC 23.1.2: each deadline, the budgets and each environment entry are independent. An environment name's case is compared here
    // alone: the load compares names ordinally, as every map's (DECISIONS R9-M36). The settings hold no null (ProjectFile's load,
    // DECISIONS R9-M31); a C# caller's null is its defect (Faulted).
    internal IReadOnlyList<string> Validate()
    {
        List<string>? failures = null;
        if (DurationsFailure([this.Timeout, this.RecoveryGrace]) is { } durations)
        {
            (failures ??= []).Add(durations);
        }

        if (this.DiagnosticCount < 0 || this.DiagnosticBytes < 0 || this.LogBytes < 0)
        {
            (failures ??= []).Add("Test retention budgets must be nonnegative and Environment must be a map.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in this.Environment)
        {
            if (string.IsNullOrEmpty(key) || key.IndexOfAny(['=', '\0']) >= 0 || value.Contains('\0') ||
                key.Equals("TMP", StringComparison.OrdinalIgnoreCase) || key.Equals("TEMP", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("KIMI_TEST_", StringComparison.OrdinalIgnoreCase) || !names.Add(key))
            {
                (failures ??= []).Add("Invalid, duplicate or reserved test environment name: " + key);
            }
        }

        return (IReadOnlyList<string>?)failures ?? [];
    }

    private static bool TryDuration(string text, out TimeSpan duration)
    {
        var suffix = text.EndsWith("ms", StringComparison.Ordinal) ? 2 : 1;
        var scale = text.EndsWith("ms", StringComparison.Ordinal) ? 1 : text.EndsWith('s') ? 1000 : text.EndsWith('m') ? 60000 : 0;
        duration = default;
        if (scale == 0 || text.Length <= suffix ||
            !long.TryParse(text.AsSpan(0, text.Length - suffix), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            value <= 0 || value > 86400000 / scale)
        {
            return false;
        }

        duration = TimeSpan.FromMilliseconds(value * scale);
        return true;
    }
}
