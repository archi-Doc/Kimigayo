// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // The tool and what it remembers are one unit.

namespace Kimi.Mcp;

/// <summary>A project with a held state.</summary>
/// <param name="input">The project file, or the lone <c>.kimi</c>.</param>
internal sealed class OpenedProject(SourceIdentity input)
{
    public SourceIdentity Input { get; } = input;

    public Session Session { get; } = new(input);

    /// <summary>Gets or sets the state that an answer last showed as the disk's, with which the next one compares.</summary>
    public Snapshot? Shown { get; set; }
}

/// <summary>A state that a client can name by its number.</summary>
/// <param name="Project">The project.</param>
/// <param name="Id">The state's identity.</param>
/// <param name="Snapshot">The state.</param>
internal sealed record HeldState(OpenedProject Project, string Id, Snapshot Snapshot)
{
    /// <summary>Gets the whole answers that were begun on the state: a continuation shows more of one.</summary>
    public Dictionary<(string Target, CheckMode? Mode, bool Debug), TryAnswer> Begun { get; } = [];
}

/// <summary>The states that are held, over all projects.</summary>
/// <param name="States">The states, the one last asked for first.</param>
internal sealed record HeldStates(HeldState[] States)
{
    /// <summary>How many states are held.</summary>
    public const int Maximum = 8;

    /// <summary>How many digits of a state's identity a client sees at least.</summary>
    public const int Digits = 12;

    /// <summary>Puts a state first.</summary>
    /// <param name="state">The state, held or new.</param>
    /// <returns>What is held then, and what no longer is.</returns>
    public (HeldStates Held, HeldState[] Released) With(HeldState state)
    {
        HeldState[] all = [state, .. this.States.Where(x => x != state)];
        return (new([.. all.Take(Maximum)]), [.. all.Skip(Maximum)]);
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

/// <summary>
/// The tool <c>try</c>: checks a project on the files as they are now, or as an earlier answer showed them, and says what it found, what it did not
/// look at, and what changed. It decides nothing about the language: the core selects, reads and checks. A request that fails or is cancelled leaves
/// what is remembered as it was.
/// </summary>
/// <param name="folder">The folder in which a project's name is read and below which others are looked for.</param>
internal sealed class TryTool(string folder)
{
    public const string Name = "try";

    private readonly Dictionary<SourceIdentity, OpenedProject> opened = [];
    private HeldStates held = new([]);

    /// <summary>Gets the JSON that describes the tool.</summary>
    public static string Description { get; } = $$"""
        {"name":"{{Name}}","title":"Check a Kimigayo project","description":{{McpProtocol.Json(
            "Checks a Kimigayo project as `kimi check` does, and its tests where it has any, on the files as they are on the disk now. Reads only; changes, builds and runs nothing. " +
            "The answer gives the verdict, what was not checked, each diagnostic with its place and source line, and a state number. " +
            "Send that number as \"base\" to check the same files again with another target, mode or debug setting, whatever changed since.")}},"inputSchema":{{Schema("input")}},"outputSchema":{{Schema("output")}},"annotations":{"readOnlyHint":true,"openWorldHint":false} }
        """;

    /// <summary>Answers one call.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="stop">Cancels the call.</param>
    /// <returns>The answer in both forms, whether it is a failure, and what is remembered once it is sent.</returns>
    /// <exception cref="OperationCanceledException">The call was cancelled.</exception>
    public (string Text, string Json, bool Failed, Action? Sent) Call(JsonElement arguments, CancellationToken stop)
    {
        try
        {
            var asked = TryArguments.Read(arguments);
            var project = this.Select(asked, stop);
            var session = project.Session;
            var state = this.Find(asked, project);
            var (snapshot, now) = (state.Snapshot, asked.Base is null);
            var target = Target(asked, project, session.TargetsOf(snapshot));
            var (after, released) = this.held.With(state);
            var key = (target, asked.Mode, asked.Debug == true);

            // A continuation shows more of the answer that was begun, which is not made again. Only an answer about the disk's state compares: with the
            // one that was last shown as the disk's, also where it is the same.
            var whole = asked.Start is not null && state.Begun.TryGetValue(key, out var begun) ? begun : TryAnswer.Create(
                session.CheckUnits(snapshot, target, asked.Mode, key.Item3, stop),
                project.Input,
                session.IsProjectFile ? ProjectsBelow.Look(folder, stop) : null,
                now && project.Shown is { } shown ? (after.Number(project, shown.Id), snapshot.ChangedSince(shown)) : null);
            var number = after.Number(project, state.Id);
            var (text, json) = AnswerPage.Cut(whole with { State = new(number, now), Released = released.Length == 0 ? null : after.Names(released) }, asked with { Project = whole.Project, Base = number });
            return (text, json, false, () =>
            {
                this.held = after;
                this.opened[project.Input] = project;
                session.Hold(snapshot);
                state.Begun[key] = whole;
                project.Shown = now ? snapshot : project.Shown;
                foreach (var gone in released)
                {
                    gone.Project.Session.Release(gone.Snapshot);
                    if (!Array.Exists(after.States, x => x.Project == gone.Project))
                    {
                        this.opened.Remove(gone.Project.Input);
                    }
                }
            });
        }
        catch (TryException ex)
        {
            var (text, json) = AnswerPage.Cut(ex.Failure);
            return (text, json, true, null);
        }
    }

    // Without the file's line breaks.
    private static string Schema(string name)
    {
        using var stream = typeof(TryTool).Assembly.GetManifestResourceStream($"Kimi.Mcp.try.{name}.schema.json")!;
        using var schema = JsonDocument.Parse(stream);
        return JsonSerializer.Serialize(schema.RootElement, McpJsonContext.Plain.JsonElement);
    }

    // Without a configured target the check says why, as kimi check does, and a lone .kimi takes any.
    private static string Target(TryArguments asked, OpenedProject project, (string[] Configured, string? Default) targets)
    {
        var chosen = asked.Target ?? targets.Default;
        if (targets.Configured.Length == 0 || (chosen is not null && targets.Configured.Contains(chosen)))
        {
            return chosen ?? string.Empty;
        }

        var name = SourceIdentity.Spelling(project.Input.Value);
        throw TryException.Refuse(
            chosen is null ? RefusalReason.TargetNeeded : RefusalReason.UnknownTarget,
            "target",
            chosen is null ? $"{name} has several targets and none is this machine's: name one." : $"{name} has no target \"{DiagnosticText.Bound(chosen).Text}\"; names are compared with their case.",
            x => x with { Targets = targets.Configured });
    }

    // The project that is named, else what kimi check selects in the folder. The disk is not asked where the request names a held state and its
    // project as the answer named it, so a state outlives its files.
    private OpenedProject Select(TryArguments asked, CancellationToken stop)
    {
        if (asked.Base is not null && asked.Project is { } word && SourceIdentity.TryFromPath(Path.Combine(folder, word), out var path) && this.opened.TryGetValue(path, out var known))
        {
            return known;
        }

        var selection = ProjectSelection.Select(folder, asked.Project);
        if (selection.Projects is [var one])
        {
            return this.opened.GetValueOrDefault(one) ?? new(one);
        }

        // A state of the number tells the project; else the client chooses from those that are there.
        var holders = this.Holders(asked);
        var several = selection.Projects.Length != 0;
        var below = several || holders.Length != 0 ? null : ProjectsBelow.Look(folder, stop);
        throw TryException.Refuse(
            several ? RefusalReason.SeveralProjects : RefusalReason.NoProject,
            "project",
            several ? "Several projects are selected: name one." : string.Join(' ', selection.Reasons),
            x => holders.Length != 0 ? x with { States = this.held.Names(holders) } :
                x with { Projects = AnswerList<string>.Of((below?.Projects ?? selection.Projects).Select(static y => SourceIdentity.Spelling(y.Value))), LookedBelow = LookedBelow.Of(below) });
    }

    private HeldState Find(TryArguments asked, OpenedProject project)
    {
        if (asked.Base is null)
        {
            var current = project.Session.Take();
            return Array.Find(this.held.States, x => x.Snapshot == current) ?? new(project, current.Id, current);
        }

        var holders = this.Holders(asked);
        return Array.FindAll(holders, x => x.Project == project) switch
        {
            [var one] => one,
            [] => throw new TryException(new(TryFailureKind.NoLongerKept, $"State {asked.Base} of {SourceIdentity.Spelling(project.Input.Value)} is not kept.", null, "base") { States = this.held.Names(this.held.States.Where(x => x.Project == project).Union(holders)) }),
            var more => throw TryException.Refuse(RefusalReason.AmbiguousBase, "base", Invariant($"{more.Length} states of the project begin with {asked.Base}: send more digits."), x => x with { States = this.held.Names(more) }),
        };
    }

    // The held states, of any project, whose identity begins with the request's number.
    private HeldState[] Holders(TryArguments asked)
        => asked.Base is { } digits ? Array.FindAll(this.held.States, x => x.Id.StartsWith(digits, StringComparison.Ordinal)) : [];
}
