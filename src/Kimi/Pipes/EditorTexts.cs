// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kimi.Checking;

#pragma warning disable SA1402 // The question, its lines and both its sides are one unit.

namespace Kimi.Pipes;

/// <summary>A line that goes over a project's pipe: JSON in UTF-8, ended by a line feed. Who asks writes <c>{"form":1,"want":"texts"}</c>; the editors' server writes at once
/// <c>{"form":1,"kimi":"0.71.3"}</c>, and where it knows what is wanted <c>{"digest":"sha256-utf8-lf","texts":[{"file":"C:\\work\\Order.kimi","is":"9a07.."}]}</c>; then it closes.
/// Compilers of different versions speak so, and the form is fixed for good: a member that is not known is passed over, a new need gets a new member or a new <c>want</c>, and
/// <c>form</c> changes only where an older reader would misread.</summary>
internal sealed record PipeLine(int? Form = null, string? Want = null, string? Kimi = null, string? Digest = null, PipeText[]? Texts = null)
{
    public const int Known = 1;
    public const string OpenTexts = "texts";
    public const string Sha256 = "sha256-utf8-lf";
}

/// <summary>An open document on the line: its identity (<see cref="SourceIdentity.Value"/>), and the digest of its text or <see cref="Unknown"/>, where the server lost a change of it.</summary>
internal sealed record PipeText(string File, string Is)
{
    public const string Unknown = "unknown";
}

/// <summary>What the editors' servers say of the texts that they have open.</summary>
/// <param name="Found">Whether somebody watches one of the projects that were asked about.</param>
/// <param name="Texts">The open documents, those of other projects too, each with its digest; null where its text is not known there.</param>
/// <param name="NotKnown">Why it is not known what one of them has; null where each said it.</param>
/// <param name="Late">Whether that one may say it when it is asked again; else it never can.</param>
internal sealed record EditorTexts(bool Found, (SourceIdentity File, string? Digest)[] Texts, string? NotKnown = null, bool Late = false)
{
    /// <summary>Gives the digest by which two sides compare a text: the SHA-256, in lowercase hexadecimal, of its UTF-8 without a byte order mark, each CRLF and each CR alone as
    /// LF, for an editor's text may have another mark and other line ends than its file.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The digest.</returns>
    public static string DigestOf(string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((text is ['\uFEFF', .. var body] ? body : text).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'))));

    /// <summary>Asks whoever watches one of several projects.</summary>
    /// <param name="projects">The projects.</param>
    /// <param name="limit">How long those who are there are waited for, all together. Where nobody is, nothing is waited for.</param>
    /// <param name="time">The clock of the limit.</param>
    /// <param name="stop">Cancels the question.</param>
    /// <returns>What they say.</returns>
    /// <exception cref="OperationCanceledException">The question was cancelled.</exception>
    public static async Task<EditorTexts> Ask(IEnumerable<SourceIdentity> projects, TimeSpan limit, TimeProvider time, CancellationToken stop)
    {
        using var late = new CancellationTokenSource(limit, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(late.Token, stop);
        var (found, never, texts) = (false, default(string), new HashSet<(SourceIdentity File, string? Digest)>());
        try
        {
            foreach (var name in projects.Select(static x => ProjectPipe.NameOf(x)).Distinct())
            {
                // One that ends while it is asked is asked once more: then nobody is there, or the next one.
                var said = await AskOne(name).ConfigureAwait(false) ?? await AskOne(name).ConfigureAwait(false);
                found |= said is not null;
                texts.UnionWith((said?.Texts ?? []).Where(static x => SourceIdentity.TryFromPath(x.File, out _)).Select(static x => (SourceIdentity.FromPath(x.File), x.Is == PipeText.Unknown ? null : x.Is)));
            }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return new(true, [.. texts], "somebody has this project open, but did not say in time what is otherwise there", true); // Only who is there is waited for.
        }

        return new(found, [.. texts], never is null ? null : "an editor of this project could not be asked: " + never);

        // What the holder of a name says, without texts where it never can; null where nobody has the name, or the holder closed before it had said it.
        async Task<PipeLine?> AskOne(string name)
        {
            using var pipe = ProjectPipe.Connect(name, both.Token, out var refused);
            never = refused ?? never;
            if (pipe is null)
            {
                return refused is null ? null : new();
            }

            try
            {
                var lines = PipeReader.Create(pipe);
                await Write(pipe, new(PipeLine.Known, PipeLine.OpenTexts), both.Token).ConfigureAwait(false);
                var said = await Read(lines, both.Token).ConfigureAwait(false);
                said = said is { Form: PipeLine.Known } ? await Read(lines, both.Token).ConfigureAwait(false) : said;
                if (said is null || (said is { Digest: PipeLine.Sha256, Texts: { } open } && Array.TrueForAll(open, static x => x is not null)))
                {
                    return said;
                }
            }
            catch (IOException)
            {
                return null;
            }
            catch (JsonException)
            {
            }

            never = "the two Kimi speak different forms: one of them is newer";
            return new();
        }
    }

    // It may have to wait until the other side reads.
    internal static async Task Write(Stream pipe, PipeLine line, CancellationToken stop)
        => await pipe.WriteAsync((byte[])[.. JsonSerializer.SerializeToUtf8Bytes(line, PipeJsonContext.Default.PipeLine), (byte)'\n'], stop).ConfigureAwait(false);

    // Null where the other side closed before the line's end. A line that never ends is ended by the time alone: at the editors' side by Greeting, at the other by the question's limit.
    internal static async Task<PipeLine?> Read(PipeReader reader, CancellationToken stop)
    {
        while (true)
        {
            var read = await reader.ReadAsync(stop).ConfigureAwait(false);
            if (read.Buffer.PositionOf((byte)'\n') is { } end)
            {
                var line = read.Buffer.Slice(0, end).ToArray();
                reader.AdvanceTo(read.Buffer.GetPosition(1, end));
                return JsonSerializer.Deserialize(line, PipeJsonContext.Default.PipeLine) ?? throw new JsonException();
            }

            if (read.IsCompleted)
            {
                return null;
            }

            reader.AdvanceTo(read.Buffer.Start, read.Buffer.End);
        }
    }
}

/// <summary>The editors' side: it has the names of the projects that its server watches, as far as no other server has them, and answers whoever asks there. The server's queue
/// waits for nothing of it.</summary>
/// <param name="version">The compiler's version.</param>
/// <param name="take">Takes every open document with its text, null where that is not known, all in one turn of the queue.</param>
/// <param name="time">The clock of its limits.</param>
internal sealed class TextsOffer(string version, Func<Task<(SourceIdentity File, string? Text)[]>> take, TimeProvider time) : IAsyncDisposable
{
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(5); // Until it tries again to have a name.
    public static readonly TimeSpan Greeting = TimeSpan.FromSeconds(1); // For a client to say what it wants.
    public static readonly TimeSpan Reading = TimeSpan.FromSeconds(10); // For the queue to come to it and the client to read, together.

    private readonly Dictionary<SourceIdentity, CancellationTokenSource> names = [];
    private readonly List<Task> holders = [];
    private SourceIdentity[] watched = [];

    /// <summary>Takes the names of the projects that are watched from now on, and lets the others go. One thread at a time calls it.</summary>
    /// <param name="projects">The projects, each once; the same array where nothing changed.</param>
    public void Watch(SourceIdentity[] projects)
    {
        if (ReferenceEquals(projects, this.watched))
        {
            return;
        }

        this.watched = projects;
        foreach (var gone in this.names.Keys.Except(projects).ToArray())
        {
            this.names.Remove(gone, out var stop);
            stop!.Cancel();
        }

        this.holders.RemoveAll(static x => x.IsCompleted);
        foreach (var project in projects.Except(this.names.Keys).ToArray())
        {
            var stop = this.names[project] = new();
            this.holders.Add(Task.Run(() => this.Hold(ProjectPipe.NameOf(project), stop.Token), CancellationToken.None));
        }
    }

    /// <summary>Lets every name go; behind it none is left.</summary>
    /// <returns>The end.</returns>
    public async ValueTask DisposeAsync()
    {
        this.Watch([]);
        await Task.WhenAll(this.holders).ConfigureAwait(false);
    }

    private async Task Hold(string name, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await ProjectPipe.Hold(name, x => this.Answer(x, stop), stop).ConfigureAwait(false);
                await Task.Delay(Again, time, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // One client. What it does not say or take in time is not waited for, and how it ends is its own concern.
    private async Task Answer(Stream pipe, CancellationToken stop)
    {
        using var late = new CancellationTokenSource(Greeting, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(late.Token, stop);
        using (pipe)
        {
            try
            {
                var asked = EditorTexts.Read(PipeReader.Create(pipe), both.Token);
                await Task.WhenAll(EditorTexts.Write(pipe, new(PipeLine.Known, Kimi: version), both.Token), asked).ConfigureAwait(false);
                if (await asked.ConfigureAwait(false) is { Form: PipeLine.Known, Want: PipeLine.OpenTexts })
                {
                    late.CancelAfter(Reading);
                    var texts = await take().WaitAsync(both.Token).ConfigureAwait(false);
                    await EditorTexts.Write(pipe, new(Digest: PipeLine.Sha256, Texts: Array.ConvertAll(texts, static x => new PipeText(x.File.Value, x.Text is null ? PipeText.Unknown : EditorTexts.DigestOf(x.Text)))), both.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or JsonException)
            {
            }
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(PipeLine))]
internal sealed partial class PipeJsonContext : JsonSerializerContext
{
}
