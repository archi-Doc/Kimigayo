// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1402 // The input model is one vocabulary.

namespace Kimi.Checking;

/// <summary>The kind of an input (SPEC 23.2.1).</summary>
internal enum InputKind : byte
{
    /// <summary>A source, project or lock file.</summary>
    File,

    /// <summary>A directory listing with a pattern.</summary>
    Listing,
}

/// <summary>Identifies one input: a file, or a directory listing with its pattern.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Identity">The file or directory.</param>
/// <param name="Pattern">The listing pattern, or empty for a file.</param>
internal readonly record struct InputKey(InputKind Kind, SourceIdentity Identity, string Pattern)
{
    /// <summary>The discovery pattern.</summary>
    public const string SourcePattern = "*.kimi";

    /// <summary>The candidate pattern.</summary>
    public const string ProjectPattern = "*.kimiproj";

    /// <summary>Creates a file key.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The key.</returns>
    public static InputKey File(string path) => new(InputKind.File, SourceIdentity.FromPath(path), string.Empty);

    /// <summary>Creates a file key.</summary>
    /// <param name="identity">The file identity.</param>
    /// <returns>The key.</returns>
    public static InputKey File(SourceIdentity identity) => new(InputKind.File, identity, string.Empty);

    /// <summary>Creates a listing key.</summary>
    /// <param name="directory">The directory path.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The key.</returns>
    public static InputKey Listing(string directory, string pattern) => new(InputKind.Listing, SourceIdentity.FromPath(directory), pattern);

    /// <summary>Gets the listing key of a file's directory whose pattern matches the file, if any.</summary>
    /// <param name="identity">The file.</param>
    /// <param name="key">The listing key.</param>
    /// <returns><see langword="true"/> when a pattern matches.</returns>
    public static bool TryGetListing(SourceIdentity identity, out InputKey key)
    {
        key = default;
        var path = identity.Value;
        var pattern = path.EndsWith(".kimi", StringComparison.OrdinalIgnoreCase) ? SourcePattern :
            path.EndsWith(".kimiproj", StringComparison.OrdinalIgnoreCase) ? ProjectPattern : null;
        if (pattern is null || Path.GetDirectoryName(path) is not { } directory)
        {
            return false;
        }

        key = Listing(directory, pattern);
        return true;
    }

    /// <inheritdoc/>
    public override string ToString() => this.Kind == InputKind.File ? this.Identity.Value : Path.Combine(this.Identity.Value, this.Pattern);
}

/// <summary>A failed read as data (SPEC 23.2.1): the exception that the host raised, which every reader of the input throws again, so each record of it has
/// the host's own words; and its identity, the exception's type and its code, which hold no path and no language of the host.</summary>
/// <param name="exception">The exception.</param>
internal sealed class ReadFailure(Exception exception)
{
    /// <summary>Gets the exception; <c>throw</c> begins its stack trace anew each time.</summary>
    public Exception Exception { get; } = exception;

    /// <summary>Gets the identity.</summary>
    public (string Type, int Code) Identity => (this.Exception.GetType().FullName!, this.Exception.HResult);

    /// <summary>Compares the identities of two failures.</summary>
    /// <param name="other">The other failure.</param>
    /// <returns><see langword="true"/> when both are of one type and one code.</returns>
    public bool SameIdentity(ReadFailure? other)
        => other is not null && this.Identity == other.Identity;
}

/// <summary>An immutable observation of one input: its identity (SPEC 23.2.1) and the disk facts that drive re-validation.</summary>
internal sealed class InputState
{
    /// <summary>Gets a value indicating whether the input is established: readable and synchronized.</summary>
    public bool Established { get; init; } = true;

    /// <summary>Gets the failure of a read that gave nothing: an unestablished input's, and an absent file's, whose file or whose folder is missing.</summary>
    public ReadFailure? Failure { get; init; }

    /// <summary>Gets a value indicating whether no file is at the path: an established absence, or an unestablished read of what is no file, such as
    /// a folder.</summary>
    public bool Absent { get; init; }

    /// <summary>Gets the content of a present file: disk bytes, or the text of an open document.</summary>
    public SourceContent? Content { get; init; }

    /// <summary>Gets the names of a listing: its disk names plus the matching open documents, as full paths in ordinal order.</summary>
    public string[]? Names { get; init; }

    /// <summary>Gets the disk names of a listing, retained for reuse while the directory is unchanged.</summary>
    public string[]? DiskNames { get; init; }

    /// <summary>Gets a value indicating whether the content comes from an open document.</summary>
    public bool Overlay { get; init; }

    /// <summary>Gets the disk timestamp in ticks of the file or directory, or 0 when unknown.</summary>
    public long Stamp { get; init; }

    /// <summary>Gets the disk length of a file, or -1 when unknown.</summary>
    public long Length { get; init; } = -1;

    /// <summary>Creates the state of an unestablished input.</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="stamp">The disk timestamp, if known.</param>
    /// <param name="overlay">Whether an open document overrides the file.</param>
    /// <param name="length">The disk length, if known.</param>
    /// <returns>The state.</returns>
    public static InputState Unestablished(ReadFailure failure, long stamp = 0, bool overlay = false, long length = -1)
        => new() { Established = false, Failure = failure, Stamp = stamp, Overlay = overlay, Length = length };

    /// <summary>Compares the whole identity: the failure, an absence's included, or the bytes or the names.</summary>
    /// <param name="other">The other state.</param>
    /// <returns><see langword="true"/> when a check would observe the same input.</returns>
    public bool SameIdentity(InputState? other)
    {
        if (other is null)
        {
            return false;
        }

        if (this.Failure is not null || other.Failure is not null)
        {
            return this.Absent == other.Absent && this.Failure?.SameIdentity(other.Failure) == true;
        }

        if (this.Names is { } names)
        {
            return other.Names is { } otherNames && names.AsSpan().SequenceEqual(otherNames);
        }

        return this.Content is { } content && other.Content is { } otherContent && content.SameBytes(otherContent);
    }

    /// <summary>Tells whether a document surely has one state in both: the same bytes, or that it is not there, whatever the host said of the absence. What could
    /// not be read is equal to nothing, also where it failed in one way.</summary>
    /// <param name="other">The other state; null where it does not speak of the document.</param>
    /// <returns><see langword="true"/> when both are established and the same.</returns>
    public bool SameDocument(InputState? other)
        => this.Established && other is { Established: true } && ((this.Absent && other.Absent) || this.SameIdentity(other));
}
