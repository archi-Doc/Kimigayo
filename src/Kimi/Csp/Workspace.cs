// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler;

namespace Kimi.Csp;

/// <summary>
/// The state owner of the compiler server (SPEC 23.4), on the single thread that processes the host's queue in order. It alone changes which
/// documents are open and whether each is synchronized, revisions, marks, event numbers, bases, adopted results and required units. The
/// window, the component that speaks a client's protocol, edits an open document's text and reports a change that cannot be applied
/// (<see cref="OpenDocument"/>), calls the operations on that thread and is told of the events by the actions that it sets.
/// </summary>
internal sealed class Workspace : IDisposable
{
    private readonly Action<WorkspaceCheck> startWorker;
    private readonly Action<object> post;
    private readonly Kimigayo kimigayo = Kimigayo.CreateSilent();
    private readonly InputStore store = new();
    private readonly Dictionary<SourceIdentity, OpenDocument> documents = new();
    private readonly Dictionary<SourceIdentity, LoadedProject> projects = new();
    private readonly Dictionary<UnitKey, UnitState> units = new();
    private readonly CancellationTokenSource shutdown = new();
    private readonly HashSet<SourceIdentity> undeterminedOwners = [];
    private readonly HashSet<SourceIdentity> hoverTestDecisions = [];
    private DiscoveryRecord? discovery;
    private bool derivationAdopted;
    private SourceIdentity[] selectedProjects = [];
    private SourceIdentity[]? owners; // Null behind each unit that came or went.
    private int quietPeriod;
    private bool debug;
    private Func<ProjectSearch, List<WatchedProject>> choose = null!; // Watch sets both, before the first event.
    private Func<CheckOutput, IReadOnlyList<SourceIdentity>, SourceIdentity, object> place = null!;
    private long? eligibleAt;
    private long checkBase = -1;

    /// <summary>Initializes a new instance of the <see cref="Workspace"/> class.</summary>
    /// <param name="startWorker">Starts a workspace check on the worker.</param>
    /// <param name="post">Enqueues a worker product for this state owner.</param>
    public Workspace(Action<WorkspaceCheck> startWorker, Action<object> post)
    {
        this.startWorker = startWorker;
        this.post = post;
    }

    /// <summary>Gets the compiler's version.</summary>
    public static string Version => CompilerRelease.Version;

    /// <summary>Gets the time at which the pending check becomes eligible, or null.</summary>
    public long? Deadline => this.checkBase < 0 && !this.Stopped ? this.eligibleAt : null;

    /// <summary>Gets a value indicating whether a workspace check is running or due.</summary>
    public bool Pending => this.checkBase >= 0 || this.eligibleAt is not null;

    /// <summary>Gets the number of changes so far: input events and processed products.</summary>
    public long Changes { get; private set; }

    /// <summary>Gets the required units, each with its latest adopted result.</summary>
    public IReadOnlyDictionary<UnitKey, UnitState> Units => this.units;

    /// <summary>Gets the projects of the required units, each once: the same array as long as no unit comes or goes.</summary>
    public SourceIdentity[] Owners => this.owners ??= [.. this.units.Keys.Select(static x => x.Owner).Distinct()];

    /// <summary>Gets or sets the runner that checks one unit; tests replace it.</summary>
    public Func<StoreSnapshot, CheckInputs, UnitPlan, CheckInputSource, CancellationToken, CheckOutput>? Runner { get; set; }

    /// <summary>Gets or sets the call after a unit's result is adopted, with that result and the one that it replaces, if any.</summary>
    public Action<UnitResult, UnitResult?>? Adopted { get; set; }

    /// <summary>Gets or sets the call after an adopted result is valid again, its inputs being found unchanged.</summary>
    public Action<UnitResult>? Restored { get; set; }

    /// <summary>Gets or sets the call after a unit is gone, with its last adopted result; one without a result goes silently.</summary>
    public Action<UnitResult>? Retired { get; set; }

    /// <summary>Gets or sets the call when the facts adopted for Hover are void: a project file, a lock file or a listing of files changed.</summary>
    public Action? HoverVoided { get; set; }

    /// <summary>Gets or sets the call after a workspace check failed unexpectedly.</summary>
    public Action<Exception>? Failed { get; set; }

    /// <summary>Gets the input store, for tests.</summary>
    internal InputStore Store => this.store;

    private bool Stopped => this.shutdown.IsCancellationRequested;

    /// <summary>Fixes what the window watches, once and before the first event.</summary>
    /// <param name="selectedProjects">The projects from which every search starts.</param>
    /// <param name="quietPeriod">The milliseconds without an event after which a check is due.</param>
    /// <param name="debug">The <c>Debug</c> setting of every unit.</param>
    /// <param name="choose">The window's <see cref="CheckStart.Choose"/>.</param>
    /// <param name="place">The window's <see cref="CheckStart.Place"/>.</param>
    public void Watch(SourceIdentity[] selectedProjects, int quietPeriod, bool debug, Func<ProjectSearch, List<WatchedProject>> choose, Func<CheckOutput, IReadOnlyList<SourceIdentity>, SourceIdentity, object> place)
    {
        this.selectedProjects = selectedProjects;
        this.quietPeriod = quietPeriod;
        this.debug = debug;
        this.choose = choose;
        this.place = place;
    }

    /// <summary>Asks for a check after the quiet period.</summary>
    /// <param name="now">The current time in milliseconds.</param>
    public void Schedule(long now)
        => this.eligibleAt = now + this.quietPeriod;

    /// <summary>Takes over a document's content from its file; a repeated open is a full-text event and resynchronizes the document.</summary>
    /// <param name="identity">The document.</param>
    /// <param name="role">Its role.</param>
    /// <param name="text">Its text.</param>
    /// <param name="version">The version that the window's client gave it.</param>
    /// <param name="now">The current time in milliseconds.</param>
    /// <returns>The open document, whose text the window edits; <see cref="Changed"/> ends each batch of edits.</returns>
    public OpenDocument Open(SourceIdentity identity, DocumentRole role, string text, int version, long now)
    {
        if (this.documents.TryGetValue(identity, out var existing))
        {
            existing.Replace(text);
            this.Changed(existing, version, now);
            return existing;
        }

        var document = new OpenDocument(identity, role, new(text), version);
        this.documents.Add(identity, document);
        this.OpenCloseEvent(now, false, identity);
        return document;
    }

    /// <summary>Ends one batch of edits to an open document's text, which is one event.</summary>
    /// <param name="document">The document.</param>
    /// <param name="version">Its new version.</param>
    /// <param name="now">The current time in milliseconds.</param>
    public void Changed(OpenDocument document, int version, long now)
    {
        document.Version = version;
        this.Event(now, false, InputKey.File(document.Identity));
    }

    /// <summary>Gives a document's content back to its file.</summary>
    /// <param name="document">The document.</param>
    /// <param name="now">The current time in milliseconds.</param>
    public void Close(OpenDocument document, long now)
    {
        this.documents.Remove(document.Identity);
        document.Text.Dispose();
        this.OpenCloseEvent(now, false, document.Identity);
    }

    /// <summary>Records that a file changed on the disk.</summary>
    /// <param name="identity">The file.</param>
    /// <param name="now">The current time in milliseconds.</param>
    public void SourceChanged(SourceIdentity identity, long now)
        => this.OpenCloseEvent(now, true, identity);

    /// <summary>Takes every open document as it is now: one version of all.</summary>
    /// <returns>The documents.</returns>
    public OpenDocumentView[] OpenDocuments()
        => [.. from document in this.documents.Values
            let entry = this.store.Get(InputKey.File(document.Identity))
            let text = document.Desynchronized ? null : document.Text.ToString()
            select new OpenDocumentView(document.Identity, document.Role, entry.LastEvent, text, entry.AgreedWith(text))]; // The editor may have read again what a run found in the file.

    /// <summary>Gives what a taking of a project beside the editor needs, behind all that the client sent before. It copies references and asks no disk.</summary>
    /// <param name="project">The project, in any spelling.</param>
    /// <returns>The state; null once the server has stopped, so that nobody takes the disk for the editor.</returns>
    public EditorState? Give(SourceIdentity project)
        => this.Stopped ? null : new(
            this.Owners.Where(x => x == project).FirstOrDefault(project), this.OpenDocuments(), [.. this.units.Values.Where(x => x.Key.Owner == project).Select(static x => x.Result).OfType<UnitResult>()], this.Owners);

    /// <summary>Lists the units that describe a source, and tells whether they are decided; no input is read and nothing is checked.</summary>
    /// <param name="document">The open source.</param>
    /// <param name="members">Receives the units, in key order where they are decided.</param>
    /// <returns><see langword="true"/> when the search and the Product results decide them.</returns>
    public bool TryGetUnitsOf(OpenDocument document, List<UnitState> members)
    {
        members.Clear();
        var determined = this.discovery is { Valid: true } && this.undeterminedOwners.Count == 0;
        foreach (var project in this.projects.Values)
        {
            if (project.Members.Contains(document.Identity) && !project.Valid)
            {
                determined = false;
            }
        }

        foreach (var unit in this.units.Values)
        {
            var project = this.projects.GetValueOrDefault(unit.Key.Owner);
            var owns = project is null ? unit.Key.Owner == document.Identity : project.Members.Contains(document.Identity);
            if (!owns)
            {
                continue; // Reading a source as a dependency never makes a consumer participate.
            }

            if (project?.HasTestSources != true && !this.hoverTestDecisions.Contains(unit.Key.Owner))
            {
                determined = false;
            }

            if (unit.Key.Kind != UnitKind.Product || project is null || project.ProductMembers.Contains(document.Identity))
            {
                members.Add(unit);
            }
        }

        if (determined)
        {
            members.Sort(static (a, b) => a.Key.CompareTo(b.Key));
        }

        return determined;
    }

    /// <summary>Processes one product of the running check.</summary>
    /// <param name="product">The product.</param>
    public void Process(object product)
    {
        switch (product)
        {
            case CommitRequest commit:
                this.OnCommit(commit);
                break;
            case DerivationDone derivation:
                this.OnDerivation(derivation);
                break;
            case UnitDone done:
                this.OnUnit(done.Result);
                break;
            case ProductsDone products:
                this.OnProducts(products);
                break;
            case CheckDone done:
                this.OnCheckDone(done);
                break;
        }

        this.Changes++;
    }

    /// <summary>Starts the pending check when its deadline has passed and the worker is free (SPEC 23.4).</summary>
    /// <param name="now">The current time in milliseconds.</param>
    public void Tick(long now)
    {
        if (this.Deadline is not { } deadline || deadline > now)
        {
            return;
        }

        this.eligibleAt = null;
        this.checkBase = this.store.Begin();
        var results = new Dictionary<UnitKey, UnitResult?>(this.units.Count);
        foreach (var (key, unit) in this.units)
        {
            results.Add(key, unit.Result);
        }

        var runner = this.Runner ?? ((_, _, plan, source, token) => WorkspaceCheck.RunCheck(this.kimigayo, plan, this.debug, source, token));
        this.startWorker(new(new CheckStart
        {
            Base = this.checkBase,
            Targets = this.store.RevalidationTargets(),
            Documents = this.OpenDocuments(),
            SelectedProjects = this.selectedProjects,
            Choose = this.choose,
            Place = this.place,
            Projects = new(this.projects),
            Units = results,
            ChangedAfterBase = () => this.store.ChangedAfterBase,
            Post = this.post,
            Kimigayo = this.kimigayo,
            Debug = this.debug,
            Runner = runner,
            CancellationToken = this.shutdown.Token,
        }));
    }

    /// <summary>Cancels the running check, starts none and adopts nothing any more.</summary>
    public void Stop()
    {
        this.eligibleAt = null;
        this.shutdown.Cancel();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.shutdown.Cancel();
        this.shutdown.Dispose();
        foreach (var document in this.documents.Values)
        {
            document.Text.Dispose();
        }

        this.documents.Clear();
        this.units.Clear();
        this.projects.Clear();
        this.undeterminedOwners.Clear();
        this.hoverTestDecisions.Clear();
        this.discovery = null;
        this.store.Clear();
    }

    // SPEC 23.4: an open, close or watched event marks the file and the listing of its directory that matches it.
    private void OpenCloseEvent(long now, bool watched, SourceIdentity identity)
    {
        if (InputKey.TryGetListing(identity, out var listing))
        {
            this.Event(now, watched, InputKey.File(identity), listing);
        }
        else
        {
            this.Event(now, watched, InputKey.File(identity));
        }
    }

    private void Event(long now, bool watched, params ReadOnlySpan<InputKey> keys)
    {
        this.store.Event(this.checkBase, watched, keys);
        this.Changes++;
        foreach (var key in keys)
        {
            if (key.Kind == InputKind.File && !key.Identity.Value.EndsWith(".kimi", StringComparison.OrdinalIgnoreCase))
            {
                this.HoverVoided?.Invoke();
                break;
            }
        }

        this.Schedule(now);
    }

    // SPEC 23.4: commit the comparisons under the base rule and hand the worker the committed snapshot.
    private void OnCommit(CommitRequest commit)
    {
        if (this.Stopped || this.checkBase < 0)
        {
            commit.Committed.TrySetCanceled();
            return;
        }

        var released = new List<DerivedItem>();
        var invalidated = new List<DerivedItem>();
        foreach (var (key, state) in commit.Comparisons)
        {
            this.store.Commit(key, state, this.checkBase, released, invalidated);
            if (commit.Files.TryGetValue(key, out var file))
            {
                var entry = this.store.Get(key);
                entry.File = file;
                _ = entry.AgreedWith(state.Content?.Text);
            }
        }

        if (invalidated.Exists(static item => item is LoadedProject or DiscoveryRecord))
        {
            this.HoverVoided?.Invoke();
        }

        var items = new List<DerivedItem>(this.projects.Values);
        foreach (var unit in this.units.Values)
        {
            if (unit.Result is { } result)
            {
                items.Add(result);
            }
        }

        commit.Committed.TrySetResult(this.store.Snapshot(this.checkBase, items));
        foreach (var item in released)
        {
            if (item is UnitResult result)
            {
                this.Restored?.Invoke(result);
            }
        }
    }

    // SPEC 23.4 and 23.4: adopt the loaded projects, then change the required units only by an adopted derivation.
    private void OnDerivation(DerivationDone derivation)
    {
        this.undeterminedOwners.Clear();
        this.derivationAdopted = false;
        if (this.Stopped)
        {
            return;
        }

        this.undeterminedOwners.UnionWith(derivation.KeepOwners);
        foreach (var project in derivation.NewProjects)
        {
            if (!this.store.TryRegister(project, this.checkBase))
            {
                this.undeterminedOwners.Add(project.Path); // Its units rest on a discarded item, so they stay as they are.
                continue;
            }

            if (this.projects.Remove(project.Path, out var previous))
            {
                this.store.Unregister(previous);
            }

            this.projects.Add(project.Path, project);
        }

        if (!this.store.TryRegister(derivation.Record, this.checkBase))
        {
            return; // Discovery read an input changed after the base; the next check derives again.
        }

        if (this.discovery is not null)
        {
            this.store.Unregister(this.discovery);
        }

        this.discovery = derivation.Record;
        this.derivationAdopted = true;
        List<SourceIdentity>? unreached = null;
        foreach (var path in this.projects.Keys)
        {
            if (!derivation.Reached.Contains(path))
            {
                (unreached ??= []).Add(path);
            }
        }

        foreach (var path in unreached ?? [])
        {
            this.projects.Remove(path, out var project);
            this.store.Unregister(project!);
        }

        foreach (var key in derivation.Required)
        {
            if (this.undeterminedOwners.Contains(key.Owner))
            {
                continue;
            }

            if (!this.units.ContainsKey(key))
            {
                this.units.Add(key, new(key));
                this.owners = null;
            }
        }

        List<UnitKey>? retired = null;
        foreach (var key in this.units.Keys)
        {
            if (!derivation.Required.Contains(key) && !this.undeterminedOwners.Contains(key.Owner))
            {
                (retired ??= []).Add(key);
            }
        }

        foreach (var key in retired ?? [])
        {
            this.Retire(key);
        }
    }

    // SPEC 23.4: the adopted product results of the current check decide whether the test unit is required.
    private void OnProducts(ProductsDone products)
    {
        if (this.Stopped || !this.derivationAdopted || !products.Decided || this.undeterminedOwners.Contains(products.Owner))
        {
            return;
        }

        foreach (var unit in this.units.Values)
        {
            if (unit.Key.Owner == products.Owner && unit.Key.Kind == UnitKind.Product && unit.Result is not { Valid: true })
            {
                return; // Only adopted product results may decide whether a test unit retires.
            }
        }

        List<UnitKey>? retired = null;
        foreach (var key in this.units.Keys)
        {
            if (key.Owner == products.Owner && key.Kind == UnitKind.Test && !(products.RequiresTest && key == products.TestKey))
            {
                (retired ??= []).Add(key);
            }
        }

        foreach (var key in retired ?? [])
        {
            this.Retire(key);
        }

        if (products.RequiresTest && !this.units.ContainsKey(products.TestKey))
        {
            this.units.Add(products.TestKey, new(products.TestKey));
            this.owners = null;
        }

        this.hoverTestDecisions.Add(products.Owner);
    }

    private void OnUnit(UnitResult result)
    {
        if (this.Stopped || !this.units.TryGetValue(result.Key, out var unit) || !this.store.TryRegister(result, this.checkBase))
        {
            return; // SPEC 23.4: a stale result, or one of a unit outside the adopted required set, is discarded.
        }

        var previous = unit.Result;
        if (previous is not null)
        {
            this.store.Unregister(previous);
        }

        unit.Result = result;
        if (result.Key.Kind == UnitKind.Product)
        {
            this.hoverTestDecisions.Remove(result.Key.Owner);
        }

        this.Adopted?.Invoke(result, previous);
    }

    private void OnCheckDone(CheckDone done)
    {
        this.checkBase = -1;
        if (done.Failure is { } failure && !this.Stopped)
        {
            this.Failed?.Invoke(failure);
        }

        this.store.Release(key => key.Kind == InputKind.File && this.documents.ContainsKey(key.Identity));
    }

    private void Retire(UnitKey key)
    {
        this.owners = null;
        if (key.Kind == UnitKind.Product)
        {
            this.hoverTestDecisions.Remove(key.Owner);
        }

        if (!this.units.Remove(key, out var unit) || unit.Result is not { } result)
        {
            return;
        }

        this.store.Unregister(result);
        this.Retired?.Invoke(result);
    }

    /// <summary>One required unit and its latest adopted result.</summary>
    /// <param name="key">The unit key.</param>
    internal sealed class UnitState(UnitKey key)
    {
        /// <summary>Gets the unit key.</summary>
        public UnitKey Key { get; } = key;

        /// <summary>Gets or sets the latest adopted result.</summary>
        public UnitResult? Result { get; set; }
    }

    /// <summary>A document whose content a client gives in place of its file.</summary>
    /// <param name="identity">The document.</param>
    /// <param name="role">Its role.</param>
    /// <param name="text">Its text.</param>
    /// <param name="version">Its first version.</param>
    internal sealed class OpenDocument(SourceIdentity identity, DocumentRole role, TextDocument text, int version)
    {
        /// <summary>Gets the document.</summary>
        public SourceIdentity Identity { get; } = identity;

        /// <summary>Gets the role.</summary>
        public DocumentRole Role { get; } = role;

        /// <summary>Gets the text, which the window edits by position (<see cref="TextDocument.TryApply"/>); the whole text goes to <see cref="Replace"/>.</summary>
        public TextDocument Text { get; } = text;

        /// <summary>Gets or sets the client's version, which is kept and never judged.</summary>
        public int Version { get; set; } = version;

        /// <summary>Gets a value indicating whether a change could not be applied, so the text is unknown until the whole text comes.</summary>
        public bool Desynchronized { get; private set; }

        /// <summary>Takes the whole text, which synchronizes the document again.</summary>
        /// <param name="text">The new text.</param>
        public void Replace(string text)
        {
            this.Text.Replace(text);
            this.Desynchronized = false;
        }

        /// <summary>Records that a change of the client could not be applied.</summary>
        public void Desynchronize()
            => this.Desynchronized = true;
    }
}
