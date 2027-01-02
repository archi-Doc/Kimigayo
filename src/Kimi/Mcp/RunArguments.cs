// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Execution;
using Kimi.Testing;

namespace Kimi.Mcp;

/// <summary>The arguments of <c>run</c>, which are also how an answer hands a request out: one that begins a run has a kind, and one about a run that is there its number;
/// <c>run.input.schema.json</c> describes them.</summary>
/// <param name="Project">The project, or null for what is selected.</param>
/// <param name="Kind">What is built and run.</param>
/// <param name="Target">The target, or null for the default one.</param>
/// <param name="Debug">The <c>Debug</c> setting; null for false.</param>
/// <param name="At">The number of the state that is run, or null for the files as they are.</param>
/// <param name="Documents">The documents that the state has otherwise (<see cref="RunSubject.Documents"/>), for the person who is asked to allow it (DECISIONS Q189).</param>
/// <param name="Filter">A part of the full names of the cases that are run, or a CaseId; null for every case.</param>
/// <param name="Arguments">What a program is started with; null for nothing.</param>
/// <param name="Input">What its standard input gives; null for nothing.</param>
/// <param name="Limit">How long a program may run, as a <c>Test</c> setting is written; null for the default.</param>
/// <param name="Again">The number of the run whose result is not enough, or null.</param>
/// <param name="Execution">The number of the run that is asked about; null for a request that begins one.</param>
/// <param name="Stop">Whether that run is to stop; null for no.</param>
/// <param name="Detail">How much an answer shows; null for the normal.</param>
/// <param name="Start">The place of the result at which an answer begins.</param>
internal sealed record RunArguments(string? Project = null, string? Kind = null, string? Target = null, bool? Debug = null, string? At = null, string[]? Documents = null, string? Filter = null, string[]? Arguments = null, string? Input = null, string? Limit = null, string? Again = null, string? Execution = null, bool? Stop = null, string? Detail = null, string? Start = null)
    : ToolRequest(RunTool.Name)
{
    public const string Test = "test";

    public const string Build = "build";

    public const string Program = "program";

    /// <summary>The most UTF-16 units of a request that an answer on a candidate hands out: it stands beside the one to write it (<see cref="ReadyRequest.MaximumLength"/>), and four proposals have both.</summary>
    public const int MaximumLength = 1_000;

    private const int MaximumArguments = 30_000; // UTF-16 units together: Windows takes 32,767, quotes and path included.
    private const int MaximumInput = 1_000_000; // Each run that is kept holds its own.

    /// <summary>Gets what is asked for.</summary>
    [JsonIgnore]
    public RunCall Call => this.Kind switch
    {
        Program => new ProgramCall(TestSettings.Duration(this.Limit ?? RanProgram.Bounds.Timeout), string.Concat((this.Arguments ?? []).Select(static x => x + '\0')), this.Input is [] ? null : this.Input),
        Build => new BuildCall(),
        _ => new TestCall(TestChoice.Of(this.Filter)),
    };

    /// <summary>Gets how much is shown.</summary>
    [JsonIgnore]
    public OutlineDetail DetailOf => this.Detail is null ? OutlineDetail.Normal : (OutlineDetail)Array.IndexOf(LookArguments.Details, this.Detail);

    /// <summary>Forms the request by which a question is asked.</summary>
    /// <param name="question">The question.</param>
    /// <param name="at">The number of its state; null for the files.</param>
    /// <param name="documents">The documents that it has otherwise; where there are none they are left out.</param>
    /// <returns>The request.</returns>
    public static RunArguments Of(RunQuestion question, string? at, IEnumerable<SourceIdentity> documents)
    {
        var names = documents.Select(x => TryAnswer.Name(x.Value, Path.GetDirectoryName(question.Project.Value)!)).Order(StringComparer.Ordinal).ToArray();
        var request = new RunArguments(SourceIdentity.Spelling(question.Project.Value), Test, question.Target, question.Debug ? true : null, at, names is [] ? null : names);
        return question.Call switch
        {
            TestCall { Choice: var choice } => request with { Filter = choice.CaseId ?? choice.Filter },
            ProgramCall program => request with { Kind = Program, Arguments = program.Line.Length == 0 ? null : program.Arguments, Input = program.Input, Limit = AnswerText.Limit(program.Limit) is var given && given == RanProgram.Bounds.Timeout ? null : given },
            _ => request with { Kind = Build },
        };
    }

    /// <summary>Reads the arguments of a call.</summary>
    /// <param name="arguments">The object, or nothing.</param>
    /// <returns>The arguments.</returns>
    /// <exception cref="TryException">One is unknown, has no value that it can have, is missing or does not go with another one.</exception>
    public static RunArguments Read(JsonElement arguments)
    {
        var read = new RunArguments();
        foreach (var given in arguments.ValueKind == JsonValueKind.Undefined ? default : arguments.EnumerateObject())
        {
            var argument = new ToolArgument(given.Name, given.Value);
            read = argument.Name switch
            {
                "project" => read with { Project = argument.Text },
                "kind" => read with { Kind = argument.Text is Test or Build or Program ? argument.Text : throw argument.Bad($"one of {Test}, {Build} and {Program}") },
                "target" => read with { Target = argument.Text },
                "debug" => read with { Debug = argument.Flag },
                "at" => read with { At = argument.State },
                "documents" => read with { Documents = argument.Texts },
                "filter" => read with { Filter = argument.Text.Length != 0 ? argument.Text : throw argument.Bad("a part of a test's full name; without it all tests run") },
                "arguments" => read with { Arguments = argument.Texts is var texts && texts.Sum(static x => x.Length) <= MaximumArguments && !Array.Exists(texts, static x => x.Contains('\0')) ? texts : throw argument.Bad($"texts without a NUL, of at most {MaximumArguments:N0} characters together") },
                "input" => read with { Input = argument.Text.Length <= MaximumInput ? argument.Text : throw argument.Bad($"a text of at most {MaximumInput:N0} characters") },
                "limit" => read with { Limit = TestSettings.TryDuration(argument.Text, out _) ? argument.Text : throw argument.Bad("a time such as 90s or 10m, at most 1440m") },
                "again" => read with { Again = argument.Execution },
                "execution" => read with { Execution = argument.Execution },
                "stop" => read with { Stop = argument.Flag },
                "detail" => read with { Detail = LookArguments.Details.Contains(argument.Text) ? argument.Text : throw argument.Bad($"one of {string.Join(", ", LookArguments.Details)}") },
                "start" => read with { Start = AnswerPlace.Read(argument.Start)!.Value.List is AnswerPlace.Diagnostics or AnswerPlace.Cases or AnswerPlace.Stdout or AnswerPlace.Stderr ? argument.Start : throw argument.Bad("a place that an answer of run showed, such as cases:4 or stdout:4097") },
                var name => throw TryException.Refuse(RefusalReason.UnknownArgument, name, $"run has no argument \"{DiagnosticText.Bound(name).Text}\"; it has kind, project, target, debug, at, documents, filter, arguments, input, limit, again, execution, stop, detail and start."),
            };
        }

        return read switch
        {
            { Execution: not null } when read != new RunArguments(Execution: read.Execution, Stop: read.Stop, Detail: read.Detail, Start: read.Start) => throw Bad("execution", $"\"execution\" names a run with all that it rests on, so only \"stop\", \"detail\" and \"start\" go with it: call run with {{\"execution\":\"{read.Execution}\"}}. To begin a run leave it out."),
            { Execution: not null } => read,
            { Stop: not null } or { Start: not null } => throw Bad(read.Stop is not null ? "stop" : "start", $"\"{(read.Stop is not null ? "stop" : "start")}\" is about a run that an answer showed: send its number as \"execution\" with it."),
            { Kind: null } => throw Bad("kind", "\"kind\" is missing: {\"kind\":\"test\"} runs the tests of the project, {\"kind\":\"program\"} its program, {\"kind\":\"build\"} only builds that, and {\"execution\":\"…\"} with the number of a run gives its result."),
            { Filter: not null, Kind: not Test } => throw Bad("filter", $"\"filter\" takes tests, so it goes with \"kind\":\"{Test}\" alone."),
            { Arguments: not null, Kind: not Program } or { Input: not null, Kind: not Program } => throw Bad(read.Arguments is null ? "input" : "arguments", $"\"{(read.Arguments is null ? "input" : "arguments")}\" is given to a program, so it goes with \"kind\":\"{Program}\" alone."),
            { Limit: not null, Kind: not Program } => throw Bad("limit", $"\"limit\" ends a program, so it goes with \"kind\":\"{Program}\" alone. How long a test may run the project file says: Test={{Timeout=\"2m\"}}."),
            { Documents: not null, At: null } => throw Bad("documents", "\"documents\" tells what a state has otherwise than the files, so it needs the state's number in \"at\". The files are run without it."),
            _ => read,
        };

        static TryException Bad(string argument, string message) => TryException.Refuse(RefusalReason.BadArgument, argument, message);
    }

    /// <summary>Tells whether the request is short enough to be handed out.</summary>
    /// <param name="maximum">The most UTF-16 units.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool Fits(int maximum) => JsonSerializer.Serialize(this, McpJsonContext.Plain.ToolRequest).Length <= maximum;
}
