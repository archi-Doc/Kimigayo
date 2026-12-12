// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Lsp;
using SimpleCommandLine;

namespace Kimi.Command;

public class LspCommand : ISimpleCommand
{
    public const string Name = "lsp";

    private readonly LspServer lspServer;
    private readonly Kimigayo kimigayo;

    public LspCommand(LspServer lspServer, Kimigayo kimigayo)
    {
        this.lspServer = lspServer;
        this.kimigayo = kimigayo;
    }

    public async Task Execute(string[] args, CancellationToken cancellationToken)
    {
        if (!CommandExecution.TryReadOptions(this.kimigayo, Name, args, static (_, _) => null, out _, out _))
        {
            Environment.ExitCode = 1;
            return;
        }

        // Standard output carries only protocol frames (SPEC 23.4); every report goes to the console, standard error (R9-M25).
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        Environment.ExitCode = await this.lspServer.Run(input, output, cancellationToken).ConfigureAwait(false);
    }
}
