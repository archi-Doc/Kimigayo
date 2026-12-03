// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Command;
using Kimi.Lsp;

namespace Kimi.Unit;

public class CommandUnit : UnitBase, IUnitPreparable, IUnitExecutable
{
    public class Builder : UnitBuilder<Product>
    {// Builder class for customizing dependencies.
        public Builder()
            : base()
        {
            this.PreConfigure(context =>
            {
            });

            // Configuration for Unit.
            this.Configure(context =>
            {
                KimiUnit.ConfigureBase(context);

                context.AddSingleton<CommandUnit>();
                context.RegisterInstanceCreation<CommandUnit>();
                context.AddSingleton<LspServer>();

                // Logger
                context.ClearLogOutputResolvers();
                if (Program.SuppressConsoleOutput)
                {
                    context.AddLogOutputResolver(x =>
                    {
                        x.SetOutput<FileLogOutput<FileLogOutputOptions>>();
                    });
                }
                else
                {
                    // The log formatter colors only where the report console does (StandardErrorConsole.Colors).
                    context.SetOptions(context.GetOrCreateOptions<ConsoleLogOutputOptions>() with { FormatterOptions = new(StandardErrorConsole.Colors) });
                    context.AddLogOutputResolver(x =>
                    {// Log source/level -> Resolver() -> Output/filter
                        if (x.LogLevel <= LogLevel.Debug)
                        {
                            x.SetOutput<ConsoleLogOutput>();
                            return;
                        }

                        // x.SetOutput<ConsoleAndFileLogOutput>();
                        x.SetOutput<ConsoleLogOutput>();
                    });
                }
            });

            this.PostConfigure(context =>
            {
                var logfile = "Logs/Log.txt";
                context.SetOptions(context.GetOrCreateOptions<FileLogOutputOptions>() with
                {
                    FilePath = Path.Combine(context.DataDirectory, logfile),
                    MaxLogCapacityInMegabytes = 2,
                    ClearLogsAtStartup = false,
                });
            });
        }
    }

    public class Product : UnitProduct
    {// Unit class for customizing behaviors.
        public record Param(string[] Args);

        public Product(UnitContext context)
            : base(context)
        {
        }

        public async Task RunAsync(Param param)
        {
            // Create optional instances
            this.Context.CreateInstances();

            await this.Context.SendPrepareAsync();
            await this.Context.SendStartAsync();

            await this.Execute(param.Args, this.Context.ServiceProvider, this.Context.ExecutionRoot.CancellationToken);

            await this.Context.SendStopAsync();
            await this.Context.SendTerminateAsync();
        }

        /// <summary>Executes a command line's words, the words after <c>kimi</c>: the process's own or a kimi tatara line's
        /// (TataraCommand.Words).</summary>
        /// <param name="words">The words.</param>
        /// <param name="serviceProvider">The provider the command is created from.</param>
        /// <param name="cancellationToken">The command's cancellation.</param>
        /// <returns>A task that completes when the command has run.</returns>
        internal async Task Execute(string[] words, IServiceProvider serviceProvider, CancellationToken cancellationToken)
        {
            // The command word (IMPL 20.3; the first word alone names the command), read here alone: help or version after any leading
            // dashes, in any case, is a request that runs no command (help's next word names the command whose usage it writes, when a
            // Commands row has it); a Commands row's name runs its command on every word after it, each unchanged; any other first word,
            // and none, runs kimi's own, the default command, on every word. No later word is special: KimiOptions.Read reads each, a
            // word that is only '|' too (the owner's O-627 (a)).
            var word = words.Length == 0 ? string.Empty : words[0];
            var request = word.AsSpan().TrimStart('-');
            if (request.Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                Console.Out.WriteLine(KimiOptions.Usage(words.Length > 1 ? words[1] : string.Empty));
            }
            else if (request.Equals("version", StringComparison.OrdinalIgnoreCase))
            {
                Console.Out.WriteLine(DefaultCommand.VersionLine);
            }
            else if (KimiOptions.CommandRow(word) is { } row)
            {
                await row.Create(serviceProvider).Execute(words[1..], cancellationToken);
            }
            else
            {
                await ActivatorUtilities.CreateInstance<DefaultCommand>(serviceProvider).Execute(words, cancellationToken);
            }
        }
    }

    public CommandUnit(UnitContext context)
        : base(context)
    {
    }

    async Task IUnitPreparable.PrepareAsync(UnitContext unitContext, CancellationToken cancellationToken)
    {
    }

    async Task IUnitExecutable.StartAsync(UnitContext unitContext, CancellationToken cancellationToken)
    {
    }

    async Task IUnitExecutable.StopAsync(UnitContext unitContext, CancellationToken cancellationToken)
    {
    }

    async Task IUnitExecutable.TerminateAsync(UnitContext unitContext, CancellationToken cancellationToken)
    {
    }
}
