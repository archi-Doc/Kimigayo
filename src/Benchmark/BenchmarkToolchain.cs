// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using BenchmarkDotNet.Characteristics;
using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains;
using BenchmarkDotNet.Toolchains.CsProj;
using BenchmarkDotNet.Validators;

namespace Benchmark;

/// <summary>Uses this project's source path without recursively searching the solution's artifacts.</summary>
internal sealed class BenchmarkToolchain : Toolchain
{
    /// <summary>The newest runtime that BenchmarkDotNet 0.15.8 knows; it throws on any other. It only names the job: the benchmarks are built for, and run on, this process's framework.
    /// Remove it, and the job's use of it, with the first stable version that knows .NET 11.</summary>
    public static readonly Runtime NamedRuntime = CoreRuntime.Core10_0;

    private static readonly string Framework = $"net{Environment.Version.ToString(2)}";
    private static readonly IToolchain DefaultToolchain = CsProjCoreToolchain.From(new(Framework, null, Framework));

    public BenchmarkToolchain()
        : base("Benchmark.csproj", new ProjectGenerator(), DefaultToolchain.Builder, DefaultToolchain.Executor)
    {
    }

    public override IEnumerable<ValidationError> Validate(BenchmarkCase benchmarkCase, IResolver resolver)
        => DefaultToolchain.Validate(benchmarkCase, resolver);

    private sealed class ProjectGenerator : CsProjGenerator
    {
        public ProjectGenerator()
            : base(Framework, null!, null!, null!)
        {
        }

        protected override FileInfo GetProjectFilePath(Type benchmarkTarget, ILogger logger) => GetProjectFile();

        private static FileInfo GetProjectFile([CallerFilePath] string sourcePath = "")
            => new(Path.Combine(Path.GetDirectoryName(sourcePath)!, "Benchmark.csproj"));
    }
}
