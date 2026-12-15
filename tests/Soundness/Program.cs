// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The leak generator (PLAN G2257): it writes programs that SPEC's Origin rules reject from the tables of frame P, and reports those that the
// compiler accepts. This file is the command line.
//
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
                ["basic"] => await new LeakRun().List(from axis in Combination.Axes from row in FrameP.Rows[(int)axis].Index() where !row.Item.Is("later") select Validity.Complete(default(Combination).With(axis, row.Index + 1))),
                ["recall"] => await new LeakRun().List(FrameP.Recall.SelectMany(static x => x.Coordinates).Select(static x => Validity.Complete(Combination.Parse(x)))),
                ["show", .. var coordinates] => Show(Validity.Complete(Combination.Parse(string.Join(' ', coordinates)))),
                _ => throw new FormatException("Usage: Soundness basic | recall | show <coordinates>"),
            };
            return isClean ? 0 : 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e is FormatException ? e.Message : e);
            return 2;
        }
    }

    private static bool Show(Combination c)
    {
        Console.WriteLine($"// {c}");
        foreach (var twin in Enum.GetValues<Twin>())
        {
            Console.WriteLine($"\n// {twin} twin\n{TwinWriter.Write(c, twin, "P0")}public func main() => Console.writeLine(\"read \\(P0.run())\")");
        }

        return true;
    }
}
