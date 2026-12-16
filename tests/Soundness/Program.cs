// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The leak generator (PLAN G2257): it writes programs that SPEC's Origin rules reject from the tables of frame P, and reports those that the
// compiler accepts. This file is the command line.
//
//   run [--base <results.tsv>] [--out <folder>]
//                         The whole covering set, natively too, compared with the results of the base's run; writes report.txt, results.tsv, masked.tsv
//                         and leaks/<n>/main.kimi into the folder, artifacts/soundness/latest by default.
//   basic                 Each row of each axis once: after a change of the tables or of the language.
//   recall                The shapes that were found by hand.
//   show <coordinates>    Writes the three twins of one combination, for a person: `show source=abstractT route=stored`. An axis that is not
//                         named takes its simplest row.
//
// Exit code: 0; 1 for a finding; 2 where the tool itself failed or was called wrongly.
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            var isClean = args switch
            {
                ["run", .. var options] => await Run(options),
                ["basic"] => await new LeakRun().List(from axis in Combination.Axes from row in Enumerable.Range(1, FrameP.Rows[(int)axis].Length) select Validity.Tables.Complete(default(Combination).With(axis, row))),
                ["recall"] => await new LeakRun().List(FrameP.Recall.SelectMany(static x => x.Coordinates).Select(static x => Validity.Tables.Complete(Combination.Parse(x)))),
                ["show", .. var coordinates] => Show(Validity.Tables.Complete(Combination.Parse(string.Join(' ', coordinates)))),
                _ => throw new FormatException("Usage: Soundness run [--base <results.tsv>] [--out <folder>] | basic | recall | show <coordinates>"),
            };
            return isClean ? 0 : 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e is FormatException or IOException ? e.Message : e);
            return 2;
        }
    }

    private static Task<bool> Run(string[] options)
    {
        var values = options.Chunk(2).ToDictionary(static x => x is ["--base" or "--out", _] ? x[0] : throw new FormatException($"'{string.Join(' ', x)}' is no option of run with its value."), static x => x[1]);
        return new LeakRun(values.GetValueOrDefault("--out", "artifacts/soundness/latest")).Run(values.GetValueOrDefault("--base"));
    }

    private static bool Show(Combination c)
    {
        Console.WriteLine($"// {c}");
        foreach (var twin in Enum.GetValues<Twin>())
        {
            Console.Write($"\n// {twin} twin\n{new Sample("P0", TwinWriter.Write(c, twin, "P0")).Program}");
        }

        return true;
    }
}
