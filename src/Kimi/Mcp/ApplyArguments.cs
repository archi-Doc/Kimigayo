// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // The arguments and the request that an answer hands out are one vocabulary.

namespace Kimi.Mcp;

/// <summary>The arguments of <c>apply</c>, all of them needed, which are also how an answer hands a request out; <c>apply.input.schema.json</c> describes them.</summary>
/// <param name="Project">The project.</param>
/// <param name="From">The number of the state that the documents have now.</param>
/// <param name="Candidate">The number of the state that they are to have.</param>
/// <param name="Documents">The documents that differ between the two, for the person who is asked to allow it (DECISIONS Q180).</param>
/// <param name="Answer">The number of the answer that hands the request out. What a later answer told of a document the request was formed without.</param>
internal sealed record ApplyArguments(string Project, string From, string Candidate, ApplyDocuments Documents, int Answer)
{
    /// <summary>Reads the arguments of a call.</summary>
    /// <param name="arguments">The object, or nothing.</param>
    /// <returns>The arguments.</returns>
    /// <exception cref="TryException">One is unknown, is left out, or has no value that it can have.</exception>
    public static ApplyArguments Read(JsonElement arguments)
    {
        var (project, from, candidate, documents, answer) = (default(string), default(string), default(string), default(ApplyDocuments), default(int?));
        foreach (var argument in arguments.ValueKind == JsonValueKind.Undefined ? default : arguments.EnumerateObject())
        {
            var (name, value) = (argument.Name, argument.Value);
            switch (name)
            {
                case "project":
                    project = Text(value) ?? throw Bad(name, "a text");
                    break;
                case "from":
                    from = State();
                    break;
                case "candidate":
                    candidate = State();
                    break;
                case "documents":
                    documents = value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Count() == 2 && Names("write") is { } write && Names("delete") is { } delete ? new(write, delete) :
                        throw Bad(name, "the documents that are written and those that are deleted, {\"write\":[\"main.kimi\"],\"delete\":[]}");
                    break;
                case "answer":
                    answer = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : throw Bad(name, "the number of an answer");
                    break;
                default:
                    throw TryException.Refuse(RefusalReason.UnknownArgument, name, $"apply has no argument \"{DiagnosticText.Bound(name).Text}\"; it has project, from, candidate, documents and answer.");
            }

            string State() => Text(value) is { } text && TryArguments.IsNumber(text) ? text : throw Bad(name, "the number of a state that an answer showed");

            string[]? Names(string list)
                => value.TryGetProperty(list, out var items) && items.ValueKind == JsonValueKind.Array && items.EnumerateArray().All(static x => x.ValueKind == JsonValueKind.String) ? [.. items.EnumerateArray().Select(static x => x.GetString()!)] : null;
        }

        return new(project ?? throw Left("project"), from ?? throw Left("from"), candidate ?? throw Left("candidate"), documents ?? throw Left("documents"), answer ?? throw Left("answer"));

        static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        static TryException Bad(string name, string wanted) => TryException.Refuse(RefusalReason.BadArgument, name, $"The argument \"{name}\" needs {wanted}.");

        static TryException Left(string name) => TryException.Refuse(RefusalReason.BadArgument, name, $"apply needs \"{name}\": send the request as an answer of try handed it out.");
    }
}

/// <summary>Documents, named as an answer names them.</summary>
/// <param name="Write">Those that are made or replaced.</param>
/// <param name="Delete">Those that are deleted.</param>
internal sealed record ApplyDocuments(string[] Write, string[] Delete)
{
    /// <summary>Names the documents of a plan, whatever was decided on them.</summary>
    /// <param name="documents">The documents.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns>The names.</returns>
    public static ApplyDocuments Of(IEnumerable<AppliedDocument> documents, string folder)
    {
        var deleted = documents.ToLookup(static x => x.After?.Absent == true, x => TryAnswer.Name(x.File.Value, folder));
        return new([.. deleted[false]], [.. deleted[true]]);
    }

    /// <summary>Says where these lists are wrong.</summary>
    /// <param name="right">The right ones.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns>A sentence for each list and fault.</returns>
    public string Against(ApplyDocuments right, string folder)
    {
        return string.Concat(Faults("write", this.Write, right.Write).Concat(Faults("delete", this.Delete, right.Delete)));

        IEnumerable<string> Faults(string list, string[] own, string[] others)
        {
            var (left, wrong) = Compare(own, others, folder);
            return [left is [] ? string.Empty : $" \"{list}\" leaves out {AnswerText.Few(left)}.", wrong is [] ? string.Empty : $" \"{list}\" names {AnswerText.Few(wrong)} wrongly."];
        }
    }

    /// <summary>Tells whether two lists name the same documents, and the same of them as deleted, in any order and spelling.</summary>
    /// <param name="other">The other list.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns><see langword="true"/> when they do.</returns>
    public bool Same(ApplyDocuments other, string folder) => this.Against(other, folder).Length == 0;

    /// <summary>Compares two lists by the documents that they name, in any order and spelling.</summary>
    /// <param name="own">The names of a request.</param>
    /// <param name="right">The right ones.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns>Those that the request leaves out, and those that it names wrongly, each as its list has it.</returns>
    public static (string[] Left, string[] Wrong) Compare(string[] own, string[] right, string folder)
    {
        return (Without(right, own), Without(own, right));

        string[] Without(string[] names, string[] others) => [.. names.ExceptBy(others.Select(File), File)];

        SourceIdentity? File(string name) => SourceIdentity.TryFromPath(Path.Combine(folder, name), out var file) ? file : null; // No document can have any other name.
    }
}

/// <summary>Why no request is handed out for a candidate. Otherwise: a document that it changes, or one of a candidate that stood already, is otherwise than in the
/// state from which it would be written, on the disk or for the client. Nothing: every document has the candidate's state. NotKept: that state was let go.</summary>
internal enum NoRequest : byte
{
    Otherwise,
    Nothing,
    NotKept,
}

/// <summary>The request by which a candidate is written, as far as the client knows the disk, or why there is none.</summary>
/// <param name="Request">The request; null for none.</param>
/// <param name="Why">Why there is none.</param>
/// <param name="From">The number of the state from which the candidate would be written; null where none of its states stood on the disk.</param>
/// <param name="Documents">The documents that are otherwise, named as an answer names them, each with the answer that told it last, and with whether it stands as in that
/// state now, so that only the client last knew it otherwise; null where the disk was not read for the answer, and the client last knew it otherwise.</param>
/// <param name="Despite">Where the candidate itself stood and was taken back, the request that would pass: for a client that means to write it once more.</param>
internal sealed record ReadyRequest(ApplyArguments? Request, NoRequest? Why, string? From, (string File, int Answer, bool? AsFrom)[] Documents, ApplyArguments? Despite = null)
{
    /// <summary>The most UTF-16 units of a request that is handed out, so that one for each of several proposals leaves an answer its room.</summary>
    public const int MaximumLength = 2_000;

    private const string Anew = "Make your edits again on the files as they are now.";

    /// <summary>Says how a candidate is written.</summary>
    /// <param name="candidate">The number of the candidate.</param>
    /// <returns>The request, or the sentence on why none is handed out.</returns>
    public (ApplyArguments? Request, string? None) For(string candidate) => (this.Request, this.Why) switch
    {
        ({ } request, _) when JsonSerializer.Serialize(request, McpJsonContext.Plain.ApplyArguments).Length <= MaximumLength => (request, null),
        ({ Documents: { } documents } request, _) => (null, Invariant($"The request to write it names {documents.Write.Length + documents.Delete.Length} documents, which is too long for an answer. Write it yourself: call apply with \"from\":\"{request.From}\", \"candidate\":\"{candidate}\", \"answer\":{request.Answer} and all {documents.Write.Length + documents.Delete.Length} of them in \"documents\". Where these do not match, its answer says what is missing.")),
        (_, NoRequest.Nothing) => (null, "Nothing to write: when you were last told of the files, they had what this candidate has."),
        (_, NoRequest.NotKept) => (null, $"No request to write it: state {this.From}, from which it would be written, is no longer kept."),
        _ when this.From == candidate => (null, $"No request to write it: it was on the disk before, and when you were last told, {this.Some(null, "was", "were")} otherwise. " + (this.Despite is { } despite ?
            Invariant($"To write it all the same, call apply with \"from\":\"{despite.From}\", \"candidate\":\"{candidate}\", \"answer\":{despite.Answer} and the documents that differ between the two.") : Anew)),
        _ => (null, $"No request to write it: {string.Join("; ", new[]
        {
            this.Some(null, "was", "were") is { Length: > 0 } told ? $"when you were last told, {told} otherwise than in state {this.From}, from which it would be written" : string.Empty,
            this.Some(false, "stands", "stand") is { Length: > 0 } some ? $"{some} otherwise than in state {this.From}, from which it would be written" : string.Empty,
            this.Some(true, "is", "are") is { Length: > 0 } back ? $"{back} as in state {this.From} again, which is not what you last knew" : string.Empty,
        }.Where(static x => x.Length != 0))}.{(Array.TrueForAll(this.Documents, static x => x.AsFrom == true) ? string.Empty : " " + Anew)}"),
    };

    private string Some(bool? asFrom, string one, string more)
        => this.Documents.Where(x => x.AsFrom == asFrom).Select(static x => x is { AsFrom: null, Answer: > 0 } ? Invariant($"{x.File} (answer {x.Answer})") : x.File).ToArray() is { Length: > 0 } files ? $"{AnswerText.Few(files)} {(files.Length == 1 ? one : more)}" : string.Empty;
}
