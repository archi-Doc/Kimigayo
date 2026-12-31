// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Checking;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // A placed result belongs to its placement.

namespace Kimi.Lsp;

/// <summary>A unit's result in the form that the client is sent (SPEC 23.4), made on the worker and kept with the result unread
/// (<see cref="Csp.UnitResult.View"/>).</summary>
/// <param name="Reports">The diagnostics per report URI (SPEC 23.4), each sorted; a checked source without diagnostics has an empty array.</param>
/// <param name="Repairs">The repair candidates per report URI whose edits all lie in that document (SPEC 23.4); a URI without candidates has no entry.</param>
internal sealed record PlacedResult(Dictionary<SourceIdentity, LspDiagnostic[]> Reports, Dictionary<SourceIdentity, LspRepair[]> Repairs);

/// <summary>Places a check's records in the client's documents: their ranges, order, merged lists and quick fixes (SPEC 23.4).</summary>
internal static class DiagnosticPlacement
{
    /// <summary>Places a check's diagnostics at their report URIs (SPEC 23.4), each URI's list in display-range and result order.</summary>
    /// <param name="output">The check output.</param>
    /// <param name="sources">The source files the check read.</param>
    /// <param name="display">The project file or implicit source.</param>
    /// <param name="relatedInformation">Whether the client accepts related locations as <c>relatedInformation</c>.</param>
    /// <returns>The diagnostics per report URI.</returns>
    public static Dictionary<SourceIdentity, LspDiagnostic[]> Place(CheckOutput output, IReadOnlyList<SourceIdentity> sources, SourceIdentity display, bool relatedInformation = false)
        => Place(output, sources, display, relatedInformation, null);

    /// <summary>Places a check output's records in their report URIs and, when asked, each record's repair candidates whose edits all lie in the
    /// record's own document (SPEC 23.4).</summary>
    /// <param name="output">The output.</param>
    /// <param name="sources">The checked sources.</param>
    /// <param name="display">The file where diagnostics without a usable location are shown.</param>
    /// <param name="relatedInformation">Whether the client accepts related locations.</param>
    /// <param name="repairs">Receives the candidates per report URI, or <see langword="null"/> to place none.</param>
    /// <returns>The diagnostics per report URI.</returns>
    public static Dictionary<SourceIdentity, LspDiagnostic[]> Place(CheckOutput output, IReadOnlyList<SourceIdentity> sources, SourceIdentity display, bool relatedInformation, Dictionary<SourceIdentity, List<LspRepair>>? repairs)
    {
        var reports = new Dictionary<SourceIdentity, LspDiagnostic[]>(sources.Count);
        foreach (var source in sources)
        {
            if (!source.IsBuiltIn)
            {
                reports.TryAdd(source, []); // Most checked sources have no diagnostics and share the empty array.
            }
        }

        if (output.Diagnostics.Length == 0)
        {
            return reports;
        }

        // Whether a source entry is a recorded input is decided once per entry, never by the current editor contents.
        var identities = new SourceIdentity?[output.Sources.Length];
        for (var i = 0; i < identities.Length; i++)
        {
            var entry = output.Sources[i];
            identities[i] = entry.IsInput && !entry.Path.StartsWith(SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) && Path.IsPathFullyQualified(entry.Path)
                ? SourceIdentity.FromPath(entry.Path) : null;
        }

        var lists = new Dictionary<SourceIdentity, List<LspDiagnostic>>();
        foreach (var diagnostic in output.Diagnostics)
        {
            var entry = diagnostic.Source < 0 ? null : output.Sources[diagnostic.Source];
            var identity = diagnostic.Source < 0 ? null : identities[diagnostic.Source];
            var (uri, range, moved) = identity is { } input ? (input, diagnostic.Display?.Range ?? default, false) : (display, default(SourceRange), entry is not null);
            if (!lists.TryGetValue(uri, out var list))
            {
                list = [];
                lists.Add(uri, list);
            }

            // A related location in a recorded input with a range is sent as a location when the client accepts one, placed by its
            // document's identity (the state owner spells it as it is sent); the text of every other related location is appended
            // to the message.
            List<LspRelatedInformation>? sent = null;
            List<string>? appended = null;
            foreach (var related in diagnostic.Related ?? [])
            {
                var relatedPath = related.Source < 0 ? null : output.Sources[related.Source].Path;
                if (relatedInformation && related.Source >= 0 && identities[related.Source] is { } relatedInput && related.Range is { } relatedRange)
                {
                    (sent ??= []).Add(new(new(relatedInput, relatedRange), related.Describe(null)));
                }
                else
                {
                    (appended ??= []).Add(related.Describe(relatedPath));
                }
            }

            var placed = new LspDiagnostic(range, (int)diagnostic.Severity, diagnostic.Code, "kimigayo", Text(diagnostic, moved ? entry : null, appended), sent?.ToArray());
            list.Add(placed);
            if (repairs is not null && identity is { } document && diagnostic.Repairs is { } candidates)
            {
                PlaceRepairs(placed, candidates, document, diagnostic.Source, identities, repairs);
            }
        }

        foreach (var (uri, list) in lists)
        {
            reports[uri] = Order(list);
        }

        return reports;
    }

    /// <summary>Orders one contributor's diagnostics by display range, keeping result order among equal ranges.</summary>
    /// <param name="diagnostics">The diagnostics in result order.</param>
    /// <returns>The ordered diagnostics; distinct problems of one result never merge.</returns>
    public static LspDiagnostic[] Order(List<LspDiagnostic> diagnostics)
    {
        var ordered = diagnostics.ToArray();
        var indices = new int[ordered.Length];
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = i;
        }

        Array.Sort(indices, (x, y) => ordered[x].Range.CompareTo(ordered[y].Range) is var order && order != 0 ? order : x.CompareTo(y));
        var result = new LspDiagnostic[ordered.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = ordered[indices[i]];
        }

        return result;
    }

    /// <summary>Merges the ordered payloads of several contributors (SPEC 23.4): display range, then contributor, then result order;
    /// equal sent values from different contributors keep the largest count that one contributor sends.</summary>
    /// <param name="contributions">The contributors' payloads in contributor order.</param>
    /// <returns>The merged payload.</returns>
    public static LspDiagnostic[] Merge(List<LspDiagnostic[]> contributions)
    {
        var entries = new List<(LspDiagnostic Diagnostic, int Contributor, int Index)>();
        var largest = new Dictionary<LspDiagnostic, int>();
        var counts = new Dictionary<LspDiagnostic, int>();
        for (var contributor = 0; contributor < contributions.Count; contributor++)
        {
            counts.Clear();
            var payload = contributions[contributor];
            for (var i = 0; i < payload.Length; i++)
            {
                entries.Add((payload[i], contributor, i));
                var count = counts[payload[i]] = counts.GetValueOrDefault(payload[i]) + 1;
                if (count > largest.GetValueOrDefault(payload[i]))
                {
                    largest[payload[i]] = count;
                }
            }
        }

        entries.Sort(static (x, y) =>
        {
            var order = x.Diagnostic.Range.CompareTo(y.Diagnostic.Range);
            if (order == 0)
            {
                order = x.Contributor.CompareTo(y.Contributor);
            }

            return order == 0 ? x.Index.CompareTo(y.Index) : order;
        });

        var merged = new List<LspDiagnostic>(entries.Count);
        counts.Clear();
        foreach (var (diagnostic, _, _) in entries)
        {
            var emitted = counts.GetValueOrDefault(diagnostic);
            if (emitted < largest[diagnostic])
            {
                counts[diagnostic] = emitted + 1;
                merged.Add(diagnostic);
            }
        }

        return merged.ToArray();
    }

    // SPEC 23.4: a candidate becomes a quick fix of its document when every edit lies in that document; its title carries the
    // required phrases, so the client shows what the edit still rests on.
    private static void PlaceRepairs(LspDiagnostic placed, RepairCandidate[] candidates, SourceIdentity document, int source, SourceIdentity?[] identities, Dictionary<SourceIdentity, List<LspRepair>> repairs)
    {
        foreach (var candidate in candidates)
        {
            var edits = new LspTextEdit[candidate.Edits.Length];
            var placeable = true;
            for (var i = 0; i < edits.Length && placeable; i++)
            {
                var edit = candidate.Edits[i];
                placeable = edit.Source == source && edit.Range is { } range && identities[edit.Source] == document;
                if (placeable)
                {
                    edits[i] = new(edit.Range!.Value, edit.Text);
                }
            }

            if (!placeable)
            {
                continue;
            }

            var title = candidate.Required.Length == 0 ? candidate.Title : candidate.Title + "; requires " + string.Join("; ", candidate.Required.Select(static x => x.Phrase));
            if (!repairs.TryGetValue(document, out var list))
            {
                list = [];
                repairs.Add(document, list);
            }

            list.Add(new(placed, title, edits));
        }
    }

    // SPEC 23.4: the message, then the label, the text of unsent related locations, omissions, the Note and, for a moved record, its
    // original location, on separate lines.
    private static string Text(CheckDiagnostic diagnostic, DiagnosticSource? moved, List<string>? related)
    {
        if (diagnostic.Label is null && related is null && diagnostic.Omissions is null && diagnostic.Note is null && moved is null)
        {
            return diagnostic.Message;
        }

        var builder = new StringBuilder(diagnostic.Message);
        if (diagnostic.Label is { } label)
        {
            builder.Append('\n').Append(label);
        }

        foreach (var item in related ?? [])
        {
            builder.Append('\n').Append(item);
        }

        foreach (var omission in diagnostic.Omissions ?? [])
        {
            builder.Append('\n').Append(omission.ToString());
        }

        if (diagnostic.Note is { } note)
        {
            builder.Append("\nnote: ").Append(note);
        }

        if (moved is not null)
        {
            builder.Append("\nat ").Append(moved.Path);
            if (diagnostic.Display?.Range is { } range)
            {
                builder.Append(':').Append(range.Start.Line + 1).Append(':').Append(range.Start.Character + 1);
            }
        }

        return builder.ToString();
    }
}
