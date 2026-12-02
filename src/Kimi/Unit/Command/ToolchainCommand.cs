// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Build;
using Kimi.Diagnostics;
using SimpleCommandLine;

namespace Kimi.Command;

[SimpleCommand(ToolchainCommand.Name, IsCommandGroup = true)]
public sealed class ToolchainCommand : ISimpleCommand
{
    public const string Name = "toolchain";

    private readonly Kimigayo kimigayo;

    public ToolchainCommand(Kimigayo kimigayo) => this.kimigayo = kimigayo;

    public async Task Execute(string[] arguments, CancellationToken cancellationToken)
    {
        Environment.ExitCode = await CommandExecution.Execute(this.kimigayo, Name, arguments, cancellationToken, async (options, _) =>
        {
            if (await CommandExecution.Toolchain(this.kimigayo, () =>
            {
                NativeToolchain.Verify(options.Report is { } report ? Solution.FullPath(report) : null, this.kimigayo.WriteLine, cancellationToken);
                return Task.FromResult(0);
            }) != 0)
            {
                return 1;
            }

            this.kimigayo.WriteLine(DiagnosticSeverity.Information, "Toolchain verification passed.");
            return 0;
        });
    }
}
