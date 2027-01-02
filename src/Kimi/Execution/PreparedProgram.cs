// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns a prepared program: a folder with the IR, the link manifest and what its build leaves there, and, of a Test unit's, what its cases run with. Plain data.
// Input: the pair that ExecutionHost.Prepare published. Output: the executable, held, with what its build record names; or the compiler's text.
// Invariants: each file is named from the folder. An executable stands for the program where the build record says `linked` and names the hash of the
// very file that is held, and each library that the program supplies still has the recorded hash; else it is built. The record alone is not enough:
// a build that fails writes the new libraries' hashes into it first. What is handed out is open for reading alone until its taker lets it go.
// Every build is a child of this compiler's own file (settled design 8.6): it can be stopped, and what ends it ends nothing else.
// Must not: start the program, or say what a missing file means (the compiler does, in its text).

using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Kimi.Build;
using Kimi.Testing;

#pragma warning disable SA1402 // A program and what was built of it are one vocabulary.

namespace Kimi.Execution;

/// <summary>What the record of a successful build names.</summary>
/// <param name="Sha256">The executable's hash.</param>
/// <param name="At">When it was built, in UTC.</param>
/// <param name="IrSha256">The IR's hash.</param>
/// <param name="Optimization">The optimization.</param>
/// <param name="Tatara">The identity of the native part that compiled and linked it.</param>
/// <param name="Libraries">Each library's name and hash, the compiler's own among them.</param>
internal sealed record BuiltProgram(string Sha256, DateTime At, string IrSha256, string Optimization, string Tatara, (string Name, string Sha256)[] Libraries);

/// <summary>What the program of a Test unit has besides.</summary>
/// <param name="Catalog">Its cases.</param>
/// <param name="Settings">The project's <c>Test</c> settings.</param>
internal sealed record PreparedTests(TestCatalog Catalog, TestSettings Settings);

/// <summary>A program that can be run.</summary>
/// <param name="Paths">Its files.</param>
/// <param name="Directory">The project's directory, in which it runs, as a full path.</param>
/// <param name="Tests">Its cases; null for the Product unit's, which has none.</param>
internal sealed record PreparedProgram(ArtifactPaths Paths, string Directory, PreparedTests? Tests)
{
    /// <summary>How many characters of the compiler's text are kept.</summary>
    internal const int KeptText = 16384;

    /// <summary>Gets the folder that holds everything of the program.</summary>
    internal string Folder => Path.GetDirectoryName(this.Paths.Ir)!;

    /// <summary>Gets a value indicating whether what it is built from is still there; else it is prepared again.</summary>
    internal bool IsWhole => File.Exists(this.Paths.Ir) && File.Exists(this.Paths.Manifest);

    /// <summary>Gets the encoding in which a process writes where it has a hidden console of its own: the system's OEM code page.</summary>
    internal static Encoding ConsoleEncoding
    {
        get
        {
            var page = (int)GetOEMCP();
            return CodePagesEncodingProvider.Instance.GetEncoding(page) ?? Encoding.GetEncoding(page); // The provider has none of the built-in ones, UTF-8 among them.
        }
    }

    /// <summary>Holds the executable that stands for the program.</summary>
    /// <returns>The executable, named by its hash, and what was built; or null where it has to be built.</returns>
    internal (FileStream Executable, BuiltProgram Built)? Standing()
    {
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(this.Paths.Manifest));
            return this.Recorded() is { } built && LinkManifest.Items(manifest.RootElement, "libraries").All(x => this.IsAsBuilt(x, built)) &&
                NativeToolchain.HoldStaged(this.Folder, built.Sha256, this.Paths.ExecutableExtension, out _) is { } executable ? (executable, built) : null;
        }
        catch (Exception ex) when (NativeToolchain.IsToolchainFailure(ex))
        {
            return null; // What cannot be read does not stand, and the compiler says what is missing.
        }
    }

    /// <summary>Builds the program in a child, which has ended with all that it started when this returns or throws.</summary>
    /// <param name="stop">Ends the child.</param>
    /// <returns>Its exit code, the first <see cref="KeptText"/> characters that it wrote, and how many followed.</returns>
    internal async Task<(uint ExitCode, string Text, long Omitted)> Build(CancellationToken stop)
    {
        var text = new StringBuilder();
        var omitted = 0L;
        using var child = new JobProcess(NativeToolchain.CompilerPath, ["build", "--Manifest", this.Paths.Manifest], this.Folder, null, sharesInput: false);
        var written = Task.WhenAll(Keep(child.Stdout), Keep(child.Stderr));
        await child.Exited.WaitAsync(stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        child.Kill(); // It too, where it was stopped.
        await child.Exited;
        await written;
        stop.ThrowIfCancellationRequested();
        return (child.ExitCode, text.ToString(), omitted);

        async Task Keep(Stream stream)
        {
            using var reader = new StreamReader(stream, ConsoleEncoding);
            var buffer = new char[4096];
            int read;
            while ((read = await reader.ReadAsync(buffer, CancellationToken.None)) != 0)
            {
                lock (text)
                {
                    var kept = Math.Min(read, KeptText - text.Length);
                    text.Append(buffer, 0, kept);
                    omitted += read - kept;
                }
            }
        }
    }

    /// <summary>Names the executable that a child has just built by its hash, and holds it.</summary>
    /// <returns>The executable and what was built; or null where the record does not name it.</returns>
    internal (FileStream Executable, BuiltProgram Built)? TakeBuilt()
    {
        if (this.Recorded() is not { } built)
        {
            return null;
        }

        // The copy is what a build makes of each library: named by its bytes, and held before anybody reads the name.
        using var output = File.OpenRead(this.Paths.Executable);
        var executable = NativeToolchain.StageInput(output, this.Folder, this.Paths.ExecutableExtension, out var hash);
        if (hash == built.Sha256)
        {
            return (executable, built);
        }

        executable.Dispose();
        return null;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    // What the record names where it says that the build succeeded.
    private BuiltProgram? Recorded()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(this.Paths.Record));
        var record = document.RootElement;
        return ArtifactFiles.States(record, ("status", "linked")) && ArtifactFiles.Member(record, "libraries") is { ValueKind: JsonValueKind.Array } libraries
            ? new(
                Text(record, "executableSha256"),
                File.GetLastWriteTimeUtc(this.Paths.Record),
                Text(record, "irSha256"),
                Text(record, "optimization"),
                Text(ArtifactFiles.Member(ArtifactFiles.Member(record, "tools"), "tatara"), "build"),
                [.. libraries.EnumerateArray().Select(static x => (Text(x, "name"), Text(x, "sha256")))])
            : null;

        static string Text(JsonElement element, string name) => ArtifactFiles.Text(ArtifactFiles.Member(element, name)) ?? string.Empty;
    }

    // Whether a library of the manifest has the recorded hash, where the program supplies it: the compiler's own have no input.
    private bool IsAsBuilt(JsonElement library, BuiltProgram built)
        => LinkManifest.OptionalText(library, "libraries.input") is not { } input ||
            built.Libraries.Contains((LinkManifest.Text(library, "libraries.name"), ArtifactFiles.Hash(ArtifactFiles.ResolvePath(input, this.Folder))));
}
