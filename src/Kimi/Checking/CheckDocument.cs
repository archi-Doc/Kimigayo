// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1402 // The document and its parts are one unit.

using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;

namespace Kimi.Checking;

/// <summary>The JSON document that <c>kimi check --Format json</c> writes (SPEC 23.3), version <c>kimi.check/3</c>: one command's outcome and
/// acceptance, the records of a failed selection, and the result of every selected unit.</summary>
/// <param name="Schema">The schema name and version, <c>kimi.check/3</c>.</param>
/// <param name="Compiler">The compiler build identity.</param>
/// <param name="Outcome">The command's outcome.</param>
/// <param name="Accepted">Whether the selection succeeded and every unit is accepted.</param>
/// <param name="Sources">The source table of <paramref name="Diagnostics"/>, which no selected unit's records use.</param>
/// <param name="Diagnostics">The records of a failed selection; empty after a successful one.</param>
/// <param name="Units">The units' results in the selection's order; empty after a failed one.</param>
public sealed record CheckDocument(string Schema, string Compiler, CheckOutcome Outcome, bool Accepted, CheckSourceEntry[] Sources, CheckDiagnostic[] Diagnostics, CheckUnitResult[] Units)
{
    /// <summary>The schema name and version of the document.</summary>
    public const string SchemaName = "kimi.check/3";

    /// <summary>Forms the document of a command that checked its selection (SPEC 23.2.3).</summary>
    /// <param name="units">Every selected unit's result, in the selection's order; at least one.</param>
    /// <returns>The document.</returns>
    internal static CheckDocument Create(CheckUnitResult[] units)
    {
        var outcome = Array.Exists(units, static x => x.Outcome == CheckOutcome.Faulted) ? CheckOutcome.Faulted :
            Array.Exists(units, static x => x.Outcome == CheckOutcome.Blocked) ? CheckOutcome.Blocked : CheckOutcome.Completed;
        return new(SchemaName, Compilation.CompilerVersion, outcome, Array.TrueForAll(units, static x => x.Accepted), [], [], units);
    }

    /// <summary>Forms the document of a command whose selection failed (SPEC 23.2.3): it has no unit.</summary>
    /// <param name="outcome">Blocked for the selection's Input errors, Faulted for its internal failure.</param>
    /// <param name="diagnostics">The failure's records, without a location, so they use no source.</param>
    /// <returns>The document.</returns>
    internal static CheckDocument Failed(CheckOutcome outcome, CheckDiagnostic[] diagnostics)
        => new(SchemaName, Compilation.CompilerVersion, outcome, false, [], diagnostics, []);
}

/// <summary>One check unit's result as a document publishes it (SPEC 23.3): its outcome, acceptance, source table and records, and the files that
/// its check read.</summary>
/// <param name="Unit">The check unit.</param>
/// <param name="Outcome">The outcome.</param>
/// <param name="Accepted">Whether the result is accepted.</param>
/// <param name="TestPresence">The test presence.</param>
/// <param name="Sources">The source table of this result's records.</param>
/// <param name="Inputs">Every file whose content the check read, in Unicode scalar order of the paths, of an accepted result too. A listing and a file
/// that is absent or could not be read have no content.</param>
/// <param name="Diagnostics">The records in result order.</param>
public sealed record CheckUnitResult(CheckUnitDescription Unit, CheckOutcome Outcome, bool Accepted, TestPresence TestPresence, CheckSourceEntry[] Sources, CheckInputEntry[] Inputs, CheckDiagnostic[] Diagnostics)
{
    /// <summary>Forms the result of one check output.</summary>
    /// <param name="output">The check output.</param>
    /// <param name="project">The project file, or the implicit source, as the selection names it.</param>
    /// <param name="target">The target.</param>
    /// <param name="mode">The mode.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <param name="inputs">What was read for this output.</param>
    /// <returns>The result.</returns>
    internal static CheckUnitResult Create(CheckOutput output, string project, string target, CheckMode mode, bool debug, UnitInputs inputs)
    {
        var spellings = new Dictionary<InputKey, string>();
        var sources = new CheckSourceEntry[output.Sources.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            var source = output.Sources[i];
            sources[i] = new(source.Path, source.IsInput, null);
            if (source.IsInput)
            {
                var key = InputKey.File(source.Path);
                spellings.TryAdd(key, source.Path);
                sources[i] = sources[i] with { Sha256 = inputs.Recorded.GetValueOrDefault(key)?.Content?.Digest };
            }
        }

        // One file has one spelling in a result: the source table's where it stands there, else the reader's own.
        var read = new List<CheckInputEntry>();
        foreach (var (key, state) in inputs.Recorded)
        {
            if (state?.Content is { } content)
            {
                var digest = content.Digest ?? throw new InvalidOperationException($"'{key}' was checked with a text that no file holds.");
                read.Add(new(spellings.GetValueOrDefault(key, key.Identity.Value), digest));
            }
        }

        read.Sort(static (x, y) => UnicodeNameHelper.ScalarOrder.Compare(x.Path, y.Path));
        return new(new(Solution.Spelling(project), target, mode, debug), output.Outcome, output.Accepted, output.Presence, sources, [.. read], output.Diagnostics);
    }
}

/// <summary>The check unit of a result (SPEC 23.2.1).</summary>
/// <param name="Project">The project file, or the implicit source: an absolute path with <c>/</c> separators (SPEC 23.2.3).</param>
/// <param name="Target">The target.</param>
/// <param name="Mode">The mode.</param>
/// <param name="Debug">The unit's <c>Debug</c> setting.</param>
public sealed record CheckUnitDescription(string Project, string Target, CheckMode Mode, bool Debug);

/// <summary>One entry of a result's source table (SPEC 23.1.2).</summary>
/// <param name="Path">The display path.</param>
/// <param name="IsInput">Whether the source is an input the check read.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of the input's bytes as read for this output, so an edit is applied to the same bytes; <see langword="null"/> when the input was not read.</param>
public sealed record CheckSourceEntry(string Path, bool IsInput, string? Sha256);

/// <summary>One file whose content a check read (SPEC 23.3).</summary>
/// <param name="Path">The display path, spelled as in the result's source table.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of the bytes that were read.</param>
public sealed record CheckInputEntry(string Path, string Sha256);
