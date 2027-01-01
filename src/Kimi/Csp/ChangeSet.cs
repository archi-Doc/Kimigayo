// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Unicode;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // The edits, the changes that they make and their failures are one vocabulary.

namespace Kimi.Csp;

/// <summary>What became of a document, or of the lines that edits touch.</summary>
internal enum DocumentChange : byte
{
    Edited,
    ReplacedWhole,
    Created,
    Deleted,
    Unchanged,
}

/// <summary>Why an edit cannot be made. Up to <see cref="PartNotThere"/>: its place is not decided. Up to <see cref="NotRead"/>: the base has another state of the document than the edit
/// needs. The others: the document may not be edited, or the edit makes no text, does not go with another one, or takes what a state does not have.</summary>
internal enum EditReason : byte
{
    NoPlace,
    SeveralPlaces,
    NoDeclaration,
    SeveralDeclarations,
    GivenByTheLanguage,
    ModuleNotRead,
    StartShared,
    EndUnsure,
    PartGuessed,
    PartNotThere,
    AlreadyThere,
    NotThere,
    AnotherState,
    NotRead,
    ProjectNotLoaded,
    ConfigurationRefused,
    ProjectOrLockFile,
    DependencyFile,
    OutsideTheProject,
    NoSource,
    SecondFileOfALoneSource,
    BehindALink,
    DiskNotAsked,
    NoFileName,
    NotUtf8,
    SplitCharacter,
    Overlap,
    EditedTwice,
    NotReadThere,
    NotKnownThere,
}

/// <summary>An edit as a client asks for it: a document and what becomes of it. All places are the base's.</summary>
/// <param name="File">The document.</param>
/// <param name="Text">The new text; empty where there is none.</param>
internal abstract record DocumentEdit(SourceIdentity File, string Text)
{
    /// <summary>Gives the edits of a repair.</summary>
    /// <param name="repair">The repair.</param>
    /// <param name="sources">The source table of the unit whose result offers it, which alone its edits use.</param>
    /// <returns>The edits in the repair's order; each may be of another document.</returns>
    public static DocumentEdit[] Of(RepairCandidate repair, CheckSourceEntry[] sources)
        => Array.ConvertAll<RepairEdit, DocumentEdit>(repair.Edits, x => new Splice(SourceIdentity.FromPath(sources[x.Source].Path), x.Span, x.Text));

    /// <summary>The text takes the one place where the document, or a range of it, has a quotation.</summary>
    internal sealed record Replace(SourceIdentity File, string Quotation, string Text, SourceSpan? Within = null) : DocumentEdit(File, Text);

    /// <summary>The text takes a place that is known by its offsets. Of insertions at one place the one with the larger indentation stands first, inside what ends
    /// there.</summary>
    internal sealed record Splice(SourceIdentity File, SourceSpan Place, string Text, int Indent = 0) : DocumentEdit(File, Text);

    /// <summary>The text takes a part of the one declaration that has a name, or the one place where that part has a quotation. The file is the declaration's, or the
    /// project's own file where it may stand in any source of the project (<see cref="DeclarationPlaces"/>).</summary>
    internal sealed record Declared(SourceIdentity File, string Name, DeclarationPart Part, string? Quotation, string Text) : DocumentEdit(File, Text);

    /// <summary>The text replaces the whole document, whose byte order mark and line ends stay.</summary>
    internal sealed record Write(SourceIdentity File, string Text) : DocumentEdit(File, Text);

    /// <summary>The text, as it is written, is a new document.</summary>
    internal sealed record Create(SourceIdentity File, string Text) : DocumentEdit(File, Text);

    /// <summary>The document goes.</summary>
    internal sealed record Delete(SourceIdentity File) : DocumentEdit(File, string.Empty);

    /// <summary>The document gets the content, or the absence, that it has in another state.</summary>
    internal sealed record Restore(SourceIdentity File, Snapshot State) : DocumentEdit(File, string.Empty);

    /// <summary>The document gets the later state of a change that was made elsewhere, where it has the earlier one.</summary>
    internal sealed record Put(PathChange Change) : DocumentEdit(Change.File, string.Empty);
}

/// <summary>A place that was found, with the line on which it begins.</summary>
/// <param name="File">Its document.</param>
/// <param name="Range">The place.</param>
/// <param name="Line">The line.</param>
/// <param name="Name">Of a declaration, the shortest name that means it alone; null where none does.</param>
/// <param name="InDocument">Whether that name needs the document.</param>
internal readonly record struct FoundPlace(SourceIdentity File, SourceRange Range, DiagnosticExcerptLine Line, string? Name = null, bool InDocument = false);

/// <summary>What an edit by name leaves directly above its place.</summary>
internal enum LeftKind : byte
{
    /// <summary>A line comment above what it deletes.</summary>
    Comment,

    /// <summary>The directives before the whole that it replaces, which control only the first item of its text.</summary>
    Directive,
}

/// <summary>Lines directly above the place of an edit that stay, and that its text may not expect.</summary>
/// <param name="Edit">The edit's number.</param>
/// <param name="Kind">What they are.</param>
/// <param name="Place">The lines, to where the edit's place begins; of directives below an Attribute, to the declaration's own first line.</param>
internal readonly record struct LeftAbove(int Edit, LeftKind Kind, FoundPlace Place);

/// <summary>Where a name was looked for.</summary>
/// <param name="Files">How many documents were searched.</param>
/// <param name="Gaps">Those in which more may stand than was found: each with the number of its items that have no name that is known, which is 0 where only some syntax
/// error says so, and null for one that is no text that could be read.</param>
internal sealed record NameSearch(int Files, (SourceIdentity File, int? Unread)[] Gaps);

/// <summary>An edit that cannot be made.</summary>
/// <param name="Edit">Its number in the list, counted from 1.</param>
/// <param name="Reason">Why.</param>
/// <param name="File">Its document.</param>
/// <param name="Other">The number of the edit with which it does not go; 0 for none.</param>
/// <param name="Searched">The range in which its quotation was looked for.</param>
/// <param name="Found">How often it was found there.</param>
/// <param name="Places">The first of these places; of a name the declarations that it can mean, of a part the line that shows why it is none.</param>
internal sealed record EditFailure(int Edit, EditReason Reason, SourceIdentity File, int Other = 0, SourceRange? Searched = null, int Found = 0, FoundPlace[]? Places = null)
{
    /// <summary>Gets the name of the declaration, as the edit has it; null for an edit without one.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the reference name of the module in which the name was looked for, where that is not the project.</summary>
    public string? Module { get; init; }

    /// <summary>Gets what the language gives by the name, which no text declares.</summary>
    public string? Given { get; init; }

    /// <summary>Gets where the name was looked for, if that decided no declaration.</summary>
    public NameSearch? Search { get; init; }

    /// <summary>Gets the parts that the declaration does give, if it does not give the one asked for.</summary>
    public DeclarationPart[]? Parts { get; init; }
}

/// <summary>The lines of a document that a change takes or gives.</summary>
/// <param name="Text">The lines with their ends; null where the document is no UTF-8 text or could not be read.</param>
internal sealed record ChangedLines(string? Text);

/// <summary>The change of one document: the state that it has in the base, and the one that it has afterwards.</summary>
/// <param name="File">The document, as its project spells it.</param>
/// <param name="Before">The base's state.</param>
/// <param name="After">The later state.</param>
/// <param name="Edits">The edits of the text that make it, in the order of their places; null for a change of the whole document.</param>
internal sealed record PathChange(SourceIdentity File, InputState Before, InputState After, TextEdit[]? Edits)
{
    private const int MaximumPieces = 4;
    private const int MaximumBetween = 3;

    /// <summary>Gets the text of a content.</summary>
    /// <param name="content">The content, or null.</param>
    /// <returns>The text, or null where there is no content or its bytes are not UTF-8.</returns>
    public static SourceDocument? TextOf(SourceContent? content)
        => content is null || (content.Text is null && !Utf8.IsValid(content.GetBytes())) ? null : content.CreateDocument(string.Empty);

    /// <summary>Gets the edits without what they leave as it is, such as the lines that a quotation has around what it changes; of a whole document those that make its
    /// later text (<see cref="TextEdits.Between"/>).</summary>
    /// <returns>The edits in the order of their places, or null where one of the two is no text.</returns>
    public TextEdit[]? Exact()
        => TextOf(this.Before.Content) is not { } text || TextOf(this.After.Content) is not { } later ? null : this.Edits is null ? TextEdits.Between(text, later) :
            [.. this.Edits.SelectMany(x => TextEdits.Between(new(string.Empty, text.SourceText[x.Start..x.End]), new(string.Empty, x.Text)).Select(y => y with { Start = x.Start + y.Start }))];

    /// <summary>Tells the change in whole lines, as a difference of texts does: the document's, or that of the lines which edits touch, neighboring ones as one;
    /// equal lines are left out, but for a few between two changes.</summary>
    /// <returns>For each piece, what became of its part; its exact place in the base, null for the whole document; the base's line, counted from 0, at which the lines
    /// told begin; and these lines, the base's and the later ones, null for none. An edited part without either differs in line ends or the mark alone.</returns>
    public List<(DocumentChange Change, SourceRange? At, int Line, ChangedLines? Taken, ChangedLines? Given)> Parts()
    {
        var document = TextOf(this.Before.Content);
        if (this.Edits is null)
        {
            var change = Same(this.Before, this.After) ? DocumentChange.Unchanged :
                this.After.Absent ? DocumentChange.Deleted : this.Before.Absent ? DocumentChange.Created : DocumentChange.ReplacedWhole;
            return change == DocumentChange.Unchanged ? [(change, null, 0, null, null)] :
                Pieces(change, null, 0, this.Before.Absent ? null : new(document?.SourceText), this.After.Absent ? null : new(TextOf(this.After.Content)?.SourceText));
        }

        var parts = new List<(DocumentChange Change, SourceRange? At, int Line, ChangedLines? Taken, ChangedLines? Given)>();
        for (var i = 0; i < this.Edits.Length;)
        {
            var begin = i;
            var (first, last) = Touched(document!, this.Edits[i]);
            for (i++; i < this.Edits.Length && Touched(document!, this.Edits[i]) is var next && next.First <= last + 1; i++)
            {
                last = Math.Max(last, next.Last);
            }

            var start = document!.LineStarts[first];
            var taken = TextEdits.Lines(document, first, last + 1 - first);
            var given = TextEdits.Apply(taken, this.Edits[begin..i], start);
            var at = document.GetSourceRange(SourceSpan.FromBounds(this.Edits[begin].Start, this.Edits[i - 1].End));
            parts.AddRange(taken == given ? [(DocumentChange.Unchanged, at, first, null, null)] : Pieces(DocumentChange.Edited, at, first, new(taken), new(given)));
        }

        return parts;
    }

    /// <summary>Tells whether two states of a document are one: the same content or the same failure, or no file in both.</summary>
    /// <param name="state">The one state.</param>
    /// <param name="other">The other state.</param>
    /// <returns><see langword="true"/> where they are.</returns>
    public static bool Same(InputState state, InputState other) => state.SameIdentity(other) || (state.Absent && other.Absent);

    // The lines of a part that differ, a piece for each change; those with few equal lines between them are one, and the last piece takes what follows, so a text
    // that is written anew has an end.
    private static List<(DocumentChange Change, SourceRange? At, int Line, ChangedLines? Taken, ChangedLines? Given)> Pieces(DocumentChange change, SourceRange? at, int line, ChangedLines? taken, ChangedLines? given)
    {
        if (taken?.Text is not { } before || given?.Text is not { } after)
        {
            return [(change, at, line, taken, given)];
        }

        SourceDocument one = new(string.Empty, before), other = new(string.Empty, after);
        var pieces = new List<LineBlock>();
        foreach (var block in TextEdits.Blocks(one, other))
        {
            if (pieces is [.., var last] && (pieces.Count == MaximumPieces || block.Line - last.Line - last.Count <= MaximumBetween))
            {
                pieces[^1] = last with { Count = block.Line + block.Count - last.Line, LaterCount = block.Later + block.LaterCount - last.Later };
            }
            else
            {
                pieces.Add(block);
            }
        }

        return pieces.Count == 0 ? [(change, at, line, null, null)] : pieces.ConvertAll(x => (change, at, line + x.Line, Lines(one, x.Line, x.Count), Lines(other, x.Later, x.LaterCount)));

        // That a whole document was or is empty is told; a piece without lines has none.
        ChangedLines? Lines(SourceDocument text, int first, int count) => count != 0 || (change == DocumentChange.ReplacedWhole && text.SourceText.Length == 0) ? new(TextEdits.Lines(text, first, count)) : null;
    }

    // The lines that an edit takes from or gives to. One that ends at the beginning of a line leaves this line alone where what it gives ends there, too.
    private static (int First, int Last) Touched(SourceDocument document, TextEdit edit)
    {
        var (start, end) = (document.GetPosition(edit.Start), document.GetPosition(edit.End));
        return (start.Line, end.Character == 0 && (edit.Text.Length == 0 ? start.Character == 0 : edit.Text[^1] is '\r' or '\n') ? end.Line - 1 : end.Line);
    }
}

/// <summary>What a list of edits makes of a base (settled design 6.1): the change of each document, or, where one edit cannot be made, no change and every edit
/// that fails.</summary>
/// <param name="Changes">The changes, one for each document, in the order in which the edits name them.</param>
/// <param name="Failures">The failed edits.</param>
internal sealed record ChangeSet(IReadOnlyList<PathChange> Changes, IReadOnlyList<EditFailure> Failures)
{
    /// <summary>The most places that a failure carries.</summary>
    public const int MaximumPlaces = 100;

    /// <summary>Gets what the edits by name leave directly above their places.</summary>
    public IReadOnlyList<LeftAbove> LeftAbove { get; init; } = [];

    /// <summary>Decides edits on their base.</summary>
    /// <param name="kimigayo">The silent compiler service.</param>
    /// <param name="base">The base.</param>
    /// <param name="sources">What of it may be edited.</param>
    /// <param name="edits">The edits, at least one.</param>
    /// <returns>The changes or the failures.</returns>
    public static ChangeSet Decide(Kimigayo kimigayo, Snapshot @base, EditableSources sources, IReadOnlyList<DocumentEdit> edits)
    {
        // Each edit by itself: may the document be edited, is its state one that the edit needs, is there a place for it.
        var failures = new List<EditFailure>();
        var decided = new List<(int Number, SourceIdentity File, DocumentEdit Edit, InputState? Before, TextEdit? Part)>();
        var places = new DeclarationPlaces(kimigayo, null, @base.StateOf);
        for (var i = 0; i < edits.Count; i++)
        {
            var (edit, failure, part) = (edits[i], default(EditFailure), default(TextEdit?));
            var reason = Refused(out var file);
            if (edit is DocumentEdit.Declared named && (reason is null || (reason == EditReason.ProjectOrLockFile && file == @base.Input)))
            {
                // Where it stands says which document is edited.
                (failure, var found) = places.Decide(i + 1, named with { File = file }, reason is null ? [file] : sources.All());
                failure = failure is { Reason: EditReason.NoDeclaration } && sources.Modules.Any(x => x.Name == WrittenModule.FirstOf(named.Name)) ? failure with { Reason = EditReason.DependencyFile } : failure;
                edit = found ?? edit;
                reason = found is null ? null : Refused(out file);
            }

            var before = @base.StateOf(file);
            if (failure is null)
            {
                (failure, part) = reason is null ? Place(i + 1, file, edit, PathChange.TextOf(before!.Content)) : (new EditFailure(i + 1, reason.Value, file), null);
            }

            decided.Add((i + 1, file, edit, before, part));
            if (failure is not null)
            {
                failures.Add(failure with { Name = (edits[i] as DocumentEdit.Declared)?.Name });
            }

            EditReason? Refused(out SourceIdentity own) => sources.Refuse(edit.File, out own) ?? Refuse(edit, @base.StateOf(edit.File));
        }

        // Then those of one document together, which has a meaning only where each has its place.
        var changes = new List<PathChange>();
        foreach (var group in failures.Count != 0 ? [] : decided.GroupBy(static x => x.File))
        {
            var all = group.ToArray();
            var (number, _, edit, before, _) = all[0];
            if (all.Length == 1 && all[0].Part is null)
            {
                changes.Add(new(group.Key, before!, Whole(edit, group.Key, before!), (edit as DocumentEdit.Put)?.Change.Edits));
            }
            else if (Array.FindIndex(all, static x => x.Part is null) is >= 0 and var whole)
            {
                failures.Add(new(all[Math.Max(whole, 1)].Number, EditReason.EditedTwice, group.Key, number));
            }
            else
            {
                // Insertions at one place stand before a text that takes the place: the deeper ones first, so that each is in what it was meant for, then in their order.
                var parts = all.OrderBy(static x => x.Part!.Value.Start).ThenBy(static x => x.Part!.Value.Length > 0).ThenByDescending(static x => (x.Edit as DocumentEdit.Splice)?.Indent ?? 0).ToArray();
                var furthest = parts[0];
                foreach (var next in parts[1..])
                {
                    if (furthest.Part!.Value.End > next.Part!.Value.Start)
                    {
                        failures.Add(new(next.Number, EditReason.Overlap, group.Key, furthest.Number));
                    }

                    furthest = next.Part.Value.End > furthest.Part.Value.End ? next : furthest;
                }

                if (failures.Count == 0)
                {
                    var made = places.Complete(group.Key, Array.ConvertAll(parts, static x => x.Part!.Value));
                    changes.Add(new(group.Key, before!, Content(TextEdits.Apply(PathChange.TextOf(before!.Content)!.SourceText, made), before.Content!.Marked), made));
                }
            }
        }

        return failures.Count == 0 ? new(changes, []) { LeftAbove = places.LeftAbove } : new([], failures);
    }

    /// <summary>Gives the inputs that are others than the base's: the documents, and the folder's listing without the deleted and with the created.</summary>
    /// <param name="base">The base.</param>
    /// <returns>The later states.</returns>
    public Dictionary<InputKey, InputState> States(Snapshot @base)
    {
        var states = this.Changes.ToDictionary(static x => InputKey.File(x.File), static x => x.After);
        var listing = InputKey.Listing(Path.GetDirectoryName(@base.Input.Value)!, InputKey.SourcePattern);
        if (@base.States.TryGetValue(listing, out var listed))
        {
            string[] kept = [.. listed.Names!.Where(x => !states.TryGetValue(InputKey.File(x), out var state) || !state.Absent)];
            string[] there = [.. this.Changes.Where(x => !x.After.Absent && InputKey.TryGetListing(x.File, out var shown) && shown == listing).Select(x => Path.Combine(listing.Identity.Value, Path.GetFileName(x.File.Value)))];
            var after = DiskReader.MergeListing(listing, new() { DiskNames = kept, Names = kept }, there);
            if (!after.SameIdentity(listed))
            {
                states.Add(listing, after);
            }
        }

        return states;
    }

    // Whether the base's state is one that the edit needs. A source of which the base says nothing was left out by a fault.
    private static EditReason? Refuse(DocumentEdit edit, InputState? before)
    {
        var absent = before is { Absent: true, Established: true };
        return edit switch
        {
            _ when before is null => EditReason.NotRead,
            DocumentEdit.Create => absent ? null : EditReason.AlreadyThere,
            DocumentEdit.Restore x => x.State.StateOf(x.File) switch { null => EditReason.NotKnownThere, { Established: false } => EditReason.NotReadThere, _ => null },
            DocumentEdit.Put { Change: var x } when !x.After.Established => EditReason.NotReadThere,
            DocumentEdit.Put { Change: var x } when PathChange.Same(before, x.Before) && before.Established == x.Before.Established => null,
            DocumentEdit.Put { Change.Before.Absent: true } when before.Content is not null => EditReason.AlreadyThere,
            _ when absent => EditReason.NotThere,
            DocumentEdit.Put => EditReason.AnotherState,
            _ => edit is DocumentEdit.Write || before.Content is not null ? null : EditReason.NotRead,
        };
    }

    // The place of an edit of a part, with the text that takes it; an edit of the whole document has none.
    private static (EditFailure? Failure, TextEdit? Part) Place(int number, SourceIdentity file, DocumentEdit edit, SourceDocument? text)
    {
        var place = (edit as DocumentEdit.Splice)?.Place ?? default;
        if (edit is DocumentEdit.Replace { Quotation: var quotation, Within: var within } && text is not null)
        {
            (var failure, place) = DeclarationPlaces.Find(number, file, text, quotation, within);
            if (failure is not null)
            {
                return (failure, null);
            }
        }

        // The text is one that a file can hold.
        var part = edit is DocumentEdit.Replace or DocumentEdit.Splice;
        EditReason? reason = part && text is null ? EditReason.NotUtf8 :
            !UnicodeNameHelper.IsWellFormed(edit.Text) || (part && (Divides(place.Start) || Divides(place.End))) ? EditReason.SplitCharacter : null;
        return reason is not null ? (new(number, reason.Value, file), null) : (null, part ? new(place.Start, place.Length, TextEdits.Fit(edit.Text, text!)) : null);

        bool Divides(int offset) => DiagnosticText.HeadLength(text!.SourceText, offset) != offset;
    }

    // The later state of a document that is changed as a whole.
    private static InputState Whole(DocumentEdit edit, SourceIdentity file, InputState before)
    {
        switch (edit)
        {
            case DocumentEdit.Write when before.Content is { } content:
                // U+FEFF at the beginning is the mark, which is the document's to have. What is no text gives no line end: a UTF-16 file's would be CR.
                var written = edit.Text is ['\uFEFF', ..] ? edit.Text[1..] : edit.Text;
                return Content(PathChange.TextOf(content) is { } text ? TextEdits.Fit(written, text) : written, content.Marked);
            case DocumentEdit.Write or DocumentEdit.Create:
                return Content(edit.Text, false);
            case DocumentEdit.Restore x when x.State.StateOf(file) is { Content: not null } state:
                return state;
            case DocumentEdit.Put x:
                return x.Change.After;
            case DocumentEdit.Restore when before.Absent:
                return before;
            default:
                return DiskReader.Absent(file.Value);
        }
    }

    private static InputState Content(string text, bool marked) => new() { Content = SourceContent.FromText(text, marked) };
}
