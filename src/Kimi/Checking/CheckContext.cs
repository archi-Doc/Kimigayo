// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Diagnostics;

namespace Kimi.Checking;

/// <summary>Carries one check through the shared check entry (SPEC 23.2.2).</summary>
/// <remarks>
/// Commands pass no context: they read through the project's own source (<c>Project.InputSource</c>) and render each result themselves. A
/// context supplies the inputs and collects what its caller finalizes: every diagnostic of the request in one owner, and the compilation of
/// a Completed check.
/// </remarks>
/// <param name="inputs">The input source of the check.</param>
/// <param name="collectHover">Whether to collect documentation and what questions about the sources read (<see cref="KeptAnalysis"/>).</param>
internal sealed class CheckContext(CheckInputSource inputs, bool collectHover = false)
{
    /// <summary>Gets a value indicating whether the check collects what questions about the sources read.</summary>
    public bool CollectHover { get; } = collectHover;

    /// <summary>Gets the input source of the check.</summary>
    public CheckInputSource Inputs { get; } = inputs;

    /// <summary>Gets the diagnostic owner of this check request (SPEC 23.1).</summary>
    public DiagnosticOwner Diagnostics { get; } = new();

    /// <summary>
    /// Gets or sets the compilation whose front end ran (SPEC 23.2.2, step 3) or whose preparation left it no module to analyze
    /// (<c>Compilation.AnalyzesNoModule</c>), or <see langword="null"/> while input preparation has not established every input,
    /// which blocks the check (SPEC 23.2.2).
    /// </summary>
    public Compilation? Compilation { get; set; }
}
