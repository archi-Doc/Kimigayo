// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using SimpleCommandLine;

namespace Kimi.Command;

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
        Environment.ExitCode = await CommandExecution.Execute(this.kimigayo, Name, arguments, cancellationToken, Usage, async (options, args) =>
        {
            var observed = new ObservedInputs(DiskReader.Read);

            // Usage passed: the --Native form has its one input, the --Manifest form none.
            if (options.Native is { } native)
            {
                // The pair and the input are each the command's Input error (IMPL 20.3, 20.3.1), collected before the load as
                // Solution.LoadForBuild collects its inputs (SPEC 23.1.2); after either fails no unit loads (SPEC 23.2.3).
                var failures = new List<string>();
                string? pair = null;
                string? input = null;
                try
                {
                    pair = Solution.FullPath(native);
                }
                catch (CommandInputException ex)
                {
                    failures.AddRange(ex.Messages);
                }

                try
                {
                    input = Solution.ResolveInputPath(args[0]);
                }
                catch (CommandInputException ex)
                {
                    failures.AddRange(ex.Messages);
                }

                if (failures.Count != 0)
                {
                    throw new CommandInputException(failures);
                }

                _ = this.solution.LoadProject(this.logger, input!, new UnitInputs(observed.Read), out var project);
                return project is not null ? await Build.NativeToolchain.BuildForCaller(project, pair!, cancellationToken) : 1;
            }

            if (options.Manifest is { } manifest)
            {
                return await CommandExecution.Toolchain(this.kimigayo, async () =>
                {
                    await Build.NativeToolchain.BuildManifest(Solution.FullPath(manifest), this.kimigayo.WriteLine, cancellationToken);
                    return 0;
                });
            }

            this.solution.LoadForBuild(this.logger, options, args);
            this.solution.PrepareProject(this.logger, observed);
            return await this.solution.Build(cancellationToken) ? 0 : 1;
        });
    }

    // Build's usage check (IMPL 20.3's build row, 20.3.2), run by CommandExecution's reader step (DECISIONS R9-M12): the --Native
    // form takes one input and no --Manifest or generation option; otherwise the --Manifest form takes no input and no generation
    // option, the manifest carrying the generation settings. A generation option is a nonempty --Target, or a --Debug or --locked
    // that is true, at any occurrence (R9-M13). It reads the reader's values and inputs only.
    private static string? Usage(ILookup<string, string> values, IReadOnlyList<string> inputs)
    {
        var generation = values["--Target"].Any(static x => x.Length != 0) || values["--Debug"].Contains("true") || values["--locked"].Contains("true");
        if (values.Contains("--Native"))
        {
            return inputs.Count != 1 || values.Contains("--Manifest") || generation ? "kimi build --Native <Name.link.json> <input> is a native build's own child; the compiler starts it." : null;
        }

        return values.Contains("--Manifest") && (inputs.Count != 0 || generation) ? "Use kimi build --Manifest <file> without source, project, target, debug or lock options; generation settings come from the manifest." : null;
    }
}
