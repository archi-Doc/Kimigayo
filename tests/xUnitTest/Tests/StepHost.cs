// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Threading.Channels;
using Kimi.Build;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Execution;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

/// <summary>A host that builds and runs nothing. Each step of it tells that it is there and stands until the test lets it go or it is stopped, so a test needs no time.</summary>
/// <param name="folder">The existing folder of its programs and runs.</param>
internal sealed class StepHost(string folder) : ExecutionHost(folder)
{
    private readonly string folder = folder;
    private readonly Channel<Step> reached = Channel.CreateUnbounded<Step>();
    private readonly ConcurrentDictionary<string, BuiltProgram> built = new(); // By the program's folder.
    private int made;
    private int inside;

    /// <summary>Gets how many steps stand.</summary>
    public int Inside => Volatile.Read(ref this.inside);

    public bool IsDisposed { get; private set; }

    /// <summary>Gets or sets a value indicating whether a step does not hear that it is stopped, as generation does not.</summary>
    public bool IsDeaf { get; set; }

    /// <summary>Gets or sets which steps stand, by their names.</summary>
    public Func<string, bool> Stands { get; set; } = static _ => true;

    /// <summary>Gets what was generated from last.</summary>
    public WeakReference? Compilation { get; private set; }

    /// <summary>Gets or sets what becomes of a chosen case that the test does not end itself, in the folder of the run; it passes.</summary>
    public Action<TestOutcome, string> Ends { get; set; } = static (_, _) => { };

    /// <summary>Gets or sets what a run gives at its end, of its program and its folder, but for its cases.</summary>
    public Func<PreparedProgram, string, RunResult> Gives { get; set; } = static (_, output) => new(RunEnd.Ran, [], default, default) { Folder = output };

    /// <summary>Gives a chosen case as it passed.</summary>
    /// <param name="outcome">The case.</param>
    public static void Pass(TestOutcome outcome) => (outcome.Started, outcome.Completed, outcome.Termination, outcome.NativeExitCode, outcome.Microseconds) = (true, true, "normal", 0, 100_000);

    public override void Dispose() => this.IsDisposed = true;

    /// <summary>Waits for the next step.</summary>
    /// <param name="name">Its name: checking, building or running.</param>
    /// <returns>The step.</returns>
    public async Task<Step> At(string name)
    {
        var step = await this.Next();
        Assert.Equal(name, step.Name);
        return step;
    }

    /// <summary>Waits for two steps of two runs, of which either may come first.</summary>
    /// <param name="one">The name of the one.</param>
    /// <param name="other">The name of the other.</param>
    /// <returns>The steps.</returns>
    public async Task<(Step One, Step Other)> Both(string one, string other)
    {
        Step[] steps = [await this.Next(), await this.Next()];
        return (Assert.Single(steps, x => x.Name == one), Assert.Single(steps, x => x.Name == other));
    }

    /// <summary>Waits for steps, one after another, and lets each go.</summary>
    /// <param name="names">Their names.</param>
    /// <returns>The wait.</returns>
    public async Task Pass(params string[] names)
    {
        foreach (var name in names)
        {
            (await this.At(name)).Go();
        }
    }

    /// <summary>Makes a whole program.</summary>
    /// <param name="catalog">Its cases.</param>
    /// <param name="project">The project's folder.</param>
    /// <param name="bytes">Its size.</param>
    /// <param name="settings">How its tests run; null for the defaults.</param>
    /// <returns>The program.</returns>
    public PreparedProgram Make(TestCatalog catalog, string project, int bytes = 0, TestSettings? settings = null)
    {
        var program = new PreparedProgram(ArtifactPaths.Create(Path.Combine(this.Folder("p"), "tests.ll"), "O0", TargetProfile.Windows), catalog, settings ?? new(), project);
        File.WriteAllBytes(program.Paths.Ir, new byte[bytes]);
        File.WriteAllBytes(program.Paths.Manifest, []);
        return program;
    }

    internal override Preparation Prepare(CheckContext accepted, TestChoice choice, CancellationToken cancellationToken)
    {
        this.Stand("checking", cancellationToken).GetAwaiter().GetResult();
        var compilation = accepted.Compilation!;
        this.Compilation = new(compilation);
        return Chosen(compilation.Tests, choice) is [] ? new(PreparationEnd.NoneChosen, compilation.Tests) : new(PreparationEnd.Ready, compilation.Tests) { Program = this.Make(compilation.Tests, Path.GetFullPath(compilation.Project.Directory), settings: compilation.Project.ProjectFile.Test) };
    }

    internal override async Task<RunResult> Run(PreparedProgram program, TestChoice choice, Action<RunPhase> began, Action<TestOutcome> ended, CancellationToken stop)
    {
        var (output, cases, open) = (this.Folder("r"), Chosen(program.Catalog, choice), new List<TestOutcome>());
        if (cases is [] && program.Catalog.Cases.Count != 0)
        {
            return new(RunEnd.NoneChosen, cases, default, default);
        }

        open.AddRange(cases);
        try
        {
            stop.ThrowIfCancellationRequested();
            began(RunPhase.Building);
            await this.Stand("building", stop, program);
            this.built.TryAdd(program.Folder, new(new('5', 64), DateTime.UtcNow, new('1', 64), "O0", "t", [("kernel32", new('c', 64))]));
            began(RunPhase.Running);
            await this.Stand("running", stop, program, End, cases);
        }
        catch (OperationCanceledException)
        {
            open.ForEach(static x => x.Termination = "cancelled");
            open.FindAll(static x => x.Started).ForEach(ended);
            return new(RunEnd.Stopped, cases, default, default) { Folder = output, Built = this.built.GetValueOrDefault(program.Folder) };
        }

        var result = this.Gives(program, output);
        if (result.End == RunEnd.Ran)
        {
            foreach (var x in open.ToArray())
            {
                Pass(x);
                this.Ends(x, output);
                End(x);
            }
        }

        return result with { Cases = cases, Built = result.End == RunEnd.Ran ? this.built[program.Folder] : null };

        void End(TestOutcome x)
        {
            open.Remove(x);
            ended(x);
        }
    }

    private static TestOutcome[] Chosen(TestCatalog catalog, TestChoice choice) => [.. TestRun.Choose(catalog, choice).Where(static x => x.Selected)];

    private async Task<Step> Next() => await this.reached.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience);

    private string Folder(string kind) => Directory.CreateDirectory(Path.Combine(this.folder, kind + Interlocked.Increment(ref this.made))).FullName;

    private async Task Stand(string name, CancellationToken stop, PreparedProgram? program = null, Action<TestOutcome>? ended = null, TestOutcome[]? cases = null)
    {
        if (!this.Stands(name))
        {
            stop.ThrowIfCancellationRequested();
            return;
        }

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heard = this.IsDeaf ? CancellationToken.None : stop; // Before the step is told, behind which a test makes the next one deaf.
        Interlocked.Increment(ref this.inside);
        this.reached.Writer.TryWrite(new(name, program, ended, cases ?? [], () => go.TrySetResult()));
        try
        {
            await go.Task.WaitAsync(heard).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref this.inside);
        }
    }

    /// <summary>A step that stands.</summary>
    /// <param name="Name">What it is.</param>
    /// <param name="Program">The program that is built or run.</param>
    /// <param name="Ended">Tells that a case has ended, where it runs.</param>
    /// <param name="Cases">The chosen cases, where it runs. One that is marked as started and not ended is stopped with the run.</param>
    /// <param name="Go">Lets it go.</param>
    public sealed record Step(string Name, PreparedProgram? Program, Action<TestOutcome>? Ended, TestOutcome[] Cases, Action Go);
}
