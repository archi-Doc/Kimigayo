// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using SimpleCommandLine;

namespace Kimi.Command;

public class RunCommand : ISimpleCommand
{
    public const string Name = "run";

    private readonly ILogger logger;
    private readonly Kimigayo kimigayo;
    private readonly Solution solution;

    public RunCommand(ILogger<RunCommand> logger, Kimigayo kimigayo, Solution solution)
    {
        this.logger = logger;
        this.kimigayo = kimigayo;
        this.solution = solution;
    }

    public async Task Execute(string[] arguments, CancellationToken cancellationToken)
    {
        Environment.ExitCode = await CommandExecution.Execute(this.kimigayo, Name, arguments, cancellationToken, static (_, _) => null, async (options, args) =>
        {
            try
            {
                if (args.Length == 1 && Path.GetExtension(args[0]).Equals(Constants.ExecutableExtension, StringComparison.OrdinalIgnoreCase))
                {
                    return await CommandExecution.Toolchain(this.kimigayo, () => Build.NativeToolchain.RunExecutable(Solution.FullPath(args[0]), Directory.GetCurrentDirectory(), cancellationToken));
                }

                this.solution.LoadForBuild(this.logger, options, args);
                this.solution.PrepareProject(this.logger, new(DiskReader.Read));
                if (!this.solution.PrepareRun() || (!options.NoBuild && !await this.solution.Build(cancellationToken)))
                {
                    return 1;
                }

                return await this.solution.Run(cancellationToken);
            }
            finally
            {
                // Once per attempt (Kimigayo.RunEnded): after the program's output, before CommandExecution.Execute writes a cancellation
                // or a fault.
                this.kimigayo.RunEnded();
            }
        });
    }
}
