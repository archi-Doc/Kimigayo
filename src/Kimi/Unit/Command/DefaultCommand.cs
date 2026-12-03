// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using SimpleCommandLine;

namespace Kimi.Command;

// kimi's own command (IMPL 20.3; R9-M20: its name is empty): the command of every line whose first word names no Commands row
// (CommandUnit.Product.Execute). Its first word, after any leading dashes and in any case, is a request: help writes the usage of the
// command its next word names, or of every command (KimiOptions.Usage), and version writes kimi's version line, as no word does; the
// words after a request are not read. Any other first word is an unknown command, the command's Input error, after the reader has read
// every word. The answers are products, on standard output: kimi alone's is written in CommandExecution.Execute, a request's before it.
public class DefaultCommand(Kimigayo kimigayo) : ISimpleCommand
{
    public const string Name = ""; // kimi's own: the command of a line whose first word names no command.

    private static string VersionLine => $"Kimi ({Compiler.CompilerRelease.Version}) by archi-Doc";

    public async Task Execute(string[] args, CancellationToken cancellationToken)
    {
        var request = args.Length == 0 ? string.Empty : args[0].TrimStart('-');
        if (request.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            Console.Out.WriteLine(KimiOptions.Usage(args.Length > 1 ? args[1] : string.Empty));
            return;
        }

        if (request.Equals("version", StringComparison.OrdinalIgnoreCase))
        {
            Console.Out.WriteLine(VersionLine);
            return;
        }

        Environment.ExitCode = await CommandExecution.Execute(kimigayo, Name, args, cancellationToken, (_, _) =>
        {
            if (args.Length != 0)
            {
                throw new CommandInputException($"Unknown command '{args[0]}'. Use kimi help to list the commands.");
            }

            Console.WriteLine(VersionLine);
            return Task.FromResult(0);
        });
    }
}
