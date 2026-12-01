// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;

namespace Kimi.Command;

/// <summary>
/// <c>kimi check --Format json</c> (SPEC 23.3): checks one check unit through the shared check entry, as the language server does
/// for the same inputs, and writes its <see cref="CheckDocument"/> to standard output; everything else goes to standard error.
/// </summary>
internal static class CheckJsonOutput
{
    /// <summary>Runs the check and writes the document.</summary>
    /// <param name="options">The command options.</param>
    /// <param name="args">The inputs, selected as every command selects them (IMPL 20.3.1).</param>
    /// <param name="cancellationToken">Cancels the check; a cancelled check writes nothing.</param>
    /// <returns>The exit code: zero when the result is accepted.</returns>
    public static int Run(KimiOptions options, string[] args, CancellationToken cancellationToken)
    {
        var stdout = Console.Out;
        Console.SetOut(Console.Error);
        var document = Create(options, args, cancellationToken);
        Publish(stdout, document, cancellationToken);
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

    /// <summary>Checks one unit and forms its document.</summary>
    /// <param name="options">The command options; <c>Target</c> is the --Target value the project's target selection reads.</param>
    /// <param name="args">The input.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <param name="inputSource">The project's reads, or the disk by default; selection reads the disk.</param>
    /// <returns>The document; a failed selection, or a project that cannot be loaded or whose target selection fails, is Blocked (SPEC 23.2.2).</returns>
    internal static CheckDocument Create(KimiOptions options, string[] args, CancellationToken cancellationToken, CheckInputSource? inputSource = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var inputs = new HashingInputSource(inputSource ?? CheckInputSource.Disk);
        var kimigayo = Kimigayo.CreateSilent();
        var target = options.Target;
        var solution = new Solution(kimigayo);
        IReadOnlyList<string>? failures;
        if (args.Length > 1)
        {
            // PLAN G1258: one input until G1258's unit decides how a solution combines with other inputs; that unit removes this limit.
            failures = ["JSON output checks one project; give one project file, directory or source file."];
        }
        else
        {
            // IMPL 20.3.1, SPEC 23.2.3: the input is every command's selection; its Input error, or a selection holding other than one
            // project, is the unit's record while kimi.check/2 holds one unit (S1015's /3 moves it to the command).
            try
            {
                solution.LoadForBuild(null, options, args);
                var count = solution.SolutionFile.Projects.Count;
                failures = count == 1 ? null : [$"JSON output checks one project; the selection holds {count}."];
            }
            catch (CommandInputException ex)
            {
                failures = ex.Messages;
            }
        }

        if (failures is not null)
        {
            return CheckDocument.Create(CheckOutput.Blocked(DiagnosticCode.ProjectLoadFailed_Kd, default, failures), string.Empty, target, CheckMode.Product, options.Debug, inputs.Hashes);
        }

        var input = solution.SolutionFile.Projects[0];
        Project? project;
        if (input.EndsWith(Constants.KimiExtension, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                project = Project.CreateFromSource(kimigayo, input, options);
            }
            catch (PlatformNotSupportedException ex)
            {
                return CheckDocument.Create(CheckOutput.Blocked(DiagnosticCode.ProjectPreparationFailed_Kd, SourceIdentity.FromPath(input), ex.Message), input, target, CheckMode.Product, options.Debug, inputs.Hashes);
            }
        }
        else if (CheckService.Load(kimigayo, SourceIdentity.FromPath(input), inputs, out project) is { } failed)
        {
            return CheckDocument.Create(failed, input, target, CheckMode.Product, options.Debug, inputs.Hashes);
        }

        // IMPL 20.2.2: a project that omits LangVersion takes its solution's.
        project!.SolutionLanguageVersion = solution.SolutionFile.Configuration.LangVersion;

        // SPEC 23.2.1, 23.2.3: the unit's target is the project's selection (an implicit project's one target); the unit's check records
        // its failure, and unit.target is then the --Target value or the empty string.
        target = project!.ProjectFile.SelectTarget(target).Target ?? target;
        var output = CheckService.Run(project!, target, CheckMode.Product, options.Debug, inputs, cancellationToken);
        return CheckDocument.Create(output, input, target, CheckMode.Product, options.Debug, inputs.Hashes);
    }
}
