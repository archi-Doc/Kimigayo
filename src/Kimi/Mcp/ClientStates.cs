// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Pipes;
using static System.FormattableString;

#pragma warning disable SA1402 // The states and the projects that they belong to are one unit.

namespace Kimi.Mcp;

/// <summary>A project with a held state.</summary>
/// <param name="input">The project file, or the lone <c>.kimi</c>.</param>
internal sealed class OpenedProject(SourceIdentity input)
{
    public SourceIdentity Input { get; } = input;

    public Session Session { get; } = new(input);

    /// <summary>Gets how the client's states came about, which outlives each of them.</summary>
    public Lineage Lineage { get; } = new();

    /// <summary>Gets or sets the identities of the candidates that the last call with edits made, until an answer shows one of them as the disk's state.</summary>
    public string[] Made { get; set; } = [];
}

/// <summary>A state that a client can name by its number.</summary>
/// <param name="Project">The project.</param>
/// <param name="Id">The state's identity.</param>
/// <param name="Snapshot">The state.</param>
internal sealed record HeldState(OpenedProject Project, string Id, Snapshot Snapshot)
{
    /// <summary>Gets the whole answers that were begun on the state: a continuation shows more of one.</summary>
    public Dictionary<(string Target, CheckMode? Mode, bool Debug, string? From), TryAnswer> Begun { get; } = [];

    /// <summary>Gets the runs of the state, and of a candidate that is to be written from it, that had not ended when the worker last looked (<see cref="ClientStates.Settle"/>). While there is one the state is held.</summary>
    public List<RunExecution> Runs { get; } = [];
}

/// <summary>The states that are held, over all projects.</summary>
/// <param name="States">The states, the one last asked for first.</param>
internal sealed record HeldStates(HeldState[] States)
{
    /// <summary>How many states are held beside those that are run.</summary>
    public const int Maximum = 8;

    /// <summary>How many digits of a state's identity a client sees at least.</summary>
    public const int Digits = 12;

    /// <summary>Puts states first.</summary>
    /// <param name="states">The states that a request asks for, held or new, in the order in which they are kept longest.</param>
    /// <returns>What is held then, and what no longer is.</returns>
    public (HeldStates Held, HeldState[] Released) With(params HeldState[] states)
    {
        HeldState[] all = [.. states.Union(this.States)];
        HeldState[] released = [.. all.Where(static x => x.Runs.Count == 0).Skip(Maximum)];
        return (new([.. all.Except(released)]), released);
    }

    /// <summary>Gets a state's number: the first digits of its identity, as many as tell it from every held state of its project.</summary>
    /// <param name="project">The project.</param>
    /// <param name="id">The state's identity.</param>
    /// <returns>The number.</returns>
    public string Number(OpenedProject project, string id)
        => id[..this.States.Where(x => x.Project == project && x.Id != id).Select(x => x.Id.AsSpan().CommonPrefixLength(id) + 1).Append(Digits).Max()];

    /// <summary>Names states as an answer does.</summary>
    /// <param name="states">The states.</param>
    /// <returns>Each one's project and number.</returns>
    public StateName[] Names(IEnumerable<HeldState> states)
        => [.. states.Select(x => new StateName(SourceIdentity.Spelling(x.Project.Input.Value), this.Number(x.Project, x.Id)))];
}

/// <summary>What the tools of one client remember: the projects that it asked about, the states that it can name by their numbers, and what it last knew of each file.
/// Nothing is remembered of a request before its answer is sent (<see cref="Keep"/>), but for what its apply wrote and what its run holds. The worker alone calls it, but for
/// what a run's answer tells, beside it (<see cref="Telling"/>).</summary>
/// <param name="folder">The folder in which a project's name is read and below which others are looked for.</param>
/// <param name="clock">The clock by which an editor is waited for, for tests; null for the system's.</param>
internal sealed class ClientStates(string folder, TimeProvider? clock = null)
{
    /// <summary>How long an editor is waited for that does not say at once what it has; and how long behind its writing a file is one that an editor may not have read again yet.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>How long it is waited before such an editor is asked again.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly Dictionary<SourceIdentity, OpenedProject> opened = [];
    private int answers;

    /// <summary>Gets the folder.</summary>
    public string Folder { get; } = folder;

    /// <summary>Gets what the client last knew of each file on the disk, with which an answer on the disk's state compares, over all projects: two may share a file.</summary>
    public KnownFiles Known { get; } = new();

    /// <summary>Gets the lock of <see cref="Known"/> and <see cref="Readings"/>, which is asked for behind the server's gate and before the runs'. Behind a reading the worker has both
    /// alone, since no run's answer tells any more.</summary>
    public Lock Telling { get; } = new();

    /// <summary>Gets how often what the client knows of the files may have moved: with each reading of them, each apply, and each answer that tells a changed file. What was found
    /// before the last one is not told any more.</summary>
    public int Readings { get; private set; }

    /// <summary>Gets the states that are held.</summary>
    public HeldStates Held { get; private set; } = new([]);

    /// <summary>Gets the number given last (<see cref="Number"/>). It counts over all projects, since one that was forgotten would begin anew.</summary>
    public int Answers => Volatile.Read(ref this.answers);

    /// <summary>Gets the target that a request chooses on a state. Without a configured target the check says why, as <c>kimi check</c> does, and a lone <c>.kimi</c> takes any.</summary>
    /// <param name="asked">The target that the request names, or null.</param>
    /// <param name="project">The project.</param>
    /// <param name="state">The state.</param>
    /// <returns>The target, or empty where none could be selected.</returns>
    /// <exception cref="TryException">The project does not have it, or several and none is this machine's.</exception>
    public static string Target(string? asked, OpenedProject project, Snapshot state)
    {
        var (configured, own) = project.Session.TargetsOf(state);
        return Target(asked, SourceIdentity.Spelling(project.Input.Value), configured, own);
    }

    /// <summary>Gets the target that a request chooses among several.</summary>
    /// <param name="asked">The target that the request names, or null.</param>
    /// <param name="name">What has them, as a failure names it.</param>
    /// <param name="targets">The targets; none where any can be chosen.</param>
    /// <param name="own">The one that is taken where none is named, or null.</param>
    /// <returns>The target, or empty where none could be selected.</returns>
    /// <exception cref="TryException">It is not among them, or none is named and none is taken.</exception>
    public static string Target(string? asked, string name, string[] targets, string? own)
    {
        var chosen = asked ?? own;
        if (targets.Length == 0 || (chosen is not null && targets.Contains(chosen)))
        {
            return chosen ?? string.Empty;
        }

        throw TryException.Refuse(
            chosen is null ? RefusalReason.TargetNeeded : RefusalReason.UnknownTarget,
            "target",
            chosen is null ? $"{name} has several targets and none is this machine's: name one." : $"{name} has no target \"{DiagnosticText.Bound(chosen).Text}\"; names are compared with their case.",
            x => x with { Targets = targets });
    }

    /// <summary>Says what a state is, as an answer calls it.</summary>
    /// <param name="state">The state.</param>
    /// <param name="held">What is held once the answer is sent.</param>
    /// <param name="editor">What the open editors have beside it, where the state was read from the disk for this answer; else null.</param>
    /// <param name="from">The state on which the edits of this request made it; null without edits.</param>
    /// <returns>The state's number, and what is known of it.</returns>
    public static CheckedState Describe(HeldState state, HeldStates held, EditorView? editor, HeldState? from)
    {
        // One who mends a candidate must not take the disk's verdict for the candidate's.
        var (project, now, candidate) = (state.Project, editor is not null, from is not null || state.Project.Lineage.IsCandidate(state.Id));
        string[] unwritten = !now || project.Made.Contains(state.Id) ? [] : [.. project.Made.Where(x => Array.Exists(held.States, y => y.Project == project && y.Id == x)).Select(x => held.Number(project, x))];
        return new(held.Number(project, state.Id), now, candidate ? true : null, from is null ? null : held.Number(project, from.Id), candidate && !now && project.Lineage.WasShown(state.Id) ? true : null, unwritten is [] ? null : unwritten, editor);
    }

    /// <summary>Gives an answer its number as it is formed. None is given twice: that of an answer which is not sent is nobody's.</summary>
    /// <returns>The number.</returns>
    public int Number() => Interlocked.Increment(ref this.answers);

    /// <summary>Says that the files are read, or written, from here on.</summary>
    public void Outdate()
    {
        lock (this.Telling)
        {
            this.Readings++;
        }
    }

    /// <summary>Reads a project's files as they are now, for an answer, and asks the open editors what they have otherwise (<see cref="Take"/>).</summary>
    /// <param name="project">The project.</param>
    /// <param name="stop">Cancels the question.</param>
    /// <returns>The disk's state, and what the answer has to tell beside it.</returns>
    public (HeldState State, EditorView? Editor) Read(OpenedProject project, CancellationToken stop)
    {
        var (state, said) = this.Take(project, Patience, stop);
        return (this.StateOf(state, project), EditorView.Of(said, state, []));
    }

    /// <summary>Takes a project's files and asks the open editors what texts they have; both again as long as an editor has a file otherwise that was written just now, by an apply, by
    /// the client itself or by the user: one of the two is about to follow the other. Nothing is remembered of a taking but the last, so an answer speaks of no state that is gone.</summary>
    /// <param name="project">The project.</param>
    /// <param name="limit">How long an editor is waited for that says nothing.</param>
    /// <param name="stop">Cancels the question.</param>
    /// <returns>The disk's state, and what the editors said beside it.</returns>
    public (Snapshot State, EditorTexts Said) Take(OpenedProject project, TimeSpan limit, CancellationToken stop)
    {
        this.Outdate();
        for (var waited = TimeSpan.Zero; ; waited += Pause)
        {
            var state = project.Session.Take();
            var said = this.Ask(state, limit, stop);
            if (waited >= Patience || said.Late || !EditorView.Differing(said, state).Any(x => x.Digest is not null && IsFresh(x.File)))
            {
                return (state, said);
            }

            Task.Delay(Pause, this.time, stop).GetAwaiter().GetResult();
        }

        bool IsFresh(SourceIdentity file) => (this.time.GetUtcNow().Ticks - DiskReader.Stat(file.Value).Stamp) is var age && Math.Abs(age) < Patience.Ticks;
    }

    /// <summary>Asks the open editors, found by the project files that a state names, what texts they have. It blocks.</summary>
    /// <param name="state">The state.</param>
    /// <param name="limit">How long they are waited for. Where nobody is there, nothing is.</param>
    /// <param name="stop">Cancels the question.</param>
    /// <returns>What they said.</returns>
    public EditorTexts Ask(Snapshot state, TimeSpan limit, CancellationToken stop)
        => EditorTexts.Ask(EditorView.ProjectsOf(state).Prepend(state.Input), limit, this.time, stop).GetAwaiter().GetResult();

    /// <summary>Puts the states first whose runs have ended, before a request is looked at. They count among the others again, so the request lets go what is then too many, and
    /// names it.</summary>
    public void Settle() => this.Held = new([.. Array.FindAll(this.Held.States, static x => x.Runs.RemoveAll(static y => y.End.IsCompleted) != 0 && x.Runs.Count == 0).Union(this.Held.States)]);

    /// <summary>Gets the project that a request names, else what <c>kimi check</c> selects in the folder. The disk is not asked where the request names a held state and
    /// its project as the answer named it, so a state outlives its files.</summary>
    /// <param name="project">The project that the request names, or null.</param>
    /// <param name="number">The number of the state that it names, or null.</param>
    /// <param name="stop">Cancels the search for the projects to choose from.</param>
    /// <returns>The project, which is remembered once an answer is sent.</returns>
    /// <exception cref="TryException">None or several are selected.</exception>
    public OpenedProject Select(string? project, string? number, CancellationToken stop)
    {
        if (number is not null && project is not null && SourceIdentity.TryFromPath(Path.Combine(this.Folder, project), out var path) && this.opened.TryGetValue(path, out var known))
        {
            return known;
        }

        var selection = ProjectSelection.Select(this.Folder, project);
        if (selection.Projects is [var one])
        {
            return this.opened.GetValueOrDefault(one) ?? new(one);
        }

        // A state of the number tells the project; else the client chooses from those that are there.
        var holders = this.Holders(number);
        var several = selection.Projects.Length != 0;
        var below = several || holders.Length != 0 ? null : ProjectsBelow.Look(this.Folder, stop);
        throw TryException.Refuse(
            several ? RefusalReason.SeveralProjects : RefusalReason.NoProject,
            "project",
            several ? "Several projects are selected: name one." : string.Join(' ', selection.Reasons),
            x => holders.Length != 0 ? x with { States = this.Held.Names(holders) } :
                x with { Projects = AnswerList<string>.Of((below?.Projects ?? selection.Projects).Select(static y => SourceIdentity.Spelling(y.Value))), LookedBelow = LookedBelow.Of(below) });
    }

    /// <summary>Gets the state that a request names by a number, among the held ones of the project.</summary>
    /// <param name="number">The number.</param>
    /// <param name="argument">The argument that names it.</param>
    /// <param name="project">The project.</param>
    /// <returns>The state.</returns>
    /// <exception cref="TryException">None is held, or several begin with the number.</exception>
    public HeldState Find(string number, string argument, OpenedProject project)
    {
        var holders = this.Holders(number);
        return Array.FindAll(holders, x => x.Project == project) switch
        {
            [var one] => one,
            [] => throw new TryException(new(TryFailureKind.NoLongerKept, $"State {number} of {SourceIdentity.Spelling(project.Input.Value)} is not kept.", null, argument) { States = this.Held.Names(this.Held.States.Where(x => x.Project == project).Union(holders)) }),
            var more => throw TryException.Refuse(RefusalReason.AmbiguousBase, argument, Invariant($"{more.Length} states of the project begin with {number}: send more digits."), x => x with { States = this.Held.Names(more) }),
        };
    }

    /// <summary>Gets the held state of a Snapshot, or a new one, which is not held yet.</summary>
    /// <param name="snapshot">The Snapshot.</param>
    /// <param name="project">Its project.</param>
    /// <returns>The state.</returns>
    public HeldState StateOf(Snapshot snapshot, OpenedProject project)
        => Array.Find(this.Held.States, x => x.Snapshot == snapshot) ?? new(project, snapshot.Id, snapshot);

    /// <summary>Puts the states that a request asks for first. Before each stands the one from which it is to be written (<see cref="Lineage.From"/>), which so is never let go
    /// before it (settled design 3.6).</summary>
    /// <param name="made">The candidates that the request's edits make; none without edits.</param>
    /// <param name="base">The state on which they are made.</param>
    /// <param name="others">The other states that it asks for, held or new, in the order in which they are kept longest.</param>
    /// <returns>What is held once the answer is sent, and what no longer is.</returns>
    public (HeldStates Held, HeldState[] Released) With(HeldState[] made, HeldState @base, params HeldState[] others)
        => this.Held.With([.. made.SelectMany(x => this.Behind(x, @base.Id)), .. others.Prepend(@base).SelectMany(x => this.Behind(x))]);

    /// <summary>Gives a state behind the held one from which it is to be written. What holds the one holds both.</summary>
    /// <param name="state">The state, held or new.</param>
    /// <param name="base">The state on which the edits of this request make it, or null.</param>
    /// <returns>The two; the state alone where there is no other.</returns>
    public IEnumerable<HeldState> Behind(HeldState state, string? @base = null)
    {
        var first = state.Project.Lineage.From(state.Id, @base);
        return this.Held.States.Where(x => x.Project == state.Project && x.Id == first).Append(state);
    }

    /// <summary>Forms the request by which a candidate is written, as far as the client knows the disk.</summary>
    /// <param name="candidate">The candidate.</param>
    /// <param name="held">What is held once the answer is sent.</param>
    /// <param name="answer">The number of the answer that hands it out.</param>
    /// <param name="base">The state on which the edits of this request make the candidate; null for an earlier candidate.</param>
    /// <param name="standing">The disk's state where it was read for this answer; null where the answer knows no more than the client.</param>
    /// <returns>The request, or why there is none.</returns>
    public ReadyRequest Request(HeldState candidate, HeldStates held, int answer, HeldState? @base, Snapshot? standing)
    {
        using var telling = this.Telling.EnterScope();
        var (project, known, folder) = (candidate.Project, this.Known, Path.GetDirectoryName(candidate.Project.Input.Value)!);
        var id = project.Lineage.From(candidate.Id, @base?.Id);
        var number = id is null ? null : held.Number(project, id);
        if (Array.Find(held.States, x => x.Project == project && x.Id == id) is not { } from)
        {
            return new(null, NoRequest.NotKept, number, []);
        }

        var documents = Decided(from);
        var others = id == candidate.Id ? (known.ChangedIn(candidate.Snapshot) ?? []).Select(static x => (x.File, AsFrom: default(bool?))) :
            documents.Where(static x => x.Decision == ApplyDecision.Conflict).Select(x => (File: x.File.Value, AsFrom: standing is null ? default(bool?) : x.Standing?.SameDocument(x.Before) == true));
        (string File, int Answer, bool? AsFrom)[] names = [.. others.Select(x => (TryAnswer.Name(x.File, folder), known.NumberOf(SourceIdentity.FromPath(x.File)), x.AsFrom))];
        if (names.Length == 0)
        {
            return Array.TrueForAll(documents, static x => x.Decision == ApplyDecision.Already) ? new(null, NoRequest.Nothing, number, []) : new(Ready(from, documents), null, number, []);
        }

        // A candidate that stood and was taken back can be written as the files are now from another state that stood and led to it: from the one that leaves the most to write.
        var (before, differ) = id != candidate.Id ? default : held.States.Where(x => x.Project == project && x.Id != id && project.Lineage.Stood(x.Id) && (x.Id == @base?.Id || project.Lineage.Leads(x.Id, id)))
            .Select(x => (State: x, Documents: Decided(x))).Where(static x => !Array.Exists(x.Documents, static y => y.Decision == ApplyDecision.Conflict))
            .OrderByDescending(static x => x.Documents.Count(static y => y.Decision == ApplyDecision.Write)).FirstOrDefault();
        return before is null ? new(null, NoRequest.Otherwise, number, names) :
            Array.Exists(differ, static x => x.Decision == ApplyDecision.Write) ? new(null, NoRequest.Otherwise, number, names, Ready(before, differ)) : new(null, NoRequest.Nothing, number, []);

        AppliedDocument[] Decided(HeldState state) => ApplyPlan.Decide(state.Snapshot, candidate.Snapshot, standing is null ? known.StateOf : standing.StateOf, known.StateOf).Documents;

        ApplyArguments Ready(HeldState state, AppliedDocument[] own) => new(SourceIdentity.Spelling(project.Input.Value), held.Number(project, state.Id), held.Number(project, candidate.Id), ApplyDocuments.Of(own, folder), answer);
    }

    /// <summary>Finds the documents that who is asked to allow a run of a state is to see (DECISIONS Q189). As edits make a candidate they are those that it has otherwise than the state
    /// from which it is to be written, and of those that it has otherwise than the files as they were last read, and of all that any list of the project has, the ones that do not stand on
    /// the disk now as the candidate has them, since the user may have taken back unseen what was applied. Each making adds to its list. Of an older state of the files they are those that
    /// it has otherwise than the files as they were last read, and that do not stand on the disk now.</summary>
    /// <param name="candidate">The candidate, or a state that no edits made.</param>
    /// <param name="held">What is held once the answer is sent.</param>
    /// <param name="base">The state on which the edits of this request make the candidate; null for an earlier candidate.</param>
    /// <returns>The documents.</returns>
    public SourceIdentity[] DocumentsOf(HeldState candidate, HeldStates held, HeldState? @base)
    {
        var (lineage, last, own) = (candidate.Project.Lineage, candidate.Project.Session.Current!, candidate.Project.Lineage.DocumentsOf(candidate.Id));
        if (@base is null)
        {
            return [.. lineage.IsCandidate(candidate.Id) ? own : Gone(Otherwise(last))];
        }

        // Where the state from which it is to be written is not kept, or is the candidate itself, which stood before, the base is as far back as anybody can look.
        var id = lineage.From(candidate.Id, @base.Id);
        var from = Array.Find(held.States, x => x.Project == candidate.Project && x.Id == id && id != candidate.Id) ?? @base;
        SourceIdentity[] known = [.. own.Union(Otherwise(from.Snapshot))];
        return [.. known, .. Gone(Otherwise(last).Union(lineage.Documents).Except(known))];

        IEnumerable<SourceIdentity> Otherwise(Snapshot state) => ApplyPlan.Decide(state, candidate.Snapshot, static _ => null, static _ => null).Documents.Select(static x => x.File);

        // Files that were last read behind a project file that does not load speak of no source.
        IEnumerable<SourceIdentity> Gone(IEnumerable<SourceIdentity> documents) => documents.Where(x => !Session.Stands(x, candidate.Snapshot.StateOf(x)));
    }

    /// <summary>Forms the request by which the tests of a candidate are run.</summary>
    /// <param name="candidate">The candidate.</param>
    /// <param name="held">What is held once the answer is sent.</param>
    /// <param name="documents">Its documents (<see cref="DocumentsOf"/>).</param>
    /// <param name="target">The target.</param>
    /// <param name="debug">The <c>Debug</c> setting.</param>
    /// <param name="kind">What is run (<see cref="RunArguments.Kind"/>).</param>
    /// <returns>The request, or the sentence on why none is handed out.</returns>
    public (RunArguments? Request, string? None) RunRequest(HeldState candidate, HeldStates held, SourceIdentity[] documents, string target, bool debug, string kind)
    {
        var request = RunArguments.Of(new(candidate.Project.Input, candidate.Id, target, debug, new RunArguments(Kind: kind).Call), held.Number(candidate.Project, candidate.Id), documents);
        return request.Fits(RunArguments.MaximumLength) ? (request, null) :
            (null, Invariant($"The request to run its {AnswerText.Runs(request)} names {request.Documents!.Length} documents, which is too long for an answer. Write it yourself: call run with \"kind\":\"{request.Kind}\", \"at\":\"{request.At}\" and all {request.Documents.Length} of them in \"documents\". Where these do not match, its answer gives the right request."));
    }

    /// <summary>Remembers a request whose answer is sent: what it holds (<see cref="Hold"/>), and what the answer told (<see cref="Tell"/>).</summary>
    /// <param name="kept">What is held from now on, and what no longer is.</param>
    /// <param name="about">The state that the answer is about; of an answer about edits the one that they were made on.</param>
    /// <param name="now">Whether that state was read from the disk for this answer.</param>
    /// <param name="named">The changed files that the answer names, as it names them.</param>
    /// <param name="number">The answer's number.</param>
    /// <param name="made">The candidates that the edits made, with their documents (<see cref="DocumentsOf"/>); none without edits.</param>
    public void Keep((HeldStates Held, HeldState[] Released) kept, HeldState about, bool now, IEnumerable<string> named, int number, params (HeldState State, SourceIdentity[] Documents)[] made)
    {
        this.Hold(kept, about, now, made);
        this.Tell(about, now, named, number);
    }

    /// <summary>Holds what a request asks for, and records how its states came about. A project is forgotten with its last state.</summary>
    /// <param name="kept">What is held from now on, and what no longer is.</param>
    /// <param name="about">The state that the request is about; of edits the one that they are made on.</param>
    /// <param name="now">Whether that state was read from the disk for this request.</param>
    /// <param name="made">The candidates that the edits make, with their documents; none without edits.</param>
    public void Hold((HeldStates Held, HeldState[] Released) kept, HeldState about, bool now, params (HeldState State, SourceIdentity[] Documents)[] made)
    {
        var project = about.Project;
        this.Held = kept.Held;
        this.opened[project.Input] = project;
        foreach (var state in kept.Held.States.Where(x => x.Project == project))
        {
            project.Session.Hold(state.Snapshot);
        }

        Array.ForEach(made, x => project.Lineage.Make(about.Id, x.State.Id, x.Documents));
        if (now)
        {
            project.Lineage.Show(about.Id);
        }

        project.Made = made.Length != 0 ? Array.ConvertAll(made, static x => x.State.Id) : now && project.Made.Contains(about.Id) ? [] : project.Made;
        foreach (var gone in kept.Released)
        {
            gone.Project.Session.Release(gone.Snapshot);
            if (!Array.Exists(kept.Held.States, x => x.Project == gone.Project))
            {
                this.opened.Remove(gone.Project.Input);
                lock (this.Telling)
                {
                    this.Known.Forget(gone.Project.Input, kept.Held.States.Select(static x => x.Snapshot));
                }
            }
        }
    }

    /// <summary>Records what an answer that is sent tells of the disk (<see cref="KnownFiles.Tell"/>).</summary>
    /// <param name="about">The state that the answer is about.</param>
    /// <param name="now">Whether that state was read from the disk for this answer.</param>
    /// <param name="named">The changed files that the answer names, as it names them.</param>
    /// <param name="number">The answer's number.</param>
    public void Tell(HeldState about, bool now, IEnumerable<string> named, int number)
    {
        lock (this.Telling)
        {
            if (this.Known.Tell(about.Snapshot, now, named.Select(x => SourceIdentity.FromPath(Path.Combine(Path.GetDirectoryName(about.Project.Input.Value)!, x))), number))
            {
                this.Readings++;
            }
        }
    }

    // The held states, of any project, whose identity begins with a number.
    private HeldState[] Holders(string? number)
        => number is null ? [] : Array.FindAll(this.Held.States, x => x.Id.StartsWith(number, StringComparison.Ordinal));
}
