// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The leak generator (PLAN G2257): it writes programs that SPEC's Origin rules reject from the tables of frame P, and reports those that the
// compiler accepts. This file is the command line.
//
//   show <coordinates>    Writes the three twins of one combination, for a person: `show source=abstractT route=stored`. An axis that is not
//                         named takes its simplest row.
//
// Exit code: 0; 1 for a finding; 2 where the tool itself failed or was called wrongly.
internal static class Program
{
    private const int Failed = 2;

    private static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["show", .. var coordinates] => Show(string.Join(' ', coordinates)),
                _ => throw new FormatException("Usage: Soundness show <coordinates>"),
            };
        }
        catch (FormatException e)
        {
            Console.Error.WriteLine(e.Message);
            return Failed;
        }
    }

    private static int Show(string coordinates)
    {
        var c = Combination.Parse(coordinates);
        if (!Validity.IsValid(c) || !Validity.TryComplete(ref c))
        {
            throw new FormatException($"No valid combination holds '{coordinates}'.");
        }

        Console.WriteLine($"// {c}");
        foreach (var twin in Enum.GetValues<Twin>())
        {
            Console.WriteLine($"\n// {twin} twin\n{TwinWriter.Write(c, twin, "P0")}public func main() => Console.writeLine(\"read \\(P0.run())\")");
        }

        return 0;
    }
}
