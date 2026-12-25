// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace XunitTest;

/// <summary>Files that exist in memory only: a check over them writes and reads no file.</summary>
/// <param name="files">The files' bytes by full path, compared as paths are (<see cref="SourceIdentity.PathComparer"/>); complete here, since the listings are taken once.</param>
internal sealed class MemoryInputSource(Dictionary<string, byte[]> files) : CheckInputSource
{
    private readonly ILookup<string, string> listings = files.Keys.ToLookup(static x => Path.GetDirectoryName(x)!, SourceIdentity.PathComparer);

    public override bool Exists(string path) => files.ContainsKey(path);

    public override byte[] ReadAllBytes(string path) => files.TryGetValue(path, out var bytes) ? bytes : throw new FileNotFoundException(path);

    public override SourceContent ReadSource(string path) => SourceContent.FromBytes(this.ReadAllBytes(path));

    public override string[] GetFiles(string directory, string pattern)
        => [.. this.listings[directory].Where(x => x.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)];
}
