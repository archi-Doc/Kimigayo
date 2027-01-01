// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the run of chosen cases from finished test executables (IMPL 20.6.3), for kimi test and for whoever runs tests without its command: which
// cases a name chooses, the order of a listing and of results, and how the cases go through the workers.
// Input: for each catalog its executable, folder and settings (TestProgram); the run's limits (TestLimits); the folders of the logs and of the cases'
// temporary directories; the environment the cases start from. Output: the chosen outcomes, filled.
// Invariants: whatever fails in a case, the runner's own faults and its reader's among them, ends that case alone (IMPL 20.6.4). Each case a worker
// took is told once, as it ends. Once the caller's token is cancelled no case begins, those that run end as cancelled, and the run returns
// as it always does.
// Must not: build an executable (Testing reads no Build type), print, delete a log, or decide an exit code.

using Kimi.Diagnostics;

namespace Kimi.Testing;

/// <summary>What the cases of one catalog run from.</summary>
/// <param name="Executable">The finished test executable.</param>
/// <param name="Directory">The Project's directory, in which each case runs, as a full path.</param>
/// <param name="Settings">The Project's <c>Test</c> settings, a command's options over them.</param>
internal sealed record TestProgram(string Executable, string Directory, TestSettings Settings);

internal static class TestRun
{
    /// <summary>Gives a catalog's outcomes, each marked whether it is chosen (IMPL 20.6.2).</summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="caseId">The one CaseId to choose, or null.</param>
    /// <param name="filter">A part of the full name, where no CaseId is given; null chooses every case.</param>
    /// <returns>The outcomes, in the catalog's order.</returns>
    internal static IEnumerable<TestOutcome> Choose(TestCatalog catalog, string? caseId, string? filter)
        => catalog.Cases.Select(x => new TestOutcome(x, catalog) { Selected = Takes(x, caseId, filter) });

    /// <summary>Tells whether a choice takes a case.</summary>
    /// <param name="test">The case.</param>
    /// <param name="caseId">The one CaseId to choose, or null.</param>
    /// <param name="filter">A part of the full name, where no CaseId is given; null takes every case.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    internal static bool Takes(TestCase test, string? caseId, string? filter)
        => caseId is not null ? test.CaseId == caseId : filter is null || test.Name.Contains(filter, StringComparison.Ordinal);

    /// <summary>Reads a choice that is one text, for who has no option for each: a CaseId, which no part of a full name is, since no Name has a '-'; else a part of the full name.</summary>
    /// <param name="text">The text, or null for every case.</param>
    /// <returns>The choice.</returns>
    internal static (string? CaseId, string? Filter) ChoiceOf(string? text) => text is not null && TestCatalog.IsCaseId(text) ? (text, null) : (null, text);

    /// <summary>Compares two outcomes in the order of listings and results (IMPL 20.6.4): by full name, logical source path, project identity and CaseId.</summary>
    /// <param name="a">The first outcome.</param>
    /// <param name="b">The second outcome.</param>
    /// <returns>Their order.</returns>
    internal static int Order(TestOutcome a, TestOutcome b)
    {
        var order = string.CompareOrdinal(a.Test.Name, b.Test.Name);
        if (order == 0)
        {
            order = string.CompareOrdinal(a.Test.File, b.Test.File);
        }

        if (order == 0)
        {
            order = string.CompareOrdinal(a.Catalog.ProjectId, b.Catalog.ProjectId);
        }

        return order == 0 ? string.CompareOrdinal(a.Test.CaseId, b.Test.CaseId) : order;
    }

    /// <summary>Runs each chosen case once, in its own process.</summary>
    /// <param name="chosen">The outcomes to fill.</param>
    /// <param name="programs">What the cases of each catalog run from.</param>
    /// <param name="limits">How many cases run at a time, and what the whole run may keep.</param>
    /// <param name="logs">The directory in which each case leaves its two logs, which exists and holds none of theirs.</param>
    /// <param name="temporaryRoot">The directory under which each case gets its temporary one.</param>
    /// <param name="environment">The environment the cases start from (<see cref="TestProcess.Inherited"/>).</param>
    /// <param name="ended">Takes each case that a worker took, once, as it ends, with its last word on the termination. It runs on that case's worker, several at a
    /// time; what it throws is the case's <see cref="TestOutcome.Fault"/>, if it has none.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The run, which ends when every case that began has ended.</returns>
    internal static async Task Run(
        IReadOnlyList<TestOutcome> chosen,
        IReadOnlyDictionary<TestCatalog, TestProgram> programs,
        TestLimits limits,
        string logs,
        string temporaryRoot,
        SortedDictionary<string, string> environment,
        Action<TestOutcome> ended,
        CancellationToken cancellationToken)
    {
        var budget = new TestBudget(limits);
        var next = -1;
        var workers = new Task[Math.Min(limits.Jobs, chosen.Count)];
        for (var w = 0; w < workers.Length; w++)
        {
            workers[w] = Worker();
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
        for (var i = next + 1; i < chosen.Count; i++)
        {
            Conclude(chosen[i]); // The cases that no worker took.
        }

        async Task Worker()
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var index = Interlocked.Increment(ref next);
                if (index >= chosen.Count)
                {
                    return;
                }

                var outcome = chosen[index];
                try
                {
                    var program = programs[outcome.Catalog];
                    await TestWorker.Run(program.Executable, program.Directory, temporaryRoot, logs, outcome.Catalog.Cases.IndexOf(outcome.Test), program.Settings, environment, outcome, budget, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Keep(outcome, ex);
                }

                Conclude(outcome);
                try
                {
                    ended(outcome);
                }
                catch (Exception ex)
                {
                    Keep(outcome, ex);
                }
            }
        }

        // A case's first fault; the run's own cancellation is none (DiagnosticFaults.IsCancellation).
        void Keep(TestOutcome outcome, Exception ex)
        {
            if (!DiagnosticFaults.IsCancellation(ex, cancellationToken))
            {
                outcome.Fault ??= ex;
            }
        }

        // The last word on a termination that TestWorker.Run left open.
        void Conclude(TestOutcome outcome)
        {
            if (outcome.Termination == "notStarted")
            {
                outcome.Termination = cancellationToken.IsCancellationRequested ? "cancelled" : outcome.Started ? "runnerError" : "notStarted";
            }
        }
    }
}
