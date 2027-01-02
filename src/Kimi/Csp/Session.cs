// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler.Helper;
using Kimi.Execution;
using Kimi.Testing;

#pragma warning disable SA1402 // A session and its results are one vocabulary.

namespace Kimi.Csp;

/// <summary>A unit's official check: what it gave and what it read, by which it stands for every Snapshot that gives the same.</summary>
/// <param name="Target">The unit's target, or empty where none could be selected.</param>
/// <param name="Mode">The unit's mode.</param>
/// <param name="Debug">The unit's <c>Debug</c> setting.</param>
/// <param name="Output">The output, with its mark on Debug (<see cref="CheckOutput.ReadsDebug"/>).</param>
/// <param name="Inputs">Every input that the check asked for, with the state that it was given.</param>
internal sealed record CheckedUnit(string Target, CheckMode Mode, bool Debug, CheckOutput Output, IReadOnlyDictionary<InputKey, InputState?> Inputs);

/// <summary>What a check of a Snapshot did not look at: a configured target, the Product or the Test unit, the other <c>Debug</c> setting, a project that
/// names this one as a dependency, and what only a build or a run shows. The last three a run of tests leaves out: tests that were not chosen, files besides the state, and what
/// else a program can depend on.</summary>
internal enum UncheckedKind : byte
{
    Target,
    Mode,
    Debug,
    Project,
    Execution,
    Tests,
    OtherFiles,
    Surroundings,
}

/// <summary>One thing that a check did not look at.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Name">Which one: the target, the mode, the setting or the project file; null for <see cref="UncheckedKind.Execution"/>.</param>
/// <param name="Known">Whether something is there to check. False where the check could not tell whether the project has tests, or whether the other
/// setting selects other code.</param>
internal readonly record struct Unchecked(UncheckedKind Kind, string? Name, bool Known = true);

/// <summary>The checks of one target of a Snapshot, with the facts by which it is told what they did not look at.</summary>
/// <param name="Document">The units' results and their common verdict (SPEC 23.2.3).</param>
/// <param name="Targets">The configured targets; none of an implicit project, and of one that does not load.</param>
/// <param name="Tests">Whether the project has tests.</param>
/// <param name="ReadsDebug">Whether a unit asked for its <c>Debug</c> setting; null where none did and one could not tell.</param>
internal sealed record SnapshotCheck(CheckDocument Document, string[] Targets, TestPresence Tests, bool? ReadsDebug)
{
    /// <summary>Tells what was not looked at.</summary>
    /// <param name="users">The projects that name this one as a dependency, as far as they are known.</param>
    /// <returns>The list; it ends with <see cref="UncheckedKind.Execution"/>.</returns>
    public List<Unchecked> NotChecked(IEnumerable<SourceIdentity> users)
    {
        var (target, debug) = (this.Document.Units[0].Unit.Target, this.Document.Units[0].Unit.Debug);
        List<Unchecked> left = [.. this.Targets.Where(x => x != target).Select(static x => new Unchecked(UncheckedKind.Target, x))];
        foreach (var mode in (ReadOnlySpan<CheckMode>)[CheckMode.Product, CheckMode.Test])
        {
            if (!Array.Exists(this.Document.Units, x => x.Unit.Mode == mode) && (mode == CheckMode.Product || this.Tests != TestPresence.No))
            {
                left.Add(new(UncheckedKind.Mode, mode.ToString(), mode == CheckMode.Product || this.Tests == TestPresence.Yes));
            }
        }

        if (this.ReadsDebug != false)
        {
            left.Add(new(UncheckedKind.Debug, debug ? "false" : "true", this.ReadsDebug is not null));
        }

        left.AddRange(users.Select(static x => new Unchecked(UncheckedKind.Project, x.Value)));
        left.Add(new(UncheckedKind.Execution, null));
        return left;
    }
}

/// <summary>
/// One project's state for a client that asks (SPEC 23.5): the Snapshot last taken, which is Current, the Snapshots that its window
/// holds, and the results of their units. <see cref="Workspace"/> owns what an editor's server knows, open documents and what is watched; the two
/// share what one turn gives (<see cref="Workspace.Give"/>). One thread at a time asks.
/// </summary>
/// <param name="input">The project file, or the lone <c>.kimi</c> of an implicit project.</param>
internal sealed class Session(SourceIdentity input)
{
    private readonly Kimigayo kimigayo = Kimigayo.CreateSilent();
    private readonly HashSet<Snapshot> held = [];
    private readonly List<CheckedUnit> results = [];
    private Snapshot? current;

    /// <summary>Gets a value indicating whether the input is a project file, which other projects can name, and not a lone <c>.kimi</c>.</summary>
    public bool IsProjectFile => !input.Value.EndsWith(Constants.KimiExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the state of the files that was read last; null before the first reading.</summary>
    public Snapshot? Current => this.current;

    private IEnumerable<Snapshot> Kept => this.current is null ? this.held : this.held.Append(this.current);

    /// <summary>Tells whether a document stands on the disk now as a state has it. Nothing is taken in, so Current stays (settled design 3.5), and who writes the file meanwhile is not hindered.</summary>
    /// <param name="file">The document.</param>
    /// <param name="state">Its state; null where the state does not speak of it.</param>
    /// <returns>Whether it surely does.</returns>
    public static bool Stands(SourceIdentity file, InputState? state)
        => DiskReader.ReadShared(file.Value).SameDocument(state);

    /// <summary>Reads every input anew and makes that state Current.</summary>
    /// <param name="observe">Observes an input, an open document over its file (<see cref="EditorInputs.Read"/>); null for the disk.</param>
    /// <returns>Current: the kept Snapshot with these inputs, or a new one, in which an unchanged input keeps the state of the last Current.</returns>
    public Snapshot Take(Func<InputKey, InputState>? observe = null)
    {
        observe ??= DiskReader.Read;
        var last = this.current;
        var taken = Snapshot.Close(this.kimigayo, input, key =>
        {
            var state = observe(key);
            return last?.States.GetValueOrDefault(key) is { } before && before.SameIdentity(state) ? before : state;
        });
        this.current = this.KeptOr(taken);
        this.Forget();
        return this.current;
    }

    /// <summary>Takes the watch's results over, each that a kept Snapshot gives and for which none stands there: then its unit is not checked again (settled design 3.7). What it read
    /// decides, never the Snapshot that it names, which may hold a text that no result has read (DECISIONS CS-M26).</summary>
    /// <param name="results">The results of this project's units (<see cref="EditorState.Results"/>).</param>
    public void TakeOver(IEnumerable<UnitResult> results)
    {
        foreach (var unit in results.Select(static x => x.Checked).Where(x => this.Kept.Any(y => y.Gives(x.Inputs) && this.Standing(y, x.Target, x.Mode, x.Debug) is null)))
        {
            this.Record(unit);
        }
    }

    /// <summary>Makes a candidate: the Snapshot that the disk would give if it held a state's files with edits made to them. Nothing is written, and nothing is
    /// kept: a state that the edits leave as it is, too, is shared with the base, and the base itself is not needed any more.</summary>
    /// <param name="base">The state that is edited, of this project.</param>
    /// <param name="edits">The edits, at least one; all places are the base's.</param>
    /// <returns>The changes with the candidate: the kept Snapshot with these inputs, or a new one; or the failed edits without one.</returns>
    public (ChangeSet Changes, Snapshot? Candidate) Prepare(Snapshot @base, IReadOnlyList<DocumentEdit> edits)
    {
        var changes = ChangeSet.Decide(this.kimigayo, @base, this.SourcesOf(@base), edits);
        if (changes.Failures.Count != 0)
        {
            return (changes, null);
        }

        var states = changes.States(@base);
        return (changes, this.KeptOr(Snapshot.Close(this.kimigayo, input, key => states.GetValueOrDefault(key) ?? @base.Read(key))));
    }

    /// <summary>Gives what the texts of a Snapshot's own sources say, without a check.</summary>
    /// <param name="snapshot">The Snapshot of the project.</param>
    /// <param name="target">The target whose Conditions select, or empty where none could be selected.</param>
    /// <param name="debug">The <c>Debug</c> setting.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The texts.</returns>
    public WrittenProject Written(Snapshot snapshot, string target, bool debug, CancellationToken cancellationToken)
    {
        var (sources, reader) = (this.SourcesOf(snapshot), new UnitInputs(snapshot.Read));
        _ = this.Load(target, reader, out var project); // Of its own, since its options are set.
        var known = project is not null && sources.None is null;
        return new(
            this.kimigayo,
            snapshot,
            sources,
            target,
            known ? CheckService.Conditions(project!, target, debug, reader, cancellationToken) : null,
            () => known ? CheckService.Dependencies(project!, target, debug, reader, cancellationToken) : []);
    }

    /// <summary>Brings the documents that differ between two states from the one to the other on the disk (settled design 6.4): all of them, or none where one stands
    /// otherwise than in the first state or than the client knew it, may not be written, or is in use, or where the one who is asked last
    /// is against it. Then the disk is read again. Nothing else of this server writes a source.</summary>
    /// <param name="from">The state from which the candidate was made.</param>
    /// <param name="candidate">The state that the documents are to have.</param>
    /// <param name="known">Gives the state in which the client last knew a document; null for none.</param>
    /// <param name="writer">Makes the writer of a document, for tests; null for the disk's.</param>
    /// <param name="cancellationToken">Cancels it until the first document is written; from there on the call goes on to its end and throws nothing.</param>
    /// <param name="last">Is asked last before the first one is written (<see cref="ApplyPlan.Write"/>).</param>
    /// <returns>What became of each document, and the state read last, which is Current.</returns>
    /// <exception cref="OperationCanceledException">It was cancelled; nothing is written.</exception>
    public Application Apply(Snapshot from, Snapshot candidate, Func<SourceIdentity, InputState?> known, Func<string, InputState, InputState, DiskWriter>? writer, CancellationToken cancellationToken, Action<AppliedDocument[]>? last = null)
    {
        var standing = this.Take();
        var plan = ApplyPlan.Decide(from, candidate, standing.StateOf, known);
        if (!plan.Allow(this.SourcesOf(standing)) || plan.Documents.All(static x => x.Decision == ApplyDecision.Already))
        {
            return new(plan.Documents, false, standing);
        }

        var begun = plan.Write(writer, last, cancellationToken);
        try
        {
            standing = this.Take();
        }
        catch (Exception ex) when (begun)
        {
            return new(plan.Documents, true, null, ex);
        }

        // Where nothing was written, what kept it from that may have changed more than one document: each is told as it stands now, with what its writer met.
        return new(
            Array.Exists(plan.Documents, static x => x.Written) ? plan.Documents :
                [.. ApplyPlan.Decide(from, candidate, standing.StateOf, known).Documents.Zip(plan.Documents, static (x, y) => y with { Standing = x.Standing, Decision = x.Decision })],
            begun,
            standing);
    }

    /// <summary>Gives the changes that make one state of the project from another, whatever lies between the two.</summary>
    /// <param name="before">The state that is changed.</param>
    /// <param name="after">The state that the changes make: <see cref="Prepare"/> with each as a <see cref="DocumentEdit.Put"/> gives its identity.</param>
    /// <returns>The changes; or, without one, why there are none: a file that differs and may not be edited, or that the later state could not read, or an input
    /// that differs beside them.</returns>
    public ChangeSet Diff(Snapshot before, Snapshot after)
    {
        var changes = ChangeSet.Decide(this.kimigayo, before, this.SourcesOf(before), [.. after.Since(before.States).Select(static x => new DocumentEdit.Put(x with { Edits = x.Exact() }))]);
        var states = changes.States(before);
        var others = after.States.Where(x => (states.GetValueOrDefault(x.Key) ?? before.States.GetValueOrDefault(x.Key))?.SameIdentity(x.Value) != true);
        return changes.Failures.Count != 0 ? changes : others.Select(static x => new EditFailure(0, EditReason.AnotherState, x.Key.Identity)).ToArray() is { Length: > 0 } failures ? new([], failures) : changes;
    }

    /// <summary>Keeps a Snapshot of the project, with the results that it gives, until <see cref="Release"/>.</summary>
    /// <param name="snapshot">The Snapshot; held twice, it is held once.</param>
    public void Hold(Snapshot snapshot) => this.held.Add(snapshot);

    /// <summary>Keeps a held Snapshot no longer, unless it is Current.</summary>
    /// <param name="snapshot">The Snapshot.</param>
    public void Release(Snapshot snapshot)
    {
        this.held.Remove(snapshot);
        this.Forget();
    }

    /// <summary>Gets the targets that a check of a Snapshot can choose from.</summary>
    /// <param name="snapshot">The Snapshot of the project.</param>
    /// <returns>The configured targets, none where the project does not load and of an implicit one, which takes any; and the target of a check
    /// that names none, or null where the project has no such.</returns>
    public (string[] Configured, string? Default) TargetsOf(Snapshot snapshot)
    {
        if (!this.IsProjectFile)
        {
            return ([], Project.ImplicitTarget(null));
        }

        _ = this.Load(null, new(snapshot.Read), out var project);
        return project is null ? ([], null) : (project.ProjectFile.Targets, project.ProjectFile.DefaultTarget());
    }

    /// <summary>Checks a target on a Snapshot: in one mode, or the Product and, where the watch would check them (DECISIONS CS-M7), its tests.</summary>
    /// <param name="snapshot">The Snapshot of the project.</param>
    /// <param name="target">The target, or empty where none could be selected.</param>
    /// <param name="mode">The mode, or null for the Product and its tests.</param>
    /// <param name="debug">The units' <c>Debug</c> setting.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>The results.</returns>
    public SnapshotCheck CheckUnits(Snapshot snapshot, string target, CheckMode? mode, bool debug, CancellationToken cancellationToken)
    {
        // Where the project does not load or has no target, both modes would give one failure twice.
        _ = this.Load(target, new(snapshot.Read), out var project);
        List<CheckedUnit> units = [this.Check(snapshot, target, mode ?? CheckMode.Product, debug, cancellationToken)];
        if (mode is null && project is not null && target.Length != 0 && CheckService.ChecksTests(HasTestSources(project), units[0].Output.Presence))
        {
            units.Add(this.Check(snapshot, target, CheckMode.Test, debug, cancellationToken));
        }

        return this.Told(project, [.. units]);
    }

    /// <summary>Checks one unit on a Snapshot as <c>kimi check</c> checks it on the disk, or gives the result that stands for it: that of a check of
    /// the unit whose every input the Snapshot gives with the same identity. A Faulted result stands for none.</summary>
    /// <param name="snapshot">The Snapshot of the project.</param>
    /// <param name="target">The unit's target, or empty where none could be selected.</param>
    /// <param name="mode">The unit's mode.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <param name="cancellationToken">Cancels the check, which then leaves no result.</param>
    /// <returns>The result.</returns>
    public CheckedUnit Check(Snapshot snapshot, string target, CheckMode mode, bool debug, CancellationToken cancellationToken = default)
    {
        if (this.Standing(snapshot, target, mode, debug) is { } standing)
        {
            return standing;
        }

        var (unit, _) = this.Analyze(snapshot, target, mode, debug, cancellationToken);
        this.Record(unit);
        return unit;
    }

    /// <summary>Tells why the host does nothing with what is asked for (<see cref="ExecutionHost.Refusal"/>), without a check.</summary>
    /// <param name="snapshot">The Snapshot of the project.</param>
    /// <param name="target">The target.</param>
    /// <param name="call">What is asked for.</param>
    /// <returns>Why; null where it does something, and where the project does not load, which the check says.</returns>
    public PreparationEnd? Refusal(Snapshot snapshot, string target, RunCall call) => this.Load(target, new(snapshot.Read), out var project) is null ? ExecutionHost.Refusal(project!, target, call) : null;

    /// <summary>Checks the unit that a call needs of a target on a Snapshot, as <see cref="Check"/> does, and makes a program of it, which the host runs anywhere.</summary>
    /// <param name="snapshot">The Snapshot of the project.</param>
    /// <param name="target">The unit's target, or empty where none could be selected.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <param name="call">What is asked for, which the host does not refuse (<see cref="Refusal"/>); where it takes no case, nothing is generated.</param>
    /// <param name="host">The server's host.</param>
    /// <param name="cancellationToken">Cancels it: a check that has ended keeps its result, and no folder stays.</param>
    /// <returns>The program, or why there is none, and the unit's check.</returns>
    public (Preparation Preparation, SnapshotCheck Check) PrepareRun(Snapshot snapshot, string target, bool debug, RunCall call, ExecutionHost host, CancellationToken cancellationToken)
    {
        _ = this.Load(target, new(snapshot.Read), out var project); // For what is told of it: where it does not load, the check says so.
        var standing = this.Standing(snapshot, target, call.Mode, debug);
        if (standing is { Output.Accepted: false })
        {
            return (new(PreparationEnd.Rejected), this.Told(project, standing));
        }

        // An accepted unit whose result stands is checked once more: its compilation is gone.
        var (unit, context) = this.Analyze(snapshot, target, call.Mode, debug, cancellationToken);
        if (standing is null)
        {
            this.Record(unit);
        }

        return (unit.Output.Accepted ? host.Prepare(context, call, cancellationToken) : new(PreparationEnd.Rejected), this.Told(project, unit));
    }

    private static bool HasTestSources(Project? project) => project?.ProjectFile.TestSources.Length > 0;

    // What the checks of one target give, with the facts of the project, which is null where it does not load. It holds no compilation.
    private SnapshotCheck Told(Project? project, params CheckedUnit[] units) => new(
        CheckDocument.Create(Array.ConvertAll(units, x => CheckUnitResult.Create(x.Output, input.Value, x.Target, x.Mode, x.Debug, x.Inputs))),
        this.IsProjectFile && project is not null ? project.ProjectFile.Targets : [],
        HasTestSources(project) ? TestPresence.Yes : units[0].Output.Presence,
        Array.Exists(units, static x => x.Output.ReadsDebug == true) ? true : Array.Exists(units, static x => x.Output.ReadsDebug is null) ? null : false);

    // The result of a check whose every input the Snapshot gives.
    private CheckedUnit? Standing(Snapshot snapshot, string target, CheckMode mode, bool debug)
        => this.results.Find(x => x.Target == target && x.Mode == mode && x.Debug == debug && snapshot.Gives(x.Inputs));

    // Checks a unit in a context of its own, which holds the compilation of an accepted one. A check writes into its project, so each loads its own.
    private (CheckedUnit Unit, CheckContext Context) Analyze(Snapshot snapshot, string target, CheckMode mode, bool debug, CancellationToken cancellationToken)
    {
        var reader = new UnitInputs(snapshot.Read);
        var context = new CheckContext(reader);
        var output = this.Load(target, reader, out var project) ?? CheckService.Run(project!, target, mode, debug, context, cancellationToken);
        return (new(target, mode, debug, output, reader.Recorded), context);
    }

    // A Faulted result stands for no check.
    private void Record(CheckedUnit unit)
    {
        if (unit.Output.Outcome != CheckOutcome.Faulted)
        {
            this.results.Add(unit);
        }
    }

    // The kept Snapshot with the inputs of another one, or that one.
    private Snapshot KeptOr(Snapshot other)
        => this.Kept.FirstOrDefault(x => x.States.Count == other.States.Count && x.Gives(other.States!)) ?? other;

    // What may be edited on a state.
    private EditableSources SourcesOf(Snapshot snapshot)
    {
        _ = this.Load(null, new(snapshot.Read), out var project);
        return new(snapshot, !this.IsProjectFile, project);
    }

    private CheckOutput? Load(string? target, UnitInputs reader, out Project? project)
        => Project.Load(this.kimigayo, null, input.Value, reader, target, out project);

    // A result is kept as long as a kept Snapshot gives what it read.
    private void Forget()
        => this.results.RemoveAll(x => !this.Kept.Any(y => y.Gives(x.Inputs)));
}
