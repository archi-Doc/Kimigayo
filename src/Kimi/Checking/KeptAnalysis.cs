// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;

namespace Kimi.Checking;

/// <summary>What a Completed check leaves for questions about what its sources mean: the one door to the unit's <see cref="Compilation"/>.</summary>
/// <remarks>
/// A question may form Types in the compilation, so they are asked one at a time; each is a site of the compile stack (DECISIONS R4-M178). Whoever keeps an
/// analysis keeps the whole compilation: an editor's check asks for its index and lets go of it.
/// </remarks>
internal sealed class KeptAnalysis
{
    private readonly Compilation compilation;

    private KeptAnalysis(Compilation compilation) => this.compilation = compilation;

    /// <summary>Gets the analysis that a check left.</summary>
    /// <param name="context">The check's context, which collected what questions read (<see cref="CheckContext.CollectHover"/>).</param>
    /// <param name="output">The check's output.</param>
    /// <returns>The analysis, or null where the check is not Completed: a Faulted one may leave a compilation too.</returns>
    public static KeptAnalysis? Of(CheckContext context, CheckOutput output)
        => output.Outcome == CheckOutcome.Completed ? new(context.Compilation!) : null;

    /// <summary>Describes every Name and operation of the unit's own sources, as editors show them.</summary>
    /// <returns>The index, or null where it could not be made; and why it or a part of the documentation is wanting, or null.</returns>
    public (HoverSnapshot? Index, string? Fault) Index()
    {
        if (!CompilerThread.IsCurrent)
        {
            return CompilerThread.Run(this, static x => x.Index());
        }

        var index = TryCreateHover(this.compilation, static c => HoverBuilder.Create(c), out var fault);
        return (index, fault ?? this.compilation.DocumentationFailure);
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
}
