// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kimi.Compiler;

namespace Benchmark;

// Ratios come from contiguous intervals within the same fresh compilation, never warm replays.
internal static class CompilerPipelineMeasurements
{
    private const int Warmups = 8;
    private const int SampleCount = 7;
    private const int Iterations = 8;
    private const int MirStage = 2;
    private static readonly string[] StageNames = ["PreparationTokenizerParser", "BindingAndStartup", "MirPublishBuildValidate", "ControlFlowAndOwnership", "EmissionLowering", "LlvmIrWriting"];

    internal static void Run()
    {
        var results = new List<object>();
        foreach (var benchmark in Inputs())
        {
            benchmark.Setup();
            for (var i = 0; i < Warmups; i++)
            {
                benchmark.FreshCompileToIr();
            }

            var samples = new Sample[SampleCount];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = Measure(benchmark, Iterations);
            }

            var retained = RetainedAfterBind(benchmark);
            var operations = SampleCount * Iterations;
            var totalTicks = samples.Sum(x => x.TotalTicks);
            var totalBytes = samples.Sum(x => x.TotalAllocatedBytes);
            Require(totalTicks > 0, "The measurement clock did not advance.");
            var stages = Enumerable.Range(0, StageNames.Length).Select(i => new
            {
                stage = i + 1,
                name = StageNames[i],
                meanMilliseconds = Milliseconds(samples.Sum(x => x.StageTicks[i]), operations),
                percentOfTotal = 100.0 * samples.Sum(x => x.StageTicks[i]) / totalTicks,
                meanAllocatedBytes = (double)samples.Sum(x => x.StageAllocatedBytes[i]) / operations,
            }).ToArray();
            results.Add(new
            {
                benchmark.Size,
                shape = benchmark.Shape.ToString(),
                sourceUtf8Bytes = Encoding.UTF8.GetByteCount(benchmark.Source),
                sourceSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(benchmark.Source))),
                operations,
                totalMeanMilliseconds = Milliseconds(totalTicks, operations),
                totalMeanAllocatedBytes = (double)totalBytes / operations,
                benchmark.MirBodies,
                mirMeanMicrosecondsPerBody = stages[MirStage].meanMilliseconds * 1000 / benchmark.MirBodies,
                mirMeanAllocatedBytesPerBody = stages[MirStage].meanAllocatedBytes / benchmark.MirBodies,
                retainedBytesAfterBind = retained,
                stages,
                samples,
            });
        }

        var report = new
        {
            schemaVersion = 3,
            measuredAtUtc = DateTimeOffset.UtcNow,
            compiler = Compilation.CompilerVersion,
            benchmarkModule = typeof(CompilerPipelineMeasurements).Module.ModuleVersionId,
            runtime = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            processors = Environment.ProcessorCount,
#if DEBUG
            configuration = "Debug",
#else
            configuration = "Release",
#endif
            target = "x86_64-pc-windows-msvc",
            stopwatchFrequency = Stopwatch.Frequency,
            warmups = Warmups,
            sampleCount = SampleCount,
            iterationsPerSample = Iterations,
            stages = StageNames,
            results,
        };
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    internal static void Check()
    {
        Span<long> timestamps = stackalloc long[CompilerPipelineBenchmark.Boundaries];
        Span<long> allocations = stackalloc long[CompilerPipelineBenchmark.Boundaries];
        Console.WriteLine($"Compiler pipeline check: {Compilation.CompilerVersion}");
        foreach (var benchmark in Inputs())
        {
            benchmark.Setup();
            for (var iteration = 0; iteration < 2; iteration++)
            {
                using var measured = new StringWriter();
                benchmark.Compile(measured, timestamps, allocations);
                ValidateBoundaries(timestamps, allocations);

                // Stage 6 is the public generation entry (DECISIONS R5-M94, R5-M162), so the measured IR is its IR; instrumentation must
                // not change it.
                Require(measured.GetStringBuilder().Length > 0, "The measured stages wrote no IR.");
                using var uninstrumented = new StringWriter();
                benchmark.Compile(uninstrumented);
                Require(measured.ToString() == uninstrumented.ToString(), "Instrumentation changed compilation output.");
            }

            var sample = Measure(benchmark, 2);
            Require(sample.StageTicks.Sum() == sample.TotalTicks, "Stage times do not cover the complete interval.");
            Require(sample.StageAllocatedBytes.Sum() == sample.TotalAllocatedBytes, "Stage allocations do not cover the complete interval.");
            Console.WriteLine($"PASS six-stage compiler pipeline: size={benchmark.Size}, shape={benchmark.Shape}, MIR bodies={benchmark.MirBodies}; instrumentation and accounting");
        }
    }

    private static Sample Measure(CompilerPipelineBenchmark benchmark, int iterations)
    {
        var stageTicks = new long[StageNames.Length];
        var stageBytes = new long[StageNames.Length];
        var collections = new int[3];
        Span<long> timestamps = stackalloc long[CompilerPipelineBenchmark.Boundaries];
        Span<long> allocations = stackalloc long[CompilerPipelineBenchmark.Boundaries];
        for (var generation = 0; generation < collections.Length; generation++)
        {
            collections[generation] = GC.CollectionCount(generation);
        }

        long totalTicks = 0;
        long totalBytes = 0;
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            benchmark.Compile(TextWriter.Null, timestamps, allocations);
            ValidateBoundaries(timestamps, allocations);
            totalTicks += timestamps[^1] - timestamps[0];
            totalBytes += allocations[^1] - allocations[0];
            for (var stage = 0; stage < StageNames.Length; stage++)
            {
                stageTicks[stage] += timestamps[stage + 1] - timestamps[stage];
                stageBytes[stage] += allocations[stage + 1] - allocations[stage];
            }
        }

        for (var generation = 0; generation < collections.Length; generation++)
        {
            collections[generation] = GC.CollectionCount(generation) - collections[generation];
        }

        return new(totalTicks, totalBytes, stageTicks, stageBytes, collections);
    }

    // The managed heap one fresh compilation retains after stages 1 and 2 with its Binding alive, between full collections, after the
    // samples and outside their intervals; in a frame of its own, so that no other compilation stays reachable (RS-3's retained column).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long RetainedAfterBind(CompilerPipelineBenchmark benchmark)
    {
        var baseline = GC.GetTotalMemory(forceFullCollection: true);
        var bound = benchmark.Bound();
        var retained = GC.GetTotalMemory(forceFullCollection: true) - baseline;
        GC.KeepAlive(bound);
        return retained;
    }

    private static void ValidateBoundaries(ReadOnlySpan<long> timestamps, ReadOnlySpan<long> allocations)
    {
        for (var i = 1; i < timestamps.Length; i++)
        {
            Require(timestamps[i] >= timestamps[i - 1] && allocations[i] >= allocations[i - 1], "Measurement boundaries are not monotonic.");
        }
    }

    private static IEnumerable<CompilerPipelineBenchmark> Inputs()
    {
        foreach (var shape in Enum.GetValues<PipelineShape>())
        {
            foreach (var size in new[] { 1, 32, 64, 128 })
            {
                yield return new() { Size = size, Shape = shape };
            }
        }
    }

    private static double Milliseconds(long ticks, int operations)
        => ticks * 1000.0 / Stopwatch.Frequency / operations;

    private static void Require(bool condition, string? failure)
    {
        if (!condition)
        {
            throw new InvalidOperationException(failure ?? "Compiler pipeline validation failed.");
        }
    }

    private sealed record Sample(long TotalTicks, long TotalAllocatedBytes, long[] StageTicks, long[] StageAllocatedBytes, int[] Collections);
}
