// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using System.Collections;
using System.Text;
using System.Text.Json;
using Kimi.Build;
using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;
using Kimi.Testing;
using SimpleCommandLine;

namespace Kimi.Command;

// kimi test's own result (IMPL 20.6.4; DECISIONS R9-M12; PLAN G1012). No exception type decides a fault here: the command's own Input
// error (CommandInputException: options and selection) prints each of its messages, exit 2; preparation, the host rule's refusal (a selected
// project whose target this host does not run, Project.RunsOnHost; IMPL 20.6.4's unsupported host or target), generation and the native
// build's toolchain failure are results with their own owners, exit 2, each adding one errors entry naming the project; a runner step's
// failure (the temporary root, the run directory, a project's artifact directory, its startup, result storage) is the runner's, exit 3,
// an output failure (FileFailures.IsOutputFailure) printing its message. In the run, a runner failure ends only its case: TestWorker.Run
// classifies the case's own failures into the case, and any other exception leaving a case's run is the command's fault, kept by its
// worker and rendered once every worker has ended, exit 3 (PLAN G1622).
// Any other exception is the command's fault: one CheckFaulted_Kd without a location, rendered on standard error, and its code and
// message as the result's errors entry, exit 2, or 3 in a runner step. Cancellation is the command's token's (IMPL 20.3; Cancelled): an
// OperationCanceledException once the token is cancelled passes the run's catches, and any other is a fault as any other exception.
// The finally is the result step: it reads the token once, at its start, and returns 130 when the run was cancelled, on every path
// (IMPL 20.6.4; PLAN G1650); nothing after that read observes the token, so a started publication keeps its code (SPEC 23.2.3). It then
// stores the result (the runner's step, 3) and reports it (a fault there is the command's, 2; a failed record is its own fault, Report).
// Storage and the JSON report run the result document's one writer in one scope, which the writer's fault in storage ends. Each
// independent fault is one record (SPEC 23.1.2), and codes follow IMPL 20.6.4's order by Math.Max, so 130 and 3 are never lowered.
// Reports, a fault's record among them, go to the console (standard error); standard output carries only the report (R9-M25).
// A selected unit that does not load (Solution.Loaded; its records are the load's, SPEC 23.2.3) adds one errors entry, exit 2;
// the loaded projects are still prepared and no case runs.
[SimpleCommand(TestCommand.Name, IsCommandGroup = true)]
public sealed class TestCommand(Kimigayo kimigayo, Solution solution) : ISimpleCommand
{
    public const string Name = "test";

    public async Task Execute(string[] args, CancellationToken cancellationToken)
    {
        var output = Console.Out;
        var errors = new List<string>();
        var outcomes = new List<TestOutcome>();
        var prepared = new List<(Project Project, Compilation Compilation, TestSettings Settings)>();
        var pinnedExecutables = new List<FileStream>();
        var read = TestOptions.Read(args); // Read before any check: the result's form follows --Format also when an option is invalid.
        TestOptions? options = null; // The options once valid.
        var exit = 0;
        string? runDirectory = null;
        FileStream? active = null;
        try
        {
            read.Validate();
            options = read;
            var snapshot = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
            {
                if (item.Key is string name && item.Value is string value && !name.StartsWith("KIMI_TEST_", StringComparison.OrdinalIgnoreCase))
                {
                    snapshot[name] = value;
                }
            }

            solution.LoadForBuild(null, options.Compiler, options.Input is null ? [] : [options.Input]);
            solution.PrepareProject(null);
            if (!solution.Loaded)
            {
                // A failed unit (SPEC 23.2.3; its records are rendered): the loaded projects are still prepared, and no case runs.
                errors.Add("Every selected project must load successfully.");
                exit = 2;
            }

            var identities = new HashSet<string>(StringComparer.Ordinal);
            // The loaded projects in the selection's order (Solution.Retain: Unicode scalar order, SPEC 23.2.3).
            foreach (var project in solution.SolutionFile.Projects.Where(solution.Projects.ContainsKey).Select(x => solution.Projects[x]))
            {
                cancellationToken.ThrowIfCancellationRequested();
                project.KimiOptions = options.Compiler;
                project.SolutionLanguageVersion = solution.SolutionFile.Configuration.LangVersion;
                if (project.PrepareTests(cancellationToken) is not { } compilation)
                {
                    errors.Add("Test semantic verification failed: " + project.Name);
                    exit = 2;
                    continue;
                }

                if (!identities.Add(compilation.Tests.ProjectId))
                {
                    // The project's selection error (IMPL 20.6.2: 2); the loop goes on to the later projects.
                    errors.Add(project.Name + ": Conflicting project identity; configure distinct TestProjectId values: " + compilation.Tests.ProjectId);
                    exit = 2;
                    continue;
                }

                prepared.Add((project, compilation, options.Settings(project.ProjectFile.Test)));
                foreach (var test in compilation.Tests.Cases)
                {
                    outcomes.Add(new(test, compilation.Tests)
                    {
                        Selected = options.Get("--case") is { } id ? test.CaseId == id : options.Get("--filter") is not { } filter || test.Name.Contains(filter, StringComparison.Ordinal),
                    });
                }
            }

            outcomes.Sort(static (a, b) =>
            {
                var order = string.CompareOrdinal(a.Test.Name, b.Test.Name);
                if (order == 0)
                {
                    order = string.CompareOrdinal(a.Test.File, b.Test.File);
                }

                if (order == 0)
                {
                    order = string.CompareOrdinal(a.Catalog.ProjectId, b.Catalog.ProjectId);
                }

                return order == 0 ? string.CompareOrdinal(a.Test.CaseId, b.Test.CaseId) : order;
            });
            if (exit != 0)
            {
                return;
            }

            if (!outcomes.Any(x => x.Selected) && (!options.AllowEmpty || options.Get("--case") is not null))
            {
                throw new CommandInputException("No test cases match the selection.");
            }

            if (options.List || !outcomes.Any(x => x.Selected))
            {
                return;
            }

            // The host rule (IMPL 20.6.1, 20.6.4: 2): each project with a selected case runs on this host (Project.RunsOnHost records a
            // target it does not run), before the run directory and any generation or native build.
            foreach (var (project, compilation, _) in prepared)
            {
                if (outcomes.Any(x => ReferenceEquals(x.Catalog, compilation.Tests) && x.Selected) && !project.RunsOnHost())
                {
                    errors.Add("This host does not run the test target: " + project.Name); // Its record is rendered (RunsOnHost).
                    exit = 2;
                }
            }

            if (exit != 0)
            {
                return;
            }

            var input = Solution.ResolveInputPath(options.Input ?? Directory.GetCurrentDirectory());
            var resultRoot = options.ResultsDirectory ?? Path.GetFullPath(Path.Combine(Directory.Exists(input) ? input : Path.GetDirectoryName(input)!, "bin", "test-results"));

            // The runner's first step (IMPL 20.6.4: 3): the host's temporary root (TMP, TEMP), read once, before the run directory, so
            // its failure stores nothing; each case's directory is made under it (TestWorker.Run).
            var temporaryRoot = Path.GetTempPath();
            if (!UnicodeNameHelper.IsWellFormed(temporaryRoot))
            {
                RunnerFailed(new IOException("Invalid temporary directory: not well-formed UTF-16"), string.Empty);
                return;
            }

            runDirectory = Path.Combine(resultRoot, "run-" + Guid.NewGuid().ToString("N"));

            // The runner's steps (IMPL 20.6.4: 3), then in DECISIONS R9-M12's order: the run directory with .active, each project's artifact
            // directory and each project's startup, each ending the command at its failure (RunnerFailed), and the run, in which a runner
            // failure ends only its case.
            try
            {
                Directory.CreateDirectory(runDirectory);
                active = new FileStream(Path.Combine(runDirectory, ".active"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (!Cancelled(ex))
            {
                RunnerFailed(ex, string.Empty);
                return;
            }

            var artifacts = new Dictionary<TestCatalog, ArtifactPaths>();
            var artifactIndex = 0;
            foreach (var (project, compilation, _) in prepared)
            {
                if (!outcomes.Any(x => ReferenceEquals(x.Catalog, compilation.Tests) && x.Selected))
                {
                    continue;
                }

                var directory = Path.Combine(runDirectory, "artifacts", "p" + (artifactIndex++).ToString(System.Globalization.CultureInfo.InvariantCulture));
                try
                {
                    Directory.CreateDirectory(directory);
                }
                catch (Exception ex) when (!Cancelled(ex))
                {
                    RunnerFailed(ex, string.Empty);
                    return;
                }

                var stem = Path.Combine(directory, "tests");
                var paths = ArtifactPaths.Create(stem + ".ll", project.ProjectFile.Optimization, TargetProfile.Host!); // The host rule's row.
                if (!project.PublishArtifacts(compilation, paths, null))
                {
                    errors.Add("Test generation failed: " + project.Name); // Its records are rendered, as kimi build's (R5 C0a).
                    exit = 2;
                    continue;
                }

                // The toolchain's classification around its call only (PLAN G984): a build failure (IMPL 20.6.4: 2).
                try
                {
                    await NativeToolchain.Build(project, paths, (severity, message) => kimigayo.WriteLine(severity, message), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (NativeToolchain.IsToolchainFailure(ex))
                {
                    errors.Add(project.Name + ": " + ex.Message);
                    exit = 2;
                    continue;
                }

                // The runner's startup: the pinned executable, its case manifest and the artifact map (R9-M12; a startup failure ends
                // the project loop).
                try
                {
                    pinnedExecutables.Add(new FileStream(paths.Executable, FileMode.Open, FileAccess.Read, FileShare.Read));
                    compilation.Tests.WriteManifest(stem + ".test.json", paths.Executable);
                    artifacts.Add(compilation.Tests, paths);
                }
                catch (Exception ex) when (!Cancelled(ex))
                {
                    RunnerFailed(ex, string.Empty);
                    return;
                }
            }

            if (exit != 0)
            {
                return;
            }

            var budget = new TestBudget(options);
            var selected = outcomes.Where(x => x.Selected).ToArray();
            var faults = new Exception?[selected.Length];
            var next = -1;
            var workers = new Task[Math.Min(options.Jobs, selected.Length)];
            for (var w = 0; w < workers.Length; w++)
            {
                workers[w] = Worker();
            }

            // A runner failure ends only its case (IMPL 20.6.4). Once every worker has ended, each fault a worker kept is the command's, one
            // record each in the selection's order, so the report is the same for every --jobs (DECISIONS R9-M12; PLAN G1622).
            await Task.WhenAll(workers).ConfigureAwait(false);
            for (var i = 0; i < selected.Length; i++)
            {
                var outcome = selected[i];
                if (faults[i] is { } fault)
                {
                    exit = Math.Max(exit, 3);
                    Fault(fault);
                }

                if (outcome.Termination == "notStarted")
                {
                    outcome.Termination = cancellationToken.IsCancellationRequested ? "cancelled" : outcome.Started ? "runnerError" : "notStarted";
                }

                exit = Math.Max(exit, outcome.ExitCode);
            }

            // Each worker runs cases until the selection is exhausted or the run is cancelled. Its one catch spans the case's run: an exception
            // TestWorker.Run does not classify ends only that case and is kept for the run step; the run's cancellation passes (Cancelled).
            async Task Worker()
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    var index = Interlocked.Increment(ref next);
                    if (index >= selected.Length)
                    {
                        return;
                    }

                    var outcome = selected[index];
                    var owner = prepared.Find(x => ReferenceEquals(x.Compilation.Tests, outcome.Catalog));
                    try
                    {
                        await TestWorker.Run(artifacts[outcome.Catalog].Executable, Path.GetFullPath(owner.Project.Directory), temporaryRoot, runDirectory, outcome.Catalog.Cases.IndexOf(outcome.Test), owner.Settings, snapshot, outcome, budget, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!Cancelled(ex))
                    {
                        faults[index] = ex;
                    }
                }
            }
        }
        catch (Exception ex) when (Cancelled(ex))
        {
            // The result step gives 130.
        }
        catch (CommandInputException ex)
        {
            errors.AddRange(ex.Messages);
            exit = 2;
        }
        catch (Exception ex)
        {
            // An exception no result owns ends the command's own result in its load, check or build steps (IMPL 20.6.4: 2).
            Fault(ex);
            exit = Math.Max(exit, 2);
        }
        finally
        {
            if (cancellationToken.IsCancellationRequested)
            {
                exit = 130; // IMPL 20.6.4: the first applicable code, read once for every path (PLAN G1650).
            }

            foreach (var pinned in pinnedExecutables)
            {
                pinned.Dispose();
            }

            active?.Dispose();
            foreach (var outcome in outcomes.Where(x => x.Selected && !x.Started))
            {
                outcome.NotStartedReason = options?.List == true ? "listing" : exit == 130 ? "cancelled" : exit == 2 ? "verificationOrBuildFailed" : "runnerStopped";
            }

            // The writer's scope: storage, then the JSON report, each running the result document's writer. Its catch is the writer's
            // fault in storage, which ends the scope, so the report never re-runs the writer that faulted; the text report runs no
            // writer and follows the scope.
            try
            {
                if (runDirectory is not null)
                {
                    Store();
                }

                if (read.Json)
                {
                    Report(() => output.WriteLine(Encoding.UTF8.GetString(Document().Span)));
                }
            }
            catch (Exception ex)
            {
                RunnerFailed(ex, "Result persistence failed: ");
            }

            if (!read.Json)
            {
                Report(Text);
            }

            Environment.ExitCode = exit;
        }

        // A runner step's failure (IMPL 20.6.4: 3), result storage's parts included: an output failure is its message after the step's
        // prefix, any other exception the command's fault.
        void RunnerFailed(Exception ex, string step)
        {
            exit = Math.Max(exit, 3);
            if (FileFailures.IsOutputFailure(ex))
            {
                errors.Add(step + ex.Message);
            }
            else
            {
                Fault(ex);
            }
        }

        // The run's cancellation (IMPL 20.3): an OperationCanceledException once the command's token is cancelled. Any other is a fault
        // as any other exception, its runner step's, its case's or the command's. The result step's catches take every exception.
        bool Cancelled(Exception ex) => ex is OperationCanceledException && cancellationToken.IsCancellationRequested;

        // Result storage, the runner's last step: each part classifies its own failure where it runs. The document's writer runs
        // outside those catches, so its fault reaches the writer's scope (an update's writer too: it runs in retention's catch block).
        void Store()
        {
            var document = Document();
            try
            {
                Persist(document);
                File.WriteAllText(Path.Combine(runDirectory!, ".kimi-test-run"), "1");
            }
            catch (Exception ex)
            {
                RunnerFailed(ex, "Result persistence failed: ");
            }

            try
            {
                File.Delete(Path.Combine(runDirectory!, ".active"));
                TestResultStore.Prune(Path.GetDirectoryName(runDirectory)!);
            }
            catch (Exception ex)
            {
                RunnerFailed(ex, "Result retention failed: ");
                var updated = Document();
                try
                {
                    Persist(updated);
                }
                catch (Exception persistence)
                {
                    RunnerFailed(persistence, "Result update failed: ");
                }
            }
        }

        // A write's fault, a report's or a fault's record, is the command's (2), after the result it reports, so 130 and 3 keep precedence:
        // its own record, unguarded, so a console that fails again ends the process (R9-M25), which bounds a record at two writes.
        void Report(Action form)
        {
            try
            {
                form();
            }
            catch (Exception ex)
            {
                exit = Math.Max(exit, 2);
                Record(ex);
            }
        }

        // The text report: each selected case, the errors on standard error, then the summary. It runs no writer.
        void Text()
        {
            foreach (var outcome in outcomes.Where(x => x.Selected))
            {
                output.WriteLine(options?.List == true ? $"{outcome.Test.CaseId} {outcome.Catalog.ProjectId}::{outcome.Test.Name}" :
                    $"{(!outcome.Started ? "NOT STARTED" : outcome.ExitCode == 0 ? "PASS" : "FAIL")} {outcome.Catalog.ProjectId}::{outcome.Test.Name} ({outcome.Termination}, failures={outcome.FailureCount})");
                foreach (var failure in outcome.Failures)
                {
                    output.WriteLine($"  {failure.Site.File}:{failure.Site.Line}:{failure.Site.Column}: {failure.Site.Expression}{(failure.Message is null ? string.Empty : ": " + failure.Message)}");
                    foreach (var value in failure.Values)
                    {
                        output.WriteLine($"    {(value.Side == 0 ? "left" : "right")}: {value.Width}-bit value 0x{value.Bits}");
                    }
                }

                foreach (var error in outcome.Errors)
                {
                    output.WriteLine("  " + error);
                }

                if (outcome.Stdout is not null || outcome.Stderr is not null)
                {
                    output.WriteLine($"  stdout: {outcome.Stdout}; stderr: {outcome.Stderr}; omitted log bytes: {outcome.OmittedLogBytes}");
                }
            }

            foreach (var error in errors)
            {
                kimigayo.WriteLine(DiagnosticSeverity.Error, error);
            }

            output.WriteLine($"Selected {outcomes.Count(x => x.Selected)}; exit {exit}.");
            if (runDirectory is not null)
            {
                output.WriteLine("Results: " + Path.Combine(runDirectory, "result.json"));
            }
        }

        // The command's own Faulted result (SPEC 23.2.2, DIAGNOSTICS rule 9), recorded through Report, so a failed record is its own fault.
        void Fault(Exception ex) => Report(() => Record(ex));

        // A fault's record: the result's errors list names its code and message once, before its one CheckFaulted_Kd, with no location, is
        // rendered on standard error with its Note, so a failing write never loses the entry.
        void Record(Exception ex)
        {
            var fault = DiagnosticFaults.Create(DiagnosticFault.Exception, ex, null);
            errors.Add(fault.Diagnostics[0].Code + ": " + fault.Diagnostics[0].Message);
            kimigayo.Render(fault, string.Empty);
        }

        void Persist(ReadOnlyMemory<byte> document)
        {
            var temporary = Path.Combine(runDirectory!, "result.pending.json");
            using (var file = new FileStream(temporary, FileMode.Create))
            {
                file.Write(document.Span);
                file.Flush(true);
            }

            ArtifactFiles.Replace(temporary, Path.Combine(runDirectory!, "result.json"));
        }

        // The result document's one writer (IMPL 20.6.2) over the result's current facts. It writes into memory and opens no output.
        ReadOnlyMemory<byte> Document()
        {
            var buffer = new ArrayBufferWriter<byte>();
            using var writer = new Utf8JsonWriter(buffer, new() { Indented = true });
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", 1);
            writer.WriteString("operation", options?.List == true ? "list" : "run");
            if (options is not null)
            {
                writer.WriteStartObject("settings");
                writer.WriteString("filter", options.Get("--filter"));
                writer.WriteString("case", options.Get("--case"));
                writer.WriteBoolean("allowEmpty", options.AllowEmpty);
                writer.WriteNumber("jobs", options.Jobs);
                writer.WriteNumber("diagnosticCount", options.Number("--run-diagnostic-count", 100000));
                writer.WriteNumber("diagnosticBytes", options.Number("--run-diagnostic-bytes", 67108864));
                writer.WriteNumber("logBytes", options.Number("--run-log-bytes", 268435456));
                writer.WriteString("resultDirectory", runDirectory);
                writer.WriteEndObject();
            }

            writer.WriteStartArray("projects");
            foreach (var (project, compilation, settings) in prepared)
            {
                writer.WriteStartObject();
                writer.WriteString("identity", compilation.Tests.ProjectId);
                writer.WriteString("path", project.Input);
                writer.WriteString("target", compilation.BuildMetadata!.TargetTriple);
                writer.WriteString("timeout", settings.Timeout);
                writer.WriteString("recoveryGrace", settings.RecoveryGrace);
                writer.WriteNumber("diagnosticCount", settings.DiagnosticCount);
                writer.WriteNumber("diagnosticBytes", settings.DiagnosticBytes);
                writer.WriteNumber("logBytes", settings.LogBytes);
                writer.WriteStartArray("environmentNames");
                foreach (var name in settings.Environment.Keys.Order(StringComparer.OrdinalIgnoreCase))
                {
                    writer.WriteStringValue(name);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("cases");
            foreach (var outcome in outcomes)
            {
                outcome.Write(writer);
            }

            writer.WriteEndArray();
            writer.WriteStartObject("summary");
            writer.WriteNumber("selected", outcomes.Count(x => x.Selected));
            writer.WriteNumber("passed", outcomes.Count(x => x.Started && x.ExitCode == 0));
            writer.WriteNumber("failed", outcomes.Count(x => x.Started && x.ExitCode != 0));
            writer.WriteEndObject();
            writer.WriteStartArray("errors");
            foreach (var error in errors)
            {
                writer.WriteStringValue(error);
            }

            writer.WriteEndArray();
            writer.WriteNumber("exitCode", exit);
            writer.WriteEndObject();
            writer.Flush();
            return buffer.WrittenMemory;
        }
    }
}
