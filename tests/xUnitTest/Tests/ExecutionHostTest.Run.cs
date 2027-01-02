// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kimi.Build;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Execution;
using Kimi.Testing;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace XunitTest;

// What the host builds and runs of a prepared program (ExecutionHost.Run, PreparedProgram), and what it leaves behind.
public sealed partial class ExecutionHostTest
{
    private const string Endless = "#Test\nfunc endless()\n    loop => ()\n";
    private const string Probe = "KIMI_TEST_HOST_PROBE";

    // The working folder's length with its end: what the library gives is the system's, whatever a library is made of.
    private const string Length = "group Native\n    #LibraryImport(\"observer\", \"GetCurrentDirectoryW\")\n    public unsafe func length(size: u32, buffer: i64) -> u32\n" +
        "#Test\nfunc here()\n    var length: u32 = 0\n    unsafe => length = Native.length(0, 0)\n    $expect(length == {0})\n#Test\nfunc other() => $expect(true)\n";

    // Where a case's whole record is asked for: on a full machine what is still to be read at its end may wait for a thread longer than the 5 seconds of the default.
    private const string Patient = "Test={RecoveryGrace=\"60s\"}";

    private const string Reader = """
        group Native
            #LibraryImport("observer", "GetCommandLineW")
            public func commandLine() -> raw/u16

            #LibraryImport("kernel32", "GetStdHandle")
            public func handle(which: i32) -> raw/u8

            #LibraryImport("observer", "ReadFile")
            public unsafe func read(handle: raw/u8, data: raw/u8, length: u32, read: raw/u32, overlapped: raw/u8) -> i32

            #LibraryImport("kernel32", "WriteFile")
            public unsafe func write(handle: raw/u8, data: raw/u8, length: u32, written: raw/u32, overlapped: raw/u8) -> i32

            #LibraryImport("observer", "GetCurrentProcess")
            public func current() -> raw/u8

            #LibraryImport("observer", "TerminateProcess")
            public func end(process: raw/u8, code: u32) -> i32

        public func main()
            let data = Raw.allocate<u8>(4096)
            let count = Raw.allocate<u32>(1)
            unsafe
                let line = Native.commandLine()
                var i: isize = 0
                while line[i] != 0
                    Console.writeLine("\(line[i])")
                    i += 1
                i = 0
                while i < 4096
                    Raw.initialize(data + i, 0)
                    i += 1
                Raw.initialize(count, 0)
                Console.writeLine("input:")
                while Native.read(Native.handle(-10), data, 4096, count, null) != 0 and *count != 0
                    _ = Native.write(Native.handle(-11), data, *count, count, null)
            _ = Native.end(Native.current(), 3)

        """;

    private static readonly string Supply = $"Targets={{\"{Target}\"}} NativeLibraries={{\"{Target}\"={{observer={{Kind=\"import\" Input=\"native/observer.lib\"}}}}}} {Patient}";

    // A test that passes, one that fails and one that aborts end as `kimi test` says, each told once as it ends; the output of each is kept, and nothing is
    // written into the project's folder. A run that the host itself cannot make, or whose reader throws, is an end too.
    [Fact]
    public async Task TheCasesEndAsUnderKimiTest()
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var session = this.Open("#Test\nfunc a_passes()\n    Console.writeLine(\"heard\")\n    $expect(true)\n#Test\nfunc b_fails() => $expect(1 + 1 == 3, message: \"no\")\n#Test\nfunc c_aborts() => $abort(\"ended\")\n", $"Targets={{\"{Target}\"}} {Patient}");
        var before = this.Files();
        using var host = new ExecutionHost(this.Root);
        var program = session.PrepareRun(session.Take(), Target, false, TestCall.All, host, TestContext.Current.CancellationToken).Preparation.Program!;
        var (phases, told) = (new List<RunPhase>(), new ConcurrentQueue<TestOutcome>());
        var result = await host.Run(program, TestCall.All, Began, NoProgram, told.Enqueue, TestContext.Current.CancellationToken);
        Assert.Equal((RunEnd.Ran, null, null), (result.End, result.Text, result.Fault));
        Assert.Equal([RunPhase.Building, RunPhase.Running], phases);
        Assert.Equal(result.Cases.ToHashSet(), told.ToHashSet());
        Assert.Equal("heard\n", File.ReadAllText(result.Cases[0].Stdout!));
        Assert.Equal(result.Folder, Path.GetDirectoryName(result.Cases[0].Stdout));
        Assert.Equal((ArtifactFiles.Hash(program.Paths.Ir), "O0", true), (result.Built!.IrSha256, result.Built.Optimization, result.Built.Libraries.Length > 0));
        Assert.Equal(before, this.Files());

        using (var command = Process.Start(new ProcessStartInfo(NativeToolchain.CompilerPath, ["test", this.ProjectFile(), "--Format", "json"]) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!)
        {
            var said = JsonNode.Parse(await command.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken))!["cases"]!.AsArray();
            JsonNode[] own = [.. result.Cases.Select(static x =>
            {
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    x.Write(writer);
                }

                return JsonNode.Parse(stream.ToArray())!;
            })];
            Assert.Equal(said.Select(static x => End(x!)), own.Select(End)); // First, since it says why the rest differs.
            Assert.Equal(said.Select(static x => Facts(x!)), own.Select(Facts));
        }

        var thrown = new InvalidOperationException("The reader failed.");
        Assert.Equal((RunEnd.Failed, thrown), ((result = await host.Run(program, TestCall.All, _ => throw thrown, NoProgram, static _ => { }, TestContext.Current.CancellationToken)).End, result.Fault));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(program.Folder)!, "r2"), string.Empty);
        result = await host.Run(program, TestCall.All, static _ => { }, NoProgram, static _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((RunEnd.Failed, null, "notStarted"), (result.End, result.Fault, result.Cases[0].Termination));
        Assert.Contains("r2", result.Text, StringComparison.Ordinal);

        // The executable is held before the first case starts.
        void Began(RunPhase phase)
        {
            phases.Add(phase);
            if (phase == RunPhase.Running)
            {
                Assert.Throws<IOException>(() => File.Delete(Directory.GetFiles(program.Folder, "*.exe").Single(static x => Path.GetFileNameWithoutExtension(x).Length == 64)));
            }
        }

        static string End(JsonNode outcome) => $"{outcome["termination"]} {outcome["managementErrors"]!.ToJsonString()}";

        // All but the times, and the places of the logs, which the command drops for a passing case.
        static string Facts(JsonNode outcome)
        {
            foreach (var name in new[] { "durationMicroseconds", "stdout", "stderr" })
            {
                outcome.AsObject().Remove(name);
            }

            return outcome.ToJsonString();
        }
    }

    // A second run builds only where the executable or a library that the program supplies is not what the last successful build recorded; a build that failed
    // since then is none, though its record names the new library and the old executable lies there. The compiler says what it misses, in the letters of
    // the system's code page.
    [Fact]
    public async Task AgainBuildsOnlyWhatHasChanged()
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        const string App = "\u6CE8\u6587"; // An order, in Japanese letters.
        var session = this.Open(string.Format(null, Length, Path.Combine(this.directory, App).Length + 1), Supply, App);
        var (without, library) = (await this.Library(App, "GetCurrentProcessId"), await this.Library(App, "GetCurrentDirectoryW"));
        var (path, missing) = (Path.Combine(this.directory, App, "native", "observer.lib"), PreparedProgram.ConsoleEncoding.GetString(PreparedProgram.ConsoleEncoding.GetBytes(App)));
        using var host = new ExecutionHost(this.Root);
        var program = session.PrepareRun(session.Take(), Target, false, TestCall.All, host, TestContext.Current.CancellationToken).Preparation.Program!;
        var built = string.Empty;
        string Executable() => Path.Combine(program.Folder, built + ".exe");
        Assert.True(program.IsWhole);
        (string What, Action Change, string? Filter, bool Builds, string? Missing)[] steps =
        [
            ("the first run", static () => { }, null, true, null),
            ("again", static () => { }, null, false, null),
            ("only one test", static () => { }, "other", false, null),
            ("the library is written anew with the same content", () => File.WriteAllBytes(path, library), null, false, null),
            ("it has no such import any more", () => File.WriteAllBytes(path, without), null, true, "GetCurrentDirectoryW"),
            ("again", static () => { }, "other", true, "GetCurrentDirectoryW"),
            ("it is as before", () => File.WriteAllBytes(path, library), null, true, null),
            ("it is gone", () => File.Delete(path), null, true, missing),
            ("it is there again", () => File.WriteAllBytes(path, library), null, true, null),
            ("the executable is another", () => ArtifactFiles.Replace(this.Write("another"), Executable()), null, true, null),
            ("the executable is gone", () => ArtifactFiles.Replace(Executable(), this.Write("gone")), null, true, null),
        ];
        foreach (var (what, change, filter, builds, misses) in steps)
        {
            change();
            var phases = new List<RunPhase>();
            var result = await host.Run(program, new TestCall(new(null, filter)), phases.Add, NoProgram, static _ => { }, TestContext.Current.CancellationToken);
            Assert.Equal((what, misses is null ? RunEnd.Ran : RunEnd.NotBuilt, builds), (what, result.End, phases.Contains(RunPhase.Building)));
            Assert.Equal(misses is null, phases.Contains(RunPhase.Running));
            Assert.Equal(filter is null ? ["here", "other"] : ["other"], result.Cases.Select(static x => x.Test.Name));
            Assert.All(result.Cases, x => Assert.Equal((misses is null ? "normal" : "notStarted", 0), (x.Termination, x.ExitCode)));
            Assert.Contains(misses ?? string.Empty, result.Text ?? string.Empty, StringComparison.Ordinal);
            if (result.Built is { } now)
            {
                Assert.Equal(now.Sha256, ArtifactFiles.Hash(Path.Combine(program.Folder, now.Sha256 + ".exe")));
                built = now.Sha256;
            }
        }

        // No case is no run, and nothing is built for it.
        File.WriteAllBytes(path, without);
        var none = await host.Run(program, new TestCall(new(null, "nobody")), static x => Assert.Fail(x.ToString()), NoProgram, static _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((RunEnd.NoneChosen, 0), (none.End, none.Cases.Length));

        // A program of which a part is gone is prepared again; what a build leaves, its record too, is made by the next one.
        foreach (var (part, needed) in new[] { (program.Paths.Ir, true), (program.Paths.Manifest, true), (program.Paths.Record, false) })
        {
            File.Move(part, part + ".away");
            Assert.Equal(!needed, program.IsWhole);
            File.Move(part + ".away", part);
        }
    }

    // The program of the Product unit: built alone it has its file and starts nothing; then it is started as it is, in the project's folder, and its end is told as it is, with what it
    // wrote. An Abort ends with 1. One that does not end is ended at its limit or by a stop, and what it wrote last is there. Nothing is written into the project's folder.
    [Theory]
    [InlineData("hello", "Console.writeLine(\"りんご 120\")\n", "Ran Exited 0", "りんご 120\n", "")]
    [InlineData("an Abort", "Console.writeLine(\"before\")\n$abort(\"ended\")\n", "Ran Exited 1", "before\n", "main.kimi:2:1: abort KIMI_E_ABORT: ended\n")]
    [InlineData("its limit", "loop\n    Console.writeLine(\"tick\")\n", "Ran Limit ", "", "")]
    [InlineData("a stop", "Console.writeLine(\"tick 1\")\nloop => ()\n", "Stopped Cancelled ", "tick 1\n", "")]
    public async Task AProgramEndsAsItEnds(string what, string source, string end, string stdout, string stderr)
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var session = this.Open(source, kind: "Application");
        var before = this.Files();
        using var host = new ExecutionHost(this.Root);
        using var stop = new CancellationTokenSource();
        var (preparation, check) = session.PrepareRun(session.Take(), Target, false, new BuildCall(), host, TestContext.Current.CancellationToken);
        Assert.Equal((null, "Product"), (preparation.Catalog, check!.Document.Units[0].Unit.Mode.ToString()));
        var phases = new List<RunPhase>();
        var built = await host.Run(preparation.Program!, new BuildCall(), phases.Add, NoProgram, static _ => { }, stop.Token);
        var (file, bytes) = built.Executable!.Value;
        Assert.Equal((RunEnd.Built, built.Built!.Sha256, bytes, null), (built.End, ArtifactFiles.Hash(file), new FileInfo(file).Length, built.Folder));

        RanProgram? ran = null;
        var result = await host.Run(preparation.Program!, new ProgramCall(what == "its limit" ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(10), "unread\0", new string('x', 200_000)), phases.Add, Started, static _ => { }, stop.Token);
        Assert.Equal([RunPhase.Building, RunPhase.Running], phases);
        Assert.Equal((ran, end, built.Built.Sha256, file), (result.Program, $"{result.End} {ran!.End!.End} {ran.End.ExitCode}", result.Built!.Sha256, ran.Executable));
        Assert.Equal((true, null), (ran.End.Recovered, ran.End.Failure));
        Assert.Equal((stderr, stderr), (Text(ran.Stderr), File.ReadAllText(ran.Stderr.File)));
        var written = File.ReadAllText(ran.Stdout.File);
        Assert.Equal((Path.Combine(result.Folder!, "stdout"), what == "its limit" ? written : stdout), (ran.Stdout.File, written)); // How much it wrote by then nobody knows.
        Assert.EndsWith(Text(ran.Stdout), written, StringComparison.Ordinal);
        if (what == "hello")
        {
            // Whatever goes wrong behind its start, it was started, and nobody takes it for one that was not.
            var thrown = new InvalidOperationException("The reader failed.");
            result = await host.Run(preparation.Program!, new ProgramCall(TimeSpan.FromMinutes(10)), phases.Add, _ => throw thrown, static _ => { }, stop.Token);
            Assert.Equal((RunEnd.Ran, ChildEnd.ReadFailed, thrown, null), (result.End, result.Program!.End!.End, result.Program.End.Failure, result.Fault));
        }

        Assert.Equal(before, this.Files());

        void Started(RanProgram x)
        {
            ran = x;
            if (what == "a stop")
            {
                _ = Task.Run(() =>
                {
                    SpinWait.SpinUntil(() => x.Stdout.Read().Bytes != 0 || x.End is not null);
                    stop.Cancel();
                });
            }
        }

        static string Text(StreamTail stream) => Encoding.UTF8.GetString(stream.Read().End);
    }

    // A program has what it was given: each argument as it stands, and its input as a file, to the last byte and then its end; without one it meets the end at once. It reads both through the system's
    // own library, for Kimi's has nothing for it yet, and ends with a code of its own.
    [Theory]
    [InlineData("1\r\nりんご😀")]
    [InlineData(null)]
    public async Task AProgramReadsWhatItIsGiven(string? input)
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        await this.Library("App", "GetCommandLineW\n    ReadFile\n    GetCurrentProcess\n    TerminateProcess");
        var session = this.Open(Reader, Supply, kind: "Application");
        using var host = new ExecutionHost(this.Root);
        string[] arguments = ["--rows", "りんご😀", "a \"b\" \\", string.Empty];
        var call = new ProgramCall(TimeSpan.FromMinutes(10), string.Concat(arguments.Select(static x => x + '\0')), input);
        var (preparation, _) = session.PrepareRun(session.Take(), Target, false, call, host, TestContext.Current.CancellationToken);
        var result = await host.Run(preparation.Program!, call, static _ => { }, static _ => { }, static _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((RunEnd.Ran, ChildEnd.Exited, 3U, string.Empty), (result.End, result.Program!.End!.End, result.Program.End.ExitCode, File.ReadAllText(result.Program.Stderr.File)));
        File.Delete(Path.Combine(result.Folder!, "stdin")); // Nobody holds it any more, so the folder can go; where nothing was given there is none.
        var parts = File.ReadAllText(result.Program.Stdout.File).Split("\ninput:\n");
        var line = string.Concat(parts[0].Split('\n').Select(static x => (char)int.Parse(x, CultureInfo.InvariantCulture)));
        var words = CommandLineToArgvW(line, out var count);
        Assert.Equal([result.Program.Executable, .. arguments], Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(words, i * nint.Size))));
        Assert.Equal(input ?? string.Empty, parts[1]);
    }

    // A target that this machine does not run is built all the same; a Library has no program, and neither has a target for which the compiler makes none. All of it is said before a check.
    [Theory]
    [InlineData("Application", "x86_64-unknown-linux-musl", "Ready", "NoHost")]
    [InlineData("Library", "x86_64-pc-windows-msvc", "NoProgram", "NoProgram")]
    [InlineData("Application", "aarch64-pc-windows-msvc", "NoTarget", "NoTarget")]
    [InlineData("Application", "another", "Rejected", "Rejected")]
    [InlineData("Application", "x86_64-pc-windows-msvc", "Ready", "Ready")]
    public async Task WhatHasNoProgramIsSaidBeforeACheck(string kind, string target, string build, string run)
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var session = this.Open("Console.writeLine(\"here\")\n", $"Targets={{\"{(target == "another" ? Target : target)}\"}}", kind: kind);
        using var host = new ExecutionHost(this.Root);
        var (state, call) = (session.Take(), new ProgramCall(TimeSpan.FromMinutes(1)));
        Assert.Equal(run, Prepare(session, state, target, call, host).Preparation.End.ToString()); // That a target is not the project's, the check says.
        var (preparation, check) = Prepare(session, state, target, new BuildCall(), host);
        Assert.Equal((build, build is "Ready" or "Rejected"), (preparation.End.ToString(), check is not null));
        if (preparation.Program is { } program)
        {
            var built = await host.Run(program, new BuildCall(), static _ => { }, NoProgram, static _ => { }, TestContext.Current.CancellationToken);
            Assert.Equal((RunEnd.Built, target == Target ? "MZ" : "\u007fE"), (built.End, Encoding.Latin1.GetString(File.ReadAllBytes(built.Executable!.Value.Path)[..2])));
        }
    }

    // The end of a stream is what was written last, in whatever pieces it came and however much went before it.
    [Fact]
    public void TheEndOfAStreamIsItsEnd()
    {
        var (random, all) = (new Random(7), new List<byte>());
        var stream = new StreamTail("x");
        for (var i = 0; i < 300; i++)
        {
            var piece = new byte[random.Next(i % 50 == 49 ? 70_000 : 900)];
            random.NextBytes(piece);
            stream.Take(piece);
            all.AddRange(piece);
            var (bytes, end) = stream.Read();
            Assert.Equal((all.Count, Math.Min(all.Count, StreamTail.Maximum)), (bytes, end.Length));
            Assert.True(end.AsSpan().SequenceEqual(all.ToArray().AsSpan()[^end.Length..]));
        }
    }

    // One content in two folders: each has its own result, since each case runs in its own project's folder.
    [Fact]
    public async Task EachProjectRunsInItsOwnFolder()
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        using var host = new ExecutionHost(this.Root);
        var source = string.Format(null, Length, Path.Combine(this.directory, "One").Length + 1);
        foreach (var (name, failures) in new[] { ("One", 0UL), ("Another", 1UL) })
        {
            var session = this.Open(source, Supply, name);
            await this.Library(name, "GetCurrentDirectoryW");
            var program = session.PrepareRun(session.Take(), Target, false, new TestCall(new(null, "here")), host, TestContext.Current.CancellationToken).Preparation.Program!;
            var result = await host.Run(program, new TestCall(new(null, "here")), static _ => { }, NoProgram, static _ => { }, TestContext.Current.CancellationToken);
            Assert.Equal((name, RunEnd.Ran, failures), (name, result.End, Assert.Single(result.Cases).FailureCount));
        }
    }

    // Of what the compiler writes the beginning is kept, and the rest is counted.
    [Fact]
    public async Task ALongTextIsKeptToItsBound()
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var symbol = new string('x', 20000);
        var session = this.Open(Length.Replace("GetCurrentDirectoryW", symbol, StringComparison.Ordinal).Replace("{0}", "1", StringComparison.Ordinal), Supply);
        await this.Library("App", "GetCurrentDirectoryW");
        using var host = new ExecutionHost(this.Root);
        var program = session.PrepareRun(session.Take(), Target, false, TestCall.All, host, TestContext.Current.CancellationToken).Preparation.Program!;
        var result = await host.Run(program, TestCall.All, static _ => { }, NoProgram, static _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((RunEnd.NotBuilt, PreparedProgram.KeptText), (result.End, result.Text!.Length));
        Assert.InRange(result.Omitted, (2 * symbol.Length) - PreparedProgram.KeptText, 2 * symbol.Length);
    }

    // Stopped, or the server's process ended from outside, while the program lies there, is built or runs: no process is left, and no folder behind the next
    // server. Building stands still while the test holds the build's lock; a compiler that is ended is a program that was not built, and its exit code says so.
    [Theory]
    [InlineData("prepared", "end", null)]
    [InlineData("building", "end", null)]
    [InlineData("running", "end", null)]
    [InlineData("building", "stop", "Stopped cancelled ")]
    [InlineData("running", "stop", "Stopped cancelled ")]
    [InlineData("building", "crash", "NotBuilt notStarted The compiler ended with exit code 4294967295.")]
    public async Task NothingIsLeftWhereItEnds(string phase, string how, string? said)
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        this.Open(Endless, $"Targets={{\"{Target}\"}} Test={{Timeout=\"10m\"}}");
        var start = new ProcessStartInfo(Path.ChangeExtension(typeof(ExecutionHostTest).Assembly.Location, ".exe")) { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true };
        start.Environment[Probe] = this.directory;
        using var server = Process.Start(start)!;
        try
        {
            var folder = await Line();
            Process[] children = [];
            using (phase == "building" ? new FileStream(Path.Combine(folder!, "tests.link.build.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None) : null)
            {
                if (phase != "prepared")
                {
                    await server.StandardInput.WriteLineAsync("run");
                    Assert.True(SpinWait.SpinUntil(() => (children = Children()).Length != 0, TimeSpan.FromMinutes(2)), "No child began.");

                    // One that ends while it is still being made was never started.
                    Assert.True(SpinWait.SpinUntil(() => children.All(static x => x.TotalProcessorTime > TimeSpan.FromMilliseconds(50)), TimeSpan.FromMinutes(1)), "The child does not run.");
                }

                switch (how)
                {
                    case "end":
                        server.Kill();
                        break;
                    case "stop":
                        await server.StandardInput.WriteLineAsync("stop");
                        break;
                    default:
                        Assert.Single(children).Kill();
                        break;
                }

                Assert.Equal(said, await Line());
                await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken);
                Assert.All(children, static x => Assert.True(x.WaitForExit(TimeSpan.FromMinutes(1))));
                Assert.Empty(Children());
            }

            // The image of a process that has just ended may be held for a moment.
            Assert.True(
                SpinWait.SpinUntil(
                    () =>
                    {
                        new ServerFolder(this.Root).Dispose();
                        return Directory.GetDirectories(this.Root).Length == 0;
                    },
                    TimeSpan.FromMinutes(1)),
                string.Join(' ', Directory.GetFileSystemEntries(this.Root, "*", SearchOption.AllDirectories)));

            Task<string?> Line() => server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken);

            // The server's children: the compiler while it builds, and then the program, whose name is its hash.
            Process[] Children()
            {
                var names = phase == "building" ? ["Kimi"] : Directory.Exists(folder) ? Directory.GetFiles(folder, "*.exe").Select(Path.GetFileNameWithoutExtension).Where(static x => x!.Length == 64) : [];
                return [.. names.SelectMany(Process.GetProcessesByName).Where(x => IsChild(x, server))];
            }
        }
        finally
        {
            if (!server.HasExited)
            {
                server.Kill();
                server.WaitForExit(TimeSpan.FromMinutes(1));
            }
        }
    }

    // A server of this test's own: it prepares the project of the folder that the variable names, and tells the program's folder; runs it at the first line, and
    // stops the run at the second. No other thread may enter this assembly before its initializer has ended, so what the host calls is the system's.
    [ModuleInitializer]
    internal static void Server()
    {
        if (Environment.GetEnvironmentVariable(Probe) is not { } directory)
        {
            return;
        }

        using (var host = new ExecutionHost(Path.Combine(directory, "root")))
        using (var stop = new CancellationTokenSource())
        {
            var session = new Session(Kimi.Checking.SourceIdentity.FromPath(Path.Combine(directory, "App", "App.kimiproj")));
            var program = session.PrepareRun(session.Take(), TargetProfile.Windows.Target, false, TestCall.All, host, CancellationToken.None).Preparation.Program!;
            Console.WriteLine(program.Folder);
            Console.ReadLine();
            var run = host.Run(program, TestCall.All, new List<RunPhase>().Add, NoProgram, new List<TestOutcome>().Add, stop.Token);
            if (Task.WaitAny(run, Task.Run(Console.ReadLine)) == 1)
            {
                stop.Cancel();
            }

            var result = run.GetAwaiter().GetResult();
            Console.WriteLine($"{result.End} {result.Cases[0].Termination} {result.Text}");
        }

        Environment.Exit(0);
    }

    // As a request does it: what the host refuses is asked first.
    private static (Preparation Preparation, SnapshotCheck? Check) Prepare(Session session, Snapshot state, string target, RunCall call, ExecutionHost host)
        => session.Refusal(state, target, call) is { } refusal ? (new(refusal), null) : session.PrepareRun(state, target, false, call, host, TestContext.Current.CancellationToken);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CommandLineToArgvW(string line, out int count); // The list stays with the test.

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(SafeProcessHandle process, int kind, [Out] nint[] facts, int size, out int length);

    // By its parent and its start, since an id is used again; a process that ends meanwhile, or is another user's, is none.
    private static bool IsChild(Process process, Process parent)
    {
        var facts = new nint[6]; // PROCESS_BASIC_INFORMATION, whose last member is the parent's id.
        try
        {
            return NtQueryInformationProcess(process.SafeHandle, 0, facts, facts.Length * nint.Size, out _) == 0 && facts[5] == parent.Id && process.StartTime >= parent.StartTime;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    // The project's native/observer.lib: an import library of the system's own functions.
    private async Task<byte[]> Library(string name, string function)
    {
        var native = Directory.CreateDirectory(Path.Combine(this.directory, name, "native")).FullName;
        File.WriteAllText(Path.Combine(native, "observer.def"), $"LIBRARY KERNEL32.dll\nEXPORTS\n    {function}\n");
        Assert.Equal(string.Empty, await TataraExecutorTest.Tool("llvm-lib", native, "/machine:x64", "/def:observer.def", "/out:observer.lib"));
        return File.ReadAllBytes(Path.Combine(native, "observer.lib"));
    }

    // A file beside the projects.
    private string Write(string name)
    {
        var path = Path.Combine(this.directory, name);
        File.WriteAllText(path, name);
        return path;
    }
}
