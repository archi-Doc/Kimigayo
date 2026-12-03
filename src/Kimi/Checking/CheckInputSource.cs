// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;

namespace Kimi.Checking;

/// <summary>Supplies every file input of a check (SPEC 23.2.1): project and lock files, source files and directory listings.</summary>
/// <remarks>
/// Commands read the disk. The language server supplies open documents in place of their files and records each read.
/// Failures surface as the exceptions the disk would raise, so the command paths report them unchanged.
/// </remarks>
internal abstract class CheckInputSource
{
    /// <summary>Gets the source that reads the disk directly.</summary>
    public static CheckInputSource Disk { get; } = new DiskInputSource();

    /// <summary>Tells whether an exception is a failure to name, list or read a user's input (SPEC 23.2.1; IMPL 20.3.1): an I/O or
    /// access failure, or a path the host cannot name. Its readers apply it only around their own reads of an input, where it reports
    /// the input's failure (the command's Input error, a dependency's project input failure, a graph source's failure carried in its
    /// node, the language server's unestablished input); any other exception there is the compiler's. A missing input is decided by
    /// each reader before it (absence is not a failure).</summary>
    /// <param name="ex">The exception a read raised.</param>
    /// <returns><see langword="true"/> for a read failure.</returns>
    public static bool IsReadFailure(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    /// <summary>Tells whether the inputs hold a file at the path (IMPL 20.3.1: an implicit unit's one source). A file that exists but
    /// cannot be read exists, and its read reports the failure; a directory is no file.</summary>
    /// <param name="path">The full path.</param>
    /// <returns><see langword="true"/> when the inputs hold the file.</returns>
    public abstract bool Exists(string path);

    /// <summary>Reads a whole project or lock file.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>The file bytes.</returns>
    /// <exception cref="IOException">The file is missing or unreadable.</exception>
    /// <exception cref="UnauthorizedAccessException">Access is denied.</exception>
    public abstract byte[] ReadAllBytes(string path);

    /// <summary>Reads a source file.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>The source content.</returns>
    /// <exception cref="IOException">The file is missing or unreadable.</exception>
    /// <exception cref="UnauthorizedAccessException">Access is denied.</exception>
    public abstract SourceContent ReadSource(string path);

    /// <summary>Reads a source for the front end to establish (SPEC 23.2.2): its content, or its read failure kept as data, an I/O or
    /// access failure as <see cref="ReadSource"/> documents (a desynchronized document's included). The path is a full path already
    /// named (a listing's entry or a resolved TestSources entry), so any other exception is the caller's broken contract and
    /// propagates, as a pending input does (SPEC 23.4; DECISIONS R9-M12, R9-M33). Readers: Project's product and TestSources
    /// reads.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>The content or the failure; exactly one is set.</returns>
    public (SourceContent? Content, Exception? Failure) ReadSourceOrFailure(string path)
    {
        try
        {
            return (this.ReadSource(path), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, ex);
        }
    }

    /// <summary>Lists the files of one directory that match a pattern.</summary>
    /// <param name="directory">The full directory path.</param>
    /// <param name="pattern">The file pattern, such as <c>*.kimi</c>.</param>
    /// <returns>Full paths in ordinal order.</returns>
    public abstract string[] GetFiles(string directory, string pattern);

    private sealed class DiskInputSource : CheckInputSource
    {
        public override bool Exists(string path)
            => File.Exists(path);

        public override byte[] ReadAllBytes(string path)
            => File.ReadAllBytes(path);

        public override SourceContent ReadSource(string path)
            => SourceContent.FromBytes(File.ReadAllBytes(path));

        public override string[] GetFiles(string directory, string pattern)
        {
            var files = Directory.GetFiles(directory, pattern, SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
            return files;
        }
    }
}

/// <summary>The content of one source input: disk bytes, or the text of an open document with its file's BOM.</summary>
/// <remarks>Text is kept as text, so an open document is never encoded or decoded unless a byte comparison needs it.</remarks>
internal sealed class SourceContent
{
    // Byte identity only; the tokenizer reports unencodable text, so replacement here never hides it.
    private static readonly UTF8Encoding Utf8 = new(false, false);
    private byte[]? bytes;

    private SourceContent(byte[]? bytes, string? text, bool hasBom)
    {
        this.bytes = bytes;
        this.Text = text;
        this.HasBom = hasBom;
    }

    /// <summary>Gets the document text, or null for disk bytes.</summary>
    public string? Text { get; }

    /// <summary>Gets a value indicating whether the bytes begin, or the file of a document begins, with a UTF-8 BOM.</summary>
    public bool HasBom { get; }

    /// <summary>Creates content from disk bytes.</summary>
    /// <param name="bytes">The file bytes.</param>
    /// <returns>The content.</returns>
    public static SourceContent FromBytes(byte[] bytes)
        => new(bytes, null, bytes.AsSpan().StartsWith("\uFEFF"u8));

    /// <summary>Creates content from the text of an open document.</summary>
    /// <param name="text">The document text.</param>
    /// <param name="hasBom">Whether the document's file begins with a UTF-8 BOM.</param>
    /// <returns>The content.</returns>
    public static SourceContent FromText(string text, bool hasBom)
        => new(null, text, hasBom);

    /// <summary>Gets the compiler bytes: the file bytes, or the BOM followed by the UTF-8 text (SPEC 23.2.1).</summary>
    /// <returns>The bytes, computed once.</returns>
    public byte[] GetBytes()
    {
        if (this.bytes is { } existing)
        {
            return existing;
        }

        var text = this.Text!;
        var prefix = this.HasBom ? 3 : 0;
        var encoded = new byte[prefix + Utf8.GetByteCount(text)];
        if (this.HasBom)
        {
            "\uFEFF"u8.CopyTo(encoded);
        }

        Utf8.GetBytes(text, encoded.AsSpan(prefix));
        return this.bytes = encoded;
    }

    /// <summary>Compares the compiler bytes of two contents without encoding text that can be compared as text.</summary>
    /// <param name="other">The other content.</param>
    /// <returns><see langword="true"/> when both denote the same bytes.</returns>
    public bool SameBytes(SourceContent other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (this.Text is { } text && other.Text is { } otherText)
        {
            return this.HasBom == other.HasBom && string.Equals(text, otherText, StringComparison.Ordinal);
        }

        return this.GetBytes().AsSpan().SequenceEqual(other.GetBytes());
    }

    /// <summary>Creates the source document of this content.</summary>
    /// <param name="path">The document path.</param>
    /// <param name="isTestOnly">Whether the source belongs exclusively to tests.</param>
    /// <returns>The document.</returns>
    /// <exception cref="DecoderFallbackException">The disk bytes are not valid UTF-8.</exception>
    public SourceDocument CreateDocument(string path, bool isTestOnly = false)
    {
        if (this.Text is { } text)
        {
            // The tokenizer reports text that UTF-8 cannot hold, such as a lone surrogate, as InvalidSourceEncoding_Kd.
            return new(path, text, isTestOnly);
        }

        return SourceDocument.FromUtf8(path, this.bytes!, isTestOnly);
    }
}

/// <summary>Signals a read of an open document that is out of sync (SPEC 23.4); the front end reports it as <c>DocumentDesynchronized_Kd</c>.</summary>
internal sealed class DesynchronizedInputException : IOException
{
    /// <summary>The observed failure of a desynchronized document, which is its unestablished identity.</summary>
    public const string Failure = "DocumentDesynchronized: the editor document is out of sync";

    /// <summary>Initializes a new instance of the <see cref="DesynchronizedInputException"/> class.</summary>
    public DesynchronizedInputException()
        : base(Failure)
    {
    }
}

/// <summary>Signals that a check needs an input with an event after its base (SPEC 23.4); the check takes no effect.</summary>
/// <remarks>It is no <see cref="IOException"/>, so a read handler that reports read failures lets it pass through to the state owner.</remarks>
internal sealed class PendingInputException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PendingInputException"/> class.</summary>
    /// <param name="path">The path of the pending input.</param>
    public PendingInputException(string path)
        : base("Pending input: " + path)
    {
    }
}
