// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;

namespace Soundness;

/// <summary>Programs through the compiler, in process and without a file: the check that a build runs, and its verdict as one text,
/// <see cref="Accepted"/> or the Errors, each as its place and its code. Of a place only its kind is kept, so a moved line is no difference.</summary>
internal static partial class Checker
{
    internal const string Accepted = "accepted";

    /// <summary>The place of an Error in the functions that hold the short storage: it says that the storage dies, whatever the use is.</summary>
    internal const string Frame = "frame:";

    /// <summary>The place of an Error at the <c>let</c> that writes the carrier: the use behind it was not asked.</summary>
    internal const string Carrier = "carrier:";

    private const string Use = "use:";

    // What the compiler gives instead of a verdict: a check that throws or does not end.
    private const string Fault = "fault:";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>Gets the Errors that say nothing of the relation at the use: they stand before it, or the compiler ends at a limit or a contract of its own.</summary>
    internal static string[] NoVerdicts => [Frame, Carrier, Use + nameof(DiagnosticCode.Unsupported_Kd), Use + nameof(DiagnosticCode.OwnershipDepthLimit_Kd), Use + nameof(DiagnosticCode.InternalInvariant_Kd)];

    /// <summary>Gives each program its verdict, on all cores but two.</summary>
    /// <param name="samples">The programs.</param>
    /// <returns>The work.</returns>
    internal static Task Check(IReadOnlyList<Sample> samples)
        => Parallel.ForAsync(0, samples.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) }, async (i, token) =>
        {
            try
            {
                samples[i].Verdict = await Task.Run(() => VerdictOf(Check(samples[i].Text), samples[i].Text), token).WaitAsync(Limit, token);
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                samples[i].Verdict = Fault + (e is TimeoutException ? "no end" : e.GetType().Name);
            }
        });

    /// <summary>Checks one program as a Library, or as a test build.</summary>
    /// <param name="source">The program.</param>
    /// <param name="isTest">Whether it is a test build.</param>
    /// <returns>The checked compilation.</returns>
    internal static Compilation Check(string source, bool isTest = false)
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.OutputKind = isTest ? OutputKind.Application : OutputKind.Library;
        c.IsTestBuild = isTest;
        if (!c.Prepare(TargetProfile.Windows.Target))
        {
            throw new InvalidOperationException("The compiler does not know the target " + TargetProfile.Windows.Target);
        }

        c.Kotonoha.AddSource(new SourceDocument("main.kimi", source, isTestOnly: isTest));
        c.Check();
        return c;
    }

    internal static string VerdictOf(Compilation c, string source) => c.Accepts ? Accepted : ErrorsOf(c, source);

    internal static string ErrorsOf(Compilation c, string source)
        => string.Join(' ', c.Diagnostics.Finalize().Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error)
            .Select(x => PlaceOf(source, x.Span?.Start ?? 0) + x.Code).Distinct().Order(StringComparer.Ordinal));

    /// <summary>Gets whether the check threw, did not end, or rejected the program without an Error: no family of failures explains that.</summary>
    /// <param name="verdict">The verdict.</param>
    /// <returns>Whether it did.</returns>
    internal static bool IsFault(string verdict) => verdict.Length == 0 || verdict.StartsWith(Fault, StringComparison.Ordinal);

    /// <summary>Gets whether the compiler failed on the program: a fault, or an Error that names a broken contract of its own.</summary>
    /// <param name="verdict">The verdict.</param>
    /// <returns>Whether it did.</returns>
    internal static bool IsInternalError(string verdict) => IsFault(verdict) || verdict.Contains(nameof(DiagnosticCode.InternalInvariant_Kd), StringComparison.Ordinal);

    // The names are TwinWriter's: the frame begins at `outer` or, where `run` holds the short storage itself, at `run`.
    private static string PlaceOf(string source, int at)
        => FrameStart().Match(source) is { Success: true } frame && frame.Index <= at ? Frame
            : CarrierLet().Matches(source).Any(x => x.Index <= at && at < x.Index + x.Length) ? Carrier
            : Use;

    [GeneratedRegex(@"^    (public )?func (outer|run)\(", RegexOptions.Multiline)]
    private static partial Regex FrameStart();

    // With the clauses of the Type's Origin set, one a line.
    [GeneratedRegex(@"^ +let (w0|w1|w2|c7)\b.*(\n +origin .*)*", RegexOptions.Multiline)]
    private static partial Regex CarrierLet();
}
