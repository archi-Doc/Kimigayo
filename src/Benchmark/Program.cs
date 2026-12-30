// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using Kimi.Compiler;

namespace Benchmark;

public class Program
{
    // Every measurement runs on a compiler thread (DECISIONS R4-M178), so the per-thread counters read the compiler's own thread.
    public static void Main(string[] args)
    {
        if (!CompilerThread.IsCurrent)
        {
            CompilerThread.Run(args, static args =>
            {
                Main(args);
                return default(ValueTuple);
            });
            return;
        }

        if (args.Length > 0 && args[0] == "--associated-inference")
        {
            AssociatedInferenceMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--fixed-origin-loans")
        {
            CompilerPlanMeasurements.Run(fixedOrigins: true);
            return;
        }

        if (args.Length > 0 && args[0] == "--arithmetic-plans")
        {
            CompilerPlanMeasurements.Run(arithmetic: true);
            return;
        }

        if (args.Length == 2 && args[0] == "--arithmetic-native-sources")
        {
            ArithmeticMeasurements.WriteNativeSources(args[1]);
            return;
        }

        if (args.Length > 0 && args[0] == "--adaptation-plans")
        {
            CompilerPlanMeasurements.Run(adaptations: true);
            return;
        }

        if (args.Length > 0 && args[0] == "--inheritance-lifecycle")
        {
            InheritanceLifecycleMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--inheritance-plans")
        {
            CompilerPlanMeasurements.Run(inheritance: true);
            return;
        }

        if (args.Length > 0 && args[0] == "--property-plans")
        {
            CompilerPlanMeasurements.Run(properties: true);
            return;
        }

        if (args.Length > 0 && args[0] == "--constructor-inference")
        {
            ConstructorInferenceMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--hover")
        {
            HoverMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--origin-proof")
        {
            OriginProofMeasurements.Run();
            return;
        }

        if (args.Length == 3 && args[0] == "--origin-proof-case")
        {
            OriginProofMeasurements.RunCase(args[1], int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
            return;
        }

        if (args.Length > 0 && args[0] == "--premises")
        {
            PremiseMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--element-places")
        {
            CompilerPlanMeasurements.Run(elements: true);
            return;
        }

        if (args.Length > 0 && args[0] == "--generic-defaults")
        {
            CompilerPlanMeasurements.Run(defaults: true);
            return;
        }

        if (args.Length > 0 && args[0] == "--local-regions")
        {
            CompilerPlanMeasurements.Run(regions: true);
            return;
        }

        if (args.Length > 0 && args[0] == "--view-plans")
        {
            CompilerPlanMeasurements.Run(views: true);
            return;
        }

        if (args.Length > 0 && args[0] is "--object-plans" or "--callable-plans")
        {
            CompilerPlanMeasurements.Run(args[0] == "--callable-plans");
            return;
        }

        if (args.Length > 0 && args[0] == "--pair-cases")
        {
            PairCaseMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--static-keys")
        {
            StaticKeyMeasurements.Run(timing: args.Length > 1 && args[1] == "timing");
            return;
        }

        if (args.Length > 0 && args[0] == "--compiler-pipeline-check")
        {
            CompilerPipelineMeasurements.Check();
            return;
        }

        if (args.Length > 0 && args[0] == "--alias-cost")
        {
            AnalyzeCostMeasurements.RunAliases();
            return;
        }

        if (args.Length > 0 && args[0] == "--analyze-cost")
        {
            AnalyzeCostMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] is "--collection-cost" or "--collection-cost-check")
        {
            CollectionCostMeasurements.Run(args[0] == "--collection-cost-check");
            return;
        }

        if (args.Length > 0 && args[0] == "--syntax-edits")
        {
            SyntaxEditMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--compiler-pipeline")
        {
            CompilerPipelineMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--verification")
        {
            VerificationMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--lsp")
        {
            LspMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--diagnostics")
        {
            DiagnosticMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--named-arguments")
        {
            NamedArgumentMeasurements.Run();
            return;
        }

        if (args.Length > 0 && args[0] == "--documentation-markdown")
        {
            DocumentationMarkdownMeasurements.Run(args[1..]);
            return;
        }

        if (args.Length > 0 && args[0] == "--build-chain")
        {
            BuildChainMeasurements.Run(args[1..]);
            return;
        }

        var switcher = new BenchmarkSwitcher(new[]
        {
            typeof(CompilerPipelineBenchmark),
            typeof(DocumentationMarkdownBenchmark),
            typeof(ParseBenchmark),
            typeof(BindingBenchmark),
            typeof(KimiLibraryBenchmark),
            typeof(PatternBindingBenchmark),
            typeof(StartupBindingBenchmark),
            typeof(FrontEndBenchmark),
            typeof(DirectiveBenchmark),
            typeof(TokenReaderBenchmark),
            typeof(SourceDocumentBenchmark),
            typeof(HashedStringBenchmark),
            typeof(TargetTripleBenchmark),
            typeof(HexToIntBenchmark),
            typeof(NumberLiteralBenchmark),
        });
        switcher.Run(args);
    }
}

public class BenchmarkConfig : BenchmarkDotNet.Configs.ManualConfig
{
    public BenchmarkConfig()
    {
        this.AddExporter(BenchmarkDotNet.Exporters.MarkdownExporter.GitHub);
        this.AddDiagnoser(BenchmarkDotNet.Diagnosers.MemoryDiagnoser.Default);

        this.AddJob(Job.MediumRun.WithToolchain(new BenchmarkToolchain()).WithRuntime(BenchmarkToolchain.NamedRuntime));
    }
}
