// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;

namespace Kimi.Command;

/// <summary>
/// <c>kimi check --Format json</c> (SPEC 23.3): checks every selected unit through the shared check entry, as the language server does
/// for the same inputs, and writes one <see cref="CheckDocument"/> to standard output; everything else goes to standard error.
/// </summary>
internal static class CheckJsonOutput
{
    /// <summary>Runs the checks and writes the document.</summary>
    /// <param name="options">The command options.</param>
    /// <param name="args">The inputs, selected as every command selects them (IMPL 20.3.1).</param>
    /// <param name="cancellationToken">Cancels the command; a cancelled command writes nothing.</param>
    /// <returns>The exit code: zero when the command is accepted.</returns>
    public static int Run(KimiOptions options, string[] args, CancellationToken cancellationToken)
    {
        var document = Create(options, args, new ObservedInputs(DiskReader.Read).Read, cancellationToken);
        Publish(Console.Out, document, cancellationToken);
        return document.Accepted ? 0 : 1;
    }

    /// <summary>Publishes the document (SPEC 23.2.3): holds the process's Ctrl+C action empty, checks the token once more (a cancellation
    /// before publication writes no JSON: the command's 130), then writes and flushes the document without observing cancellation, a
    /// press included, and restores the action.</summary>
    /// <param name="output">Standard output.</param>
    /// <param name="document">The command's document.</param>
    /// <param name="cancellationToken">The command's cancellation, observed before publication only.</param>
    internal static void Publish(TextWriter output, CheckDocument document, CancellationToken cancellationToken)
    {
        var previous = Program.CancelKey;
        Program.CancelKey = static () => { };
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.WriteLine(JsonSerializer.Serialize(document, DiagnosticJsonContext.Default.CheckDocument));
            output.Flush();
        }
        finally
        {
            Program.CancelKey = previous;
        }
    }

    /// <summary>Checks every selected unit, whatever another gave, and forms the document (SPEC 23.2.3).</summary>
    /// <param name="options">The command options; <c>Target</c> is the --Target value each project's target selection reads.</param>
    /// <param name="args">The inputs, selected as every command selects them (IMPL 20.3.1).</param>
    /// <param name="supply">Gives the state of each input of the projects; selection reads the disk.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>The document.</returns>
    internal static CheckDocument Create(KimiOptions options, string[] args, Func<InputKey, InputState> supply, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var solution = new Solution(Kimigayo.CreateSilent());
        IReadOnlyList<string> failures;

        // IMPL 20.3.1, SPEC 23.2.3: the input is every command's selection. Its failure is the command's: each message of an Input error a
        // record, or its one fault. It observes no token, so no exception of it is a cancellation (DiagnosticFaults.IsCancellation).
        try
        {
            solution.LoadForBuild(null, options, args);
            failures = solution.SolutionFile.Projects.Count == 0 ? ["The selection is empty: the solution's Projects lists no project."] : [];
        }
        catch (CommandInputException ex)
        {
            failures = ex.Messages;
        }
        catch (Exception ex)
        {
            return CheckDocument.Failed(CheckOutcome.Faulted, DiagnosticFaults.Create(DiagnosticFault.Exception, ex, null).Diagnostics);
        }

        return failures.Count == 0 ? CheckDocument.Create([.. solution.SolutionFile.Projects.Select(x => Check(solution, x, supply, cancellationToken))]) :
            CheckDocument.Failed(CheckOutcome.Blocked, CheckOutput.Blocked(default, [.. failures.Select(static x => (DiagnosticCode.ProjectLoadFailed_Kd, (string?)x))]).Diagnostics);
    }

    // One selected unit (IMPL 20.3.1, 20.2.2, 20.3): every command's load of the input with its selection's settings (Solution.LoadProject)
    // and its check, over a reader of its own. The unit's target is the project's selection (an implicit project's one target); a unit that
    // did not load, or whose selection fails, which its check records, has the --Target value or the empty string (SPEC 23.2.3).
    // CheckService.Run sets the check unit's own target and Debug.
    private static CheckUnitResult Check(Solution solution, string input, Func<InputKey, InputState> supply, CancellationToken cancellationToken)
    {
        var inputs = new UnitInputs(supply);
        var (target, debug) = (solution.KimiOptions.Target, solution.KimiOptions.Debug);
        if (solution.LoadProject(null, input, inputs, out var project) is not { } output)
        {
            target = project!.ProjectFile.SelectTarget(target).Target ?? target;
            output = CheckService.Run(project, target, CheckMode.Product, debug, inputs, cancellationToken);
        }

        return CheckUnitResult.Create(output, input, target, CheckMode.Product, debug, inputs.Recorded);
    }
}
