// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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

    /// <summary>Gets or sets what a run gives at its end, of its program and its folder.</summary>
    public Func<PreparedProgram, string, RunResult> Gives { get; set; } = static (_, output) => new(RunEnd.Ran, [], default, default) { Folder = output };

    public override void Dispose() => this.IsDisposed = true;

    /// <summary>Waits for the next step.</summary>
    /// <param name="name">Its name: checking, building or running.</param>
    /// <returns>The step.</returns>
    public async Task<Step> At(string name)
    {
        var step = await this.reached.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience);
        Assert.Equal(name, step.Name);
        return step;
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
    /// <returns>The program.</returns>
    public PreparedProgram Make(TestCatalog catalog, string project, int bytes = 0)
    {
        var program = new PreparedProgram(ArtifactPaths.Create(Path.Combine(this.Folder("p"), "tests.ll"), "O0", TargetProfile.Windows), catalog, new(), project);
        File.WriteAllBytes(program.Paths.Ir, new byte[bytes]);
        File.WriteAllBytes(program.Paths.Manifest, []);
        return program;
    }

    internal override Preparation Prepare(CheckContext accepted, TestChoice choice, CancellationToken cancellationToken)
    {
        this.Stand("checking", cancellationToken).GetAwaiter().GetResult();
        var compilation = accepted.Compilation!;
        this.Compilation = new(compilation);
        return new(PreparationEnd.Ready, compilation.Tests) { Program = this.Make(compilation.Tests, Path.GetFullPath(compilation.Project.Directory)) };
    }

    internal override async Task<RunResult> Run(PreparedProgram program, TestChoice choice, Action<RunPhase> began, Action<TestOutcome> ended, CancellationToken stop)
    {
        var output = this.Folder("r");
        try
        {
            stop.ThrowIfCancellationRequested();
            began(RunPhase.Building);
            await this.Stand("building", stop, program);
            began(RunPhase.Running);
            await this.Stand("running", stop, program, ended);
        }
        catch (OperationCanceledException)
        {
            return new(RunEnd.Stopped, [], default, default) { Folder = output };
        }

        return this.Gives(program, output);
    }

    private string Folder(string kind) => Directory.CreateDirectory(Path.Combine(this.folder, kind + Interlocked.Increment(ref this.made))).FullName;

    private async Task Stand(string name, CancellationToken stop, PreparedProgram? program = null, Action<TestOutcome>? ended = null)
    {
        if (!this.Stands(name))
        {
            stop.ThrowIfCancellationRequested();
            return;
        }

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Increment(ref this.inside);
        this.reached.Writer.TryWrite(new(name, program, ended, () => go.TrySetResult()));
        try
        {
            await go.Task.WaitAsync(this.IsDeaf ? CancellationToken.None : stop).ConfigureAwait(false);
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
    /// <param name="Go">Lets it go.</param>
    public sealed record Step(string Name, PreparedProgram? Program, Action<TestOutcome>? Ended, Action Go);
}
