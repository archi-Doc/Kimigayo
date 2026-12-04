// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using SimpleCommandLine;

namespace Kimi.Command;

// kimi's own command (IMPL 20.3; R9-M20: its name is empty): the command of every line whose first word names no Commands row
// (CommandUnit.Product.Execute). Its first word, after any leading dashes and in any case, is a request: help writes the usage of the
// command its next word names, or of every command (KimiOptions.Usage), and version writes kimi's version line, as no word does; the
// reader reads no word of a request. The reader reads every word of any other line and fails it: its first word is an unknown command
// beside the line's invalid options, or an invalid option itself (KimiOptions.Read; IMPL 20.3; PLAN G1703), so the action answers
// only a request. Each answer is a product, computed and written on standard output in CommandExecution.Execute's action, so a
// failing write is the command's fault (R9-M12; PLAN G1705).
public class DefaultCommand(Kimigayo kimigayo) : ISimpleCommand
{
    public const string Name = ""; // kimi's own: the command of a line whose first word names no command.

    public async Task Execute(string[] args, CancellationToken cancellationToken)
    {
        var request = args.Length == 0 ? "version" : args[0].TrimStart('-'); // kimi alone answers as a version request does.
        var version = request.Equals("version", StringComparison.OrdinalIgnoreCase);
        var help = request.Equals("help", StringComparison.OrdinalIgnoreCase);
        Environment.ExitCode = await CommandExecution.Execute(kimigayo, Name, version || help ? [] : args, cancellationToken, static (_, _) => null, (_, _) =>
        {
            Console.Out.WriteLine(version
                ? $"Kimi ({Compiler.CompilerRelease.Version}) by archi-Doc"
                : help
                    ? KimiOptions.Usage(args.Length > 1 ? args[1] : string.Empty)
                    : throw new InvalidOperationException("kimi's own command answers only a request: the reader fails every other line."));
            return Task.FromResult(0);
        });
    }
}
