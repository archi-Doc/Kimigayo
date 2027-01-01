// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Build;
using Kimi.Testing;

namespace Kimi.Execution;

/// <summary>A test program that can be run: a folder with the IR and the link manifest, and what its cases run with. Plain data.</summary>
/// <param name="Paths">Its files.</param>
/// <param name="Catalog">Its cases.</param>
/// <param name="Settings">The project's <c>Test</c> settings.</param>
/// <param name="Directory">The project's directory, in which each case runs, as a full path.</param>
internal sealed record PreparedProgram(ArtifactPaths Paths, TestCatalog Catalog, TestSettings Settings, string Directory)
{
    /// <summary>Gets the folder that holds everything of the program.</summary>
    internal string Folder => Path.GetDirectoryName(this.Paths.Ir)!;
}
