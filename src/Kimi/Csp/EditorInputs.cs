// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

#pragma warning disable SA1402 // What is given for a taking and its supplier are one unit.

namespace Kimi.Csp;

/// <summary>What an open document is beside its file, as one taking found the two (settled design 2.5). Nobody typed in the first three, so the file's own state counts. AsFile: the two
/// are the same (<see cref="SourceContent.SameLines"/>). NotReadAgain: the file was written, and the editor has not read it again. Deleted: the file is gone. Of the others the editor's
/// text counts. UnsavedAndWritten: the file is another than the one last agreed on, too. NoFile: a new document, or one that was typed in and whose file is gone. NotUtf8: the file's
/// bytes are none, so that saving mends nothing. TextNotKnown: a change could not be followed, and the state is that failure. Who typed and who wrote is told as far as the runs of the
/// watch looked (<see cref="InputEntry.Agree"/>): who saves and types on before one did is told UnsavedAndWritten of his own text.</summary>
internal enum OpenStanding : byte
{
    AsFile,
    NotReadAgain,
    Deleted,
    Unsaved,
    UnsavedAndWritten,
    NoFile,
    NotUtf8,
    TextNotKnown,
}

/// <summary>What the state owner gives for one taking, in one turn (<see cref="Workspace.Give"/>). Nothing is filled up later.</summary>
/// <param name="Project">The project as the watch spells it, where it is watched. Its session is made with that name, for a listing's names are full paths (<c>c:\</c> is not <c>C:\</c>).</param>
/// <param name="Documents">Every open document.</param>
/// <param name="Results">The last results of the project's units.</param>
internal sealed record EditorState(SourceIdentity Project, OpenDocumentView[] Documents, UnitResult[] Results);

/// <summary>The supplier of one taking beside an editor (<see cref="Session.Take"/>): an open document lies over its file as it is read now, and everything else is the disk's.</summary>
internal sealed class EditorInputs
{
    private readonly Dictionary<SourceIdentity, OpenDocumentView> open;
    private readonly Dictionary<SourceIdentity, OpenStanding> standings = [];
    private readonly ObservedInputs documents; // A listing asks for them, too.

    /// <summary>Initializes a new instance of the <see cref="EditorInputs"/> class.</summary>
    /// <param name="state">What the state owner gave before the disk is read.</param>
    public EditorInputs(EditorState state)
    {
        this.open = state.Documents.ToDictionary(static x => x.Identity);
        this.documents = new(this.Observe);
    }

    /// <summary>Gets the standing of each open document that the taking asked for, so none of another project.</summary>
    public IReadOnlyDictionary<SourceIdentity, OpenStanding> Standings => this.standings;

    /// <summary>Observes an input.</summary>
    /// <param name="key">The input.</param>
    /// <returns>The state.</returns>
    public InputState Read(InputKey key)
        => key.Kind == InputKind.Listing ? DiskReader.MergeListing(key, DiskReader.Read(key), [.. this.open.Keys.Where(x => InputKey.TryGetListing(x, out var own) && own == key && !this.documents.Read(InputKey.File(x)).Absent).Select(static x => x.Value)]) :
            this.open.ContainsKey(key.Identity) ? this.documents.Read(key) : DiskReader.Read(key);

    private InputState Observe(InputKey key)
    {
        var (document, file) = (this.open[key.Identity], DiskReader.ReadShared(key.Identity.Value));
        var (text, untouched) = (PathChange.TextOf(file.Content)?.SourceText, document.Text is not null && document.Text == document.Agreed);
        var standing =
            document.Text is null ? OpenStanding.TextNotKnown :
            SourceContent.SameLines(document.Text, text) ? OpenStanding.AsFile :
            file.Absent ? (untouched ? OpenStanding.Deleted : OpenStanding.NoFile) :
            untouched ? OpenStanding.NotReadAgain :
            file.Content is not null && text is null ? OpenStanding.NotUtf8 :
            text is null || document.Agreed is null || SourceContent.SameLines(document.Agreed, text) ? OpenStanding.Unsaved : OpenStanding.UnsavedAndWritten;
        this.standings.Add(key.Identity, standing);
        return standing <= OpenStanding.Deleted ? file : document.Over(file);
    }
}
