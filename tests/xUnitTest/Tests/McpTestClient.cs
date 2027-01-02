// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

/// <summary>An AI client over a pair of streams. Every answer of a tool that it receives is held against the published schema, the bound of its size and its
/// other form.</summary>
internal sealed class McpTestClient : IAsyncDisposable
{
    /// <summary>The <c>_meta</c> of a request of the newer revision.</summary>
    public const string Meta = "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\",\"io.modelcontextprotocol/clientCapabilities\":{}}";

    private static readonly Dictionary<string, JsonSchema> Schemas = new() { ["try"] = new(Resource("output")), ["look"] = new(TryTool.Schema("output", "look")), ["apply"] = new(TryTool.Schema("output", "apply")), ["run"] = new(TryTool.Schema("output", "run")) };

    private readonly Pipe input = new();
    private readonly Pipe output = new();
    private readonly CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly StreamReader lines;
    private readonly bool older;
    private int id;

    /// <summary>Initializes a new instance of the <see cref="McpTestClient"/> class.</summary>
    /// <param name="folder">The folder in which the server is started.</param>
    /// <param name="older">Whether its requests name no revision; the test begins with <c>initialize</c>.</param>
    public McpTestClient(string folder, bool older = false)
        : this(new McpProtocol(folder), older)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="McpTestClient"/> class with a server whose parts the test knows.</summary>
    /// <param name="protocol">The protocol.</param>
    /// <param name="older">Whether its requests name no revision.</param>
    /// <param name="patience">How long the server goes on behind the end of the input; by default not at all.</param>
    public McpTestClient(McpProtocol protocol, bool older = false, TimeSpan patience = default)
        : this(protocol.Answer, older, protocol.Beside, patience, () => protocol.Executions.StopAll())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="McpTestClient"/> class with answers of the test's own.</summary>
    /// <param name="answer">Answers a request.</param>
    /// <param name="older">Whether its requests name no revision.</param>
    /// <param name="beside">Gives the late answers.</param>
    /// <param name="patience">How long the server goes on behind the end of the input; by default not at all.</param>
    /// <param name="stopBeside">Is called as the input ends.</param>
    public McpTestClient(Func<McpRequest, (string Json, Action? Sent)> answer, bool older = false, Func<McpRequest, LateAnswer?>? beside = null, TimeSpan patience = default, Action? stopBeside = null)
    {
        this.older = older;
        this.lines = new(this.output.Reader.AsStream());
        this.Server = new McpServer(this.output.Writer.AsStream(), Begin, beside, stopBeside) { Patience = patience }.Run(this.input.Reader.AsStream(), this.stop.Token);

        (string Json, Action? Sent) Begin(McpRequest request)
        {
            this.Begun = request.Stop;
            return answer(request);
        }
    }

    public Task<int> Server { get; }

    /// <summary>Gets the token of the request that is being answered, or was last.</summary>
    public CancellationToken Begun { get; private set; }

    public static string Resource(string name, string tool = "try")
    {
        using var reader = new StreamReader(typeof(McpServer).Assembly.GetManifestResourceStream($"Kimi.Mcp.{tool}.{name}.schema.json")!);
        return reader.ReadToEnd();
    }

    /// <summary>Reads an answer of a tool and checks what holds of every one.</summary>
    /// <param name="response">The response.</param>
    /// <param name="tool">The tool.</param>
    /// <returns>Both forms.</returns>
    public static (JsonElement Json, string Text) Read(JsonElement response, string tool = "try")
    {
        Assert.False(response.TryGetProperty("error", out var error), error.ToString());
        var result = response.GetProperty("result");
        var json = result.GetProperty("structuredContent");
        var text = Assert.Single(result.GetProperty("content").EnumerateArray()).GetProperty("text").GetString()!;
        Assert.Equal(json.TryGetProperty("failure", out _), result.GetProperty("isError").GetBoolean());
        AssertForms(json, text, 20_000, tool);
        return (json, text);
    }

    /// <summary>Checks that an answer conforms to its schema, is no longer than it may be, and that its text says what its JSON says.</summary>
    /// <param name="json">The JSON form, as it was sent.</param>
    /// <param name="text">The text form.</param>
    /// <param name="maximum">The most UTF-16 units of each.</param>
    /// <param name="tool">The tool.</param>
    public static void AssertForms(JsonElement json, string text, int maximum, string tool = "try")
    {
        Assert.Empty(Schemas[tool].Errors(json.GetRawText()));
        Assert.InRange(json.GetRawText().Length, 1, maximum);
        Assert.InRange(text.Length, 1, maximum);

        if (tool == "run" && !json.TryGetProperty("failure", out _))
        {
            AssertTold(json, text);
            return;
        }

        // Each of several proposals says it in its own part of the text.
        var parts = json.TryGetProperty("proposals", out var proposals) ? text.Split("\nPROPOSAL ") : [text];
        AssertSays(json, parts[0]);
        Assert.Equal(parts.Length - 1, parts.Length == 1 ? 0 : proposals.GetArrayLength());
        for (var i = 1; i < parts.Length; i++)
        {
            Assert.StartsWith(i + "\n", parts[i], StringComparison.Ordinal);
            AssertSays(proposals[i - 1], parts[i]);
        }
    }

    public void Cancel() => this.stop.Cancel();

    public void EndInput() => this.input.Writer.Complete();

    public void EndOutput() => this.output.Writer.Complete();

    public async ValueTask DisposeAsync()
    {
        this.EndInput();
        await this.Server.WaitAsync(LspTestClient.Patience);
        this.output.Writer.Complete();
        this.stop.Dispose();
    }

    /// <summary>Sends lines in one write, so that the server's reading loop has them all before a check can end.</summary>
    /// <param name="messages">The lines.</param>
    /// <returns>The write.</returns>
    public async Task SendAsync(params string[] messages)
        => await this.input.Writer.WriteAsync(Encoding.UTF8.GetBytes(string.Concat(messages.Select(static x => x + "\n"))));

    public async Task<JsonElement> ReceiveAsync()
        => JsonElement.Parse((await this.lines.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience))!);

    /// <summary>Writes a request with the next ID.</summary>
    /// <param name="method">The method.</param>
    /// <param name="members">The members of its parameters.</param>
    /// <returns>The line.</returns>
    public string Request(string method, string members = "")
        => $"{{\"jsonrpc\":\"2.0\",\"id\":{++this.id},\"method\":\"{method}\",\"params\":{{{string.Join(',', new[] { this.older ? string.Empty : Meta, members }.Where(static x => x.Length != 0))}}}}}";

    public string Try(object? arguments = null) => this.Request("tools/call", $"\"name\":\"try\",\"arguments\":{JsonSerializer.Serialize(arguments ?? new { })}");

    public string Look(object? arguments = null) => this.Request("tools/call", $"\"name\":\"look\",\"arguments\":{JsonSerializer.Serialize(arguments ?? new { })}");

    /// <summary>Calls <c>look</c>.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>Both forms of the answer.</returns>
    public async Task<(JsonElement Json, string Text)> LookAsync(object? arguments = null)
    {
        await this.SendAsync(this.Look(arguments));
        return Read(await this.ReceiveAsync(), "look");
    }

    public async Task<JsonElement> AskAsync(string method, string members = "")
    {
        await this.SendAsync(this.Request(method, members));
        return await this.ReceiveAsync();
    }

    /// <summary>Calls <c>try</c>.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>Both forms of the answer.</returns>
    public async Task<(JsonElement Json, string Text)> TryAsync(object? arguments = null)
    {
        await this.SendAsync(this.Try(arguments));
        return Read(await this.ReceiveAsync());
    }

    public string Apply(object arguments) => this.Request("tools/call", $"\"name\":\"apply\",\"arguments\":{JsonSerializer.Serialize(arguments)}");

    /// <summary>Calls <c>apply</c>.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>Both forms of the answer.</returns>
    public async Task<(JsonElement Json, string Text)> ApplyAsync(object arguments)
    {
        await this.SendAsync(this.Apply(arguments));
        return Read(await this.ReceiveAsync(), "apply");
    }

    // Of an answer of run: each text and number of the data stands in the text, a time of this day as the clock shows it; what the text says in words of its own is pinned with the answers.
    private static void AssertTold(JsonElement json, string text)
    {
        Assert.StartsWith(json.GetProperty("message").GetString()!, text, StringComparison.Ordinal);
        Says(json, string.Empty);

        void Says(JsonElement value, string name)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object when name is "next" or "again" or "look" or "full":
                    Contains(value.GetRawText());
                    break;
                case JsonValueKind.Object when name == "arguments":
                    Assert.All(value.GetProperty("items").EnumerateArray(), x => Contains(McpProtocol.Json(x.GetString()!))); // As they are sent.
                    break;
                case JsonValueKind.Object:
                    foreach (var member in value.EnumerateObject().Where(static x => x.Name is not ("outcome" or "phase" or "end" or "what" or "mode" or "severity" or "change" or "from" or "first" or "counts" or "tookWith" or "unit" or "start" or "length" or "shown")))
                    {
                        Says(member.Value, member.Name);
                    }

                    break;
                case JsonValueKind.Array:
                    Assert.All(value.EnumerateArray(), x => Says(x, name));
                    break;
                case JsonValueKind.Number when name == "exitCode":
                    Contains(value.GetUInt32() < 0x80000000 ? $" exit code {value}" : $"0x{value.GetUInt32():X8}");
                    break;
                case JsonValueKind.Number when name == "ran" && json.GetProperty("outcome").GetString() is "TimedOut" or "Crashed":
                    break; // In its place the text may have the limit, or that a DLL is missing.
                case JsonValueKind.Number when name is "took" or "seconds" or "ran":
                    Contains(value.GetDouble() < 0.05 ? "less than 0.1 s" : value.GetDouble().ToString("0.0", CultureInfo.InvariantCulture) + " s");
                    break;
                case JsonValueKind.Number:
                    Assert.True(text.Contains(value.GetRawText(), StringComparison.Ordinal) || text.Contains(value.GetInt64().ToString("N0", CultureInfo.InvariantCulture), StringComparison.Ordinal), $"{name} {value}: {text}");
                    break;
                case JsonValueKind.String when name == "readAt" && json.TryGetProperty("earlierOf", out _):
                    break; // The text has the time of the earlier run alone.
                case JsonValueKind.String when name is "readAt" or "earlierOf" or "built":
                    Contains(AnswerText.Time(value.GetDateTimeOffset()));
                    break;
                case JsonValueKind.String:
                    Assert.All(value.GetString()!.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'), Contains); // Each line on one of its own.
                    break;
            }

            void Contains(string said) => Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }

    private static void AssertSays(JsonElement json, string text)
    {
        Says(json, string.Empty);

        void Says(JsonElement value, string name)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object when name is "next" or "apply" or "try" or "run" || (name == "documents" && value.TryGetProperty("write", out _)):
                    Contains(value.GetRawText());
                    break;
                case JsonValueKind.Object when name == "editor":
                    var (otherwise, never) = (value.TryGetProperty("otherwise", out var other), value.TryGetProperty("notKnown", out var notKnown));
                    Contains(!value.GetProperty("found").GetBoolean() ? " No editor was found.\n" : otherwise || never ? "\nNOT SEEN" : " An editor has nothing otherwise.\n");
                    Contains(otherwise ? $"\nNOT SEEN ({other.GetProperty("count")}): what an editor has otherwise than the disk, unsaved or not read again yet: {string.Join(", ", other.GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file") + (x.TryGetProperty("why", out var more) ? more.GetString() == "NoFile" ? " (no such file on the disk)" : " (its text there is not known)" : string.Empty)))}" : string.Empty);
                    Contains(never ? $"\nNOT SEEN: {notKnown}. This answer is of the disk's text.\n" : string.Empty);
                    break;
                case JsonValueKind.Object when name == "unit":
                    Contains(value.GetProperty("accepted").GetBoolean() ? "the Test unit is accepted in this state" : $"the Test unit is {(value.GetProperty("outcome").GetString() is var how && how == "Completed" ? "rejected" : how)} in this state, {value.GetProperty("errors")} error");
                    Contains(value.GetProperty("warnings").GetInt32() == 0 ? string.Empty : $"{value.GetProperty("warnings")} warning");
                    break;
                case JsonValueKind.Object when name.Length != 0 && value.TryGetProperty("unit", out var unit):
                    Contains($", Debug {(value.GetProperty("debug").GetBoolean() ? "true" : "false")}, {unit.GetProperty("mode")}: {(unit.GetProperty("outcome").ToString() is var ended && ended != "Completed" ? ended : unit.GetProperty("accepted").GetBoolean() ? "accepted" : "rejected")}, {unit.GetProperty("errors")} error");
                    break;
                case JsonValueKind.Object when value.TryGetProperty("outcome", out var outcome) && value.TryGetProperty("file", out var document):
                    Contains($"\n{document}{outcome.ToString() switch { "Conflict" => $" {value.GetProperty("why")}", "Missing" => ": MISSING: ", "NotKnown" => " is in a state that is NOT KNOWN: ", "NotDone" or "NotReached" => ": NOT ", "InPlace" => " ", "Already" => " had what the candidate has", _ => ": " }}");
                    Contains(value.TryGetProperty("why", out var why) ? why.GetString()! : string.Empty);
                    Assert.All(value.TryGetProperty("kept", out var kept) ? kept.EnumerateArray().Select(static x => x.GetString()!) : [], Contains);
                    break;
                case JsonValueKind.Object when name is "taken" or "given":
                    var known = value.TryGetProperty("text", out var shown);
                    Contains(known ? string.Empty : $"\n\\ {(name == "taken" ? '-' : '+')}: not shown");
                    Assert.All(TextEdits.Lines(known ? shown.GetString()! : string.Empty)[..^1], x => Contains(x.Length == 0 ? name == "taken" ? "\n-" : "\n+" : $"\n{(name == "taken" ? '-' : '+')} {x}\n"));
                    Contains(value.TryGetProperty("linesLeftOut", out var left) ? $"\\ {(name == "taken" ? '-' : '+')}: {left.GetInt32().ToString("N0", CultureInfo.InvariantCulture)} line" : string.Empty);
                    break;
                case JsonValueKind.Object:
                    foreach (var member in value.EnumerateObject().Where(static x => x.Name != "proposals"))
                    {
                        Says(member.Value, member.Name);
                    }

                    break;
                case JsonValueKind.Array when name is "stayed" or "new":
                    Contains(", " + name);
                    break;
                case JsonValueKind.Number when name == "answer":
                    Contains($"Answer {value}.");
                    break;
                case JsonValueKind.Number when name == "count" && value.GetInt32() == 0 && text.Contains(": none.", StringComparison.Ordinal):
                    break;
                case JsonValueKind.Number when name is "stayed" or "new" or "gone":
                    Contains($"{value} {(name == "gone" ? "no longer reported" : name)}");
                    break;
                case JsonValueKind.Array:
                    foreach (var item in value.EnumerateArray())
                    {
                        Says(item, name);
                    }

                    break;

                case JsonValueKind.Number when value.GetInt32() == 0 && name == "count" && json.TryGetProperty("checked", out _):
                    Assert.Matches("\\b(no|none|empty)\\b", text);
                    break;
                case JsonValueKind.Number when value.GetInt32() == 0 && name is "declarations" or "unread":
                    Contains(name == "unread" ? ": a syntax error" : ": no declarations");
                    break;
                case JsonValueKind.String when name is "comment" or "signature" or "clauses" or "attributes" or "items":
                    Assert.All(value.GetString()!.Split('\n'), x => Contains(x.TrimEnd())); // Each line on one of its own.
                    break;
                case JsonValueKind.String when name == "quote":
                    Contains("the lines of the quotation in ");
                    break;

                // What the text says in its form alone: a kind of value, the mark of an elision, whose text has "…", and columns, as carets.
                case var _ when name is "kind" or "elided" or "start" or "length" or "from" or "first" or "what" or "known":
                    break;
                case JsonValueKind.Number:
                    Assert.True(text.Contains(value.GetRawText(), StringComparison.Ordinal) || text.Contains(value.GetInt64().ToString("N0", CultureInfo.InvariantCulture), StringComparison.Ordinal), $"{name} {value}: {text}");
                    break;
                default:
                    Contains((name, value.ToString()) switch
                    {
                        ("accepted", "True") => json.GetProperty("accepted").GetBoolean() ? "ACCEPTED" : "accepted",
                        ("accepted", _) or ("outcome", "Completed") => string.Empty,
                        ("now", "True") => ": the files on the disk now",
                        ("now", _) => json.GetProperty("state").TryGetProperty("candidate", out _) ? "no file was changed" : "as you saw it before",
                        ("candidate", _) => "candidate",
                        ("editedNotShown", _) => "The edited lines, the repairs made and the diagnostics that are no longer reported are not shown here",
                        ("goneMayBeHidden", _) => "What is no longer reported may be hidden behind an error that is there now.",
                        ("newMayHaveBeenHidden", _) => $"What is new may have been there before, hidden behind an error of state {json.GetProperty("difference").GetProperty("since")}.",
                        ("notCompared", var x) => x switch { "NoUnitBefore" => $"not compared: state {json.GetProperty("difference").GetProperty("since")} has no ", "NoUnitNow" => "not compared: the state checked now has no ", "NotCompletedBefore" => "it was not checked to its end.", _ => "it was not checked to its end now." },
                        ("seen", _) => "The same files were on the disk when you asked for them before.",
                        ("debug", var x) => "Debug " + x.ToLowerInvariant(),
                        ("toTheEnd", "True") => ", to the end",
                        ("toTheEnd", _) => "not to the end",
                        ("stoppedBy", _) => "is the most",
                        ("tests", var x) => x == "No" ? "Tests: the project has none." : "Tests: whether the project has any is not known.",
                        ("change", var x) => x switch { "Added" => ": new", "Removed" => ": gone", "Changed" => ": changed", "Unchanged" => ": the edit leaves it as it is", "ReplacedWhole" => ": replaced whole", _ => ": " + x.ToLowerInvariant() },
                        ("applied", var x) => x switch { "Applied" => "APPLIED: ", "AlreadyApplied" => "ALREADY APPLIED: nothing was written.", "NothingWritten" => "NOTHING WRITTEN: ", _ => string.Empty },
                        ("failure", "Conflict") when json.TryGetProperty("candidate", out _) => "CONFLICT, nothing was written: ",
                        ("failure", "UnsupportedCapability") => "unsupported capability",
                        ("failure", "HeldByEditor") => "held by an editor: ",
                        ("failure", var x) => x switch { "InvalidRequest" => "invalid request (", "NoLongerKept" => "no longer kept", "PlaceNotDecided" => "place not decided", "Conflict" => "conflict", "InvalidChangeSet" => "invalid edits", "OutcomeUnknown" => "OUTCOME UNKNOWN", _ => "too large" },
                        ("severity", var x) => x.ToLowerInvariant(),
                        ("checked", "True") => json.GetProperty("unit").GetProperty("accepted").GetBoolean() ? "CHECKED: " : "NOT KNOWN which tests there are: ",
                        ("checked", _) => "NOT CHECKED: ",
                        ("sourcesNotKnown", var x) => x == "ProjectNotLoaded" ? "the project does not load in this state" : "the configuration of the project is refused in this state",
                        ("excludedNotKnown", _) => "What #if and #switch exclude is not known for this target",
                        ("detail", var x) => x switch { "minimal" => "Comments are not shown.", "full" when !json.TryGetProperty("name", out _) => "Every level is listed.", _ => string.Empty },
                        ("forTests", _) => ", for tests alone",
                        ("unusable", _) => "Only the code of its module can use it.",
                        ("syntaxErrors", _) => " has syntax errors, so a declaration may be missing",
                        ("unread", var x) => x == "NotUtf8" ? ": not read: it is no UTF-8 text" : ": not read: it could not be read",
                        ("noInit", _) => ", without a written init: it may have an implicit one",
                        ("guessed", _) => "; its header has a syntax error, so what is shown of it is a guess",
                        ("inError", _) => "an error, which try shows",
                        (_, var x) => x.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal),
                    });
                    break;
            }

            void Contains(string said) => Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }
}
