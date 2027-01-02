// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Lsp;
using Kimi.Mcp;
using SimpleCommandLine;

namespace Kimi.Command;

public class CspCommand : ISimpleCommand
{
    public const string Name = "csp";

    /// <summary>The option that opens the AI clients' window instead of the editors'.</summary>
    internal const string Mcp = "--Mcp";

    private readonly LspServer lspServer;
    private readonly Kimigayo kimigayo;

    public CspCommand(LspServer lspServer, Kimigayo kimigayo)
    {
        this.lspServer = lspServer;
        this.kimigayo = kimigayo;
    }

    public async Task Execute(string[] args, CancellationToken cancellationToken)
    {
        if (!CommandExecution.TryReadOptions(this.kimigayo, Name, args, static (_, _) => null, out var values, out _))
        {
            Environment.ExitCode = 1;
            return;
        }

        // Standard output carries only protocol frames (SPEC 23.4); every report goes to the console, standard error (R9-M25).
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        if (!values.Contains(Mcp))
        {
            Environment.ExitCode = await this.lspServer.Run(input, output, cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var protocol = new McpProtocol(Directory.GetCurrentDirectory()); // Behind the client nothing that it began goes on.
        Environment.ExitCode = await new McpServer(output, protocol.Answer, protocol.Beside, () => protocol.Executions.StopAll()).Run(input, cancellationToken).ConfigureAwait(false);
    }
}
