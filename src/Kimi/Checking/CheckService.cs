// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Command;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Checking;

/// <summary>Checks a loaded unit (<see cref="Project.Load"/>) and returns the immutable output of each check unit (SPEC 23.2).</summary>
/// <remarks>
/// The unit's compilation lives only for one call: its diagnostics become <see cref="CheckDiagnostic"/> records, and the
/// compilation is released, unless the caller gives the context, which holds it. The service holds no state, so any number of callers may share it.
/// </remarks>
internal static class CheckService
{
    /// <summary>Checks one unit.</summary>
    /// <param name="project">The loaded project; the check sets its options and renders nothing, whatever its compiler service.</param>
    /// <param name="target">The unit's target.</param>
    /// <param name="mode">The unit's mode.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <param name="inputs">The input source.</param>
    /// <param name="cancellationToken">The check's cancellation: once it is cancelled, an <see cref="OperationCanceledException"/> leaves the
    /// check; any other is the check's fault (<see cref="DiagnosticFaults.IsCancellation"/>).</param>
    /// <param name="collectHover">Whether to collect documentation and optional editor information.</param>
    /// <returns>The output.</returns>
    /// <exception cref="PendingInputException">The check needs an input with an event after its base.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled; a cancelled check has no output (SPEC 23.2.2).</exception>
    public static CheckOutput Run(Project project, string target, CheckMode mode, bool debug, CheckInputSource inputs, CancellationToken cancellationToken, bool collectHover = false)
        => Run(project, target, mode, debug, new CheckContext(inputs, collectHover), cancellationToken);

    /// <summary>Checks one unit in its caller's context, which then holds the compilation that an accepted unit is generated from.</summary>
    /// <param name="project">The loaded project, as above.</param>
    /// <param name="target">The unit's target.</param>
    /// <param name="mode">The unit's mode.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <param name="context">The context, new.</param>
    /// <param name="cancellationToken">The check's cancellation, as above.</param>
    /// <returns>The output.</returns>
    public static CheckOutput Run(Project project, string target, CheckMode mode, bool debug, CheckContext context, CancellationToken cancellationToken)
    {
        if (!CompilerThread.IsCurrent)
        {
            return CompilerThread.Run(
                (project, target, mode, debug, context, cancellationToken),
                static s => Run(s.project, s.target, s.mode, s.debug, s.context, s.cancellationToken));
        }

        var location = project.Input; // SPEC 23.2.3, IMPL 20.3.1: a unit's fault is at its input, as its load's is (Project.Load).
        project.KimiOptions = new KimiOptions { Target = target, Debug = debug };
        var accepted = false;
        Exception? failure = null;
        try
        {
            accepted = mode == CheckMode.Product
                ? project.Check(context, cancellationToken)
                : project.PrepareTests(cancellationToken, context) is not null;
        }
        catch (DiagnosticContractException ex)
        {
            // SPEC 23.2.2: a violated contract discards every partial record.
            return Faulted(ex.Fault, ex, location);
        }
        catch (Exception ex) when (ex is not PendingInputException && !DiagnosticFaults.IsCancellation(ex, cancellationToken))
        {
            failure = ex; // The check threw, before its front end or in it, while collection stayed intact: the valid records are kept.
        }

        DiagnosticResult result;
        try
        {
            // SPEC 23.2.2, 23.1: a rejected result that publishes no Error violates the diagnostic contract; the front end
            // reports its fallback where the command does, so a violation here is a defect of the check entry's input path.
            result = context.Diagnostics.Finalize(rejected: failure is null && !accepted);
        }
        catch (Exception ex) when (!DiagnosticFaults.IsCancellation(ex, cancellationToken))
        {
            return Faulted(ex is DiagnosticContractException contract ? contract.Fault : DiagnosticFault.Collection, ex, location);
        }

        if (failure is not null)
        {
            return Faulted(DiagnosticFault.Exception, failure, location, result);
        }

        // SPEC 23.2.2: the outcome follows from how the check ended. Inputs that were never established leave no compilation and the
        // check Blocked; a compilation is Completed, whether its front end ran or its preparation left it no module to analyze
        // (Compilation.AnalyzesNoModule).
        if (context.Compilation is not { } compilation)
        {
            return new(CheckOutcome.Blocked, false, TestPresence.Unknown, result);
        }

        var presence = mode == CheckMode.Product ? ScanTestPresence(compilation) : TestPresence.Unknown;
        string? hoverFault = null;
        var hover = context.CollectHover ? TryCreateHover(compilation, static c => HoverBuilder.Create(c), out hoverFault) : null;
        hoverFault ??= compilation.DocumentationFailure;
        return new(CheckOutcome.Completed, accepted, presence, result) { Hover = hover, HoverFault = hoverFault, ReadsDebug = compilation.ReadsDebug, Tests = accepted && mode == CheckMode.Test ? [.. compilation.Tests.Cases] : null };
    }

    /// <summary>Gives the values of the Conditions that a check of a unit selects the root module's source by (SPEC 19.2), without a check.</summary>
    /// <param name="project">The loaded project.</param>
    /// <param name="target">The unit's target.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <param name="inputs">The input source.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The values, or null where the unit's check ends before it has them and says why (<see cref="Project.Conditions"/>).</returns>
    public static IReadOnlyDictionary<string, BasicValue>? Conditions(Project project, string target, bool debug, CheckInputSource inputs, CancellationToken cancellationToken = default)
    {
        project.KimiOptions = new KimiOptions { Target = target, Debug = debug };
        return project.Conditions(inputs, cancellationToken);
    }

    /// <summary>Gives the dependencies that a unit's own sources can name, each with its sources and the values of its Conditions, without a check.</summary>
    /// <param name="project">The loaded project.</param>
    /// <param name="target">The unit's target.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <param name="inputs">The input source.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The dependencies (<see cref="Project.Dependencies"/>).</returns>
    public static DirectDependency[] Dependencies(Project project, string target, bool debug, CheckInputSource inputs, CancellationToken cancellationToken = default)
    {
        project.KimiOptions = new KimiOptions { Target = target, Debug = debug };
        return project.Dependencies(inputs, cancellationToken);
    }

    // SPEC 23.4: optional projection has no authority to alter finalized diagnostics, acceptance or TestPresence.
    // Pass state separately so the production factory is a shared static delegate, without a closure per check.
    internal static HoverSnapshot? TryCreateHover<T>(T state, Func<T, HoverSnapshot> create, out string? fault)
    {
        fault = null;
        try
        {
            return create(state);
        }
        catch (Exception ex) when (HoverLimits.OptionalHoverFailure(ex))
        {
            fault = ex.Message;
            return null;
        }
    }

    // SPEC 23.2.1, 23.3: a syntax-level scan of the project's own sources; semantic failures never hide a marker. No is an answer only
    // when every such source parsed without source errors, so a compilation that parsed none (AnalyzesNoModule) is Unknown.
    internal static TestPresence ScanTestPresence(Compilation compilation)
    {
        var finder = new MarkerFinder();
        finder.Visit(compilation.Kotonoha.RootKoto);
        return finder.Found ? TestPresence.Yes
            : compilation.AnalyzesNoModule || compilation.Diagnostics.HasSyntaxErrors(compilation.Kotonoha) ? TestPresence.Unknown
            : TestPresence.No;
    }

    // DECISIONS CS-M7: whether a project's Test unit is checked beside its Product: with TestSources, or where a Product check found a #Test or
    // could not tell.
    internal static bool ChecksTests(bool hasTestSources, TestPresence product)
        => hasTestSources || product != TestPresence.No;

    // SPEC 23.2.2: exactly one CheckFaulted_Kd Error explains a Faulted result; earlier records are kept only when collection stayed intact.
    private static CheckOutput Faulted(DiagnosticFault fault, Exception exception, string? location, DiagnosticResult? kept = null)
        => new(CheckOutcome.Faulted, false, TestPresence.Unknown, DiagnosticFaults.Create(fault, exception, location, kept));

    private sealed class MarkerFinder : KotoVisitor
    {
        public bool Found { get; private set; }

        public override void Visit(Koto node)
        {
            if (this.Found)
            {
                return;
            }

            if (node is FunctionKoto && TestDefinition.Marker(node) is not null)
            {
                this.Found = true;
                return;
            }

            base.Visit(node);
        }
    }
}
