// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;

namespace Kimi.Lsp;

/// <summary>
/// The editors' window (SPEC 23.4): it translates between the client's messages and the operations and events of the core
/// (<see cref="Workspace"/>), on the core's thread. Its own are the frames' lifecycle, the client's capabilities, the spelling of a
/// document's URI, the lists last sent with what merges and mends them, and Hover's text with its place after later edits.
/// </summary>
internal sealed partial class LspSession : IDisposable
{
    private const string WatchRegistration = "kimi-watched-files";

    private readonly LspSender sender;
    private readonly Workspace workspace;
    private readonly Dictionary<SourceIdentity, EditorDocument> documents = new();
    private readonly Dictionary<string, EditorDocument> documentsByUri = new(StringComparer.Ordinal);
    private readonly Dictionary<SourceIdentity, HashSet<UnitKey>> contributors = new();
    private readonly Dictionary<SourceIdentity, LspRepair[]> repairs = new();
    private readonly List<(UnitKey Key, LspDiagnostic[] Payload)> contributions = [];
    private readonly List<LspDiagnostic[]> orderedContributions = [];
    private readonly HashSet<SourceIdentity> changedReports = [];
    private LspSettings settings = new();
    private bool initialized;
    private bool clientInitialized;
    private bool shutdownRequested;
    private bool watchSupported;
    private bool relatedInformationSupported;
    private bool codeActionsSupported;
    private int nextRequestId;

    /// <summary>Initializes a new instance of the <see cref="LspSession"/> class.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="workspace">The core, whose one window this is; its end ends the core.</param>
    public LspSession(LspSender sender, Workspace workspace)
    {
        this.sender = sender;
        this.workspace = workspace;
        workspace.Adopted = this.OnAdopted;
        workspace.Restored = result => this.Reconsider(Placed(result).Reports.Keys);
        workspace.Retired = this.OnRetired;
        workspace.HoverVoided = this.DiscardHover;
        workspace.Failed = failure => this.Log(1, "The workspace check failed: " + failure);
    }

    /// <summary>Gets a value indicating whether <c>exit</c> ended the session.</summary>
    public bool Exited { get; private set; }

    /// <summary>Gets the process exit code: 0 after <c>shutdown</c>, otherwise 1.</summary>
    public int ExitCode => this.shutdownRequested ? 0 : 1;

    /// <summary>Processes what the client sent: a message, a frame that is none, or the end of the input.</summary>
    /// <param name="item">The item.</param>
    /// <param name="now">The current time in milliseconds.</param>
    public void Process(object item, long now)
    {
        switch (item)
        {
            case LspMessage message:
                this.OnMessage(message, now);
                break;
            case InvalidFrame invalid:
                this.sender.Error(null, invalid.Code, invalid.Message);
                break;
            case EndOfInput:
                this.Dispose();
                break;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (this.Exited)
        {
            return;
        }

        this.Exited = true;
        this.workspace.Dispose();
        this.documents.Clear();
        this.documentsByUri.Clear();
        this.contributors.Clear();
        this.sent.Clear();
        this.repairs.Clear();
        this.contributions.Clear();
        this.orderedContributions.Clear();
        this.changedReports.Clear();
        this.hoverParticipants.Clear();
    }

    private static DocumentRole? RoleOf(SourceIdentity identity)
        => identity.Value.EndsWith(".kimi", StringComparison.OrdinalIgnoreCase) ? DocumentRole.Source :
            identity.Value.EndsWith(".kimiproj", StringComparison.OrdinalIgnoreCase) ? DocumentRole.Project : null;

    // The receive loop read the parameters; a failure is raised here, where the method's rules decide how to report it.
    private static T? Read<T>(LspMessage message)
        where T : class
        => message.ParamsError is { } error ? throw new JsonException(error) : (T?)message.Params;

    // SPEC 23.4: two non-empty ranges intersect as half-open ranges; a point lies within a range with the end included; two points are equal.
    private static bool Matches(SourceRange sent, SourceRange requested)
    {
        var sentEmpty = sent.Start.CompareTo(sent.End) == 0;
        var requestedEmpty = requested.Start.CompareTo(requested.End) == 0;
        if (!sentEmpty && !requestedEmpty)
        {
            return sent.Start.CompareTo(requested.End) < 0 && requested.Start.CompareTo(sent.End) < 0;
        }

        if (sentEmpty && requestedEmpty)
        {
            return sent.Start.CompareTo(requested.Start) == 0;
        }

        var (point, range) = sentEmpty ? (sent.Start, requested) : (requested.Start, sent);
        return range.Start.CompareTo(point) <= 0 && point.CompareTo(range.End) <= 0;
    }

    // The candidates two contributors agree on, in the first contributor's order; null when none.
    private static LspRepair[]? Agree(LspRepair[]? agreed, LspRepair[]? other)
    {
        if (agreed is null || other is null)
        {
            return null;
        }

        List<LspRepair>? kept = null;
        foreach (var candidate in agreed)
        {
            if (Array.IndexOf(other, candidate) >= 0)
            {
                (kept ??= []).Add(candidate);
            }
        }

        return kept?.ToArray();
    }

    // The one reader of UnitResult.View, which Place wrote.
    private static PlacedResult Placed(UnitResult result) => (PlacedResult)result.View;

    // SPEC 23.4: what the editor watches of each project that a search found. A needed project is watched at every target, the selected one
    // or its default; an implicit one at the selected target or its default, which may be empty; one that does not load without a target,
    // where the search starts from it. The Test unit takes the first product target with a row, else the first; test preparation records the
    // selection's failure or the row's Unsupported_Kd (PLAN G1617). The run calls Choose and Place on the worker: they read their
    // arguments and what initialize fixed, before the first check starts.
    private List<WatchedProject> Choose(ProjectSearch search)
    {
        var watched = new List<WatchedProject>(search.Projects.Count);
        foreach (var project in search.Projects)
        {
            var target = this.settings.Target ?? project.DefaultTarget;
            if (project.State == ProjectState.Implicit)
            {
                watched.Add(new(project.Owner, [target ?? string.Empty], target ?? string.Empty));
            }
            else if (project.State == ProjectState.Unreadable)
            {
                if (project.Root)
                {
                    watched.Add(new(project.Owner, [], null));
                }
            }
            else if (project.Needed)
            {
                string[] products = this.settings.AllTargets ? Array.ConvertAll(project.Targets, static x => x.Name) : target is null ? [] : [target];
                var test = Array.Find(products, x => Array.Exists(project.Targets, y => y.Known && y.Name == x)) ?? products.FirstOrDefault();
                watched.Add(new(project.Owner, products, test));
            }
        }

        return watched;
    }

    private PlacedResult Place(CheckOutput output, IReadOnlyList<SourceIdentity> sources, SourceIdentity display)
    {
        var repairs = new Dictionary<SourceIdentity, List<LspRepair>>();
        var reports = DiagnosticPlacement.Place(output, sources, display, this.relatedInformationSupported, repairs);
        return new(reports, repairs.ToDictionary(static x => x.Key, static x => x.Value.ToArray()));
    }

    private void OnMessage(LspMessage message, long now)
    {
        if (message.Method is null)
        {
            if (message.Id is null)
            {
                this.sender.Error(null, -32600, "Invalid request.");
                return;
            }

            if (message.Error is { } error)
            {
                this.Log(2, "The client rejected a server request: " + error);
            }

            return; // A response to a server request.
        }

        var isRequest = message.Id is not null;
        if (!isRequest && message.Method is LspMethods.Initialize or LspMethods.Shutdown)
        {
            return; // Lifecycle requests must carry an ID.
        }

        if (message.Method == LspMethods.Exit)
        {
            if (isRequest)
            {
                this.sender.Error(message.Id, -32600, "exit must be a notification.");
                return;
            }

            this.Dispose();
            return;
        }

        if (this.shutdownRequested)
        {
            if (isRequest)
            {
                this.sender.Error(message.Id, -32600, "The server is shutting down.");
            }

            return;
        }

        if (!this.initialized && message.Method != LspMethods.Initialize)
        {
            if (isRequest)
            {
                this.sender.Error(message.Id, -32002, "The server is not initialized.");
            }

            return;
        }

        if (isRequest && message.Method is LspMethods.Initialized or LspMethods.DidOpen or LspMethods.DidChange or LspMethods.DidClose or LspMethods.DidChangeWatchedFiles)
        {
            this.sender.Error(message.Id, -32600, "The method must be a notification.");
            return;
        }

        try
        {
            switch (message.Method)
            {
                case LspMethods.Initialize:
                    this.OnInitialize(message);
                    break;
                case LspMethods.Initialized:
                    this.OnInitialized(now);
                    break;
                case LspMethods.Shutdown:
                    this.shutdownRequested = true;
                    this.workspace.Stop();
                    this.sender.Result<object>(message.Id, null, null);
                    break;
                case LspMethods.DidOpen:
                    this.OnDidOpen(Read<DidOpenTextDocumentParams>(message), now);
                    break;
                case LspMethods.DidChange:
                    this.OnDidChange(Read<DidChangeTextDocumentParams>(message), now);
                    break;
                case LspMethods.DidClose:
                    this.OnDidClose(Read<DidCloseTextDocumentParams>(message), now);
                    break;
                case LspMethods.DidChangeWatchedFiles:
                    this.OnWatchedFiles(Read<DidChangeWatchedFilesParams>(message), now);
                    break;
                case LspMethods.CodeAction:
                    this.OnCodeAction(message);
                    break;
                case LspMethods.Hover:
                    this.OnHover(message);
                    break;
                default:
                    if (isRequest)
                    {
                        this.sender.Error(message.Id, -32601, "Method not found: " + message.Method);
                    }

                    break;
            }
        }
        catch (JsonException ex)
        {
            if (isRequest)
            {
                this.sender.Error(message.Id, -32602, "Invalid params: " + ex.Message);
            }
            else
            {
                this.Log(2, "Invalid params of " + message.Method + ": " + ex.Message);
            }
        }
    }

    private void OnInitialize(LspMessage message)
    {
        if (this.initialized)
        {
            this.sender.Error(message.Id, -32600, "initialize was already received.");
            return;
        }

        var parameters = Read<InitializeParams>(message);
        this.settings = LspSettings.Parse(parameters?.InitializationOptions, x => this.Log(2, x));
        this.watchSupported = parameters?.Capabilities?.Workspace?.DidChangeWatchedFiles?.DynamicRegistration == true;
        this.relatedInformationSupported = parameters?.Capabilities?.TextDocument?.PublishDiagnostics?.RelatedInformation == true;
        foreach (var format in parameters?.Capabilities?.TextDocument?.Hover?.ContentFormat ?? [])
        {
            if (format is "markdown" or "plaintext")
            {
                this.hoverMarkdown = format == "markdown";
                break;
            }
        }

        // SPEC 23.4: code actions need code action literals and versioned document changes, both optional client features.
        this.codeActionsSupported = parameters?.Capabilities?.TextDocument?.CodeAction?.CodeActionLiteralSupport is not null &&
            parameters.Capabilities?.Workspace?.WorkspaceEdit?.DocumentChanges == true;
        this.workspace.Watch(this.settings.SelectedProjects, this.settings.QuietPeriod, this.settings.Debug, this.Choose, this.Place);
        this.initialized = true;
        var result = new InitializeResult
        {
            Capabilities = new()
            {
                TextDocumentSync = new() { OpenClose = true, Change = 2 },
                CodeActionProvider = this.codeActionsSupported ? new() { CodeActionKinds = ["quickfix"] } : null,
            },
            ServerInfo = new() { Name = "Kimi Language Server", Version = Workspace.Version },
        };
        this.sender.Result(message.Id, result, LspJsonContext.Default.InitializeResult);
    }

    private void OnInitialized(long now)
    {
        if (this.clientInitialized)
        {
            return;
        }

        this.clientInitialized = true;
        if (this.watchSupported)
        {
            var registration = new Registration
            {
                Id = WatchRegistration,
                Method = LspMethods.DidChangeWatchedFiles,
                RegisterOptions = new() { Watchers = [new() { GlobPattern = "**/*.kimi" }, new() { GlobPattern = "**/*.kimiproj" }, new() { GlobPattern = "**/*.kimi.lock.json" }] },
            };
            this.sender.Request(++this.nextRequestId, LspMethods.RegisterCapability, new RegistrationParams { Registrations = [registration] }, LspJsonContext.Default.RegistrationParams);
        }

        if (this.settings.SelectedProjects.Length != 0)
        {
            this.workspace.Schedule(now);
        }
    }

    private void OnDidOpen(DidOpenTextDocumentParams? parameters, long now)
    {
        if (parameters?.TextDocument is not { } item || !SourceIdentity.TryFromUri(item.Uri, out var identity) || RoleOf(identity) is not { } role)
        {
            return;
        }

        var text = item.Text ?? throw new JsonException("textDocument.text must be a string.");
        var opened = this.workspace.Open(identity, role, text, item.Version, now);
        if (this.documents.TryGetValue(identity, out var existing))
        {
            existing.Hover = null;
            return;
        }

        var document = new EditorDocument(item.Uri, opened);
        this.documents.Add(identity, document);
        this.documentsByUri.TryAdd(item.Uri, document);
        this.Respell();
    }

    private void OnDidChange(DidChangeTextDocumentParams? parameters, long now)
    {
        if (parameters is null)
        {
            return;
        }

        var changes = parameters.ContentChanges;
        var readable = changes is not null && !changes.Exists(static change => change?.Text is null);
        if (parameters.TextDocument is { } identifier && this.FindChanged(identifier.Uri) is { } document)
        {
            var (open, text) = (document.Open, document.Open.Text);
            if (identifier.Version <= open.Version)
            {
                this.Log(4, $"Non-increasing version {identifier.Version} after {open.Version}: {identifier.Uri}");
            }

            if (changes is null)
            {
                this.Desynchronize(document);
            }

            foreach (var change in changes ?? [])
            {
                if (change?.Text is not { } replacement)
                {
                    this.Desynchronize(document); // The client applied a change the server cannot read.
                }
                else if (change.Range is not { } range)
                {
                    document.Hover = null;
                    text.Replace(replacement);
                    open.Desynchronized = false;
                }
                else if (!open.Desynchronized)
                {
                    text.TryGetOffset(range.Start, out var from);
                    text.TryGetOffset(range.End, out var to);
                    if (!text.TryApply(range.Start, range.End, replacement))
                    {
                        this.Desynchronize(document);
                    }
                    else if (document.Hover is { } hover && !hover.Edited(from, to, replacement.Length))
                    {
                        document.Hover = null;
                    }
                }
            }

            this.workspace.Changed(open, identifier.Version, now);
        }

        if (!readable)
        {
            throw new JsonException("contentChanges must contain text changes with string text.");
        }
    }

    private void OnDidClose(DidCloseTextDocumentParams? parameters, long now)
    {
        if (parameters?.TextDocument is not { } identifier || this.FindOpen(identifier.Uri) is not { } document)
        {
            return;
        }

        this.documents.Remove(document.Open.Identity);
        this.documentsByUri.Remove(document.Uri);
        this.Respell();
        this.workspace.Close(document.Open, now);
    }

    // SPEC 23.4: answered from the diagnostics last sent for the URI, without a check and without reading context.diagnostics.
    // Candidates are returned only while every contributor's result is valid; an edited, reopened or desynchronized document has
    // no candidates until the next adoption restores them.
    private void OnCodeAction(LspMessage message)
    {
        var parameters = Read<CodeActionParams>(message);
        List<CodeAction>? actions = null;
        if (this.codeActionsSupported && parameters is not null && this.FindOpen(parameters.TextDocument?.Uri) is { } document &&
            (parameters.Context?.Only is not { } only || Array.IndexOf(only, "quickfix") >= 0) &&
            this.ContributorsValid(document.Open.Identity) && this.repairs.TryGetValue(document.Open.Identity, out var candidates))
        {
            foreach (var candidate in candidates)
            {
                if (Matches(candidate.Diagnostic.Range, parameters.Range))
                {
                    (actions ??= []).Add(new()
                    {
                        Title = candidate.Title,
                        Diagnostics = Spelled([this.Spell(candidate.Diagnostic)]),
                        Edit = new() { DocumentChanges = [new() { TextDocument = new() { Uri = document.Uri, Version = document.Open.Version }, Edits = candidate.Edits }] },
                    });
                }
            }
        }

        this.sender.Result(message.Id, actions?.ToArray() ?? [], LspJsonContext.Default.CodeActionArray);
    }

    private bool ContributorsValid(SourceIdentity uri)
    {
        if (!this.contributors.TryGetValue(uri, out var set) || set.Count == 0)
        {
            return false;
        }

        foreach (var key in set)
        {
            if (this.workspace.Units.GetValueOrDefault(key)?.Result is not { Valid: true })
            {
                return false;
            }
        }

        return true;
    }

    private void OnHover(LspMessage message)
    {
        var parameters = Read<HoverParams>(message);
        HoverResult? result = null;
        if (parameters is not null && this.FindOpen(parameters.TextDocument?.Uri) is { Open: { Desynchronized: false, Role: DocumentRole.Source } open, Hover: { } hover })
        {
            var answer = hover.Find(open.Text, parameters.Position);
            if (answer.Reason is { } reason)
            {
                this.Log(2, reason);
            }

            if (answer.Body is { } body)
            {
                result = new() { Contents = new() { Kind = this.hoverMarkdown ? "markdown" : "plaintext", Value = body }, Range = answer.Range };
            }
        }

        this.sender.Result(message.Id, result, LspJsonContext.Default.HoverResult);
    }

    private void OnWatchedFiles(DidChangeWatchedFilesParams? parameters, long now)
    {
        if (parameters is not null && (parameters.Changes is null || parameters.Changes.Exists(static change => change is null)))
        {
            throw new JsonException("changes must contain file events.");
        }

        foreach (var change in parameters?.Changes ?? [])
        {
            if (SourceIdentity.TryFromUri(change.Uri, out var identity))
            {
                this.workspace.SourceChanged(identity, now);
            }
        }
    }

    // An open document is found by the URI it was opened with, so an edit parses no URI; another spelling of the same
    // file still finds it through its identity. A JSON null URI finds nothing.
    private EditorDocument? FindOpen(string? uri)
        => uri is null ? null : this.documentsByUri.GetValueOrDefault(uri) ??
            (SourceIdentity.TryFromUri(uri, out var identity) ? this.documents.GetValueOrDefault(identity) : null);

    private EditorDocument? FindChanged(string? uri)
    {
        var document = this.FindOpen(uri);
        if (document is null && SourceIdentity.TryFromUri(uri, out _))
        {
            this.Log(4, "A change to a document that is not open was ignored: " + uri);
        }

        return document;
    }

    private void Desynchronize(EditorDocument document)
    {
        document.Hover = null;
        if (!document.Open.Desynchronized)
        {
            document.Open.Desynchronized = true;
            this.Log(2, "The document is out of sync after an inapplicable change; close and reopen it: " + document.Uri);
        }
    }

    private void OnAdopted(UnitResult result, UnitResult? previous)
    {
        if (result.Output.HoverFault is { } hoverFault)
        {
            this.Log(2, $"Hover processing for {result.Key.Owner}: {hoverFault}");
        }

        if (previous?.Output.Outcome != result.Output.Outcome)
        {
            this.Log(3, $"{result.Key.Owner} ({result.Key.Kind}{(result.Key.Target.Length == 0 ? string.Empty : " " + result.Key.Target)}): {result.Output.Outcome}");
        }

        var uris = this.changedReports; // Reconsidering never adopts a result, so the set is free again afterwards.
        var reports = Placed(result).Reports;
        uris.UnionWith(reports.Keys);
        if (previous is not null)
        {
            foreach (var uri in Placed(previous).Reports.Keys)
            {
                if (uris.Add(uri))
                {
                    this.RemoveContributor(uri, result.Key);
                }
            }
        }

        foreach (var uri in reports.Keys)
        {
            if (!this.contributors.TryGetValue(uri, out var set))
            {
                set = [];
                this.contributors.Add(uri, set);
            }

            set.Add(result.Key);
        }

        this.Reconsider(uris);
        uris.Clear();
    }

    private void OnRetired(UnitResult result)
    {
        var reports = Placed(result).Reports;
        foreach (var uri in reports.Keys)
        {
            this.RemoveContributor(uri, result.Key);
        }

        this.Reconsider(reports.Keys);
    }

    private void RemoveContributor(SourceIdentity uri, UnitKey key)
    {
        if (this.contributors.TryGetValue(uri, out var set) && set.Remove(key) && set.Count == 0)
        {
            this.contributors.Remove(uri);
        }
    }

    // SPEC 23.4: send a URI only when all its contributors are valid; the payload merges them in contributor order.
    private void Reconsider(IEnumerable<SourceIdentity> uris)
    {
        if (this.shutdownRequested)
        {
            return;
        }

        foreach (var uri in uris)
        {
            var contributions = this.contributions;
            contributions.Clear();
            var ready = true;
            LspRepair[]? agreed = null;
            var first = true;
            if (this.contributors.TryGetValue(uri, out var set))
            {
                foreach (var key in set)
                {
                    if (this.workspace.Units.GetValueOrDefault(key)?.Result is not { } result || !result.Valid)
                    {
                        ready = false;
                        break;
                    }

                    var placed = Placed(result);
                    if (placed.Reports[uri] is { Length: > 0 } contribution)
                    {
                        contributions.Add((key, contribution));
                    }

                    // SPEC 23.4: a candidate of the URI is one that every contributor sends with equal values.
                    var candidates = placed.Repairs.GetValueOrDefault(uri);
                    agreed = first ? candidates : Agree(agreed, candidates);
                    first = false;
                }
            }

            if (!ready)
            {
                this.repairs.Remove(uri);
                continue;
            }

            if (agreed is { Length: > 0 })
            {
                this.repairs[uri] = agreed;
            }
            else
            {
                this.repairs.Remove(uri);
            }

            LspDiagnostic[] payload = [];
            if (contributions.Count == 1)
            {
                payload = contributions[0].Payload; // A single contributor is already ordered.
            }
            else if (contributions.Count > 1)
            {
                contributions.Sort(static (x, y) => x.Key.CompareTo(y.Key));
                this.orderedContributions.Clear();
                foreach (var (_, contribution) in contributions)
                {
                    this.orderedContributions.Add(contribution);
                }

                payload = DiagnosticPlacement.Merge(this.orderedContributions);
            }

            this.Publish(uri, payload);
        }
    }

    private void Log(int type, string message)
        => this.sender.Notify(LspMethods.LogMessage, new LogMessageParams { Type = type, Message = message }, LspJsonContext.Default.LogMessageParams);

    // One document of the client: the URI that it opened the document with, the core's document and the Hover facts last adopted for it.
    private sealed class EditorDocument(string uri, Workspace.OpenDocument open)
    {
        public string Uri { get; } = uri;

        public Workspace.OpenDocument Open { get; } = open;

        public HoverState? Hover { get; set; }
    }
}
