// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Lsp;
using SimpleCommandLine;

namespace Kimi.Command;

[SimpleCommand(LspCommand.Name, IsCommandGroup = true)]
public class LspCommand : ISimpleCommand<LspCommand.Options>
{
    public const string Name = "lsp";
    private const int DebuggerWaitSeconds = 20;

    public class Options
    {
        [SimpleOption("debugwait")]
        public bool DebugWait { get; set; } = false;
    }

    private readonly LspServer lspServer;

    public LspCommand(LspServer lspServer)
    {
        this.lspServer = lspServer;
    }

    public async Task Execute(LspCommand.Options option, string[] args, CancellationToken cancellationToken)
    {
        if (!CommandExecution.TryReadOptions(Name, args, out _, out _))
        {
            Environment.ExitCode = 1;
            return;
        }

        if (option.DebugWait)
        {
            try
            {
                var time = DateTime.UtcNow;
                while (!Debugger.IsAttached)
                {
                    await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                    if (DateTime.UtcNow - time > TimeSpan.FromSeconds(DebuggerWaitSeconds))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        // Standard output carries only protocol frames (SPEC 23.2.2): stray console writes go to standard error.
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        Environment.ExitCode = await this.lspServer.Run(input, output, cancellationToken).ConfigureAwait(false);
    }
}
