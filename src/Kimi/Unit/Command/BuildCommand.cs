// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using SimpleCommandLine;

namespace Kimi.Command;

[SimpleCommand(BuildCommand.Name, IsCommandGroup = true)]
public class BuildCommand : ISimpleCommand
{
    public const string Name = "build";

    private readonly ILogger logger;
    private readonly Kimigayo kimigayo;
    private readonly Solution solution;

    public BuildCommand(ILogger<BuildCommand> logger, Kimigayo kimigayo, Solution solution)
    {
        this.logger = logger;
        this.kimigayo = kimigayo;
        this.solution = solution;
    }

    public async Task Execute(string[] arguments, CancellationToken cancellationToken)
    {
        Environment.ExitCode = await CommandExecution.Execute(this.kimigayo, Name, arguments, cancellationToken, async (options, args) =>
        {
            // A target, Debug or lock option: an error with a manifest, which carries the generation settings (IMPL 20.3, 20.3.2).
            var generationOptions = options.Target.Length != 0 || options.Debug || options.Locked;
            if (options.Native is { } native)
            {
                if (args.Length != 1 || options.Manifest is not null || generationOptions)
                {
                    throw new CommandInputException("kimi build --Native <Name.link.json> <input> is a native build's own child; the compiler starts it.");
                }

                _ = this.solution.LoadProject(this.logger, Solution.ResolveInputPath(args[0]), CheckInputSource.Disk, out var project);
                return project is not null ? await Build.NativeToolchain.BuildForCaller(project, Solution.FullPath(native), cancellationToken) : 1;
            }

            if (options.Manifest is { } manifest)
            {
                if (args.Length != 0 || generationOptions)
                {
                    throw new CommandInputException("Use kimi build --Manifest <file> without source, project, target, debug or lock options; generation settings come from the manifest.");
                }

                return await CommandExecution.Toolchain(this.kimigayo, async () =>
                {
                    await Build.NativeToolchain.BuildManifest(Solution.FullPath(manifest), this.kimigayo.WriteLine, cancellationToken);
                    return 0;
                });
            }

            this.solution.LoadForBuild(this.logger, options, args);
            this.solution.PrepareProject(this.logger);
            return await this.solution.Build(cancellationToken) ? 0 : 1;
        });
    }
}
