// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Command;
using Kimi.Lsp;
using SimpleCommandLine;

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

                // Command
                context.AddCommand<DefaultCommand>();
                context.AddCommand<LspCommand, LspCommand.Options>();
                context.AddCommand<BuildCommand>();
                context.AddCommand<CheckCommand>();
                context.AddCommand<RestoreCommand>();
                context.AddCommand<EmitCommand>();
                context.AddCommand<RunCommand>();
                context.AddCommand<TestCommand>();
                context.AddCommand<ToolchainCommand>();
                context.AddCommand<TataraCommand>();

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
        /// <param name="serviceProvider">The provider the command is resolved from.</param>
        /// <param name="cancellationToken">The command's cancellation.</param>
        /// <returns>A task that completes when the command has run.</returns>
        internal async Task Execute(string[] words, IServiceProvider serviceProvider, CancellationToken cancellationToken)
        {
            var parserOptions = SimpleParserOptions.Standard with
            {
                ServiceProvider = serviceProvider,
                RequireCommandName = false,
                RejectUnknownOptionNames = false,
                ReadCommandFromEnvironment = false, // The first word alone names the command (IMPL 20.3); no environment variable does.
                SuppressConsoleOutput = Program.SuppressConsoleOutput,
            };

            // Every command, test included, receives its words from this parser, each unchanged (the array form; PLAN G1214, G1603). A
            // word that is only '|' is a word like any other (O-627 (a)); the parser still ends the words at it until PLAN G1706.
            var parser = this.Context.CreateSimpleParser(parserOptions);
            if (!parser.Parse(words))
            {
                Environment.ExitCode = 1;
            }
            else if (parser.HelpCommandName is { } command)
            {
                // A help request at the command word (help, -help or --help, then a command's name or none): the tables' usage, no command.
                Console.Out.WriteLine(KimiOptions.Usage(command));
                return;
            }
            else if (parser.IsVersionRequested)
            {
                // A version request at the command word (version, -version or --version): kimi's version line, as kimi alone writes it.
                Console.Out.WriteLine(DefaultCommand.VersionLine);
                return;
            }

            await parser.Execute(cancellationToken);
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
