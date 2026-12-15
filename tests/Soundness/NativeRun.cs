// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using Kimi.Build;
using Kimi.Compiler;
using Kimi.Testing;

namespace Soundness;

/// <summary>Accepted programs through the checking build (<c>Compilation.PoisonsDeadStorage</c>, PLAN G2235), in which a read of dead storage gives a fixed
/// wrong value. Many are packed into one test build, one <c>#Test</c> function each, and every test is a process of its own, so a fault ends one program.
/// Every run begins with two programs that read dead storage through a raw pointer: where they do not read poison, no reading counts.</summary>
internal static class NativeRun
{
    /// <summary>What a program reads whose short storage lives.</summary>
    internal const string Alive = "7";

    /// <summary>How the value of an accepted program begins that could not be built.</summary>
    internal const string Unbuilt = "not built: ";

    private const int PackSize = 64;
    private const int Lanes = 4;

    // Four bytes 0xDD of a dead local, and four bytes 0xCD of a released block.
    private static readonly (string Text, string Value)[] Controls =
    [
        ("""
        group Local
            func dead() -> raw/i32
                var x: i32 = 7
                return x@raw
            public func run() -> i32
                let p = dead()
                unsafe => return *p
        """, "-572662307"),
        ("""
        group Block
            func dead() -> raw/i32
                var x: Array<i32> = [7, 7, 7]
                return x[0]@raw
            public func run() -> i32
                let p = dead()
                unsafe => return *p
        """, "-842150451"),
    ];

    private static readonly SortedDictionary<string, string> Variables = new(
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(static x => (string)x.Key, static x => (string?)x.Value ?? string.Empty),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Gives each accepted program what it reads: an integer, how its process ended, or why it was not built.</summary>
    /// <param name="samples">The programs; one that was not accepted is passed over.</param>
    /// <returns>The work.</returns>
    internal static async Task Read(IEnumerable<Sample> samples)
    {
        var folder = Directory.CreateTempSubdirectory("soundness-").FullName;
        Sample[] controls = [.. Controls.Select(static x => new Sample(x.Text[6..x.Text.IndexOf('\n')], x.Text + "\n"))];
        await Run(controls, Path.Combine(folder, "controls"));
        for (var i = 0; i < Controls.Length; i++)
        {
            if (controls[i].Value != Controls[i].Value)
            {
                throw new InvalidOperationException($"The control {controls[i].Group} reads {controls[i].Value}, not poison ({Controls[i].Value}): no reading of this build counts.");
            }
        }

        await Parallel.ForEachAsync(samples.Where(static x => x.IsAccepted).Chunk(PackSize).Index(), new ParallelOptions { MaxDegreeOfParallelism = Lanes }, (x, _) => new(Run(x.Item, Path.Combine(folder, "m" + x.Index))));
        Directory.Delete(folder, recursive: true);
    }

    private static async Task Run(Sample[] pack, string folder)
    {
        var source = string.Concat(pack.Select(static x => x.Text).Concat(pack.Select(static (x, i) => $"#Test\nfunc t{i}()\n    let r = {x.Group}.run()\n    $expect(r == {Alive})\n")));
        var c = Checker.Check(source, isTest: true);
        Directory.CreateDirectory(folder);
        c.PoisonsDeadStorage = true;
        c.Project.Directory = folder;
        c.Project.ProjectFile.Optimization = "O0";
        var paths = ArtifactPaths.Create(Path.Combine(folder, "tests.ll"), "O0", TargetProfile.Windows);
        if (await Build(c, paths, source) is { } failure)
        {
            // Each program was accepted alone: halve the pack until the one that is at fault stands alone.
            if (pack.Length == 1)
            {
                pack[0].Value = Unbuilt + failure;
                return;
            }

            await Run(pack[..(pack.Length / 2)], folder + "a");
            await Run(pack[(pack.Length / 2)..], folder + "b");
            return;
        }

        await Parallel.ForAsync(0, c.Tests.Cases.Count, new ParallelOptions { MaxDegreeOfParallelism = Lanes }, async (i, token) =>
        {
            var outcome = new TestOutcome(c.Tests.Cases[i], c.Tests) { Selected = true };
            await TestWorker.Run(paths.Executable, folder, Path.GetTempPath(), folder, i, new TestSettings(), Variables, outcome, new TestBudget(TestOptions.Read([])), token);
            pack[int.Parse(outcome.Test.Name.AsSpan(1), CultureInfo.InvariantCulture)].Value = ValueOf(outcome);
        });
        Directory.Delete(folder, recursive: true);
    }

    private static async Task<string?> Build(Compilation c, ArtifactPaths paths, string source)
    {
        if (!c.Accepts)
        {
            return "a test build rejects it, " + Checker.ErrorsOf(c, source);
        }

        try
        {
            if (!EmissionArtifacts.Publish(c, paths))
            {
                return "no code, " + Checker.ErrorsOf(c, source);
            }

            await NativeToolchain.Build(c.Project, paths, static (_, _) => { }, CancellationToken.None);
            return null;
        }
        catch (Exception e) when (Tatara.FirstRefusal() is null)
        {
            // After a refusal of the toolchain this process builds nothing more, so that one ends the run.
            return e.GetType().Name + ", " + string.Join(' ', e.Message.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        }
    }

    // A failed `$expect(r == 7)` records its left side; a process that ended otherwise read nothing.
    private static string ValueOf(TestOutcome outcome)
        => outcome.Failures.SelectMany(static x => x.Values).FirstOrDefault(static x => x.Side == 0).Bits is { } bits ? int.Parse(bits[^8..], NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
            : outcome.ExitCode == 0 ? Alive
            : string.Join(' ', outcome.Errors.Prepend($"{outcome.Termination} {outcome.NativeExitCode:X}"));
}
