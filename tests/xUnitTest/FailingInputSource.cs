// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace XunitTest;

/// <summary>The disk, but one path's existence query, read, source read or listing throws the given exception.</summary>
/// <remarks>A file that exists but cannot be read still exists (<see cref="CheckInputSource.Exists"/>), so the existence query's throw is
/// no read failure: it is the tests' seam for an internal fault in an implicit unit's load (PLAN G1653).</remarks>
/// <param name="failing">The file or directory whose read throws.</param>
/// <param name="failure">The exception.</param>
internal sealed class FailingInputSource(string failing, Exception failure) : CheckInputSource
{
    public override bool Exists(string path) => SourceIdentity.PathComparer.Equals(path, failing) ? throw failure : Disk.Exists(path);

    public override byte[] ReadAllBytes(string path) => SourceIdentity.PathComparer.Equals(path, failing) ? throw failure : Disk.ReadAllBytes(path);

    public override SourceContent ReadSource(string path) => SourceIdentity.PathComparer.Equals(path, failing) ? throw failure : Disk.ReadSource(path);

    public override string[] GetFiles(string directory, string pattern) => SourceIdentity.PathComparer.Equals(directory, failing) ? throw failure : Disk.GetFiles(directory, pattern);
}
