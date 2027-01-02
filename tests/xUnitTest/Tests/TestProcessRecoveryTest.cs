// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Kimi;
using Kimi.Build;
using Kimi.Execution;
using Kimi.Testing;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace XunitTest;

public class TestProcessRecoveryTest
{
    private static string Executable => Path.ChangeExtension(typeof(TestProcessRecoveryTest).Assembly.Location, ".exe");

    [Theory]
    [InlineData("exit", 0, "normal", 3)]
    [InlineData("exit", 3000, "normal", 3)]
    [InlineData("sleep", 0, "timeout", 1)]
    [InlineData("cancel", 3000, "cancelled", 130)]
    [InlineData("descendant", 0, "normal", 3)]
    [InlineData("frame", 0, "runnerError", 3)] // A malformed result frame ends the running case before its deadline (PLAN G1243).
    public async Task RecoversManagedProcessesAndRejectsMissingCompletion(string mode, int delayMilliseconds, string termination, int exitCode)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        var root = Path.Combine(Path.GetTempPath(), "kimi-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var compilation = TestExecutionAnalysisTest.Analyze("#Test\nfunc sample() => ()");
            compilation.Tests.Discover(compilation);
            var outcome = new TestOutcome(compilation.Tests.Cases[0], compilation.Tests);
            await RunProbe(mode, delayMilliseconds, root, outcome, new() { Timeout = mode == "sleep" ? "2s" : "30s", RecoveryGrace = "30s" });
            Assert.True(outcome.Started);
            Assert.False(outcome.Completed);
            Assert.Equal(termination, outcome.Termination);
            Assert.Equal(exitCode, outcome.ExitCode);
            Assert.DoesNotContain(outcome.Errors, x => x.Contains("recovery", StringComparison.OrdinalIgnoreCase));
            if (mode is not ("sleep" or "frame"))
            {
                var temporary = File.ReadAllText(outcome.Stdout!).Trim();
                Assert.StartsWith(root, temporary, StringComparison.OrdinalIgnoreCase);
                Assert.False(Directory.Exists(temporary));
            }

            if (mode == "descendant")
            {
                // The job ended the descendant: its id names it no more (reaped, or reused), or it has exited.
                Assert.True(TryIdentify(File.ReadAllText(outcome.Stderr!).Trim(), out var child));
                using (child)
                {
                    Assert.True(child is null || child.HasExited);
                }
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // IMPL 20.6.3: a case that Aborts is told as aborted, also where its process ends with 0 before the record is read, as when another of its threads ends it (PLAN G4359). The budget's
    // lock holds the reader at the failure before the Abort's record until the worker has ended the job, and the descendant with it, which it does behind its look at the exit.
    // Fail-before: `normal`, without a completion record.
    [Fact]
    public async Task AnAbortsRecordGoesBeforeAnExitWithZero()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        var root = Path.Combine(Path.GetTempPath(), "kimi-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var outcome = TestProtocolTest.Create();
            using var frames = new MemoryStream();
            TestProtocolTest.Frame(frames, 0, payload: outcome.Catalog.ArtifactId);
            TestProtocolTest.Frame(frames, 1, payload: outcome.Test.CaseId);
            TestProtocolTest.Frame(frames, 2, 1, 0, 1);
            TestProtocolTest.Frame(frames, 5, count: 1, payload: "Shop.kimi:6:16");
            var settings = new TestSettings { Timeout = "10m", RecoveryGrace = "30s", Environment = { ["KIMI_TEST_PROCESS_FRAMES"] = Convert.ToHexString(frames.ToArray()) } };
            using var ready = Probe(root, "abort", out _);
            var budget = new TestBudget(new());
            Task run;
            lock (budget)
            {
                run = Task.Run(() => RunProbe("abort", 0, root, outcome, settings, budget), TestContext.Current.CancellationToken);
                Assert.True(ready.WaitOne(TimeSpan.FromSeconds(30)), "The child did not become ready.");
                Assert.True(TryIdentify(File.ReadAllText(Path.Combine(root, "descendant")), out var descendant));
                using (descendant)
                {
                    Assert.True(descendant is null || descendant.WaitForExit(TimeSpan.FromSeconds(30)), "The job was not ended.");
                }
            }

            await run;
            Assert.Equal(("abort", 0U, 1), (outcome.Termination, outcome.NativeExitCode, outcome.ExitCode));
            Assert.Equal(("Shop.kimi", 6, 16), outcome.TerminationLocation);
            Assert.Empty(outcome.Errors);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // The runner's own failures around a case's process (IMPL 20.6.3): a program or a folder that is not there starts nothing, an output that no file takes ends the case, and one that is stopped
    // before it starts has its process all the same and says that it was stopped. Nothing of the case's temporary directory stays.
    [Theory]
    [InlineData("no program", "notStarted", 3, "Cannot start absent.exe: CreateProcessW failed: ")]
    [InlineData("no folder", "notStarted", 3, "Cannot start xUnitTest.exe: CreateProcessW failed: ")]
    [InlineData("no file", "runnerError", 3, "The file '", "The child did not establish its assigned test identity.")]
    [InlineData("stopped", "cancelled", 130)]
    public async Task TheRunnersFailuresAroundACaseAreTold(string what, string termination, int exitCode, params string[] errors)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        var root = Directory.CreateTempSubdirectory("kimi-recovery-").FullName;
        try
        {
            var outcome = TestProtocolTest.Create();
            using var ready = Probe(root, "sleep", out var environment);
            var directory = what == "no folder" ? Path.Combine(root, "absent") : root;
            if (what == "no file")
            {
                File.WriteAllText(Path.Combine(root, outcome.Test.CaseId + ".stdout"), string.Empty);
            }

            await TestWorker.Run(what == "no program" ? Path.Combine(root, "absent.exe") : Executable, directory, root, root, 0, new() { Timeout = "10m", RecoveryGrace = "30s" }, environment, outcome, new(new()), new(canceled: what == "stopped"));
            Assert.Equal((termination, exitCode, termination != "notStarted", (uint?)null), (outcome.Termination, outcome.ExitCode, outcome.Started, outcome.NativeExitCode));
            Assert.Equal(errors.Length, outcome.Errors.Count);
            Assert.All(errors.Zip(outcome.Errors), static x => Assert.StartsWith(x.First, x.Second, StringComparison.Ordinal));
            Assert.Empty(Directory.GetDirectories(root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ChildRun says what happened, whoever runs the child and with no other reader, too: the exit, how much the files do not have, of which a receiver has all, and with the longest limit
    // that a setting can have; the limit, from where the child's time began, which goes before a read that fails; a stop; and a reader that fails, which ends the child.
    [Theory]
    [InlineData("exit", "Exited")]
    [InlineData("limit", "Limit")]
    [InlineData("stop", "Cancelled")]
    [InlineData("reader", "ReadFailed")]
    public async Task AChildsRunSaysWhatHappened(string what, string end)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        var root = Directory.CreateTempSubdirectory("kimi-recovery-").FullName;
        try
        {
            using var ready = Probe(root, what == "exit" ? "exit" : "sleep", out var environment);
            environment["TEMP"] = root;
            var (minute, output, failure) = (TimeSpan.FromMinutes(1), Path.Combine(root, "output"), new InvalidDataException("No record."));
            Func<CancellationToken, Task>[] readers = what is "limit" or "reader" ? [_ => Task.FromException(failure)] : [];
            using var child = TestProcess.Start(Executable, root, environment);
            var began = Stopwatch.GetTimestamp() - (what == "limit" ? 60 * Stopwatch.Frequency : 0);
            var (tail, limit) = (new StreamTail(output), what switch { "limit" => minute, "exit" => TestSettings.Duration("1440m"), _ => 10 * minute });
            var run = await ChildRun.Run(child, new(output, tail.Take), new(Path.Combine(root, "error")), 2, new(new()), began, limit, minute, new(canceled: what == "stop"), readers);
            Assert.Equal((end, what == "exit" ? 0U : (uint?)null, true), (run.End.ToString(), run.ExitCode, run.Recovered));
            Assert.Equal(what == "exit" ? root + Environment.NewLine : string.Empty, Encoding.UTF8.GetString(tail.Read().End));
            Assert.InRange(run.Ran, what == "limit" ? minute : TimeSpan.Zero, Stopwatch.GetElapsedTime(began));
            Assert.Equal(what == "exit" ? (root[..2], root.Length + Environment.NewLine.Length - 2L, 0L) : (string.Empty, 0L, 0L), (File.ReadAllText(output), run.OmittedOutput, run.OmittedError));
            Assert.Same(readers.Length == 0 ? null : failure, run.Failure);
            Assert.InRange(run.GraceLeft, TimeSpan.FromTicks(1), minute - TimeSpan.FromTicks(1)); // What the end took is taken from it.
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // The case's temporary-directory recovery names the directory Kimi formed and the failure's type, never an entry the case left there,
    // which no read point checks (DECISIONS R9-M12; O-593 (a); PLAN G1720): the probe's "leave" leaves a read-only `name` in its TEMP
    // and exits 0 with no completion record, so the recovery's delete fails, the entry its second error. `Zq` is the well-formed twin.
    // Fail-before: the entry was "Temporary directory recovery failed: " and the runtime's text, which names `name`.
    [Theory]
    [InlineData("Zq<D800>")]
    [InlineData("Zq")]
    public async Task RecoveryNamesTheCasesDirectoryNeverAnEntryItLeft(string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        name = name.Replace("<D800>", "\uD800", StringComparison.Ordinal);
        var root = Path.Combine(Path.GetTempPath(), "kimi-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var compilation = TestExecutionAnalysisTest.Analyze("#Test\nfunc sample() => ()");
            compilation.Tests.Discover(compilation);
            var outcome = new TestOutcome(compilation.Tests.Cases[0], compilation.Tests);
            await RunProbe("leave", 0, root, outcome, new() { RecoveryGrace = "30s", Environment = { ["KIMI_TEST_PROCESS_ENTRY"] = name } });
            var temporary = File.ReadAllText(outcome.Stdout!).Trim();
            Assert.Equal(("normal", 3), (outcome.Termination, outcome.ExitCode));
            Assert.Equal(new[] { "A zero process exit without a valid completion record is not a successful test.", $"Temporary directory recovery failed: {temporary} (UnauthorizedAccessException)" }, outcome.Errors);
            Assert.DoesNotContain(outcome.Errors, x => x.Contains(name, StringComparison.Ordinal));
        }
        finally
        {
            // The case's directory is under root (RunProbe), so this removal does not depend on the kept log.
            foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(entry, FileAttributes.Normal);
            }

            Directory.Delete(root, true);
        }
    }

    // TestWorker.Run records nothing for an exception it does not classify, which leaves it for the run step: the command's fault, which
    // ends only its case (DECISIONS R9-M12; PLAN G1622). A deadline that fails to parse after launch (c1: started, its termination
    // undecided) and a recovery grace that fails to parse before it (c2: not started). No kimi test input reaches either (TestOptions
    // validates the settings first), so the rows pin Run's half at its own layer.
    [Theory]
    [InlineData("0s", "30s", true)]
    [InlineData("30s", "0s", false)]
    public async Task RunRecordsNothingForAnExceptionItDoesNotClassify(string timeout, string grace, bool started)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        var root = Path.Combine(Path.GetTempPath(), "kimi-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var compilation = TestExecutionAnalysisTest.Analyze("#Test\nfunc sample() => ()");
            compilation.Tests.Discover(compilation);
            var outcome = new TestOutcome(compilation.Tests.Cases[0], compilation.Tests);
            await Assert.ThrowsAsync<InvalidDataException>(() => RunProbe("sleep", 0, root, outcome, new() { Timeout = timeout, RecoveryGrace = grace }));
            Assert.Equal((started, false, "notStarted", (uint?)null), (outcome.Started, outcome.Completed, outcome.Termination, outcome.NativeExitCode));
            Assert.Empty(outcome.Errors);
        }
        finally
        {
            // Run skips its recovery wait on such an exception, so the killed child (working in root) and the abandoned drains may hold
            // root for a moment: its delete is retried for a sharing failure only, up to 30 s, and then the last failure propagates.
            var deadline = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    Directory.Delete(root, true);
                    break;
                }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && deadline.Elapsed < TimeSpan.FromSeconds(30))
                {
                    await Task.Delay(100, TestContext.Current.CancellationToken);
                }
            }
        }
    }

    // A process line of the probe (its id and start time) as the process it names while that process runs on, else null: an id is
    // reused once its process has ended, and the start time tells the two apart. False for a line that is no process line.
    internal static bool TryIdentify(string line, out Process? process)
    {
        process = null;
        if (line.Split(' ') is not [var id, var started] || !int.TryParse(id, System.Globalization.CultureInfo.InvariantCulture, out var pid) ||
            !long.TryParse(started, System.Globalization.CultureInfo.InvariantCulture, out var ticks))
        {
            return false;
        }

        try
        {
            process = Process.GetProcessById(pid);
            _ = process.SafeHandle; // Held from here on, so its id cannot name another process.
            if (process.StartTime.Ticks == ticks)
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // It has ended, or the id names another user's process.
        }

        process?.Dispose();
        process = null;
        return true;
    }

    // The ordinary test apphost doubles as an isolated process fixture. No shell or
    // external build is needed, and child behavior is selected only by this test and NativeToolchainTest's run rows ("escape", "run").
    [ModuleInitializer]
    internal static void ProcessProbe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_PROBE");
        if (mode == "run")
        {
            RunProgram();
        }
        else if (mode is not ("exit" or "sleep" or "cancel" or "descendant" or "escape" or "frame" or "leave" or "abort"))
        {
            return;
        }

        if (Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_DELAY") is { } delay)
        {
            // Deliberately longer than the old normal-exit deadline and cancellation delay.
            Thread.Sleep(int.Parse(delay, System.Globalization.CultureInfo.InvariantCulture));
        }

        if (mode == "descendant")
        {
            using var descendant = StartDescendant("sleep");
        }
        else if (mode == "escape")
        {
            // A descendant whose parent exits first: a kill of this process's tree no longer finds it (Tatara SP1's limit, C-427 N7).
            using (var self = Process.GetCurrentProcess())
            {
                Console.Error.WriteLine(Identity(self));
            }

            using var intermediate = StartDescendant("descendant");
            intermediate.WaitForExit();
        }
        else if (mode is "frame" or "abort")
        {
            if (mode == "abort")
            {
                // It ends with the job alone, behind this process; the row finds it by the file.
                using var descendant = StartDescendant("sleep");
                File.WriteAllText("descendant", Identity(descendant));
            }

            // The row's records on the result channel (TestProcess), else one whose length is below its header's: the runner's failure, then no exit.
            var handle = (nint)ulong.Parse(Environment.GetEnvironmentVariable("KIMI_TEST_PIPE")!, System.Globalization.CultureInfo.InvariantCulture);
            using var channel = new FileStream(new SafeFileHandle(handle, ownsHandle: false), FileAccess.Write);
            channel.Write(Convert.FromHexString(Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_FRAMES") ?? "01000000"));
        }
        else if (mode == "leave")
        {
            // A read-only entry named by KIMI_TEST_PROCESS_ENTRY in the case's temporary directory: its recovery's delete fails.
            var entry = Path.Combine(Environment.GetEnvironmentVariable("TEMP")!, Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_ENTRY")!);
            File.WriteAllText(entry, "x");
            File.SetAttributes(entry, FileAttributes.ReadOnly);
        }

        if (mode is not ("sleep" or "frame"))
        {
            if (Console.In.Read() != -1)
            {
                Environment.Exit(123); // Not a kill's 125 (JobProcess.Kill).
            }

            Console.WriteLine(Environment.GetEnvironmentVariable("TEMP"));
        }

        using (var ready = EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_READY")!))
        {
            ready.Set();
        }

        if (mode is "exit" or "descendant" or "leave" or "abort")
        {
            Environment.Exit(0);
        }

        Thread.Sleep(Timeout.Infinite);
    }

    // Runs the probe in the mode as TestWorker runs a case, in root, which is also its run directory and its temporary root.
    private static async Task RunProbe(string mode, int delayMilliseconds, string root, TestOutcome outcome, TestSettings settings, TestBudget? budget = null)
    {
        using var ready = Probe(root, mode, out var environment);
        environment["KIMI_TEST_PROCESS_DELAY"] = delayMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var worker = TestWorker.Run(
            Executable, root, root, root, 0, settings, environment, outcome, budget ?? new(new TestLimits()), cancellation.Token);
        try
        {
            if (mode == "cancel")
            {
                var signaled = await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);
                Assert.True(signaled, "The child did not become ready.");
                cancellation.Cancel();
            }

            await worker;
        }
        finally
        {
            cancellation.Cancel();
            await worker;
        }
    }

    // The environment that makes this apphost the probe in the mode, and the event that it sets when it is ready: one for each folder.
    private static EventWaitHandle Probe(string root, string mode, out SortedDictionary<string, string> environment)
    {
        var name = "kimi-recovery-ready-" + Path.GetFileName(root);
        environment = TestProcess.Inherited();
        environment["KIMI_TEST_PROCESS_PROBE"] = mode;
        environment["KIMI_TEST_PROCESS_READY"] = name;
        return new(initialState: false, EventResetMode.ManualReset, name);
    }

    // A process's line for TryIdentify: its id and start time.
    private static string Identity(Process process) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{process.Id} {process.StartTime.Ticks}");

    // A descendant in the mode, ready, its line (Identity) on the error output. It holds this process's standard output and error: the
    // redirected input makes Process.Start pass them (with the input, closed at once).
    private static Process StartDescendant(string mode)
    {
        var readyName = "kimi-recovery-child-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, readyName);
        var start = new ProcessStartInfo(Path.ChangeExtension(typeof(TestProcessRecoveryTest).Assembly.Location, ".exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
        };
        start.Environment["KIMI_TEST_PROCESS_PROBE"] = mode;
        start.Environment["KIMI_TEST_PROCESS_READY"] = readyName;
        var child = Process.Start(start)!;
        child.StandardInput.Close();
        if (!ready.WaitOne(TimeSpan.FromSeconds(30)))
        {
            Environment.Exit(124);
        }

        Console.Error.WriteLine(Identity(child));
        return child;
    }

    // Kimi's side of NativeToolchainTest's run rows: runs this apphost as kimi run runs a program, in KIMI_TEST_PROCESS_PROGRAM's mode;
    // KIMI_TEST_PROCESS_ACTION "no input" and "invalid input" set this process's standard input to no handle or to a value no handle of
    // it has (above the handle table's limit) before the run, and "no error mode" takes each flag from its error mode; KIMI_TEST_PROCESS_EXECUTABLE
    // names another program than this apphost; when the row has read the program's output (KIMI_TEST_PROCESS_GO), "cancel"
    // cancels the run and "end" ends this process as a second Ctrl+C does (Program.EndProcess). Exits with the run's exit code, 130 for a
    // cancellation.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RunProgram()
    {
        Environment.SetEnvironmentVariable("KIMI_TEST_PROCESS_PROBE", Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_PROGRAM"));
        var action = Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_ACTION");
        if (action is "no input" or "invalid input")
        {
            if (!SetStdHandle(-10, action == "no input" ? 0 : 0x7FFF_FFF8))
            {
                Environment.Exit(122);
            }
        }

        if (action == "no error mode")
        {
            _ = SetErrorMode(0);
        }

        using var cancellation = new CancellationTokenSource();
        var run = NativeToolchain.RunExecutable(Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_EXECUTABLE") ?? Environment.ProcessPath!, Environment.CurrentDirectory, cancellation.Token);
        if (action is "cancel" or "end")
        {
            using (var go = EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable("KIMI_TEST_PROCESS_GO")!))
            {
                go.WaitOne();
            }

            if (action == "end")
            {
                Program.EndProcess();
            }

            cancellation.Cancel();
        }

        try
        {
            Environment.Exit(run.GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
            Environment.Exit(130);
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetStdHandle(int kind, nint handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint SetErrorMode(uint mode);
}
