// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // The worker protocol is one vocabulary.

namespace Kimi.Csp;

/// <summary>The role of an open document (SPEC 23.4).</summary>
internal enum DocumentRole : byte
{
    /// <summary>A <c>.kimi</c> source document.</summary>
    Source,

    /// <summary>A <c>.kimiproj</c> project document.</summary>
    Project,
}

/// <summary>An open document as it is in one turn of the state owner (<see cref="Workspace.OpenDocuments"/>).</summary>
/// <param name="Identity">The document.</param>
/// <param name="Role">The role.</param>
/// <param name="LastEvent">The number of its last event.</param>
/// <param name="Text">Its text; null where it is not known (<see cref="Workspace.OpenDocument.Desynchronized"/>).</param>
/// <param name="Agreed">The text in which it and its file were last the same (<see cref="InputEntry.AgreedWith"/>).</param>
internal readonly record struct OpenDocumentView(SourceIdentity Identity, DocumentRole Role, long LastEvent, string? Text, string? Agreed)
{
    /// <summary>Lays the document over its file: the editor's text with the file's byte order mark counts (SPEC 23.4), and never the file's text where the editor's is not known.</summary>
    /// <param name="file">The file's state as it is read now, or the document's own former one where the file stands as it was then.</param>
    /// <returns>The document's state.</returns>
    public InputState Over(InputState file)
        => this.Text is { } text
            ? new() { Content = SourceContent.FromText(text, file.Content?.HasBom == true), Overlay = true, Stamp = file.Stamp, Length = file.Length }
            : InputState.Unestablished(new(new DesynchronizedInputException()), file.Stamp, true, file.Length);
}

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

    public required OpenDocumentView[] Documents { get; init; }

    /// <summary>Gets the selected projects, from which every search starts.</summary>
    public required SourceIdentity[] SelectedProjects { get; init; }

    /// <summary>Gets the choice of what is watched that the window, the component that speaks a client's protocol, makes from a search's
    /// answer. The run calls it once, on the worker; it reads its argument and what is fixed for the session.</summary>
    public required Func<ProjectSearch, List<WatchedProject>> Choose { get; init; }

    /// <summary>Gets the window's form of a unit's result (<see cref="UnitResult.View"/>), made of the output, the sources the check read and
    /// the file where diagnostics without a usable location are shown. The run calls it on the worker, as <see cref="Choose"/>.</summary>
    public required Func<CheckOutput, IReadOnlyList<SourceIdentity>, SourceIdentity, object> Place { get; init; }

    public required Dictionary<SourceIdentity, LoadedProject> Projects { get; init; }

    public required Dictionary<UnitKey, UnitResult?> Units { get; init; }

    public required Func<ImmutableHashSet<InputKey>> ChangedAfterBase { get; init; }

    public required Action<object> Post { get; init; }

    public required Kimigayo Kimigayo { get; init; }

    public required bool Debug { get; init; }

    public required Func<StoreSnapshot, CheckInputs, UnitPlan, CheckInputSource, CancellationToken, CheckOutput> Runner { get; init; }

    public required CancellationToken CancellationToken { get; init; }
}

/// <summary>Asks the state owner to commit the comparisons of re-validation; the snapshot completes the handshake.</summary>
/// <param name="Comparisons">The observed states.</param>
/// <param name="Files">The open documents whose file was read, each with the file's text (<see cref="InputEntry.File"/>).</param>
/// <param name="Committed">Completes with the committed snapshot.</param>
internal sealed record CommitRequest(List<(InputKey Key, InputState State)> Comparisons, Dictionary<InputKey, string?> Files, TaskCompletionSource<StoreSnapshot> Committed);

/// <summary>The products of discovery and derivation (SPEC 23.4, 23.4).</summary>
internal sealed record DerivationDone
{
    public required List<LoadedProject> NewProjects { get; init; }

    public required HashSet<SourceIdentity> Reached { get; init; }

    public required DiscoveryRecord Record { get; init; }

    public required HashSet<UnitKey> Required { get; init; }

    public required HashSet<SourceIdentity> KeepOwners { get; init; }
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
    private readonly Dictionary<InputKey, string?> files = []; // CommitRequest.Files.

    /// <summary>Initializes a new instance of the <see cref="WorkspaceCheck"/> class.</summary>
    /// <param name="start">The captured start state.</param>
    public WorkspaceCheck(CheckStart start)
    {
        this.start = start;
        this.openByDirectory = CheckInputs.GroupOpenPaths(start.Documents.Select(static x => x.Identity.Value));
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

        // The index is the one question of an editor's unit, whose analysis is not kept.
        var context = new CheckContext(source, collectHover: true);
        var output = CheckService.Run(project!, plan.Key.Target, plan.Mode, debug, context, cancellationToken);
        return KeptAnalysis.Of(context, output)?.Index() is (var index, var fault) ? output with { Hover = index, HoverFault = fault } : output;
    }

    /// <summary>Runs the check to completion; every product goes to the state owner's queue. The run's cancellation (its token, which
    /// every unit check is given; DiagnosticFaults.IsCancellation) ends it silently, and any other exception is its failure, posted with
    /// <see cref="CheckDone"/>. A commit the state owner refuses (<c>TrySetCanceled</c>) is the run's cancellation: it refuses one only
    /// after <see cref="Workspace.Stop"/> has cancelled the token (Workspace.OnCommit).</summary>
    public void Run()
    {
        Exception? failure = null;
        try
        {
            var request = new CommitRequest(this.Revalidate(), this.files, new(TaskCreationOptions.RunContinuationsAsynchronously));
            this.start.Post(request);
            var snapshot = request.Committed.Task.WaitAsync(this.start.CancellationToken).GetAwaiter().GetResult(); // Exit cancels a commit it never answers.
            var inputs = new CheckInputs(snapshot, this.start.ChangedAfterBase, [.. this.start.Units.Values.OfType<UnitResult>().Select(static x => x.Snapshot).Distinct()]);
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

    private static LoadedProject CreateLoaded(SourceIdentity path, Project project, RecordedInput[] recorded)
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
            ProductReferences = DependencyConfiguration.AcceptedProjects(project.ProjectFile.Dependencies, directory),
            TestReferences = DependencyConfiguration.AcceptedProjects(project.ProjectFile.TestDependencies, directory),
            HasTestSources = project.ProjectFile.TestSources.Length != 0,
            Inputs = recorded,
        };
    }

    // Lists the project files in a directory and in every ancestor; false when a listing is pending or unreadable, or lists a name that
    // is not well-formed UTF-16 (DECISIONS R9-M12's G1624 amendment; SPEC 23.4: that name is no candidate), which leaves membership
    // undetermined, so it cannot establish an implicit project.
    private static bool TryListCandidates(UnitInputs record, string directory, List<SourceIdentity> list)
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
            catch (Exception ex) when (ex is PendingInputException || CheckInputSource.IsReadFailure(ex))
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
        var open = this.start.Documents.ToDictionary(static x => x.Identity);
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

    private InputState? Observe(RevalidationTarget target, Dictionary<SourceIdentity, OpenDocumentView> open)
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

            var disk = reusable ? previous! : DiskReader.Read(key);
            return DiskReader.MergeListing(key, disk, CollectionsMarshal.AsSpan(this.openByDirectory.GetValueOrDefault(path)));
        }

        if (open.TryGetValue(key.Identity, out var document))
        {
            var stands = !watched && previous is not null && (previous.Stamp, previous.Length) == DiskReader.Stat(path);
            if (stands && !marked)
            {
                return null;
            }

            var file = stands && previous!.Content is not null ? previous : DiskReader.ReadShared(path);
            if (!file.Overlay)
            {
                this.files.Add(key, PathChange.TextOf(file.Content)?.SourceText);
            }

            return document.Over(file);
        }

        if (!marked && previous is { Established: true, Overlay: false })
        {
            // An absent file is unchanged while its folder is there, or missing, as before: the two are different failures.
            var (fileStamp, length) = DiskReader.Stat(path);
            if (previous.Absent ? length < 0 && (DiskReader.DirectoryStamp(Path.GetDirectoryName(path)!) == 0) == (previous.Failure!.Exception is DirectoryNotFoundException) :
                previous.Stamp == fileStamp && previous.Length == length)
            {
                return null;
            }
        }

        return DiskReader.Read(key);
    }

    // SPEC 23.4 and 23.4: grow the loaded projects to a fixed point, let the window choose what is watched of them, then derive the required
    // units and their plans.
    private List<UnitPlan> Discover(CheckInputs inputs)
    {
        var loaded = new Dictionary<SourceIdentity, LoadedProject?>();
        var newProjects = new List<LoadedProject>();
        var record = new UnitInputs(inputs.Read);
        var openSources = new List<SourceIdentity>();
        var openProjects = new HashSet<SourceIdentity>();
        foreach (var document in this.start.Documents)
        {
            (document.Role == DocumentRole.Source ? (ICollection<SourceIdentity>)openSources : openProjects).Add(document.Identity);
        }

        var selected = new HashSet<SourceIdentity>(this.start.SelectedProjects);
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

        var keepOwners = new HashSet<SourceIdentity>();
        var projects = new List<SearchedProject>(loaded.Count);
        foreach (var (path, item) in loaded)
        {
            if (item is null)
            {
                keepOwners.Add(path); // Undetermined: its units stay as they are.
            }
            else if (item.Project is null)
            {
                projects.Add(new(path, ProjectState.Unreadable, roots.Contains(path), Needed: false, [], null));
            }
            else
            {
                var file = item.Project.ProjectFile;
                projects.Add(new(path, ProjectState.Loaded, roots.Contains(path), active.Contains(path), Array.ConvertAll(file.Targets, static x => new SearchedTarget(x, TargetProfile.Find(x) is not null)), file.DefaultTarget()));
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

            projects.Add(new(document, ProjectState.Implicit, Root: true, Needed: true, [], Project.ImplicitTarget(null)));
        }

        var watched = this.start.Choose(new(projects)).ToDictionary(static x => x.Owner);
        var plans = new List<UnitPlan>();
        var required = new HashSet<UnitKey>();
        foreach (var project in projects)
        {
            var path = project.Owner;
            var item = loaded.GetValueOrDefault(path);
            var choice = watched.GetValueOrDefault(path);
            if (project.State == ProjectState.Unreadable)
            {
                // Its Product and Test units stay, watched or not: the window is not told of units. Without one, a watched project gets its own.
                var existing = this.start.Units.Keys.Where(x => x.Owner == path && x.Kind != UnitKind.FailedRoot).ToArray();
                foreach (var key in existing)
                {
                    required.Add(key);
                    plans.Add(new(key, item, path, key.Mode, []));
                }

                if (existing.Length == 0 && choice is not null)
                {
                    var key = new UnitKey(path, UnitKind.FailedRoot, string.Empty);
                    required.Add(key);
                    plans.Add(new(key, item, path, CheckMode.Product, []));
                }
            }
            else if (choice is not null)
            {
                var members = item?.Members.ToArray() ?? [path];
                if (choice.Products.Length == 0)
                {
                    var key = new UnitKey(path, UnitKind.Product, string.Empty);
                    required.Add(key);
                    plans.Add(new(key, item, path, CheckMode.Product, members));
                }

                foreach (var productTarget in choice.Products)
                {
                    var key = new UnitKey(path, UnitKind.Product, productTarget);
                    required.Add(key);
                    plans.Add(new(key, item, path, CheckMode.Product, members));
                }

                if (choice.Test is { } testTarget)
                {
                    var testKey = new UnitKey(path, UnitKind.Test, testTarget);
                    plans.Add(new(testKey, item, path, CheckMode.Test, members));

                    // The product results decide whether the planned unit is required and a former one stays (ProductsDone); before them
                    // TestSources alone require it.
                    required.UnionWith(this.start.Units.Keys.Where(x => x.Owner == path && x.Kind == UnitKind.Test));
                    if (CheckService.ChecksTests(item?.HasTestSources == true, TestPresence.No))
                    {
                        required.Add(testKey);
                    }
                }
            }
        }

        this.start.Post(new DerivationDone
        {
            NewProjects = newProjects,
            Reached = new(loaded.Keys),
            Record = new DiscoveryRecord { Inputs = inputs.Recorded(record) },
            Required = required,
            KeepOwners = keepOwners,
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

        var source = new UnitInputs(inputs.Read);
        LoadedProject item;
        try
        {
            var failed = Project.Load(this.start.Kimigayo, null, path.Value, source, null, out var project);
            var recorded = inputs.Recorded(source);
            item = project is not null ? CreateLoaded(path, project, recorded) : new LoadedProject { Path = path, Failed = failed, Inputs = recorded };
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
            Snapshot? state = null;
            foreach (var plan in ownerPlans.OrderBy(static x => x.Key))
            {
                if (plan.Key.Kind == UnitKind.Test)
                {
                    testPlan = plan;
                    continue;
                }

                var presence = this.VisitUnit(inputs, plan, ref state);
                decided &= presence is not null;
                requiresTest |= presence is { } found && CheckService.ChecksTests(plan.Project?.HasTestSources == true, found);
            }

            if (testPlan is null || !decided)
            {
                continue;
            }

            if (testPlan.Project is { Project: null })
            {
                this.VisitUnit(inputs, testPlan, ref state); // The test unit shares the project load outcome (Blocked or Faulted).
                continue;
            }

            this.start.Post(new ProductsDone(owner, decided, requiresTest, testPlan.Key));
            if (requiresTest)
            {
                this.VisitUnit(inputs, testPlan, ref state);
            }
        }
    }

    // Returns the unit's test presence, or null when it was skipped. The owner's first result closes the state that all of its results in this run name.
    private TestPresence? VisitUnit(CheckInputs inputs, UnitPlan plan, ref Snapshot? state)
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

        var source = new UnitInputs(inputs.Read);
        CheckOutput output;
        try
        {
            output = this.Check(inputs, plan, source);
        }
        catch (PendingInputException)
        {
            return null;
        }

        var result = new UnitResult
        {
            Key = plan.Key,
            Debug = this.start.Debug,
            Output = output,
            Snapshot = state ??= Snapshot.Close(this.start.Kimigayo, plan.Key.Owner, inputs.ReadAtBase),
            View = this.start.Place(output, source.Sources, plan.Display),
            Inputs = inputs.Recorded(source, plan.Project?.Inputs),
        };
        Debug.Assert(output.Outcome == CheckOutcome.Faulted || Array.TrueForAll(result.Inputs, x => result.Snapshot.States.ContainsKey(x.Key)), "A unit asks for nothing that the closing did not read (ProjectInputs.ReadAll).");
        this.start.Post(new UnitDone(result));
        return output.Presence;
    }

    private CheckOutput Check(CheckInputs inputs, UnitPlan plan, UnitInputs source)
    {
        if (plan.Project?.Failed is { } failed)
        {
            return failed; // A failed root's unit and each earlier unit of a project that no longer loads (SPEC 23.2.3).
        }

        return this.start.Runner(inputs.Snapshot, inputs, plan, source, this.start.CancellationToken);
    }
}
