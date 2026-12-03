// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using SimpleCommandLine;

namespace Kimi.Command;

public class DefaultCommand(Kimigayo kimigayo) : ISimpleCommand
{
    public const string Name = ""; // kimi's own: the command of a line whose first word is no request and names no command.

    // kimi's version line (IMPL 20.3), on standard output: kimi alone and a version request at the command word write it.
    internal static string VersionLine => $"Kimi ({Compiler.CompilerRelease.Version}) by archi-Doc";

    public async Task Execute(string[] args, CancellationToken cancellationToken)
    {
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
