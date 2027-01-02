// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;
using Kimi.Pipes;

#pragma warning disable SA1402 // The view and its items are one unit.

namespace Kimi.Mcp;

/// <summary>What more there is to say of a document that an editor has otherwise. NoFile: the disk has no such file. TextNotKnown: the editor's server lost a change of it.</summary>
internal enum NotSeenReason : byte
{
    NoFile,
    TextNotKnown,
}

/// <summary>A document that an editor has otherwise than the disk.</summary>
internal readonly record struct NotSeenItem(string File, NotSeenReason? Why);

/// <summary>What an answer on the files as they are now tells of the open editors, whose texts it did not see.</summary>
/// <param name="Found">Whether an editor was found.</param>
/// <param name="Otherwise">The documents of which the state speaks that it has otherwise: how many, and the first ones; null for none.</param>
/// <param name="NotKnown">Why what an editor has is not known; null where it is.</param>
internal sealed record EditorView(bool Found, AnswerList<NotSeenItem>? Otherwise = null, string? NotKnown = null)
{
    /// <summary>How many documents are named; the others are counted.</summary>
    public const int MaximumNames = 10;

    /// <summary>Holds what the editors said against a state of the disk.</summary>
    /// <param name="said">What they said.</param>
    /// <param name="state">The state.</param>
    /// <param name="written">The documents that this request wrote since, which are not told.</param>
    /// <returns>The view.</returns>
    public static EditorView Of(EditorTexts said, Snapshot state, IEnumerable<SourceIdentity> written)
    {
        // Each document once, which the set makes. The project's own first, then those of its dependencies, which are named by their full paths.
        var folder = Path.GetDirectoryName(state.Input.Value)!;
        NotSeenItem[] items = [.. Differing(said, state).ExceptBy(written, static x => x.File)
            .Select(x => new NotSeenItem(TryAnswer.Name(x.File.Value, folder), x.State.Absent ? NotSeenReason.NoFile : x.Digest is null ? NotSeenReason.TextNotKnown : null))
            .OrderBy(static x => Path.IsPathFullyQualified(x.File)).ThenBy(static x => x.File, StringComparer.Ordinal)];
        return new(said.Found, items is [] ? null : new(items.Length, [.. items.Take(MaximumNames)]), said.NotKnown ?? Unread());

        // A project that does not load has no sources in the state, so an open one cannot be held against it.
        string? Unread() => ProjectsOf(state)
            .Where(x => InputKey.Listing(Path.GetDirectoryName(x.Value)!, InputKey.SourcePattern) is var own && !state.States.ContainsKey(own) && said.Texts.Any(y => InputKey.TryGetListing(y.File, out var shown) && shown == own))
            .Select(x => (x == state.Input ? "the project" : TryAnswer.Name(x.Value, folder)) + " does not load, so what an editor has of its sources otherwise is not known").FirstOrDefault();
    }

    // The project files that a state names: its own, and those of its dependencies.
    internal static IEnumerable<SourceIdentity> ProjectsOf(Snapshot state)
        => state.States.Keys.Where(static x => x.Kind == InputKind.File && x.Identity.Value.EndsWith(Constants.KimiProjectExtension, StringComparison.OrdinalIgnoreCase)).Select(static x => x.Identity);

    // The open documents that an editor has otherwise than a state that speaks of them, with its state and the digest that the editor has, null where it knows none. One that two
    // editors have stands there twice.
    internal static IEnumerable<(SourceIdentity File, InputState State, string? Digest)> Differing(EditorTexts said, Snapshot state)
        => said.Texts.Select(x => (x.File, State: state.StateOf(x.File)!, x.Digest)).Where(static x => x.State is not null && (x.Digest is null || x.Digest != DigestOf(x.State)));

    // The digest of a document's text, or null where no text is there.
    internal static string? DigestOf(InputState state) => PathChange.TextOf(state.Content) is { } text ? EditorTexts.DigestOf(text.SourceText) : null;
}
