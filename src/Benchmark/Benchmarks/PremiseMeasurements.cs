// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kimi;
using Kimi.Compiler;
using Verification;

namespace Benchmark;

// The cost of the premise supply (SPEC 8.3.2) on PremiseWorkloads' axes: src/Benchmark/Premises.md.
internal static class PremiseMeasurements
{
    private const int Warmup = 16;
    private const int Iterations = 16;
    private const int Samples = 5;

    internal static void Run()
    {
        var results = new List<object>();
        foreach (var (axis, code) in PremiseWorkloads.Axes)
        {
            foreach (var size in new[] { 1, 8, 24 })
            {
                results.Add(Result(axis, size, code));
            }
        }

        Console.WriteLine(JsonSerializer.Serialize(
            new
            {
                compiler = Compilation.CompilerVersion,
                compilerModule = typeof(Compilation).Module.ModuleVersionId,
                benchmarkModule = typeof(PremiseMeasurements).Module.ModuleVersionId,
                configuration = typeof(PremiseMeasurements).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
                runtime = RuntimeInformation.FrameworkDescription,
                os = RuntimeInformation.OSDescription,
                tieredCompilation = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"),
                processorAffinity = OperatingSystem.IsWindows() ? $"0x{Process.GetCurrentProcess().ProcessorAffinity:X}" : null,
                warmupIterations = Warmup,
                iterationsPerSample = Iterations,
                samples = Samples,
                results,
            },
            new JsonSerializerOptions { WriteIndented = true }));
    }

    // One input's measurements, in a frame of its own, so that no compilation of another stays reachable during them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object Result(string axis, int size, DiagnosticCode? code)
    {
        var source = PremiseWorkloads.Create(axis, size);
        for (var i = 0; i < Warmup; i++)
        {
            Check(Create(source));
        }

        var cold = Measure(1, () => Check(Create(source)));
        var baseline = GC.GetTotalMemory(forceFullCollection: true);
        var c = Create(source);
        Check(c);
        var retainedBytes = GC.GetTotalMemory(forceFullCollection: true) - baseline;
        for (var i = 0; i < Warmup; i++)
        {
            Check(c);
        }

        var before = c.Binding.ClosureIndexWork;
        Check(c);
        var closureIndexWork = c.Binding.ClosureIndexWork - before;
        var warm = Measure(Iterations, () => Check(c));
        var warmRetainedGrowthBytes = GC.GetTotalMemory(forceFullCollection: true) - baseline - retainedBytes;
        object? edited = null;
        if (axis == "edit")
        {
            var edit = PremiseWorkloads.Edit(c, Create(string.Empty), size);
            edited = Measure(1, () =>
            {
                edit();
                Check(c);
            });
        }

        GC.KeepAlive(c);
        return new
        {
            axis,
            size,
            sourceSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))),
            cold,
            warm,
            edited,
            retainedBytes,
            warmRetainedGrowthBytes,
            closureIndexWork,
        };

        void Check(Compilation compilation)
        {
            if (!PremiseWorkloads.Holds(compilation, code))
            {
                throw new InvalidOperationException($"Premise workload failed: {axis}/{size}: {string.Join(';', compilation.Binding.Issues)}");
            }
        }
    }

    // Each sample's time and current-thread allocation per operation, after a full collection outside the interval.
    private static object Measure(int iterations, Action operation)
    {
        var milliseconds = new double[Samples];
        var bytes = new double[Samples];
        for (var sample = 0; sample < Samples; sample++)
        {
            GC.Collect();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < iterations; i++)
            {
                operation();
            }

            milliseconds[sample] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / iterations;
            bytes[sample] = (double)(GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
        }

        return new { medianMilliseconds = milliseconds.Order().ElementAt(Samples / 2), milliseconds, bytes };
    }

    private static Compilation Create(string source)
    {
        var c = Compilation.CreateForTest();
        if (!c.Prepare("x86_64-pc-windows-msvc"))
        {
            throw new InvalidOperationException("Compiler target must be prepared.");
        }

        c.Kotonoha.AddSource(new("premises.kimi", source));
        return c;
    }
}
