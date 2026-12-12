// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // The worker protocol is one vocabulary.

namespace Kimi.Lsp;

/// <summary>The role of an open document (SPEC 23.4).</summary>
internal enum DocumentRole : byte
{
    /// <summary>A <c>.kimi</c> source document.</summary>
    Source,

    /// <summary>A <c>.kimiproj</c> project document.</summary>
    Project,
}

/// <summary>An open document as the worker sees it at the base.</summary>
/// <param name="Identity">The document.</param>
/// <param name="Role">The role.</param>
/// <param name="LastEvent">The number of its last event.</param>
internal readonly record struct OpenDocumentView(SourceIdentity Identity, DocumentRole Role, long LastEvent);

/// <summary>One input re-validation considers.</summary>
/// <param name="Key">The input.</param>
/// <param name="State">The retained state, if any.</param>
/// <param name="Marked">Whether an event marked it.</param>
/// <param name="Watched">Whether a watched-file event marked it.</param>
internal readonly record struct RevalidationTarget(InputKey Key, InputState? State, bool Marked, bool Watched);

/// <summary>Everything a workspace check starts from, captured by the state owner in the base step.</summary>
internal sealed record CheckStart
{
    public required long Base { get; init; }

    public required RevalidationTarget[] Targets { get; init; }

    /// <summary>Gets the base-step text of every marked open document; null for a desynchronized one.</summary>
    public required Dictionary<SourceIdentity, string?> BaseTexts { get; init; }

    public required OpenDocumentView[] Documents { get; init; }

    public required LspSettings Settings { get; init; }

    /// <summary>Gets a value indicating whether the client accepts related locations as <c>relatedInformation</c> (SPEC 23.4).</summary>
    public bool RelatedInformation { get; init; }

    public required Dictionary<SourceIdentity, LoadedProject> Projects { get; init; }

    public required Dictionary<UnitKey, UnitResult?> Units { get; init; }

    public required Func<ImmutableHashSet<InputKey>> ChangedAfterBase { get; init; }

    public required Action<object> Post { get; init; }

    public required Kimigayo Kimigayo { get; init; }

    public required Func<StoreSnapshot, CheckInputs, UnitPlan, CheckInputSource, CancellationToken, CheckOutput> Runner { get; init; }

    public required CancellationToken CancellationToken { get; init; }
}

/// <summary>Asks the state owner to commit the comparisons of re-validation; the snapshot completes the handshake.</summary>
/// <param name="Comparisons">The observed states.</param>
/// <param name="Committed">Completes with the committed snapshot.</param>
internal sealed record CommitRequest(List<(InputKey Key, InputState State)> Comparisons, TaskCompletionSource<StoreSnapshot> Committed);

/// <summary>The products of discovery and derivation (SPEC 23.4, 23.4).</summary>
internal sealed record DerivationDone
{
    public required List<LoadedProject> NewProjects { get; init; }

    public required HashSet<SourceIdentity> Reached { get; init; }

    public required DiscoveryRecord Record { get; init; }

    public required HashSet<UnitKey> Required { get; init; }

    public required HashSet<SourceIdentity> KeepOwners { get; init; }

    public required HashSet<SourceIdentity> TestSourceOwners { get; init; }
}

/// <summary>One unit's new result.</summary>
/// <param name="Result">The result.</param>
internal sealed record UnitDone(UnitResult Result);

/// <summary>The product units of one owner were visited; a decided owner fixes whether its test unit is required.</summary>
/// <param name="Owner">The owner.</param>
/// <param name="Decided">Whether every product unit was checked or reused.</param>
/// <param name="RequiresTest">Whether the test unit is required.</param>
/// <param name="TestKey">The test unit key.</param>
internal sealed record ProductsDone(SourceIdentity Owner, bool Decided, bool RequiresTest, UnitKey TestKey);

/// <summary>The workspace check ended.</summary>
/// <param name="Failure">An unexpected exception, or null.</param>
internal sealed record CheckDone(Exception? Failure);

/// <summary>Runs one workspace check on the worker (SPEC 23.4): re-validation, discovery, derivation and visiting.</summary>
internal sealed class WorkspaceCheck
{
    private readonly CheckStart start;
    private readonly Dictionary<string, List<string>> openByDirectory;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceCheck"/> class.</summary>
    /// <param name="start">The captured start state.</param>
    public WorkspaceCheck(CheckStart start)
    {
        this.start = start;
        this.openByDirectory = CheckInputs.GroupOpenPaths(start.Documents.Select(static x => x.Identity.Value));
    }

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

    /// <summary>Checks one unit through the shared check entry.</summary>
    /// <param name="kimigayo">The silent compiler service.</param>
    /// <param name="plan">The unit plan.</param>
    /// <param name="debug">The session's <c>Debug</c> setting.</param>
    /// <param name="source">The recording input source.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The output.</returns>
    public static CheckOutput RunCheck(Kimigayo kimigayo, UnitPlan plan, bool debug, CheckInputSource source, CancellationToken cancellationToken)
    {
        // An implicit unit (no loaded project) is the one loader's for the unit's target (Project.Load: its source in the snapshot, the
        // host rule and the load's fault).
        var project = plan.Project?.Project;
        if (project is null && Project.Load(kimigayo, null, plan.Key.Owner.Value, source, plan.Key.Target, out project) is { } failed)
        {
            return failed;
        }

        return CheckService.Run(project!, plan.Key.Target, plan.Mode, debug, source, cancellationToken, collectHover: true);
    }

    /// <summary>Runs the check to completion; every product goes to the state owner's queue. The run's cancellation (its token, which
    /// every unit check is given; DiagnosticFaults.IsCancellation) ends it silently, and any other exception is its failure, posted with
    /// <see cref="CheckDone"/>. A commit the state owner refuses (<c>TrySetCanceled</c>) is the run's cancellation: it refuses one only
    /// after <c>shutdown</c> has cancelled the token (LspSession.OnCommit).</summary>
    public void Run()
    {
        Exception? failure = null;
        try
        {
            var request = new CommitRequest(this.Revalidate(), new(TaskCreationOptions.RunContinuationsAsynchronously));
            this.start.Post(request);
            var snapshot = request.Committed.Task.WaitAsync(this.start.CancellationToken).GetAwaiter().GetResult(); // Exit cancels a commit it never answers.
            var inputs = new CheckInputs(snapshot, this.start.ChangedAfterBase);
            var plans = this.Discover(inputs);
            this.Visit(inputs, plans);
        }
        catch (Exception ex) when (DiagnosticFaults.IsCancellation(ex, this.start.CancellationToken))
        {
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        this.start.Post(new CheckDone(failure));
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

    private static LoadedProject CreateLoaded(SourceIdentity path, Project project, SnapshotInputSource source)
    {
        var directory = Path.GetDirectoryName(path.Value)!;
        var members = new HashSet<SourceIdentity>();
        foreach (var file in project.KimiFiles)
        {
            members.Add(SourceIdentity.FromPath(file));
        }

        var productMembers = new HashSet<SourceIdentity>(members);
        foreach (var test in project.ProjectFile.TestSources)
        {
            if (SourceIdentity.TryFromPath(Path.Combine(directory, test), out var member))
            {
                members.Add(member); // An invalid path has no identity; the check reports it.
            }
        }

        return new()
        {
            Path = path,
            Project = project,
            Members = members,
            ProductMembers = productMembers,
            ProductReferences = References(project.ProjectFile.Dependencies, directory),
            TestReferences = References(project.ProjectFile.TestDependencies, directory),
            HasTestSources = project.ProjectFile.TestSources.Length != 0,
            Inputs = source.GetRecorded(),
        };
    }

    // The project files discovery follows: only references the configuration accepts (DependencyConfiguration.ValidateReference, which the
    // load applies to Dependencies and test resolution to TestDependencies), so every path discovery loads is a project file.
    private static string[] References(Dictionary<string, DependencyReference> references, string directory)
    {
        var paths = new List<string>(references.Count);
        foreach (var (name, reference) in references)
        {
            List<string>? invalid = null;
            DependencyConfiguration.ValidateReference(name, reference, ref invalid);
            if (invalid is null && reference.Project is { } project)
            {
                try
                {
                    paths.Add(Path.GetFullPath(project, directory));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // The check reports the invalid reference.
                }
            }
        }

        return paths.ToArray();
    }

    // Lists the project files in a directory and in every ancestor; false when a listing is pending or unreadable, or lists a name that
    // is not well-formed UTF-16 (DECISIONS R9-M12's G1624 amendment; SPEC 23.4: that name is no candidate), which leaves membership
    // undetermined, so it cannot establish an implicit project.
    private static bool TryListCandidates(SnapshotInputSource record, string directory, List<SourceIdentity> list)
    {
        var determined = true;
        for (string? current = directory; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            try
            {
                foreach (var path in record.GetFiles(current, InputKey.ProjectPattern))
                {
                    if (!UnicodeNameHelper.IsWellFormed(path))
                    {
                        determined = false;
                        continue;
                    }

                    list.Add(SourceIdentity.FromPath(path));
                }
            }
            catch (Exception ex) when (ex is PendingInputException or IOException)
            {
                determined = false;
            }
        }

        return determined;
    }

    private static bool IsPending(CheckInputs inputs, UnitPlan plan, UnitResult? previous)
    {
        foreach (var member in plan.Members)
        {
            if (inputs.IsPending(InputKey.File(member)))
            {
                return true;
            }
        }

        foreach (var input in previous?.Inputs ?? [])
        {
            if (inputs.IsPending(input.Key))
            {
                return true;
            }
        }

        foreach (var input in plan.Project?.Inputs ?? [])
        {
            if (inputs.IsPending(input.Key))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 23.4 (PLAN G1010): the one reuse rule of a loaded project and a unit's result: kept while every input it read is valid, unless
    // its output is Faulted, which is produced again at the next check.
    private static bool Reusable(CheckInputs inputs, [NotNullWhen(true)] DerivedItem? previous, CheckOutput? output)
        => previous is not null && inputs.Snapshot.Valid.Contains(previous.Id) && output?.Outcome != CheckOutcome.Faulted;

    // SPEC 23.4: compare marked inputs, disk inputs whose stamp changed, and unestablished inputs.
    private List<(InputKey Key, InputState State)> Revalidate()
    {
        var comparisons = new List<(InputKey, InputState)>();
        var open = new HashSet<SourceIdentity>();
        foreach (var document in this.start.Documents)
        {
            open.Add(document.Identity);
        }

        foreach (var target in this.start.Targets)
        {
            this.start.CancellationToken.ThrowIfCancellationRequested();
            if (this.Observe(target, open) is { } state)
            {
                comparisons.Add((target.Key, state));
            }
        }

        return comparisons;
    }

    private InputState? Observe(RevalidationTarget target, HashSet<SourceIdentity> open)
    {
        var (key, previous, marked, watched) = target;
        var path = key.Identity.Value;
        if (key.Kind == InputKind.Listing)
        {
            var stamp = DiskReader.DirectoryStamp(path);
            var reusable = !watched && previous is { Established: true, DiskNames: not null } && previous.Stamp == stamp;
            if (!marked && reusable)
            {
                return null;
            }

            var disk = reusable ? previous! : DiskReader.ReadListing(path, key.Pattern);
            return DiskReader.MergeListing(key, disk, CollectionsMarshal.AsSpan(this.openByDirectory.GetValueOrDefault(path)));
        }

        if (this.start.BaseTexts.TryGetValue(key.Identity, out var text))
        {
            var (fileStamp, length) = DiskReader.Stat(path);
            var bom = !watched && previous?.Content is { } content && previous.Stamp == fileStamp && previous.Length == length ? content.HasBom : DiskReader.HasBom(path);
            return text is null
                ? InputState.Unestablished(DesynchronizedInputException.Failure, fileStamp, true, length)
                : new() { Content = SourceContent.FromText(text, bom), Overlay = true, Stamp = fileStamp, Length = length };
        }

        if (open.Contains(key.Identity) && previous is { Overlay: true } overlay)
        {
            var (fileStamp, length) = DiskReader.Stat(path);
            if (!watched && overlay.Stamp == fileStamp && overlay.Length == length)
            {
                return null;
            }

            var content = overlay.Content is { Text: { } overlayText } ? SourceContent.FromText(overlayText, DiskReader.HasBom(path)) : overlay.Content;
            return overlay.Established
                ? new() { Content = content, Overlay = true, Stamp = fileStamp, Length = length }
                : InputState.Unestablished(overlay.Failure!, fileStamp, true, length);
        }

        if (!marked && previous is { Established: true, Overlay: false })
        {
            var (fileStamp, length) = DiskReader.Stat(path);
            if (previous.Absent ? length < 0 : previous.Stamp == fileStamp && previous.Length == length)
            {
                return null;
            }
        }

        return DiskReader.ReadFile(path);
    }

    // SPEC 23.4 and 23.4: grow the loaded projects to a fixed point, then derive the required units and their plans.
    private List<UnitPlan> Discover(CheckInputs inputs)
    {
        var settings = this.start.Settings;
        var loaded = new Dictionary<SourceIdentity, LoadedProject?>();
        var newProjects = new List<LoadedProject>();
        var record = new SnapshotInputSource(inputs);
        var openSources = new List<SourceIdentity>();
        var openProjects = new HashSet<SourceIdentity>();
        foreach (var document in this.start.Documents)
        {
            (document.Role == DocumentRole.Source ? (ICollection<SourceIdentity>)openSources : openProjects).Add(document.Identity);
        }

        var selected = new HashSet<SourceIdentity>(settings.SelectedProjects);
        var candidates = new Dictionary<SourceIdentity, List<SourceIdentity>>();
        var undeterminedDocuments = new HashSet<SourceIdentity>();
        var byDirectory = new Dictionary<string, (List<SourceIdentity> List, bool Undetermined)>(SourceIdentity.PathComparer);
        foreach (var document in openSources)
        {
            // The documents of one directory share their candidates, which are read once.
            var directory = Path.GetDirectoryName(document.Value) ?? string.Empty;
            if (!byDirectory.TryGetValue(directory, out var found))
            {
                var list = new List<SourceIdentity>();
                found = (list, !TryListCandidates(record, directory, list));
                byDirectory.Add(directory, found);
            }

            if (found.Undetermined)
            {
                undeterminedDocuments.Add(document);
            }

            candidates.Add(document, found.List);
        }

        foreach (var root in selected.Concat(openProjects).Concat(candidates.Values.SelectMany(static x => x)))
        {
            this.Load(root, inputs, loaded, newProjects);
        }

        var active = new HashSet<SourceIdentity>();
        var expanded = new HashSet<SourceIdentity>();
        var pendingProjects = new Stack<SourceIdentity>();
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (path, item) in loaded.ToArray())
            {
                if (item?.Project is null || active.Contains(path) ||
                    !(selected.Contains(path) || openProjects.Contains(path) || openSources.Exists(item.Members.Contains)))
                {
                    continue;
                }

                active.Add(path);
                changed = true;
                foreach (var reference in item.ProductReferences)
                {
                    this.LoadProducts(SourceIdentity.FromPath(reference), inputs, loaded, newProjects, expanded, pendingProjects);
                }

                foreach (var reference in item.TestReferences)
                {
                    this.LoadProducts(SourceIdentity.FromPath(reference), inputs, loaded, newProjects, expanded, pendingProjects);
                }
            }
        }

        var roots = new HashSet<SourceIdentity>(selected);
        roots.UnionWith(openProjects);
        foreach (var list in candidates.Values)
        {
            roots.UnionWith(list);
        }

        var plans = new List<UnitPlan>();
        var required = new HashSet<UnitKey>();
        var keepOwners = new HashSet<SourceIdentity>();
        var testSourceOwners = new HashSet<SourceIdentity>();
        foreach (var (path, item) in loaded)
        {
            if (item is null)
            {
                keepOwners.Add(path); // Undetermined: its units stay as they are.
            }
            else if (item.Project is null)
            {
                var existing = this.start.Units.Keys.Where(x => x.Owner == path && x.Kind != UnitKind.FailedRoot).ToArray();
                foreach (var key in existing)
                {
                    required.Add(key);
                    plans.Add(new(key, item, path, key.Kind == UnitKind.Test ? CheckMode.Test : CheckMode.Product, []));
                }

                if (existing.Length == 0 && roots.Contains(path))
                {
                    var key = new UnitKey(path, UnitKind.FailedRoot, string.Empty);
                    required.Add(key);
                    plans.Add(new(key, item, path, CheckMode.Product, []));
                }
            }
            else if (active.Contains(path))
            {
                var members = item.Members.ToArray();
                var targets = item.Project.ProjectFile.Targets;
                var productTargets = settings.AllTargets ? targets : settings.Target is { } target ? [target] :
                    item.Project.ProjectFile.SelectTarget(null).Target is { } sole ? [sole] : TargetProfile.Host is { } host && targets.Contains(host.Target, StringComparer.Ordinal) ? [host.Target] : [];
                if (productTargets.Length == 0)
                {
                    var key = new UnitKey(path, UnitKind.Product, string.Empty);
                    required.Add(key);
                    plans.Add(new(key, item, path, CheckMode.Product, members));
                    continue;
                }

                foreach (var productTarget in productTargets)
                {
                    var key = new UnitKey(path, UnitKind.Product, productTarget);
                    required.Add(key);
                    plans.Add(new(key, item, path, CheckMode.Product, members));
                }

                // SPEC 23.4: the Test unit takes the first product target with a row, else the first; test preparation records the
                // selection's failure or the row's Unsupported_Kd (PLAN G1617).
                var testKey = new UnitKey(path, UnitKind.Test, Array.Find(productTargets, static x => TargetProfile.Find(x) is not null) ?? productTargets[0]);
                plans.Add(new(testKey, item, path, CheckMode.Test, members));
                if (item.HasTestSources)
                {
                    required.Add(testKey);
                    testSourceOwners.Add(path);
                }
            }
        }

        foreach (var document in openSources)
        {
            var owned = loaded.Values.Any(x => x?.Project is not null && x.Members.Contains(document));
            if (owned)
            {
                continue;
            }

            if (undeterminedDocuments.Contains(document) || candidates[document].Exists(x => loaded.GetValueOrDefault(x) is not { Project: not null }))
            {
                keepOwners.Add(document);
                continue;
            }

            var target = Project.ImplicitTarget(settings.Target) ?? string.Empty;
            var product = new UnitKey(document, UnitKind.Product, target);
            required.Add(product);
            plans.Add(new(product, null, document, CheckMode.Product, [document]));
            plans.Add(new(new(document, UnitKind.Test, target), null, document, CheckMode.Test, [document]));
        }

        this.start.Post(new DerivationDone
        {
            NewProjects = newProjects,
            Reached = new(loaded.Keys),
            Record = new DiscoveryRecord { Inputs = record.GetRecorded() },
            Required = required,
            KeepOwners = keepOwners,
            TestSourceOwners = testSourceOwners,
        });

        return plans;
    }

    private void LoadProducts(SourceIdentity path, CheckInputs inputs, Dictionary<SourceIdentity, LoadedProject?> loaded, List<LoadedProject> newProjects, HashSet<SourceIdentity> expanded, Stack<SourceIdentity> pending)
    {
        pending.Push(path);
        while (pending.TryPop(out path))
        {
            this.start.CancellationToken.ThrowIfCancellationRequested();
            if (!expanded.Add(path))
            {
                continue;
            }

            // Loading a candidate is separate from following it as a dependency.
            this.Load(path, inputs, loaded, newProjects);
            if (loaded[path] is { Project: not null } project)
            {
                foreach (var reference in project.ProductReferences)
                {
                    pending.Push(SourceIdentity.FromPath(reference));
                }
            }
        }
    }

    private void Load(SourceIdentity path, CheckInputs inputs, Dictionary<SourceIdentity, LoadedProject?> loaded, List<LoadedProject> newProjects)
    {
        if (loaded.ContainsKey(path))
        {
            return;
        }

        var previous = this.start.Projects.GetValueOrDefault(path);
        if (inputs.IsPending(InputKey.File(path)))
        {
            loaded.Add(path, previous); // The base rule: keep the previous state, or stay undetermined.
            return;
        }

        if (Reusable(inputs, previous, previous?.Failed))
        {
            loaded.Add(path, previous);
            return;
        }

        var source = new SnapshotInputSource(inputs);
        LoadedProject item;
        try
        {
            var failed = Project.Load(this.start.Kimigayo, null, path.Value, source, null, out var project);
            item = project is not null ? CreateLoaded(path, project, source) : new LoadedProject { Path = path, Failed = failed, Inputs = source.GetRecorded() };
        }
        catch (PendingInputException)
        {
            loaded.Add(path, previous);
            return;
        }

        newProjects.Add(item);
        loaded.Add(path, item);
    }

    // SPEC 23.4: the most recently edited owners first, product units before the test unit.
    private void Visit(CheckInputs inputs, List<UnitPlan> plans)
    {
        var lastEvents = new Dictionary<SourceIdentity, long>();
        foreach (var document in this.start.Documents)
        {
            lastEvents[document.Identity] = document.LastEvent;
        }

        var owners = plans.GroupBy(static x => x.Key.Owner)
            .Select(group => (Owner: group.Key, Plans: group.ToList(), Recent: group.SelectMany(static x => x.Members).Append(group.Key).Max(x => lastEvents.GetValueOrDefault(x))))
            .OrderByDescending(static x => x.Recent)
            .ThenBy(static x => x.Owner);
        foreach (var (owner, ownerPlans, _) in owners)
        {
            this.start.CancellationToken.ThrowIfCancellationRequested();
            var decided = true;
            var requiresTest = false;
            UnitPlan? testPlan = null;
            foreach (var plan in ownerPlans.OrderBy(static x => x.Key))
            {
                if (plan.Key.Kind == UnitKind.Test)
                {
                    testPlan = plan;
                    continue;
                }

                var presence = this.VisitUnit(inputs, plan);
                decided &= presence is not null;
                requiresTest |= presence is TestPresence.Yes or TestPresence.Unknown;
            }

            if (testPlan is null || !decided)
            {
                continue;
            }

            requiresTest |= testPlan.Project?.HasTestSources == true;
            if (testPlan.Project is { Project: null })
            {
                this.VisitUnit(inputs, testPlan); // The test unit shares the project load outcome (Blocked or Faulted).
                continue;
            }

            this.start.Post(new ProductsDone(owner, decided, requiresTest, testPlan.Key));
            if (requiresTest)
            {
                this.VisitUnit(inputs, testPlan);
            }
        }
    }

    // Returns the unit's test presence, or null when it was skipped.
    private TestPresence? VisitUnit(CheckInputs inputs, UnitPlan plan)
    {
        var previous = this.start.Units.GetValueOrDefault(plan.Key);
        if (IsPending(inputs, plan, previous))
        {
            return null;
        }

        if (Reusable(inputs, previous, previous?.Output))
        {
            return previous.Output.Presence;
        }

        var source = new SnapshotInputSource(inputs);
        CheckOutput output;
        try
        {
            output = this.Check(inputs, plan, source);
        }
        catch (PendingInputException)
        {
            return null;
        }

        var repairs = new Dictionary<SourceIdentity, List<LspRepair>>();
        var reports = Place(output, source.Sources, plan.Display, this.start.RelatedInformation, repairs);
        var result = new UnitResult
        {
            Key = plan.Key,
            Output = output,
            Reports = reports,
            Repairs = repairs.ToDictionary(static x => x.Key, static x => x.Value.ToArray()),
            Inputs = source.GetRecorded(plan.Project?.Inputs),
        };
        this.start.Post(new UnitDone(result));
        return output.Presence;
    }

    private CheckOutput Check(CheckInputs inputs, UnitPlan plan, SnapshotInputSource source)
    {
        if (plan.Project?.Failed is { } failed)
        {
            return failed; // A failed root's unit and each earlier unit of a project that no longer loads (SPEC 23.2.3).
        }

        return this.start.Runner(inputs.Snapshot, inputs, plan, source, this.start.CancellationToken);
    }
}
